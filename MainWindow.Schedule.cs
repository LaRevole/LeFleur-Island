using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Built-in flexible Schedule planner (supports "лента" entries, multi-day masks,
/// day-specific overrides, and inline editing) inside the Calendar tab and live pill.
/// </summary>
public partial class MainWindow
{
    private static readonly SolidColorBrush ScheduleRingBrush = MakeFrozenBrush(0x5E, 0x9C, 0xFF);
    private static readonly SolidColorBrush ScheduleWarnBrush = MakeFrozenBrush(0xFF, 0x9F, 0x0A);
    private static readonly SolidColorBrush ScheduleChipActiveBg = MakeFrozenArgbBrush(48, 0x5E, 0x9C, 0xFF);

    private readonly HashSet<int> _selectedScheduleDays = [1, 2, 3, 4, 5, 6, 7];
    private string? _editingScheduleId;
    private string? _editingScheduleSetId; // null = creating new set when editor is open
    private bool _scheduleUiLoading;

    private static SolidColorBrush MakeFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush MakeFrozenArgbBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private void InitSchedule()
    {
        EnsureScheduleSets();
        if (string.IsNullOrWhiteSpace(ScheduleStartBox.Text)) ScheduleStartBox.Text = "08:30";
        if (string.IsNullOrWhiteSpace(ScheduleEndBox.Text)) ScheduleEndBox.Text = "10:00";
        RebuildScheduleDayChips();
        RefreshScheduleHint();
        RefreshScheduleUi();
    }

    private ScheduleSet EnsureScheduleSets()
    {
        string activeId = _settings.ActiveScheduleSetId;
        var active = ScheduleService.EnsureSets(_settings.ScheduleSets, _settings.ScheduleItems, ref activeId);
        if (activeId != _settings.ActiveScheduleSetId)
        {
            _settings.ActiveScheduleSetId = activeId;
        }
        return active;
    }

    private void SyncScheduleActiveSet()
    {
        EnsureScheduleSets();
        ScheduleService.SyncActiveSetItems(_settings.ScheduleSets, _settings.ActiveScheduleSetId, _settings.ScheduleItems);
    }

    private void RebuildScheduleSetChips()
    {
        if (ScheduleSetsRow == null) return;
        ScheduleSetsRow.Children.Clear();
        EnsureScheduleSets();

        foreach (var set in _settings.ScheduleSets)
        {
            var id = set.Id;
            bool active = id == _settings.ActiveScheduleSetId;
            var chip = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(0, 0, 5, 3),
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1),
                ToolTip = active
                    ? L.F("Активный сет: {0} ({1})", set.Name, set.Items.Count)
                    : L.F("Переключиться на сет «{0}» ({1})", set.Name, set.Items.Count),
            };
            if (active)
            {
                chip.Background = ScheduleChipActiveBg;
                chip.BorderBrush = ScheduleRingBrush;
            }
            else
            {
                chip.SetResourceReference(Border.BackgroundProperty, "ChipBg");
                chip.BorderBrush = Brushes.Transparent;
            }
            var tb = new TextBlock
            {
                Text = set.Name,
                FontSize = 11.5,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                MaxWidth = 130,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, active ? "Fg" : "Fg2");
            chip.Child = tb;
            chip.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (!active) SwitchScheduleSet(id, showToast: false);
            };
            ScheduleSetsRow.Children.Add(chip);
        }

        var addChip = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(0, 0, 0, 3),
            Cursor = Cursors.Hand,
            BorderThickness = new Thickness(1),
            BorderBrush = Brushes.Transparent,
            ToolTip = L.T("Создать новый сет расписания (например: Учёба, Работа)"),
        };
        addChip.SetResourceReference(Border.BackgroundProperty, "ChipBg");
        var addTb = new TextBlock { Text = "+ " + L.T("Сет"), FontSize = 11.5 };
        addTb.SetResourceReference(TextBlock.ForegroundProperty, "Fg3");
        addChip.Child = addTb;
        addChip.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            OpenScheduleSetEditor(renameSetId: null, initialName: "");
        };
        ScheduleSetsRow.Children.Add(addChip);

        if (ScheduleSetDeleteBtn != null)
            ScheduleSetDeleteBtn.IsEnabled = _settings.ScheduleSets.Count > 1;
    }

    private void SwitchScheduleSet(string setId, bool showToast)
    {
        EnsureScheduleSets();
        string activeId = _settings.ActiveScheduleSetId;
        var switched = ScheduleService.SwitchSet(_settings.ScheduleSets, _settings.ScheduleItems, setId, ref activeId);
        if (switched == null) return;
        _settings.ActiveScheduleSetId = activeId;
        CancelEditScheduleItem();
        _settings.Save();
        RefreshScheduleUi();
        UpdateLive();
        if (showToast)
            ShowToast("\uE787", L.T("Сет расписания"), switched.Name, ms: 2200);
    }

    private void OpenScheduleSetEditor(string? renameSetId, string initialName)
    {
        if (ScheduleSetEditorPanel == null || ScheduleSetNameBox == null) return;
        _editingScheduleSetId = renameSetId;
        ScheduleSetNameBox.Text = initialName;
        ScheduleSetSaveBtn.Content = renameSetId == null ? L.T("Создать") : L.T("Сохранить");
        ScheduleSetEditorPanel.Visibility = Visibility.Visible;
        ScheduleSetNameBox.Focus();
        ScheduleSetNameBox.SelectAll();
    }

    private void CloseScheduleSetEditor()
    {
        _editingScheduleSetId = null;
        if (ScheduleSetEditorPanel != null) ScheduleSetEditorPanel.Visibility = Visibility.Collapsed;
        if (ScheduleSetNameBox != null) ScheduleSetNameBox.Text = "";
    }

    private void ScheduleSetRename_Click(object sender, RoutedEventArgs e)
    {
        var active = EnsureScheduleSets();
        OpenScheduleSetEditor(active.Id, active.Name);
    }

    private void ScheduleSetDuplicate_Click(object sender, RoutedEventArgs e)
    {
        var active = EnsureScheduleSets();
        SyncScheduleActiveSet();
        var copy = ScheduleService.DuplicateSet(_settings.ScheduleSets, active.Id);
        if (copy == null) return;
        string activeId = _settings.ActiveScheduleSetId;
        ScheduleService.SwitchSet(_settings.ScheduleSets, _settings.ScheduleItems, copy.Id, ref activeId);
        _settings.ActiveScheduleSetId = activeId;
        CancelEditScheduleItem();
        _settings.Save();
        RefreshScheduleUi();
        UpdateLive();
        OpenScheduleSetEditor(copy.Id, copy.Name);
    }

    private void ScheduleSetDelete_Click(object sender, RoutedEventArgs e)
    {
        var active = EnsureScheduleSets();
        string activeId = _settings.ActiveScheduleSetId;
        if (!ScheduleService.DeleteSet(_settings.ScheduleSets, _settings.ScheduleItems, active.Id, ref activeId))
            return;
        _settings.ActiveScheduleSetId = activeId;
        CloseScheduleSetEditor();
        CancelEditScheduleItem();
        _settings.Save();
        RefreshScheduleUi();
        UpdateLive();
    }

    private void ScheduleSetSave_Click(object sender, RoutedEventArgs e)
    {
        var name = (ScheduleSetNameBox?.Text ?? "").Trim();
        if (name.Length == 0)
        {
            ScheduleSetNameBox?.Focus();
            return;
        }
        EnsureScheduleSets();
        if (_editingScheduleSetId != null)
        {
            ScheduleService.RenameSet(_settings.ScheduleSets, _editingScheduleSetId, name);
        }
        else
        {
            SyncScheduleActiveSet();
            var created = ScheduleService.AddSet(_settings.ScheduleSets, name);
            string activeId = _settings.ActiveScheduleSetId;
            ScheduleService.SwitchSet(_settings.ScheduleSets, _settings.ScheduleItems, created.Id, ref activeId);
            _settings.ActiveScheduleSetId = activeId;
            CancelEditScheduleItem();
        }
        CloseScheduleSetEditor();
        _settings.Save();
        RefreshScheduleUi();
        UpdateLive();
    }

    private void ScheduleSetCancel_Click(object sender, RoutedEventArgs e) => CloseScheduleSetEditor();

    private void ScheduleSetNameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ScheduleSetSave_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CloseScheduleSetEditor();
            e.Handled = true;
        }
    }

    private void SchedulePill_Click(object sender, MouseButtonEventArgs e)
    {
        if (_atelier || _invulnerable || _editMode) return;
        e.Handled = true;
        OpenSchedulePillMenu();
    }

    private void SchedulePill_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (_atelier || _invulnerable || _editMode) return;
        e.Handled = true;
        OpenSchedulePillMenu();
    }

    private void OpenSchedulePillMenu()
    {
        EnsureScheduleSets();
        var menu = new ContextMenu();
        foreach (var set in _settings.ScheduleSets)
        {
            var id = set.Id;
            var item = new MenuItem
            {
                Header = set.Name,
                IsCheckable = false,
                IsChecked = id == _settings.ActiveScheduleSetId,
            };
            item.Click += (_, _) => SwitchScheduleSet(id, showToast: true);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var pauseItem = new MenuItem { Header = IsSchedulePausedToday() ? L.T("Вернуть отсчёт") : L.T("Пауза на сегодня") };
        pauseItem.Click += (_, _) => ToggleSchedulePause();
        menu.Items.Add(pauseItem);
        var openItem = new MenuItem { Header = L.T("Настроить расписание…") };
        openItem.Click += (_, _) => OpenTab(TabCalendar);
        menu.Items.Add(openItem);
        menu.PlacementTarget = SchedulePill;
        menu.IsOpen = true;
    }

    private void RebuildScheduleDayChips()
    {
        if (ScheduleDaysRow == null) return;
        ScheduleDaysRow.Children.Clear();

        bool allSelected = _selectedScheduleDays.Count == 7;
        ScheduleDaysRow.Children.Add(MakeDayChip(L.T("Все"), allSelected, () =>
        {
            if (_selectedScheduleDays.Count == 7)
                _selectedScheduleDays.Clear();
            else
            {
                for (int d = 1; d <= 7; d++) _selectedScheduleDays.Add(d);
            }
            RebuildScheduleDayChips();
            RefreshScheduleHint();
        }));

        for (int day = 1; day <= 7; day++)
        {
            int d = day;
            bool selected = _selectedScheduleDays.Contains(d);
            ScheduleDaysRow.Children.Add(MakeDayChip(ScheduleService.DayLabel(d), selected, () =>
            {
                if (!_selectedScheduleDays.Remove(d))
                    _selectedScheduleDays.Add(d);
                RebuildScheduleDayChips();
                RefreshScheduleHint();
            }));
        }
    }

    private Border MakeDayChip(string label, bool active, Action onClick)
    {
        var chip = new Border
        {
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(7, 4, 7, 4),
            Margin = new Thickness(0, 0, 4, 3),
            Cursor = Cursors.Hand,
            BorderThickness = new Thickness(1),
            ToolTip = label == L.T("Все")
                ? L.T("Выбрать все дни / сбросить выбор")
                : L.T("Нажмите, чтобы включить или исключить день"),
        };
        if (active)
        {
            chip.Background = ScheduleChipActiveBg;
            chip.BorderBrush = ScheduleRingBrush;
        }
        else
        {
            chip.SetResourceReference(Border.BackgroundProperty, "ChipBg");
            chip.BorderBrush = Brushes.Transparent;
        }

        var text = new TextBlock
        {
            Text = label,
            FontSize = 11,
            FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, active ? "Fg" : "Fg3");
        chip.Child = text;
        chip.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };
        return chip;
    }

    private void RefreshScheduleHint(string? error = null)
    {
        if (ScheduleHint == null) return;
        if (error != null)
        {
            ScheduleHint.Text = error;
            ScheduleHint.Foreground = ScheduleWarnBrush;
            return;
        }

        if (_selectedScheduleDays.Count == 0)
        {
            ScheduleHint.Text = L.T("Выберите хотя бы один день недели (или нажмите «Все»).");
            ScheduleHint.Foreground = ScheduleWarnBrush;
            return;
        }

        var dayText = ScheduleService.FormatDays(_selectedScheduleDays);
        if (_selectedScheduleDays.Count == 7)
            ScheduleHint.Text = L.F("Выбрано: {0}. Кликните по дню (напр. «Пн»), чтобы исключить его.", dayText);
        else
            ScheduleHint.Text = L.F("Выбрано: {0}. Совпадающее название перекроет «Каждый день» в эти дни.", dayText);
        ScheduleHint.SetResourceReference(TextBlock.ForegroundProperty, "Fg3");
    }

    private void RefreshScheduleUi()
    {
        if (ScheduleTile == null) return;
        _scheduleUiLoading = true;
        try
        {
            EnsureScheduleSets();
            ScheduleTile.Visibility = _settings.ScheduleEnabled ? Visibility.Visible : Visibility.Collapsed;
            SchedulePillSwitch.IsChecked = _settings.ShowScheduleInPill;
            if (!_settings.ScheduleEnabled) return;
            RebuildScheduleSetChips();

            var now = DateTime.Now;
            bool pausedToday = IsSchedulePausedToday();
            var (_, overriddenIds) = ScheduleService.ResolveForDay(_settings.ScheduleItems, now.DayOfWeek);
            var status = ScheduleService.GetStatus(_settings.ScheduleItems, now);

            if (SchedulePauseButton != null)
            {
                SchedulePauseButton.Content = pausedToday ? L.T("Вернуть") : L.T("Пауза");
                var shortcut = ActiveScheduleToggleShortcut();
                SchedulePauseButton.ToolTip = shortcut != null
                    ? L.F(pausedToday ? "Возобновить отсчёт расписания ({0})" : "Остановить отсчёт на сегодня ({0})", shortcut)
                    : L.T(pausedToday ? "Возобновить отсчёт расписания" : "Остановить отсчёт на сегодня");
            }

            if (pausedToday)
            {
                ScheduleSummary.Text = L.T("Отсчёт остановлен на сегодня · завтра продолжится");
                ScheduleSummary.Foreground = ScheduleWarnBrush;
            }
            else if (status.Current is { } cur)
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
                ScheduleSummary.Text = L.T("На сегодня больше нет занятий");
                ScheduleSummary.SetResourceReference(TextBlock.ForegroundProperty, "Fg3");
            }
            else
            {
                ScheduleSummary.Text = L.T("Добавьте ленту, пару или урок ниже");
                ScheduleSummary.SetResourceReference(TextBlock.ForegroundProperty, "Fg3");
            }

            ScheduleList.Children.Clear();
            var sorted = ScheduleService.SortedEntries(_settings.ScheduleItems, now.DayOfWeek);
            foreach (var item in sorted)
            {
                bool isCurrent = !pausedToday && status.Current?.Id == item.Id;
                bool isToday = ScheduleService.AppliesToDay(item, now.DayOfWeek);
                bool isOverridden = overriddenIds.Contains(item.Id);
                ScheduleList.Children.Add(BuildScheduleRow(item, isCurrent, isToday && !pausedToday, isOverridden, status));
            }
        }
        finally
        {
            _scheduleUiLoading = false;
        }
    }

    private FrameworkElement BuildScheduleRow(
        ScheduleItem item, bool isCurrent, bool isToday, bool isOverridden, ScheduleStatus status)
    {
        bool isEditing = _editingScheduleId == item.Id;
        var card = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 7, 6, 7),
            Margin = new Thickness(0, 0, 0, 6),
            Opacity = isToday && !isOverridden ? 1.0 : 0.56,
        };
        card.SetResourceReference(Border.BackgroundProperty, isCurrent || isEditing ? "TileBgHover" : "ChipBg");
        if (isCurrent || isEditing)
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

        var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 6, 0) };
        var titleBlock = new TextBlock
        {
            Text = item.Title,
            FontSize = 12.5,
            FontWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        titleBlock.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
        titleStack.Children.Add(titleBlock);

        var metaParts = new List<string> { ScheduleService.FormatDays(item) };
        if (!string.IsNullOrWhiteSpace(item.Room)) metaParts.Add(item.Room.Trim());
        if (isOverridden) metaParts.Add(L.T("перекрыто сегодня"));
        else if (isCurrent) metaParts.Add(L.F("осталось {0}", ScheduleService.FormatCountdown(status.Remaining)));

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

        var edit = new Button
        {
            Content = "\uE70F",
            FontFamily = (FontFamily)FindResource("IconFont"),
            Width = 24,
            Height = 24,
            FontSize = 11,
            Padding = new Thickness(0),
            Cursor = Cursors.Hand,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            ToolTip = L.T("Изменить"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        edit.SetResourceReference(Button.ForegroundProperty, isEditing ? "Accent" : "Fg3");
        edit.Click += (_, _) => BeginEditScheduleItem(item);
        Grid.SetColumn(edit, 2);
        row.Children.Add(edit);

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
            if (_editingScheduleId == item.Id) CancelEditScheduleItem();
            _settings.ScheduleItems.RemoveAll(x => x.Id == item.Id);
            SyncScheduleActiveSet();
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

    private void BeginEditScheduleItem(ScheduleItem item)
    {
        _editingScheduleId = item.Id;
        ScheduleTitleBox.Text = item.Title;
        ScheduleStartBox.Text = item.StartTime;
        ScheduleEndBox.Text = item.EndTime;
        ScheduleRoomBox.Text = item.Room;

        _selectedScheduleDays.Clear();
        var days = ScheduleService.EffectiveDays(item);
        if (days.Count == 0)
        {
            for (int d = 1; d <= 7; d++) _selectedScheduleDays.Add(d);
        }
        else
        {
            foreach (int d in days) _selectedScheduleDays.Add(d);
        }

        ScheduleAddButton.Content = L.T("Сохранить");
        ScheduleCancelEditButton.Visibility = Visibility.Visible;
        RebuildScheduleDayChips();
        RefreshScheduleHint();
        RefreshScheduleUi();
        ScheduleTitleBox.Focus();
    }

    private void CancelEditScheduleItem()
    {
        _editingScheduleId = null;
        ScheduleTitleBox.Text = "";
        ScheduleRoomBox.Text = "";
        ScheduleAddButton.Content = L.T("Добавить");
        ScheduleCancelEditButton.Visibility = Visibility.Collapsed;
        RefreshScheduleHint();
        RefreshScheduleUi();
    }

    private void ScheduleCancelEdit_Click(object sender, RoutedEventArgs e) =>
        CancelEditScheduleItem();

    private void Schedule_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ScheduleAdd_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && _editingScheduleId != null)
        {
            CancelEditScheduleItem();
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
            RefreshScheduleHint(L.T("Введите название ленты, пары или урока."));
            ScheduleTitleBox.Focus();
            return;
        }
        if (start == null || end == null || end <= start)
        {
            RefreshScheduleHint(L.T("Укажите время в формате ЧЧ:ММ, где конец позже начала."));
            return;
        }
        if (_selectedScheduleDays.Count == 0)
        {
            RefreshScheduleHint(L.T("Выберите хотя бы один день недели (или нажмите «Все»)."));
            return;
        }

        var normalizedDays = ScheduleService.NormalizeDays(_selectedScheduleDays);
        bool daily = normalizedDays.Count == 7;
        var daysToSave = daily ? new List<int>() : normalizedDays;
        int legacyDay = daily ? -1 : normalizedDays.Count == 1 ? normalizedDays[0] : -1;

        var startStr = $"{start.Value.Hours:00}:{start.Value.Minutes:00}";
        var endStr = $"{end.Value.Hours:00}:{end.Value.Minutes:00}";
        var room = ScheduleRoomBox.Text.Trim();

        if (_editingScheduleId != null
            && _settings.ScheduleItems.FirstOrDefault(x => x.Id == _editingScheduleId) is { } existing)
        {
            existing.Title = title;
            existing.StartTime = startStr;
            existing.EndTime = endStr;
            existing.Room = room;
            existing.Days = daysToSave;
            existing.DayOfWeek = legacyDay;
            _editingScheduleId = null;
            ScheduleAddButton.Content = L.T("Добавить");
            ScheduleCancelEditButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            _settings.ScheduleItems.Add(new ScheduleItem
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Title = title,
                StartTime = startStr,
                EndTime = endStr,
                Room = room,
                Days = daysToSave,
                DayOfWeek = legacyDay,
            });
        }

        SyncScheduleActiveSet();
        _settings.Save();
        ScheduleTitleBox.Text = "";
        ScheduleRoomBox.Text = "";
        RefreshScheduleHint();
        RefreshScheduleUi();
        UpdateLive();
    }

    private void SchedulePillSwitch_Click(object sender, RoutedEventArgs e)
    {
        if (_scheduleUiLoading) return;
        _settings.ShowScheduleInPill = SchedulePillSwitch.IsChecked == true;
        if (ShowScheduleInPillSwitch != null) ShowScheduleInPillSwitch.IsChecked = _settings.ShowScheduleInPill;
        if (ShowScheduleWithKaraokeSwitch != null)
            ShowScheduleWithKaraokeSwitch.IsEnabled = _settings.ScheduleEnabled && _settings.ShowScheduleInPill;
        _settings.Save();
        UpdateLive();
    }

    private bool IsSchedulePausedToday() =>
        ScheduleService.IsPausedForDate(_settings.SchedulePausedDate, DateTime.Now);

    private void SchedulePauseButton_Click(object sender, RoutedEventArgs e) =>
        ToggleSchedulePause();

    private void ToggleSchedulePause()
    {
        if (!_settings.ScheduleEnabled)
        {
            ShowToast("\uE787", L.T("Расписание выключено в Настройках"), null);
            return;
        }

        bool wasPaused = IsSchedulePausedToday();
        if (wasPaused)
        {
            _settings.SchedulePausedDate = "";
            _settings.Save();
            ShowToast("\uE787", L.T("Отсчёт расписания возобновлён"), null);
        }
        else
        {
            _settings.SchedulePausedDate = ScheduleService.TodayPauseKey(DateTime.Now);
            _settings.Save();
            var hint = ActiveScheduleToggleShortcut() is { } key
                ? L.F("Нажмите {0} для возврата · завтра продолжится сам", key)
                : L.T("Завтра отсчёт продолжится автоматически");
            ShowToast("\uE787", L.T("Отсчёт расписания остановлен на сегодня"), hint);
        }
        RefreshScheduleUi();
        UpdateLive();
    }

    private (string Text, double Progress, string Tooltip)? SchedulePillEntry(bool compact = false)
    {
        if (_settings.ScheduleSets.Count == 0 || string.IsNullOrEmpty(_settings.ActiveScheduleSetId))
            EnsureScheduleSets();
        if (!_settings.ScheduleEnabled || !_settings.ShowScheduleInPill || _settings.ScheduleItems.Count == 0 || IsSchedulePausedToday())
            return null;
        var status = ScheduleService.GetStatus(_settings.ScheduleItems, DateTime.Now);
        if (status.Current is { } cur)
        {
            var left = ScheduleService.FormatCountdown(status.Remaining);
            var text = compact
                ? ScheduleService.FormatCompactKaraokeText(status)
                : ScheduleService.FormatPillText(status, maxTitleLength: 18);
            var tip = L.F("{0} · {1}–{2}\nОсталось {3}", cur.Title, cur.StartTime, cur.EndTime, left);
            return (text, Math.Round(Math.Clamp(status.Progress, 0.01, 1.0), 2), tip);
        }
        if (status.Next is { } nxt && status.StartsIn <= TimeSpan.FromMinutes(30))
        {
            var wait = ScheduleService.FormatCountdown(status.StartsIn);
            string text;
            if (compact)
            {
                text = ScheduleService.FormatCompactKaraokeText(status);
            }
            else
            {
                var shortTitle = nxt.Title.Trim();
                if (shortTitle.Length > 14) shortTitle = shortTitle[..13].TrimEnd() + "…";
                text = L.F("{0} · через {1}", shortTitle, wait);
            }
            var tip = L.F("Далее: {0} · {1}–{2}\nНачнётся через {3}", nxt.Title, nxt.StartTime, nxt.EndTime, wait);
            return (text, -1, tip);
        }
        return null;
    }
}
