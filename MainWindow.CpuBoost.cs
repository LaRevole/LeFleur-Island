using System.Windows;
using System.Windows.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Processor Performance Boost Mode (PERFBOOSTMODE) controls inside the System tab,
/// separately for AC (plugged in) and DC (battery), with optional auto-reset to Enabled after PC reboot.
/// </summary>
public partial class MainWindow
{
    private bool _cpuBoostUiLoading;

    private void InitCpuBoost()
    {
        long bootEpoch = CpuBoostService.CurrentBootEpochSeconds();
        if (CpuBoostService.ShouldResetForBoot(_settings.CpuBoostLastBootEpoch, bootEpoch, _settings.CpuBoostResetOnBoot))
        {
            if (CpuBoostService.SetBoth(CpuBoostService.ModeEnabled))
                Log.Write("cpu boost: reset AC/DC to Enabled after reboot");
        }
        if (_settings.CpuBoostLastBootEpoch != bootEpoch)
        {
            _settings.CpuBoostLastBootEpoch = bootEpoch;
            _settings.SaveSoon();
        }
        RefreshCpuBoostUi();
    }

    private void RefreshCpuBoostUi()
    {
        if (CpuBoostAcRow == null || CpuBoostDcRow == null) return;
        _cpuBoostUiLoading = true;
        var state = CpuBoostService.Read();
        if (CpuBoostStatus != null)
        {
            CpuBoostStatus.Text = state.Available
                ? L.F("Сеть: {0} · Батарея: {1}", CpuBoostService.ModeName(state.Ac), CpuBoostService.ModeName(state.Dc))
                : L.T("Недоступно в текущей схеме питания");
        }

        foreach (var rb in CpuBoostAcRow.Children.OfType<RadioButton>())
            rb.IsChecked = rb.Tag is string tag && int.TryParse(tag, out int m) && state.Ac == m;
        foreach (var rb in CpuBoostDcRow.Children.OfType<RadioButton>())
            rb.IsChecked = rb.Tag is string tag && int.TryParse(tag, out int m) && state.Dc == m;
        if (CpuBoostResetOnBootToggle != null)
            CpuBoostResetOnBootToggle.IsChecked = _settings.CpuBoostResetOnBoot;
        _cpuBoostUiLoading = false;
    }

    private void CpuBoostAc_Checked(object sender, RoutedEventArgs e)
    {
        if (_cpuBoostUiLoading || sender is not RadioButton { Tag: string tag } || !int.TryParse(tag, out int mode))
            return;
        if (!CpuBoostService.SetAc(mode))
            ShowToast("\uE783", L.T("Не удалось изменить режим"), L.T("Турбобуст (сеть)"));
        RefreshCpuBoostUi();
    }

    private void CpuBoostDc_Checked(object sender, RoutedEventArgs e)
    {
        if (_cpuBoostUiLoading || sender is not RadioButton { Tag: string tag } || !int.TryParse(tag, out int mode))
            return;
        if (!CpuBoostService.SetDc(mode))
            ShowToast("\uE783", L.T("Не удалось изменить режим"), L.T("Турбобуст (батарея)"));
        RefreshCpuBoostUi();
    }

    private void CpuBoostResetOnBoot_Click(object sender, RoutedEventArgs e)
    {
        if (_cpuBoostUiLoading || CpuBoostResetOnBootToggle == null) return;
        _settings.CpuBoostResetOnBoot = CpuBoostResetOnBootToggle.IsChecked == true;
        _settings.Save();
    }
}
