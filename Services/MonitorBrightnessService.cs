using System.Runtime.InteropServices;

namespace DynamicIsland.Services;

/// <summary>
/// Reads and sets external monitor brightness over DDC/CI (dxva2.dll).
/// Always releases physical monitor handles promptly to prevent handle leaks.
/// </summary>
public static class MonitorBrightnessService
{
    public sealed record MonitorInfo(
        int Index,
        string Name,
        uint Min,
        uint Current,
        uint Max)
    {
        public int Percent => Max > Min
            ? (int)Math.Clamp(Math.Round((Current - Min) * 100.0 / (Max - Min)), 0, 100)
            : 0;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szPhysicalMonitorDescription;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint pdwNumberOfPhysicalMonitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(
        IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool DestroyPhysicalMonitors(
        uint dwPhysicalMonitorArraySize, [In] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetMonitorBrightness(
        IntPtr hMonitor, out uint pdwMinimumBrightness, out uint pdwCurrentBrightness, out uint pdwMaximumBrightness);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool SetMonitorBrightness(IntPtr hMonitor, uint dwNewBrightness);

    public static uint PercentToRaw(int percent, uint min, uint max)
    {
        if (max <= min) return min;
        int p = Math.Clamp(percent, 0, 100);
        return min + (uint)Math.Round((max - min) * (p / 100.0));
    }

    private static List<IntPtr> EnumHMonitors()
    {
        var list = new List<IntPtr>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref RECT _, IntPtr _) =>
        {
            list.Add(hMon);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>Lists all DDC/CI-capable monitors with their current brightness range (call off the UI thread).</summary>
    public static List<MonitorInfo> ListMonitors()
    {
        var result = new List<MonitorInfo>();
        int idx = 0;
        try
        {
            foreach (var hMon in EnumHMonitors())
            {
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) || count == 0)
                    continue;
                var arr = new PHYSICAL_MONITOR[count];
                if (!GetPhysicalMonitorsFromHMONITOR(hMon, count, arr))
                    continue;
                try
                {
                    foreach (var pm in arr)
                    {
                        if (GetMonitorBrightness(pm.hPhysicalMonitor, out uint min, out uint cur, out uint max) && max > min)
                        {
                            var name = string.IsNullOrWhiteSpace(pm.szPhysicalMonitorDescription)
                                ? L.F("Монитор {0}", idx + 1)
                                : pm.szPhysicalMonitorDescription.Trim();
                            result.Add(new MonitorInfo(idx, name, min, cur, max));
                        }
                        idx++;
                    }
                }
                finally
                {
                    DestroyPhysicalMonitors(count, arr);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write("ddc list: " + ex.Message);
        }
        return result;
    }

    /// <summary>Sets brightness (0..100%) on the monitor matching <paramref name="targetIndex"/> (call off the UI thread).</summary>
    public static bool SetBrightnessPercent(int targetIndex, int percent)
    {
        int idx = 0;
        try
        {
            foreach (var hMon in EnumHMonitors())
            {
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) || count == 0)
                    continue;
                var arr = new PHYSICAL_MONITOR[count];
                if (!GetPhysicalMonitorsFromHMONITOR(hMon, count, arr))
                    continue;
                try
                {
                    foreach (var pm in arr)
                    {
                        if (idx == targetIndex)
                        {
                            if (!GetMonitorBrightness(pm.hPhysicalMonitor, out uint min, out _, out uint max) || max <= min)
                                return false;
                            return SetMonitorBrightness(pm.hPhysicalMonitor, PercentToRaw(percent, min, max));
                        }
                        idx++;
                    }
                }
                finally
                {
                    DestroyPhysicalMonitors(count, arr);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write("ddc set: " + ex.Message);
        }
        return false;
    }
}
