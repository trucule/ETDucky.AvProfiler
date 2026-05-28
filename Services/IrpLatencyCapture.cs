using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using ETDucky.AvProfiler.Models;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Kernel;
using Microsoft.Diagnostics.Tracing.Session;

namespace ETDucky.AvProfiler.Services;

/// <summary>
/// Opens a private kernel ETW session (System Trace Provider Group,
/// Windows 8+) with FileIO + FileIOInit + Process enabled. Correlates
/// FileIOInit (IRP issued) against FileIOOperationEnd (IRP completed) by
/// IrpPtr and emits one IrpLatencyEvent per round-trip with the wall-
/// clock duration.
///
/// Why this works for the AV-tax measurement:
///   The IRP wall-clock duration is the time the file operation spent in
///   the entire I/O stack, INCLUDING every minifilter driver attached to
///   the volume. If an AV minifilter does a synchronous on-access scan,
///   that scan is wholly inside the IRP wall-clock window. A "normal"
///   CreateFile on an SSD-backed local volume is ~50 microseconds; the
///   same operation under an aggressive on-access scan can be 30,000+
///   microseconds. The difference is the AV's contribution.
///
///   This doesn't directly attribute latency to a SPECIFIC minifilter
///   (that would need driver-level instrumentation), but combined with
///   the minifilter enumeration we can say "you have CrowdStrike + the
///   Defender filter both in your stack and your build directory is
///   400x slower than baseline."
///
/// Lifecycle:
///   var capture = new IrpLatencyCapture(tracker, session);
///   capture.Start();   // blocks the ETW thread inside; call from background
///   ...
///   capture.Stop();    // stops both the session and the parse loop
/// </summary>
public sealed class IrpLatencyCapture : IDisposable
{
    private readonly ProcessTracker _tracker;
    private readonly CaptureSession _session;
    private TraceEventSession? _etwSession;
    private readonly string _sessionName;

    // IrpPtr → init details. We pop on OperationEnd to compute the delta.
    // Concurrent because the kernel parser fires on its own thread.
    private readonly ConcurrentDictionary<ulong, PendingIrp> _pending = new();

    // Cleanup guard: if an IRP init has no matching OperationEnd within
    // 60s (driver lost the IRP, app crashed mid-operation, etc.) we drop
    // it to keep _pending from growing unboundedly. The reaper runs every
    // 10s during capture.
    private DateTime _lastReap = DateTime.UtcNow;

    public IrpLatencyCapture(ProcessTracker tracker, CaptureSession session)
    {
        _tracker = tracker;
        _session = session;

        // Unique name per instance so we can have multiple AvProfilers
        // running on the same host (e.g. one for msbuild, one for
        // chrome) without colliding. 14-char suffix keeps total length
        // under the 248-char SCM limit even with the prefix.
        _sessionName = "ETDuckyAvProfiler_" + Guid.NewGuid().ToString("N").Substring(0, 14);
    }

    /// <summary>
    /// Starts the ETW session and the parse loop. Blocks the calling
    /// thread inside Process() until Stop() runs — call from a background
    /// task. Throws if not running elevated, or if the per-host 8-session
    /// kernel limit is exhausted.
    /// </summary>
    public void Start()
    {
        _etwSession = new TraceEventSession(_sessionName)
        {
            // 256MB buffer is enough for a few minutes of heavy FileIO
            // even on a chatty build. Bumping it doesn't usually help —
            // backpressure shows up as the parser falling behind, which
            // we surface in the UI as "events dropped" if it happens.
            BufferSizeMB = 256
        };

        // FileIOInit gives us the IRP issue side; FileIO the completion.
        // Process gives us spawn/exit so ProcessTracker can follow
        // children. We deliberately do NOT enable DiskIO, NetworkTCPIP,
        // Registry, etc. — they'd flood the session with events that
        // aren't relevant to the AV-tax measurement and push the parser
        // toward dropping.
        _etwSession.EnableKernelProvider(
            KernelTraceEventParser.Keywords.FileIO       |
            KernelTraceEventParser.Keywords.FileIOInit   |
            KernelTraceEventParser.Keywords.Process);

        var kernel = _etwSession.Source.Kernel;

        // ── Process tracking ────────────────────────────────────────
        kernel.ProcessStart += data =>
        {
            _tracker.OnProcessStart(data.ProcessID, data.ParentID,
                                    data.ImageFileName);
        };
        kernel.ProcessStop += data => _tracker.OnProcessExit(data.ProcessID);

        // ── IRP init: stash a PendingIrp keyed on IrpPtr ────────────
        // We capture both Create and Read/Write inits via the same
        // event family — FileIOInit covers all I/O operation start
        // events the kernel emits. IrpPtr is TraceEvent's internal
        // `Address` typedef (an alias for ulong) which isn't exported
        // in the public API, so we cast to ulong at the call site.
        kernel.FileIOCreate += data =>
        {
            if (!_tracker.IsTracked(data.ProcessID)) return;
            StashInit(unchecked((ulong)(long)data.IrpPtr), data.ProcessID, data.FileName,
                      FileOp.Create, data.TimeStampRelativeMSec);
        };
        kernel.FileIORead += data =>
        {
            if (!_tracker.IsTracked(data.ProcessID)) return;
            StashInit(unchecked((ulong)(long)data.IrpPtr), data.ProcessID, data.FileName,
                      FileOp.Read, data.TimeStampRelativeMSec);
        };
        kernel.FileIOWrite += data =>
        {
            if (!_tracker.IsTracked(data.ProcessID)) return;
            StashInit(unchecked((ulong)(long)data.IrpPtr), data.ProcessID, data.FileName,
                      FileOp.Write, data.TimeStampRelativeMSec);
        };
        kernel.FileIOCleanup += data =>
        {
            if (!_tracker.IsTracked(data.ProcessID)) return;
            StashInit(unchecked((ulong)(long)data.IrpPtr), data.ProcessID, data.FileName,
                      FileOp.Cleanup, data.TimeStampRelativeMSec);
        };
        kernel.FileIOClose += data =>
        {
            if (!_tracker.IsTracked(data.ProcessID)) return;
            StashInit(unchecked((ulong)(long)data.IrpPtr), data.ProcessID, data.FileName,
                      FileOp.Close, data.TimeStampRelativeMSec);
        };

        // ── IRP completion: compute latency, emit IrpLatencyEvent ───
        kernel.FileIOOperationEnd += data =>
        {
            var key = unchecked((ulong)(long)data.IrpPtr);
            if (!_pending.TryRemove(key, out var pending)) return;

            var durationMs = data.TimeStampRelativeMSec - pending.StartMsec;
            if (durationMs < 0) return;  // clock skew across cores; drop

            var processName = _tracker.GetProcessName(pending.ProcessId)
                              ?? FallbackProcessName(pending.ProcessId);

            _session.Record(new IrpLatencyEvent(
                TimestampUtc:        DateTime.UtcNow,
                ProcessId:           pending.ProcessId,
                ProcessName:         processName,
                Operation:           pending.Op,
                Path:                PathNormalizer.ToDisplayPath(pending.Path),
                DurationMicroseconds: (long)(durationMs * 1000.0),
                // NtStatus is signed int in the TraceEvent surface but the
                // Win32 NTSTATUS is fundamentally unsigned (the high bits
                // encode severity); cast-via-unchecked preserves the bit
                // pattern without overflow grumbling.
                NtStatus:            unchecked((uint)data.NtStatus)));

            // Reap stale entries periodically so memory doesn't grow.
            if ((DateTime.UtcNow - _lastReap).TotalSeconds > 10)
            {
                ReapStale();
                _lastReap = DateTime.UtcNow;
            }
        };

        // Blocks until session disposed.
        _etwSession.Source.Process();
    }

    private void StashInit(ulong irpPtr, int pid, string? path,
                           FileOp op, double startMsec)
    {
        // path is sometimes null on Create events — the kernel hasn't
        // yet resolved the FILE_OBJECT when the IRP is issued. We keep
        // the entry so latency still counts; the per-path aggregation
        // bucket becomes "(unknown)" which is honest.
        _pending[irpPtr] = new PendingIrp(pid, path ?? "(unknown)", op, startMsec);
    }

    private void ReapStale()
    {
        // Use the parser's notion of "now" for staleness — wall-clock
        // skew between threads makes DateTime.UtcNow unreliable here.
        // We approximate by reaping anything older than 60s of relative
        // time, computed by snapshotting the parser's most recent event
        // timestamp.
        var nowMsec = _etwSession?.Source.SessionEndTimeRelativeMSec ?? 0;
        var cutoffMsec = nowMsec - 60_000;   // 60 seconds

        foreach (var kv in _pending)
        {
            if (kv.Value.StartMsec < cutoffMsec)
                _pending.TryRemove(kv.Key, out _);
        }
    }

    private static string FallbackProcessName(int pid)
    {
        // The tracker missed it (process started before capture began
        // AND wasn't seeded). Try to look up the name via Process.GetById
        // as a last resort.
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName + ".exe";
        }
        catch { return $"pid:{pid}"; }
    }

    public void Stop()
    {
        try { _etwSession?.Stop(); } catch { /* already stopped */ }
        _session.Stop();
    }

    public void Dispose()
    {
        Stop();
        _etwSession?.Dispose();
        _etwSession = null;
    }

    private sealed record PendingIrp(
        int     ProcessId,
        string  Path,
        FileOp  Op,
        double  StartMsec
    );
}
