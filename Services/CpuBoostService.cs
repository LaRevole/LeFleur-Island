using System.Runtime.InteropServices;

namespace DynamicIsland.Services;

/// <summary>
/// Reads and sets Windows Processor Performance Boost Mode (<c>PERFBOOSTMODE</c>) on the active power scheme
/// directly via <c>powrprof.dll</c> — separately for AC (plugged in) and DC (battery), without spawning powercfg.exe.
/// </summary>
public static class CpuBoostService
{
    public const int ModeDisabled = 0;
    public const int ModeEnabled = 1;
    public const int ModeAggressive = 2;
    public const int ModeEfficientEnabled = 3;

    public static readonly Guid SubProcessor = new("54533251-82be-4824-96c1-47b60b740d00");
    public static readonly Guid PerfBoostMode = new("be337238-0d82-4146-a960-4f3749d470c7");

    /// <summary>Compact set of 4 modes shown in the System tab UI.</summary>
    public static readonly (int Index, string ShortLabel, string FullLabel)[] CompactModes =
    [
        (ModeDisabled, "Выкл", "Отключён"),
        (ModeEfficientEnabled, "Эффект.", "Эффективный включённый"),
        (ModeEnabled, "Вкл", "Включён"),
        (ModeAggressive, "Агресс.", "Агрессивный"),
    ];

    public static string ModeName(int? mode) => mode switch
    {
        0 => L.T("Отключён"),
        1 => L.T("Включён"),
        2 => L.T("Агрессивный"),
        3 => L.T("Эффективный вкл."),
        4 => L.T("Эффективный агресс."),
        5 => L.T("Агресс. (гарант.)"),
        6 => L.T("Эффект. агресс. (гарант.)"),
        null => "—",
        _ => mode.Value.ToString(),
    };

    public static long CurrentBootEpochSeconds() =>
        CurrentBootEpochSeconds(DateTimeOffset.UtcNow, Environment.TickCount64);

    public static long CurrentBootEpochSeconds(DateTimeOffset utcNow, long tickCount64Ms) =>
        (utcNow - TimeSpan.FromMilliseconds(Math.Max(0, tickCount64Ms))).ToUnixTimeSeconds();

    /// <summary>
    /// True when reset-on-boot is enabled and Windows has rebooted since <paramref name="lastBootEpoch"/>
    /// (with a small tolerance to avoid false positives from NTP/clock adjustments).
    /// </summary>
    public static bool ShouldResetForBoot(long? lastBootEpoch, long currentBootEpoch, bool resetEnabled, long toleranceSeconds = 15)
    {
        if (!resetEnabled) return false;
        if (lastBootEpoch is not { } prev) return true;
        return Math.Abs(currentBootEpoch - prev) > toleranceSeconds;
    }

    // ------------------------------------------------------------------ powrprof.dll

    private const uint ERROR_SUCCESS = 0;

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadACValueIndex(
        IntPtr rootPowerKey,
        ref Guid schemeGuid,
        ref Guid subGroupOfPowerSettingsGuid,
        ref Guid powerSettingGuid,
        out uint acValueIndex);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadDCValueIndex(
        IntPtr rootPowerKey,
        ref Guid schemeGuid,
        ref Guid subGroupOfPowerSettingsGuid,
        ref Guid powerSettingGuid,
        out uint dcValueIndex);

    [DllImport("powrprof.dll")]
    private static extern uint PowerWriteACValueIndex(
        IntPtr rootPowerKey,
        ref Guid schemeGuid,
        ref Guid subGroupOfPowerSettingsGuid,
        ref Guid powerSettingGuid,
        uint acValueIndex);

    [DllImport("powrprof.dll")]
    private static extern uint PowerWriteDCValueIndex(
        IntPtr rootPowerKey,
        ref Guid schemeGuid,
        ref Guid subGroupOfPowerSettingsGuid,
        ref Guid powerSettingGuid,
        uint dcValueIndex);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    public readonly record struct State(int? Ac, int? Dc)
    {
        public bool Available => Ac.HasValue || Dc.HasValue;
    }

    public static State Read()
    {
        if (!OperatingSystem.IsWindows()) return default;
        if (PowerGetActiveScheme(IntPtr.Zero, out var ptr) != ERROR_SUCCESS || ptr == IntPtr.Zero)
            return default;
        try
        {
            var scheme = Marshal.PtrToStructure<Guid>(ptr);
            var sub = SubProcessor;
            var setting = PerfBoostMode;
            int? ac = PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, out uint acVal) == ERROR_SUCCESS ? (int)acVal : null;
            int? dc = PowerReadDCValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, out uint dcVal) == ERROR_SUCCESS ? (int)dcVal : null;
            return new State(ac, dc);
        }
        catch (Exception ex)
        {
            Log.Write("cpu boost read: " + ex.Message);
            return default;
        }
        finally
        {
            LocalFree(ptr);
        }
    }

    public static bool SetAc(int mode) => Write(setAc: true, setDc: false, mode);
    public static bool SetDc(int mode) => Write(setAc: false, setDc: true, mode);
    public static bool SetBoth(int mode) => Write(setAc: true, setDc: true, mode);

    private static bool Write(bool setAc, bool setDc, int mode)
    {
        if (!OperatingSystem.IsWindows() || mode < 0 || mode > 6) return false;
        if (PowerGetActiveScheme(IntPtr.Zero, out var ptr) != ERROR_SUCCESS || ptr == IntPtr.Zero)
            return false;
        try
        {
            var scheme = Marshal.PtrToStructure<Guid>(ptr);
            var sub = SubProcessor;
            var setting = PerfBoostMode;
            uint val = (uint)mode;
            bool ok = true;
            if (setAc && PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, val) != ERROR_SUCCESS)
                ok = false;
            if (setDc && PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, val) != ERROR_SUCCESS)
                ok = false;
            if (!ok) return false;
            return PowerSetActiveScheme(IntPtr.Zero, ref scheme) == ERROR_SUCCESS;
        }
        catch (Exception ex)
        {
            Log.Write("cpu boost write: " + ex.Message);
            return false;
        }
        finally
        {
            LocalFree(ptr);
        }
    }
}
