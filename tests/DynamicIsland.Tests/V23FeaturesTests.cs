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
            "Горячие клавиши",
            "Окно от администратора",
            "Случайный порядок",
            "Яндекс Браузер",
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
        using var audio = new AudioService();
        _ = audio.MicMuted;
        _ = audio.SoundMuted;
        _ = audio.CachedMicMuted;
        _ = audio.CachedSoundMuted;
        audio.MicMuted = null;
        audio.SoundMuted = null;
    }

    [Fact]
    public void WebViewHelper_CrashTracker_LimitsRapidRecoveriesAndRecoversAfterWindow()
    {
        var tracker = new WebViewHelper.CrashTracker(maxRecoveries: 2, windowSeconds: 30);
        var t0 = new DateTime(2026, 11, 29, 12, 0, 0);
        Assert.True(tracker.TryAllowRecovery(t0));
        Assert.True(tracker.TryAllowRecovery(t0.AddSeconds(5)));
        Assert.False(tracker.TryAllowRecovery(t0.AddSeconds(10)));
        Assert.True(tracker.TryAllowRecovery(t0.AddSeconds(31)));
        Assert.True(WebViewHelper.IsRecoverableCrash(Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.RenderProcessExited));
        Assert.True(WebViewHelper.IsRecoverableCrash(Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.BrowserProcessExited));
        Assert.True(MainWindow.MusicSuspendAfter >= TimeSpan.FromMinutes(5));
        Assert.True(MainWindow.MusicIdle >= TimeSpan.FromMinutes(15));
        Assert.True(MainWindow.ChatSuspendAfter >= TimeSpan.FromSeconds(60));
        Assert.True(MainWindow.ChatIdle >= TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void Native_SecurityAndTrimHelpers_DoNotThrow()
    {
        _ = Native.IsForegroundWindowBlockedByUipi();
        Assert.False(Native.TrimProcessWorkingSet(-1));
    }

    [Fact]
    public void MediaPlayers_YandexBrowserAndControlsBridge_WorkCleanly()
    {
        Assert.Equal("Яндекс Браузер", MediaService.PrettyAppName("browser.exe"));
        Assert.Equal("Яндекс Браузер", MediaService.PrettyAppName("Yandex.Browser_abc"));
        Assert.NotNull(MusicSources.Find("", "Song — Яндекс Музыка"));
        Assert.NotNull(MusicSources.Find("", "https://music.yandex.ru/album/1"));

        var player = new AtollPlayer();
        Assert.Equal(global::Windows.Media.MediaPlaybackAutoRepeatMode.None, player.Repeat);
        Assert.False(player.Shuffle);
        Assert.False(player.CanShuffle);

        var controlsScript = MusicWebExtras.Read("controls", ".js");
        Assert.Contains("__islandMusic", controlsScript);
        Assert.Contains("cycleRepeat", controlsScript);
        Assert.Contains("toggleShuffle", controlsScript);
        Assert.Contains("toggleLike", controlsScript);
        Assert.Contains("isDislikeElement", controlsScript);
        Assert.Contains("LIKE_BUTTON", controlsScript);
        Assert.Contains("__islandVkBridge", controlsScript);
        Assert.Contains("vkuiicon--done", controlsScript);
        Assert.Contains("audio_page_player_btn_repeat", controlsScript);

        var vkScript = MusicWebExtras.Read("vk", ".js");
        Assert.Contains("__islandVkBridge", vkScript);
        Assert.Contains("toggleRepeatCurrentAudio", vkScript);
        Assert.Contains("toggleShuffle", vkScript);
        Assert.Contains("syncControlsSoon", vkScript);
    }
}
