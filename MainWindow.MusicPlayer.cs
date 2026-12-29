using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Music played by Atoll itself, in the Music tab: a service's own site inside the island (signed in by the user,
/// nothing injected), internet radio and local files. All of them report to Windows media controls, so the island
/// drives them like any other player. What has not played for five minutes is closed and its memory freed.
/// </summary>
public partial class MainWindow
{
    private readonly AtollPlayer _player = new();
    private WebView2CompositionControl? _musicWeb;
    private string _musicStartUrl = "", _musicLastUrl = "";
    private MusicPlayers.Player? _musicSite;                        // the site that is open
    private MusicPlayers.Player _musicSource = MusicPlayers.All[0]; // the chip that is chosen
    private bool _musicFullView;                                    // the player with lyrics instead of the open site
    private readonly HashSet<string> _extrasAttached = new(StringComparer.OrdinalIgnoreCase);
    private bool? _webLiked, _webShuffle;
    private float? _webVolume;
    private string? _webTrackUrl;
    private string? _pendingAutoPlayArtist, _pendingAutoPlayTitle;
    private long _pendingAutoPlayUntil;
    private double _webPositionSec, _webDurationSec;
    private DateTimeOffset _webTimelineAt;
    private bool _webTimelinePlaying;
    private long _webVolumeSetAt;
    private long _webVolumeSentAt;
    private Windows.Media.MediaPlaybackAutoRepeatMode? _webRepeat;
    private string _musicSubfolder = "";
    private int _musicSearch;
    private DateTime _musicPlayedAt = DateTime.Now;
    private readonly System.Windows.Threading.DispatcherTimer _musicIdleTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly WebViewHelper.CrashTracker _musicCrashes = new();
    internal static readonly TimeSpan MusicSuspendAfter = TimeSpan.FromMinutes(15);
    internal static readonly TimeSpan MusicIdle = TimeSpan.FromMinutes(30);

    private bool MusicSiteShown => _musicWeb != null && _musicSource == _musicSite && !_musicFullView && !UseNativeYandex(_musicSource);
    private bool EmbeddedMusicControlsActive
    {
        get
        {
            if (_musicWeb == null || _musicSite == null) return false;
            var appId = _lastMedia?.AppId ?? "";
            if (appId.Length > 0) return appId.StartsWith("msedgewebview2", StringComparison.OrdinalIgnoreCase);
            return _musicSource == _musicSite && MusicSiteShown;
        }
    }

    private void InitMusicPlayer()
    {
        _player.Failed += () => Dispatcher.BeginInvoke(MusicFailed);
        _player.ExtrasChanged += () => Dispatcher.BeginInvoke(RefreshMusicExtras);
        _media.OwnSeek = _player.Seek;
        _media.OwnFileGet = () => _player.CurrentFile;
        _media.OwnVolumeGet = () => _player.Volume;
        _media.OwnVolumeSet = v => _player.Volume = v;
        _media.OwnRepeatGet = () => _player.Repeat;
        _media.OwnRepeatCycle = _player.CycleRepeat;
        _media.OwnShuffleGet = () => (_player.CanShuffle, _player.Shuffle);
        _media.OwnShuffleToggle = _player.ToggleShuffle;
        _musicIdleTimer.Tick += (_, _) => ReleaseIdleMusic();
        MusicWebHost.SizeChanged += (_, _) =>
            MusicWebHost.Clip = new RectangleGeometry(new Rect(0, 0, MusicWebHost.ActualWidth, MusicWebHost.ActualHeight), 17, 17);
        InitYandexMusic();
        RebuildMusicChips();
    }

    internal IReadOnlyList<MusicPlayers.Player> OrderedMusicSources()
    {
        var all = MusicPlayers.All;
        var order = _settings.MusicOrder.Where(id => all.Any(p => p.Id == id)).Distinct().ToList();
        foreach (var p in all) if (!order.Contains(p.Id)) order.Add(p.Id);
        return order.Select(MusicPlayers.ById).ToList();
    }

    internal IReadOnlyList<MusicPlayers.Player> VisibleMusicSources()
    {
        var ordered = OrderedMusicSources();
        var visible = ordered.Where(p => !_settings.HiddenMusicSources.Contains(p.Id)).ToList();
        return visible.Count > 0 ? visible : [ordered[0]];
    }

    private void RebuildMusicChips()
    {
        var visible = VisibleMusicSources();
        if (!visible.Any(p => p.Id == _settings.MusicSource))
        {
            _settings.MusicSource = visible[0].Id;
            _settings.Save();
        }
        _musicSource = MusicPlayers.ById(_settings.MusicSource);
        MusicChips.Children.Clear();
        foreach (var p in visible)
        {
            var chip = new RadioButton { Style = (Style)FindResource("Segment"), GroupName = "MusicSource", Tag = p.Id, Content = p.ToString() };
            chip.Click += (_, _) => PickMusicSource(p.Id);
            MusicChips.Children.Add(chip);
        }
        ShowMusicPart();
    }

    private void MusicFailed() => ShowToast("\uE783", L.T("Не удалось включить"), L.T("Попробуйте другую станцию или файл"));

    /// <summary>A chip: opens that source right away (a site that is already open just comes back).</summary>
    private void PickMusicSource(string id)
    {
        _musicSource = MusicPlayers.ById(id);
        _settings.MusicSource = id;
        _settings.Save();
        _musicFullView = false;
        _musicSubfolder = "";
        _yandexForceWeb = false;
        ClearMusicResults();
        if (UseNativeYandex(_musicSource))
        {
            if (_musicSite?.Id == "yandex" && _musicWeb != null) CloseMusicSite();
            ShowMusicPart();
            ShowYandexPanel();
        }
        else if (_musicSource.IsSite)
        {
            if (_musicSite == _musicSource) ShowMusicPart();
            else { _musicLastUrl = ""; _webLiked = null; _webRepeat = null; _webShuffle = null; _webVolume = null; _ = OpenMusicSiteAsync(_musicSource, _musicSource.Home); }
        }
        else _ = SearchMusicAsync();
    }

    /// <summary>The site with a one-line player, or the full player with what was found under it.</summary>
    private void ShowMusicPart()
    {
        foreach (RadioButton chip in MusicChips.Children) chip.IsChecked = (string)chip.Tag == _musicSource.Id;
        bool site = MusicSiteShown;
        MusicFull.Visibility = site ? Visibility.Collapsed : Visibility.Visible;
        MusicBar.Visibility = site ? Visibility.Visible : Visibility.Collapsed;
        if (_musicWeb == null)
        {
            MusicWebFrame.Visibility = Visibility.Collapsed;
        }
        else if (site)
        {
            MusicWebFrame.Height = 430;
            MusicWebFrame.Margin = new Thickness(0, 8, 0, 0);
            MusicWebFrame.BorderThickness = new Thickness(1);
            MusicWebFrame.IsHitTestVisible = true;
            MusicWebFrame.Visibility = Visibility.Visible;
        }
        else
        {
            // Keep WebView2 desktop layout dimensions intact while visually hidden so sites like Yandex Music
            // do not collapse into a mobile viewport and unmount desktop Shuffle / Repeat controls.
            MusicWebFrame.Height = 0;
            MusicWebFrame.Margin = new Thickness(0);
            MusicWebFrame.BorderThickness = new Thickness(0);
            MusicWebFrame.IsHitTestVisible = false;
            MusicWebFrame.Visibility = Visibility.Hidden;
        }
        MusicPage.Width = site ? 760 : 720;
        UpdateWebViewsMemoryState();
        RefreshMusicButtons();
        if (!site) UpdateProgress();
        RemeasureMusic();
    }

    /// <summary>Keep hidden/folded WebView2 renderers in Low memory mode while allowing active playback.</summary>
    private void UpdateWebViewsMemoryState()
    {
        bool musicVisible = _mode == Mode.Expanded && TabMusic.IsChecked == true && MusicSiteShown;
        if (musicVisible) _musicPlayedAt = DateTime.Now;
        var musicCore = WebViewHelper.TryCore(_musicWeb);
        WebViewHelper.SetActive(musicCore, musicVisible);

        bool chatVisible = _mode == Mode.Expanded && TabChat.IsChecked == true;
        if (chatVisible) _chatSeenAt = DateTime.Now;
        var chatCore = WebViewHelper.TryCore(_chat);
        WebViewHelper.SetActive(chatCore, chatVisible);

        if (!musicVisible && !chatVisible && musicCore?.IsDocumentPlayingAudio != true)
            WebViewHelper.TrimProcesses(musicCore ?? chatCore);
    }

    private void RefreshMusicButtons()
    {
        static Visibility On(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        bool open = _musicWeb != null && _musicSource == _musicSite;
        MusicBackButton.Visibility = On(MusicSiteShown);
        MusicViewButton.Visibility = On(open);
        MusicViewButton.Content = MusicSiteShown ? "\uE70D" : "\uE70E";
        MusicFolderButton.Visibility = On(_musicSource.Id == "files");
        MusicStopButton.Visibility = On(_musicWeb != null || _player.Open);
    }

    private void RemeasureMusic() { if (_mode == Mode.Expanded && TabMusic.IsChecked == true) Remeasure(); }

    private void ClearMusicResults()
    {
        _musicSearch++;   // a search still running belongs to the previous source
        MusicResults.Children.Clear();
        MusicResultsScroll.Visibility = Visibility.Collapsed;
        HideYandexPanel();
    }

    private void MusicView_Click(object sender, RoutedEventArgs e) { _musicFullView = !_musicFullView; ShowMusicPart(); }

    private void MusicBar_Click(object sender, MouseButtonEventArgs e)
    {
        if (_justDragged || IsInteractive(e.OriginalSource as DependencyObject)) return;
        OpenMusicPlayerView();
    }

    /// <summary>Opens the Music tab on the full player view, hiding any open service website (playback continues).</summary>
    internal void OpenMusicPlayerView()
    {
        if (_musicWeb != null && _musicSource == _musicSite && !_musicFullView)
        {
            _musicFullView = true;
            ShowMusicPart();
        }
        if (WebViewHelper.TryCore(_musicWeb) is { } core)
            _ = core.ExecuteScriptAsync("window.__islandMusic?.sync(true)");
        if (TabMusic.IsChecked != true) TabMusic.IsChecked = true;
        else { ShowMusicPart(); UpdateProgress(); }
    }

    private void MusicBack_Click(object sender, RoutedEventArgs e) { if (_musicWeb?.CoreWebView2 is { CanGoBack: true } c) c.GoBack(); }

    private void MusicQuery_TextChanged(object sender, TextChangedEventArgs e) =>
        MusicQueryHint.Visibility = MusicQuery.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void MusicQuery_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) _ = SearchMusicAsync(); }

    private async Task SearchMusicAsync()
    {
        var p = _musicSource;
        var query = MusicQuery.Text.Trim();
        _musicFullView = false;
        ClearMusicResults();
        if (UseNativeYandex(p)) { await SearchYandexNativeAsync(query); return; }
        if (p.IsSite) { await OpenMusicSiteAsync(p, MusicPlayers.AddressFor(p, query)); return; }

        ShowMusicPart();
        int search = _musicSearch;
        try
        {
            if (p.Id == "radio")
            {
                MusicNote(L.T("Ищу станции…"));
                var found = await RadioDirectory.SearchAsync(query);
                if (search != _musicSearch) return;
                MusicResults.Children.Clear();
                StationRows(found);
                if (found.Count == 0) MusicNote(L.T("Ничего не найдено"));
            }
            else
            {
                var folder = _musicSubfolder.Length > 0 ? _musicSubfolder : _settings.MusicFolder;
                if (folder.Length == 0) { MusicNote(L.T("Выберите папку с музыкой")); return; }
                var found = await Task.Run(() => MusicPlayers.FindFiles(folder, query));
                if (search != _musicSearch) return;
                for (int i = 0; i < found.Count; i++)
                {
                    int at = i;
                    MusicRow("\uE8D6", Path.GetFileNameWithoutExtension(found[i]), "", () => PlayOwn(() => _player.PlayFiles(found, at)));
                }
                if (found.Count == 0) MusicNote(L.T("Ничего не найдено"));
            }
        }
        catch (Exception ex)
        {
            Log.Write("music: search: " + ex.GetType().Name + ": " + ex.Message);
            if (search != _musicSearch) return;
            MusicResults.Children.Clear();
            MusicNote(L.T("Поиск не удался"));
        }
        RemeasureMusic();
    }

    /// <summary>A site's own playlists page, the liked stations, or the folders of the user's music.</summary>
    private void MusicPlaylists_Click(object sender, RoutedEventArgs e) => _ = ShowPlaylistsAsync();

    private async Task ShowPlaylistsAsync()
    {
        _musicFullView = false;
        ClearMusicResults();
        if (UseNativeYandex(_musicSource)) { await LoadYandexLikesAsync(); return; }
        if (_musicSource.IsSite) { await OpenMusicSiteAsync(_musicSource, _musicSource.Playlists); return; }
        int search = _musicSearch;
        if (_musicSource.Id == "radio")
        {
            StationRows(_settings.RadioLiked);
            if (_settings.RadioLiked.Count == 0) MusicNote(L.T("Нажмите ♥ у станции, и она появится здесь"));
        }
        else
        {
            var root = _settings.MusicFolder;
            if (root.Length == 0) { MusicNote(L.T("Выберите папку с музыкой")); return; }
            List<string> folders = [];
            try { folders = await Task.Run(() => MusicPlayers.FindFolders(root)); }
            catch (Exception ex) { Log.Write("music: folders: " + ex.GetType().Name); }
            if (search != _musicSearch) return;
            foreach (var f in folders.Prepend(""))
                MusicRow("\uE8B7", f.Length == 0 ? L.T("Вся папка") : Path.GetRelativePath(root, f), "", () => { _musicSubfolder = f; MusicQuery.Text = ""; _ = SearchMusicAsync(); });
        }
        RemeasureMusic();
    }

    private void MusicNote(string text)
    {
        MusicResults.Children.Add(new TextBlock { Text = text, Style = (Style)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 4, 0, 4) });
        MusicResultsScroll.Visibility = Visibility.Visible;
        RemeasureMusic();
    }

    private void StationRows(IEnumerable<RadioDirectory.Station> stations)
    {
        foreach (var s in stations)
        {
            bool Liked() => _settings.RadioLiked.Any(x => x.Url == s.Url);
            var heart = new Button { Style = (Style)FindResource("IconButton"), Content = Liked() ? "\uEB52" : "\uEB51", FontSize = 12, Width = 28, Height = 28 };
            heart.Click += (_, _) =>
            {
                if (Liked()) _settings.RadioLiked.RemoveAll(x => x.Url == s.Url); else _settings.RadioLiked.Insert(0, s);
                _settings.Save();
                heart.Content = Liked() ? "\uEB52" : "\uEB51";
            };
            MusicRow("\uE93E", s.Name, s.Info, () => { PlayOwn(() => _player.PlayRadio(s)); _ = RadioDirectory.CountAsync(s); }, heart);
        }
    }

    private void MusicRow(string icon, string title, string info, Action play, Button? extra = null)
    {
        var line = new Grid { Width = 630 };   // the pill centres its content
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        line.ColumnDefinitions.Add(new ColumnDefinition());
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var sign = new TextBlock { Text = icon, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = title, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var right = new TextBlock { Text = info, FontSize = 11, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        sign.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        right.SetResourceReference(TextBlock.ForegroundProperty, "Fg3");
        Grid.SetColumn(name, 1);
        Grid.SetColumn(right, 2);
        line.Children.Add(sign);
        line.Children.Add(name);
        line.Children.Add(right);
        var b = new Button { Style = (Style)FindResource("GhostPill"), Padding = new Thickness(8, 6, 8, 6), Content = line };
        b.Click += (_, _) => play();
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
        if (extra != null) { DockPanel.SetDock(extra, Dock.Right); row.Children.Add(extra); }
        row.Children.Add(b);
        MusicResults.Children.Add(row);
        MusicResultsScroll.Visibility = Visibility.Visible;
    }

    /// <summary>Radio or a file; a site that plays is paused first (one sound at a time).</summary>
    private void PlayOwn(Action play)
    {
        if (_musicWeb?.CoreWebView2?.IsDocumentPlayingAudio == true) _ = _media.Pause("msedgewebview2.exe");
        try { play(); }
        catch (Exception ex)
        {
            Log.Write("music: play: " + ex.GetType().Name + ": " + ex.Message);
            MusicFailed();
        }
        _musicPlayedAt = DateTime.Now;
        _musicIdleTimer.Start();
        RefreshMusicButtons();
    }

    private void MusicFolder_Click(object sender, RoutedEventArgs e)
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = L.T("Выберите папку с музыкой") };
        if (d.ShowDialog() != true) return;
        _settings.MusicFolder = d.FolderName;
        _settings.Save();
        _musicSubfolder = "";
        _ = SearchMusicAsync();
    }

    private void MusicStop_Click(object sender, RoutedEventArgs e)
    {
        ClearYandexQueueState();
        HideYandexPanel();
        _player.Close();
        CloseMusicSite();
    }

    // ------------------------------------------------------------------ the services' own sites

    private async Task OpenMusicSiteAsync(MusicPlayers.Player site, string url)
    {
        _musicSite = site;
        MediaService.WebPlayerName = site.Name;
        _musicPlayedAt = DateTime.Now;
        _musicStartUrl = url;
        if (string.IsNullOrEmpty(_musicLastUrl) || !url.StartsWith(_musicSite.Home, StringComparison.OrdinalIgnoreCase))
            _musicLastUrl = url;
        if (_musicWeb != null)
        {
            WebViewHelper.SetActive(_musicWeb.CoreWebView2, true);
            if (_musicWeb.CoreWebView2 is { } existingCore)
            {
                if (_extrasAttached.Add(site.Id))
                {
                    await MusicWebExtras.AttachAsync(existingCore, site.Id);
                    if (_musicWeb == null) return;
                }
                existingCore.Navigate(url);
                if (string.Equals(existingCore.Source, url, StringComparison.OrdinalIgnoreCase)
                    && _pendingAutoPlayUntil > Environment.TickCount64)
                    _ = TryAutoPlayPendingTrackAsync(existingCore);
            }
            ShowMusicPart();
            return;
        }

        // the composition control draws inside the island's transparent window, like the chat
        var web = new WebView2CompositionControl { Visibility = Visibility.Hidden };
        _musicWeb = web;
        MusicWebNote.Visibility = Visibility.Visible;
        MusicWebHost.Children.Add(web);
        ShowMusicPart();
        _musicIdleTimer.Start();
        try
        {
            var env = await WebViewHelper.GetEnvironmentAsync();
            if (_musicWeb != web) return;   // closed meanwhile
            await web.EnsureCoreWebView2Async(env);
            if (_musicWeb != web) return;
            web.ZoomFactor = 0.8;   // more of the page in the island
            var core = web.CoreWebView2;
            WebViewHelper.ApplyLeanSettings(core.Settings);
            await WebViewHelper.InstallVisibleScrollbarsAsync(core);
            if (_musicWeb != web) return;
            core.WebMessageReceived += (_, e) => OnMusicWebMessage(e);
            core.DownloadStarting += (_, e) => e.Cancel = true;
            core.PermissionRequested += (_, e) =>
            {
                if (e.PermissionKind is CoreWebView2PermissionKind.Microphone or CoreWebView2PermissionKind.Camera
                    or CoreWebView2PermissionKind.Geolocation or CoreWebView2PermissionKind.Notifications
                    or CoreWebView2PermissionKind.ClipboardRead) e.State = CoreWebView2PermissionState.Deny;
            };
            core.NavigationStarting += (_, e) =>
            {
                var u = e.Uri ?? "";
                if (!u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !u.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
            };
            core.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;   // "open in the app": no, it plays here
            core.NewWindowRequested += (_, e) =>
            {
                var u = e.Uri ?? "";
                if (SafeShell.IsOnHost(u, MusicPlayers.Hosts) || u.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) return;   // a sign-in pop-up
                e.Handled = true;
                SafeShell.OpenUrl(u);
            };
            core.IsDocumentPlayingAudioChanged += (_, _) =>
            {
                _musicPlayedAt = DateTime.Now;
                if (core.IsDocumentPlayingAudio)
                {
                    _player.Pause();
                    _media.FocusWebPlayer();
                }
                WebViewHelper.SetActive(core, _mode == Mode.Expanded && TabMusic.IsChecked == true && MusicSiteShown);
            };
            core.NavigationCompleted += (_, _) =>
            {
                var src = core.Source;
                if (!string.IsNullOrWhiteSpace(src) && src.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    _musicLastUrl = src;
                MusicWebNote.Visibility = Visibility.Collapsed;
                web.Visibility = Visibility.Visible;
                WebViewHelper.SetActive(core, _mode == Mode.Expanded && TabMusic.IsChecked == true && MusicSiteShown);
                _ = core.ExecuteScriptAsync("window.__islandMusic?.sync(true)");
                if (_pendingAutoPlayUntil > Environment.TickCount64) _ = TryAutoPlayPendingTrackAsync(core);
            };
            core.ProcessFailed += (_, e) =>
            {
                Log.Write("music: web crash: " + e.ProcessFailedKind);
                if (!WebViewHelper.IsRecoverableCrash(e.ProcessFailedKind)) return;
                var failedSite = site;
                var recoverUrl = !string.IsNullOrEmpty(_musicLastUrl) ? _musicLastUrl : _musicStartUrl;
                Dispatcher.BeginInvoke(async () =>
                {
                    if (_musicWeb != web) return;
                    bool keepFull = _musicFullView;
                    CloseMusicSite();
                    if (!_musicCrashes.TryAllowRecovery(DateTime.Now))
                    {
                        ShowToast("\uE783", L.T("Плеер перезапущен слишком часто"), failedSite.ToString());
                        return;
                    }
                    await Task.Delay(400);
                    if (_shutDown || _musicWeb != null) return;
                    _musicFullView = keepFull;
                    await OpenMusicSiteAsync(failedSite, recoverUrl);
                });
            };
            // the site's shim and styles, strictly before the first navigation
            _extrasAttached.Add(site.Id);
            await MusicWebExtras.AttachAsync(core, site.Id);
            if (_musicWeb != web) return;
            core.Navigate(_musicStartUrl);
        }
        catch (Exception ex)
        {
            Log.Write("music: web: " + ex.GetType().Name + ": " + ex.Message);
            if (_musicWeb != web) return;
            CloseMusicSite();
            ShowToast("", L.T("Не удалось включить"), site.ToString());
        }
    }

    /// <summary>Closes the site and its browser processes; the sign-in stays (cookies are on disk).</summary>
    private void CloseMusicSite()
    {
        var web = _musicWeb;
        _musicWeb = null;
        _musicSite = null;
        _extrasAttached.Clear();
        _webLiked = null;
        _webRepeat = null;
        _webShuffle = null;
        _webVolume = null;
        _webTrackUrl = null;
        _pendingAutoPlayUntil = 0;
        _webPositionSec = 0;
        _webDurationSec = 0;
        _webTimelineAt = default;
        _webTimelinePlaying = false;
        MediaService.WebPlayerName = "";
        try
        {
            if (web != null) { MusicWebHost.Children.Remove(web); web.Dispose(); }
        }
        catch (Exception ex) { Log.Write("music: dispose: " + ex.GetType().Name + ": " + ex.Message); }
        if (web != null && !_shutDown) Native.TrimWorkingSet(collectGc: true);
        if (!_shutDown)
        {
            ShowMusicPart();
            RefreshMusicExtras();
        }
    }

    private void OnMusicWebMessage(CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!SafeShell.IsOnHost(e.Source, MusicPlayers.Hosts)) return;
        string? raw = null;
        try { raw = e.TryGetWebMessageAsString(); } catch { return; }
        if (string.IsNullOrEmpty(raw) || !raw.Contains("\"music-controls\"", StringComparison.Ordinal)) return;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var t) || t.GetString() != "music-controls") return;
            static bool? ReadBool(System.Text.Json.JsonElement el, string prop) =>
                el.TryGetProperty(prop, out var v) && v.ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False
                    ? v.GetBoolean()
                    : null;
            _webLiked = ReadBool(root, "liked");
            _webShuffle = ReadBool(root, "shuffle");
            if (root.TryGetProperty("trackUrl", out var tuEl) && tuEl.ValueKind == System.Text.Json.JsonValueKind.String)
                _webTrackUrl = tuEl.GetString();
            else if (root.TryGetProperty("trackUrl", out var tuNull) && tuNull.ValueKind == System.Text.Json.JsonValueKind.Null)
                _webTrackUrl = null;
            if (root.TryGetProperty("volume", out var volEl) && volEl.ValueKind == System.Text.Json.JsonValueKind.Number
                && volEl.TryGetDouble(out var wv) && Environment.TickCount64 - _webVolumeSetAt > 450)
            {
                _webVolume = (float)Math.Clamp(wv, 0, 1);
            }
            if (root.TryGetProperty("duration", out var durEl) && durEl.ValueKind == System.Text.Json.JsonValueKind.Number
                && durEl.TryGetDouble(out var wd) && wd > 0)
            {
                _webDurationSec = wd;
                _webPositionSec = root.TryGetProperty("position", out var posEl) && posEl.ValueKind == System.Text.Json.JsonValueKind.Number
                    && posEl.TryGetDouble(out var wp) ? Math.Clamp(wp, 0, wd) : 0;
                _webTimelinePlaying = ReadBool(root, "playing") ?? (_lastMedia?.IsPlaying == true);
                _webTimelineAt = DateTimeOffset.Now;
            }
            else if (root.TryGetProperty("duration", out var nullDur) && nullDur.ValueKind == System.Text.Json.JsonValueKind.Null)
            {
                _webDurationSec = 0;
                _webPositionSec = 0;
                _webTimelineAt = default;
            }
            _webRepeat = root.TryGetProperty("repeat", out var rep) && rep.ValueKind == System.Text.Json.JsonValueKind.String
                ? rep.GetString() switch
                {
                    "track" => Windows.Media.MediaPlaybackAutoRepeatMode.Track,
                    "list" => Windows.Media.MediaPlaybackAutoRepeatMode.List,
                    "none" => Windows.Media.MediaPlaybackAutoRepeatMode.None,
                    _ => null,
                }
                : null;
            Dispatcher.BeginInvoke(() =>
            {
                RefreshMusicExtras();
                if (_mode == Mode.Expanded && TabMusic.IsChecked == true && !VolumeSlider.IsMouseCaptureWithin)
                    RefreshVolume();
            });
        }
        catch { /* ignore malformed page messages */ }
    }

    private async Task TryAutoPlayPendingTrackAsync(CoreWebView2 core)
    {
        var artist = _pendingAutoPlayArtist ?? "";
        var title = _pendingAutoPlayTitle ?? "";
        if (title.Length == 0 && artist.Length == 0) return;
        var aLit = System.Text.Json.JsonSerializer.Serialize(artist);
        var tLit = System.Text.Json.JsonSerializer.Serialize(title);
        for (int i = 0; i < 12; i++)
        {
            if (_shutDown || _musicWeb?.CoreWebView2 != core || Environment.TickCount64 > _pendingAutoPlayUntil) return;
            try
            {
                var res = await core.ExecuteScriptAsync($"Boolean(window.__islandMusic && window.__islandMusic.playTrack({aLit}, {tLit}))");
                if (string.Equals(res, "true", StringComparison.OrdinalIgnoreCase))
                {
                    _pendingAutoPlayUntil = 0;
                    _ = SyncEmbeddedMusicControlsSoonAsync();
                    return;
                }
            }
            catch { return; }
            await Task.Delay(350);
        }
    }

    private void ResumeEmbeddedMusicIfNeeded()
    {
        if (!EmbeddedMusicControlsActive) return;
        _musicPlayedAt = DateTime.Now;
        var core = WebViewHelper.TryCore(_musicWeb);
        if (core is { IsSuspended: true })
            try { core.Resume(); } catch { }
    }

    private async Task SyncEmbeddedMusicControlsSoonAsync()
    {
        await Task.Delay(350);
        if (WebViewHelper.TryCore(_musicWeb) is { } core && !core.IsSuspended)
            _ = core.ExecuteScriptAsync("window.__islandMusic?.sync(true)");
    }

    private void SetWebMusicVolume(float volume, bool force)
    {
        var core = WebViewHelper.TryCore(_musicWeb);
        if (core == null) return;
        long now = Environment.TickCount64;
        _webVolume = Math.Clamp(volume, 0f, 1f);
        _webVolumeSetAt = now;
        if (!force && now - _webVolumeSentAt < 55) return;
        _webVolumeSentAt = now;
        try
        {
            if (core.IsSuspended) core.Resume();
            var literal = _webVolume.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            _ = core.ExecuteScriptAsync($"window.__islandMusic?.setVolume({literal});");
        }
        catch (Exception ex) { Log.Write("music web volume: " + ex.GetType().Name); }
    }

    private (TimeSpan Position, TimeSpan Duration)? EffectiveWebTimeline()
    {
        if (!EmbeddedMusicControlsActive || _webDurationSec <= 0) return null;
        var dur = TimeSpan.FromSeconds(_webDurationSec);
        var pos = TimeSpan.FromSeconds(_webPositionSec);
        if (_webTimelinePlaying && _webTimelineAt != default)
            pos += DateTimeOffset.Now - _webTimelineAt;
        if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
        if (pos > dur) pos = dur;
        return (pos, dur);
    }

    private async Task SeekWebMusicAsync(TimeSpan to)
    {
        var core = WebViewHelper.TryCore(_musicWeb);
        if (core == null) return;
        try
        {
            _musicPlayedAt = DateTime.Now;
            if (core.IsSuspended) core.Resume();
            _webPositionSec = Math.Max(0, to.TotalSeconds);
            _webTimelineAt = DateTimeOffset.Now;
            var literal = _webPositionSec.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            await core.ExecuteScriptAsync($"window.__islandMusic?.seek({literal});");
        }
        catch (Exception ex) { Log.Write("music web seek: " + ex.GetType().Name); }
    }

    private async Task<bool> InvokeWebMusicActionAsync(string method)
    {
        var core = WebViewHelper.TryCore(_musicWeb);
        if (core == null)
        {
            Log.Write($"music web action ({_musicSite?.Id ?? "?"}): {method} -> no WebView2 core");
            return false;
        }
        try
        {
            _musicPlayedAt = DateTime.Now;
            if (core.IsSuspended) core.Resume();
            var res = await core.ExecuteScriptAsync(
                $"(function(){{var ok=Boolean(window.__islandMusic&&window.__islandMusic.{method}());" +
                $"return JSON.stringify({{ok:ok,info:(window.__islandMusic&&window.__islandMusic.lastInfo)||''}});}})()");
            using var outer = System.Text.Json.JsonDocument.Parse(res);
            var jsonText = outer.RootElement.ValueKind == System.Text.Json.JsonValueKind.String
                ? outer.RootElement.GetString()
                : res;
            if (!string.IsNullOrEmpty(jsonText))
            {
                using var payload = System.Text.Json.JsonDocument.Parse(jsonText);
                bool ok = payload.RootElement.TryGetProperty("ok", out var okEl) && okEl.ValueKind == System.Text.Json.JsonValueKind.True;
                string info = payload.RootElement.TryGetProperty("info", out var infoEl) ? infoEl.GetString() ?? "" : "";
                Log.Write($"music web action ({_musicSite?.Id ?? "?"}): {method} -> ok={ok} | {info}");
                return ok;
            }
            return false;
        }
        catch (Exception ex)
        {
            Log.Write($"music web action ({_musicSite?.Id ?? "?"}): {method} -> {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    /// <summary>Trim/suspend silent hidden sites quickly, then close after idle to free memory.</summary>
    private void ReleaseIdleMusic()
    {
        var core = WebViewHelper.TryCore(_musicWeb);
        if (_musicWeb != null && core == null && MusicWebHost.Children.Contains(_musicWeb))
        {
            // Browser process crashed/exited before ProcessFailed ran
            CloseMusicSite();
            return;
        }
        bool activeView = _mode == Mode.Expanded && TabMusic.IsChecked == true && MusicWebHost.IsVisible;
        bool playing = _player.Playing
                    || core?.IsDocumentPlayingAudio == true
                    || (_lastMedia?.IsPlaying == true && EmbeddedMusicControlsActive);
        if (playing || activeView)
        {
            _musicPlayedAt = DateTime.Now;
            return;
        }
        var idle = DateTime.Now - _musicPlayedAt;
        if (idle >= MusicSuspendAfter && idle < MusicIdle)
        {
            _ = WebViewHelper.TrySuspendIfIdleAsync(core);
            WebViewHelper.TrimProcesses(core);
            return;
        }
        if (idle < MusicIdle) return;
        _musicIdleTimer.Stop();
        _player.Close();
        CloseMusicSite();
    }

    private void ShutdownMusicPlayer()
    {
        _musicIdleTimer.Stop();
        ShutdownYandexMusic();
        _player.Close();
        int? browserPid = null;
        try { if (WebViewHelper.TryCore(_musicWeb) is { } core) browserPid = (int)core.BrowserProcessId; }
        catch (Exception ex) { Log.Write("music: shutdown: " + ex.GetType().Name); }
        CloseMusicSite();
        if (_chat == null) WebViewHelper.WaitForExit(browserPid);   // let it write its cookies
    }
}
