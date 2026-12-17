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
            "#-----SUMMARY-----#",
            "ID={DB0CDA7E-0A97-4C76-BC47-0B232F22C776}",
            "Name=Main",
            "#-----CONTENT-----#",
            @"-C:\Music",
            @"C:\Music\Track0.mp3|Artist0 - Track0",
            @"C:\Music\Track1.mp3|Artist1 - Track1",
            @"C:\Music\Track2.flac|Artist2 - Track2",
        ], Encoding.Unicode);

        var match = MusicPlayers.FindTrackInAimpPlaylists(@"C:\Music\Track2.flac", @"C:\Music\Track0.mp3", plsDir);
        Assert.NotNull(match);
        Assert.Equal(plsPath, match!.Value.PlaylistPath);
        Assert.Equal("{DB0CDA7E-0A97-4C76-BC47-0B232F22C776}", match.Value.PlaylistId);
        Assert.Equal("Main", match.Value.PlaylistName);
        Assert.Equal(2, match.Value.TargetIndex);
        Assert.Equal(0, match.Value.CurrentIndex);
        Assert.Equal(3, match.Value.TrackCount);
    }

    [Fact]
    public void FindTrackMatchesInAimpPlaylists_PrioritizesActiveIniPlaylist()
    {
        var plsDir = Path.Combine(_dir, "PLS_Multi");
        Directory.CreateDirectory(plsDir);
        File.WriteAllLines(Path.Combine(plsDir, "Alpha.aimppl4"),
        [
            "#-----SUMMARY-----#",
            "ID={11111111-1111-1111-1111-111111111111}",
            "Name=Alpha",
            "#-----CONTENT-----#",
            @"C:\Music\Shared.mp3|Artist - Shared",
        ], Encoding.Unicode);
        File.WriteAllLines(Path.Combine(plsDir, "Musics.aimppl4"),
        [
            "#-----SUMMARY-----#",
            "ID={22222222-2222-2222-2222-222222222222}",
            "Name=Musics",
            "#-----CONTENT-----#",
            @"C:\Music\Other.mp3|Artist - Other",
            @"C:\Music\Shared.mp3|Artist - Shared",
        ], Encoding.Unicode);
        var iniPath = Path.Combine(_dir, "AIMP.ini");
        File.WriteAllLines(iniPath,
        [
            "[Playlist.Manager]",
            "PlayingStorage={22222222-2222-2222-2222-222222222222}",
        ], Encoding.Unicode);

        var matches = MusicPlayers.FindTrackMatchesInAimpPlaylists(@"C:\Music\Shared.mp3", aimpPlaylistsDir: plsDir, aimpIniPath: iniPath);
        Assert.Equal(2, matches.Count);
        Assert.Equal("Musics", matches[0].PlaylistName);
        Assert.Equal("{22222222-2222-2222-2222-222222222222}", matches[0].PlaylistId);
        Assert.Equal(1, matches[0].TargetIndex);
        Assert.Equal(2, matches[0].TrackCount);
    }

    [Fact]
    public void TrackLinks_RecognizesYandexMusicTrackUrlsAndSearchJson()
    {
        Assert.True(TrackLinks.CanFind("Яндекс Музыка"));
        Assert.Equal(
            "https://music.yandex.ru/album/12345/track/67890",
            TrackLinks.TrackPage("https://music.yandex.ru/album/12345/track/67890?from=wave"));
        Assert.Equal(
            "https://music.yandex.ru/track/67890",
            TrackLinks.TrackPage("https://music.yandex.ru/track/67890"));

        const string yandexJson = """
        {
          "result": {
            "tracks": {
              "results": [
                { "id": 111, "title": "Other", "artists": [{"name": "Foo"}], "albums": [{"id": 222}] },
                { "id": 102806589, "title": "Shining", "artists": [{"name": "Digitalo"}], "albums": [{"id": 21877829}] }
              ]
            }
          }
        }
        """;
        Assert.Equal(
            "https://music.yandex.ru/album/21877829/track/102806589",
            TrackLinks.FirstYandexTrackUrl(yandexJson, "Digitalo Shining"));
    }

    [Fact]
    public void PreviousTrack_RewindsAtFiveOrMoreSecondsAndSkipsUnderFiveSeconds()
    {
        Assert.True(MediaService.ShouldRestartOnPrevious(TimeSpan.FromSeconds(5.0)));
        Assert.True(MediaService.ShouldRestartOnPrevious(TimeSpan.FromSeconds(14.0)));
        Assert.False(MediaService.ShouldRestartOnPrevious(TimeSpan.FromSeconds(4.9)));

        var keyA = "Artist\nSong A\n";
        var keyB = "Artist\nSong B\n";
        Assert.True(MediaService.ShouldSendSecondPrevious(keyA, keyA, TimeSpan.FromSeconds(3.2), TimeSpan.FromSeconds(0.4)));
        Assert.False(MediaService.ShouldSendSecondPrevious(keyA, keyB, TimeSpan.FromSeconds(3.2), TimeSpan.FromSeconds(0.2)));
        Assert.False(MediaService.ShouldSendSecondPrevious(keyA, keyA, TimeSpan.FromSeconds(5.5), TimeSpan.FromSeconds(0.1)));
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

    [Fact]
    public void AimpPreviousHelpers_ResolveHistoryAndWrapIndex()
    {
        var history = new List<string> { @"C:\Music\A.mp3", @"C:\Music\B.mp3", @"C:\Music\C.mp3" };
        var prev = AimpRemote.FindPreviousInHistory(history, @"C:\Music\C.mp3");
        Assert.Equal(@"C:\Music\B.mp3", prev);

        AimpRemote.CommitPreviousHistory(history, @"C:\Music\C.mp3", @"C:\Music\B.mp3");
        Assert.Equal(2, history.Count);
        Assert.Equal(@"C:\Music\A.mp3", AimpRemote.FindPreviousInHistory(history, @"C:\Music\B.mp3"));

        Assert.Equal(3, AimpRemote.ComputePreviousIndex(4, 10));
        Assert.Equal(9, AimpRemote.ComputePreviousIndex(0, 10));
        Assert.Equal(-1, AimpRemote.ComputePreviousIndex(0, 1));
    }

    [Fact]
    public void AudioFocus_YieldsWhenCurrentPausedAndFollowsNewlyPlayingSource()
    {
        Assert.True(MediaService.ShouldSwitchToPlayingCandidate(currentIsPlaying: false, candidateIsPlaying: true, stickyFocus: true));
        Assert.False(MediaService.ShouldSwitchToPlayingCandidate(currentIsPlaying: true, candidateIsPlaying: true, stickyFocus: true, candidateJustStarted: true));
        Assert.True(MediaService.ShouldSwitchToPlayingCandidate(currentIsPlaying: true, candidateIsPlaying: true, stickyFocus: false, candidateJustStarted: true));
        Assert.False(MediaService.ShouldSwitchToPlayingCandidate(currentIsPlaying: false, candidateIsPlaying: false, stickyFocus: false));

        var s = new Settings();
        Assert.True(s.MusicPlayerWave);
    }

    [Fact]
    public void CustomThemes_RegisterScenesAndWidgetThemesForLeFleurAndLaRCorp()
    {
        Assert.Contains("lefleur", DynamicIsland.Views.SeasonView.Kinds);
        Assert.Contains("larcorp", DynamicIsland.Views.SeasonView.Kinds);
        Assert.Equal("lefleur", DynamicIsland.Views.WidgetThemes.Get("lefleur").Id);
        Assert.Equal("larcorp", DynamicIsland.Views.WidgetThemes.Get("larcorp").Id);
    }
}
