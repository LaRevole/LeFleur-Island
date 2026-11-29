using System.IO;
using System.Windows;
using DynamicIsland.Services;
using DynamicIsland.Views;
using Xunit;

namespace DynamicIsland.Tests;

public class V23FeaturesTests
{
    [Fact]
    public void NormalizeSelection_TrimsAndCapsLongText()
    {
        Assert.Equal("", MainWindow.NormalizeSelectionForTranslation("   \r\n\t "));
        Assert.Equal("hello world", MainWindow.NormalizeSelectionForTranslation("  hello world  "));

        var longText = string.Join(" ", Enumerable.Repeat("word", 900));
        var normalized = MainWindow.NormalizeSelectionForTranslation(longText, maxChars: 100);
        Assert.True(normalized.Length <= 101);
        Assert.EndsWith("…", normalized);
    }

    [Fact]
    public void VoiceRecorder_BuildFilePath_CreatesFolderAndWavName()
    {
        var dir = Path.Combine(Path.GetTempPath(), "atoll-voice-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var stamp = new DateTime(2026, 11, 27, 2, 15, 30);
            var path = VoiceRecorder.BuildFilePath(dir, stamp);
            Assert.True(Directory.Exists(dir));
            Assert.EndsWith("2026-11-27 02-15-30.wav", path);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void LeFleurThemesAndBrandColors_ParseCleanly()
    {
        Assert.NotNull(Theme.Parse("#F3B4CE"));
        Assert.NotNull(Theme.Parse("#E03E7B"));
        Assert.NotNull(Theme.Parse("#1A080C"));
        Assert.NotNull(Theme.Parse("#14D4C4"));
        Assert.Equal(System.Windows.Media.Color.FromRgb(0x14, 0xD4, 0xC4), BrandArt.Accent);
        Assert.Equal(System.Windows.Media.Color.FromRgb(0x28, 0x0A, 0x13), BrandArt.Deep);
    }

    [Fact]
    public void HotkeyLists_ContainExpectedDefaults()
    {
        Assert.Contains(MainWindow.TranslateHotkeys, h => h.Name == "Ctrl+Shift+T");
        Assert.Contains(MainWindow.TranslateHotkeys, h => h.Name == "Ctrl+Alt+Y");
        Assert.Contains(MainWindow.InvulnerableHotkeys, h => h.Name == "Ctrl+Alt+G");
        Assert.Contains(MainWindow.AllActions, a => a.Id == "voice");
    }

    [Fact]
    public void VoiceRecorder_UsesLeFleurIslandFolderWithLegacyFallback()
    {
        Assert.EndsWith(Path.Combine("LeFleur Island", "Voice"), VoiceRecorder.DefaultFolder);
        Assert.EndsWith(Path.Combine("LeFleur Atoll", "Voice"), VoiceRecorder.LegacyFolder);
    }

    [Fact]
    public void MusicWebExtras_BuildsCssInjectorSafely()
    {
        var script = MusicWebExtras.CssInjector(".ads{display:none;}");
        Assert.Contains("document.createElement('style')", script);
        Assert.Contains(".ads{display:none;}", script);
    }

    [Fact]
    public void Settings_WidgetsEnabledDefaultsToTrue()
    {
        Assert.True(new Settings().WidgetsEnabled);
    }

    [Fact]
    public void Native_InputStructMatchesWin32Size()
    {
        Assert.Equal(IntPtr.Size == 8 ? 40 : 28, Native.InputStructSize);
    }

    [Fact]
    public void Settings_MicMuteAndMusicSourcesDefaults_AreExpected()
    {
        var s = new Settings();
        Assert.Equal("Ctrl+Alt+M", s.MicMuteHotkey);
        Assert.Equal("Ctrl+Alt+U", s.SoundMuteHotkey);
        Assert.True(s.ShowSoundMuteDot);
        Assert.Empty(s.MusicOrder);
        Assert.Empty(s.HiddenMusicSources);
        Assert.Contains(MainWindow.MicMuteHotkeys, h => h.Name == "Ctrl+Alt+M");
        Assert.Contains(MainWindow.MicMuteHotkeys, h => h.Name == "Ctrl+Shift+M");
        Assert.Contains(MainWindow.SoundMuteHotkeys, h => h.Name == "Ctrl+Alt+U");
        Assert.Contains(MainWindow.SoundMuteHotkeys, h => h.Name == "Ctrl+Shift+U");
    }

    [Fact]
    public void Localization_AllLanguagesContainV231Keys()
    {
        string langDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "Assets", "lang"));
        if (!Directory.Exists(langDir)) return;
        string[] required =
        [
            "ИСТОЧНИКИ МУЗЫКИ",
            "Выключение микрофона клавишами",
            "Выключение звука клавишами",
            "Индикатор выключенного звука в острове",
            "Звук выключен",
            "Диктофон",
            "В заметку",
        ];
        foreach (var file in Directory.EnumerateFiles(langDir, "*.json"))
        {
            var dict = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            foreach (var key in required)
                Assert.True(dict.ContainsKey(key), $"{Path.GetFileName(file)} missing key: {key}");
        }
    }

    [Fact]
    public void AudioService_MuteQueries_AreSafeEvenWithoutEndpoints()
    {
        var audio = new AudioService();
        _ = audio.MicMuted;
        _ = audio.SoundMuted;
        audio.MicMuted = null;
        audio.SoundMuted = null;
    }
}
