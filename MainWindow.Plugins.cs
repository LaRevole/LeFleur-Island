using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Native Plugins manager inside LFI: auto-discovers plugins from bundled & user folders,
/// renders toggle switches and manifest-driven settings, supervises plugin processes,
/// and starts/stops the internal 127.0.0.1 API bridge automatically.
/// </summary>
public partial class MainWindow
{
    private static readonly SolidColorBrush PluginOkBrush = MakeFrozenBrush(0x30, 0xD1, 0x58);
    private static readonly SolidColorBrush PluginErrBrush = MakeFrozenBrush(0xFF, 0x45, 0x3A);
    private static readonly SolidColorBrush PluginOffBrush = MakeFrozenBrush(0x8E, 0x8E, 0x93);

    private readonly PluginApiService _pluginApi = new();
    private readonly PluginManager _pluginManager = new();
    private readonly Dictionary<string, SolidColorBrush> _pluginBrushCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _expandedPluginSettings = new(StringComparer.Ordinal);
    private List<PluginManager.InstalledPlugin> _installedPlugins = [];

    private bool PluginApiNeeded => _settings.PluginApiEnabled || _settings.EnabledPlugins.Count > 0;

    private void InitPluginApi()
    {
        _pluginApi.StateProvider = BuildPluginStateSnapshot;
        _pluginApi.PillsChanged += () =>
        {
            if (_shutDown) return;
            _ = Dispatcher.BeginInvoke(() =>
            {
                UpdateLive();
                RefreshPluginStatusOnly();
            });
        };
        _pluginApi.ToastRequested += toast =>
        {
            if (_shutDown) return;
            _ = Dispatcher.BeginInvoke(() =>
            {
                Action? onClick = MakePluginClickAction(toast.Url, toast.Tab);
                var brush = ResolvePluginBrush(toast.ColorHex);
                ShowToast(toast.Icon, toast.Title, toast.Text, onClick, brush, ms: toast.DurationMs, keep: toast.Keep);
            });
        };
        _pluginManager.StatusChanged += () =>
        {
            if (_shutDown) return;
            _ = Dispatcher.BeginInvoke(RefreshPluginsUi);
        };

        _installedPlugins = PluginManager.Discover();

        if (!Settings.Safe && PluginApiNeeded)
        {
            _ = Task.Run(() =>
            {
                if (EnsurePluginApiRunning())
                    StartEnabledPlugins();
                _ = Dispatcher.BeginInvoke(RefreshPluginsUi);
            });
        }
        else
        {
            RefreshPluginsUi();
        }
    }

    private void ShutdownPlugins()
    {
        _pluginManager.Dispose();
        _pluginApi.Dispose();
    }

    private void EnsurePluginToken()
    {
        if (string.IsNullOrWhiteSpace(_settings.PluginApiToken))
        {
            _settings.PluginApiToken = PluginApiService.GenerateToken();
            _settings.Save();
        }
    }

    private bool EnsurePluginApiRunning()
    {
        if (_pluginApi.IsRunning) return true;
        EnsurePluginToken();
        return _pluginApi.Start(_settings.PluginApiPort, _settings.PluginApiToken, writeDiscovery: _settings.PluginApiEnabled);
    }

    private void SyncPluginApiBridge()
    {
        if (PluginApiNeeded && !Settings.Safe)
        {
            EnsurePluginApiRunning();
        }
        else if (_pluginApi.IsRunning)
        {
            _pluginApi.Stop();
        }
    }

    private void StartEnabledPlugins()
    {
        if (Settings.Safe) return;
        foreach (var id in _settings.EnabledPlugins.ToList())
        {
            var plugin = _installedPlugins.FirstOrDefault(p => p.Manifest.Id == id);
            if (plugin == null) continue;
            if (!EnsurePluginApiRunning()) break;
            _pluginManager.Start(plugin, _pluginApi.Port, _settings.PluginApiToken, _settings.PluginSettings, out _);
        }
    }

    private JsonObject BuildPluginStateSnapshot()
    {
        string track = "", artist = "", scheduleSet = "";
        bool playing = false, gameMode = false, invulnerable = false, hidden = false;
        Dispatcher.Invoke(() =>
        {
            playing = _lastMedia?.IsPlaying == true;
            track = _lastMedia?.Title ?? "";
            artist = _lastMedia?.Artist ?? "";
            gameMode = _gameMode || _gameFront;
            invulnerable = _invulnerable;
            hidden = _hidden;
            scheduleSet = _settings.ScheduleSets.FirstOrDefault(s => s.Id == _settings.ActiveScheduleSetId)?.Name ?? "";
        });

        return new JsonObject
        {
            ["playing"] = playing,
            ["track"] = track,
            ["artist"] = artist,
            ["gameMode"] = gameMode,
            ["invulnerable"] = invulnerable,
            ["hidden"] = hidden,
            ["scheduleSet"] = scheduleSet,
        };
    }

    private SolidColorBrush ResolvePluginBrush(string? hex)
    {
        if (!string.IsNullOrEmpty(hex))
        {
            if (_pluginBrushCache.TryGetValue(hex, out var cached)) return cached;
            try
            {
                var c = (Color)ColorConverter.ConvertFromString(hex);
                var b = new SolidColorBrush(c);
                b.Freeze();
                if (_pluginBrushCache.Count < 32) _pluginBrushCache[hex] = b;
                return b;
            }
            catch { }
        }
        return (Brush)FindResource("Accent") as SolidColorBrush ?? ScheduleRingBrush;
    }

    private Action? MakePluginClickAction(string url, string tab)
    {
        if (!string.IsNullOrEmpty(url)) return () => SafeShell.OpenUrl(url);
        if (!string.IsNullOrEmpty(tab))
        {
            return () => OpenTab(tab switch
            {
                "music" => TabMusic,
                "weather" => TabWeather,
                "calendar" => TabCalendar,
                "timer" => TabTimer,
                "clip" => TabClip,
                "notes" => TabNotes,
                "system" => TabSystem,
                "voice" => TabVoice,
                "settings" => TabSettings,
                "activity" => TabActivity,
                _ => TabHome,
            });
        }
        return null;
    }

    private void RefreshPluginStatusOnly()
    {
        if (PluginApiStatusText == null) return;
        var activeCount = _pluginApi.GetActivePills(DateTime.UtcNow).Count;
        if (!PluginApiNeeded)
        {
            PluginApiStatusText.Text = L.T("Все плагины выключены — нулевая нагрузка.");
        }
        else if (_pluginApi.IsRunning)
        {
            PluginApiStatusText.Text = L.F("Мост активен (127.0.0.1:{0}) · включено плагинов: {1} · пилюль: {2}",
                _pluginApi.Port, _settings.EnabledPlugins.Count, activeCount);
        }
        else
        {
            PluginApiStatusText.Text = L.F("Не удалось запустить порт {0} (возможно, занят).",
                PluginApiService.NormalizePort(_settings.PluginApiPort));
        }
    }

    private void RefreshPluginsUi()
    {
        if (PluginsListPanel == null) return;
        if (PluginApiEnabledSwitch != null)
            PluginApiEnabledSwitch.IsChecked = _settings.PluginApiEnabled;

        RefreshPluginStatusOnly();
        PluginsListPanel.Children.Clear();

        if (_installedPlugins.Count == 0)
        {
            PluginsListPanel.Children.Add(new TextBlock
            {
                Text = L.T("Плагины не найдены. Положите папку с manifest.json в plugins/ или установите .zip."),
                Style = (Style)FindResource("Muted"),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 6),
            });
            return;
        }

        foreach (var plugin in _installedPlugins)
            PluginsListPanel.Children.Add(BuildPluginCard(plugin));
    }

    private FrameworkElement BuildPluginCard(PluginManager.InstalledPlugin plugin)
    {
        var m = plugin.Manifest;
        var status = _pluginManager.GetStatus(m.Id);
        bool enabled = _settings.EnabledPlugins.Contains(m.Id);
        bool settingsExpanded = _expandedPluginSettings.Contains(m.Id);

        var card = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 6),
            BorderThickness = new Thickness(1),
        };
        card.SetResourceReference(Border.BackgroundProperty, "ChipBg");
        card.SetResourceReference(Border.BorderBrushProperty, enabled ? "AccentBlue" : "TileStroke");

        var root = new StackPanel();

        var top = new DockPanel();
        var toggle = new CheckBox
        {
            Style = (Style)FindResource("Switch"),
            IsChecked = enabled,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = enabled ? L.T("Выключить плагин") : L.T("Включить плагин"),
        };
        toggle.Click += (_, _) => SetPluginEnabled(plugin, toggle.IsChecked == true);
        DockPanel.SetDock(toggle, Dock.Right);
        top.Children.Add(toggle);

        if (m.Settings.Count > 0)
        {
            var cfgBtn = new Button
            {
                Style = (Style)FindResource("IconButton"),
                Content = "\uE713",
                Width = 26,
                Height = 26,
                FontSize = 12,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = L.T("Параметры плагина"),
            };
            cfgBtn.Click += (_, _) =>
            {
                if (!_expandedPluginSettings.Remove(m.Id))
                    _expandedPluginSettings.Add(m.Id);
                RefreshPluginsUi();
            };
            DockPanel.SetDock(cfgBtn, Dock.Right);
            top.Children.Add(cfgBtn);
        }

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        titleRow.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 7,
            Height = 7,
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Fill = status.State switch
            {
                PluginManager.RunState.Running => PluginOkBrush,
                PluginManager.RunState.Error => PluginErrBrush,
                _ => PluginOffBrush,
            },
        });
        titleRow.Children.Add(new TextBlock
        {
            Text = m.Name,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
        });
        titleRow.Children.Add(new TextBlock
        {
            Text = $"  v{m.Version} · {m.Runtime}",
            FontSize = 10.5,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = PluginOffBrush,
        });
        info.Children.Add(titleRow);

        if (!string.IsNullOrWhiteSpace(m.Description))
        {
            info.Children.Add(new TextBlock
            {
                Text = m.Description,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0),
                Style = (Style)FindResource("Muted"),
            });
        }

        if (status.State == PluginManager.RunState.Error && !string.IsNullOrEmpty(status.LastError))
        {
            info.Children.Add(new TextBlock
            {
                Text = L.F("Ошибка: {0}", status.LastError),
                FontSize = 10.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 0),
                Foreground = PluginErrBrush,
            });
        }

        top.Children.Add(info);
        root.Children.Add(top);

        if (settingsExpanded && m.Settings.Count > 0)
        {
            var settingsPanel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            settingsPanel.Children.Add(new Border
            {
                Height = 1,
                Margin = new Thickness(0, 0, 0, 8),
                Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
            });
            foreach (var def in m.Settings)
                settingsPanel.Children.Add(BuildPluginSettingRow(plugin, def));
            root.Children.Add(settingsPanel);
        }

        card.Child = root;
        return card;
    }

    private FrameworkElement BuildPluginSettingRow(
        PluginManager.InstalledPlugin plugin, PluginManager.PluginSettingDef def)
    {
        var pid = plugin.Manifest.Id;
        var current = PluginManager.GetSettingValue(def, _settings.PluginSettings, pid);

        void SaveSetting(string value)
        {
            if (!_settings.PluginSettings.TryGetValue(pid, out var dict))
                _settings.PluginSettings[pid] = dict = new Dictionary<string, string>(StringComparer.Ordinal);
            dict[def.Key] = value;
            _settings.Save();
            if (_settings.EnabledPlugins.Contains(pid) && !Settings.Safe)
            {
                _ = Task.Run(() =>
                {
                    if (EnsurePluginApiRunning())
                        _pluginManager.Start(plugin, _pluginApi.Port, _settings.PluginApiToken, _settings.PluginSettings, out _);
                });
            }
        }

        if (def.Type.Equals("bool", StringComparison.OrdinalIgnoreCase))
        {
            var cb = new CheckBox
            {
                Style = (Style)FindResource("Switch"),
                Content = def.Label,
                IsChecked = string.Equals(current, "true", StringComparison.OrdinalIgnoreCase),
                Margin = new Thickness(0, 0, 0, 4),
            };
            cb.Click += (_, _) => SaveSetting(cb.IsChecked == true ? "true" : "false");
            return cb;
        }

        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
        if (def.Type.Equals("select", StringComparison.OrdinalIgnoreCase))
        {
            var combo = new ComboBox
            {
                Style = (Style)FindResource("SoftCombo"),
                Width = 128,
                Height = 26,
            };
            foreach (var opt in def.Options) combo.Items.Add(opt);
            combo.SelectedItem = current;
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedItem is string s && s != current)
                {
                    current = s;
                    SaveSetting(s);
                }
            };
            DockPanel.SetDock(combo, Dock.Right);
            row.Children.Add(combo);
        }
        else
        {
            var box = new TextBox
            {
                Style = (Style)FindResource("SoftBox"),
                Width = def.Type.Equals("number", StringComparison.OrdinalIgnoreCase) ? 74 : 150,
                Height = 26,
                Text = current,
            };
            box.LostFocus += (_, _) =>
            {
                var v = box.Text.Trim();
                if (v != current) { current = v; SaveSetting(v); }
            };
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    var v = box.Text.Trim();
                    if (v != current) { current = v; SaveSetting(v); }
                    Keyboard.ClearFocus();
                    e.Handled = true;
                }
            };
            DockPanel.SetDock(box, Dock.Right);
            row.Children.Add(box);
        }

        row.Children.Add(new TextBlock
        {
            Text = def.Label,
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
            Style = (Style)FindResource("Muted"),
        });
        return row;
    }

    private void SetPluginEnabled(PluginManager.InstalledPlugin plugin, bool enable)
    {
        var id = plugin.Manifest.Id;
        if (enable)
        {
            if (!_settings.EnabledPlugins.Contains(id))
                _settings.EnabledPlugins.Add(id);
            _settings.Save();
            _ = Task.Run(() =>
            {
                if (EnsurePluginApiRunning())
                    _pluginManager.Start(plugin, _pluginApi.Port, _settings.PluginApiToken, _settings.PluginSettings, out _);
                _ = Dispatcher.BeginInvoke(RefreshPluginsUi);
            });
        }
        else
        {
            _settings.EnabledPlugins.RemoveAll(x => x == id);
            _settings.Save();
            _pluginManager.Stop(id);
            foreach (var pillId in plugin.Manifest.Pills)
                _pluginApi.RemovePill(pillId);
            SyncPluginApiBridge();
            UpdateLive();
            RefreshPluginsUi();
        }
    }

    private void PluginApiEnabled_Click(object sender, RoutedEventArgs e)
    {
        _settings.PluginApiEnabled = PluginApiEnabledSwitch.IsChecked == true;
        _settings.Save();
        _ = Task.Run(() =>
        {
            // Rewrite discovery file when manual external API mode changes.
            if (PluginApiNeeded && !Settings.Safe)
            {
                EnsurePluginToken();
                _pluginApi.Start(_settings.PluginApiPort, _settings.PluginApiToken, writeDiscovery: _settings.PluginApiEnabled);
            }
            else
            {
                _pluginApi.Stop();
            }
            _ = Dispatcher.BeginInvoke(RefreshPluginsUi);
        });
    }

    private void PluginsInstallZip_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("Выберите архив плагина (.zip)"),
            Filter = "Plugin ZIP (*.zip)|*.zip|All files (*.*)|*.*",
        };
        if (!RunWithModalDialog(() => dlg.ShowDialog() == true)) return;

        var (installed, err) = PluginManager.InstallZip(dlg.FileName);
        if (installed == null)
        {
            ShowToast("\uE783", L.T("Не удалось установить плагин"), err ?? "", ms: 4000);
            return;
        }
        _installedPlugins = PluginManager.Discover();
        RefreshPluginsUi();
        ShowToast("\uE73E", L.T("Плагин установлен"), installed.Manifest.Name, ms: 3000);
    }

    private void PluginsRefresh_Click(object sender, RoutedEventArgs e)
    {
        _installedPlugins = PluginManager.Discover();
        RefreshPluginsUi();
    }

    private void PluginApiCopyToken_Click(object sender, RoutedEventArgs e)
    {
        EnsurePluginToken();
        try { Clipboard.SetText(_settings.PluginApiToken); } catch { }
        ShowToast("\uE8C8", L.T("Токен скопирован"), $"http://127.0.0.1:{PluginApiService.NormalizePort(_settings.PluginApiPort)}", ms: 2600);
    }

    private void PluginApiRegenToken_Click(object sender, RoutedEventArgs e)
    {
        _settings.PluginApiToken = PluginApiService.GenerateToken();
        _settings.Save();
        if (PluginApiNeeded && !Settings.Safe)
        {
            _ = Task.Run(() =>
            {
                _pluginApi.Start(_settings.PluginApiPort, _settings.PluginApiToken, writeDiscovery: _settings.PluginApiEnabled);
                StartEnabledPlugins();
                _ = Dispatcher.BeginInvoke(RefreshPluginsUi);
            });
        }
        ShowToast("\uE8D7", L.T("Новый токен создан"), L.T("Включённые плагины перезапущены автоматически"), ms: 3200);
    }

    private void PluginApiOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var dir = Directory.Exists(PluginApiService.BundledPluginsDir)
            ? PluginApiService.BundledPluginsDir
            : PluginApiService.PluginsDir;
        try
        {
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { ShowToast("\uE783", L.T("Не удалось открыть папку"), ex.Message); }
    }
}
