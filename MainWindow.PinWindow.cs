using System.Windows;
using System.Windows.Input;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Pin any external window on top (<c>HWND_TOPMOST</c>) via global hotkey or the island context menu,
/// displaying a compact pin icon in the folded pill while at least one window is pinned.
/// </summary>
public partial class MainWindow
{
    private readonly PinWindowService _pinWindow = new();
    private bool _pinWindowBackupOnly;

    public static readonly (string Name, uint Mods, uint Vk)[] PinWindowHotkeys =
    [
        ("Ctrl+Alt+F", Native.MOD_CONTROL | Native.MOD_ALT, 0x46),
        ("Ctrl+Shift+F", Native.MOD_CONTROL | 0x4, 0x46),
        ("Alt+Shift+F", Native.MOD_ALT | 0x4, 0x46),
        ("Ctrl+Alt+J", Native.MOD_CONTROL | Native.MOD_ALT, 0x4A),
    ];

    private void InitPinWindow()
    {
        _pinWindow.Changed += () => Dispatcher.BeginInvoke(UpdatePinDot);
        _pinWindow.Restore(_hwnd);
        UpdatePinDot();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, UpdatePinDot);
    }

    private bool RegisterPinWindowHotkey() => RegisterBackedHotkey(
        "pinwindow", "Закрепить окно", 18, 19, PinWindowHotkeys, _settings.PinWindowHotkey,
        "Ctrl+Alt+F", "Ctrl+Shift+F", Native.MOD_CONTROL | 0x4, 0x46u, out _pinWindowBackupOnly);

    private string? ActivePinWindowShortcut() => string.IsNullOrEmpty(_settings.PinWindowHotkey)
        ? null
        : _pinWindowBackupOnly ? "Ctrl+Shift+F" : _settings.PinWindowHotkey;

    private void TrackExternalWindow()
    {
        var fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero || OwnsWindow(fg)) return;
        Native.GetWindowThreadProcessId(fg, out uint pid);
        if (PinWindowService.CanPinWindow(fg, Native.ClassName(fg), pid, (uint)Environment.ProcessId))
            _lastExternalWindow = fg;
    }

    private void TogglePinActiveWindow()
    {
        var target = Native.GetForegroundWindow();
        if (target == IntPtr.Zero || OwnsWindow(target))
            target = _lastExternalWindow;

        var (ok, pinned, title) = _pinWindow.Toggle(target, _hwnd);
        if (!ok)
        {
            ShowToast("\uE783", L.T("Не удалось закрепить окно"), L.T("Выберите обычное окно программы"));
            return;
        }
        if (title.Length > 42) title = title[..42] + "…";
        ShowToast("\uE718", pinned ? L.T("Окно закреплено поверх всех") : L.T("Закрепление снято"), title);
    }

    private void PinWindowMenu_Click(object sender, RoutedEventArgs e) => TogglePinActiveWindow();

    private void PinDot_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        int n = _pinWindow.UnpinAll();
        if (n > 0) ShowToast("\uE77A", L.T("Закрепление снято"), L.F("Окон: {0}", n));
    }

    private void UpdatePinDot()
    {
        if (PinDot == null) return;
        int count = _pinWindow.Count;
        bool show = count > 0 && !_hidden && !_fullscreenHidden && IsLoaded;
        var vis = show ? Visibility.Visible : Visibility.Collapsed;
        bool changed = PinDot.Visibility != vis;
        PinDot.Visibility = vis;
        if (show)
        {
            var titles = _pinWindow.PinnedTitles();
            PinDot.ToolTip = L.F("Закреплено ({0}): {1}\nНажмите, чтобы открепить все", count, string.Join(", ", titles));
        }
        else
        {
            PinDot.ToolTip = null;
        }
        if (MenuPinWindowItem != null)
        {
            MenuPinWindowItem.Header = count > 0
                ? L.F("Закрепить / открепить окно ({0})", count)
                : L.T("Закрепить активное окно");
        }
        if (changed && _mode == Mode.Compact && !_hidden && IsLoaded)
            MorphTo(PillSize(CompactWidth));
    }
}
