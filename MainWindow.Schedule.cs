using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Built-in class/lesson Schedule planner inside the Calendar tab and live pill activity.
/// </summary>
public partial class MainWindow
{
    private static readonly SolidColorBrush ScheduleRingBrush = MakeFrozenBrush(0x5E, 0x9C, 0xFF);
    private static readonly SolidColorBrush ScheduleWarnBrush = MakeFrozenBrush(0xFF, 0x9F, 0x0A);
    private bool _scheduleUiLoading;

    private static SolidColorBrush MakeFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void InitSchedule()
    {
        if (ScheduleDayBox.Items.Count == 0)
        {
            foreach (int day in new[] { -1, 1, 2, 3, 4, 5, 6, 7 })
            {
                ScheduleDayBox.Items.Add(new ComboBoxItem
                {
                    Content = ScheduleService.DayLabel(day),
                    Tag = day,
                });
            }
            ScheduleDayBox.SelectedIndex = 0;
        }
        if (string.IsNullOrWhiteSpace(ScheduleStartBox.Text)) ScheduleStartBox.Text = "09:00";
        if (string.IsNullOrWhiteSpace(ScheduleEndBox.Text)) ScheduleEndBox.Text = "10:30";

        RefreshScheduleUi();
    }

    private void RefreshScheduleUi()
    {
        if (ScheduleTile == null) return;
        _scheduleUiLoading = true;
        try
        {
            ScheduleTile.Visibility = _settings.ScheduleEnabled ? Visibility.Visible : Visibility.Collapsed;
            SchedulePillSwitch.IsChecked = _settings.ShowScheduleInPill;
            if (!_settings.ScheduleEnabled) return;

            var now = DateTime.Now;
            var status = ScheduleService.GetStatus(_settings.ScheduleItems, now);

            if (status.Current is { } cur)
            {
                ScheduleSummary.Text = L.F("Сейчас: {0} · осталось {1}",
                    cur.Title, ScheduleService.FormatCountdown(status.Remaining));
                ScheduleSummary.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            }
            else if (status.Next is { } nxt)
            {
                ScheduleSummary.Text = L.F("Далее: {0} ({1}) · через {2}",
                    nxt.Title, nxt.StartTime, ScheduleService.FormatCountdown(status.StartsIn));
                ScheduleSummary.SetResourceReference(TextBlock.ForegroundProperty, "Fg2");
            }
            else if (_settings.ScheduleItems.Count > 0)
            {
                ScheduleSummary.Text = L.T("На сегодня больше нет пар");
                ScheduleSummary.SetResourceReference(TextBlock.ForegroundProperty, "Fg3");
            }
            else
            {
                ScheduleSummary.Text = L.T("Добавьте пару или урок ниже");
                ScheduleSummary.SetResourceReference(TextBlock.ForegroundProperty, "Fg3");
            }

            ScheduleList.Children.Clear();
            var sorted = ScheduleService.SortedEntries(_settings.ScheduleItems, now.DayOfWeek);
            foreach (var item in sorted)
            {
                bool isCurrent = status.Current?.Id == item.Id;
                bool isToday = ScheduleService.AppliesToDay(item, now.DayOfWeek);
                ScheduleList.Children.Add(BuildScheduleRow(item, isCurrent, isToday, status));
            }
        }
        finally
        {
            _scheduleUiLoading = false;
        }
    }

    private FrameworkElement BuildScheduleRow(ScheduleItem item, bool isCurrent, bool isToday, ScheduleStatus status)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 7, 6, 7),
            Margin = new Thickness(0, 0, 0, 6),
            Opacity = isToday ? 1.0 : 0.62,
        };
        card.SetResourceReference(Border.BackgroundProperty, isCurrent ? "TileBgHover" : "ChipBg");
        if (isCurrent)
        {
            card.BorderThickness = new Thickness(1);
            card.BorderBrush = ScheduleRingBrush;
        }

        var stack = new StackPanel();
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var timeText = new TextBlock
        {
            Text = $"{item.StartTime}–{item.EndTime}",
            FontSize = 11.5,
            FontWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        timeText.SetResourceReference(TextBlock.ForegroundProperty, isCurrent ? "Fg" : "Fg2");
        row.Children.Add(timeText);

        var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) };
        var titleBlock = new TextBlock
        {
            Text = item.Title,
            FontSize = 12.5,
            FontWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        titleBlock.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
        titleStack.Children.Add(titleBlock);

        var metaParts = new List<string> { ScheduleService.DayLabel(item.DayOfWeek) };
        if (!string.IsNullOrWhiteSpace(item.Room)) metaParts.Add(item.Room.Trim());
        if (isCurrent) metaParts.Add(L.F("осталось {0}", ScheduleService.FormatCountdown(status.Remaining)));
        var metaBlock = new TextBlock
        {
            Text = string.Join(" · ", metaParts),
            FontSize = 10.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        metaBlock.SetResourceReference(TextBlock.ForegroundProperty, isCurrent ? "Accent" : "Fg3");
        titleStack.Children.Add(metaBlock);
        Grid.SetColumn(titleStack, 1);
        row.Children.Add(titleStack);

        var del = new Button
        {
            Content = "×",
            Width = 24,
            Height = 24,
            FontSize = 14,
            Padding = new Thickness(0),
            Cursor = Cursors.Hand,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            ToolTip = L.T("Удалить"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        del.SetResourceReference(Button.ForegroundProperty, "Fg3");
        del.Click += (_, _) =>
        {
            _settings.ScheduleItems.RemoveAll(x => x.Id == item.Id);
            _settings.Save();
            RefreshScheduleUi();
            UpdateLive();
        };
        Grid.SetColumn(del, 3);
        row.Children.Add(del);

        stack.Children.Add(row);

        if (isCurrent)
        {
            var track = new Border
            {
                Height = 3,
                CornerRadius = new CornerRadius(1.5),
                Margin = new Thickness(0, 6, 4, 0),
                Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                ClipToBounds = true,
            };
            var fill = new Border
            {
                Height = 3,
                CornerRadius = new CornerRadius(1.5),
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = ScheduleRingBrush,
                Width = Math.Max(6, 510 * Math.Clamp(status.Progress, 0, 1)),
            };
            track.Child = fill;
            stack.Children.Add(track);
        }

        card.Child = stack;
        return card;
    }

    private void Schedule_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ScheduleAdd_Click(sender, e);
            e.Handled = true;
        }
    }

    private void ScheduleAdd_Click(object sender, RoutedEventArgs e)
    {
        var title = ScheduleTitleBox.Text.Trim();
        var start = ScheduleService.ParseTime(ScheduleStartBox.Text);
        var end = ScheduleService.ParseTime(ScheduleEndBox.Text);
        if (title.Length == 0)
        {
            ScheduleHint.Text = L.T("Введите название пары или урока.");
            ScheduleHint.Foreground = ScheduleWarnBrush;
            ScheduleTitleBox.Focus();
            return;
        }
        if (start == null || end == null || end <= start)
        {
            ScheduleHint.Text = L.T("Укажите время в формате ЧЧ:ММ, где конец позже начала.");
            ScheduleHint.Foreground = ScheduleWarnBrush;
            return;
        }

        int day = ScheduleDayBox.SelectedItem is ComboBoxItem { Tag: int d } ? d : -1;
        var entry = new ScheduleItem
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Title = title,
            StartTime = $"{start.Value.Hours:00}:{start.Value.Minutes:00}",
            EndTime = $"{end.Value.Hours:00}:{end.Value.Minutes:00}",
            Room = ScheduleRoomBox.Text.Trim(),
            DayOfWeek = day,
        };
        _settings.ScheduleItems.Add(entry);
        _settings.Save();

        ScheduleTitleBox.Text = "";
        ScheduleRoomBox.Text = "";
        ScheduleHint.Text = L.T("Время: ЧЧ:ММ (например, 09:00 и 10:30). Кабинет можно оставить пустым.");
        ScheduleHint.SetResourceReference(TextBlock.ForegroundProperty, "Fg3");
        RefreshScheduleUi();
        UpdateLive();
    }

    private void SchedulePillSwitch_Click(object sender, RoutedEventArgs e)
    {
        if (_scheduleUiLoading) return;
        _settings.ShowScheduleInPill = SchedulePillSwitch.IsChecked == true;
        if (ShowScheduleInPillSwitch != null) ShowScheduleInPillSwitch.IsChecked = _settings.ShowScheduleInPill;
        _settings.Save();
        UpdateLive();
    }

    private (string Text, double Progress)? SchedulePillEntry()
    {
        if (!_settings.ScheduleEnabled || !_settings.ShowScheduleInPill || _settings.ScheduleItems.Count == 0)
            return null;
        var status = ScheduleService.GetStatus(_settings.ScheduleItems, DateTime.Now);
        if (status.Current != null)
            return (ScheduleService.FormatPillText(status), status.Progress);
        if (status.Next != null && status.StartsIn <= TimeSpan.FromMinutes(30))
            return (ScheduleService.FormatPillText(status), -1);
        return null;
    }
}
