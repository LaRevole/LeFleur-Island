using NAudio.Wave;

namespace DynamicIsland.Services;

/// <summary>
/// Procedural offline ambient sound mixer (rain, fireplace, wind, brown/white noise, cafe) running on a single
/// lazy <see cref="WaveOut"/> stream with zero external audio assets and zero CPU/audio usage when paused or silent.
/// </summary>
public sealed class AmbientMixerService : IDisposable
{
    public const int SampleRate = 44100;

    public sealed record ChannelInfo(string Id, string Name, string Icon);
    public sealed record MixPreset(string Id, string Name, IReadOnlyDictionary<string, int> Levels);

    public static readonly ChannelInfo[] Channels =
    [
        new("rain", "Дождь", "\uE9C0"),
        new("fire", "Костёр", "\uECAD"),
        new("wind", "Ветер", "\uE9C3"),
        new("brown", "Коричневый шум", "\uE767"),
        new("white", "Белый шум", "\uE992"),
        new("cafe", "Кафе", "\uEC32"),
    ];

    public static readonly MixPreset[] Presets =
    [
        new("cozy", "Дождь у камина", new Dictionary<string, int> { ["rain"] = 65, ["fire"] = 50 }),
        new("focus", "Фокус-шум", new Dictionary<string, int> { ["brown"] = 68, ["rain"] = 22 }),
        new("evening", "Ветреный вечер", new Dictionary<string, int> { ["wind"] = 60, ["rain"] = 35, ["fire"] = 25 }),
    ];

    private readonly object _lock = new();
    private readonly ProceduralAmbientProvider _provider = new(SampleRate);
    private WaveOut? _output;
    private bool _playing;
    private bool _disposed;

    public bool IsPlaying { get { lock (_lock) return _playing; } }

    public int MasterVolume
    {
        get { lock (_lock) return (int)Math.Round(_provider.Master * 100); }
        set
        {
            lock (_lock)
            {
                _provider.Master = Math.Clamp(value, 0, 100) / 100f;
            }
        }
    }

    public bool HasActiveChannel
    {
        get { lock (_lock) return _provider.HasAnyLevel; }
    }

    public int GetLevel(string id)
    {
        lock (_lock) return (int)Math.Round(_provider.GetLevel(id) * 100);
    }

    public void SetLevel(string id, int percent)
    {
        lock (_lock)
        {
            _provider.SetLevel(id, Math.Clamp(percent, 0, 100) / 100f);
            if (_playing && !_provider.HasAnyLevel) StopOutputLocked();
            else if (_playing && _provider.HasAnyLevel) EnsureOutputLocked();
        }
    }

    public void ApplyLevels(IReadOnlyDictionary<string, int> levels)
    {
        lock (_lock)
        {
            foreach (var ch in Channels)
                _provider.SetLevel(ch.Id, levels.TryGetValue(ch.Id, out var pct) ? Math.Clamp(pct, 0, 100) / 100f : 0f);
            if (_playing && !_provider.HasAnyLevel) StopOutputLocked();
            else if (_playing && _provider.HasAnyLevel) EnsureOutputLocked();
        }
    }

    public void ResetLevels()
    {
        lock (_lock)
        {
            foreach (var ch in Channels) _provider.SetLevel(ch.Id, 0f);
            _playing = false;
            StopOutputLocked();
        }
    }

    public void SetPlaying(bool play)
    {
        lock (_lock)
        {
            if (_disposed) return;
            _playing = play && _provider.HasAnyLevel;
            if (_playing) EnsureOutputLocked();
            else StopOutputLocked();
        }
    }

    public bool TogglePlay()
    {
        lock (_lock)
        {
            if (_disposed) return false;
            if (_playing)
            {
                _playing = false;
                StopOutputLocked();
                return false;
            }
            if (!_provider.HasAnyLevel) return false;
            _playing = true;
            EnsureOutputLocked();
            return true;
        }
    }

    private void EnsureOutputLocked()
    {
        if (_output != null) return;
        try
        {
            var output = new WaveOut { NumberOfBuffers = 2 };
            output.Init(_provider);
            output.Play();
            _output = output;
        }
        catch (Exception ex)
        {
            Log.Write("ambient mixer: audio init failed: " + ex.Message);
            _playing = false;
        }
    }

    private void StopOutputLocked()
    {
        var output = _output;
        _output = null;
        if (output == null) return;
        try { output.Stop(); } catch { }
        try { output.Dispose(); } catch { }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _playing = false;
            StopOutputLocked();
        }
    }

    /// <summary>Creates a standalone sample provider instance for deterministic unit testing.</summary>
    internal static ISampleProvider CreateTestProvider(string channelId, int levelPercent = 80, int masterPercent = 80)
    {
        var p = new ProceduralAmbientProvider(SampleRate)
        {
            Master = Math.Clamp(masterPercent, 0, 100) / 100f,
        };
        p.SetLevel(channelId, Math.Clamp(levelPercent, 0, 100) / 100f);
        return p;
    }

    private sealed class ProceduralAmbientProvider : ISampleProvider
    {
        private readonly object _lock = new();
        private readonly Random _rnd = new(505);
        private float _master = 0.4f;
        private float _rain, _fire, _wind, _brown, _white, _cafe;

        // Filter & oscillator states
        private float _p0, _p1, _p2;          // pink noise state (rain)
        private float _rainDrop;
        private float _rainDropFreq = 0.08f;
        private float _rainDropPhase;

        private float _fireLow, _firePop;     // fire rumble & crackle
        private float _windPhase, _windLp;    // wind sweep & lowpass
        private float _brownState;            // Brownian integrator
        private float _whiteLp;               // gentle low-pass on white noise
        private float _cafeLp1, _cafeLp2, _cafeMod, _cafeClink, _cafeClinkPhase;

        public WaveFormat WaveFormat { get; }

        public ProceduralAmbientProvider(int sampleRate)
        {
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 1);
        }

        public float Master { get => _master; set => _master = Math.Clamp(value, 0f, 1f); }

        public bool HasAnyLevel => _rain > 0.001f || _fire > 0.001f || _wind > 0.001f
                                   || _brown > 0.001f || _white > 0.001f || _cafe > 0.001f;

        public float GetLevel(string id) => id switch
        {
            "rain" => _rain,
            "fire" => _fire,
            "wind" => _wind,
            "brown" => _brown,
            "white" => _white,
            "cafe" => _cafe,
            _ => 0f,
        };

        public void SetLevel(string id, float value)
        {
            lock (_lock)
            {
                value = Math.Clamp(value, 0f, 1f);
                switch (id)
                {
                    case "rain": _rain = value; break;
                    case "fire": _fire = value; break;
                    case "wind": _wind = value; break;
                    case "brown": _brown = value; break;
                    case "white": _white = value; break;
                    case "cafe": _cafe = value; break;
                }
            }
        }

        public int Read(Span<float> buffer)
        {
            float master = _master;
            if (master <= 0.0005f || !HasAnyLevel)
            {
                buffer.Clear();
                return buffer.Length;
            }

            lock (_lock)
            {
                for (int i = 0; i < buffer.Length; i++)
                {
                    float sum = 0f;

                    if (_rain > 0.001f)
                    {
                        float n = NextNoise();
                        _p0 = 0.997f * _p0 + n * 0.029f;
                        _p1 = 0.985f * _p1 + n * 0.032f;
                        _p2 = 0.950f * _p2 + n * 0.048f;
                        float pink = (_p0 + _p1 + _p2 + n * 0.09f) * 0.65f;
                        if (_rnd.NextDouble() < 0.00065)
                        {
                            _rainDrop = 0.14f + (float)_rnd.NextDouble() * 0.12f;
                            _rainDropFreq = 0.08f + (float)_rnd.NextDouble() * 0.12f;
                            _rainDropPhase = 0f;
                        }
                        float drop = 0f;
                        if (_rainDrop > 0.002f)
                        {
                            drop = MathF.Sin(_rainDropPhase) * _rainDrop;
                            _rainDropPhase += _rainDropFreq;
                            _rainDrop *= 0.985f;
                        }
                        sum += (pink + drop) * _rain;
                    }

                    if (_fire > 0.001f)
                    {
                        float n = NextNoise();
                        _fireLow = _fireLow * 0.988f + n * 0.055f;
                        if (_rnd.NextDouble() < 0.00055)
                            _firePop = 0.35f + (float)_rnd.NextDouble() * 0.45f;
                        float crackle = 0f;
                        if (_firePop > 0.003f)
                        {
                            crackle = n * _firePop;
                            _firePop *= 0.92f;
                        }
                        sum += (_fireLow * 1.4f + crackle * 0.42f) * _fire;
                    }

                    if (_wind > 0.001f)
                    {
                        _windPhase += 0.000018f;
                        if (_windPhase > MathF.Tau) _windPhase -= MathF.Tau;
                        float gust = 0.45f + 0.55f * (0.5f + 0.5f * MathF.Sin(_windPhase) * MathF.Sin(_windPhase * 0.43f + 1.1f));
                        float alpha = 0.015f + 0.045f * gust;
                        _windLp += (NextNoise() - _windLp) * alpha;
                        sum += _windLp * (0.75f + 0.95f * gust) * _wind;
                    }

                    if (_brown > 0.001f)
                    {
                        _brownState = (_brownState + NextNoise() * 0.025f) * 0.996f;
                        _brownState = Math.Clamp(_brownState, -1f, 1f);
                        sum += _brownState * 0.78f * _brown;
                    }

                    if (_white > 0.001f)
                    {
                        _whiteLp += (NextNoise() - _whiteLp) * 0.22f;
                        sum += _whiteLp * 0.28f * _white;
                    }

                    if (_cafe > 0.001f)
                    {
                        float n = NextNoise();
                        _cafeLp1 += (n - _cafeLp1) * 0.04f;
                        _cafeLp2 += (_cafeLp1 - _cafeLp2) * 0.08f;
                        _cafeMod += 0.000045f;
                        if (_cafeMod > MathF.Tau) _cafeMod -= MathF.Tau;
                        float murmur = (_cafeLp1 - _cafeLp2 * 0.65f) * (0.7f + 0.3f * MathF.Sin(_cafeMod));
                        if (_rnd.NextDouble() < 0.000045)
                        {
                            _cafeClink = 0.08f;
                            _cafeClinkPhase = 0f;
                        }
                        float clink = 0f;
                        if (_cafeClink > 0.001f)
                        {
                            clink = MathF.Sin(_cafeClinkPhase) * _cafeClink;
                            _cafeClinkPhase += 0.31f;
                            _cafeClink *= 0.994f;
                        }
                        sum += (murmur * 1.4f + clink) * _cafe;
                    }

                    float outVal = sum * master * 0.65f;
                    buffer[i] = float.IsFinite(outVal) ? Math.Clamp(outVal, -0.92f, 0.92f) : 0f;
                }
            }
            return buffer.Length;
        }

        private float NextNoise() => (float)(_rnd.NextDouble() * 2.0 - 1.0);
    }
}
