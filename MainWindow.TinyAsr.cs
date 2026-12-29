using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DynamicIsland.Services;
using NAudio.Wave;

namespace DynamicIsland;

/// <summary>
/// Offline TinyASR Push-to-Talk voice control and voice-memo transcription.
/// Zero RAM overhead while disabled; captures 16 kHz mono PCM in memory only while the PTT hotkey is held.
/// </summary>
public partial class MainWindow
{
    private const int TinyAsrHotkeyId = 20;
    private const int TinyAsrMaxSeconds = 30;

    private static readonly (string Name, uint Mods, uint Vk)[] TinyAsrHotkeys =
    [
        ("Ctrl+Alt+V", Native.MOD_CONTROL | Native.MOD_ALT, 0x56),
        ("Ctrl+Shift+V", Native.MOD_CONTROL | Native.MOD_SHIFT, 0x56),
        ("Ctrl+Alt+Z", Native.MOD_CONTROL | Native.MOD_ALT, 0x5A),
        ("Alt+V", Native.MOD_ALT, 0x56),
    ];

    private readonly TinyAsrService _tinyAsr = new();
    private readonly DpdfNetDenoiserService _denoiser = new();
    private readonly VoiceWakeService _wakeService = new();
    private DateTime _wakeFollowUpUntil;
    private DateTime _lastTinyAsrUseUtc;
    private DateTime _lastDenoiserUseUtc;
    private int _wakeBusy;
    private float? _duckedPrevVolume;
    private DispatcherTimer? _duckRestoreTimer;
    private WaveIn? _pttWaveIn;
    private MemoryStream? _pttBuffer;
    private readonly object _pttSync = new();
    private DispatcherTimer? _pttReleasePoll;
    private DateTime _pttStartedAt;
    private uint _pttActiveVk;
    private IntPtr _pttTargetWindow;
    private bool _pttListening;
    private bool _pttBusy;
    private bool _tinyAsrUiInitialized;
    private CustomVoiceCommand? _editingCustomVoice;

    [DllImport("user32.dll")] private static extern bool LockWorkStation();
    [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    private void InitTinyAsr()
    {
        _wakeService.UtteranceCaptured += OnWakeUtteranceCaptured;
        InitTinyAsrSettingsUi();
        RegisterTinyAsrHotkey();
        SyncWakeService();
    }

    private void ShutdownTinyAsr()
    {
        EndAudioDuck();
        _wakeService.Dispose();
        StopPttCapture(transcribe: false);
        _denoiser.Dispose();
        _tinyAsr.Dispose();
    }

    private void BeginAudioDuck(TimeSpan? autoRestoreAfter = null)
    {
        if (!_settings.TinyAsrDuckAudio) return;
        try
        {
            if (_duckedPrevVolume == null)
            {
                // Use Master directly to avoid slow per-session COM enumeration while audio is active.
                float cur = _audio.Master;
                if (cur > 0.14f)
                {
                    _duckedPrevVolume = cur;
                    float target = Math.Max(0.06f, cur * 0.25f);
                    _audio.Master = target;
                }
            }
            if (autoRestoreAfter is { } dur)
            {
                _duckRestoreTimer ??= new DispatcherTimer();
                _duckRestoreTimer.Stop();
                _duckRestoreTimer.Interval = dur;
                _duckRestoreTimer.Tick -= OnDuckRestoreTick;
                _duckRestoreTimer.Tick += OnDuckRestoreTick;
                _duckRestoreTimer.Start();
            }
            else
            {
                _duckRestoreTimer?.Stop();
            }
        }
        catch (Exception ex) { Log.Write("tinyasr duck start: " + ex.Message); }
    }

    private void OnDuckRestoreTick(object? sender, EventArgs e) => EndAudioDuck();

    private void EndAudioDuck()
    {
        _duckRestoreTimer?.Stop();
        if (_duckedPrevVolume is not { } prev) return;
        _duckedPrevVolume = null;
        try { _audio.Master = prev; }
        catch (Exception ex) { Log.Write("tinyasr duck restore: " + ex.Message); }
    }

    private void SyncWakeService()
    {
        bool want = _settings.TinyAsrEnabled
            && _settings.TinyAsrWakeWordEnabled
            && !Settings.Safe
            && TinyAsrService.CheckStatus(_settings.TinyAsrModelPath, _settings.TinyAsrVadPath, _settings.TinyAsrDllPath).Ready;

        if (!want)
        {
            _wakeService.Stop();
            return;
        }

        bool gamePaused = _settings.AutoGameMode && (_gameFront || _gameMode);
        _wakeService.IsMuted = _pttListening || _voiceRec.IsRecording || _recording.IsRecording || gamePaused;
        if (!_wakeService.IsRunning)
            _wakeService.Start(out _);
    }

    private void OnWakeUtteranceCaptured(float[] samples)
    {
        if (!_settings.TinyAsrEnabled || !_settings.TinyAsrWakeWordEnabled || _pttListening || _pttBusy || _voiceRec.IsRecording || _recording.IsRecording)
            return;
        if (Interlocked.Exchange(ref _wakeBusy, 1) != 0) return;

        string model = _settings.TinyAsrModelPath;
        string vad = _settings.TinyAsrVadPath;
        string dll = _settings.TinyAsrDllPath;
        string lang = _settings.TinyAsrLanguage;
        string wakeWord = _settings.TinyAsrWakeWord;
        IntPtr targetWindow = Native.GetForegroundWindow();

        _ = Task.Run(async () =>
        {
            try
            {
                // Skip heavy DPDFNet ONNX denoising on background wake-word triggers to keep idle CPU & RAM low.
                // DPDFNet still runs on explicit Push-to-Talk and Voice Recorder files.
                _lastTinyAsrUseUtc = DateTime.UtcNow;
                var (text, _) = await _tinyAsr.TranscribePcmAsync(samples, model, vad, dll, lang);
                if (string.IsNullOrWhiteSpace(text)) return;

                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (DateTime.UtcNow <= _wakeFollowUpUntil)
                    {
                        _wakeFollowUpUntil = DateTime.MinValue;
                        EndAudioDuck();
                        ExecuteVoiceCommand(text, targetWindow);
                        return;
                    }

                    var (matched, remainder) = VoiceCommandParser.ExtractAfterWakeWord(text, wakeWord);
                    if (!matched) return;

                    if (remainder.Length > 0)
                    {
                        Log.Write($"wake: '{text}' -> '{remainder}'");
                        ExecuteVoiceCommand(remainder, targetWindow);
                    }
                    else
                    {
                        _wakeFollowUpUntil = DateTime.UtcNow.AddSeconds(5);
                        BeginAudioDuck(TimeSpan.FromSeconds(5.5));
                        System.Media.SystemSounds.Asterisk.Play();
                        ShowKeyPill("\uE720", L.T("Слушаю…"), wakeWord, Color.FromRgb(0x30, 0xD1, 0x58), kind: "tinyasr");
                    }
                });
            }
            finally
            {
                Interlocked.Exchange(ref _wakeBusy, 0);
            }
        });
    }

    private bool RegisterTinyAsrHotkey()
    {
        if (_hwnd == IntPtr.Zero) return true;
        Native.UnregisterHotKey(_hwnd, TinyAsrHotkeyId);
        _pttActiveVk = 0;

        if (!_settings.TinyAsrEnabled || Settings.Safe)
        {
            RecordHotkey("tinyasr", "Голосовой ввод (Push-to-Talk)", "", HotkeyStatus.Off);
            return true;
        }

        var hk = TinyAsrHotkeys.FirstOrDefault(h => h.Name == _settings.TinyAsrHotkey);
        if (hk.Name == null)
        {
            RecordHotkey("tinyasr", "Голосовой ввод (Push-to-Talk)", "", HotkeyStatus.Off);
            return true;
        }

        bool ok = Native.RegisterHotKey(_hwnd, TinyAsrHotkeyId, hk.Mods | Native.MOD_NOREPEAT, hk.Vk);
        if (ok) _pttActiveVk = hk.Vk;
        else Log.Write($"tinyasr hotkey {hk.Name} is taken by another program");
        RecordHotkey("tinyasr", "Голосовой ввод (Push-to-Talk)", hk.Name, ok ? HotkeyStatus.Ok : HotkeyStatus.Conflict);
        return ok;
    }

    private void OnTinyAsrHotkey()
    {
        if (!_settings.TinyAsrEnabled || Settings.Safe || _pttBusy) return;

        if (_pttListening)
        {
            StopPttCapture(transcribe: true);
            return;
        }

        var status = TinyAsrService.CheckStatus(_settings.TinyAsrModelPath, _settings.TinyAsrVadPath, _settings.TinyAsrDllPath);
        if (!status.Ready)
        {
            ShowToast("\uE783", L.T("TinyASR не настроен"), status.Message, () => OpenTab(TabSettings), ms: 4500);
            return;
        }

        if (_voiceRec.IsRecording || _recording.IsRecording)
        {
            ShowToast("\uE783", L.T("Микрофон занят"), L.T("Сначала остановите текущую запись"));
            return;
        }

        StartPttCapture();
    }

    private void StartPttCapture()
    {
        _pttTargetWindow = Native.GetForegroundWindow();
        _wakeService.IsMuted = true;
        BeginAudioDuck();
        try
        {
            lock (_pttSync)
            {
                _pttBuffer = new MemoryStream(TinyAsrService.TargetSampleRate * 2 * 6);
                _pttWaveIn = new WaveIn
                {
                    WaveFormat = new WaveFormat(TinyAsrService.TargetSampleRate, 16, 1),
                    BufferMilliseconds = 60,
                };
                _pttWaveIn.DataAvailable += (_, e) =>
                {
                    lock (_pttSync)
                    {
                        if (_pttBuffer == null || _pttBuffer.Length >= TinyAsrService.TargetSampleRate * 2 * TinyAsrMaxSeconds)
                            return;
                        _pttBuffer.Write(e.Buffer, 0, e.BytesRecorded);
                    }
                };
                _pttWaveIn.StartRecording();
                _pttStartedAt = DateTime.UtcNow;
                _pttListening = true;
            }

            _pttReleasePoll ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            _pttReleasePoll.Tick -= OnPttReleaseTick;
            _pttReleasePoll.Tick += OnPttReleaseTick;
            _pttReleasePoll.Start();

            ShowKeyPill("\uE720", L.T("Слушаю…"), _settings.TinyAsrHotkey, Color.FromRgb(0xFF, 0x45, 0x3A), kind: "tinyasr");
        }
        catch (Exception ex)
        {
            Log.Write("tinyasr ptt start: " + ex.Message);
            StopPttCapture(transcribe: false);
            ShowToast("\uE783", L.T("Не удалось включить микрофон"), ex.Message);
        }
    }

    private void OnPttReleaseTick(object? sender, EventArgs e)
    {
        if (!_pttListening)
        {
            _pttReleasePoll?.Stop();
            return;
        }

        var elapsed = DateTime.UtcNow - _pttStartedAt;
        if (elapsed.TotalSeconds >= TinyAsrMaxSeconds)
        {
            StopPttCapture(transcribe: true);
            return;
        }

        // True Push-to-Talk: if the user held the hotkey past 350 ms, releasing it finishes recording.
        if (elapsed.TotalMilliseconds >= 350 && _pttActiveVk != 0 && (GetAsyncKeyState((int)_pttActiveVk) & 0x8000) == 0)
            StopPttCapture(transcribe: true);
    }

    private void StopPttCapture(bool transcribe)
    {
        _pttReleasePoll?.Stop();
        byte[]? pcmBytes = null;
        lock (_pttSync)
        {
            _pttListening = false;
            try { _pttWaveIn?.StopRecording(); } catch { }
            try { _pttWaveIn?.Dispose(); } catch { }
            _pttWaveIn = null;

            if (transcribe && _pttBuffer != null)
                pcmBytes = _pttBuffer.ToArray();

            _pttBuffer?.Dispose();
            _pttBuffer = null;
        }

        HideKeyPill();
        EndAudioDuck();
        SyncWakeService();
        if (!transcribe || pcmBytes == null || pcmBytes.Length == 0) return;

        _pttBusy = true;
        ShowKeyPill("\uE895", L.T("Распознаю…"), null, Color.FromRgb(0x0A, 0x84, 0xFF), kind: "tinyasr");
        var samples = TinyAsrService.Pcm16ToFloat(pcmBytes);
        string model = _settings.TinyAsrModelPath;
        string vad = _settings.TinyAsrVadPath;
        string dll = _settings.TinyAsrDllPath;
        string lang = _settings.TinyAsrLanguage;
        bool useDenoiser = _settings.TinyAsrDenoiseEnabled;
        string denoiserPath = _settings.TinyAsrDenoiserModelPath;
        IntPtr targetWindow = _pttTargetWindow;

        _ = Task.Run(async () =>
        {
            if (useDenoiser)
            {
                _lastDenoiserUseUtc = DateTime.UtcNow;
                var (clean, dErr) = _denoiser.Enhance(samples, denoiserPath);
                if (dErr != null) Log.Write("dpdfnet ptt: " + dErr);
                samples = clean;
            }
            _lastTinyAsrUseUtc = DateTime.UtcNow;
            var (text, err) = await _tinyAsr.TranscribePcmAsync(samples, model, vad, dll, lang);
            _ = Dispatcher.BeginInvoke(() =>
            {
                _pttBusy = false;
                HideKeyPill();
                if (!string.IsNullOrWhiteSpace(text))
                    ExecuteVoiceCommand(text, targetWindow);
                else if (!string.IsNullOrWhiteSpace(err))
                    ShowToast("\uE720", L.T("TinyASR"), err, ms: 3000);
            });
        });
    }

    private void ExecuteVoiceCommand(string transcript, IntPtr targetWindow = default)
    {
        var custom = VoiceCommandParser.MatchCustomCommand(transcript, _settings.CustomVoiceCommands);
        if (custom != null)
        {
            Log.Write($"tinyasr custom: '{transcript}' -> {custom.Action}:{custom.Target}");
            _ = ExecuteCustomVoiceCommandAsync(custom);
            return;
        }

        var cmd = VoiceCommandParser.Parse(transcript);
        Log.Write($"tinyasr: '{transcript}' -> {cmd.Kind}");
        switch (cmd.Kind)
        {
            case VoiceCommandParser.CommandKind.MediaPause:
            case VoiceCommandParser.CommandKind.MediaPlay:
            case VoiceCommandParser.CommandKind.MediaToggle:
                _ = _media.TogglePlayPause();
                ShowToast("\uE768", L.T("Музыка"), cmd.RawText, ms: 2000);
                break;
            case VoiceCommandParser.CommandKind.MediaNext:
                _ = _media.Next();
                ShowToast("\uE893", L.T("Следующий трек"), null, ms: 1800);
                break;
            case VoiceCommandParser.CommandKind.MediaPrev:
                _ = _media.Previous();
                ShowToast("\uE892", L.T("Предыдущий трек"), null, ms: 1800);
                break;
            case VoiceCommandParser.CommandKind.MediaLike:
                LocalLike_Click(this, new RoutedEventArgs());
                break;
            case VoiceCommandParser.CommandKind.VolumeUp:
                AdjustSystemVolume(0.08f);
                break;
            case VoiceCommandParser.CommandKind.VolumeDown:
                AdjustSystemVolume(-0.08f);
                break;
            case VoiceCommandParser.CommandKind.MuteSound:
                if (_audio.SoundMuted != true) ToggleSoundMute();
                break;
            case VoiceCommandParser.CommandKind.UnmuteSound:
                if (_audio.SoundMuted == true) ToggleSoundMute();
                break;
            case VoiceCommandParser.CommandKind.MuteMic:
                if (_audio.MicMuted != true) ToggleMicMute();
                break;
            case VoiceCommandParser.CommandKind.UnmuteMic:
                if (_audio.MicMuted == true) ToggleMicMute();
                break;
            case VoiceCommandParser.CommandKind.TimerStart when cmd.Duration is { } dur:
                _timer.SetKind(TimerKind.Timer);
                _timer.SetDuration(dur);
                _timer.Start();
                UpdateLive();
                ShowToast("\uE823", L.T("Таймер запущен"), _timer.Display, () => OpenTab(TabTimer), ms: 2800);
                break;
            case VoiceCommandParser.CommandKind.TimerStop:
                _timer.Reset();
                UpdateLive();
                ShowToast("\uE823", L.T("Таймер остановлен"), null, ms: 2000);
                break;
            case VoiceCommandParser.CommandKind.TimerPause:
                if (_timer.Running) _timer.Pause();
                UpdateLive();
                ShowToast("\uE823", L.T("Таймер на паузе"), _timer.Display, ms: 2000);
                break;
            case VoiceCommandParser.CommandKind.TimerResume:
                if (_timer.Active && !_timer.Running) _timer.Start();
                UpdateLive();
                ShowToast("\uE823", L.T("Таймер продолжен"), _timer.Display, ms: 2000);
                break;
            case VoiceCommandParser.CommandKind.AddNote when !string.IsNullOrWhiteSpace(cmd.Argument):
                NotesStore.Notes.Insert(0, new Note { Text = cmd.Argument });
                NotesStore.Save();
                if (TabNotes.IsChecked == true) RenderNotes();
                ShowToast("\uE70B", L.T("Заметка сохранена"), Shorten(cmd.Argument, 48), () => OpenTab(TabNotes), ms: 3500);
                break;
            case VoiceCommandParser.CommandKind.TakeScreenshot:
                _ = RunAction("region");
                break;
            case VoiceCommandParser.CommandKind.OcrScreen:
                _ = RunAction("ocr");
                break;
            case VoiceCommandParser.CommandKind.PickColor:
                _ = RunAction("color");
                break;
            case VoiceCommandParser.CommandKind.ScanQr:
                _ = RunAction("qr");
                break;
            case VoiceCommandParser.CommandKind.StartVoiceRecorder:
                ToggleVoiceRecording();
                break;
            case VoiceCommandParser.CommandKind.ToggleCleanDesktop:
                SetCleanDesktop(!_settings.CleanDesktop);
                break;
            case VoiceCommandParser.CommandKind.ToggleTheme:
                ToggleTheme();
                break;
            case VoiceCommandParser.CommandKind.ToggleCaffeine:
                if (_caffeine.Active) _caffeine.Stop();
                else _caffeine.Start(_settings.CaffeineDefaultMinutes);
                UpdateLive();
                ShowToast("\uEC32", L.T("Режим кофеина"), _caffeine.Active ? L.T("вкл.") : L.T("выкл."), ms: 2000);
                break;
            case VoiceCommandParser.CommandKind.ToggleKeyboardLock:
                if (_keyboardLock.IsLocked) _keyboardLock.Unlock();
                else _keyboardLock.Lock();
                break;
            case VoiceCommandParser.CommandKind.HideIsland:
                ToggleHidden();
                break;
            case VoiceCommandParser.CommandKind.OpenWindowsApp when cmd.Argument is { } winKey:
                LaunchWindowsApp(winKey);
                break;
            case VoiceCommandParser.CommandKind.OpenFolder when cmd.Argument is { } folderKey:
                OpenKnownFolder(folderKey);
                break;
            case VoiceCommandParser.CommandKind.LockPc:
                LockWorkStation();
                break;
            case VoiceCommandParser.CommandKind.ShowDesktop:
                keybd_event(0x5B, 0, 0, UIntPtr.Zero); // LWin down
                keybd_event(0x44, 0, 0, UIntPtr.Zero); // D down
                keybd_event(0x44, 0, 2, UIntPtr.Zero); // D up
                keybd_event(0x5B, 0, 2, UIntPtr.Zero); // LWin up
                break;
            case VoiceCommandParser.CommandKind.OpenEmbeddedMusic when cmd.Argument is { } musicId:
                PickMusicSource(musicId);
                OpenTab(TabMusic);
                ShowToast("\uE8D6", L.T("Открываю"), MusicPlayers.ById(musicId).ToString(), ms: 2200);
                break;
            case VoiceCommandParser.CommandKind.SearchWeb when !string.IsNullOrWhiteSpace(cmd.Argument):
                OpenBrowserSearch(cmd.Argument);
                break;
            case VoiceCommandParser.CommandKind.OpenTab when cmd.Argument is { } key:
                OpenTab(key switch
                {
                    "music" => TabMusic,
                    "weather" => TabWeather,
                    "calendar" => TabCalendar,
                    "timer" => TabTimer,
                    "clip" => TabClip,
                    "notes" => TabNotes,
                    "system" => TabSystem,
                    "voice" => TabVoice,
                    "settings" => TabSettings,
                    "activity" => TabActivity,
                    _ => TabHome,
                });
                break;
            case VoiceCommandParser.CommandKind.LaunchApp when !string.IsNullOrWhiteSpace(cmd.Argument):
                _ = LaunchAnyAppOrSiteAsync(cmd.Argument, cmd.RawText);
                break;
            case VoiceCommandParser.CommandKind.Dictation when !string.IsNullOrWhiteSpace(cmd.RawText):
                _ = HandleDictationAsync(cmd.RawText, targetWindow);
                break;
        }
    }

    private async Task HandleDictationAsync(string text, IntPtr targetWindow)
    {
        if (_settings.TinyAsrAutoPaste && await TryAutoPasteDictationAsync(text, targetWindow))
        {
            ShowToast("\uE77F", L.T("Вставлено"), Shorten(text, 64), ms: 3000);
            return;
        }

        if (_settings.TinyAsrCopyFallback)
        {
            try { Clipboard.SetText(text); } catch { }
            ShowToast("\uE8C8", L.T("Скопировано"), Shorten(text, 64), ms: 3800);
        }
        else
        {
            ShowToast("\uE720", L.T("Распознано"), Shorten(text, 64), ms: 3800);
        }
    }

    private static async Task<bool?> IsEditableFocusViaUiaAsync()
    {
        var task = Task.Run<bool?>(() =>
        {
            try
            {
                var el = AutomationElement.FocusedElement;
                if (el == null) return null;
                var cur = el.Current;
                if (!cur.IsEnabled) return false;
                if (cur.IsPassword) return false;
                if (el.TryGetCurrentPattern(ValuePattern.Pattern, out var vpObj) && vpObj is ValuePattern vp)
                    return !vp.Current.IsReadOnly;
                var ct = cur.ControlType;
                if (ct == ControlType.Edit || ct == ControlType.Document || ct == ControlType.ComboBox)
                    return true;
                if (el.TryGetCurrentPattern(TextPattern.Pattern, out _))
                    return cur.IsKeyboardFocusable;
                return false;
            }
            catch
            {
                return null;
            }
        });
        return await Task.WhenAny(task, Task.Delay(220)) == task ? await task : null;
    }

    private async Task<bool> TryAutoPasteDictationAsync(string text, IntPtr targetWindow)
    {
        try
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == _hwnd || OwnsWindow(fg)) return false;
            if (targetWindow != IntPtr.Zero && fg != targetWindow) return false;
            if (Native.IsForegroundWindowBlockedByUipi())
            {
                Log.Write("tinyasr autopaste: skipped (UIPI)");
                return false;
            }

            bool? uiaEditable = await IsEditableFocusViaUiaAsync();
            bool editable = uiaEditable ?? Native.HasWin32CaretOrEdit(fg);
            if (!editable) return false;

            // Wait briefly for held PTT modifier/hotkey keys to be released so SendInput doesn't turn into shortcuts.
            uint pttVk = _pttActiveVk;
            for (int i = 0; i < 40; i++)
            {
                bool modHeld = Native.KeyDown(0x10) || Native.KeyDown(0x11) || Native.KeyDown(0x12)
                               || Native.KeyDown(0x5B) || Native.KeyDown(0x5C)
                               || (pttVk != 0 && Native.KeyDown((int)pttVk));
                if (!modHeld) break;
                await Task.Delay(15);
            }

            if (Native.GetForegroundWindow() != fg) return false;
            return await Task.Run(() => Native.SendUnicodeText(text));
        }
        catch (Exception ex)
        {
            Log.Write("tinyasr autopaste: " + ex.Message);
            return false;
        }
    }

    private void LaunchWindowsApp(string key)
    {
        var (exe, label) = key switch
        {
            "calc" => ("calc.exe", "Калькулятор"),
            "notepad" => ("notepad.exe", "Блокнот"),
            "explorer" => ("explorer.exe", "Проводник"),
            "taskmgr" => ("taskmgr.exe", "Диспетчер задач"),
            "terminal" => ("wt.exe", "Терминал"),
            "powershell" => ("powershell.exe", "PowerShell"),
            "cmd" => ("cmd.exe", "CMD"),
            "ms-settings" => ("ms-settings:", "Параметры Windows"),
            "mspaint" => ("mspaint.exe", "Paint"),
            "snipping" => ("SnippingTool.exe", "Ножницы"),
            "control" => ("control.exe", "Панель управления"),
            "devmgmt" => ("devmgmt.msc", "Диспетчер устройств"),
            _ => ("", ""),
        };
        if (exe.Length == 0) return;
        try
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            ShowToast("\uE756", L.T("Открываю"), label, ms: 2200);
        }
        catch (Exception ex)
        {
            if (key == "terminal")
            {
                try { Process.Start(new ProcessStartInfo("powershell.exe") { UseShellExecute = true }); return; }
                catch { }
            }
            ShowToast("\uE783", L.T("Не удалось открыть"), ex.Message);
        }
    }

    private void OpenKnownFolder(string key)
    {
        string path = key switch
        {
            "downloads" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            "documents" => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "pictures" => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            "videos" => Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            "music_folder" => Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            _ => "",
        };
        if (path.Length == 0 || !Directory.Exists(path)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
            ShowToast("\uE8B7", L.T("Открываю папку"), Path.GetFileName(path), ms: 2200);
        }
        catch (Exception ex) { ShowToast("\uE783", L.T("Не удалось открыть"), ex.Message); }
    }

    private void OpenBrowserSearch(string query)
    {
        string url = "https://www.google.com/search?q=" + Uri.EscapeDataString(query.Trim());
        if (SafeShell.OpenUrl(url))
            ShowToast("\uE721", L.T("Поиск в браузере"), Shorten(query, 48), ms: 2400);
        else
            ShowToast("\uE783", L.T("Не удалось открыть"), query);
    }

    private async Task ExecuteCustomVoiceCommandAsync(CustomVoiceCommand cmd)
    {
        string target = cmd.Target.Trim();
        if (target.StartsWith("steam://", StringComparison.OrdinalIgnoreCase))
        {
            if (VoiceCommandParser.IsSafeSteamUrl(target))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                    ShowToast("\uE7FC", L.T("Запускаю Steam"), cmd.Phrase, ms: 2400);
                }
                catch (Exception ex) { ShowToast("\uE783", L.T("Не удалось открыть"), ex.Message); }
            }
            else
            {
                ShowToast("\uE783", L.T("Некорректная ссылка Steam"), target);
            }
            return;
        }

        switch ((cmd.Action ?? "app").ToLowerInvariant())
        {
            case "url":
                {
                    string url = target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                                 target.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                        ? target
                        : "https://" + target;
                    if (SafeShell.OpenUrl(url))
                        ShowToast("\uE774", L.T("Открываю"), cmd.Phrase, ms: 2200);
                    else
                        ShowToast("\uE783", L.T("Не удалось открыть"), target);
                    return;
                }
            case "search":
                OpenBrowserSearch(target);
                return;
            default:
                {
                    if (File.Exists(target) || Directory.Exists(target))
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                            ShowToast("\uE756", L.T("Открываю"), cmd.Phrase, ms: 2400);
                            return;
                        }
                        catch (Exception ex)
                        {
                            ShowToast("\uE783", L.T("Не удалось открыть"), ex.Message);
                            return;
                        }
                    }
                    await LaunchAnyAppOrSiteAsync(target, "открой " + target);
                    return;
                }
        }
    }

    private static string? FindKnownUserAppExecutable(string key)
    {
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        if (key.Equals("aimp", StringComparison.OrdinalIgnoreCase))
            return MusicPlayers.FindAimpExecutable();

        string[] candidates = key.ToLowerInvariant() switch
        {
            "ayugram" =>
            [
                Path.Combine(local, "Programs", "AyuGram", "AyuGram.exe"),
                Path.Combine(local, "Programs", "AyuGram Desktop", "AyuGram.exe"),
                Path.Combine(roaming, "AyuGram", "AyuGram.exe"),
                Path.Combine(local, "AyuGram Desktop", "AyuGram.exe"),
                Path.Combine(pf, "AyuGram", "AyuGram.exe"),
                Path.Combine(pf, "AyuGram Desktop", "AyuGram.exe"),
            ],
            "sublime" or "sublime text" =>
            [
                Path.Combine(pf, "Sublime Text", "sublime_text.exe"),
                Path.Combine(pf, "Sublime Text 3", "sublime_text.exe"),
                Path.Combine(pf86, "Sublime Text", "sublime_text.exe"),
                Path.Combine(pf86, "Sublime Text 3", "sublime_text.exe"),
                Path.Combine(local, "Programs", "Sublime Text", "sublime_text.exe"),
            ],
            _ => [],
        };

        foreach (var c in candidates)
            if (!string.IsNullOrWhiteSpace(c) && File.Exists(c)) return c;

        if (key.Equals("sublime", StringComparison.OrdinalIgnoreCase) || key.Equals("sublime text", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var reg = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\sublime_text.exe");
                if (reg?.GetValue(null) is string rp && File.Exists(rp.Trim('"')))
                    return rp.Trim('"');
            }
            catch { }
        }
        return null;
    }

    private async Task LaunchAnyAppOrSiteAsync(string targetQuery, string rawTranscript)
    {
        try
        {
            await _apps.EnsureLoadedAsync();
            var match = _apps.Search(targetQuery, 5).FirstOrDefault();
            if (match != null)
            {
                var info = AppIndex.IsStoreApp(match.Path)
                    ? new ProcessStartInfo("explorer.exe", "\"" + match.Path + "\"") { UseShellExecute = true }
                    : new ProcessStartInfo(match.Path) { UseShellExecute = true };
                Process.Start(info);
                ShowToast("\uE756", L.T("Открываю"), match.Name, ms: 2400);
                return;
            }
        }
        catch (Exception ex) { Log.Write("tinyasr app launch: " + ex.Message); }

        if (targetQuery.Equals("steam", StringComparison.OrdinalIgnoreCase) && TryOpenSteamProtocol())
        {
            ShowToast("\uE756", L.T("Открываю"), "Steam", ms: 2400);
            return;
        }

        string? knownExe = FindKnownUserAppExecutable(targetQuery);
        if (knownExe != null)
        {
            try
            {
                Process.Start(new ProcessStartInfo(knownExe) { UseShellExecute = true });
                ShowToast("\uE756", L.T("Открываю"), Path.GetFileNameWithoutExtension(knownExe), ms: 2400);
                return;
            }
            catch (Exception ex) { Log.Write("tinyasr known exe: " + ex.Message); }
        }

        // Fall back only to explicit known sites / real web URLs (never turn a bare word into https://word/).
        if (MatchVoiceLaunchCommand(rawTranscript) is { } voiceTarget)
        {
            _ = LaunchVoiceTargetAsync(voiceTarget);
            ShowToast("\uE720", L.T("Открываю"), targetQuery, ms: 2400);
            return;
        }

        string q = targetQuery;
        ShowToast("\uE783", L.T("Приложение не найдено"),
            L.F("{0} · нажмите, чтобы найти в браузере", q),
            () => OpenBrowserSearch(q), ms: 4500);
    }

    private void DenoiseVoiceFile(string wavPath)
    {
        var st = DpdfNetDenoiserService.CheckStatus(_settings.TinyAsrDenoiserModelPath);
        if (!st.Ready)
        {
            ShowToast("\uE783", L.T("DPDFNet не настроен"), st.Message, () => OpenTab(TabSettings), ms: 4000);
            return;
        }

        string denoiserPath = _settings.TinyAsrDenoiserModelPath;
        string cleanName = Path.GetFileNameWithoutExtension(wavPath) + " (чистый).wav";
        string outPath = Path.Combine(Path.GetDirectoryName(wavPath)!, cleanName);
        ShowToast("\uE945", L.T("Очищаю голос (DPDFNet)…"), Path.GetFileName(wavPath), ms: 2800);

        _ = Task.Run(() =>
        {
            try
            {
                _lastDenoiserUseUtc = DateTime.UtcNow;
                var pcm = TinyAsrService.ReadWavAs16kMono(wavPath);
                var (clean, err) = _denoiser.Enhance(pcm, denoiserPath);
                if (err != null)
                {
                    _ = Dispatcher.BeginInvoke(() => ShowToast("\uE783", L.T("Не удалось очистить"), err));
                    return;
                }
                TinyAsrService.WriteWav16kMono(outPath, clean);
                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (TabVoice.IsChecked == true) RenderVoicePage();
                    ShowToast("\uE945", L.T("Чистая запись готова"), cleanName,
                        () => PlayOwn(() => _player.PlayFiles([outPath], 0)),
                        (Brush)FindResource("Accent"), ms: 6000, keep: true);
                });
            }
            catch (Exception ex)
            {
                _ = Dispatcher.BeginInvoke(() => ShowToast("\uE783", L.T("Не удалось очистить"), ex.Message));
            }
        });
    }

    private void AdjustSystemVolume(float delta)
    {
        try
        {
            var cur = _audio.GetVolume("");
            float next = Math.Clamp(cur.Volume + delta, 0f, 1f);
            _audio.SetVolume("", next);
        }
        catch (Exception ex) { Log.Write("tinyasr volume: " + ex.Message); }
    }

    private void TranscribeVoiceFile(string wavPath)
    {
        var status = TinyAsrService.CheckStatus(_settings.TinyAsrModelPath, _settings.TinyAsrVadPath, _settings.TinyAsrDllPath);
        if (!status.Ready)
        {
            ShowToast("\uE783", L.T("TinyASR не настроен"), status.Message, () => OpenTab(TabSettings), ms: 4500);
            return;
        }

        ShowToast("\uE895", L.T("Расшифровываю запись…"), Path.GetFileName(wavPath), ms: 3000);
        string model = _settings.TinyAsrModelPath;
        string vad = _settings.TinyAsrVadPath;
        string dll = _settings.TinyAsrDllPath;
        string lang = _settings.TinyAsrLanguage;
        bool useDenoiser = _settings.TinyAsrDenoiseEnabled;
        string denoiserPath = _settings.TinyAsrDenoiserModelPath;

        _ = Task.Run(async () =>
        {
            (string? Text, string? Error) res;
            if (useDenoiser)
            {
                try
                {
                    var pcm = TinyAsrService.ReadWavAs16kMono(wavPath);
                    var (clean, dErr) = _denoiser.Enhance(pcm, denoiserPath);
                    if (dErr != null) Log.Write("dpdfnet wav: " + dErr);
                    res = await _tinyAsr.TranscribePcmAsync(clean, model, vad, dll, lang);
                }
                catch (Exception ex) { res = (null, ex.Message); }
            }
            else
            {
                res = await _tinyAsr.TranscribeWavFileAsync(wavPath, model, vad, dll, lang);
            }
            var (text, err) = res;
            _ = Dispatcher.BeginInvoke(() =>
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    try { Clipboard.SetText(text); } catch { }
                    try { File.WriteAllText(Path.ChangeExtension(wavPath, ".txt"), text); } catch { }
                    ShowToast("\uE8C8", L.T("Расшифровка скопирована"), Shorten(text, 72), ms: 6000, keep: true);
                }
                else
                {
                    ShowToast("\uE783", L.T("Не удалось расшифровать"), err ?? "");
                }
            });
        });
    }

    // ------------------------------------------------------------------ settings UI

    private void MaybeUnloadIdleVoiceModels()
    {
        if (_pttListening || _pttBusy || _wakeBusy != 0) return;
        var now = DateTime.UtcNow;
        bool freed = false;
        if (_denoiser.IsLoaded && _lastDenoiserUseUtc != default && (now - _lastDenoiserUseUtc).TotalMinutes >= 2)
        {
            _denoiser.Unload();
            freed = true;
            Log.Write("dpdfnet: unloaded idle model to save RAM");
        }
        if (_tinyAsr.IsLoaded && _lastTinyAsrUseUtc != default && (now - _lastTinyAsrUseUtc).TotalMinutes >= 5)
        {
            _tinyAsr.Unload();
            freed = true;
            Log.Write("tinyasr: unloaded idle model to save RAM");
        }
        if (freed) Native.TrimWorkingSet(collectGc: true);
    }

    private void InitTinyAsrSettingsUi()
    {
        if (TinyAsrLangBox == null || TinyAsrHotkeyBox == null) return;
        if (!_tinyAsrUiInitialized)
        {
            _tinyAsrUiInitialized = true;
            TinyAsrLangBox.Items.Clear();
            foreach (var lang in new[] { "ru", "en", "uk" }) TinyAsrLangBox.Items.Add(lang);
            TinyAsrHotkeyBox.Items.Clear();
            foreach (var h in TinyAsrHotkeys) TinyAsrHotkeyBox.Items.Add(h.Name);
            TinyAsrHotkeyBox.Items.Add(L.T("Выключено"));
            CustomVoiceActionBox.Items.Clear();
            CustomVoiceActionBox.Items.Add(L.T("Приложение"));
            CustomVoiceActionBox.Items.Add(L.T("Сайт / Steam URL"));
            CustomVoiceActionBox.Items.Add(L.T("Поиск в браузере"));
            CustomVoiceActionBox.SelectedIndex = 0;
        }

        TinyAsrEnabledSwitch.IsChecked = _settings.TinyAsrEnabled;
        TinyAsrAutoPasteSwitch.IsChecked = _settings.TinyAsrAutoPaste;
        TinyAsrCopyFallbackSwitch.IsChecked = _settings.TinyAsrCopyFallback;
        TinyAsrDenoiseSwitch.IsChecked = _settings.TinyAsrDenoiseEnabled;
        TinyAsrWakeSwitch.IsChecked = _settings.TinyAsrWakeWordEnabled;
        TinyAsrDuckSwitch.IsChecked = _settings.TinyAsrDuckAudio;
        if (TinyAsrWakeBox.Text != _settings.TinyAsrWakeWord && !TinyAsrWakeBox.IsKeyboardFocusWithin)
            TinyAsrWakeBox.Text = _settings.TinyAsrWakeWord;
        TinyAsrLangBox.SelectedItem = TinyAsrService.NormalizeLanguage(_settings.TinyAsrLanguage);
        int hkIdx = Array.FindIndex(TinyAsrHotkeys, h => h.Name == _settings.TinyAsrHotkey);
        TinyAsrHotkeyBox.SelectedIndex = hkIdx >= 0 ? hkIdx : TinyAsrHotkeys.Length;
        RefreshTinyAsrStatus();
        RenderCustomVoiceCommands();
    }

    private void RenderCustomVoiceCommands()
    {
        if (CustomVoiceList == null) return;
        CustomVoiceList.Children.Clear();
        if (_settings.CustomVoiceCommands.Count == 0)
        {
            CustomVoiceList.Children.Add(new TextBlock
            {
                Text = L.T("Нет своих команд — добавьте фразу и действие ниже."),
                Style = (Style)FindResource("Muted"),
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 0, 6),
                TextWrapping = TextWrapping.Wrap,
            });
            return;
        }

        foreach (var cmd in _settings.CustomVoiceCommands.ToList())
        {
            bool editing = ReferenceEquals(cmd, _editingCustomVoice);
            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(9, 5, 6, 5),
                Margin = new Thickness(0, 0, 0, 4),
                BorderThickness = new Thickness(1),
            };
            if (editing)
            {
                card.Background = new SolidColorBrush(Color.FromArgb(0x22, 0x0A, 0x84, 0xFF));
                card.SetResourceReference(Border.BorderBrushProperty, "AccentBlue");
            }
            else
            {
                card.SetResourceReference(Border.BackgroundProperty, "ChipBg");
                card.SetResourceReference(Border.BorderBrushProperty, "TileStroke");
            }

            var row = new DockPanel();
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(actions, Dock.Right);

            var editBtn = new Button
            {
                Style = (Style)FindResource("IconButton"),
                Content = "\uE70F",
                Width = 26,
                Height = 26,
                FontSize = 11,
                ToolTip = L.T("Редактировать"),
            };
            editBtn.Click += (_, _) => StartEditCustomVoice(cmd);

            var delBtn = new Button
            {
                Style = (Style)FindResource("IconButton"),
                Content = "\uE74D",
                Width = 26,
                Height = 26,
                FontSize = 11,
                Margin = new Thickness(4, 0, 0, 0),
                ToolTip = L.T("Удалить"),
            };
            delBtn.Click += (_, _) =>
            {
                _settings.CustomVoiceCommands.Remove(cmd);
                _settings.Save();
                if (ReferenceEquals(cmd, _editingCustomVoice))
                    ResetCustomVoiceEditor();
                else
                    RenderCustomVoiceCommands();
            };
            actions.Children.Add(editBtn);
            actions.Children.Add(delBtn);
            row.Children.Add(actions);

            string badge = cmd.Action switch
            {
                "url" => L.T("URL"),
                "search" => L.T("Поиск"),
                _ => L.T("Приложение"),
            };
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            info.Children.Add(new TextBlock { Text = $"{cmd.Phrase}  ·  {badge}", FontSize = 12, FontWeight = editing ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis });
            info.Children.Add(new TextBlock { Text = cmd.Target, Style = (Style)FindResource("Muted"), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis });
            row.Children.Add(info);
            card.Child = row;
            CustomVoiceList.Children.Add(card);
        }
    }

    private void StartEditCustomVoice(CustomVoiceCommand cmd)
    {
        _editingCustomVoice = cmd;
        CustomVoicePhraseBox.Text = cmd.Phrase;
        CustomVoiceActionBox.SelectedIndex = cmd.Action switch
        {
            "url" => 1,
            "search" => 2,
            _ => 0,
        };
        CustomVoiceTargetBox.Text = cmd.Target;
        CustomVoiceAddBtn.Content = L.T("Сохранить");
        CustomVoiceAddBtn.Style = (Style)FindResource("AccentPill");
        CustomVoiceCancelBtn.Visibility = Visibility.Visible;
        RenderCustomVoiceCommands();
        CustomVoicePhraseBox.Focus();
        CustomVoicePhraseBox.SelectAll();
    }

    private void ResetCustomVoiceEditor()
    {
        _editingCustomVoice = null;
        CustomVoicePhraseBox.Text = "";
        CustomVoiceTargetBox.Text = "";
        CustomVoiceAddBtn.Content = L.T("Добавить");
        CustomVoiceAddBtn.Style = (Style)FindResource("GhostPill");
        CustomVoiceCancelBtn.Visibility = Visibility.Collapsed;
        RenderCustomVoiceCommands();
    }

    private void CustomVoiceCancel_Click(object sender, RoutedEventArgs e) => ResetCustomVoiceEditor();

    private void CustomVoiceInput_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            CustomVoiceAdd_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == System.Windows.Input.Key.Escape && _editingCustomVoice != null)
        {
            ResetCustomVoiceEditor();
            e.Handled = true;
        }
    }

    private void CustomVoiceAction_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (CustomVoiceBrowseBtn == null || CustomVoiceActionBox == null) return;
        int idx = CustomVoiceActionBox.SelectedIndex;
        CustomVoiceBrowseBtn.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (CustomVoiceSteamBtn != null)
            CustomVoiceSteamBtn.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
        if (CustomVoiceTargetBox != null)
        {
            CustomVoiceTargetBox.ToolTip = idx switch
            {
                1 => L.T("https://… или steam://rungameid/730"),
                2 => L.T("Поисковый запрос для браузера"),
                _ => L.T("Путь к .exe или название программы"),
            };
        }
    }

    private void CustomVoiceSteam_Click(object sender, RoutedEventArgs e)
    {
        var games = SteamDownloadService.ListInstalledGames();
        if (games.Count == 0)
        {
            ShowToast("\uE7FC", L.T("Игры Steam не найдены"), L.T("Введите ссылку вида steam://rungameid/730 вручную"), ms: 3200);
            return;
        }
        var menu = new ContextMenu();
        foreach (var (appId, name) in games.Take(40))
        {
            var item = new MenuItem { Header = $"{name}  ({appId})" };
            item.Click += (_, _) =>
            {
                CustomVoiceTargetBox.Text = $"steam://rungameid/{appId}";
                if (string.IsNullOrWhiteSpace(CustomVoicePhraseBox.Text))
                    CustomVoicePhraseBox.Text = name.ToLowerInvariant();
            };
            menu.Items.Add(item);
        }
        menu.PlacementTarget = sender as UIElement;
        menu.IsOpen = true;
    }

    private void CustomVoiceBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("Выберите приложение или файл"),
            Filter = "Apps & shortcuts (*.exe;*.lnk;*.bat;*.cmd)|*.exe;*.lnk;*.bat;*.cmd|All files (*.*)|*.*",
        };
        if (RunWithModalDialog(() => dlg.ShowDialog() == true))
            CustomVoiceTargetBox.Text = dlg.FileName;
    }

    private void CustomVoiceAdd_Click(object sender, RoutedEventArgs e)
    {
        string phrase = (CustomVoicePhraseBox.Text ?? "").Trim();
        string target = (CustomVoiceTargetBox.Text ?? "").Trim();
        if (phrase.Length == 0 || target.Length == 0)
        {
            ShowToast("\uE783", L.T("Заполните поля"), L.T("Укажите фразу и цель команды"), ms: 2600);
            return;
        }
        string action = CustomVoiceActionBox.SelectedIndex switch
        {
            1 => "url",
            2 => "search",
            _ => "app",
        };
        if (_editingCustomVoice != null && _settings.CustomVoiceCommands.Contains(_editingCustomVoice))
        {
            _editingCustomVoice.Phrase = phrase;
            _editingCustomVoice.Action = action;
            _editingCustomVoice.Target = target;
            _settings.Save();
            ResetCustomVoiceEditor();
            return;
        }
        _settings.CustomVoiceCommands.Add(new CustomVoiceCommand { Phrase = phrase, Action = action, Target = target });
        _settings.Save();
        CustomVoicePhraseBox.Text = "";
        CustomVoiceTargetBox.Text = "";
        RenderCustomVoiceCommands();
    }

    private void RefreshTinyAsrStatus()
    {
        if (TinyAsrStatusText == null) return;
        var st = TinyAsrService.CheckStatus(_settings.TinyAsrModelPath, _settings.TinyAsrVadPath, _settings.TinyAsrDllPath);
        TinyAsrStatusText.Text = st.Message;
        TinyAsrModelLabel.Text = string.IsNullOrWhiteSpace(_settings.TinyAsrModelPath)
            ? L.T("Модель .tzf: не выбрана")
            : L.F("Модель: {0}", Path.GetFileName(_settings.TinyAsrModelPath));
        TinyAsrVadLabel.Text = string.IsNullOrWhiteSpace(_settings.TinyAsrVadPath)
            ? L.T("Silero VAD (.onnx): не выбран")
            : L.F("VAD: {0}", Path.GetFileName(_settings.TinyAsrVadPath));
        TinyAsrDllLabel.Text = string.IsNullOrWhiteSpace(_settings.TinyAsrDllPath)
            ? L.T("tinyasr.dll: автопоиск")
            : L.F("DLL: {0}", Path.GetFileName(_settings.TinyAsrDllPath));
        string? denPath = DpdfNetDenoiserService.ResolveModelPath(_settings.TinyAsrDenoiserModelPath);
        TinyAsrDenoiserLabel.Text = denPath == null
            ? L.T("DPDFNet (.onnx): не выбран")
            : L.F("DPDFNet: {0}", Path.GetFileName(denPath));
    }

    private void TinyAsrSettings_Click(object sender, RoutedEventArgs e)
    {
        _settings.TinyAsrEnabled = TinyAsrEnabledSwitch.IsChecked == true;
        _settings.TinyAsrAutoPaste = TinyAsrAutoPasteSwitch.IsChecked == true;
        _settings.TinyAsrCopyFallback = TinyAsrCopyFallbackSwitch.IsChecked == true;
        _settings.TinyAsrDenoiseEnabled = TinyAsrDenoiseSwitch.IsChecked == true;
        _settings.TinyAsrWakeWordEnabled = TinyAsrWakeSwitch.IsChecked == true;
        _settings.TinyAsrDuckAudio = TinyAsrDuckSwitch.IsChecked == true;
        if (!_settings.TinyAsrDuckAudio) EndAudioDuck();
        if (!_settings.TinyAsrEnabled) _tinyAsr.Unload();
        if (!_settings.TinyAsrDenoiseEnabled || !_settings.TinyAsrEnabled) _denoiser.Unload();
        _settings.Save();
        RegisterTinyAsrHotkey();
        SyncWakeService();
        RefreshTinyAsrStatus();
        if (TabVoice.IsChecked == true) RenderVoicePage();
    }

    private void TinyAsrWakeBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_tinyAsrUiInitialized || TinyAsrWakeBox == null) return;
        string val = TinyAsrWakeBox.Text.Trim();
        _settings.TinyAsrWakeWord = string.IsNullOrEmpty(val) ? "остров" : val;
        _settings.SaveSoon();
    }

    private void TinyAsrCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_tinyAsrUiInitialized) return;
        if (sender == TinyAsrLangBox && TinyAsrLangBox.SelectedItem is string lang)
            _settings.TinyAsrLanguage = lang;
        if (sender == TinyAsrHotkeyBox)
        {
            int idx = TinyAsrHotkeyBox.SelectedIndex;
            _settings.TinyAsrHotkey = idx >= 0 && idx < TinyAsrHotkeys.Length ? TinyAsrHotkeys[idx].Name : "";
            RegisterTinyAsrHotkey();
        }
        _settings.Save();
    }

    private void TinyAsrPickModel_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = L.T("Выберите модель TinyASR (.tzf)"), Filter = "TinyASR (*.tzf)|*.tzf|All files (*.*)|*.*" };
        if (RunWithModalDialog(() => dlg.ShowDialog() == true))
        {
            _settings.TinyAsrModelPath = dlg.FileName;
            _settings.Save();
            RefreshTinyAsrStatus();
        }
    }

    private void TinyAsrPickVad_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = L.T("Выберите silero_vad.onnx"), Filter = "ONNX (*.onnx)|*.onnx|All files (*.*)|*.*" };
        if (RunWithModalDialog(() => dlg.ShowDialog() == true))
        {
            _settings.TinyAsrVadPath = dlg.FileName;
            _settings.Save();
            RefreshTinyAsrStatus();
        }
    }

    private void TinyAsrPickDll_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = L.T("Выберите tinyasr.dll"), Filter = "DLL (*.dll)|*.dll|All files (*.*)|*.*" };
        if (RunWithModalDialog(() => dlg.ShowDialog() == true))
        {
            _settings.TinyAsrDllPath = dlg.FileName;
            _settings.Save();
            RefreshTinyAsrStatus();
        }
    }

    private void TinyAsrPickDenoiser_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = L.T("Выберите модель DPDFNet (.onnx)"), Filter = "ONNX (*.onnx)|*.onnx|All files (*.*)|*.*" };
        if (RunWithModalDialog(() => dlg.ShowDialog() == true))
        {
            _settings.TinyAsrDenoiserModelPath = dlg.FileName;
            _settings.Save();
            RefreshTinyAsrStatus();
        }
    }

    private void TinyAsrDlModel_Click(object sender, RoutedEventArgs e) =>
        SafeShell.OpenUrl("https://huggingface.co/TelegramMessenger/TinyASR/tree/main/models");

    private void TinyAsrDlVad_Click(object sender, RoutedEventArgs e) =>
        SafeShell.OpenUrl("https://github.com/snakers4/silero-vad/tree/master/src/silero_vad/data");

    private void TinyAsrDlDll_Click(object sender, RoutedEventArgs e) =>
        SafeShell.OpenUrl("https://github.com/dkaraush/tinyasr");

    private void TinyAsrDlDenoiser_Click(object sender, RoutedEventArgs e) =>
        SafeShell.OpenUrl("https://huggingface.co/Ceva-IP/DPDFNet/tree/main/onnx");
}
