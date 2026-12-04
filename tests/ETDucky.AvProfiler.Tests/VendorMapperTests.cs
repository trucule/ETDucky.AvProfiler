using ETDucky.AvProfiler.Models;
using ETDucky.AvProfiler.Services;
using Xunit;

namespace ETDucky.AvProfiler.Tests;

public class VendorMapperTests
{
    [Theory]
    [InlineData("WdFilter", "Microsoft Defender")]
    [InlineData("MpFilter", "Microsoft Defender (legacy)")]
    [InlineData("CSAgent", "CrowdStrike Falcon Sensor")]
    [InlineData("SentinelMonitor", "SentinelOne Agent")]
    [InlineData("SentinelAgent", "SentinelOne Agent")]
    [InlineData("SAVOnAccess", "Sophos Anti-Virus (on-access)")]
    [InlineData("SophosED", "Sophos Endpoint Defense")]
    [InlineData("ESETScannerFilter", "ESET Endpoint Security")]
    [InlineData("ehdrv", "ESET Endpoint Security")]
    [InlineData("tmcomm", "Trend Micro Apex One")]
    [InlineData("tmactmon", "Trend Micro Apex One")]
    [InlineData("SymEFA", "Symantec Endpoint Protection")]
    [InlineData("SymHID", "Symantec Endpoint Protection")]
    [InlineData("mfeavfk", "McAfee Endpoint Security")]
    [InlineData("mfehidk", "McAfee Endpoint Security")]
    [InlineData("bdfwfpf", "Bitdefender")]
    [InlineData("trufos", "Bitdefender (TruFos)")]
    [InlineData("klif", "Kaspersky Endpoint Security")]
    [InlineData("klflt", "Kaspersky Endpoint Security")]
    [InlineData("cbk7", "Carbon Black")]
    [InlineData("Parity", "Carbon Black Protection")]
    [InlineData("CyOptics", "Cylance (BlackBerry Protect)")]
    [InlineData("ampfilter", "Cisco Secure Endpoint")]
    [InlineData("ImmunetProtect", "Cisco Immunet / Secure Endpoint")]
    [InlineData("MsSecFlt", "Microsoft Defender for Endpoint")]
    [InlineData("CldFlt", "Windows Cloud Files (OneDrive / Files-On-Demand)")]
    [InlineData("Fvevol", "BitLocker Volume Encryption")]
    [InlineData("storqosflt", "Storage QoS")]
    [InlineData("Wof", "Windows Overlay Filter (compressed files)")]
    [InlineData("crashplan", "Code42 / CrashPlan backup agent")]
    [InlineData("VeeamFCT", "Veeam Backup")]
    public void A_known_driver_maps_to_its_product_in_any_case_and_inside_a_longer_name(string driver, string product)
    {
        Assert.Equal(product, VendorMapper.LookupProduct(driver));
        Assert.Equal(product, VendorMapper.LookupProduct(driver.ToUpperInvariant()));
        Assert.Equal(product, VendorMapper.LookupProduct("x_" + driver.ToLowerInvariant() + "_y"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("npfs")]
    [InlineData("FileInfo")]
    public void An_unknown_driver_has_no_product(string driver)
        => Assert.Equal(string.Empty, VendorMapper.LookupProduct(driver));

    private static MinifilterInfo Filter(string driver) => new(driver, 1, 328010, "");

    [Fact]
    public void Defender_and_generic_are_always_active()
        => Assert.Equal([VendorKey.Defender, VendorKey.Generic], VendorMapper.ActiveVendors([]).Order());

    [Theory]
    [InlineData("CSAgent", VendorKey.CrowdStrike)]
    [InlineData("csagent", VendorKey.CrowdStrike)]
    [InlineData("SentinelMonitor", VendorKey.SentinelOne)]
    [InlineData("SentinelAgent", VendorKey.SentinelOne)]
    [InlineData("SAVOnAccess", VendorKey.Sophos)]
    [InlineData("SophosED", VendorKey.Sophos)]
    public void A_loaded_vendor_driver_activates_that_vendor(string driver, VendorKey vendor)
        => Assert.Equal(
            new[] { VendorKey.Defender, vendor, VendorKey.Generic }.Order(),
            VendorMapper.ActiveVendors([Filter("npfs"), Filter(driver)]).Order());

    [Theory]
    [InlineData("klif")]
    [InlineData("WdFilter")]
    [InlineData("MpFilter")]
    [InlineData("MsSecFlt")]
    [InlineData("unknown")]
    public void Drivers_without_their_own_command_set_add_nothing(string driver)
        => Assert.Equal(2, VendorMapper.ActiveVendors([Filter(driver)]).Count);

    [Fact]
    public void Several_vendors_can_be_active_at_once()
        => Assert.Equal(5, VendorMapper.ActiveVendors([Filter("CSAgent"), Filter("SentinelAgent"), Filter("SophosED")]).Count);
}
