using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// UI integration for LFI Drop (LAN discovery, direct TLS PC-to-PC transfers, pairing PIN prompt,
/// live pill progress, trusted peers management, and Settings controls).
/// </summary>
public partial class MainWindow
{
    private readonly LfiDropService _lfiDrop = new();
    private readonly LanDiscoveryService _lanDiscovery = new();
    private DropProgress? _activeDropProgress;
    private TaskCompletionSource<LfiDropService.IncomingOfferDecision>? _pendingOfferTcs;
    private bool _lanDropUiLoading;
    private List<string> _lastSharedPaths = [];

    private void InitLanDrop()
    {
        _lfiDrop.AutoAcceptTrusted = _settings.LanDropAutoAcceptTrusted;
        _lfiDrop.ReceiveDir = DropProtocol.DefaultReceiveDir;
        _lfiDrop.OnOfferPrompt = PromptIncomingDropOfferAsync;
        _lfiDrop.ProgressChanged += p =>
        {
            if (_shutDown) return;
            _activeDropProgress = p;
            _ = Dispatcher.BeginInvoke(UpdateLive);
        };
        _lfiDrop.FilesReceived += (fromName, paths) =>
        {
            if (_shutDown) return;
            _activeDropProgress = null;
            _ = Dispatcher.BeginInvoke(() =>
            {
                UpdateLive();
                var first = paths.FirstOrDefault();
                var label = paths.Count == 1 && first != null
                    ? Path.GetFileName(first)
                    : L.F("{0} файл(ов)", paths.Count);
                ShowToast("\uE896", L.F("Получено от {0}", fromName), label, () =>
                {
                    if (first != null && File.Exists(first))
                        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{first}\"") { UseShellExecute = true });
                    else
                        OpenLanDropFolder();
                }, ms: 6000, keep: true);
            });
        };
        _lfiDrop.TextReceived += (fromName, text) =>
        {
            if (_shutDown) return;
            _ = Dispatcher.BeginInvoke(() =>
            {
                try { Clipboard.SetText(text); } catch { }
                ShowToast("\uE8C8", L.F("Текст от {0}", fromName), Shorten(text, 72), () =>
                {
                    if (SafeShell.IsWebUrl(text.Trim(), out _)) SafeShell.OpenUrl(text.Trim());
                }, ms: 5500, keep: true);
            });
        };
        _lfiDrop.TrustedPeersChanged += () =>
        {
            if (_shutDown) return;
            _ = Dispatcher.BeginInvoke(RefreshLanDropSettingsUi);
        };
        _lanDiscovery.PeersChanged += () =>
        {
            if (_shutDown) return;
            _ = Dispatcher.BeginInvoke(() =>
            {
                RefreshLanSharePeers();
                RefreshLanDropSettingsUi();
            });
        };

        InitConnectModule();
        if (_settings.LanDropEnabled && !Settings.Safe)
            _ = Task.Run(() => StartLanDropServices());

        RefreshLanDropSettingsUi();
    }

    private void ShutdownLanDrop()
    {
        _pendingOfferTcs?.TrySetResult(new LfiDropService.IncomingOfferDecision(false, false));
        ShutdownConnectModule();
        _lanDiscovery.Dispose();
        _lfiDrop.Dispose();
    }

    private string EnsureLanDropDeviceId()
    {
        if (string.IsNullOrWhiteSpace(_settings.LanDropDeviceId))
        {
            _settings.LanDropDeviceId = Guid.NewGuid().ToString("N");
            _settings.Save();
        }
        return _settings.LanDropDeviceId;
    }

    private void StartLanDropServices()
    {
        var id = EnsureLanDropDeviceId();
        var name = DropProtocol.ResolveDeviceName(_settings.LanDropDeviceName);
        if (_lfiDrop.Start(id, name, _settings.LanDropPort))
            _lanDiscovery.Start(id, name, _lfiDrop.Port, _lfiDrop.Fingerprint);
        _ = Dispatcher.BeginInvoke(() =>
        {
            RefreshLanDropSettingsUi();
            RefreshLanSharePeers();
        });
    }

    private void StopLanDropServices()
    {
        _lanDiscovery.Stop();
        _lfiDrop.Stop();
        _activeDropProgress = null;
        _ = Dispatcher.BeginInvoke(() =>
        {
            UpdateLive();
            RefreshLanDropSettingsUi();
            RefreshLanSharePeers();
        });
    }

    private string? LanDropPillText()
    {
        if (_activeDropProgress is not { } p) return null;
        var arrow = p.Incoming ? "↓" : "↑";
        var pct = (int)Math.Round(p.Fraction * 100);
        var spd = DownloadWatcher.FormatBytes((long)p.BytesPerSecond);
        return $"{arrow} {pct}% · {spd}/с";
    }

    // ------------------------------------------------------------------ incoming offer prompt

    private async Task<LfiDropService.IncomingOfferDecision> PromptIncomingDropOfferAsync(
        DropOffer offer, string pairingCode, bool trusted)
    {
        var tcs = new TaskCompletionSource<LfiDropService.IncomingOfferDecision>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Dispatcher.InvokeAsync(() =>
        {
            _pendingOfferTcs?.TrySetResult(new LfiDropService.IncomingOfferDecision(false, false));
            _pendingOfferTcs = tcs;

            var totalBytes = offer.Files.Sum(f => f.SizeBytes);
            var summary = offer.Files.Count == 1
                ? $"{offer.Files[0].Name} ({DownloadWatcher.FormatBytes(totalBytes)})"
                : L.F("{0} файл(ов) ({1})", offer.Files.Count, DownloadWatcher.FormatBytes(totalBytes));

            LanDropOfferTitle.Text = L.F("{0} хочет отправить файл", offer.FromName);
            LanDropOfferDetail.Text = trusted
                ? summary
                : $"{summary} · PIN: {pairingCode}";
            LanDropTrustCheck.Visibility = trusted ? Visibility.Collapsed : Visibility.Visible;
            LanDropTrustCheck.IsChecked = false;
            LanDropOfferCard.Visibility = Visibility.Visible;

            if (_hidden) ShowIsland();
            SetMode(Mode.Expanded);
            Remeasure();
        });

        var done = await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromSeconds(60)));
        var result = done == tcs.Task
            ? await tcs.Task
            : new LfiDropService.IncomingOfferDecision(false, false);

        await Dispatcher.InvokeAsync(() =>
        {
            if (ReferenceEquals(_pendingOfferTcs, tcs)) _pendingOfferTcs = null;
            LanDropOfferCard.Visibility = Visibility.Collapsed;
            Remeasure();
        });
        return result;
    }

    private void LanDropAccept_Click(object sender, RoutedEventArgs e) =>
        _pendingOfferTcs?.TrySetResult(new LfiDropService.IncomingOfferDecision(
            Accepted: true,
            TrustPeer: LanDropTrustCheck.IsChecked == true));

    private void LanDropDecline_Click(object sender, RoutedEventArgs e) =>
        _pendingOfferTcs?.TrySetResult(new LfiDropService.IncomingOfferDecision(
            Accepted: false,
            TrustPeer: false));

    // ------------------------------------------------------------------ outgoing direct transfer

    private async Task SendFilesToPeerAsync(DropPeer peer, IReadOnlyList<string> paths)
    {
        var filesOnly = paths.Where(File.Exists).ToList();
        if (filesOnly.Count == 0)
        {
            ShowToast("\uE783", L.T("Нет файлов для отправки"), L.T("Папки пока можно передать через QR-ссылку"), ms: 3400);
            return;
        }

        if (!_lfiDrop.IsRunning)
        {
            ShowToast("\uE783", L.T("LFI Drop выключен"), L.T("Включите видимость в Настройки → LFI DROP"), () => OpenTab(TabSettings), ms: 4000);
            return;
        }

        ShowToast("\uE898", L.F("Отправка на {0}…", peer.Name), L.T("Ожидаем подтверждения"), ms: 3000);

        try
        {
            var metas = new List<DropFileMeta>(filesOnly.Count);
            foreach (var f in filesOnly)
            {
                var hash = await DropProtocol.ComputeSha256Async(f, CancellationToken.None);
                metas.Add(new DropFileMeta(Path.GetFileName(f), new FileInfo(f).Length, hash));
            }

            var offer = new DropOffer(
                Guid.NewGuid().ToString("N")[..12],
                EnsureLanDropDeviceId(),
                DropProtocol.ResolveDeviceName(_settings.LanDropDeviceName),
                _lfiDrop.Fingerprint,
                metas,
                filesOnly);

            var resp = await _lfiDrop.OfferAsync(peer, offer, CancellationToken.None);
            if (!resp.Accepted)
            {
                ShowToast("\uE783", L.T("Передача отклонена"), string.IsNullOrEmpty(resp.Error) ? peer.Name : resp.Error, ms: 3200);
                return;
            }

            if (resp.Trusted && !_lfiDrop.IsTrusted(peer.Id, peer.CertFingerprint))
                _lfiDrop.AddTrustedPeer(peer.Id, peer.Name, peer.CertFingerprint);

            bool ok = await _lfiDrop.SendFilesAsync(peer, offer, resp.TransferToken, progress: null, CancellationToken.None);
            _activeDropProgress = null;
            UpdateLive();

            if (ok)
                ShowToast("\uE73E", L.F("Отправлено на {0}", peer.Name),
                    filesOnly.Count == 1 ? Path.GetFileName(filesOnly[0]) : L.F("{0} файл(ов)", filesOnly.Count), ms: 3500);
            else
                ShowToast("\uE783", L.T("Ошибка отправки"), peer.Name, ms: 3500);
        }
        catch (Exception ex)
        {
            _activeDropProgress = null;
            UpdateLive();
            ShowToast("\uE783", L.T("Ошибка отправки"), ex.Message, ms: 3500);
        }
    }

    private async Task ReceiveFromLinkAsync(string rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl)) return;
        ShowToast("\uE896", L.T("Скачиваю по LAN-ссылке…"), Shorten(rawUrl.Trim(), 48), ms: 2600);
        var (filePath, err) = await LanShareService.DownloadFromUrlAsync(rawUrl, DropProtocol.DefaultReceiveDir);
        if (filePath != null)
        {
            ShowToast("\uE73E", L.T("Файл скачан"), Path.GetFileName(filePath), () =>
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{filePath}\"") { UseShellExecute = true });
            }, ms: 5500, keep: true);
        }
        else
        {
            ShowToast("\uE783", L.T("Не удалось скачать"), err ?? "", ms: 4000);
        }
    }

    // ------------------------------------------------------------------ Settings UI

    private void RefreshLanDropSettingsUi()
    {
        if (LanDropEnabledSwitch == null) return;
        _lanDropUiLoading = true;
        try
        {
            LanDropEnabledSwitch.IsChecked = _settings.LanDropEnabled;
            LanDropAutoAcceptSwitch.IsChecked = _settings.LanDropAutoAcceptTrusted;
            if (ConnectEnabledSwitch != null) ConnectEnabledSwitch.IsChecked = _settings.ConnectEnabled;
            if (LanDropNameBox != null && !LanDropNameBox.IsKeyboardFocusWithin)
                LanDropNameBox.Text = DropProtocol.ResolveDeviceName(_settings.LanDropDeviceName);

            var peers = _lanDiscovery.GetPeers();
            if (LanDropStatusText != null)
            {
                if (!_settings.LanDropEnabled)
                    LanDropStatusText.Text = L.T("Выключено — нулевая нагрузка в простое.");
                else if (_lfiDrop.IsRunning)
                    LanDropStatusText.Text = L.F("Виден в сети как «{0}» · порт {1} · найдено ПК: {2}",
                        DropProtocol.ResolveDeviceName(_settings.LanDropDeviceName), _lfiDrop.Port, peers.Count);
                else
                    LanDropStatusText.Text = L.T("Не удалось запустить локальный TLS-сервер.");
            }

            if (LanDropTrustedList != null)
            {
                LanDropTrustedList.Children.Clear();
                var trusted = _lfiDrop.GetTrustedPeers();
                if (trusted.Count == 0)
                {
                    LanDropTrustedList.Children.Add(new TextBlock
                    {
                        Text = L.T("Нет доверенных ПК — они появятся здесь после первого подтверждения по PIN."),
                        Style = (Style)FindResource("Muted"),
                        FontSize = 11,
                        TextWrapping = TextWrapping.Wrap,
                    });
                }
                else
                {
                    foreach (var tp in trusted)
                    {
                        var id = tp.Id;
                        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                        var del = new Button
                        {
                            Style = (Style)FindResource("GhostPill"),
                            Content = L.T("Убрать"),
                            Padding = new Thickness(8, 3, 8, 3),
                        };
                        del.Click += (_, _) => _lfiDrop.RemoveTrustedPeer(id);
                        DockPanel.SetDock(del, Dock.Right);
                        row.Children.Add(del);
                        row.Children.Add(new TextBlock
                        {
                            Text = $"{tp.Name}  ·  {tp.Fingerprint[..Math.Min(8, tp.Fingerprint.Length)]}",
                            FontSize = 11.5,
                            VerticalAlignment = VerticalAlignment.Center,
                        });
                        LanDropTrustedList.Children.Add(row);
                    }
                }
            }
        }
        finally { _lanDropUiLoading = false; }
    }

    private void LanDropEnabled_Click(object sender, RoutedEventArgs e)
    {
        if (_lanDropUiLoading) return;
        _settings.LanDropEnabled = LanDropEnabledSwitch.IsChecked == true;
        _settings.Save();
        if (_settings.LanDropEnabled && !Settings.Safe)
            _ = Task.Run(StartLanDropServices);
        else
            _ = Task.Run(StopLanDropServices);
        EnsureConnectPingTimer();
    }

    private void LanDropAutoAccept_Click(object sender, RoutedEventArgs e)
    {
        if (_lanDropUiLoading) return;
        _settings.LanDropAutoAcceptTrusted = LanDropAutoAcceptSwitch.IsChecked == true;
        _lfiDrop.AutoAcceptTrusted = _settings.LanDropAutoAcceptTrusted;
        _settings.Save();
    }

    private void LanDropNameBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_lanDropUiLoading) return;
        var val = LanDropNameBox.Text.Trim();
        _settings.LanDropDeviceName = string.Equals(val, Environment.MachineName, StringComparison.OrdinalIgnoreCase) ? "" : val;
        _settings.Save();
        if (_lfiDrop.IsRunning)
        {
            var resolved = DropProtocol.ResolveDeviceName(_settings.LanDropDeviceName);
            _lfiDrop.UpdateDeviceName(resolved);
            _lanDiscovery.UpdateIdentity(resolved, _lfiDrop.Port, _lfiDrop.Fingerprint);
            RefreshLanDropSettingsUi();
        }
    }

    private void LanDropRefresh_Click(object sender, RoutedEventArgs e)
    {
        _lanDiscovery.AnnounceNow();
        RefreshLanDropSettingsUi();
        RefreshLanSharePeers();
    }

    private void LanDropOpenFolder_Click(object sender, RoutedEventArgs e) => OpenLanDropFolder();

    private static void OpenLanDropFolder()
    {
        try
        {
            Directory.CreateDirectory(DropProtocol.DefaultReceiveDir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{DropProtocol.DefaultReceiveDir}\"") { UseShellExecute = true });
        }
        catch { }
    }
}
