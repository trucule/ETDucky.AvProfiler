using ETDucky.AvProfiler.Models;
using ETDucky.AvProfiler.Services;
using Xunit;

namespace ETDucky.AvProfiler.Tests;

public sealed class ResultExporterTests : IDisposable
{
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private readonly string _path = Path.Combine(Path.GetTempPath(), "avprofiler-test-" + Guid.NewGuid().ToString("N") + ".json");

    public void Dispose()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }

    private static CaptureSummary Summary()
        => new(T0, 3, 4500, 0.25, "app", null,
            [new MinifilterInfo("WdFilter", 2, 328010, "Microsoft Defender")],
            [new HotEntry(@"D:\src", 3, 4500, 1500, 2000, 4.5)],
            [new HotEntry("git.exe", 3, 4500, 1500, 2000, 4.5)],
            [new HotEntry(".cs", 3, 4500, 1500, 2000, 4.5)],
            [new ExclusionRecommendation(@"D:\src", false, 4500, 4.5, "why", null, new Dictionary<VendorKey, string> { [VendorKey.Defender] = "cmd" })],
            [new IrpLatencyEvent(T0, 7, "git.exe", FileOp.Create, @"D:\src\a.cs", 1500, 0)]);

    [Fact]
    public void A_saved_report_loads_back_with_the_same_content()
    {
        ResultExporter.Save(Summary(), _path);
        var loaded = ResultExporter.Load(_path);

        Assert.NotNull(loaded);
        Assert.Equal(T0, loaded.CapturedUtc);
        Assert.Equal(3, loaded.EventsCaptured);
        Assert.Equal(4500, loaded.TotalLatencyMicroseconds);
        Assert.Equal(0.25, loaded.EstimatedAvTaxFraction);
        Assert.Equal("app", loaded.ProcessFilter);
        Assert.Null(loaded.Description);
        Assert.Equal("WdFilter", Assert.Single(loaded.Minifilters).DriverName);
        Assert.Equal(new HotEntry(@"D:\src", 3, 4500, 1500, 2000, 4.5), Assert.Single(loaded.HotPaths));
        Assert.Equal("git.exe", Assert.Single(loaded.HotProcesses).Key);
        Assert.Equal(".cs", Assert.Single(loaded.HotExtensions).Key);
        var rec = Assert.Single(loaded.Recommendations);
        Assert.Null(rec.SafetyNote);
        Assert.Equal("cmd", rec.Commands[VendorKey.Defender]);
        Assert.Equal(FileOp.Create, Assert.Single(loaded.RawEvents).Operation);
    }

    [Fact]
    public void The_file_is_indented_json_with_enum_names_and_no_nulls()
    {
        ResultExporter.Save(Summary(), _path);
        var json = File.ReadAllText(_path);
        Assert.StartsWith("{" + Environment.NewLine + "  \"SchemaVersion\": 1,", json, StringComparison.Ordinal);
        Assert.Contains("\"Operation\": \"Create\"", json, StringComparison.Ordinal);
        Assert.Contains("\"Defender\": \"cmd\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("null", json, StringComparison.Ordinal);
    }

    [Fact]
    public void A_report_from_another_schema_version_is_refused()
    {
        ResultExporter.Save(Summary(), _path);
        File.WriteAllText(_path, File.ReadAllText(_path).Replace("\"SchemaVersion\": 1", "\"SchemaVersion\": 2", StringComparison.Ordinal));
        var ex = Assert.Throws<InvalidDataException>(() => ResultExporter.Load(_path));
        Assert.Equal("Report schemaVersion 2 is not supported by this build (expected 1).", ex.Message);
    }

    [Fact]
    public void A_file_holding_json_null_loads_as_null()
    {
        File.WriteAllText(_path, "null");
        Assert.Null(ResultExporter.Load(_path));
    }
}
