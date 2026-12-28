using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DynamicIsland.Services;

/// <summary>
/// Detects when a minimized or background game flashes its taskbar button (typically "Match found!")
/// via the existing <c>SHELLHOOK</c> (<c>HSHELL_FLASH</c>) message — zero polling overhead and zero memory reading.
/// </summary>
public sealed class MatchFoundService
{
    public sealed record MatchAlert(string GameName, IntPtr Window);

    public static readonly TimeSpan MinProcessAge = TimeSpan.FromSeconds(25);
    public static readonly TimeSpan AlertCooldown = TimeSpan.FromSeconds(25);

    private static readonly Dictionary<string, string> KnownGames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cs2"] = "Counter-Strike 2",
        ["csgo"] = "Counter-Strike",
        ["dota2"] = "Dota 2",
        ["VALORANT-Win64-Shipping"] = "Valorant",
        ["RiotClientServices"] = "Valorant",
        ["LeagueClientUx"] = "League of Legends",
        ["LeagueClient"] = "League of Legends",
        ["project8"] = "Deadlock",
        ["deadlock"] = "Deadlock",
        ["r5apex"] = "Apex Legends",
        ["r5apex_dx12"] = "Apex Legends",
        ["FortniteClient-Win64-Shipping"] = "Fortnite",
        ["TslGame"] = "PUBG",
        ["RainbowSix"] = "Rainbow Six Siege",
        ["RainbowSix_Vulkan"] = "Rainbow Six Siege",
        ["Overwatch"] = "Overwatch 2",
        ["Marvel-Win64-Shipping"] = "Marvel Rivals",
        ["cod"] = "Call of Duty",
        ["tf_win64"] = "Team Fortress 2",
        ["RocketLeague"] = "Rocket League",
        ["RustClient"] = "Rust",
        ["Warface"] = "Warface",
        ["aces"] = "War Thunder",
        ["WorldOfTanks"] = "World of Tanks",
        ["Tanki"] = "Tanki",
    };

    private const int SwRestore = 9;

    private readonly HashSet<int> _seenForegroundPids = [];
    private readonly Dictionary<string, DateTime> _lastAlertAt = new(StringComparer.OrdinalIgnoreCase);
    private int _lastForegroundPid;

    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);

    /// <summary>Returns a friendly game name if the process is a known multiplayer game, otherwise null.</summary>
    public static string? FriendlyGameName(string? processName) =>
        processName != null && KnownGames.TryGetValue(processName, out var name) ? name : null;

    /// <summary>Clears tracked PIDs and cooldowns when the feature is turned off.</summary>
    public void Reset()
    {
        _seenForegroundPids.Clear();
        _lastAlertAt.Clear();
        _lastForegroundPid = 0;
    }

    /// <summary>Tracks known games that the user has actually brought to the foreground at least once.</summary>
    public void ObserveForegroundWindow(IntPtr foregroundWindow)
    {
        if (foregroundWindow == IntPtr.Zero) return;
        Native.GetWindowThreadProcessId(foregroundWindow, out uint pid);
        if (pid == 0 || (int)pid == _lastForegroundPid) return;
        _lastForegroundPid = (int)pid;

        try
        {
            using var proc = Process.GetProcessById((int)pid);
            RecordForegroundGame((int)pid, proc.ProcessName);
        }
        catch { /* process exited */ }
    }

    internal void RecordForegroundGame(int pid, string? processName)
    {
        if (pid > 0 && FriendlyGameName(processName) != null)
            _seenForegroundPids.Add(pid);
    }

    /// <summary>Evaluates a live <c>HSHELL_FLASH</c> event for a window handle.</summary>
    public MatchAlert? HandleShellFlash(IntPtr window, IntPtr foregroundWindow)
    {
        if (window == IntPtr.Zero || window == foregroundWindow) return null;

        Native.GetWindowThreadProcessId(window, out uint pid);
        if (pid == 0) return null;

        string procName;
        TimeSpan age;
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            procName = proc.ProcessName;
            age = TimeSpan.FromMinutes(10);
            try { age = DateTime.Now - proc.StartTime; } catch { /* access denied: skip age filter */ }
        }
        catch { return null; }

        return EvaluateFlash(window, foregroundWindow, (int)pid, procName, age, DateTime.Now);
    }

    internal MatchAlert? EvaluateFlash(
        IntPtr window,
        IntPtr foregroundWindow,
        int pid,
        string? processName,
        TimeSpan processAge,
        DateTime now)
    {
        if (window == IntPtr.Zero || window == foregroundWindow) return null;

        string? game = FriendlyGameName(processName);
        if (game == null) return null;
        if (processAge < MinProcessAge)
        {
            Log.Write($"match found skip: {game} age={processAge.TotalSeconds:0}s < {MinProcessAge.TotalSeconds:0}s");
            return null;
        }
        if (!_seenForegroundPids.Contains(pid))
        {
            Log.Write($"match found skip: {game} pid={pid} not seen in foreground");
            return null;
        }

        if (_lastAlertAt.TryGetValue(game, out var last) && now - last < AlertCooldown)
            return null;

        _lastAlertAt[game] = now;
        return new MatchAlert(game, window);
    }

    /// <summary>Restores (if minimized) and focuses the flashing game window.</summary>
    public static void FocusGameWindow(IntPtr window)
    {
        if (window == IntPtr.Zero || !IsWindow(window)) return;
        if (IsIconic(window)) ShowWindow(window, SwRestore);
        SetForegroundWindow(window);
    }
}
