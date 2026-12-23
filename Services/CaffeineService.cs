using System.Runtime.InteropServices;

namespace DynamicIsland.Services;

/// <summary>
/// Keeps the PC and display awake (Caffeine) using Win32 <c>SetThreadExecutionState</c>.
/// Supports timed durations (30m, 1h, 3h) and indefinite mode, always restoring normal sleep on Stop/Dispose.
/// </summary>
public sealed class CaffeineService : IDisposable
{
    private const uint ES_CONTINUOUS = 0x80000000;
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;
    private const uint ES_DISPLAY_REQUIRED = 0x00000002;

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint esFlags);

    private readonly object _lock = new();
    private readonly Action<bool>? _applyOsState;
    private bool _active;
    private bool _disposed;
    private int _durationMinutes;
    private DateTimeOffset? _endsAtUtc;

    public event Action? Changed;

    public static readonly (int Minutes, string Label)[] Presets =
    [
        (30, "30 мин"),
        (60, "1 ч"),
        (180, "3 ч"),
        (0, "∞"),
    ];

    public CaffeineService() : this(applyOsState: null) { }

    internal CaffeineService(Action<bool>? applyOsState)
    {
        _applyOsState = applyOsState;
    }

    public bool Active { get { lock (_lock) return _active; } }
    public int DurationMinutes { get { lock (_lock) return _durationMinutes; } }
    public DateTimeOffset? EndsAtUtc { get { lock (_lock) return _endsAtUtc; } }

    public TimeSpan? Remaining(DateTimeOffset? nowUtc = null)
    {
        lock (_lock)
        {
            if (!_active || _endsAtUtc is not { } end) return null;
            var left = end - (nowUtc ?? DateTimeOffset.UtcNow);
            return left <= TimeSpan.Zero ? TimeSpan.Zero : left;
        }
    }

    public double Progress(DateTimeOffset? nowUtc = null)
    {
        lock (_lock)
        {
            if (!_active || _endsAtUtc is not { } end || _durationMinutes <= 0) return 1.0;
            var left = (end - (nowUtc ?? DateTimeOffset.UtcNow)).TotalSeconds;
            return Math.Clamp(left / (_durationMinutes * 60.0), 0.0, 1.0);
        }
    }

    public void Start(int minutes, DateTimeOffset? nowUtc = null)
    {
        minutes = Math.Max(0, minutes);
        lock (_lock)
        {
            if (_disposed) return;
            _active = true;
            _durationMinutes = minutes;
            _endsAtUtc = minutes > 0 ? (nowUtc ?? DateTimeOffset.UtcNow).AddMinutes(minutes) : null;
        }
        ApplyState(keepAwake: true);
        Changed?.Invoke();
    }

    public void Stop()
    {
        bool was;
        lock (_lock)
        {
            was = _active;
            _active = false;
            _endsAtUtc = null;
        }
        if (was)
        {
            ApplyState(keepAwake: false);
            Changed?.Invoke();
        }
    }

    public void Toggle(int defaultMinutes)
    {
        if (Active) Stop();
        else Start(defaultMinutes);
    }

    public bool Tick(DateTimeOffset? nowUtc = null)
    {
        bool expired = false;
        lock (_lock)
        {
            if (_active && _endsAtUtc is { } end && (nowUtc ?? DateTimeOffset.UtcNow) >= end)
            {
                _active = false;
                _endsAtUtc = null;
                expired = true;
            }
        }
        if (expired)
        {
            ApplyState(keepAwake: false);
            Changed?.Invoke();
        }
        return expired;
    }

    public static string FormatRemaining(TimeSpan? remaining)
    {
        if (remaining is not { } left) return "∞";
        if (left <= TimeSpan.Zero) return "0:00";
        return left.TotalHours >= 1
            ? $"{(int)left.TotalHours}:{left.Minutes:00}:{left.Seconds:00}"
            : $"{(int)left.TotalMinutes}:{left.Seconds:00}";
    }

    private void ApplyState(bool keepAwake)
    {
        if (_applyOsState != null)
        {
            _applyOsState(keepAwake);
            return;
        }
        try
        {
            uint flags = keepAwake
                ? ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED
                : ES_CONTINUOUS;
            SetThreadExecutionState(flags);
        }
        catch (Exception ex)
        {
            Log.Write("caffeine: " + ex.Message);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
        }
        Stop();
    }
}
