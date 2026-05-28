using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace ETDucky.AvProfiler.Models;

/// <summary>
/// In-flight capture state. The ETW thread writes IrpLatencyEvents into
/// _events as IRPs complete; the UI thread reads aggregated views off
/// snapshots taken via DrainEvents() so the producer never blocks.
///
/// One CaptureSession per Start/Stop cycle. Disposed sessions cannot be
/// resumed — start a fresh one for a new capture.
/// </summary>
public sealed class CaptureSession
{
    public DateTime StartedUtc { get; }
    public DateTime? StoppedUtc { get; private set; }
    public string ProcessFilterPattern { get; }
    public string? Description { get; set; }

    // Lock-free queue: ETW callbacks may fire on multiple threads.
    private readonly ConcurrentQueue<IrpLatencyEvent> _events = new();
    private long _eventsCaptured;

    public long EventsCaptured => Interlocked.Read(ref _eventsCaptured);
    public bool IsRunning => StoppedUtc is null;

    public CaptureSession(string processFilterPattern, string? description = null)
    {
        ProcessFilterPattern = processFilterPattern;
        Description = description;
        StartedUtc = DateTime.UtcNow;
    }

    public void Record(IrpLatencyEvent e)
    {
        _events.Enqueue(e);
        Interlocked.Increment(ref _eventsCaptured);
    }

    public void Stop() => StoppedUtc ??= DateTime.UtcNow;

    /// <summary>
    /// Drain the queue into a snapshot list. Safe to call from the UI
    /// thread while the ETW thread is still enqueuing — newly-arriving
    /// events will appear in the next drain.
    /// </summary>
    public List<IrpLatencyEvent> DrainEvents()
    {
        var snapshot = new List<IrpLatencyEvent>();
        while (_events.TryDequeue(out var e)) snapshot.Add(e);
        return snapshot;
    }

    /// <summary>
    /// Capture window in seconds. Useful for normalising counts to a
    /// per-second rate when reporting.
    /// </summary>
    public double DurationSeconds
        => ((StoppedUtc ?? DateTime.UtcNow) - StartedUtc).TotalSeconds;
}
