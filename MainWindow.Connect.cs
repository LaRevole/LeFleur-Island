using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Dedicated LFI Connect tab: LAN + Radmin VPN / VLAN peer list, Add-by-IP,
/// rich presence (game/track/invisible), peer-to-peer chat, game invites,
/// listen-along track cards, pokes, shared Pomodoro timer, and drag-and-drop file sending.
/// </summary>
public partial class MainWindow
{
    private readonly ConnectStore _connectStore = new();
    private string? _selectedConnectPeerId;
    private readonly Dictionary<string, bool> _connectOnline = new(StringComparer.Ordinal);
    private DispatcherTimer? _connectPingTimer;
    private bool _connectUiLoading;
    private bool _connectPingBusy;

    private static readonly SolidColorBrush ConnectOutBrush = MakeFrozenArgbBrush(42, 0x0A, 0x84, 0xFF);
    private static readonly SolidColorBrush ConnectBadgeBrush = MakeFrozenBrush(0xFF, 0x45, 0x3A);
    private static readonly SolidColorBrush ConnectOnlineBrush = MakeFrozenBrush(0x30, 0xD1, 0x58);
    private static readonly SolidColorBrush ConnectOfflineBrush = MakeFrozenBrush(0x8E, 0x8E, 0x93);

    private void InitConnectModule()
    {
        _lfiDrop.PresenceProvider = BuildOwnPresence;
        _lfiDrop.PeerPresenceUpdated += (peer, presence) =>
        {
            if (_shutDown) return;
            _connectStore.UpsertContact(new ConnectContact
            {
                Id = peer.Id,
                Name = peer.Name,
                Host = peer.Host,
                Port = peer.Port,
                Fingerprint = peer.CertFingerprint,
                LastSeenUtc = DateTime.UtcNow,
                Presence = presence,
            });
            _connectOnline[peer.Id] = true;
            _ = Dispatcher.BeginInvoke(() => { if (TabConnect.IsChecked == true) RenderConnectPeers(); });
        };
        _lfiDrop.ConnectMessageReceived += OnIncomingConnectMessage;
        _lfiDrop.TimerSyncReceived += OnIncomingTimerSync;
        _connectStore.Changed += () =>
        {
            if (_shutDown) return;
            _ = Dispatcher.BeginInvoke(() =>
            {
                UpdateLive();
                if (TabConnect.IsChecked == true)
                {
                    RenderConnectPeers();
                    RenderConnectChat();
                }
            });
        };

        EnsureConnectPingTimer();
        ApplyTabLayout();
    }

    private void ShutdownConnectModule()
    {
        _connectPingTimer?.Stop();
    }

    private void EnsureConnectPingTimer()
    {
        if (_connectPingTimer == null)
        {
            _connectPingTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _connectPingTimer.Tick += async (_, _) => await PingSavedContactsAsync();
        }
        if (_settings.ConnectEnabled && _settings.LanDropEnabled && !Settings.Safe)
        {
            if (!_connectPingTimer.IsEnabled) _connectPingTimer.Start();
        }
        else
        {
            _connectPingTimer.Stop();
        }
    }

    private ConnectPresence BuildOwnPresence()
    {
        if (!_settings.ConnectEnabled || _settings.ConnectInvisible)
            return new ConnectPresence { Invisible = true, ClipboardSync = false, Version = "2.5.5" };

        string game = "", track = "", artist = "";
        Dispatcher.Invoke(() =>
        {
            if (_settings.ConnectShareGame)
            {
                if (_gsi.Current is { IsOver: false } gsi)
                    game = gsi.Game.ToUpperInvariant();
                else if (_gameFront && !string.IsNullOrWhiteSpace(_gamePidName))
                    game = _gamePidName;
            }
            if (_settings.ConnectShareMusic && _lastMedia?.IsPlaying == true)
            {
                track = _lastMedia.Title ?? "";
                artist = _lastMedia.Artist ?? "";
            }
        });
        return new ConnectPresence
        {
            Invisible = false,
            ClipboardSync = _settings.ConnectShareClipboard,
            Game = game,
            Track = track,
            Artist = artist,
            Version = "2.5.5",
        };
    }

    private void BroadcastLanClipboard(string kind, string text, byte[]? imageBytes)
    {
        if (!_settings.ConnectEnabled || !_settings.ConnectShareClipboard || !_lfiDrop.IsRunning)
            return;

        var rawBytes = kind == "text"
            ? System.Text.Encoding.UTF8.GetBytes(text)
            : (imageBytes ?? []);
        if (rawBytes.Length == 0) return;
        if (kind == "text" && text.Length > DropProtocol.MaxClipboardTextChars) return;
        if (kind == "image" && rawBytes.Length > DropProtocol.MaxClipboardImageBytes) return;

        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(rawBytes)).ToLowerInvariant();
        if (hash == _lastRemoteClipHash && (DateTime.UtcNow - _lastRemoteClipAt).TotalSeconds < 5)
            return;

        var targets = MergeConnectPeers()
            .Where(p => DropProtocol.IsStrictLan(p.Host)
                        && _lfiDrop.IsTrusted(p.Id, p.CertFingerprint)
                        && _connectStore.FindContact(p.Id)?.Presence?.ClipboardSync == true)
            .ToList();

        if (targets.Count == 0) return;
        _ = Task.Run(async () =>
        {
            foreach (var p in targets)
                await _lfiDrop.SendClipboardAsync(p, kind, text, imageBytes, hash, CancellationToken.None);
        });
    }

    private void OnIncomingConnectMessage(string fromId, string fromName, string kind, string text, string extra)
    {
        if (_shutDown || !_settings.ConnectEnabled) return;
        bool openOnPeer = _mode == Mode.Expanded && TabConnect.IsChecked == true && _selectedConnectPeerId == fromId;

        var msg = new ConnectMessage
        {
            PeerId = fromId,
            Outgoing = false,
            Kind = kind,
            Text = text,
            Extra = extra,
            AtUtc = DateTime.UtcNow,
        };
        _connectStore.AddMessage(msg, markUnread: !openOnPeer);

        _ = Dispatcher.BeginInvoke(() =>
        {
            UpdateLive();
            if (!openOnPeer)
            {
                var (glyph, title, body) = kind switch
                {
                    "poke" => ("\uE7C4", L.F("{0} постучался", fromName), L.T("Привет с другого ПК!")),
                    "invite" => ("\uE7FC", L.F("{0} зовёт играть", fromName), string.IsNullOrEmpty(text) ? L.T("Нажмите, чтобы ответить") : text),
                    "track" => ("\uE8D6", L.F("{0} делится треком", fromName), text),
                    _ => ("\uE8BD", fromName, Shorten(text, 72)),
                };
                ShowToast(glyph, title, body, () => OpenConnectChat(fromId), ms: 5500, keep: true);
            }
        });
    }

    private void OnIncomingTimerSync(string fromName, string label, int seconds)
    {
        if (_shutDown || !_settings.ConnectEnabled) return;
        _ = Dispatcher.BeginInvoke(() =>
        {
            ShowToast("\uE823", L.F("{0}: общий таймер", fromName),
                $"{label} · {TimeSpan.FromSeconds(seconds):mm\\:ss}", () =>
                {
                    _timer.SetKind(TimerKind.Timer);
                    _timer.SetDuration(TimeSpan.FromSeconds(seconds));
                    _timer.Start();
                    UpdateLive();
                    OpenTab(TabTimer);
                }, ms: 8000, keep: true);
        });
    }

    private void OpenConnectChat(string peerId)
    {
        _selectedConnectPeerId = peerId;
        _connectStore.MarkRead(peerId);
        OpenTab(TabConnect);
        RenderConnectPage();
    }

    private async Task PingSavedContactsAsync()
    {
        if (_connectPingBusy || !_lfiDrop.IsRunning || !_settings.ConnectEnabled) return;
        _connectPingBusy = true;
        try
        {
            var own = BuildOwnPresence();
            foreach (var c in _connectStore.GetContacts())
            {
                if (string.IsNullOrEmpty(c.Host) || string.IsNullOrEmpty(c.Fingerprint)) continue;
                var peer = new DropPeer(c.Id, c.Name, c.Host, c.Port, c.Fingerprint, c.LastSeenUtc, ["file", "text", "chat"]);
                var (online, presence) = await _lfiDrop.PingPeerAsync(peer, own, CancellationToken.None);
                _connectOnline[c.Id] = online;
                if (online)
                {
                    c.LastSeenUtc = DateTime.UtcNow;
                    if (presence != null) c.Presence = presence;
                    _connectStore.UpsertContact(c);
                }
            }
        }
        finally
        {
            _connectPingBusy = false;
            _ = Dispatcher.BeginInvoke(() =>
            {
                if (TabConnect.IsChecked == true) RenderConnectPeers();
            });
        }
    }

    private List<DropPeer> MergeConnectPeers()
    {
        var map = new Dictionary<string, DropPeer>(StringComparer.Ordinal);
        foreach (var p in _lanDiscovery.GetPeers())
            map[p.Id] = p;
        foreach (var p in _relay.GetPeers())
        {
            if (!map.ContainsKey(p.Id))
                map[p.Id] = p;
        }
        foreach (var c in _connectStore.GetContacts())
        {
            if (!map.ContainsKey(c.Id))
                map[c.Id] = new DropPeer(c.Id, c.Name, c.Host, c.Port, c.Fingerprint, c.LastSeenUtc, ["file", "text", "chat"]);
        }
        return map.Values
            .OrderByDescending(p => IsPeerOnline(p.Id))
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private bool IsPeerOnline(string peerId)
    {
        if (_lanDiscovery.GetPeers().Any(p => p.Id == peerId)) return true;
        if (_relay.IsRelayPeer(peerId)) return true;
        return _connectOnline.TryGetValue(peerId, out var on) && on;
    }

    private void RenderConnectPage()
    {
        if (ConnectPage == null) return;
        _connectUiLoading = true;
        try
        {
            ConnectInvisibleCheck.IsChecked = _settings.ConnectInvisible;
            ConnectShareGameCheck.IsChecked = _settings.ConnectShareGame;
            ConnectShareMusicCheck.IsChecked = _settings.ConnectShareMusic;
            if (ConnectShareClipboardCheck != null)
                ConnectShareClipboardCheck.IsChecked = _settings.ConnectShareClipboard;
            ConnectHeaderStatus.Text = _settings.LanDropEnabled && _lfiDrop.IsRunning
                ? L.F("Вы: {0} · порт {1}", DropProtocol.ResolveDeviceName(_settings.LanDropDeviceName), _lfiDrop.Port)
                : L.T("Сеть выключена — включите видимость");
            ConnectToggleNetBtn.Content = _settings.LanDropEnabled ? L.T("В сети") : L.T("Включить");
        }
        finally { _connectUiLoading = false; }

        RenderConnectPeers();
        RenderConnectChat();
        Remeasure();
    }

    private void RenderConnectPeers()
    {
        if (ConnectPeersList == null) return;
        ConnectPeersList.Children.Clear();

        var peers = MergeConnectPeers();
        if (peers.Count == 0)
        {
            ConnectPeersList.Children.Add(new TextBlock
            {
                Text = _settings.LanDropEnabled
                    ? L.T("Никого пока нет.\nДобавьте ПК друга по IP из Radmin VPN ниже.")
                    : L.T("Нажмите «Включить», чтобы видеть ПК рядом и в Radmin VPN."),
                Style = (Style)FindResource("Muted"),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 6, 4, 6),
            });
            return;
        }

        if (_selectedConnectPeerId == null || peers.All(p => p.Id != _selectedConnectPeerId))
            _selectedConnectPeerId = peers[0].Id;

        foreach (var peer in peers)
        {
            var p = peer;
            bool selected = p.Id == _selectedConnectPeerId;
            bool online = IsPeerOnline(p.Id);
            int unread = _connectStore.UnreadOf(p.Id);
            var contact = _connectStore.FindContact(p.Id);
            var netBadge = p.Host == "relay" ? "Relay" : DropProtocol.ClassifyNetwork(p.Host);

            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8, 7, 8, 7),
                Margin = new Thickness(0, 0, 0, 4),
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1),
            };
            card.SetResourceReference(Border.BackgroundProperty, selected ? "TileBgHover" : "ChipBg");
            card.SetResourceReference(Border.BorderBrushProperty, selected ? "AccentBlue" : "TileStroke");

            var row = new DockPanel();
            if (unread > 0)
            {
                var badge = new Border
                {
                    Background = ConnectBadgeBrush,
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(5, 1, 5, 1),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(4, 0, 0, 0),
                    Child = new TextBlock { Text = unread > 99 ? "99+" : unread.ToString(), FontSize = 10, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold },
                };
                DockPanel.SetDock(badge, Dock.Right);
                row.Children.Add(badge);
            }

            var info = new StackPanel();
            var top = new StackPanel { Orientation = Orientation.Horizontal };
            top.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 7,
                Height = 7,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Fill = online ? ConnectOnlineBrush : ConnectOfflineBrush,
            });
            top.Children.Add(new TextBlock
            {
                Text = p.Name,
                FontSize = 12,
                FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 125,
            });
            info.Children.Add(top);

            string sub = $"{netBadge} · {p.Host}";
            if (contact?.Presence is { Invisible: false } pr)
            {
                if (!string.IsNullOrEmpty(pr.Game)) sub = $"🎮 {pr.Game}";
                else if (!string.IsNullOrEmpty(pr.Track)) sub = $"🎵 {pr.Track}";
            }
            info.Children.Add(new TextBlock
            {
                Text = sub,
                FontSize = 10,
                Style = (Style)FindResource("Muted"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(13, 1, 0, 0),
            });

            row.Children.Add(info);
            card.Child = row;
            card.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                _selectedConnectPeerId = p.Id;
                _connectStore.MarkRead(p.Id);
                RenderConnectPeers();
                RenderConnectChat();
                UpdateLive();
            };
            ConnectPeersList.Children.Add(card);
        }
    }

    private DropPeer? SelectedConnectPeer() =>
        _selectedConnectPeerId == null ? null : MergeConnectPeers().FirstOrDefault(p => p.Id == _selectedConnectPeerId);

    private void RenderConnectChat()
    {
        if (ConnectChatList == null) return;
        ConnectChatList.Children.Clear();
        var peer = SelectedConnectPeer();
        if (peer == null)
        {
            ConnectChatTitle.Text = L.T("Выберите ПК слева");
            ConnectChatSub.Text = L.T("Чат, файлы, «Послушай это», «Позвать играть»");
            ConnectRemovePeerBtn.Visibility = Visibility.Collapsed;
            return;
        }

        _connectStore.MarkRead(peer.Id);
        ConnectChatTitle.Text = peer.Name;
        var net = DropProtocol.ClassifyNetwork(peer.Host);
        ConnectChatSub.Text = $"{net} · {peer.Host}:{peer.Port}" + (IsPeerOnline(peer.Id) ? " · онлайн" : " · офлайн");
        ConnectRemovePeerBtn.Visibility = _connectStore.FindContact(peer.Id) != null ? Visibility.Visible : Visibility.Collapsed;

        var msgs = _connectStore.GetMessages(peer.Id);
        if (msgs.Count == 0)
        {
            ConnectChatList.Children.Add(new TextBlock
            {
                Text = L.T("Напишите сообщение или перетащите файл прямо сюда."),
                Style = (Style)FindResource("Muted"),
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 32, 0, 0),
            });
            return;
        }

        foreach (var m in msgs.TakeLast(60))
        {
            var bubble = new Border
            {
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = m.Outgoing ? new Thickness(56, 0, 0, 5) : new Thickness(0, 0, 56, 5),
                HorizontalAlignment = m.Outgoing ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            };
            if (m.Outgoing) bubble.Background = ConnectOutBrush;
            else bubble.SetResourceReference(Border.BackgroundProperty, "ChipBg");

            var body = m.Kind switch
            {
                "poke" => "👋 " + L.T("Постучался!"),
                "invite" => "🎮 " + (string.IsNullOrEmpty(m.Text) ? L.T("Позвал играть") : m.Text),
                "track" => "🎵 " + m.Text,
                "file" => "📎 " + m.Text,
                _ => m.Text,
            };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock { Text = body, FontSize = 12, TextWrapping = TextWrapping.Wrap });
            stack.Children.Add(new TextBlock
            {
                Text = m.AtUtc.ToLocalTime().ToString("HH:mm"),
                FontSize = 9.5,
                Style = (Style)FindResource("Muted"),
                HorizontalAlignment = m.Outgoing ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Margin = new Thickness(0, 2, 0, 0),
            });
            bubble.Child = stack;
            if (!string.IsNullOrEmpty(m.FilePath) && File.Exists(m.FilePath))
            {
                var fp = m.FilePath;
                bubble.Cursor = Cursors.Hand;
                bubble.MouseLeftButtonUp += (_, _) => Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{fp}\"") { UseShellExecute = true });
            }
            else if (SafeShell.IsWebUrl(m.Text.Trim(), out _))
            {
                var u = m.Text.Trim();
                bubble.Cursor = Cursors.Hand;
                bubble.MouseLeftButtonUp += (_, _) => SafeShell.OpenUrl(u);
            }
            ConnectChatList.Children.Add(bubble);
        }
        ConnectChatScroll?.ScrollToEnd();
    }

    // ------------------------------------------------------------------ UI handlers

    private void ConnectToggleNet_Click(object sender, RoutedEventArgs e)
    {
        _settings.LanDropEnabled = !_settings.LanDropEnabled;
        _settings.Save();
        EnsureConnectPingTimer();
        if (_settings.LanDropEnabled && !Settings.Safe) _ = Task.Run(StartLanDropServices);
        else _ = Task.Run(StopLanDropServices);
        RenderConnectPage();
    }

    private void ConnectPrivacy_Click(object sender, RoutedEventArgs e)
    {
        if (_connectUiLoading) return;
        _settings.ConnectInvisible = ConnectInvisibleCheck.IsChecked == true;
        _settings.ConnectShareGame = ConnectShareGameCheck.IsChecked == true;
        _settings.ConnectShareMusic = ConnectShareMusicCheck.IsChecked == true;
        if (ConnectShareClipboardCheck != null)
            _settings.ConnectShareClipboard = ConnectShareClipboardCheck.IsChecked == true;
        _settings.Save();
    }

    private void ConnectEnabled_Click(object sender, RoutedEventArgs e)
    {
        _settings.ConnectEnabled = ConnectEnabledSwitch.IsChecked == true;
        _settings.Save();
        EnsureConnectPingTimer();
        if (!_settings.ConnectEnabled && TabConnect.IsChecked == true)
            TabHome.IsChecked = true;
        ApplyTabLayout();
        UpdateLive();
    }

    private async void ConnectAddIp_Click(object sender, RoutedEventArgs e)
    {
        var parsed = DropProtocol.ParseHostPort(ConnectAddIpBox?.Text, _settings.LanDropPort);
        if (parsed == null)
        {
            ShowToast("\uE783", L.T("Неверный IP"), L.T("Пример: 26.142.10.5 или 192.168.1.20:29346"), ms: 3400);
            return;
        }
        if (!_lfiDrop.IsRunning)
        {
            _settings.LanDropEnabled = true;
            _settings.Save();
            StartLanDropServices();
        }
        var (host, port) = parsed.Value;
        ShowToast("\uE774", L.T("Подключение…"), $"{host}:{port}", ms: 2400);
        var (peer, presence, err) = await _lfiDrop.ProbeHelloAsync(host, port, BuildOwnPresence(), CancellationToken.None);
        if (peer == null)
        {
            ShowToast("\uE783", L.T("Не удалось подключиться"), err ?? host, ms: 4000);
            return;
        }
        _connectStore.UpsertContact(new ConnectContact
        {
            Id = peer.Id,
            Name = peer.Name,
            Host = host,
            Port = peer.Port,
            Fingerprint = peer.CertFingerprint,
            Manual = true,
            LastSeenUtc = DateTime.UtcNow,
            Presence = presence,
        });
        _connectOnline[peer.Id] = true;
        _selectedConnectPeerId = peer.Id;
        if (ConnectAddIpBox != null) ConnectAddIpBox.Text = "";
        EnsureConnectPingTimer();
        RenderConnectPage();
        ShowToast("\uE73E", L.T("ПК добавлен"), $"{peer.Name} ({DropProtocol.ClassifyNetwork(host)})", ms: 3000);
    }

    private void ConnectRemovePeer_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedConnectPeerId == null) return;
        _connectStore.RemoveContact(_selectedConnectPeerId);
        _selectedConnectPeerId = null;
        RenderConnectPage();
    }

    private async void ConnectSendMsg_Click(object sender, RoutedEventArgs e) => await SendChatMessageFromBoxAsync();

    private async void ConnectInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await SendChatMessageFromBoxAsync();
        }
    }

    private async Task SendChatMessageFromBoxAsync()
    {
        var peer = SelectedConnectPeer();
        var text = (ConnectInputBox?.Text ?? "").Trim();
        if (peer == null || text.Length == 0) return;
        if (ConnectInputBox != null) ConnectInputBox.Text = "";
        await SendConnectKindAsync(peer, "msg", text, "");
    }

    private async Task SendConnectKindAsync(DropPeer peer, string kind, string text, string extra)
    {
        bool viaRelay = _relay.IsRelayPeer(peer.Id);
        if (!viaRelay && !_lfiDrop.IsRunning)
        {
            ShowToast("\uE783", L.T("Сеть выключена"), L.T("Нажмите «Включить» во вкладке Connect"), ms: 3000);
            return;
        }
        bool ok = viaRelay
            ? await _relay.SendConnectMessageAsync(peer, kind, text, extra, CancellationToken.None)
            : await _lfiDrop.SendConnectMessageAsync(peer, kind, text, extra, CancellationToken.None);
        if (!ok)
        {
            ShowToast("\uE783", L.T("Не доставлено"), peer.Name, ms: 2800);
            return;
        }
        _connectStore.AddMessage(new ConnectMessage
        {
            PeerId = peer.Id,
            Outgoing = true,
            Kind = kind,
            Text = text,
            Extra = extra,
            AtUtc = DateTime.UtcNow,
        }, markUnread: false);
    }

    private async void ConnectSendClip_Click(object sender, RoutedEventArgs e)
    {
        var peer = SelectedConnectPeer();
        if (peer == null) return;
        string text = "";
        try { text = Clipboard.GetText().Trim(); } catch { }
        if (text.Length == 0) { ShowToast("\uE783", L.T("Буфер пуст"), null, ms: 2000); return; }
        await SendConnectKindAsync(peer, "msg", text, "");
    }

    private void ConnectSendFile_Click(object sender, RoutedEventArgs e)
    {
        var peer = SelectedConnectPeer();
        if (peer == null) return;
        var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = L.F("Отправить на {0}", peer.Name) };
        if (RunWithModalDialog(() => dlg.ShowDialog() == true))
            _ = SendFilesToPeerAsync(peer, dlg.FileNames);
    }

    private void ConnectChat_Drop(object sender, DragEventArgs e)
    {
        var peer = SelectedConnectPeer();
        if (peer == null || e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;
        e.Handled = true;
        _ = SendFilesToPeerAsync(peer, files);
    }

    private async void ConnectSendTrack_Click(object sender, RoutedEventArgs e)
    {
        var peer = SelectedConnectPeer();
        if (peer == null) return;
        if (_lastMedia == null || string.IsNullOrWhiteSpace(_lastMedia.Title))
        {
            ShowToast("\uE8D6", L.T("Ничего не играет"), null, ms: 2200);
            return;
        }
        var label = string.IsNullOrWhiteSpace(_lastMedia.Artist)
            ? _lastMedia.Title
            : $"{_lastMedia.Artist} — {_lastMedia.Title}";
        await SendConnectKindAsync(peer, "track", label, "");
    }

    private async void ConnectInviteGame_Click(object sender, RoutedEventArgs e)
    {
        var peer = SelectedConnectPeer();
        if (peer == null) return;
        string game = _gsi.Current is { IsOver: false } g ? g.Game.ToUpperInvariant()
            : (!string.IsNullOrWhiteSpace(_gamePidName) ? _gamePidName : L.T("игру"));
        await SendConnectKindAsync(peer, "invite", L.F("Го в {0}!", game), game);
    }

    private async void ConnectPoke_Click(object sender, RoutedEventArgs e)
    {
        var peer = SelectedConnectPeer();
        if (peer == null) return;
        await SendConnectKindAsync(peer, "poke", "", "");
    }

    private async void ConnectTimer_Click(object sender, RoutedEventArgs e)
    {
        var peer = SelectedConnectPeer();
        if (peer == null || !_lfiDrop.IsRunning) return;
        bool ok = _relay.IsRelayPeer(peer.Id)
            ? await _relay.SendTimerSyncAsync(peer, "Pomodoro", 25 * 60, CancellationToken.None)
            : await _lfiDrop.SendTimerSyncAsync(peer, "Pomodoro", 25 * 60, CancellationToken.None);
        if (ok)
        {
            _timer.SetKind(TimerKind.Timer);
            _timer.SetDuration(TimeSpan.FromMinutes(25));
            _timer.Start();
            UpdateLive();
            ShowToast("\uE823", L.T("Общий таймер запущен"), $"25:00 · {peer.Name}", ms: 3000);
        }
    }

    private void ConnectOpenQr_Click(object sender, RoutedEventArgs e)
    {
        OpenTab(TabClip);
        ClipSegShelf.IsChecked = true;
        RenderClipSection();
        if (_settings.Shelf.Count > 0) StartLanShare(_settings.Shelf);
    }
}
