using System.Windows;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Built-in RAM cleanup controls inside the System tab plus optional threshold-based auto-clean.
/// Zero PDH/WMI overhead (reads GlobalMemoryStatusEx directly).
/// </summary>
public partial class MainWindow
{
    private bool _memCleanBusy;
    private bool _memCleanUiLoading;
    private DateTime? _lastAutoCleanUtc;
    private static readonly int[] AutoCleanThresholds = [85, 90, 95];

    private MemoryCleanerService.Options CurrentMemoryCleanOptions() => new(
        WorkingSet: _settings.MemoryCleanWorkingSet,
        SystemFileCache: _settings.MemoryCleanSystemFileCache,
        LowPriorityStandby: _settings.MemoryCleanLowPriorityStandby,
        ModifiedFileCache: _settings.MemoryCleanModifiedFileCache,
        RegistryCache: _settings.MemoryCleanRegistryCache,
        CombineMemoryLists: _settings.MemoryCleanCombineLists);

    private void RefreshMemoryCleanUi()
    {
        if (RamCleanStatusText == null) return;
        _memCleanUiLoading = true;
        try
        {
            var snap = MemoryCleanerService.ReadMemory();
            RamCleanStatusText.Text = snap.TotalBytes > 0
                ? L.F("{0:0.0} / {1:0} ГБ · {2}%", snap.UsedGb, snap.TotalGb, snap.Percent)
                : "—";

            MemoryAutoCleanSwitch.IsChecked = _settings.MemoryAutoClean;
            MemoryAutoCleanThresholdBtn.Content = $"{Math.Clamp(_settings.MemoryAutoCleanThreshold, 70, 98)}%";

            MemCleanWorkingSetCb.IsChecked = _settings.MemoryCleanWorkingSet;
            MemCleanSystemFileCacheCb.IsChecked = _settings.MemoryCleanSystemFileCache;
            MemCleanLowPriorityStandbyCb.IsChecked = _settings.MemoryCleanLowPriorityStandby;
            MemCleanModifiedFileCacheCb.IsChecked = _settings.MemoryCleanModifiedFileCache;
            MemCleanRegistryCacheCb.IsChecked = _settings.MemoryCleanRegistryCache;
            MemCleanCombineListsCb.IsChecked = _settings.MemoryCleanCombineLists;

            bool elevated = MemoryCleanerService.IsElevated();
            MemCleanPrivilegeNote.Text = elevated
                ? L.T("Права администратора активны — доступны все выбранные области очистки.")
                : L.T("Без прав администратора выполняется мягкая очистка рабочего набора. Для системных кэшей запустите LFI от администратора.");
        }
        finally
        {
            _memCleanUiLoading = false;
        }
    }

    private void MemoryCleanToggleOptions_Click(object sender, RoutedEventArgs e)
    {
        MemoryCleanOptionsPanel.Visibility = MemoryCleanOptionsPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        if (SystemPage.IsVisible) Remeasure();
    }

    private void MemoryCleanOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_memCleanUiLoading) return;
        _settings.MemoryAutoClean = MemoryAutoCleanSwitch.IsChecked == true;
        _settings.MemoryCleanWorkingSet = MemCleanWorkingSetCb.IsChecked == true;
        _settings.MemoryCleanSystemFileCache = MemCleanSystemFileCacheCb.IsChecked == true;
        _settings.MemoryCleanLowPriorityStandby = MemCleanLowPriorityStandbyCb.IsChecked == true;
        _settings.MemoryCleanModifiedFileCache = MemCleanModifiedFileCacheCb.IsChecked == true;
        _settings.MemoryCleanRegistryCache = MemCleanRegistryCacheCb.IsChecked == true;
        _settings.MemoryCleanCombineLists = MemCleanCombineListsCb.IsChecked == true;
        _settings.Save();
    }

    private void MemoryAutoCleanThreshold_Click(object sender, RoutedEventArgs e)
    {
        int cur = _settings.MemoryAutoCleanThreshold;
        int idx = Array.IndexOf(AutoCleanThresholds, cur);
        _settings.MemoryAutoCleanThreshold = AutoCleanThresholds[(idx + 1) % AutoCleanThresholds.Length];
        _settings.Save();
        MemoryAutoCleanThresholdBtn.Content = $"{_settings.MemoryAutoCleanThreshold}%";
    }

    private void MemoryCleanNow_Click(object sender, RoutedEventArgs e) =>
        _ = RunMemoryCleanAsync(manual: true);

    private async Task RunMemoryCleanAsync(bool manual)
    {
        if (_memCleanBusy) return;
        var opts = CurrentMemoryCleanOptions();
        if (!opts.AnySelected)
        {
            if (manual) ShowKeyPill("\uE74D", L.T("Выберите хотя бы одну область очистки"), L.T("Очистка ОЗУ"), null, kind: "ramclean");
            return;
        }

        _memCleanBusy = true;
        if (MemoryCleanNowBtn != null) MemoryCleanNowBtn.IsEnabled = false;
        try
        {
            var result = await Task.Run(() => MemoryCleanerService.Clean(opts));
            if (!manual) _lastAutoCleanUtc = DateTime.UtcNow;

            var freed = MemoryCleanerService.FormatFreedAmount(result.FreedBytes);
            var sub = result.Elevated
                ? $"{result.Before.Percent}% → {result.After.Percent}%"
                : $"{result.Before.Percent}% → {result.After.Percent}% · " + L.T("мягкий режим");

            Log.Write($"ram clean: manual={manual} elevated={result.Elevated} freed={freed} {result.Before.Percent}%->{result.After.Percent}% applied=[{string.Join(", ", result.AreasApplied)}]");

            if (!_invulnerable || manual)
            {
                var accent = ResolvePluginBrush("#BF5AF2").Color;
                ShowKeyPill("\uE950", L.F("Очищено {0} ОЗУ", freed), sub, accent, kind: "ramclean");
            }

            if (SystemPage.IsVisible) RefreshMemoryCleanUi();
        }
        catch (Exception ex)
        {
            Log.Write("ram clean: " + ex.GetType().Name + ": " + ex.Message);
            if (manual) ShowKeyPill("\uE783", L.T("Не удалось очистить ОЗУ"), ex.Message, null, kind: "ramclean");
        }
        finally
        {
            _memCleanBusy = false;
            if (MemoryCleanNowBtn != null) MemoryCleanNowBtn.IsEnabled = true;
        }
    }

    private void MaybeAutoCleanMemory()
    {
        if (!_settings.MemoryAutoClean || _memCleanBusy || Settings.Safe) return;
        var snap = MemoryCleanerService.ReadMemory();
        if (snap.TotalBytes == 0) return;
        if (!MemoryCleanerService.ShouldAutoClean(
                _settings.MemoryAutoClean,
                snap.Percent,
                _settings.MemoryAutoCleanThreshold,
                DateTime.UtcNow,
                _lastAutoCleanUtc))
            return;
        _ = RunMemoryCleanAsync(manual: false);
    }

    private void UpdateSystemLoadsVisibility()
    {
        bool show = _settings.HardwareMonitor || _demoMedia != null;
        var vis = show ? Visibility.Visible : Visibility.Collapsed;
        if (SystemLoads.Visibility != vis)
        {
            SystemLoads.Visibility = vis;
            EvenSystemVerticalGaps();
            if (SystemPage.IsVisible) Remeasure();
        }
    }
}
