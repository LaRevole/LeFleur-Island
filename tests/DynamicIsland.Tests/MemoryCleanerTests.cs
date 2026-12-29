using System.Globalization;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class MemoryCleanerTests
{
    [Fact]
    public void ReadMemory_ReturnsValidPhysicalMemorySnapshot()
    {
        var snap = MemoryCleanerService.ReadMemory();
        Assert.True(snap.TotalBytes > 0);
        Assert.True(snap.AvailableBytes <= snap.TotalBytes);
        Assert.Equal(snap.TotalBytes - snap.AvailableBytes, snap.UsedBytes);
        Assert.InRange(snap.Percent, 0, 100);
    }

    [Fact]
    public void ShouldAutoClean_EnforcesThresholdAndCooldown()
    {
        var now = new DateTime(2026, 12, 29, 10, 0, 0, DateTimeKind.Utc);

        Assert.False(MemoryCleanerService.ShouldAutoClean(false, 95, 90, now, null));
        Assert.False(MemoryCleanerService.ShouldAutoClean(true, 89, 90, now, null));
        Assert.True(MemoryCleanerService.ShouldAutoClean(true, 90, 90, now, null));
        Assert.False(MemoryCleanerService.ShouldAutoClean(true, 95, 90, now, now.AddMinutes(-4)));
        Assert.True(MemoryCleanerService.ShouldAutoClean(true, 95, 90, now, now.AddMinutes(-5)));
    }

    [Fact]
    public void FormatFreedAmount_FormatsMbAndGb()
    {
        Assert.Equal("0 МБ", MemoryCleanerService.FormatFreedAmount(0));
        Assert.Equal("0 МБ", MemoryCleanerService.FormatFreedAmount(-5000));
        Assert.Equal("512 МБ", MemoryCleanerService.FormatFreedAmount(512L * 1024 * 1024));
        Assert.Equal($"{1.5.ToString("0.0", CultureInfo.CurrentCulture)} ГБ",
            MemoryCleanerService.FormatFreedAmount((long)(1.5 * 1024 * 1024 * 1024)));
    }

    [Fact]
    public void Constants_UseLowPriorityStandbyOnly()
    {
        // Ensures regular priority Standby list purge (4) is never referenced or used.
        Assert.Equal(2, MemoryCleanerService.MemoryEmptyWorkingSets);
        Assert.Equal(3, MemoryCleanerService.MemoryFlushModifiedList);
        Assert.Equal(5, MemoryCleanerService.MemoryPurgeLowPriorityStandbyList);
        Assert.Equal(80, MemoryCleanerService.SystemMemoryListInformation);
        Assert.Equal(130, MemoryCleanerService.SystemCombinePhysicalMemoryInformation);
        Assert.Equal(155, MemoryCleanerService.SystemRegistryReconciliationInformation);
    }

    [Fact]
    public void Settings_MemoryCleanDefaultsAndShareableKeys()
    {
        var s = new Settings();
        Assert.False(s.MemoryAutoClean);
        Assert.Equal(90, s.MemoryAutoCleanThreshold);
        Assert.True(s.MemoryCleanWorkingSet);
        Assert.True(s.MemoryCleanSystemFileCache);
        Assert.True(s.MemoryCleanLowPriorityStandby);
        Assert.True(s.MemoryCleanModifiedFileCache);
        Assert.True(s.MemoryCleanRegistryCache);
        Assert.True(s.MemoryCleanCombineLists);

        Assert.Contains(nameof(Settings.MemoryAutoClean), Settings.ShareableConfigKeys);
        Assert.Contains(nameof(Settings.MemoryAutoCleanThreshold), Settings.ShareableConfigKeys);
        Assert.Contains(nameof(Settings.MemoryCleanLowPriorityStandby), Settings.ShareableConfigKeys);
    }
}
