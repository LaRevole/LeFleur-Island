using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using DynamicIsland.Services;
using DynamicIsland.Views;
using Xunit;

namespace DynamicIsland.Tests;

public class V233SyncTests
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
    public void ForkBrandingAndVersion_AreV233WithLeFleurIslandSlug()
    {
        Assert.Equal("LaRevole/LeFleur-Island", Updater.Repo);
        Assert.Equal("https://github.com/LaRevole/LeFleur-Island/releases/latest", Updater.ReleasesPage);

        var root = RepoRoot();
        var csproj = File.ReadAllText(Path.Combine(root, "DynamicIsland.csproj"));
        Assert.Contains("<Version>2.5.5</Version>", csproj);
        Assert.Contains("<Product>LeFleur Island</Product>", csproj);
        Assert.Contains("<AssemblyTitle>LeFleur Island</AssemblyTitle>", csproj);

        var iss = File.ReadAllText(Path.Combine(root, "installer", "DynamicIsland.iss"));
        Assert.Contains("#define AppVer \"2.5.5\"", iss);
        Assert.Contains("#define AppNum \"2.5.5\"", iss);
        Assert.Contains("https://github.com/LaRevole/LeFleur-Island", iss);
        Assert.Contains("OutputBaseFilename=LeFleur-Island-{#AppVer}-setup", iss);

        var changelog = File.ReadAllText(Path.Combine(root, "CHANGELOG.md"));
        Assert.Contains("## 2.5.5 ", changelog);
        Assert.Contains("## 2.5.4-XQ ", changelog);
        Assert.Contains("## 2.5.3.1 ", changelog);
        Assert.Contains("## 2.5.3 ", changelog);
        Assert.Contains("## 2.5.2 ", changelog);
        Assert.Contains("## 2.5.1 ", changelog);
        Assert.Contains("## 2.5.0 ", changelog);
        Assert.Contains("## 2.4.1 ", changelog);
        Assert.Contains("## 2.4.0 ", changelog);
        Assert.Contains("## 2.3.4 ", changelog);
        Assert.Contains("## 2.3.3 ", changelog);
        Assert.Single(changelog.Split('\n'), l => l.StartsWith("## 2.3.0 ", StringComparison.Ordinal));
    }

    [Fact]
    public void Settings_CoexistsWithUpstreamV23AndForkV233Fields()
    {
        var defaults = new Settings();
        Assert.True(defaults.WheelSwitchesTabs);
        Assert.True(defaults.WidgetsEnabled);

        const string json = """
        {
          "Version": 3,
          "WidgetsEnabled": false,
          "WheelSwitchesTabs": false,
          "MusicOrder": ["vk", "yandex"],
          "HiddenMusicSources": ["spotify"],
          "TranslateHotkey": "Ctrl+Alt+Y",
          "InvulnerableHotkey": "Ctrl+Alt+G",
          "MicMuteHotkey": "Ctrl+Alt+M",
          "ShowMicMuteDot": true,
          "SoundMuteHotkey": "Ctrl+Alt+U",
          "ShowSoundMuteDot": true,
          "NewYearMode": "auto",
          "Garland": "stars",
          "NewYearSnow": true,
          "NewYearSnowfall": false,
          "RemindersRingOnce": true,
          "StartRescues": 1,
          "FolderApps": ["C:\\Windows\\notepad.exe"],
          "FolderName": "MyApps",
          "WidgetEdgeOf": { "clock": "#FF85B3" }
        }
        """;
        var s = JsonSerializer.Deserialize<Settings>(json)!;
        Assert.False(s.WidgetsEnabled);
        Assert.False(s.WheelSwitchesTabs);
        Assert.Equal(["vk", "yandex"], s.MusicOrder);
        Assert.Equal(["spotify"], s.HiddenMusicSources);
        Assert.Equal("Ctrl+Alt+Y", s.TranslateHotkey);
        Assert.Equal("Ctrl+Alt+G", s.InvulnerableHotkey);
        Assert.Equal("Ctrl+Alt+M", s.MicMuteHotkey);
        Assert.Equal("Ctrl+Alt+U", s.SoundMuteHotkey);
        Assert.Equal("stars", s.Garland);
        Assert.False(s.NewYearSnowfall);
        Assert.True(s.RemindersRingOnce);
        Assert.Equal(1, s.StartRescues);
        Assert.Equal("MyApps", s.FolderName);
        Assert.Equal("#FF85B3", s.WidgetEdgeOf["clock"]);
    }

    [Fact]
    public void MainWindowXamlAndCode_PreserveForkAndUpstreamControlsWithoutConflicts()
    {
        var root = RepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "MainWindow.xaml"));

        string[] requiredForkControls =
        [
            "x:Name=\"MicMuteBadge\"",
            "x:Name=\"SoundMuteBadge\"",
            "x:Name=\"TabVoice\"",
            "x:Name=\"VoicePage\"",
            "x:Name=\"ShuffleButton\"",
            "x:Name=\"MenuWidgetsItem\"",
            "x:Name=\"OpenHoverMode\"",
            "x:Name=\"OpenClickMode\"",
            "x:Name=\"WheelTabsSwitch\"",
            "x:Name=\"TranslateHotkeyBox\"",
            "x:Name=\"InvulnerableHotkeyBox\"",
            "x:Name=\"MicMuteHotkeyBox\"",
            "x:Name=\"MicMuteDotSwitch\"",
            "x:Name=\"SoundMuteHotkeyBox\"",
            "x:Name=\"SoundMuteDotSwitch\"",
            "x:Name=\"WidgetsEnabledSwitch\"",
            "Удалить LeFleur Island",
        ];
        foreach (var item in requiredForkControls)
            Assert.Contains(item, xaml);

        string[] requiredUpstreamControls =
        [
            "x:Name=\"LookHost\"",
            "x:Name=\"NewYearHost\"",
            "x:Name=\"IslandTopHost\"",
            "x:Name=\"IslandHost\"",
            "x:Name=\"HoverDelayHost\"",
            "x:Name=\"SoundHost\"",
            "x:Name=\"WidgetsList\"",
            "x:Name=\"Garland\"",
            "x:Name=\"SnowLayer\"",
            "Tag=\"Внешний вид|",
            "Tag=\"Персонаж|",
            "Tag=\"Остров|",
            "Tag=\"Поведение|",
            "Tag=\"Уведомления|",
            "Tag=\"Действия|",
            "Tag=\"ИИ-агенты|",
            "Tag=\"Основные|",
            "Tag=\"Проверка|",
        ];
        foreach (var item in requiredUpstreamControls)
            Assert.Contains(item, xaml);

        Assert.DoesNotContain("x:Name=\"LayoutHost\"", xaml);
        Assert.DoesNotContain("x:Name=\"HoverSwitch\"", xaml);
        Assert.DoesNotContain("Telegram_Click", xaml);

        string conflictStart = new('<', 7);
        string conflictEnd = new('>', 7);
        foreach (var file in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
                     .Where(p => p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                              || p.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)
                              || p.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                     .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                              && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)))
        {
            foreach (var line in File.ReadLines(file))
            {
                Assert.False(line.StartsWith(conflictStart, StringComparison.Ordinal), $"{file} has unresolved conflict start");
                Assert.False(line.StartsWith(conflictEnd, StringComparison.Ordinal), $"{file} has unresolved conflict end");
            }
        }
    }

    [Fact]
    public void AurasAndThemes_IncludeBothLeFleurAndNewYear()
    {
        Assert.Contains(MainWindow.Auras, a => a.Id == "lefleur_bloom");
        Assert.Contains(MainWindow.Auras, a => a.Id == "larcorp");
        Assert.Contains(MainWindow.Auras, a => a.Id == "festive");
    }

    [Fact]
    public void Localization_AllLanguagesHaveForkAndUpstreamV23Keys()
    {
        var langDir = Path.Combine(RepoRoot(), "Assets", "lang");
        string[] requiredKeys =
        [
            // Fork keys
            "Удалить LeFleur Island",
            "LeFleur Island обновился до {0}",
            "Режим неуязвимости",
            "ИСТОЧНИКИ МУЗЫКИ",
            "Диктофон",
            "Перевод выделенного текста",
            "Выключение звука клавишами",
            "Переключать вкладки колесом мыши",
            // Upstream v2.3.0 keys
            "НОВЫЙ ГОД",
            "Папка",
            "Снегопад на рабочем столе",
            "Пропущено напоминание · {0}",
            "Отложить",
        ];

        int? expectedCount = null;
        foreach (var file in Directory.EnumerateFiles(langDir, "*.json"))
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            expectedCount ??= dict.Count;
            Assert.Equal(expectedCount.Value, dict.Count);
            foreach (var key in requiredKeys)
                Assert.True(dict.ContainsKey(key), $"{Path.GetFileName(file)} missing key: {key}");
        }
        Assert.True(expectedCount >= 1360);
    }

    [Fact]
    public void MediaService_AimpAndMusicPlayers_WorkTogetherCleanly()
    {
        using var aimp = new AimpRemote();
        Assert.Equal("AIMP.exe", AimpRemote.AppId);
        aimp.Poll();

        using var media = new MediaService();
        media.OwnFileGet = () => @"C:\Music\song.mp3";
        Assert.Equal(@"C:\Music\song.mp3", media.OwnFileGet());
        Assert.Equal("LeFleur Island", MediaService.PrettyAppName("DynamicIsland.exe"));
        Assert.Equal("Яндекс Браузер", MediaService.PrettyAppName("browser.exe"));

        var snap = new MediaSnapshot("Title", "Artist", "AIMP", AimpRemote.AppId, null, true, TimeSpan.Zero, DateTimeOffset.UtcNow, TimeSpan.FromMinutes(3))
        {
            Album = "Album",
            FilePath = @"C:\Music\song.mp3",
        };
        Assert.Equal(@"C:\Music\song.mp3", snap.FilePath);
        Assert.Equal("Album", snap.Album);

        Assert.Contains(MusicPlayers.All, p => p.Id == "yandex" && p.IsSite);
        Assert.Contains(MusicPlayers.All, p => p.Id == "vk" && p.IsSite);
        Assert.Contains(MusicPlayers.All, p => p.Id == "radio" && !p.IsSite);
        Assert.Contains(MusicPlayers.All, p => p.Id == "files" && !p.IsSite);
        Assert.Contains("vk.com", MusicPlayers.Hosts);
        Assert.Contains("yandex.ru", MusicPlayers.Hosts);
        Assert.Equal("VK Музыка", MusicSources.Find("vk.com")?.Name);
        Assert.Equal("Яндекс Музыка", MusicSources.Find("music.yandex.ru")?.Name);
    }

    [Fact]
    public async Task AudioWatch_VoiceRecorder_AndTrackLyrics_AreSafeHeadless()
    {
        using var audio = new AudioService();
        audio.StartMuteWatch();
        _ = audio.MicMuted;
        _ = audio.SoundMuted;

        using var rec = new VoiceRecorder();
        Assert.False(rec.IsRecording);
        Assert.False(rec.IsPaused);

        Assert.Null(TrackLyrics.ReadSynced(null));
        Assert.Null(TrackLyrics.ReadSynced("https://example.com/song.mp3"));
        Assert.Null(TrackLyrics.ReadSynced(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".mp3")));

        var lyrics = new LyricsService(Path.Combine(Path.GetTempPath(), "lfi-lyrics-" + Guid.NewGuid()));
        Assert.Null(await lyrics.GetAsync("", "", TimeSpan.Zero));
    }

    [Fact]
    public void UpstreamV23_Alarms_Jingle_AndSpringEase_WorkCleanly()
    {
        var t0 = new DateTime(2026, 12, 2, 10, 0, 0);
        var alarm = new Alarm { Time = new TimeSpan(9, 55, 0), Days = AlarmService.Everyday };
        AlarmService.Arm(alarm, t0);
        Assert.False(AlarmService.IsDue(alarm, t0)); // armed after 09:55: waits for tomorrow
        Assert.Equal(t0.Date.AddDays(1) + alarm.Time, AlarmService.Next(alarm, t0));

        AlarmService.Snooze(alarm, t0);
        Assert.False(AlarmService.IsDue(alarm, t0.AddMinutes(4)));
        Assert.True(AlarmService.IsDue(alarm, t0.AddMinutes(5)));
        AlarmService.Rang(alarm, t0.AddMinutes(5));
        Assert.Null(alarm.Snoozed);

        Assert.True(Jingle.Pcm.Length > 10000);
        Assert.Equal(0, Jingle.Pcm.Length % 2);

        var ease = new IslandSpringEase { Stiffness = 380, Damping = 24 };
        Assert.InRange(ease.Duration.TotalSeconds, 0.15, 1.2);
        Assert.Equal(0.0, ease.Ease(0.0), 5);
        Assert.Equal(1.0, ease.Ease(1.0), 5);
        Assert.True(double.IsFinite(ease.Ease(0.5)));
    }

    [Fact]
    public void SideToast_SupportsInvulnerabilityAndStickyButtons_OnStaThread()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var toast = new SideToast();
                bool goneFired = false;
                toast.Gone += () => goneFired = true;
                toast.SetInvulnerable(true);
                toast.Show(new Rect(100, 10, 200, 36), "", Brushes.Orange, "Alarm", "07:00", null, 5000,
                    buttons: [("Snooze", () => { }), ("Stop", () => { })], under: true, sticky: true);
                toast.SetInvulnerable(false);
                toast.Hide(animate: false);
                Assert.True(goneFired);
                toast.Close();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Exception("STA SideToast test failed", failure);
    }

    [Fact]
    public void WidgetCard_AndWallpaperService_SupportV23LookAndClear_OnStaThread()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                WidgetCard.IslandTint = Color.FromArgb(0x88, 0x1A, 0x08, 0x0C);
                var card = new WidgetCard(160, 160);
                var clearTheme = WidgetThemes.All[0];
                var oceanTheme = WidgetThemes.Get("ocean");
                Assert.True(WidgetCard.Glassy(clearTheme));
                Assert.False(WidgetCard.Glassy(oceanTheme));

                card.Apply(clearTheme, GlassKind.Live, 0.6);
                card.SetCornerRadius(20);
                Assert.Equal(20, card.CornerRadius);
                card.SetEdge(Color.FromRgb(0x14, 0xD4, 0xC4));
                card.Apply(oceanTheme, GlassKind.Solid, 0.5);
                card.SetEdge(null);
                card.SetPicture(null);

                var wp = new WallpaperService();
                bool changed = false;
                wp.Changed += () => changed = true;
                wp.Clear();
                Assert.Empty(wp.Monitors);
                Assert.False(wp.FromLiveFrame);
                Assert.False(changed);
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Exception("STA WidgetCard/WallpaperService test failed", failure);
    }
}
