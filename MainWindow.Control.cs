using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DynamicIsland.Services;
using Windows.Devices.Radios;

namespace DynamicIsland;

/// <summary>
/// Control centre (top of the System page): Wi-Fi, Bluetooth, airplane, VPN, clean desktop, the sound output and power,
/// and, with the apps row on Home, lets the island stand in for the desktop clutter.
/// </summary>
public partial class MainWindow
{
    private readonly DispatcherTimer _controlTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly Dictionary<string, (Border Circle, TextBlock Sub, Color On)> _toggles = [];
    private readonly IpInfoService _ipInfo = new();
    private string _loadedFlagCode = "";
    private bool _flagLoadBusy;
    private bool _controlBusy;
    /// <summary>Demo / recording: made-up states, and clicks never touch the real radios, VPN or power.</summary>
    private readonly Dictionary<string, bool> _demoToggles = new() { ["wifi"] = true, ["bt"] = true, ["air"] = false, ["vpn"] = false, ["clean"] = false, ["sound"] = true, ["out"] = false };

    private void InitControlCenter()
    {
        AddToggle("wifi", "", L.T("Wi‑Fi"), Color.FromRgb(0x0A, 0x84, 0xFF), async () => await ToggleRadio(RadioKind.WiFi));
        AddToggle("bt", "", "Bluetooth", Color.FromRgb(0x0A, 0x84, 0xFF), async () => await ToggleRadio(RadioKind.Bluetooth));
        AddToggle("air", "", L.T("Режим полёта"), Color.FromRgb(0xFF, 0x9F, 0x0A), async () =>
        {
            var on = await ControlCenter.AirplaneAsync();
            if (on != null) await ControlCenter.SetAirplaneAsync(!on.Value);
        });
        AddToggle("vpn", "", "VPN", Color.FromRgb(0x30, 0xD1, 0x58), ToggleVpn);
        AddToggle("clean", "", L.T("Чистый стол"), Color.FromRgb(0xBF, 0x5A, 0xF2), () =>
        {
            SetCleanDesktop(!_settings.CleanDesktop);
            return Task.CompletedTask;
        });
        AddToggle("sound", "\uE767", L.T("Звук"), Color.FromRgb(0x30, 0xD1, 0x58), () =>
        {
            ToggleSoundMute();
            return Task.CompletedTask;
        });
        AddToggle("out", "", L.T("Вывод звука"), Color.FromRgb(0x0A, 0x84, 0xFF), SwitchOutput);

        AddPower("", L.T("Блокировка"), () => Native.LockWorkStation());
        AddPower("", L.T("Сон"), ControlCenter.Sleep);
        AddPower("", L.T("Перезагрузка"), () => { if (ConfirmPower(L.T("Перезагрузить компьютер?"))) ControlCenter.Restart(); });
        AddPower("", L.T("Выключение"), () => { if (ConfirmPower(L.T("Выключить компьютер?"))) ControlCenter.ShutDown(); });

        if (_toggles.TryGetValue("vpn", out var vpnTile))
            vpnTile.Circle.ContextMenu = BuildVpnMenu();

        _controlTimer.Tick += async (_, _) => await Measure("control", RefreshControlsAsync);
        IsVisibleChanged += (_, _) => UpdateControlTimer();
        SystemPage.IsVisibleChanged += (_, _) => UpdateControlTimer();

        if (_settings.CleanDesktop && !IsToolRun) CleanDesktop.Apply(true, _settings.TaskbarWasAutoHide, _settings.IconsWereVisible);
    }

    private void UpdateControlTimer()
    {
        if (SystemPage.IsVisible)
        {
            _controlTimer.Start();
            _ = RefreshControlsAsync();
            if (_settings.ShowCountryIndicator && !Settings.ReadOnly) _ = _ipInfo.RefreshAsync();
        }
        else _controlTimer.Stop();
    }

    private void InitIpInfo()
    {
        _ipInfo.Changed += () => Dispatcher.BeginInvoke(UpdateCountryBadge);
        UpdateCountryBadge();
        if (_settings.ShowCountryIndicator && !Settings.ReadOnly)
            _ = _ipInfo.RefreshAsync();
    }

    private void RefreshCountryIndicator()
    {
        UpdateCountryBadge();
        if (_settings.ShowCountryIndicator && !Settings.ReadOnly)
            _ = _ipInfo.RefreshAsync();
    }

    private void UpdateCountryBadge()
    {
        if (CountryBadge == null) return;
        if (!_settings.ShowCountryIndicator)
        {
            CountryBadge.Visibility = Visibility.Collapsed;
            return;
        }
        CountryBadge.Visibility = Visibility.Visible;
        if (Settings.ReadOnly)
        {
            LoadFlagImageForCode("RU");
            CountryBadge.ToolTip = L.T("Россия, Москва · демо");
            return;
        }
        if (_ipInfo.Current is { } info)
        {
            LoadFlagImageForCode(info.CountryCode);
            var place = string.IsNullOrEmpty(info.City) ? info.Country : $"{info.Country}, {info.City}";
            var line = string.IsNullOrEmpty(info.Ip) ? place : $"{place} · {info.Ip}";
            CountryBadge.ToolTip = $"{line}\n{L.T("Нажмите, чтобы обновить")}";
        }
        else
        {
            CountryFlagImage.Visibility = Visibility.Collapsed;
            CountryFlagFallback.Visibility = Visibility.Visible;
            CountryBadge.ToolTip = L.T("Определяю страну… нажмите, чтобы обновить");
        }
    }

    private void LoadFlagImageForCode(string? code)
    {
        var cc = (code ?? "").Trim().ToUpperInvariant();
        if (cc.Length != 2)
        {
            CountryFlagImage.Visibility = Visibility.Collapsed;
            CountryFlagFallback.Visibility = Visibility.Visible;
            return;
        }
        if (string.Equals(_loadedFlagCode, cc, StringComparison.Ordinal) && CountryFlagImage.Source != null)
        {
            CountryFlagImage.Visibility = Visibility.Visible;
            CountryFlagFallback.Visibility = Visibility.Collapsed;
            return;
        }
        if (_flagLoadBusy) return;
        _flagLoadBusy = true;

        _ = Task.Run(async () =>
        {
            var path = await _ipInfo.EnsureFlagImageAsync(cc).ConfigureAwait(false);
            BitmapImage? bmp = null;
            if (path != null && File.Exists(path))
            {
                try
                {
                    var bytes = await File.ReadAllBytesAsync(path).ConfigureAwait(false);
                    if (IpInfoService.IsValidPng(bytes))
                    {
                        var img = new BitmapImage();
                        using var ms = new MemoryStream(bytes);
                        img.BeginInit();
                        img.CacheOption = BitmapCacheOption.OnLoad;
                        img.StreamSource = ms;
                        img.EndInit();
                        img.Freeze();
                        bmp = img;
                    }
                }
                catch { bmp = null; }
            }

            _ = Dispatcher.BeginInvoke(() =>
            {
                _flagLoadBusy = false;
                if (bmp != null)
                {
                    _loadedFlagCode = cc;
                    CountryFlagImage.Source = bmp;
                    CountryFlagImage.Visibility = Visibility.Visible;
                    CountryFlagFallback.Visibility = Visibility.Collapsed;
                }
                else
                {
                    CountryFlagImage.Visibility = Visibility.Collapsed;
                    CountryFlagFallback.Visibility = Visibility.Visible;
                }
            });
        });
    }

    private async void CountryBadge_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!_settings.ShowCountryIndicator || Settings.ReadOnly) return;
        CountryFlagImage.Visibility = Visibility.Collapsed;
        CountryFlagFallback.Visibility = Visibility.Visible;
        _loadedFlagCode = "";
        await _ipInfo.RefreshAsync(force: true);
        UpdateCountryBadge();
    }

    private void ScheduleIpRefreshAfterVpn()
    {
        if (!_settings.ShowCountryIndicator || Settings.ReadOnly) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(2500).ConfigureAwait(false);
            await _ipInfo.RefreshAsync(force: true).ConfigureAwait(false);
        });
    }

    private bool ConfirmPower(string question) =>
        MessageBox.Show(this, question, "LeFleur Island", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void AddToggle(string id, string glyph, string label, Color on, Func<Task> click)
    {
        var icon = new TextBlock
        {
            Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 18,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var circle = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(26), Child = icon, Cursor = Cursors.Hand };
        circle.SetResourceReference(Border.BackgroundProperty, "TileBgHover");
        icon.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
        var name = new TextBlock { Text = label, FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        var sub = new TextBlock
        {
            FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 88,
        };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "Fg3");
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(circle);
        stack.Children.Add(name);
        stack.Children.Add(sub);
        circle.MouseLeftButtonUp += async (_, _) =>
        {
            if (_controlBusy) return;
            _controlBusy = true;
            Squeeze(circle);
            if (Settings.ReadOnly)
            {
                if (_demoToggles.TryGetValue(id, out var was)) _demoToggles[id] = !was;
                _controlBusy = false;
                await RefreshControlsAsync();
                return;
            }
            try { await click(); }
            catch (Exception e) { Log.Write($"control {id}: {e.Message}"); }
            finally { _controlBusy = false; }
            await RefreshControlsAsync();
        };
        ControlTiles.Children.Add(stack);
        _toggles[id] = (circle, sub, on);
    }

    private void AddPower(string glyph, string label, Action click)
    {
        var b = new Button { Style = (Style)FindResource("GhostPill"), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 6, 0) };
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 12, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        b.Content = content;
        b.Click += (_, _) => { if (!Settings.ReadOnly) click(); };
        PowerButtons.Children.Add(b);
    }

    private static void Squeeze(FrameworkElement e)
    {
        var s = new ScaleTransform(1, 1);
        e.RenderTransformOrigin = new Point(0.5, 0.5);
        e.RenderTransform = s;
        var a = new DoubleAnimation(0.86, TimeSpan.FromMilliseconds(90)) { AutoReverse = true, EasingFunction = new QuadraticEase() };
        s.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        s.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    private void Paint(string id, bool? on, string sub)
    {
        if (!_toggles.TryGetValue(id, out var t)) return;
        if (on == true)
        {
            t.Circle.Background = new SolidColorBrush(t.On);
            ((TextBlock)t.Circle.Child).Foreground = Brushes.White;
        }
        else
        {
            t.Circle.SetResourceReference(Border.BackgroundProperty, "TileBgHover");
            ((TextBlock)t.Circle.Child).SetResourceReference(TextBlock.ForegroundProperty, on == null ? "Fg3" : "Fg");
        }
        t.Sub.Text = sub;
    }

    private async Task RefreshControlsAsync()
    {
        if (Settings.ReadOnly)
        {
            string OnOff(string id) => _demoToggles[id] ? L.T("вкл.") : L.T("выкл.");
            Paint("wifi", _demoToggles["wifi"], _demoToggles["wifi"] ? D("Дом 5G", "Home 5G") : L.T("выкл."));
            Paint("bt", _demoToggles["bt"], OnOff("bt"));
            Paint("air", _demoToggles["air"], OnOff("air"));
            Paint("vpn", _demoToggles["vpn"], _demoToggles["vpn"] ? D("Рабочий", "Work") : L.T("выкл."));
            Paint("clean", _demoToggles["clean"], OnOff("clean"));
            Paint("sound", _demoToggles["sound"], OnOff("sound"));
            PaintOutput(DemoOutputs());
            BatteryLine.Visibility = Visibility.Collapsed;
            return;
        }
        var wifi = await ControlCenter.IsOnAsync(RadioKind.WiFi);
        var net = ControlCenter.NetworkName();
        Paint("wifi", wifi, wifi == null ? L.T("нет адаптера") : wifi == true ? net ?? L.T("не подключено") : L.T("выкл."));
        var bt = await ControlCenter.IsOnAsync(RadioKind.Bluetooth);
        Paint("bt", bt, bt == null ? L.T("нет адаптера") : bt == true ? L.T("вкл.") : L.T("выкл."));
        var air = await ControlCenter.AirplaneAsync();
        Paint("air", air, air == true ? L.T("вкл.") : L.T("выкл."));
        var vpn = await Task.Run(ControlCenter.ConnectedVpn);
        bool hasCustomVpn = !string.IsNullOrWhiteSpace(_settings.VpnAppPath);
        string vpnIdle = (hasCustomVpn || ControlCenter.VpnProfiles().Count == 0) && await Task.Run(ControlCenter.VpnApp) is { } app
            ? app.Name
            : ControlCenter.VpnProfiles().Count > 0 ? L.T("выкл.") : L.T("настроить");
        Paint("vpn", vpn != null, vpn ?? vpnIdle);
        Paint("clean", _settings.CleanDesktop, _settings.CleanDesktop ? L.T("вкл.") : L.T("выкл."));
        bool? soundOn = _audio.SoundMuted is bool sm ? !sm : null;
        Paint("sound", soundOn, soundOn == null ? L.T("нет") : soundOn == true ? L.T("вкл.") : L.T("выкл."));
        PaintOutput(await Task.Run(AudioOutputs.List));

        var battery = ControlCenter.Battery();
        BatteryLine.Visibility = battery == null ? Visibility.Collapsed : Visibility.Visible;
        if (battery is { } b)
            BatteryLine.Text = b.Charging ? L.F("Батарея {0}% · заряжается", b.Percent) : L.F("Батарея {0}%", b.Percent);
    }

    private async Task ToggleRadio(RadioKind kind)
    {
        var on = await ControlCenter.IsOnAsync(kind);
        if (on == null) { ShowToast("", L.T("Нет адаптера"), null); return; }
        if (!await ControlCenter.SetAsync(kind, !on.Value))
            ShowToast("", L.T("Windows не разрешил переключить"), L.T("Откройте «Параметры → Конфиденциальность → Радио»"));
    }

    private async Task ToggleVpn()
    {
        var profiles = ControlCenter.VpnProfiles();
        bool preferCustomApp = !string.IsNullOrWhiteSpace(_settings.VpnAppPath);
        if (preferCustomApp || profiles.Count == 0)
        {
            // no Windows VPN profile (or user explicitly chose a VPN app): open the chosen/detected VPN app
            if (await Task.Run(ControlCenter.VpnApp) is { } app)
            {
                try { ControlCenter.OpenVpnApp(app.Path); ShowToast("\uE72E", L.F("Открываю {0}", app.Name), null); return; }
                catch (Exception ex) { Log.Write("vpn: open app: " + ex.GetType().Name + ": " + ex.Message); }
            }
            if (profiles.Count == 0) { ControlCenter.OpenVpnSettings(); return; }
        }
        var connected = await Task.Run(ControlCenter.ConnectedVpn);
        if (connected != null)
        {
            await ControlCenter.DisconnectVpnAsync(connected);
            ScheduleIpRefreshAfterVpn();
            return;
        }
        Paint("vpn", false, L.T("подключаю…"));
        if (!await ControlCenter.ConnectVpnAsync(profiles[0]))
        {
            ShowToast("", L.T("VPN не подключился"), L.T("Откройте настройки VPN, чтобы ввести данные"));
            ControlCenter.OpenVpnSettings();
        }
        else
        {
            ScheduleIpRefreshAfterVpn();
        }
    }

    private ContextMenu BuildVpnMenu()
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) =>
        {
            menu.Items.Clear();
            var auto = new MenuItem
            {
                Header = L.T("Автовыбор"),
                IsChecked = string.IsNullOrWhiteSpace(_settings.VpnAppPath),
            };
            auto.Click += (_, _) => SetVpnApp("", "");
            menu.Items.Add(auto);

            foreach (var (name, path) in ControlCenter.VpnAppsDetected())
            {
                var item = new MenuItem
                {
                    Header = name,
                    IsChecked = string.Equals(_settings.VpnAppPath, path, StringComparison.OrdinalIgnoreCase),
                };
                item.Click += (_, _) => SetVpnApp(name, path);
                menu.Items.Add(item);
            }

            if (!string.IsNullOrWhiteSpace(_settings.VpnAppPath)
                && ControlCenter.VpnAppsDetected().All(x => !string.Equals(x.Path, _settings.VpnAppPath, StringComparison.OrdinalIgnoreCase)))
            {
                var custom = new MenuItem
                {
                    Header = !string.IsNullOrWhiteSpace(_settings.VpnAppName) ? _settings.VpnAppName : System.IO.Path.GetFileNameWithoutExtension(_settings.VpnAppPath),
                    IsChecked = true,
                };
                menu.Items.Add(custom);
            }

            menu.Items.Add(new Separator());
            var pick = new MenuItem { Header = L.T("Выбрать программу…") };
            pick.Click += (_, _) => PickCustomVpnApp();
            menu.Items.Add(pick);
        };
        return menu;
    }

    private void SetVpnApp(string name, string path)
    {
        _settings.VpnAppName = name;
        _settings.VpnAppPath = path;
        _settings.Save();
        ControlCenter.InvalidateVpnCache();
        RefreshVpnSettingsUi();
        if (SystemPage.IsVisible) _ = RefreshControlsAsync();
    }

    private void PickCustomVpnApp()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("Выберите VPN-приложение"),
            Filter = L.T("Программы и ярлыки (*.exe;*.lnk)|*.exe;*.lnk|Все файлы (*.*)|*.*"),
            DereferenceLinks = false,
        };
        if (!RunWithModalDialog(() => dlg.ShowDialog() == true)) return;
        var name = System.IO.Path.GetFileNameWithoutExtension(dlg.FileName);
        SetVpnApp(name, dlg.FileName);
    }

    // ------------------------------------------------------------------ clean desktop

    private void SetCleanDesktop(bool on)
    {
        if (on && !_settings.CleanDesktop)
        {
            // remember the user's own choices, to give exactly them back later
            _settings.TaskbarWasAutoHide = CleanDesktop.TaskbarAutoHide;
            _settings.IconsWereVisible = CleanDesktop.IconsVisible;
        }
        _settings.CleanDesktop = on;
        _settings.Save();
        CleanDesktop.Apply(on, _settings.TaskbarWasAutoHide, _settings.IconsWereVisible);
        CleanDesktopSwitch.IsChecked = on;
        ShowToastIfCompact("", on ? L.T("Чистый рабочий стол включён") : L.T("Значки рабочего стола вернулись"));
    }

    private void CleanDesktopSwitch_Click(object sender, RoutedEventArgs e) => SetCleanDesktop(CleanDesktopSwitch.IsChecked == true);

    /// <summary>On exit: give the desktop icons back.</summary>
    private void ShutdownControlCenter()
    {
        _ipInfo.Dispose();
        if (_settings.CleanDesktop) CleanDesktop.Apply(false, _settings.TaskbarWasAutoHide, _settings.IconsWereVisible);
    }
}
