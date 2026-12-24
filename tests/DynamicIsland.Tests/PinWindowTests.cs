using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class PinWindowTests
{
    [Theory]
    [InlineData(100, "Notepad", 1234, 9999, true)]
    [InlineData(100, "Chrome_WidgetWin_1", 4321, 9999, true)]
    [InlineData(0, "Notepad", 1234, 9999, false)]
    [InlineData(100, "Notepad", 0, 9999, false)]
    [InlineData(100, "Notepad", 9999, 9999, false)]
    [InlineData(100, "Progman", 1234, 9999, false)]
    [InlineData(100, "WorkerW", 1234, 9999, false)]
    [InlineData(100, "Shell_TrayWnd", 1234, 9999, false)]
    [InlineData(100, "Shell_SecondaryTrayWnd", 1234, 9999, false)]
    [InlineData(100, "Windows.UI.Core.CoreWindow", 1234, 9999, false)]
    [InlineData(100, "XamlExplorerHostIslandWindow", 1234, 9999, false)]
    public void CanPinWindow_FiltersShellOwnAndInvalidWindows(long hwnd, string cls, uint pid, uint ownPid, bool expected)
        => Assert.Equal(expected, PinWindowService.CanPinWindow(new IntPtr(hwnd), cls, pid, ownPid));

    [Fact]
    public void PinWindowHotkey_IsExportedInShareableConfig()
    {
        var s = new Settings();
        Assert.Equal("Ctrl+Alt+F", s.PinWindowHotkey);
        Assert.Contains(nameof(Settings.PinWindowHotkey), Settings.ShareableConfigKeys);
    }

    [Theory]
    [InlineData(0x0008, "Notepad", 800, 600, 9999, 9999, false, true)]                   // own window (island/toast)
    [InlineData(0x0000, "Notepad", 80, 40, 1234, 9999, false, false)]                   // non-topmost
    [InlineData(0x0008, "Notepad", 80, 40, 1234, 9999, true, false)]                    // pinned by us
    [InlineData(0x0008, "Shell_TrayWnd", 1920, 48, 1234, 9999, false, true)]            // taskbar
    [InlineData(0x0008, "XamlExplorerHostIslandWindow", 800, 600, 1234, 9999, false, true)]
    [InlineData(0x0008 | 0x0080, "AnyOverlay", 500, 300, 1234, 9999, false, true)]      // WS_EX_TOOLWINDOW topmost
    [InlineData(0x0008 | 0x08000000, "AnyOverlay", 500, 300, 1234, 9999, false, true)]  // WS_EX_NOACTIVATE topmost
    [InlineData(0x0008, "TFlagForm", 40, 24, 1234, 9999, false, true)]                  // compact flag (Punto Switcher)
    [InlineData(0x0008, "TFlagForm", 360, 180, 1234, 9999, false, true)]                // compact threshold inclusive
    [InlineData(0x0008, "Chrome_WidgetWin_1", 1200, 800, 1234, 9999, false, false)]     // normal large topmost window
    public void IsPriorityOverlay_RespectsZOrderHierarchy(int exStyle, string cls, int w, int h, uint pid, uint ownPid, bool pinnedByUs, bool expected)
        => Assert.Equal(expected, PinWindowService.IsPriorityOverlay(exStyle, cls, w, h, pid, ownPid, pinnedByUs));

    [Fact]
    public void Toggle_ZeroHandle_ReturnsFalseSafely()
    {
        var svc = new PinWindowService();
        var (ok, pinned, _) = svc.Toggle(IntPtr.Zero);
        Assert.False(ok);
        Assert.False(pinned);
        Assert.Equal(0, svc.Count);
        Assert.Equal(0, svc.UnpinAll());
    }
}
