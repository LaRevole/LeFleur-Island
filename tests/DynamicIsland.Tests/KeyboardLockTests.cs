using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class KeyboardLockTests
{
    [Fact]
    public void EscapeTapUnlockTracker_UnlocksAfterFiveRapidTaps()
    {
        var tracker = new EscapeTapUnlockTracker(requiredTaps: 5, window: TimeSpan.FromSeconds(2.5));
        var t0 = new DateTimeOffset(2026, 12, 24, 14, 0, 0, TimeSpan.Zero);

        Assert.False(tracker.RecordTap(t0));
        Assert.False(tracker.RecordTap(t0.AddMilliseconds(200)));
        Assert.False(tracker.RecordTap(t0.AddMilliseconds(400)));
        Assert.False(tracker.RecordTap(t0.AddMilliseconds(600)));
        Assert.True(tracker.RecordTap(t0.AddMilliseconds(800)));
        Assert.Equal(0, tracker.TapCount);
    }

    [Fact]
    public void EscapeTapUnlockTracker_DropsExpiredTaps()
    {
        var tracker = new EscapeTapUnlockTracker(requiredTaps: 3, window: TimeSpan.FromSeconds(2));
        var t0 = new DateTimeOffset(2026, 12, 24, 14, 0, 0, TimeSpan.Zero);

        Assert.False(tracker.RecordTap(t0));
        Assert.False(tracker.RecordTap(t0.AddSeconds(1)));
        // Third tap arrives after t0 expired (>2 s), so only 2 taps remain inside the window.
        Assert.False(tracker.RecordTap(t0.AddSeconds(2.5)));
        Assert.Equal(2, tracker.TapCount);
        Assert.True(tracker.RecordTap(t0.AddSeconds(2.8)));
    }

    [Fact]
    public void KeyboardLockService_StartsUnlockedAndDisposesCleanly()
    {
        using var svc = new KeyboardLockService();
        Assert.False(svc.IsLocked);
        Assert.Equal(0, svc.BlockedKeyCount);
        svc.Unlock();
        Assert.False(svc.IsLocked);
    }
}
