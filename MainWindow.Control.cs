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
    private readonly Dictionary<string, bool> _demoToggles = new() { ["wifi"] = true, ["bt"] = true, ["air"] = false, ["vpn"] = false, ["clean"] = false, ["sound"] = true, ["out"] = false, ["caffeine"] = false, ["kblock"] = false };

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
        AddToggle("caffeine", "\uEC32", L.T("Не спать"), Color.FromRgb(0xFF, 0x9F, 0x0A), () =>
        {
            if (_caffeine.Active) _caffeine.Stop();
            else _caffeine.Start(_settings.CaffeineDefaultMinutes);
            RefreshCaffeineUi();
            return Task.CompletedTask;
        });
        AddToggle("kblock", "\uE765", L.T("Клавиатура"), Color.FromRgb(0xFF, 0x45, 0x3A), () =>
        {
            ToggleKeyboardLock();
            return Task.CompletedTask;
        });

        AddPower("", L.T("Блокировка"), () => Native.LockWorkStation());
        AddPower("", L.T("Сон"), ControlCenter.Sleep);
        AddPower("", L.T("Перезагрузка"), () => { if (ConfirmPower(L.T("Перезагрузить компьютер?"))) ControlCenter.Restart(); });
        AddPower("", L.T("Выключение"), () => { if (ConfirmPower(L.T("Выключить компьютер?"))) ControlCenter.ShutDown(); });

        if (_toggles.TryGetValue("vpn", out var vpnTile))
            vpnTile.Circle.ContextMenu = BuildVpnMenu();
        if (_toggles.TryGetValue("caffeine", out var cafTile))
            cafTile.Circle.ContextMenu = BuildCaffeineMenu();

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
            Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 16,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var circle = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Child = icon, Cursor = Cursors.Hand };
        circle.SetResourceReference(Border.BackgroundProperty, "TileBgHover");
        icon.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
        var name = new TextBlock
        {
            Text = label, FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 5, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 60,
        };
        var sub = new TextBlock
        {
            FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 60,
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
            Paint("caffeine", _demoToggles["caffeine"], OnOff("caffeine"));
            Paint("kblock", _demoToggles["kblock"], OnOff("kblock"));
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
        PaintCaffeineToggle();
        PaintKeyboardLockToggle();
        PaintOutput(await Task.Run(AudioOutputs.List));

        var battery = ControlCenter.Battery();
        BatteryLine.Visibility = battery == null ? Visibility.Collapsed : Visibility.Visible;
        if (battery is { } b)
            BatteryLine.Text = b.Charging ? L.F("Батарея {0}% · заряжается", b.Percent) : L.F("Батарея {0}%", b.Percent);
        RenderDeviceBatteries();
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

    // ------------------------------------------------------------------ external device batteries

    private readonly DeviceBatteryService _deviceBatteries = new();

    private bool _hasCheckedBatteries;
    private bool _hasG435;
    private Border? _deviceBubble, _deviceBubbleBadge;
    private System.Windows.Shapes.Ellipse? _deviceBubbleRing;
    private TextBlock? _deviceBubbleIcon;
    private DispatcherTimer? _deviceBubbleTimer;
    private bool _deviceBubbleShown;

    private void InitDeviceBatteries()
    {
        if (IsToolRun) return;
        _deviceBatteries.Changed += () => { if (!_shutDown) _ = Dispatcher.BeginInvoke(RenderDeviceBatteries); };
        _deviceBatteries.DeviceConnected += d =>
        {
            if (!_settings.DeviceBatteries || FocusMode.IsOn || _shutDown) return;
            _ = Dispatcher.BeginInvoke(() => ShowDeviceBubble(d, connected: true));
        };
        _deviceBatteries.DeviceDisconnected += d =>
        {
            if (!_settings.DeviceBatteries || FocusMode.IsOn || _shutDown) return;
            _ = Dispatcher.BeginInvoke(() => ShowDeviceBubble(d, connected: false));
        };
        _deviceBatteries.LowBattery += d =>
        {
            if (!_settings.DeviceBatteries || FocusMode.IsOn || _shutDown) return;
            _ = Dispatcher.BeginInvoke(() => ShowToast(d.Glyph, L.T("Низкий заряд устройства"),
                $"{d.Name} · {d.Percent}%", () => OpenTab(TabSystem),
                CreateFrozenBrush(0xFF, d.Percent <= 10 ? (byte)0x45 : (byte)0x9F, d.Percent <= 10 ? (byte)0x3A : (byte)0x0A),
                ms: 6000, keep: true));
        };
        RenderDeviceBatteries();
        if (_settings.DeviceBatteries && !Settings.Safe)
        {
            _deviceBatteries.StartWatchers();
            _ = RefreshDeviceBatteriesAsync();
        }
    }

    private void EnsureDeviceBubble()
    {
        if (_deviceBubble != null) return;
        if (_sideLayer == null)
        {
            _sideLayer = new Canvas { Opacity = _invulnerable ? InvulnerableAlpha : 1.0, IsHitTestVisible = !_invulnerable };
            Root.Children.Add(_sideLayer);
        }

        // Exact LFI style (matches DiscordPill & MicMuteBadge): 36x36 outer IslandBg circle with 1px GlassRim,
        // 3px padding -> exact 28x28 centered content slot (zero overflow or clipping on any side/DPI).
        _deviceBubbleRing = new System.Windows.Shapes.Ellipse
        {
            StrokeThickness = 1.75,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            IsHitTestVisible = false,
        };

        _deviceBubbleIcon = new TextBlock
        {
            FontFamily = (FontFamily)FindResource("IconFont"),
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        _deviceBubbleBadge = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = _deviceBubbleIcon,
            IsHitTestVisible = false,
        };

        var inner = new Grid
        {
            Width = 28,
            Height = 28,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        inner.Children.Add(_deviceBubbleRing);
        inner.Children.Add(_deviceBubbleBadge);

        _deviceBubble = new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(18),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(3),
            Cursor = Cursors.Hand,
            Opacity = 0,
            Visibility = Visibility.Collapsed,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new ScaleTransform(0.6, 0.6),
            UseLayoutRounding = true,
            Child = inner,
        };
        _deviceBubble.SetResourceReference(Border.BackgroundProperty, "IslandBg");
        _deviceBubble.SetResourceReference(Border.BorderBrushProperty, "GlassRim");
        _deviceBubble.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            HideDeviceBubble();
            OpenTab(TabSystem);
        };
        _sideLayer.Children.Add(_deviceBubble);

        _deviceBubbleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2800) };
        _deviceBubbleTimer.Tick += (_, _) => HideDeviceBubble();
    }

    private void ShowDeviceBubble(DeviceBatteryService.DeviceInfo d, bool connected)
    {
        if (_hidden || _fullscreenHidden || !IsLoaded) return;
        EnsureDeviceBubble();

        var (r, g, b) = connected
            ? d.Percent <= 15 ? ((byte)0xFF, (byte)0x45, (byte)0x3A)
              : d.Percent <= 30 ? ((byte)0xFF, (byte)0x9F, (byte)0x0A)
              : ((byte)0x30, (byte)0xD1, (byte)0x58)
            : ((byte)0x8E, (byte)0x8E, (byte)0x93);

        var accent = CreateFrozenBrush(r, g, b);
        var tint = new SolidColorBrush(Color.FromArgb(connected ? (byte)0x33 : (byte)0x22, r, g, b));
        tint.Freeze();

        _deviceBubbleIcon!.Text = d.Glyph;
        _deviceBubbleIcon.Foreground = connected ? accent : CreateFrozenBrush(0xAE, 0xAE, 0xB2);
        _deviceBubbleBadge!.Background = tint;
        _deviceBubbleRing!.Stroke = accent;
        _deviceBubbleRing.Opacity = connected ? 0.95 : 0.65;
        _deviceBubble!.ToolTip = connected
            ? $"{d.Name} · {d.Percent}%{(d.Charging ? " ⚡" : "")} ({L.T("Устройство подключено")})"
            : $"{d.Name} ({L.T("Устройство отключено")})";

        if (!PlaceBeside(_deviceBubble, SideTaken, allowLeftFallback: true)) return;

        bool wasShown = _deviceBubbleShown;
        _deviceBubbleShown = true;
        _deviceBubble.Visibility = Visibility.Visible;
        _deviceBubble.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(Motion.Reduced ? 1 : 150)));
        var pop = new DoubleAnimation(wasShown ? 1.12 : 0.6, 1.0, TimeSpan.FromMilliseconds(Motion.Reduced ? 1 : 280))
        {
            EasingFunction = new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut },
        };
        ((ScaleTransform)_deviceBubble.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        ((ScaleTransform)_deviceBubble.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, pop);

        _deviceBubbleTimer!.Stop();
        _deviceBubbleTimer.Start();
    }

    private void HideDeviceBubble()
    {
        _deviceBubbleTimer?.Stop();
        if (!_deviceBubbleShown || _deviceBubble == null) return;
        _deviceBubbleShown = false;
        var fade = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(Motion.Reduced ? 1 : 180));
        fade.Completed += (_, _) => { if (!_deviceBubbleShown) _deviceBubble.Visibility = Visibility.Collapsed; };
        _deviceBubble.BeginAnimation(OpacityProperty, fade);
        var shrink = new DoubleAnimation(0.6, TimeSpan.FromMilliseconds(Motion.Reduced ? 1 : 180));
        ((ScaleTransform)_deviceBubble.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
        ((ScaleTransform)_deviceBubble.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
    }

    /// <summary>Keeps external side toast and side device circle aligned as the island morphs or settles.</summary>
    private void SyncSideOverlays()
    {
        if (_sideToast?.IsShown == true && IsLoaded && PresentationSource.FromVisual(Island) != null)
        {
            try
            {
                var tl = Island.PointToScreen(new Point(0, 0));
                var br = Island.PointToScreen(new Point(Island.ActualWidth, Island.ActualHeight));
                _sideToast.AnchorTo(new Rect(tl, br));
            }
            catch { /* window closing */ }
        }
        if (_deviceBubbleShown && _deviceBubble != null && IsLoaded)
            PlaceBeside(_deviceBubble, SideTaken, allowLeftFallback: true);
    }

    private async Task RefreshDeviceBatteriesAsync()
    {
        if (!_settings.DeviceBatteries) { RenderDeviceBatteries(); return; }
        var g435Task = Task.Run(() => HeadsetBattery.HasDevice(0x0ACB));
        await _deviceBatteries.RefreshAsync();
        _hasG435 = await g435Task;
        _hasCheckedBatteries = true;
        if (!_shutDown) _ = Dispatcher.BeginInvoke(RenderDeviceBatteries);
    }

    private void RenderDeviceBatteries()
    {
        if (BatteryRows == null || BatteryText == null) return;
        BatteryRefreshBtn.Visibility = _settings.DeviceBatteries ? Visibility.Visible : Visibility.Collapsed;

        if (!_settings.DeviceBatteries)
        {
            BatteryRows.Visibility = Visibility.Collapsed;
            BatteryRows.Children.Clear();
            BatteryText.Visibility = Visibility.Visible;
            BatteryText.Text = L.T("Выключено в настройках.");
            return;
        }

        var items = _demoMedia != null ? [] : _deviceBatteries.Current;
        if (items.Count == 0)
        {
            BatteryRows.Visibility = Visibility.Collapsed;
            BatteryRows.Children.Clear();
            BatteryText.Visibility = Visibility.Visible;
            BatteryText.Text = !_hasCheckedBatteries
                ? L.T("Проверяю…")
                : _hasG435
                    ? L.T("Logitech G435 не передаёт заряд компьютеру — даже G HUB его не показывает. Здесь появятся устройства, которые умеют сообщать заряд.")
                    : L.T("Нет устройств, которые сообщают заряд.");
            return;
        }

        BatteryText.Visibility = Visibility.Collapsed;
        BatteryRows.Visibility = Visibility.Visible;
        BatteryRows.Children.Clear();
        var iconFont = (FontFamily)FindResource("IconFont");
        var fg = (Brush)FindResource("Fg");

        foreach (var d in items)
        {
            var color = d.Charging
                ? CreateFrozenBrush(0x30, 0xD1, 0x58)
                : d.Percent <= 15
                    ? CreateFrozenBrush(0xFF, 0x45, 0x3A)
                    : d.Percent <= 35
                        ? CreateFrozenBrush(0xFF, 0x9F, 0x0A)
                        : CreateFrozenBrush(0x30, 0xD1, 0x58);

            var pctText = new TextBlock
            {
                Text = d.Charging ? $"{d.Percent}% ⚡" : $"{d.Percent}%",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = color,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
            };
            DockPanel.SetDock(pctText, Dock.Right);

            var iconText = new TextBlock
            {
                Text = d.Glyph,
                FontFamily = iconFont,
                FontSize = 12.5,
                Foreground = fg,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0),
                Width = 16,
                TextAlignment = TextAlignment.Center,
            };
            DockPanel.SetDock(iconText, Dock.Left);

            var row = new DockPanel
            {
                Margin = new Thickness(0, 2, 0, 2),
                ToolTip = $"{d.Name} · {d.Percent}%{(d.Charging ? " · " + L.T("заряжается") : "")} ({d.Source})",
            };
            row.Children.Add(pctText);
            row.Children.Add(iconText);
            row.Children.Add(new TextBlock
            {
                Text = d.Name,
                FontSize = 12,
                Foreground = fg,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            BatteryRows.Children.Add(row);
        }
        Remeasure();
    }

    private void DeviceBatteriesRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (!_settings.DeviceBatteries) return;
        _ = RefreshDeviceBatteriesAsync();
    }

    private void DeviceBatteriesSwitch_Click(object sender, RoutedEventArgs e)
    {
        _settings.DeviceBatteries = DeviceBatteriesSwitch.IsChecked == true;
        _settings.Save();
        if (_settings.DeviceBatteries)
        {
            _deviceBatteries.StartWatchers();
            _ = RefreshDeviceBatteriesAsync();
        }
        else _deviceBatteries.Reset();
        RenderDeviceBatteries();
    }

    private void SaveDesktopIcons_Click(object sender, RoutedEventArgs e)
    {
        int count = CleanDesktop.SaveSnapshotToDisk();
        ShowToast("\uE74E", count > 0 ? L.F("Позиции иконок сохранены ({0})", count) : L.T("Не удалось прочитать иконки"), null);
    }

    private void RestoreDesktopIcons_Click(object sender, RoutedEventArgs e)
    {
        int moved = CleanDesktop.RestoreSnapshotFromDisk();
        ShowToast("\uE72C", moved > 0 ? L.F("Восстановлено иконок: {0}", moved) : L.T("Иконки уже на своих местах"), null);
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
