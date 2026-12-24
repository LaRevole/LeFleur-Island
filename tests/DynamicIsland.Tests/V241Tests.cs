using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using DynamicIsland.Services;
using DynamicIsland.Views;
using Xunit;

namespace DynamicIsland.Tests;

[Collection("settings file")]
public class V241Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "atoll-v241-" + Guid.NewGuid().ToString("N"));
    private readonly string _wasFile = Settings.FilePath, _wasLog = Log.FilePath;

    public V241Tests()
    {
        Directory.CreateDirectory(_dir);
        Settings.FilePath = Path.Combine(_dir, "settings.json");
        Log.FilePath = Path.Combine(_dir, "log.txt");
    }

    public void Dispose()
    {
        Settings.FilePath = _wasFile;
        Log.FilePath = _wasLog;
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DynamicIsland.csproj")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    [Fact]
    public void Settings_HaveV241DefaultsAndRoundTrip()
    {
        var s = new Settings();
        Assert.True(s.CollapseOnMouseLeave);
        Assert.False(s.KaraokePriority);
        Assert.False(s.MergeTimerCalendar);
        Assert.False(s.AutoCorrectT9);
        Assert.False(s.LayoutFixUndoOnLongBackspace);
        Assert.True(s.Cap60Fps);
        Assert.Equal("", s.VpnAppPath);
        Assert.Equal("", s.VpnAppName);

        const string json = """
        {
          "CollapseOnMouseLeave": false,
          "KaraokePriority": true,
          "MergeTimerCalendar": true,
          "AutoCorrectT9": true,
          "LayoutFixUndoOnLongBackspace": true,
          "VpnAppPath": "C:\\VPN\\hiddify.exe",
          "VpnAppName": "Hiddify"
        }
        """;
        var loaded = JsonSerializer.Deserialize<Settings>(json)!;
        Assert.False(loaded.CollapseOnMouseLeave);
        Assert.True(loaded.KaraokePriority);
        Assert.True(loaded.MergeTimerCalendar);
        Assert.True(loaded.AutoCorrectT9);
        Assert.True(loaded.LayoutFixUndoOnLongBackspace);
        Assert.Equal(@"C:\VPN\hiddify.exe", loaded.VpnAppPath);
        Assert.Equal("Hiddify", loaded.VpnAppName);
    }

    [Fact]
    public void ConfigExportAndImport_StripsMachineKeyAndRestoresPortableSettings()
    {
        var source = new Settings
        {
            DarkTheme = false,
            Roundness = 45,
            KaraokePriority = true,
            CollapseOnMouseLeave = false,
            MergeTimerCalendar = true,
            AutoCorrectT9 = true,
            LayoutFixUndoOnLongBackspace = true,
            VpnAppName = "AmneziaVPN",
            VpnAppPath = @"C:\Program Files\AmneziaVPN\AmneziaVPN.exe",
            GeminiVoiceApiKey = "secret-test-key-123",
        };

        var exported = source.ExportConfigJson();
        Assert.DoesNotContain("GeminiVoiceApiKeySealed", exported, StringComparison.Ordinal);
        Assert.DoesNotContain("VpnAppPath", exported, StringComparison.Ordinal);
        Assert.DoesNotContain("VpnAppName", exported, StringComparison.Ordinal);

        var target = new Settings { GeminiVoiceApiKey = "existing-key", VpnAppName = "LocalVPN", VpnAppPath = @"C:\Local\vpn.exe" };
        Assert.True(target.ImportConfigJson(exported));
        Assert.False(target.DarkTheme);
        Assert.Equal(45, target.Roundness);
        Assert.True(target.KaraokePriority);
        Assert.False(target.CollapseOnMouseLeave);
        Assert.True(target.MergeTimerCalendar);
        Assert.True(target.AutoCorrectT9);
        Assert.True(target.LayoutFixUndoOnLongBackspace);
        Assert.Equal("LocalVPN", target.VpnAppName);
        Assert.Equal(@"C:\Local\vpn.exe", target.VpnAppPath);
        Assert.Equal("existing-key", target.GeminiVoiceApiKey);

        Assert.Equal("WorkSetup", target.SaveNamedConfig("WorkSetup"));
        Assert.Contains("WorkSetup", Settings.ListSavedConfigs());
        target.Roundness = 100;
        Assert.True(target.LoadNamedConfig("WorkSetup"));
        Assert.Equal(45, target.Roundness);
        Assert.True(target.DeleteNamedConfig("WorkSetup"));
        Assert.DoesNotContain("WorkSetup", Settings.ListSavedConfigs());
    }

    [Fact]
    public void SpellingTypoCorrection_FixesSingleAndDoubleEditsSafely()
    {
        var ru = CultureInfo.GetCultureInfo("ru-RU");
        Assert.Equal("привет", Spelling.PickTypoCorrection("приевт", ["привет", "привит"], ru));
        Assert.Equal("привет", Spelling.PickTypoCorrection("преивт", ["привет", "привит"], ru));
        Assert.Equal("ПРИВЕТ", Spelling.PickTypoCorrection("ПРЕИВТ", ["привет"], ru));
        Assert.Equal("Привет", Spelling.PickTypoCorrection("Преивт", ["привет"], ru));
        Assert.Null(Spelling.PickTypoCorrection("да", ["да"], ru));
        Assert.Null(Spelling.PickTypoCorrection("абвг", ["ячсм", "фыва"], ru));
    }

    [Fact]
    public void LayoutFix_DecideTypo_CorrectsUnknownWordInSameLayout()
    {
        var en = LayoutFix.Layout.FromRows("en",
            "`1234567890-=qwertyuiop[]\\asdfghjkl;'zxcvbnm,./",
            "~!@#$%^&*()_+QWERTYUIOP{}|ASDFGHJKL:\"ZXCVBNM<>?");

        var keys = new List<LayoutFix.Key>();
        foreach (var ch in "helo ")
        {
            if (ch == ' ') { keys.Add(new LayoutFix.Key(LayoutFix.Space, false, false)); continue; }
            for (byte scan = 1; scan < 0x60; scan++)
            {
                if (LayoutFix.Typing(scan) && en.Char(new LayoutFix.Key(scan, false, false)) == ch)
                {
                    keys.Add(new LayoutFix.Key(scan, false, false));
                    break;
                }
            }
        }

        var fix = LayoutFix.DecideTypo(
            keys,
            en,
            (_, w) => w.Equals("hello", StringComparison.OrdinalIgnoreCase),
            (_, w) => w == "helo" ? "hello" : null);

        Assert.NotNull(fix);
        Assert.Equal("helo", fix!.Typed);
        Assert.Equal("hello", fix.Meant);
        Assert.Equal("hello ", fix.Text);
        Assert.Equal(5, fix.Delete);
    }

    [Fact]
    public void SideToast_InvulnerableMode_AppliesEvenWhenInteractive_OnStaThread()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var toast = new SideToast();
                toast.SetInvulnerable(true, 0.5);
                toast.Show(new Rect(100, 100, 200, 36), "\uE8F4", null, "Discord", "Click me", () => { }, 2000);
                Assert.True(toast.IsInteractive);
                var hwnd = new System.Windows.Interop.WindowInteropHelper(toast).Handle;
                Assert.NotEqual(IntPtr.Zero, hwnd);
                int exOn = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
                Assert.True((exOn & 0x20) != 0);

                toast.SetInvulnerable(false);
                int exOff = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
                Assert.True((exOff & 0x20) == 0);
                toast.Close();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    [Fact]
    public void MediaService_ShouldHoldFocus_ProtectsPlayingPlayerFromOtherAudio()
    {
        Assert.False(MediaService.ShouldHoldFocus(false, true, true, true, true, false, false, AimpRemote.AppId, "chrome.exe", 0));
        Assert.True(MediaService.ShouldHoldFocus(true, true, true, true, true, false, false, AimpRemote.AppId, "chrome.exe", 0));
        Assert.True(MediaService.ShouldHoldFocus(true, false, false, false, false, true, true, "msedgewebview2.exe", "chrome.exe", 0));
        Assert.True(MediaService.ShouldHoldFocus(true, false, false, false, false, true, false, "msedgewebview2.exe", "chrome.exe", 3.0));
        Assert.False(MediaService.ShouldHoldFocus(true, false, false, false, false, true, false, "msedgewebview2.exe", "chrome.exe", 12.0));
        Assert.False(MediaService.ShouldHoldFocus(true, false, false, false, false, true, true, "chrome.exe", "chrome.exe", 0));
    }

    [Fact]
    public void LayoutFixer_TryComputeUndoCounts_AccountsForBackspacesSafely()
    {
        Assert.True(LayoutFixer.TryComputeUndoCounts(10, 10, 0, 7, out int r0));
        Assert.Equal(7, r0);
        Assert.True(LayoutFixer.TryComputeUndoCounts(10, 11, 1, 7, out int r1));
        Assert.Equal(6, r1);
        Assert.True(LayoutFixer.TryComputeUndoCounts(10, 17, 7, 7, out int r7));
        Assert.Equal(0, r7);
        Assert.False(LayoutFixer.TryComputeUndoCounts(10, 18, 8, 7, out _));
        Assert.False(LayoutFixer.TryComputeUndoCounts(10, 12, 1, 7, out _));

        // Normal Backspace hold with no active replacement target must never trigger undo/suppression
        Assert.False(LayoutFixer.ShouldTriggerLongBackspaceUndo(true, false, true, 1, 7, 600));
        Assert.False(LayoutFixer.ShouldTriggerLongBackspaceUndo(false, true, true, 1, 7, 600));
        Assert.False(LayoutFixer.ShouldTriggerLongBackspaceUndo(true, true, false, 1, 7, 600));
        Assert.False(LayoutFixer.ShouldTriggerLongBackspaceUndo(true, true, true, 1, 7, 300));
        Assert.False(LayoutFixer.ShouldTriggerLongBackspaceUndo(true, true, true, 7, 7, 600));
        Assert.True(LayoutFixer.ShouldTriggerLongBackspaceUndo(true, true, true, 1, 7, 450));
    }

    [Fact]
    public void RoundedRingGeometry_BuildsNonEmptyGeometryForCircleAndRoundedSquare_OnStaThread()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var rounded = MainWindow.RoundedRingGeometry(27, 9.5, 1.8, 0.5);
                Assert.False(rounded.Bounds.IsEmpty);
                var circle = MainWindow.RoundedRingGeometry(27, 13.5, 1.8, 0.75);
                Assert.False(circle.Bounds.IsEmpty);
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    [Fact]
    public void WebControlsAndXaml_ContainV241Hooks()
    {
        var root = RepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "MainWindow.xaml"));
        Assert.Contains("x:Name=\"MiniArtRing\"", xaml);
        Assert.Contains("x:Name=\"MiniArtPlaceholder\"", xaml);
        Assert.Contains("x:Name=\"BarSeekSlider\"", xaml);
        Assert.Contains("x:Name=\"KaraokePrioritySwitch\"", xaml);
        Assert.Contains("x:Name=\"CloseClickMode\"", xaml);
        Assert.Contains("x:Name=\"TimerModeCalendar\"", xaml);
        Assert.Contains("x:Name=\"VpnSettingsHost\"", xaml);
        Assert.Contains("x:Name=\"ConfigsHost\"", xaml);
        Assert.Contains("x:Name=\"ClipboardHistorySwitch\"", xaml);
        Assert.Contains("x:Name=\"ClipboardImagesSwitch\"", xaml);
        Assert.Contains("x:Name=\"DownloadsWatchSwitch\"", xaml);
        Assert.Contains("x:Name=\"HardwareMonitorSwitch\"", xaml);
        Assert.Contains("x:Name=\"AggressiveTrimSwitch\"", xaml);
        Assert.Contains("x:Name=\"Cap60FpsSwitch\"", xaml);
        Assert.Contains("x:Name=\"TrimMemoryButton\"", xaml);
        Assert.Contains("x:Name=\"PerfStatusText\"", xaml);

        var glassCs = File.ReadAllText(Path.Combine(root, "MainWindow.Glass.cs"));
        Assert.Contains("FillRule.EvenOdd", glassCs);

        var controlsJs = File.ReadAllText(Path.Combine(root, "Assets", "music-extras", "controls.js"));
        Assert.Contains("readSiteTimeline", controlsJs);
        Assert.Contains("seek: seekSite", controlsJs);

        var settingsCs = File.ReadAllText(Path.Combine(root, "MainWindow.Settings.cs"));
        Assert.Contains("var configNameHost = AtelierPlaceholder(_configNameBox", settingsCs);
        Assert.Contains("saveRow.Children.Add(configNameHost);", settingsCs);
    }
}
