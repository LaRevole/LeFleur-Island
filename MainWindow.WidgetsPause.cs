using System.Windows;
using System.Windows.Interop;
using DynamicIsland.Services;
using DynamicIsland.Views;

namespace DynamicIsland;

/// <summary>
/// Widgets rest when nobody can see them: a full-screen game or video, the screen off, the session locked, or the
/// "pause" in the tray stops them all (drawing, animations, polling); a widget hidden behind windows stops alone.
/// Checked once a second in the island's slow tick (one EnumWindows, well under a millisecond).
/// </summary>
public partial class MainWindow
{
    private bool _displayOff, _sessionLocked, _widgetsAllPaused, _pauseWatching;

    /// <summary>Why the widgets are paused now ("" = they aren't), for the log and the tray.</summary>
    private string _pauseReason = "";
    private readonly Dictionary<string, string?> _widgetBlockers = [];

    private void ResetWidgetPauseState()
    {
        _widgetsAllPaused = false;
        _pauseReason = "";
        _widgetBlockers.Clear();
    }

    private void WatchWidgetPause()
    {
        if (!_settings.WidgetsEnabled || _pauseWatching || _hwnd == IntPtr.Zero) return;
        _pauseWatching = true;
        WidgetPause.WatchDisplay(_hwnd);
        Microsoft.Win32.SystemEvents.SessionSwitch += (_, e) =>
        {
            _sessionLocked = e.Reason is Microsoft.Win32.SessionSwitchReason.SessionLock or Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect
                                      or Microsoft.Win32.SessionSwitchReason.RemoteDisconnect;
            Dispatcher.BeginInvoke(UpdateWidgetPause);
        };
    }

    /// <summary>The island's window procedure passes the screen-state messages here.</summary>
    private void OnPowerSetting(IntPtr lParam)
    {
        if (WidgetPause.DisplayOff(lParam) is not { } off || off == _displayOff) return;
        _displayOff = off;
        Dispatcher.BeginInvoke(UpdateWidgetPause);
    }

    private void UpdateWidgetPause()
    {
        if (!_settings.WidgetsEnabled || _widgets.Count == 0)
        {
            ResetWidgetPauseState();
            return;
        }
        bool globalBlock = WidgetPause.All(fullscreen: false, _displayOff, _sessionLocked, _settings.WidgetsPaused) && !_widgetsEditing;
        string globalReason = !globalBlock ? "" : _settings.WidgetsPaused ? "paused by the user" : _displayOff ? "screen off" : "locked";

        int coveredCount = 0;
        int fullscreenCount = 0;
        foreach (var (key, w) in _widgets.ToList())
        {
            bool fullscreenHere = false;
            bool covered = false;
            string? blocker = null;

            if (!globalBlock && !_widgetsEditing && !Settings.ReadOnly)
            {
                var wh = w.Handle != IntPtr.Zero ? w.Handle : new WindowInteropHelper(w).Handle;
                if (wh != IntPtr.Zero)
                    fullscreenHere = _gameFront || Native.IsFullscreenAppActiveOnMonitor(_hwnd, wh);
                if (!fullscreenHere && !w.Front && wh != IntPtr.Zero)
                {
                    var r = WidgetPause.RectOf(wh);
                    int inset = (int)(w.Pad * (PresentationSource.FromVisual(w)?.CompositionTarget?.TransformToDevice.M11 ?? 1));
                    covered = WidgetPause.CoveredAbove(wh, new PxRect(r.Left + inset, r.Top + inset, r.Right - inset, r.Bottom - inset), out blocker);
                }
            }

            if (fullscreenHere) fullscreenCount++;
            else if (covered) coveredCount++;

            _widgetBlockers.TryGetValue(key, out var prevBlocker);
            string? newBlocker = fullscreenHere ? "fullscreen" : covered ? blocker : null;
            if (newBlocker != prevBlocker)
            {
                _widgetBlockers[key] = newBlocker;
                if (newBlocker != null) Log.Write($"widget {key}: paused ({newBlocker})");
                else if (prevBlocker != null) Log.Write($"widget {key}: resumed (was {prevBlocker})");
            }

            bool was = w.Paused;
            w.Paused = globalBlock || fullscreenHere || covered;
            // seen again: mark dirty and bring up to date immediately (also catches up periodic widgets)
            if (was && !w.Paused && _widgetEntries.TryGetValue(key, out var entry))
            {
                entry.Invalidate();
                RunWidgetEntry(entry, DateTime.UtcNow, paused: false);
            }
        }

        bool all = globalBlock || fullscreenCount == _widgets.Count;
        string reason = globalBlock ? globalReason
            : fullscreenCount == _widgets.Count ? "full screen"
            : coveredCount > 0 || fullscreenCount > 0 ? $"partial ({coveredCount} covered, {fullscreenCount} fullscreen)"
            : "";

        if (reason != _pauseReason)
        {
            Log.Write("widgets: " + (reason.Length > 0 ? "paused (" + reason + ")" : "running"));
            _pauseReason = reason;
        }

        if (all != _widgetsAllPaused)
        {
            _widgetsAllPaused = all;
            if (all)
            {
                _widgetTimer.Stop();
                _vizTimer.Stop();
                _viz.Stop();
                _lyricsTimer.Stop();
            }
            else
            {
                if (_widgets.Count > 0) _widgetTimer.Start();
                TickWidgets();
            }
        }
    }

    /// <summary>The tray's "pause widgets".</summary>
    private void ToggleWidgetsPaused()
    {
        _settings.WidgetsPaused = !_settings.WidgetsPaused;
        _settings.Save();
        UpdateWidgetPause();
    }

    /// <summary>"On the desktop" (under windows) or "on top of everything".</summary>
    private void SetWidgetsOnTop(bool on)
    {
        _settings.WidgetsOnTop = DesktopWidgetWindow.OnTop = on;
        _settings.Save();
        foreach (var w in _widgets.Values) w.Front = on || w.EditMode || w.Raised;
    }

    /// <summary>A widget's window is paused (covered, or all are): true when its animations should hold still.</summary>
    private static bool PausedHost(DependencyObject e) => Window.GetWindow(e) is DesktopWidgetWindow w && w.Paused;
}
