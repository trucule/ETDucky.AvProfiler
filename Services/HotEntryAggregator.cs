using System;
using System.Collections.Generic;
using System.Linq;
using ETDucky.AvProfiler.Models;

namespace ETDucky.AvProfiler.Services;

/// <summary>
/// Aggregates a stream of IrpLatencyEvents into the three Hot* tables
/// the UI renders: hot paths (by directory), hot processes (by name),
/// hot extensions (by suffix). The math is the same for all three; only
/// the key-extraction differs.
///
/// Ranking inside each table is by TOTAL latency, not mean — a single
/// 50ms Create against C:\Windows isn't worth excluding, but 30,000
/// 200μs Creates against C:\repo\bin add up to 6 seconds of dev time
/// every build and is the right kind of thing to exclude.
/// </summary>
public static class HotEntryAggregator
{
    public static IReadOnlyList<HotEntry> ByPath(
        IEnumerable<IrpLatencyEvent> events, BaselineProbe.Result baseline, int topN = 25)
        => Aggregate(events, e => PathNormalizer.DirectoryOf(e.Path), baseline, topN);

    public static IReadOnlyList<HotEntry> ByProcess(
        IEnumerable<IrpLatencyEvent> events, BaselineProbe.Result baseline, int topN = 25)
        => Aggregate(events, e => e.ProcessName, baseline, topN);

    public static IReadOnlyList<HotEntry> ByExtension(
        IEnumerable<IrpLatencyEvent> events, BaselineProbe.Result baseline, int topN = 25)
        => Aggregate(events, e => PathNormalizer.ExtensionOf(e.Path), baseline, topN);

    private static IReadOnlyList<HotEntry> Aggregate(
        IEnumerable<IrpLatencyEvent> events,
        Func<IrpLatencyEvent, string> keyOf,
        BaselineProbe.Result baseline,
        int topN)
    {
        // Group, then materialise. We compute mean and p95 in-process so
        // we keep one pass over the buffer rather than two.
        var groups = events
            .Where(e => !string.IsNullOrEmpty(keyOf(e)))
            .GroupBy(keyOf);

        var rows = new List<HotEntry>();
        foreach (var g in groups)
        {
            var samples = g.ToList();
            if (samples.Count == 0) continue;

            var total = samples.Sum(s => s.DurationMicroseconds);
            var mean  = total / samples.Count;
            var p95   = Percentile(samples.Select(s => s.DurationMicroseconds), 0.95);

            // Multiplier: compare against the op-mix-weighted baseline.
            // Each sample's expected baseline depends on its operation
            // type (Create is more expensive than Read on most stacks).
            // We compute the expected mean across this group's op mix,
            // then divide.
            var expectedMean = ExpectedBaselineMean(samples, baseline);
            var multiplier   = expectedMean > 0 ? (double)mean / expectedMean : 0;

            rows.Add(new HotEntry(
                Key:                      g.Key,
                EventCount:               samples.Count,
                TotalLatencyMicroseconds: total,
                MeanLatencyMicroseconds:  mean,
                P95LatencyMicroseconds:   p95,
                BaselineMultiplier:       multiplier));
        }

        return rows
            .OrderByDescending(r => r.TotalLatencyMicroseconds)
            .Take(topN)
            .ToList();
    }

    /// <summary>
    /// Op-mix-weighted baseline mean. If this group is 70% Create / 30%
    /// Read, the expected baseline mean is (0.7 * baseline.Create) +
    /// (0.3 * baseline.Read). Cleanup/Close map to Delete-class costs
    /// since they're handle-teardown work.
    /// </summary>
    private static double ExpectedBaselineMean(
        List<IrpLatencyEvent> samples, BaselineProbe.Result baseline)
    {
        if (samples.Count == 0) return 0;

        double sum = 0;
        foreach (var s in samples)
        {
            sum += s.Operation switch
            {
                FileOp.Create  => baseline.CreateMicroseconds,
                FileOp.Read    => baseline.ReadMicroseconds,
                FileOp.Write   => baseline.WriteMicroseconds,
                FileOp.Cleanup => baseline.DeleteMicroseconds,
                FileOp.Close   => baseline.DeleteMicroseconds,
                _              => baseline.ReadMicroseconds  // conservative
            };
        }
        return sum / samples.Count;
    }

    private static long Percentile(IEnumerable<long> values, double p)
    {
        var sorted = values.OrderBy(v => v).ToArray();
        if (sorted.Length == 0) return 0;
        var rank = (int)Math.Ceiling(p * sorted.Length) - 1;
        if (rank < 0) rank = 0;
        if (rank >= sorted.Length) rank = sorted.Length - 1;
        return sorted[rank];
    }
}
