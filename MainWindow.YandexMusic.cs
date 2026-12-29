using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Lightweight native Yandex Music client inside the Music tab.
/// Uses the native LFI <c>Tile</c> + <c>ThinScrollViewer</c> + <c>GhostPill</c> list styling and stays hidden
/// until the user explicitly opens it. Streams directly through <see cref="AtollPlayer"/> (~5 MB RAM instead
/// of 300+ MB WebView2), sends Rotor feedback for "Моя волна" so tracks stay fresh, supports Shuffle/Repeat
/// on native queues (Likes, Search), signs in via ya.ru/device OAuth, and keeps a 1-click WebView2 fallback.
/// </summary>
public partial class MainWindow
{
    private readonly YandexMusicClient _yandexMusic = new();
    private CancellationTokenSource? _ymAuthCts;
    private List<YandexMusicClient.YmTrack> _ymQueue = [];
    private int _ymQueueIndex = -1;
    private bool _ymWaveMode;
    private bool _yandexForceWeb;
    private string _ymAccountLabel = "";
    private readonly HashSet<string> _ymLikedIds = new(StringComparer.Ordinal);
    private bool _ymLikesLoaded;
    private bool _ymLoadingQueue;

    // Rotor "Моя волна" state (prevents repeating the same batch of tracks)
    private string _ymWaveBatchId = "";
    private readonly HashSet<string> _ymWavePlayedIds = new(StringComparer.Ordinal);
    private readonly Queue<string> _ymWavePlayedOrder = new();
    private string? _ymLastWaveTrackId;
    private bool _ymWaveStartedSent;
    private DateTimeOffset _ymTrackStartedAt;
    private const int MaxWaveHistory = 200;

    // Native queue Shuffle / Repeat state
    private bool _ymShuffle;
    private Windows.Media.MediaPlaybackAutoRepeatMode _ymRepeat = Windows.Media.MediaPlaybackAutoRepeatMode.None;
    private readonly List<int> _ymHistory = [];
    private readonly HashSet<int> _ymShuffleVisited = [];
    private int _ymVisibleCount = YandexPageSize;
    private const int YandexPageSize = 80;

    private bool UseNativeYandex(MusicPlayers.Player p) =>
        p.Id == "yandex" && _settings.YandexNativeClient && !_yandexForceWeb;

    private bool IsNativeYandexPlaying =>
        _player.Open && !_player.Radio && _player.CurrentFile == null
        && _ymQueueIndex >= 0 && _ymQueueIndex < _ymQueue.Count;

    private bool CanNativeYandexShuffle =>
        !_ymWaveMode && _ymQueue.Count > 1 && IsNativeYandexPlaying;

    private bool CanNativeYandexRepeat =>
        IsNativeYandexPlaying && _ymQueue.Count > 0;

    private void InitYandexMusic()
    {
        var token = _settings.YandexMusicToken;
        if (token.Length > 0) _yandexMusic.SetToken(token);
    }

    private void ShutdownYandexMusic()
    {
        CancelYandexAuth();
        _yandexMusic.Dispose();
    }

    private void CancelYandexAuth()
    {
        var cts = _ymAuthCts;
        _ymAuthCts = null;
        if (cts == null) return;
        try { cts.Cancel(); } catch { }
        cts.Dispose();
    }

    private void ClearYandexQueueState()
    {
        _ymQueue.Clear();
        _ymQueueIndex = -1;
        _ymWaveMode = false;
        _ymHistory.Clear();
        _ymShuffleVisited.Clear();
        _ymVisibleCount = YandexPageSize;
    }

    private void RememberWaveTrack(string trackId)
    {
        if (string.IsNullOrEmpty(trackId)) return;
        _ymLastWaveTrackId = trackId;
        if (!_ymWavePlayedIds.Add(trackId)) return;
        _ymWavePlayedOrder.Enqueue(trackId);
        while (_ymWavePlayedOrder.Count > MaxWaveHistory)
            _ymWavePlayedIds.Remove(_ymWavePlayedOrder.Dequeue());
    }

    private double ElapsedYandexTrackSeconds() =>
        _ymTrackStartedAt == default ? 0 : Math.Max(0, (DateTimeOffset.UtcNow - _ymTrackStartedAt).TotalSeconds);

    private void SendWaveEndFeedback(bool naturalEnd)
    {
        if (!_ymWaveMode || _ymQueueIndex < 0 || _ymQueueIndex >= _ymQueue.Count) return;
        var prev = _ymQueue[_ymQueueIndex];
        var type = naturalEnd ? "trackFinished" : "skip";
        var elapsed = ElapsedYandexTrackSeconds();
        var batchId = _ymWaveBatchId;
        _ = _yandexMusic.SendWaveFeedbackAsync(type, batchId, prev.Id, prev.AlbumId, elapsed);
    }

    private void HideYandexPanel()
    {
        CancelYandexAuth();
        if (YandexPanel.Visibility == Visibility.Visible)
        {
            YandexPanel.Visibility = Visibility.Collapsed;
            RemeasureMusic();
        }
    }

    private void YandexWave_Click(object sender, RoutedEventArgs e) => _ = LoadYandexWaveAsync(autoPlay: true);
    private void YandexLikes_Click(object sender, RoutedEventArgs e) => _ = LoadYandexLikesAsync();
    private void YandexShuffle_Click(object sender, RoutedEventArgs e) => ToggleYandexShuffle();
    private void YandexWeb_Click(object sender, RoutedEventArgs e) => OpenYandexWebFallback();
    private void YandexLogout_Click(object sender, RoutedEventArgs e) => SignOutYandex();
    private void YandexClose_Click(object sender, RoutedEventArgs e) => HideYandexPanel();

    private void ToggleYandexShuffle()
    {
        _ymShuffle = !_ymShuffle;
        _ymShuffleVisited.Clear();
        if (_ymQueueIndex >= 0) _ymShuffleVisited.Add(_ymQueueIndex);
        UpdateYandexShuffleButton();
        RefreshMusicExtras();
        ShowKeyPill("\uE8B1", _ymShuffle ? L.T("Случайный порядок включён") : L.T("Случайный порядок выключен"), L.T("Яндекс Музыка"), null, kind: "music");
        if (_ymShuffle && !_ymWaveMode && _ymQueue.Count > 1 && !IsNativeYandexPlaying)
            _ = PlayYandexQueueAsync(_ymQueue, Random.Shared.Next(_ymQueue.Count), waveMode: false, recordHistory: false);
    }

    private void CycleYandexRepeat()
    {
        _ymRepeat = _ymWaveMode
            ? (_ymRepeat == Windows.Media.MediaPlaybackAutoRepeatMode.Track
                ? Windows.Media.MediaPlaybackAutoRepeatMode.None
                : Windows.Media.MediaPlaybackAutoRepeatMode.Track)
            : _ymRepeat switch
            {
                Windows.Media.MediaPlaybackAutoRepeatMode.List => Windows.Media.MediaPlaybackAutoRepeatMode.Track,
                Windows.Media.MediaPlaybackAutoRepeatMode.Track => Windows.Media.MediaPlaybackAutoRepeatMode.None,
                _ => Windows.Media.MediaPlaybackAutoRepeatMode.List,
            };
        RefreshMusicExtras();
        ShowKeyPill(
            _ymRepeat == Windows.Media.MediaPlaybackAutoRepeatMode.Track ? "\uE8ED" : "\uE8EE",
            _ymRepeat switch
            {
                Windows.Media.MediaPlaybackAutoRepeatMode.List => L.T("Повтор: весь список"),
                Windows.Media.MediaPlaybackAutoRepeatMode.Track => L.T("Повтор: этот трек"),
                _ => L.T("Повтор выключен"),
            },
            L.T("Яндекс Музыка"), null, kind: "music");
    }

    private void UpdateYandexShuffleButton()
    {
        bool show = _yandexMusic.HasToken && !_ymWaveMode && _ymQueue.Count > 1;
        YandexShuffleBtn.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        YandexShuffleBtn.Opacity = _ymShuffle ? 1 : 0.55;
        if (_ymShuffle) YandexShuffleBtn.SetResourceReference(Button.ForegroundProperty, "Accent");
        else YandexShuffleBtn.SetResourceReference(Button.ForegroundProperty, "Fg");
        YandexShuffleBtn.ToolTip = _ymShuffle ? L.T("Случайный порядок включён") : L.T("Случайный порядок выключен");
    }

    private void OpenYandexWebFallback()
    {
        CancelYandexAuth();
        HideYandexPanel();
        _yandexForceWeb = true;
        ClearMusicResults();
        _musicLastUrl = "";
        _webLiked = null;
        _webRepeat = null;
        _webShuffle = null;
        _webVolume = null;
        var ym = MusicPlayers.ById("yandex");
        _ = OpenMusicSiteAsync(ym, MusicPlayers.AddressFor(ym, MusicQuery.Text.Trim()));
    }

    private void ShowYandexPanel(string? statusMsg = null)
    {
        MusicResults.Children.Clear();
        MusicResultsScroll.Visibility = Visibility.Collapsed;
        YandexPanel.Visibility = Visibility.Visible;
        RenderYandexMusicPanel(statusMsg);
    }

    private void RenderYandexMusicPanel(string? statusMsg = null, YandexMusicClient.DeviceCodeInfo? deviceCode = null)
    {
        bool signedIn = _yandexMusic.HasToken;

        YandexWaveBtn.Visibility = signedIn ? Visibility.Visible : Visibility.Collapsed;
        YandexLikesBtn.Visibility = signedIn ? Visibility.Visible : Visibility.Collapsed;
        YandexLogoutBtn.Visibility = signedIn ? Visibility.Visible : Visibility.Collapsed;
        YandexAccountText.Text = signedIn ? _ymAccountLabel : "";
        UpdateYandexShuffleButton();

        if (!string.IsNullOrWhiteSpace(statusMsg))
        {
            YandexStatusText.Text = statusMsg;
            YandexStatusText.Visibility = Visibility.Visible;
        }
        else
        {
            YandexStatusText.Text = "";
            YandexStatusText.Visibility = Visibility.Collapsed;
        }

        if (!signedIn)
        {
            YandexListScroll.Visibility = Visibility.Collapsed;
            YandexTrackList.Children.Clear();
            RenderYandexAuthHost(deviceCode);
            YandexAuthHost.Visibility = Visibility.Visible;
            RemeasureMusic();
            return;
        }

        YandexAuthHost.Visibility = Visibility.Collapsed;
        YandexAuthHost.Children.Clear();

        YandexTrackList.Children.Clear();
        if (_ymQueue.Count > 0)
        {
            RenderYandexTrackRows(_ymQueue, _ymWaveMode);
            YandexListScroll.Visibility = Visibility.Visible;
        }
        else
        {
            YandexListScroll.Visibility = Visibility.Collapsed;
            if (string.IsNullOrWhiteSpace(statusMsg))
            {
                YandexStatusText.Text = L.T("Нажмите «Моя волна», «Мне нравится» или найдите трек в поиске выше.");
                YandexStatusText.Visibility = Visibility.Visible;
            }
        }

        RemeasureMusic();
    }

    private void RenderYandexAuthHost(YandexMusicClient.DeviceCodeInfo? deviceCode)
    {
        YandexAuthHost.Children.Clear();

        var desc = new TextBlock
        {
            Text = L.T("Лёгкий нативный клиент без WebView2 (~5 МБ вместо 300+ МБ). Вход через код ya.ru/device — пароль не запрашивается и не хранится."),
            Style = (Style)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10),
        };
        YandexAuthHost.Children.Add(desc);

        if (deviceCode != null)
        {
            var codePanel = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            var codeBox = new TextBox
            {
                Text = deviceCode.UserCode,
                IsReadOnly = true,
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Padding = new Thickness(12, 5, 12, 5),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 8, 4),
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            codeBox.SetResourceReference(TextBox.ForegroundProperty, "Accent");
            codeBox.SetResourceReference(TextBox.BackgroundProperty, "TrackBg");
            codeBox.SetResourceReference(TextBox.BorderBrushProperty, "Accent");
            codePanel.Children.Add(codeBox);

            var copyBtn = new Button
            {
                Style = (Style)FindResource("ToolChip"),
                Content = L.T("Копировать"),
                Margin = new Thickness(0, 0, 6, 4),
                VerticalAlignment = VerticalAlignment.Center,
            };
            copyBtn.Click += (_, _) =>
            {
                try { Clipboard.SetText(deviceCode.UserCode); } catch { }
                copyBtn.Content = L.T("Скопировано");
            };
            codePanel.Children.Add(copyBtn);

            var openBtn = new Button
            {
                Style = (Style)FindResource("ToolChip"),
                Content = L.T("Открыть ya.ru/device"),
                Margin = new Thickness(0, 0, 6, 4),
                VerticalAlignment = VerticalAlignment.Center,
            };
            openBtn.Click += (_, _) => SafeShell.OpenUrl(deviceCode.VerificationUrl);
            codePanel.Children.Add(openBtn);

            var cancelBtn = new Button
            {
                Style = (Style)FindResource("GhostPill"),
                Content = L.T("Отмена"),
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(0, 0, 0, 4),
                VerticalAlignment = VerticalAlignment.Center,
            };
            cancelBtn.Click += (_, _) => { CancelYandexAuth(); RenderYandexMusicPanel(); };
            codePanel.Children.Add(cancelBtn);

            YandexAuthHost.Children.Add(codePanel);
            return;
        }

        var actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };

        var loginBtn = new Button
        {
            Style = (Style)FindResource("AccentPill"),
            Content = L.T("Войти по коду (ya.ru/device)"),
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(0, 0, 6, 4),
        };
        loginBtn.Click += (_, _) => _ = StartYandexDeviceLoginAsync();
        actions.Children.Add(loginBtn);

        var webBtn = new Button
        {
            Style = (Style)FindResource("ToolChip"),
            Content = L.T("Веб-версия (WebView2)"),
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(0, 0, 0, 4),
        };
        webBtn.Click += (_, _) => OpenYandexWebFallback();
        actions.Children.Add(webBtn);

        YandexAuthHost.Children.Add(actions);

        var tokenRow = new DockPanel();
        var pasteBtn = new Button
        {
            Style = (Style)FindResource("ToolChip"),
            Content = L.T("Вставить токен"),
            Padding = new Thickness(12, 5, 12, 5),
            Margin = new Thickness(8, 0, 0, 0),
        };
        DockPanel.SetDock(pasteBtn, Dock.Right);
        var tokenBox = new TextBox
        {
            Style = (Style)FindResource("SoftBox"),
            Height = 30,
            ToolTip = L.T("OAuth-токен Яндекс Музыки (шифруется локально через Windows DPAPI)"),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        pasteBtn.Click += (_, _) =>
        {
            var raw = tokenBox.Text.Trim();
            if (raw.Length == 0)
            {
                try { raw = (Clipboard.GetText() ?? "").Trim(); } catch { raw = ""; }
            }
            if (raw.Length < 10)
            {
                RenderYandexMusicPanel(L.T("Вставьте корректный OAuth-токен или войдите по коду."));
                return;
            }
            _ = SaveAndActivateYandexTokenAsync(raw);
        };
        tokenRow.Children.Add(pasteBtn);
        tokenRow.Children.Add(tokenBox);
        YandexAuthHost.Children.Add(tokenRow);
    }

    private async Task StartYandexDeviceLoginAsync()
    {
        CancelYandexAuth();
        var cts = new CancellationTokenSource();
        _ymAuthCts = cts;

        ShowYandexPanel(L.T("Запрашиваю код входа…"));

        var (info, err) = await _yandexMusic.StartDeviceAuthAsync(cts.Token);
        if (cts.IsCancellationRequested || _ymAuthCts != cts) return;
        if (info == null)
        {
            _ymAuthCts = null;
            cts.Dispose();
            RenderYandexMusicPanel(L.T("Не удалось получить код: ") + (err ?? "unknown"));
            return;
        }

        SafeShell.OpenUrl(info.VerificationUrl);
        RenderYandexMusicPanel(L.T("Введите этот код на открывшейся странице ya.ru/device — ожидание подтверждения…"), info);

        var (token, pollErr) = await _yandexMusic.PollDeviceTokenAsync(info, cts.Token);
        if (cts.IsCancellationRequested || _ymAuthCts != cts) return;
        _ymAuthCts = null;
        cts.Dispose();

        if (token == null)
        {
            RenderYandexMusicPanel(L.T("Вход не завершён: ") + (pollErr ?? "unknown"));
            return;
        }

        await SaveAndActivateYandexTokenAsync(token);
    }

    private async Task SaveAndActivateYandexTokenAsync(string token)
    {
        CancelYandexAuth();
        _settings.YandexMusicToken = token;
        _settings.Save();
        _yandexMusic.SetToken(token);
        _ymAccountLabel = "";
        _ymLikesLoaded = false;
        _ymLikedIds.Clear();

        var status = await _yandexMusic.GetAccountStatusAsync();
        if (status == null)
        {
            _settings.YandexMusicToken = "";
            _settings.Save();
            _yandexMusic.SetToken("");
            RenderYandexMusicPanel(L.T("Токен не подошёл или API недоступен. Попробуйте вход по коду или веб-версию."));
            return;
        }

        _ymAccountLabel = status.HasPlus ? $"{status.DisplayName} · Plus" : status.DisplayName;
        ShowToast("\uE8D6", L.T("Яндекс Музыка подключена"), _ymAccountLabel);
        await LoadYandexWaveAsync(autoPlay: false);
    }

    private void SignOutYandex()
    {
        CancelYandexAuth();
        _settings.YandexMusicToken = "";
        _settings.Save();
        _yandexMusic.SetToken("");
        _ymAccountLabel = "";
        _ymLikesLoaded = false;
        _ymLikedIds.Clear();
        _ymWavePlayedIds.Clear();
        _ymWavePlayedOrder.Clear();
        _ymLastWaveTrackId = null;
        _ymWaveBatchId = "";
        _ymWaveStartedSent = false;
        ClearYandexQueueState();
        if (_player.Open && !_player.Radio && _player.CurrentFile == null) _player.Close();
        RenderYandexMusicPanel(L.T("Вы вышли из Яндекс Музыки."));
    }

    private async Task LoadYandexAccountIfNeededAsync()
    {
        if (!_yandexMusic.HasToken || _ymAccountLabel.Length > 0) return;
        var status = await _yandexMusic.GetAccountStatusAsync();
        if (status != null)
            _ymAccountLabel = status.HasPlus ? $"{status.DisplayName} · Plus" : status.DisplayName;
    }

    private async Task<List<YandexMusicClient.YmTrack>> FetchFreshWaveTracksAsync(string? queueId)
    {
        var batch = await _yandexMusic.GetWaveBatchAsync(queueId);
        if (!string.IsNullOrEmpty(batch.BatchId)) _ymWaveBatchId = batch.BatchId;
        var fresh = batch.Tracks.Where(t => !_ymWavePlayedIds.Contains(t.Id)).ToList();
        if (fresh.Count > 0) return fresh;

        // If the backend returned only tracks we already heard, retry once with the last returned track as queue cursor.
        var cursor = batch.Tracks.Count > 0 ? batch.Tracks[^1].Id : queueId;
        if (!string.IsNullOrEmpty(cursor))
        {
            var retry = await _yandexMusic.GetWaveBatchAsync(cursor);
            if (!string.IsNullOrEmpty(retry.BatchId)) _ymWaveBatchId = retry.BatchId;
            fresh = retry.Tracks.Where(t => !_ymWavePlayedIds.Contains(t.Id)).ToList();
            if (fresh.Count > 0) return fresh;
            return retry.Tracks;
        }
        return batch.Tracks;
    }

    private async Task LoadYandexWaveAsync(bool autoPlay)
    {
        int search = ++_musicSearch;
        if (_ymWaveMode) SendWaveEndFeedback(naturalEnd: false);
        ShowYandexPanel(L.T("Загружаю Мою волну…"));
        await LoadYandexAccountIfNeededAsync();

        var tracks = await FetchFreshWaveTracksAsync(_ymLastWaveTrackId);
        if (search != _musicSearch) return;
        if (tracks.Count == 0)
        {
            RenderYandexMusicPanel(L.T("Не удалось загрузить Мою волну. Проверьте соединение или откройте веб-версию."));
            return;
        }

        _ymQueue = tracks;
        _ymWaveMode = true;
        _ymWaveStartedSent = false;
        _ymHistory.Clear();
        _ymShuffleVisited.Clear();
        _ymVisibleCount = YandexPageSize;
        _ymQueueIndex = autoPlay ? 0 : -1;
        RenderYandexMusicPanel(null);
        if (autoPlay) await PlayYandexQueueAsync(tracks, 0, waveMode: true, recordHistory: false);
    }

    private async Task LoadYandexLikesAsync()
    {
        int search = ++_musicSearch;
        ShowYandexPanel(L.T("Загружаю «Мне нравится»…"));
        await LoadYandexAccountIfNeededAsync();
        var tracks = await _yandexMusic.GetLikedTracksAsync(
            onProgress: (loaded, total) => Dispatcher.BeginInvoke(() =>
            {
                if (search != _musicSearch) return;
                YandexStatusText.Text = L.F("Загружаю «Мне нравится»… {0} / {1}", loaded, total);
                YandexStatusText.Visibility = Visibility.Visible;
            }));
        if (search != _musicSearch) return;
        if (tracks.Count == 0)
        {
            RenderYandexMusicPanel(L.T("Список «Мне нравится» пуст или недоступен."));
            return;
        }
        _ymLikedIds.Clear();
        foreach (var t in tracks) _ymLikedIds.Add(t.Id);
        _ymLikesLoaded = true;
        _ymQueue = tracks;
        _ymWaveMode = false;
        _ymHistory.Clear();
        _ymShuffleVisited.Clear();
        _ymVisibleCount = YandexPageSize;
        _ymQueueIndex = -1;
        RenderYandexMusicPanel(tracks.Count > YandexPageSize
            ? L.F("Загружено {0} треков (случайный порядок работает по всему списку)", tracks.Count)
            : null);
    }

    private async Task SearchYandexNativeAsync(string query)
    {
        ShowMusicPart();
        if (!_yandexMusic.HasToken)
        {
            ShowYandexPanel(L.T("Сначала войдите в Яндекс Музыку (кнопка ниже)."));
            return;
        }
        if (string.IsNullOrWhiteSpace(query))
        {
            await LoadYandexWaveAsync(autoPlay: false);
            return;
        }
        int search = _musicSearch;
        ShowYandexPanel(L.T("Ищу треки…"));
        var tracks = await _yandexMusic.SearchTracksAsync(query);
        if (search != _musicSearch) return;
        if (tracks.Count == 0)
        {
            _ymQueue.Clear();
            _ymQueueIndex = -1;
            RenderYandexMusicPanel(L.T("Ничего не найдено"));
            return;
        }
        _ymQueue = tracks;
        _ymWaveMode = false;
        _ymHistory.Clear();
        _ymShuffleVisited.Clear();
        _ymVisibleCount = YandexPageSize;
        _ymQueueIndex = -1;
        RenderYandexMusicPanel(null);
    }

    /// <summary>Renders track rows identically to LFI's native lists (GhostPill + IconFont + ellipsis + right-docked duration &amp; heart).</summary>
    private void RenderYandexTrackRows(List<YandexMusicClient.YmTrack> tracks, bool waveMode)
    {
        var iconFont = (FontFamily)FindResource("IconFont");
        var ghostStyle = (Style)FindResource("GhostPill");
        var iconBtnStyle = (Style)FindResource("IconButton");

        int limit = Math.Min(tracks.Count, _ymVisibleCount);
        for (int i = 0; i < limit; i++)
        {
            var t = tracks[i];
            int at = i;
            bool isCurrent = at == _ymQueueIndex && IsNativeYandexPlaying;
            bool liked = t.Liked || (_ymLikesLoaded && _ymLikedIds.Contains(t.Id));

            var heart = new Button
            {
                Style = iconBtnStyle,
                Content = liked ? "\uEB52" : "\uEB51",
                FontSize = 12,
                Width = 28,
                Height = 28,
                Opacity = liked ? 1 : 0.65,
            };
            if (liked) heart.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x5C, 0x8A));
            heart.Click += async (_, _) =>
            {
                bool nowLike = !_ymLikedIds.Contains(t.Id);
                bool ok = await _yandexMusic.SetLikeAsync(t.Id, nowLike);
                if (!ok) return;
                if (nowLike) _ymLikedIds.Add(t.Id); else _ymLikedIds.Remove(t.Id);
                heart.Content = nowLike ? "\uEB52" : "\uEB51";
                heart.Opacity = nowLike ? 1 : 0.65;
                if (nowLike) heart.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x5C, 0x8A));
                else heart.SetResourceReference(Button.ForegroundProperty, "Fg");
                if (nowLike) Character.Emote(Views.Emotion.Love);
                RefreshMusicExtras();
            };

            var line = new Grid();
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var sign = new TextBlock
            {
                Text = isCurrent ? "\uE768" : "\uE8D6",
                FontFamily = iconFont,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
            };
            sign.SetResourceReference(TextBlock.ForegroundProperty, isCurrent ? "Accent" : "Fg3");

            var name = new TextBlock
            {
                Text = t.Display,
                FontSize = 12.5,
                FontWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            name.SetResourceReference(TextBlock.ForegroundProperty, isCurrent ? "Accent" : "Fg");

            var dur = new TextBlock
            {
                Text = t.DurationMs > 0 ? TimeSpan.FromMilliseconds(t.DurationMs).ToString(@"m\:ss") : "",
                FontSize = 11,
                Margin = new Thickness(10, 0, 2, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            dur.SetResourceReference(TextBlock.ForegroundProperty, "Fg3");

            Grid.SetColumn(name, 1);
            Grid.SetColumn(dur, 2);
            line.Children.Add(sign);
            line.Children.Add(name);
            line.Children.Add(dur);

            var b = new Button
            {
                Style = ghostStyle,
                Padding = new Thickness(8, 5, 8, 5),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = line,
            };
            b.Click += (_, _) => _ = PlayYandexQueueAsync(tracks, at, waveMode, recordHistory: true);

            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            DockPanel.SetDock(heart, Dock.Right);
            row.Children.Add(heart);
            row.Children.Add(b);
            YandexTrackList.Children.Add(row);
        }

        if (tracks.Count > limit)
        {
            var moreBtn = new Button
            {
                Style = ghostStyle,
                Content = L.F("Показать ещё ({0} / {1})", limit, tracks.Count),
                FontSize = 12,
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 4, 0, 2),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            moreBtn.Click += (_, _) =>
            {
                _ymVisibleCount += YandexPageSize;
                RenderYandexMusicPanel(null);
            };
            YandexTrackList.Children.Add(moreBtn);
        }
    }

    private async Task PlayYandexQueueAsync(List<YandexMusicClient.YmTrack> queue, int index, bool waveMode, bool recordHistory = false)
    {
        if (index < 0 || index >= queue.Count) return;
        if (recordHistory && _ymQueueIndex >= 0 && _ymQueueIndex != index && ReferenceEquals(_ymQueue, queue))
        {
            _ymHistory.Add(_ymQueueIndex);
            if (_ymHistory.Count > 100) _ymHistory.RemoveAt(0);
        }

        _ymQueue = queue;
        _ymQueueIndex = index;
        _ymWaveMode = waveMode;
        if (!waveMode) _ymShuffleVisited.Add(index);
        var track = queue[index];

        var url = await _yandexMusic.ResolveStreamUrlAsync(track.Id);
        if (string.IsNullOrEmpty(url))
        {
            Log.Write($"yandex native: failed to resolve stream URL for {track.Id}");
            ShowToast("\uE783", L.T("Не удалось включить трек"), track.Display);
            if (_ymQueueIndex == index && index + 1 < _ymQueue.Count)
                _ = PlayYandexQueueAsync(_ymQueue, index + 1, _ymWaveMode, recordHistory: false);
            return;
        }

        PlayOwn(() => _player.PlayStream(
            url,
            track.Title,
            track.Artist,
            track.CoverUrl,
            onEnded: () => _ = Dispatcher.BeginInvoke(() => PlayNextYandexTrack(naturalEnd: true))));

        _ymTrackStartedAt = DateTimeOffset.UtcNow;
        if (waveMode)
        {
            RememberWaveTrack(track.Id);
            if (!_ymWaveStartedSent)
            {
                _ymWaveStartedSent = true;
                _ = _yandexMusic.SendWaveFeedbackAsync("radioStarted", _ymWaveBatchId);
            }
            _ = _yandexMusic.SendWaveFeedbackAsync("trackStarted", _ymWaveBatchId, track.Id, track.AlbumId, 0);

            // Proactively prefetch next unseen tracks near end of current wave batch.
            if (_ymQueueIndex >= _ymQueue.Count - 2)
                _ = PrefetchWaveTracksAsync();
        }

        if (YandexPanel.Visibility == Visibility.Visible)
            RenderYandexMusicPanel(null);
        RefreshMusicExtras();
    }

    private async Task PrefetchWaveTracksAsync()
    {
        if (_ymLoadingQueue || !_ymWaveMode || !_yandexMusic.HasToken) return;
        _ymLoadingQueue = true;
        try
        {
            var cursor = _ymQueue.Count > 0 ? _ymQueue[^1].Id : _ymLastWaveTrackId;
            var more = await FetchFreshWaveTracksAsync(cursor);
            if (!_ymWaveMode || more.Count == 0) return;

            var existingIds = _ymQueue.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
            var added = more.Where(t => !existingIds.Contains(t.Id)).ToList();
            if (added.Count == 0) return;

            _ymQueue.AddRange(added);
            if (YandexPanel.Visibility == Visibility.Visible)
                RenderYandexMusicPanel(null);
        }
        finally
        {
            _ymLoadingQueue = false;
        }
    }

    private int PickNextShuffleIndex()
    {
        if (_ymQueue.Count <= 1) return 0;
        var candidates = Enumerable.Range(0, _ymQueue.Count)
            .Where(i => i != _ymQueueIndex && !_ymShuffleVisited.Contains(i))
            .ToList();
        if (candidates.Count == 0)
        {
            _ymShuffleVisited.Clear();
            if (_ymQueueIndex >= 0) _ymShuffleVisited.Add(_ymQueueIndex);
            candidates = Enumerable.Range(0, _ymQueue.Count)
                .Where(i => i != _ymQueueIndex)
                .ToList();
        }
        return candidates[Random.Shared.Next(candidates.Count)];
    }

    private void PlayNextYandexTrack(bool naturalEnd)
    {
        if (_ymQueue.Count == 0) return;

        if (naturalEnd && _ymRepeat == Windows.Media.MediaPlaybackAutoRepeatMode.Track)
        {
            _ = PlayYandexQueueAsync(_ymQueue, _ymQueueIndex, _ymWaveMode, recordHistory: false);
            return;
        }

        if (_ymWaveMode)
        {
            SendWaveEndFeedback(naturalEnd);
            int nextWave = _ymQueueIndex + 1;
            if (nextWave < _ymQueue.Count)
            {
                _ = PlayYandexQueueAsync(_ymQueue, nextWave, waveMode: true, recordHistory: true);
                return;
            }
            if (_yandexMusic.HasToken)
            {
                _ = ExtendAndPlayYandexWaveAsync();
                return;
            }
        }

        if (_ymShuffle && _ymQueue.Count > 1)
        {
            int nextRand = PickNextShuffleIndex();
            _ = PlayYandexQueueAsync(_ymQueue, nextRand, waveMode: false, recordHistory: true);
            return;
        }

        int next = _ymQueueIndex + 1;
        if (next < _ymQueue.Count)
        {
            _ = PlayYandexQueueAsync(_ymQueue, next, waveMode: false, recordHistory: true);
            return;
        }
        if (naturalEnd && _ymRepeat == Windows.Media.MediaPlaybackAutoRepeatMode.None)
            return;
        _ = PlayYandexQueueAsync(_ymQueue, 0, waveMode: false, recordHistory: true);
    }

    private async Task ExtendAndPlayYandexWaveAsync()
    {
        if (_ymLoadingQueue) return;
        _ymLoadingQueue = true;
        try
        {
            var cursor = _ymQueue.Count > 0 ? _ymQueue[^1].Id : _ymLastWaveTrackId;
            var more = await FetchFreshWaveTracksAsync(cursor);
            if (more.Count > 0)
            {
                _ymQueue = more;
                _ymHistory.Clear();
                await PlayYandexQueueAsync(more, 0, waveMode: true, recordHistory: false);
            }
        }
        finally
        {
            _ymLoadingQueue = false;
        }
    }

    private bool TryYandexNextTrack()
    {
        if (!IsNativeYandexPlaying) return false;
        PlayNextYandexTrack(naturalEnd: false);
        return true;
    }

    private bool TryYandexPrevTrack()
    {
        if (!IsNativeYandexPlaying) return false;
        if (_ymWaveMode) SendWaveEndFeedback(naturalEnd: false);
        if (_ymHistory.Count > 0)
        {
            int prev = _ymHistory[^1];
            _ymHistory.RemoveAt(_ymHistory.Count - 1);
            if (prev >= 0 && prev < _ymQueue.Count)
            {
                _ = PlayYandexQueueAsync(_ymQueue, prev, _ymWaveMode, recordHistory: false);
                return true;
            }
        }
        int fallback = _ymQueueIndex > 0 ? _ymQueueIndex - 1 : _ymQueue.Count - 1;
        _ = PlayYandexQueueAsync(_ymQueue, fallback, _ymWaveMode, recordHistory: false);
        return true;
    }

    private async Task<bool> TryYandexLikeCurrentAsync()
    {
        if (!IsNativeYandexPlaying) return false;
        var track = _ymQueue[_ymQueueIndex];
        bool nowLike = !_ymLikedIds.Contains(track.Id);
        bool ok = await _yandexMusic.SetLikeAsync(track.Id, nowLike);
        if (ok)
        {
            if (nowLike) { _ymLikedIds.Add(track.Id); Character.Emote(Views.Emotion.Love); }
            else _ymLikedIds.Remove(track.Id);
            if (YandexPanel.Visibility == Visibility.Visible)
                RenderYandexMusicPanel(null);
            RefreshMusicExtras();
        }
        return ok;
    }
}
