using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class CpuBoostTests
{
    [Fact]
    public void ShouldResetForBoot_DetectsActualRebootWithTolerance()
    {
        var now = new DateTimeOffset(2026, 12, 24, 14, 0, 0, TimeSpan.Zero);
        long boot1 = CpuBoostService.CurrentBootEpochSeconds(now, tickCount64Ms: 3_600_000);
        long boot1Drift = CpuBoostService.CurrentBootEpochSeconds(now.AddSeconds(5), tickCount64Ms: 3_600_000);
        long boot2 = CpuBoostService.CurrentBootEpochSeconds(now.AddMinutes(10), tickCount64Ms: 60_000);

        Assert.True(CpuBoostService.ShouldResetForBoot(null, boot1, resetEnabled: true));
        Assert.False(CpuBoostService.ShouldResetForBoot(boot1, boot1Drift, resetEnabled: true));
        Assert.True(CpuBoostService.ShouldResetForBoot(boot1, boot2, resetEnabled: true));
        Assert.False(CpuBoostService.ShouldResetForBoot(boot1, boot2, resetEnabled: false));
    }

    [Fact]
    public void CompactModes_MatchExpectedWindowsPerfBoostIndices()
    {
        Assert.Equal([0, 3, 1, 2], CpuBoostService.CompactModes.Select(m => m.Index).ToArray());
        Assert.Equal("—", CpuBoostService.ModeName(null));
        Assert.NotEmpty(CpuBoostService.ModeName(0));
        Assert.NotEmpty(CpuBoostService.ModeName(1));
        Assert.NotEmpty(CpuBoostService.ModeName(2));
        Assert.NotEmpty(CpuBoostService.ModeName(3));
        Assert.NotEmpty(CpuBoostService.ModeName(4));
        Assert.NotEmpty(CpuBoostService.ModeName(5));
        Assert.NotEmpty(CpuBoostService.ModeName(6));
    }

    [Fact]
    public void Settings_ExportsResetToggle_ButNotMachineBootEpoch()
    {
        Assert.Contains(nameof(Settings.CpuBoostResetOnBoot), Settings.ShareableConfigKeys);
        Assert.DoesNotContain(nameof(Settings.CpuBoostLastBootEpoch), Settings.ShareableConfigKeys);
    }

    [Fact]
    public void Read_DoesNotThrowOnCurrentMachine()
    {
        var state = CpuBoostService.Read();
        if (state.Ac.HasValue) Assert.InRange(state.Ac.Value, 0, 6);
        if (state.Dc.HasValue) Assert.InRange(state.Dc.Value, 0, 6);
    }
}
