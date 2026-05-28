using System;
using System.Collections.Generic;

namespace ETDucky.AvProfiler.Models;

/// <summary>
/// The top-level result of a capture + analysis cycle. The Recommend tab
/// consumes Recommendations directly; the Results tab consumes the three
/// Hot* lists; the Record tab consumes the headline stats.
///
/// RawEvents is retained on the summary so the drill-down popup and the
/// compare-two-captures flow can re-aggregate on demand. It can be very
/// large (10⁵ events on a busy build) but stays bounded in practice by
/// the size of the capture window.
/// </summary>
public sealed record CaptureSummary(
    DateTime                           CapturedUtc,
    int                                EventsCaptured,
    long                               TotalLatencyMicroseconds,
    double                             EstimatedAvTaxFraction,  // 0.0–1.0 — share of total latency above baseline
    string                             ProcessFilter,
    string?                            Description,
    IReadOnlyList<MinifilterInfo>      Minifilters,             // what's in the I/O stack
    IReadOnlyList<HotEntry>            HotPaths,
    IReadOnlyList<HotEntry>            HotProcesses,
    IReadOnlyList<HotEntry>            HotExtensions,
    IReadOnlyList<ExclusionRecommendation> Recommendations,
    IReadOnlyList<IrpLatencyEvent>     RawEvents                // for drill-down + compare
);
