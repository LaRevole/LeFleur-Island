using System.Windows;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Live webcam indicator dot inside the island pill (driven by <see cref="CameraActivityMonitor"/> on Windows 11
/// 24H2–26H2 plus <see cref="PrivacyMonitor"/> ConsentStore fallback). Hovering reveals the app(s) using the camera.
/// </summary>
public partial class MainWindow
{
    private readonly CameraActivityMonitor _cameraMonitor = new();
    private string _camActiveApps = "";

    private void InitCameraMonitor()
    {
        _cameraMonitor.Changed += () => Dispatcher.BeginInvoke(UpdateCameraSideDot);
        _cameraMonitor.Start();
    }

    internal static string FormatCameraApps(IReadOnlyList<string> apps)
    {
        if (apps.Count == 0) return "";
        return string.Join(", ", apps.Where(a => !string.IsNullOrWhiteSpace(a)).Distinct(StringComparer.OrdinalIgnoreCase));
    }

    private void UpdateCameraSideDot()
    {
        var merged = _privacy.Camera.Concat(_cameraMonitor.ActiveApps).ToList();
        string apps = FormatCameraApps(merged);
        bool show = apps.Length > 0 && !_hidden && !_fullscreenHidden && IsLoaded;

        var vis = show ? Visibility.Visible : Visibility.Collapsed;
        bool changed = CamDot.Visibility != vis;
        CamDot.Visibility = vis;
        if (show && _camActiveApps != apps)
        {
            _camActiveApps = apps;
            CamDot.ToolTip = "📷 " + apps;
        }
        else if (!show)
        {
            _camActiveApps = "";
            CamDot.ToolTip = null;
        }

        if (changed && _mode == Mode.Compact && !_hidden && IsLoaded)
            MorphTo(PillSize(CompactWidth));
    }
}
