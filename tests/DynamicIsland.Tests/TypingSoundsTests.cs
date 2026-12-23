using System.IO;
using System.Text.Json;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class TypingSoundsTests
{
    [Theory]
    [InlineData(0x41u, TypingKeyKind.Key)]       // A
    [InlineData(0x35u, TypingKeyKind.Key)]       // 5
    [InlineData(0x09u, TypingKeyKind.Key)]       // Tab
    [InlineData(0xBAu, TypingKeyKind.Key)]       // ;
    [InlineData(0x20u, TypingKeyKind.Space)]     // Space
    [InlineData(0x0Du, TypingKeyKind.Enter)]     // Enter
    [InlineData(0x08u, TypingKeyKind.Backspace)] // Backspace
    [InlineData(0x2Eu, TypingKeyKind.Backspace)] // Delete
    [InlineData(0x10u, TypingKeyKind.Ignored)]   // Shift
    [InlineData(0x11u, TypingKeyKind.Ignored)]   // Ctrl
    [InlineData(0x12u, TypingKeyKind.Ignored)]   // Alt
    [InlineData(0x5Bu, TypingKeyKind.Ignored)]   // LWin
    [InlineData(0x70u, TypingKeyKind.Ignored)]   // F1
    [InlineData(0x1Bu, TypingKeyKind.Ignored)]   // Escape
    public void ClassifyKey_MapsKeysCorrectly(uint vk, TypingKeyKind expected)
    {
        Assert.Equal(expected, TypingSoundService.ClassifyKey(vk));
    }

    [Theory]
    [InlineData("mechanical")]
    [InlineData("typewriter")]
    [InlineData("lefleur")]
    [InlineData("larcorp")]
    public void BuildPack_ProducesValidNormalizedSamples(string packId)
    {
        var pack = TypingSoundService.BuildPack(packId);
        Assert.Equal(packId, pack.Id);

        foreach (var buf in new[] { pack.Key, pack.Space, pack.Enter, pack.Backspace })
        {
            Assert.NotEmpty(buf);
            float peak = 0f;
            foreach (float s in buf)
            {
                Assert.True(float.IsFinite(s));
                float a = Math.Abs(s);
                if (a > peak) peak = a;
            }
            Assert.InRange(peak, 0.1f, 0.95f);
        }

        if (packId == "typewriter")
            Assert.True(pack.Enter.Length > pack.Key.Length * 3, "Typewriter Enter should include a carriage bell tail.");
    }

    [Fact]
    public void BuildPack_CustomFallsBackCleanlyWhenFolderEmptyOrMissing()
    {
        var missing = Path.Combine(Path.GetTempPath(), "lfi-missing-keysounds-" + Guid.NewGuid().ToString("N"));
        var pack = TypingSoundService.BuildPack("custom", missing);
        Assert.Equal("custom", pack.Id);
        Assert.NotEmpty(pack.Key);
        Assert.NotEmpty(pack.Space);
        Assert.NotEmpty(pack.Enter);
        Assert.NotEmpty(pack.Backspace);
    }

    [Fact]
    public void ShouldMute_RespectsToggleGamesCallsAndPasswords()
    {
        Assert.True(TypingSoundService.ShouldMute(false, true, false, true, false, false));
        Assert.False(TypingSoundService.ShouldMute(true, true, false, true, false, false));
        Assert.True(TypingSoundService.ShouldMute(true, true, true, true, false, false));
        Assert.False(TypingSoundService.ShouldMute(true, false, true, true, false, false));
        Assert.True(TypingSoundService.ShouldMute(true, true, false, true, true, false));
        Assert.False(TypingSoundService.ShouldMute(true, true, false, false, true, false));
        Assert.True(TypingSoundService.ShouldMute(true, false, false, false, false, true));
    }

    [Fact]
    public void Settings_TypingSoundFieldsRoundTrip()
    {
        var s = new Settings();
        Assert.False(s.TypingSounds);
        Assert.Equal("mechanical", s.TypingSoundPack);
        Assert.Equal(35, s.TypingSoundVolume);
        Assert.True(s.TypingSoundPitchJitter);
        Assert.True(s.TypingSoundMuteInGames);
        Assert.True(s.TypingSoundMuteInCalls);

        s.TypingSounds = true;
        s.TypingSoundPack = "larcorp";
        s.TypingSoundVolume = 52;
        s.TypingSoundPitchJitter = false;
        s.TypingSoundMuteInGames = false;
        s.TypingSoundMuteInCalls = true;

        var json = JsonSerializer.Serialize(s);
        var loaded = JsonSerializer.Deserialize<Settings>(json)!;
        Assert.True(loaded.TypingSounds);
        Assert.Equal("larcorp", loaded.TypingSoundPack);
        Assert.Equal(52, loaded.TypingSoundVolume);
        Assert.False(loaded.TypingSoundPitchJitter);
        Assert.False(loaded.TypingSoundMuteInGames);
        Assert.True(loaded.TypingSoundMuteInCalls);
    }
}
