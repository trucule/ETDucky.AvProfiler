using System;
using System.Collections.Generic;
using System.Linq;
using ETDucky.AvProfiler.Models;

namespace ETDucky.AvProfiler.Services;

/// <summary>
/// Turns a set of hot paths and hot processes into per-vendor
/// exclusion commands. The recommendation prefers PROCESS exclusions
/// over PATH exclusions when:
///
///   - The hot process is a known build / dev tool (msbuild, devenv,
///     dotnet, cl, link, node, npm, yarn, java, javac, mvn, gradle,
///     gcc, clang). Excluding the process is surgical — only that one
///     binary's I/O is exempt from scanning, regardless of what files
///     it touches.
///
/// Otherwise it falls back to path exclusion targeting the directory.
///
/// Safety: any path under C:\Windows, C:\Program Files (the system
/// program files), or %USERPROFILE%\Downloads is flagged with a
/// SafetyNote rather than blindly recommended. Excluding C:\Windows
/// from AV scanning is a serious mistake; excluding the user's
/// Downloads folder is a security gap waiting to happen.
/// </summary>
public static class ExclusionGenerator
{
    private static readonly HashSet<string> DevToolProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "msbuild.exe", "devenv.exe", "dotnet.exe", "csc.exe", "vbc.exe",
        "cl.exe", "link.exe", "mt.exe", "rc.exe",
        "node.exe", "npm.exe", "yarn.exe", "pnpm.exe",
        "java.exe", "javac.exe", "mvn.cmd", "mvn.exe", "gradle.exe", "gradlew.cmd",
        "gcc.exe", "g++.exe", "clang.exe", "clang-cl.exe", "make.exe",
        "python.exe", "pip.exe", "ruby.exe", "go.exe",
        "rustc.exe", "cargo.exe",
        "tsc.cmd", "tsc.exe", "webpack.cmd",
        "git.exe", "git-merge-octopus.exe",
        "code.exe", "Code.exe", "rider64.exe", "idea64.exe", "pycharm64.exe",
        "ninja.exe", "cmake.exe", "bazel.exe",
        "tsc-bundled.cmd",
    };

    private static readonly string[] SystemPathPrefixes = new[]
    {
        @"C:\Windows", @"C:\Program Files\Windows", @"C:\ProgramData\Microsoft",
    };

    private static readonly string[] DangerousUserSubdirs = new[]
    {
        @"\Downloads", @"\Desktop", @"\Documents",
    };

    /// <summary>
    /// Generate up to topN recommendations from the captured hot data.
    /// Returns commands for every active vendor (always Defender +
    /// Generic; CrowdStrike/SentinelOne/Sophos when detected in the
    /// minifilter stack).
    /// </summary>
    public static IReadOnlyList<ExclusionRecommendation> Generate(
        IReadOnlyList<HotEntry> hotPaths,
        IReadOnlyList<HotEntry> hotProcesses,
        IReadOnlySet<VendorKey> activeVendors,
        int topN = 10)
    {
        var recs = new List<ExclusionRecommendation>();

        // Prefer process exclusions for dev tools first — they generate
        // the broadest improvement (one exclusion covers every directory
        // that tool ever touches) for the lowest security cost.
        foreach (var hp in hotProcesses.Where(p => DevToolProcesses.Contains(p.Key)))
        {
            if (hp.BaselineMultiplier < 3) continue;   // not actually slow

            recs.Add(new ExclusionRecommendation(
                Target:                   hp.Key,
                PreferProcess:            true,
                TotalLatencyMicroseconds: hp.TotalLatencyMicroseconds,
                BaselineMultiplier:       hp.BaselineMultiplier,
                Rationale:                $"{hp.Key} is a known development tool whose I/O is " +
                                          $"running at {hp.BaselineMultiplier:F1}x baseline " +
                                          $"latency. A process-level exclusion is safer than " +
                                          $"excluding all the directories it touches.",
                SafetyNote:               null,
                Commands:                 BuildCommandsForProcess(hp.Key, activeVendors)));
            if (recs.Count >= topN) return recs;
        }

        // Then path exclusions for the rest of the hot paths.
        foreach (var hp in hotPaths)
        {
            if (hp.BaselineMultiplier < 3) continue;
            if (string.IsNullOrWhiteSpace(hp.Key)) continue;

            string? safety = SafetyCheck(hp.Key);

            recs.Add(new ExclusionRecommendation(
                Target:                   hp.Key,
                PreferProcess:            false,
                TotalLatencyMicroseconds: hp.TotalLatencyMicroseconds,
                BaselineMultiplier:       hp.BaselineMultiplier,
                Rationale:                $"I/O against this directory ran at " +
                                          $"{hp.BaselineMultiplier:F1}x baseline latency " +
                                          $"across {hp.EventCount} operations during the " +
                                          $"capture window.",
                SafetyNote:               safety,
                Commands:                 BuildCommandsForPath(hp.Key, activeVendors)));
            if (recs.Count >= topN) return recs;
        }

        return recs;
    }

    private static string? SafetyCheck(string path)
    {
        foreach (var sys in SystemPathPrefixes)
        {
            if (path.StartsWith(sys, StringComparison.OrdinalIgnoreCase))
                return "DO NOT EXCLUDE. System paths under " + sys + " must be scanned. " +
                       "If this is genuinely your bottleneck, investigate WHY a system path " +
                       "is being hammered — that's usually a sign of a misbehaving app or driver.";
        }
        foreach (var sub in DangerousUserSubdirs)
        {
            if (path.IndexOf(sub, StringComparison.OrdinalIgnoreCase) >= 0)
                return "REVIEW BEFORE APPLYING. " + sub + " is where users download and store " +
                       "untrusted files. Excluding it removes a critical layer of defence. " +
                       "Prefer a more specific subdirectory if you can.";
        }
        return null;
    }

    private static IReadOnlyDictionary<VendorKey, string> BuildCommandsForPath(
        string path, IReadOnlySet<VendorKey> vendors)
    {
        var d = new Dictionary<VendorKey, string>();
        if (vendors.Contains(VendorKey.Defender))
            d[VendorKey.Defender] =
                $"# Run in elevated PowerShell:\n" +
                $"Add-MpPreference -ExclusionPath '{path}'";
        if (vendors.Contains(VendorKey.CrowdStrike))
            d[VendorKey.CrowdStrike] =
                $"# Falcon Console → Endpoint Security → Policies → (your policy) →\n" +
                $"# Exclusions → Sensor Visibility Exclusions → Add\n" +
                $"# Pattern: {path}\\**\n" +
                $"# Type: Sensor Visibility\n" +
                $"# Pattern type: Glob";
        if (vendors.Contains(VendorKey.SentinelOne))
            d[VendorKey.SentinelOne] =
                $"# Management Console → Sentinels → Exclusions → New Exclusion\n" +
                $"# Type: Path\n" +
                $"# Path: {path}\n" +
                $"# Subfolders: Yes\n" +
                $"# Mode: Performance Focus (Suppress alerts)";
        if (vendors.Contains(VendorKey.Sophos))
            d[VendorKey.Sophos] =
                $"# Sophos Central → Endpoint → Policies → Threat Protection →\n" +
                $"# Settings → Scanning Exclusions → Add Exclusion\n" +
                $"# Exclusion Type: File or folder (Windows)\n" +
                $"# Value: {path}";
        if (vendors.Contains(VendorKey.Generic))
            d[VendorKey.Generic] =
                $"# Path to add to your AV's path-exclusion list:\n" +
                $"{path}";
        return d;
    }

    private static IReadOnlyDictionary<VendorKey, string> BuildCommandsForProcess(
        string processName, IReadOnlySet<VendorKey> vendors)
    {
        var d = new Dictionary<VendorKey, string>();
        if (vendors.Contains(VendorKey.Defender))
            d[VendorKey.Defender] =
                $"# Run in elevated PowerShell:\n" +
                $"Add-MpPreference -ExclusionProcess '{processName}'";
        if (vendors.Contains(VendorKey.CrowdStrike))
            d[VendorKey.CrowdStrike] =
                $"# CrowdStrike Falcon: process exclusions are configured per-policy.\n" +
                $"# Falcon Console → Endpoint Security → Policies → (your policy) →\n" +
                $"# Exclusions → ML Exclusions → Add\n" +
                $"# Value: **\\{processName}";
        if (vendors.Contains(VendorKey.SentinelOne))
            d[VendorKey.SentinelOne] =
                $"# Management Console → Sentinels → Exclusions → New Exclusion\n" +
                $"# Type: Path\n" +
                $"# Path: **\\{processName}\n" +
                $"# Mode: Performance Focus";
        if (vendors.Contains(VendorKey.Sophos))
            d[VendorKey.Sophos] =
                $"# Sophos Central → Endpoint → Policies → Threat Protection →\n" +
                $"# Exclusions → Add → Exclusion Type: Process\n" +
                $"# Value: <full-path-to>\\{processName}";
        if (vendors.Contains(VendorKey.Generic))
            d[VendorKey.Generic] =
                $"# Process to add to your AV's process-exclusion list:\n" +
                $"{processName}";
        return d;
    }
}
