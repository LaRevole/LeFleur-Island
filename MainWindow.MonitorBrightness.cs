using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Compact horizontal external monitor brightness tile (DDC/CI) in the System tab.
/// </summary>
public partial class MainWindow
{
    private bool _ddcBusy;
    private readonly Dictionary<int, (DispatcherTimer Timer, int Pending)> _ddcDebounce = [];

    private void RefreshMonitorBrightness_Click(object sender, RoutedEventArgs e) =>
        _ = RefreshMonitorBrightnessAsync();

    private async Task RefreshMonitorBrightnessAsync()
    {
        if (_ddcBusy || MonitorBrightnessList == null) return;
        _ddcBusy = true;
        try
        {
            var monitors = await Task.Run(MonitorBrightnessService.ListMonitors);
            MonitorBrightnessList.Children.Clear();
            if (monitors.Count == 0)
            {
                MonitorBrightnessList.Children.Add(new TextBlock
                {
                    Text = L.T("Внешние DDC/CI-мониторы не найдены"),
                    Style = (Style)FindResource("Muted"),
                    FontSize = 11,
                });
                return;
            }

            foreach (var mon in monitors)
            {
                int idx = mon.Index;
                var row = new Grid { Margin = new Thickness(0, 3, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });

                var nameBlock = new TextBlock
                {
                    Text = mon.Name,
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 0, 8, 0),
                };
                row.Children.Add(nameBlock);

                var pctText = new TextBlock
                {
                    Text = $"{mon.Percent}%",
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 0, 0),
                };
                Grid.SetColumn(pctText, 2);
                row.Children.Add(pctText);

                var slider = new Slider
                {
                    Minimum = 0,
                    Maximum = 100,
                    Value = mon.Percent,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsSnapToTickEnabled = true,
                    TickFrequency = 1,
                };
                slider.ValueChanged += (_, args) =>
                {
                    int val = (int)Math.Round(args.NewValue);
                    pctText.Text = $"{val}%";
                    ScheduleDdcWrite(idx, val);
                };
                Grid.SetColumn(slider, 1);
                row.Children.Add(slider);

                MonitorBrightnessList.Children.Add(row);
            }
        }
        finally
        {
            _ddcBusy = false;
        }
    }

    private void ScheduleDdcWrite(int monitorIndex, int percent)
    {
        if (!_ddcDebounce.TryGetValue(monitorIndex, out var state))
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (_ddcDebounce.TryGetValue(monitorIndex, out var cur))
                {
                    int target = cur.Pending;
                    _ = Task.Run(() => MonitorBrightnessService.SetBrightnessPercent(monitorIndex, target));
                }
            };
            state = (timer, percent);
            _ddcDebounce[monitorIndex] = state;
        }
        else
        {
            _ddcDebounce[monitorIndex] = (state.Timer, percent);
        }
        state.Timer.Stop();
        state.Timer.Start();
    }
}
