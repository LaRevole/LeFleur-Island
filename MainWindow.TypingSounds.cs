using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Keyboard typing sounds (Settings → Notifications → Keyboard sound): preloaded synthesized or custom WAV
/// feedback driven by a lightweight WH_KEYBOARD_LL hook, paused automatically in fullscreen games, calls,
/// and password fields.
/// </summary>
public partial class MainWindow
{
    private TypingSoundService? _typingSounds;

    private void SyncTypingSounds()
    {
        bool want = _settings.TypingSounds && !IsToolRun && !Settings.ReadOnly;
        if (!want)
        {
            _typingSounds?.Stop();
            return;
        }
        _typingSounds ??= new TypingSoundService();
        _typingSounds.SetPack(_settings.TypingSoundPack);
        _typingSounds.Volume = Math.Clamp(_settings.TypingSoundVolume, 5, 100) / 100f;
        _typingSounds.PitchJitter = _settings.TypingSoundPitchJitter;
        _typingSounds.MuteInGames = _settings.TypingSoundMuteInGames;
        _typingSounds.MuteInCalls = _settings.TypingSoundMuteInCalls;
        SyncTypingSoundsState();
        _typingSounds.Start();
    }

    private void SyncTypingSoundsState()
    {
        if (_typingSounds == null) return;
        _typingSounds.MuteInGames = _settings.TypingSoundMuteInGames || _settings.AutoGameMode;
        _typingSounds.InGame = _gameFront || _gameMode || _fullscreenHidden;
        _typingSounds.InCall = _discordInCall || _privacy.Mic.Count > 0 || _voiceRec.IsRecording;
    }

    private void RefreshTypingSoundsUi()
    {
        TypingSoundsSwitch.IsChecked = _settings.TypingSounds;
        TypingSoundsOptions.Visibility = _settings.TypingSounds ? Visibility.Visible : Visibility.Collapsed;
        TypingSoundVolumeSlider.Label = L.T("Громкость клавиш");
        TypingSoundVolumeSlider.Format = v => $"{v:0}%";
        TypingSoundVolumeSlider.Value = Math.Clamp(_settings.TypingSoundVolume, 5, 100);
        TypingSoundJitterSwitch.IsChecked = _settings.TypingSoundPitchJitter;
        TypingSoundMuteGamesSwitch.IsChecked = _settings.TypingSoundMuteInGames;
        TypingSoundMuteCallsSwitch.IsChecked = _settings.TypingSoundMuteInCalls;

        var pack = TypingSoundService.NormalizePackId(_settings.TypingSoundPack);
        foreach (var child in TypingSoundPackChoice.Children.OfType<RadioButton>())
            child.IsChecked = string.Equals(child.Tag as string, pack, StringComparison.OrdinalIgnoreCase);

        TypingSoundCustomHint.Visibility = pack == "custom" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TypingSounds_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsLoading) return;
        _settings.TypingSounds = TypingSoundsSwitch.IsChecked == true;
        _settings.TypingSoundPitchJitter = TypingSoundJitterSwitch.IsChecked == true;
        _settings.TypingSoundMuteInGames = TypingSoundMuteGamesSwitch.IsChecked == true;
        _settings.TypingSoundMuteInCalls = TypingSoundMuteCallsSwitch.IsChecked == true;
        _settings.Save();
        TypingSoundsOptions.Visibility = _settings.TypingSounds ? Visibility.Visible : Visibility.Collapsed;
        SyncTypingSounds();
    }

    private void TypingSoundPack_Checked(object sender, RoutedEventArgs e)
    {
        if (_settingsLoading || sender is not RadioButton { Tag: string id }) return;
        _settings.TypingSoundPack = TypingSoundService.NormalizePackId(id);
        _settings.Save();
        TypingSoundCustomHint.Visibility = _settings.TypingSoundPack == "custom" ? Visibility.Visible : Visibility.Collapsed;
        _typingSounds?.SetPack(_settings.TypingSoundPack, forceReloadCustom: _settings.TypingSoundPack == "custom");
        SyncTypingSounds();
    }

    private void TypingSoundVolume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_settingsLoading || !IsLoaded) return;
        int vol = Math.Clamp((int)Math.Round(e.NewValue), 5, 100);
        if (vol == _settings.TypingSoundVolume) return;
        _settings.TypingSoundVolume = vol;
        if (_typingSounds != null) _typingSounds.Volume = vol / 100f;
        _settings.Save();
    }

    private void TypingSoundPreview_Click(object sender, RoutedEventArgs e)
    {
        _typingSounds ??= new TypingSoundService();
        _typingSounds.Volume = Math.Clamp(_settings.TypingSoundVolume, 5, 100) / 100f;
        _typingSounds.PitchJitter = _settings.TypingSoundPitchJitter;
        _typingSounds.Preview(_settings.TypingSoundPack);
    }

    private void TypingSoundFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = TypingSoundService.CustomSoundsDir;
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Write("typing sounds: open folder: " + ex.Message);
        }
    }
}
