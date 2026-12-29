using System.Drawing;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class SystemCustomizeTests
{
    [Fact]
    public void RamTrayIconService_ColorThresholdsMatchExpectedLevels()
    {
        Assert.Equal("#30D158", RamTrayIconService.GetBadgeColorHex(0));
        Assert.Equal("#30D158", RamTrayIconService.GetBadgeColorHex(69));
        Assert.Equal("#FF9F0A", RamTrayIconService.GetBadgeColorHex(70));
        Assert.Equal("#FF9F0A", RamTrayIconService.GetBadgeColorHex(89));
        Assert.Equal("#FF453A", RamTrayIconService.GetBadgeColorHex(90));
        Assert.Equal("#FF453A", RamTrayIconService.GetBadgeColorHex(99));
    }

    [Fact]
    public void RamTrayIconService_TooltipRespectsLengthLimit()
    {
        var snap = new MemoryCleanerService.MemorySnapshot(
            TotalBytes: 16UL * 1024 * 1024 * 1024,
            AvailableBytes: 8UL * 1024 * 1024 * 1024,
            UsedBytes: 8UL * 1024 * 1024 * 1024,
            Percent: 50);

        var tip = RamTrayIconService.FormatTooltip(snap);
        Assert.NotEmpty(tip);
        Assert.Contains("50%", tip);
        Assert.True(tip.Length <= 63);
    }

    [Fact]
    public void RamTrayIconService_RenderPercentIcon_ProducesValidDisposableIcon()
    {
        for (int pct = 10; pct <= 99; pct += 20)
        {
            using var icon = RamTrayIconService.RenderPercentIcon(pct, new Size(16, 16));
            Assert.Equal(16, icon.Width);
            Assert.Equal(16, icon.Height);
        }
    }

    [Fact]
    public void Settings_TrayAndSystemBlockDefaultsAndShareableKeys()
    {
        var s = new Settings();
        Assert.True(s.ShowTrayIcon);
        Assert.False(s.ShowRamTrayIcon);
        Assert.Empty(s.HiddenSystemBlocks);

        Assert.Contains(nameof(Settings.ShowTrayIcon), Settings.ShareableConfigKeys);
        Assert.Contains(nameof(Settings.ShowRamTrayIcon), Settings.ShareableConfigKeys);
        Assert.Contains(nameof(Settings.HiddenSystemBlocks), Settings.ShareableConfigKeys);
    }
}
