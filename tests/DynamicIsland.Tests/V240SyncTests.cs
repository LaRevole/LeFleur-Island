using System.IO;
using System.Text.Json;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class V240SyncTests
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
    public void Settings_CoexistsWithV240AndForkFields()
    {
        var defaults = new Settings();
        Assert.True(defaults.LayoutFix);
        Assert.True(defaults.NotifyFlash);
        Assert.Equal("live", defaults.WheelAction);
        Assert.Equal("pause", defaults.SleepAction);
        Assert.Equal("player", defaults.VolumeSliderMode);
        Assert.Equal(80, defaults.InvulnerableOpacity);

        const string json = """
        {
          "Version": 4,
          "NightDim": true,
          "WheelAction": "volume",
          "DoubleClickAction": "atelier",
          "MiddleClickAction": "output",
          "LayoutFix": false,
          "SleepAction": "sleep",
          "Atelier": { "clock.color": "#2DD4BF", "cover.spin": "1" },
          "Outfits": [ { "Name": "Stream", "NightDim": false } ],
          "LikedPaths": { "Artist — Track": "D:\\Music\\Track.mp3" },
          "LikedLinks": { "Artist — Song": "https://music.youtube.com/watch?v=dQw4w9WgXcQ" },
          "LikedHere": [ "Artist — Song" ],
          "VolumeSliderMode": "app",
          "InvulnerableOpacity": 55,
          "WheelSwitchesTabs": false,
          "ExpandOnHover": false
        }
        """;
        var s = JsonSerializer.Deserialize<Settings>(json)!;
        Assert.True(s.NightDim);
        Assert.Equal("volume", s.WheelAction);
        Assert.Equal("atelier", s.DoubleClickAction);
        Assert.Equal("output", s.MiddleClickAction);
        Assert.False(s.LayoutFix);
        Assert.Equal("sleep", s.SleepAction);
        Assert.Equal("#2DD4BF", s.Atelier["clock.color"]);
        Assert.Single(s.Outfits);
        Assert.Equal("D:\\Music\\Track.mp3", s.LikedPaths["Artist — Track"]);
        Assert.Equal("https://music.youtube.com/watch?v=dQw4w9WgXcQ", s.LikedLinks["Artist — Song"]);
        Assert.Contains("Artist — Song", s.LikedHere);
        Assert.Equal("app", s.VolumeSliderMode);
        Assert.Equal(55, s.InvulnerableOpacity);
        Assert.False(s.WheelSwitchesTabs);
        Assert.False(s.ExpandOnHover);
    }

    [Fact]
    public void MainWindowXaml_IncludesBothForkAndV240Controls()
    {
        var root = RepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "MainWindow.xaml"));

        string[] requiredV240Controls =
        [
            "x:Name=\"OutfitMenu\"",
            "x:Name=\"OutputMenu\"",
            "x:Name=\"SleepMenu\"",
            "x:Name=\"PinMenuItem\"",
            "x:Name=\"PinButton\"",
            "x:Name=\"FlashRim\"",
            "x:Name=\"HeaderRight\"",
            "x:Name=\"CpuSensorText\"",
            "x:Name=\"GpuSensorText\"",
            "x:Name=\"AntigravityHooksButton\"",
            "Columns=\"7\"",
        ];
        foreach (var item in requiredV240Controls)
            Assert.Contains(item, xaml);

        // Fork controls remain intact
        Assert.Contains("x:Name=\"LocalLikeButton\"", xaml);
        Assert.Contains("x:Name=\"SoundMuteBadge\"", xaml);
        Assert.Contains("x:Name=\"MicMuteBadge\"", xaml);
        Assert.Contains("x:Name=\"TabVoice\"", xaml);
        Assert.Contains("x:Name=\"WheelTabsSwitch\"", xaml);
    }

    [Fact]
    public void Spelling_DisposeIsIdempotent()
    {
        using var spelling = new Spelling();
        _ = spelling.Supported();
        spelling.Dispose();
        spelling.Dispose();
    }

    [Fact]
    public void BuildLayoutPage_RemovesPreviousDynamicTilesBeforeReinserting()
    {
        var root = RepoRoot();
        var customize = File.ReadAllText(Path.Combine(root, "MainWindow.Customize.cs"));
        Assert.Contains("_gesturesTile?.Parent is Panel", customize);
        Assert.Contains("_layoutFixTile?.Parent is Panel", customize);
    }

    [Fact]
    public void Localization_AllLanguagesHaveV240AndForkKeys()
    {
        var langDir = Path.Combine(RepoRoot(), "Assets", "lang");
        string[] requiredV240Keys =
        [
            "Ателье",
            "Образ",
            "Вывод звука",
            "Таймер сна",
            "Закрепить открытым",
            "Поиск настроек",
            "Antigravity закончил",
            "ЖЕСТЫ",
            "РАСКЛАДКА",
            "Удалить LeFleur Island",
            "Переключать вкладки колесом мыши",
        ];

        int? count = null;
        foreach (var file in Directory.EnumerateFiles(langDir, "*.json"))
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            count ??= dict.Count;
            Assert.Equal(count.Value, dict.Count);
            foreach (var key in requiredV240Keys)
                Assert.True(dict.ContainsKey(key), $"{Path.GetFileName(file)} missing key: {key}");
        }
    }
}
