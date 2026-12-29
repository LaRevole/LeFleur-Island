using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace DynamicIsland.Services;

/// <summary>
/// Lightweight native C# client for Yandex Music (no WebView2 / Chromium overhead).
/// Uses OAuth Device Code flow (ya.ru/device — password is never entered or stored) and
/// direct HTTP streaming via Windows MediaPlayer (~5 MB RAM instead of 300+ MB).
/// </summary>
public sealed class YandexMusicClient : IDisposable
{
    public const string ApiBase = "https://api.music.yandex.net";
    public const string OAuthDeviceCodeUrl = "https://oauth.yandex.ru/device/code";
    public const string OAuthTokenUrl = "https://oauth.yandex.ru/token";
    private const string SignSalt = "XGRlBW9FXlekgbPrRHuSiA";
    // Standard public client identifiers used by community desktop/music clients for device OAuth.
    private const string DefaultClientId = "23cabbbdc6cd418abb4b39c32c41195d";
    private const string DefaultClientSecret = "53bc75238f0c4d08a118e51fe9203300";

    public sealed record DeviceCodeInfo(
        string DeviceCode,
        string UserCode,
        string VerificationUrl,
        int IntervalSeconds,
        int ExpiresInSeconds);

    public sealed record AccountStatus(
        string Uid,
        string Login,
        string DisplayName,
        bool HasPlus);

    public sealed record YmTrack(
        string Id,
        string AlbumId,
        string Title,
        string Artist,
        int DurationMs,
        string CoverUrl,
        bool Liked = false)
    {
        public string Display => string.IsNullOrEmpty(Artist) ? Title : $"{Artist} — {Title}";
    }

    public sealed record DownloadInfoXml(string Host, string Path, string Ts, string S);

    public sealed record WaveBatch(string BatchId, List<YmTrack> Tracks);

    private readonly HttpClient _http;
    private string _token = "";
    private string _uid = "";

    public bool HasToken => _token.Length > 0;
    public string Uid => _uid;

    public YandexMusicClient(HttpMessageHandler? handler = null)
    {
        _http = handler != null
            ? new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(15) }
            : new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Yandex-Music-API");
        _http.DefaultRequestHeaders.TryAddWithoutValidation("X-Yandex-Music-Client", "YandexMusicAndroid/24023621");
    }

    public void SetToken(string? token)
    {
        _token = (token ?? "").Trim();
        _uid = "";
        if (_token.Length > 0) Log.Hide(_token);
    }

    public void Dispose() => _http.Dispose();

    // ------------------------------------------------------------------ pure helpers (unit-tested)

    /// <summary>Builds the signed direct MP3 stream URL from download-info XML fields.</summary>
    public static string BuildSignedStreamUrl(string host, string path, string ts, string s)
    {
        var cleanPath = path.StartsWith('/') ? path : "/" + path;
        var raw = SignSalt + cleanPath[1..] + s;
        var hashBytes = MD5.HashData(Encoding.UTF8.GetBytes(raw));
        var sign = Convert.ToHexString(hashBytes).ToLowerInvariant();
        return $"https://{host}/get-mp3/{sign}/{ts}{cleanPath}";
    }

    public static DownloadInfoXml? ParseDownloadInfoXml(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return null;
        try
        {
            var doc = XDocument.Parse(xml);
            var root = doc.Root;
            if (root == null) return null;
            var host = root.Element("host")?.Value?.Trim() ?? "";
            var path = root.Element("path")?.Value?.Trim() ?? "";
            var ts = root.Element("ts")?.Value?.Trim() ?? "";
            var s = root.Element("s")?.Value?.Trim() ?? "";
            if (host.Length == 0 || path.Length == 0 || ts.Length == 0 || s.Length == 0) return null;
            return new DownloadInfoXml(host, path, ts, s);
        }
        catch { return null; }
    }

    public static string FormatCoverUrl(string? coverUri, int size = 200)
    {
        if (string.IsNullOrWhiteSpace(coverUri)) return "";
        var u = coverUri.Trim().Replace("%%", $"{size}x{size}");
        return u.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? u : "https://" + u;
    }

    public static List<YmTrack> ParseTrackArray(JsonElement arr)
    {
        var list = new List<YmTrack>();
        if (arr.ValueKind != JsonValueKind.Array) return list;

        foreach (var el in arr.EnumerateArray())
        {
            // Rotor/wave returns { "track": { ... } }, search/tracks returns { ... } directly.
            var node = el.TryGetProperty("track", out var inner) && inner.ValueKind == JsonValueKind.Object ? inner : el;
            var track = ParseSingleTrack(node);
            if (track != null) list.Add(track);
        }
        return list;
    }

    public static YmTrack? ParseSingleTrack(JsonElement node)
    {
        if (node.ValueKind != JsonValueKind.Object) return null;
        var id = node.TryGetProperty("id", out var idEl) ? idEl.ToString() : "";
        var title = node.TryGetProperty("title", out var tEl) ? tEl.GetString() ?? "" : "";
        if (id.Length == 0 || title.Length == 0) return null;

        var artists = new List<string>();
        if (node.TryGetProperty("artists", out var aEl) && aEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in aEl.EnumerateArray())
            {
                if (a.TryGetProperty("name", out var nEl) && nEl.GetString() is { Length: > 0 } name)
                    artists.Add(name);
            }
        }

        string albumId = "";
        if (node.TryGetProperty("albums", out var albEl) && albEl.ValueKind == JsonValueKind.Array && albEl.GetArrayLength() > 0)
            albumId = albEl[0].TryGetProperty("id", out var aid) ? aid.ToString() : "";

        int dur = node.TryGetProperty("durationMs", out var dEl) && dEl.TryGetInt32(out var ms) ? ms : 0;
        var coverUri = node.TryGetProperty("coverUri", out var cEl) ? cEl.GetString() : null;
        if (string.IsNullOrWhiteSpace(coverUri) && node.TryGetProperty("ogImage", out var og))
            coverUri = og.GetString();

        return new YmTrack(id, albumId, title, string.Join(", ", artists), dur, FormatCoverUrl(coverUri));
    }

    // ------------------------------------------------------------------ OAuth device code flow

    public async Task<(DeviceCodeInfo? Info, string? Error)> StartDeviceAuthAsync(CancellationToken ct = default)
    {
        try
        {
            var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = DefaultClientId,
                ["device_id"] = Guid.NewGuid().ToString("N")[..16],
                ["device_name"] = DropProtocol.ResolveDeviceName(null),
            });
            using var resp = await _http.PostAsync(OAuthDeviceCodeUrl, form, ct).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return (null, $"HTTP {(int)resp.StatusCode}");

            using var doc = JsonDocument.Parse(body);
            var r = doc.RootElement;
            var deviceCode = r.GetProperty("device_code").GetString() ?? "";
            var userCode = r.GetProperty("user_code").GetString() ?? "";
            var verifyUrl = r.TryGetProperty("verification_url", out var v) ? v.GetString() ?? "https://ya.ru/device" : "https://ya.ru/device";
            int interval = r.TryGetProperty("interval", out var iv) && iv.TryGetInt32(out var s) ? Math.Clamp(s, 3, 15) : 5;
            int expires = r.TryGetProperty("expires_in", out var ex) && ex.TryGetInt32(out var e) ? e : 300;
            return (new DeviceCodeInfo(deviceCode, userCode, verifyUrl, interval, expires), null);
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }

    public async Task<(string? Token, string? Error)> PollDeviceTokenAsync(DeviceCodeInfo info, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddSeconds(Math.Min(info.ExpiresInSeconds, 300));
        while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(info.IntervalSeconds), ct).ConfigureAwait(false);
            try
            {
                var form = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "device_code",
                    ["code"] = info.DeviceCode,
                    ["client_id"] = DefaultClientId,
                    ["client_secret"] = DefaultClientSecret,
                });
                using var resp = await _http.PostAsync(OAuthTokenUrl, form, ct).ConfigureAwait(false);
                var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(body);
                var r = doc.RootElement;
                if (r.TryGetProperty("access_token", out var tokEl) && tokEl.GetString() is { Length: > 0 } tok)
                {
                    SetToken(tok);
                    return (tok, null);
                }
                var err = r.TryGetProperty("error", out var errEl) ? errEl.GetString() : "";
                if (err == "authorization_pending" || err == "slow_down") continue;
                return (null, string.IsNullOrEmpty(err) ? $"HTTP {(int)resp.StatusCode}" : err);
            }
            catch (OperationCanceledException) { return (null, "cancelled"); }
            catch (Exception ex) { return (null, ex.Message); }
        }
        return (null, L.T("Время ожидания кода истекло"));
    }

    // ------------------------------------------------------------------ authenticated API calls

    private HttpRequestMessage MakeRequest(HttpMethod method, string pathAndQuery)
    {
        var req = new HttpRequestMessage(method, ApiBase + pathAndQuery);
        if (_token.Length > 0)
            req.Headers.Authorization = new AuthenticationHeaderValue("OAuth", _token);
        return req;
    }

    private async Task<JsonDocument?> SendJsonAsync(HttpMethod method, string pathAndQuery, HttpContent? content = null, CancellationToken ct = default)
    {
        using var req = MakeRequest(method, pathAndQuery);
        if (content != null) req.Content = content;
        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) return null;
        var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<AccountStatus?> GetAccountStatusAsync(CancellationToken ct = default)
    {
        if (!HasToken) return null;
        try
        {
            using var doc = await SendJsonAsync(HttpMethod.Get, "/account/status", ct: ct).ConfigureAwait(false);
            if (doc == null || !doc.RootElement.TryGetProperty("result", out var res)) return null;
            var acc = res.GetProperty("account");
            var uid = acc.TryGetProperty("uid", out var uEl) ? uEl.ToString() : "";
            var login = acc.TryGetProperty("login", out var lEl) ? lEl.GetString() ?? "" : "";
            var display = acc.TryGetProperty("fullName", out var fEl) ? fEl.GetString() ?? login : login;
            bool plus = res.TryGetProperty("plus", out var pEl) && pEl.TryGetProperty("hasPlus", out var hp) && hp.GetBoolean();
            _uid = uid;
            return new AccountStatus(uid, login, string.IsNullOrWhiteSpace(display) ? login : display, plus);
        }
        catch { return null; }
    }

    public async Task<List<YmTrack>> SearchTracksAsync(string query, int page = 0, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];
        try
        {
            var url = $"/search?type=track&text={Uri.EscapeDataString(query.Trim())}&page={page}";
            using var doc = await SendJsonAsync(HttpMethod.Get, url, ct: ct).ConfigureAwait(false);
            if (doc == null) return [];
            if (doc.RootElement.TryGetProperty("result", out var res)
                && res.TryGetProperty("tracks", out var tracks)
                && tracks.TryGetProperty("results", out var results))
                return ParseTrackArray(results);
        }
        catch { }
        return [];
    }

    public const int DefaultLikesMax = 2000;
    public const int TrackBatchSize = 150;

    /// <summary>Splits track IDs into fixed-size batches for POST /tracks requests.</summary>
    public static List<List<string>> ChunkIds(IReadOnlyList<string> ids, int chunkSize = TrackBatchSize)
    {
        if (chunkSize <= 0) chunkSize = TrackBatchSize;
        var chunks = new List<List<string>>();
        for (int i = 0; i < ids.Count; i += chunkSize)
        {
            int count = Math.Min(chunkSize, ids.Count - i);
            var chunk = new List<string>(count);
            for (int j = 0; j < count; j++) chunk.Add(ids[i + j]);
            chunks.Add(chunk);
        }
        return chunks;
    }

    public async Task<List<YmTrack>> GetLikedTracksAsync(int max = DefaultLikesMax, Action<int, int>? onProgress = null, CancellationToken ct = default)
    {
        if (!HasToken) return [];
        try
        {
            if (_uid.Length == 0) await GetAccountStatusAsync(ct).ConfigureAwait(false);
            if (_uid.Length == 0) return [];

            using var doc = await SendJsonAsync(HttpMethod.Get, $"/users/{_uid}/likes/tracks", ct: ct).ConfigureAwait(false);
            if (doc == null) return [];
            var ids = new List<string>();
            if (doc.RootElement.TryGetProperty("result", out var res)
                && res.TryGetProperty("library", out var lib)
                && lib.TryGetProperty("tracks", out var arr)
                && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in arr.EnumerateArray())
                {
                    if (max > 0 && ids.Count >= max) break;
                    if (el.TryGetProperty("id", out var idEl)) ids.Add(idEl.ToString());
                }
            }
            if (ids.Count == 0) return [];

            var all = new List<YmTrack>(ids.Count);
            var chunks = ChunkIds(ids, TrackBatchSize);
            int requested = 0;
            foreach (var chunk in chunks)
            {
                ct.ThrowIfCancellationRequested();
                var form = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["track-ids"] = string.Join(",", chunk),
                });
                using var tracksDoc = await SendJsonAsync(HttpMethod.Post, "/tracks", form, ct).ConfigureAwait(false);
                if (tracksDoc != null && tracksDoc.RootElement.TryGetProperty("result", out var tRes))
                    all.AddRange(ParseTrackArray(tRes));
                requested += chunk.Count;
                onProgress?.Invoke(requested, ids.Count);
            }
            return all;
        }
        catch { }
        return [];
    }

    public static WaveBatch ParseWaveResponse(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Object) return new WaveBatch("", []);
        var batchId = result.TryGetProperty("batchId", out var bEl) ? bEl.GetString() ?? "" : "";
        var tracks = result.TryGetProperty("sequence", out var seq) ? ParseTrackArray(seq) : [];
        return new WaveBatch(batchId, tracks);
    }

    public static string BuildWaveFeedbackPayload(string type, string? trackId, string? albumId, double totalPlayedSeconds, DateTimeOffset now)
    {
        var ts = now.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        if (type == "radioStarted")
        {
            return JsonSerializer.Serialize(new
            {
                type = "radioStarted",
                timestamp = ts,
                from = "mobile-home-rup-default-lfi",
            });
        }
        var fullTrackId = !string.IsNullOrWhiteSpace(albumId) ? $"{trackId}:{albumId}" : (trackId ?? "");
        return JsonSerializer.Serialize(new
        {
            type,
            timestamp = ts,
            trackId = fullTrackId,
            totalPlayedSeconds = Math.Max(0, Math.Round(totalPlayedSeconds, 1)),
        });
    }

    public async Task<WaveBatch> GetWaveBatchAsync(string? queueId = null, CancellationToken ct = default)
    {
        if (!HasToken) return new WaveBatch("", []);
        try
        {
            var path = "/rotor/station/user:onyourwave/tracks?settings2=true";
            if (!string.IsNullOrEmpty(queueId)) path += $"&queue={Uri.EscapeDataString(queueId)}";
            using var doc = await SendJsonAsync(HttpMethod.Get, path, ct: ct).ConfigureAwait(false);
            if (doc != null && doc.RootElement.TryGetProperty("result", out var res))
                return ParseWaveResponse(res);
        }
        catch { }
        return new WaveBatch("", []);
    }

    public async Task<List<YmTrack>> GetWaveTracksAsync(string? queueId = null, CancellationToken ct = default) =>
        (await GetWaveBatchAsync(queueId, ct).ConfigureAwait(false)).Tracks;

    public async Task<bool> SendWaveFeedbackAsync(string type, string? batchId, string? trackId = null, string? albumId = null, double totalPlayedSeconds = 0, CancellationToken ct = default)
    {
        if (!HasToken || string.IsNullOrWhiteSpace(type)) return false;
        try
        {
            var path = "/rotor/station/user:onyourwave/feedback";
            if (!string.IsNullOrWhiteSpace(batchId))
                path += $"?batch-id={Uri.EscapeDataString(batchId)}";
            var json = BuildWaveFeedbackPayload(type, trackId, albumId, totalPlayedSeconds, DateTimeOffset.UtcNow);
            using var req = MakeRequest(HttpMethod.Post, path);
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    public async Task<string?> ResolveStreamUrlAsync(string trackId, bool preferHighQuality = true, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(trackId)) return null;
        try
        {
            using var doc = await SendJsonAsync(HttpMethod.Get, $"/tracks/{Uri.EscapeDataString(trackId)}/download-info", ct: ct).ConfigureAwait(false);
            if (doc == null || !doc.RootElement.TryGetProperty("result", out var res) || res.ValueKind != JsonValueKind.Array)
                return null;

            string? bestUrl = null;
            int bestBitrate = -1;
            foreach (var el in res.EnumerateArray())
            {
                var codec = el.TryGetProperty("codec", out var cEl) ? cEl.GetString() ?? "" : "";
                if (!codec.Equals("mp3", StringComparison.OrdinalIgnoreCase)) continue;
                int br = el.TryGetProperty("bitrateInKbps", out var bEl) && bEl.TryGetInt32(out var bv) ? bv : 0;
                bool better = preferHighQuality ? br > bestBitrate : (bestBitrate < 0 || br < bestBitrate);
                if (better && el.TryGetProperty("downloadInfoUrl", out var uEl) && uEl.GetString() is { Length: > 0 } u)
                {
                    bestBitrate = br;
                    bestUrl = u;
                }
            }
            if (bestUrl == null) return null;

            var xml = await _http.GetStringAsync(bestUrl, ct).ConfigureAwait(false);
            var info = ParseDownloadInfoXml(xml);
            return info == null ? null : BuildSignedStreamUrl(info.Host, info.Path, info.Ts, info.S);
        }
        catch { return null; }
    }

    public async Task<bool> SetLikeAsync(string trackId, bool like, CancellationToken ct = default)
    {
        if (!HasToken || string.IsNullOrWhiteSpace(trackId)) return false;
        try
        {
            if (_uid.Length == 0) await GetAccountStatusAsync(ct).ConfigureAwait(false);
            if (_uid.Length == 0) return false;
            var action = like ? "add-multiple" : "remove";
            var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["track-ids"] = trackId });
            using var req = MakeRequest(HttpMethod.Post, $"/users/{_uid}/likes/tracks/{action}");
            req.Content = form;
            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }
}
