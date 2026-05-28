namespace ETDucky.AvProfiler.Models;

/// <summary>
/// One registered minifilter driver in the host's I/O stack. Altitude is
/// the ordering token Windows uses to stack drivers — higher numbers run
/// first (closer to the application). The AV altitude range is roughly
/// 320000–329999 (FSFilter Anti-Virus group); EDR products typically sit
/// in 321000–322000.
///
/// VendorProduct is the human-readable name we map the driver to via a
/// small static table in VendorMapper. Empty string when we don't
/// recognise the driver (third-party DLP, backup agents, file-sync
/// clients all install minifilters too and aren't AV products).
/// </summary>
public sealed record MinifilterInfo(
    string  DriverName,        // e.g. "WdFilter", "CSAgent", "SentinelMonitor"
    int     Instances,         // how many volumes it's attached to
    double  Altitude,          // I/O-stack ordering (higher = closer to app)
    string  VendorProduct      // "Microsoft Defender" / "CrowdStrike Falcon" / "" if unknown
);
