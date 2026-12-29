using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Music page extras: a wave that moves with the sound, repeat (for players that allow it through
/// Windows media controls) and a heart that keeps the tracks you like in Atoll's own favourites.
/// </summary>
public partial class MainWindow
{
    private double _wavePhase, _waveAmp;

    internal void RefreshMusicWaveVisibility()
    {
        bool show = _settings.MusicPlayerWave;
        MusicWave.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) MusicWave.Data = null;
    }

    /// <summary>Called ~30 times a second while the music page is open.</summary>
    private void UpdateMusicWave(double dt)
    {
        if (!_settings.MusicPlayerWave)
        {
            if (MusicWave.Visibility != Visibility.Collapsed)
                RefreshMusicWaveVisibility();
            return;
        }
        double w = MusicWave.ActualWidth, h = MusicWave.Height;
        if (w < 10 || double.IsNaN(h)) return;
        bool playing = _lastMedia?.IsPlaying == true;
        // with the sound followed, the wave swells on each beat of the bass; else with the loudness
        double peak = !playing ? 0 : _beatBass is { } bass ? 0.15 + 0.85 * bass
                    : Math.Min(1, (_demoMedia != null ? 0.35 + 0.25 * Math.Sin(_wavePhase * 1.7) : _audio.Peak) * 1.4);
        _waveAmp += ((playing ? 2 + peak * 9 : 0.6) - _waveAmp) * Math.Min(1, dt * 8);
        _wavePhase += dt * (playing ? 3.2 + peak * 5 : 0.8);

        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            double mid = h / 2;
            for (double x = 0; x <= w; x += 4)
            {
                double t = x / w;
                double edge = Math.Sin(t * Math.PI);                 // calm at both ends
                double y = mid + edge * _waveAmp * (Math.Sin(t * 13 + _wavePhase) * 0.65 + Math.Sin(t * 29 - _wavePhase * 1.4) * 0.35);
                if (x == 0) c.BeginFigure(new Point(x, y), false, false);
                else c.LineTo(new Point(x, y), true, true);
            }
        }
        g.Freeze();
        MusicWave.Data = g;
    }

    /// <summary>Repeat, shuffle, and heart follow the current track and active player.</summary>
    private void RefreshMusicExtras()
    {
        var m = _lastMedia;
        bool hasTrack = m != null && (m.Title.Length > 0 || m.Artist.Length > 0);
        bool webActive = _demoMedia == null && EmbeddedMusicControlsActive;

        bool canWebRepeat = webActive && _webRepeat != null;
        bool ymActive = _demoMedia == null && IsNativeYandexPlaying;
        bool canYmRepeat = ymActive && CanNativeYandexRepeat;
        bool nativeRepeat = _demoMedia == null && _media.CanRepeat;
        var repeat = _demoMedia != null ? Windows.Media.MediaPlaybackAutoRepeatMode.List
                   : canWebRepeat ? _webRepeat
                   : canYmRepeat ? _ymRepeat
                   : nativeRepeat ? _media.Repeat
                   : _ownRepeatKey != null ? Windows.Media.MediaPlaybackAutoRepeatMode.Track : Windows.Media.MediaPlaybackAutoRepeatMode.None;
        bool repeatOn = repeat is Windows.Media.MediaPlaybackAutoRepeatMode.List or Windows.Media.MediaPlaybackAutoRepeatMode.Track;
        RepeatButton.Visibility = hasTrack ? Visibility.Visible : Visibility.Hidden;
        RepeatButton.Content = repeat == Windows.Media.MediaPlaybackAutoRepeatMode.Track ? "" : "";
        RepeatButton.Opacity = repeatOn ? 1 : 0.45;
        RepeatButton.Foreground = repeatOn ? (Brush)FindResource("Accent") : (Brush)FindResource("Fg");
        RepeatButton.ToolTip = repeat switch
        {
            Windows.Media.MediaPlaybackAutoRepeatMode.List => L.T("Повтор: весь список"),
            Windows.Media.MediaPlaybackAutoRepeatMode.Track => L.T("Повтор: этот трек"),
            _ => L.T("Повтор выключен"),
        };

        bool canWebShuffle = webActive && _webShuffle != null;
        bool canYmShuffle = ymActive && CanNativeYandexShuffle;
        bool canShuffle = _demoMedia != null || canWebShuffle || canYmShuffle || _media.CanShuffle;
        bool shuffleOn = _demoMedia == null && (canWebShuffle ? _webShuffle == true : canYmShuffle ? _ymShuffle : _media.Shuffle == true);
        ShuffleButton.Visibility = hasTrack ? Visibility.Visible : Visibility.Hidden;
        ShuffleButton.Opacity = shuffleOn ? 1 : canShuffle ? 0.50 : 0.24;
        ShuffleButton.Foreground = shuffleOn ? (Brush)FindResource("Accent") : (Brush)FindResource("Fg");
        ShuffleButton.ToolTip = shuffleOn
            ? L.T("Случайный порядок включён")
            : canShuffle
                ? L.T("Случайный порядок выключен")
                : L.T("Случайный порядок недоступен для этого внешнего плеера");

        bool canWebLike = webActive && _webLiked != null;
        bool siteLiked = webActive && _webLiked == true;
        bool localLiked = hasTrack && _settings.LikedTracks.Contains(LikeKey(m!));

        if (webActive && hasTrack)
        {
            LocalLikeButton.Visibility = Visibility.Visible;
            LocalLikeButton.Content = localLiked ? "" : "";
            LocalLikeButton.Opacity = localLiked ? 1 : 0.85;
            LocalLikeButton.Foreground = new SolidColorBrush(localLiked
                ? Color.FromRgb(0x2D, 0xD4, 0xBF)
                : Color.FromRgb(0x5E, 0xEA, 0xD4));
            LocalLikeButton.ToolTip = localLiked ? L.T("Убрать из избранного LFI") : L.T("В избранное LFI");
        }
        else
        {
            LocalLikeButton.Visibility = Visibility.Collapsed;
        }

        bool ymLiked = ymActive && _ymLikedIds.Contains(_ymQueue[_ymQueueIndex].Id);
        bool liked = hasTrack && (webActive ? siteLiked : ymActive ? ymLiked : localLiked);
        LikeButton.Visibility = hasTrack ? Visibility.Visible : Visibility.Hidden;
        LikeButton.Content = liked ? "" : "";
        LikeButton.Opacity = webActive && !canWebLike ? 0.24 : 1;
        LikeButton.Foreground = liked ? new SolidColorBrush(Color.FromRgb(0xFF, 0x5C, 0x8A)) : (Brush)FindResource("Fg");
        LikeButton.ToolTip = webActive
            ? (liked ? L.T("Убрать лайк на сайте") : L.T("Нравится на сайте"))
            : ymActive
                ? (liked ? L.T("Убрать лайк в Яндекс Музыке") : L.T("Нравится в Яндекс Музыке"))
                : (liked ? L.T("Убрать из избранного") : L.T("В избранное"));
    }

    private static string LikeKey(MediaSnapshot m) => m.Artist.Length > 0 ? $"{m.Artist} — {m.Title}" : m.Title;

    // ---------------------------------------------------------------- Atoll's own "repeat this track"

    private string? _ownRepeatKey;           // the track being repeated, when the player can't do it itself
    private DateTime _ownRepeatActionAt;

    private async void Shuffle_Click(object sender, RoutedEventArgs e)
    {
        Kick(1.5);
        if (_demoMedia == null && EmbeddedMusicControlsActive)
        {
            if (await InvokeWebMusicActionAsync("toggleShuffle")) return;
        }
        if (_demoMedia == null && CanNativeYandexShuffle)
        {
            ToggleYandexShuffle();
            return;
        }
        if (_demoMedia == null && _media.CanShuffle)
        {
            await _media.ToggleShuffle();
            return;
        }
        ShowKeyPill("\uE8B1", L.T("Случайный порядок недоступен"), _lastMedia?.SourceApp, null, kind: "music");
    }

    private bool SupportsOwnHardRepeat()
    {
        if (EmbeddedMusicControlsActive) return false;
        var m = _lastMedia;
        if (m == null) return false;
        if (m.SourceApp.Contains("Яндекс Музыка", StringComparison.OrdinalIgnoreCase)
            || m.SourceApp.Contains("Yandex Music", StringComparison.OrdinalIgnoreCase)) return false;
        return MusicSources.Find(m.AppId, m.SourceApp)?.Name != "Яндекс Музыка";
    }

    private async void Repeat_Click(object sender, RoutedEventArgs e)
    {
        Kick(1.5);
        if (_demoMedia == null && EmbeddedMusicControlsActive)
        {
            if (await InvokeWebMusicActionAsync("cycleRepeat")) return;
            ShowKeyPill("\uE8EE", L.T("Повтор недоступен на этой странице"), _lastMedia?.SourceApp, null, kind: "music");
            return;
        }
        if (_demoMedia == null && CanNativeYandexRepeat)
        {
            CycleYandexRepeat();
            return;
        }
        if (_demoMedia == null && _media.CanRepeat) { _ = _media.CycleRepeat(); return; }
        var m = _lastMedia;
        if (m == null) return;
        if (!SupportsOwnHardRepeat())
        {
            ShowKeyPill("\uE8EE", L.T("Повтор недоступен на этой странице"), m.SourceApp, null, kind: "music");
            return;
        }
        _ownRepeatKey = _ownRepeatKey == null ? LikeKey(m) : null;
        ShowToast(_ownRepeatKey != null ? "" : "", _ownRepeatKey != null ? L.T("Повтор: этот трек") : L.T("Повтор выключен"), _ownRepeatKey);
        RefreshMusicExtras();
    }

    /// <summary>~4 times a second: keep the repeated track playing.</summary>
    private void KeepRepeating()
    {
        var key = _ownRepeatKey;
        var m = _lastMedia;
        if (key == null || m == null || _demoMedia != null || !SupportsOwnHardRepeat())
        {
            if (_ownRepeatKey != null && !SupportsOwnHardRepeat()) _ownRepeatKey = null;
            return;
        }
        if (DateTime.Now - _ownRepeatActionAt < TimeSpan.FromSeconds(2.5)) return;
        if (LikeKey(m) == key)
        {
            // just before the end: back to the start
            if (m.IsPlaying && m.Duration > TimeSpan.FromSeconds(5) && m.Duration - m.CurrentPosition < TimeSpan.FromSeconds(1.2))
            {
                _ownRepeatActionAt = DateTime.Now;
                _ = _media.Seek(TimeSpan.Zero);
            }
        }
        else if (m.IsPlaying && m.CurrentPosition < TimeSpan.FromSeconds(4))
        {
            // the player moved on anyway (it doesn't allow jumping back): one step back
            _ownRepeatActionAt = DateTime.Now;
            _ = _media.Previous();
        }
        else _ownRepeatKey = null;   // the user picked something else: repeat ends
    }

    private async void Like_Click(object sender, RoutedEventArgs e)
    {
        var m = _lastMedia;
        if (m == null) return;
        if (_demoMedia == null && IsNativeYandexPlaying)
        {
            if (await TryYandexLikeCurrentAsync()) return;
        }
        if (_demoMedia == null && EmbeddedMusicControlsActive)
        {
            if (await InvokeWebMusicActionAsync("toggleLike"))
            {
                if (_webLiked != true) Character.Emote(Views.Emotion.Love);
                return;
            }
            ShowKeyPill("\uEB51", L.T("Лайк недоступен на этой странице"), _lastMedia?.SourceApp, null, kind: "music");
            return;
        }
        ToggleLocalFavorite(m, explicitSourceName: null, Color.FromRgb(0xFF, 0x5C, 0x8A));
    }

    private void LocalLike_Click(object sender, RoutedEventArgs e)
    {
        var m = _lastMedia;
        if (m == null) return;
        ToggleLocalFavorite(m, explicitSourceName: _musicSite?.Name, Color.FromRgb(0x2D, 0xD4, 0xBF));
    }

    private void ToggleLocalFavorite(MediaSnapshot m, string? explicitSourceName, Color accentColor)
    {
        var key = LikeKey(m);
        if (_settings.LikedTracks.Remove(key))
        {
            _settings.LikedFrom.Remove(key);
            _settings.LikedPaths.Remove(key);
            _settings.LikedLinks.Remove(key);
            _settings.LikedHere.Remove(key);
            ShowToast("", L.T("Убрано из избранного"), key);
        }
        else
        {
            _settings.LikedTracks.Insert(0, key);
            if (!string.IsNullOrWhiteSpace(m.FilePath))
                _settings.LikedPaths[key] = m.FilePath;
            // where it plays, to open it there again (embedded LFI site, AIMP/local file, app id, or browser tab title)
            string? sourceName;
            if (!string.IsNullOrWhiteSpace(explicitSourceName))
                sourceName = explicitSourceName;
            else if (m.AppId == AimpRemote.AppId || m.SourceApp.Equals("AIMP", StringComparison.OrdinalIgnoreCase))
                sourceName = "AIMP";
            else if (MediaService.IsOwn(m.AppId) && !_player.Radio && !string.IsNullOrWhiteSpace(m.FilePath))
                sourceName = "Свои файлы";
            else
                sourceName = (MusicSources.Find(m.AppId) ?? MusicSources.Named(m.SourceApp) ?? MusicSources.Find("", m.SourceApp)
                   ?? (PlaybackClock.SourceLeadMs(m.AppId) > 0 ? MusicSources.Find("", MusicSources.BrowserTitleWith(m.Title)) : null))?.Name;
            if (!string.IsNullOrWhiteSpace(sourceName)) _settings.LikedFrom[key] = sourceName;
            if (MediaService.IsOwnWeb(m.AppId))
            {
                var direct = TrackLinks.TrackPage(_musicWeb?.CoreWebView2?.Source) ?? TrackLinks.TrackPage(_webTrackUrl);
                if (direct != null)
                {
                    _settings.LikedLinks[key] = direct;
                    _settings.LikedHere.Add(key);
                }
                else if (TrackLinks.CanFind(sourceName))
                {
                    _ = FindLikedLinkAsync(key, sourceName!, $"{m.Artist} {m.Title}");
                }
            }
            else if (string.IsNullOrWhiteSpace(m.FilePath) && TrackLinks.CanFind(sourceName))
            {
                _ = FindLikedLinkAsync(key, sourceName!, $"{m.Artist} {m.Title}");
            }
            if (_settings.LikedTracks.Count > 500)
            {
                var last = _settings.LikedTracks[^1];
                _settings.LikedFrom.Remove(last);
                _settings.LikedPaths.Remove(last);
                _settings.LikedLinks.Remove(last);
                _settings.LikedHere.Remove(last);
                _settings.LikedTracks.RemoveAt(_settings.LikedTracks.Count - 1);
            }
            ShowToast("", L.T("Добавлено в избранное"), key, null, new SolidColorBrush(accentColor));
            Character.Emote(Views.Emotion.Love);
        }
        _settings.Save();
        RefreshMusicExtras();
        if (LikedPanel.Visibility == Visibility.Visible) BuildLikedList();
    }

    private void LikedToggle_Click(object sender, RoutedEventArgs e)
    {
        bool show = LikedPanel.Visibility != Visibility.Visible;
        LikedPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        LyricsPanel.Opacity = LyricsEmpty.Opacity = show ? 0 : 1;
        if (show) BuildLikedList();
    }

    private async Task<string?> FindLikedLinkAsync(string key, string service, string query)
    {
        var link = await TrackLinks.FindAsync(service, query);
        if (link == null || !_settings.LikedTracks.Contains(key)) return null;
        _settings.LikedLinks[key] = link;
        _settings.Save();
        return link;
    }

    /// <summary>
    /// A liked track at a click: its own page, so it starts playing — in the island's player if it played there,
    /// else where the service opens (its app, or the browser). Found now for tracks liked before pages were kept.
    /// Without a page (Spotify, Yandex Music, VK…): the search in that service, or "Artist — Title" copied.
    /// </summary>
    private async Task PlayLikedAsync(string key)
    {
        var source = MusicSources.Named(_settings.LikedFrom.GetValueOrDefault(key));
        var link = _settings.LikedLinks.GetValueOrDefault(key);
        if (link == null && TrackLinks.CanFind(source?.Name))
        {
            ShowToast("\uE721", L.T("Ищу трек…"), key);
            link = await FindLikedLinkAsync(key, source!.Name, key);
        }
        if (link != null && SafeShell.IsWebUrl(link, out var uri))
        {
            var site = MusicPlayers.All.FirstOrDefault(p => p.IsSite && uri!.Host.EndsWith(new Uri(p.Home).Host.Replace("www.", ""), StringComparison.OrdinalIgnoreCase));
            if (_settings.LikedHere.Contains(key) && site != null)
            {
                TabMusic.IsChecked = true;
                await OpenMusicSiteAsync(site, link);
            }
            else SafeShell.OpenUrl(link);
            ShowToast("\uE768", L.T("Включаю"), key);
            return;
        }
        if (source != null && MusicSources.Open(source, key)) { ShowToast("\uE8D6", L.F("Открываю в {0}", source.Name), key); return; }
        try { Clipboard.SetText(key); ShowToast("", L.T("Скопировано"), key); } catch (Exception ex) { Log.Write("liked: copy: " + ex.GetType().Name + ": " + ex.Message); }
    }

    /// <summary>Liked tracks; a click plays the track (see <see cref="PlayLikedAsync"/>).</summary>
    private void BuildLikedList()
    {
        LikedList.Children.Clear();
        if (_settings.LikedTracks.Count == 0)
        {
            LikedList.Children.Add(new TextBlock { Text = L.T("Нажмите ♥ под треком, и он появится здесь"), Style = (Style)FindResource("Muted"), TextWrapping = TextWrapping.Wrap });
            return;
        }
        foreach (var t in _settings.LikedTracks.Take(100))
        {
            var fromName = _settings.LikedFrom.GetValueOrDefault(t);
            var savedPath = _settings.LikedPaths.GetValueOrDefault(t);
            var savedLink = _settings.LikedLinks.GetValueOrDefault(t);
            bool hasFile = !string.IsNullOrWhiteSpace(savedPath) && File.Exists(savedPath);
            var source = MusicSources.Named(fromName);
            var internalSite = MusicPlayers.ByName(fromName) ?? (source != null ? MusicPlayers.ByName(source.Name) : null);
            bool openInLfi = internalSite is { IsSite: true };
            var b = new Button
            {
                Style = (Style)FindResource("GhostPill"), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 0, 4),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Content = new TextBlock { Text = t, TextTrimming = TextTrimming.CharacterEllipsis },
                ToolTip = openInLfi
                    ? L.F("Открыть в {0}", L.T(internalSite!.Name))
                    : hasFile || fromName is "AIMP" or "Свои файлы"
                        ? (fromName == "AIMP" ? L.T("Запустить в AIMP") : L.T("Воспроизвести файл"))
                        : !string.IsNullOrWhiteSpace(savedLink)
                            ? L.T("Включить")
                            : source != null ? L.F("Открыть в {0}", L.T(source.Name)) : L.T("Найти или скопировать трек"),
            };
            var text = t;
            b.Click += async (_, _) =>
            {
                if (openInLfi)
                {
                    await OpenFavoriteInInternalPlayerAsync(internalSite!, text, savedLink);
                    return;
                }
                if (hasFile)
                {
                    await PlayLocalFavoriteAsync(text, savedPath!, fromName);
                    return;
                }
                if (!string.IsNullOrWhiteSpace(savedLink) && SafeShell.IsWebUrl(savedLink, out _))
                {
                    SafeShell.OpenUrl(savedLink);
                    ShowToast("\uE768", L.T("Включаю"), text);
                    return;
                }
                if (source != null && MusicSources.Open(source, text)) { ShowToast("\uE8D6", L.F("Открываю в {0}", L.T(source.Name)), text); return; }

                await TryResolveAndPlayLocalFavoriteAsync(text, fromName);
            };
            LikedList.Children.Add(b);
        }
    }

    private async Task PlayLocalFavoriteAsync(string trackText, string filePath, string? fromName)
    {
        if (fromName != "Свои файлы")
        {
            if (await _media.TryPlayExistingInAimpAsync(filePath))
            {
                _media.FocusAimp();
                ShowToast("\uE8D6", L.T("Открываю в AIMP"), trackText);
                return;
            }
            if (MusicPlayers.LaunchInAimp(filePath))
            {
                _media.FocusAimp();
                ShowToast("\uE8D6", L.T("Открываю в AIMP"), trackText);
                return;
            }
        }
        PlayOwn(() => _player.PlayFiles([filePath], 0));
        ShowToast("\uE8D6", L.T("Включаю в LeFleur Island"), trackText);
    }

    private async Task TryResolveAndPlayLocalFavoriteAsync(string trackText, string? fromName)
    {
        string? currentDir = !string.IsNullOrWhiteSpace(_lastMedia?.FilePath) ? Path.GetDirectoryName(_lastMedia.FilePath) : null;
        string? musicFolder = _settings.MusicFolder;
        string myMusic = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);

        var found = await Task.Run(() => MusicPlayers.FindLocalTrackMatch(trackText, null, currentDir, musicFolder, myMusic));
        if (!string.IsNullOrWhiteSpace(found) && File.Exists(found))
        {
            _settings.LikedPaths[trackText] = found;
            if (string.IsNullOrWhiteSpace(fromName))
                _settings.LikedFrom[trackText] = MusicPlayers.FindAimpExecutable() != null ? "AIMP" : "Свои файлы";
            _settings.Save();
            await PlayLocalFavoriteAsync(trackText, found, _settings.LikedFrom.GetValueOrDefault(trackText));
            if (LikedPanel.Visibility == Visibility.Visible) BuildLikedList();
            return;
        }

        try { Clipboard.SetText(trackText); ShowToast("", L.T("Скопировано"), trackText); }
        catch (Exception ex) { Log.Write("lyrics: copy: " + ex.GetType().Name + ": " + ex.Message); }
    }

    private async Task OpenFavoriteInInternalPlayerAsync(MusicPlayers.Player site, string trackText, string? directUrl = null)
    {
        LikedPanel.Visibility = Visibility.Collapsed;
        LyricsPanel.Opacity = LyricsEmpty.Opacity = 1;
        _musicSource = site;
        _settings.MusicSource = site.Id;
        _settings.Save();
        _musicFullView = false;
        _musicSubfolder = "";
        ClearMusicResults();
        var sep = trackText.IndexOf(" — ", StringComparison.Ordinal);
        _pendingAutoPlayArtist = sep >= 0 ? trackText[..sep].Trim() : "";
        _pendingAutoPlayTitle = sep >= 0 ? trackText[(sep + 3)..].Trim() : trackText.Trim();
        _pendingAutoPlayUntil = Environment.TickCount64 + 14_000;
        var query = trackText.Replace(" — ", " ");
        if ((string.IsNullOrWhiteSpace(directUrl) || !SafeShell.IsWebUrl(directUrl, out _)) && TrackLinks.CanFind(site.Name))
        {
            ShowToast("\uE721", L.T("Ищу трек…"), trackText);
            var resolved = await TrackLinks.FindAsync(site.Name, query);
            if (!string.IsNullOrWhiteSpace(resolved))
            {
                directUrl = resolved;
                if (_settings.LikedTracks.Contains(trackText))
                {
                    _settings.LikedLinks[trackText] = resolved;
                    _settings.LikedHere.Add(trackText);
                    _settings.SaveSoon();
                }
            }
        }
        var url = !string.IsNullOrWhiteSpace(directUrl) && SafeShell.IsWebUrl(directUrl, out _)
            ? directUrl
            : MusicPlayers.AddressFor(site, query);
        if (TabMusic.IsChecked != true) TabMusic.IsChecked = true;
        _ = OpenMusicSiteAsync(site, url);
        ShowToast("\uE8D6", L.F("Открываю в {0}", L.T(site.Name)), trackText);
    }
}
