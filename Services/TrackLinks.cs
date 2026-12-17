using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

/// <summary>
/// The address of one track, so a liked song starts playing at a click instead of opening a search. Windows tells
/// what plays, not its page: the page is found where the service lets anyone look it up — YouTube and YouTube
/// Music by their search page, Deezer and Apple Music by their open search interfaces. Spotify, Yandex Music, VK
/// and SoundCloud give it only to a signed-in app: for them it stays a search. Only the artist and the title are sent,
/// and only to the service the song played in.
/// </summary>
public static class TrackLinks
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        // YouTube answers a plain client with a page without results
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36");
        http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-US,en;q=0.8");
        return http;
    }

    /// <summary>Services whose track pages can be found here.</summary>
    public static bool CanFind(string? service) => service is "YouTube Music" or "YouTube" or "Deezer" or "Apple Music" or "Яндекс Музыка";

    /// <summary>The track's page in that service ("Artist Title" looked up), or null.</summary>
    public static async Task<string?> FindAsync(string service, string query)
    {
        query = query.Replace(" — ", " ").Trim();
        if (query.Length == 0) return null;
        try
        {
            switch (service)
            {
                case "YouTube Music":
                case "YouTube":
                {
                    var html = await Http.GetStringAsync("https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(query));
                    return FirstVideoId(html) is { } id ? (service == "YouTube Music" ? "https://music.youtube.com/watch?v=" : "https://www.youtube.com/watch?v=") + id : null;
                }
                case "Deezer":
                {
                    using var doc = JsonDocument.Parse(await Http.GetStringAsync("https://api.deezer.com/search?limit=1&q=" + Uri.EscapeDataString(query)));
                    return doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array && data.GetArrayLength() > 0
                           && data[0].TryGetProperty("link", out var link) && link.GetString() is { } u && u.StartsWith("https://", StringComparison.Ordinal) ? u : null;
                }
                case "Apple Music":
                {
                    using var doc = JsonDocument.Parse(await Http.GetStringAsync("https://itunes.apple.com/search?entity=song&limit=1&term=" + Uri.EscapeDataString(query)));
                    return doc.RootElement.TryGetProperty("results", out var r) && r.ValueKind == JsonValueKind.Array && r.GetArrayLength() > 0
                           && r[0].TryGetProperty("trackViewUrl", out var link) && link.GetString() is { } u && u.StartsWith("https://", StringComparison.Ordinal) ? u : null;
                }
                case "Яндекс Музыка":
                {
                    var json = await Http.GetStringAsync("https://api.music.yandex.net/search?text=" + Uri.EscapeDataString(query) + "&type=track&page=0");
                    return FirstYandexTrackUrl(json, query);
                }
            }
        }
        catch (Exception e) { Log.Write($"liked: find in {service}: {e.GetType().Name}: {e.Message}"); }
        return null;
    }

    /// <summary>Parses the best matching Yandex Music track URL from <c>api.music.yandex.net/search</c> JSON.</summary>
    public static string? FirstYandexTrackUrl(string json, string query = "")
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("result", out var res)
                || !res.TryGetProperty("tracks", out var tracks)
                || !tracks.TryGetProperty("results", out var list)
                || list.ValueKind != JsonValueKind.Array
                || list.GetArrayLength() == 0)
                return null;

            var qTokens = Regex.Split(query.ToLowerInvariant().Replace('ё', 'е'), @"[^a-zа-я0-9]+")
                .Where(t => t.Length >= 2)
                .ToArray();

            string? bestUrl = null;
            int bestScore = -1;
            foreach (var item in list.EnumerateArray().Take(8))
            {
                if (!item.TryGetProperty("id", out var idEl)) continue;
                var trackId = idEl.ValueKind == JsonValueKind.Number ? idEl.GetRawText() : idEl.GetString();
                if (string.IsNullOrWhiteSpace(trackId)) continue;

                string? albumId = null;
                if (item.TryGetProperty("albums", out var albums) && albums.ValueKind == JsonValueKind.Array && albums.GetArrayLength() > 0
                    && albums[0].TryGetProperty("id", out var albEl))
                {
                    albumId = albEl.ValueKind == JsonValueKind.Number ? albEl.GetRawText() : albEl.GetString();
                }

                string url = !string.IsNullOrWhiteSpace(albumId)
                    ? $"https://music.yandex.ru/album/{albumId}/track/{trackId}"
                    : $"https://music.yandex.ru/track/{trackId}";

                if (qTokens.Length == 0) return url;

                var title = item.TryGetProperty("title", out var tEl) ? tEl.GetString() ?? "" : "";
                var artists = item.TryGetProperty("artists", out var aEl) && aEl.ValueKind == JsonValueKind.Array
                    ? string.Join(" ", aEl.EnumerateArray().Select(a => a.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : ""))
                    : "";
                var hay = $"{artists} {title}".ToLowerInvariant().Replace('ё', 'е');
                int score = qTokens.Count(tok => hay.Contains(tok, StringComparison.Ordinal));
                if (score > bestScore)
                {
                    bestScore = score;
                    bestUrl = url;
                }
            }
            return bestUrl;
        }
        catch { return null; }
    }

    /// <summary>The first video among a YouTube search page's results (not an advert), or null.</summary>
    public static string? FirstVideoId(string html)
    {
        var m = Regex.Match(html, "\"videoRenderer\":\\{\"videoId\":\"([A-Za-z0-9_-]{11})\"");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>
    /// The page the island's own player shows, when it is one track's: "…/watch?v=ID" (YouTube, YouTube Music: kept
    /// to the video alone, not the queue it was in), "…/track/…" (Spotify, Deezer), Apple's "?i=". Else null.
    /// </summary>
    public static string? TrackPage(string? url)
    {
        if (url == null || !Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return null;
        var v = Regex.Match(u.Query, @"(?:^\?|&)v=([A-Za-z0-9_-]{11})");
        if (u.Host.EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase) && u.AbsolutePath == "/watch" && v.Success)
            return $"https://{u.Host}/watch?v={v.Groups[1].Value}";
        if ((u.Host.EndsWith("yandex.ru", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith("yandex.com", StringComparison.OrdinalIgnoreCase))
            && Regex.Match(u.AbsolutePath, @"^/(?:album/\d+/)?track/\d+") is { Success: true } ym)
            return $"https://{u.Host}{ym.Value}";
        if (u.AbsolutePath.Contains("/track/", StringComparison.OrdinalIgnoreCase)) return u.GetLeftPart(UriPartial.Path);
        if (u.Host.Equals("music.apple.com", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(u.Query, @"(?:^\?|&)i=\d+")) return url;
        return null;
    }
}
