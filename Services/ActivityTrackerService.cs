using System.Text.Json;
using Microsoft.Win32;

namespace DynamicIsland.Services;

/// <summary>
/// Zero-bloat ActivityWatch-style foreground window &amp; AFK tracker backed by <see cref="ActivityDb"/>.
/// Merges identical heartbeats in memory and flushes in a single SQLite transaction every 60s, on lock/sleep,
/// and on exit. Consumes zero CPU/RAM/DB handles while disabled.
/// </summary>
public sealed class ActivityTrackerService : IDisposable
{
    private const int FlushIntervalSeconds = 60;
    private readonly object _lock = new();
    private readonly List<ActivityEventRow> _pending = [];
    private ActivityDb? _db;

    private string _curApp = "";
    private string _curTitle = "";
    private string? _curExtraJson;
    private bool _curAfk;
    private long _curStartTs;
    private long _curLastTs;
    private long _lastFlushTs;
    private long _continuousActiveSec;
    private long _lastBreakReminderTs;
    private bool _locked;
    private bool _running;
    private bool _disposed;

    public bool Running { get { lock (_lock) return _running; } }
    public ActivityDb? Db { get { lock (_lock) return _db; } }

    public int AfkThresholdSeconds { get; set; } = 180;
    public bool IgnoreAfkInFullscreenVideo { get; set; } = true;
    public bool ScrubIncognitoTitles { get; set; } = true;
    public int RetentionDays { get; set; } = 180;
    public int BreakReminderMinutes { get; set; }
    public HashSet<string> ExcludedApps { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Raised when continuous active time crosses <see cref="BreakReminderMinutes"/>.</summary>
    public event Action<int>? BreakDue;

    public void SetExcludedApps(string? csv)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(csv))
        {
            foreach (var raw in csv.Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                set.Add(ActivityCategories.NormalizeApp(raw));
        }
        lock (_lock) ExcludedApps = set;
    }

    public void Start(string? dbPath = null)
    {
        lock (_lock)
        {
            if (_disposed || _running) return;
            _db ??= new ActivityDb(dbPath);
            if (RetentionDays > 0) _db.PruneRawEvents(RetentionDays);
            _running = true;
            _lastFlushTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
        }
    }

    public void Stop()
    {
        ActivityDb? db;
        lock (_lock)
        {
            if (!_running) return;
            _running = false;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            CommitCurrentLocked(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            FlushLocked();
            db = _db;
            _db = null;
        }
        db?.Dispose();
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionLogoff)
        {
            lock (_lock)
            {
                _locked = true;
                RecordHeartbeatLocked("lockapp", "", isAfk: true, now);
                FlushLocked();
            }
        }
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.SessionLogon)
        {
            lock (_lock) _locked = false;
        }
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend)
        {
            lock (_lock)
            {
                CommitCurrentLocked(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                FlushLocked();
                _curApp = "";
                _curStartTs = 0;
            }
        }
    }

    /// <summary>Feeds one heartbeat (called from MainWindow's existing WatchFrontApp/tick loop).</summary>
    public void Heartbeat(string? rawApp, string? rawTitle, double idleSeconds, bool isFullscreenMedia = false, long? unixNow = null)
    {
        int? notifyBreakMinutes = null;
        lock (_lock)
        {
            if (!_running || _disposed) return;
            long now = unixNow ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (_locked)
            {
                RecordHeartbeatLocked("lockapp", "", isAfk: true, now);
                return;
            }

            var app = ActivityCategories.NormalizeApp(rawApp);
            if (ExcludedApps.Contains(app))
            {
                // Skip excluded apps completely — commit previous interval and do not store this one.
                CommitCurrentLocked(now);
                _curApp = "";
                _curTitle = "";
                _curExtraJson = null;
                _curStartTs = 0;
                return;
            }

            bool isAfk = idleSeconds >= Math.Max(30, AfkThresholdSeconds)
                         && !(IgnoreAfkInFullscreenVideo && isFullscreenMedia);

            string title = (rawTitle ?? "").Trim();
            string? extraJson = null;
            if (ScrubIncognitoTitles && ActivityCategories.IsIncognitoTitle(title))
            {
                title = L.T("Приватное окно");
            }
            else if (ActivityCategories.IsBrowser(app))
            {
                var (clean, domain) = ActivityCategories.ParseBrowserTitle(app, title);
                title = clean;
                if (domain != null)
                    extraJson = JsonSerializer.Serialize(new { domain });
            }

            long stepSec = _curLastTs > 0 ? Math.Clamp(now - _curLastTs, 0, 10) : 0;
            if (isAfk)
            {
                _continuousActiveSec = 0;
            }
            else
            {
                _continuousActiveSec += stepSec;
                if (BreakReminderMinutes > 0
                    && _continuousActiveSec >= BreakReminderMinutes * 60L
                    && now - _lastBreakReminderTs >= BreakReminderMinutes * 60L)
                {
                    _lastBreakReminderTs = now;
                    notifyBreakMinutes = (int)(_continuousActiveSec / 60);
                }
            }

            RecordHeartbeatLocked(app, title, isAfk, now, extraJson);
            if (now - _lastFlushTs >= FlushIntervalSeconds)
                QueueBackgroundFlushLocked();
        }

        if (notifyBreakMinutes is int mins)
            BreakDue?.Invoke(mins);
    }

    private void QueueBackgroundFlushLocked()
    {
        if (_pending.Count == 0 || _db == null) return;
        var batch = _pending.ToArray();
        var db = _db;
        _pending.Clear();
        _lastFlushTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        _ = Task.Run(() =>
        {
            try { db.FlushEvents(batch); }
            catch (Exception ex) { Log.Write("activity pulse flush: " + ex.Message); }
        });
    }

    private void RecordHeartbeatLocked(string app, string title, bool isAfk, long now, string? extraJson = null)
    {
        bool sameState = _curStartTs > 0
                         && string.Equals(_curApp, app, StringComparison.Ordinal)
                         && string.Equals(_curTitle, title, StringComparison.Ordinal)
                         && _curAfk == isAfk
                         && now - _curLastTs <= 30;

        if (sameState)
        {
            _curLastTs = Math.Max(_curLastTs, now);
            return;
        }

        CommitCurrentLocked(now);
        _curApp = app;
        _curTitle = title;
        _curExtraJson = extraJson;
        _curAfk = isAfk;
        _curStartTs = now;
        _curLastTs = now;
    }

    private void CommitCurrentLocked(long now)
    {
        if (_curStartTs <= 0 || string.IsNullOrEmpty(_curApp)) return;
        long end = now > _curLastTs && now - _curLastTs <= 15 ? now : _curLastTs;
        int dur = (int)Math.Clamp(end - _curStartTs, 0, 86400);
        if (dur > 0)
        {
            _pending.Add(new ActivityEventRow(0, ActivityDb.WindowBucketId, _curStartTs, dur, _curApp, _curTitle, _curAfk, null, _curExtraJson));
            _pending.Add(new ActivityEventRow(0, ActivityDb.AfkBucketId, _curStartTs, dur, "", "", _curAfk, null));
        }
        _curStartTs = 0;
        _curLastTs = 0;
    }

    /// <summary>Commits the in-flight interval and flushes all pending rows into SQLite immediately.</summary>
    public void Flush()
    {
        lock (_lock)
        {
            if (!_running || _db == null) return;
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var keepApp = _curApp;
            var keepTitle = _curTitle;
            var keepExtra = _curExtraJson;
            var keepAfk = _curAfk;
            bool hadActive = _curStartTs > 0 && !string.IsNullOrEmpty(keepApp);

            CommitCurrentLocked(now);
            FlushLocked();

            if (hadActive)
            {
                _curApp = keepApp;
                _curTitle = keepTitle;
                _curExtraJson = keepExtra;
                _curAfk = keepAfk;
                _curStartTs = now;
                _curLastTs = now;
            }
        }
    }

    private void FlushLocked()
    {
        if (_pending.Count == 0 || _db == null) return;
        var batch = _pending.ToArray();
        _pending.Clear();
        _lastFlushTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        try { _db.FlushEvents(batch); }
        catch (Exception ex) { Log.Write("activity pulse flush: " + ex.Message); }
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
