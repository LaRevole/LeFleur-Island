using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Caffeine (Keep Awake) button inside the Control Center (right-click chooses duration) and folded pill indicator.
/// </summary>
public partial class MainWindow
{
    private readonly CaffeineService _caffeine = new();
    private static readonly SolidColorBrush CaffeineRingBrush = new(Color.FromRgb(0xFF, 0x9F, 0x0A));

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

    private void RefreshCaffeineUi() => PaintCaffeineToggle();

    private void PaintCaffeineToggle()
    {
        if (!_toggles.ContainsKey("caffeine")) return;
        if (_caffeine.Active)
        {
            var left = _caffeine.Remaining();
            var sub = left is null ? "∞" : CaffeineService.FormatRemaining(left);
            Paint("caffeine", true, sub);
        }
        else
        {
            Paint("caffeine", false, L.T("выкл."));
        }
    }

    private ContextMenu BuildCaffeineMenu()
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) =>
        {
            menu.Items.Clear();
            int sel = _caffeine.Active ? _caffeine.DurationMinutes : _settings.CaffeineDefaultMinutes;
            foreach (var (mins, label) in new[] { (30, L.T("30 мин")), (60, L.T("1 ч")), (180, L.T("3 ч")), (0, L.T("Бессрочно (∞)")) })
            {
                int m = mins;
                var item = new MenuItem { Header = label, IsChecked = sel == m };
                item.Click += (_, _) =>
                {
                    _settings.CaffeineDefaultMinutes = m;
                    _settings.Save();
                    _caffeine.Start(m);
                    RefreshCaffeineUi();
                };
                menu.Items.Add(item);
            }
            if (_caffeine.Active)
            {
                menu.Items.Add(new Separator());
                var off = new MenuItem { Header = L.T("Выключить") };
                off.Click += (_, _) => { _caffeine.Stop(); RefreshCaffeineUi(); };
                menu.Items.Add(off);
            }
        };
        return menu;
    }

    private string CaffeinePillText()
    {
        var left = _caffeine.Remaining();
        return left is null ? L.T("Не спать · ∞") : L.F("Не спать · {0}", CaffeineService.FormatRemaining(left));
    }
}
