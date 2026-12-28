using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace DynamicIsland.Services;

/// <summary>
/// "Clean desktop": the Windows taskbar hides itself until you touch the bottom edge, and the desktop
/// icons are hidden, so only the wallpaper, the island and the dock remain. Both are undone when the
/// mode is switched off; icon positions can also be saved and restored so Windows never scatters them.
/// </summary>
public static class CleanDesktop
{
    public sealed record IconPosition(int X, int Y);

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("shell32.dll")] private static extern IntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? cls, string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? name);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr VirtualAllocEx(IntPtr proc, IntPtr addr, IntPtr size, uint type, uint protect);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool VirtualFreeEx(IntPtr proc, IntPtr addr, IntPtr size, uint type);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ReadProcessMemory(IntPtr proc, IntPtr addr, byte[] buf, IntPtr size, out IntPtr read);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool WriteProcessMemory(IntPtr proc, IntPtr addr, byte[] buf, IntPtr size, out IntPtr written);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    private const uint ABM_GETSTATE = 4, ABM_SETSTATE = 10;
    private const int ABS_AUTOHIDE = 1, ABS_ALWAYSONTOP = 2;

    private const uint ProcessVmAccess = 0x0008 | 0x0010 | 0x0020; // VM_OPERATION | VM_READ | VM_WRITE
    private const uint MemCommitReserve = 0x3000;
    private const uint MemRelease = 0x8000;
    private const uint PageReadWrite = 0x04;
    private const uint LvmGetItemCount = 0x1004;
    private const uint LvmSetItemPosition = 0x100F;
    private const uint LvmGetItemPosition = 0x1010;
    private const uint LvmGetItemTextW = 0x1073;
    private const int MaxIcons = 2000;
    private const int MaxNameChars = 260;

    internal static string SnapshotPath { get; set; } = Path.Combine(
        Path.GetDirectoryName(Settings.FilePath) ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "desktop-icons.json");

    private static IntPtr Taskbar => FindWindow("Shell_TrayWnd", null);

    public static bool TaskbarAutoHide
    {
        get
        {
            var d = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = Taskbar };
            return ((long)SHAppBarMessage(ABM_GETSTATE, ref d) & ABS_AUTOHIDE) != 0;
        }
        set
        {
            var d = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = Taskbar, lParam = value ? ABS_AUTOHIDE : ABS_ALWAYSONTOP };
            SHAppBarMessage(ABM_SETSTATE, ref d);
        }
    }

    /// <summary>The list view that draws the desktop icons (it lives under Progman or a WorkerW).</summary>
    private static IntPtr DesktopIcons()
    {
        IntPtr view = FindWindowEx(FindWindow("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
        if (view == IntPtr.Zero)
        {
            EnumWindows((w, _) =>
            {
                var v = FindWindowEx(w, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (v != IntPtr.Zero) { view = v; return false; }
                return true;
            }, IntPtr.Zero);
        }
        return view == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
    }

    public static bool IconsVisible
    {
        get { var h = DesktopIcons(); return h == IntPtr.Zero || IsWindowVisible(h); }
        set { var h = DesktopIcons(); if (h != IntPtr.Zero) ShowWindow(h, value ? 5 : 0); }
    }

    /// <summary>
    /// Turn the mode on or off. When switching off, the taskbar and icons go back to how the user had them
    /// (<paramref name="taskbarWasAutoHide"/>, <paramref name="iconsWereVisible"/>), not to some default.
    /// </summary>
    public static void Apply(bool on, bool taskbarWasAutoHide, bool iconsWereVisible)
    {
        try
        {
            if (on && IconsVisible)
                SaveSnapshotToDisk();

            // the taskbar stays as the user has it; only the icons go
            IconsVisible = !on && iconsWereVisible;

            if (!on && iconsWereVisible)
                RestoreSnapshotFromDisk();
        }
        catch (Exception e) { Log.Write("clean desktop: " + e.Message); }
    }

    /// <summary>Reads all current desktop icon coordinates from Explorer's SysListView32.</summary>
    public static Dictionary<string, IconPosition> ReadIconPositions()
    {
        var result = new Dictionary<string, IconPosition>(StringComparer.Ordinal);
        foreach (var item in ReadIconsInternal())
            result[item.Key] = new IconPosition(item.X, item.Y);
        return result;
    }

    /// <summary>Restores saved desktop icon coordinates for any matching icons that moved.</summary>
    public static int RestoreIconPositions(IReadOnlyDictionary<string, IconPosition>? saved)
    {
        if (saved == null || saved.Count == 0) return 0;
        IntPtr listView = DesktopIcons();
        if (listView == IntPtr.Zero) return 0;

        int restored = 0;
        try
        {
            foreach (var item in ReadIconsInternal())
            {
                if (saved.TryGetValue(item.Key, out var pos) && (pos.X != item.X || pos.Y != item.Y))
                {
                    SendMessage(listView, LvmSetItemPosition, item.Index, PackPosition(pos.X, pos.Y));
                    restored++;
                }
            }
            if (restored > 0) Log.Write($"clean desktop: restored {restored} icon positions");
        }
        catch (Exception ex) { Log.Write("clean desktop: restore icons: " + ex.Message); }
        return restored;
    }

    /// <summary>Saves the current desktop icon layout to JSON on disk. Returns count of icons saved.</summary>
    public static int SaveSnapshotToDisk(string? path = null)
    {
        var positions = ReadIconPositions();
        if (positions.Count == 0) return 0;
        SaveSnapshot(positions, path);
        Log.Write($"clean desktop: saved {positions.Count} icon positions");
        return positions.Count;
    }

    /// <summary>Loads and applies the saved desktop icon layout from disk. Returns count of icons moved.</summary>
    public static int RestoreSnapshotFromDisk(string? path = null)
    {
        var saved = LoadSnapshot(path);
        return saved.Count == 0 ? 0 : RestoreIconPositions(saved);
    }

    internal static void SaveSnapshot(IReadOnlyDictionary<string, IconPosition> positions, string? path = null)
    {
        string target = path ?? SnapshotPath;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        string json = JsonSerializer.Serialize(positions, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(target, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    internal static Dictionary<string, IconPosition> LoadSnapshot(string? path = null)
    {
        string target = path ?? SnapshotPath;
        try
        {
            if (!File.Exists(target)) return [];
            return JsonSerializer.Deserialize<Dictionary<string, IconPosition>>(File.ReadAllText(target)) ?? [];
        }
        catch (Exception ex)
        {
            Log.Write("clean desktop: load snapshot: " + ex.Message);
            return [];
        }
    }

    internal static string DisambiguateName(string rawName, HashSet<string> used)
    {
        string candidate = rawName;
        int suffix = 1;
        while (!used.Add(candidate))
            candidate = $"{rawName}#{++suffix}";
        return candidate;
    }

    internal static IntPtr PackPosition(int x, int y) => (IntPtr)((y << 16) | (x & 0xFFFF));

    private static List<(string Key, int Index, int X, int Y)> ReadIconsInternal()
    {
        var list = new List<(string, int, int, int)>();
        var usedKeys = new HashSet<string>(StringComparer.Ordinal);
        IntPtr listView = DesktopIcons();
        if (listView == IntPtr.Zero) return list;

        GetWindowThreadProcessId(listView, out uint pid);
        if (pid == 0) return list;

        IntPtr proc = OpenProcess(ProcessVmAccess, false, pid);
        if (proc == IntPtr.Zero) return list;

        IntPtr remote = VirtualAllocEx(proc, IntPtr.Zero, 4096, MemCommitReserve, PageReadWrite);
        if (remote == IntPtr.Zero)
        {
            CloseHandle(proc);
            return list;
        }

        try
        {
            int count = (int)SendMessage(listView, LvmGetItemCount, IntPtr.Zero, IntPtr.Zero);
            byte[] pointBuf = new byte[8];
            byte[] textBuf = new byte[MaxNameChars * 2];
            byte[] lvItem = new byte[96];

            for (int i = 0; i < count && i < MaxIcons; i++)
            {
                if (SendMessage(listView, LvmGetItemPosition, i, remote) == IntPtr.Zero)
                    continue;
                if (!ReadProcessMemory(proc, remote, pointBuf, 8, out _))
                    continue;

                Array.Clear(lvItem);
                BitConverter.GetBytes(1).CopyTo(lvItem, 0);                 // mask = LVIF_TEXT
                BitConverter.GetBytes(i).CopyTo(lvItem, 4);                 // iItem
                BitConverter.GetBytes(remote.ToInt64() + 1024).CopyTo(lvItem, 24); // pszText (x64 offset)
                BitConverter.GetBytes(MaxNameChars).CopyTo(lvItem, 32);     // cchTextMax

                WriteProcessMemory(proc, remote + 256, lvItem, lvItem.Length, out _);
                int charLen = (int)SendMessage(listView, LvmGetItemTextW, i, remote + 256);
                Array.Clear(textBuf);
                ReadProcessMemory(proc, remote + 1024, textBuf, textBuf.Length, out _);

                string rawName = Encoding.Unicode.GetString(textBuf, 0, Math.Clamp(charLen, 0, MaxNameChars) * 2);
                string key = DisambiguateName(rawName, usedKeys);
                list.Add((key, i, BitConverter.ToInt32(pointBuf, 0), BitConverter.ToInt32(pointBuf, 4)));
            }
        }
        catch (Exception ex)
        {
            Log.Write("clean desktop: read icons: " + ex.Message);
        }
        finally
        {
            VirtualFreeEx(proc, remote, IntPtr.Zero, MemRelease);
            CloseHandle(proc);
        }
        return list;
    }
}
