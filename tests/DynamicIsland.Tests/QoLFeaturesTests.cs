using System.Text.Json;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class QoLFeaturesTests
{
    [Fact]
    public void CaffeineService_TracksRemainingExpiryAndRestoresState()
    {
        var states = new List<bool>();
        using var c = new CaffeineService(states.Add);
        var t0 = new DateTimeOffset(2026, 12, 24, 1, 0, 0, TimeSpan.Zero);

        c.Start(30, t0);
        Assert.True(c.Active);
        Assert.Equal([true], states);
        Assert.Equal(TimeSpan.FromMinutes(20), c.Remaining(t0.AddMinutes(10)));
        Assert.Equal("20:00", CaffeineService.FormatRemaining(c.Remaining(t0.AddMinutes(10))));
        Assert.InRange(c.Progress(t0.AddMinutes(15)), 0.49, 0.51);

        Assert.False(c.Tick(t0.AddMinutes(29)));
        Assert.True(c.Tick(t0.AddMinutes(30)));
        Assert.False(c.Active);
        Assert.Equal([true, false], states);

        c.Start(0, t0);
        Assert.Null(c.Remaining(t0.AddHours(10)));
        Assert.Equal("∞", CaffeineService.FormatRemaining(c.Remaining(t0)));
        Assert.False(c.Tick(t0.AddDays(3)));
        c.Stop();
        Assert.False(c.Active);
        Assert.Equal([true, false, true, false], states);
    }

    [Theory]
    [InlineData("pad")]
    [InlineData("chimes")]
    [InlineData("rain")]
    [InlineData("fire")]
    [InlineData("ocean")]
    [InlineData("wind")]
    [InlineData("cafe")]
    public void AmbientMixer_ProducesFiniteBoundedSamplesForEveryChannel(string channelId)
    {
        var provider = AmbientMixerService.CreateTestProvider(channelId, levelPercent: 80, masterPercent: 80);
        // Chimes trigger after an initial pause of ~0.5 s; read enough frames to hear a note.
        var buf = new float[channelId == "chimes" ? 48000 : 8192];
        int read = provider.Read(buf);
        Assert.Equal(buf.Length, read);

        float peak = 0f;
        foreach (float s in buf)
        {
            Assert.True(float.IsFinite(s));
            float a = Math.Abs(s);
            if (a > peak) peak = a;
        }
        Assert.InRange(peak, 0.001f, 0.95f);
    }

    [Fact]
    public void AmbientMixer_CountsAndImportsCustomFilesCleanly()
    {
        var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lfi-amb-" + Guid.NewGuid().ToString("N"));
        try
        {
            System.IO.Directory.CreateDirectory(tmp);
            Assert.Equal((0, 5), AmbientMixerService.CountDownloaded(tmp));

            var src = System.IO.Path.Combine(tmp, "my-loop.wav");
            System.IO.File.WriteAllBytes(src, [1, 2, 3, 4]);
            var imported = AmbientMixerService.ImportCustomFile(src, tmp);
            Assert.NotNull(imported);
            Assert.True(System.IO.File.Exists(imported));
            Assert.True(AmbientMixerService.HasLocalFile("custom", tmp));
        }
        finally
        {
            try { System.IO.Directory.Delete(tmp, true); } catch { }
        }
    }

    [Fact]
    public void AmbientMixer_OutputsSilenceWhenAllChannelsZero()
    {
        var provider = AmbientMixerService.CreateTestProvider("rain", levelPercent: 0, masterPercent: 80);
        var buf = new float[512];
        Array.Fill(buf, 1f);
        provider.Read(buf);
        Assert.All(buf, s => Assert.Equal(0f, s));
    }

    [Fact]
    public void FormatCameraApps_DeduplicatesAndJoinsCleanly()
    {
        Assert.Equal("", MainWindow.FormatCameraApps([]));
        Assert.Equal("Discord", MainWindow.FormatCameraApps(["Discord"]));
        Assert.Equal("Zoom, chrome", MainWindow.FormatCameraApps(["Zoom", "chrome", "Chrome", " "]));
        Assert.Equal("Windows Camera", CameraActivityMonitor.MapFriendlyName("WindowsCamera"));
        Assert.Equal("OBS Studio", CameraActivityMonitor.MapFriendlyName("obs64"));
    }

    [Fact]
    public void Settings_QoLFieldsRoundTrip()
    {
        var s = new Settings();
        Assert.Equal(60, s.CaffeineDefaultMinutes);
        Assert.Equal(40, s.AmbientMasterVolume);
        Assert.True(s.ShowCameraSideDot);

        s.CaffeineDefaultMinutes = 180;
        s.AmbientMasterVolume = 62;
        s.AmbientLevels = new Dictionary<string, int> { ["rain"] = 70, ["fire"] = 45 };
        s.ShowCameraSideDot = false;

        var loaded = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(s))!;
        Assert.Equal(180, loaded.CaffeineDefaultMinutes);
        Assert.Equal(62, loaded.AmbientMasterVolume);
        Assert.Equal(70, loaded.AmbientLevels["rain"]);
        Assert.Equal(45, loaded.AmbientLevels["fire"]);
        Assert.False(loaded.ShowCameraSideDot);
    }
}
