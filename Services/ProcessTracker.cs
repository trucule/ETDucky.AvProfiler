using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace ETDucky.AvProfiler.Services;

/// <summary>
/// Tracks the live set of PIDs whose I/O we want to measure. A PID joins
/// the tracked set on one of two conditions:
///
///   1. Its image filename matches the operator-supplied pattern (regex
///      on basename, e.g. "msbuild|devenv|chrome").
///   2. Its parent PID is already tracked (so service spawns,
///      build-tool children, etc. are followed automatically).
///
/// The empty/null pattern means "everything" — a system-wide profile.
/// Useful for the "what's eating my disk right now" use case where the
/// operator doesn't know which process to point at.
///
/// Thread-safe. The ETW callback thread calls IsTracked() on every IRP;
/// the capture service calls AddIfMatches() on process-start events. The
/// state is a ConcurrentDictionary for lock-free reads.
/// </summary>
public sealed class ProcessTracker
{
    private readonly ConcurrentDictionary<int, string> _tracked = new();
    private readonly Regex? _imageRegex;
    private readonly bool _trackEverything;

    public ProcessTracker(string? imageBasenamePattern)
    {
        if (string.IsNullOrWhiteSpace(imageBasenamePattern) ||
            imageBasenamePattern.Trim() == "*")
        {
            _trackEverything = true;
            _imageRegex = null;
        }
        else
        {
            // Case-insensitive; match against basename only (no path).
            _imageRegex = new Regex(imageBasenamePattern,
                RegexOptions.Compiled | RegexOptions.IgnoreCase);
        }

        // Pre-seed with any currently-running processes that match. The
        // operator's most common workflow is "start the build then click
        // Start in the tool," in which case the build process(es) are
        // already alive and won't fire a fresh ProcessStart event.
        if (!_trackEverything) SeedFromRunning();
    }

    public bool IsTracked(int pid)
        => _trackEverything || _tracked.ContainsKey(pid);

    public string? GetProcessName(int pid)
        => _tracked.TryGetValue(pid, out var name) ? name : null;

    /// <summary>
    /// Called from the ETW ProcessStart callback. PID joins the set if
    /// its image basename matches the operator pattern OR its parent is
    /// already tracked.
    /// </summary>
    public void OnProcessStart(int pid, int parentPid, string imageFileName)
    {
        if (_trackEverything) return;   // no per-PID set maintained

        var basename = ExtractBasename(imageFileName);
        bool joins = _tracked.ContainsKey(parentPid)
                  || (_imageRegex?.IsMatch(basename) ?? false);

        if (joins) _tracked[pid] = basename;
    }

    public void OnProcessExit(int pid) => _tracked.TryRemove(pid, out _);

    private void SeedFromRunning()
    {
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    var name = p.ProcessName + ".exe";   // GetProcesses() strips .exe
                    if (_imageRegex!.IsMatch(name)) _tracked[p.Id] = name;
                }
                catch { /* permission-denied for some PIDs is normal */ }
                finally { p.Dispose(); }
            }
        }
        catch { /* if we can't enumerate, fall back to OnProcessStart only */ }
    }

    private static readonly SearchValues<char> PathSeparators = SearchValues.Create("\\/");

    private static string ExtractBasename(string imageFileName)
    {
        if (string.IsNullOrEmpty(imageFileName)) return string.Empty;
        var lastSlash = imageFileName.AsSpan().LastIndexOfAny(PathSeparators);
        return lastSlash >= 0 ? imageFileName[(lastSlash + 1)..] : imageFileName;
    }

    public int TrackedCount => _trackEverything ? -1 : _tracked.Count;
}
