using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using DynamicIsland.Services;
using DynamicIsland.Views;
using Xunit;

namespace DynamicIsland.Tests;

public class V234Tests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DynamicIsland.csproj")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    [Fact]
    public void Settings_HaveV234DefaultsAndRoundTrip()
    {
        var defaults = new Settings();
        Assert.Equal(80, defaults.InvulnerableOpacity);
        Assert.Equal("player", defaults.VolumeSliderMode);

        const string json = """
        {
          "InvulnerableOpacity": 45,
          "VolumeSliderMode": "master"
        }
        """;
        var loaded = JsonSerializer.Deserialize<Settings>(json)!;
        Assert.Equal(45, loaded.InvulnerableOpacity);
        Assert.Equal("master", loaded.VolumeSliderMode);
    }

    [Fact]
    public void FavoritesRouting_MapsAllWebSourcesToInternalLfiPlayers()
    {
        string[] services =
        [
            "Яндекс Музыка",
            "VK Музыка",
            "YouTube Music",
            "YouTube",
            "Spotify",
            "SoundCloud",
            "Deezer",
            "Apple Music",
        ];

        foreach (var name in services)
        {
            var source = MusicSources.Named(name);
            Assert.NotNull(source);
            var player = MusicPlayers.ByName(source!.Name);
            Assert.NotNull(player);
            Assert.True(player!.IsSite);
            var url = MusicPlayers.AddressFor(player, "Miyagi — Minor".Replace(" — ", " "));
            Assert.StartsWith("https://", url, StringComparison.Ordinal);
        }

        Assert.Null(MusicPlayers.ByName("AIMP"));
    }

    [Fact]
    public void AbsolutePlayerPaths_ResolveAcrossAudioMatchPrettyNameClockAndMusicSources()
    {
        const string yandexPath = @"C:\Users\Test\AppData\Local\Programs\YandexMusic\Яндекс Музыка.exe";
        const string aimpPath = @"C:\Program Files (x86)\AIMP\AIMP.exe";
        const string yandexBrowserPath = @"C:\Users\Test\AppData\Local\Yandex\YandexBrowser\Application\browser.exe";

        Assert.Equal(100, AudioMatch.Score(yandexPath, "Яндекс Музыка", null, yandexPath));
        Assert.Equal(100, AudioMatch.Score(aimpPath, "AIMP", null, aimpPath));
        Assert.Equal(90, AudioMatch.Score(aimpPath, "AIMP", null));
        Assert.Equal(90, AudioMatch.Score("AIMP.exe", "AIMP", null, aimpPath));
        Assert.Equal(90, AudioMatch.Score(yandexBrowserPath, "browser", null));

        Assert.Equal("AIMP", MediaService.PrettyAppName(aimpPath));
        Assert.Equal(Loc.T("Яндекс Музыка"), MediaService.PrettyAppName(yandexPath));
        Assert.Equal(Loc.T("Яндекс Браузер"), MediaService.PrettyAppName(yandexBrowserPath));
        Assert.Equal("Foobar2000", MediaService.PrettyAppName(@"D:\Portable\foobar2000\foobar2000.exe"));

        Assert.Equal(500, PlaybackClock.SourceLeadMs(yandexBrowserPath));
        Assert.Equal(500, PlaybackClock.SourceLeadMs(@"C:\Program Files\Google\Chrome\Application\chrome.exe"));
        Assert.Equal(0, PlaybackClock.SourceLeadMs(aimpPath));

        Assert.Equal("Яндекс Музыка", MusicSources.Find(yandexPath)?.Name);
    }

    [Fact]
    public void AtollPlayer_AndAimpTrack_PreserveAndClampVolume()
    {
        var player = new AtollPlayer();
        Assert.Equal(1.0, player.Volume, 3);
        player.Volume = 0.42;
        Assert.Equal(0.42, player.Volume, 3);
        player.Volume = 2.5;
        Assert.Equal(1.0, player.Volume, 3);
        player.Volume = -1.0;
        Assert.Equal(0.0, player.Volume, 3);

        var aimp = new AimpTrack(true, "Title", "Artist", "Album", @"D:\Music\Track.mp3",
            TimeSpan.FromMinutes(3), TimeSpan.FromSeconds(10), DateTimeOffset.Now, true, false, false, null, Volume: 73);
        Assert.Equal(73, aimp.Volume);
    }

    [Fact]
    public void WebScriptsAndUiControls_IncludeV234Features()
    {
        var root = RepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "MainWindow.xaml"));
        Assert.Contains("x:Name=\"LocalLikeButton\"", xaml);
        Assert.Contains("x:Name=\"LikedScroll\"", xaml);
        Assert.Contains("ThinScrollViewer", xaml);
        Assert.Contains("x:Name=\"InvulnerableOpacityHost\"", xaml);
        Assert.Contains("x:Name=\"VolumeModeHost\"", xaml);
        Assert.Contains("MouseLeftButtonUp=\"VolumeMode_Click\"", xaml);

        var appXaml = File.ReadAllText(Path.Combine(root, "App.xaml"));
        Assert.Contains("x:Key=\"ThinScrollBar\"", appXaml);
        Assert.Contains("x:Key=\"ThinScrollViewer\"", appXaml);

        var controlsJs = File.ReadAllText(Path.Combine(root, "Assets", "music-extras", "controls.js"));
        Assert.Contains("getVolume:", controlsJs);
        Assert.Contains("setVolume:", controlsJs);
        Assert.Contains("volume: readSiteVolume(site)", controlsJs);

        var vkJs = File.ReadAllText(Path.Combine(root, "Assets", "music-extras", "vk.js"));
        Assert.Contains("getVolume:", vkJs);
        Assert.Contains("setVolume:", vkJs);
    }

    [Fact]
    public void KaraokeView_AndSideToast_SupportLowOverheadAndCustomInvulnerableOpacity_OnStaThread()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var karaoke = new KaraokeView { LowOverhead = true, Tint = Colors.Teal };
                karaoke.SetLine("Test karaoke line — smooth under CS2 load", TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));
                karaoke.Sync(TimeSpan.FromSeconds(2.5), playing: true);
                karaoke.Measure(new Size(640, 40));
                Assert.True(karaoke.DesiredSize.Width > 0);
                Assert.Equal(20, karaoke.DesiredSize.Height);

                var toast = new SideToast();
                toast.SetInvulnerable(true, 0.45);
                toast.Show(new Rect(100, 10, 200, 36), "\uE8F4", Brushes.MediumSlateBlue, "Ghost", "45%", null, 1000);
                toast.SetInvulnerable(false, 0.45);
                toast.Hide(animate: false);
                toast.Close();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Exception("STA Karaoke/SideToast v2.3.4 test failed", failure);
    }

    [Fact]
    public void FindLocalTrackMatch_FindsTracksInAimpPlaylistAndMusicFolder()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "lfi-aimp-test-" + Guid.NewGuid());
        var plsDir = Path.Combine(tmp, "pls");
        var musicDir = Path.Combine(tmp, "music");
        Directory.CreateDirectory(plsDir);
        Directory.CreateDirectory(musicDir);
        try
        {
            var songA = Path.Combine(musicDir, "Noize MC - Выход в город.mp3");
            var songB = Path.Combine(tmp, "Miyagi - Minor.flac");
            File.WriteAllBytes(songA, [1, 2, 3]);
            File.WriteAllBytes(songB, [1, 2, 3]);

            var plsFile = Path.Combine(plsDir, "Default.aimppl4");
            File.WriteAllText(plsFile, $"{songB}|Miyagi|Minor|180000\n", System.Text.Encoding.Unicode);

            Assert.Equal(songB, MusicPlayers.FindLocalTrackMatch("Miyagi — Minor", plsDir, musicDir));
            Assert.Equal(songA, MusicPlayers.FindLocalTrackMatch("Noize MC — Выход в город", plsDir, musicDir));
            Assert.Null(MusicPlayers.FindLocalTrackMatch("Nonexistent Artist — Unknown Track", plsDir, musicDir));
        }
        finally
        {
            try { Directory.Delete(tmp, recursive: true); } catch { }
        }
    }
}
