using ETDucky.AvProfiler.Models;
using Xunit;

namespace ETDucky.AvProfiler.Tests;

public class CaptureSessionTests
{
    private static IrpLatencyEvent Ev(string path)
        => new(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), 1, "a.exe", FileOp.Read, path, 5, 0);

    [Fact]
    public void A_new_session_is_running_and_carries_its_filter_and_description()
    {
        var before = DateTime.UtcNow;
        var s = new CaptureSession("app.*", "note");
        Assert.True(s.IsRunning);
        Assert.Null(s.StoppedUtc);
        Assert.Equal("app.*", s.ProcessFilterPattern);
        Assert.Equal("note", s.Description);
        Assert.InRange(s.StartedUtc, before, DateTime.UtcNow);
        Assert.Equal(0, s.EventsCaptured);
        Assert.Null(new CaptureSession("x").Description);
    }

    [Fact]
    public void Stop_freezes_the_duration_and_a_second_stop_changes_nothing()
    {
        var s = new CaptureSession("x");
        s.Stop();
        Assert.False(s.IsRunning);
        var stopped = s.StoppedUtc;
        Assert.NotNull(stopped);
        Assert.Equal((stopped.Value - s.StartedUtc).TotalSeconds, s.DurationSeconds);
        Thread.Sleep(20);
        s.Stop();
        Assert.Equal(stopped, s.StoppedUtc);
        Assert.Equal((stopped.Value - s.StartedUtc).TotalSeconds, s.DurationSeconds);
    }

    [Fact]
    public void A_running_session_reports_time_since_start()
    {
        var s = new CaptureSession("x");
        Thread.Sleep(30);
        Assert.InRange(s.DurationSeconds, 0.02, 30);
    }

    [Fact]
    public void Events_are_counted_and_drained_once_in_order()
    {
        var s = new CaptureSession("x");
        s.Record(Ev("a")); s.Record(Ev("b"));
        Assert.Equal(2, s.EventsCaptured);
        Assert.Equal(["a", "b"], s.DrainEvents().Select(e => e.Path));
        Assert.Empty(s.DrainEvents());
        Assert.Equal(2, s.EventsCaptured);
    }
}
