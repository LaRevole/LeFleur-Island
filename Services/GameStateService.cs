using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

/// <summary>
/// Opt-in live match stats for Counter-Strike 2 and Dota 2 using Valve's official
/// Game State Integration (GSI) over a local loopback HTTP listener.
/// </summary>
public sealed partial class GameStateService : IDisposable
{
    public const string ConfigFileName = "gamestate_integration_lefleurisland.cfg";
    public const int DefaultPort = 29341;
    public const int Cs2AppId = 730;
    public const int Dota2AppId = 570;

    private const int MaxHeaderBytes = 8192;
    private const int MaxBodyBytes = 1024 * 1024;
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(45);
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public sealed class MatchSnapshot
    {
        public string Game { get; set; } = "";
        public string Map { get; set; } = "";
        public int OurScore { get; set; }
        public int EnemyScore { get; set; }
        public int Kills { get; set; }
        public int Deaths { get; set; }
        public int Assists { get; set; }
        public int Mvps { get; set; }
        public int LastHits { get; set; }
        public int Gpm { get; set; }
        public int Level { get; set; }
        public string Team { get; set; } = "";
        public string Hero { get; set; } = "";
        public bool IsOver { get; set; }
        public bool Won { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    public sealed record MatchEventResult(
        bool StateChanged,
        bool AceScored,
        MatchSnapshot? MatchFinished);

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private string _token = "";
    private string _ownSteamId = "";
    private int _lastRoundKills;
    private string _lastLoggedKey = "";
    private readonly object _sync = new();

    public bool IsRunning => _listener != null;
    public int Port { get; private set; } = DefaultPort;
    public MatchSnapshot? Current { get; private set; }

    public event Action? Changed;
    public event Action? AceScored;
    public event Action<MatchSnapshot>? MatchFinished;

    [GeneratedRegex("Content-Length:\\s*(\\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex ContentLengthRegex();

    public static string GenerateToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    public static int NormalizePort(int port) => port is >= 1024 and <= 65535 ? port : DefaultPort;

    /// <summary>Starts the loopback GSI listener and installs our config files into detected CS2/Dota 2 folders.</summary>
    public bool Start(int port, string token, IEnumerable<string>? steamLibraries = null, bool writeConfigs = true)
    {
        Stop(removeConfigs: false);

        Port = NormalizePort(port);
        _token = string.IsNullOrWhiteSpace(token) ? GenerateToken() : token;

        if (writeConfigs)
            InstallConfigs(Port, _token, steamLibraries);

        try
        {
            var listener = new TcpListener(IPAddress.Loopback, Port);
            listener.Start();
            _listener = listener;
            _cts = new CancellationTokenSource();
            _ = AcceptLoopAsync(listener, _cts.Token);
            Log.Write($"gsi: listening on 127.0.0.1:{Port}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"gsi: failed to start on port {Port}: {ex.Message}");
            _listener = null;
            _cts?.Dispose();
            _cts = null;
            return false;
        }
    }

    /// <summary>Stops the listener, clears active match state and optionally deletes our GSI config files.</summary>
    public void Stop(bool removeConfigs = false, IEnumerable<string>? steamLibraries = null)
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        _cts?.Dispose();
        _cts = null;
        _listener = null;

        lock (_sync)
        {
            Current = null;
            _ownSteamId = "";
            _lastRoundKills = 0;
        }

        if (removeConfigs)
            RemoveInstalledConfigs(steamLibraries);

        Changed?.Invoke();
    }

    public void Dispose() => Stop(removeConfigs: false);

    /// <summary>Formats the live match pill text, or null when inactive, awaiting team, or stale.</summary>
    public static string? FormatPillText(MatchSnapshot? snapshot, DateTime now)
    {
        if (snapshot == null || snapshot.IsOver || now - snapshot.UpdatedAt > StaleAfter)
            return null;

        if (snapshot.Game == "cs2")
            return snapshot.Team is "CT" or "T"
                ? $"{snapshot.OurScore}:{snapshot.EnemyScore} · {snapshot.Kills}/{snapshot.Deaths}"
                : null;

        return $"{snapshot.Kills}/{snapshot.Deaths}/{snapshot.Assists}";
    }

    /// <summary>Clears the active match snapshot immediately if the corresponding game process has exited.</summary>
    public bool ClearIfGameExited(Func<string, bool>? isProcessRunning = null)
    {
        string? game;
        lock (_sync) game = Current?.Game;
        if (game == null) return false;

        string procName = game == "cs2" ? "cs2" : "dota2";
        bool running = isProcessRunning != null ? isProcessRunning(procName) : IsProcessRunning(procName);
        if (running) return false;

        lock (_sync)
        {
            if (Current == null) return false;
            Current = null;
            _lastRoundKills = 0;
            _lastLoggedKey = "";
        }
        Log.Write($"gsi: cleared stale {game} stats (process exited)");
        Changed?.Invoke();
        return true;
    }

    /// <summary>Builds a Valve KeyValues GSI configuration file for CS2 or Dota 2.</summary>
    internal static string BuildConfigContent(int port, string token, IReadOnlyList<string> dataSections)
    {
        var sb = new StringBuilder();
        sb.AppendLine("\"LeFleur Island\"");
        sb.AppendLine("{");
        sb.AppendLine($"  \"uri\" \"http://127.0.0.1:{port}/\"");
        sb.AppendLine("  \"timeout\" \"1.0\"");
        sb.AppendLine("  \"buffer\" \"0.1\"");
        sb.AppendLine("  \"throttle\" \"0.5\"");
        sb.AppendLine("  \"heartbeat\" \"30.0\"");
        sb.AppendLine("  \"auth\"");
        sb.AppendLine("  {");
        sb.AppendLine($"    \"token\" \"{token}\"");
        sb.AppendLine("  }");
        sb.AppendLine("  \"data\"");
        sb.AppendLine("  {");
        foreach (var section in dataSections)
            sb.AppendLine($"    \"{section}\" \"1\"");
        sb.AppendLine("  }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <summary>Writes our GSI config into any installed CS2 and Dota 2 game directories.</summary>
    public static int InstallConfigs(int port, string token, IEnumerable<string>? steamLibraries = null)
    {
        int written = 0;
        var libs = steamLibraries ?? SteamDownloadService.DiscoverLibraries();
        foreach (var lib in libs)
        {
            var cs2CfgDir = Path.Combine(lib, "common", "Counter-Strike Global Offensive", "game", "csgo", "cfg");
            if (Directory.Exists(cs2CfgDir))
            {
                string path = Path.Combine(cs2CfgDir, ConfigFileName);
                string content = BuildConfigContent(port, token,
                    ["provider", "map", "round", "player_id", "player_state", "player_match_stats"]);
                if (WriteIfChanged(path, content)) written++;
            }

            var dotaCfgRoot = Path.Combine(lib, "common", "dota 2 beta", "game", "dota", "cfg");
            if (Directory.Exists(dotaCfgRoot))
            {
                string path = Path.Combine(dotaCfgRoot, "gamestate_integration", ConfigFileName);
                string content = BuildConfigContent(port, token,
                    ["provider", "map", "player", "hero"]);
                if (WriteIfChanged(path, content)) written++;
            }
        }
        return written;
    }

    /// <summary>Deletes only our own GSI config files from installed CS2 and Dota 2 directories.</summary>
    public static int RemoveInstalledConfigs(IEnumerable<string>? steamLibraries = null)
    {
        int removed = 0;
        var libs = steamLibraries ?? SteamDownloadService.DiscoverLibraries();
        foreach (var lib in libs)
        {
            foreach (var candidate in new[]
            {
                Path.Combine(lib, "common", "Counter-Strike Global Offensive", "game", "csgo", "cfg", ConfigFileName),
                Path.Combine(lib, "common", "dota 2 beta", "game", "dota", "cfg", "gamestate_integration", ConfigFileName),
            })
            {
                try
                {
                    if (File.Exists(candidate))
                    {
                        File.Delete(candidate);
                        removed++;
                    }
                }
                catch (Exception ex) { Log.Write($"gsi: failed to delete {candidate}: {ex.Message}"); }
            }
        }
        return removed;
    }

    /// <summary>Validates auth token, parses a CS2 or Dota 2 GSI JSON payload and updates <see cref="Current"/>.</summary>
    internal MatchEventResult ProcessPayload(string json, DateTime now)
    {
        JsonObject? root;
        try { root = JsonNode.Parse(json) as JsonObject; }
        catch { return new MatchEventResult(false, false, null); }

        if (root == null) return new MatchEventResult(false, false, null);

        string? incomingToken = (string?)root["auth"]?["token"];
        if (!TokenMatches(_token, incomingToken))
            return new MatchEventResult(false, false, null);

        int appId = ParseInt(root["provider"]?["appid"]);
        lock (_sync)
        {
            return appId switch
            {
                Cs2AppId => ProcessCs2(root, now),
                Dota2AppId => ProcessDota2(root, now),
                _ => new MatchEventResult(false, false, null),
            };
        }
    }

    internal static string FriendlyHeroName(string? internalName)
    {
        if (string.IsNullOrWhiteSpace(internalName)) return "";
        const string prefix = "npc_dota_hero_";
        string cleaned = internalName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? internalName[prefix.Length..]
            : internalName;
        var parts = cleaned.Split('_', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
            parts[i] = char.ToUpperInvariant(parts[i][0]) + parts[i][1..];
        return string.Join(' ', parts);
    }

    private MatchEventResult ProcessCs2(JsonObject root, DateTime now)
    {
        if (root["map"] is not JsonObject mapObj)
        {
            if (Current?.Game == "cs2")
            {
                Current = null;
                _lastRoundKills = 0;
                _lastLoggedKey = "";
                Log.Write("gsi: cs2 returned to menu, stats cleared");
                return new MatchEventResult(true, false, null);
            }
            return new MatchEventResult(false, false, null);
        }

        _ownSteamId = (string?)root["provider"]?["steamid"] ?? _ownSteamId;
        var playerObj = root["player"] as JsonObject;
        string mapName = (string?)mapObj["name"] ?? "";
        string phase = (string?)mapObj["phase"] ?? "";
        bool isOver = string.Equals(phase, "gameover", StringComparison.OrdinalIgnoreCase);

        var snap = Current is { Game: "cs2" } existing && existing.Map == mapName && (!existing.IsOver || isOver)
            ? existing
            : new MatchSnapshot { Game = "cs2", Map = mapName };

        bool ace = false;
        string? playerSteamId = (string?)playerObj?["steamid"];
        bool isOwnPlayer = playerObj != null && (string.IsNullOrEmpty(_ownSteamId) || string.IsNullOrEmpty(playerSteamId) || playerSteamId == _ownSteamId);
        if (isOwnPlayer)
        {
            var stats = playerObj!["match_stats"];
            if (stats != null)
            {
                snap.Kills = ParseInt(stats["kills"], snap.Kills);
                snap.Deaths = ParseInt(stats["deaths"], snap.Deaths);
                snap.Assists = ParseInt(stats["assists"], snap.Assists);
                snap.Mvps = ParseInt(stats["mvps"], snap.Mvps);
            }

            string? team = (string?)playerObj["team"];
            if (team is "CT" or "T") snap.Team = team;

            int roundKills = ParseInt(playerObj["state"]?["round_kills"]);
            if (roundKills >= 5 && _lastRoundKills < 5) ace = true;
            _lastRoundKills = roundKills;
        }

        int ct = ParseInt(mapObj["team_ct"]?["score"]);
        int t = ParseInt(mapObj["team_t"]?["score"]);
        if (snap.Team == "CT") { snap.OurScore = ct; snap.EnemyScore = t; }
        else if (snap.Team == "T") { snap.OurScore = t; snap.EnemyScore = ct; }

        snap.UpdatedAt = now;
        MatchSnapshot? finished = null;
        if (isOver && !snap.IsOver && snap.Team.Length > 0)
        {
            snap.IsOver = true;
            snap.Won = snap.OurScore > snap.EnemyScore;
            finished = CloneSnapshot(snap);
        }

        Current = snap;
        string logKey = $"cs2|{mapName}|{phase}|{snap.Team}|{snap.OurScore}:{snap.EnemyScore}|{snap.Kills}/{snap.Deaths}|own={isOwnPlayer}";
        if (logKey != _lastLoggedKey)
        {
            _lastLoggedKey = logKey;
            Log.Write($"gsi: {logKey}");
        }
        return new MatchEventResult(true, ace, finished);
    }

    private MatchEventResult ProcessDota2(JsonObject root, DateTime now)
    {
        if (root["map"] is not JsonObject mapObj)
        {
            if (Current?.Game == "dota2")
            {
                Current = null;
                _lastLoggedKey = "";
                Log.Write("gsi: dota2 returned to menu, stats cleared");
                return new MatchEventResult(true, false, null);
            }
            return new MatchEventResult(false, false, null);
        }
        if (root["player"] is not JsonObject playerObj || playerObj["kills"] == null)
            return new MatchEventResult(false, false, null);

        string matchId = (string?)mapObj["matchid"] ?? "";
        bool isOver = string.Equals((string?)mapObj["game_state"], "DOTA_GAMERULES_STATE_POST_GAME", StringComparison.OrdinalIgnoreCase);

        var snap = Current is { Game: "dota2" } existing && existing.Map == matchId && (!existing.IsOver || isOver)
            ? existing
            : new MatchSnapshot { Game = "dota2", Map = matchId };

        snap.Kills = ((int?)playerObj["kills"]).GetValueOrDefault();
        snap.Deaths = ((int?)playerObj["deaths"]).GetValueOrDefault();
        snap.Assists = ((int?)playerObj["assists"]).GetValueOrDefault();
        snap.LastHits = ((int?)playerObj["last_hits"]).GetValueOrDefault();
        snap.Gpm = ((int?)playerObj["gpm"]).GetValueOrDefault();
        snap.Level = ((int?)root["hero"]?["level"]).GetValueOrDefault();

        string? heroRaw = (string?)root["hero"]?["name"];
        if (!string.IsNullOrEmpty(heroRaw)) snap.Hero = FriendlyHeroName(heroRaw);

        string? team = (string?)playerObj["team_name"];
        int radiant = ((int?)mapObj["radiant_score"]).GetValueOrDefault();
        int dire = ((int?)mapObj["dire_score"]).GetValueOrDefault();
        if (string.Equals(team, "dire", StringComparison.OrdinalIgnoreCase))
        {
            snap.Team = "dire";
            snap.OurScore = dire;
            snap.EnemyScore = radiant;
        }
        else
        {
            snap.Team = team ?? "radiant";
            snap.OurScore = radiant;
            snap.EnemyScore = dire;
        }

        snap.UpdatedAt = now;
        string? winTeam = (string?)mapObj["win_team"];
        MatchSnapshot? finished = null;
        if (isOver && !snap.IsOver && !string.IsNullOrEmpty(winTeam) && !string.Equals(winTeam, "none", StringComparison.OrdinalIgnoreCase))
        {
            snap.IsOver = true;
            snap.Won = string.Equals(winTeam, team, StringComparison.OrdinalIgnoreCase);
            finished = CloneSnapshot(snap);
        }

        Current = snap;
        return new MatchEventResult(true, false, finished);
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(ct); }
            catch { break; }
            _ = HandleClientAsync(client, ct);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 3000;
                var stream = client.GetStream();
                var header = new StringBuilder();
                var one = new byte[1];
                while (header.Length < MaxHeaderBytes && await stream.ReadAsync(one, ct) == 1)
                {
                    header.Append((char)one[0]);
                    if (header.Length >= 4 && header.ToString(header.Length - 4, 4) == "\r\n\r\n")
                        break;
                }

                var clMatch = ContentLengthRegex().Match(header.ToString());
                int contentLength = clMatch.Success && int.TryParse(clMatch.Groups[1].Value, out int parsedLen)
                    ? Math.Clamp(parsedLen, 0, MaxBodyBytes)
                    : 0;

                var body = new byte[contentLength];
                int received = 0;
                while (received < contentLength)
                {
                    int n = await stream.ReadAsync(body.AsMemory(received), ct);
                    if (n <= 0) break;
                    received += n;
                }

                if (received > 0)
                {
                    var result = ProcessPayload(Encoding.UTF8.GetString(body, 0, received), DateTime.Now);
                    if (result.AceScored) AceScored?.Invoke();
                    if (result.MatchFinished != null) MatchFinished?.Invoke(result.MatchFinished);
                    if (result.StateChanged) Changed?.Invoke();
                }

                var response = "HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray();
                await stream.WriteAsync(response, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.Write($"gsi: request error: {ex.Message}");
            }
        }
    }

    private static bool TokenMatches(string expected, string? actual)
    {
        if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(actual)) return false;
        var a = Encoding.UTF8.GetBytes(expected);
        var b = Encoding.UTF8.GetBytes(actual);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    private static bool WriteIfChanged(string path, string content)
    {
        try
        {
            if (File.Exists(path))
            {
                byte[] existingBytes = File.ReadAllBytes(path);
                byte[] targetBytes = Utf8NoBom.GetBytes(content);
                if (existingBytes.AsSpan().SequenceEqual(targetBytes)) return false;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content, Utf8NoBom);
            Log.Write($"gsi: wrote {path}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"gsi: failed to write {path}: {ex.Message}");
            return false;
        }
    }

    private static int ParseInt(JsonNode? node, int fallback = 0)
    {
        if (node == null) return fallback;
        try
        {
            if (node is JsonValue v)
            {
                if (v.TryGetValue<int>(out int i)) return i;
                if (v.TryGetValue<string>(out string? s) && int.TryParse(s, out int parsed)) return parsed;
            }
        }
        catch { }
        return fallback;
    }

    private static bool IsProcessRunning(string processName)
    {
        try
        {
            var procs = System.Diagnostics.Process.GetProcessesByName(processName);
            bool alive = procs.Length > 0;
            foreach (var p in procs) p.Dispose();
            return alive;
        }
        catch { return true; }
    }

    private static MatchSnapshot CloneSnapshot(MatchSnapshot s) => new()
    {
        Game = s.Game,
        Map = s.Map,
        OurScore = s.OurScore,
        EnemyScore = s.EnemyScore,
        Kills = s.Kills,
        Deaths = s.Deaths,
        Assists = s.Assists,
        Mvps = s.Mvps,
        LastHits = s.LastHits,
        Gpm = s.Gpm,
        Level = s.Level,
        Team = s.Team,
        Hero = s.Hero,
        IsOver = s.IsOver,
        Won = s.Won,
        UpdatedAt = s.UpdatedAt,
    };
}
