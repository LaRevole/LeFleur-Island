using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>Settings tab.</summary>
public partial class MainWindow
{
    private bool _settingsLoading;

    /// <summary>One row of the language list: its own name, and the English name as a hint.</summary>
    public sealed record LanguageOption(string Code, string Name, string Hint);

    private static readonly Dictionary<string, string> EnglishNames = new()
    {
        ["en"] = "", ["ru"] = "Russian", ["uk"] = "Ukrainian", ["es"] = "Spanish", ["de"] = "German", ["pt"] = "Portuguese", ["zh"] = "Chinese",
    };

    private void BuildLanguageList()
    {
        var auto = Services.Loc.Resolve("");
        var autoName = Services.Loc.Languages.First(l => l.Code == auto).Name;
        var options = new List<LanguageOption> { new("", L.T("Как в Windows"), autoName) };
        options.AddRange(Services.Loc.Languages.Select(l => new LanguageOption(l.Code, l.Name, EnglishNames[l.Code])));
        LanguageBox.ItemsSource = options;
        LanguageSub.Visibility = Services.Loc.Lang == "en" ? Visibility.Collapsed : Visibility.Visible;
        LanguageBox.SelectedItem = options.FirstOrDefault(o => o.Code == _settings.Language) ?? options[0];
    }

    private void LanguageBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_settingsLoading || LanguageBox.SelectedItem is not LanguageOption opt || opt.Code == _settings.Language) return;
        SwitchLanguage(opt.Code);
    }

    /// <summary>Save the language and, if it really changes, relaunch: the interface is translated at start-up.</summary>
    private void SwitchLanguage(string code)
    {
        _settings.Language = code;
        _settings.Save();
        if (Services.Loc.Resolve(code) == Services.Loc.Lang) return;
        try
        {
            ((App)Application.Current).ReleaseSingleInstance();   // let the new copy start right away
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, "--restart") { UseShellExecute = false });
            Close();
        }
        catch (Exception ex) { ShowToast("", L.T("Не получилось"), ex.Message); }
    }

    /// <summary>Quick uninstall from the settings: the installer's uninstaller, or a clean self-removal for a portable copy.</summary>
    private void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, L.T("Удалить LeFleur Island с этого компьютера?"), "LeFleur Island",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;

        var uninstaller = Services.Uninstaller.InstalledUninstaller;
        if (uninstaller != null)
        {
            // installed with the setup: its uninstaller removes everything and asks about personal data
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uninstaller) { UseShellExecute = true });
            Close();
            return;
        }

        bool data = MessageBox.Show(this, L.T("Удалить также настройки, заметки и вход в чаты?"), "LeFleur Island",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        Services.Uninstaller.RemoveRegistrations();
        Services.Uninstaller.ScheduleDelete(data, appFolder: true);
        Close();
    }

    private void InitSettingsPage()
    {
        BuildLanguageList();
        BuildThemeGallery();
        foreach (var hex in Theme.Palette)
        {
            var b = new Button
            {
                Style = (Style)FindResource("Swatch"),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                ToolTip = hex,
            };
            b.Click += (_, _) => SetIslandColor(hex);
            SwatchPanel.Children.Add(b);
        }

        BuildLayoutPage();
        ApplyTimerCalendarMerge();
        ApplyTabLayout();
        BuildVpnSettingsUi();
        BuildConfigsUi();
        BuildTrackRecognizerSettingsUi();
        BuildCharacterGallery();
        BuildSettingsNav();
        InitSettingsSearch();
        BuildAuraChips();
        RefreshSettingsPage();
    }

    private void BuildCharacterGallery()
    {
        foreach (var (id, name) in Views.CharacterView.All)
        {
            var preview = new Views.CharacterView { Placeholder = true, Kind = id, LayoutTransform = new ScaleTransform(1.5, 1.5), HorizontalAlignment = HorizontalAlignment.Center };
            _previewCharacters.Add(preview);
            var stack = new StackPanel();
            stack.Children.Add(new Border { Height = 40, Child = preview });
            stack.Children.Add(new TextBlock { Text = name, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) });

            var card = new Border
            {
                Width = 126, Padding = new Thickness(6, 8, 6, 8), Margin = new Thickness(0, 0, 8, 8),
                CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1.5), Cursor = Cursors.Hand, Child = stack, Tag = id,
            };
            card.SetResourceReference(Border.BackgroundProperty, "ChipBg");
            card.MouseLeftButtonUp += (_, _) =>
            {
                if (_justDragged) return;
                _settings.Character = id;
                _settings.Save();
                Character.Kind = id;
                preview.Cheer();
                SetupAura(); // Claude Code lights the island orange
                HighlightCharacter();
            };
            CharacterGallery.Children.Add(card);
        }
        HighlightCharacter();
    }

    private void HighlightCharacter()
    {
        foreach (Border card in CharacterGallery.Children)
        {
            if ((string)card.Tag == _settings.Character) card.SetResourceReference(Border.BorderBrushProperty, "Accent");
            else card.BorderBrush = Brushes.Transparent;
        }
    }

    private void Reactive_Click(object sender, RoutedEventArgs e)
    {
        _settings.Reactive = ReactiveSwitch.IsChecked == true;
        _settings.MusicWaves = MusicWavesSwitch.IsChecked == true;
        _settings.MusicPlayerWave = MusicPlayerWaveSwitch.IsChecked == true;
        _settings.Save();
        RefreshMusicWaveVisibility();
        UpdateShape(false);
    }

    private void HandDrawn_Click(object sender, RoutedEventArgs e)
    {
        _settings.HandDrawn = HandDrawnSwitch.IsChecked == true;
        _settings.Save();
    }

    private void ClaudeGlow_Click(object sender, RoutedEventArgs e)
    {
        _settings.ClaudeGlow = ClaudeGlowSwitch.IsChecked == true;
        _settings.Save();
        _auraThinking = false;
        SetupAura();
    }

    private void RefreshSettingsPage()
    {
        _settingsLoading = true;
        DarkSwitch.IsChecked = _settings.DarkTheme;
        LiquidSwitch.IsChecked = _settings.LiquidWaves;
        // the scrubbers say what they set and show the value inside
        ScaleSlider.Label = L.T("Размер острова"); LiquidSlider.Label = L.T("Сила волн"); VoiceVolumeSlider.Label = L.T("Громкость ИИ-ассистента");
        ScaleSlider.Format = LiquidSlider.Format = VoiceVolumeSlider.Format = v => $"{v:0}%";
        LiquidSlider.Value = Math.Clamp(_settings.LiquidStrength, 10, 100);
        LiquidSlider.Visibility = _settings.LiquidWaves ? Visibility.Visible : Visibility.Collapsed;
        RefreshLookControls();
        ReactiveSwitch.IsChecked = _settings.Reactive;
        MusicWavesSwitch.IsChecked = _settings.MusicWaves;
        MusicPlayerWaveSwitch.IsChecked = _settings.MusicPlayerWave;
        RefreshMusicWaveVisibility();
        RefreshTypingSoundsUi();

        ClaudeGlowSwitch.IsChecked = _settings.ClaudeGlow;
        CleanDesktopSwitch.IsChecked = _settings.CleanDesktop;
        DeviceBatteriesSwitch.IsChecked = _settings.DeviceBatteries;
        HandDrawnSwitch.IsChecked = _settings.HandDrawn;
        GameStatsSwitch.IsChecked = _settings.GameStats;
        AutoGameModeSwitch.IsChecked = _settings.AutoGameMode;
        GameOnlyListedSwitch.IsChecked = _settings.GameStatsOnlyListed;
        SteamDownloadsSwitch.IsChecked = _settings.SteamDownloads;
        MatchFoundSwitch.IsChecked = _settings.MatchFoundAlerts;
        GameStateStatsSwitch.IsChecked = _settings.GameStateStats;
        RefreshGameAppsBlock();
        LockSwitch.IsChecked = _settings.LockPosition;
        SmartSwitch.IsChecked = _settings.SmartIsland;
        FillHideAppPicker();
        CapsSwitch.IsChecked = _settings.ShowCapsLock;
        LayoutSwitch.IsChecked = _settings.ShowKeyboardLayout;
        LevelsSwitch.IsChecked = _settings.ShowLevels;
        ProgressSwitch.IsChecked = _settings.ShowProgress;
        MonitorSwitch.IsChecked = _settings.FollowMonitor;
        BuildThemeEditor();
        if (CheckHost.IsVisible) _ = RunSelfCheckAsync();
        DiscordSideSwitch.IsChecked = _settings.DiscordSidePill;
        DiscordShowSwitch.IsChecked = _settings.ShowDiscordCall;
        // only when it differs: setting it again on every refresh used to wipe a key that was being typed in
        if (GeminiVoiceApiKeyBox.Password != _settings.GeminiVoiceApiKey && !GeminiVoiceApiKeyBox.IsKeyboardFocusWithin)
            GeminiVoiceApiKeyBox.Password = _settings.GeminiVoiceApiKey;
        VoiceVolumeSlider.Value = Math.Clamp(_settings.GeminiVoiceVolume, 0, 100);
        DiscordSideSwitch.IsEnabled = _settings.ShowDiscordCall;
        CaptureSwitch.IsChecked = HideFromCapture;
        ShotModeBox.SelectedIndex = _settings.ScreenshotQuick ? 1 : 0;
        ShotRevealSwitch.IsChecked = _settings.ScreenshotReveal;
        ScaleSlider.Value = Math.Clamp(_settings.IslandScale, 80, 130);
        LiteSwitch.IsChecked = Lite;
        Cap60FpsSwitch.IsChecked = _settings.Cap60Fps;
        ClipboardHistorySwitch.IsChecked = _settings.ClipboardHistory;
        ClipboardImagesSwitch.IsChecked = _settings.ClipboardImages;
        ClipboardImagesSwitch.IsEnabled = _settings.ClipboardHistory;
        DownloadsWatchSwitch.IsChecked = _settings.WatchDownloads;
        HardwareMonitorSwitch.IsChecked = _settings.HardwareMonitor;
        AggressiveTrimSwitch.IsChecked = _settings.AggressiveMemoryTrim;
        ShowTrayIconSwitch.IsChecked = _settings.ShowTrayIcon;
        ShowRamTrayIconSwitch.IsChecked = _settings.ShowRamTrayIcon;
        UpdatePerfStatusText();
        if (OpenHotkeyBox.Items.Count == 0)
        {
            foreach (var h in OpenHotkeys) OpenHotkeyBox.Items.Add(h.Name);
            OpenHotkeyBox.Items.Add(L.T("Выключено"));
        }
        OpenHotkeyBox.SelectedIndex = Math.Max(0, Array.FindIndex(OpenHotkeys, h => h.Name == _settings.OpenHotkey) is int i && i >= 0 ? i : OpenHotkeys.Length);
        OpenHotkeyStatus.Text = L.T("Ещё раз — свернуть. Esc или клик мимо — тоже.");
        if (CommandHotkeyBox.Items.Count == 0)
        {
            foreach (var h in CommandHotkeys) CommandHotkeyBox.Items.Add(h.Name);
            CommandHotkeyBox.Items.Add(L.T("Выключено"));
        }
        CommandHotkeyBox.SelectedIndex = Array.FindIndex(CommandHotkeys, h => h.Name == _settings.CommandHotkey) is int ci && ci >= 0 ? ci : CommandHotkeys.Length;
        CommandHotkeyStatus.Text = CommandHotkeyHint();
        if (TranslateHotkeyBox.Items.Count == 0)
        {
            foreach (var h in TranslateHotkeys) TranslateHotkeyBox.Items.Add(h.Name);
            TranslateHotkeyBox.Items.Add(L.T("Выключено"));
        }
        TranslateHotkeyBox.SelectedIndex = Array.FindIndex(TranslateHotkeys, h => h.Name == _settings.TranslateHotkey) is int ti && ti >= 0 ? ti : TranslateHotkeys.Length;
        TranslateHotkeyStatus.Text = L.T("Копирует выделение и показывает перевод под островом.");
        if (InvulnerableHotkeyBox.Items.Count == 0)
        {
            foreach (var h in InvulnerableHotkeys) InvulnerableHotkeyBox.Items.Add(h.Name);
            InvulnerableHotkeyBox.Items.Add(L.T("Выключено"));
        }
        InvulnerableHotkeyBox.SelectedIndex = Array.FindIndex(InvulnerableHotkeys, h => h.Name == _settings.InvulnerableHotkey) is int gi && gi >= 0 ? gi : InvulnerableHotkeys.Length;
        InvulnerableHotkeyStatus.Text = InvulnerableHotkeyHint();
        if (MicMuteHotkeyBox.Items.Count == 0)
        {
            foreach (var h in MicMuteHotkeys) MicMuteHotkeyBox.Items.Add(h.Name);
            MicMuteHotkeyBox.Items.Add(L.T("Выключено"));
        }
        MicMuteHotkeyBox.SelectedIndex = Array.FindIndex(MicMuteHotkeys, h => h.Name == _settings.MicMuteHotkey) is int mi && mi >= 0 ? mi : MicMuteHotkeys.Length;
        MicMuteHotkeyStatus.Text = MicMuteHotkeyHint();
        MicMuteDotSwitch.IsChecked = _settings.ShowMicMuteDot;
        if (SoundMuteHotkeyBox.Items.Count == 0)
        {
            foreach (var h in SoundMuteHotkeys) SoundMuteHotkeyBox.Items.Add(h.Name);
            SoundMuteHotkeyBox.Items.Add(L.T("Выключено"));
        }
        SoundMuteHotkeyBox.SelectedIndex = Array.FindIndex(SoundMuteHotkeys, h => h.Name == _settings.SoundMuteHotkey) is int si && si >= 0 ? si : SoundMuteHotkeys.Length;
        SoundMuteHotkeyStatus.Text = SoundMuteHotkeyHint();
        SoundMuteDotSwitch.IsChecked = _settings.ShowSoundMuteDot;
        if (ScheduleToggleHotkeyBox.Items.Count == 0)
        {
            foreach (var h in ScheduleToggleHotkeys) ScheduleToggleHotkeyBox.Items.Add(h.Name);
            ScheduleToggleHotkeyBox.Items.Add(L.T("Выключено"));
        }
        ScheduleToggleHotkeyBox.SelectedIndex = Array.FindIndex(ScheduleToggleHotkeys, h => h.Name == _settings.ScheduleToggleHotkey) is int sci && sci >= 0 ? sci : ScheduleToggleHotkeys.Length;
        ScheduleToggleHotkeyStatus.Text = ScheduleToggleHotkeyHint();
        if (PinWindowHotkeyBox.Items.Count == 0)
        {
            foreach (var h in PinWindowHotkeys) PinWindowHotkeyBox.Items.Add(h.Name);
            PinWindowHotkeyBox.Items.Add(L.T("Выключено"));
        }
        PinWindowHotkeyBox.SelectedIndex = Array.FindIndex(PinWindowHotkeys, h => h.Name == _settings.PinWindowHotkey) is int pwi && pwi >= 0 ? pwi : PinWindowHotkeys.Length;
        PinWindowHotkeyStatus.Text = PinWindowHotkeyHint();
        DonateButton.Visibility = DonateUrl.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshFpsAccess();
        KaraokeSwitch.IsChecked = _settings.Karaoke;
        KaraokePrioritySwitch.IsChecked = _settings.KaraokePriority;
        KaraokePrioritySwitch.IsEnabled = true;
        ShowDataWithKaraokeSwitch.IsChecked = _settings.ShowDataWithKaraoke;
        ScheduleEnabledSwitch.IsChecked = _settings.ScheduleEnabled;
        ShowScheduleInPillSwitch.IsChecked = _settings.ShowScheduleInPill;
        ShowScheduleInPillSwitch.IsEnabled = _settings.ScheduleEnabled;
        ShowScheduleWithKaraokeSwitch.IsChecked = _settings.ShowScheduleWithKaraoke;
        ShowScheduleWithKaraokeSwitch.IsEnabled = _settings.ScheduleEnabled && _settings.ShowScheduleInPill;
        ShowCountryIndicatorSwitch.IsChecked = _settings.ShowCountryIndicator;
        NotifySwitch.IsChecked = _settings.MirrorNotifications;
        RefreshNotifyHint();
        NotifyAllSwitch.IsChecked = _settings.MirrorAllApps;
        WidgetsEnabledSwitch.IsChecked = _settings.WidgetsEnabled;
        ColorBox.Text = _settings.IslandColor;
        HomeActionsChip.IsChecked = _settings.HomeActions;
        HomeMusicChip.IsChecked = _settings.HomeMusic;
        HomeWeatherChip.IsChecked = _settings.HomeWeather;
        HomeAppsChip.IsChecked = _settings.HomeApps;
        OpenHoverMode.IsChecked = _settings.ExpandOnHover;
        OpenClickMode.IsChecked = !_settings.ExpandOnHover;
        CloseHoverMode.IsChecked = _settings.CollapseOnMouseLeave;
        CloseClickMode.IsChecked = !_settings.CollapseOnMouseLeave;
        WheelTabsSwitch.IsChecked = _settings.WheelSwitchesTabs;
        YieldSwitch.IsChecked = _settings.YieldToCursor;
        PlacePerAppSwitch.IsChecked = _settings.PlacePerApp;
        FullscreenSwitch.IsChecked = _settings.HideInFullscreen;
        AutostartSwitch.IsChecked = Autostart.IsEnabled;
        if (AppPackage.IsPackaged) UninstallButton.Visibility = Visibility.Collapsed;   // Store apps are removed in Windows Settings
        CommandBox.Text = _settings.Command;
        TranslateBox.Text = _settings.TranslateTo;
        RecSysSwitch.IsChecked = _settings.RecordSystemAudio;
        RecMicSwitch.IsChecked = _settings.RecordMicrophone;
        RefreshClaudeHooksUi();
        RefreshCodexHooksUi();
        RefreshAntigravityHooksUi();
        RefreshVpnSettingsUi();
        RefreshConfigsUi();
        _settingsLoading = false;
    }

    private void DarkSwitch_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsLoading) return;
        if ((DarkSwitch.IsChecked == true) != _settings.DarkTheme) ToggleTheme();
    }

    private void SetIslandColor(string hex)
    {
        if (Theme.Parse(hex) == null)
        {
            ColorBox.Text = _settings.IslandColor;
            return;
        }
        _settings.IslandColor = hex;
        _settings.ThemeId = "";
        _settings.Save();
        ColorBox.Text = hex;
        ApplyTheme();
        Kick(4);
    }



    private void Liquid_Click(object sender, RoutedEventArgs e)
    {
        _settings.LiquidWaves = LiquidSwitch.IsChecked == true;
        _settings.Save();
        LiquidSlider.Visibility = _settings.LiquidWaves ? Visibility.Visible : Visibility.Collapsed;
        Remeasure();
        if (_settings.LiquidWaves) Kick(5);
        else
        {
            _ripple = 0;
            _skew.Snap(0);
            _sx.Snap(1);
            _sy.Snap(1);
            UpdateShape(false);
        }
    }


    private void ColorApply_Click(object sender, RoutedEventArgs e) => SetIslandColor(NormalizeHex(ColorBox.Text));

    private void ColorBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) SetIslandColor(NormalizeHex(ColorBox.Text));
    }

    private static string NormalizeHex(string s)
    {
        s = s.Trim();
        return s.StartsWith('#') ? s : "#" + s;
    }

    private void HomeLayout_Click(object sender, RoutedEventArgs e)
    {
        _settings.HomeActions = HomeActionsChip.IsChecked == true;
        _settings.HomeMusic = HomeMusicChip.IsChecked == true;
        _settings.HomeWeather = HomeWeatherChip.IsChecked == true;
        _settings.HomeApps = HomeAppsChip.IsChecked == true;
        _settings.Save();
        BuildHome();
    }

    private void OpenMode_Checked(object sender, RoutedEventArgs e)
    {
        if (_settingsLoading) return;
        _settings.ExpandOnHover = OpenHoverMode.IsChecked == true;
        _settings.Save();
    }

    private void CloseMode_Checked(object sender, RoutedEventArgs e)
    {
        if (_settingsLoading) return;
        _settings.CollapseOnMouseLeave = CloseHoverMode.IsChecked == true;
        _settings.Save();
    }

    private void WidgetsEnabled_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsLoading) return;
        SetWidgetsSystemEnabled(WidgetsEnabledSwitch.IsChecked == true);
    }

    private void Behavior_Click(object sender, RoutedEventArgs e)
    {
        // "hide in fullscreen" and "FPS in games" exclude each other: turning one on turns the other off
        if (sender == FullscreenSwitch && FullscreenSwitch.IsChecked == true) GameStatsSwitch.IsChecked = false;
        if (sender == GameStatsSwitch && GameStatsSwitch.IsChecked == true) FullscreenSwitch.IsChecked = false;
        _settings.ExpandOnHover = OpenHoverMode.IsChecked == true;
        _settings.CollapseOnMouseLeave = CloseHoverMode.IsChecked == true;
        _settings.WheelSwitchesTabs = WheelTabsSwitch.IsChecked == true;
        _settings.YieldToCursor = YieldSwitch.IsChecked == true;
        if (_settings.PlacePerApp != (PlacePerAppSwitch.IsChecked == true))
        {
            _settings.PlacePerApp = PlacePerAppSwitch.IsChecked == true;
            if (!_settings.PlacePerApp && _placeOwner != null) { _placeOwner = null; FloatToPlace(); }   // off: back to the usual place
        }
        _settings.HideInFullscreen = FullscreenSwitch.IsChecked == true;
        _settings.GameStats = GameStatsSwitch.IsChecked == true;
        _settings.AutoGameMode = AutoGameModeSwitch.IsChecked == true;
        _settings.GameStatsOnlyListed = GameOnlyListedSwitch.IsChecked == true;
        SyncTypingSoundsState();
        SyncAutoGameMode();
        bool steamOn = SteamDownloadsSwitch.IsChecked == true;
        if (_settings.SteamDownloads != steamOn)
        {
            _settings.SteamDownloads = steamOn;
            if (!steamOn) _steam.Reset();
        }
        bool matchOn = MatchFoundSwitch.IsChecked == true;
        if (_settings.MatchFoundAlerts != matchOn)
        {
            _settings.MatchFoundAlerts = matchOn;
            if (!matchOn) _matchFound.Reset();
        }
        bool gsiOn = GameStateStatsSwitch.IsChecked == true;
        if (_settings.GameStateStats != gsiOn)
        {
            _settings.GameStateStats = gsiOn;
            SyncGameStateService();
        }
        RefreshGameAppsBlock();
        Remeasure();
        _settings.LockPosition = LockSwitch.IsChecked == true;
        _settings.SmartIsland = SmartSwitch.IsChecked == true;
        _settings.ShowCapsLock = CapsSwitch.IsChecked == true;
        _settings.ShowKeyboardLayout = LayoutSwitch.IsChecked == true;
        _settings.ShowLevels = LevelsSwitch.IsChecked == true;
        _settings.ShowProgress = ProgressSwitch.IsChecked == true;
        _settings.FollowMonitor = MonitorSwitch.IsChecked == true;
        _settings.DiscordSidePill = DiscordSideSwitch.IsChecked == true;
        _settings.ShowDiscordCall = DiscordShowSwitch.IsChecked == true;
        _settings.ShowMicMuteDot = MicMuteDotSwitch.IsChecked == true;
        _settings.ShowSoundMuteDot = SoundMuteDotSwitch.IsChecked == true;
        UpdateMicMuteBadge();
        DiscordSideSwitch.IsEnabled = _settings.ShowDiscordCall;
        if (HideFromCapture != (CaptureSwitch.IsChecked == true))
        {
            _settings.CaptureHidden = CaptureSwitch.IsChecked == true;
            ApplyCaptureExclusion();
            CaptureFrost();
            UpdateGlassFill();
        }
        _settings.ScreenshotReveal = ShotRevealSwitch.IsChecked == true;
        _settings.Karaoke = KaraokeSwitch.IsChecked == true;
        _settings.KaraokePriority = KaraokePrioritySwitch.IsChecked == true;
        _settings.ShowDataWithKaraoke = ShowDataWithKaraokeSwitch.IsChecked == true;
        _settings.ScheduleEnabled = ScheduleEnabledSwitch.IsChecked == true;
        _settings.ShowScheduleInPill = ShowScheduleInPillSwitch.IsChecked == true;
        _settings.ShowScheduleWithKaraoke = ShowScheduleWithKaraokeSwitch.IsChecked == true;
        ShowScheduleInPillSwitch.IsEnabled = _settings.ScheduleEnabled;
        ShowScheduleWithKaraokeSwitch.IsEnabled = _settings.ScheduleEnabled && _settings.ShowScheduleInPill;
        _settings.ShowCountryIndicator = ShowCountryIndicatorSwitch.IsChecked == true;
        RefreshScheduleUi();
        RefreshCountryIndicator();
        UpdateLive();
        UpdateCameraSideDot();
        _media.StickyFocus = _settings.KaraokePriority;
        KaraokePrioritySwitch.IsEnabled = true;
        _settings.MirrorNotifications = NotifySwitch.IsChecked == true;
        RefreshNotifyHint();
        _settings.MirrorAllApps = NotifyAllSwitch.IsChecked == true;
        _settings.Save();
    }

    private void RefreshGameAppsBlock()
    {
        GameAppsBlock.Visibility = _settings.GameStats ? Visibility.Visible : Visibility.Collapsed;
        GameAppsList.Visibility = _settings.GameStatsOnlyListed ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Why messages may not show up: the notification center is off, or no access.</summary>
    private void RefreshNotifyHint()
    {
        string? hint = null;
        if (_settings.MirrorNotifications)
        {
            if (NotificationMirror.CenterDisabled())
                hint = L.T("Центр уведомлений Windows отключён (обычно это делают программы-«твикеры»), поэтому Windows не хранит уведомления и LeFleur Island не видит их текст. Остров всё равно скажет «новое сообщение» — по счётчику непрочитанных в окне мессенджера. Чтобы видеть и текст, включите центр уведомлений обратно в той же программе.");
            else if (!_notifications.Available)
                hint = L.T("Windows не дал доступ к уведомлениям, поэтому остров показывает только «новое сообщение» без текста. Чтобы видеть текст: «Параметры → Конфиденциальность → Уведомления» — разрешите приложениям доступ.");
            else
                hint = L.T("В Telegram Desktop включите «Настройки → Уведомления → Системные уведомления», иначе Telegram показывает свои окна, которые Windows не видит.");
        }
        NotifyHint.Text = hint ?? "";
        NotifyHint.Visibility = hint == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private const string TelegramUrl = "https://t.me/atollisland";
    /// <summary>Where donations go; the button stays hidden while this is empty.</summary>
    private const string DonateUrl = "";

    private void Donate_Click(object sender, RoutedEventArgs e) { if (DonateUrl.Length > 0) SafeShell.OpenUrl(DonateUrl); }

    private void OpenHotkey_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_settingsLoading || OpenHotkeyBox.SelectedIndex < 0) return;
        int i = OpenHotkeyBox.SelectedIndex;
        var chosen = i < OpenHotkeys.Length ? OpenHotkeys[i].Name : "";
        // Ctrl+Shift+Space is offered for both: one shortcut can do only one of them
        if (chosen.Length > 0 && chosen == _settings.CommandHotkey)
        {
            _settingsLoading = true;
            OpenHotkeyBox.SelectedIndex = Array.FindIndex(OpenHotkeys, h => h.Name == _settings.OpenHotkey) is int was && was >= 0 ? was : OpenHotkeys.Length;
            _settingsLoading = false;
            OpenHotkeyStatus.Text = L.T("Это сочетание уже открывает командную строку — выберите другое.");
            return;
        }
        _settings.OpenHotkey = chosen;
        _settings.Save();
        OpenHotkeyStatus.Text = RegisterOpenHotkey()
            ? L.T("Ещё раз — свернуть. Esc или клик мимо — тоже.")
            : L.T("Это сочетание уже занято другой программой — выберите другое.");
    }

    private string CommandHotkeyHint() => _settings.CommandHotkey != "Alt+Space" ? ""
        : _commandKeyBackupOnly ? L.T("Alt+Space занят другой программой — работает Ctrl+Alt+Space.")
        : L.T("Если Alt+Space занят другой программой, работает Ctrl+Alt+Space.");


    private void ShotMode_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_settingsLoading || ShotModeBox.SelectedIndex < 0) return;
        _settings.ScreenshotQuick = ShotModeBox.SelectedIndex == 1;
        _settings.Save();
    }

    private void CommandHotkey_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)

    {
        if (_settingsLoading || CommandHotkeyBox.SelectedIndex < 0) return;
        int i = CommandHotkeyBox.SelectedIndex;
        var chosen = i < CommandHotkeys.Length ? CommandHotkeys[i].Name : "";
        if (chosen.Length > 0 && chosen == _settings.OpenHotkey)
        {
            _settingsLoading = true;
            CommandHotkeyBox.SelectedIndex = Array.FindIndex(CommandHotkeys, h => h.Name == _settings.CommandHotkey) is int was && was >= 0 ? was : CommandHotkeys.Length;
            _settingsLoading = false;
            CommandHotkeyStatus.Text = L.T("Это сочетание уже открывает остров — выберите другое.");
            return;
        }
        _settings.CommandHotkey = chosen;
        _settings.Save();
        CommandHotkeyStatus.Text = RegisterCommandHotkey()
            ? CommandHotkeyHint()
            : L.T("Это сочетание уже занято другой программой — выберите другое.");
    }

    private void TranslateHotkey_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_settingsLoading || TranslateHotkeyBox.SelectedIndex < 0) return;
        int i = TranslateHotkeyBox.SelectedIndex;
        _settings.TranslateHotkey = i < TranslateHotkeys.Length ? TranslateHotkeys[i].Name : "";
        _settings.Save();
        TranslateHotkeyStatus.Text = RegisterTranslateHotkey()
            ? L.T("Копирует выделение и показывает перевод под островом.")
            : L.T("Это сочетание уже занято другой программой — выберите другое.");
    }

    private string InvulnerableHotkeyHint() =>
        L.F("Опускает непрозрачность до {0}% и пропускает мышь сквозь остров.", InvulnerablePercent);

    private void InvulnerableHotkey_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_settingsLoading || InvulnerableHotkeyBox.SelectedIndex < 0) return;
        int i = InvulnerableHotkeyBox.SelectedIndex;
        _settings.InvulnerableHotkey = i < InvulnerableHotkeys.Length ? InvulnerableHotkeys[i].Name : "";
        _settings.Save();
        InvulnerableHotkeyStatus.Text = RegisterInvulnerableHotkey()
            ? InvulnerableHotkeyHint()
            : L.T("Это сочетание уже занято другой программой — выберите другое.");
    }

    private string MicMuteHotkeyHint() => _settings.MicMuteHotkey != "Ctrl+Alt+M"
        ? L.T("Глобально включает и выключает все микрофоны.")
        : _micMuteBackupOnly
            ? L.T("Ctrl+Alt+M занят другой программой — работает Ctrl+Shift+M.")
            : L.T("Если Ctrl+Alt+M занят другой программой, работает Ctrl+Shift+M.");

    private void MicMuteHotkey_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_settingsLoading || MicMuteHotkeyBox.SelectedIndex < 0) return;
        int i = MicMuteHotkeyBox.SelectedIndex;
        _settings.MicMuteHotkey = i < MicMuteHotkeys.Length ? MicMuteHotkeys[i].Name : "";
        _settings.Save();
        MicMuteHotkeyStatus.Text = RegisterMicMuteHotkey()
            ? MicMuteHotkeyHint()
            : L.T("Это сочетание уже занято другой программой — выберите другое.");
        RefreshTrayMicLabel();
    }

    private string SoundMuteHotkeyHint() => _settings.SoundMuteHotkey != "Ctrl+Alt+U"
        ? L.T("Глобально выключает и включает звук на всех динамиках и наушниках.")
        : _soundMuteBackupOnly
            ? L.T("Ctrl+Alt+U занят другой программой — работает Ctrl+Shift+U.")
            : L.T("Если Ctrl+Alt+U занят другой программой, работает Ctrl+Shift+U.");

    private void SoundMuteHotkey_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_settingsLoading || SoundMuteHotkeyBox.SelectedIndex < 0) return;
        int i = SoundMuteHotkeyBox.SelectedIndex;
        _settings.SoundMuteHotkey = i < SoundMuteHotkeys.Length ? SoundMuteHotkeys[i].Name : "";
        _settings.Save();
        SoundMuteHotkeyStatus.Text = RegisterSoundMuteHotkey()
            ? SoundMuteHotkeyHint()
            : L.T("Это сочетание уже занято другой программой — выберите другое.");
        RefreshTraySoundLabel();
    }

    private string PinWindowHotkeyHint() => _settings.PinWindowHotkey != "Ctrl+Alt+F"
        ? ""
        : _pinWindowBackupOnly
            ? L.T("Ctrl+Alt+F занят другой программой — работает Ctrl+Shift+F.")
            : L.T("Если Ctrl+Alt+F занят другой программой, работает Ctrl+Shift+F.");

    private void PinWindowHotkey_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_settingsLoading || PinWindowHotkeyBox.SelectedIndex < 0) return;
        int i = PinWindowHotkeyBox.SelectedIndex;
        _settings.PinWindowHotkey = i < PinWindowHotkeys.Length ? PinWindowHotkeys[i].Name : "";
        _settings.Save();
        PinWindowHotkeyStatus.Text = RegisterPinWindowHotkey()
            ? PinWindowHotkeyHint()
            : L.T("Эта комбинация занята другой программой.");
    }

    private string ScheduleToggleHotkeyHint() => _settings.ScheduleToggleHotkey != "Ctrl+Alt+L"
        ? L.T("Останавливает отсчёт расписания до конца дня; завтра он продолжится автоматически.")
        : _scheduleToggleBackupOnly
            ? L.T("Ctrl+Alt+L занят другой программой — работает Ctrl+Shift+L.")
            : L.T("Останавливает отсчёт на сегодня (резерв Ctrl+Shift+L). Завтра продолжится сам.");

    private void ScheduleToggleHotkey_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_settingsLoading || ScheduleToggleHotkeyBox.SelectedIndex < 0) return;
        int i = ScheduleToggleHotkeyBox.SelectedIndex;
        _settings.ScheduleToggleHotkey = i < ScheduleToggleHotkeys.Length ? ScheduleToggleHotkeys[i].Name : "";
        _settings.Save();
        ScheduleToggleHotkeyStatus.Text = RegisterScheduleToggleHotkey()
            ? ScheduleToggleHotkeyHint()
            : L.T("Это сочетание уже занято другой программой — выберите другое.");
        RefreshScheduleUi();
    }

    private void LiquidSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)

    {
        if (_settingsLoading || !IsLoaded) return;
        _settings.LiquidStrength = (int)Math.Round(LiquidSlider.Value);
        _settings.SaveSoon();
        Kick(4);   // a wave to show the new strength
    }

    private void ScaleSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_settingsLoading || !IsLoaded) return;
        _settings.IslandScale = (int)Math.Round(ScaleSlider.Value);
        _settings.SaveSoon();
        ApplyIslandScale();
    }

    private void Lite_Click(object sender, RoutedEventArgs e)
    {
        _settings.LiteGraphics = LiteSwitch.IsChecked == true;
        _settings.Save();
        ApplyGlass();
        CaptureFrost();
        UpdateAuraVisibility();
        UpdateShape(false);
    }

    private void Opt_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsLoading) return;
        _settings.Cap60Fps = Cap60FpsSwitch.IsChecked == true;
        _settings.ClipboardHistory = ClipboardHistorySwitch.IsChecked == true;
        _settings.ClipboardImages = ClipboardImagesSwitch.IsChecked == true;
        ClipboardImagesSwitch.IsEnabled = _settings.ClipboardHistory;
        _settings.WatchDownloads = DownloadsWatchSwitch.IsChecked == true;
        _settings.HardwareMonitor = HardwareMonitorSwitch.IsChecked == true;
        _settings.AggressiveMemoryTrim = AggressiveTrimSwitch.IsChecked == true;
        _settings.Save();

        if (!_settings.ClipboardHistory) _clips.RemoveAll(c => !c.Pinned);
        else if (!_settings.ClipboardImages) _clips.RemoveAll(c => !c.Pinned && c.Image != null);
        RenderClipboard();

        if (_settings.AggressiveMemoryTrim) Native.TrimWorkingSet(collectGc: true);
        UpdateSystemLoadsVisibility();
        UpdatePerfStatusText();
        UpdateLive();
    }

    private void UpdatePerfStatusText()
    {
        if (PerfStatusText == null) return;
        try
        {
            using var p = System.Diagnostics.Process.GetCurrentProcess();
            long privMb = p.PrivateMemorySize64 / 1048576;
            long managedMb = GC.GetTotalMemory(false) / 1048576;
            PerfStatusText.Text = L.F("Сейчас в памяти: ~{0} МБ ОЗУ (управляемой {1} МБ)", privMb, managedMb);
        }
        catch { PerfStatusText.Text = ""; }
    }

    private void TrimMemory_Click(object sender, RoutedEventArgs e)
    {
        long before = 0;
        try { using var p = System.Diagnostics.Process.GetCurrentProcess(); before = p.PrivateMemorySize64 / 1048576; } catch { }
        CompactFrostBuffers();
        if (_musicWeb?.CoreWebView2 != null) WebViewHelper.TrimProcesses(_musicWeb.CoreWebView2, force: true);
        if (_chat?.CoreWebView2 != null) WebViewHelper.TrimProcesses(_chat.CoreWebView2, force: true);
        Native.TrimWorkingSet(collectGc: true);
        long after = before;
        try { using var p = System.Diagnostics.Process.GetCurrentProcess(); after = p.PrivateMemorySize64 / 1048576; } catch { }
        UpdatePerfStatusText();
        ShowToast("\uE74D", L.T("Кэш памяти очищен"), $"{before} МБ → {after} МБ");
    }

    private void Autostart_Click(object sender, RoutedEventArgs e)
    {
        try { Autostart.Set(AutostartSwitch.IsChecked == true); }
        catch (Exception ex) { ShowToast("", L.T("Автозапуск не изменён"), ex.Message); }
        AutostartSwitch.IsChecked = Autostart.IsEnabled;
    }

    private void CommandBox_LostFocus(object sender, RoutedEventArgs e)
    {
        _settings.Command = CommandBox.Text.Trim();
        _settings.Save();
    }

    private void TranslateBox_LostFocus(object sender, RoutedEventArgs e)
    {
        var lang = TranslateBox.Text.Trim().ToLowerInvariant();
        _settings.TranslateTo = lang.Length is >= 2 and <= 5 ? lang : "";
        TranslateBox.Text = _settings.TranslateTo;
        _settings.Save();
    }

    private void RecordAudio_Click(object sender, RoutedEventArgs e)
    {
        _settings.RecordSystemAudio = RecSysSwitch.IsChecked == true;
        _settings.RecordMicrophone = RecMicSwitch.IsChecked == true;
        _settings.Save();
    }

    /// <summary>The key is kept the moment it is pasted (spaces and quotes around it are dropped).</summary>
    private void GeminiVoiceApiKeyBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_settingsLoading) return;
        var key = GeminiVoiceApiKeyBox.Password.Trim().Trim('"', '\'').Trim();
        if (key == _settings.GeminiVoiceApiKey) return;
        _settings.GeminiVoiceApiKey = key;
        _settings.Save();
    }

    // ------------------------------------------------------------------ VPN app selector & config profiles

    private ComboBox? _vpnCombo;
    private TextBlock? _vpnStatusText;
    private TextBox? _configNameBox;
    private ComboBox? _configCombo;
    private Button? _configApplyBtn;
    private Button? _configDeleteBtn;

    private void BuildVpnSettingsUi()
    {
        VpnSettingsHost.Children.Clear();
        VpnSettingsHost.Children.Add(new TextBlock { Style = (Style)FindResource("Caption"), Text = L.T("VPN-ПРИЛОЖЕНИЕ"), Margin = new Thickness(0, 0, 0, 10) });

        var row = new DockPanel();
        var browse = new Button { Style = (Style)FindResource("GhostPill"), Content = L.T("Выбрать файл…"), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(browse, Dock.Right);
        browse.Click += (_, _) => PickCustomVpnApp();

        _vpnCombo = new ComboBox { Style = (Style)FindResource("SoftCombo"), MinWidth = 220 };
        _vpnCombo.SelectionChanged += (_, _) =>
        {
            if (_settingsLoading || _vpnCombo.SelectedItem is not ComboBoxItem item) return;
            var (name, path) = ((string Name, string Path))item.Tag;
            SetVpnApp(name, path);
        };

        row.Children.Add(browse);
        row.Children.Add(_vpnCombo);
        VpnSettingsHost.Children.Add(row);

        _vpnStatusText = new TextBlock { Style = (Style)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        VpnSettingsHost.Children.Add(_vpnStatusText);
        RefreshVpnSettingsUi();
    }

    private int _vpnRefreshGen;

    internal void RefreshVpnSettingsUi()
    {
        if (_vpnCombo == null || _vpnStatusText == null) return;
        int gen = ++_vpnRefreshGen;
        PopulateVpnCombo(ControlCenter.VpnAppsCached());
        _ = Task.Run(ControlCenter.VpnAppsDetected).ContinueWith(t =>
        {
            if (t.IsFaulted) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (gen == _vpnRefreshGen) PopulateVpnCombo(t.Result);
            });
        });
    }

    private void PopulateVpnCombo(IReadOnlyList<(string Name, string Path)> detected)
    {
        if (_vpnCombo == null || _vpnStatusText == null) return;
        bool wasLoading = _settingsLoading;
        _settingsLoading = true;
        try
        {
            _vpnCombo.Items.Clear();
            var autoItem = new ComboBoxItem { Content = L.T("Автовыбор"), Tag = ("", "") };
            _vpnCombo.Items.Add(autoItem);
            ComboBoxItem? selected = string.IsNullOrWhiteSpace(_settings.VpnAppPath) ? autoItem : null;

            foreach (var (name, path) in detected)
            {
                var item = new ComboBoxItem { Content = name, Tag = (name, path) };
                _vpnCombo.Items.Add(item);
                if (selected == null && string.Equals(_settings.VpnAppPath, path, StringComparison.OrdinalIgnoreCase))
                    selected = item;
            }

            if (selected == null && !string.IsNullOrWhiteSpace(_settings.VpnAppPath))
            {
                var name = !string.IsNullOrWhiteSpace(_settings.VpnAppName) ? _settings.VpnAppName : System.IO.Path.GetFileNameWithoutExtension(_settings.VpnAppPath);
                selected = new ComboBoxItem { Content = $"{name} ({System.IO.Path.GetFileName(_settings.VpnAppPath)})", Tag = (name, _settings.VpnAppPath) };
                _vpnCombo.Items.Add(selected);
            }

            _vpnCombo.SelectedItem = selected ?? autoItem;
            var resolved = ControlCenter.VpnApp(detected);
            _vpnStatusText.Text = string.IsNullOrWhiteSpace(_settings.VpnAppPath)
                ? (resolved is { } r ? L.F("Сейчас используется: {0}.", r.Name) : L.T("Установленные VPN-клиенты из списка не найдены — выберите вручную или используйте встроенный VPN Windows."))
                : L.F("Выбрано: {0}", _settings.VpnAppPath);
        }
        finally { _settingsLoading = wasLoading; }
    }

    private void BuildConfigsUi()
    {
        ConfigsHost.Children.Clear();
        ConfigsHost.Children.Add(new TextBlock { Style = (Style)FindResource("Caption"), Text = L.T("КОНФИГУРАЦИИ"), Margin = new Thickness(0, 0, 0, 8) });
        ConfigsHost.Children.Add(SettingsHint(L.T("Сохраняются только настройки LeFleur Island (тема, вкладки, жесты, поведение) — без избранных треков, путей, расписания, заметок и ключей.")));

        var saveRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var saveBtn = new Button { Style = (Style)FindResource("AccentPill"), Content = L.T("Сохранить профиль"), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(saveBtn, Dock.Right);
        _configNameBox = new TextBox { Style = (Style)FindResource("SoftBox"), Height = 30, MaxLength = 48 };
        var configNameHost = AtelierPlaceholder(_configNameBox, L.T("Название конфигурации (например, Работа / Игры)"));
        saveBtn.Click += (_, _) => SaveCurrentConfigProfile();
        _configNameBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) SaveCurrentConfigProfile(); };
        saveRow.Children.Add(saveBtn);
        saveRow.Children.Add(configNameHost);
        ConfigsHost.Children.Add(saveRow);

        _configCombo = new ComboBox { Style = (Style)FindResource("SoftCombo"), MinWidth = 180 };
        _configDeleteBtn = new Button { Style = (Style)FindResource("IconButton"), Content = "\uE74D", Width = 34, Height = 34, FontSize = 13, Margin = new Thickness(6, 0, 0, 0), ToolTip = L.T("Удалить") };
        _configDeleteBtn.Click += (_, _) =>
        {
            if (_configCombo?.SelectedItem is not ComboBoxItem { Tag: string name }) return;
            _settings.DeleteNamedConfig(name);
            RefreshConfigsUi();
        };
        _configApplyBtn = new Button { Style = (Style)FindResource("ToolChip"), Content = L.T("Применить"), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(8, 0, 0, 0) };
        _configApplyBtn.Click += (_, _) =>
        {
            if (_configCombo?.SelectedItem is not ComboBoxItem { Tag: string name }) return;
            if (_settings.LoadNamedConfig(name))
            {
                ApplyImportedSettings();
                ShowToast("\uE74E", L.T("Конфигурация применена"), name);
            }
        };
        var selectRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(_configDeleteBtn, Dock.Right);
        DockPanel.SetDock(_configApplyBtn, Dock.Right);
        selectRow.Children.Add(_configDeleteBtn);
        selectRow.Children.Add(_configApplyBtn);
        selectRow.Children.Add(_configCombo);
        ConfigsHost.Children.Add(selectRow);

        var fileRow = new WrapPanel();
        var exportBtn = new Button { Style = (Style)FindResource("GhostPill"), Content = L.T("Экспорт в файл…"), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0) };
        exportBtn.Click += (_, _) => ExportConfigToFile();
        var importBtn = new Button { Style = (Style)FindResource("GhostPill"), Content = L.T("Импорт из файла…"), Padding = new Thickness(12, 6, 12, 6) };
        importBtn.Click += (_, _) => ImportConfigFromFile();
        fileRow.Children.Add(exportBtn);
        fileRow.Children.Add(importBtn);
        ConfigsHost.Children.Add(fileRow);

        RefreshConfigsUi();
    }

    private void RefreshConfigsUi(string? selectName = null)
    {
        if (_configCombo == null) return;
        var prev = selectName ?? (_configCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        _configCombo.Items.Clear();
        var names = Settings.ListSavedConfigs();
        bool hasAny = names.Count > 0;
        if (!hasAny)
        {
            _configCombo.Items.Add(new ComboBoxItem { Content = L.T("Нет сохранённых конфигураций"), IsEnabled = false });
            _configCombo.SelectedIndex = 0;
            _configCombo.IsEnabled = false;
        }
        else
        {
            _configCombo.IsEnabled = true;
            ComboBoxItem? toSelect = null;
            foreach (var name in names)
            {
                var item = new ComboBoxItem { Content = name, Tag = name };
                _configCombo.Items.Add(item);
                if (toSelect == null && prev != null && string.Equals(name, prev, StringComparison.OrdinalIgnoreCase))
                    toSelect = item;
            }
            _configCombo.SelectedItem = toSelect ?? _configCombo.Items[0];
        }
        if (_configApplyBtn != null) _configApplyBtn.IsEnabled = hasAny;
        if (_configDeleteBtn != null) _configDeleteBtn.IsEnabled = hasAny;
    }

    private void SaveCurrentConfigProfile()
    {
        if (_configNameBox == null) return;
        var saved = _settings.SaveNamedConfig(_configNameBox.Text);
        if (saved == null) { ShowToast("\uE783", L.T("Введите название конфигурации"), null); return; }
        _configNameBox.Text = "";
        RefreshConfigsUi(selectName: saved);
        ShowToast("\uE74E", L.T("Конфигурация сохранена"), saved);
    }

    /// <summary>
    /// Temporarily collapses the expanded island and drops Topmost while a system Explorer file/folder dialog
    /// is open so the island never covers or blocks interaction with the dialog (especially in click-to-close mode).
    /// </summary>
    private T RunWithModalDialog<T>(Func<T> show, bool reopenTab = true)
    {
        bool wasExpanded = _mode != Mode.Compact;
        bool wasPinned = _pinnedOpen;
        var restoreTab = Tabs.FirstOrDefault(t => t.IsChecked == true);
        _pinnedOpen = false;
        _expandDelay.Stop();
        _collapseDelay.Stop();
        if (wasExpanded) SetMode(Mode.Compact);
        bool wasTopmost = Topmost;
        Topmost = false;
        bool wasAtelierTopmost = _atelierPanel?.Topmost == true;
        if (_atelierPanel != null) _atelierPanel.Topmost = false;
        try { return show(); }
        finally
        {
            if (_atelierPanel != null && wasAtelierTopmost) _atelierPanel.Topmost = true;
            Topmost = wasTopmost;
            if (wasTopmost && _hwnd != IntPtr.Zero && !_hidden) Native.KeepTopmost(_hwnd);
            if (wasPinned) _pinnedOpen = true;
            if (wasExpanded && reopenTab && restoreTab != null) OpenTab(restoreTab);
        }
    }

    private void ExportConfigToFile()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = L.T("Экспорт конфигурации"),
            Filter = L.T("Конфигурация LeFleur Island (*.json)|*.json"),
            FileName = $"lefleur-island-{Updater.Current.ToString(3)}.json",
        };
        if (RunWithModalDialog(() => dlg.ShowDialog() == true) != true) return;
        try
        {
            System.IO.File.WriteAllText(dlg.FileName, _settings.ExportConfigJson());
            ShowToast("\uE74E", L.T("Конфигурация экспортирована"), System.IO.Path.GetFileName(dlg.FileName));
        }
        catch (Exception ex) { ShowToast("\uE783", L.T("Не получилось"), ex.Message); }
    }

    private void ImportConfigFromFile()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("Импорт конфигурации"),
            Filter = L.T("Конфигурация LeFleur Island (*.json)|*.json|Все файлы (*.*)|*.*"),
        };
        bool wasExpanded = _mode != Mode.Compact;
        if (!RunWithModalDialog(() => dlg.ShowDialog() == true, reopenTab: false))
        {
            if (wasExpanded) OpenTab(TabSettings);
            return;
        }
        try
        {
            var json = System.IO.File.ReadAllText(dlg.FileName);
            if (!_settings.ImportConfigJson(json))
            {
                if (wasExpanded) OpenTab(TabSettings);
                ShowToast("\uE783", L.T("Не удалось прочитать конфигурацию"), System.IO.Path.GetFileName(dlg.FileName));
                return;
            }
            ApplyImportedSettings();
            if (wasExpanded) OpenTab(TabSettings);
            ShowToast("\uE74E", L.T("Конфигурация загружена"), System.IO.Path.GetFileName(dlg.FileName));
        }
        catch (Exception ex)
        {
            if (wasExpanded) OpenTab(TabSettings);
            ShowToast("\uE783", L.T("Не получилось"), ex.Message);
        }
    }

    private void ApplyImportedSettings()
    {
        ControlCenter.InvalidateVpnCache();
        ApplyTheme();
        ApplyGlass();
        ApplyLiquidBlur();
        ApplyLiquidBrushes();
        ApplyPhoto();
        SetupAura();
        UpdateAuraVisibility();
        ApplyGarland();
        ApplyNewYear();
        ApplySnow();
        ApplyScene();
        ApplyAtelier();
        ApplyDock(animate: false);
        ApplyEdgeLayout();
        ApplyLook();
        ApplyIslandScale();
        ApplyTimerCalendarMerge();
        ApplyTabLayout();
        ApplyTabIconsMode();
        UpdatePageDots();
        ApplyChatSize();
        _media.StickyFocus = _settings.KaraokePriority;
        SyncVolumeModeChoices();
        ApplyCaptureExclusion();
        ApplyPomodoroSettings();
        SyncWidgetsFromSettings();
        if (!_settings.ClipboardHistory) _clips.RemoveAll(c => !c.Pinned);
        else if (!_settings.ClipboardImages) _clips.RemoveAll(c => !c.Pinned && c.Image != null);
        RenderClipboard();
        BuildHome();
        RebuildMusicChips();
        PassFixLists();
        SyncLayoutFix();
        SyncTypingSounds();
        SyncActivityPulse();
        RefreshCaffeineUi();
        RefreshCpuBoostUi();
        RefreshScheduleUi();
        RefreshCountryIndicator();
        InitAmbientMixer();
        UpdateCameraSideDot();
        RegisterOpenHotkey();
        RegisterCommandHotkey();
        RegisterTranslateHotkey();
        RegisterInvulnerableHotkey();
        RegisterMicMuteHotkey();
        RegisterSoundMuteHotkey();
        RegisterScheduleToggleHotkey();
        RegisterPinWindowHotkey();
        RefreshSettingsPage();
        UpdateLive();
        Remeasure();
    }
}
