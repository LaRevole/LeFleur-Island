using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// App Pulse UI tab (full ActivityWatch replacement backed by SQLite) and lifecycle hooks.
/// When <see cref="Settings.ActivityPulseEnabled"/> is false, the tab is hidden and zero timers/DB handles run.
/// </summary>
public partial class MainWindow
{
    private readonly ActivityTrackerService _activity = new();
    private string _activityPeriod = "today"; // today, week, month, all
    private DateOnly? _activitySelectedDay;
    private string? _activityExpandedApp;
    private bool _activityShowCategories;
    private long? _editingCategoryId;
    private ActivitySnapshot? _activitySnapshot;
    private string _activitySnapshotKey = "";
    private int _activityRenderSeq;

    private void InitActivityPulse()
    {
        _activity.BreakDue += mins => Dispatcher.BeginInvoke(() =>
            ShowToast("\uE823", L.T("Время сделать перерыв"), L.F("Вы активно работаете уже {0} мин подряд", mins)));
        SyncActivityPulse();
    }

    private void SyncActivityPulse()
    {
        if (ActivityPulseEnabledSwitch != null)
            ActivityPulseEnabledSwitch.IsChecked = _settings.ActivityPulseEnabled;

        bool want = _settings.ActivityPulseEnabled && !IsToolRun && !Settings.ReadOnly;
        _activity.AfkThresholdSeconds = Math.Clamp(_settings.ActivityAfkMinutes, 1, 15) * 60;
        _activity.IgnoreAfkInFullscreenVideo = _settings.ActivityIgnoreAfkFullscreen;
        _activity.ScrubIncognitoTitles = _settings.ActivityScrubIncognito;
        _activity.RetentionDays = Math.Max(0, _settings.ActivityRetentionDays);
        _activity.BreakReminderMinutes = Math.Max(0, _settings.ActivityBreakReminderMinutes);
        _activity.SetExcludedApps(_settings.ActivityExcludedApps);

        if (want) _activity.Start();
        else _activity.Stop();

        ApplyTabLayout();
    }

    private void StopActivityPulse()
    {
        _activity.Stop();
    }

    private void FeedActivityHeartbeat(IntPtr fg)
    {
        if (!_activity.Running || fg == IntPtr.Zero) return;
        try
        {
            string? app = AppOf(fg);
            if (string.IsNullOrWhiteSpace(app)) return;
            string title = Native.WindowText(fg);
            double idle = Native.IdleSeconds();
            bool fsMedia = _fullscreenHidden && (_lastMedia?.IsPlaying == true || _gameFront);
            _activity.Heartbeat(app, title, idle, fsMedia);
        }
        catch { /* never disturb the main tick */ }
    }

    private void ActivityPulseEnabled_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsLoading) return;
        _settings.ActivityPulseEnabled = ActivityPulseEnabledSwitch.IsChecked == true;
        _settings.Save();
        SyncActivityPulse();
        if (TabActivity.IsChecked == true && !_settings.ActivityPulseEnabled)
            TabHome.IsChecked = true;
    }

    private (DateOnly From, DateOnly To) ActivityDateRange()
    {
        if (_activitySelectedDay is { } sel) return (sel, sel);
        var today = DateOnly.FromDateTime(DateTime.Today);
        return _activityPeriod switch
        {
            "week" => (today.AddDays(-6), today),
            "month" => (today.AddDays(-29), today),
            "all" => (new DateOnly(2020, 1, 1), today),
            _ => (today, today),
        };
    }

    private (DateOnly From, DateOnly To) ActivityTrendRange()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        return _activityPeriod switch
        {
            "month" => (today.AddDays(-29), today),
            "all" => (today.AddDays(-29), today),
            _ => (today.AddDays(-6), today),
        };
    }

    private static string FormatDuration(long seconds)
    {
        if (seconds < 60) return $"{seconds} с";
        long mins = seconds / 60;
        if (mins < 60) return $"{mins} мин";
        long hours = mins / 60;
        long rem = mins % 60;
        return rem > 0 ? $"{hours} ч {rem} м" : $"{hours} ч";
    }

    private void RenderActivityPage()
    {
        if (ActivityHost == null) return;

        if (!_settings.ActivityPulseEnabled || _activity.Db == null)
        {
            _activityRenderSeq++;
            _activitySnapshot = null;
            ActivityHost.Children.Clear();
            ActivityHost.Children.Add(new Border
            {
                Style = (Style)FindResource("Tile"),
                Child = new TextBlock
                {
                    Text = L.T("Трекер активности (App Pulse) выключен в Настройках."),
                    Style = (Style)FindResource("Muted"),
                    TextWrapping = TextWrapping.Wrap,
                },
            });
            return;
        }

        var db = _activity.Db;
        var (from, to) = ActivityDateRange();
        var (trendFrom, trendTo) = ActivityTrendRange();
        var timelineDate = _activitySelectedDay ?? DateOnly.FromDateTime(DateTime.Today);
        string key = $"{_activityPeriod}|{from:yyyyMMdd}|{to:yyyyMMdd}|{trendFrom:yyyyMMdd}|{trendTo:yyyyMMdd}";

        // Render cached snapshot immediately so the tab opens with zero perceived lag.
        if (_activitySnapshot != null && _activitySnapshotKey == key)
            RenderActivitySnapshot(db, _activitySnapshot, from, to, timelineDate);
        else if (_activitySnapshot != null)
            RenderActivitySnapshot(db, _activitySnapshot, from, to, timelineDate);
        else
        {
            ActivityHost.Children.Clear();
            ActivityHost.Children.Add(BuildActivityHeader(db, from, to));
            ActivityHost.Children.Add(new Border
            {
                Style = (Style)FindResource("Tile"),
                Child = new TextBlock { Text = L.T("Загружаю активность…"), Style = (Style)FindResource("Muted") },
            });
            Remeasure();
        }

        int seq = ++_activityRenderSeq;
        _ = Task.Run(() =>
        {
            try
            {
                _activity.Flush();
                var snap = db.GetSnapshot(from, to, timelineDate, trendFrom, trendTo, 20);
                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (seq != _activityRenderSeq) return;
                    _activitySnapshot = snap;
                    _activitySnapshotKey = key;
                    if (TabActivity.IsChecked == true)
                        RenderActivitySnapshot(db, snap, from, to, timelineDate);
                });
            }
            catch (Exception ex) { Log.Write("activity render: " + ex.Message); }
        });
    }

    private DockPanel BuildActivityHeader(ActivityDb db, DateOnly from, DateOnly to)
    {
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(actions, Dock.Right);

        var refreshBtn = new Button { Style = (Style)FindResource("IconButton"), Content = "\uE72C", Width = 28, Height = 28, FontSize = 12, ToolTip = L.T("Обновить") };
        refreshBtn.Click += (_, _) => RenderActivityPage();
        var catToggle = new Button { Style = (Style)FindResource("ToolChip"), Content = L.T("Категории"), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(4, 0, 4, 0) };
        catToggle.Click += (_, _) => { _activityShowCategories = !_activityShowCategories; if (_activitySnapshot != null) RenderActivitySnapshot(db, _activitySnapshot, from, to, _activitySelectedDay ?? DateOnly.FromDateTime(DateTime.Today)); else RenderActivityPage(); };
        var moreBtn = new Button { Style = (Style)FindResource("IconButton"), Content = "\uE712", Width = 28, Height = 28, FontSize = 12, ToolTip = L.T("Импорт / экспорт / очистка") };
        moreBtn.Click += (_, _) => OpenActivityMenu(moreBtn, db, from, to);

        actions.Children.Add(refreshBtn);
        actions.Children.Add(catToggle);
        actions.Children.Add(moreBtn);
        header.Children.Add(actions);

        var segBorder = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Left };
        segBorder.SetResourceReference(Border.BackgroundProperty, "TileBg");
        var segs = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (id, label) in new[] { ("today", L.T("Сегодня")), ("week", L.T("7 дней")), ("month", L.T("30 дней")), ("all", L.T("Всё")) })
        {
            var rb = new RadioButton { Style = (Style)FindResource("Segment"), GroupName = "ActPeriod", Content = label, IsChecked = _activitySelectedDay == null && _activityPeriod == id, Padding = new Thickness(10, 4, 10, 4) };
            var pid = id;
            rb.Click += (_, _) =>
            {
                _activityPeriod = pid;
                _activitySelectedDay = null;
                _activityExpandedApp = null;
                RenderActivityPage();
            };
            segs.Children.Add(rb);
        }
        segBorder.Child = segs;
        header.Children.Add(segBorder);
        return header;
    }

    private void RenderActivitySnapshot(ActivityDb db, ActivitySnapshot snap, DateOnly from, DateOnly to, DateOnly timelineDate)
    {
        if (ActivityHost == null) return;
        ActivityHost.Children.Clear();

        ActivityHost.Children.Add(BuildActivityHeader(db, from, to));

        // Selected day banner when user clicked a bar in the daily chart
        if (_activitySelectedDay is { } sel)
        {
            var backRow = new DockPanel { Margin = new Thickness(0, -4, 0, 8) };
            var resetBtn = new Button
            {
                Style = (Style)FindResource("GhostPill"),
                Content = L.T("← К периоду"),
                Padding = new Thickness(10, 3, 10, 3),
                FontSize = 11,
            };
            resetBtn.Click += (_, _) => { _activitySelectedDay = null; RenderActivityPage(); };
            DockPanel.SetDock(resetBtn, Dock.Right);
            backRow.Children.Add(resetBtn);
            backRow.Children.Add(new TextBlock
            {
                Text = L.F("Выбран день: {0}", sel.ToString("dd MMMM yyyy")),
                Style = (Style)FindResource("Muted"),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
            });
            ActivityHost.Children.Add(backRow);
        }

        // KPI Summary cards
        var summary = snap.Summary;
        var kpi = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 10) };
        kpi.Children.Add(KpiCard(L.T("Активно"), FormatDuration(summary.ActiveSec), "#30D158"));
        kpi.Children.Add(KpiCard("AFK", FormatDuration(summary.AfkSec), "#8E8E93"));
        kpi.Children.Add(KpiCard(L.T("Продуктивность"), $"{summary.ProductivityPercent:0}%", summary.ProductivityPercent >= 50 ? "#0A84FF" : "#FF9F0A"));
        kpi.Children.Add(KpiCard(L.T("Макс. сессия"), FormatDuration(summary.LongestSessionSec), "#BF5AF2"));
        ActivityHost.Children.Add(kpi);

        // Always show daily bars column/chart so users can compare days and click any bar to drill in.
        ActivityHost.Children.Add(BuildTrendTile(snap.Trend, timelineDate));

        // Timeline shown for Today or any clicked single day
        if (_activityPeriod == "today" || _activitySelectedDay.HasValue)
            ActivityHost.Children.Add(BuildTimelineTile(snap.Timeline, timelineDate));

        // Category editor (collapsible)
        if (_activityShowCategories)
            ActivityHost.Children.Add(BuildCategoriesEditorTile(db));

        // Category breakdown bar
        if (snap.Categories.Count > 0)
            ActivityHost.Children.Add(BuildCategoryBreakdownTile(snap.Categories, summary.ActiveSec));

        // Top apps (click to expand titles / parsed browser domains)
        ActivityHost.Children.Add(BuildTopAppsTile(db, snap.TopApps, from, to, summary.ActiveSec));

        // Compact tracker settings row
        ActivityHost.Children.Add(BuildActivitySettingsTile());

        Remeasure();
    }

    private Border KpiCard(string label, string value, string accentHex)
    {
        var val = new TextBlock { Text = value, FontSize = 15, FontWeight = FontWeights.SemiBold };
        val.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
        var lbl = new TextBlock { Text = label, Style = (Style)FindResource("Muted"), FontSize = 10.5, Margin = new Thickness(0, 2, 0, 0) };
        var bar = new Border { Width = 18, Height = 3, CornerRadius = new CornerRadius(1.5), Background = AtelierBrush(accentHex), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        return new Border
        {
            Style = (Style)FindResource("Tile"),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 6, 0),
            Child = new StackPanel { Children = { val, lbl, bar } },
        };
    }

    private Border BuildTimelineTile(List<TimelineSegment> segments, DateOnly date)
    {
        var tile = new Border { Style = (Style)FindResource("Tile"), Margin = new Thickness(0, 0, 0, 10) };
        var stack = new StackPanel();
        string title = date == DateOnly.FromDateTime(DateTime.Today)
            ? L.T("ЛЕНТА ДНЯ (00:00 – 24:00)")
            : L.F("ЛЕНТА ДНЯ · {0}", date.ToString("dd.MM.yyyy"));
        stack.Children.Add(new TextBlock { Style = (Style)FindResource("Caption"), Text = title, Margin = new Thickness(0, 0, 0, 8) });

        var track = new Grid { Height = 20, ClipToBounds = true };
        var bg = new Border { CornerRadius = new CornerRadius(6) };
        bg.SetResourceReference(Border.BackgroundProperty, "TrackBg");
        track.Children.Add(bg);

        var canvas = new Canvas { Height = 20, Width = 590, HorizontalAlignment = HorizontalAlignment.Left };
        var dayLocal = date.ToDateTime(TimeOnly.MinValue);
        var dayStart = new DateTimeOffset(dayLocal, TimeZoneInfo.Local.GetUtcOffset(dayLocal)).ToUnixTimeSeconds();
        foreach (var seg in segments)
        {
            double x = Math.Clamp((seg.TsStart - dayStart) / 86400.0 * 590.0, 0, 590);
            double w = Math.Max(1.5, seg.DurationSec / 86400.0 * 590.0);
            if (x + w > 590) w = 590 - x;
            var rect = new Border
            {
                Width = w,
                Height = 20,
                Background = AtelierBrush(seg.ColorHex) ?? Brushes.Gray,
                Opacity = seg.IsAfk ? 0.35 : 0.9,
                ToolTip = $"{DateTimeOffset.FromUnixTimeSeconds(seg.TsStart).LocalDateTime:HH:mm} · {seg.App} ({seg.CategoryName})\n{FormatDuration(seg.DurationSec)}" + (string.IsNullOrEmpty(seg.Title) ? "" : $"\n{seg.Title}"),
            };
            Canvas.SetLeft(rect, x);
            canvas.Children.Add(rect);
        }
        track.Children.Add(canvas);
        stack.Children.Add(track);

        var labels = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var (hr, dock) in new[] { ("00:00", Dock.Left), ("24:00", Dock.Right) })
        {
            var tb = new TextBlock { Text = hr, Style = (Style)FindResource("Muted"), FontSize = 10 };
            DockPanel.SetDock(tb, dock);
            labels.Children.Add(tb);
        }
        labels.Children.Add(new TextBlock { Text = "12:00", Style = (Style)FindResource("Muted"), FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center });
        stack.Children.Add(labels);
        tile.Child = stack;
        return tile;
    }

    private Border BuildTrendTile(List<DayTrendItem> trend, DateOnly selectedDay)
    {
        var tile = new Border { Style = (Style)FindResource("Tile"), Margin = new Thickness(0, 0, 0, 10) };
        var stack = new StackPanel();
        var capRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var hint = new TextBlock { Text = L.T("нажмите на день"), Style = (Style)FindResource("Muted"), FontSize = 10, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(hint, Dock.Right);
        capRow.Children.Add(hint);
        capRow.Children.Add(new TextBlock { Style = (Style)FindResource("Caption"), Text = L.T("СТОЛБИКИ ПО ДНЯМ") });
        stack.Children.Add(capRow);

        var shown = trend.Count > 30 ? trend.TakeLast(30).ToList() : trend;
        bool compactLabels = shown.Count <= 7;
        long maxSec = Math.Max(60, shown.Count > 0 ? shown.Max(d => d.ActiveSec) : 60);
        var today = DateOnly.FromDateTime(DateTime.Today);

        var grid = new Grid();
        for (int i = 0; i < shown.Count; i++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        for (int i = 0; i < shown.Count; i++)
        {
            var d = shown[i];
            bool isSelected = (_activitySelectedDay.HasValue && d.Date == _activitySelectedDay.Value)
                || (!_activitySelectedDay.HasValue && _activityPeriod == "today" && d.Date == today);

            var col = new StackPanel
            {
                Cursor = Cursors.Hand,
                Margin = new Thickness(compactLabels ? 3 : 1, 0, compactLabels ? 3 : 1, 0),
                Background = Brushes.Transparent,
                ToolTip = $"{d.Date:dd.MM.yyyy}: {FormatDuration(d.ActiveSec)} ({L.T("продукт.")}: {FormatDuration(d.ProductiveSec)})",
            };
            var clickedDate = d.Date;
            col.MouseLeftButtonUp += (_, _) =>
            {
                _activitySelectedDay = _activitySelectedDay == clickedDate ? null : clickedDate;
                _activityExpandedApp = null;
                RenderActivityPage();
            };

            if (compactLabels)
            {
                string shortDur = d.ActiveSec >= 3600 ? $"{d.ActiveSec / 3600.0:0.0}ч"
                    : d.ActiveSec >= 60 ? $"{d.ActiveSec / 60}м"
                    : d.ActiveSec > 0 ? "<1м" : "";
                col.Children.Add(new TextBlock
                {
                    Text = shortDur,
                    Style = (Style)FindResource("Muted"),
                    FontSize = 9.5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 2),
                });
            }

            double maxH = compactLabels ? 56.0 : 52.0;
            double barH = d.ActiveSec > 0 ? Math.Max(5, d.ActiveSec / (double)maxSec * maxH) : 3;
            double prodH = d.ProductiveSec > 0 ? Math.Clamp(d.ProductiveSec / (double)Math.Max(1, d.ActiveSec) * barH, 2, barH) : 0;

            var barHost = new Grid { Height = maxH, VerticalAlignment = VerticalAlignment.Bottom };
            var barBg = new Border
            {
                Height = barH,
                VerticalAlignment = VerticalAlignment.Bottom,
                CornerRadius = new CornerRadius(compactLabels ? 5 : 3),
                Background = d.ActiveSec > 0
                    ? (AtelierBrush(isSelected ? "#0A84FF" : "#5E5CE6") ?? Brushes.DodgerBlue)
                    : (Brush)FindResource("TrackBg"),
                Opacity = isSelected ? 1.0 : (d.ActiveSec > 0 ? 0.72 : 0.7),
                BorderThickness = isSelected ? new Thickness(1) : new Thickness(0),
            };
            if (isSelected) barBg.SetResourceReference(Border.BorderBrushProperty, "Fg");
            barHost.Children.Add(barBg);

            if (prodH > 0)
            {
                barHost.Children.Add(new Border
                {
                    Height = prodH,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    CornerRadius = new CornerRadius(compactLabels ? 5 : 3),
                    Background = AtelierBrush("#30D158") ?? Brushes.MediumSeaGreen,
                    Opacity = isSelected ? 0.92 : 0.72,
                    IsHitTestVisible = false,
                });
            }
            col.Children.Add(barHost);

            string dayLabel = compactLabels
                ? d.Date.ToString("ddd")
                : (i == 0 || i == shown.Count - 1 || i % 5 == 0 ? d.Date.ToString("dd.MM") : "");
            var lbl = new TextBlock
            {
                Text = dayLabel,
                FontSize = 9.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 3, 0, 0),
                FontWeight = isSelected ? FontWeights.SemiBold : FontWeights.Normal,
            };
            if (isSelected) lbl.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            else lbl.Style = (Style)FindResource("Muted");
            col.Children.Add(lbl);

            Grid.SetColumn(col, i);
            grid.Children.Add(col);
        }

        stack.Children.Add(grid);
        tile.Child = stack;
        return tile;
    }

    private Border BuildCategoryBreakdownTile(List<CategoryUsageItem> categories, long totalActive)
    {
        var tile = new Border { Style = (Style)FindResource("Tile"), Margin = new Thickness(0, 0, 0, 10) };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Style = (Style)FindResource("Caption"), Text = L.T("КАТЕГОРИИ"), Margin = new Thickness(0, 0, 0, 8) });
        var wrap = new WrapPanel();
        foreach (var c in categories.Take(8))
        {
            double pct = totalActive > 0 ? c.Seconds * 100.0 / totalActive : 0;
            var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = AtelierBrush(c.ColorHex) ?? Brushes.Gray, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            var txt = new TextBlock { Text = $"{c.Name} · {FormatDuration(c.Seconds)} ({pct:0}%)", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
            var chip = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 4, 10, 4), Margin = new Thickness(0, 0, 6, 6), Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { dot, txt } } };
            chip.SetResourceReference(Border.BackgroundProperty, "ChipBg");
            wrap.Children.Add(chip);
        }
        stack.Children.Add(wrap);
        tile.Child = stack;
        return tile;
    }

    private Border BuildTopAppsTile(ActivityDb db, List<AppUsageItem> apps, DateOnly from, DateOnly to, long totalActive)
    {
        var tile = new Border { Style = (Style)FindResource("Tile"), Margin = new Thickness(0, 0, 0, 10) };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Style = (Style)FindResource("Caption"), Text = L.T("ПРИЛОЖЕНИЯ"), Margin = new Thickness(0, 0, 0, 8) });

        if (apps.Count == 0)
        {
            stack.Children.Add(new TextBlock { Text = L.T("Пока нет данных за этот период."), Style = (Style)FindResource("Muted") });
            tile.Child = stack;
            return tile;
        }

        long maxSec = Math.Max(1, apps[0].Seconds);
        foreach (var item in apps.Take(12))
        {
            var app = item.App;
            double pct = totalActive > 0 ? item.Seconds * 100.0 / totalActive : 0;
            var rowPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 6), Cursor = Cursors.Hand };
            var topLine = new DockPanel();
            var rightTxt = new TextBlock { Text = $"{FormatDuration(item.Seconds)} ({pct:0}%)", Style = (Style)FindResource("Muted"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(rightTxt, Dock.Right);
            var nameTxt = new TextBlock { Text = ProgressWatcher.Friendly(app), FontSize = 12.5, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
            topLine.Children.Add(rightTxt);
            topLine.Children.Add(nameTxt);
            rowPanel.Children.Add(topLine);

            var barBg = new Grid { Height = 6, Margin = new Thickness(0, 4, 0, 0) };
            var track = new Border { CornerRadius = new CornerRadius(3) };
            track.SetResourceReference(Border.BackgroundProperty, "TrackBg");
            var fill = new Border
            {
                Height = 6,
                CornerRadius = new CornerRadius(3),
                HorizontalAlignment = HorizontalAlignment.Left,
                Width = Math.Max(6, item.Seconds / (double)maxSec * 570.0),
                Background = AtelierBrush(item.ColorHex) ?? Brushes.DodgerBlue,
            };
            barBg.Children.Add(track);
            barBg.Children.Add(fill);
            rowPanel.Children.Add(barBg);

            rowPanel.MouseLeftButtonUp += (_, _) =>
            {
                _activityExpandedApp = string.Equals(_activityExpandedApp, app, StringComparison.OrdinalIgnoreCase) ? null : app;
                if (_activitySnapshot != null)
                    RenderActivitySnapshot(db, _activitySnapshot, from, to, _activitySelectedDay ?? DateOnly.FromDateTime(DateTime.Today));
                else
                    RenderActivityPage();
            };
            stack.Children.Add(rowPanel);

            if (string.Equals(_activityExpandedApp, app, StringComparison.OrdinalIgnoreCase))
            {
                var titles = db.GetTopTitlesForApp(from, to, app, 8);
                var sub = new StackPanel { Margin = new Thickness(12, 0, 0, 8) };
                foreach (var t in titles)
                {
                    var line = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                    var dur = new TextBlock { Text = FormatDuration(t.Seconds), Style = (Style)FindResource("Muted"), FontSize = 10.5, Margin = new Thickness(8, 0, 0, 0) };
                    DockPanel.SetDock(dur, Dock.Right);
                    var label = t.Domain != null ? $"[{t.Domain}] {t.Title}" : t.Title;
                    line.Children.Add(dur);
                    line.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("Muted"), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis });
                    sub.Children.Add(line);
                }
                stack.Children.Add(sub);
            }
        }

        tile.Child = stack;
        return tile;
    }

    private static readonly string[] ActivityCatColors = ["#0A84FF", "#30D158", "#BF5AF2", "#64D2FF", "#5E5CE6", "#FF9F0A", "#FF453A", "#2DD4BF", "#8E8E93"];

    private Border BuildCategoriesEditorTile(ActivityDb db)
    {
        var tile = new Border { Style = (Style)FindResource("Tile"), Margin = new Thickness(0, 0, 0, 10) };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Style = (Style)FindResource("Caption"), Text = L.T("КАТЕГОРИИ И ПРАВИЛА (REGEX)"), Margin = new Thickness(0, 0, 0, 6) });
        stack.Children.Add(new TextBlock
        {
            Text = L.T("Нажмите на карандаш, чтобы изменить существующую категорию. «Продуктивность» влияет на процент продуктивности в сводке дня."),
            Style = (Style)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
        });

        var allCats = db.GetCategories();
        var editing = _editingCategoryId is long eid ? allCats.FirstOrDefault(c => c.Id == eid) : null;
        if (_editingCategoryId.HasValue && editing == null) _editingCategoryId = null;

        var nameBox = new TextBox { Style = (Style)FindResource("SoftBox"), Height = 28, Width = 140, Text = editing?.Name ?? "" };
        var regexBox = new TextBox { Style = (Style)FindResource("SoftBox"), Height = 28, Width = 360, Text = editing?.RuleRegex ?? "" };
        string selectedField = editing?.MatchField ?? "both";
        int selectedProd = editing?.IsProductive ?? 0;
        string selectedColor = editing?.ColorHex ?? "#0A84FF";

        var topInputs = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        var nameHost = AtelierPlaceholder(nameBox, L.T("Название"));
        nameHost.Margin = new Thickness(0, 0, 6, 4);
        topInputs.Children.Add(nameHost);
        var regexHost = AtelierPlaceholder(regexBox, "regex (app|title)");
        regexHost.Margin = new Thickness(0, 0, 0, 4);
        topInputs.Children.Add(regexHost);
        stack.Children.Add(topInputs);

        // Match field selector
        var fieldRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var (fid, flabel) in new[] { ("both", L.T("Приложение + заголовок")), ("app", L.T("Только приложение")), ("title", L.T("Только заголовок")) })
        {
            var rb = new RadioButton { Style = (Style)FindResource("Segment"), GroupName = "ActCatField", Content = flabel, IsChecked = selectedField == fid, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 4, 0) };
            var f = fid;
            rb.Checked += (_, _) => selectedField = f;
            fieldRow.Children.Add(rb);
        }
        stack.Children.Add(fieldRow);

        // 3-state productivity selector
        var prodRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var (pval, plabel) in new[] { (1, L.T("Продуктивно")), (0, L.T("Нейтрально")), (-1, L.T("Отвлечение")) })
        {
            var rb = new RadioButton { Style = (Style)FindResource("Segment"), GroupName = "ActCatProd", Content = plabel, IsChecked = selectedProd == pval, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 4, 0) };
            var p = pval;
            rb.Checked += (_, _) => selectedProd = p;
            prodRow.Children.Add(rb);
        }
        stack.Children.Add(prodRow);

        // Color swatches + Save / Cancel
        var bottomRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var btns = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(btns, Dock.Right);
        if (editing != null)
        {
            var cancelBtn = new Button { Style = (Style)FindResource("GhostPill"), Content = L.T("Отмена"), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 6, 0) };
            cancelBtn.Click += (_, _) => { _editingCategoryId = null; RenderActivityPage(); };
            btns.Children.Add(cancelBtn);
        }
        var saveBtn = new Button { Style = (Style)FindResource("AccentPill"), Content = editing != null ? L.T("Сохранить") : L.T("Добавить"), Padding = new Thickness(12, 5, 12, 5) };
        saveBtn.Click += (_, _) =>
        {
            var n = nameBox.Text.Trim();
            if (n.Length == 0) return;
            var model = new ActivityCategory
            {
                Id = editing?.Id ?? 0,
                Name = n,
                ParentId = editing?.ParentId,
                RuleRegex = regexBox.Text.Trim(),
                ColorHex = selectedColor,
                MatchField = selectedField,
                IsProductive = selectedProd,
            };
            try
            {
                if (editing != null) db.UpdateCategory(model);
                else db.UpsertCategory(model);
                db.RecategorizeAll();
                _editingCategoryId = null;
                RenderActivityPage();
            }
            catch (Exception ex) { ShowToast("\uE783", L.T("Не получилось"), ex.Message); }
        };
        btns.Children.Add(saveBtn);
        bottomRow.Children.Add(btns);

        var colors = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        void PaintDots()
        {
            foreach (Border d in colors.Children)
            {
                bool active = string.Equals((string)d.Tag, selectedColor, StringComparison.OrdinalIgnoreCase);
                d.BorderThickness = new Thickness(active ? 2 : 0.8);
                if (active) d.SetResourceReference(Border.BorderBrushProperty, "Fg");
                else d.BorderBrush = new SolidColorBrush(Color.FromArgb(0x44, 0xFF, 0xFF, 0xFF));
            }
        }
        foreach (var hex in ActivityCatColors)
        {
            var dot = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = AtelierBrush(hex), Margin = new Thickness(0, 0, 5, 0), Cursor = Cursors.Hand, Tag = hex };
            var h = hex;
            dot.MouseLeftButtonUp += (_, _) => { selectedColor = h; PaintDots(); };
            colors.Children.Add(dot);
        }
        PaintDots();
        bottomRow.Children.Add(colors);
        stack.Children.Add(bottomRow);

        // Existing categories list (both built-in and custom can be edited or deleted)
        foreach (var c in allCats)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var rowBtns = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(rowBtns, Dock.Right);

            var cid = c.Id;
            var edit = new Button { Style = (Style)FindResource("IconButton"), Content = "\uE70F", Width = 24, Height = 24, FontSize = 11, ToolTip = L.T("Изменить категорию") };
            edit.Click += (_, _) => { _editingCategoryId = cid; RenderActivityPage(); };
            var del = new Button { Style = (Style)FindResource("IconButton"), Content = "\uE74D", Width = 24, Height = 24, FontSize = 11, ToolTip = L.T("Удалить") };
            del.Click += (_, _) => { if (_editingCategoryId == cid) _editingCategoryId = null; db.DeleteCategory(cid); db.RecategorizeAll(); RenderActivityPage(); };
            rowBtns.Children.Add(edit);
            rowBtns.Children.Add(del);
            row.Children.Add(rowBtns);

            var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = AtelierBrush(c.ColorHex) ?? Brushes.Gray, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(dot, Dock.Left);
            row.Children.Add(dot);

            string prodTag = c.IsProductive > 0 ? L.T("продукт.") : c.IsProductive < 0 ? L.T("отвлеч.") : L.T("нейтр.");
            bool validRx = ActivityCategories.IsValidRegex(c.RuleRegex, out var rxErr);
            var rowText = new TextBlock
            {
                Text = validRx
                    ? $"{c.Name}  ·  {prodTag}  ·  {c.RuleRegex}"
                    : $"⚠ {c.Name}  ·  {L.T("ошибка regex")}  ·  {c.RuleRegex}",
                FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = validRx ? null : rxErr,
            };
            if (validRx) rowText.Style = (Style)FindResource("Muted");
            else rowText.Foreground = AtelierBrush("#FF453A") ?? Brushes.OrangeRed;
            row.Children.Add(rowText);
            stack.Children.Add(row);
        }

        tile.Child = stack;
        return tile;
    }

    private Border BuildActivitySettingsTile()
    {
        var tile = new Border { Style = (Style)FindResource("Tile"), Margin = new Thickness(0, 0, 0, 4) };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Style = (Style)FindResource("Caption"), Text = L.T("НАСТРОЙКИ APP PULSE"), Margin = new Thickness(0, 0, 0, 6) });

        var afk = new Views.Scrubber { Label = L.T("Порог AFK"), Minimum = 1, Maximum = 15, Step = 1, Value = Math.Clamp(_settings.ActivityAfkMinutes, 1, 15), Format = v => $"{v:0} мин", Margin = new Thickness(0, 0, 0, 6) };
        afk.ValueChanged += (_, e) => { _settings.ActivityAfkMinutes = (int)Math.Round(e.NewValue); _activity.AfkThresholdSeconds = _settings.ActivityAfkMinutes * 60; _settings.SaveSoon(); };
        stack.Children.Add(afk);

        var brk = new Views.Scrubber { Label = L.T("Напоминание о перерыве"), Minimum = 0, Maximum = 180, Step = 15, Value = Math.Clamp(_settings.ActivityBreakReminderMinutes, 0, 180), Format = v => v < 1 ? L.T("выкл") : $"{v:0} мин", Margin = new Thickness(0, 0, 0, 6) };
        brk.ValueChanged += (_, e) => { _settings.ActivityBreakReminderMinutes = (int)Math.Round(e.NewValue); _activity.BreakReminderMinutes = _settings.ActivityBreakReminderMinutes; _settings.SaveSoon(); };
        stack.Children.Add(brk);

        var incog = new CheckBox { Style = (Style)FindResource("Switch"), Content = L.T("Не сохранять заголовки в режиме Инкогнито / InPrivate"), IsChecked = _settings.ActivityScrubIncognito };
        incog.Click += (_, _) => { _settings.ActivityScrubIncognito = incog.IsChecked == true; _activity.ScrubIncognitoTitles = _settings.ActivityScrubIncognito; _settings.Save(); };
        stack.Children.Add(incog);

        var fsVid = new CheckBox { Style = (Style)FindResource("Switch"), Content = L.T("Не считать AFK во время полноэкранного видео"), IsChecked = _settings.ActivityIgnoreAfkFullscreen };
        fsVid.Click += (_, _) => { _settings.ActivityIgnoreAfkFullscreen = fsVid.IsChecked == true; _activity.IgnoreAfkInFullscreenVideo = _settings.ActivityIgnoreAfkFullscreen; _settings.Save(); };
        stack.Children.Add(fsVid);

        var excl = new TextBox { Style = (Style)FindResource("SoftBox"), Height = 28, Text = _settings.ActivityExcludedApps, Margin = new Thickness(0, 4, 0, 0) };
        excl.LostFocus += (_, _) => { _settings.ActivityExcludedApps = excl.Text.Trim(); _activity.SetExcludedApps(_settings.ActivityExcludedApps); _settings.Save(); };
        stack.Children.Add(AtelierPlaceholder(excl, L.T("Исключённые приложения (exe через запятую)")));

        tile.Child = stack;
        return tile;
    }

    private void OpenActivityMenu(Button anchor, ActivityDb db, DateOnly from, DateOnly to)
    {
        var menu = new ContextMenu();
        var imp = new MenuItem { Header = L.T("Импорт истории (JSON)…") };
        imp.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = L.T("Импорт истории"), Filter = "JSON (*.json)|*.json" };
            if (!RunWithModalDialog(() => dlg.ShowDialog() == true)) return;
            try
            {
                int count = db.ImportActivityWatchJson(File.ReadAllText(dlg.FileName));
                RenderActivityPage();
                ShowToast("\uE896", L.T("Импорт завершён"), L.F("Событий: {0}", count));
            }
            catch (Exception ex) { ShowToast("\uE783", L.T("Не получилось"), ex.Message); }
        };
        var expJson = new MenuItem { Header = L.T("Экспорт истории (JSON)…") };
        expJson.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.SaveFileDialog { Title = L.T("Экспорт JSON"), Filter = "JSON (*.json)|*.json", FileName = $"lfi-activity-{DateTime.Now:yyyy-MM-dd}.json" };
            if (!RunWithModalDialog(() => dlg.ShowDialog() == true)) return;
            File.WriteAllText(dlg.FileName, db.ExportActivityWatchJson(from, to));
            ShowToast("\uE74E", L.T("Экспортировано"), Path.GetFileName(dlg.FileName));
        };
        var expCsv = new MenuItem { Header = L.T("Экспорт CSV…") };
        expCsv.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.SaveFileDialog { Title = L.T("Экспорт CSV"), Filter = "CSV (*.csv)|*.csv", FileName = $"lfi-activity-{DateTime.Now:yyyy-MM-dd}.csv" };
            if (!RunWithModalDialog(() => dlg.ShowDialog() == true)) return;
            File.WriteAllText(dlg.FileName, db.ExportCsv(from, to));
            ShowToast("\uE74E", L.T("Экспортировано"), Path.GetFileName(dlg.FileName));
        };
        var clear = new MenuItem { Header = L.T("Очистить всю историю") };
        clear.Click += (_, _) =>
        {
            db.ClearAll();
            RenderActivityPage();
            ShowToast("\uE74D", L.T("История активности очищена"), null);
        };
        menu.Items.Add(imp);
        menu.Items.Add(expJson);
        menu.Items.Add(expCsv);
        menu.Items.Add(new Separator());
        menu.Items.Add(clear);
        menu.PlacementTarget = anchor;
        menu.IsOpen = true;
    }
}
