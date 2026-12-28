using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace DynamicIsland.Services;

/// <summary>
/// Tracks active Steam downloads, patches and installs purely from local files:
/// <c>libraryfolders.vdf</c>, <c>appmanifest_*.acf</c> and the tail of <c>logs\content_log.txt</c>.
/// No network API calls, no Steam credentials, zero overhead when Steam is absent.
/// </summary>
public sealed partial class SteamDownloadService
{
    public enum JobPhase
    {
        Preparing,
        Downloading,
        Installing,
    }

    public sealed record Job(
        string AppId,
        string Name,
        int? Percent,
        double BytesPerSecond,
        JobPhase Phase,
        bool IsNewInstall);

    public sealed record CompletedEvent(string AppId, string Name, bool IsNewInstall);

    public sealed record PollResult(Job? Active, List<CompletedEvent> Completed);

    internal sealed class Manifest
    {
        public DateTime WrittenUtc;
        public string AppId = "";
        public string Name = "";
        public string Library = "";
        public long Flags;
        public long BytesToDownload;
        public long BytesDownloaded;
        public long BytesToStage;
        public long BytesStaged;
    }

    // Valve StateFlags bitmask values in appmanifest_*.acf
    internal const long FlagInstalled = 4L;
    internal const long FlagUpdateRunning = 256L;
    internal const long FlagPaused = 512L;
    internal const long FlagUpdateStarted = 1024L;
    internal const long FlagDownloading = 1048576L;
    internal const long FlagStaging = 2097152L;
    internal const long FlagCommitting = 4194304L;
    private const long FlagAnyActive = FlagUpdateRunning | FlagUpdateStarted | FlagDownloading | FlagStaging | FlagCommitting;

    private const string RedistAppId = "228980";
    private const int InitialLogTailBytes = 1024 * 1024;
    private const double MinSpeedDisplayBps = 65536.0;

    private readonly string? _steamRootOverride;
    private readonly Func<long>? _netBytesProvider;
    private readonly Func<DateTime> _clock;
    private readonly object _sync = new();

    private readonly Dictionary<string, Manifest> _manifestCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _runningIsNewInstall = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _logPhase = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime> _logPhaseAt = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _logState = new(StringComparer.Ordinal);

    private static readonly TimeSpan LogRateFreshWindow = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan LogRateSpikeGuardWindow = TimeSpan.FromSeconds(8);
    private static readonly string[] VirtualAdapterTokens =
    [
        "wfp", "filter", "qos", "scheduler", "hyper-v", "vethernet", "vswitch",
        "virtual", "radmin", "teredo", "loopback", "km-test", "npcap", "winpcap",
        "vmware", "virtualbox", "vbox", "tap-", "wintun", "zerotier", "hamachi",
        "wireguard", "openvpn", "outline", "tailscale", "bluetooth", "wan miniport",
        "isatap", "6to4", "pseudo-interface",
    ];

    private List<string>? _cachedLibraries;
    private DateTime _librariesCachedAt;
    private string? _logPath;
    private long _logPosition = -1;
    private double? _logRateBps;
    private DateTime _logRateAt;
    private DateTime _lastAppliedLogRateAt;
    private long _prevNetBytes = -1;
    private readonly Dictionary<string, long> _prevNicBytes = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _prevNetAt;
    private string? _trackedManifestId;
    private long _trackedManifestBytes = -1;
    private long _netSinceManifestFlush;
    private double _smoothedSpeed;
    private bool _primed;

    public Job? Current { get; private set; }

    public event Action<CompletedEvent>? Completed;

    public SteamDownloadService(
        string? steamRootOverride = null,
        Func<long>? netBytesProvider = null,
        Func<DateTime>? clock = null)
    {
        _steamRootOverride = steamRootOverride;
        _netBytesProvider = netBytesProvider;
        _clock = clock ?? (() => DateTime.Now);
    }

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex LibraryPathRegex();

    [GeneratedRegex("\"appid\"\\s+\"(\\d+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex AppIdRegex();

    [GeneratedRegex("\"name\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex AppNameRegex();

    [GeneratedRegex("\\[([\\d\\- :]+)\\]\\s+AppID\\s+(\\d+)\\s+App update changed\\s*:\\s*([^\\r\\n]*)", RegexOptions.IgnoreCase)]
    private static partial Regex LogPhaseRegex();

    [GeneratedRegex("AppID\\s+(\\d+)\\s+state changed\\s*:\\s*([^\\r\\n]*)", RegexOptions.IgnoreCase)]
    private static partial Regex LogStateRegex();

    [GeneratedRegex("\\[([\\d\\- :]+)\\]\\s+Current download rate:\\s*([\\d.,]+)\\s*Mbps", RegexOptions.IgnoreCase)]
    private static partial Regex LogDownloadRateRegex();

    /// <summary>Clears active state and caches (used when the user toggles the feature off).</summary>
    public void Reset()
    {
        lock (_sync)
        {
            _manifestCache.Clear();
            _runningIsNewInstall.Clear();
            _logPhase.Clear();
            _logPhaseAt.Clear();
            _logState.Clear();
            _cachedLibraries = null;
            _logPath = null;
            _logPosition = -1;
            _logRateBps = null;
            _logRateAt = DateTime.MinValue;
            _lastAppliedLogRateAt = DateTime.MinValue;
            _prevNetBytes = -1;
            _prevNicBytes.Clear();
            _trackedManifestId = null;
            _trackedManifestBytes = -1;
            _netSinceManifestFlush = 0;
            _smoothedSpeed = 0;
            _primed = false;
        }
        Current = null;
    }

    /// <summary>Scans local Steam manifests and log tail. Safe to run on a background thread.</summary>
    public PollResult Scan()
    {
        lock (_sync)
        {
            var now = _clock();
            var completed = new List<CompletedEvent>();
            var activeManifests = new List<Manifest>();
            var allManifests = new Dictionary<string, Manifest>(StringComparer.Ordinal);

            ReadLogTail(now);

            foreach (var lib in GetLibraries(now))
            {
                List<string> files;
                try
                {
                    files = Directory.EnumerateFiles(lib, "appmanifest_*.acf").ToList();
                }
                catch
                {
                    continue;
                }

                foreach (var file in files)
                {
                    var manifest = ReadManifestCached(file, lib);
                    if (manifest == null || manifest.AppId.Length == 0 || manifest.AppId == RedistAppId)
                        continue;

                    allManifests[manifest.AppId] = manifest;
                    if (!IsManifestActive(manifest, now))
                        continue;

                    activeManifests.Add(manifest);
                }
            }

            foreach (var runningId in _runningIsNewInstall.Keys.ToList())
            {
                if (activeManifests.Any(m => m.AppId == runningId))
                    continue;

                bool isNew = _runningIsNewInstall[runningId];
                _runningIsNewInstall.Remove(runningId);

                if (_primed && allManifests.TryGetValue(runningId, out var done) && IsManifestFinished(done))
                    completed.Add(new CompletedEvent(done.AppId, CleanAppName(done.Name), isNew));
            }

            foreach (var m in activeManifests)
            {
                if (!_runningIsNewInstall.ContainsKey(m.AppId))
                    _runningIsNewInstall[m.AppId] = (m.Flags & FlagInstalled) == 0;
            }

            _primed = true;
            long netDelta = ReadNetDelta(now, out double elapsedSec);

            if (activeManifests.Count == 0)
            {
                _smoothedSpeed = 0;
                _trackedManifestId = null;
                _trackedManifestBytes = -1;
                _netSinceManifestFlush = 0;
                return new PollResult(null, completed);
            }

            var primary = activeManifests
                .OrderByDescending(m => PhaseText(m.AppId).Contains("Downloading", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(m => Math.Max(0, m.BytesToDownload - m.BytesDownloaded))
                .First();

            string phaseText = PhaseText(primary.AppId);
            bool isDownloading = phaseText.Contains("Downloading", StringComparison.OrdinalIgnoreCase)
                || (phaseText.Length == 0 && (primary.Flags & FlagDownloading) != 0);
            bool isInstalling = !isDownloading && (
                phaseText.Contains("Committing", StringComparison.OrdinalIgnoreCase)
                || phaseText.Contains("Staging", StringComparison.OrdinalIgnoreCase)
                || (phaseText.Length == 0 && (primary.Flags & (FlagStaging | FlagCommitting)) != 0));

            var phase = isDownloading ? JobPhase.Downloading : isInstalling ? JobPhase.Installing : JobPhase.Preparing;

            double estimatedBytesDelta = Math.Max(0, netDelta);
            bool logRateValidForPhase = _logRateBps.HasValue
                && (!_logPhaseAt.TryGetValue(primary.AppId, out var phaseStart) || _logRateAt >= phaseStart);
            bool isNewLogRate = logRateValidForPhase && _logRateAt > _lastAppliedLogRateAt;
            TimeSpan logAge = logRateValidForPhase ? now - _logRateAt : TimeSpan.MaxValue;

            if (!isDownloading)
            {
                _smoothedSpeed = 0;
            }
            else if (isNewLogRate && logAge <= LogRateFreshWindow && _logRateBps is double newExactBps)
            {
                // Snap immediately whenever Steam writes a brand-new exact download rate line.
                _lastAppliedLogRateAt = _logRateAt;
                _smoothedSpeed = newExactBps;
                if (elapsedSec > 0.1) estimatedBytesDelta = newExactBps * elapsedSec;
            }
            else if (elapsedSec > 0.4)
            {
                // Between Steam log lines, follow the real single-NIC rate so ramps (e.g. 1 → 4 MB/s) show up within seconds.
                double instant = Math.Max(0, netDelta / elapsedSec);
                if (logRateValidForPhase && logAge <= LogRateSpikeGuardWindow && _logRateBps is double recentExact && recentExact > MinSpeedDisplayBps && instant > recentExact * 2.5)
                    instant = recentExact;
                _smoothedSpeed = _smoothedSpeed <= 0 ? instant : _smoothedSpeed * 0.4 + instant * 0.6;
                estimatedBytesDelta = _smoothedSpeed * elapsedSec;
            }
            else if (logRateValidForPhase && logAge <= LogRateFreshWindow && _logRateBps is double freshBps && _smoothedSpeed <= 0)
            {
                _smoothedSpeed = freshBps;
            }

            if (_trackedManifestId != primary.AppId || _trackedManifestBytes != primary.BytesDownloaded)
            {
                _trackedManifestId = primary.AppId;
                _trackedManifestBytes = primary.BytesDownloaded;
                _netSinceManifestFlush = 0;
            }
            else if (isDownloading)
            {
                _netSinceManifestFlush += (long)Math.Max(0, estimatedBytesDelta);
            }

            int? percent = ComputePercent(phase, primary, _netSinceManifestFlush);
            var job = new Job(
                primary.AppId,
                CleanAppName(primary.Name),
                percent,
                _smoothedSpeed,
                phase,
                (primary.Flags & FlagInstalled) == 0);

            return new PollResult(job, completed);
        }
    }

    /// <summary>Applies a <see cref="Scan"/> result on the UI thread and raises completion events.</summary>
    public void Apply(PollResult result)
    {
        Current = result.Active;
        foreach (var done in result.Completed)
            Completed?.Invoke(done);
    }

    /// <summary>Convenience single-call helper for tests.</summary>
    public PollResult Poll()
    {
        var r = Scan();
        Apply(r);
        return r;
    }

    /// <summary>Lists installed Steam games discovered locally from libraryfolders.vdf and appmanifest_*.acf.</summary>
    public static List<(string AppId, string Name)> ListInstalledGames(string? steamRootOverride = null)
    {
        var result = new List<(string AppId, string Name)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string lib in DiscoverLibraries(steamRootOverride))
        {
            try
            {
                if (!Directory.Exists(lib)) continue;
                foreach (string file in Directory.EnumerateFiles(lib, "appmanifest_*.acf"))
                {
                    try
                    {
                        var m = ParseManifestText(File.ReadAllText(file), lib, DateTime.UtcNow);
                        if (m == null || string.IsNullOrWhiteSpace(m.AppId) || string.IsNullOrWhiteSpace(m.Name)) continue;
                        if (m.AppId == RedistAppId || m.Name.Contains("Steamworks Common Redistributables", StringComparison.OrdinalIgnoreCase)) continue;
                        if (seen.Add(m.AppId)) result.Add((m.AppId, m.Name));
                    }
                    catch { }
                }
            }
            catch { }
        }
        result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    /// <summary>Finds all existing <c>steamapps</c> directories configured in Steam.</summary>
    public static IReadOnlyList<string> DiscoverLibraries(string? steamRootOverride = null)
    {
        string? root = steamRootOverride ?? ReadSteamPathFromRegistry();
        if (string.IsNullOrWhiteSpace(root)) return [];

        string mainApps = Path.Combine(root.Replace('/', '\\'), "steamapps");
        var list = new List<string> { mainApps };

        string vdfPath = Path.Combine(mainApps, "libraryfolders.vdf");
        try
        {
            if (File.Exists(vdfPath))
            {
                string vdf = File.ReadAllText(vdfPath);
                foreach (Match match in LibraryPathRegex().Matches(vdf))
                {
                    string libRoot = match.Groups[1].Value.Replace("\\\\", "\\");
                    list.Add(Path.Combine(libRoot, "steamapps"));
                }
            }
        }
        catch { /* unreadable vdf: keep main library */ }

        return list.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists).ToList();
    }

    /// <summary>Formats a compact pill status string for an active Steam job.</summary>
    public static string FormatPillText(Job job)
    {
        string name = job.Name.Length > 18 ? job.Name[..17] + "…" : job.Name;
        return job.Phase switch
        {
            JobPhase.Installing => L.F("{0} · установка", name),
            JobPhase.Preparing => L.F("{0} · подготовка", name),
            _ when job.Percent is int pct && job.BytesPerSecond > MinSpeedDisplayBps =>
                L.F("{0} · {1}% · {2}/с", name, pct, DownloadWatcher.FormatBytes(job.BytesPerSecond)),
            _ when job.Percent is int pct => L.F("{0} · {1}%", name, pct),
            _ => L.F("{0} · загрузка", name),
        };
    }

    internal static Manifest? ParseManifestText(string text, string libraryDir, DateTime writtenUtc)
    {
        var idMatch = AppIdRegex().Match(text);
        if (!idMatch.Success) return null;

        return new Manifest
        {
            WrittenUtc = writtenUtc,
            Library = libraryDir,
            AppId = idMatch.Groups[1].Value,
            Name = AppNameRegex().Match(text).Groups[1].Value,
            Flags = ParseNumericKey(text, "StateFlags"),
            BytesToDownload = ParseNumericKey(text, "BytesToDownload"),
            BytesDownloaded = ParseNumericKey(text, "BytesDownloaded"),
            BytesToStage = ParseNumericKey(text, "BytesToStage"),
            BytesStaged = ParseNumericKey(text, "BytesStaged"),
        };
    }

    internal static string CleanAppName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Game";
        string cleaned = raw.Replace("™", "").Replace("®", "").Trim();
        if (cleaned.Equals("Counter-Strike 2", StringComparison.OrdinalIgnoreCase)) return "CS2";
        return cleaned.Length > 0 ? cleaned : "Game";
    }

    internal static bool IsRunningPhase(string? phaseText) =>
        !string.IsNullOrEmpty(phaseText)
        && phaseText.Contains("Running Update", StringComparison.OrdinalIgnoreCase)
        && !phaseText.Contains("Stopping", StringComparison.OrdinalIgnoreCase);

    internal static int? ComputePercent(JobPhase phase, Manifest manifest, long netSinceFlush)
    {
        if (phase != JobPhase.Downloading || manifest.BytesToDownload <= 0 || manifest.BytesDownloaded <= 0)
            return null;

        double baseRatio = (double)manifest.BytesDownloaded / manifest.BytesToDownload;
        // Clamp optimistic network-delta interpolation to +10% above last flushed manifest value.
        double smoothRatio = Math.Min(
            (double)(manifest.BytesDownloaded + Math.Max(0, netSinceFlush)) / manifest.BytesToDownload,
            baseRatio + 0.10);
        double clamped = Math.Clamp(Math.Max(baseRatio, smoothRatio), 0.0, 0.99);
        return (int)Math.Floor(clamped * 100.0);
    }

    private IReadOnlyList<string> GetLibraries(DateTime now)
    {
        if (_steamRootOverride != null)
            return DiscoverLibraries(_steamRootOverride);

        if (_cachedLibraries != null && (now - _librariesCachedAt).TotalMinutes < 2.0)
            return _cachedLibraries;

        _cachedLibraries = DiscoverLibraries().ToList();
        _librariesCachedAt = now;
        return _cachedLibraries;
    }

    private Manifest? ReadManifestCached(string path, string libraryDir)
    {
        DateTime writtenUtc;
        try { writtenUtc = File.GetLastWriteTimeUtc(path); }
        catch { return null; }

        if (_manifestCache.TryGetValue(path, out var cached) && cached.WrittenUtc == writtenUtc)
            return cached;

        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs, Encoding.UTF8);
            var parsed = ParseManifestText(reader.ReadToEnd(), libraryDir, writtenUtc);
            if (parsed != null) _manifestCache[path] = parsed;
            return parsed;
        }
        catch
        {
            return cached;
        }
    }

    private bool IsManifestActive(Manifest m, DateTime now)
    {
        bool flagBusy = (m.Flags & FlagAnyActive) != 0 && (m.Flags & FlagPaused) == 0;
        if (!_logPhase.TryGetValue(m.AppId, out var phase))
            return flagBusy && (now.ToUniversalTime() - m.WrittenUtc).TotalMinutes < 20.0;

        if (!IsRunningPhase(phase))
            return false;

        if (flagBusy) return true;
        if (_logPhaseAt.TryGetValue(m.AppId, out var at) && (now - at).TotalMinutes < 15.0)
            return true;

        return _steamRootOverride != null;
    }

    private bool IsManifestFinished(Manifest m)
    {
        if (_logState.TryGetValue(m.AppId, out var state))
        {
            return state.Contains("Fully Installed", StringComparison.OrdinalIgnoreCase)
                && !state.Contains("Suspended", StringComparison.OrdinalIgnoreCase)
                && !state.Contains("Update Required", StringComparison.OrdinalIgnoreCase);
        }
        return (m.Flags & FlagInstalled) != 0 && (m.Flags & FlagPaused) == 0;
    }

    private void ReadLogTail(DateTime now)
    {
        try
        {
            if (_logPath == null)
            {
                string? root = _steamRootOverride ?? ReadSteamPathFromRegistry();
                if (string.IsNullOrWhiteSpace(root)) return;
                _logPath = Path.Combine(root.Replace('/', '\\'), "logs", "content_log.txt");
            }

            if (!File.Exists(_logPath)) return;

            using var fs = new FileStream(_logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long len = fs.Length;
            if (_logPosition < 0 || len < _logPosition)
                _logPosition = Math.Max(0, len - InitialLogTailBytes);
            if (len == _logPosition) return;

            fs.Seek(_logPosition, SeekOrigin.Begin);
            var buffer = new byte[len - _logPosition];
            int totalRead = 0;
            while (totalRead < buffer.Length)
            {
                int n = fs.Read(buffer, totalRead, buffer.Length - totalRead);
                if (n <= 0) break;
                totalRead += n;
            }

            string chunk = Encoding.UTF8.GetString(buffer, 0, totalRead);
            int lastNewline = chunk.LastIndexOf('\n');
            if (lastNewline < 0) return;

            string complete = chunk[..(lastNewline + 1)];
            _logPosition += Encoding.UTF8.GetByteCount(complete);

            foreach (Match m in LogPhaseRegex().Matches(complete))
            {
                string id = m.Groups[2].Value;
                _logPhase[id] = m.Groups[3].Value.Trim();
                _logPhaseAt[id] = DateTime.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                    ? parsed
                    : now;
            }

            foreach (Match m in LogStateRegex().Matches(complete))
                _logState[m.Groups[1].Value] = m.Groups[2].Value.Trim();

            foreach (Match m in LogDownloadRateRegex().Matches(complete))
            {
                string rawMbps = m.Groups[2].Value.Replace(',', '.');
                if (double.TryParse(rawMbps, NumberStyles.Float, CultureInfo.InvariantCulture, out double mbps) && mbps >= 0)
                {
                    _logRateBps = mbps * 125_000.0; // 1 Mbps = 1,000,000 bits/s = 125,000 bytes/s
                    _logRateAt = DateTime.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                        ? parsed
                        : now;
                }
            }
        }
        catch { /* log file rotated or momentarily locked */ }
    }

    private long ReadNetDelta(DateTime now, out double elapsedSeconds)
    {
        elapsedSeconds = 0;
        if (_prevNetAt != DateTime.MinValue)
            elapsedSeconds = (now - _prevNetAt).TotalSeconds;
        _prevNetAt = now;

        if (_netBytesProvider != null)
        {
            long total = _netBytesProvider();
            long delta = _prevNetBytes >= 0 && total >= _prevNetBytes ? total - _prevNetBytes : 0;
            _prevNetBytes = total;
            return delta;
        }

        return ReadMaxPhysicalAdapterDelta();
    }

    private long ReadMaxPhysicalAdapterDelta()
    {
        long maxDelta = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (!IsPhysicalAdapter(ni.NetworkInterfaceType, ni.Name, ni.Description)) continue;

                long rx;
                try { rx = ni.GetIPStatistics().BytesReceived; }
                catch { continue; }

                seen.Add(ni.Id);
                if (_prevNicBytes.TryGetValue(ni.Id, out long prev) && rx >= prev)
                {
                    long delta = rx - prev;
                    if (delta > maxDelta) maxDelta = delta;
                }
                _prevNicBytes[ni.Id] = rx;
            }
        }
        catch { return 0; }

        if (_prevNicBytes.Count > seen.Count)
        {
            foreach (var stale in _prevNicBytes.Keys.Where(k => !seen.Contains(k)).ToList())
                _prevNicBytes.Remove(stale);
        }
        return maxDelta;
    }

    internal static bool IsPhysicalAdapter(NetworkInterfaceType type, string? name, string? description)
    {
        if (type is not (NetworkInterfaceType.Ethernet
            or NetworkInterfaceType.GigabitEthernet
            or NetworkInterfaceType.FastEthernetT
            or NetworkInterfaceType.FastEthernetFx
            or NetworkInterfaceType.Wireless80211))
            return false;

        string combined = $"{name} {description}".ToLowerInvariant();
        foreach (var token in VirtualAdapterTokens)
        {
            if (combined.Contains(token, StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    private string PhaseText(string appId) => _logPhase.TryGetValue(appId, out var p) ? p : "";

    private static long ParseNumericKey(string text, string key)
    {
        var m = Regex.Match(text, $"\"{key}\"\\s+\"(\\d+)\"", RegexOptions.IgnoreCase);
        return m.Success && long.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : 0;
    }

    private static string? ReadSteamPathFromRegistry()
    {
        try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string; }
        catch { return null; }
    }
}
