using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>The animated season themes: runs the scene inside the island while it can be seen.</summary>
public partial class MainWindow
{
    private readonly DispatcherTimer _seasonTimer = new(DispatcherPriority.Render);
    private DateTime _seasonLast;

    /// <summary>Show the scene of the current theme (or none), and start / stop its animation.</summary>
    private void ApplyScene()
    {
        var kind = _settings.Scene ?? "";
        if (kind.Length == 0 && _settings.ThemeId.StartsWith("lefleur_", StringComparison.Ordinal))
        {
            kind = BuiltInThemes.FirstOrDefault(t => t.Id == _settings.ThemeId)?.Scene ?? "";
            if (kind.Length > 0) _settings.Scene = kind;
        }
        if (Array.IndexOf(Views.SeasonView.Kinds, kind) < 0) kind = "";
        Season.Kind = kind;
        Season.Visibility = kind.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        // liquid glass: the tiles become clear glass with a bright upper rim, so the colours show through them
        Theme.Apply(_settings.DarkTheme, _settings.IslandColor, _settings.GlassOpacity, _settings.AccentColor);
        ApplyLiquidBrushes();
        if (IsLoaded) RefreshLookControls();
        if (_seasonTimer.Interval == TimeSpan.Zero)
        {
            _seasonTimer.Interval = TimeSpan.FromMilliseconds(33);
            _seasonTimer.Tick += (_, _) => Measure("season scene", SeasonTick);
        }
        _seasonLast = DateTime.UtcNow;
        SyncSeasonTimer();
        SeasonTick();
    }

    private void SyncSeasonTimer()
    {
        bool want = Season.Kind.Length > 0 && !_hidden && !_fullscreenHidden && !_gameMode && IsVisible && !Lite;
        if (want)
        {
            _seasonLast = DateTime.UtcNow;
            _seasonTimer.Start();
        }
        else
        {
            _seasonTimer.Stop();
        }
    }

    private void SeasonTick()
    {
        if (Season.Kind.Length == 0) { _seasonTimer.Stop(); return; }
        // nobody sees it: hidden, over a game or full-screen app — stop the timer immediately
        if (_hidden || _fullscreenHidden || _gameMode || !IsVisible)
        {
            _seasonTimer.Stop();
            return;
        }
        bool folded = _mode is Mode.Compact or Mode.Toast or Mode.Claude && Island.Height < 56;
        Season.Compact = folded;
        if (Morphing) { _seasonLast = DateTime.UtcNow; Season.InvalidateVisual(); return; }   // hold particle physics while morphing, keep artwork visible
        var now = DateTime.UtcNow;
        double dt = (now - _seasonLast).TotalSeconds;
        _seasonLast = now;
        if (Lite)
        {
            // light graphics: a still picture of the season, drawn once
            Season.InvalidateVisual();
            _seasonTimer.Stop();
            return;
        }
        // the folded pill is tiny: half the frame rate is plenty there
        // liquid glass doesn't move by itself (the glass work is on the backdrop): a few checks a second do
        _seasonTimer.Interval = TimeSpan.FromMilliseconds(Season.Kind == "liquid" ? 250 : folded ? 66 : 33);
        Season.Step(dt);
    }

    private static LinearGradientBrush Glass(byte top, byte bottom)
    {
        var b = new LinearGradientBrush(Color.FromArgb(top, 0xFF, 0xFF, 0xFF), Color.FromArgb(bottom, 0xFF, 0xFF, 0xFF), 90);
        b.Freeze();
        return b;
    }
}
