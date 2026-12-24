using DynamicIsland.Services;
using DynamicIsland.Views;
using Xunit;

namespace DynamicIsland.Tests;

public class WidgetSystemTests
{
    [Theory]
    [InlineData("Progman", true)]
    [InlineData("WorkerW", true)]
    [InlineData("Shell_TrayWnd", true)]
    [InlineData("Shell_SecondaryTrayWnd", true)]
    [InlineData("Windows.UI.Core.CoreWindow", true)]
    [InlineData("XamlExplorerHostIslandWindow", true)]
    [InlineData("Windows.UI.Input.InputSite.WindowClass", true)]
    [InlineData("IME", true)]
    [InlineData("MSCTFIME UI", true)]
    [InlineData("Chrome_WidgetWin_1", false)]
    [InlineData("Notepad", false)]
    public void IsNonOccludingClass_FiltersShellAndUwpHosts(string cls, bool expected)
        => Assert.Equal(expected, WidgetPause.IsNonOccludingClass(cls));

    [Fact]
    public void IsTransparentWindow_IgnoresClickThroughAndNearInvisibleLayeredWindows()
    {
        Assert.True(WidgetPause.IsTransparentWindow(exStyle: 0x20, hasAlpha: false, alpha: 255));
        Assert.True(WidgetPause.IsTransparentWindow(exStyle: 0x80000, hasAlpha: true, alpha: 0));
        Assert.True(WidgetPause.IsTransparentWindow(exStyle: 0x80000, hasAlpha: true, alpha: 10));
        Assert.False(WidgetPause.IsTransparentWindow(exStyle: 0x80000, hasAlpha: true, alpha: 200));
        Assert.False(WidgetPause.IsTransparentWindow(exStyle: 0, hasAlpha: false, alpha: 0));
    }

    [Fact]
    public void WidgetSchedule_DirtyEntryUpdatesImmediatelyEvenWhenPaused()
    {
        var cleanup = new WidgetCleanup();
        var calls = 0;
        var entry = new WidgetSchedule.Entry(
            "music",
            () => calls++,
            TimeSpan.FromSeconds(1),
            WidgetSchedule.TopicsFor("music"),
            cleanup);

        var t0 = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(entry.Matches("media"));
        Assert.True(entry.Matches("AUDIO"));
        Assert.False(entry.Matches("weather"));

        // Initially dirty: must run even while paused so event-driven state is never stale.
        Assert.True(entry.IsDue(t0, paused: true));
        entry.Update();
        entry.MarkUpdated(t0);
        Assert.Equal(1, calls);
        Assert.False(entry.Dirty);

        // Not dirty and paused: must not poll.
        Assert.False(entry.IsDue(t0.AddSeconds(10), paused: true));

        // Not dirty and visible: polls once interval elapsed.
        Assert.False(entry.IsDue(t0.AddMilliseconds(500), paused: false));
        Assert.True(entry.IsDue(t0.AddSeconds(1), paused: false));

        // Invalidated while paused: runs immediately again.
        entry.Invalidate();
        Assert.True(entry.IsDue(t0.AddMilliseconds(100), paused: true));
    }

    [Fact]
    public void WidgetSchedule_UsesExpectedIntervalsPerWidgetKind()
    {
        Assert.Equal(Timeout.InfiniteTimeSpan, WidgetSchedule.IntervalFor("calc"));
        Assert.Equal(Timeout.InfiniteTimeSpan, WidgetSchedule.IntervalFor("water"));
        Assert.Equal(Timeout.InfiniteTimeSpan, WidgetSchedule.IntervalFor("todo"));
        Assert.Equal(TimeSpan.FromSeconds(1), WidgetSchedule.IntervalFor("music"));
        Assert.Equal(TimeSpan.FromSeconds(1), WidgetSchedule.IntervalFor("clock"));
        Assert.Equal(TimeSpan.FromSeconds(2), WidgetSchedule.IntervalFor("system"));
        Assert.Equal(TimeSpan.FromSeconds(5), WidgetSchedule.IntervalFor("top"));
        Assert.Equal(TimeSpan.FromSeconds(15), WidgetSchedule.IntervalFor("disk"));
        Assert.Equal(TimeSpan.FromSeconds(30), WidgetSchedule.IntervalFor("sun"));
    }

    [Fact]
    public void WidgetCleanup_DisposesOnceInLifoOrderAndSwallowsExceptions()
    {
        var order = new List<int>();
        var cleanup = new WidgetCleanup();
        cleanup.Add(() => order.Add(1));
        cleanup.Add(() => throw new InvalidOperationException("boom"));
        cleanup.Add(() => order.Add(3));

        cleanup.Dispose();
        cleanup.Dispose();

        Assert.True(cleanup.IsDisposed);
        Assert.Equal([3, 1], order);

        // Adding after Dispose runs immediately.
        cleanup.Add(() => order.Add(9));
        Assert.Equal([3, 1, 9], order);
    }

    [Fact]
    public void MusicViews_HonorPausedFlag_OnStaThread()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var record = new MusicRecordView();
                record.SetPlaying(true);
                Assert.False(record.Paused);
                record.Paused = true;
                Assert.True(record.Paused);
                record.SetProgress(0.45);
                record.Paused = false;
                Assert.False(record.Paused);

                var bars = new MusicBarsView(8);
                bars.SetPlaying(true);
                Assert.False(bars.Paused);
                bars.Paused = true;
                Assert.True(bars.Paused);
                bars.Paused = false;
                Assert.False(bars.Paused);
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Exception("STA MusicViews pause test failed", failure);
    }
}
