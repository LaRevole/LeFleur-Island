using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media.Imaging;

namespace DynamicIsland.Services;

public sealed record AimpTrack(
    bool HasTrack,
    string Title,
    string Artist,
    string Album,
    string FileName,
    TimeSpan Duration,
    TimeSpan Position,
    DateTimeOffset PositionUpdatedAt,
    bool IsPlaying,
    bool Repeat,
    bool Shuffle,
    BitmapImage? Art,
    int Volume = -1);

/// <summary>
/// Reads now-playing metadata, progress, repeat state and album art from AIMP's built-in
/// <c>AIMP2_RemoteInfo</c> window &amp; shared memory (no plugin required) and sends playback commands.
/// </summary>
public sealed class AimpRemote : IDisposable
{
    public const string AppId = "AIMP.exe";
    private const string RemoteClass = "AIMP2_RemoteInfo";
    private const int MapFileSize = 2048;

    private const int WM_COPYDATA = 0x004A;
    private const int WM_AIMP_COMMAND = Native.WM_USER + 0x75;
    private const int WM_AIMP_NOTIFY = Native.WM_USER + 0x76;
    private const int WM_AIMP_PROPERTY = Native.WM_USER + 0x77;
    private const uint WM_AIMP_COPYDATA_ALBUMART_ID = 0x41495043;

    private const int AIMP_RA_PROPVALUE_GET = 0;
    private const int AIMP_RA_PROPVALUE_SET = 1;
    private const int AIMP_RA_PROPERTY_PLAYER_POSITION = 0x20;
    private const int AIMP_RA_PROPERTY_PLAYER_DURATION = 0x30;
    private const int AIMP_RA_PROPERTY_PLAYER_STATE = 0x40;
    private const int AIMP_RA_PROPERTY_VOLUME = 0x50;
    private const int AIMP_RA_PROPERTY_TRACK_REPEAT = 0x70;
    private const int AIMP_RA_PROPERTY_TRACK_SHUFFLE = 0x80;

    private const int AIMP_RA_CMD_REGISTER_NOTIFY = 11;
    private const int AIMP_RA_CMD_UNREGISTER_NOTIFY = 12;
    private const int AIMP_RA_CMD_PLAY = 13;
    private const int AIMP_RA_CMD_PLAYPAUSE = 14;
    private const int AIMP_RA_CMD_PAUSE = 15;
    private const int AIMP_RA_CMD_NEXT = 17;
    private const int AIMP_RA_CMD_PREV = 18;
    private const int AIMP_RA_CMD_GET_ALBUMART = 29;

    private const int AIMP_RA_NOTIFY_TRACK_INFO = 1;
    private const int AIMP_RA_NOTIFY_TRACK_START = 2;
    private const int AIMP_RA_NOTIFY_PROPERTY = 3;

    private const uint FILE_MAP_READ = 0x0004;
    private const uint SMTO_ABORTIFHUNG = 0x0002;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenFileMapping(uint dwDesiredAccess, bool bInheritHandle, string lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr MapViewOfFile(IntPtr hFileMappingObject, uint dwDesiredAccess, uint dwFileOffsetHigh, uint dwFileOffsetLow, UIntPtr dwNumberOfBytesToMap);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UnmapViewOfFile(IntPtr lpBaseAddress);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct RemoteFileInfoHeader
    {
        public uint Deprecated1;
        public int Active;
        public uint BitRate;
        public uint Channels;
        public uint Duration;
        public long FileSize;
        public uint FileMark;
        public uint SampleRate;
        public uint TrackNumber;
        public uint AlbumLength;
        public uint ArtistLength;
        public uint DateLength;
        public uint FileNameLength;
        public uint GenreLength;
        public uint TitleLength;
        public uint Deprecated2_0;
        public uint Deprecated2_1;
        public uint Deprecated2_2;
        public uint Deprecated2_3;
        public uint Deprecated2_4;
        public uint Deprecated2_5;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct COPYDATASTRUCT
    {
        public IntPtr dwData;
        public int cbData;
        public IntPtr lpData;
    }

    private readonly object _lock = new();
    private readonly object _ioLock = new();
    private IntPtr _aimpHwnd;
    private IntPtr _listenerHwnd;
    private bool _notifyRegistered;
    private AimpTrack? _current;
    private string _trackKey = "";
    private readonly List<string> _history = new();
    private const int MaxHistory = 100;
    private int _artGen;
    private int _refreshWorkerQueued;
    private int _pendingFullRefresh;
    private int _pendingPlaybackRefresh;
    private bool _disposed;

    public event Action? Changed;

    public bool IsConnected
    {
        get { lock (_lock) return _aimpHwnd != IntPtr.Zero; }
    }

    public AimpTrack? Current
    {
        get { lock (_lock) return _current; }
    }

    public void SetListenerWindow(IntPtr hwnd)
    {
        bool hasAimp;
        lock (_lock)
        {
            if (_listenerHwnd == hwnd) return;
            if (_aimpHwnd != IntPtr.Zero && _listenerHwnd != IntPtr.Zero && Native.IsWindow(_aimpHwnd))
                SendAimpDelivered(_aimpHwnd, WM_AIMP_COMMAND, AIMP_RA_CMD_UNREGISTER_NOTIFY, _listenerHwnd);

            _listenerHwnd = hwnd;
            _notifyRegistered = false;
            hasAimp = _aimpHwnd != IntPtr.Zero;
        }

        if (hasAimp)
            ScheduleRefresh(full: true);
    }

    public void Dispose()
    {
        IntPtr aimp, listener;
        lock (_lock)
        {
            _disposed = true;
            aimp = _aimpHwnd;
            listener = _listenerHwnd;
            _aimpHwnd = IntPtr.Zero;
            _listenerHwnd = IntPtr.Zero;
            _notifyRegistered = false;
            _current = null;
            _trackKey = "";
        }
        if (aimp != IntPtr.Zero && listener != IntPtr.Zero && Native.IsWindow(aimp))
            SendAimpDelivered(aimp, WM_AIMP_COMMAND, AIMP_RA_CMD_UNREGISTER_NOTIFY, listener);
    }

    public void Poll()
    {
        if (_disposed) return;
        lock (_ioLock)
        {
            var found = Native.FindWindow(RemoteClass, RemoteClass);
            IntPtr oldAimp;
            IntPtr listener;
            bool targetChanged;
            bool needRegister;
            lock (_lock)
            {
                if (_disposed) return;
                if (found != IntPtr.Zero && !Native.IsWindow(found)) found = IntPtr.Zero;
                targetChanged = found != _aimpHwnd;
                oldAimp = _aimpHwnd;
                listener = _listenerHwnd;
                if (targetChanged)
                {
                    _aimpHwnd = found;
                    _notifyRegistered = false;
                }
                needRegister = found != IntPtr.Zero && listener != IntPtr.Zero && !_notifyRegistered;
            }

            if (targetChanged)
            {
                if (oldAimp != IntPtr.Zero && listener != IntPtr.Zero && Native.IsWindow(oldAimp))
                    SendAimpDelivered(oldAimp, WM_AIMP_COMMAND, AIMP_RA_CMD_UNREGISTER_NOTIFY, listener);

                if (found == IntPtr.Zero)
                {
                    bool hadTrack;
                    lock (_lock)
                    {
                        hadTrack = _current != null;
                        _current = null;
                        _trackKey = "";
                        _artGen++;
                    }
                    if (hadTrack) Changed?.Invoke();
                    return;
                }

                if (needRegister && SendAimpDelivered(found, WM_AIMP_COMMAND, AIMP_RA_CMD_REGISTER_NOTIFY, listener))
                    lock (_lock) _notifyRegistered = true;

                RefreshAll(requestArt: true);
                return;
            }

            if (found != IntPtr.Zero)
            {
                if (needRegister && SendAimpDelivered(found, WM_AIMP_COMMAND, AIMP_RA_CMD_REGISTER_NOTIFY, listener))
                    lock (_lock) _notifyRegistered = true;

                // Even if WM_AIMP_NOTIFY was missed (e.g. startup race or AIMP UIPI/notify quirk),
                // verify the active track key directly from shared memory so track 1 never gets stuck.
                var info = ReadRemoteFileInfo();
                bool metadataChanged;
                lock (_lock)
                {
                    metadataChanged = info == null || !info.Active
                        ? _current != null
                        : TrackKeyOf(info) != _trackKey;
                }
                if (metadataChanged) RefreshAll(requestArt: true, preReadInfo: info);
                else RefreshPlayback(notifyOnlyOnDrift: true);
            }
        }
    }

    private void ScheduleRefresh(bool full)
    {
        if (_disposed) return;
        if (full) Volatile.Write(ref _pendingFullRefresh, 1);
        else Volatile.Write(ref _pendingPlaybackRefresh, 1);
        if (Interlocked.Exchange(ref _refreshWorkerQueued, 1) == 1) return;
        _ = Task.Run(DrainRefreshQueue);
    }

    private void DrainRefreshQueue()
    {
        try
        {
            while (!_disposed)
            {
                bool full = Interlocked.Exchange(ref _pendingFullRefresh, 0) == 1;
                bool playback = Interlocked.Exchange(ref _pendingPlaybackRefresh, 0) == 1;
                if (!full && !playback) break;
                lock (_ioLock)
                {
                    if (_disposed) break;
                    if (full) RefreshAll(requestArt: true);
                    else RefreshPlayback(notifyOnlyOnDrift: false);
                }
            }
        }
        catch (Exception ex) { Log.Error("aimp refresh", ex); }
        finally
        {
            Volatile.Write(ref _refreshWorkerQueued, 0);
            if (!_disposed && (Volatile.Read(ref _pendingFullRefresh) == 1 || Volatile.Read(ref _pendingPlaybackRefresh) == 1))
                ScheduleRefresh(Volatile.Read(ref _pendingFullRefresh) == 1);
        }
    }

    public bool HandleWindowMessage(int msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_AIMP_NOTIFY)
        {
            int notify = unchecked((int)wParam.ToInt64());
            if (notify is AIMP_RA_NOTIFY_TRACK_INFO or AIMP_RA_NOTIFY_TRACK_START)
            {
                ScheduleRefresh(full: true);
                return true;
            }
            if (notify == AIMP_RA_NOTIFY_PROPERTY)
            {
                int prop = unchecked((int)lParam.ToInt64());
                if (prop is AIMP_RA_PROPERTY_PLAYER_STATE or AIMP_RA_PROPERTY_PLAYER_POSITION
                    or AIMP_RA_PROPERTY_PLAYER_DURATION or AIMP_RA_PROPERTY_VOLUME
                    or AIMP_RA_PROPERTY_TRACK_REPEAT or AIMP_RA_PROPERTY_TRACK_SHUFFLE)
                {
                    ScheduleRefresh(full: false);
                }
                return true;
            }
        }
        else if (msg == WM_COPYDATA && lParam != IntPtr.Zero)
        {
            var cds = Marshal.PtrToStructure<COPYDATASTRUCT>(lParam);
            if ((uint)cds.dwData.ToInt64() == WM_AIMP_COPYDATA_ALBUMART_ID)
            {
                byte[]? bytes = null;
                if (cds.cbData > 0 && cds.cbData <= 16 * 1024 * 1024 && cds.lpData != IntPtr.Zero)
                {
                    bytes = new byte[cds.cbData];
                    Marshal.Copy(cds.lpData, bytes, 0, cds.cbData);
                }
                int expectedGen;
                lock (_lock) expectedGen = _artGen;
                _ = Task.Run(() =>
                {
                    var art = bytes != null ? DecodeArt(bytes) : null;
                    bool updated = false;
                    lock (_lock)
                    {
                        if (!_disposed && expectedGen == _artGen && _current is { HasTrack: true })
                        {
                            _current = _current with { Art = art };
                            updated = true;
                        }
                    }
                    if (updated) Changed?.Invoke();
                });
                return true;
            }
        }
        return false;
    }

    internal static string TrackKeyOf(ParsedRemoteInfo info) =>
        $"{info.FileName}\n{info.Artist}\n{info.Title}\n{info.Album}";

    private void RefreshAll(bool requestArt, ParsedRemoteInfo? preReadInfo = null)
    {
        IntPtr aimp, listener;
        lock (_lock)
        {
            aimp = _aimpHwnd;
            listener = _listenerHwnd;
        }
        if (aimp == IntPtr.Zero || !Native.IsWindow(aimp)) return;

        var info = preReadInfo ?? ReadRemoteFileInfo();
        int state = GetProp(aimp, AIMP_RA_PROPERTY_PLAYER_STATE);
        int posMs = GetProp(aimp, AIMP_RA_PROPERTY_PLAYER_POSITION);
        int durMs = GetProp(aimp, AIMP_RA_PROPERTY_PLAYER_DURATION);
        int vol = Math.Clamp(GetProp(aimp, AIMP_RA_PROPERTY_VOLUME), 0, 100);
        bool repeat = GetProp(aimp, AIMP_RA_PROPERTY_TRACK_REPEAT) != 0;
        bool shuffle = GetProp(aimp, AIMP_RA_PROPERTY_TRACK_SHUFFLE) != 0;
        bool playing = state == 2;

        if (info == null || !info.Active)
        {
            bool changed;
            lock (_lock)
            {
                changed = _current != null;
                _current = null;
                _trackKey = "";
            }
            if (changed) Changed?.Invoke();
            return;
        }

        double durationMs = durMs > 0 ? durMs : info.Duration;
        var pos = TimeSpan.FromMilliseconds(Math.Max(0, posMs));
        var dur = TimeSpan.FromMilliseconds(Math.Max(0, durationMs));
        var newKey = TrackKeyOf(info);

        bool trackChanged;
        lock (_lock)
        {
            trackChanged = newKey != _trackKey;
            _trackKey = newKey;
            if (trackChanged)
            {
                _artGen++;
                RecordHistoryLocked(info.FileName);
            }
            var art = trackChanged ? null : _current?.Art;
            _current = new AimpTrack(
                HasTrack: info.Title.Length > 0 || info.Artist.Length > 0,
                Title: info.Title,
                Artist: info.Artist,
                Album: info.Album,
                FileName: info.FileName,
                Duration: dur,
                Position: pos,
                PositionUpdatedAt: DateTimeOffset.Now,
                IsPlaying: playing,
                Repeat: repeat,
                Shuffle: shuffle,
                Art: art,
                Volume: vol);
        }

        Changed?.Invoke();

        if ((requestArt || trackChanged) && listener != IntPtr.Zero)
        {
            if (!SendAimp(aimp, WM_AIMP_COMMAND, AIMP_RA_CMD_GET_ALBUMART, listener))
            {
                bool hadArt = false;
                lock (_lock)
                {
                    if (_current?.Art != null)
                    {
                        _current = _current with { Art = null };
                        hadArt = true;
                    }
                }
                if (hadArt) Changed?.Invoke();
            }
        }
    }

    private void RefreshPlayback(bool notifyOnlyOnDrift)
    {
        IntPtr aimp;
        lock (_lock) aimp = _aimpHwnd;
        if (aimp == IntPtr.Zero || !Native.IsWindow(aimp)) return;

        int state = GetProp(aimp, AIMP_RA_PROPERTY_PLAYER_STATE);
        int posMs = GetProp(aimp, AIMP_RA_PROPERTY_PLAYER_POSITION);
        int durMs = GetProp(aimp, AIMP_RA_PROPERTY_PLAYER_DURATION);
        int vol = Math.Clamp(GetProp(aimp, AIMP_RA_PROPERTY_VOLUME), 0, 100);
        bool repeat = GetProp(aimp, AIMP_RA_PROPERTY_TRACK_REPEAT) != 0;
        bool shuffle = GetProp(aimp, AIMP_RA_PROPERTY_TRACK_SHUFFLE) != 0;
        bool playing = state == 2;
        var pos = TimeSpan.FromMilliseconds(Math.Max(0, posMs));
        var dur = TimeSpan.FromMilliseconds(Math.Max(0, durMs));

        bool notify = false;
        bool needTrackRefresh = false;
        bool checkMetadata = false;

        lock (_lock)
        {
            if (_current == null)
            {
                if (playing || state == 1) needTrackRefresh = true;
            }
            else
            {
                var now = DateTimeOffset.Now;
                var expected = _current.Position;
                if (_current.IsPlaying && _current.PositionUpdatedAt != default)
                    expected += now - _current.PositionUpdatedAt;

                bool drifted = (pos - expected).Duration() > TimeSpan.FromMilliseconds(800);
                bool durChanged = dur > TimeSpan.Zero && (_current.Duration - dur).Duration() > TimeSpan.FromMilliseconds(500);
                bool stateChanged = _current.IsPlaying != playing || _current.Repeat != repeat || _current.Shuffle != shuffle ||
                                    _current.Volume != vol || durChanged;

                if (drifted || durChanged) checkMetadata = true;

                if (!notifyOnlyOnDrift || stateChanged || drifted)
                {
                    _current = _current with
                    {
                        Duration = dur > TimeSpan.Zero ? dur : _current.Duration,
                        Position = pos,
                        PositionUpdatedAt = now,
                        IsPlaying = playing,
                        Repeat = repeat,
                        Shuffle = shuffle,
                        Volume = vol,
                    };
                    notify = true;
                }
            }
        }

        if (checkMetadata && !needTrackRefresh)
        {
            var info = ReadRemoteFileInfo();
            if (info == null || !info.Active) needTrackRefresh = true;
            else lock (_lock) if (TrackKeyOf(info) != _trackKey) needTrackRefresh = true;
        }

        if (needTrackRefresh) RefreshAll(requestArt: true);
        else if (notify) Changed?.Invoke();
    }

    public void PlayPause()
    {
        IntPtr aimp;
        lock (_lock) aimp = _aimpHwnd;
        if (aimp == IntPtr.Zero) return;
        _ = Task.Run(() =>
        {
            SendAimpDelivered(aimp, WM_AIMP_COMMAND, AIMP_RA_CMD_PLAYPAUSE, IntPtr.Zero);
            ScheduleRefresh(full: false);
        });
    }

    public bool Play()
    {
        IntPtr aimp;
        lock (_lock) aimp = _aimpHwnd;
        if (aimp == IntPtr.Zero) return false;
        bool ok = SendAimpDelivered(aimp, WM_AIMP_COMMAND, AIMP_RA_CMD_PLAY, IntPtr.Zero);
        if (ok) ScheduleRefresh(full: false);
        return ok;
    }

    /// <summary>
    /// Steps through the current playlist by <paramref name="delta"/> tracks (positive = Next, negative = Previous)
    /// without re-adding the file to AIMP's playlist, then verifies playback started on <paramref name="expectedPath"/>.
    /// </summary>
    public bool TryStepToFile(int delta, string expectedPath)
    {
        if (Math.Abs(delta) > 40) return false;
        IntPtr aimp;
        lock (_lock) aimp = _aimpHwnd;
        if (aimp == IntPtr.Zero) return false;
        if (delta == 0) return Play();

        // Pause first so stepping across intermediate tracks does not play snippets aloud
        if (GetProp(aimp, AIMP_RA_PROPERTY_PLAYER_STATE) == 2)
            SendAimpDelivered(aimp, WM_AIMP_COMMAND, AIMP_RA_CMD_PAUSE, IntPtr.Zero);

        int cmd = delta > 0 ? AIMP_RA_CMD_NEXT : AIMP_RA_CMD_PREV;
        int steps = Math.Abs(delta);
        for (int i = 0; i < steps; i++)
        {
            if (!SendAimpDelivered(aimp, WM_AIMP_COMMAND, cmd, IntPtr.Zero)) return false;
            Thread.Sleep(18);
        }
        Thread.Sleep(90);
        var info = ReadRemoteFileInfo();
        if (info != null && SamePath(info.FileName, expectedPath))
        {
            SendAimpDelivered(aimp, WM_AIMP_COMMAND, AIMP_RA_CMD_PLAY, IntPtr.Zero);
            ScheduleRefresh(full: true);
            return true;
        }
        return false;
    }

    internal static bool SamePath(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        try { return string.Equals(Path.GetFullPath(a.Trim()), Path.GetFullPath(b.Trim()), StringComparison.OrdinalIgnoreCase); }
        catch { return string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase); }
    }

    public void Pause()
    {
        IntPtr aimp;
        lock (_lock) aimp = _aimpHwnd;
        if (aimp == IntPtr.Zero) return;
        _ = Task.Run(() =>
        {
            if (GetProp(aimp, AIMP_RA_PROPERTY_PLAYER_STATE) == 2)
            {
                SendAimpDelivered(aimp, WM_AIMP_COMMAND, AIMP_RA_CMD_PAUSE, IntPtr.Zero);
                ScheduleRefresh(full: false);
            }
        });
    }

    public void Next()
    {
        IntPtr aimp;
        lock (_lock) aimp = _aimpHwnd;
        if (aimp == IntPtr.Zero) return;
        _ = Task.Run(async () =>
        {
            SendAimpDelivered(aimp, WM_AIMP_COMMAND, AIMP_RA_CMD_NEXT, IntPtr.Zero);
            await Task.Delay(250);
            ScheduleRefresh(full: true);
        });
    }

    private void RecordHistoryLocked(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return;
        if (_history.Count > 0 && SamePath(_history[^1], fileName)) return;
        _history.Add(fileName);
        if (_history.Count > MaxHistory)
            _history.RemoveRange(0, _history.Count - MaxHistory);
    }

    internal static string? FindPreviousInHistory(IReadOnlyList<string> history, string? currentFile)
    {
        for (int i = history.Count - 1; i >= 0; i--)
        {
            var entry = history[i];
            if (string.IsNullOrWhiteSpace(entry)) continue;
            if (!string.IsNullOrWhiteSpace(currentFile) && SamePath(entry, currentFile)) continue;
            return entry;
        }
        return null;
    }

    internal static void CommitPreviousHistory(List<string> history, string? leftFile, string? landedFile)
    {
        while (history.Count > 0 && !string.IsNullOrWhiteSpace(leftFile) && SamePath(history[^1], leftFile))
            history.RemoveAt(history.Count - 1);
        if (!string.IsNullOrWhiteSpace(landedFile) &&
            (history.Count == 0 || !SamePath(history[^1], landedFile)))
        {
            history.Add(landedFile);
            if (history.Count > MaxHistory)
                history.RemoveRange(0, history.Count - MaxHistory);
        }
    }

    internal static int ComputePreviousIndex(int currentIndex, int trackCount)
    {
        if (currentIndex > 0) return currentIndex - 1;
        return trackCount > 1 ? trackCount - 1 : -1;
    }

    internal static bool HasSwitchedTrack(string beforeFile, string beforeKey, ParsedRemoteInfo? after)
    {
        if (after == null || !after.Active) return false;
        if (!string.IsNullOrWhiteSpace(beforeFile) && !string.IsNullOrWhiteSpace(after.FileName))
            return !SamePath(beforeFile, after.FileName);
        if (!string.IsNullOrEmpty(beforeKey))
            return TrackKeyOf(after) != beforeKey;
        return !string.IsNullOrWhiteSpace(after.FileName);
    }

    public TimeSpan ReadLivePosition()
    {
        IntPtr aimp;
        lock (_lock) aimp = _aimpHwnd;
        if (aimp == IntPtr.Zero) return _current?.Position ?? TimeSpan.Zero;
        int ms = GetProp(aimp, AIMP_RA_PROPERTY_PLAYER_POSITION);
        return TimeSpan.FromMilliseconds(Math.Max(0, ms));
    }

    public async Task<bool> PlayExistingPlaylistTrackAsync(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        IntPtr aimp;
        AimpTrack? cur;
        lock (_lock)
        {
            aimp = _aimpHwnd;
            cur = _current;
        }
        if (aimp == IntPtr.Zero) return false;

        if (cur != null && SamePath(cur.FileName, filePath))
            return Play();

        string? curFile = cur?.FileName ?? ReadRemoteFileInfo()?.FileName;
        var matches = MusicPlayers.FindTrackMatchesInAimpPlaylists(filePath, curFile);
        foreach (var m in matches)
        {
            if (cur is { Shuffle: false } && m.CurrentIndex >= 0)
            {
                int delta = m.TargetIndex - m.CurrentIndex;
                if (Math.Abs(delta) <= 15 && await Task.Run(() => TryStepToFile(delta, filePath)))
                    return true;
            }
            if (await TryPlayPlaylistMatchAsync(aimp, m, m.TargetIndex,
                    info => info != null && SamePath(info.FileName, filePath)))
            {
                return true;
            }
        }
        return false;
    }

    public async Task PreviousAsync(string? expectedCurrentKey = null)
    {
        IntPtr aimp;
        lock (_lock) aimp = _aimpHwnd;
        if (aimp == IntPtr.Zero) return;

        await Task.Run(async () =>
        {
            var before = ReadRemoteFileInfo();
            string beforeFile = before?.FileName ?? _current?.FileName ?? "";
            string beforeKey = expectedCurrentKey ?? (before != null ? TrackKeyOf(before) : "");

            SendAimpDelivered(aimp, WM_AIMP_COMMAND, AIMP_RA_CMD_PREV, IntPtr.Zero);
            var after = await WaitForTrackChangeAsync(beforeFile, beforeKey, timeoutMs: 180);
            if (after != null)
            {
                CommitBackNavigation(beforeFile, after.FileName);
                RefreshAll(requestArt: true, preReadInfo: after);
                return;
            }

            // AIMP only restarted at 0:00 (common with Shuffle / StarShuffle when queue history is empty).
            string? histPrev;
            lock (_lock) histPrev = FindPreviousInHistory(_history, beforeFile);
            if (!string.IsNullOrWhiteSpace(histPrev))
            {
                foreach (var m in MusicPlayers.FindTrackMatchesInAimpPlaylists(histPrev, beforeFile))
                {
                    if (await TryPlayPlaylistMatchAsync(aimp, m, m.TargetIndex,
                            info => HasSwitchedTrack(beforeFile, beforeKey, info)))
                    {
                        var landed = ReadRemoteFileInfo();
                        CommitBackNavigation(beforeFile, landed?.FileName ?? histPrev);
                        RefreshAll(requestArt: true, preReadInfo: landed);
                        return;
                    }
                }
                if (File.Exists(histPrev) && MusicPlayers.LaunchInAimp(histPrev))
                {
                    var landed = await WaitForTrackChangeAsync(beforeFile, beforeKey, timeoutMs: 360);
                    if (landed != null)
                    {
                        CommitBackNavigation(beforeFile, landed.FileName);
                        RefreshAll(requestArt: true, preReadInfo: landed);
                        return;
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(beforeFile))
            {
                foreach (var m in MusicPlayers.FindTrackMatchesInAimpPlaylists(beforeFile, beforeFile))
                {
                    int prevIdx = ComputePreviousIndex(m.TargetIndex, m.TrackCount);
                    if (prevIdx < 0) continue;
                    if (await TryPlayPlaylistMatchAsync(aimp, m, prevIdx,
                            info => HasSwitchedTrack(beforeFile, beforeKey, info)))
                    {
                        var landed = ReadRemoteFileInfo();
                        CommitBackNavigation(beforeFile, landed?.FileName);
                        RefreshAll(requestArt: true, preReadInfo: landed);
                        return;
                    }
                }
            }

            RefreshAll(requestArt: true);
        });
    }

    private void CommitBackNavigation(string leftFile, string? landedFile)
    {
        lock (_lock) CommitPreviousHistory(_history, leftFile, landedFile);
    }

    private async Task<ParsedRemoteInfo?> WaitForTrackChangeAsync(string beforeFile, string beforeKey, int timeoutMs)
    {
        const int stepMs = 35;
        for (int waited = 0; waited <= timeoutMs; waited += stepMs)
        {
            await Task.Delay(stepMs);
            var info = ReadRemoteFileInfo();
            if (HasSwitchedTrack(beforeFile, beforeKey, info))
                return info;
        }
        return null;
    }

    private async Task<bool> TryPlayPlaylistMatchAsync(
        IntPtr aimp,
        MusicPlayers.AimpPlaylistMatch match,
        int trackIndex,
        Func<ParsedRemoteInfo?, bool> isSuccess)
    {
        if (trackIndex < 0) return false;
        if (!string.IsNullOrWhiteSpace(match.PlaylistId) &&
            await TryPlayPlaylistSlotAndVerifyAsync(aimp, match.PlaylistId, trackIndex, isSuccess))
        {
            return true;
        }
        if (!string.IsNullOrWhiteSpace(match.PlaylistName) &&
            !string.Equals(match.PlaylistName, match.PlaylistId, StringComparison.OrdinalIgnoreCase) &&
            await TryPlayPlaylistSlotAndVerifyAsync(aimp, match.PlaylistName, trackIndex, isSuccess))
        {
            return true;
        }
        return false;
    }

    private async Task<bool> TryPlayPlaylistSlotAndVerifyAsync(
        IntPtr aimp,
        string playlistIdOrName,
        int trackIndex,
        Func<ParsedRemoteInfo?, bool> isSuccess)
    {
        if (!MusicPlayers.PlayInAimpPlaylist(playlistIdOrName, trackIndex)) return false;
        const int stepMs = 40;
        for (int waited = 0; waited <= 360; waited += stepMs)
        {
            await Task.Delay(stepMs);
            var info = ReadRemoteFileInfo();
            if (isSuccess(info))
            {
                if (GetProp(aimp, AIMP_RA_PROPERTY_PLAYER_STATE) != 2)
                    SendAimpDelivered(aimp, WM_AIMP_COMMAND, AIMP_RA_CMD_PLAY, IntPtr.Zero);
                RefreshAll(requestArt: true, preReadInfo: info);
                return true;
            }
        }
        return false;
    }

    public void Previous() => _ = PreviousAsync();

    public void Seek(TimeSpan position) => _ = SeekAsync(position);

    public Task SeekAsync(TimeSpan position)
    {
        IntPtr aimp;
        lock (_lock) aimp = _aimpHwnd;
        if (aimp == IntPtr.Zero) return Task.CompletedTask;
        var clamped = position < TimeSpan.Zero ? TimeSpan.Zero : position;
        int ms = (int)Math.Clamp(clamped.TotalMilliseconds, 0, int.MaxValue);

        bool updated = false;
        lock (_lock)
        {
            if (_current != null)
            {
                _current = _current with { Position = clamped, PositionUpdatedAt = DateTimeOffset.Now };
                updated = true;
            }
        }
        if (updated) Changed?.Invoke();

        return Task.Run(() =>
            SendMessageTimeout(aimp, WM_AIMP_PROPERTY, (IntPtr)(AIMP_RA_PROPERTY_PLAYER_POSITION | AIMP_RA_PROPVALUE_SET), (IntPtr)ms, SMTO_ABORTIFHUNG, 150, out _));
    }

    public void CycleRepeat() => ToggleBoolProp(AIMP_RA_PROPERTY_TRACK_REPEAT);

    public void ToggleShuffle() => ToggleBoolProp(AIMP_RA_PROPERTY_TRACK_SHUFFLE);

    public void SetVolume(float volume)
    {
        IntPtr aimp;
        lock (_lock) aimp = _aimpHwnd;
        if (aimp == IntPtr.Zero) return;
        int pct = (int)Math.Round(Math.Clamp(volume, 0f, 1f) * 100);
        bool updated = false;
        lock (_lock)
        {
            if (_current != null)
            {
                _current = _current with { Volume = pct };
                updated = true;
            }
        }
        if (updated) Changed?.Invoke();

        _ = Task.Run(() =>
            SendMessageTimeout(aimp, WM_AIMP_PROPERTY, (IntPtr)(AIMP_RA_PROPERTY_VOLUME | AIMP_RA_PROPVALUE_SET), (IntPtr)pct, SMTO_ABORTIFHUNG, 150, out _));
    }

    private void ToggleBoolProp(int propId)
    {
        IntPtr aimp;
        lock (_lock) aimp = _aimpHwnd;
        if (aimp == IntPtr.Zero) return;
        _ = Task.Run(() =>
        {
            int cur = GetProp(aimp, propId);
            int next = cur != 0 ? 0 : 1;
            SendMessageTimeout(aimp, WM_AIMP_PROPERTY, (IntPtr)(propId | AIMP_RA_PROPVALUE_SET), (IntPtr)next, SMTO_ABORTIFHUNG, 150, out _);
            ScheduleRefresh(full: false);
        });
    }

    private static int GetProp(IntPtr aimp, int propId)
    {
        try
        {
            if (SendMessageTimeout(aimp, WM_AIMP_PROPERTY, (IntPtr)(propId | AIMP_RA_PROPVALUE_GET), IntPtr.Zero, SMTO_ABORTIFHUNG, 150, out var res) == IntPtr.Zero)
                return 0;
            return unchecked((int)res.ToInt64());
        }
        catch { return 0; }
    }

    private static bool SendAimpDelivered(IntPtr aimp, int msg, int wParam, IntPtr lParam) =>
        SendMessageTimeout(aimp, msg, (IntPtr)wParam, lParam, SMTO_ABORTIFHUNG, 150, out _) != IntPtr.Zero;

    private static bool SendAimp(IntPtr aimp, int msg, int wParam, IntPtr lParam)
    {
        if (SendMessageTimeout(aimp, msg, (IntPtr)wParam, lParam, SMTO_ABORTIFHUNG, 150, out var res) == IntPtr.Zero)
            return false;
        return res != IntPtr.Zero;
    }

    internal sealed record ParsedRemoteInfo(bool Active, string Title, string Artist, string Album, string FileName, uint Duration);

    private static ParsedRemoteInfo? ReadRemoteFileInfo()
    {
        var map = OpenFileMapping(FILE_MAP_READ, false, RemoteClass);
        if (map == IntPtr.Zero) return null;
        try
        {
            var view = MapViewOfFile(map, FILE_MAP_READ, 0, 0, (UIntPtr)MapFileSize);
            if (view == IntPtr.Zero) return null;
            try
            {
                var buf = new byte[MapFileSize];
                Marshal.Copy(view, buf, 0, MapFileSize);
                return ParseRemoteFileInfo(buf);
            }
            finally
            {
                UnmapViewOfFile(view);
            }
        }
        finally
        {
            CloseHandle(map);
        }
    }

    internal static ParsedRemoteInfo? ParseRemoteFileInfo(ReadOnlySpan<byte> buffer)
    {
        int headerSize = Marshal.SizeOf<RemoteFileInfoHeader>();
        if (buffer.Length < headerSize) return null;

        var header = MemoryMarshal.Read<RemoteFileInfoHeader>(buffer);
        if (header.Active == 0)
            return new ParsedRemoteInfo(false, "", "", "", "", 0);

        int offset = headerSize;
        string album = ReadUtf16(buffer, ref offset, header.AlbumLength);
        string artist = ReadUtf16(buffer, ref offset, header.ArtistLength);
        _ = ReadUtf16(buffer, ref offset, header.DateLength);
        string fileName = ReadUtf16(buffer, ref offset, header.FileNameLength);
        _ = ReadUtf16(buffer, ref offset, header.GenreLength);
        string title = ReadUtf16(buffer, ref offset, header.TitleLength);

        if (title.Length == 0 && fileName.Length > 0)
            title = Path.GetFileNameWithoutExtension(fileName);

        return new ParsedRemoteInfo(true, title, artist, album, fileName, header.Duration);
    }

    private static string ReadUtf16(ReadOnlySpan<byte> buffer, ref int offset, uint charCount)
    {
        if (charCount == 0) return "";
        long byteLen = (long)charCount * 2;
        if (byteLen <= 0 || offset + byteLen > buffer.Length) return "";
        var s = Encoding.Unicode.GetString(buffer.Slice(offset, (int)byteLen));
        offset += (int)byteLen;
        return s.TrimEnd('\0');
    }

    private static BitmapImage? DecodeArt(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes, writable: false);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 400;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }
}
