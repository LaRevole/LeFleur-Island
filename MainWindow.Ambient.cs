using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Hybrid ambient sound mixer panel inside the Music tab: built-in musical synths (warm chord pad, singing bowls),
/// seamless real recordings downloaded on demand (MIT <c>remvze/moodist</c>), and user custom audio loops.
/// </summary>
public partial class MainWindow
{
    private readonly AmbientMixerService _ambient = new();
    private readonly Dictionary<string, Views.Scrubber> _ambientSliders = new(StringComparer.OrdinalIgnoreCase);
    private bool _ambientUiLoading;
    private bool _ambientDownloading;

    private void InitAmbientMixer()
    {
        _ambient.MasterVolume = Math.Clamp(_settings.AmbientMasterVolume, 0, 100);
        if (_settings.AmbientLevels.Count > 0)
            _ambient.ApplyLevels(_settings.AmbientLevels);
        BuildAmbientRows();
        RefreshAmbientUi();
    }

    private static string AmbientChannelLabel(AmbientMixerService.ChannelInfo ch)
    {
        if (ch.Id is "pad" or "chimes") return ch.Name + " · синтез";
        if (ch.Id == "custom")
            return AmbientMixerService.HasLocalFile("custom") ? ch.Name + " · файл" : ch.Name + " (не выбран)";
        return AmbientMixerService.HasLocalFile(ch.Id) ? ch.Name + " · файл" : ch.Name + " · синтез";
    }

    private void BuildAmbientRows()
    {
        if (AmbientRows.Children.Count > 0) return;
        foreach (var ch in AmbientMixerService.Channels)
        {
            var id = ch.Id;
            var slider = new Views.Scrubber
            {
                Minimum = 0,
                Maximum = 100,
                Step = 1,
                Label = AmbientChannelLabel(ch),
                Format = v => $"{v:0}%",
                Margin = new Thickness(0, 0, 0, 6),
                Value = _ambient.GetLevel(id),
            };
            slider.ValueChanged += (_, e) =>
            {
                if (_ambientUiLoading) return;
                int v = Math.Clamp((int)Math.Round(e.NewValue), 0, 100);
                _settings.AmbientLevels[id] = v;
                _ambient.SetLevel(id, v);
                if (v > 0 && !_ambient.IsPlaying) _ambient.SetPlaying(true);
                _settings.Save();
                RefreshAmbientPlayState();
            };
            _ambientSliders[id] = slider;
            AmbientRows.Children.Add(slider);
        }

        AmbientPresetsRow.Children.Clear();
        foreach (var preset in AmbientMixerService.Presets)
        {
            var p = preset;
            var btn = new Button
            {
                Style = (Style)FindResource("ToolChip"),
                Content = L.T(p.Name),
                Margin = new Thickness(0, 0, 6, 4),
            };
            btn.Click += (_, _) =>
            {
                _settings.AmbientLevels = new Dictionary<string, int>(p.Levels);
                _ambient.ApplyLevels(p.Levels);
                _ambient.SetPlaying(true);
                _settings.Save();
                RefreshAmbientUi();
            };
            AmbientPresetsRow.Children.Add(btn);
        }
    }

    private void RefreshAmbientUi()
    {
        _ambientUiLoading = true;
        AmbientMasterSlider.Label = L.T("Общая громкость");
        AmbientMasterSlider.Format = v => $"{v:0}%";
        AmbientMasterSlider.Value = Math.Clamp(_settings.AmbientMasterVolume, 0, 100);
        foreach (var ch in AmbientMixerService.Channels)
        {
            if (_ambientSliders.TryGetValue(ch.Id, out var slider))
            {
                slider.Label = AmbientChannelLabel(ch);
                slider.Value = _ambient.GetLevel(ch.Id);
            }
        }
        var (have, total) = AmbientMixerService.CountDownloaded();
        AmbientDownloadButton.Content = _ambientDownloading
            ? L.T("Загрузка…")
            : have >= total
                ? L.F("Звуки: {0}/{1}", have, total)
                : L.F("Скачать звуки ({0}/{1})", have, total);
        AmbientDownloadButton.IsEnabled = !_ambientDownloading;
        _ambientUiLoading = false;
        RefreshAmbientPlayState();
    }

    private void RefreshAmbientPlayState()
    {
        bool playing = _ambient.IsPlaying;
        AmbientPlayButton.Content = playing ? "Пауза" : "Играть";
        AmbientToggleButton.Opacity = playing ? 1.0 : 0.72;
    }

    private void AmbientToggle_Click(object sender, RoutedEventArgs e)
    {
        bool show = AmbientPanel.Visibility != Visibility.Visible;
        AmbientPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show)
        {
            BuildAmbientRows();
            RefreshAmbientUi();
        }
        Remeasure();
    }

    private void AmbientPlay_Click(object sender, RoutedEventArgs e)
    {
        if (!_ambient.HasActiveChannel && !_ambient.IsPlaying)
        {
            var def = AmbientMixerService.Presets[0].Levels;
            _settings.AmbientLevels = new Dictionary<string, int>(def);
            _ambient.ApplyLevels(def);
            _ambient.SetPlaying(true);
            _settings.Save();
            RefreshAmbientUi();
            return;
        }
        _ambient.TogglePlay();
        RefreshAmbientPlayState();
    }

    private void AmbientReset_Click(object sender, RoutedEventArgs e)
    {
        _settings.AmbientLevels.Clear();
        _ambient.ResetLevels();
        _settings.Save();
        RefreshAmbientUi();
    }

    private async void AmbientDownload_Click(object sender, RoutedEventArgs e)
    {
        if (_ambientDownloading) return;
        _ambientDownloading = true;
        AmbientDownloadButton.IsEnabled = false;
        AmbientStatusText.Visibility = Visibility.Visible;
        AmbientStatusText.Text = L.T("Подключаюсь к серверу…");

        var progress = new Progress<string>(msg => AmbientStatusText.Text = msg);
        try
        {
            var (ok, fail) = await AmbientMixerService.DownloadAllAsync(progress);
            _ambient.ReloadLocalFiles();
            AmbientStatusText.Text = fail == 0
                ? L.F("Готово: загружено {0} аудиолупов (~9 МБ)", ok)
                : L.F("Загружено {0}, ошибок: {1}. Недостающие работают в режиме синтеза.", ok, fail);
        }
        catch (Exception ex)
        {
            AmbientStatusText.Text = L.F("Ошибка загрузки: {0}", ex.Message);
        }
        finally
        {
            _ambientDownloading = false;
            RefreshAmbientUi();
            Remeasure();
        }
    }

    private void AmbientPickCustom_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("Выберите файл эмбиента"),
            Filter = L.T("Аудио (MP3, WAV)") + "|*.mp3;*.wav",
        };
        if (!RunWithModalDialog(() => dlg.ShowDialog() == true)) return;
        try
        {
            if (AmbientMixerService.ImportCustomFile(dlg.FileName) != null)
            {
                _ambient.ReloadLocalFiles();
                _settings.AmbientLevels["custom"] = Math.Max(45, _ambient.GetLevel("custom"));
                _ambient.SetLevel("custom", _settings.AmbientLevels["custom"]);
                _ambient.SetPlaying(true);
                _settings.Save();
                AmbientStatusText.Visibility = Visibility.Visible;
                AmbientStatusText.Text = L.F("Загружен свой файл: {0}", Path.GetFileName(dlg.FileName));
                RefreshAmbientUi();
                Remeasure();
            }
        }
        catch (Exception ex)
        {
            AmbientStatusText.Visibility = Visibility.Visible;
            AmbientStatusText.Text = L.F("Не удалось импортировать файл: {0}", ex.Message);
        }
    }

    private void AmbientFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = AmbientMixerService.AmbientDir;
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Write("ambient: open folder: " + ex.Message);
        }
    }

    private void AmbientMaster_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_ambientUiLoading) return;
        int v = Math.Clamp((int)Math.Round(e.NewValue), 0, 100);
        _settings.AmbientMasterVolume = v;
        _ambient.MasterVolume = v;
        _settings.Save();
    }
}
