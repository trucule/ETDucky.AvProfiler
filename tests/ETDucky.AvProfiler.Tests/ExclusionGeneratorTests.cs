using System.Globalization;
using System.Text;
using ETDucky.AvProfiler.Models;
using ETDucky.AvProfiler.Services;
using Xunit;

namespace ETDucky.AvProfiler.Tests;

public class ExclusionGeneratorTests
{
    private static readonly HashSet<VendorKey> AllVendors =
        [VendorKey.Defender, VendorKey.CrowdStrike, VendorKey.SentinelOne, VendorKey.Sophos, VendorKey.Generic];

    private static readonly HashSet<VendorKey> DefaultVendors = [VendorKey.Defender, VendorKey.Generic];

    private static HotEntry Hot(string key, double multiplier = 5, long total = 1000, int count = 7)
        => new(key, count, total, 10, 20, multiplier);

    private static IReadOnlyList<ExclusionRecommendation> Gen(
        IReadOnlyList<HotEntry> paths, IReadOnlyList<HotEntry> processes, IReadOnlySet<VendorKey>? vendors = null)
        => ExclusionGenerator.Generate(paths, processes, vendors ?? DefaultVendors);

    [Theory]
    [InlineData("msbuild.exe")] [InlineData("devenv.exe")] [InlineData("dotnet.exe")] [InlineData("csc.exe")] [InlineData("vbc.exe")]
    [InlineData("cl.exe")] [InlineData("link.exe")] [InlineData("mt.exe")] [InlineData("rc.exe")]
    [InlineData("node.exe")] [InlineData("npm.exe")] [InlineData("yarn.exe")] [InlineData("pnpm.exe")]
    [InlineData("java.exe")] [InlineData("javac.exe")] [InlineData("mvn.cmd")] [InlineData("mvn.exe")] [InlineData("gradle.exe")] [InlineData("gradlew.cmd")]
    [InlineData("gcc.exe")] [InlineData("g++.exe")] [InlineData("clang.exe")] [InlineData("clang-cl.exe")] [InlineData("make.exe")]
    [InlineData("python.exe")] [InlineData("pip.exe")] [InlineData("ruby.exe")] [InlineData("go.exe")]
    [InlineData("rustc.exe")] [InlineData("cargo.exe")]
    [InlineData("tsc.cmd")] [InlineData("tsc.exe")] [InlineData("webpack.cmd")]
    [InlineData("git.exe")] [InlineData("git-merge-octopus.exe")]
    [InlineData("code.exe")] [InlineData("Code.exe")] [InlineData("rider64.exe")] [InlineData("idea64.exe")] [InlineData("pycharm64.exe")]
    [InlineData("ninja.exe")] [InlineData("cmake.exe")] [InlineData("bazel.exe")] [InlineData("tsc-bundled.cmd")]
    [InlineData("MSBUILD.EXE")]
    public void A_slow_development_tool_gets_a_process_exclusion(string process)
    {
        var rec = Assert.Single(Gen([], [Hot(process)]));
        Assert.Equal(process, rec.Target);
        Assert.True(rec.PreferProcess);
        Assert.Null(rec.SafetyNote);
    }

    [Theory]
    [InlineData("notepad.exe")]
    [InlineData("xmsbuild.exe")]
    [InlineData("")]
    public void Other_processes_get_no_process_exclusion(string process)
        => Assert.Empty(Gen([], [Hot(process)]));

    [Theory]
    [InlineData(2.99, 0)]
    [InlineData(3.0, 1)]
    [InlineData(3.01, 1)]
    public void Only_entries_at_three_times_baseline_or_more_are_recommended(double multiplier, int expected)
    {
        Assert.Equal(expected, Gen([], [Hot("git.exe", multiplier)]).Count);
        Assert.Equal(expected, Gen([Hot(@"D:\src", multiplier)], []).Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Blank_paths_are_skipped(string path)
        => Assert.Empty(Gen([Hot(path)], []));

    [Fact]
    public void Processes_come_before_paths_and_each_keeps_its_order_and_numbers()
    {
        var recs = Gen(
            [Hot(@"D:\src", 4, 111, 3), Hot(@"D:\slow-but-fine", 1), Hot(@"D:\out", 6, 222, 9)],
            [Hot("git.exe", 3.5, 333), Hot("notepad.exe", 50), Hot("node.exe", 2), Hot("cl.exe", 8, 444)]);
        Assert.Equal(["git.exe", "cl.exe", @"D:\src", @"D:\out"], recs.Select(r => r.Target));
        Assert.Equal([true, true, false, false], recs.Select(r => r.PreferProcess));
        Assert.Equal([333L, 444L, 111L, 222L], recs.Select(r => r.TotalLatencyMicroseconds));
        Assert.Equal([3.5, 8, 4, 6], recs.Select(r => r.BaselineMultiplier));
    }

    [Fact]
    public void The_list_stops_at_top_n_across_processes_and_paths()
    {
        HotEntry[] processes = [Hot("git.exe"), Hot("cl.exe"), Hot("node.exe")];
        HotEntry[] paths = [Hot(@"D:\a"), Hot(@"D:\b"), Hot(@"D:\c")];
        Assert.Equal(["git.exe", "cl.exe"], ExclusionGenerator.Generate(paths, processes, DefaultVendors, topN: 2).Select(r => r.Target));
        Assert.Equal(["git.exe", "cl.exe", "node.exe"], ExclusionGenerator.Generate(paths, processes, DefaultVendors, topN: 3).Select(r => r.Target));
        Assert.Equal(["git.exe", "cl.exe", "node.exe", @"D:\a"], ExclusionGenerator.Generate(paths, processes, DefaultVendors, topN: 4).Select(r => r.Target));
        Assert.Equal([@"D:\a", @"D:\b"], ExclusionGenerator.Generate(paths, [], DefaultVendors, topN: 2).Select(r => r.Target));
        Assert.Equal(6, ExclusionGenerator.Generate(paths, processes, DefaultVendors).Count);
    }

    [Fact]
    public void Top_n_defaults_to_ten()
    {
        var paths = Enumerable.Range(0, 12).Select(i => Hot($@"D:\p{i}")).ToList();
        Assert.Equal(10, ExclusionGenerator.Generate(paths, [], DefaultVendors).Count);
    }

    [Theory]
    [InlineData(@"C:\Windows\System32", "DO NOT EXCLUDE. System paths under C:\\Windows must")]
    [InlineData(@"c:\windows", "DO NOT EXCLUDE. System paths under C:\\Windows must")]
    [InlineData(@"C:\Program Files\Windows Defender", "DO NOT EXCLUDE. System paths under C:\\Program Files\\Windows must")]
    [InlineData(@"C:\ProgramData\Microsoft\Search", "DO NOT EXCLUDE. System paths under C:\\ProgramData\\Microsoft must")]
    [InlineData(@"C:\Users\me\Downloads\x", "REVIEW BEFORE APPLYING. \\Downloads is")]
    [InlineData(@"C:\Users\me\desktop", "REVIEW BEFORE APPLYING. \\Desktop is")]
    [InlineData(@"C:\Users\me\Documents\proj", "REVIEW BEFORE APPLYING. \\Documents is")]
    [InlineData(@"\Downloads", "REVIEW BEFORE APPLYING. \\Downloads is")]
    [InlineData(@"C:\Windows\Downloads", "DO NOT EXCLUDE.")]
    public void Risky_paths_carry_a_safety_note(string path, string noteStart)
        => Assert.StartsWith(noteStart, Assert.Single(Gen([Hot(path)], [])).SafetyNote, StringComparison.Ordinal);

    [Theory]
    [InlineData(@"D:\src\app")]
    [InlineData(@"D:\C:\Windows")]
    [InlineData(@"C:\Program Files\App")]
    [InlineData(@"D:\MyDownloads")]
    public void Ordinary_paths_carry_no_safety_note(string path)
        => Assert.Null(Assert.Single(Gen([Hot(path)], [])).SafetyNote);

    [Fact]
    public void Commands_are_given_only_for_the_active_vendors()
    {
        Assert.Equal(DefaultVendors.Order(), Assert.Single(Gen([Hot(@"D:\src")], [])).Commands.Keys.Order());
        Assert.Equal(DefaultVendors.Order(), Assert.Single(Gen([], [Hot("git.exe")])).Commands.Keys.Order());
        foreach (var vendor in AllVendors)
        {
            HashSet<VendorKey> only = [vendor];
            Assert.Equal([vendor], Assert.Single(Gen([Hot(@"D:\src")], [], only)).Commands.Keys);
            Assert.Equal([vendor], Assert.Single(Gen([], [Hot("git.exe")], only)).Commands.Keys);
        }
        Assert.Empty(Assert.Single(Gen([Hot(@"D:\src")], [], new HashSet<VendorKey>())).Commands);
    }

    [Fact]
    public void Recommendation_text_for_every_vendor_matches_the_snapshot()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            var recs = Gen(
                [Hot(@"D:\src\app", 4.25, 5000, 12), Hot(@"C:\Windows\Temp", 9), Hot(@"C:\Users\me\Downloads", 3)],
                [Hot("msbuild.exe", 6.75, 9000)],
                AllVendors);
            var sb = new StringBuilder();
            foreach (var r in recs)
            {
                sb.Append("== ").Append(r.Target).Append(" | process=").Append(r.PreferProcess).Append('\n')
                  .Append(r.Rationale).Append('\n').Append(r.SafetyNote ?? "(no safety note)").Append('\n');
                foreach (var (vendor, text) in r.Commands.OrderBy(c => c.Key))
                    sb.Append("-- ").Append(vendor).Append('\n').Append(text).Append('\n');
            }
            Snapshot.Match("recommendations", sb.ToString());
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
