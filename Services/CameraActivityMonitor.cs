using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DynamicIsland.Services;

/// <summary>
/// Real-time webcam usage monitor backed by Windows Media Foundation's <c>MFCreateSensorActivityMonitor</c>
/// (<c>mfsensorgroup.dll</c>). Works reliably on Windows 11 24H2/25H2/26H2 even when UWP apps such as
/// <c>Microsoft.WindowsCamera</c> stop updating <c>ConsentStore\webcam\LastUsedTimeStart</c>.
/// </summary>
public sealed class CameraActivityMonitor : IDisposable
{
    private const uint MF_VERSION = 0x00020070;

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFStartup(uint version, uint dwFlags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFShutdown();

    [DllImport("mfsensorgroup.dll", ExactSpelling = true)]
    private static extern int MFCreateSensorActivityMonitor(
        [MarshalAs(UnmanagedType.Interface)] IMFSensorActivitiesReportCallback pCallback,
        [MarshalAs(UnmanagedType.Interface)] out IMFSensorActivityMonitor ppActivityMonitor);

    [ComImport, Guid("d0cef145-b3f4-4340-a2e5-7a5080ca05cb"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSensorActivityMonitor
    {
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
    }

    [ComImport, Guid("de5072ee-dbe3-46dc-8a87-b6f631194751"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSensorActivitiesReportCallback
    {
        [PreserveSig] int OnActivitiesReport([MarshalAs(UnmanagedType.Interface)] IMFSensorActivitiesReport sensorActivitiesReport);
    }

    [ComImport, Guid("683f7a5e-4a19-43cd-b1a9-dbf4ab3f7777"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSensorActivitiesReport
    {
        [PreserveSig] int GetCount(out uint pcCount);
        [PreserveSig] int GetActivityReport(uint index, [MarshalAs(UnmanagedType.Interface)] out IMFSensorActivityReport sensorActivityReport);
        [PreserveSig] int GetActivityReportByDeviceName([MarshalAs(UnmanagedType.LPWStr)] string symbolicName, [MarshalAs(UnmanagedType.Interface)] out IMFSensorActivityReport sensorActivityReport);
    }

    [ComImport, Guid("3e8c4be1-a8c2-4528-90de-2851bde5fead"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSensorActivityReport
    {
        [PreserveSig] int GetFriendlyName(IntPtr friendlyName, uint cchFriendlyName, out uint pcchWritten);
        [PreserveSig] int GetSymbolicLink(IntPtr symbolicLink, uint cchSymbolicLink, out uint pcchWritten);
        [PreserveSig] int GetProcessCount(out uint pcCount);
        [PreserveSig] int GetProcessActivity(uint index, [MarshalAs(UnmanagedType.Interface)] out IMFSensorProcessActivity ppProcessActivity);
    }

    [ComImport, Guid("39dc7f4a-b141-4719-813c-a7f46162a2b8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSensorProcessActivity
    {
        [PreserveSig] int GetProcessId(out uint pPid);
        [PreserveSig] int GetStreamingState([MarshalAs(UnmanagedType.Bool)] out bool pfStreaming);
        [PreserveSig] int GetStreamingMode(out int pMode);
        [PreserveSig] int GetReportTime(out long pft);
    }

    [ClassInterface(ClassInterfaceType.None)]
    private sealed class Callback(CameraActivityMonitor owner) : IMFSensorActivitiesReportCallback
    {
        public int OnActivitiesReport(IMFSensorActivitiesReport report)
        {
            owner.HandleReport(report);
            return 0;
        }
    }

    private readonly object _lock = new();
    private IMFSensorActivityMonitor? _monitor;
    private Callback? _callback;
    private bool _mfStarted;
    private bool _disposed;
    private IReadOnlyList<string> _activeApps = [];

    public event Action? Changed;

    public IReadOnlyList<string> ActiveApps
    {
        get { lock (_lock) return _activeApps; }
    }

    public bool IsSupported { get; private set; }

    public void Start()
    {
        lock (_lock)
        {
            if (_disposed || _monitor != null) return;
            try
            {
                if (MFStartup(MF_VERSION, 0) == 0) _mfStarted = true;
                _callback = new Callback(this);
                int hr = MFCreateSensorActivityMonitor(_callback, out var monitor);
                if (hr < 0 || monitor == null)
                {
                    Log.Write($"camera monitor: MFCreateSensorActivityMonitor failed (0x{hr:X8})");
                    CleanupLocked();
                    return;
                }
                _monitor = monitor;
                hr = _monitor.Start();
                if (hr < 0)
                {
                    Log.Write($"camera monitor: Start failed (0x{hr:X8})");
                    CleanupLocked();
                    return;
                }
                IsSupported = true;
            }
            catch (Exception ex)
            {
                Log.Write("camera monitor: unavailable: " + ex.Message);
                CleanupLocked();
            }
        }
    }

    private void HandleReport(IMFSensorActivitiesReport report)
    {
        var names = new List<string>();
        try
        {
            if (report.GetCount(out uint count) >= 0)
            {
                for (uint i = 0; i < count; i++)
                {
                    if (report.GetActivityReport(i, out var activity) < 0 || activity == null) continue;
                    try
                    {
                        if (activity.GetProcessCount(out uint pCount) < 0) continue;
                        for (uint p = 0; p < pCount; p++)
                        {
                            if (activity.GetProcessActivity(p, out var pa) < 0 || pa == null) continue;
                            try
                            {
                                if (pa.GetStreamingState(out bool streaming) >= 0 && streaming &&
                                    pa.GetProcessId(out uint pid) >= 0 && pid != 0)
                                {
                                    var app = FriendlyProcessName((int)pid);
                                    if (!string.IsNullOrWhiteSpace(app) &&
                                        !app.Equals("DynamicIsland", StringComparison.OrdinalIgnoreCase) &&
                                        !names.Contains(app, StringComparer.OrdinalIgnoreCase))
                                    {
                                        names.Add(app);
                                    }
                                }
                            }
                            finally
                            {
                                if (Marshal.IsComObject(pa)) Marshal.ReleaseComObject(pa);
                            }
                        }
                    }
                    finally
                    {
                        if (Marshal.IsComObject(activity)) Marshal.ReleaseComObject(activity);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write("camera monitor: report error: " + ex.Message);
        }

        bool changed;
        lock (_lock)
        {
            changed = !_activeApps.SequenceEqual(names, StringComparer.OrdinalIgnoreCase);
            _activeApps = names;
        }
        if (changed) Changed?.Invoke();
    }

    internal static string FriendlyProcessName(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            var name = proc.ProcessName;
            return MapFriendlyName(name);
        }
        catch
        {
            return $"PID {pid}";
        }
    }

    internal static string MapFriendlyName(string processName) => processName.ToLowerInvariant() switch
    {
        "windowscamera" => "Windows Camera",
        "frameserver" => "Camera",
        "discord" => "Discord",
        "msedge" => "Edge",
        "chrome" => "Chrome",
        "brave" => "Brave",
        "firefox" => "Firefox",
        "obs64" or "obs32" => "OBS Studio",
        "telegram" => "Telegram",
        "zoom" => "Zoom",
        "ms-teams" or "teams" => "Teams",
        _ => processName,
    };

    private void CleanupLocked()
    {
        if (_monitor != null)
        {
            try { _monitor.Stop(); } catch { }
            try { if (Marshal.IsComObject(_monitor)) Marshal.ReleaseComObject(_monitor); } catch { }
            _monitor = null;
        }
        _callback = null;
        if (_mfStarted)
        {
            try { MFShutdown(); } catch { }
            _mfStarted = false;
        }
        IsSupported = false;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            CleanupLocked();
            _activeApps = [];
        }
    }
}
