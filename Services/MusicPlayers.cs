using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using global::Windows.Media.Core;
using global::Windows.Media.Playback;
using global::Windows.Storage;
using global::Windows.Storage.FileProperties;
using global::Windows.Storage.Streams;

namespace DynamicIsland.Services;

/// <summary>What Atoll itself can play: the services' own sites, internet radio and the user's files.</summary>
public static class MusicPlayers
{
    /// <summary>A source in the Music tab; a site has an address and a search address ({0} = the escaped query) and the page of the user's playlists.</summary>
    public sealed record Player(string Id, string Name, string Home = "", string Search = "", string Playlists = "")
    {
        public bool IsSite => Home.Length > 0;
        public override string ToString() => L.T(Name);
    }

    public static readonly Player[] All =
    [
        new("ytmusic", "YouTube Music", "https://music.youtube.com/", "https://music.youtube.com/search?q={0}", "https://music.youtube.com/library/playlists"),
        new("youtube", "YouTube", "https://www.youtube.com/", "https://www.youtube.com/results?search_query={0}", "https://www.youtube.com/feed/playlists"),
        new("spotify", "Spotify", "https://open.spotify.com/", "https://open.spotify.com/search/{0}", "https://open.spotify.com/collection/playlists"),
        new("soundcloud", "SoundCloud", "https://soundcloud.com/", "https://soundcloud.com/search?q={0}", "https://soundcloud.com/you/sets"),
        new("deezer", "Deezer", "https://www.deezer.com/", "https://www.deezer.com/search/{0}", "https://www.deezer.com/profile/me/playlists"),
        new("apple", "Apple Music", "https://music.apple.com/", "https://music.apple.com/search?term={0}", "https://music.apple.com/library/all-playlists"),
        new("yandex", "Яндекс Музыка", "https://music.yandex.ru/", "https://music.yandex.ru/search?text={0}", "https://music.yandex.ru/collection"),
        // VK doesn't report to Windows media controls: its shim and the ad cleanup live in Assets/music-extras/vk.js and vk.css
        new("vk", "VK Музыка", "https://vk.com/audio", "https://vk.com/audio?q={0}", "https://vk.com/audio"),
        new("radio", "Радио"),
        new("files", "Свои файлы"),
    ];

    /// <summary>Pop-ups that stay in Atoll: the services and their sign-in pages.</summary>
    public static readonly string[] Hosts =
    [
        "youtube.com", "spotify.com", "soundcloud.com", "deezer.com", "music.apple.com",
        "yandex.ru", "yandex.com", "ya.ru",
        "vk.com", "vk.ru",   // signing in goes through id.vk.com, which is under .vk.com
        "accounts.google.com", "appleid.apple.com", "idmsa.apple.com", "www.facebook.com",
    ];

    /// <summary>The source with this id; the first one when it is unknown.</summary>
    public static Player ById(string id) => All.FirstOrDefault(p => p.Id == id) ?? All[0];

    /// <summary>Finds an embedded site/player by its id or display name; null when unknown.</summary>
    public static Player? ByName(string? nameOrId) =>
        string.IsNullOrWhiteSpace(nameOrId)
            ? null
            : All.FirstOrDefault(p => p.Name.Equals(nameOrId, StringComparison.OrdinalIgnoreCase)
                                   || p.Id.Equals(nameOrId, StringComparison.OrdinalIgnoreCase));

    /// <summary>The folders inside the music folder that hold music: its playlists.</summary>
    public static List<string> FindFolders(string folder) =>
        FindFiles(folder, "", 5000).Select(f => Path.GetDirectoryName(f)!).Distinct().Where(d => d != folder.TrimEnd('\\', '/')).ToList();

    public static string AddressFor(Player site, string query) =>
        string.IsNullOrWhiteSpace(query) ? site.Home : string.Format(site.Search, Uri.EscapeDataString(query.Trim()));

    private static readonly string[] Types = [".mp3", ".m4a", ".aac", ".flac", ".wav", ".wma", ".ogg", ".opus"];

    /// <summary>The music files of a folder (and its subfolders) whose path has every word of the query.</summary>
    public static List<string> FindFiles(string folder, string query, int max = 200)
    {
        if (!Directory.Exists(folder)) return [];
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
            .Where(f => Types.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .Where(f => words.All(w => Path.GetRelativePath(folder, f).Contains(w, StringComparison.CurrentCultureIgnoreCase)))
            .Take(max).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Locates AIMP.exe from a running AIMP process or standard installation paths.</summary>
    public static string? FindAimpExecutable()
    {
        try
        {
            var procs = System.Diagnostics.Process.GetProcessesByName("AIMP");
            try
            {
                foreach (var p in procs)
                {
                    var path = Native.ProcessPath((uint)p.Id);
                    if (!string.IsNullOrWhiteSpace(path) && File.Exists(path)) return path;
                }
            }
            finally { foreach (var p in procs) p.Dispose(); }
        }
        catch { /* ignore */ }

        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "AIMP", "AIMP.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "AIMP", "AIMP.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "AIMP", "AIMP.exe"),
        ];
        foreach (var c in candidates)
            if (!string.IsNullOrWhiteSpace(c) && File.Exists(c)) return c;

        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\AIMP.exe");
            if (key?.GetValue(null) is string regPath && File.Exists(regPath.Trim('"')))
                return regPath.Trim('"');
        }
        catch { /* ignore */ }

        return null;
    }

    /// <summary>Opens a local audio file in AIMP (reusing the running single-instance player when open).</summary>
    public static bool LaunchInAimp(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return false;
        var exe = FindAimpExecutable();
        if (exe == null) return false;
        try
        {
            using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, $"\"{filePath}\"")
            {
                UseShellExecute = false,
            });
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("liked: launch AIMP: " + ex.GetType().Name + ": " + ex.Message);
            return false;
        }
    }

    public readonly record struct AimpPlaylistMatch(
        string PlaylistPath,
        string PlaylistId,
        string PlaylistName,
        int TargetIndex,
        int CurrentIndex,
        int TrackCount = 0)
    {
        public string PlaylistKey => !string.IsNullOrWhiteSpace(PlaylistId) ? PlaylistId : PlaylistName;
    }

    /// <summary>Sends a command-line switch such as <c>/PREV</c> to the running AIMP instance.</summary>
    public static bool SendAimpCliCommand(string arguments)
    {
        var exe = FindAimpExecutable();
        if (exe == null) return false;
        try
        {
            using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, arguments)
            {
                UseShellExecute = false,
            });
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"aimp cli ({arguments}): " + ex.GetType().Name + ": " + ex.Message);
            return false;
        }
    }

    /// <summary>Plays an existing track inside an AIMP playlist by playlist UUID/name and 0-based index without duplicating it.</summary>
    public static bool PlayInAimpPlaylist(string playlistIdOrName, int trackIndex)
    {
        if (string.IsNullOrWhiteSpace(playlistIdOrName) || trackIndex < 0) return false;
        return SendAimpCliCommand($"/PLAY=\"{playlistIdOrName}\";{trackIndex}");
    }

    internal static IReadOnlySet<string> ReadAimpActivePlaylistKeys(string? aimpIniPath = null)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var ini = aimpIniPath ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "AIMP", "AIMP.ini");
            if (!File.Exists(ini)) return keys;
            foreach (var raw in File.ReadLines(ini))
            {
                var line = raw.Trim();
                if (line.StartsWith("PlayingStorage=", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("ActiveStorage=", StringComparison.OrdinalIgnoreCase))
                {
                    var val = line[(line.IndexOf('=') + 1)..].Trim();
                    if (!string.IsNullOrWhiteSpace(val)) keys.Add(val);
                }
            }
        }
        catch { }
        return keys;
    }

    /// <summary>
    /// Reads all track paths inside AIMP playlist files (<c>*.aimppl4</c>), returning the playlist metadata and
    /// 0-based index where <paramref name="targetPath"/> lives (plus <paramref name="currentPath"/>'s index if in the same playlist).
    /// </summary>
    public static AimpPlaylistMatch? FindTrackInAimpPlaylists(
        string targetPath, string? currentPath = null, string? aimpPlaylistsDir = null, string? aimpIniPath = null)
    {
        var matches = FindTrackMatchesInAimpPlaylists(targetPath, currentPath, aimpPlaylistsDir, aimpIniPath);
        return matches.Count > 0 ? matches[0] : null;
    }

    /// <summary>
    /// Reads all track paths inside AIMP playlist files (<c>*.aimppl4</c>), returning all matches ordered so the
    /// playlist containing <paramref name="currentPath"/> and active/playing playlists in <c>AIMP.ini</c> come first.
    /// </summary>
    public static IReadOnlyList<AimpPlaylistMatch> FindTrackMatchesInAimpPlaylists(
        string targetPath, string? currentPath = null, string? aimpPlaylistsDir = null, string? aimpIniPath = null)
    {
        if (string.IsNullOrWhiteSpace(targetPath)) return [];
        var plsDir = aimpPlaylistsDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AIMP", "PLS");
        if (!Directory.Exists(plsDir)) return [];
        try
        {
            var activeKeys = ReadAimpActivePlaylistKeys(aimpIniPath);
            var scored = new List<(int Priority, AimpPlaylistMatch Match)>();
            foreach (var pls in Directory.EnumerateFiles(plsDir, "*.aimppl4"))
            {
                var (id, name, entries) = ReadAimpPlaylist(pls);
                int targetIdx = entries.FindIndex(p => AimpRemote.SamePath(p, targetPath));
                if (targetIdx < 0) continue;
                int curIdx = !string.IsNullOrWhiteSpace(currentPath)
                    ? entries.FindIndex(p => AimpRemote.SamePath(p, currentPath))
                    : -1;
                bool isActive = (!string.IsNullOrWhiteSpace(id) && activeKeys.Contains(id))
                    || (!string.IsNullOrWhiteSpace(name) && activeKeys.Contains(name));
                int priority = (curIdx >= 0 ? 0 : 2) + (isActive ? 0 : 1);
                scored.Add((priority, new AimpPlaylistMatch(pls, id, name, targetIdx, curIdx, entries.Count)));
            }
            return scored
                .OrderBy(x => x.Priority)
                .Select(x => x.Match)
                .ToArray();
        }
        catch { /* unreadable playlist */ }
        return [];
    }

    private static (string Id, string Name, List<string> Entries) ReadAimpPlaylist(string playlistFile)
    {
        string id = "", name = Path.GetFileNameWithoutExtension(playlistFile);
        var list = new List<string>();
        bool inContent = false;
        foreach (var rawLine in File.ReadLines(playlistFile, System.Text.Encoding.Unicode))
        {
            if (!inContent)
            {
                if (rawLine.Equals("#-----CONTENT-----#", StringComparison.OrdinalIgnoreCase))
                {
                    inContent = true;
                    continue;
                }
                if (rawLine.StartsWith("ID=", StringComparison.OrdinalIgnoreCase))
                    id = rawLine[3..].Trim();
                else if (rawLine.StartsWith("Name=", StringComparison.OrdinalIgnoreCase))
                    name = rawLine[5..].Trim();
                continue;
            }
            if (rawLine.Length < 4 || (rawLine[1] != ':' && !rawLine.StartsWith(@"\\", StringComparison.Ordinal))) continue;
            int bar = rawLine.IndexOf('|');
            var p = (bar > 0 ? rawLine[..bar] : rawLine).Trim();
            if (Types.Contains(Path.GetExtension(p).ToLowerInvariant()))
                list.Add(p);
        }
        return (id, name, list);
    }

    /// <summary>
    /// Searches AIMP playlists (%APPDATA%\AIMP\PLS\*.aimppl4) and local music folders for a saved favorite
    /// ("Artist — Title" or "Title") whose file path wasn't cached yet.
    /// </summary>
    public static string? FindLocalTrackMatch(string trackKey, string? aimpPlaylistsDir = null, params string?[] folders)
    {
        if (string.IsNullOrWhiteSpace(trackKey)) return null;
        var sep = trackKey.IndexOf(" — ", StringComparison.Ordinal);
        string artist = sep >= 0 ? trackKey[..sep].Trim() : "";
        string title = sep >= 0 ? trackKey[(sep + 3)..].Trim() : trackKey.Trim();
        string fullQuery = (artist + " " + title).Trim();
        var fullTokens = TokenizeTrack(fullQuery);
        var titleTokens = TokenizeTrack(title);
        if (titleTokens.Count == 0 && fullTokens.Count == 0) return null;

        var candidates = new List<string>();
        var plsDir = aimpPlaylistsDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AIMP", "PLS");
        if (Directory.Exists(plsDir))
        {
            try
            {
                foreach (var pls in Directory.EnumerateFiles(plsDir, "*.aimppl4"))
                {
                    foreach (var rawLine in File.ReadLines(pls, System.Text.Encoding.Unicode))
                    {
                        if (rawLine.Length < 4 || rawLine[1] != ':' && !rawLine.StartsWith(@"\\", StringComparison.Ordinal)) continue;
                        int bar = rawLine.IndexOf('|');
                        var p = (bar > 0 ? rawLine[..bar] : rawLine).Trim();
                        if (Types.Contains(Path.GetExtension(p).ToLowerInvariant()) && File.Exists(p))
                            candidates.Add(p);
                    }
                }
            }
            catch { /* unreadable playlist */ }
        }

        string? best = PickBestTrackFile(candidates, fullTokens, titleTokens);
        if (best != null) return best;

        foreach (var folder in folders.Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var found = FindFiles(folder!, fullQuery, 40);
            if (found.Count == 0 && title.Length > 0) found = FindFiles(folder!, title, 40);
            best = PickBestTrackFile(found, fullTokens, titleTokens);
            if (best != null) return best;
        }
        return null;
    }

    private static List<string> TokenizeTrack(string s) =>
        s.Split([' ', '-', '—', '_', '.', ',', '(', ')', '[', ']'], StringSplitOptions.RemoveEmptyEntries)
         .Where(t => t.Length >= 2)
         .ToList();

    private static string? PickBestTrackFile(IEnumerable<string> paths, List<string> fullTokens, List<string> titleTokens)
    {
        string? best = null;
        int bestScore = 0;
        foreach (var p in paths)
        {
            var name = Path.GetFileNameWithoutExtension(p);
            if (fullTokens.Count > 0 && fullTokens.All(t => name.Contains(t, StringComparison.OrdinalIgnoreCase)))
                return p;
            if (titleTokens.Count > 0 && titleTokens.All(t => name.Contains(t, StringComparison.OrdinalIgnoreCase)))
            {
                int score = fullTokens.Count(t => p.Contains(t, StringComparison.OrdinalIgnoreCase)) + 1;
                if (score > bestScore) { bestScore = score; best = p; }
            }
        }
        return best;
    }
}

/// <summary>Radio Browser: a free directory of stations (radio-browser.info), no key.</summary>
public static class RadioDirectory
{
    public sealed record Station(string Id, string Name, string Url, string Info);

    private static readonly HttpClient Http = CreateClient();
    private static string _host = "";

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        var version = typeof(RadioDirectory).Assembly.GetName().Version?.ToString(3) ?? "1";
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"LeFleurIsland/{version}");
        return http;
    }

    /// <summary>One of the directory's servers, picked through DNS as its docs ask.</summary>
    private static async Task<string> HostAsync()
    {
        if (_host.Length > 0) return _host;
        try
        {
            var all = await Dns.GetHostAddressesAsync("all.api.radio-browser.info");
            var name = (await Dns.GetHostEntryAsync(all[Random.Shared.Next(all.Length)])).HostName;
            if (name.EndsWith(".api.radio-browser.info", StringComparison.OrdinalIgnoreCase)) return _host = name;
        }
        catch (Exception ex) { Log.Write("radio: servers: " + ex.GetType().Name); }
        return _host = "de1.api.radio-browser.info";
    }

    /// <summary>An empty query gives the most listened stations.</summary>
    public static async Task<List<Station>> SearchAsync(string query)
    {
        var name = query.Trim().Length > 0 ? "&name=" + Uri.EscapeDataString(query.Trim()) : "";
        try { return Parse(await Http.GetStringAsync($"https://{await HostAsync()}/json/stations/search?limit=60&hidebroken=true&is_https=true&order=clickcount&reverse=true{name}")); }
        catch { _host = ""; throw; }   // the next search picks another server
    }

    public static List<Station> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<Station>();
        foreach (var s in doc.RootElement.EnumerateArray())
        {
            string Text(string key) => s.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
            var url = Text("url_resolved");
            var name = Text("name");
            if (name.Length == 0 || !SafeShell.IsWebUrl(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) continue;
            // SomaFM's terms don't allow other programs to play its streams
            if ((name + url + Text("homepage")).Contains("somafm", StringComparison.OrdinalIgnoreCase) || name.Contains("soma fm", StringComparison.OrdinalIgnoreCase)) continue;
            if (list.Any(x => x.Url == url)) continue;
            int rate = s.TryGetProperty("bitrate", out var b) && b.ValueKind == JsonValueKind.Number && b.TryGetInt32(out var n) ? n : 0;
            list.Add(new(Text("stationuuid"), name, url, string.Join(" · ", new[] { Text("countrycode"), Text("codec"), rate > 0 ? rate + " kbps" : "" }.Where(x => x.Length > 0))));
        }
        return list;
    }

    /// <summary>The directory counts listens; its docs ask players to report each start.</summary>
    public static async Task CountAsync(Station s)
    {
        if (!Guid.TryParse(s.Id, out var id)) return;
        try { await Http.GetStringAsync($"https://{await HostAsync()}/json/url/{id}"); }
        catch (Exception ex) { Log.Write("radio: count: " + ex.GetType().Name); }
    }
}

/// <summary>
/// Windows' own player for radio and files. It reports to Windows media controls like any other player, so the
/// island's buttons, cover and lyrics work through <see cref="MediaService"/> with nothing special.
/// </summary>
public sealed class AtollPlayer
{
    private MediaPlayer? _player;
    private MediaPlaybackList? _list;
    private bool _shuffle;
    private double _volume = 1.0;
    private global::Windows.Media.MediaPlaybackAutoRepeatMode _repeat = global::Windows.Media.MediaPlaybackAutoRepeatMode.None;

    public event Action? Failed;
    public event Action? ExtrasChanged;

    /// <summary>A radio station is on (its name is not a song: no lyrics).</summary>
    public bool Radio { get; private set; }
    public string? CurrentFile { get; private set; }
    public bool Open => _player != null;
    public bool Playing => _player?.PlaybackSession.PlaybackState is MediaPlaybackState.Playing or MediaPlaybackState.Buffering or MediaPlaybackState.Opening;
    public bool CanShuffle => _list is { Items.Count: > 1 };
    public bool Shuffle => _shuffle;
    public global::Windows.Media.MediaPlaybackAutoRepeatMode Repeat => _repeat;

    public double Volume
    {
        get => _player?.Volume ?? _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 1);
            if (_player != null) _player.Volume = _volume;
        }
    }

    public void ToggleShuffle()
    {
        if (_list == null) return;
        _shuffle = !_shuffle;
        _list.ShuffleEnabled = _shuffle;
        ExtrasChanged?.Invoke();
    }

    public void CycleRepeat()
    {
        if (_player == null) return;
        _repeat = Radio || _list is not { Items.Count: > 1 }
            ? (_repeat == global::Windows.Media.MediaPlaybackAutoRepeatMode.Track
                ? global::Windows.Media.MediaPlaybackAutoRepeatMode.None
                : global::Windows.Media.MediaPlaybackAutoRepeatMode.Track)
            : _repeat switch
            {
                global::Windows.Media.MediaPlaybackAutoRepeatMode.List => global::Windows.Media.MediaPlaybackAutoRepeatMode.Track,
                global::Windows.Media.MediaPlaybackAutoRepeatMode.Track => global::Windows.Media.MediaPlaybackAutoRepeatMode.None,
                _ => global::Windows.Media.MediaPlaybackAutoRepeatMode.List,
            };
        ApplyRepeat();
        ExtrasChanged?.Invoke();
    }

    private void ApplyRepeat()
    {
        if (_player == null) return;
        if (_list != null) _list.AutoRepeatEnabled = _repeat == global::Windows.Media.MediaPlaybackAutoRepeatMode.List;
        _player.IsLoopingEnabled = _repeat == global::Windows.Media.MediaPlaybackAutoRepeatMode.Track;
    }

    public void PlayRadio(RadioDirectory.Station station)
    {
        Close();
        Radio = true;
        Start(Item(new Uri(station.Url), station.Name));
    }

    /// <summary>Plays a direct HTTPS audio stream (e.g. native Yandex Music) with full Windows SMTC metadata.</summary>
    public void PlayStream(string url, string title, string artist, string? coverUrl, Action? onEnded = null)
    {
        Close();
        Radio = false;
        var item = new MediaPlaybackItem(MediaSource.CreateFromUri(new Uri(url)));
        var d = item.GetDisplayProperties();
        d.Type = global::Windows.Media.MediaPlaybackType.Music;
        d.MusicProperties.Title = title;
        d.MusicProperties.Artist = artist;
        if (!string.IsNullOrWhiteSpace(coverUrl) && Uri.TryCreate(coverUrl, UriKind.Absolute, out var coverUri))
            d.Thumbnail = RandomAccessStreamReference.CreateFromUri(coverUri);
        item.ApplyDisplayProperties(d);
        Start(item);
        if (onEnded != null && _player != null)
        {
            var cur = _player;
            cur.MediaEnded += (_, _) => { if (ReferenceEquals(_player, cur)) onEnded(); };
        }
    }

    /// <summary>Plays this file and goes on through the list.</summary>
    public void PlayFiles(IReadOnlyList<string> files, int index)
    {
        Close();
        CurrentFile = files[index];
        var list = new MediaPlaybackList();
        foreach (var f in files) list.Items.Add(Item(new Uri(f), Path.GetFileNameWithoutExtension(f)));
        list.StartingItem = list.Items[index];
        list.CurrentItemChanged += (sender, e) =>
        {
            if (e.NewItem is { } item && sender.Items.IndexOf(item) is >= 0 and var i)
            {
                CurrentFile = files[i];
                _ = TagAsync(item, files[i]);
            }
        };
        list.ItemFailed += (_, e) => Fail(e.Error.ErrorCode.ToString());
        list.ShuffleEnabled = _shuffle;
        _list = list;
        Start(list);
    }

    /// <summary>False when there is nothing to move in (radio).</summary>
    public bool Seek(TimeSpan to)
    {
        if (Radio || _player?.PlaybackSession is not { CanSeek: true } s) return false;
        s.Position = to;
        return true;
    }

    public TimeSpan Position => _player?.PlaybackSession.Position ?? TimeSpan.Zero;

    public void Pause() => _player?.Pause();

    /// <summary>Stops and frees the player.</summary>
    public void Close()
    {
        var p = _player;
        var items = _list?.Items.ToList() ?? (p?.Source is MediaPlaybackItem one ? [one] : []);
        _player = null; _list = null;
        Radio = false;
        CurrentFile = null;
        if (p == null) return;
        p.Source = null;
        p.Dispose();
        foreach (var i in items) i.Source.Dispose();
    }

    private static MediaPlaybackItem Item(Uri uri, string title)
    {
        var item = new MediaPlaybackItem(MediaSource.CreateFromUri(uri));
        var d = item.GetDisplayProperties();
        d.Type = global::Windows.Media.MediaPlaybackType.Music;
        d.MusicProperties.Title = title;
        item.ApplyDisplayProperties(d);
        return item;
    }

    private void Start(IMediaPlaybackSource source)
    {
        var p = new MediaPlayer { AutoPlay = true, AudioCategory = MediaPlayerAudioCategory.Media, Volume = _volume };
        p.MediaFailed += (_, e) => Fail(e.Error.ToString());
        _player = p;
        ApplyRepeat();
        p.Source = source;
    }

    private void Fail(string why)
    {
        Log.Write("player: " + why);
        Failed?.Invoke();
    }

    /// <summary>Title, artist, album and cover from the file's own tags.</summary>
    private static async Task TagAsync(MediaPlaybackItem item, string path)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            var tags = await file.Properties.GetMusicPropertiesAsync();
            var d = item.GetDisplayProperties();
            if (tags.Title.Length > 0) d.MusicProperties.Title = tags.Title;
            d.MusicProperties.Artist = tags.Artist;
            d.MusicProperties.AlbumTitle = tags.Album;
            var cover = await file.GetThumbnailAsync(ThumbnailMode.MusicView, 400);
            if (cover is { Type: ThumbnailType.Image }) d.Thumbnail = RandomAccessStreamReference.CreateFromStream(cover);
            item.ApplyDisplayProperties(d);
        }
        catch (Exception ex) { Log.Write("player: tags: " + ex.GetType().Name); }
    }
}
