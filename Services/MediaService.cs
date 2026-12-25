using System.IO;
using System.Windows.Media.Imaging;
using global::Windows.Media.Control;
using global::Windows.Storage.Streams;

namespace DynamicIsland.Services;

public sealed record MediaSnapshot(
    string Title,
    string Artist,
    string SourceApp,
    string AppId,
    BitmapImage? Art,
    bool IsPlaying,
    TimeSpan Position,
    DateTimeOffset PositionUpdatedAt,
    TimeSpan Duration)
{
    /// <summary>The album, when the player tells it (lyrics are found more exactly with it).</summary>
    public string Album { get; init; } = "";

    /// <summary>Full local file path, when known (AIMP or built-in local player).</summary>
    public string FilePath { get; init; } = "";

    public TimeSpan CurrentPosition
    {
        get
        {
            var pos = Position;
            if (IsPlaying && PositionUpdatedAt != default)
                pos += DateTimeOffset.Now - PositionUpdatedAt;
            if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
            if (Duration > TimeSpan.Zero && pos > Duration) pos = Duration;
            return pos;
        }
    }
}

/// <summary>
/// Reads "now playing" from any app that reports to Windows media controls
/// (Spotify, Яндекс Музыка, AIMP, browsers, etc.) and controls playback.
/// </summary>
public sealed class MediaService : IDisposable
{
    private readonly object _lock = new();
    private readonly AimpRemote _aimp = new();
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;

    private string _title = "", _artist = "", _source = "", _appId = "", _album = "";
    private LegacyPlayers.Track? _legacy;
    private BitmapImage? _art;
    private bool _playing;
    private TimeSpan _position, _duration;
    private DateTimeOffset _positionAt;
    private bool _useAimp;
    private int _propGen;

    public event Action? Changed;

    private static bool IsAimpSmtc(string? aumid) =>
        !string.IsNullOrEmpty(aumid) && aumid.Contains("aimp", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A session the user picked (the widget's switcher): followed even while another one plays, until it goes away
    /// or has been quiet for half a minute while another one plays.
    /// </summary>
    private string _chosen = "";
    private DateTime _chosenQuietSince;
    private DateTime _lastPlayingAt;
    private volatile bool _stickyFocus;
    private bool _wasAimpPlaying;
    private long _preferWebUntilMs;
    private readonly object _watchedLock = new();
    private readonly Dictionary<GlobalSystemMediaTransportControlsSession, bool> _watchedSessions = new(ReferenceEqualityComparer.Instance);

    internal static bool ShouldSwitchToPlayingCandidate(
        bool currentIsPlaying,
        bool candidateIsPlaying,
        bool stickyFocus,
        bool candidateJustStarted = false)
    {
        if (!candidateIsPlaying) return false;
        if (!currentIsPlaying) return true;
        return candidateJustStarted && !stickyFocus;
    }

    /// <summary>
    /// When true (Karaoke Priority), holds audio focus on the active playing player (e.g. AIMP or a music site)
    /// across transient background sounds and brief buffering gaps until it stops or the user switches players.
    /// </summary>
    public bool StickyFocus { get => _stickyFocus; set => _stickyFocus = value; }

    internal static bool ShouldHoldFocus(
        bool stickyFocus, bool useAimp, bool aimpConnected, bool aimpHasTrack, bool aimpPlaying,
        bool hasSession, bool sessionPlaying, string currentAppId, string? incomingAppId,
        double secondsSinceLastPlaying)
    {
        if (!stickyFocus) return false;
        if (!string.IsNullOrEmpty(incomingAppId) && string.Equals(currentAppId, incomingAppId, StringComparison.OrdinalIgnoreCase))
            return false;
        if (useAimp && aimpConnected && aimpHasTrack)
            return aimpPlaying || secondsSinceLastPlaying <= 8.0;
        if (!useAimp && hasSession)
            return sessionPlaying || secondsSinceLastPlaying <= 8.0;
        return false;
    }

    private bool KeepCurrentFocusLocked(AimpTrack? aimp, bool aimpConnected, string? incomingAppId)
    {
        bool aimpHasTrack = aimpConnected && aimp is { HasTrack: true };
        bool aimpPlaying = aimpHasTrack && aimp!.IsPlaying;
        if ((_useAimp && aimpPlaying) || (!_useAimp && _session != null && _playing))
            _lastPlayingAt = DateTime.UtcNow;
        double quietSec = _lastPlayingAt == default ? double.MaxValue : (DateTime.UtcNow - _lastPlayingAt).TotalSeconds;
        string currentId = _useAimp ? AimpRemote.AppId : _appId;
        return ShouldHoldFocus(_stickyFocus, _useAimp, aimpConnected, aimpHasTrack, aimpPlaying,
            _session != null, _playing, currentId, incomingAppId, quietSec);
    }

    private bool KeepCurrentFocus(string? incomingAppId)
    {
        var aimp = _aimp.Current;
        bool connected = _aimp.IsConnected;
        lock (_lock) return KeepCurrentFocusLocked(aimp, connected, incomingAppId);
    }

    public void SetHostWindow(IntPtr hwnd) => _aimp.SetListenerWindow(hwnd);

    public bool HandleWindowMessage(int msg, IntPtr wParam, IntPtr lParam) =>
        _aimp.HandleWindowMessage(msg, wParam, lParam);

    /// <summary>Every app reporting to Windows media controls now: its media id, a name to show, whether it plays.</summary>
    public IReadOnlyList<(string AppId, string Name, bool Playing)> Sessions()
    {
        var list = new List<(string AppId, string Name, bool Playing)>();
        bool hasAimp = _aimp.IsConnected && _aimp.Current is { HasTrack: true };
        if (_manager != null)
        {
            try
            {
                foreach (var s in _manager.GetSessions())
                {
                    var id = s.SourceAppUserModelId ?? "";
                    if (hasAimp && IsAimpSmtc(id)) continue;
                    list.Add((id, PrettyAppName(id),
                        s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing));
                }
            }
            catch (Exception e) { Log.Write("media sessions: " + e.Message); }
        }
        if (hasAimp && _aimp.Current is { } aimp)
            list.Add((AimpRemote.AppId, "AIMP", aimp.IsPlaying));
        return list;
    }

    /// <summary>Follow this app's session (the widget's switcher).</summary>
    public void Choose(string appId)
    {
        if (appId == AimpRemote.AppId && _aimp.IsConnected)
        {
            lock (_lock) { _chosen = AimpRemote.AppId; _chosenQuietSince = default; _useAimp = true; }
            Changed?.Invoke();
            return;
        }
        var s = _manager?.GetSessions().FirstOrDefault(x => x.SourceAppUserModelId == appId);
        if (s == null) return;
        lock (_lock) { _chosen = appId; _chosenQuietSince = default; _useAimp = false; }
        Attach(s);
    }

    /// <summary>The next session after the one shown (wraps around).</summary>
    public void ChooseNext()
    {
        var list = Sessions();
        if (list.Count < 2) return;
        string curId;
        lock (_lock) curId = _useAimp ? AimpRemote.AppId : _appId;
        int i = list.ToList().FindIndex(x => x.AppId == curId);
        Choose(list[(i + 1) % list.Count].AppId);
    }

    public MediaSnapshot? Current
    {
        get
        {
            lock (_lock)
            {
                if (_useAimp && _aimp.Current is { HasTrack: true } aimp)
                {
                    return new MediaSnapshot(aimp.Title, aimp.Artist, "AIMP", AimpRemote.AppId, aimp.Art,
                        aimp.IsPlaying, aimp.Position, aimp.PositionUpdatedAt, aimp.Duration)
                    {
                        Album = aimp.Album,
                        FilePath = aimp.FileName,
                    };
                }
                if (_session == null)
                {
                    var l = _legacy;
                    return l == null ? null
                        : new MediaSnapshot(l.Title, l.Artist, L.T(l.App), l.App, null, l.Playing,
                            TimeSpan.Zero, default, TimeSpan.Zero);
                }
                return new MediaSnapshot(_title, _artist, _source, _appId, _art, _playing, _position, _positionAt, _duration)
                {
                    Album = _album,
                    FilePath = IsOwn(_appId) ? OwnFileGet?.Invoke() ?? "" : "",
                };
            }
        }
    }

    private DateTime _sessionsLogged = DateTime.MinValue;
    private string _sessionsLast = "";

    /// <summary>Diagnostics: every 10 seconds (and on a change) note which media sessions Windows has.</summary>
    private void LogSessions()
    {
        if (!MusicWebExtras.Debug) return;   // diagnostics only: a log line is a disk write
        if (_manager == null || (DateTime.Now - _sessionsLogged).TotalSeconds < 10) return;
        _sessionsLogged = DateTime.Now;
        try
        {
            var line = string.Join("; ", _manager.GetSessions().Select(s =>
            {
                var state = "?";
                try { state = s.GetPlaybackInfo().PlaybackStatus.ToString(); } catch { }
                return $"{s.SourceAppUserModelId ?? "?"}={state}";
            }));
            if (line == _sessionsLast) return;
            _sessionsLast = line;
            Log.Write("media sessions: " + (line.Length == 0 ? "NONE" : line));
        }
        catch (Exception ex) { Log.Write("media sessions: " + ex.GetType().Name); }
    }

    /// <summary>
    /// Every 2 s: follows the session that plays, picks up AIMP / Winamp when no modern player is active, and reads
    /// the shown session again — Windows' change events for a session sometimes simply stop coming (the island and
    /// the widget then kept an old song, or none), and a player that was restarted leaves a dead session behind.
    /// </summary>
    public void PollLegacy()
    {
        LogSessions();
        _aimp.Poll();

        if (_chosen == AimpRemote.AppId && (!_aimp.IsConnected || (_aimp.Current is not { IsPlaying: true } && HasOtherPlayingSession())))
            _chosen = "";
        else if (_chosen.Length > 0 && _chosen != AimpRemote.AppId && _manager != null)
        {
            try
            {
                var sessions = _manager.GetSessions();
                if (sessions.All(x => x.SourceAppUserModelId != _chosen)) _chosen = "";
                else if (_playing) _chosenQuietSince = default;
                else
                {
                    if (_chosenQuietSince == default) _chosenQuietSince = DateTime.Now;
                    bool other = (_aimp.IsConnected && _aimp.Current is { IsPlaying: true })
                        || sessions.Any(x => x.SourceAppUserModelId != _chosen && !(aimpHasTrackCheck() && IsAimpSmtc(x.SourceAppUserModelId)) && x.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
                    if (other) { Log.Write("media: the chosen player stopped, following the one that plays"); _chosen = ""; }
                }
            }
            catch { _chosen = ""; }
        }
        SyncWatchedSessions();

        bool aimpHasTrackCheck() => _aimp.IsConnected && _aimp.Current is { HasTrack: true };

        var aimp = _aimp.Current;
        bool aimpHasTrack = _aimp.IsConnected && aimp is { HasTrack: true };

        // A web player can recreate its SMTC session on reload/navigation; drop the stale one so we re-attach to the live session.
        if (_manager != null && _session != null && _appId.Length > 0 && !_useAimp)
        {
            try
            {
                if (_manager.GetSessions().All(s => s.SourceAppUserModelId != _appId))
                {
                    var alive = _manager.GetCurrentSession();
                    if (alive != null && !(aimpHasTrack && IsAimpSmtc(alive.SourceAppUserModelId))) Attach(alive);
                    else Attach(null);
                }
            }
            catch (Exception ex) { Log.Write("media: stale: " + ex.GetType().Name); }
        }

        if (!_useAimp) Refresh();

        if (_chosen.Length == 0)
        {
            if (!_useAimp && aimpHasTrack && (aimp!.IsPlaying && !_playing || IsAimpSmtc(_appId) || _session == null))
            {
                lock (_lock) _useAimp = true;
                Changed?.Invoke();
                return;
            }
            if (_useAimp && aimp is not { IsPlaying: true } && _manager != null)
            {
                if (SwitchToAnyPlayingSmtcIfIdle()) return;
            }
            if (!_useAimp && _manager != null && !_playing)
            {
                try
                {
                    var playing = _manager.GetSessions().FirstOrDefault(s =>
                        !(aimpHasTrack && IsAimpSmtc(s.SourceAppUserModelId)) &&
                        s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
                    if (playing != null && playing != _session) Attach(playing);
                }
                catch (Exception ex) { Log.Error("media: sessions", ex); }
            }
        }

        if (_useAimp || _session != null) { _legacy = null; return; }
        var now = LegacyPlayers.Detect(skipAimp: _aimp.IsConnected);
        if (now != _legacy)
        {
            _legacy = now;
            Changed?.Invoke();
        }
    }

    private int _polling;

    /// <summary>
    /// <see cref="PollLegacy"/> away from the island's thread: asking Windows for its sessions (and the players for
    /// their state) took up to 20 ms, a frame or more of the island's every two seconds.
    /// </summary>
    public void PollInBackground()
    {
        if (Interlocked.Exchange(ref _polling, 1) == 1) return;
        Task.Run(() =>
        {
            try { PollLegacy(); }
            catch (Exception e) { Log.Error("media: poll", e); }
            finally { Volatile.Write(ref _polling, 0); }
        });
    }

    /// <summary>Windows gave us its media sessions or AIMP is connected.</summary>
    public bool Ready => _manager != null || _aimp.IsConnected;

    public async Task InitAsync()
    {
        _aimp.Changed += OnAimpChanged;
        _aimp.Poll();

        _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        _manager.SessionsChanged += (_, _) => SyncWatchedSessions();
        _manager.CurrentSessionChanged += (m, _) =>
        {
            SyncWatchedSessions();
            var cur = m.GetCurrentSession();
            var aimp = _aimp.Current;
            bool aimpPlaying = _aimp.IsConnected && aimp is { IsPlaying: true };
            if (_chosen == AimpRemote.AppId && _aimp.IsConnected && aimpPlaying) return;
            if (_chosen.Length > 0 && _session != null && cur?.SourceAppUserModelId != _chosen && _playing) return;
            if (_useAimp && aimpPlaying)
            {
                if (cur == null || IsAimpSmtc(cur.SourceAppUserModelId) ||
                    cur.GetPlaybackInfo().PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing ||
                    KeepCurrentFocus(cur.SourceAppUserModelId))
                    return;
                lock (_lock) { _chosen = ""; _useAimp = false; }
            }
            else if (_useAimp && !aimpPlaying)
            {
                if (SwitchToAnyPlayingSmtcIfIdle()) return;
            }
            if (_playing && _session != null && cur != null && cur != _session &&
                cur.GetPlaybackInfo().PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) return;
            if (_aimp.IsConnected && aimp is { HasTrack: true } && cur != null && IsAimpSmtc(cur.SourceAppUserModelId))
            {
                lock (_lock) _useAimp = true;
                Changed?.Invoke();
                return;
            }
            if (cur == null || (cur.GetPlaybackInfo().PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing &&
                KeepCurrentFocus(cur.SourceAppUserModelId)))
                return;
            Attach(cur);
        };
        SyncWatchedSessions();
        var initial = _manager.GetCurrentSession();
        if (_useAimp && (initial == null || IsAimpSmtc(initial.SourceAppUserModelId) ||
            initial.GetPlaybackInfo().PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing))
        {
            return;
        }
        Attach(initial);
    }

    public void Dispose()
    {
        _aimp.Changed -= OnAimpChanged;
        ClearWatchedSessions();
        _aimp.Dispose();
    }

    private bool HasOtherPlayingSession()
    {
        bool aimpHasTrack = _aimp.IsConnected && _aimp.Current is { HasTrack: true };
        if (_manager != null)
        {
            try
            {
                if (_manager.GetSessions().Any(s =>
                    s != _session &&
                    !(aimpHasTrack && IsAimpSmtc(s.SourceAppUserModelId)) &&
                    s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing))
                {
                    return true;
                }
            }
            catch { }
        }
        return !_useAimp && aimpHasTrack && _aimp.Current is { IsPlaying: true };
    }

    private bool SwitchToAnyPlayingSmtcIfIdle()
    {
        if (_manager == null) return false;
        try
        {
            var playing = _manager.GetSessions().FirstOrDefault(s =>
                !IsAimpSmtc(s.SourceAppUserModelId) &&
                s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
            if (playing == null) return false;
            lock (_lock) { _chosen = ""; _chosenQuietSince = default; _useAimp = false; }
            Attach(playing);
            return true;
        }
        catch (Exception ex) { Log.Error("media: sessions", ex); return false; }
    }

    private void SyncWatchedSessions()
    {
        if (_manager == null) return;
        IReadOnlyList<GlobalSystemMediaTransportControlsSession> current;
        try { current = _manager.GetSessions(); }
        catch { return; }

        var liveSet = new HashSet<GlobalSystemMediaTransportControlsSession>(current, ReferenceEqualityComparer.Instance);
        lock (_watchedLock)
        {
            foreach (var old in _watchedSessions.Keys.ToList())
            {
                if (!liveSet.Contains(old))
                {
                    try { old.PlaybackInfoChanged -= OnAnySessionPlaybackChanged; } catch { }
                    _watchedSessions.Remove(old);
                }
            }
            foreach (var s in current)
            {
                if (IsAimpSmtc(s.SourceAppUserModelId)) continue;
                if (!_watchedSessions.ContainsKey(s))
                {
                    bool playingNow = false;
                    try { playingNow = s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing; } catch { }
                    _watchedSessions[s] = playingNow;
                    s.PlaybackInfoChanged += OnAnySessionPlaybackChanged;
                }
            }
        }
    }

    private void ClearWatchedSessions()
    {
        lock (_watchedLock)
        {
            foreach (var s in _watchedSessions.Keys)
            {
                try { s.PlaybackInfoChanged -= OnAnySessionPlaybackChanged; } catch { }
            }
            _watchedSessions.Clear();
        }
    }

    private void OnAnySessionPlaybackChanged(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e)
    {
        bool nowPlaying;
        try { nowPlaying = s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing; }
        catch { return; }

        bool wasPlaying;
        lock (_watchedLock)
        {
            _watchedSessions.TryGetValue(s, out wasPlaying);
            _watchedSessions[s] = nowPlaying;
        }
        if (!nowPlaying) return;

        var id = s.SourceAppUserModelId ?? "";
        if (IsAimpSmtc(id)) return;

        bool justStarted = !wasPlaying;
        bool shouldSwitch;
        lock (_lock)
        {
            bool curPlaying = _useAimp
                ? (_aimp.IsConnected && _aimp.Current is { IsPlaying: true })
                : (_session != null && _playing);
            bool attachedToSame = !_useAimp && s == _session;
            if (attachedToSame) return;

            bool preferWeb = Volatile.Read(ref _preferWebUntilMs) >= Environment.TickCount64 &&
                id.Contains("webview", StringComparison.OrdinalIgnoreCase);
            bool silentChosen = _chosen.Length > 0 && !curPlaying;
            shouldSwitch = preferWeb
                || ((_chosen.Length == 0 || silentChosen) &&
                    ShouldSwitchToPlayingCandidate(curPlaying, nowPlaying, _stickyFocus, justStarted));
            if (shouldSwitch)
            {
                _chosen = "";
                _chosenQuietSince = default;
                _useAimp = false;
            }
        }
        if (shouldSwitch) Attach(s);
    }

    public void FocusAimp()
    {
        if (!_aimp.IsConnected) return;
        Volatile.Write(ref _preferWebUntilMs, 0);
        lock (_lock)
        {
            _chosen = "";
            _chosenQuietSince = default;
            _useAimp = true;
            _lastPlayingAt = DateTime.UtcNow;
        }
        Changed?.Invoke();
    }

    public void FocusWebPlayer()
    {
        Volatile.Write(ref _preferWebUntilMs, Environment.TickCount64 + 2500);
        GlobalSystemMediaTransportControlsSession? web = null;
        if (_manager != null)
        {
            try
            {
                var sessions = _manager.GetSessions();
                web = sessions.FirstOrDefault(s =>
                          (s.SourceAppUserModelId?.Contains("webview", StringComparison.OrdinalIgnoreCase) == true) &&
                          s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                      ?? sessions.FirstOrDefault(s =>
                          s.SourceAppUserModelId?.Contains("webview", StringComparison.OrdinalIgnoreCase) == true);
            }
            catch { }
        }
        if (web != null)
        {
            lock (_lock)
            {
                _chosen = "";
                _chosenQuietSince = default;
                _useAimp = false;
            }
            Attach(web);
        }
    }

    private void OnAimpChanged()
    {
        var aimp = _aimp.Current;
        bool connected = _aimp.IsConnected;
        bool hasTrack = connected && aimp is { HasTrack: true };
        bool aimpPlaying = hasTrack && aimp!.IsPlaying;
        bool notify = false;
        bool checkSwitchToSmtc = false;

        lock (_lock)
        {
            bool aimpJustStarted = aimpPlaying && !_wasAimpPlaying;
            _wasAimpPlaying = aimpPlaying;

            if (!hasTrack)
            {
                if (_chosen == AimpRemote.AppId && !connected) _chosen = "";
                if (_useAimp)
                {
                    _useAimp = false;
                    notify = true;
                    checkSwitchToSmtc = true;
                }
            }
            else if (_chosen == AimpRemote.AppId)
            {
                if (!aimpPlaying && _session != null && _playing)
                {
                    _chosen = "";
                    _useAimp = false;
                    notify = true;
                }
                else
                {
                    _useAimp = true;
                    notify = true;
                }
            }
            else
            {
                if (_useAimp)
                {
                    if (aimpPlaying) _lastPlayingAt = DateTime.UtcNow;
                    else checkSwitchToSmtc = true;
                    notify = true;
                }
                else if (IsAimpSmtc(_appId) || _session == null ||
                         ((_chosen.Length == 0 || !_playing) &&
                          ShouldSwitchToPlayingCandidate(_playing, aimpPlaying, _stickyFocus, aimpJustStarted)))
                {
                    _chosen = "";
                    _chosenQuietSince = default;
                    _useAimp = true;
                    if (aimpPlaying) _lastPlayingAt = DateTime.UtcNow;
                    notify = true;
                }
            }
        }

        if (checkSwitchToSmtc && SwitchToAnyPlayingSmtcIfIdle())
            return;
        if (notify) Changed?.Invoke();
    }

    private void Attach(GlobalSystemMediaTransportControlsSession? session)
    {
        lock (_lock)
        {
            Interlocked.Increment(ref _propGen);
            _useAimp = false;
            if (_session != null)
            {
                _session.MediaPropertiesChanged -= OnPropertiesChanged;
                _session.PlaybackInfoChanged -= OnPlaybackChanged;
                _session.TimelinePropertiesChanged -= OnTimelineChanged;
            }

            _session = session;
            _title = _artist = _source = _appId = _album = "";
            _art = null;
            _artKey = "";
            _playing = false;
            _repeat = null;
            _canRepeat = false;
            _shuffle = null;
            _canShuffle = false;
            _position = _duration = TimeSpan.Zero;
            _positionAt = default;

            if (session != null)
            {
                session.MediaPropertiesChanged += OnPropertiesChanged;
                session.PlaybackInfoChanged += OnPlaybackChanged;
                session.TimelinePropertiesChanged += OnTimelineChanged;
                _appId = session.SourceAppUserModelId ?? "";
                _source = PrettyAppName(_appId);
                ReadPlayback(session);
                ReadTimeline(session);
            }
        }

        // another player: told once its song is read (an empty title in between flashed "nothing plays" and
        // restarted the lyrics); no player: told at once
        if (session != null) _ = ReadPropertiesAsync(session);
        else Changed?.Invoke();
    }

    /// <summary>Reads the shown session again (state, timeline, its song): missed events, a dead or replaced session.</summary>
    private void Refresh()
    {
        if (_useAimp) return;
        var s = _session;
        if (s == null || _manager == null) return;
        IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions;
        try { sessions = _manager.GetSessions(); }
        catch { sessions = []; }

        var sameApp = sessions.Where(x => x.SourceAppUserModelId == s.SourceAppUserModelId).ToList();
        if (sameApp.Count == 0)
        {
            Log.Write("media: the shown player's session is gone, taking Windows' current one");
            _chosen = "";
            try
            {
                var cur = _manager.GetCurrentSession();
                bool skipAimp = cur != null && _aimp.IsConnected && _aimp.Current is { HasTrack: true } && IsAimpSmtc(cur.SourceAppUserModelId);
                Attach(skipAimp ? null : cur);
            }
            catch (Exception e) { Log.Write("media: reattach: " + e.Message); }
            return;
        }

        bool was, now;
        TimeSpan durBefore;
        lock (_lock)
        {
            if (s != _session) return;
            was = _playing;
            durBefore = _duration;
            ReadPlayback(s);
            ReadTimeline(s);
            now = _playing;
        }

        // If the same app has multiple SMTC sessions (e.g. player/tab recreated its session), prefer the actively playing one.
        if (!now && sameApp.Count > 1)
        {
            var activeSame = sameApp.FirstOrDefault(x =>
            {
                try { return x.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing; }
                catch { return false; }
            });
            if (activeSame != null)
            {
                Attach(activeSame);
                return;
            }
        }

        if ((was != now || durBefore != _duration) && !_useAimp) Changed?.Invoke();
        _ = ReadPropertiesAsync(s);   // every 2 s: the song may have changed unheard; an unchanged cover isn't decoded again
    }

    private void OnPropertiesChanged(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e)
        => _ = ReadPropertiesAsync(s);

    private void OnPlaybackChanged(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e)
    {
        bool changed = false;
        bool switchToAimp = false;
        bool checkOtherSession = false;
        lock (_lock)
        {
            if (s == _session)
            {
                ReadPlayback(s);
                if (_playing) _lastPlayingAt = DateTime.UtcNow;
                bool aimpPlaying = _aimp.IsConnected && _aimp.Current is { IsPlaying: true };
                if (_useAimp && !aimpPlaying && _playing && !IsAimpSmtc(_appId))
                {
                    _chosen = "";
                    _useAimp = false;
                }
                else if (!_useAimp && !_playing)
                {
                    if (aimpPlaying)
                    {
                        _chosen = "";
                        _useAimp = true;
                        _lastPlayingAt = DateTime.UtcNow;
                        switchToAimp = true;
                    }
                    else
                    {
                        checkOtherSession = true;
                    }
                }
                changed = !_useAimp || switchToAimp;
            }
        }
        if (checkOtherSession && SwitchToAnyPlayingSmtcIfIdle()) return;
        if (changed) Changed?.Invoke();
    }

    private void OnTimelineChanged(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs e)
    {
        bool changed = false;
        lock (_lock)
        {
            if (s == _session)
            {
                ReadTimeline(s);
                changed = !_useAimp;
            }
        }
        if (changed) Changed?.Invoke();
    }

    /// <summary>Diagnostics: what the player reports right now, untouched.</summary>
    public string RawTimeline()
    {
        var s = _session;
        if (s == null) return "no session";
        try
        {
            var t = s.GetTimelineProperties();
            return $"app={s.SourceAppUserModelId} pos={t.Position.TotalSeconds:0.000} start={t.StartTime.TotalSeconds:0.0} updated={(DateTimeOffset.Now - t.LastUpdatedTime).TotalSeconds:0.000}s ago";
        }
        catch (Exception e) { return e.Message; }
    }

    private Windows.Media.MediaPlaybackAutoRepeatMode? _repeat;
    private bool _canRepeat;
    private bool? _shuffle;
    private bool _canShuffle;

    public Func<string?>? OwnFileGet { get; set; }
    public Func<double>? OwnVolumeGet { get; set; }
    public Action<double>? OwnVolumeSet { get; set; }
    public Func<Windows.Media.MediaPlaybackAutoRepeatMode>? OwnRepeatGet { get; set; }
    public Action? OwnRepeatCycle { get; set; }
    public Func<(bool CanShuffle, bool Shuffle)>? OwnShuffleGet { get; set; }
    public Action? OwnShuffleToggle { get; set; }

    /// <summary>Gets the player's own internal volume (AIMP / built-in player) when supported.</summary>
    public (float Volume, bool Supported) GetPlayerVolume()
    {
        lock (_lock)
        {
            if (_useAimp && _aimp.IsConnected && _aimp.Current is { Volume: >= 0 } aimp)
                return (aimp.Volume / 100f, true);
            if (_session != null && IsOwn(_appId) && OwnVolumeGet != null)
                return ((float)Math.Clamp(OwnVolumeGet(), 0, 1), true);
            return (0, false);
        }
    }

    /// <summary>Sets the player's own internal volume (AIMP / built-in player); false when unsupported.</summary>
    public bool SetPlayerVolume(float volume)
    {
        if (_useAimp && _aimp.IsConnected)
        {
            _aimp.SetVolume(volume);
            return true;
        }
        if (_session != null && IsOwn(_appId) && OwnVolumeSet != null)
        {
            OwnVolumeSet(Math.Clamp(volume, 0f, 1f));
            return true;
        }
        return false;
    }

    /// <summary>The player's repeat mode (null when it doesn't tell) and whether it lets us change it.</summary>
    public Windows.Media.MediaPlaybackAutoRepeatMode? Repeat
    {
        get
        {
            lock (_lock)
            {
                if (_useAimp && _aimp.Current is { HasTrack: true } aimp)
                    return aimp.Repeat ? Windows.Media.MediaPlaybackAutoRepeatMode.Track : Windows.Media.MediaPlaybackAutoRepeatMode.None;
                if (_session != null && IsOwn(_appId) && OwnRepeatGet != null)
                    return OwnRepeatGet();
                return _session != null ? _repeat : null;
            }
        }
    }
    public bool CanRepeat
    {
        get
        {
            lock (_lock)
                return (_useAimp && _aimp.IsConnected)
                    || (_session != null && IsOwn(_appId) && OwnRepeatCycle != null)
                    || (_session != null && _canRepeat);
        }
    }

    public bool? Shuffle
    {
        get
        {
            lock (_lock)
            {
                if (_useAimp && _aimp.Current is { HasTrack: true } aimp) return aimp.Shuffle;
                if (_session != null && IsOwn(_appId) && OwnShuffleGet != null) return OwnShuffleGet().Shuffle;
                return _session != null ? _shuffle : null;
            }
        }
    }

    public bool CanShuffle
    {
        get
        {
            lock (_lock)
                return (_useAimp && _aimp.IsConnected)
                    || (_session != null && IsOwn(_appId) && OwnShuffleGet != null && OwnShuffleGet().CanShuffle)
                    || (_session != null && _canShuffle);
        }
    }

    /// <summary>Off → whole list → this track → off. Players that don't support it simply ignore the request.</summary>
    public async Task CycleRepeat()
    {
        if (_useAimp && _aimp.IsConnected) { _aimp.CycleRepeat(); return; }
        if (_session != null && IsOwn(_appId) && OwnRepeatCycle != null) { OwnRepeatCycle(); Changed?.Invoke(); return; }
        try
        {
            var s = _session;
            if (s == null) return;
            var next = _repeat switch
            {
                Windows.Media.MediaPlaybackAutoRepeatMode.List => Windows.Media.MediaPlaybackAutoRepeatMode.Track,
                Windows.Media.MediaPlaybackAutoRepeatMode.Track => Windows.Media.MediaPlaybackAutoRepeatMode.None,
                _ => Windows.Media.MediaPlaybackAutoRepeatMode.List,
            };
            if (await s.TryChangeAutoRepeatModeAsync(next)) { lock (_lock) _repeat = next; Changed?.Invoke(); }
        }
        catch (Exception ex) { Log.Write("media: repeat: " + ex.GetType().Name + ": " + ex.Message); }
    }

    public async Task<bool> ToggleShuffle()
    {
        if (_useAimp && _aimp.IsConnected) { _aimp.ToggleShuffle(); return true; }
        if (_session != null && IsOwn(_appId) && OwnShuffleToggle != null && OwnShuffleGet?.Invoke().CanShuffle == true)
        {
            OwnShuffleToggle();
            Changed?.Invoke();
            return true;
        }
        try
        {
            var s = _session;
            if (s == null || !_canShuffle) return false;
            bool next = !(_shuffle == true);
            if (await s.TryChangeShuffleActiveAsync(next))
            {
                lock (_lock) _shuffle = next;
                Changed?.Invoke();
                return true;
            }
        }
        catch (Exception ex) { Log.Write("media: shuffle: " + ex.GetType().Name + ": " + ex.Message); }
        return false;
    }

    private void ReadPlayback(GlobalSystemMediaTransportControlsSession s)
    {
        try
        {
            var wasPlaying = _playing;
            var info = s.GetPlaybackInfo();
            _repeat = info.AutoRepeatMode;
            _canRepeat = info.Controls.IsRepeatEnabled;
            _shuffle = info.IsShuffleActive;
            _canShuffle = info.Controls.IsShuffleEnabled;
            _playing = info.PlaybackStatus ==
                       GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            // Freeze/unfreeze the extrapolated position at the moment state flips.
            if (wasPlaying && !_playing && _positionAt != default)
            {
                _position += DateTimeOffset.Now - _positionAt;
                _positionAt = DateTimeOffset.Now;
            }
            else if (!wasPlaying && _playing)
            {
                _positionAt = DateTimeOffset.Now;
            }
        }
        catch { /* session went away */ }
    }

    private void ReadTimeline(GlobalSystemMediaTransportControlsSession s)
    {
        try
        {
            var t = s.GetTimelineProperties();
            var duration = t.EndTime - t.StartTime;
            // Firefox and YouTube Music in a browser now and then send an empty timeline (0 of 0) for the song they
            // play: the length and place known are kept (it fell to 0:00, the bar couldn't seek, the words restarted)
            if (IgnoreEmptyTimeline(t.Position, duration, _position, _duration, _playing)) return;
            _position = t.Position;
            _duration = duration;
            // Telegram gives no time of its last update (year 1601), a few players one in the future: as of now
            var at = t.LastUpdatedTime;
            _positionAt = at.Year < 2000 || at > DateTimeOffset.Now.AddSeconds(5) ? DateTimeOffset.Now : at;
        }
        catch { /* session went away */ }
    }

    internal static bool IgnoreEmptyTimeline(TimeSpan position, TimeSpan duration, TimeSpan knownPosition, TimeSpan knownDuration, bool playing) =>
        duration <= TimeSpan.Zero && (knownDuration > TimeSpan.Zero || playing && position <= TimeSpan.Zero && knownPosition > TimeSpan.Zero);

    private async Task ReadPropertiesAsync(GlobalSystemMediaTransportControlsSession s)
    {
        int gen = Interlocked.Increment(ref _propGen);
        try
        {
            var props = await s.TryGetMediaPropertiesAsync();
            if (props == null || gen != Volatile.Read(ref _propGen)) return;

            string newTitle = props.Title ?? "";
            string newArtist = props.Artist ?? "";
            string newAlbum = props.AlbumTitle ?? "";
            var thumbRef = props.Thumbnail;
            bool songChanged;
            bool notifyMeta;
            lock (_lock)
            {
                if (s != _session || gen != Volatile.Read(ref _propGen)) return;
                songChanged = _title != newTitle || _artist != newArtist || _album != newAlbum;
                _title = newTitle;
                _artist = newArtist;
                _album = newAlbum;
                if (thumbRef == null && _art != null) { _art = null; _artKey = ""; }
                notifyMeta = !_useAimp && songChanged;
            }
            if (notifyMeta) Changed?.Invoke();

            // the cover is known by its bytes: read again unchanged it is not decoded again (no flicker, no new cover
            // colour); read after metadata so a slow or failing thumbnail stream never blocks a track title change
            var bytes = thumbRef != null ? await ReadArtAsync(thumbRef) : null;
            if (gen != Volatile.Read(ref _propGen)) return;
            string artKey = bytes == null ? "" : ArtKey(bytes);
            bool artChanged;
            lock (_lock)
            {
                if (s != _session || gen != Volatile.Read(ref _propGen)) return;
                artChanged = artKey != _artKey;
                if (songChanged)
                {
                    // a new song: its own timeline, even an empty one, not the length kept from the song before
                    _position = _duration = TimeSpan.Zero;
                    ReadTimeline(s);
                }
            }
            var art = artChanged && bytes != null ? DecodeArt(bytes) : null;
            bool notifyArt;
            lock (_lock)
            {
                if (s != _session || gen != Volatile.Read(ref _propGen)) return;
                if (artChanged) { _art = art; _artKey = artKey; }
                notifyArt = !_useAimp && artChanged;
            }
            if (notifyArt) Changed?.Invoke();
            // a new song with the old song's cover still: the player sends its cover late — look again shortly
            if (songChanged && !artChanged && artKey.Length > 0) LookAgain(s, 1200, 3500);
        }
        catch
        {
            if (s == _session && !_useAimp && gen == Volatile.Read(ref _propGen)) Changed?.Invoke();   // the session it attached to: show what is known (never a stale song)
        }
    }

    private string _artKey = "";

    /// <summary>The song's properties read again after these delays (ms): a cover sent after the title.</summary>
    private void LookAgain(GlobalSystemMediaTransportControlsSession s, params int[] delays)
    {
        foreach (var ms in delays)
            _ = Task.Delay(ms).ContinueWith(_ => { if (s == _session) _ = ReadPropertiesAsync(s); });
    }

    /// <summary>A cover's fingerprint: its length and a hash of its bytes.</summary>
    private static string ArtKey(byte[] b) => b.Length + ":" + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(b));

    private static async Task<byte[]?> ReadArtAsync(IRandomAccessStreamReference reference)
    {
        try
        {
            using var ras = await reference.OpenReadAsync();
            using var stream = ras.AsStreamForRead();
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms);
            return ms.Length > 0 ? ms.ToArray() : null;
        }
        catch { return null; }
    }

    private static BitmapImage? DecodeArt(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes, writable: false);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 400;   // fills a whole small widget at 150 %
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    /// <summary>When the island last asked the player to play or pause (Environment.TickCount64): that pause is meant, not a gap between songs.</summary>
    public long AskedAt { get; private set; }

    /// <summary>
    /// Plays <paramref name="filePath"/> directly inside AIMP if the track is already loaded or present in any
    /// <c>*.aimppl4</c> playlist (via <c>/PLAY="{UUID}";index</c>), verifying AIMP actually switched before
    /// returning <see langword="true"/> so callers can fall back to launching the file directly on mismatch.
    /// </summary>
    public Task<bool> TryPlayExistingInAimpAsync(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !_aimp.IsConnected)
            return Task.FromResult(false);
        return _aimp.PlayExistingPlaylistTrackAsync(filePath);
    }

    public bool TryPlayExistingInAimp(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        var cur = _aimp.IsConnected ? _aimp.Current : null;
        if (cur != null && AimpRemote.SamePath(cur.FileName, filePath))
            return _aimp.Play();

        var found = MusicPlayers.FindTrackInAimpPlaylists(filePath, cur?.FileName);
        if (found is { } m)
        {
            if (_aimp.IsConnected && cur is { Shuffle: false } && m.CurrentIndex >= 0)
            {
                int delta = m.TargetIndex - m.CurrentIndex;
                if (Math.Abs(delta) <= 15 && _aimp.TryStepToFile(delta, filePath))
                    return true;
            }
            if (!string.IsNullOrEmpty(m.PlaylistKey) && MusicPlayers.PlayInAimpPlaylist(m.PlaylistKey, m.TargetIndex))
                return true;
        }
        return false;
    }

    public async Task TogglePlayPause()
    {
        AskedAt = Environment.TickCount64;
        if (_useAimp && _aimp.IsConnected) { _aimp.PlayPause(); return; }
        try
        {
            if (_session != null) { if (!await _session.TryTogglePlayPauseAsync()) Refused("play/pause", 0xB3); }
            else if (_legacy != null) LegacyPlayers.PlayPause(_legacy);
        }
        catch (Exception ex) { Log.Write("media: play/pause: " + ex.GetType().Name + ": " + ex.Message); Refused("play/pause", 0xB3); }
        SoonRefresh();
    }

    public async Task Next()
    {
        if (_useAimp && _aimp.IsConnected) { _aimp.Next(); return; }
        try
        {
            if (_session != null) { if (!await _session.TrySkipNextAsync()) Refused("next", 0xB0); }
            else if (_legacy != null) LegacyPlayers.Next(_legacy);
        }
        catch (Exception ex) { Log.Write("media: next: " + ex.GetType().Name + ": " + ex.Message); Refused("next", 0xB0); }
        SoonRefresh();
    }

    internal static readonly TimeSpan PreviousRestartThreshold = TimeSpan.FromSeconds(5);

    internal static bool ShouldRestartOnPrevious(TimeSpan position) => position >= PreviousRestartThreshold;

    internal static bool ShouldSendSecondPrevious(string beforeTrackKey, string afterTrackKey, TimeSpan beforePos, TimeSpan afterPos)
    {
        if (string.IsNullOrEmpty(beforeTrackKey) || beforeTrackKey != afterTrackKey) return false;
        if (beforePos >= PreviousRestartThreshold) return false;
        return beforePos >= TimeSpan.FromSeconds(1.5)
            && afterPos < TimeSpan.FromSeconds(2.5)
            && afterPos < beforePos - TimeSpan.FromSeconds(0.5);
    }

    public async Task Previous()
    {
        var before = Current;
        string beforeKey = before == null ? "" : $"{before.Artist}\n{before.Title}\n{before.FilePath}";
        TimeSpan beforePos = (_useAimp && _aimp.IsConnected)
            ? _aimp.ReadLivePosition()
            : (before?.CurrentPosition ?? TimeSpan.Zero);

        if (ShouldRestartOnPrevious(beforePos))
        {
            await Seek(TimeSpan.Zero);
            return;
        }

        if (_useAimp && _aimp.IsConnected)
        {
            await _aimp.PreviousAsync();
            return;
        }
        try
        {
            if (_session != null) { if (!await _session.TrySkipPreviousAsync()) Refused("previous", 0xB1); }
            else if (_legacy != null) LegacyPlayers.Previous(_legacy);
        }
        catch (Exception ex) { Log.Write("media: previous: " + ex.GetType().Name + ": " + ex.Message); Refused("previous", 0xB1); }

        if (beforePos >= TimeSpan.FromSeconds(1.5))
        {
            await Task.Delay(220);
            Refresh();
            var after = Current;
            string afterKey = after == null ? "" : $"{after.Artist}\n{after.Title}\n{after.FilePath}";
            if (ShouldSendSecondPrevious(beforeKey, afterKey, beforePos, after?.CurrentPosition ?? TimeSpan.Zero))
            {
                try
                {
                    if (_session != null) { if (!await _session.TrySkipPreviousAsync()) Refused("previous", 0xB1); }
                    else if (_legacy != null) LegacyPlayers.Previous(_legacy);
                }
                catch (Exception ex) { Log.Write("media: previous retry: " + ex.GetType().Name + ": " + ex.Message); Refused("previous", 0xB1); }
            }
        }
        SoonRefresh();
    }

    /// <summary>
    /// The player said no (or its session is dead): the same command as the keyboard's media key, which Windows
    /// hands to the player it thinks is current. Not in test runs: the user's own player is left alone.
    /// </summary>
    private void Refused(string what, byte mediaKey)
    {
        Log.Write($"media: {what}: {PrettyAppName(_appId)} said no, sent as a media key");
        if (!Settings.ReadOnly) Native.PressKey(mediaKey);
    }

    /// <summary>After a command: read the player again shortly (its own report can take seconds).</summary>
    private void SoonRefresh()
    {
        _ = Task.Delay(400).ContinueWith(_ => { try { Refresh(); } catch (Exception e) { Log.Write("media: refresh: " + e.Message); } });
    }

    /// <summary>Atoll's own player: Windows media controls can't move it, so a seek goes to it directly.</summary>
    public Func<TimeSpan, bool>? OwnSeek { get; set; }

    public async Task Seek(TimeSpan position)
    {
        if (_useAimp && _aimp.IsConnected)
        {
            await _aimp.SeekAsync(position);
            return;
        }
        if (_session != null && IsOwn(_appId)) 
        {
            if (OwnSeek?.Invoke(position) != true) return;
            lock (_lock) { _position = position; _positionAt = DateTimeOffset.Now; }   // Windows hears of it seconds later
            Changed?.Invoke();
            return;
        }
        try
        {
            if (_session is not { } s) return;
            // the position is counted from the timeline's start (not always 0); the player's own report comes seconds
            // later: till then the bar stays where it was let go instead of jumping back
            if (await s.TryChangePlaybackPositionAsync((s.GetTimelineProperties().StartTime + position).Ticks))
            {
                lock (_lock) { if (s == _session) { _position = position; _positionAt = DateTimeOffset.Now; } }
                Changed?.Invoke();
                SoonRefresh();
            }
        }
        catch (Exception ex) { Log.Write("media: seek: " + ex.GetType().Name + ": " + ex.Message); }
    }

    /// <summary>The service open in Atoll's own player window: Windows only sees "msedgewebview2.exe".</summary>
    public static string WebPlayerName { get; set; } = "";

    /// <summary>Pause this app's session, whichever one the island shows.</summary>
    public async Task Pause(string appId)
    {
        if (appId == AimpRemote.AppId && _aimp.IsConnected)
        {
            _aimp.Pause();
            return;
        }
        try
        {
            foreach (var s in _manager?.GetSessions() ?? [])
                if (s.SourceAppUserModelId == appId) await s.TryPauseAsync();
        }
        catch (Exception ex) { Log.Write("media: pause: " + ex.GetType().Name + ": " + ex.Message); }
    }

    /// <summary>The player the island shows pauses (the sleep timer). An old player only toggles: call it while it plays.</summary>
    public async Task PauseCurrent()
    {
        AskedAt = Environment.TickCount64;
        try
        {
            if (_session != null) await _session.TryPauseAsync();
            else if (_legacy != null) LegacyPlayers.PlayPause(_legacy);
        }
        catch (Exception ex) { Log.Write("media: pause current: " + ex.GetType().Name + ": " + ex.Message); }
        SoonRefresh();
    }

    /// <summary>The session of Atoll's own player (radio, files).</summary>
    /// <summary>The island's own web player (a service's site in the Music tab) plays this.</summary>
    public static bool IsOwnWeb(string aumid) => aumid.StartsWith("msedgewebview2", StringComparison.OrdinalIgnoreCase) && WebPlayerName.Length > 0;

    public static bool IsOwn(string aumid) => aumid.Contains("DynamicIsland", StringComparison.OrdinalIgnoreCase);

    public static string PrettyAppName(string aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid)) return "";
        var clean = aumid.Trim().Trim('"');
        if (clean.StartsWith("msedgewebview2", StringComparison.OrdinalIgnoreCase) && WebPlayerName.Length > 0) return L.T(WebPlayerName);
        if (IsOwn(clean)) return "LeFleur Island";
        // the Yandex Music app ("ru.yandex.desktop.music", Store version, or full path "C:\...\Яндекс Музыка.exe")
        if ((clean.Contains("yandex", StringComparison.OrdinalIgnoreCase) && clean.Contains("music", StringComparison.OrdinalIgnoreCase))
            || (clean.Contains("яндекс", StringComparison.OrdinalIgnoreCase) && clean.Contains("музык", StringComparison.OrdinalIgnoreCase)))
            return L.T("Яндекс Музыка");
        if (clean.Contains("yandex.browser", StringComparison.OrdinalIgnoreCase)
            || clean.Equals("browser.exe", StringComparison.OrdinalIgnoreCase)
            || clean.Contains("yandexbrowser", StringComparison.OrdinalIgnoreCase)
            || clean.EndsWith("\\browser.exe", StringComparison.OrdinalIgnoreCase)
            || clean.EndsWith("/browser.exe", StringComparison.OrdinalIgnoreCase))
            return L.T("Яндекс Браузер");
        // installed web apps: "Chrome._crx_<id>", "MSEdge._crx_<id>"
        var crx = clean.IndexOf("._crx_", StringComparison.OrdinalIgnoreCase);
        if (crx > 0) return (clean[..crx].Equals("MSEdge", StringComparison.OrdinalIgnoreCase) ? "Edge" : clean[..crx]) + L.T(" · веб-приложение");
        var name = clean;
        if (name.Contains('\\') || name.Contains('/')) name = Path.GetFileName(name);
        var bang = name.LastIndexOf('!');
        if (bang >= 0) name = name[(bang + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        name = name.Replace("App", "", StringComparison.Ordinal).Trim();
        if (name.Length == 0) return "";
        if (name.Equals("aimp", StringComparison.OrdinalIgnoreCase)) return "AIMP";
        if (name.Equals("vlc", StringComparison.OrdinalIgnoreCase)) return "VLC";
        if (name.Equals("chrome", StringComparison.OrdinalIgnoreCase)) return "Chrome";
        if (name.Equals("msedge", StringComparison.OrdinalIgnoreCase)) return "Edge";
        // Firefox and some others report a hash instead of a name.
        if (name.Length >= 12 && name.All(Uri.IsHexDigit)) return L.T("Браузер");
        return char.ToUpper(name[0]) + name[1..];
    }
}
