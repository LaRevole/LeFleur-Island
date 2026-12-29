using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DynamicIsland.Services;
using Forms = System.Windows.Forms;

namespace DynamicIsland;

/// <summary>
/// Customization for the System tab (show/hide &amp; reset order for every block/tile)
/// plus tray icon visibility toggles and the live RAM usage percentage tray icon.
/// </summary>
public partial class MainWindow
{
    private static readonly (string Id, string Label)[] SystemBlockDefs =
    [
        ("control", "Пункт управления"),
        ("mixer", "Громкость программ"),
        ("discord", "Discord"),
        ("focus", "Не беспокоить"),
        ("privacy", "Микрофон и камера"),
        ("battery", "Заряд устройств"),
        ("cpuboost", "Турбобуст ЦП"),
        ("ramclean", "Очистка ОЗУ"),
        ("monitorbrightness", "Яркость мониторов"),
    ];

    private static readonly string[] SystemOrderKeys =
        ["system", "system-load", "system-row2", "system-row3"];

    private bool _systemCustLoading;
    private Forms.NotifyIcon? _ramTray;
    private System.Drawing.Icon? _ramTrayCurrentIcon;
    private int _ramTrayLastPercent = -1;

    private void InitSystemCustomize()
    {
        PinSystemTopControls();
        BuildSystemBlockChips(SystemCustomizeChips);
        BuildSystemBlockChips(SettingsSystemBlocksChips);
        ApplySystemBlockVisibility();
    }

    private void PinSystemTopControls()
    {
        SystemPage.Children.Remove(SystemCustomizePanel);
        SystemPage.Children.Insert(0, SystemCustomizePanel);
    }

    private void BuildSystemBlockChips(Panel? host)
    {
        if (host == null) return;
        host.Children.Clear();
        var style = (Style)FindResource("ChipToggle");
        foreach (var (id, label) in SystemBlockDefs)
        {
            var cb = new CheckBox
            {
                Style = style,
                Content = L.T(label),
                Tag = id,
                IsChecked = !_settings.HiddenSystemBlocks.Contains(id),
            };
            cb.Click += (_, _) =>
            {
                if (_systemCustLoading) return;
                bool visible = cb.IsChecked == true;
                if (visible) _settings.HiddenSystemBlocks.Remove(id);
                else if (!_settings.HiddenSystemBlocks.Contains(id)) _settings.HiddenSystemBlocks.Add(id);
                _settings.Save();
                SyncSystemBlockChips();
                ApplySystemBlockVisibility();
            };
            host.Children.Add(cb);
        }
    }

    private void SyncSystemBlockChips()
    {
        _systemCustLoading = true;
        try
        {
            foreach (var host in new Panel?[] { SystemCustomizeChips, SettingsSystemBlocksChips })
            {
                if (host == null) continue;
                foreach (var cb in host.Children.OfType<CheckBox>())
                {
                    if (cb.Tag is string id)
                        cb.IsChecked = !_settings.HiddenSystemBlocks.Contains(id);
                }
            }
        }
        finally
        {
            _systemCustLoading = false;
        }
    }

    private void SystemCustomizeToggle_Click(object sender, RoutedEventArgs e)
    {
        SystemCustomizePanel.Visibility = SystemCustomizePanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        if (SystemPage.IsVisible) Remeasure();
    }

    private void SystemBlocksShowAll_Click(object sender, RoutedEventArgs e)
    {
        _settings.HiddenSystemBlocks.Clear();
        _settings.Save();
        SyncSystemBlockChips();
        ApplySystemBlockVisibility();
    }

    private void SystemBlocksResetOrder_Click(object sender, RoutedEventArgs e)
    {
        foreach (var key in SystemOrderKeys) _settings.TileOrder.Remove(key);
        _settings.Save();
        RestoreDefaultSystemOrder();
        ApplySystemBlockVisibility();
        ShowToast("\uE72C", L.T("Порядок блоков сброшен"), L.T("Вкладка «Система»"));
    }

    private void RestoreDefaultSystemOrder()
    {
        Views.TileReorder.Apply(SystemPage, ["control", "mixer", "system-load", "system-row2", "system-row3", "cpuboost", "ramclean", "monitorbrightness"]);
        PinSystemTopControls();
        Views.TileReorder.Apply(SystemLoads, ["cpu", "gpu", "ram"]);
        Views.TileReorder.Apply(SystemRow2, ["discord", "focus"]);
        Views.TileReorder.Apply(SystemRow3, ["privacy", "battery"]);
        EvenSystemVerticalGaps();
    }

    /// <summary>Enforces an exact, uniform 10px gap between all visible SystemPage blocks regardless of order.</summary>
    private void EvenSystemVerticalGaps()
    {
        bool first = true;
        foreach (var el in SystemPage.Children.OfType<FrameworkElement>())
        {
            if (el == SystemCustomizePanel) continue;
            if (el.Visibility != Visibility.Visible) continue;
            el.Margin = new Thickness(0, first ? 0 : 10, 0, 0);
            first = false;
        }
    }

    private void ApplySystemBlockVisibility()
    {
        bool Hidden(string id) => _settings.HiddenSystemBlocks.Contains(id);

        foreach (var el in SystemPage.Children.OfType<FrameworkElement>())
        {
            if (el is UniformGrid pairRow && (pairRow == SystemRow2 || pairRow == SystemRow3))
            {
                int visibleCount = 0;
                foreach (var child in pairRow.Children.OfType<FrameworkElement>())
                {
                    var uid = child.Uid;
                    bool show = string.IsNullOrEmpty(uid) || !Hidden(uid);
                    child.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                    if (show) visibleCount++;
                }
                pairRow.Columns = Math.Max(1, visibleCount);
                pairRow.Visibility = visibleCount > 0 ? Visibility.Visible : Visibility.Collapsed;
                EvenVisibleGaps(pairRow);
                continue;
            }

            if (el == SystemLoads)
            {
                UpdateSystemLoadsVisibility();
                continue;
            }

            if (el == MixerTile)
            {
                MixerTile.Visibility = !Hidden("mixer") && MixerRows.Children.Count > 0
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                continue;
            }

            if (el == SystemCustomizePanel) continue;
            if (!string.IsNullOrEmpty(el.Uid))
                el.Visibility = Hidden(el.Uid) ? Visibility.Collapsed : Visibility.Visible;
        }

        EvenSystemVerticalGaps();
        if (SystemPage.IsVisible) Remeasure();
    }

    private static void EvenVisibleGaps(Panel row)
    {
        var visible = row.Children.OfType<FrameworkElement>().Where(c => c.Visibility == Visibility.Visible).ToList();
        for (int i = 0; i < visible.Count; i++)
            visible[i].Margin = new Thickness(i == 0 ? 0 : 5, visible[i].Margin.Top, i == visible.Count - 1 ? 0 : 5, visible[i].Margin.Bottom);
    }

    // ------------------------------------------------------------------ Tray visibility & RAM usage icon

    private void ApplyTrayVisibility()
    {
        if (_tray != null) _tray.Visible = _settings.ShowTrayIcon;

        if (_settings.ShowRamTrayIcon)
        {
            EnsureRamTray();
            if (_ramTray != null) _ramTray.Visible = true;
            UpdateRamTrayIcon(force: true);
        }
        else
        {
            DisposeRamTray();
        }
    }

    private void EnsureRamTray()
    {
        if (_ramTray != null) return;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(L.T("Очистить ОЗУ сейчас"), null, (_, _) => _ = RunMemoryCleanAsync(manual: true));
        var autoItem = new Forms.ToolStripMenuItem(L.T("Автоочистка ОЗУ")) { CheckOnClick = false };
        autoItem.Click += (_, _) =>
        {
            _settings.MemoryAutoClean = !_settings.MemoryAutoClean;
            _settings.Save();
            if (SystemPage.IsVisible) RefreshMemoryCleanUi();
        };
        menu.Items.Add(autoItem);
        menu.Items.Add(L.T("Открыть «Система»"), null, (_, _) => OpenTab(TabSystem));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(L.T("Скрыть значок ОЗУ"), null, (_, _) =>
        {
            _settings.ShowRamTrayIcon = false;
            _settings.Save();
            if (ShowRamTrayIconSwitch != null) ShowRamTrayIconSwitch.IsChecked = false;
            ApplyTrayVisibility();
        });
        menu.Opening += (_, _) =>
        {
            autoItem.Checked = _settings.MemoryAutoClean;
            autoItem.Text = L.F("Автоочистка при ≥ {0}%", _settings.MemoryAutoCleanThreshold);
        };

        var snap = MemoryCleanerService.ReadMemory();
        var icon = RamTrayIconService.RenderPercentIcon(snap.Percent, Forms.SystemInformation.SmallIconSize);
        _ramTrayCurrentIcon = icon;
        _ramTrayLastPercent = snap.Percent;
        _ramTray = new Forms.NotifyIcon
        {
            Icon = icon,
            Text = RamTrayIconService.FormatTooltip(snap),
            Visible = true,
            ContextMenuStrip = menu,
        };
        _ramTray.MouseClick += (_, a) =>
        {
            if (a.Button == Forms.MouseButtons.Left)
                _ = RunMemoryCleanAsync(manual: true);
        };
    }

    private void UpdateRamTrayIcon(bool force = false)
    {
        if (_ramTray == null || !_settings.ShowRamTrayIcon) return;
        var snap = MemoryCleanerService.ReadMemory();
        if (snap.TotalBytes == 0) return;

        _ramTray.Text = RamTrayIconService.FormatTooltip(snap);
        if (!force && snap.Percent == _ramTrayLastPercent) return;

        var oldIcon = _ramTrayCurrentIcon;
        var newIcon = RamTrayIconService.RenderPercentIcon(snap.Percent, Forms.SystemInformation.SmallIconSize);
        _ramTrayCurrentIcon = newIcon;
        _ramTrayLastPercent = snap.Percent;
        _ramTray.Icon = newIcon;
        oldIcon?.Dispose();
    }

    private void DisposeRamTray()
    {
        var tray = _ramTray;
        var icon = _ramTrayCurrentIcon;
        _ramTray = null;
        _ramTrayCurrentIcon = null;
        _ramTrayLastPercent = -1;
        if (tray != null)
        {
            tray.Visible = false;
            tray.Dispose();
        }
        icon?.Dispose();
    }

    private void TraySettings_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsLoading) return;
        _settings.ShowTrayIcon = ShowTrayIconSwitch.IsChecked == true;
        _settings.ShowRamTrayIcon = ShowRamTrayIconSwitch.IsChecked == true;
        _settings.Save();
        ApplyTrayVisibility();
    }
}
