using System.Runtime.InteropServices;
using System.Text;

namespace DynamicIsland.Services;

/// <summary>A rectangle in screen pixels.</summary>
public readonly record struct PxRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public bool Contains(double x, double y) => x >= Left && x < Right && y >= Top && y < Bottom;
}

/// <summary>
/// When the widgets stop drawing and polling: a full-screen game or video, the screen off or locked, the user's
/// "pause" in the tray — all of them at once; a widget hidden behind windows — that one alone. A paused widget keeps
/// its last picture; it only stops animating, so it is back at once when uncovered.
/// </summary>
public static class WidgetPause
{
    public static bool All(bool fullscreen, bool displayOff, bool locked, bool userPaused) => fullscreen || displayOff || locked || userPaused;

    /// <summary>
    /// Is the widget hidden by these windows (front to back, already without ours and the desktop)? Checked on a
    /// 5×5 grid of points: every one must be under some window. Windows that overlap only partly don't count.
    /// </summary>
    public static bool Covered(PxRect widget, IReadOnlyList<PxRect> windows)
    {
        if (widget.Width <= 0 || widget.Height <= 0 || windows.Count == 0) return false;
        for (int i = 0; i < 5; i++)
            for (int j = 0; j < 5; j++)
            {
                double x = widget.Left + (i + 0.5) * widget.Width / 5, y = widget.Top + (j + 0.5) * widget.Height / 5;
                bool under = false;
                foreach (var w in windows) if (w.Contains(x, y)) { under = true; break; }
                if (!under) return false;
            }
        return true;
    }

    /// <summary>
    /// Is the window class a Windows shell/host window that must not count as covering desktop widgets
    /// (especially Win10/11 UWP hosts and desktop chrome)?
    /// </summary>
    internal static bool IsNonOccludingClass(string cls) => cls is
        "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
        or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow"
        or "Windows.UI.Input.InputSite.WindowClass" or "IME" or "MSCTFIME UI";

    /// <summary>True when a window lets clicks pass through or is an effectively invisible layered window.</summary>
    internal static bool IsTransparentWindow(int exStyle, bool hasAlpha, byte alpha) =>
        (exStyle & 0x20) != 0 || (hasAlpha && alpha < 20);

    // ------------------------------------------------------------------ the windows on screen

    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(IntPtr h, out uint key, out byte alpha, out uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attr, out PxRect value, int size);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out PxRect r);

    private const uint GW_HWNDPREV = 3;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_LAYERED = 0x80000;
    private const uint LWA_ALPHA = 0x2;

    /// <summary>
    /// Checks whether <paramref name="widget"/> is completely covered by windows strictly above
    /// <paramref name="widgetHwnd"/> in Z-order (ignoring shell chrome, cloaked, transparent and same-process windows).
    /// </summary>
    public static bool CoveredAbove(IntPtr widgetHwnd, PxRect widget, out string? blocker)
    {
        blocker = null;
        if (widgetHwnd == IntPtr.Zero || widget.Width <= 0 || widget.Height <= 0) return false;
        uint ours = (uint)Environment.ProcessId;
        var cls = new StringBuilder(64);
        var above = new List<PxRect>();
        string? firstBlocker = null;

        for (var h = GetWindow(widgetHwnd, GW_HWNDPREV); h != IntPtr.Zero; h = GetWindow(h, GW_HWNDPREV))
        {
            if (!IsWindowVisible(h) || IsIconic(h)) continue;
            GetWindowThreadProcessId(h, out uint pid);
            if (pid == ours) continue;
            if (DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) continue;   // DWMWA_CLOAKED
            cls.Clear(); GetClassName(h, cls, cls.Capacity);
            var className = cls.ToString();
            if (IsNonOccludingClass(className)) continue;

            int ex = GetWindowLong(h, GWL_EXSTYLE);
            bool hasAlpha = false;
            byte alpha = 255;
            if ((ex & WS_EX_LAYERED) != 0 && GetLayeredWindowAttributes(h, out uint colorKey, out alpha, out uint lwaFlags) && (lwaFlags & LWA_ALPHA) != 0)
                hasAlpha = true;
            if (IsTransparentWindow(ex, hasAlpha, alpha)) continue;

            if (DwmGetWindowAttribute(h, 9, out PxRect r, Marshal.SizeOf<PxRect>()) != 0 && !GetWindowRect(h, out r)) continue;
            if (r.Width <= 40 || r.Height <= 40) continue;
            // Quick intersection skip before collecting
            if (r.Right <= widget.Left || r.Left >= widget.Right || r.Bottom <= widget.Top || r.Top >= widget.Bottom) continue;

            above.Add(r);
            if (firstBlocker == null)
            {
                var title = new StringBuilder(64);
                GetWindowText(h, title, title.Capacity);
                firstBlocker = title.Length > 0 ? $"{className}:{title}" : className;
            }
            if (Covered(widget, above))
            {
                blocker = firstBlocker;
                return true;
            }
        }
        return false;
    }

    /// <summary>The visible windows of other programs, as drawn (not minimised, not hidden on another desktop).</summary>
    public static List<PxRect> OtherWindows()
    {
        var list = new List<PxRect>();
        uint ours = (uint)Environment.ProcessId;
        var cls = new StringBuilder(64);
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h)) return true;
            GetWindowThreadProcessId(h, out uint pid);
            if (pid == ours) return true;
            if (DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;   // DWMWA_CLOAKED
            cls.Clear(); GetClassName(h, cls, cls.Capacity);
            if (IsNonOccludingClass(cls.ToString())) return true;
            int ex = GetWindowLong(h, GWL_EXSTYLE);
            bool hasAlpha = false;
            byte alpha = 255;
            if ((ex & WS_EX_LAYERED) != 0 && GetLayeredWindowAttributes(h, out uint colorKey, out alpha, out uint lwaFlags) && (lwaFlags & LWA_ALPHA) != 0)
                hasAlpha = true;
            if (IsTransparentWindow(ex, hasAlpha, alpha)) return true;
            if (DwmGetWindowAttribute(h, 9, out PxRect r, Marshal.SizeOf<PxRect>()) != 0 && !GetWindowRect(h, out r)) return true;   // DWMWA_EXTENDED_FRAME_BOUNDS
            if (r.Width > 40 && r.Height > 40) list.Add(r);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static PxRect RectOf(IntPtr hwnd) => GetWindowRect(hwnd, out var r) ? r : default;

    // ------------------------------------------------------------------ the screen on or off

    /// <summary>GUID_CONSOLE_DISPLAY_STATE: the screen turned off, dimmed or on.</summary>
    public static readonly Guid DisplayState = new("6FE69556-704A-47A0-8F24-C28D936FDA47");
    public const int WM_POWERBROADCAST = 0x0218, PBT_POWERSETTINGCHANGE = 0x8013;

    [DllImport("user32.dll")] private static extern IntPtr RegisterPowerSettingNotification(IntPtr h, ref Guid g, int flags);

    public static void WatchDisplay(IntPtr hwnd)
    {
        var g = DisplayState;
        RegisterPowerSettingNotification(hwnd, ref g, 0);
    }

    /// <summary>From a WM_POWERBROADCAST / PBT_POWERSETTINGCHANGE message: is the screen off? (null: another setting)</summary>
    public static bool? DisplayOff(IntPtr lParam)
    {
        var setting = Marshal.PtrToStructure<Guid>(lParam);
        if (setting != DisplayState) return null;
        int data = Marshal.ReadInt32(lParam, 20);   // GUID (16) + DataLength (4), then the value: 0 off, 1 on, 2 dimmed
        return data == 0;
    }
}
