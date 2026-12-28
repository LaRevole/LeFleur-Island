using System.Runtime.InteropServices;
using System.Text;

namespace DynamicIsland.Services;

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    public const int GWL_EXSTYLE = -20;
    public const int WM_STYLECHANGING = 0x007C, WM_MOUSEMOVE = 0x0200;
    public const int WS_EX_TOOLWINDOW = 0x80;
    public const int WM_HOTKEY = 0x0312;
    public const int WM_CLIPBOARDUPDATE = 0x031D;
    [DllImport("user32.dll")] public static extern bool AddClipboardFormatListener(IntPtr h);
    /// <summary>A process's GDI (0) or USER (1) objects: tests look for any left behind.</summary>
    [DllImport("user32.dll")] public static extern uint GetGuiResources(IntPtr process, uint which);

    /// <summary>Time since start that the PC was awake (100 ns): unlike the clock, it stands still while it sleeps.</summary>
    [DllImport("kernel32.dll")] public static extern bool QueryUnbiasedInterruptTime(out ulong time);
    [DllImport("user32.dll")] public static extern bool RemoveClipboardFormatListener(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool LockWorkStation();
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    public const int WM_COMMAND = 0x0111;
    public const int WM_USER = 0x0400;
    public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000;
    [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint uCode, uint uMapType);

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public INPUTUNION u; }
    [StructLayout(LayoutKind.Explicit)]
    public struct INPUTUNION
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    internal static int InputStructSize => Marshal.SizeOf<INPUT>();

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    /// <summary>Synthesize a clean Ctrl+C copy with scan codes and release any held Shift/Alt left/right keys.</summary>
    public static bool SendCtrlC()
    {
        const uint INPUT_KEYBOARD = 1, KEYEVENTF_EXTENDEDKEY = 0x0001, KEYEVENTF_KEYUP = 0x0002;
        const ushort VK_LSHIFT = 0xA0, VK_RSHIFT = 0xA1, VK_LCONTROL = 0xA2, VK_RCONTROL = 0xA3, VK_LMENU = 0xA4, VK_RMENU = 0xA5, VK_C = 0x43;
        var list = new List<INPUT>();
        static INPUT Key(ushort vk, uint flags = 0)
        {
            if (vk is VK_RMENU or VK_RCONTROL) flags |= KEYEVENTF_EXTENDEDKEY;
            return new()
            {
                type = INPUT_KEYBOARD,
                u = new INPUTUNION { ki = new KEYBDINPUT { wVk = vk, wScan = (ushort)MapVirtualKey(vk, 0), dwFlags = flags } },
            };
        }

        foreach (var mod in new[] { VK_LSHIFT, VK_RSHIFT, VK_LMENU, VK_RMENU })
            if (KeyDown(mod)) list.Add(Key(mod, KEYEVENTF_KEYUP));

        bool ctrlDown = KeyDown(VK_LCONTROL) || KeyDown(VK_RCONTROL);
        if (!ctrlDown) list.Add(Key(VK_LCONTROL));
        list.Add(Key(VK_C));
        list.Add(Key(VK_C, KEYEVENTF_KEYUP));
        if (!ctrlDown) list.Add(Key(VK_LCONTROL, KEYEVENTF_KEYUP));

        var arr = list.ToArray();
        return SendInput((uint)arr.Length, arr, InputStructSize) == arr.Length;
    }

    /// <summary>
    /// Fast Win32 check for an active text caret or classic editable control in the foreground thread.
    /// Modern Chromium/Electron/Qt apps often leave hwndCaret null, so callers may combine this with UIA.
    /// </summary>
    public static bool HasWin32CaretOrEdit(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        uint tid = GetWindowThreadProcessId(hwnd, out _);
        if (tid == 0) return false;
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        if (!GetGUIThreadInfo(tid, ref info)) return false;
        if (info.hwndCaret != IntPtr.Zero || (info.flags & 0x00000001) != 0) return true;
        if (info.hwndFocus != IntPtr.Zero)
        {
            string cls = ClassName(info.hwndFocus);
            if (cls.Contains("Edit", StringComparison.OrdinalIgnoreCase)
                || cls.Contains("RichEdit", StringComparison.OrdinalIgnoreCase)
                || cls.Contains("Scintilla", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Releases any held modifier keys and types <paramref name="text"/> into the active window via SendInput Unicode events.
    /// </summary>
    public static bool SendUnicodeText(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        const uint INPUT_KEYBOARD = 1, KEYEVENTF_EXTENDEDKEY = 0x0001, KEYEVENTF_KEYUP = 0x0002, KEYEVENTF_UNICODE = 0x0004;
        const ushort VK_RETURN = 0x0D;
        const ushort VK_LSHIFT = 0xA0, VK_RSHIFT = 0xA1, VK_LCONTROL = 0xA2, VK_RCONTROL = 0xA3, VK_LMENU = 0xA4, VK_RMENU = 0xA5, VK_LWIN = 0x5B, VK_RWIN = 0x5C;

        static INPUT Key(ushort vk, uint flags = 0)
        {
            if (vk is VK_RMENU or VK_RCONTROL or VK_LWIN or VK_RWIN) flags |= KEYEVENTF_EXTENDEDKEY;
            return new()
            {
                type = INPUT_KEYBOARD,
                u = new INPUTUNION { ki = new KEYBDINPUT { wVk = vk, wScan = (ushort)MapVirtualKey(vk, 0), dwFlags = flags } },
            };
        }

        static INPUT Unicode(char ch, bool up) => new()
        {
            type = INPUT_KEYBOARD,
            u = new INPUTUNION { ki = new KEYBDINPUT { wVk = 0, wScan = ch, dwFlags = KEYEVENTF_UNICODE | (up ? KEYEVENTF_KEYUP : 0) } },
        };

        var releases = new List<INPUT>();
        foreach (var mod in new[] { VK_LSHIFT, VK_RSHIFT, VK_LCONTROL, VK_RCONTROL, VK_LMENU, VK_RMENU, VK_LWIN, VK_RWIN })
            if (KeyDown(mod)) releases.Add(Key(mod, KEYEVENTF_KEYUP));
        if (releases.Count > 0)
        {
            var relArr = releases.ToArray();
            SendInput((uint)relArr.Length, relArr, InputStructSize);
        }

        var batch = new List<INPUT>(80);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                batch.Add(Key(VK_RETURN));
                batch.Add(Key(VK_RETURN, KEYEVENTF_KEYUP));
            }
            else if (c == '\n')
            {
                batch.Add(Key(VK_RETURN));
                batch.Add(Key(VK_RETURN, KEYEVENTF_KEYUP));
            }
            else
            {
                batch.Add(Unicode(c, up: false));
                batch.Add(Unicode(c, up: true));
            }

            if (batch.Count >= 80)
            {
                var chunk = batch.ToArray();
                if (SendInput((uint)chunk.Length, chunk, InputStructSize) != chunk.Length) return false;
                batch.Clear();
                Thread.Sleep(2);
            }
        }

        if (batch.Count > 0)
        {
            var chunk = batch.ToArray();
            return SendInput((uint)chunk.Length, chunk, InputStructSize) == chunk.Length;
        }
        return true;
    }

    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, IntPtr extra);
    /// <summary>Tests: a left click where the cursor is.</summary>
    public static void MouseClick() { mouse_event(0x0002, 0, 0, 0, IntPtr.Zero); mouse_event(0x0004, 0, 0, 0, IntPtr.Zero); }
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] public static extern uint WaitForSingleObjectEx(IntPtr h, uint ms, bool alertable);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetPackageFamilyName(IntPtr process, ref uint length, StringBuilder? name);

    /// <summary>The package family of a Store app's process ("" for an ordinary program).</summary>
    public static string PackageFamilyOf(int pid)
    {
        var h = OpenProcess(0x1000, false, pid);   // PROCESS_QUERY_LIMITED_INFORMATION
        if (h == IntPtr.Zero) return "";
        try
        {
            uint len = 0;
            if (GetPackageFamilyName(h, ref len, null) != 122 || len == 0) return "";   // ERROR_INSUFFICIENT_BUFFER: it has one
            var sb = new StringBuilder((int)len);
            return GetPackageFamilyName(h, ref len, sb) == 0 ? sb.ToString() : "";
        }
        finally { CloseHandle(h); }
    }
    /// <summary>Is this key held down right now (whichever window has the keyboard)?</summary>
    public static bool KeyDown(int vKey) => (GetAsyncKeyState(vKey) & 0x8000) != 0;
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO mi);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string? cls, string? title);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    public static IntPtr SendMessage(IntPtr h, int msg, int w, int l) => SendMessage(h, msg, (IntPtr)w, (IntPtr)l);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("shell32.dll")] public static extern int SHQueryUserNotificationState(out int state);

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    /// <summary>Seconds since the user last touched the mouse or keyboard.</summary>
    public static double IdleSeconds()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref info) ? unchecked((uint)Environment.TickCount - info.dwTime) / 1000.0 : 0;
    }

    [DllImport("user32.dll")] public static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
    public const uint WDA_EXCLUDEFROMCAPTURE = 0x11;

    public static string ClassName(IntPtr h)
    {
        var sb = new StringBuilder(256);
        GetClassName(h, sb, sb.Capacity);
        return sb.ToString();
    }

    public static string WindowText(IntPtr h)
    {
        var sb = new StringBuilder(512);
        GetWindowText(h, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>
    /// True when a game / video / F11 browser covers the whole monitor that <paramref name="ours"/> is on.
    /// </summary>
    public static bool IsFullscreenAppActive(IntPtr ours) => IsFullscreenAppActiveOnMonitor(ours, ours);

    /// <summary>
    /// True when a game / video / F11 browser covers the whole monitor that <paramref name="monitorWindow"/> is on.
    /// </summary>
    public static bool IsFullscreenAppActiveOnMonitor(IntPtr ours, IntPtr monitorWindow)
    {
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == ours || fg == monitorWindow) return false;

        var cls = ClassName(fg);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow")
            return false;

        const uint MONITOR_DEFAULTTONEAREST = 2;
        var monFg = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
        if (monFg != MonitorFromWindow(monitorWindow, MONITOR_DEFAULTTONEAREST)) return false;

        // D3D exclusive fullscreen or presentation mode on this monitor
        if (SHQueryUserNotificationState(out int state) == 0 && (state == 3 || state == 4))
            return true;

        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monFg, ref mi) || !GetWindowRect(fg, out var r)) return false;

        return r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top &&
               r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom;
    }

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    /// <summary>Move a window in one step (x and y together, in physical pixels): setting WPF's Left
    /// and then Top moves it twice per frame, which shows up as a judder while dragging.</summary>
    public static void MoveTo(IntPtr h, int x, int y)
    {
        const uint SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200, SWP_ASYNCWINDOWPOS = 0x4000;
        SetWindowPos(h, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_ASYNCWINDOWPOS);
    }

    /// <summary>Re-assert "always on top" (some apps / the taskbar push topmost windows down).</summary>
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);

    /// <summary>Is h somewhere above "other" in the window order?</summary>
    public static bool IsAbove(IntPtr h, IntPtr other)
    {
        const uint GW_HWNDPREV = 3;
        for (int i = 0; i < 2000 && other != IntPtr.Zero; i++)
            if ((other = GetWindow(other, GW_HWNDPREV)) == h) return true;
        return false;
    }

    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);

    /// <summary>The window draws its own picture into a device context, all of it (DirectX content too: PW_RENDERFULLCONTENT).</summary>
    public static bool PrintFull(IntPtr h, IntPtr hdc) => PrintWindow(h, hdc, 2);

    /// <summary>
    /// The window a live wallpaper (Wallpaper Engine, Lively) is drawn in, without the desktop's icons and without
    /// any program's window: Progman's own WorkerW (Windows 11 24H2 and later) or the WorkerW behind Progman
    /// (earlier). Zero: none. Only looked up, never changed.
    /// </summary>
    public static IntPtr WallpaperWindow()
    {
        var progman = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Progman", null);
        if (progman != IntPtr.Zero)
        {
            var inner = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
            if (inner != IntPtr.Zero && IsWindowVisible(inner)) return inner;
        }
        for (var w = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "WorkerW", null); w != IntPtr.Zero; w = FindWindowEx(IntPtr.Zero, w, "WorkerW", null))
            if (IsWindowVisible(w) && FindWindowEx(w, IntPtr.Zero, "SHELLDLL_DefView", null) == IntPtr.Zero && GetWindowRect(w, out var r) && r.Right - r.Left > 100) return w;
        return IntPtr.Zero;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);

    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr h, uint flags);
    public static IntPtr RootWindow(IntPtr h) => GetAncestor(h, 2);     // GA_ROOT: the top-level window a child belongs to
    public static IntPtr NextWindow(IntPtr h) => GetWindow(h, 2);       // GW_HWNDNEXT: the one below
    public static IntPtr PreviousWindow(IntPtr h) => GetWindow(h, 3);   // GW_HWNDPREV: the one above

    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
    /// <summary>Kept off the screen by Windows though "visible" (on another desktop, a suspended app's window).</summary>
    public static bool Cloaked(IntPtr h) => DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0;   // DWMWA_CLOAKED

    /// <summary>
    /// Tests, before a picture of the screen: the first window of another program over this one of ours anywhere in
    /// the rectangle (screen pixels), or zero. Windows that let clicks through count too: a picture catches them,
    /// though asking which window is at a point goes past them.
    /// </summary>
    public static IntPtr ForeignAbove(IntPtr ours, RECT area)
    {
        for (var h = PreviousWindow(ours); h != IntPtr.Zero; h = PreviousWindow(h))
        {
            if (!IsWindowVisible(h) || Cloaked(h) || !GetWindowRect(h, out var r)) continue;
            if (r.Right <= area.Left || r.Left >= area.Right || r.Bottom <= area.Top || r.Top >= area.Bottom) continue;
            GetWindowThreadProcessId(h, out uint pid);
            if (pid != (uint)Environment.ProcessId) return h;
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// A program's own window to bring forward, by its process names: the one whose title has <paramref name="hint"/>
    /// (a browser's window with the playing tab), else its first on this desktop, else one on another; zero if none.
    /// </summary>
    public static IntPtr WindowOf(IReadOnlyCollection<string> names, string hint)
    {
        var pids = new HashSet<uint>();
        foreach (var n in names)
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(n)) { pids.Add((uint)p.Id); p.Dispose(); }
        if (pids.Count == 0) return IntPtr.Zero;
        IntPtr here = IntPtr.Zero, away = IntPtr.Zero;
        var sb = new StringBuilder(512);
        for (var h = FindWindowEx(IntPtr.Zero, IntPtr.Zero, null, null); h != IntPtr.Zero; h = FindWindowEx(IntPtr.Zero, h, null, null))
        {
            if (!IsWindowVisible(h) || GetWindow(h, 4) != IntPtr.Zero) continue;   // GW_OWNER: a dialog or a tool window, not the program's own
            GetWindowThreadProcessId(h, out uint pid);
            if (!pids.Contains(pid)) continue;
            sb.Clear();
            if (GetWindowText(h, sb, sb.Capacity) == 0) continue;
            if (hint.Length > 0 && sb.ToString().Contains(hint, StringComparison.OrdinalIgnoreCase)) return h;
            if (Cloaked(h)) { if (away == IntPtr.Zero) away = h; }
            else if (here == IntPtr.Zero) here = h;
        }
        return here != IntPtr.Zero ? here : away;
    }

    /// <summary>
    /// The desktop's own top-level window: the one holding the icons (Progman, or a WorkerW when a live wallpaper
    /// program has put one in between). Only looked up, never changed.
    /// </summary>
    public static IntPtr DesktopWindow()
    {
        var progman = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Progman", null);
        if (progman != IntPtr.Zero && FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) return progman;
        for (var w = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "WorkerW", null); w != IntPtr.Zero; w = FindWindowEx(IntPtr.Zero, w, "WorkerW", null))
            if (FindWindowEx(w, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) return w;
        return progman;
    }

    /// <summary>The taskbars: the main one and one per other screen (when Windows shows the taskbar on all screens).</summary>
    public static IEnumerable<IntPtr> Taskbars()
    {
        var main = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null);
        if (main != IntPtr.Zero) yield return main;
        for (var h = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_SecondaryTrayWnd", null); h != IntPtr.Zero; h = FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null))
            yield return h;
    }

    public static void KeepTopmost(IntPtr h)
    {
        const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200;
        SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    public static void PressKey(byte vk)
    {
        const uint KEYUP = 0x2;
        keybd_event(vk, 0, 0, UIntPtr.Zero);
        keybd_event(vk, 0, KEYUP, UIntPtr.Zero);
    }

    // ------------------------------------------------------------------ the keyboard: layouts, the layout fix

    [DllImport("user32.dll")] public static extern short GetKeyState(int key);
    [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint threadId);
    [DllImport("user32.dll")] private static extern int GetKeyboardLayoutList(int n, [Out] IntPtr[]? list);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, [Out] StringBuilder buffer, int size, uint flags, IntPtr layout);
    [DllImport("user32.dll")] public static extern uint MapVirtualKeyEx(uint code, uint type, IntPtr layout);

    /// <summary>The keyboard layouts the user has (Windows' language list).</summary>
    public static IntPtr[] KeyboardLayouts()
    {
        int n = GetKeyboardLayoutList(0, null);
        if (n <= 0) return [];
        var list = new IntPtr[n];
        n = GetKeyboardLayoutList(n, list);
        return list[..Math.Max(0, n)];
    }

    public delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }
    [DllImport("user32.dll")] public static extern int GetMessage(out MSG msg, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] public static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] public static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();

    [StructLayout(LayoutKind.Sequential)]
    public struct GUITHREADINFO { public int cbSize; public uint flags; public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret; public RECT rcCaret; }
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);

    /// <summary>The control with the keyboard in that thread's windows (zero when it can't be told).</summary>
    public static IntPtr FocusOf(uint thread)
    {
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        return GetGUIThreadInfo(thread, ref info) ? info.hwndFocus : IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RAWINPUTDEVICE { public ushort usUsagePage, usUsage; public uint dwFlags; public IntPtr hwndTarget; }
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint n, uint size);
    [DllImport("user32.dll")] public static extern uint GetRawInputData(IntPtr raw, uint command, IntPtr data, ref uint size, uint headerSize);

    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(IntPtr token, int cls, out int info, int size, out int returned);

    /// <summary>Does the process run as administrator? Null when that can't be told (a protected one, or one above ours).</summary>
    public static bool? IsElevated(uint pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (int)pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            if (!OpenProcessToken(h, 0x0008, out var token)) return null;   // TOKEN_QUERY
            try { return GetTokenInformation(token, 20, out int elevated, 4, out _) ? elevated != 0 : null; }   // TokenElevation
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(h); }
    }

    // ------------------------------------------------------------------ Magnification API (MagCapture)

    [StructLayout(LayoutKind.Sequential)]
    public struct MAGIMAGEHEADER
    {
        public uint Width, Height;
        public Guid Format;
        public uint Stride, Offset;
        public UIntPtr Size;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    public delegate bool MagScalingCallback(IntPtr hwnd, IntPtr src, MAGIMAGEHEADER srcHeader, IntPtr dst, MAGIMAGEHEADER dstHeader, RECT unclipped, RECT clipped, IntPtr dirty);

    public const int WS_EX_LAYERED = 0x80000, WS_POPUP = unchecked((int)0x80000000), WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000;
    public const int MW_FILTERMODE_EXCLUDE = 0;
    [DllImport("Magnification.dll")] public static extern bool MagInitialize();
    [DllImport("Magnification.dll")] public static extern bool MagSetWindowSource(IntPtr hwnd, RECT rect);
    [DllImport("Magnification.dll")] public static extern bool MagSetWindowFilterList(IntPtr hwnd, int mode, int count, IntPtr[] list);
    [DllImport("Magnification.dll")] public static extern bool MagSetImageScalingCallback(IntPtr hwnd, MagScalingCallback cb);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr CreateWindowEx(int ex, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] public static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowDisplayAffinity(IntPtr hwnd, out uint affinity);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string? name);
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSizeEx(IntPtr process, IntPtr minSize, IntPtr maxSize, uint flags);

    /// <summary>
    /// Gently release unused pages back to Windows and optionally run an optimized Gen2 compacting GC
    /// after closing heavy components (WebView2, screen capture, large glass buffers).
    /// </summary>
    public static void TrimWorkingSet(bool collectGc = false)
    {
        if (collectGc)
        {
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
        }
        try { SetProcessWorkingSetSizeEx(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1), 0); }
        catch { /* best-effort OS hint */ }
    }
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern uint GetShortPathName(string longPath, System.Text.StringBuilder shortPath, uint size);
    /// <summary>The 8.3 form of a path ("C:\PROGRA~1\…"), null where the drive keeps none.</summary>
    public static string? ShortPath(string path)
    {
        var sb = new System.Text.StringBuilder(1024);
        uint n = GetShortPathName(path, sb, (uint)sb.Capacity);
        return n > 0 && n < sb.Capacity ? sb.ToString() : null;
    }
    [DllImport("user32.dll")] public static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    public const int WS_EX_NOREDIRECTIONBITMAP = 0x00200000, WS_EX_TRANSPARENT = 0x20, WS_EX_NOACTIVATE = 0x08000000;
    public const uint LWA_ALPHA = 0x2;

    /// <summary>A Direct3D 11 device on the graphics card Windows shows the desktop with (the snowfall draws with it).</summary>
    [DllImport("d3d11.dll")]
    public static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr featureLevels, uint levels, uint sdkVersion,
        out IntPtr device, out int featureLevel, out IntPtr context);

    [ComImport, Guid("8BA5FB08-5195-40e2-AC58-0D989C3A0102"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ID3DBlob
    {
        [PreserveSig] IntPtr GetBufferPointer();
        [PreserveSig] IntPtr GetBufferSize();
    }

    [DllImport("d3dcompiler_47.dll")]
    private static extern int D3DCompile(byte[] srcData, IntPtr srcDataSize, [MarshalAs(UnmanagedType.LPStr)] string? sourceName, IntPtr defines, IntPtr include,
        [MarshalAs(UnmanagedType.LPStr)] string entryPoint, [MarshalAs(UnmanagedType.LPStr)] string target, uint flags1, uint flags2, out ID3DBlob? code, out ID3DBlob? errors);

    /// <summary>
    /// A shader compiled from its HLSL with Windows' own d3dcompiler_47.dll (no build tools needed); throws with the
    /// compiler's message when it can't be.
    /// </summary>
    public static byte[] CompileShader(string source, string entry, string target)
    {
        var src = Encoding.ASCII.GetBytes(source);
        const uint OptimizationLevel3 = 1 << 15;
        int hr = D3DCompile(src, src.Length, entry, IntPtr.Zero, IntPtr.Zero, entry, target, OptimizationLevel3, 0, out var code, out var errors);
        if (hr < 0 || code == null)
            throw new InvalidOperationException(errors != null ? Marshal.PtrToStringAnsi(errors.GetBufferPointer(), (int)errors.GetBufferSize()) : $"hr=0x{hr:X8}");
        var bytes = new byte[(int)code.GetBufferSize()];
        Marshal.Copy(code.GetBufferPointer(), bytes, 0, bytes.Length);
        return bytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DispatcherQueueOptions { public int Size, ThreadType, ApartmentType; }
    /// <summary>A DispatcherQueue on this thread: Windows' composition works only on a thread that has one.</summary>
    [DllImport("CoreMessaging.dll")] public static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out IntPtr controller);

    // ------------------------------------------------------------------ graphics cards

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    public const int DISPLAY_DEVICE_ATTACHED_TO_DESKTOP = 0x1, DISPLAY_DEVICE_PRIMARY_DEVICE = 0x4, DISPLAY_DEVICE_MIRRORING_DRIVER = 0x8;
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool EnumDisplayDevices(string? device, uint index, ref DISPLAY_DEVICE dd, uint flags);

    /// <summary>
    /// The graphics cards in the PC now, the one driving the main screen first. Not the registry's list of
    /// display drivers: a card that was taken out keeps its entry there (a Radeon swapped for a GeForce still
    /// showed as the Radeon).
    /// </summary>
    public static List<string> GraphicsCards()
    {
        var cards = new List<(string Name, int Rank)>();
        try
        {
            var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            for (uint i = 0; EnumDisplayDevices(null, i, ref dd, 0); i++, dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() })
            {
                if ((dd.StateFlags & DISPLAY_DEVICE_MIRRORING_DRIVER) != 0 || string.IsNullOrWhiteSpace(dd.DeviceString)) continue;
                int rank = (dd.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE) != 0 ? 0 : (dd.StateFlags & DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) != 0 ? 1 : 2;
                cards.Add((dd.DeviceString.Trim(), rank));
            }
        }
        catch (Exception e) { Log.Write("graphics cards: " + e.Message); }
        return cards.OrderBy(c => c.Rank).Select(c => c.Name).Distinct().ToList();
    }

    // ------------------------------------------------------------------ where a process runs from

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000, PROCESS_SET_QUOTA = 0x0100, TOKEN_QUERY = 0x0008;
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref int size);

    /// <summary>True when the process token has an elevated administrator integrity level.</summary>
    public static bool IsProcessElevated(IntPtr processHandle)
    {
        if (!OpenProcessToken(processHandle, TOKEN_QUERY, out var token)) return false;
        try
        {
            const int TokenElevation = 20;
            return GetTokenInformation(token, TokenElevation, out int elevated, sizeof(int), out _) && elevated != 0;
        }
        finally { CloseHandle(token); }
    }

    /// <summary>
    /// True when the active foreground window belongs to an elevated process while the island runs non-elevated,
    /// meaning Windows UIPI blocks UI Automation and injected SendInput keystrokes into that window.
    /// </summary>
    public static bool IsForegroundWindowBlockedByUipi()
    {
        try
        {
            if (IsProcessElevated(GetCurrentProcess())) return false;
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            GetWindowThreadProcessId(fg, out uint pid);
            if (pid == 0 || pid == (uint)Environment.ProcessId) return false;
            var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (int)pid);
            if (h == IntPtr.Zero) return Marshal.GetLastWin32Error() == 5;
            try { return IsProcessElevated(h); }
            finally { CloseHandle(h); }
        }
        catch { return false; }
    }

    /// <summary>Gently trims inactive working-set pages from an external process (e.g. background msedgewebview2.exe).</summary>
    public static bool TrimProcessWorkingSet(int pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_SET_QUOTA, false, pid);
        if (h == IntPtr.Zero) return false;
        try { return SetProcessWorkingSetSizeEx(h, new IntPtr(-1), new IntPtr(-1), 0); }
        catch { return false; }
        finally { CloseHandle(h); }
    }

    /// <summary>The full path of a process's program, or "" (limited rights are enough, also for most elevated ones).</summary>
    public static string ProcessPath(uint pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (int)pid);
        if (h == IntPtr.Zero) return "";
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString(0, size) : "";
        }
        finally { CloseHandle(h); }
    }

    public const int WH_MOUSE_LL = 14;
    public const int WM_LBUTTONDOWN = 0x0201;
    public const int SM_CXDOUBLECLK = 36;
    public const int SM_CYDOUBLECLK = 37;

    public delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData, flags, time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll")]
    public static extern uint GetDoubleClickTime();

    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int nIndex);
}
