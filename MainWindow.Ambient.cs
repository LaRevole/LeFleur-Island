using System.Windows;
using System.Windows.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Compact procedural ambient sound mixer panel inside the Music tab.
/// </summary>
public partial class MainWindow
{
    private readonly AmbientMixerService _ambient = new();
    private readonly Dictionary<string, Views.Scrubber> _ambientSliders = new(StringComparer.OrdinalIgnoreCase);
    private bool _ambientUiLoading;

    private void InitAmbientMixer()
    {
        _ambient.MasterVolume = Math.Clamp(_settings.AmbientMasterVolume, 0, 100);
        if (_settings.AmbientLevels.Count > 0)
            _ambient.ApplyLevels(_settings.AmbientLevels);
        BuildAmbientRows();
        RefreshAmbientUi();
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
                Label = ch.Name,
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
        foreach (var (id, slider) in _ambientSliders)
            slider.Value = _ambient.GetLevel(id);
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
            // First click with no channels set starts the cozy rain+fire default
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

    private void AmbientMaster_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_ambientUiLoading) return;
        int v = Math.Clamp((int)Math.Round(e.NewValue), 0, 100);
        _settings.AmbientMasterVolume = v;
        _ambient.MasterVolume = v;
        _settings.Save();
    }
}
