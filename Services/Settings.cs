using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace DynamicIsland.Services;

public sealed class WidgetTodo
{
    public string Text { get; set; } = "";
    public bool Done { get; set; }
}

/// <summary>An outfit: the island's whole look under a name, put on by hand or by a rule (a program in front, hours).</summary>
public sealed class IslandOutfit
{
    public string Name { get; set; } = "";
    public Dictionary<string, string> Atelier { get; set; } = [];
    public int Roundness { get; set; } = 100;
    public int Scale { get; set; } = 100;
    public int Extra { get; set; }
    public string PillClock { get; set; } = "time";
    public bool Clock12 { get; set; }
    public bool Seconds { get; set; }
    public string PillRight { get; set; } = "weather";
    public string TabIcons { get; set; } = "hover";
    public string Character { get; set; } = "eyes";
    public string Font { get; set; } = "";
    public string ThemeId { get; set; } = "";
    public bool Dark { get; set; } = true;
    public string Island { get; set; } = "#000000";
    public string Accent { get; set; } = "";
    public string Aura { get; set; } = "aurora";
    public string Scene { get; set; } = "";
    // LFI synced look & pill options (optional with safe defaults for older saved outfits)
    public int? IdleOpacity { get; set; }
    public int? InvulnerableOpacity { get; set; }
    public bool? ShowShadow { get; set; }
    public bool? MenuButton { get; set; }
    public int? GlassTint { get; set; }
    public bool? ShowScheduleInPill { get; set; }
    public bool? ShowScheduleWithKaraoke { get; set; }
    public bool? ShowCountryIndicator { get; set; }
    public bool? ShowCameraSideDot { get; set; }
    public bool? ShowMicMuteDot { get; set; }
    public bool? ShowSoundMuteDot { get; set; }
    public bool? ShowDataWithKaraoke { get; set; }
    public bool? MusicPlayerWave { get; set; }
    public bool? MusicWaves { get; set; }
    public bool? KaraokePriority { get; set; }
    public bool? WheelSwitchesTabs { get; set; }
    public bool? MergeTimerCalendar { get; set; }
    /// <summary>Put on while one of these programs is in front ("photoshop, steam").</summary>
    public string Apps { get; set; } = "";
    /// <summary>Put on from this hour to that one (-1: no hours).</summary>
    public int From { get; set; } = -1;
    public int To { get; set; } = -1;
}

/// <summary>A rule for the notices of one program or one sender (found in the program's name or in the title).</summary>
public sealed class NotifyRule
{
    public string Match { get; set; } = "";
    /// <summary>The edge's colour, #RRGGBB ("": the program's own).</summary>
    public string Color { get; set; } = "";
    public bool Mute { get; set; }
    public bool HideText { get; set; }
    public bool Long { get; set; }
}

public sealed class Reminder
{
    public string Title { get; set; } = "";
    public DateTime When { get; set; }
    public bool Notified { get; set; }
}

/// <summary>A recurring class/lesson entry for the built-in Schedule planner.</summary>
public sealed class PinnedClip
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string? Text { get; set; }
    public string[]? Files { get; set; }
    public string? ImageFile { get; set; }
    public DateTime At { get; set; } = DateTime.Now;
}

public sealed class ScheduleItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Title { get; set; } = "";
    public string StartTime { get; set; } = "09:00";
    public string EndTime { get; set; } = "10:30";
    public string Room { get; set; } = "";
    /// <summary>Legacy single-day selector: -1 = every day, 1..7 = Mon..Sun (ISO weekday).</summary>
    public int DayOfWeek { get; set; } = -1;
    /// <summary>Flexible list of weekdays (1..7 = Mon..Sun). Empty falls back to <see cref="DayOfWeek"/>.</summary>
    public List<int> Days { get; set; } = [];
}

/// <summary>A named preset/set of schedule items (e.g. "Учёба", "Работа") for quick switching.</summary>
public sealed class ScheduleSet
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public List<ScheduleItem> Items { get; set; } = [];
}

public sealed class CustomVoiceCommand
{
    public string Phrase { get; set; } = "";
    /// <summary>"app", "url", or "search".</summary>
    public string Action { get; set; } = "app";
    public string Target { get; set; } = "";
}

public sealed class CustomTheme
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Dark { get; set; } = true;
    public string Island { get; set; } = "#000000";
    public string Accent { get; set; } = "#30D158";
    public string Aura { get; set; } = "none";
    public string Scene { get; set; } = "";
}

public sealed class Settings
{
    /// <summary>No settings file yet: the very first start on this computer.</summary>
    public static bool FirstRun { get; private set; }

    private static readonly Lazy<Settings> _current = new(Load);
    /// <summary>The settings of this run, read on first use (tests never read the user's file).</summary>
    public static Settings Current => _current.Value;

    // weather
    public string City { get; set; } = "";

    // position: island centre X and window top, in DIPs (null = top centre of primary screen)
    public double? CenterX { get; set; }
    public double? Top { get; set; }
    public bool Hidden { get; set; }

    // look
    public bool DarkTheme { get; set; } = true;
    public string IslandColor { get; set; } = "#000000";
    /// <summary>Accent colour of the chosen theme ("" = the default green).</summary>
    public string AccentColor { get; set; } = "";
    public string ThemeId { get; set; } = "";
    /// <summary>The animated scene of a season theme: spring, summer, autumn, winter (empty: none).</summary>
    public string Scene { get; set; } = "";
    /// <summary>Your own photo inside the island (a copy is kept in the settings folder).</summary>
    public bool IslandPhoto { get; set; }
    /// <summary>Per-tab custom background images (tab Name → filename inside tab-bgs/; local only, never exported).</summary>
    public Dictionary<string, string> TabBackgrounds { get; set; } = [];
    /// <summary>Per-tab background image opacity (5..85%, default 38).</summary>
    public Dictionary<string, int> TabBackgroundOpacity { get; set; } = [];
    /// <summary>Shared custom background image for tile/block cards (filename inside tab-bgs/; local only).</summary>
    public string TileBackground { get; set; } = "";
    /// <summary>Shared tile background image opacity (5..85%, default 30).</summary>
    public int TileBackgroundOpacity { get; set; } = 30;
    /// <summary>1 = solid (readable). Kept for old settings files.</summary>
    public double GlassOpacity { get; set; } = 1;
    /// <summary>Jelly / ripple physics (off = calm, smooth animation).</summary>
    public bool LiquidWaves { get; set; }
    /// <summary>How strong the live waves are, 10…100.</summary>
    public int LiquidStrength { get; set; } = 60;
    /// <summary>Which creature lives in the pill (see CharacterView.All).</summary>
    public string Character { get; set; } = "eyes";
    /// <summary>Edge reaches for the cursor, breathes with music, glows on events.</summary>
    public bool Reactive { get; set; } = true;
    /// <summary>The edge moves with the music (drips with the waves, a swell with live response); off = only touches move it.</summary>
    public bool MusicWaves { get; set; } = true;
    /// <summary>The sound-reactive wave line under the seek bar in the expanded music player.</summary>
    public bool MusicPlayerWave { get; set; } = true;
    /// <summary>Play a low-latency mechanical/themed sound on every keypress.</summary>
    public bool TypingSounds { get; set; }
    /// <summary>Typing sound pack id: mechanical, typewriter, lefleur, larcorp, custom.</summary>
    public string TypingSoundPack { get; set; } = "mechanical";
    /// <summary>Typing sound volume (5..100%).</summary>
    public int TypingSoundVolume { get; set; } = 35;
    /// <summary>Apply subtle random pitch and gain variation on each keypress.</summary>
    public bool TypingSoundPitchJitter { get; set; } = true;
    /// <summary>Pause typing sounds while a fullscreen game is active.</summary>
    public bool TypingSoundMuteInGames { get; set; } = true;
    /// <summary>Pause typing sounds during an active Discord call or microphone capture.</summary>
    public bool TypingSoundMuteInCalls { get; set; } = true;
    /// <summary>Default Caffeine (Keep Awake) duration in minutes (0 = indefinite).</summary>
    public int CaffeineDefaultMinutes { get; set; } = 60;
    /// <summary>Automatically reset Windows CPU boost mode (AC &amp; DC) to Enabled after a PC reboot.</summary>
    public bool CpuBoostResetOnBoot { get; set; } = true;
    /// <summary>Last observed Windows boot epoch (UTC seconds) used to detect actual reboots.</summary>
    public long? CpuBoostLastBootEpoch { get; set; }
    /// <summary>Ambient sound mixer master volume (0..100%).</summary>
    public int AmbientMasterVolume { get; set; } = 40;
    /// <summary>Saved per-channel ambient sound mixer levels (0..100%).</summary>
    public Dictionary<string, int> AmbientLevels { get; set; } = [];
    /// <summary>Show a standalone floating camera indicator dot beside the island when the camera is in use.</summary>
    public bool ShowCameraSideDot { get; set; } = true;
    /// <summary>Use lightweight native Yandex Music API client instead of WebView2 (~5 MB vs ~300 MB RAM).</summary>
    public bool YandexNativeClient { get; set; } = true;
    private string _yandexTokenSealed = "";
    private string _yandexToken = "";

    [JsonIgnore]
    public string YandexMusicToken
    {
        get => _yandexToken;
        set
        {
            _yandexToken = value ?? "";
            Log.Hide(_yandexToken);
            _yandexTokenSealed = Seal(_yandexToken);
        }
    }

    /// <summary>DPAPI-encrypted Yandex Music OAuth token (CurrentUser scope, never exported).</summary>
    public string YandexMusicTokenSealed
    {
        get => _yandexTokenSealed;
        set
        {
            _yandexTokenSealed = value ?? "";
            _yandexToken = Unseal(_yandexTokenSealed);
            Log.Hide(_yandexToken);
        }
    }

    /// <summary>Alert via outside-the-island KeyPill on high CPU/GPU temp (85°C+) or critical RAM (99%).</summary>
    public bool ResourceAlertsEnabled { get; set; } = true;
    /// <summary>Tray icon visibility options and hidden blocks on the System tab.</summary>
    public bool ShowTrayIcon { get; set; } = true;
    public bool ShowRamTrayIcon { get; set; }
    public List<string> HiddenSystemBlocks { get; set; } = [];
    /// <summary>Built-in RAM cleanup options (regular priority Standby list is intentionally excluded).</summary>
    public bool MemoryAutoClean { get; set; }
    public int MemoryAutoCleanThreshold { get; set; } = 90;
    public bool MemoryCleanWorkingSet { get; set; } = true;
    public bool MemoryCleanSystemFileCache { get; set; } = true;
    public bool MemoryCleanLowPriorityStandby { get; set; } = true;
    public bool MemoryCleanModifiedFileCache { get; set; } = true;
    public bool MemoryCleanRegistryCache { get; set; } = true;
    public bool MemoryCleanCombineLists { get; set; } = true;
    /// <summary>Enable the opt-in local HTTP/JSON Plugin API on 127.0.0.1.</summary>
    public bool PluginApiEnabled { get; set; }
    /// <summary>Loopback port for the local Plugin API (default: 29342).</summary>
    public int PluginApiPort { get; set; } = PluginApiService.DefaultPort;
    /// <summary>Bearer token protecting the local Plugin API (generated automatically, local only).</summary>
    public string PluginApiToken { get; set; } = "";
    /// <summary>IDs of installed plugins that LFI automatically starts and supervises.</summary>
    public List<string> EnabledPlugins { get; set; } = [];
    /// <summary>Per-plugin settings values keyed by pluginId -> settingKey -> value (local only).</summary>
    public Dictionary<string, Dictionary<string, string>> PluginSettings { get; set; } = [];
    /// <summary>Enable local-network LFI Drop discovery and direct PC-to-PC TLS transfers.</summary>
    public bool LanDropEnabled { get; set; }
    /// <summary>Display name announced in LAN discovery (empty uses Environment.MachineName).</summary>
    public string LanDropDeviceName { get; set; } = "";
    /// <summary>Persistent random device ID for LAN discovery and trusted peer pairing.</summary>
    public string LanDropDeviceId { get; set; } = "";
    /// <summary>TCP/TLS port for incoming LFI Drop transfers.</summary>
    public int LanDropPort { get; set; } = DropProtocol.DefaultPort;
    /// <summary>Automatically accept files from already paired/trusted PCs.</summary>
    public bool LanDropAutoAcceptTrusted { get; set; } = true;
    /// <summary>Optional preferred local IPv4 address for LAN sharing/QR links.</summary>
    public string LanDropPreferredIp { get; set; } = "";
    /// <summary>Enable the dedicated LFI Connect tab (contacts, chat, status). Drop stays available independently.</summary>
    public bool ConnectEnabled { get; set; } = true;
    /// <summary>Share the currently active game name with LFI Connect peers.</summary>
    public bool ConnectShareGame { get; set; } = true;
    /// <summary>Share the currently playing music track with LFI Connect peers.</summary>
    public bool ConnectShareMusic { get; set; } = true;
    /// <summary>Hide online presence (game/track) from other LFI Connect peers.</summary>
    public bool ConnectInvisible { get; set; }
    /// <summary>Opt-in LAN-only shared clipboard (both trusted PCs must enable it; disabled over VLAN/Relay).</summary>
    public bool ConnectShareClipboard { get; set; }
    /// <summary>Enable optional E2EE WebSocket relay transport for connecting PCs across different networks.</summary>
    public bool RelayEnabled { get; set; }
    /// <summary>Relay server WebSocket URL (e.g. wss://relay.example.com/ws).</summary>
    public string RelayServerUrl { get; set; } = "";
    /// <summary>Shared secret room code used to discover peers and derive the E2EE AES-256-GCM key.</summary>
    public string RelayRoomCode { get; set; } = "";
    /// <summary>Enable the built-in class/lesson Schedule feature.</summary>
    public bool ScheduleEnabled { get; set; } = true;
    /// <summary>Show the active or upcoming class/lesson inside the folded pill.</summary>
    public bool ShowScheduleInPill { get; set; } = true;
    /// <summary>Show a compact countdown badge for the schedule while karaoke/music is active.</summary>
    public bool ShowScheduleWithKaraoke { get; set; }
    /// <summary>Global hotkey that pauses/resumes the schedule countdown for today (e.g. early dismissal).</summary>
    public string ScheduleToggleHotkey { get; set; } = "Ctrl+Alt+L";
    /// <summary>Global hotkey that pins/unpins the active window on top (HWND_TOPMOST).</summary>
    public string PinWindowHotkey { get; set; } = "Ctrl+Alt+F";
    /// <summary>Local date ("yyyy-MM-dd") on which the schedule countdown is paused; auto-resumes next day.</summary>
    public string SchedulePausedDate { get; set; } = "";
    /// <summary>User-entered class/lesson schedule items (synced with the active schedule set).</summary>
    public List<ScheduleItem> ScheduleItems { get; set; } = [];
    /// <summary>Named schedule sets (e.g. study, work) for quick switching.</summary>
    public List<ScheduleSet> ScheduleSets { get; set; } = [];
    /// <summary>Id of the currently active schedule set.</summary>
    public string ActiveScheduleSetId { get; set; } = "";
    /// <summary>Show a clickable public-IP country flag badge in the Control Center header.</summary>
    public bool ShowCountryIndicator { get; set; } = true;

    /// <summary>Orange light under the island while a Claude character is on.</summary>
    public bool ClaudeGlow { get; set; } = true;
    /// <summary>Characters look hand-drawn: ink outlines that "boil", animated on twos (12 fps).</summary>
    public bool HandDrawn { get; set; }
    /// <summary>Frosted glass: the desktop behind the island, blurred, under a tint.</summary>
    public bool Glass { get; set; } = true;
    public bool ShowCapsLock { get; set; } = true;
    /// <summary>Volume and screen brightness: a level beside the island while they change.</summary>
    public bool ShowLevels { get; set; } = true;
    /// <summary>Copying, unpacking, rendering… (programs that show a percentage in their window title) as a live activity.</summary>
    public bool ShowProgress { get; set; } = true;
    /// <summary>The island moves to the monitor the mouse is on.</summary>
    public bool FollowMonitor { get; set; }
    /// <summary>Extra width of the folded pill (pulled by its edge), in pixels; negative makes it narrower.</summary>
    public int PillExtra { get; set; }
    /// <summary>The middle of the idle pill: "time", "timedate" or "date".</summary>
    public string PillClock { get; set; } = "time";
    /// <summary>The right side of the idle pill: "weather", "battery" or "none".</summary>
    public string PillRight { get; set; } = "weather";
    /// <summary>The user's order of the page tabs (names), and the ones switched off.</summary>
    public List<string> TabOrder { get; set; } = [];
    public List<string> HiddenTabs { get; set; } = [];
    /// <summary>The user's order of music sources (Ids) in the Music tab, and the ones switched off.</summary>
    public List<string> MusicOrder { get; set; } = [];
    public List<string> HiddenMusicSources { get; set; } = [];
    /// <summary>Mouse wheel over the open island switches tabs when the pointer is not over a scrollable control.</summary>
    public bool WheelSwitchesTabs { get; set; } = true;
    /// <summary>How round the corners are, 0 (nearly square) … 100 (a pill).</summary>
    public int Roundness { get; set; } = 100;
    /// <summary>How solid the folded island is while the cursor is away, 30 … 100 percent.</summary>
    public int IdleOpacity { get; set; } = 100;
    /// <summary>The shadow under the island.</summary>
    public bool ShowShadow { get; set; } = true;
    /// <summary>A ☰ button in the open island's header for the island's menu (besides the right click).</summary>
    public bool MenuButton { get; set; }
    /// <summary>The New Year garland round the folded pill: "", "lights", "tinsel", "bulbs" or "stars".</summary>
    public string? Garland { get; set; }
    /// <summary>The New Year mood: "auto" (1 December to 14 January), "on" or "off".</summary>
    public string? NewYearMode { get; set; }
    public bool NewYearSnow { get; set; } = true;
    /// <summary>Snow falls over the whole screen (and lands on the island), not just a few flakes round it.</summary>
    public bool NewYearSnowfall { get; set; } = true;
    public bool NewYearFrost { get; set; } = true;
    /// <summary>Frost whatever the weather (else only while it is freezing outside).</summary>
    public bool NewYearFrostAlways { get; set; }
    /// <summary>A lighter snowfall: half the flakes, fewer frames (for a slower PC).</summary>
    public bool NewYearSnowfallLight { get; set; }
    public bool NewYearHats { get; set; } = true;
    public bool NewYearFireworks { get; set; } = true;
    public bool NewYearBells { get; set; }
    /// <summary>Switched on before December: the year it was (it then lasts to 14 January), and the year it was offered.</summary>
    public int NewYearEarlyYear { get; set; }
    public int NewYearOffered { get; set; }
    /// <summary>The year whose midnight fireworks have gone off already.</summary>
    public int FireworksYear { get; set; }
    /// <summary>The tree widget: the December the gifts belong to, and the days opened.</summary>
    public int TreeSeason { get; set; }
    public List<int> TreeOpened { get; set; } = [];
    /// <summary>Font family for the whole island ("" = the system one).</summary>
    public string Font { get; set; } = "";
    /// <summary>The clock: 12-hour, with seconds.</summary>
    public bool Clock12 { get; set; }
    public bool ClockSeconds { get; set; }
    /// <summary>How long the cursor rests on the pill before it opens, in milliseconds.</summary>
    public int HoverDelay { get; set; } = 100;
    /// <summary>The chime of a finished timer, a reminder, an event.</summary>
    public bool Sounds { get; set; } = true;
    /// <summary>The welcome steps have been shown.</summary>
    public bool Onboarded { get; set; }
    /// <summary>The version whose "what's new" the user has seen.</summary>
    public string SeenVersion { get; set; } = "";
    /// <summary>Themes the user made: id, name, colours, aura, scene.</summary>
    public List<CustomTheme> CustomThemes { get; set; } = [];
    /// <summary>The chat page in its large size (sign-in pages and captchas fit).</summary>
    public bool ChatLarge { get; set; }
    /// <summary>A Discord call as a little island to the right of the main one (instead of inside the pill).</summary>
    public bool DiscordSidePill { get; set; } = true;
    /// <summary>Off: a Discord call shows nowhere on the island (neither beside it nor inside the pill).</summary>
    public bool ShowDiscordCall { get; set; } = true;
    /// <summary>The smart island: opens on what matters now, learns your habits, keeps quiet while you type.</summary>
    public bool SmartIsland { get; set; } = true;
    /// <summary>How often each tab was used, per hour of the day (24 counts per tab). Stays on this PC.</summary>
    public Dictionary<string, int[]> TabHabits { get; set; } = [];
    /// <summary>Keep the island out of screenshots, recordings and screen sharing (Zoom, Discord, OBS).</summary>
    /// <remarks>
    /// null = automatic: hidden, except while NVIDIA's recorder (ShadowPlay / NVIDIA app overlay) runs — it refuses
    /// to record the desktop when any window hides itself ("Atoll prevents desktop recording").
    /// </remarks>
    public bool? CaptureHidden { get; set; }
    public bool ShowKeyboardLayout { get; set; } = true;
    /// <summary>The island stays where it is: no dragging, no swipe-away.</summary>
    public bool LockPosition { get; set; }
    /// <summary>Size of the island, 80…130 %.</summary>
    public int IslandScale { get; set; } = 100;
    /// <summary>Programs (exe names without .exe) in front of which the island hides.</summary>
    public List<string> HideInApps { get; set; } = [];
    /// <summary>Shortcut that opens / folds the island: "Ctrl+Alt+O", "Ctrl+Alt+A", "Alt+Q", "Ctrl+Shift+Space" or "" (off).</summary>
    public string OpenHotkey { get; set; } = "Ctrl+Alt+O";
    /// <summary>Shortcut of the command bar: "Alt+Space" (with Ctrl+Alt+Space), "Ctrl+Alt+Space", "Ctrl+Shift+Space" or "" (off).</summary>
    public string CommandHotkey { get; set; } = "Alt+Space";
    /// <summary>Shortcut for translating selected text in any window: "Ctrl+Shift+T", "Ctrl+Alt+Y" or "" (off).</summary>
    public string TranslateHotkey { get; set; } = "Ctrl+Shift+T";
    /// <summary>Shortcut that toggles "invulnerability" mode (customizable opacity + mouse click-through): "Ctrl+Alt+G", "Ctrl+Shift+G", "Ctrl+Alt+P", "Alt+Shift+I" or "" (off).</summary>
    public string InvulnerableHotkey { get; set; } = "Ctrl+Alt+G";
    /// <summary>Island &amp; popup opacity while invulnerability mode is active, 20…100 percent.</summary>
    public int InvulnerableOpacity { get; set; } = 80;
    /// <summary>What the music page volume slider controls: "player" (site/player slider with app fallback), "app" (Windows app mixer), or "master" (PC volume).</summary>
    public string VolumeSliderMode { get; set; } = "player";
    /// <summary>Shortcut that mutes/unmutes all microphones: "Ctrl+Alt+M" (with Ctrl+Shift+M backup), "Ctrl+Shift+M", "Alt+Shift+M", "Ctrl+Alt+N" or "" (off).</summary>
    public string MicMuteHotkey { get; set; } = "Ctrl+Alt+M";
    /// <summary>Show a permanent circular mic-off badge beside the island when the system microphone is muted.</summary>
    public bool ShowMicMuteDot { get; set; } = true;
    /// <summary>Shortcut that mutes/unmutes all playback devices (speakers, headphones…): "Ctrl+Alt+U" (with Ctrl+Shift+U backup), "Ctrl+Shift+U", "Alt+Shift+U", "Ctrl+Alt+B" or "" (off).</summary>
    public string SoundMuteHotkey { get; set; } = "Ctrl+Alt+U";
    /// <summary>Show a permanent circular sound-off badge beside the island when all output audio devices are muted.</summary>
    public bool ShowSoundMuteDot { get; set; } = true;
    /// <summary>After a screenshot: false = open the editor, true = save it and copy it, only a short notice.</summary>
    public bool ScreenshotQuick { get; set; }
    /// <summary>Show the saved picture in File Explorer.</summary>
    public bool ScreenshotReveal { get; set; }


    /// <summary>Tracks liked with the heart on the music page ("Artist — Title"), newest first.</summary>
    public List<string> LikedTracks { get; set; } = [];
    /// <summary>Where each liked track was playing (a service's name, see MusicSources): a click opens it there.</summary>
    public Dictionary<string, string> LikedFrom { get; set; } = [];
    /// <summary>Full local file path for liked tracks played via AIMP or built-in local files.</summary>
    public Dictionary<string, string> LikedPaths { get; set; } = [];
    /// <summary>A liked track's own page (to play it at a click), where it could be found.</summary>
    public Dictionary<string, string> LikedLinks { get; set; } = [];
    /// <summary>Liked tracks that played in the island's own player: played there again.</summary>
    public List<string> LikedHere { get; set; } = [];
    /// <summary>Light graphics for weak PCs: no frosted glass, glow, colour split or bulge. Null = decide by the hardware.</summary>
    public bool? LiteGraphics { get; set; }
    /// <summary>Record clipboard history entries while running.</summary>
    public bool ClipboardHistory { get; set; } = true;
    /// <summary>Store copied images/screenshots in clipboard history (off = text &amp; files only, lower RAM).</summary>
    public bool ClipboardImages { get; set; } = true;
    /// <summary>Pinned clipboard history entries (kept across clears, cap, and restarts; never exported).</summary>
    public List<PinnedClip> PinnedClips { get; set; } = [];
    /// <summary>Poll Downloads folder for active transfers.</summary>
    public bool WatchDownloads { get; set; } = true;
    /// <summary>Sample Windows PDH CPU/GPU/RAM &amp; sensor counters.</summary>
    public bool HardwareMonitor { get; set; } = true;
    /// <summary>Compact GC heap and trim WebView2 child working sets when collapsing to Compact.</summary>
    public bool AggressiveMemoryTrim { get; set; }
    /// <summary>Cap morph/liquid frame loop at 60 FPS on high-refresh monitors to save CPU while keeping animations smooth.</summary>
    public bool Cap60Fps { get; set; } = true;
    /// <summary>
    /// The island's window: "composed" (Windows puts it together from what the graphics card drew; only where the
    /// graphics card draws it) or "layered" (the whole see-through window is copied for every change, as up to 2.4).
    /// Empty = layered. Read at start.
    /// </summary>
    public string WindowMode { get; set; } = "";
    /// <summary>Tint strength over the frosted glass, 20…100 %.</summary>
    public int GlassTint { get; set; } = 72;
    /// <summary>Liquid glass: from clear (0) to nearly opaque (100). Its own value: GlassTint belongs to the other themes.</summary>
    public int LiquidTint { get; set; } = 50;
    /// <summary>Liquid glass's lens, 0…100: how far in the rounded edge reaches, how strongly it bends, how much it
    /// splits the colours, how frosted the middle is (100: as before 2.5, 0: clear all over).</summary>
    public int LiquidBevel { get; set; } = 50;
    public int LiquidBend { get; set; } = 50;
    public int LiquidRainbow { get; set; } = 40;
    public int LiquidFrost { get; set; } = 100;
    /// <summary>The same for the "Полупрозрачная" and "Матовая" themes.</summary>
    public int ClearTint { get; set; } = 70;
    public int MatteTint { get; set; } = 50;
    /// <summary>Lower half of the island fades to see-through.</summary>
    public bool BottomFade { get; set; } = true;
    /// <summary>Shimmering colour along the lower edge when idle: none, aurora, sunset, ocean, neon, mono.</summary>
    public string Aura { get; set; } = "aurora";
    /// <summary>Panels land with a small springy hop (before 2.5: now <see cref="MotionLevel"/>, which it sets when that's not chosen).</summary>
    public bool Bouncy { get; set; } = true;
    /// <summary>The island's motion: "off" (least, as with Windows' animations off), "calm" (no bounce, no wobble), "full"; null: from <see cref="Bouncy"/>.</summary>
    public string? MotionLevel { get; set; }
    public bool FastAnimations { get; set; }
    /// <summary>Header: "hover" = page dots that turn into icons under the cursor, "always" = icons.</summary>
    public string TabIcons { get; set; } = "hover";
    public int Version { get; set; }

    // live activities & extras
    public bool GameStats { get; set; }
    /// <summary>The FPS pill only for the programs in <see cref="GameStatsApps"/>, not for every full-screen one.</summary>
    public bool GameStatsOnlyListed { get; set; }
    /// <summary>Programs (exe names without .exe) that get the FPS pill when <see cref="GameStatsOnlyListed"/> is on.</summary>
    public List<string> GameStatsApps { get; set; } = [];
    /// <summary>Track active Steam downloads and updates in the compact pill with a completion toast.</summary>
    public bool SteamDownloads { get; set; } = true;
    /// <summary>Show an urgent alert when a minimized supported game flashes in the taskbar ("Match found").</summary>
    public bool MatchFoundAlerts { get; set; } = true;
    /// <summary>Enable live CS2 and Dota 2 match stats via local Valve Game State Integration (opt-in).</summary>
    public bool GameStateStats { get; set; }
    /// <summary>Local auth token for Valve Game State Integration (never exported in shareable configs).</summary>
    public string GameStateToken { get; set; } = "";
    /// <summary>Local loopback port for Valve Game State Integration.</summary>
    public int GameStatePort { get; set; } = 29341;
    /// <summary>Show battery levels for connected Bluetooth devices, gamepads and supported wireless peripherals.</summary>
    public bool DeviceBatteries { get; set; } = true;
    /// <summary>Enable offline on-device TinyASR recognition (Push-to-Talk and voice memo transcription).</summary>
    public bool TinyAsrEnabled { get; set; }
    /// <summary>Path to the uncompressed TinyASR model file (.tzf).</summary>
    public string TinyAsrModelPath { get; set; } = "";
    /// <summary>Path to silero_vad.onnx (v5 or v6) required by tinyasr_load_file.</summary>
    public string TinyAsrVadPath { get; set; } = "";
    /// <summary>Optional path to tinyasr.dll (defaults to app folder or %APPDATA%\DynamicIsland\tinyasr\tinyasr.dll).</summary>
    public string TinyAsrDllPath { get; set; } = "";
    /// <summary>Single recognition language code for TinyASR ("ru", "en", or "uk").</summary>
    public string TinyAsrLanguage { get; set; } = "ru";
    /// <summary>Push-to-Talk global hotkey for offline voice control.</summary>
    public string TinyAsrHotkey { get; set; } = "Ctrl+Alt+V";
    /// <summary>When recognized speech is not a command, copy it to the clipboard.</summary>
    public bool TinyAsrCopyFallback { get; set; } = true;
    /// <summary>When an input field is active, automatically type recognized dictation text into it.</summary>
    public bool TinyAsrAutoPaste { get; set; } = true;
    /// <summary>Enable optional local DPDFNet ONNX speech denoising before TinyASR recognition.</summary>
    public bool TinyAsrDenoiseEnabled { get; set; }
    /// <summary>Path to the DPDFNet streaming ONNX model (e.g. baseline.onnx or dpdfnet2.onnx).</summary>
    public string TinyAsrDenoiserModelPath { get; set; } = "";
    /// <summary>Enable hands-free wake-word activation using TinyASR (uses energy gating for near-zero idle CPU).</summary>
    public bool TinyAsrWakeWordEnabled { get; set; }
    /// <summary>Wake phrase used for hands-free voice activation (default: "остров").</summary>
    public string TinyAsrWakeWord { get; set; } = "остров";
    /// <summary>When recording in the Voice tab, also save a DPDFNet-cleaned copy beside the raw WAV.</summary>
    public bool VoiceRecCleanMode { get; set; }
    /// <summary>Temporarily duck system volume while listening for Push-to-Talk or wake-word follow-up.</summary>
    public bool TinyAsrDuckAudio { get; set; } = true;
    /// <summary>Automatically pause wake-word, mute typing sounds and trim idle WebView2 memory while a game is in front.</summary>
    public bool AutoGameMode { get; set; }
    /// <summary>User-defined offline voice commands (phrase -> app, URL, or browser search). Local only.</summary>
    public List<CustomVoiceCommand> CustomVoiceCommands { get; set; } = [];
    public bool Karaoke { get; set; } = true;
    /// <summary>Keep active karaoke lyrics above other live activities in the compact pill.</summary>
    public bool KaraokePriority { get; set; }
    /// <summary>Keep pill right-side data (weather, battery) visible alongside active karaoke lyrics.</summary>
    public bool ShowDataWithKaraoke { get; set; }
    public bool MirrorNotifications { get; set; } = true;
    public bool MirrorAllApps { get; set; }
    public string CalendarIcs { get; set; } = "";
    /// <summary>Files parked on the shelf (paths only, the files stay where they are).</summary>
    public List<string> Shelf { get; set; } = [];
    public List<Reminder> Reminders { get; set; } = [];
    /// <summary>Reminders keep whether they rang (Notified): a missed one rings late. False only before 2.3.0 beta 3.</summary>
    public bool RemindersRingOnce { get; set; }
    public bool PomodoroFocus { get; set; } = true;
    /// <summary>Pomodoro phases, minutes, and the sessions finished today.</summary>
    public int PomodoroWorkMin { get; set; } = 25;
    public int PomodoroBreakMin { get; set; } = 5;
    public int PomodoroLongMin { get; set; } = 15;
    public DateTime PomodoroCountedOn { get; set; }
    public int PomodoroDone { get; set; }
    public List<Alarm> Alarms { get; set; } = [];
    /// <summary>The clock widget: face "classic", "minimal" or "digital"; the open tab of the large one.</summary>
    public string ClockFace { get; set; } = "classic";
    public string ClockTab { get; set; } = "clock";
    /// <summary>The seconds hand sweeps smoothly (about 1% CPU per face) or jumps once a second (almost free).</summary>
    public bool ClockSweep { get; set; } = true;
    /// <summary>Enable App Pulse (ActivityWatch-compatible local SQLite tracker &amp; Activity tab).</summary>
    public bool ActivityPulseEnabled { get; set; } = true;
    /// <summary>AFK inactivity threshold in minutes (1..15).</summary>
    public int ActivityAfkMinutes { get; set; } = 3;
    /// <summary>Do not mark user AFK while fullscreen video/media is playing.</summary>
    public bool ActivityIgnoreAfkFullscreen { get; set; } = true;
    /// <summary>Scrub window titles containing Incognito/InPrivate markers.</summary>
    public bool ActivityScrubIncognito { get; set; } = true;
    /// <summary>Comma-separated exe names excluded from App Pulse tracking.</summary>
    public string ActivityExcludedApps { get; set; } = "";
    /// <summary>Raw event retention in days (0 = keep forever; daily rollups are always kept).</summary>
    public int ActivityRetentionDays { get; set; } = 180;
    /// <summary>Break reminder interval in minutes (0 = disabled).</summary>
    public int ActivityBreakReminderMinutes { get; set; }

    /// <summary>Track recognizer provider: "audd" or "acrcloud".</summary>
    public string TrackRecognizerProvider { get; set; } = "audd";
    /// <summary>Track recognizer audio source: "system" (loopback) or "mic" (external microphone).</summary>
    public string TrackRecognizerSource { get; set; } = "system";
    /// <summary>ACRCloud endpoint host (e.g. identify-eu-west-1.acrcloud.com).</summary>
    public string AcrHost { get; set; } = "";
    /// <summary>Global hotkey for Shazam-style track recognition ("" = off).</summary>
    public string TrackRecognizerHotkey { get; set; } = "";

    private string _auddKey = "", _auddKeySealed = "";
    private string _acrKey = "", _acrKeySealed = "";
    private string _acrSecret = "", _acrSecretSealed = "";

    [JsonIgnore]
    public string AudDApiKey
    {
        get => _auddKey;
        set { value ??= ""; if (value == _auddKey) return; _auddKey = value; _auddKeySealed = Seal(value); Log.Hide(value); }
    }
    public string AudDApiKeySealed
    {
        get => _auddKeySealed;
        set { _auddKeySealed = value ?? ""; _auddKey = Unseal(_auddKeySealed); Log.Hide(_auddKey); }
    }

    [JsonIgnore]
    public string AcrAccessKey
    {
        get => _acrKey;
        set { value ??= ""; if (value == _acrKey) return; _acrKey = value; _acrKeySealed = Seal(value); Log.Hide(value); }
    }
    public string AcrAccessKeySealed
    {
        get => _acrKeySealed;
        set { _acrKeySealed = value ?? ""; _acrKey = Unseal(_acrKeySealed); Log.Hide(_acrKey); }
    }

    [JsonIgnore]
    public string AcrAccessSecret
    {
        get => _acrSecret;
        set { value ??= ""; if (value == _acrSecret) return; _acrSecret = value; _acrSecretSealed = Seal(value); Log.Hide(value); }
    }
    public string AcrAccessSecretSealed
    {
        get => _acrSecretSealed;
        set { _acrSecretSealed = value ?? ""; _acrSecret = Unseal(_acrSecretSealed); Log.Hide(_acrSecret); }
    }

    /// <summary>Master switch for the desktop widgets system (off = disabled in UI and runtime).</summary>
    public bool WidgetsEnabled { get; set; } = true;
    /// <summary>Widgets "on top of everything" instead of on the desktop (default: on the desktop).</summary>
    public bool WidgetsOnTop { get; set; }
    /// <summary>The tray's "pause": widgets stop animating and polling until resumed.</summary>
    public bool WidgetsPaused { get; set; }
    /// <summary>The weather widget's slow background (mist, drops, snow, a warm glare).</summary>
    public bool WeatherAtmosphere { get; set; } = true;
    /// <summary>The note on the note widget (by when it was made; null = the newest).</summary>
    public DateTime? StickyNote { get; set; }
    /// <summary>The photo widget: "folder", "single" or "thisday"; its folder ("" = Pictures) or file; slideshow settings.</summary>
    public string PhotoMode { get; set; } = "folder";
    public string PhotoFolder { get; set; } = "";
    public string PhotoFile { get; set; } = "";
    public int PhotoIntervalMin { get; set; } = 5;
    public bool PhotoShuffle { get; set; } = true;
    public bool PhotoSubfolders { get; set; } = true;
    public bool PhotoKenBurns { get; set; } = true;
    /// <summary>Focus points picked by hand: file → (x, y), 0..1 of the picture.</summary>
    public Dictionary<string, double[]> PhotoFocus { get; set; } = [];
    public string RestoreToasts { get; set; } = ""; // "1"/"0" while our "Не беспокоить" is on

    // behaviour
    public bool HideInFullscreen { get; set; } = true;
    /// <summary>Attached to the top edge of the screen like a notch (true) or floating pill (false).</summary>
    public bool Docked { get; set; }
    public bool ExpandOnHover { get; set; } = true;
    /// <summary>True = fold the open island when the pointer leaves it; false = keep it open until a click outside (or Esc / hotkey).</summary>
    public bool CollapseOnMouseLeave { get; set; } = true;
    /// <summary>A cursor flying onto the island over another window (a game, a hand on its way to the tabs) goes through it.</summary>
    public bool YieldToCursor { get; set; } = true;
    /// <summary>The island remembers where it was moved for each program in front, and floats there.</summary>
    public bool PlacePerApp { get; set; }
    /// <summary>Process name (lower case) → [centre x, top] in DIPs.</summary>
    public Dictionary<string, double[]> AppPlaces { get; set; } = [];
    /// <summary>Attached to a side ("left", "right") or to the taskbar ("taskbar"); "" floats or sits at the top edge (Docked).</summary>
    public string Attach { get; set; } = "";
    /// <summary>Attached: the island's centre when it was put there (DIP): which screen, and where along the edge.</summary>
    public double[]? AttachAt { get; set; }

    // Home tab, "build it yourself"
    public bool HomeActions { get; set; } = true;
    public bool HomeMusic { get; set; } = true;
    public bool HomeWeather { get; set; } = true;
    public List<string> Actions { get; set; } =
        ["region", "full", "ocr", "qr", "picker", "cleantext", "record", "voice", "command"];

    // actions
    public string Command { get; set; } = "";
    public string TranslateTo { get; set; } = "";
    /// <summary>Where "Translate" goes: the chosen language, or the interface language when not set.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string TranslateTarget => string.IsNullOrWhiteSpace(TranslateTo) ? Loc.Lang : TranslateTo;
    /// <summary>Interface language: "" = like Windows, or en / ru / uk / es / de / pt / zh.</summary>
    public string Language { get; set; } = "";
    /// <summary>Look for a newer release on GitHub now and then.</summary>
    public bool AutoUpdateCheck { get; set; } = true;
    /// <summary>Apps pinned to the row at the bottom of Home.</summary>
    public List<string> DockApps { get; set; } = [];
    public bool HomeApps { get; set; } = true;
    /// <summary>The order the user put tiles in, by Ctrl + drag (the panel's name → its tiles' names).</summary>
    public Dictionary<string, List<string>> TileOrder { get; set; } = [];
    /// <summary>The Atelier's looks: element.property → value ("clock.font" → "Georgia", "pill.stroke" → "1.5"…).</summary>
    public Dictionary<string, string> Atelier { get; set; } = [];
    /// <summary>The one-time notice about the Atelier (Alt+click a part of the island) was shown.</summary>
    public bool AtelierTipShown { get; set; }
    /// <summary>From 23:00 to 7:00 the folded island dims and its chimes are quieter.</summary>
    public bool NightDim { get; set; }
    /// <summary>A message lights the island's edge in its app's colour for a moment.</summary>
    public bool NotifyFlash { get; set; } = true;
    public List<NotifyRule> NotifyRules { get; set; } = [];
    /// <summary>Words that make a notice important: longer on the screen, with a sound, even in focus ("срочно, созвон").</summary>
    public string ImportantWords { get; set; } = "";
    public List<IslandOutfit> Outfits { get; set; } = [];
    /// <summary>The outfit last put on by hand (shown as on).</summary>
    public string OutfitOn { get; set; } = "";
    /// <summary>The island as it was before a rule put an outfit on: put back when the rule ends.</summary>
    public IslandOutfit? OutfitBefore { get; set; }
    /// <summary>The folded island's gestures: the wheel (live, volume, track, none), a double click and the middle button.</summary>
    public string WheelAction { get; set; } = "live";
    public string DoubleClickAction { get; set; } = "none";
    public string MiddleClickAction { get; set; } = "none";
    /// <summary>A word typed in the wrong layout ("ghbdtn") is typed again in the right one after the space, and the layout switches.</summary>
    public bool LayoutFix { get; set; } = true;
    /// <summary>User-chosen VPN client executable or shortcut ("" = auto-detect from known VPN clients).</summary>
    public string VpnAppPath { get; set; } = "";
    public string VpnAppName { get; set; } = "";
    /// <summary>Merge Timer and Calendar tabs into a single "Time" tab.</summary>
    public bool MergeTimerCalendar { get; set; }
    /// <summary>System-wide T9 typo autocorrection using Windows spellchecker dictionaries.</summary>
    public bool AutoCorrectT9 { get; set; }
    /// <summary>Restore the original word (like Pause) when holding Backspace after an auto-fix.</summary>
    public bool LayoutFixUndoOnLongBackspace { get; set; }
    /// <summary>Programs (exe names) where the layout is never fixed.</summary>
    public string LayoutFixApps { get; set; } = "";
    /// <summary>Words never fixed: the ones put back by hand go here.</summary>
    public string LayoutFixKeep { get; set; } = "";
    /// <summary>At the PC for the first time in the morning: the weather, what to take, the day's first meeting.</summary>
    public bool MorningCard { get; set; } = true;
    /// <summary>In the evening, before an early meeting with no alarm before it: an offer to set one.</summary>
    public bool EveningAlarm { get; set; } = true;
    public DateTime MorningShownOn { get; set; }
    public DateTime EveningShownOn { get; set; }
    /// <summary>The sleep timer: what it does at the end (pause, sleep, shutdown).</summary>
    public string SleepAction { get; set; } = "pause";
    /// <summary>On Home, the weather before the music.</summary>
    public bool HomeWeatherFirst { get; set; }
    /// <summary>Clean desktop: hide the desktop icons (undone on exit). The taskbar is left alone.</summary>
    public bool CleanDesktop { get; set; }
    public bool TaskbarWasAutoHide { get; set; }
    public bool IconsWereVisible { get; set; } = true;
    public bool RecordSystemAudio { get; set; } = true;
    public bool RecordMicrophone { get; set; } = true;

    /// <summary>The source used last in the Music tab (see MusicPlayers).</summary>
    public string MusicSource { get; set; } = "";
    public string MusicFolder { get; set; } = "";
    public List<RadioDirectory.Station> RadioLiked { get; set; } = [];

    // chat
    public string ChatProvider { get; set; } = "gemini";
    /// <summary>When a real event last came from Claude Code's / Codex's hook (null = never since the hooks were set up).</summary>
    public DateTime? ClaudeLastEvent { get; set; }
    public DateTime? CodexLastEvent { get; set; }
    public DateTime? AntigravityLastEvent { get; set; }
    private string _geminiKey = "", _geminiKeySealed = "";

    /// <summary>The Gemini key itself: kept in memory only, never written as text (see <see cref="GeminiVoiceApiKeySealed"/>).</summary>
    [JsonIgnore]
    public string GeminiVoiceApiKey
    {
        get => _geminiKey;
        set
        {
            value ??= "";
            if (value == _geminiKey) return;
            _geminiKey = value;
            _geminiKeySealed = Seal(value);
            Log.Hide(value);
        }
    }

    /// <summary>The Gemini key as written to the file: encrypted for this Windows user (DPAPI), base64.</summary>
    public string GeminiVoiceApiKeySealed
    {
        get => _geminiKeySealed;
        set
        {
            _geminiKeySealed = value ?? "";
            _geminiKey = Unseal(_geminiKeySealed);
            Log.Hide(_geminiKey);
        }
    }

    private static string Seal(string text) => text.Length == 0 ? ""
        : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(text), null, DataProtectionScope.CurrentUser));

    private static string Unseal(string sealedText)
    {
        if (sealedText.Length == 0) return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(sealedText), null, DataProtectionScope.CurrentUser)); }
        catch (Exception ex)
        {
            // another Windows user's or another PC's file: the key has to be entered again
            Log.Write("settings: the Gemini key can't be decrypted (" + ex.GetType().Name + ")");
            return "";
        }
    }
    /// <summary>Desktop widgets that are on, and where each one sits (left, top in DIPs).</summary>
    public List<string> DesktopWidgets { get; set; } = [];
    public Dictionary<string, double[]> WidgetPlaces { get; set; } = [];
    /// <summary>The look of all widgets, and the widgets that have a look of their own.</summary>
    public string WidgetTheme { get; set; } = "liquid";
    public Dictionary<string, string> WidgetThemeOf { get; set; } = [];
    public bool WidgetLiveGlass { get; set; } = true;
    public bool WidgetsHidden { get; set; }
    public List<WidgetTodo> WidgetTodos { get; set; } = [];
    public string WaterDay { get; set; } = "";
    public int WaterCount { get; set; }
    public int WaterGoal { get; set; } = 8;
    public string CountdownTitle { get; set; } = "";
    public DateTime? CountdownDate { get; set; }
    /// <summary>Per widget: its size (S, M, L), accent (hex), how much glass (0..1); the world clock's cities.</summary>
    public Dictionary<string, string> WidgetSizeOf { get; set; } = [];
    public Dictionary<string, string> WidgetAccentOf { get; set; } = [];
    public Dictionary<string, double> WidgetGlassOf { get; set; } = [];
    /// <summary>Per widget, its own look: a picture behind it (path), its corner radius (DIP), its text's size (0.8..1.3) and font, a glowing edge (hex).</summary>
    public Dictionary<string, string> WidgetPictureOf { get; set; } = [];
    public Dictionary<string, double> WidgetRadiusOf { get; set; } = [];
    public Dictionary<string, double> WidgetTextOf { get; set; } = [];
    public Dictionary<string, string> WidgetFontOf { get; set; } = [];
    public Dictionary<string, string> WidgetEdgeOf { get; set; } = [];
    /// <summary>The folder widget: what is in it (apps, shortcuts, files, folders) and its name ("" = "Folder").</summary>
    public List<string> FolderApps { get; set; } = [];
    /// <summary>Starts in a row that followed one that never finished (light graphics stay on from the second).</summary>
    public int StartRescues { get; set; }
    public string FolderName { get; set; } = "";
    public bool WidgetTipShown { get; set; }
    /// <summary>The glass of the widgets: how much the rim bends the picture (0..1) and how soft the blur is (px).</summary>
    public double GlassRefraction { get; set; } = 0.6;
    public double GlassBlur { get; set; } = 36;
    /// <summary>The widget grid: "A" (cell 72, gap 16) or "B" (cell 76, gap 12); its version (2 = cells, S 2×2…).</summary>
    public string WidgetGrid { get; set; } = "A";
    /// <summary>The music widget's visualiser: "wave", "bars", "ring" or "off".</summary>
    public string MusicViz { get; set; } = "wave";
    /// <summary>Lyrics sync shift, ms (−500…+500, step 50): more = the lines come earlier.</summary>
    public int LyricsOffsetMs { get; set; }
    /// <summary>Equaliser (through Equalizer APO): 10 bands in dB, ±12.</summary>
    public double[] EqGains { get; set; } = new double[10];
    public bool EqBypass { get; set; }
    /// <summary>The preset the bands came from ("" once a band is moved by hand).</summary>
    public string EqPreset { get; set; } = "Плоский";
    public Dictionary<string, double[]> EqCustom { get; set; } = [];
    public int WidgetGridVersion { get; set; }
    /// <summary>Where the widgets are, per set of monitors (key: positions and resolutions of the monitors).</summary>
    public Dictionary<string, Dictionary<string, double[]>> WidgetLayouts { get; set; } = [];
    public List<string> WorldCities { get; set; } = ["Нью-Йорк", "Лондон", "Токио", "Париж", "Дубай", "Сидней"];
    public string GeminiVoice { get; set; } = "Kore";
    public int GeminiVoiceVolume { get; set; } = 100;

    /// <summary>The settings file; tests point it elsewhere.</summary>
    internal static string FilePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DynamicIsland", "settings.json");

    private const int CurrentVersion = 4;

    /// <summary>
    /// The file is there but could be neither read nor copied aside (held by a backup or an antivirus, no rights):
    /// the defaults in memory never replace it this run — the user's alarms and reminders are read at the next start.
    /// </summary>
    internal static bool Untouchable { get; set; }
    private static bool _toldUntouchable;

    internal static Settings Load()
    {
        Settings s;
        bool existed = File.Exists(FilePath);
        FirstRun = !existed;
        Untouchable = false;
        lock (WriteLock) { _lastWrittenJson = null; _lastWrittenPath = null; }
        string? plainKey = null;
        try
        {
            if (existed)
            {
                var text = ReadPatiently(FilePath);
                s = JsonSerializer.Deserialize<Settings>(text) ?? new Settings();
                // up to 2.0.0 the Gemini key was written as plain text
                plainKey = (JsonNode.Parse(text) as JsonObject)?["GeminiVoiceApiKey"]?.GetValue<string>();
            }
            else s = new Settings();
        }
        catch (Exception ex)
        {
            // kept aside before anything is written over it: alarms, to-dos, widgets, keys can be got back from it
            string kept = "";
            try { kept = FilePath + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"); File.Copy(FilePath, kept, overwrite: false); }
            catch (Exception copy) { kept = "not kept: " + copy.GetType().Name; Untouchable = true; }
            Log.Write("settings: unreadable, starting fresh (" + ex.GetType().Name + "), the old file: " + kept + (Untouchable ? "; nothing is saved over it this run" : ""));
            s = new Settings();
        }
        if (!string.IsNullOrEmpty(plainKey))
        {
            if (s.GeminiVoiceApiKey.Length == 0) s.GeminiVoiceApiKey = plainKey;
            s.Save();   // written again without the plain key
        }

        if (existed) s.Onboarded = true;   // people who already use it never get the welcome steps
        // Automatically back up settings.json once whenever the app version changes
        if (existed && !Untouchable)
        {
            var runningVer = Updater.Current.ToString(3);
            if (!string.Equals(s.SeenVersion, runningVer, StringComparison.Ordinal))
            {
                try { File.Copy(FilePath, FilePath + ".bak", overwrite: true); }
                catch (Exception ex) { Log.Write("settings: backup before update skipped (" + ex.GetType().Name + ")"); }
            }
        }
        if (s.Version < 3)
        {
            // v3: glass was unreadable and the waves too much → solid & calm
            s.GlassOpacity = 1;
            s.LiquidWaves = false;
        }
        if (s.Version < CurrentVersion)
        {
            if (!s.Actions.Contains("voice")) s.Actions.Add("voice");
            s.Version = CurrentVersion;
        }
        return s;
    }

    /// <summary>Read, waiting out a short hold on the file (a backup or an antivirus has it for a moment).</summary>
    private static string ReadPatiently(string path)
    {
        for (int i = 0; ; i++)
        {
            try { return File.ReadAllText(path); }
            catch (IOException) when (i < 10) { Thread.Sleep(150); }
        }
    }

    // ------------------------------------------------------------------ --safe

    /// <summary>--safe: what 1.8.0 added is off for this run. Only in memory: the file keeps the user's values.</summary>
    public static bool Safe { get; private set; }

    /// <summary>Per setting: the user's own value and the one --safe put in its place.</summary>
    private Dictionary<string, (JsonNode? Own, JsonNode? Safe)>? _safeSwaps;

    public void EnterSafeMode()
    {
        Safe = true;
        var own = JsonSerializer.SerializeToNode(this) as JsonObject;
        ShowLevels = false;
        ShowProgress = false;
        SteamDownloads = false;
        MatchFoundAlerts = false;
        GameStateStats = false;
        DeviceBatteries = false;
        TinyAsrEnabled = false;
        TinyAsrDenoiseEnabled = false;
        TinyAsrWakeWordEnabled = false;
        AutoGameMode = false;
        FollowMonitor = false;
        Karaoke = false;
        PillExtra = 0;
        Roundness = 100;
        IdleOpacity = 100;
        Font = "";
        GeminiVoiceApiKey = "";
        Onboarded = true;
        SeenVersion = Updater.Current.ToString(3);
        var safe = JsonSerializer.SerializeToNode(this) as JsonObject;
        _safeSwaps = [];
        if (own == null || safe == null) return;
        foreach (var (name, value) in safe)
            if (!JsonNode.DeepEquals(own[name], value)) _safeSwaps[name] = (own[name]?.DeepClone(), value?.DeepClone());
        Log.Write("safe mode: " + (_safeSwaps.Count == 0 ? "nothing to switch off" : "off for this run: " + string.Join(", ", _safeSwaps.Keys)));
    }

    /// <summary>Demo / screenshot mode: never touch the user's files.</summary>
    public static bool ReadOnly { get; set; }

    private static readonly object WriteLock = new();
    private static string? _lastWrittenJson;
    private static string? _lastWrittenPath;
    private Timer? _saveSoon;
    private int _saveSoonPending;

    /// <summary>Written now; false when it could not be (the file held by another program): it is tried again in a few seconds.</summary>
    public bool Save()
    {
        Interlocked.Exchange(ref _saveSoonPending, 0);
        _saveSoon?.Change(Timeout.Infinite, Timeout.Infinite);
        if (ReadOnly) return true;
        if (Write(Snapshot())) return true;
        SaveAgainLater();
        return false;
    }

    private void SaveAgainLater()
    {
        if (Untouchable) return;
        Interlocked.Exchange(ref _saveSoonPending, 1);
        _saveSoon ??= new Timer(_ => SaveSoonNow());
        _saveSoon.Change(3000, Timeout.Infinite);
    }

    /// <summary>
    /// Saves after 500 ms without changes, off the UI thread, the latest state: for sliders and scrubbers, which
    /// change many times a second (each change used to write the file).
    /// </summary>
    public void SaveSoon()
    {
        if (ReadOnly) return;
        Interlocked.Exchange(ref _saveSoonPending, 1);
        _saveSoon ??= new Timer(_ => SaveSoonNow());
        _saveSoon.Change(500, Timeout.Infinite);
    }

    /// <summary>A pending <see cref="SaveSoon"/> is written now (on exit).</summary>
    public void Flush()
    {
        if (Interlocked.Exchange(ref _saveSoonPending, 0) == 1) Save();
    }

    private void SaveSoonNow()
    {
        if (Interlocked.Exchange(ref _saveSoonPending, 0) == 0) return;
        // the values are read where they are changed (the UI thread), the file is written here
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        string? json = null;
        try { json = dispatcher == null || dispatcher.CheckAccess() ? Snapshot() : dispatcher.Invoke(Snapshot); }
        catch (Exception ex) { Log.Write("settings: save soon: " + ex.GetType().Name); }
        if (json != null && !Write(json)) SaveAgainLater();
    }

    private string Snapshot()
    {
        var json = JsonSerializer.SerializeToNode(this) as JsonObject ?? [];
        // a value --safe changed goes back to the user's own, unless the user changed it in this run
        foreach (var (name, (own, safe)) in _safeSwaps ?? [])
            if (JsonNode.DeepEquals(json[name], safe)) json[name] = own?.DeepClone();
        return json.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static bool Write(string json)
    {
        lock (WriteLock)
        {
            if (Untouchable)
            {
                if (!_toldUntouchable) Log.Write("settings: not saved: the file on disk was never read, it is kept as it is");
                _toldUntouchable = true;
                return false;
            }
            if (string.Equals(_lastWrittenPath, FilePath, StringComparison.OrdinalIgnoreCase)
                && string.Equals(_lastWrittenJson, json, StringComparison.Ordinal)
                && File.Exists(FilePath))
                return true;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                // write to a temp file and swap: a kill in the middle can't leave a half-written settings file
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, FilePath, overwrite: true);
                _lastWrittenPath = FilePath;
                _lastWrittenJson = json;
                return true;
            }
            catch (Exception ex) { Log.Write("settings: not saved (" + ex.GetType().Name + ")"); return false; }
        }
    }

    // ------------------------------------------------------------------ config profiles & export/import

    /// <summary>
    /// Strict allowlist of shareable LFI settings included in exported/saved configs and applied on import.
    /// Everything personal, secret, path-based, schedule/task/media/habit/coordinate-based or ephemeral
    /// stays strictly local to this PC and is never exported or overwritten by an imported config.
    /// </summary>
    internal static readonly HashSet<string> ShareableConfigKeys = new(StringComparer.Ordinal)
    {
        // Look & themes
        nameof(DarkTheme), nameof(IslandColor), nameof(AccentColor), nameof(ThemeId), nameof(Scene),
        nameof(CustomThemes), nameof(GlassOpacity), nameof(Glass), nameof(GlassTint),
        nameof(LiquidTint), nameof(LiquidBevel), nameof(LiquidBend), nameof(LiquidRainbow), nameof(LiquidFrost),
        nameof(ClearTint), nameof(MatteTint), nameof(BottomFade), nameof(Aura),
        nameof(Character), nameof(ClaudeGlow), nameof(HandDrawn), nameof(Font),
        nameof(Roundness), nameof(IdleOpacity), nameof(ShowShadow), nameof(MenuButton),
        nameof(NightDim), nameof(NotifyFlash), nameof(IslandScale),
        nameof(PillExtra), nameof(PillClock), nameof(PillRight), nameof(Clock12), nameof(ClockSeconds),
        nameof(TabIcons), nameof(TabOrder), nameof(HiddenTabs), nameof(MusicOrder), nameof(HiddenMusicSources),
        nameof(TileOrder), nameof(Atelier), nameof(ChatLarge),
        nameof(HomeActions), nameof(HomeMusic), nameof(HomeWeather), nameof(HomeApps), nameof(HomeWeatherFirst),
        nameof(Actions), nameof(MergeTimerCalendar),

        // Animation & performance
        nameof(LiquidWaves), nameof(LiquidStrength), nameof(Reactive), nameof(MusicWaves), nameof(MusicPlayerWave),
        nameof(Bouncy), nameof(MotionLevel), nameof(FastAnimations),
        nameof(LiteGraphics), nameof(Cap60Fps), nameof(AggressiveMemoryTrim), nameof(WindowMode),

        // New Year look
        nameof(Garland), nameof(NewYearMode), nameof(NewYearSnow), nameof(NewYearSnowfall),
        nameof(NewYearFrost), nameof(NewYearFrostAlways), nameof(NewYearSnowfallLight),
        nameof(NewYearHats), nameof(NewYearFireworks), nameof(NewYearBells),

        // Behaviour, gestures & hotkeys
        nameof(HideInFullscreen), nameof(Docked), nameof(ExpandOnHover), nameof(CollapseOnMouseLeave),
        nameof(YieldToCursor), nameof(PlacePerApp), nameof(LockPosition), nameof(FollowMonitor),
        nameof(HoverDelay), nameof(WheelSwitchesTabs), nameof(WheelAction), nameof(DoubleClickAction),
        nameof(MiddleClickAction), nameof(Attach), nameof(CaptureHidden), nameof(CleanDesktop),
        nameof(OpenHotkey), nameof(CommandHotkey), nameof(TranslateHotkey), nameof(InvulnerableHotkey),
        nameof(InvulnerableOpacity), nameof(MicMuteHotkey), nameof(SoundMuteHotkey), nameof(ScheduleToggleHotkey), nameof(PinWindowHotkey),
        nameof(Language), nameof(AutoUpdateCheck),

        // Indicators, audio, features & privacy
        nameof(Sounds), nameof(ShowCapsLock), nameof(ShowLevels), nameof(ShowProgress),
        nameof(ShowKeyboardLayout), nameof(ShowDiscordCall), nameof(DiscordSidePill),
        nameof(ShowCameraSideDot), nameof(ShowMicMuteDot), nameof(ShowSoundMuteDot), nameof(ShowCountryIndicator),
        nameof(SmartIsland), nameof(GameStats), nameof(GameStatsOnlyListed),
        nameof(SteamDownloads), nameof(MatchFoundAlerts), nameof(GameStateStats), nameof(DeviceBatteries),
        nameof(TinyAsrEnabled), nameof(TinyAsrLanguage), nameof(TinyAsrHotkey), nameof(TinyAsrCopyFallback), nameof(TinyAsrAutoPaste),
        nameof(TinyAsrDenoiseEnabled), nameof(TinyAsrWakeWordEnabled), nameof(TinyAsrWakeWord), nameof(TinyAsrDuckAudio), nameof(VoiceRecCleanMode), nameof(AutoGameMode),
        nameof(Karaoke), nameof(KaraokePriority), nameof(ShowDataWithKaraoke),
        nameof(MirrorNotifications), nameof(MirrorAllApps),
        nameof(ClipboardHistory), nameof(ClipboardImages), nameof(WatchDownloads), nameof(HardwareMonitor),
        nameof(ScreenshotQuick), nameof(ScreenshotReveal), nameof(RecordSystemAudio), nameof(RecordMicrophone),
        nameof(VolumeSliderMode), nameof(MusicViz), nameof(LyricsOffsetMs),
        nameof(EqGains), nameof(EqBypass), nameof(EqPreset),
        nameof(LayoutFix), nameof(AutoCorrectT9), nameof(LayoutFixUndoOnLongBackspace),
        nameof(MorningCard), nameof(EveningAlarm), nameof(SleepAction),
        nameof(CaffeineDefaultMinutes), nameof(CpuBoostResetOnBoot), nameof(AmbientMasterVolume), nameof(AmbientLevels),
        nameof(TypingSounds), nameof(TypingSoundPack), nameof(TypingSoundVolume),
        nameof(TypingSoundPitchJitter), nameof(TypingSoundMuteInGames), nameof(TypingSoundMuteInCalls),
        nameof(ScheduleEnabled), nameof(ShowScheduleInPill), nameof(ShowScheduleWithKaraoke),
        nameof(PluginApiEnabled), nameof(ResourceAlertsEnabled), nameof(YandexNativeClient),
        nameof(ShowTrayIcon), nameof(ShowRamTrayIcon), nameof(HiddenSystemBlocks),
        nameof(MemoryAutoClean), nameof(MemoryAutoCleanThreshold),
        nameof(MemoryCleanWorkingSet), nameof(MemoryCleanSystemFileCache), nameof(MemoryCleanLowPriorityStandby),
        nameof(MemoryCleanModifiedFileCache), nameof(MemoryCleanRegistryCache), nameof(MemoryCleanCombineLists),
        nameof(PomodoroFocus), nameof(PomodoroWorkMin), nameof(PomodoroBreakMin), nameof(PomodoroLongMin),
        nameof(WaterGoal), nameof(TranslateTo), nameof(ChatProvider), nameof(GeminiVoice), nameof(GeminiVoiceVolume),

        // Desktop widgets (appearance & layout settings only — no positions, pictures, paths, todos or notes)
        nameof(WidgetsEnabled), nameof(WidgetsOnTop), nameof(WeatherAtmosphere),
        nameof(ActivityPulseEnabled), nameof(ActivityAfkMinutes), nameof(ActivityIgnoreAfkFullscreen),
        nameof(ActivityScrubIncognito), nameof(ActivityRetentionDays), nameof(ActivityBreakReminderMinutes),
        nameof(TrackRecognizerProvider), nameof(TrackRecognizerSource), nameof(TrackRecognizerHotkey),
        nameof(WidgetTheme), nameof(WidgetThemeOf), nameof(WidgetLiveGlass), nameof(WidgetGrid),
        nameof(GlassRefraction), nameof(GlassBlur), nameof(DesktopWidgets),
        nameof(WidgetSizeOf), nameof(WidgetAccentOf), nameof(WidgetGlassOf),
        nameof(WidgetRadiusOf), nameof(WidgetTextOf), nameof(WidgetFontOf), nameof(WidgetEdgeOf),
        nameof(ClockFace), nameof(ClockTab), nameof(ClockSweep),
        nameof(PhotoMode), nameof(PhotoIntervalMin), nameof(PhotoShuffle), nameof(PhotoSubfolders), nameof(PhotoKenBurns),
    };

    internal static string ConfigsDir => Path.Combine(Path.GetDirectoryName(FilePath)!, "configs");
    internal static string PinnedClipsDir => Path.Combine(Path.GetDirectoryName(FilePath)!, "pinned-clips");
    internal static string TabBgsDir => Path.Combine(Path.GetDirectoryName(FilePath)!, "tab-bgs");

    internal static string SanitizeConfigName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string((name ?? "").Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim('.', ' ');
        return cleaned.Length > 48 ? cleaned[..48].Trim() : cleaned;
    }

    public string ExportConfigJson()
    {
        var source = JsonSerializer.SerializeToNode(this) as JsonObject ?? [];
        var clean = new JsonObject();
        foreach (var kv in source)
        {
            if (ShareableConfigKeys.Contains(kv.Key))
                clean[kv.Key] = kv.Value?.DeepClone();
        }
        return clean.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    public bool ImportConfigJson(string jsonText)
    {
        if (string.IsNullOrWhiteSpace(jsonText)) return false;
        JsonObject? raw;
        Settings? loaded;
        try
        {
            raw = JsonNode.Parse(jsonText) as JsonObject;
            if (raw == null) return false;
            loaded = raw.Deserialize<Settings>();
        }
        catch (Exception ex) { Log.Write("config import: " + ex.GetType().Name); return false; }
        if (loaded == null) return false;

        var presentKeys = new HashSet<string>(raw.Select(kv => kv.Key), StringComparer.OrdinalIgnoreCase);
        var defaults = new Settings();
        foreach (var prop in typeof(Settings).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            if (!prop.CanRead || !prop.CanWrite) continue;
            if (Attribute.IsDefined(prop, typeof(JsonIgnoreAttribute))) continue;
            if (!ShareableConfigKeys.Contains(prop.Name)) continue;
            if (!presentKeys.Contains(prop.Name)) continue;
            var val = prop.GetValue(loaded);
            if (val == null && Nullable.GetUnderlyingType(prop.PropertyType) == null && prop.PropertyType != typeof(string))
                val = prop.GetValue(defaults);
            if (val == null && prop.PropertyType == typeof(string) && prop.Name is not nameof(Garland) and not nameof(NewYearMode))
                val = prop.GetValue(defaults);
            prop.SetValue(this, val);
        }

        Save();
        return true;
    }

    public static IReadOnlyList<string> ListSavedConfigs()
    {
        try
        {
            if (!Directory.Exists(ConfigsDir)) return [];
            return Directory.EnumerateFiles(ConfigsDir, "*.json")
                .Select(Path.GetFileNameWithoutExtension)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
                .ToList()!;
        }
        catch { return []; }
    }

    public string? SaveNamedConfig(string name)
    {
        var safe = SanitizeConfigName(name);
        if (safe.Length == 0) return null;
        Directory.CreateDirectory(ConfigsDir);
        File.WriteAllText(Path.Combine(ConfigsDir, safe + ".json"), ExportConfigJson());
        return safe;
    }

    public bool LoadNamedConfig(string name)
    {
        var safe = SanitizeConfigName(name);
        if (safe.Length == 0) return false;
        var path = Path.Combine(ConfigsDir, safe + ".json");
        if (!File.Exists(path)) return false;
        return ImportConfigJson(File.ReadAllText(path));
    }

    public bool DeleteNamedConfig(string name)
    {
        var safe = SanitizeConfigName(name);
        if (safe.Length == 0) return false;
        var path = Path.Combine(ConfigsDir, safe + ".json");
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }
}
