using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

/// <summary>
/// Lightweight, opt-in local loopback HTTP/1.1 JSON API (127.0.0.1) that lets external plugins
/// written in any language push live pill activities, show notifications, and read safe island state.
/// Zero idle CPU overhead; no admin rights or URL ACLs required.
/// </summary>
public sealed partial class PluginApiService : IDisposable
{
    public const int DefaultPort = 29342;
    public const string ApiVersion = "v1";
    public const int MaxActivePills = 12;

    private const int MaxHeaderBytes = 8192;
    private const int MaxBodyBytes = 64 * 1024;
    private const int MaxToastsPerMinuteGlobal = 10;
    private static readonly TimeSpan PerSourceToastCooldown = TimeSpan.FromSeconds(5);
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public sealed record PluginPill(
        string Id,
        string Text,
        string Icon,
        string ColorHex,
        double Progress,
        int Priority,
        string Url,
        string Tab,
        DateTime ExpiresAtUtc,
        DateTime UpdatedAtUtc);

    public sealed record PluginToast(
        string Id,
        string Title,
        string Text,
        string Icon,
        string ColorHex,
        int DurationMs,
        bool Keep,
        string Url,
        string Tab);

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private string _token = "";
    private string? _discoveryPath;
    private readonly object _sync = new();
    private readonly Dictionary<string, PluginPill> _pills = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime> _lastToastBySource = new(StringComparer.Ordinal);
    private readonly Queue<DateTime> _globalToastTimes = new();

    public bool IsRunning => _listener != null;
    public int Port { get; private set; } = DefaultPort;

    /// <summary>Optional callback returning a read-only JSON state snapshot for GET /api/v1/state.</summary>
    public Func<JsonObject>? StateProvider { get; set; }

    public event Action? PillsChanged;
    public event Action<PluginToast>? ToastRequested;

    public static string DiscoveryFilePath =>
        Path.Combine(Path.GetDirectoryName(Settings.FilePath)!, "plugin-api.json");

    public static string PluginsDir =>
        Path.Combine(Path.GetDirectoryName(Settings.FilePath)!, "plugins");

    public static string BundledPluginsDir =>
        Path.Combine(AppContext.BaseDirectory, "plugins");

    public static string GenerateToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    public static int NormalizePort(int port) => port is >= 1024 and <= 65535 ? port : DefaultPort;

    [GeneratedRegex("^[a-zA-Z0-9_-]{1,32}$")]
    private static partial Regex ValidIdRegex();

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex ValidColorRegex();

    [GeneratedRegex("Content-Length:\\s*(\\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex ContentLengthRegex();

    public static string SanitizeId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var s = raw.Trim();
        return ValidIdRegex().IsMatch(s) ? s.ToLowerInvariant() : "";
    }

    public static string SanitizeColor(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var s = raw.Trim();
        return ValidColorRegex().IsMatch(s) ? s.ToUpperInvariant() : "";
    }

    public static string SanitizeUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var s = raw.Trim();
        return SafeShell.IsWebUrl(s, out var uri) && uri != null && uri.UserInfo.Length == 0
            ? uri.AbsoluteUri
            : "";
    }

    public static string SanitizeTab(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        return raw.Trim().ToLowerInvariant() switch
        {
            "home" or "music" or "weather" or "calendar" or "timer" or "clip"
                or "notes" or "system" or "voice" or "settings" or "activity" => raw.Trim().ToLowerInvariant(),
            _ => "",
        };
    }

    private static string Truncate(string? s, int max)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var t = s.Replace("\r", " ").Replace("\n", " ").Trim();
        return t.Length <= max ? t : t[..(max - 1)].TrimEnd() + "…";
    }

    /// <summary>Starts the loopback HTTP listener and writes discovery metadata (UTF-8 without BOM).</summary>
    public bool Start(int port, string token, bool writeDiscovery = true, string? discoveryPath = null)
    {
        Stop();

        Port = NormalizePort(port);
        _token = string.IsNullOrWhiteSpace(token) ? GenerateToken() : token.Trim();
        _discoveryPath = writeDiscovery ? (discoveryPath ?? DiscoveryFilePath) : null;

        try
        {
            var listener = new TcpListener(IPAddress.Loopback, Port);
            listener.Start();
            // Support ephemeral port=0 in tests cleanly.
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            _listener = listener;
            _cts = new CancellationTokenSource();
            if (_discoveryPath != null) WriteDiscoveryFile(_discoveryPath, Port, _token);
            _ = AcceptLoopAsync(listener, _cts.Token);
            Log.Write($"plugins-api: listening on 127.0.0.1:{Port}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"plugins-api: failed to start on port {Port}: {ex.Message}");
            _listener = null;
            _cts?.Dispose();
            _cts = null;
            _discoveryPath = null;
            return false;
        }
    }

    /// <summary>Stops the listener, clears active plugin pills, and removes the discovery file.</summary>
    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        _cts?.Dispose();
        _cts = null;
        _listener = null;

        if (_discoveryPath != null)
        {
            try { if (File.Exists(_discoveryPath)) File.Delete(_discoveryPath); } catch { }
            _discoveryPath = null;
        }

        bool hadPills;
        lock (_sync)
        {
            hadPills = _pills.Count > 0;
            _pills.Clear();
            _lastToastBySource.Clear();
            _globalToastTimes.Clear();
        }
        if (hadPills) PillsChanged?.Invoke();
    }

    public void Dispose() => Stop();

    /// <summary>Returns non-expired plugin pills ordered by priority descending, then most recent.</summary>
    public List<PluginPill> GetActivePills(DateTime utcNow)
    {
        lock (_sync)
        {
            PruneExpiredLocked(utcNow);
            return _pills.Values
                .OrderByDescending(p => p.Priority)
                .ThenByDescending(p => p.UpdatedAtUtc)
                .ToList();
        }
    }

    public bool RemovePill(string id)
    {
        var key = SanitizeId(id);
        if (key.Length == 0) return false;
        bool removed;
        lock (_sync) removed = _pills.Remove(key);
        if (removed) PillsChanged?.Invoke();
        return removed;
    }

    private void PruneExpiredLocked(DateTime utcNow)
    {
        if (_pills.Count == 0) return;
        List<string>? expired = null;
        foreach (var kv in _pills)
        {
            if (kv.Value.ExpiresAtUtc <= utcNow)
                (expired ??= []).Add(kv.Key);
        }
        if (expired == null) return;
        foreach (var k in expired) _pills.Remove(k);
    }

    private static void WriteDiscoveryFile(string path, int port, string token)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var obj = new JsonObject
            {
                ["url"] = $"http://127.0.0.1:{port}",
                ["port"] = port,
                ["token"] = token,
                ["api"] = ApiVersion,
            };
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), Utf8NoBom);
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Write("plugins-api: discovery file write failed: " + ex.Message);
        }
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(ct); }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { break; }
            catch (Exception ex)
            {
                Log.Write("plugins-api accept: " + ex.Message);
                await Task.Delay(100, ct).ConfigureAwait(false);
                continue;
            }
            _ = HandleClientAsync(client, ct);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            client.ReceiveTimeout = 3000;
            client.SendTimeout = 3000;
            try
            {
                await using var stream = client.GetStream();
                using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                readCts.CancelAfter(TimeSpan.FromSeconds(3));

                var req = await ReadHttpRequestAsync(stream, readCts.Token).ConfigureAwait(false);
                if (req == null) return;

                var (method, path, headers, body) = req.Value;
                var (status, responseJson) = RouteRequest(method, path, headers, body);
                await WriteJsonResponseAsync(stream, status, responseJson, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            catch (Exception ex)
            {
                Log.Write("plugins-api client: " + ex.Message);
            }
        }
    }

    internal (int Status, string Json) RouteRequest(
        string method, string rawPath, Dictionary<string, string> headers, string body)
    {
        var path = rawPath;
        int qIdx = path.IndexOf('?');
        if (qIdx >= 0) path = path[..qIdx];
        path = path.TrimEnd('/');
        if (path.Length == 0) path = "/";

        // Unauthenticated liveness probe (exposes zero private data).
        if (method == "GET" && path == "/api/v1/health")
            return (200, """{"ok":true,"api":"v1"}""");

        if (!IsAuthorized(headers))
            return (401, """{"ok":false,"error":"unauthorized"}""");

        if (method == "GET" && path == "/api/v1/state")
        {
            var state = StateProvider?.Invoke() ?? new JsonObject();
            state["ok"] = true;
            state["api"] = ApiVersion;
            lock (_sync)
            {
                PruneExpiredLocked(DateTime.UtcNow);
                var arr = new JsonArray();
                foreach (var p in _pills.Values.OrderByDescending(x => x.Priority))
                    arr.Add(new JsonObject { ["id"] = p.Id, ["text"] = p.Text, ["priority"] = p.Priority });
                state["activePills"] = arr;
            }
            return (200, state.ToJsonString());
        }

        if (method == "POST" && path == "/api/v1/pill")
            return HandleUpsertPill(body);

        if (method == "DELETE" && path.StartsWith("/api/v1/pill/", StringComparison.Ordinal))
        {
            var id = path["/api/v1/pill/".Length..];
            bool removed = RemovePill(id);
            return removed
                ? (200, """{"ok":true}""")
                : (404, """{"ok":false,"error":"not_found"}""");
        }

        if (method == "POST" && path == "/api/v1/pill/clear")
        {
            var obj = ParseJson(body);
            var id = SanitizeId(obj?["id"]?.GetValue<string>());
            if (id.Length == 0) return (400, """{"ok":false,"error":"invalid_id"}""");
            bool removed = RemovePill(id);
            return (200, removed ? """{"ok":true,"removed":true}""" : """{"ok":true,"removed":false}""");
        }

        if (method == "POST" && path == "/api/v1/toast")
            return HandleToast(body);

        return (404, """{"ok":false,"error":"not_found"}""");
    }

    private (int Status, string Json) HandleUpsertPill(string body)
    {
        var obj = ParseJson(body);
        if (obj == null) return (400, """{"ok":false,"error":"invalid_json"}""");

        string id = SanitizeId(TryGetString(obj, "id"));
        if (id.Length == 0) return (400, """{"ok":false,"error":"invalid_id"}""");

        string text = Truncate(TryGetString(obj, "text"), 64);
        if (text.Length == 0)
        {
            RemovePill(id);
            return (200, """{"ok":true,"removed":true}""");
        }

        string icon = TryGetString(obj, "icon");
        if (string.IsNullOrWhiteSpace(icon) || icon.Length > 4) icon = "\uE946";
        string color = SanitizeColor(TryGetString(obj, "color"));
        double progress = TryGetDouble(obj, "progress", -1);
        progress = progress < 0 ? -1 : Math.Clamp(progress, 0.0, 1.0);
        int ttl = Math.Clamp((int)TryGetDouble(obj, "ttlSeconds", 60), 5, 3600);
        int priority = Math.Clamp((int)TryGetDouble(obj, "priority", 10), 0, 100);
        string url = SanitizeUrl(TryGetString(obj, "url"));
        string tab = SanitizeTab(TryGetString(obj, "tab"));

        var now = DateTime.UtcNow;
        var pill = new PluginPill(id, text, icon, color, progress, priority, url, tab, now.AddSeconds(ttl), now);

        lock (_sync)
        {
            PruneExpiredLocked(now);
            if (!_pills.ContainsKey(id) && _pills.Count >= MaxActivePills)
            {
                var evict = _pills.Values.OrderBy(p => p.UpdatedAtUtc).First().Id;
                _pills.Remove(evict);
            }
            _pills[id] = pill;
        }
        PillsChanged?.Invoke();
        return (200, new JsonObject { ["ok"] = true, ["id"] = id, ["ttlSeconds"] = ttl }.ToJsonString());
    }

    private (int Status, string Json) HandleToast(string body)
    {
        var obj = ParseJson(body);
        if (obj == null) return (400, """{"ok":false,"error":"invalid_json"}""");

        string id = SanitizeId(TryGetString(obj, "id"));
        if (id.Length == 0) id = "plugin";

        string title = Truncate(TryGetString(obj, "title"), 64);
        string text = Truncate(TryGetString(obj, "text"), 160);
        if (title.Length == 0) return (400, """{"ok":false,"error":"missing_title"}""");

        var now = DateTime.UtcNow;
        lock (_sync)
        {
            while (_globalToastTimes.Count > 0 && now - _globalToastTimes.Peek() > TimeSpan.FromMinutes(1))
                _globalToastTimes.Dequeue();

            if (_globalToastTimes.Count >= MaxToastsPerMinuteGlobal)
                return (429, """{"ok":false,"error":"rate_limited"}""");

            if (_lastToastBySource.TryGetValue(id, out var prev) && now - prev < PerSourceToastCooldown)
                return (429, """{"ok":false,"error":"cooldown"}""");

            _lastToastBySource[id] = now;
            _globalToastTimes.Enqueue(now);
        }

        string icon = TryGetString(obj, "icon");
        if (string.IsNullOrWhiteSpace(icon) || icon.Length > 4) icon = "\uE946";
        string color = SanitizeColor(TryGetString(obj, "color"));
        int durationMs = Math.Clamp((int)TryGetDouble(obj, "durationMs", 4500), 1500, 15000);
        bool keep = TryGetBool(obj, "keep", false);
        string url = SanitizeUrl(TryGetString(obj, "url"));
        string tab = SanitizeTab(TryGetString(obj, "tab"));

        ToastRequested?.Invoke(new PluginToast(id, title, text, icon, color, durationMs, keep, url, tab));
        return (200, """{"ok":true}""");
    }

    private bool IsAuthorized(Dictionary<string, string> headers)
    {
        if (string.IsNullOrEmpty(_token)) return false;
        string? provided = null;
        if (headers.TryGetValue("x-lfi-token", out var xTok) && !string.IsNullOrWhiteSpace(xTok))
        {
            provided = xTok.Trim();
        }
        else if (headers.TryGetValue("authorization", out var auth) && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            provided = auth["Bearer ".Length..].Trim();
        }
        if (string.IsNullOrEmpty(provided)) return false;

        var expectedBytes = Encoding.UTF8.GetBytes(_token);
        var providedBytes = Encoding.UTF8.GetBytes(provided);
        return expectedBytes.Length == providedBytes.Length
               && CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
    }

    private static JsonObject? ParseJson(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        try { return JsonNode.Parse(body) as JsonObject; }
        catch { return null; }
    }

    private static string TryGetString(JsonObject obj, string key)
    {
        try { return obj[key]?.GetValue<string>() ?? ""; }
        catch { return ""; }
    }

    private static double TryGetDouble(JsonObject obj, string key, double fallback)
    {
        try
        {
            var n = obj[key];
            if (n == null) return fallback;
            var v = n.GetValue<double>();
            return double.IsFinite(v) ? v : fallback;
        }
        catch { return fallback; }
    }

    private static bool TryGetBool(JsonObject obj, string key, bool fallback)
    {
        try { return obj[key]?.GetValue<bool>() ?? fallback; }
        catch { return fallback; }
    }

    private static async Task<(string Method, string Path, Dictionary<string, string> Headers, string Body)?> ReadHttpRequestAsync(
        NetworkStream stream, CancellationToken ct)
    {
        var buf = new byte[MaxHeaderBytes];
        int total = 0;
        int headerEnd = -1;

        while (total < buf.Length)
        {
            int n = await stream.ReadAsync(buf.AsMemory(total, buf.Length - total), ct).ConfigureAwait(false);
            if (n == 0) return null;
            total += n;
            headerEnd = FindHeaderEnd(buf, total);
            if (headerEnd >= 0) break;
        }
        if (headerEnd < 0) return null;

        var headerText = Encoding.ASCII.GetString(buf, 0, headerEnd);
        var lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0) return null;

        var reqLine = lines[0].Split(' ');
        if (reqLine.Length < 2) return null;
        var method = reqLine[0].ToUpperInvariant();
        var path = reqLine[1];

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < lines.Length; i++)
        {
            int colon = lines[i].IndexOf(':');
            if (colon <= 0) continue;
            headers[lines[i][..colon].Trim()] = lines[i][(colon + 1)..].Trim();
        }

        int contentLength = 0;
        var m = ContentLengthRegex().Match(headerText);
        if (m.Success && int.TryParse(m.Groups[1].Value, out var cl))
            contentLength = Math.Clamp(cl, 0, MaxBodyBytes);

        int bodyStart = headerEnd + 4;
        int haveBody = total - bodyStart;
        var bodyBytes = new byte[contentLength];
        if (contentLength > 0)
        {
            int copy = Math.Min(haveBody, contentLength);
            if (copy > 0) Buffer.BlockCopy(buf, bodyStart, bodyBytes, 0, copy);
            int offset = copy;
            while (offset < contentLength)
            {
                int n = await stream.ReadAsync(bodyBytes.AsMemory(offset, contentLength - offset), ct).ConfigureAwait(false);
                if (n == 0) break;
                offset += n;
            }
        }

        var body = contentLength > 0 ? Encoding.UTF8.GetString(bodyBytes) : "";
        return (method, path, headers, body);
    }

    private static int FindHeaderEnd(byte[] buf, int len)
    {
        for (int i = 0; i <= len - 4; i++)
        {
            if (buf[i] == '\r' && buf[i + 1] == '\n' && buf[i + 2] == '\r' && buf[i + 3] == '\n')
                return i;
        }
        return -1;
    }

    private static async Task WriteJsonResponseAsync(NetworkStream stream, int status, string json, CancellationToken ct)
    {
        var body = Utf8NoBom.GetBytes(json);
        var reason = status switch
        {
            200 => "OK",
            400 => "Bad Request",
            401 => "Unauthorized",
            404 => "Not Found",
            429 => "Too Many Requests",
            _ => "Error",
        };
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status} {reason}\r\n" +
            $"Content-Type: application/json; charset=utf-8\r\n" +
            $"Content-Length: {body.Length}\r\n" +
            $"Connection: close\r\n\r\n");
        await stream.WriteAsync(head, ct).ConfigureAwait(false);
        await stream.WriteAsync(body, ct).ConfigureAwait(false);
    }
}
