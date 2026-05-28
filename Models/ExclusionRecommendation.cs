using System.Collections.Generic;

namespace ETDucky.AvProfiler.Models;

/// <summary>
/// One recommended exclusion, with per-vendor command snippets. The
/// recommendation is always a SUGGESTION — the user must judge whether
/// the path is safe to exclude (system paths and user-downloads dirs
/// shouldn't be, regardless of how slow the AV scans them).
///
/// PreferProcess is set true when the recommendation should be applied
/// as a process exclusion rather than a path exclusion — narrower scope,
/// safer. We set it for build-tool scenarios (excluding msbuild.exe is
/// safer than excluding C:\Windows\Microsoft.NET).
/// </summary>
public sealed record ExclusionRecommendation(
    string  Target,                          // path OR process name (see PreferProcess)
    bool    PreferProcess,                   // true = process exclusion preferred
    long    TotalLatencyMicroseconds,        // observed cost — drives ranking
    double  BaselineMultiplier,              // observed mean / baseline
    string  Rationale,                       // one-line user-facing explanation
    string? SafetyNote,                      // null if no caveat applies
    IReadOnlyDictionary<VendorKey, string> Commands   // per-vendor exclusion text
);

public enum VendorKey
{
    Defender,          // PowerShell Add-MpPreference
    CrowdStrike,       // Falcon Console — Endpoint Security → Exclusions
    SentinelOne,       // Management Console — Sentinels → Exclusions
    Sophos,            // Sophos Central — Threat Protection policy
    Generic            // copy-this-list-into-your-vendor's-UI fallback
}
