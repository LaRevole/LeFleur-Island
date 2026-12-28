using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

public sealed class ActivityCategory
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public long? ParentId { get; set; }
    public string ColorHex { get; set; } = "#8E8E93";
    public string RuleRegex { get; set; } = "";
    /// <summary>app, title, or both.</summary>
    public string MatchField { get; set; } = "both";
    /// <summary>1 = productive, 0 = neutral, -1 = distracting.</summary>
    public int IsProductive { get; set; }
}

/// <summary>
/// ActivityWatch-style category matching, browser title/domain parsing, and privacy detection.
/// </summary>
public static class ActivityCategories
{
    private static readonly HashSet<string> BrowserApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "opera_gx", "vivaldi", "yandex", "browser",
        "waterfox", "librewolf", "tor", "zen", "arc", "chromium", "floorp", "thorium",
    };

    private static readonly string[] IncognitoMarkers =
    [
        "Incognito", "InPrivate", "Private Browsing", "Приватный просмотр",
        "Режим инкогнито", "Режим Инкогнито", "Приватное окно", "Tor Browser",
    ];

    private static readonly (string Pattern, string Label)[] KnownSitePatterns =
    [
        ("YouTube", "youtube.com"),
        ("GitHub", "github.com"),
        ("GitLab", "gitlab.com"),
        ("Stack Overflow", "stackoverflow.com"),
        ("Reddit", "reddit.com"),
        ("Telegram Web", "web.telegram.org"),
        ("Discord", "discord.com"),
        ("Twitch", "twitch.tv"),
        ("VK", "vk.com"),
        ("ВКонтакте", "vk.com"),
        ("Яндекс Музыка", "music.yandex.ru"),
        ("Yandex Music", "music.yandex.ru"),
        ("Spotify", "open.spotify.com"),
        ("ChatGPT", "chatgpt.com"),
        ("Claude", "claude.ai"),
        ("Figma", "figma.com"),
        ("Notion", "notion.so"),
        ("Google Docs", "docs.google.com"),
        ("Google Drive", "drive.google.com"),
        ("Gmail", "mail.google.com"),
        ("Кинопоиск", "kinopoisk.ru"),
        ("Netflix", "netflix.com"),
        ("Wikipedia", "wikipedia.org"),
        ("Википедия", "wikipedia.org"),
        ("Habr", "habr.com"),
        ("Хабр", "habr.com"),
    ];

    private static readonly Regex DomainInTitle = new(
        @"\b([a-zA-Z0-9-]+\.(?:com|ru|org|net|io|dev|ai|tv|me|gg|app|co|info|edu|gov|by|ua|kz)(?:\.[a-zA-Z]{2})?)\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex BrowserSuffix = new(
        @"\s+[-—–|]\s+(?:Google Chrome|Microsoft\s*Edge|Mozilla Firefox|Brave|Opera(?:\s+GX)?|Vivaldi|Yandex(?:\s+Browser)?|Яндекс\s+Браузер|Chromium|Zen Browser|Arc).*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static IReadOnlyList<ActivityCategory> Defaults() =>
    [
        new() { Name = "Работа", ColorHex = "#0A84FF", RuleRegex = @"\b(excel|word|powerpnt|outlook|onenote|winword|libreoffice|notion|obsidian|todoist|jira|trello|slack|teams)\b", MatchField = "app", IsProductive = 1 },
        new() { Name = "Разработка", ColorHex = "#30D158", RuleRegex = @"\b(code|devenv|rider|clion|pycharm|webstorm|goland|intellij|sublime_text|notepad\+\+|antigravity|cursor|windsurf|terminal|windowsterminal|pwsh|powershell|cmd|git|github|gitlab|stackoverflow|docker|postman|wsl)\b", MatchField = "both", IsProductive = 1 },
        new() { Name = "Дизайн", ColorHex = "#BF5AF2", RuleRegex = @"\b(figma|photoshop|illustrator|blender|afterfx|premiere|davinci|gimp|inkscape|affinity|canva)\b", MatchField = "both", IsProductive = 1 },
        new() { Name = "Браузер", ColorHex = "#64D2FF", RuleRegex = @"\b(chrome|msedge|firefox|brave|opera|opera_gx|vivaldi|yandex|browser|chromium|zen|arc)\b", MatchField = "app", IsProductive = 0 },
        new() { Name = "Общение", ColorHex = "#5E5CE6", RuleRegex = @"\b(telegram|ayugram|discord|whatsapp|viber|skype|zoom|signal|element|vk|вконтакте|gmail|mail)\b", MatchField = "both", IsProductive = 0 },
        new() { Name = "Медиа", ColorHex = "#FF9F0A", RuleRegex = @"\b(youtube|twitch|netflix|kinopoisk|кинопоиск|vlc|mpv|aimp|spotify|music\.yandex|яндекс музыка|soundcloud|potplayer|mpc-hc)\b", MatchField = "both", IsProductive = -1 },
        new() { Name = "Игры", ColorHex = "#FF453A", RuleRegex = @"\b(steam|cs2|csgo|dota2|valorant|fortnite|minecraft|roblox|terraria|tmodloader|epicgames|battle\.net|riotclient|genshin|gta5|cyberpunk|eldenring|overwatch|apex|witcher|unity)\b", MatchField = "both", IsProductive = -1 },
        new() { Name = "Система", ColorHex = "#2DD4BF", RuleRegex = @"\b(explorer|taskmgr|regedit|control|systemsettings|mmc|mmc\.exe|installer|msiexec|lockapp|searchhost|shellexperiencehost|dynamicisland|snippingtool)\b", MatchField = "app", IsProductive = 0 },
    ];

    public static bool IsBrowser(string? app) =>
        !string.IsNullOrWhiteSpace(app) && BrowserApps.Contains(NormalizeApp(app));

    public static string NormalizeApp(string? app)
    {
        if (string.IsNullOrWhiteSpace(app)) return "unknown";
        var name = app.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];
        return name.ToLowerInvariant();
    }

    public static bool IsIncognitoTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return false;
        foreach (var marker in IncognitoMarkers)
            if (title.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    /// <summary>
    /// Strips browser branding suffix and detects a site/domain hint when available inside the window title.
    /// </summary>
    public static (string CleanTitle, string? Domain) ParseBrowserTitle(string? app, string? rawTitle)
    {
        var title = (rawTitle ?? "").Trim();
        if (title.Length == 0 || !IsBrowser(app)) return (title, null);

        title = BrowserSuffix.Replace(title, "").Trim();
        var m = DomainInTitle.Match(title);
        if (m.Success)
            return (title, m.Groups[1].Value.ToLowerInvariant());

        foreach (var (pattern, domain) in KnownSitePatterns)
        {
            if (title.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                return (title, domain);
        }

        return (title, null);
    }

    private static readonly ConcurrentDictionary<string, Regex?> CompiledRules = new(StringComparer.Ordinal);

    /// <summary>Validates a category regex pattern and returns an error message when invalid.</summary>
    public static bool IsValidRegex(string? pattern, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(pattern)) return true;
        try
        {
            _ = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(20));
            return true;
        }
        catch (ArgumentException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static Regex? GetCompiledRegex(string pattern) =>
        CompiledRules.GetOrAdd(pattern, static p =>
        {
            try { return new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(20)); }
            catch (ArgumentException) { return null; }
        });

    public static ActivityCategory? MatchCategory(
        IReadOnlyList<ActivityCategory> categories,
        string app,
        string title)
    {
        // Prefer child categories (ParentId != null) and longer/more specific regex rules
        ActivityCategory? best = null;
        int bestScore = -1;
        foreach (var cat in categories)
        {
            if (string.IsNullOrWhiteSpace(cat.RuleRegex)) continue;
            var rx = GetCompiledRegex(cat.RuleRegex);
            if (rx == null) continue;

            string target = (cat.MatchField ?? "both").ToLowerInvariant() switch
            {
                "app" => app,
                "title" => title,
                _ => app + " " + title,
            };
            bool matched;
            try { matched = rx.IsMatch(target); }
            catch (RegexMatchTimeoutException) { matched = false; }

            if (!matched) continue;
            int score = (cat.ParentId.HasValue ? 1000 : 0) + cat.RuleRegex.Length;
            if (score > bestScore)
            {
                bestScore = score;
                best = cat;
            }
        }
        return best;
    }
}
