namespace DynamicIsland.Services;

/// <summary>
/// Tracks disposables and cleanup callbacks attached to one built widget view (event unsubscriptions,
/// timers, animations). Safe to dispose multiple times and ignores individual cleanup failures.
/// </summary>
public sealed class WidgetCleanup : IDisposable
{
    private List<Action>? _actions;
    private bool _disposed;

    public bool IsDisposed => _disposed;

    public void Add(Action action)
    {
        if (_disposed) { SafeRun(action); return; }
        (_actions ??= []).Add(action);
    }

    public void Add(IDisposable disposable) => Add(disposable.Dispose);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var list = _actions;
        _actions = null;
        if (list == null) return;
        for (int i = list.Count - 1; i >= 0; i--)
            SafeRun(list[i]);
    }

    private static void SafeRun(Action action)
    {
        try { action(); }
        catch (Exception ex) { Log.Write("widget cleanup: " + ex.GetType().Name + ": " + ex.Message); }
    }
}

/// <summary>
/// Pure scheduling policy for desktop widgets: event topics, polling intervals, and dirty-flag dispatch.
/// Keeps widgets responsive on real data changes while eliminating unnecessary 1 Hz polling.
/// </summary>
public static class WidgetSchedule
{
    public static TimeSpan IntervalFor(string id) => id switch
    {
        "calc" or "actions" or "breathe" or "water" or "volume" or "focus"
            or "todo" or "notes" or "launcher" or "folder" => Timeout.InfiniteTimeSpan,
        "music" or "clock" or "timer" or "stopwatch" => TimeSpan.FromSeconds(1),
        "cpu" or "gpu" or "ram" or "net" or "system" => TimeSpan.FromSeconds(2),
        "top" or "photos" => TimeSpan.FromSeconds(5),
        "disk" or "battery" => TimeSpan.FromSeconds(15),
        "clipboard" or "calendar" or "reminders" or "month" or "worldclock"
            or "countdown" or "sun" or "moon" or "tree" => TimeSpan.FromSeconds(30),
        _ => TimeSpan.FromSeconds(5),
    };

    public static string[] TopicsFor(string id) => id switch
    {
        "music" => ["media", "audio", "lyrics"],
        "weather" or "sun" => ["weather"],
        "calendar" or "reminders" or "month" => ["calendar"],
        "todo" => ["todos"],
        "notes" => ["notes"],
        "clipboard" => ["clipboard"],
        "timer" or "stopwatch" or "clock" => ["timer"],
        "focus" => ["focus"],
        "volume" => ["audio"],
        "launcher" => ["dock"],
        "folder" => ["folder"],
        "photos" => ["photos"],
        "cpu" or "gpu" or "ram" or "net" or "system" or "top" => ["stats"],
        "water" => ["water"],
        "countdown" => ["countdown"],
        _ => [],
    };

    public static bool MatchesTopic(string widgetId, string topic) =>
        Array.Exists(TopicsFor(widgetId), t => string.Equals(t, topic, StringComparison.OrdinalIgnoreCase));

    /// <summary>Per-instance runtime state controlling when a widget updater runs.</summary>
    public sealed class Entry(string id, Action update, TimeSpan interval, string[] topics, WidgetCleanup cleanup)
    {
        public string Id { get; } = id;
        public Action Update { get; } = update;
        public TimeSpan Interval { get; set; } = interval;
        public string[] Topics { get; } = topics;
        public WidgetCleanup Cleanup { get; } = cleanup;
        public bool Dirty { get; private set; } = true;
        public DateTime NextDueUtc { get; private set; } = DateTime.MinValue;

        public void Invalidate() => Dirty = true;

        public bool Matches(string topic) =>
            Array.Exists(Topics, t => string.Equals(t, topic, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Dirty (event-driven) updates run immediately even if the host is paused so data is never stale.
        /// Periodic polling only runs when visible (not paused) and the interval has elapsed.
        /// </summary>
        public bool IsDue(DateTime nowUtc, bool paused)
        {
            if (Dirty) return true;
            if (paused) return false;
            if (Interval == Timeout.InfiniteTimeSpan) return false;
            return nowUtc >= NextDueUtc;
        }

        public void MarkUpdated(DateTime nowUtc, TimeSpan? nextInterval = null)
        {
            Dirty = false;
            var step = nextInterval ?? Interval;
            NextDueUtc = step == Timeout.InfiniteTimeSpan ? DateTime.MaxValue : nowUtc + step;
        }
    }
}
