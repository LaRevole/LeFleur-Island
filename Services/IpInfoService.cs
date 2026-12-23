using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace DynamicIsland.Services;

/// <summary>Cached public IP geolocation snapshot for the Control Center badge.</summary>
public sealed record IpInfoSnapshot(
    string Ip,
    string Country,
    string CountryCode,
    string City,
    DateTimeOffset FetchedAt);

/// <summary>
/// Lightweight, cached public IP / country lookup (for VPN verification).
/// Queries only on demand, on VPN toggle, or once every 5 minutes.
/// </summary>
public sealed class IpInfoService : IDisposable
{
    public static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(5);
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static string FlagsDir => Path.Combine(Path.GetDirectoryName(Settings.FilePath)!, "flags");

    private readonly HttpClient _http;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly bool _ownsHttp;
    private bool _disposed;

    public IpInfoSnapshot? Current { get; private set; }
    public event Action? Changed;

    public IpInfoService(HttpClient? http = null)
    {
        if (http != null)
        {
            _http = http;
            _ownsHttp = false;
        }
        else
        {
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
            _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "LeFleurIsland/2.5.1");
            _ownsHttp = true;
        }
    }

    /// <summary>Converts an ISO 3166-1 alpha-2 country code (e.g. "RU", "DE") to a flag emoji.</summary>
    public static string CountryCodeToFlag(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return "";
        var s = code.Trim().ToUpperInvariant();
        if (s.Length != 2) return "";
        char c0 = s[0], c1 = s[1];
        if (c0 is < 'A' or > 'Z' || c1 is < 'A' or > 'Z') return "";
        return char.ConvertFromUtf32(0x1F1E6 + (c0 - 'A')) + char.ConvertFromUtf32(0x1F1E6 + (c1 - 'A'));
    }

    /// <summary>Returns the PNG flag URL (40px wide, ~1 KB) for a valid ISO alpha-2 country code.</summary>
    public static string GetFlagImageUrl(string? code)
    {
        var cc = NormalizeCountryCode(code);
        return cc.Length == 2 ? $"https://flagcdn.com/w40/{cc.ToLowerInvariant()}.png" : "";
    }

    /// <summary>Returns the local cache path for a country flag PNG.</summary>
    public static string GetFlagCachePath(string? code, string? cacheDir = null)
    {
        var cc = NormalizeCountryCode(code);
        if (cc.Length != 2) return "";
        return Path.Combine(cacheDir ?? FlagsDir, $"{cc.ToLowerInvariant()}.png");
    }

    public static bool IsValidPng(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= PngSignature.Length && bytes[..PngSignature.Length].SequenceEqual(PngSignature);

    private static string NormalizeCountryCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return "";
        var s = code.Trim().ToUpperInvariant();
        if (s.Length != 2 || s[0] is < 'A' or > 'Z' || s[1] is < 'A' or > 'Z') return "";
        return s;
    }

    /// <summary>
    /// Ensures a small PNG flag image is cached locally and returns its path, or null on failure.
    /// </summary>
    public async Task<string?> EnsureFlagImageAsync(string? code, string? cacheDir = null, CancellationToken ct = default)
    {
        var cc = NormalizeCountryCode(code);
        if (cc.Length != 2) return null;

        var path = GetFlagCachePath(cc, cacheDir);
        try
        {
            if (File.Exists(path))
            {
                var existing = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
                if (IsValidPng(existing)) return path;
            }
        }
        catch { /* re-download */ }

        if (_disposed) return null;
        var url = GetFlagImageUrl(cc);
        try
        {
            using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            var data = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            if (!IsValidPng(data)) return null;

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            await File.WriteAllBytesAsync(tmp, data, ct).ConfigureAwait(false);
            File.Move(tmp, path, overwrite: true);
            return path;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or ObjectDisposedException or IOException)
        {
            Log.Write("ipinfo flag: " + url + ": " + ex.GetType().Name);
            return null;
        }
    }

    /// <summary>Parses a JSON payload from https://ipwho.is/.</summary>
    public static IpInfoSnapshot? ParseIpWhoIs(string? json, DateTimeOffset? now = null)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (root.TryGetProperty("success", out var okProp) && okProp.ValueKind == JsonValueKind.False)
                return null;

            var ip = ReadString(root, "ip");
            var country = ReadString(root, "country");
            var code = ReadString(root, "country_code").ToUpperInvariant();
            var city = ReadString(root, "city");
            if (code.Length == 0 && country.Length == 0) return null;
            return new IpInfoSnapshot(ip, country, code, city, now ?? DateTimeOffset.UtcNow);
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Parses a JSON payload from https://ipapi.co/json/.</summary>
    public static IpInfoSnapshot? ParseIpApi(string? json, DateTimeOffset? now = null)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (root.TryGetProperty("error", out var errProp) && errProp.ValueKind == JsonValueKind.True)
                return null;

            var ip = ReadString(root, "ip");
            var country = ReadString(root, "country_name");
            var code = ReadString(root, "country_code").ToUpperInvariant();
            var city = ReadString(root, "city");
            if (code.Length == 0 && country.Length == 0) return null;
            return new IpInfoSnapshot(ip, country, code, city, now ?? DateTimeOffset.UtcNow);
        }
        catch (JsonException) { return null; }
    }

    public async Task<IpInfoSnapshot?> RefreshAsync(bool force = false, CancellationToken ct = default)
    {
        if (_disposed) return Current;
        if (!force && Current is { } cached && DateTimeOffset.UtcNow - cached.FetchedAt < CacheDuration)
            return cached;

        if (!await _gate.WaitAsync(0, ct).ConfigureAwait(false))
            return Current;

        try
        {
            if (_disposed) return Current;
            if (!force && Current is { } cachedAgain && DateTimeOffset.UtcNow - cachedAgain.FetchedAt < CacheDuration)
                return cachedAgain;

            var snap = await FetchOneAsync("https://ipwho.is/", ParseIpWhoIs, ct).ConfigureAwait(false)
                       ?? await FetchOneAsync("https://ipapi.co/json/", ParseIpApi, ct).ConfigureAwait(false);

            if (snap != null && !_disposed)
            {
                Current = snap;
                Changed?.Invoke();
            }
            return Current;
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or HttpRequestException)
        {
            return Current;
        }
        finally
        {
            try { _gate.Release(); } catch (ObjectDisposedException) { }
        }
    }

    private async Task<IpInfoSnapshot?> FetchOneAsync(string url, Func<string, DateTimeOffset?, IpInfoSnapshot?> parser, CancellationToken ct)
    {
        try
        {
            using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return parser(json, DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or ObjectDisposedException)
        {
            Log.Write("ipinfo: " + url + ": " + ex.GetType().Name);
            return null;
        }
    }

    private static string ReadString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()?.Trim() ?? ""
            : "";

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_ownsHttp) _http.Dispose();
        _gate.Dispose();
    }
}
