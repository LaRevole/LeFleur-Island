using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace DynamicIsland.Services;

/// <summary>
/// Pins / unpins arbitrary top-level Windows windows as Topmost while respecting Z-order priority:
/// LFI island &amp; toasts &gt; existing topmost overlays/flags (e.g. Punto Switcher) &gt; pinned windows &gt; normal windows.
/// </summary>
public sealed class PinWindowService
{
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const int WS_EX_TOPMOST = 0x0008;
    private const int WS_EX_TOOLWINDOW = 0x0080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const uint GW_HWNDNEXT = 2;

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetTopWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    internal sealed record SavedPin(long Hwnd, uint Pid);

    private readonly HashSet<IntPtr> _pinned = [];
    private readonly Dictionary<IntPtr, uint> _pinnedPids = [];
    private readonly object _lock = new();
    private readonly string _statePath;

    public PinWindowService(string? statePath = null)
    {
        _statePath = statePath ?? Path.Combine(
            Path.GetDirectoryName(Settings.FilePath) ?? AppContext.BaseDirectory,
            "pinned-windows.json");
    }

    public event Action? Changed;

    private static readonly UTF8Encoding Utf8NoBom = new(false);

    internal static string SerializePins(IEnumerable<SavedPin> pins) =>
        JsonSerializer.Serialize(pins.ToList());

    internal static List<SavedPin> DeserializePins(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<SavedPin>>(json) ?? []; }
        catch { return []; }
    }

    private void SaveState(List<SavedPin> snapshot)
    {
        try
        {
            if (snapshot.Count == 0)
            {
                if (File.Exists(_statePath)) File.Delete(_statePath);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(_statePath)!);
            string tmp = _statePath + ".tmp";
            File.WriteAllText(tmp, SerializePins(snapshot), Utf8NoBom);
            File.Move(tmp, _statePath, overwrite: true);
        }
        catch (Exception ex) { Log.Write("pin state save: " + ex.Message); }
    }

    private List<SavedPin> SnapshotPinsLocked() =>
        _pinned.Select(h => new SavedPin(h.ToInt64(), _pinnedPids.GetValueOrDefault(h))).ToList();

    /// <summary>
    /// Re-adopts any windows that were pinned before an unclean exit / kill and are still alive, topmost,
    /// and owned by the exact same process ID. Returns the number of restored windows.
    /// </summary>
    public int Restore(IntPtr islandHwnd = default)
    {
        List<SavedPin> saved;
        try
        {
            if (!File.Exists(_statePath)) return 0;
            saved = DeserializePins(File.ReadAllText(_statePath, Utf8NoBom));
        }
        catch { return 0; }
        if (saved.Count == 0) return 0;

        uint ownPid = (uint)Environment.ProcessId;
        int restored = 0;
        List<SavedPin> snapshot;
        lock (_lock)
        {
            foreach (var entry in saved)
            {
                var h = new IntPtr(entry.Hwnd);
                if (h == IntPtr.Zero || !Native.IsWindow(h)) continue;
                if ((Native.GetWindowLong(h, Native.GWL_EXSTYLE) & WS_EX_TOPMOST) == 0) continue;
                Native.GetWindowThreadProcessId(h, out uint pid);
                if (entry.Pid != 0 && pid != entry.Pid) continue; // recycled HWND guard
                if (!CanPinWindow(h, Native.ClassName(h), pid, ownPid)) continue;
                if (_pinned.Add(h))
                {
                    _pinnedPids[h] = pid;
                    restored++;
                }
            }
            snapshot = SnapshotPinsLocked();
        }

        if (snapshot.Count != saved.Count) SaveState(snapshot);
        if (restored > 0)
        {
            Log.Write($"pin: restored {restored} window(s) from previous session");
            Changed?.Invoke();
        }
        return restored;
    }

    public static bool CanPinWindow(IntPtr hwnd, string className, uint windowPid, uint ownPid)
    {
        if (hwnd == IntPtr.Zero || windowPid == 0 || windowPid == ownPid) return false;
        return className is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow");
    }

    /// <summary>
    /// True when a topmost window should remain ABOVE user-pinned windows (our island/toasts and compact
    /// floating topmost overlays/flags like Punto Switcher, OSDs, etc.).
    /// </summary>
    internal static bool IsPriorityOverlay(int exStyle, string className, int width, int height, uint windowPid, uint ownPid, bool isPinnedByUs)
    {
        if (isPinnedByUs) return false;
        if ((exStyle & WS_EX_TOPMOST) == 0) return false;
        if (windowPid == ownPid) return true;
        if (className is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "XamlExplorerHostIslandWindow") return true;
        if ((exStyle & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) != 0) return true;
        return width > 0 && height > 0 && width <= 360 && height <= 180;
    }

    /// <summary>
    /// Finds the lowest visible topmost priority window (island / floating overlay / flag) so a pinned window
    /// is placed right behind it instead of jumping to the very top of the Z-order.
    /// </summary>
    private IntPtr FindInsertAfterAnchor(IntPtr targetHwnd, IntPtr islandHwnd)
    {
        uint ownPid = (uint)Environment.ProcessId;
        HashSet<IntPtr> pinnedSnapshot;
        lock (_lock) pinnedSnapshot = [.. _pinned];

        IntPtr anchor = islandHwnd;
        for (var h = GetTopWindow(IntPtr.Zero); h != IntPtr.Zero; h = GetWindow(h, GW_HWNDNEXT))
        {
            if (h == targetHwnd) continue;
            int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
            if ((ex & WS_EX_TOPMOST) == 0) break;   // exited the topmost band
            if (!Native.IsWindowVisible(h) || Native.Cloaked(h)) continue;
            Native.GetWindowThreadProcessId(h, out uint pid);
            if (!Native.GetWindowRect(h, out var r)) continue;
            int w = r.Right - r.Left, ht = r.Bottom - r.Top;
            if (IsPriorityOverlay(ex, Native.ClassName(h), w, ht, pid, ownPid, pinnedSnapshot.Contains(h)))
                anchor = h;
        }
        return anchor != IntPtr.Zero ? anchor : HWND_TOPMOST;
    }

    private void PlacePinned(IntPtr hwnd, IntPtr islandHwnd)
    {
        var after = FindInsertAfterAnchor(hwnd, islandHwnd);
        // If placing behind a topmost window fails for any reason, fall back safely to HWND_TOPMOST.
        if (!SetWindowPos(hwnd, after, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE) && after != HWND_TOPMOST)
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    public int Count
    {
        get
        {
            lock (_lock) return _pinned.Count;
        }
    }

    public IReadOnlyList<string> PinnedTitles()
    {
        List<IntPtr> snapshot;
        lock (_lock) snapshot = _pinned.ToList();
        var titles = new List<string>(snapshot.Count);
        foreach (var h in snapshot)
        {
            if (!Native.IsWindow(h)) continue;
            var t = Native.WindowText(h).Trim();
            titles.Add(t.Length > 0 ? t : Native.ClassName(h));
        }
        return titles;
    }

    /// <summary>Toggles Topmost on <paramref name="hwnd"/>. Returns (Success, IsNowPinned, Title).</summary>
    public (bool Ok, bool Pinned, string Title) Toggle(IntPtr hwnd, IntPtr islandHwnd = default)
    {
        if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd)) return (false, false, "");
        Native.GetWindowThreadProcessId(hwnd, out uint pid);
        var cls = Native.ClassName(hwnd);
        if (!CanPinWindow(hwnd, cls, pid, (uint)Environment.ProcessId))
            return (false, false, "");

        var root = Native.RootWindow(hwnd);
        if (root != IntPtr.Zero) hwnd = root;

        bool isTopmost = (Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;
        bool targetPin;
        lock (_lock)
            targetPin = !(_pinned.Contains(hwnd) || isTopmost);

        List<SavedPin> stateSnapshot;
        if (targetPin)
        {
            var anchor = FindInsertAfterAnchor(hwnd, islandHwnd);
            // First promote into the topmost band directly behind the anchor (zero flash over the island/flag).
            bool ok = SetWindowPos(hwnd, anchor, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            if (!ok && anchor != HWND_TOPMOST)
                ok = SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            if (!ok) return (false, false, "");
            lock (_lock)
            {
                _pinned.Add(hwnd);
                _pinnedPids[hwnd] = pid;
                stateSnapshot = SnapshotPinsLocked();
            }
        }
        else
        {
            bool ok = SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            if (!ok) return (false, true, "");
            lock (_lock)
            {
                _pinned.Remove(hwnd);
                _pinnedPids.Remove(hwnd);
                stateSnapshot = SnapshotPinsLocked();
            }
        }

        SaveState(stateSnapshot);
        var title = Native.WindowText(hwnd).Trim();
        if (title.Length == 0) title = cls;
        Changed?.Invoke();
        return (true, targetPin, title);
    }

    /// <summary>
    /// Drops destroyed or externally unpinned windows from tracking and gently pushes any pinned window
    /// that rose above the island or priority overlays (e.g. Punto Switcher flag) back behind them.
    /// </summary>
    public void Prune(IntPtr islandHwnd = default)
    {
        bool changed = false;
        List<IntPtr> alive;
        List<SavedPin> stateSnapshot = [];
        lock (_lock)
        {
            foreach (var h in _pinned.ToList())
            {
                if (!Native.IsWindow(h) || (Native.GetWindowLong(h, Native.GWL_EXSTYLE) & WS_EX_TOPMOST) == 0)
                {
                    _pinned.Remove(h);
                    _pinnedPids.Remove(h);
                    changed = true;
                }
            }
            alive = _pinned.ToList();
            if (changed) stateSnapshot = SnapshotPinsLocked();
        }
        if (changed) SaveState(stateSnapshot);

        if (alive.Count > 0 && islandHwnd != IntPtr.Zero)
        {
            foreach (var h in alive)
            {
                var anchor = FindInsertAfterAnchor(h, islandHwnd);
                if (anchor != IntPtr.Zero && anchor != HWND_TOPMOST && Native.IsAbove(h, anchor))
                    PlacePinned(h, islandHwnd);
            }
        }

        if (changed) Changed?.Invoke();
    }

    public int UnpinAll()
    {
        List<IntPtr> snapshot;
        lock (_lock)
        {
            snapshot = _pinned.ToList();
            _pinned.Clear();
            _pinnedPids.Clear();
        }
        SaveState([]);
        int count = 0;
        foreach (var h in snapshot)
        {
            if (Native.IsWindow(h) && SetWindowPos(h, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE))
                count++;
        }
        if (snapshot.Count > 0) Changed?.Invoke();
        return count;
    }
}
