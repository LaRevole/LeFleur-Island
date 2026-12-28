using System.IO;
using System.Text.Json.Nodes;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

[Collection("settings file")]
public sealed class TinyAsrTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lfi-tinyasr-" + Guid.NewGuid().ToString("N"));
    private readonly string _wasSettingsFile = Settings.FilePath;

    public TinyAsrTests()
    {
        Directory.CreateDirectory(_dir);
        Settings.FilePath = Path.Combine(_dir, "settings.json");
    }

    public void Dispose()
    {
        Settings.FilePath = _wasSettingsFile;
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void TinyAsr_NormalizesLanguageAndConvertsPcm16()
    {
        Assert.Equal("ru", TinyAsrService.NormalizeLanguage("RU"));
        Assert.Equal("en", TinyAsrService.NormalizeLanguage("english"));
        Assert.Equal("uk", TinyAsrService.NormalizeLanguage("ua"));
        Assert.Equal("ru", TinyAsrService.NormalizeLanguage(""));

        byte[] pcm = [0x00, 0x00, 0xFF, 0x7F, 0x00, 0x80];
        float[] samples = TinyAsrService.Pcm16ToFloat(pcm);
        Assert.Equal(3, samples.Length);
        Assert.Equal(0f, samples[0], 4);
        Assert.InRange(samples[1], 0.99f, 1.0f);
        Assert.Equal(-1f, samples[2], 4);
    }

    [Fact]
    public void TinyAsr_ParsesSegmentJsonSafely()
    {
        string json = """[{"text":"Привет,","start":0.1,"end":0.4},{"text":"мир!","start":0.5,"end":0.8}]""";
        Assert.Equal("Привет, мир!", TinyAsrService.ParseSegmentJson(json));
        Assert.Equal("", TinyAsrService.ParseSegmentJson("[]"));
        Assert.Equal("", TinyAsrService.ParseSegmentJson("not json"));
        Assert.Equal("", TinyAsrService.ParseSegmentJson(null));
    }

    [Fact]
    public void TinyAsr_CheckStatusReportsEachMissingArtifact()
    {
        string dll = Path.Combine(_dir, "tinyasr.dll");
        string model = Path.Combine(_dir, "en-ru-uk.tzf");
        string vad = Path.Combine(_dir, "silero_vad.onnx");

        Assert.False(TinyAsrService.CheckStatus(model, vad, dll).Ready);
        File.WriteAllBytes(dll, [1, 2, 3]);
        Assert.False(TinyAsrService.CheckStatus(model, vad, dll).Ready);
        File.WriteAllBytes(model, [1, 2, 3]);
        Assert.False(TinyAsrService.CheckStatus(model, vad, dll).Ready);
        File.WriteAllBytes(vad, [1, 2, 3]);
        Assert.True(TinyAsrService.CheckStatus(model, vad, dll).Ready);
    }

    [Theory]
    [InlineData("Пауза.", VoiceCommandParser.CommandKind.MediaPause)]
    [InlineData("Пауза...", VoiceCommandParser.CommandKind.MediaPause)]
    [InlineData("Продолжу...", VoiceCommandParser.CommandKind.MediaPlay)]
    [InlineData("Включи.", VoiceCommandParser.CommandKind.MediaPlay)]
    [InlineData("Включить...", VoiceCommandParser.CommandKind.MediaPlay)]
    [InlineData("Включи трек.", VoiceCommandParser.CommandKind.MediaPlay)]
    [InlineData("пожалуйста, следующий трек!", VoiceCommandParser.CommandKind.MediaNext)]
    [InlineData("скипни", VoiceCommandParser.CommandKind.MediaNext)]
    [InlineData("previous track", VoiceCommandParser.CommandKind.MediaPrev)]
    [InlineData("лайк", VoiceCommandParser.CommandKind.MediaLike)]
    [InlineData("сделай громче", VoiceCommandParser.CommandKind.VolumeUp)]
    [InlineData("потише", VoiceCommandParser.CommandKind.VolumeDown)]
    [InlineData("выключи микрофон", VoiceCommandParser.CommandKind.MuteMic)]
    [InlineData("mute", VoiceCommandParser.CommandKind.MuteSound)]
    [InlineData("стоп таймер", VoiceCommandParser.CommandKind.TimerStop)]
    [InlineData("таймер на паузу", VoiceCommandParser.CommandKind.TimerPause)]
    [InlineData("скриншот", VoiceCommandParser.CommandKind.TakeScreenshot)]
    [InlineData("скришот", VoiceCommandParser.CommandKind.TakeScreenshot)]
    [InlineData("смени тему", VoiceCommandParser.CommandKind.ToggleTheme)]
    [InlineData("не спи", VoiceCommandParser.CommandKind.ToggleCaffeine)]
    [InlineData("запиши голос", VoiceCommandParser.CommandKind.StartVoiceRecorder)]
    [InlineData("текст с экрана", VoiceCommandParser.CommandKind.OcrScreen)]
    [InlineData("чистый рабочий стол", VoiceCommandParser.CommandKind.ToggleCleanDesktop)]
    [InlineData("спрячь остров", VoiceCommandParser.CommandKind.HideIsland)]
    [InlineData("открой youtube", VoiceCommandParser.CommandKind.LaunchApp)]
    [InlineData("Диктофон...", VoiceCommandParser.CommandKind.OpenTab)]
    [InlineData("диктафон", VoiceCommandParser.CommandKind.OpenTab)]
    [InlineData("Команды были чистыми.", VoiceCommandParser.CommandKind.Dictation)]
    [InlineData("Привет, как твои дела сегодня", VoiceCommandParser.CommandKind.Dictation)]
    public void VoiceCommandParser_MatchesExpectedCommands(string phrase, VoiceCommandParser.CommandKind expected)
    {
        Assert.Equal(expected, VoiceCommandParser.Parse(phrase).Kind);
    }

    [Fact]
    public void VoiceCommandParser_ParsesTimersNotesAndTabs()
    {
        var t1 = VoiceCommandParser.Parse("таймер на 5 минут");
        Assert.Equal(VoiceCommandParser.CommandKind.TimerStart, t1.Kind);
        Assert.Equal(TimeSpan.FromMinutes(5), t1.Duration);

        var tWords = VoiceCommandParser.Parse("Таймер на пять минут.");
        Assert.Equal(VoiceCommandParser.CommandKind.TimerStart, tWords.Kind);
        Assert.Equal(TimeSpan.FromMinutes(5), tWords.Duration);

        var tCompound = VoiceCommandParser.Parse("поставь таймер на двадцать пять минут");
        Assert.Equal(VoiceCommandParser.CommandKind.TimerStart, tCompound.Kind);
        Assert.Equal(TimeSpan.FromMinutes(25), tCompound.Duration);

        var t2 = VoiceCommandParser.Parse("timer for 30 seconds");
        Assert.Equal(VoiceCommandParser.CommandKind.TimerStart, t2.Kind);
        Assert.Equal(TimeSpan.FromSeconds(30), t2.Duration);

        var t3 = VoiceCommandParser.Parse("таймер на полчаса");
        Assert.Equal(VoiceCommandParser.CommandKind.TimerStart, t3.Kind);
        Assert.Equal(TimeSpan.FromMinutes(30), t3.Duration);

        var tHalf = VoiceCommandParser.Parse("таймер на полторы минуты");
        Assert.Equal(VoiceCommandParser.CommandKind.TimerStart, tHalf.Kind);
        Assert.Equal(TimeSpan.FromSeconds(90), tHalf.Duration);

        var note = VoiceCommandParser.Parse("заметка купить кофе и молоко");
        Assert.Equal(VoiceCommandParser.CommandKind.AddNote, note.Kind);
        Assert.Equal("купить кофе и молоко", note.Argument);

        var tab = VoiceCommandParser.Parse("открой музыку");
        Assert.Equal(VoiceCommandParser.CommandKind.OpenTab, tab.Kind);
        Assert.Equal("music", tab.Argument);
    }

    [Fact]
    public void VoiceCommandParser_ParsesWakeWordAppsFoldersAndSystemActions()
    {
        var bare = VoiceCommandParser.ExtractAfterWakeWord("Остров");
        Assert.True(bare.Matched);
        Assert.Equal("", bare.Remainder);

        var prefixed = VoiceCommandParser.ExtractAfterWakeWord("Эй, остров, поставь таймер на 5 минут");
        Assert.True(prefixed.Matched);
        Assert.Equal("поставь таймер на 5 минут", prefixed.Remainder);

        var typo = VoiceCommandParser.ExtractAfterWakeWord("Острова пауза");
        Assert.True(typo.Matched);
        Assert.Equal("пауза", typo.Remainder);

        var custom = VoiceCommandParser.ExtractAfterWakeWord("Привет, джарвис, открой калькулятор", "джарвис");
        Assert.True(custom.Matched);
        Assert.Equal("открой калькулятор", custom.Remainder);

        var nonMatch = VoiceCommandParser.ExtractAfterWakeWord("сегодня на острове хорошая погода");
        Assert.False(nonMatch.Matched);
        Assert.Equal("", nonMatch.Remainder);

        var calc = VoiceCommandParser.Parse("открой калькулятор");
        Assert.Equal(VoiceCommandParser.CommandKind.OpenWindowsApp, calc.Kind);
        Assert.Equal("calc", calc.Argument);

        var notepad = VoiceCommandParser.Parse("блокнот");
        Assert.Equal(VoiceCommandParser.CommandKind.OpenWindowsApp, notepad.Kind);
        Assert.Equal("notepad", notepad.Argument);

        var taskmgr = VoiceCommandParser.Parse("диспетчер задач");
        Assert.Equal(VoiceCommandParser.CommandKind.OpenWindowsApp, taskmgr.Kind);
        Assert.Equal("taskmgr", taskmgr.Argument);

        var term = VoiceCommandParser.Parse("open terminal");
        Assert.Equal(VoiceCommandParser.CommandKind.OpenWindowsApp, term.Kind);
        Assert.Equal("terminal", term.Argument);

        var dl = VoiceCommandParser.Parse("открой загрузки");
        Assert.Equal(VoiceCommandParser.CommandKind.OpenFolder, dl.Kind);
        Assert.Equal("downloads", dl.Argument);

        var docs = VoiceCommandParser.Parse("open documents");
        Assert.Equal(VoiceCommandParser.CommandKind.OpenFolder, docs.Kind);
        Assert.Equal("documents", docs.Argument);

        Assert.Equal(VoiceCommandParser.CommandKind.LockPc, VoiceCommandParser.Parse("заблокируй пк").Kind);
        Assert.Equal(VoiceCommandParser.CommandKind.LockPc, VoiceCommandParser.Parse("lock pc").Kind);
        Assert.Equal(VoiceCommandParser.CommandKind.ShowDesktop, VoiceCommandParser.Parse("покажи рабочий стол").Kind);
        Assert.Equal(VoiceCommandParser.CommandKind.ShowDesktop, VoiceCommandParser.Parse("show desktop").Kind);

        var app = VoiceCommandParser.Parse("открой blender");
        Assert.Equal(VoiceCommandParser.CommandKind.LaunchApp, app.Kind);
        Assert.Equal("blender", app.Argument);
    }

    [Fact]
    public void VoiceCommandParser_ParsesUserAppShortcutsEmbeddedMusicSearchAndCustomCommands()
    {
        // Specific user app shortcuts (bare + prefixed + ASR variants)
        Assert.Equal("ayugram", VoiceCommandParser.Parse("аюграм").Argument);
        Assert.Equal("ayugram", VoiceCommandParser.Parse("открой аюграмм").Argument);
        Assert.Equal(VoiceCommandParser.CommandKind.LaunchApp, VoiceCommandParser.Parse("аюграм").Kind);
        Assert.Equal("steam", VoiceCommandParser.Parse("стим").Argument);
        Assert.Equal("aimp", VoiceCommandParser.Parse("аимп").Argument);
        Assert.Equal("aimp", VoiceCommandParser.Parse("открой а имп").Argument);
        Assert.Equal("sublime", VoiceCommandParser.Parse("sublime text").Argument);
        Assert.Equal("sublime", VoiceCommandParser.Parse("саблайм").Argument);
        Assert.Equal("sublime", VoiceCommandParser.Parse("открой саблайм текст").Argument);

        // Yandex Music opens inside LFI's embedded Music tab
        var ym1 = VoiceCommandParser.Parse("яндекс музыка");
        Assert.Equal(VoiceCommandParser.CommandKind.OpenEmbeddedMusic, ym1.Kind);
        Assert.Equal("yandex", ym1.Argument);
        var ym2 = VoiceCommandParser.Parse("открой яндекс музыку");
        Assert.Equal(VoiceCommandParser.CommandKind.OpenEmbeddedMusic, ym2.Kind);
        Assert.Equal("yandex", ym2.Argument);
        var ym3 = VoiceCommandParser.Parse("включи яндекс музыку");
        Assert.Equal(VoiceCommandParser.CommandKind.OpenEmbeddedMusic, ym3.Kind);
        Assert.Equal("yandex", ym3.Argument);

        // Explicit web search queries
        var s1 = VoiceCommandParser.Parse("найди погода в москве");
        Assert.Equal(VoiceCommandParser.CommandKind.SearchWeb, s1.Kind);
        Assert.Equal("погода в москве", s1.Argument);
        var s2 = VoiceCommandParser.Parse("погугли в гугле dotnet 10");
        Assert.Equal(VoiceCommandParser.CommandKind.SearchWeb, s2.Kind);
        Assert.Equal("dotnet 10", s2.Argument);

        // Custom user voice commands
        var list = new[]
        {
            new CustomVoiceCommand { Phrase = "рабочий чат", Action = "url", Target = "https://t.me" },
            new CustomVoiceCommand { Phrase = "монтаж", Action = "app", Target = @"C:\Apps\editor.exe" },
            new CustomVoiceCommand { Phrase = "новости", Action = "search", Target = "новости технологий" },
        };
        Assert.Equal("url", VoiceCommandParser.MatchCustomCommand("рабочий чат", list)?.Action);
        Assert.Equal("url", VoiceCommandParser.MatchCustomCommand("открой рабочий чат", list)?.Action);
        Assert.Equal("app", VoiceCommandParser.MatchCustomCommand("запусти монтажа", list)?.Action);
        Assert.Equal("search", VoiceCommandParser.MatchCustomCommand("новости", list)?.Action);
        Assert.Null(VoiceCommandParser.MatchCustomCommand("привет как дела", list));

        // Ensure custom commands stay local (not exported because they may hold local paths)
        var s = new Settings();
        s.CustomVoiceCommands.Add(list[1]);
        var exported = s.ExportConfigJson();
        Assert.DoesNotContain(nameof(Settings.CustomVoiceCommands), exported);
        Assert.DoesNotContain(@"C:\Apps\editor.exe", exported);

        // Never treat bare non-URL words as web addresses
        Assert.True(MainWindow.IsLikelyWebAddress("github.com"));
        Assert.True(MainWindow.IsLikelyWebAddress("https://music.yandex.ru/"));
        Assert.True(MainWindow.IsLikelyWebAddress("localhost:3000"));
        Assert.False(MainWindow.IsLikelyWebAddress("аюграм"));
        Assert.False(MainWindow.IsLikelyWebAddress("котиков"));
        Assert.False(MainWindow.IsLikelyWebAddress("blender"));
        Assert.False(MainWindow.IsLikelyWebAddress("hello world"));

        // Safe Steam URL validation for custom voice commands
        Assert.True(VoiceCommandParser.IsSafeSteamUrl("steam://rungameid/730"));
        Assert.True(VoiceCommandParser.IsSafeSteamUrl("steam://open/main"));
        Assert.False(VoiceCommandParser.IsSafeSteamUrl("steam://../evil"));
        Assert.False(VoiceCommandParser.IsSafeSteamUrl("steam://rungameid/730 cmd"));
        Assert.False(VoiceCommandParser.IsSafeSteamUrl("steam://rungameid/730;calc"));
        Assert.False(VoiceCommandParser.IsSafeSteamUrl("javascript:alert(1)"));
        Assert.False(VoiceCommandParser.IsSafeSteamUrl(""));

        // ListInstalledGames reads local manifests, sorts, and skips Steamworks redist (228980)
        string fakeSteam = Path.Combine(_dir, "Steam");
        string appsDir = Path.Combine(fakeSteam, "steamapps");
        Directory.CreateDirectory(appsDir);
        File.WriteAllText(Path.Combine(appsDir, "appmanifest_730.acf"), "\"AppState\" { \"appid\" \"730\" \"name\" \"Counter-Strike 2\" }");
        File.WriteAllText(Path.Combine(appsDir, "appmanifest_228980.acf"), "\"AppState\" { \"appid\" \"228980\" \"name\" \"Steamworks Common Redistributables\" }");
        File.WriteAllText(Path.Combine(appsDir, "appmanifest_570.acf"), "\"AppState\" { \"appid\" \"570\" \"name\" \"Dota 2\" }");
        var games = SteamDownloadService.ListInstalledGames(fakeSteam);
        Assert.Equal(2, games.Count);
        Assert.Equal(("730", "Counter-Strike 2"), games[0]);
        Assert.Equal(("570", "Dota 2"), games[1]);
    }

    [Fact]
    public void VoiceWakeService_ComputeRmsDetectsSilenceAndSignal()
    {
        var silence = new byte[320];
        Assert.Equal(0f, VoiceWakeService.ComputeRms(silence), 5);

        var loud = new byte[320];
        for (int i = 0; i < 160; i++)
        {
            short v = (i % 2 == 0) ? short.MaxValue : short.MinValue;
            loud[i * 2] = (byte)(v & 0xFF);
            loud[i * 2 + 1] = (byte)((v >> 8) & 0xFF);
        }
        Assert.InRange(VoiceWakeService.ComputeRms(loud), 0.99f, 1.01f);

        // Adaptive noise floor raises onset threshold during music playback and closes utterances cleanly.
        float quietOnset = VoiceWakeService.ComputeOnsetThreshold(0.005f);
        float musicOnset = VoiceWakeService.ComputeOnsetThreshold(0.04f);
        Assert.Equal(0.022f, quietOnset, 3);
        Assert.True(musicOnset > 0.08f);
        Assert.True(VoiceWakeService.ComputeKeepThreshold(musicOnset, 0.30f) > musicOnset * 0.85f);
    }

    [Fact]
    public void PinWindowService_SerializesAndRestoresSafely()
    {
        var pins = new[]
        {
            new PinWindowService.SavedPin(0x12345, 4242),
            new PinWindowService.SavedPin(0x67890, 9001),
        };
        string json = PinWindowService.SerializePins(pins);
        var loaded = PinWindowService.DeserializePins(json);
        Assert.Equal(2, loaded.Count);
        Assert.Equal(pins[0], loaded[0]);
        Assert.Equal(pins[1], loaded[1]);
        Assert.Empty(PinWindowService.DeserializePins("not json"));
        Assert.Empty(PinWindowService.DeserializePins(""));

        string stateFile = Path.Combine(_dir, "pinned-windows.json");
        var svc = new PinWindowService(stateFile);
        Assert.Equal(0, svc.Restore());
        File.WriteAllText(stateFile, PinWindowService.SerializePins([new PinWindowService.SavedPin(0x7FFFFF, 999999)]));
        Assert.Equal(0, svc.Restore());
        Assert.False(File.Exists(stateFile));
    }

    [Fact]
    public void TinyAsr_WriteWav16kMonoRoundTripsViaReadWav()
    {
        var input = new float[1600];
        for (int i = 0; i < input.Length; i++)
            input[i] = MathF.Sin(2f * MathF.PI * 440f * i / TinyAsrService.TargetSampleRate) * 0.6f;

        string wavPath = Path.Combine(_dir, "roundtrip.wav");
        TinyAsrService.WriteWav16kMono(wavPath, input);
        Assert.True(File.Exists(wavPath));

        var roundTripped = TinyAsrService.ReadWavAs16kMono(wavPath);
        Assert.Equal(input.Length, roundTripped.Length);
        for (int i = 0; i < input.Length; i++)
            Assert.InRange(roundTripped[i], input[i] - 0.002f, input[i] + 0.002f);
    }

    [Fact]
    public void Settings_TinyAsr_DefaultsExportAndSafeMode()
    {
        var s = new Settings();
        Assert.False(s.TinyAsrEnabled);
        Assert.Equal("ru", s.TinyAsrLanguage);
        Assert.Equal("Ctrl+Alt+V", s.TinyAsrHotkey);
        Assert.False(s.TinyAsrWakeWordEnabled);
        Assert.Equal("остров", s.TinyAsrWakeWord);
        Assert.True(s.TinyAsrDuckAudio);
        Assert.False(s.VoiceRecCleanMode);
        Assert.False(s.AutoGameMode);

        s.TinyAsrEnabled = true;
        s.TinyAsrWakeWordEnabled = true;
        s.TinyAsrWakeWord = "аттол";
        s.TinyAsrDuckAudio = false;
        s.VoiceRecCleanMode = true;
        s.AutoGameMode = true;
        s.TinyAsrModelPath = @"D:\Secret\en-ru-uk.tzf";
        s.TinyAsrVadPath = @"D:\Secret\silero_vad.onnx";
        s.TinyAsrDllPath = @"D:\Secret\tinyasr.dll";

        var exported = s.ExportConfigJson();
        var obj = JsonNode.Parse(exported)!.AsObject();
        Assert.True(obj.ContainsKey(nameof(Settings.TinyAsrEnabled)));
        Assert.True(obj.ContainsKey(nameof(Settings.TinyAsrLanguage)));
        Assert.True(obj.ContainsKey(nameof(Settings.TinyAsrHotkey)));
        Assert.True(obj.ContainsKey(nameof(Settings.TinyAsrCopyFallback)));
        Assert.True(obj.ContainsKey(nameof(Settings.TinyAsrWakeWordEnabled)));
        Assert.True(obj.ContainsKey(nameof(Settings.TinyAsrWakeWord)));
        Assert.True(obj.ContainsKey(nameof(Settings.TinyAsrDuckAudio)));
        Assert.True(obj.ContainsKey(nameof(Settings.VoiceRecCleanMode)));
        Assert.True(obj.ContainsKey(nameof(Settings.AutoGameMode)));
        Assert.False(obj.ContainsKey(nameof(Settings.TinyAsrModelPath)));
        Assert.False(obj.ContainsKey(nameof(Settings.TinyAsrVadPath)));
        Assert.False(obj.ContainsKey(nameof(Settings.TinyAsrDllPath)));
        Assert.DoesNotContain(@"D:\Secret", exported);

        s.EnterSafeMode();
        Assert.False(s.TinyAsrEnabled);
        Assert.False(s.TinyAsrDenoiseEnabled);
        Assert.False(s.TinyAsrWakeWordEnabled);
        Assert.False(s.AutoGameMode);
    }

    [Fact]
    public void DpdfNet_VorbisWindowAndRealDftRoundTrip()
    {
        var w = DpdfNetDenoiserService.BuildVorbisWindow(DpdfNetDenoiserService.FftSize);
        Assert.Equal(DpdfNetDenoiserService.FftSize, w.Length);
        // Princen-Bradley power complementarity: w[i]^2 + w[i + N/2]^2 == 1
        for (int i = 0; i < DpdfNetDenoiserService.HopSize; i++)
        {
            double sum = w[i] * w[i] + w[i + DpdfNetDenoiserService.HopSize] * w[i + DpdfNetDenoiserService.HopSize];
            Assert.InRange(sum, 0.9999, 1.0001);
        }

        var input = new float[DpdfNetDenoiserService.FftSize];
        for (int i = 0; i < input.Length; i++)
            input[i] = MathF.Sin(2f * MathF.PI * 440f * i / DpdfNetDenoiserService.SampleRate) * 0.5f;

        var re = new float[DpdfNetDenoiserService.FreqBins];
        var im = new float[DpdfNetDenoiserService.FreqBins];
        var reconstructed = new float[DpdfNetDenoiserService.FftSize];

        DpdfNetDenoiserService.ForwardRealDft(input, re, im);
        DpdfNetDenoiserService.InverseRealDft(re, im, reconstructed);

        for (int i = 0; i < input.Length; i++)
            Assert.InRange(reconstructed[i], input[i] - 1e-4f, input[i] + 1e-4f);

        // Cross-check fast mixed-radix FFT against direct DFT reference on every bin.
        double scale = 2.0 * Math.PI / DpdfNetDenoiserService.FftSize;
        for (int k = 0; k < DpdfNetDenoiserService.FreqBins; k++)
        {
            double refRe = 0, refIm = 0;
            for (int n = 0; n < DpdfNetDenoiserService.FftSize; n++)
            {
                double ang = scale * k * n;
                refRe += input[n] * Math.Cos(ang);
                refIm -= input[n] * Math.Sin(ang);
            }
            Assert.InRange(re[k], (float)refRe - 1e-3f, (float)refRe + 1e-3f);
            Assert.InRange(im[k], (float)refIm - 1e-3f, (float)refIm + 1e-3f);
        }

        // Missing model degrades cleanly without throwing.
        Assert.False(DpdfNetDenoiserService.CheckStatus(Path.Combine(_dir, "missing.onnx")).Ready);
        var s = new Settings { TinyAsrDenoiseEnabled = true, TinyAsrDenoiserModelPath = @"D:\Secret\baseline.onnx" };
        var exported = s.ExportConfigJson();
        Assert.Contains(nameof(Settings.TinyAsrDenoiseEnabled), exported);
        Assert.DoesNotContain(nameof(Settings.TinyAsrDenoiserModelPath), exported);
        Assert.DoesNotContain(@"D:\Secret", exported);
    }
}
