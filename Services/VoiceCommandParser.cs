using System.Globalization;
using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

/// <summary>
/// Rich offline RU/EN/UK voice command matcher for Push-to-Talk control.
/// Supports natural inflections/allotropy, written-out numbers (e.g. "таймер на пять минут"),
/// bare tab names, polite fillers, and conservative typo-tolerant matching.
/// </summary>
public static partial class VoiceCommandParser
{
    public enum CommandKind
    {
        None,
        MediaPause,
        MediaPlay,
        MediaToggle,
        MediaNext,
        MediaPrev,
        MediaLike,
        VolumeUp,
        VolumeDown,
        MuteSound,
        UnmuteSound,
        MuteMic,
        UnmuteMic,
        TimerStart,
        TimerStop,
        TimerPause,
        TimerResume,
        AddNote,
        TakeScreenshot,
        OcrScreen,
        PickColor,
        ScanQr,
        StartVoiceRecorder,
        ToggleCleanDesktop,
        ToggleTheme,
        ToggleCaffeine,
        ToggleKeyboardLock,
        HideIsland,
        OpenWindowsApp,
        OpenFolder,
        LockPc,
        ShowDesktop,
        OpenEmbeddedMusic,
        SearchWeb,
        OpenTab,
        LaunchApp,
        Dictation,
    }

    public sealed record ParsedCommand(
        CommandKind Kind,
        string RawText,
        string? Argument = null,
        TimeSpan? Duration = null);

    private static readonly Dictionary<string, int> NumberWords = new(StringComparer.OrdinalIgnoreCase)
    {
        // Russian
        ["один"] = 1, ["одна"] = 1, ["одну"] = 1, ["раз"] = 1,
        ["два"] = 2, ["две"] = 2, ["пару"] = 2, ["пара"] = 2,
        ["три"] = 3, ["четыре"] = 4, ["пять"] = 5, ["шесть"] = 6, ["семь"] = 7, ["восемь"] = 8, ["девять"] = 9,
        ["десять"] = 10, ["одиннадцать"] = 11, ["двенадцать"] = 12, ["тринадцать"] = 13, ["четырнадцать"] = 14,
        ["пятнадцать"] = 15, ["шестнадцать"] = 16, ["семнадцать"] = 17, ["восемнадцать"] = 18, ["девятнадцать"] = 19,
        ["двадцать"] = 20, ["тридцать"] = 30, ["сорок"] = 40, ["пятьдесят"] = 50,
        ["шестьдесят"] = 60, ["семьдесят"] = 70, ["восемьдесят"] = 80, ["девяносто"] = 90, ["сто"] = 100,
        // Ukrainian
        ["чотири"] = 4, ["п'ять"] = 5, ["шість"] = 6, ["сім"] = 7, ["вісім"] = 8, ["дев'ять"] = 9,
        ["одинадцять"] = 11, ["дванадцять"] = 12, ["тринадцять"] = 13, ["чотирнадцять"] = 14, ["п'ятнадцять"] = 15,
        ["двадцять"] = 20, ["тридцять"] = 30, ["п'ятдесят"] = 50,
        // English
        ["one"] = 1, ["a"] = 1, ["an"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5,
        ["six"] = 6, ["seven"] = 7, ["eight"] = 8, ["nine"] = 9, ["ten"] = 10,
        ["eleven"] = 11, ["twelve"] = 12, ["thirteen"] = 13, ["fourteen"] = 14, ["fifteen"] = 15,
        ["twenty"] = 20, ["thirty"] = 30, ["forty"] = 40, ["fifty"] = 50, ["sixty"] = 60, ["ninety"] = 90,
    };

    private static readonly (CommandKind Kind, string[] Phrases)[] ExactCommandGroups =
    [
        // Media controls
        (CommandKind.MediaPause, [
            "пауза", "паузу", "на паузу", "поставь паузу", "поставь на паузу", "стоп", "стоп музыка", "стоп музыку",
            "останови", "останови музыку", "останови трек", "приостанови", "приостанови музыку", "выключи музыку", "выруби музыку",
            "хватит", "зупини", "зупини музику", "пауза музика", "pause", "pause music", "stop music", "hold on",
        ]),
        (CommandKind.MediaPlay, [
            "продолжи", "продолжу", "продолжай", "продолжить", "продолжай музыку", "сними с паузы", "снимай с паузы",
            "играй", "играй музыку", "включи", "включить", "включи музыку", "включить музыку", "включи трек",
            "вруби", "врубай", "вруби музыку", "запусти музыку", "воспроизведи", "воспроизведение", "плей", "плэй",
            "продовж", "увімкни музику", "грай", "play", "play music", "resume", "resume music", "unpause",
        ]),
        (CommandKind.MediaNext, [
            "следующий", "следующая", "следующее", "следующий трек", "следующую", "следующую песню", "след трек",
            "дальше", "переключи", "переключи трек", "переключи песню", "пропусти", "пропусти трек", "скип", "скипни", "некст",
            "наступний", "наступний трек", "далі", "next", "next track", "next song", "skip", "skip track",
        ]),
        (CommandKind.MediaPrev, [
            "предыдущий", "предыдущая", "предыдущий трек", "предыдущую", "предыдущую песню", "пред трек",
            "прошлый", "прошлый трек", "прошлую песню", "верни трек", "назад", "обратно", "сначала", "в начало",
            "попередній", "попередній трек", "previous", "previous track", "previous song", "prev", "go back",
        ]),
        (CommandKind.MediaLike, [
            "лайк", "лайкни", "поставь лайк", "мне нравится", "нравится", "добавь в избранное", "в избранное",
            "сохрани трек", "любимый трек", "лав", "подобається", "вподобайка", "like", "like song", "like track", "favorite", "favourite", "heart",
        ]),

        // Volume & Mute
        (CommandKind.VolumeUp, [
            "громче", "погромче", "сделай громче", "сделать громче", "прибавь", "прибавь звук", "прибавь громкость",
            "добавь звук", "добавь громкость", "увеличь громкость", "громкость выше", "голосніше", "додай звук",
            "louder", "volume up", "turn up", "turn it up", "increase volume",
        ]),
        (CommandKind.VolumeDown, [
            "тише", "потише", "сделай тише", "сделать тише", "убавь", "убавь звук", "убавь громкость",
            "уменьши громкость", "громкость ниже", "тихіше", "зменш звук",
            "quieter", "softer", "volume down", "turn down", "turn it down", "decrease volume",
        ]),
        (CommandKind.MuteSound, [
            "выключи звук", "выруби звук", "отключи звук", "убери звук", "без звука", "заглуши звук", "мьют звук", "звук выкл",
            "вимкни звук", "без звуку", "mute", "mute sound", "mute audio", "silence",
        ]),
        (CommandKind.UnmuteSound, [
            "включи звук", "верни звук", "вруби звук", "звук вкл", "размьють звук",
            "увімкни звук", "поверни звук", "unmute", "unmute sound", "unmute audio",
        ]),
        (CommandKind.MuteMic, [
            "выключи микрофон", "выключи микро", "отключи микрофон", "выруби микрофон", "замьють микрофон", "замьють", "микрофон выкл", "без микрофона",
            "вимкни мікрофон", "заглуши мікрофон", "mute mic", "mute microphone",
        ]),
        (CommandKind.UnmuteMic, [
            "включи микрофон", "включи микро", "верни микрофон", "размьють микрофон", "размьють", "микрофон вкл",
            "увімкни мікрофон", "поверни мікрофон", "unmute mic", "unmute microphone",
        ]),

        // Timers
        (CommandKind.TimerStop, [
            "стоп таймер", "останови таймер", "выключи таймер", "сбрось таймер", "отмени таймер", "убери таймер",
            "зупини таймер", "скасуй таймер", "stop timer", "cancel timer", "reset timer", "clear timer",
        ]),
        (CommandKind.TimerPause, [
            "пауза таймер", "приостанови таймер", "таймер на паузу", "поставь таймер на паузу", "pause timer",
        ]),
        (CommandKind.TimerResume, [
            "продолжи таймер", "возобнови таймер", "запусти таймер дальше", "resume timer",
        ]),

        // Actions & Tools
        (CommandKind.TakeScreenshot, [
            "скриншот", "скрин", "сделай скриншот", "сделай скрин", "снимок экрана", "снимок", "сфоткай экран", "заскринь",
            "скріншот", "знімок екрана", "screenshot", "take screenshot", "capture screen", "snip",
        ]),
        (CommandKind.OcrScreen, [
            "текст с экрана", "распознай текст", "прочитай экран", "считай текст", "ocr", "read screen", "extract text",
        ]),
        (CommandKind.PickColor, [
            "пипетка", "цвет с экрана", "определи цвет", "возьми цвет", "color picker", "pick color",
        ]),
        (CommandKind.ScanQr, [
            "сканируй qr", "прочитай qr", "qr код", "qr-код", "scan qr", "read qr",
        ]),
        (CommandKind.StartVoiceRecorder, [
            "запиши голос", "запись голоса", "начни запись", "включи диктофон", "запусти диктофон", "стоп диктофон", "останови запись",
            "запиши голосовое", "record voice", "start recording", "stop recording",
        ]),
        (CommandKind.ToggleCleanDesktop, [
            "чистый рабочий стол", "спрячь значки", "скрой значки", "убери значки", "покажи значки", "верни значки",
            "чистий робочий стіл", "clean desktop", "hide icons", "show icons",
        ]),
        (CommandKind.ToggleTheme, [
            "смени тему", "поменяй тему", "переключи тему", "тёмная тема", "темная тема", "светлая тема", "ночная тема",
            "зміни тему", "toggle theme", "switch theme", "change theme", "dark mode", "light mode",
        ]),
        (CommandKind.ToggleCaffeine, [
            "не спи", "не засыпай", "режим кофеина", "кофеин", "экран не гасить", "не гаси экран",
            "keep awake", "caffeine", "stay awake",
        ]),
        (CommandKind.ToggleKeyboardLock, [
            "заблокируй клавиатуру", "разблокируй клавиатуру", "замок клавиатуры", "блокировка клавиатуры", "чистка клавиатуры",
            "lock keyboard", "unlock keyboard", "keyboard lock",
        ]),
        (CommandKind.HideIsland, [
            "спрячь остров", "скрой остров", "убери остров", "покажи остров", "сверни остров",
            "сховай острів", "hide island", "show island",
        ]),
        (CommandKind.LockPc, [
            "заблокируй компьютер", "заблокируй пк", "блокировка экрана", "заблокируй экран", "заблокуй пк", "lock pc", "lock computer", "lock screen",
        ]),
        (CommandKind.ShowDesktop, [
            "сверни все", "сверни окна", "покажи рабочий стол", "рабочий стол", "show desktop", "minimize all",
        ]),
    ];

    private static readonly Dictionary<string, string> WindowsApps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["калькулятор"] = "calc", ["кальк"] = "calc", ["calc"] = "calc", ["calculator"] = "calc",
        ["блокнот"] = "notepad", ["notepad"] = "notepad",
        ["проводник"] = "explorer", ["файлы"] = "explorer", ["провідник"] = "explorer", ["explorer"] = "explorer", ["files"] = "explorer",
        ["диспетчер задач"] = "taskmgr", ["диспетчер"] = "taskmgr", ["task manager"] = "taskmgr", ["taskmgr"] = "taskmgr",
        ["терминал"] = "terminal", ["консоль"] = "terminal", ["terminal"] = "terminal",
        ["пауэршелл"] = "powershell", ["powershell"] = "powershell",
        ["командная строка"] = "cmd", ["cmd"] = "cmd",
        ["параметры windows"] = "ms-settings", ["настройки windows"] = "ms-settings", ["параметры системы"] = "ms-settings", ["windows settings"] = "ms-settings",
        ["пейнт"] = "mspaint", ["паинт"] = "mspaint", ["paint"] = "mspaint", ["mspaint"] = "mspaint",
        ["ножницы"] = "snipping", ["snipping tool"] = "snipping",
        ["панель управления"] = "control", ["control panel"] = "control",
        ["диспетчер устройств"] = "devmgmt", ["device manager"] = "devmgmt",
    };

    private static readonly Dictionary<string, string> KnownFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["загрузки"] = "downloads", ["папку загрузки"] = "downloads", ["завантаження"] = "downloads", ["downloads"] = "downloads",
        ["документы"] = "documents", ["папку документы"] = "documents", ["документи"] = "documents", ["documents"] = "documents",
        ["изображения"] = "pictures", ["картинки"] = "pictures", ["фотографии"] = "pictures", ["pictures"] = "pictures",
        ["видео"] = "videos", ["папку видео"] = "videos", ["videos"] = "videos",
        ["папку музыка"] = "music_folder",
    };

    private static readonly Dictionary<string, string> EmbeddedMusicSites = new(StringComparer.OrdinalIgnoreCase)
    {
        ["яндекс музыка"] = "yandex", ["яндекс музыку"] = "yandex", ["яндекс.музыка"] = "yandex",
        ["яндекс муз"] = "yandex", ["я музыка"] = "yandex", ["ямузыка"] = "yandex",
        ["яндекс музику"] = "yandex", ["яндекс музика"] = "yandex",
        ["yandex music"] = "yandex", ["ya music"] = "yandex",
    };

    private static readonly Dictionary<string, string> UserAppAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["аюграм"] = "ayugram", ["аюграмм"] = "ayugram", ["аю грам"] = "ayugram", ["аю грамм"] = "ayugram",
        ["айграм"] = "ayugram", ["айуграм"] = "ayugram", ["ayugram"] = "ayugram", ["ayu gram"] = "ayugram",
        ["стим"] = "steam", ["стейм"] = "steam", ["стиам"] = "steam", ["steam"] = "steam",
        ["аимп"] = "aimp", ["а имп"] = "aimp", ["аймп"] = "aimp", ["эимп"] = "aimp", ["aimp"] = "aimp",
        ["саблайм"] = "sublime", ["саблайм текст"] = "sublime", ["саблаймтекст"] = "sublime",
        ["саблам"] = "sublime", ["соблайм"] = "sublime", ["сублайм"] = "sublime",
        ["sublime"] = "sublime", ["sublime text"] = "sublime", ["subl"] = "sublime",
    };

    [GeneratedRegex(@"^steam://[a-zA-Z0-9/_?&=%.\-]+$", RegexOptions.IgnoreCase)]
    private static partial Regex SafeSteamUrlRegex();

    /// <summary>Validates a Steam protocol URL (e.g. steam://rungameid/730) safely without allowing arbitrary schemes or metacharacters.</summary>
    public static bool IsSafeSteamUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        string trimmed = url.Trim();
        return trimmed.Length <= 240 && !trimmed.Contains("..", StringComparison.Ordinal) && SafeSteamUrlRegex().IsMatch(trimmed);
    }

    /// <summary>Matches a transcript against user-defined voice commands (supports bare phrase or "открой/запусти + phrase").</summary>
    public static CustomVoiceCommand? MatchCustomCommand(string? transcript, IEnumerable<CustomVoiceCommand>? commands)
    {
        if (commands == null || string.IsNullOrWhiteSpace(transcript)) return null;
        string norm = Normalize(transcript);
        if (norm.Length == 0) return null;

        var lm = LaunchRegex().Match(norm);
        string stripped = lm.Success ? CleanEdgePunctuation(lm.Groups["target"].Value.Trim()) : "";

        CustomVoiceCommand? fuzzy = null;
        int bestDist = int.MaxValue;

        foreach (var cmd in commands)
        {
            if (cmd == null || string.IsNullOrWhiteSpace(cmd.Phrase) || string.IsNullOrWhiteSpace(cmd.Target))
                continue;
            string phrase = Normalize(cmd.Phrase);
            if (phrase.Length == 0) continue;

            if (norm.Equals(phrase, StringComparison.OrdinalIgnoreCase) ||
                (stripped.Length > 0 && stripped.Equals(phrase, StringComparison.OrdinalIgnoreCase)))
                return cmd;

            if (phrase.Length >= 5 && norm.Length is >= 4 and <= 40)
            {
                if (Math.Abs(norm.Length - phrase.Length) <= 1)
                {
                    int d = LevenshteinDistance(norm, phrase);
                    if (d <= 1 && d < bestDist) { bestDist = d; fuzzy = cmd; }
                }
                if (stripped.Length >= 4 && Math.Abs(stripped.Length - phrase.Length) <= 1)
                {
                    int d = LevenshteinDistance(stripped, phrase);
                    if (d <= 1 && d < bestDist) { bestDist = d; fuzzy = cmd; }
                }
            }
        }
        return fuzzy;
    }

    private static readonly string[] DefaultWakeAliases = ["остров", "островок", "аттол", "атолл", "острів", "island", "atoll"];

    /// <summary>Checks whether a transcript begins with the configured wake word (with light typo tolerance) and returns the remainder.</summary>
    public static (bool Matched, string Remainder) ExtractAfterWakeWord(string? transcript, string? configuredWakeWord = null)
    {
        string cleaned = CleanEdgePunctuation(transcript ?? "");
        if (cleaned.Length == 0) return (false, "");

        var words = Regex.Split(cleaned, @"[\s,]+").Where(w => w.Length > 0).ToArray();
        if (words.Length == 0) return (false, "");

        var candidates = new HashSet<string>(DefaultWakeAliases, StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(configuredWakeWord))
            candidates.Add(configuredWakeWord.Trim().ToLowerInvariant().Replace('ё', 'е'));

        int startIdx = 0;
        if (words.Length >= 2 && IsWakePrefix(words[0]))
            startIdx = 1;

        string probe = words[startIdx].ToLowerInvariant().Replace('ё', 'е').Trim('.', ',', '!', '?', '…', ':', ';');
        bool matched = false;
        foreach (var cand in candidates)
        {
            if (probe == cand || (cand.Length >= 5 && Math.Abs(probe.Length - cand.Length) <= 1 && LevenshteinDistance(probe, cand) <= 1))
            {
                matched = true;
                break;
            }
        }
        if (!matched) return (false, "");

        string remainder = string.Join(' ', words.Skip(startIdx + 1)).Trim();
        return (true, CleanEdgePunctuation(remainder));
    }

    private static bool IsWakePrefix(string word) =>
        word.ToLowerInvariant().Replace('ё', 'е').Trim('.', ',', '!', '?', '…') is "эй" or "привет" or "слушай" or "алло" or "ок" or "окей" or "hey" or "hi" or "ok" or "okay" or "привіт";

    private static readonly Dictionary<string, string> BareTabNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["главная"] = "home", ["главную"] = "home", ["дом"] = "home", ["домой"] = "home", ["головна"] = "home", ["home"] = "home",
        ["музыка"] = "music", ["музыку"] = "music", ["плеер"] = "music", ["музика"] = "music", ["музику"] = "music", ["music"] = "music", ["player"] = "music",
        ["погода"] = "weather", ["погоду"] = "weather", ["прогноз"] = "weather", ["weather"] = "weather",
        ["календарь"] = "calendar", ["расписание"] = "calendar", ["календар"] = "calendar", ["розклад"] = "calendar", ["calendar"] = "calendar", ["schedule"] = "calendar",
        ["таймер"] = "timer", ["секундомер"] = "timer", ["помодоро"] = "timer", ["timer"] = "timer", ["stopwatch"] = "timer", ["pomodoro"] = "timer",
        ["буфер"] = "clip", ["буфер обмена"] = "clip", ["клипборд"] = "clip", ["clipboard"] = "clip",
        ["заметки"] = "notes", ["список"] = "notes", ["нотатки"] = "notes", ["notes"] = "notes",
        ["система"] = "system", ["систему"] = "system", ["система и звук"] = "system", ["system"] = "system",
        ["диктофон"] = "voice", ["записи"] = "voice", ["voice"] = "voice", ["recorder"] = "voice",
        ["настройки"] = "settings", ["параметры"] = "settings", ["налаштування"] = "settings", ["settings"] = "settings",
        ["активность"] = "activity", ["пульс"] = "activity", ["активність"] = "activity", ["activity"] = "activity",
    };

    [GeneratedRegex(@"^(?:пожалуйста|будь\s+ласка|please|эй|привет|остров|слушай|ну)[,\s]+|[,\s]+(?:пожалуйста|будь\s+ласка|please|сейчас|быстро|быстрей)$", RegexOptions.IgnoreCase)]
    private static partial Regex PoliteRegex();

    [GeneratedRegex(@"^(?:поставь\s+|заведи\s+|включи\s+|сделай\s+|мне\s+|постав\s+|set\s+|start\s+)?(?:таймер|timer|будильник)\s+(?:на|for|через|in)?\s*(?<expr>.+?)(?:(?:\s+|(?<=\d))(?<unit>секунд\w*|сек|с|sec(?:onds?)?|s|минут\w*|мин|хвилин\w*|хв|min(?:utes?)?|m|час\w*|год\w*|hours?|h))?$", RegexOptions.IgnoreCase)]
    private static partial Regex TimerRegex();

    [GeneratedRegex(@"^(?:заметк[ау]|запиши|сохрани\s+заметку|новая\s+заметка|создай\s+заметку|добавь\s+заметку|нотатк[ау]|note|add\s+note|new\s+note)\s*[:,\-]?\s*(?<text>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex NoteRegex();

    [GeneratedRegex(@"^(?:открой|откройте|відкрий|запусти|переключи\s+на|перейди\s+(?:на|в)|покажи|open|launch|start|show|go\s+to)\s+(?<target>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex LaunchRegex();

    [GeneratedRegex(@"^(?:найди|поищи|погугли|загугли|поиск|знайди|search(?:\s+for)?|google)\s+(?:(?:в\s+(?:гугле|браузере|интернете)|in\s+(?:google|browser))\s+)?(?<query>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex SearchRegex();

    public static ParsedCommand Parse(string? transcript)
    {
        string raw = (transcript ?? "").Trim();
        if (raw.Length == 0) return new ParsedCommand(CommandKind.None, "");

        string norm = Normalize(raw);
        if (norm.Length == 0) return new ParsedCommand(CommandKind.None, raw);

        // 1. Exact command match (highest precision)
        foreach (var (kind, phrases) in ExactCommandGroups)
        {
            foreach (var p in phrases)
            {
                if (norm.Equals(p, StringComparison.OrdinalIgnoreCase))
                    return new(kind, raw);
            }
        }

        // 2. Embedded music services (e.g. "Яндекс Музыка", "включи Яндекс Музыку")
        string musicProbe = Regex.Replace(norm, @"^(?:включи|включить|открой|запусти|увімкни|play|open|launch|start)\s+", "", RegexOptions.IgnoreCase);
        if (EmbeddedMusicSites.TryGetValue(musicProbe, out string? musicId))
            return new(CommandKind.OpenEmbeddedMusic, raw, Argument: musicId);

        // 2b. Bare tab name (e.g. "Диктофон...", "Музыка", "Погода", "Настройки")
        if (BareTabNames.TryGetValue(norm, out string? bareTab))
            return new(CommandKind.OpenTab, raw, Argument: bareTab);

        // 2c. Bare known user app shortcuts (e.g. "аюграм", "стим", "аимп", "sublime text")
        if (UserAppAliases.TryGetValue(norm, out string? bareUserApp))
            return new(CommandKind.LaunchApp, raw, Argument: bareUserApp);

        // 3. Timers (digits + written-out RU/EN/UK numbers + fractional phrases)
        var tm = TimerRegex().Match(norm);
        if (tm.Success)
        {
            var duration = ParseDuration(tm.Groups["expr"].Value, tm.Groups["unit"].Value);
            if (duration is { TotalSeconds: >= 1 })
                return new(CommandKind.TimerStart, raw, Duration: duration);
        }

        // 3b. Explicit web search queries (e.g. "найди рецепт борща", "погугли C# async")
        var sm = SearchRegex().Match(CleanEdgePunctuation(raw));
        if (sm.Success && sm.Groups["query"].Value.Trim() is { Length: > 0 } searchQuery)
            return new(CommandKind.SearchWeb, raw, Argument: searchQuery);

        // 4. Notes
        var nm = NoteRegex().Match(CleanEdgePunctuation(raw));
        if (nm.Success && nm.Groups["text"].Value.Trim() is { Length: > 0 } noteText)
            return new(CommandKind.AddNote, raw, Argument: noteText);

        // 5. Open tab, embedded music site, built-in Windows app, user folder, known user app, or installed app/website
        var lm = LaunchRegex().Match(norm);
        if (lm.Success)
        {
            string target = CleanEdgePunctuation(lm.Groups["target"].Value.Trim());
            if (EmbeddedMusicSites.TryGetValue(target, out string? lmMusicId))
                return new(CommandKind.OpenEmbeddedMusic, raw, Argument: lmMusicId);
            if (BareTabNames.TryGetValue(target, out string? tabKey))
                return new(CommandKind.OpenTab, raw, Argument: tabKey);
            if (WindowsApps.TryGetValue(target, out string? winApp))
                return new(CommandKind.OpenWindowsApp, raw, Argument: winApp);
            if (KnownFolders.TryGetValue(target, out string? folderKey))
                return new(CommandKind.OpenFolder, raw, Argument: folderKey);
            if (UserAppAliases.TryGetValue(target, out string? aliasApp))
                return new(CommandKind.LaunchApp, raw, Argument: aliasApp);
            return new(CommandKind.LaunchApp, raw, Argument: target);
        }

        // Bare Windows app names (e.g. "Калькулятор", "Блокнот", "Диспетчер задач")
        if (WindowsApps.TryGetValue(norm, out string? bareWinApp))
            return new(CommandKind.OpenWindowsApp, raw, Argument: bareWinApp);

        // 6. Conservative fuzzy typo match for short/single commands (e.g. "скришот", "диктафон", "паузуу")
        if (norm.Length is >= 4 and <= 26 && norm.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 3)
        {
            var fuzzy = TryFuzzyMatch(norm);
            if (fuzzy != null) return fuzzy with { RawText = raw };
        }

        // 7. Fallback: plain dictation text
        return new(CommandKind.Dictation, raw, Argument: raw);
    }

    private static ParsedCommand? TryFuzzyMatch(string norm)
    {
        int bestDist = int.MaxValue;
        ParsedCommand? best = null;

        foreach (var (kind, phrases) in ExactCommandGroups)
        {
            foreach (var p in phrases)
            {
                int maxDist = p.Length <= 11 ? 1 : 2;
                if (Math.Abs(norm.Length - p.Length) > maxDist) continue;
                int dist = LevenshteinDistance(norm, p);
                if (dist <= maxDist && dist < bestDist)
                {
                    bestDist = dist;
                    best = new(kind, norm);
                }
            }
        }

        foreach (var (tabPhrase, tabKey) in BareTabNames)
        {
            if (Math.Abs(norm.Length - tabPhrase.Length) > 1) continue;
            int dist = LevenshteinDistance(norm, tabPhrase);
            if (dist <= 1 && dist < bestDist)
            {
                bestDist = dist;
                best = new(CommandKind.OpenTab, norm, Argument: tabKey);
            }
        }

        foreach (var (appPhrase, appKey) in UserAppAliases)
        {
            if (appPhrase.Length < 4 || Math.Abs(norm.Length - appPhrase.Length) > 1) continue;
            int dist = LevenshteinDistance(norm, appPhrase);
            if (dist <= 1 && dist < bestDist)
            {
                bestDist = dist;
                best = new(CommandKind.LaunchApp, norm, Argument: appKey);
            }
        }

        return best;
    }

    internal static TimeSpan? ParseDuration(string exprText, string unitText)
    {
        string expr = Regex.Replace(exprText.Trim().ToLowerInvariant(), @"\s+", " ");
        string u = unitText.Trim().ToLowerInvariant();

        if (expr.Contains("полчаса") || expr.Contains("пол часа") || expr.Contains("півгодини") || expr.Contains("пів години") || expr.Contains("half an hour") || expr.Contains("half hour"))
            return TimeSpan.FromMinutes(30);
        if (expr.Contains("четверть часа") || expr.Contains("quarter hour"))
            return TimeSpan.FromMinutes(15);
        if (expr.Contains("полторы минуты") || expr.Contains("полторы"))
            return TimeSpan.FromSeconds(90);
        if (expr.Contains("полтора часа") || expr.Contains("полтора"))
            return TimeSpan.FromMinutes(90);
        if (expr.StartsWith("минут") && string.IsNullOrEmpty(u))
            return TimeSpan.FromMinutes(1);
        if (expr.StartsWith("секунд") && string.IsNullOrEmpty(u))
            return TimeSpan.FromSeconds(1);

        int value = ParseNumberExpression(expr);
        if (value <= 0) return null;

        if (u.StartsWith('с') || u.StartsWith('s')) return TimeSpan.FromSeconds(Math.Min(value, 86400));
        if (u.StartsWith('ч') || u.StartsWith("год") || u.StartsWith('h')) return TimeSpan.FromHours(Math.Min(value, 24));
        return TimeSpan.FromMinutes(Math.Min(value, 1440));
    }

    internal static int ParseNumberExpression(string expr)
    {
        if (int.TryParse(expr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int direct))
            return direct;

        var tokens = expr.Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries);
        int total = 0;
        bool matchedAny = false;
        foreach (var tok in tokens)
        {
            if (int.TryParse(tok, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
            {
                total += n;
                matchedAny = true;
            }
            else if (NumberWords.TryGetValue(tok, out int w))
            {
                total += w;
                matchedAny = true;
            }
            else
            {
                return 0;
            }
        }
        return matchedAny ? total : 0;
    }

    internal static int LevenshteinDistance(string a, string b)
    {
        int n = a.Length, m = b.Length;
        if (n == 0) return m;
        if (m == 0) return n;

        var prev = new int[m + 1];
        var curr = new int[m + 1];
        for (int j = 0; j <= m; j++) prev[j] = j;

        for (int i = 1; i <= n; i++)
        {
            curr[0] = i;
            for (int j = 1; j <= m; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, curr) = (curr, prev);
        }
        return prev[m];
    }

    private static string Normalize(string input)
    {
        string s = CleanEdgePunctuation(input).ToLowerInvariant().Replace('ё', 'е');
        for (int i = 0; i < 3; i++)
        {
            string next = CleanEdgePunctuation(PoliteRegex().Replace(s, "")).Trim();
            if (next == s) break;
            s = next;
        }
        return Regex.Replace(s, @"\s+", " ");
    }

    private static string CleanEdgePunctuation(string input) =>
        input.Trim().Trim('.', ',', '!', '?', ';', ':', '—', '-', '…', '«', '»', '"', '\'');
}
