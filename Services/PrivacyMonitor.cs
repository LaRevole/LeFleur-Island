using System.IO;
using Microsoft.Win32;

namespace DynamicIsland.Services;

/// <summary>
/// Which apps use the microphone / camera right now. Windows records it in
/// CapabilityAccessManager\ConsentStore (LastUsedTimeStop == 0 while in use) - the same data the
/// taskbar mic icon uses.
/// </summary>
public static class PrivacyMonitor
{
    public sealed record Usage(IReadOnlyList<string> Mic, IReadOnlyList<string> Camera);

    public static Usage Read() => new(InUse("microphone"), InUse("webcam"));

    public static Usage Read(IReadOnlyList<string>? liveCameraApps)
    {
        var mic = InUse("microphone");
        var cam = InUse("webcam");
        if (liveCameraApps is { Count: > 0 })
        {
            foreach (var app in liveCameraApps)
            {
                if (!string.IsNullOrWhiteSpace(app) && !cam.Contains(app, StringComparer.OrdinalIgnoreCase))
                    cam.Add(app);
            }
        }
        return new Usage(mic, cam);
    }

    private static List<string> InUse(string capability)
    {
        var apps = new List<string>();
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
            ScanHive(hive, capability, apps);
        return apps.Where(a => !a.Equals("DynamicIsland", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void ScanHive(RegistryKey hive, string capability, List<string> apps)
    {
        try
        {
            using var root = hive.OpenSubKey(
                $@"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\{capability}");
            if (root == null) return;

            foreach (var name in root.GetSubKeyNames())
            {
                if (name == "NonPackaged")
                {
                    using var np = root.OpenSubKey(name);
                    if (np == null) continue;
                    foreach (var exe in np.GetSubKeyNames())
                    {
                        using var k = np.OpenSubKey(exe);
                        if (!Active(k)) continue;
                        // Windows sometimes never closes the record (app crashed / updated mid-call):
                        // trust it only if that exact program still exists and is running
                        var path = exe.Replace('#', '\\');
                        var exeName = Path.GetFileNameWithoutExtension(path);
                        if (!File.Exists(path) || !IsRunning(path, exeName)) continue;
                        apps.Add(exeName);
                    }
                }
                else
                {
                    using var k = root.OpenSubKey(name);
                    if (Active(k)) apps.Add(PackagedName(name));
                }
            }
        }
        catch (Exception ex) { Log.Error("privacy monitor", ex); }
    }

    private static bool Active(RegistryKey? k)
    {
        if (k == null) return false;
        var start = k.GetValue("LastUsedTimeStart") is long s ? s : 0;
        var stop = k.GetValue("LastUsedTimeStop") is long e ? e : 0;
        if (start <= 0 || (stop != 0 && stop >= start)) return false;
        // a "still recording" mark older than a day is a leftover, not a live session
        try { return DateTime.Now - DateTime.FromFileTime(start) < TimeSpan.FromHours(24); }
        catch { return false; }
    }

    private static bool IsRunning(string path, string name)
    {
        var all = System.Diagnostics.Process.GetProcessesByName(name);
        try
        {
            foreach (var p in all)
            {
                try
                {
                    if (string.Equals(p.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch { return true; } // can't read the path (elevated process) - name match is enough
            }
            return false;
        }
        finally { foreach (var p in all) p.Dispose(); }
    }

    private static string PackagedName(string family)
    {
        // "Microsoft.WindowsCamera_8wekyb3d8bbwe" -> "WindowsCamera"
        var n = family.Split('_')[0];
        var dot = n.LastIndexOf('.');
        return dot >= 0 ? n[(dot + 1)..] : n;
    }
}
