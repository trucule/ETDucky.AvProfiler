using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace ETDucky.AvProfiler.Services;

/// <summary>
/// Establishes a per-machine "normal" file-I/O latency by running a
/// small synthetic workload against a temp directory:
///
///   - Create + write + close a handful of small files
///   - Open + read + close those same files
///   - Delete them
///
/// Times each operation in microseconds via Stopwatch. The mean is what
/// the aggregator uses as the divisor when computing each hot path's
/// "BaselineMultiplier" — "this directory's mean Create is 87x your
/// machine's baseline Create" is far more meaningful than raw microseconds
/// that vary by orders of magnitude across SSDs / HDDs / encryption /
/// hypervisor overhead.
///
/// Important caveat: the baseline necessarily runs THROUGH the same
/// minifilter stack as the workload it's calibrating against, so it
/// includes whatever the resident AV charges for normal I/O. That makes
/// the multiplier conservative: a 50x multiplier on a build directory
/// already excludes the AV's everyday overhead. Good — we're not trying
/// to measure "AV vs no AV" but "this path vs your everyday I/O."
/// </summary>
public sealed class BaselineProbe
{
    public sealed record Result(
        long CreateMicroseconds,
        long ReadMicroseconds,
        long WriteMicroseconds,
        long DeleteMicroseconds);

    private const int Iterations = 20;
    private const int FileSize   = 4096;   // 1 page

    /// <summary>
    /// Run the probe. Returns the mean per-op latency. Probe files are
    /// created in %TEMP%\ETDuckyAvProfiler_baseline_{guid}\ and deleted
    /// at the end; nothing persists on the host.
    ///
    /// Cancellation: checked between iterations. If the token fires mid-
    /// probe we return whatever samples we collected so far (filling
    /// missing op categories with 0, which the aggregator treats as "no
    /// baseline" and the UI surfaces as a warning). This prevents the
    /// rare case where a minifilter blocks a probe IRP for minutes from
    /// wedging the whole capture flow.
    /// </summary>
    public static Result Measure(CancellationToken cancel = default)
    {
        var dir = Path.Combine(Path.GetTempPath(),
            "ETDuckyAvProfiler_baseline_" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(dir);

        try
        {
            var createMicros = new long[Iterations];
            var writeMicros  = new long[Iterations];
            var readMicros   = new long[Iterations];
            var deleteMicros = new long[Iterations];

            var payload = new byte[FileSize];
            new Random(42).NextBytes(payload);

            int createDone = 0, writeDone = 0, readDone = 0, deleteDone = 0;

            for (var i = 0; i < Iterations; i++)
            {
                if (cancel.IsCancellationRequested) break;
                var path = Path.Combine(dir, $"probe_{i:D3}.tmp");

                var sw = Stopwatch.StartNew();
                using (var fs = new FileStream(path, FileMode.CreateNew,
                                               FileAccess.Write, FileShare.None))
                {
                    sw.Stop();
                    createMicros[i] = TicksToMicros(sw.ElapsedTicks);
                    createDone++;

                    sw.Restart();
                    fs.Write(payload, 0, payload.Length);
                    sw.Stop();
                    writeMicros[i] = TicksToMicros(sw.ElapsedTicks);
                    writeDone++;
                }
            }

            // Read pass, separate loop so the OS buffer cache is consistently
            // cold for the first iterations.
            for (var i = 0; i < Iterations; i++)
            {
                if (cancel.IsCancellationRequested) break;
                var path = Path.Combine(dir, $"probe_{i:D3}.tmp");
                if (!File.Exists(path)) continue;

                var sw = Stopwatch.StartNew();
                using (var fs = new FileStream(path, FileMode.Open,
                                               FileAccess.Read, FileShare.Read))
                {
                    var buf = new byte[FileSize];
                    // ReadExactly rather than Read so a short read doesn't
                    // silently shrink the probe's I/O footprint and skew
                    // the baseline downward.
                    fs.ReadExactly(buf, 0, buf.Length);
                }
                sw.Stop();
                readMicros[i] = TicksToMicros(sw.ElapsedTicks);
                readDone++;
            }

            for (var i = 0; i < Iterations; i++)
            {
                if (cancel.IsCancellationRequested) break;
                var path = Path.Combine(dir, $"probe_{i:D3}.tmp");
                if (!File.Exists(path)) continue;

                var sw = Stopwatch.StartNew();
                File.Delete(path);
                sw.Stop();
                deleteMicros[i] = TicksToMicros(sw.ElapsedTicks);
                deleteDone++;
            }

            // If an op category got partial samples, slice the array to
            // just the populated portion so TrimmedMean doesn't average
            // in trailing zeros. If a category got zero samples (cancel
            // hit on iteration 0), TrimmedMean returns 0 which the
            // aggregator interprets as "no baseline for this op".
            return new Result(
                CreateMicroseconds: TrimmedMean(createMicros.Take(createDone).ToArray()),
                ReadMicroseconds:   TrimmedMean(readMicros.Take(readDone).ToArray()),
                WriteMicroseconds:  TrimmedMean(writeMicros.Take(writeDone).ToArray()),
                DeleteMicroseconds: TrimmedMean(deleteMicros.Take(deleteDone).ToArray()));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// Trimmed mean — drop the top and bottom 20% of samples and average
    /// the middle 60%. Robust to one-off slow IRPs (a sudden AV scan
    /// kicking in, a thread getting preempted) without losing the
    /// genuine signal.
    /// </summary>
    private static long TrimmedMean(long[] values)
    {
        if (values.Length == 0) return 0;
        var sorted = values.OrderBy(v => v).ToArray();
        var trim   = sorted.Length / 5;   // 20%
        var slice  = sorted.Skip(trim).Take(sorted.Length - 2 * trim).ToArray();
        if (slice.Length == 0) return sorted[sorted.Length / 2];   // fallback to median
        return (long)slice.Average();
    }

    private static long TicksToMicros(long ticks)
        => ticks * 1_000_000L / Stopwatch.Frequency;
}
