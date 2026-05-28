using System;
using System.Collections.Generic;
using ETDucky.AvProfiler.Models;

namespace ETDucky.AvProfiler.Services;

/// <summary>
/// Maps minifilter driver names to human-readable vendor product names.
/// The driver names below are observed from production endpoints; vendors
/// occasionally rename drivers (CrowdStrike used "csagent" historically,
/// some builds use "CSAgent"), so matching is case-insensitive substring
/// rather than exact equality.
///
/// Sources: Microsoft FltMgr documentation, vendor support articles,
/// AV-Comparatives test reports, public Sysinternals captures.
/// Update as new vendors / driver names appear in the wild.
/// </summary>
public static class VendorMapper
{
    private static readonly (string Needle, string Product, VendorKey? Key)[] _map = new[]
    {
        // Microsoft Defender (every Windows machine ships with this; on
        // managed endpoints it may be disabled in favour of a third-party
        // AV but the driver is still loaded — checked-but-inactive).
        ("WdFilter",             "Microsoft Defender",                      (VendorKey?)VendorKey.Defender),
        ("MpFilter",             "Microsoft Defender (legacy)",             VendorKey.Defender),

        // CrowdStrike Falcon
        ("CSAgent",              "CrowdStrike Falcon Sensor",               VendorKey.CrowdStrike),
        ("csagent",              "CrowdStrike Falcon Sensor",               VendorKey.CrowdStrike),

        // SentinelOne
        ("SentinelMonitor",      "SentinelOne Agent",                       VendorKey.SentinelOne),
        ("SentinelAgent",        "SentinelOne Agent",                       VendorKey.SentinelOne),

        // Sophos
        ("SAVOnAccess",          "Sophos Anti-Virus (on-access)",           VendorKey.Sophos),
        ("savonaccess",          "Sophos Anti-Virus (on-access)",           VendorKey.Sophos),
        ("SophosED",             "Sophos Endpoint Defense",                 VendorKey.Sophos),

        // ESET — recognised but no exclusion-command template in v1
        ("ESETScannerFilter",    "ESET Endpoint Security",                  null),
        ("ehdrv",                "ESET Endpoint Security",                  null),

        // Trend Micro
        ("tmcomm",               "Trend Micro Apex One",                    null),
        ("tmactmon",             "Trend Micro Apex One",                    null),

        // Symantec / Broadcom
        ("SymEFA",               "Symantec Endpoint Protection",            null),
        ("SymHID",               "Symantec Endpoint Protection",            null),

        // McAfee
        ("mfeavfk",              "McAfee Endpoint Security",                null),
        ("mfehidk",              "McAfee Endpoint Security",                null),

        // Bitdefender
        ("bdfwfpf",              "Bitdefender",                             null),
        ("trufos",               "Bitdefender (TruFos)",                    null),

        // Kaspersky
        ("klif",                 "Kaspersky Endpoint Security",             null),
        ("klflt",                "Kaspersky Endpoint Security",             null),

        // Carbon Black / VMware Carbon Black
        ("cbk7",                 "Carbon Black",                            null),
        ("Parity",               "Carbon Black Protection",                 null),

        // Cylance / BlackBerry
        ("CyOptics",             "Cylance (BlackBerry Protect)",            null),

        // Cisco Secure Endpoint (formerly AMP for Endpoints)
        ("ampfilter",            "Cisco Secure Endpoint",                   null),
        ("ImmunetProtect",       "Cisco Immunet / Secure Endpoint",         null),

        // Microsoft Defender for Endpoint sensor (separate from base WdFilter)
        ("MsSecFlt",             "Microsoft Defender for Endpoint",         VendorKey.Defender),

        // ── Non-AV filters that ALSO add latency, surfaced so the user
        //    knows they're in the stack and not blame AV for all of it.

        // OneDrive / file-sync — Files-On-Demand placeholder logic adds
        // measurable latency to file Create on synced directories.
        ("CldFlt",               "Windows Cloud Files (OneDrive / Files-On-Demand)", null),

        // BitLocker — encryption layer adds latency to every read/write.
        ("Fvevol",               "BitLocker Volume Encryption",             null),

        // Storage QoS / VHD virtualisation
        ("storqosflt",           "Storage QoS",                             null),
        ("Wof",                  "Windows Overlay Filter (compressed files)", null),

        // Backup agents
        ("crashplan",            "Code42 / CrashPlan backup agent",         null),
        ("VeeamFCT",             "Veeam Backup",                            null),
    };

    /// <summary>
    /// Best-effort lookup. Returns "" when the driver name doesn't match
    /// any known vendor — most third-party DLP / file-sync / backup
    /// drivers fall here, which is fine: the minifilter still appears in
    /// the I/O stack panel with vendor "(unknown)".
    /// </summary>
    public static string LookupProduct(string driverName)
    {
        if (string.IsNullOrEmpty(driverName)) return string.Empty;
        foreach (var (needle, product, _) in _map)
        {
            if (driverName.Contains(needle, StringComparison.OrdinalIgnoreCase))
                return product;
        }
        return string.Empty;
    }

    /// <summary>
    /// Returns the set of vendors whose exclusion commands we should
    /// emit, based on which minifilters were detected. Always includes
    /// Defender + Generic — Defender because it's universal, Generic
    /// because the user may have an AV we didn't recognise.
    /// </summary>
    public static IReadOnlySet<VendorKey> ActiveVendors(
        IEnumerable<MinifilterInfo> minifilters)
    {
        var result = new HashSet<VendorKey> { VendorKey.Defender, VendorKey.Generic };
        foreach (var m in minifilters)
        {
            foreach (var (needle, _, key) in _map)
            {
                if (key is not null &&
                    m.DriverName.Contains(needle, StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(key.Value);
                }
            }
        }
        return result;
    }
}
