using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class MonitorAndAlertsTests
{
    [Theory]
    [InlineData(0, 0, 100, 0)]
    [InlineData(50, 0, 100, 50)]
    [InlineData(100, 0, 100, 100)]
    [InlineData(50, 20, 80, 50)]
    [InlineData(150, 0, 100, 100)]
    [InlineData(-10, 0, 100, 0)]
    public void PercentToRaw_MapsAndClampsProperly(int pct, uint min, uint max, uint expected)
    {
        Assert.Equal(expected, MonitorBrightnessService.PercentToRaw(pct, min, max));
    }

    [Fact]
    public void ResourceAlertService_AlertsTempsAndRam99OnlyWithCooldownAndHysteresis()
    {
        var svc = new ResourceAlertService();
        var t0 = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);

        // Normal temps and 98% RAM stay completely silent
        Assert.Empty(svc.Evaluate(cpuTemp: 72, gpuTemp: 78, ramPercent: 98, t0));

        // 86°C CPU + 99% RAM trigger outside-island alerts
        var a1 = svc.Evaluate(cpuTemp: 86, gpuTemp: 70, ramPercent: 99, t0.AddSeconds(10));
        Assert.Equal(2, a1.Count);
        Assert.Contains(a1, x => x.Kind == "cpu" && x.ColorHex == "#FF9F0A" && x.Sub == "86°C");
        Assert.Contains(a1, x => x.Kind == "ram" && x.ColorHex == "#FF453A" && x.Sub == "99%");

        // Same warning inside cooldown stays silent
        Assert.Empty(svc.Evaluate(cpuTemp: 87, gpuTemp: 70, ramPercent: 99, t0.AddSeconds(30)));

        // Escalation to critical (>= 95°C) fires immediately
        var esc = svc.Evaluate(cpuTemp: 96, gpuTemp: 70, ramPercent: 99, t0.AddSeconds(35));
        Assert.Single(esc);
        Assert.Equal("cpu", esc[0].Kind);
        Assert.Equal("#FF453A", esc[0].ColorHex);

        // After cooling below hysteresis (<80°C) and RAM (<95%), alerts re-arm
        Assert.Empty(svc.Evaluate(cpuTemp: 75, gpuTemp: 70, ramPercent: 90, t0.AddSeconds(40)));
        var rearmed = svc.Evaluate(cpuTemp: 85, gpuTemp: 88, ramPercent: 99, t0.AddSeconds(45));
        Assert.Equal(3, rearmed.Count);
    }

    [Fact]
    public void Settings_ResourceAlertsEnabledDefaultsTrueAndIsShareable()
    {
        var s = new Settings();
        Assert.True(s.ResourceAlertsEnabled);
        Assert.Contains(nameof(Settings.ResourceAlertsEnabled), Settings.ShareableConfigKeys);
    }
}
