using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Caffeine (Keep Awake) UI inside the System tab and folded pill indicator.
/// </summary>
public partial class MainWindow
{
    private readonly CaffeineService _caffeine = new();
    private static readonly SolidColorBrush CaffeineRingBrush = new(Color.FromRgb(0xFF, 0x9F, 0x0A));
    private bool _caffeineUiLoading;

    static MainWindow()
    {
        CaffeineRingBrush.Freeze();
    }

    private void InitCaffeine()
    {
        _caffeine.Changed += () => Dispatcher.BeginInvoke(() =>
        {
            RefreshCaffeineUi();
            UpdateLive();
        });
        RefreshCaffeineUi();
    }

    private void RefreshCaffeineUi()
    {
        if (CaffeineToggle == null) return;
        _caffeineUiLoading = true;
        bool active = _caffeine.Active;
        CaffeineToggle.IsChecked = active;
        if (active)
        {
            var left = _caffeine.Remaining();
            CaffeineStatus.Text = left is null
                ? L.T("Активен · экран не погаснет (∞)")
                : L.F("Активен · осталось {0}", CaffeineService.FormatRemaining(left));
            CaffeineStatus.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        }
        else
        {
            CaffeineStatus.Text = L.T("Выключен · обычный сон Windows");
            CaffeineStatus.SetResourceReference(TextBlock.ForegroundProperty, "Fg3");
        }

        int sel = active ? _caffeine.DurationMinutes : _settings.CaffeineDefaultMinutes;
        foreach (var rb in CaffeineDurationRow.Children.OfType<RadioButton>())
            rb.IsChecked = rb.Tag is string tag && int.TryParse(tag, out int m) && m == sel;
        _caffeineUiLoading = false;
    }

    private void CaffeineToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_caffeineUiLoading) return;
        if (CaffeineToggle.IsChecked == true)
            _caffeine.Start(_settings.CaffeineDefaultMinutes);
        else
            _caffeine.Stop();
        RefreshCaffeineUi();
    }

    private void CaffeineDuration_Checked(object sender, RoutedEventArgs e)
    {
        if (_caffeineUiLoading || sender is not RadioButton { Tag: string tag } || !int.TryParse(tag, out int mins))
            return;
        _settings.CaffeineDefaultMinutes = mins;
        _settings.Save();
        if (_caffeine.Active) _caffeine.Start(mins);
        RefreshCaffeineUi();
    }

    private string CaffeinePillText()
    {
        var left = _caffeine.Remaining();
        return left is null ? L.T("Не спать · ∞") : L.F("Не спать · {0}", CaffeineService.FormatRemaining(left));
    }
}
