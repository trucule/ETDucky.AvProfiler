using System;

namespace ETDucky.AvProfiler.Models;

/// <summary>
/// One aggregated entry in any of the Hot* tables (Hot Paths, Hot
/// Processes, Hot Extensions). The shape is identical across all three —
/// only Key changes meaning — so we share one record.
///
/// BaselineMultiplier is the ratio of MeanLatencyMicroseconds to the
/// baseline-probe mean for the same operation type, computed in the
/// aggregator. A value of 1.0 means "as fast as the baseline expects";
/// 50.0 means "50x the baseline latency, almost certainly a minifilter
/// is intercepting these IRPs."
/// </summary>
public sealed record HotEntry(
    string  Key,                       // path, process name, or ".ext"
    int     EventCount,                // how many IRPs hit this key
    long    TotalLatencyMicroseconds,  // sum across all IRPs — biggest cost wins
    long    MeanLatencyMicroseconds,   // average per IRP
    long    P95LatencyMicroseconds,    // tail
    double  BaselineMultiplier         // mean / baseline-mean for same op
);
