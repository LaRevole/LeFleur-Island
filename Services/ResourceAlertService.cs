namespace DynamicIsland.Services;

/// <summary>
/// Pure evaluator for high CPU/GPU temperature (85°C warning, 95°C critical)
/// and critical RAM usage (>= 99%) alerts shown outside the island via KeyPill.
/// Includes hysteresis and cooldowns to avoid alert spam.
/// </summary>
public sealed class ResourceAlertService
{
    public const double TempWarnCelsius = 85.0;
    public const double TempCritCelsius = 95.0;
    public const double TempResetCelsius = 80.0;
    public const double RamCritPercent = 99.0;
    public const double RamResetPercent = 95.0;
    private static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(2);

    public sealed record ResourceAlert(
        string Kind,
        string Glyph,
        string Title,
        string Sub,
        string ColorHex,
        double Level);

    private sealed class TrackState
    {
        public int Level; // 0 = normal, 1 = warn, 2 = crit
        public DateTime LastSentUtc;
    }

    private readonly TrackState _cpu = new();
    private readonly TrackState _gpu = new();
    private readonly TrackState _ram = new();

    public List<ResourceAlert> Evaluate(double? cpuTemp, double? gpuTemp, double ramPercent, DateTime utcNow)
    {
        var alerts = new List<ResourceAlert>();

        CheckTemp(_cpu, "cpu", "\uE9CA", L.T("Температура ЦП"), cpuTemp, utcNow, alerts);
        CheckTemp(_gpu, "gpu", "\uE7FC", L.T("Температура ГПУ"), gpuTemp, utcNow, alerts);

        if (ramPercent >= RamCritPercent)
        {
            if (_ram.Level < 2 || utcNow - _ram.LastSentUtc >= Cooldown)
            {
                _ram.Level = 2;
                _ram.LastSentUtc = utcNow;
                alerts.Add(new ResourceAlert(
                    "ram",
                    "\uE950",
                    L.T("Критическая ОЗУ"),
                    $"{Math.Clamp(ramPercent, 0, 100):0}%",
                    "#FF453A",
                    Math.Clamp(ramPercent / 100.0, 0, 1)));
            }
        }
        else if (ramPercent < RamResetPercent)
        {
            _ram.Level = 0;
        }

        return alerts;
    }

    private static void CheckTemp(
        TrackState state, string kind, string glyph, string title, double? temp, DateTime utcNow, List<ResourceAlert> outList)
    {
        if (temp is not { } t || !double.IsFinite(t) || t <= 0) return;

        int level = t >= TempCritCelsius ? 2 : t >= TempWarnCelsius ? 1 : 0;
        if (level == 0)
        {
            if (t < TempResetCelsius) state.Level = 0;
            return;
        }

        bool escalated = level > state.Level;
        bool cooldownPassed = utcNow - state.LastSentUtc >= Cooldown;
        if (escalated || cooldownPassed)
        {
            state.Level = level;
            state.LastSentUtc = utcNow;
            var color = level >= 2 ? "#FF453A" : "#FF9F0A";
            outList.Add(new ResourceAlert(
                kind,
                glyph,
                title,
                $"{t:0}°C",
                color,
                Math.Clamp(t / 100.0, 0, 1)));
        }
    }
}
