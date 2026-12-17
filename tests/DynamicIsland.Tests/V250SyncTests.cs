using System.IO;
using System.Text;
using System.Text.Json;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

[Collection("settings file")]
public class V250SyncTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "atoll-v250-" + Guid.NewGuid().ToString("N"));
    private readonly string _wasFile = Settings.FilePath, _wasLog = Log.FilePath;
    private readonly bool _wasBuffered = Log.Buffered;

    public V250SyncTests()
    {
        Directory.CreateDirectory(_dir);
        Settings.FilePath = Path.Combine(_dir, "settings.json");
        Log.FilePath = Path.Combine(_dir, "log.txt");
        Log.Buffered = false;
    }

    public void Dispose()
    {
        Log.Flush();
        Log.Buffered = _wasBuffered;
        Settings.FilePath = _wasFile;
        Log.FilePath = _wasLog;
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void Settings_HasV250FieldsAndAvoidsRedundantDiskWrites()
    {
        var s = new Settings();
        Assert.False(s.ShowDataWithKaraoke);
        Assert.Equal("", s.WindowMode);
        Assert.Equal(50, s.LiquidBevel);
        Assert.Equal(50, s.LiquidBend);
        Assert.Equal(40, s.LiquidRainbow);
        Assert.Equal(100, s.LiquidFrost);

        s.ShowDataWithKaraoke = true;
        Assert.True(s.Save());
        var t1 = File.GetLastWriteTimeUtc(Settings.FilePath);
        Thread.Sleep(25);
        // Unchanged JSON must not rewrite the settings file on disk
        Assert.True(s.Save());
        var t2 = File.GetLastWriteTimeUtc(Settings.FilePath);
        Assert.Equal(t1, t2);

        var loaded = JsonSerializer.Deserialize<Settings>(File.ReadAllText(Settings.FilePath))!;
        Assert.True(loaded.ShowDataWithKaraoke);
    }

    [Fact]
    public void BufferedLog_FlushesPendingLinesOnDemand()
    {
        Log.Buffered = true;
        Log.Write("v250 buffered line 1");
        Log.Write("v250 buffered line 2");
        Log.Flush();
        var text = File.ReadAllText(Log.FilePath);
        Assert.Contains("v250 buffered line 1", text);
        Assert.Contains("v250 buffered line 2", text);
    }

    [Fact]
    public void FindTrackInAimpPlaylists_LocatesExistingTrackAndCurrentTrackIndex()
    {
        var plsDir = Path.Combine(_dir, "PLS");
        Directory.CreateDirectory(plsDir);
        var plsPath = Path.Combine(plsDir, "Main.aimppl4");
        File.WriteAllLines(plsPath,
        [
            "#ID:1",
            @"C:\Music\Track0.mp3|Artist0 - Track0",
            @"C:\Music\Track1.mp3|Artist1 - Track1",
            @"C:\Music\Track2.flac|Artist2 - Track2",
        ], Encoding.Unicode);

        var match = MusicPlayers.FindTrackInAimpPlaylists(@"C:\Music\Track2.flac", @"C:\Music\Track0.mp3", plsDir);
        Assert.NotNull(match);
        Assert.Equal(plsPath, match!.Value.PlaylistPath);
        Assert.Equal(2, match.Value.TargetIndex);
        Assert.Equal(0, match.Value.CurrentIndex);
    }

    [Fact]
    public void TrackLinks_RecognizesYandexMusicTrackUrls()
    {
        Assert.Equal(
            "https://music.yandex.ru/album/12345/track/67890",
            TrackLinks.TrackPage("https://music.yandex.ru/album/12345/track/67890?from=wave"));
        Assert.Equal(
            "https://music.yandex.ru/track/67890",
            TrackLinks.TrackPage("https://music.yandex.ru/track/67890"));
    }

    [Fact]
    public void ShouldSendSecondPrevious_OnlyWhenTrackRestartedFromElapsedPosition()
    {
        var keyA = "Artist\nSong A\n";
        var keyB = "Artist\nSong B\n";
        Assert.True(MediaService.ShouldSendSecondPrevious(keyA, keyA, TimeSpan.FromSeconds(14), TimeSpan.FromSeconds(0.4)));
        Assert.False(MediaService.ShouldSendSecondPrevious(keyA, keyB, TimeSpan.FromSeconds(14), TimeSpan.FromSeconds(0.2)));
        Assert.False(MediaService.ShouldSendSecondPrevious(keyA, keyA, TimeSpan.FromSeconds(1.0), TimeSpan.FromSeconds(0.1)));
    }

    [Fact]
    public void ShouldCloseOnForegroundChange_DetectsSwitchToExternalOrElevatedWindow()
    {
        var own = new IntPtr(100);
        var prevFg = new IntPtr(200);
        var adminFg = new IntPtr(300);

        Assert.True(MainWindow.ShouldCloseOnForegroundChange(adminFg, prevFg, own, ownsFg: false, cursorInsideIsland: false));
        Assert.False(MainWindow.ShouldCloseOnForegroundChange(adminFg, prevFg, own, ownsFg: false, cursorInsideIsland: true));
        Assert.False(MainWindow.ShouldCloseOnForegroundChange(own, prevFg, own, ownsFg: true, cursorInsideIsland: false));
        Assert.False(MainWindow.ShouldCloseOnForegroundChange(prevFg, prevFg, own, ownsFg: false, cursorInsideIsland: false));
    }
}
