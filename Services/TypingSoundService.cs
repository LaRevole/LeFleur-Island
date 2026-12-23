using System.IO;
using System.Runtime.InteropServices;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DynamicIsland.Services;

public enum TypingKeyKind { Ignored, Key, Space, Enter, Backspace }

/// <summary>
/// Low-latency keyboard typing sounds: preloaded synthesized or custom mono float buffers mixed on a single
/// persistent <see cref="WaveOut"/> voice mixer driven by a non-blocking <c>WH_KEYBOARD_LL</c> hook.
/// Consumes zero hooks and zero audio devices while disabled.
/// </summary>
public sealed class TypingSoundService : IDisposable
{
    public const int SampleRate = 44100;
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
    private const uint WM_QUIT = 0x12, LLKHF_INJECTED = 0x10, LLKHF_ALTDOWN = 0x20;
    private const int VK_CONTROL = 0x11, VK_LWIN = 0x5B, VK_RWIN = 0x5C;
    private const int MaxCustomSamples = (int)(SampleRate * 1.2);

    public static readonly (string Id, string Name)[] Packs =
    [
        ("mechanical", "Механика"),
        ("typewriter", "Печатная машинка"),
        ("lefleur", "LeFleur"),
        ("larcorp", "LaRCorp"),
        ("custom", "Свои звуки"),
    ];

    public static string CustomSoundsDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DynamicIsland", "key-sounds");

    public sealed record SoundPack(string Id, float[] Key, float[] Space, float[] Enter, float[] Backspace);

    private readonly object _stateLock = new();
    private readonly VoiceMixer _mixer = new(SampleRate);
    private readonly HashSet<uint> _pressedVks = [];
    private readonly Dictionary<string, SoundPack> _packCache = new(StringComparer.OrdinalIgnoreCase);

    private WaveOut? _output;
    private Thread? _hookThread;
    private uint _hookThreadId;
    private Native.HookProc? _proc;
    private ManualResetEventSlim? _ready;
    private SoundPack _pack;
    private string _packId = "mechanical";
    private bool _running;
    private bool _disposed;

    private IntPtr _lastFocusHwnd;
    private bool _lastFocusIsPassword;

    public bool Running { get { lock (_stateLock) return _running; } }
    public float Volume { get; set; } = 0.35f;
    public bool PitchJitter { get; set; } = true;
    public bool MuteInGames { get; set; } = true;
    public bool MuteInCalls { get; set; } = true;
    public bool InGame { get; set; }
    public bool InCall { get; set; }

    public TypingSoundService()
    {
        _pack = GetOrBuildPack("mechanical", null);
    }

    public static TypingKeyKind ClassifyKey(uint vk) => vk switch
    {
        0x20 => TypingKeyKind.Space,
        0x0D => TypingKeyKind.Enter,
        0x08 or 0x2E => TypingKeyKind.Backspace,
        0x09 => TypingKeyKind.Key, // Tab
        >= 0x30 and <= 0x5A => TypingKeyKind.Key, // 0-9, A-Z
        >= 0x60 and <= 0x6F => TypingKeyKind.Key, // Numpad
        >= 0xBA and <= 0xE2 => TypingKeyKind.Key, // OEM punctuation
        _ => TypingKeyKind.Ignored,
    };

    internal static bool ShouldMute(
        bool enabled,
        bool muteInGames, bool inGame,
        bool muteInCalls, bool inCall,
        bool inPasswordField)
    {
        if (!enabled) return true;
        if (muteInGames && inGame) return true;
        if (muteInCalls && inCall) return true;
        if (inPasswordField) return true;
        return false;
    }

    public void SetPack(string? packId, bool forceReloadCustom = false)
    {
        var id = NormalizePackId(packId);
        lock (_stateLock)
        {
            if (id == "custom" && forceReloadCustom) _packCache.Remove("custom");
            _packId = id;
            _pack = GetOrBuildPack(id, null);
        }
    }

    public void Start()
    {
        lock (_stateLock)
        {
            if (_disposed || _running) return;
            EnsureOutputLocked();
            _running = true;
            _ready = new ManualResetEventSlim(false);
            var ready = _ready;
            _hookThread = new Thread(() => HookLoop(ready)) { IsBackground = true, Name = "typing sounds hook" };
            _hookThread.Start();
            ready.Wait(1500);
        }
    }

    public void Stop()
    {
        uint tid;
        Thread? thread;
        WaveOut? output;
        ManualResetEventSlim? ready;
        lock (_stateLock)
        {
            if (!_running && _output == null) return;
            _running = false;
            tid = _hookThreadId;
            thread = _hookThread;
            _hookThreadId = 0;
            _hookThread = null;
            output = _output;
            _output = null;
            ready = _ready;
            _ready = null;
            _pressedVks.Clear();
            _lastFocusHwnd = IntPtr.Zero;
            _lastFocusIsPassword = false;
        }
        if (tid != 0) Native.PostThreadMessage(tid, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        if (thread != null && thread != Thread.CurrentThread) thread.Join(500);
        ready?.Dispose();
        if (output != null)
        {
            try { output.Stop(); } catch { }
            try { output.Dispose(); } catch { }
        }
    }

    public void PlayOne(TypingKeyKind kind, bool ignoreMute = false)
    {
        if (kind == TypingKeyKind.Ignored) return;
        SoundPack pack;
        WaveOut? tempOut = null;
        lock (_stateLock)
        {
            if (_disposed) return;
            if (!ignoreMute && ShouldMute(_running, MuteInGames, InGame, MuteInCalls, InCall, false)) return;
            pack = _pack;
            if (_output == null)
            {
                if (!ignoreMute) return;
                EnsureOutputLocked();
                tempOut = _output;
            }
        }
        var samples = SamplesFor(pack, kind);
        if (samples.Length == 0) return;
        float vol = Math.Clamp(Volume, 0f, 1f);
        if (vol <= 0.001f) return;

        float step = 1f;
        float gain = vol;
        if (PitchJitter)
        {
            var r = Random.Shared;
            step = 1f + (float)((r.NextDouble() * 2 - 1) * 0.045);
            gain *= 1f + (float)((r.NextDouble() * 2 - 1) * 0.08);
        }
        _mixer.Add(samples, step, Math.Clamp(gain, 0f, 1.2f));
        if (tempOut != null)
        {
            _ = Task.Delay(700).ContinueWith(_ =>
            {
                lock (_stateLock)
                {
                    if (!_running && _output == tempOut)
                    {
                        _output = null;
                        try { tempOut.Stop(); tempOut.Dispose(); } catch { }
                    }
                }
            });
        }
    }

    public void Preview(string? packId = null)
    {
        if (packId != null) SetPack(packId, forceReloadCustom: packId == "custom");
        _ = Task.Run(async () =>
        {
            TypingKeyKind[] seq = [TypingKeyKind.Key, TypingKeyKind.Key, TypingKeyKind.Space, TypingKeyKind.Key, TypingKeyKind.Enter];
            int[] delays = [95, 110, 125, 105, 0];
            for (int i = 0; i < seq.Length; i++)
            {
                PlayOne(seq[i], ignoreMute: true);
                if (delays[i] > 0) await Task.Delay(delays[i]);
            }
        });
    }

    private void EnsureOutputLocked()
    {
        if (_output != null) return;
        try
        {
            var output = new WaveOut { NumberOfBuffers = 2 };
            output.Init(_mixer);
            output.Play();
            _output = output;
        }
        catch (Exception ex)
        {
            Log.Write("typing sounds: audio init failed: " + ex.Message);
        }
    }

    private void HookLoop(ManualResetEventSlim ready)
    {
        _hookThreadId = Native.GetCurrentThreadId();
        _proc = OnHook;
        var hook = Native.SetWindowsHookEx(WH_KEYBOARD_LL, _proc, Native.GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero)
            Log.Write("typing sounds: no keyboard hook (" + Marshal.GetLastWin32Error() + ")");
        ready.Set();
        try
        {
            while (Native.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
                Native.DispatchMessage(ref msg);
        }
        finally
        {
            if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
            _pressedVks.Clear();
        }
    }

    private IntPtr OnHook(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && _running)
        {
            try
            {
                int msg = wParam.ToInt32();
                uint vk = (uint)Marshal.ReadInt32(lParam, 0);
                uint flags = (uint)Marshal.ReadInt32(lParam, 8);
                if ((flags & LLKHF_INJECTED) == 0)
                {
                    if (msg is WM_KEYUP or WM_SYSKEYUP)
                    {
                        _pressedVks.Remove(vk);
                    }
                    else if (msg is WM_KEYDOWN or WM_SYSKEYDOWN)
                    {
                        // Ignore auto-repeat while key is held down and ignore keyboard shortcuts
                        bool fresh = _pressedVks.Add(vk);
                        bool shortcut = (flags & LLKHF_ALTDOWN) != 0
                                        || Native.KeyDown(VK_CONTROL)
                                        || Native.KeyDown(VK_LWIN)
                                        || Native.KeyDown(VK_RWIN);
                        if (fresh && !shortcut)
                        {
                            var kind = ClassifyKey(vk);
                            if (kind != TypingKeyKind.Ignored && !ShouldMute(_running, MuteInGames, InGame, MuteInCalls, InCall, IsFocusedPassword()))
                                PlayOne(kind);
                        }
                    }
                }
            }
            catch { /* never disrupt keyboard input */ }
        }
        return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private bool IsFocusedPassword()
    {
        try
        {
            var fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            uint thread = Native.GetWindowThreadProcessId(fg, out _);
            var focus = Native.FocusOf(thread);
            if (focus == IntPtr.Zero) focus = fg;
            if (focus == _lastFocusHwnd) return _lastFocusIsPassword;
            _lastFocusHwnd = focus;
            _lastFocusIsPassword = (Native.GetWindowLong(focus, -16) & 0x20) != 0
                                   && Native.ClassName(focus).Contains("edit", StringComparison.OrdinalIgnoreCase);
            return _lastFocusIsPassword;
        }
        catch { return false; }
    }

    public void Dispose()
    {
        lock (_stateLock)
        {
            if (_disposed) return;
            _disposed = true;
        }
        Stop();
    }

    // ------------------------------------------------------------------ packs & synthesis

    public static string NormalizePackId(string? id) =>
        Packs.Any(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))
            ? id!.ToLowerInvariant()
            : "mechanical";

    private SoundPack GetOrBuildPack(string id, string? customDir)
    {
        if (id != "custom" && _packCache.TryGetValue(id, out var cached)) return cached;
        if (id == "custom" && _packCache.TryGetValue("custom", out var cachedCustom) && customDir == null) return cachedCustom;
        var built = BuildPack(id, customDir);
        if (customDir == null) _packCache[id] = built;
        return built;
    }

    private static float[] SamplesFor(SoundPack pack, TypingKeyKind kind) => kind switch
    {
        TypingKeyKind.Space => pack.Space,
        TypingKeyKind.Enter => pack.Enter,
        TypingKeyKind.Backspace => pack.Backspace,
        TypingKeyKind.Key => pack.Key,
        _ => [],
    };

    public static SoundPack BuildPack(string? packId, string? customDir = null)
    {
        var id = NormalizePackId(packId);
        return id switch
        {
            "typewriter" => BuildTypewriter(),
            "lefleur" => BuildLeFleur(),
            "larcorp" => BuildLaRCorp(),
            "custom" => BuildCustom(customDir ?? CustomSoundsDir),
            _ => BuildMechanical(),
        };
    }

    private static SoundPack BuildMechanical()
    {
        var rnd = new Random(101);
        float[] Key() => Synth(0.042, (t, n) =>
        {
            double snap = Noise(rnd) * Math.Exp(-t / 0.0028) * 0.55;
            double click = Math.Sin(Math.Tau * (1650 - 950 * Math.Min(1, t / 0.008)) * t) * Math.Exp(-t / 0.0032) * 0.35;
            double thock = Math.Sin(Math.Tau * (215 - 75 * Math.Min(1, t / 0.025)) * t) * Math.Exp(-t / 0.013) * 0.90;
            return snap + click + thock;
        });
        float[] Space() => Synth(0.058, (t, n) =>
        {
            double snap = Noise(rnd) * Math.Exp(-t / 0.0035) * 0.35;
            double bar = Math.Sin(Math.Tau * (145 - 50 * Math.Min(1, t / 0.032)) * t) * Math.Exp(-t / 0.020) * 1.0;
            double over = Math.Sin(Math.Tau * 290 * t) * Math.Exp(-t / 0.011) * 0.28;
            return snap + bar + over;
        });
        float[] Enter() => Synth(0.054, (t, n) =>
        {
            double snap = Noise(rnd) * Math.Exp(-t / 0.003) * 0.45;
            double body = Math.Sin(Math.Tau * (175 - 60 * Math.Min(1, t / 0.028)) * t) * Math.Exp(-t / 0.017) * 0.95;
            double echo = t > 0.012 ? Math.Sin(Math.Tau * 320 * (t - 0.012)) * Math.Exp(-(t - 0.012) / 0.008) * 0.22 : 0;
            return snap + body + echo;
        });
        float[] Backspace() => Synth(0.034, (t, n) =>
        {
            double snap = Noise(rnd) * Math.Exp(-t / 0.002) * 0.48;
            double dry = Math.Sin(Math.Tau * (310 - 110 * Math.Min(1, t / 0.018)) * t) * Math.Exp(-t / 0.009) * 0.72;
            return snap + dry;
        });
        return new SoundPack("mechanical", Key(), Space(), Enter(), Backspace());
    }

    private static SoundPack BuildTypewriter()
    {
        var rnd = new Random(202);
        float[] Key() => Synth(0.044, (t, n) =>
        {
            double clack = Noise(rnd) * Math.Exp(-t / 0.0038) * 0.85;
            double metal = Math.Sin(Math.Tau * 2180 * t) * Math.Exp(-t / 0.0045) * 0.28;
            double body = Math.Sin(Math.Tau * 260 * t) * Math.Exp(-t / 0.011) * 0.60;
            return clack + metal + body;
        });
        float[] Space() => Synth(0.060, (t, n) =>
        {
            double thud = Math.Sin(Math.Tau * (135 - 40 * Math.Min(1, t / 0.04)) * t) * Math.Exp(-t / 0.022) * 0.95;
            double rattle = Noise(rnd) * Math.Exp(-t / 0.006) * 0.40;
            return thud + rattle;
        });
        float[] Enter() => Synth(0.280, (t, n) =>
        {
            double clack = Noise(rnd) * Math.Exp(-t / 0.004) * 0.55;
            double bell1 = Math.Sin(Math.Tau * 2480 * t) * Math.Exp(-t / 0.095) * 0.42;
            double bell2 = Math.Sin(Math.Tau * 3720 * t) * Math.Exp(-t / 0.070) * 0.18;
            double bell3 = Math.Sin(Math.Tau * 4980 * t) * Math.Exp(-t / 0.045) * 0.08;
            return clack + bell1 + bell2 + bell3;
        });
        float[] Backspace() => Synth(0.036, (t, n) =>
        {
            double clack = Noise(rnd) * Math.Exp(-t / 0.0028) * 0.72;
            double metal = Math.Sin(Math.Tau * 1680 * t) * Math.Exp(-t / 0.005) * 0.30;
            return clack + metal;
        });
        return new SoundPack("typewriter", Key(), Space(), Enter(), Backspace());
    }

    private static SoundPack BuildLeFleur()
    {
        var rnd = new Random(303);
        // Ultra-gentle glassy-wooden droplet tap matching LeFleur pastel aesthetic
        float[] Key() => Synth(0.040, (t, n) =>
        {
            double freq = 660 - 150 * Math.Min(1, t / 0.020);
            double drop = Math.Sin(Math.Tau * freq * t) * Math.Exp(-t / 0.012) * 0.80;
            double puff = Noise(rnd) * Math.Exp(-t / 0.0020) * 0.14;
            return drop + puff;
        });
        float[] Space() => Synth(0.052, (t, n) =>
        {
            double freq = 420 - 95 * Math.Min(1, t / 0.028);
            double wood = Math.Sin(Math.Tau * freq * t) * Math.Exp(-t / 0.017) * 0.88;
            double harm = Math.Sin(Math.Tau * (freq * 1.5) * t) * Math.Exp(-t / 0.010) * 0.22;
            return wood + harm;
        });
        float[] Enter() => Synth(0.110, (t, n) =>
        {
            double c6 = Math.Sin(Math.Tau * 1046.5 * t) * Math.Exp(-t / 0.034) * 0.45;
            double g6 = Math.Sin(Math.Tau * 1568.0 * t) * Math.Exp(-t / 0.026) * 0.28;
            double body = Math.Sin(Math.Tau * 523.25 * t) * Math.Exp(-t / 0.020) * 0.40;
            return c6 + g6 + body;
        });
        float[] Backspace() => Synth(0.028, (t, n) =>
        {
            double freq = 480 - 120 * Math.Min(1, t / 0.016);
            return Math.Sin(Math.Tau * freq * t) * Math.Exp(-t / 0.009) * 0.65;
        });
        return new SoundPack("lefleur", Key(), Space(), Enter(), Backspace());
    }

    private static SoundPack BuildLaRCorp()
    {
        var rnd = new Random(404);
        // Sleek dark-crimson / cyber-turquoise micro tactical impulse
        float[] Key() => Synth(0.028, (t, n) =>
        {
            double tick = Math.Sin(Math.Tau * (1420 - 520 * Math.Min(1, t / 0.007)) * t) * Math.Exp(-t / 0.004) * 0.48;
            double sub = Math.Sin(Math.Tau * 240 * t) * Math.Exp(-t / 0.009) * 0.65;
            double grit = Noise(rnd) * Math.Exp(-t / 0.0018) * 0.22;
            return tick + sub + grit;
        });
        float[] Space() => Synth(0.044, (t, n) =>
        {
            double sub = Math.Sin(Math.Tau * (165 - 55 * Math.Min(1, t / 0.024)) * t) * Math.Exp(-t / 0.014) * 0.92;
            double edge = Noise(rnd) * Math.Exp(-t / 0.0022) * 0.20;
            return sub + edge;
        });
        float[] Enter() => Synth(0.068, (t, n) =>
        {
            double f = t < 0.024 ? 780 : 1170;
            double pulse = Math.Sin(Math.Tau * f * t) * Math.Exp(-t / 0.024) * 0.50;
            double baseThud = Math.Sin(Math.Tau * 190 * t) * Math.Exp(-t / 0.014) * 0.55;
            return pulse + baseThud;
        });
        float[] Backspace() => Synth(0.028, (t, n) =>
        {
            double freq = 580 - 260 * Math.Min(1, t / 0.018);
            return Math.Sin(Math.Tau * freq * t) * Math.Exp(-t / 0.008) * 0.58;
        });
        return new SoundPack("larcorp", Key(), Space(), Enter(), Backspace());
    }

    private static SoundPack BuildCustom(string dir)
    {
        var fallback = BuildLeFleur();
        float[]? Load(string fileName)
        {
            try
            {
                var path = Path.Combine(dir, fileName);
                if (!File.Exists(path)) return null;
                using var reader = new WaveFileReader(path);
                ISampleProvider src = WaveExtensionMethods.ToSampleProvider(reader);
                if (src.WaveFormat.Channels == 2)
                    src = new StereoToMonoSampleProvider(src);
                else if (src.WaveFormat.Channels != 1)
                    return null;
                if (src.WaveFormat.SampleRate != SampleRate)
                    src = new WdlResamplingSampleProvider(src, SampleRate);
                var buf = new float[MaxCustomSamples];
                int read = src.Read(buf.AsSpan());
                if (read <= 0) return null;
                if (read < buf.Length) Array.Resize(ref buf, read);
                NormalizeInPlace(buf, 0.9f);
                return buf;
            }
            catch (Exception ex)
            {
                Log.Write($"typing sounds: custom {fileName}: {ex.Message}");
                return null;
            }
        }

        var key = Load("key.wav") ?? fallback.Key;
        var space = Load("space.wav") ?? key;
        var enter = Load("enter.wav") ?? key;
        var backspace = Load("backspace.wav") ?? key;
        return new SoundPack("custom", key, space, enter, backspace);
    }

    private static double Noise(Random rnd) => rnd.NextDouble() * 2 - 1;

    private static float[] Synth(double seconds, Func<double, int, double> gen)
    {
        int n = Math.Max(64, (int)(SampleRate * seconds));
        var data = new float[n];
        int fadeSamples = Math.Min(n / 4, 180);
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)SampleRate;
            double v = gen(t, i);
            if (i < 16) v *= i / 16.0;
            if (i >= n - fadeSamples) v *= (n - i) / (double)fadeSamples;
            data[i] = double.IsFinite(v) ? (float)v : 0f;
        }
        NormalizeInPlace(data, 0.88f);
        return data;
    }

    private static void NormalizeInPlace(float[] data, float targetPeak)
    {
        float peak = 0f;
        for (int i = 0; i < data.Length; i++)
        {
            float a = Math.Abs(data[i]);
            if (a > peak) peak = a;
        }
        if (peak <= 1e-6f) return;
        float k = targetPeak / peak;
        for (int i = 0; i < data.Length; i++)
            data[i] *= k;
    }

    // ------------------------------------------------------------------ polyphonic sample mixer

    private sealed class VoiceMixer : ISampleProvider
    {
        private const int MaxVoices = 16;
        private readonly object _lock = new();
        private readonly List<Voice> _voices = new(MaxVoices);

        private sealed class Voice
        {
            public required float[] Samples;
            public float Pos;
            public float Step;
            public float Gain;
        }

        public WaveFormat WaveFormat { get; }

        public VoiceMixer(int sampleRate)
        {
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 1);
        }

        public void Add(float[] samples, float step, float gain)
        {
            lock (_lock)
            {
                if (_voices.Count >= MaxVoices) _voices.RemoveAt(0);
                _voices.Add(new Voice { Samples = samples, Pos = 0f, Step = step, Gain = gain });
            }
        }

        public int Read(Span<float> buffer)
        {
            buffer.Clear();
            int count = buffer.Length;
            lock (_lock)
            {
                for (int vi = _voices.Count - 1; vi >= 0; vi--)
                {
                    var v = _voices[vi];
                    var s = v.Samples;
                    int last = s.Length - 1;
                    bool done = false;
                    for (int i = 0; i < count; i++)
                    {
                        int idx = (int)v.Pos;
                        if (idx >= last) { done = true; break; }
                        float frac = v.Pos - idx;
                        float sample = s[idx] + (s[idx + 1] - s[idx]) * frac;
                        buffer[i] += sample * v.Gain;
                        v.Pos += v.Step;
                    }
                    if (done) _voices.RemoveAt(vi);
                }
            }
            for (int i = 0; i < count; i++)
            {
                float x = buffer[i];
                if (x > 0.95f) buffer[i] = 0.95f;
                else if (x < -0.95f) buffer[i] = -0.95f;
            }
            return count;
        }
    }
}
