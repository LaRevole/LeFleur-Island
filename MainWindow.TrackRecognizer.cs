using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Shazam-like system audio recognition UI inside the Music tab + DPAPI-encrypted provider settings.
/// </summary>
public partial class MainWindow
{
    private CancellationTokenSource? _recognizeCts;
    private bool _recognizing;
    private RecognizedTrack? _lastRecognized;
    private System.Windows.Threading.DispatcherTimer? _recognizeHideTimer;

    private void ScheduleRecognizeHide(double seconds)
    {
        _recognizeHideTimer?.Stop();
        if (seconds <= 0) return;
        _recognizeHideTimer ??= new System.Windows.Threading.DispatcherTimer();
        _recognizeHideTimer.Interval = TimeSpan.FromSeconds(seconds);
        _recognizeHideTimer.Tick -= RecognizeHideTimer_Tick;
        _recognizeHideTimer.Tick += RecognizeHideTimer_Tick;
        _recognizeHideTimer.Start();
    }

    private void RecognizeHideTimer_Tick(object? sender, EventArgs e)
    {
        _recognizeHideTimer?.Stop();
        if (_recognizing || RecognizePanel == null) return;
        RecognizePanel.Visibility = Visibility.Collapsed;
        RecognizePanel.Children.Clear();
        Remeasure();
    }

    private void SyncRecognizeSourceButton()
    {
        if (RecognizeSourceButton == null) return;
        bool useMic = string.Equals(_settings.TrackRecognizerSource, "mic", StringComparison.OrdinalIgnoreCase);
        RecognizeSourceButton.Content = useMic ? "\uE720" : "\uE7F5";
        RecognizeSourceButton.ToolTip = useMic
            ? L.T("Источник распознавания: микрофон (нажмите для системного звука)")
            : L.T("Источник распознавания: системный звук (нажмите для микрофона)");
    }

    private void RecognizeSource_Click(object sender, RoutedEventArgs e)
    {
        bool useMic = string.Equals(_settings.TrackRecognizerSource, "mic", StringComparison.OrdinalIgnoreCase);
        _settings.TrackRecognizerSource = useMic ? "system" : "mic";
        _settings.Save();
        SyncRecognizeSourceButton();
        ShowToast(useMic ? "\uE7F5" : "\uE720", L.T("Источник распознавания"), useMic ? L.T("Системный звук") : L.T("Микрофон (внешний)"));
    }

    private async void RecognizeTrack_Click(object sender, RoutedEventArgs e)
    {
        if (_recognizing)
        {
            _recognizeCts?.Cancel();
            return;
        }

        _recognizeHideTimer?.Stop();
        _recognizing = true;
        _recognizeCts = new CancellationTokenSource();
        var ct = _recognizeCts.Token;
        bool useMic = string.Equals(_settings.TrackRecognizerSource, "mic", StringComparison.OrdinalIgnoreCase);
        RecognizeTrackButton.Content = L.T("Отмена");
        ShowRecognizeStatus(useMic ? L.T("Слушаю микрофон (6 с)…") : L.T("Слушаю системный звук (6 с)…"));
        ShowToast(useMic ? "\uE720" : "\uE8D6", L.T("Слушаю…"), useMic ? L.T("Слушаю внешний звук с микрофона") : L.T("Определяю играющий трек"));

        try
        {
            var wav = await TrackRecognizerService.RecordAudioWavAsync(_settings.TrackRecognizerSource, TrackRecognizerService.DefaultListenSeconds, ct);
            if (ct.IsCancellationRequested)
            {
                ShowRecognizeStatus(L.T("Отменено"), autoHideSeconds: 3);
                return;
            }
            ShowRecognizeStatus(L.T("Распознаю трек…"));
            var res = await TrackRecognizerService.RecognizeAsync(wav, _settings, ct);
            if (res.Success && res.Track != null)
            {
                _lastRecognized = res.Track;
                TrackRecognizerService.AddToHistory(res.Track);
                try { Clipboard.SetText(res.Track.DisplayName); } catch { }
                ShowRecognizedTrack(res.Track);
                ShowToast("\uE8D6", res.Track.Title, $"{res.Track.Artist} · {L.T("Скопировано")}");
            }
            else
            {
                ShowRecognizeStatus(res.Error, autoHideSeconds: 4);
                ShowToast("\uE783", L.T("Не распознано"), res.Error);
            }
        }
        catch (Exception ex)
        {
            Log.Write("track recognizer: " + ex.Message);
            ShowRecognizeStatus(ex.Message, autoHideSeconds: 4);
        }
        finally
        {
            _recognizing = false;
            _recognizeCts?.Dispose();
            _recognizeCts = null;
            RecognizeTrackButton.Content = L.T("Узнать");
            Remeasure();
        }
    }

    private void ShowRecognizeStatus(string message, double autoHideSeconds = 0)
    {
        RecognizePanel.Children.Clear();
        RecognizePanel.Visibility = Visibility.Visible;
        var card = new Border
        {
            Style = (Style)FindResource("Tile"),
            Margin = new Thickness(0, 8, 0, 0),
            Child = new DockPanel
            {
                Children =
                {
                    new TextBlock { Text = "\uEC4F", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 14, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = message, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap },
                },
            },
        };
        RecognizePanel.Children.Add(card);
        ScheduleRecognizeHide(autoHideSeconds);
        Remeasure();
    }

    private void ShowRecognizedTrack(RecognizedTrack track)
    {
        RecognizePanel.Children.Clear();
        RecognizePanel.Visibility = Visibility.Visible;

        var row = new DockPanel();
        var close = new Button { Style = (Style)FindResource("IconButton"), Content = "\uE711", Width = 26, Height = 26, FontSize = 11, ToolTip = L.T("Закрыть") };
        DockPanel.SetDock(close, Dock.Right);
        close.Click += (_, _) => { _recognizeHideTimer?.Stop(); RecognizePanel.Visibility = Visibility.Collapsed; RecognizePanel.Children.Clear(); Remeasure(); };
        row.Children.Add(close);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(new TextBlock { Text = track.Title, FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        info.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(track.Album) ? track.Artist : $"{track.Artist} · {track.Album}",
            Style = (Style)FindResource("Muted"),
            FontSize = 11.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        row.Children.Add(info);

        var btns = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var fav = new Button { Style = (Style)FindResource("AccentPill"), Content = L.T("В избранное LFI"), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 6, 0) };
        fav.Click += (_, _) =>
        {
            var key = track.DisplayName;
            if (!_settings.LikedTracks.Contains(key))
            {
                _settings.LikedTracks.Insert(0, key);
                _settings.LikedFrom[key] = track.Provider.Length > 0 ? track.Provider : "Shazam";
                if (!string.IsNullOrWhiteSpace(track.SourceLink))
                    _settings.LikedLinks[key] = track.SourceLink;
                _settings.Save();
            }
            ShowToast("\uEB52", L.T("Добавлено в избранное"), key);
        };
        btns.Children.Add(fav);

        var copy = new Button { Style = (Style)FindResource("GhostPill"), Content = L.T("Копировать"), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 6, 0) };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(track.DisplayName); ShowToast("\uE8C8", L.T("Скопировано"), track.DisplayName); }
            catch { }
        };
        btns.Children.Add(copy);

        if (!string.IsNullOrWhiteSpace(track.SourceLink))
        {
            var open = new Button { Style = (Style)FindResource("GhostPill"), Content = L.T("Открыть"), Padding = new Thickness(12, 5, 12, 5) };
            open.Click += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo(track.SourceLink) { UseShellExecute = true }); }
                catch { }
            };
            btns.Children.Add(open);
        }

        var tile = new Border
        {
            Style = (Style)FindResource("Tile"),
            Margin = new Thickness(0, 8, 0, 0),
            Child = new StackPanel { Children = { row, btns } },
        };
        RecognizePanel.Children.Add(tile);
        ScheduleRecognizeHide(12);
        Remeasure();
    }

    private void BuildTrackRecognizerSettingsUi()
    {
        if (TrackRecognizerSettingsHost == null) return;
        TrackRecognizerSettingsHost.Children.Clear();
        TrackRecognizerSettingsHost.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Caption"),
            Text = L.T("РАСПОЗНАВАНИЕ ТРЕКОВ (SHAZAM / API)"),
            Margin = new Thickness(0, 0, 0, 6),
        });
        TrackRecognizerSettingsHost.Children.Add(SettingsHint(L.T("Ключи шифруются локально (DPAPI) и не попадают в экспорт конфигураций.")));

        var provRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
        var auddBox = new PasswordBox { Style = (Style)FindResource("SoftPasswordBox"), Height = 30, Password = _settings.AudDApiKey };
        var acrHost = new TextBox { Style = (Style)FindResource("SoftBox"), Height = 30, Text = _settings.AcrHost };
        var acrKey = new PasswordBox { Style = (Style)FindResource("SoftPasswordBox"), Height = 30, Password = _settings.AcrAccessKey };
        var acrSec = new PasswordBox { Style = (Style)FindResource("SoftPasswordBox"), Height = 30, Password = _settings.AcrAccessSecret };

        var auddPanel = new StackPanel { Children = { new TextBlock { Text = L.T("AudD API Key"), FontSize = 12, Margin = new Thickness(0, 0, 0, 4) }, auddBox } };
        var acrPanel = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = "ACRCloud Host", FontSize = 12, Margin = new Thickness(0, 0, 0, 4) },
                AtelierPlaceholder(acrHost, "identify-eu-west-1.acrcloud.com"),
                new TextBlock { Text = "ACRCloud Access Key", FontSize = 12, Margin = new Thickness(0, 6, 0, 4) },
                acrKey,
                new TextBlock { Text = "ACRCloud Access Secret", FontSize = 12, Margin = new Thickness(0, 6, 0, 4) },
                acrSec,
            },
        };

        void SyncVisibility()
        {
            bool acr = string.Equals(_settings.TrackRecognizerProvider, "acrcloud", StringComparison.OrdinalIgnoreCase);
            auddPanel.Visibility = acr ? Visibility.Collapsed : Visibility.Visible;
            acrPanel.Visibility = acr ? Visibility.Visible : Visibility.Collapsed;
        }

        foreach (var (id, name) in new[] { ("audd", "AudD"), ("acrcloud", "ACRCloud") })
        {
            var rb = new RadioButton { Style = (Style)FindResource("Segment"), GroupName = "TrackRecProv", Content = name, IsChecked = string.Equals(_settings.TrackRecognizerProvider, id, StringComparison.OrdinalIgnoreCase), Margin = new Thickness(0, 0, 6, 0) };
            var pid = id;
            rb.Checked += (_, _) =>
            {
                _settings.TrackRecognizerProvider = pid;
                _settings.Save();
                SyncVisibility();
            };
            provRow.Children.Add(rb);
        }

        auddBox.PasswordChanged += (_, _) => { _settings.AudDApiKey = auddBox.Password.Trim(); _settings.SaveSoon(); };
        acrHost.LostFocus += (_, _) => { _settings.AcrHost = acrHost.Text.Trim(); _settings.Save(); };
        acrKey.PasswordChanged += (_, _) => { _settings.AcrAccessKey = acrKey.Password.Trim(); _settings.SaveSoon(); };
        acrSec.PasswordChanged += (_, _) => { _settings.AcrAccessSecret = acrSec.Password.Trim(); _settings.SaveSoon(); };

        var srcRow = new WrapPanel { Margin = new Thickness(0, 2, 0, 8) };
        srcRow.Children.Add(new TextBlock { Text = L.T("Источник звука:"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        foreach (var (id, name) in new[] { ("system", L.T("Системный звук")), ("mic", L.T("Микрофон (внешний)")) })
        {
            var srb = new RadioButton { Style = (Style)FindResource("Segment"), GroupName = "TrackRecSrc", Content = name, IsChecked = string.Equals(_settings.TrackRecognizerSource, id, StringComparison.OrdinalIgnoreCase), Margin = new Thickness(0, 0, 6, 0) };
            var sid = id;
            srb.Checked += (_, _) =>
            {
                _settings.TrackRecognizerSource = sid;
                _settings.Save();
                SyncRecognizeSourceButton();
            };
            srcRow.Children.Add(srb);
        }

        SyncRecognizeSourceButton();
        SyncVisibility();
        TrackRecognizerSettingsHost.Children.Add(srcRow);
        TrackRecognizerSettingsHost.Children.Add(provRow);
        TrackRecognizerSettingsHost.Children.Add(auddPanel);
        TrackRecognizerSettingsHost.Children.Add(acrPanel);
    }
}
