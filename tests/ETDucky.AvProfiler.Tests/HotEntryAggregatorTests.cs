using ETDucky.AvProfiler.Models;
using ETDucky.AvProfiler.Services;
using Xunit;

namespace ETDucky.AvProfiler.Tests;

public class HotEntryAggregatorTests
{
    private static readonly BaselineProbe.Result Baseline = new(CreateMicroseconds: 100, ReadMicroseconds: 10, WriteMicroseconds: 20, DeleteMicroseconds: 40);

    private static IrpLatencyEvent Ev(string process, string path, long micros, FileOp op = FileOp.Read)
        => new(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), 1, process, op, path, micros, 0);

    [Fact]
    public void No_events_give_no_rows()
        => Assert.Empty(HotEntryAggregator.ByProcess([], Baseline));

    [Fact]
    public void Rows_carry_count_total_integer_mean_and_p95_per_key()
    {
        var row = Assert.Single(HotEntryAggregator.ByProcess(
            [Ev("a.exe", "f", 10), Ev("a.exe", "f", 20), Ev("a.exe", "f", 45)], Baseline));
        Assert.Equal("a.exe", row.Key);
        Assert.Equal(3, row.EventCount);
        Assert.Equal(75, row.TotalLatencyMicroseconds);
        Assert.Equal(25, row.MeanLatencyMicroseconds);
        Assert.Equal(45, row.P95LatencyMicroseconds);
        Assert.Equal(2.5, row.BaselineMultiplier);
    }

    [Fact]
    public void P95_is_the_nearest_rank_value_of_the_sorted_durations()
    {
        // 20 values: rank ceil(0.95 * 20) = 19, the second largest.
        var twenty = Enumerable.Range(1, 20).Reverse().Select(i => Ev("a.exe", "f", i * 10)).ToList();
        Assert.Equal(190, Assert.Single(HotEntryAggregator.ByProcess(twenty, Baseline)).P95LatencyMicroseconds);
        // 21 values: rank ceil(19.95) = 20.
        twenty.Add(Ev("a.exe", "f", 5));
        Assert.Equal(190, Assert.Single(HotEntryAggregator.ByProcess(twenty, Baseline)).P95LatencyMicroseconds);
        Assert.Equal(7, Assert.Single(HotEntryAggregator.ByProcess([Ev("a.exe", "f", 7)], Baseline)).P95LatencyMicroseconds);
    }

    [Theory]
    [InlineData(FileOp.Create, 2.0)]
    [InlineData(FileOp.Read, 20.0)]
    [InlineData(FileOp.Write, 10.0)]
    [InlineData(FileOp.Cleanup, 5.0)]
    [InlineData(FileOp.Close, 5.0)]
    [InlineData(FileOp.Other, 20.0)]
    public void Multiplier_compares_the_mean_with_the_baseline_for_that_operation(FileOp op, double expected)
        => Assert.Equal(expected, Assert.Single(HotEntryAggregator.ByProcess([Ev("a.exe", "f", 200, op)], Baseline)).BaselineMultiplier);

    [Fact]
    public void Multiplier_uses_the_average_baseline_of_a_mixed_group()
    {
        // mean 60; expected (100 + 20) / 2 = 60.
        var row = Assert.Single(HotEntryAggregator.ByProcess(
            [Ev("a.exe", "f", 100, FileOp.Create), Ev("a.exe", "f", 20, FileOp.Write)], Baseline));
        Assert.Equal(1.0, row.BaselineMultiplier);
    }

    [Fact]
    public void Multiplier_is_zero_when_the_baseline_is_zero()
        => Assert.Equal(0, Assert.Single(HotEntryAggregator.ByProcess([Ev("a.exe", "f", 50)], new BaselineProbe.Result(0, 0, 0, 0))).BaselineMultiplier);

    [Fact]
    public void Rows_are_ordered_by_total_latency_and_cut_at_top_n()
    {
        List<IrpLatencyEvent> events = [Ev("small.exe", "f", 1), Ev("big.exe", "f", 50), Ev("big.exe", "f", 50), Ev("mid.exe", "f", 60)];
        Assert.Equal(["big.exe", "mid.exe", "small.exe"], HotEntryAggregator.ByProcess(events, Baseline).Select(r => r.Key));
        Assert.Equal(["big.exe", "mid.exe"], HotEntryAggregator.ByProcess(events, Baseline, topN: 2).Select(r => r.Key));
    }

    [Fact]
    public void Top_n_defaults_to_25()
    {
        var events = Enumerable.Range(0, 30).Select(i => Ev($"p{i}.exe", $"f{i}.e{i}", 100 - i)).ToList();
        Assert.Equal(25, HotEntryAggregator.ByProcess(events, Baseline).Count);
        Assert.Equal(25, HotEntryAggregator.ByExtension(events, Baseline).Count);
        Assert.Equal(25, HotEntryAggregator.ByPath(events, Baseline).Count);
    }

    [Fact]
    public void Events_with_an_empty_key_are_left_out()
        => Assert.Equal(["a.exe"], HotEntryAggregator.ByProcess([Ev("", "f", 500), Ev("a.exe", "f", 1)], Baseline).Select(r => r.Key));

    [Fact]
    public void By_extension_groups_on_the_lower_cased_extension()
    {
        var rows = HotEntryAggregator.ByExtension(
            [Ev("a.exe", "one.TXT", 5), Ev("b.exe", "two.txt", 5), Ev("a.exe", "noext", 3)], Baseline);
        Assert.Equal([".txt", "(no extension)"], rows.Select(r => r.Key));
        Assert.Equal(2, rows[0].EventCount);
    }

    [Fact]
    public void By_path_groups_on_the_directory_and_a_bare_file_name_is_its_own_key()
    {
        var rows = HotEntryAggregator.ByPath(
            [Ev("a.exe", "one.txt", 5), Ev("b.exe", "one.txt", 5), Ev("a.exe", "two.txt", 3)], Baseline);
        Assert.Equal(["one.txt", "two.txt"], rows.Select(r => r.Key));
    }
}
