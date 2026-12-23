using System.IO;
using System.Net.Http;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DynamicIsland.Services;

/// <summary>
/// Hybrid ambient sound mixer: calm musical procedural layers (warm breathing chord pad, singing bowls/chimes,
/// and soft nature fallbacks) seamlessly combined with on-demand downloaded MIT ambient recordings
/// (<c>remvze/moodist</c>) and user-supplied <c>.mp3</c>/<c>.wav</c> loops stored in
/// <c>%APPDATA%\DynamicIsland\ambient\</c>. Keeps the installer small and uses zero CPU/audio when paused.
/// </summary>
public sealed class AmbientMixerService : IDisposable
{
    public const int SampleRate = 44100;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(45) };

    public sealed record ChannelInfo(string Id, string Name, string? DownloadUrl, string? DownloadExt);
    public sealed record MixPreset(string Id, string Name, IReadOnlyDictionary<string, int> Levels);

    public static string AmbientDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DynamicIsland", "ambient");

    public static readonly ChannelInfo[] Channels =
    [
        new("pad", "Тёплый пэд", null, null),
        new("chimes", "Чаши / перезвон", null, null),
        new("rain", "Дождь по стеклу", "https://raw.githubusercontent.com/remvze/moodist/main/public/sounds/rain/rain-on-window.mp3", ".mp3"),
        new("fire", "Костёр", "https://raw.githubusercontent.com/remvze/moodist/main/public/sounds/nature/campfire.mp3", ".mp3"),
        new("ocean", "Волны океана", "https://raw.githubusercontent.com/remvze/moodist/main/public/sounds/nature/waves.mp3", ".mp3"),
        new("wind", "Ветер в листве", "https://raw.githubusercontent.com/remvze/moodist/main/public/sounds/nature/wind-in-trees.mp3", ".mp3"),
        new("cafe", "Уютное кафе", "https://raw.githubusercontent.com/remvze/moodist/main/public/sounds/places/cafe.mp3", ".mp3"),
        new("custom", "Свой эмбиент", null, null),
    ];

    public static readonly MixPreset[] Presets =
    [
        new("calm", "Тёплый покой", new Dictionary<string, int> { ["pad"] = 58, ["chimes"] = 44, ["rain"] = 36 }),
        new("cozy", "Дождь у камина", new Dictionary<string, int> { ["rain"] = 65, ["fire"] = 52, ["pad"] = 22 }),
        new("ocean", "Ночной океан", new Dictionary<string, int> { ["ocean"] = 68, ["chimes"] = 34, ["pad"] = 28 }),
    ];

    private readonly object _lock = new();
    private readonly HybridAmbientProvider _provider = new(SampleRate);
    private WaveOut? _output;
    private bool _playing;
    private bool _disposed;

    public bool IsPlaying { get { lock (_lock) return _playing; } }

    public int MasterVolume
    {
        get { lock (_lock) return (int)Math.Round(_provider.Master * 100); }
        set { lock (_lock) _provider.Master = Math.Clamp(value, 0, 100) / 100f; }
    }

    public bool HasActiveChannel
    {
        get { lock (_lock) return _provider.HasAnyLevel; }
    }

    public int GetLevel(string id)
    {
        lock (_lock) return (int)Math.Round(_provider.GetLevel(id) * 100);
    }

    public static string? FindLocalFile(string channelId, string? dir = null)
    {
        var baseDir = dir ?? AmbientDir;
        if (!Directory.Exists(baseDir)) return null;
        foreach (var ext in new[] { ".mp3", ".wav" })
        {
            var path = Path.Combine(baseDir, channelId + ext);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    public static bool HasLocalFile(string channelId, string? dir = null) => FindLocalFile(channelId, dir) != null;

    public static (int Downloaded, int Total) CountDownloaded(string? dir = null)
    {
        var downloadable = Channels.Where(c => c.DownloadUrl != null).ToArray();
        int have = downloadable.Count(c => HasLocalFile(c.Id, dir));
        return (have, downloadable.Length);
    }

    public static async Task<(int Downloaded, int Failed)> DownloadAllAsync(
        IProgress<string>? status = null,
        CancellationToken ct = default,
        string? dir = null)
    {
        var baseDir = dir ?? AmbientDir;
        Directory.CreateDirectory(baseDir);
        var targets = Channels.Where(c => c.DownloadUrl != null).ToArray();
        int ok = 0, fail = 0;

        for (int i = 0; i < targets.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var ch = targets[i];
            var finalPath = Path.Combine(baseDir, ch.Id + (ch.DownloadExt ?? ".mp3"));
            if (File.Exists(finalPath) && new FileInfo(finalPath).Length > 16 * 1024)
            {
                ok++;
                continue;
            }
            status?.Report(L.F("Скачиваю {0}/{1}: {2}…", i + 1, targets.Length, ch.Name));
            var tmpPath = finalPath + ".part";
            try
            {
                using var resp = await Http.GetAsync(ch.DownloadUrl!, HttpCompletionOption.ResponseHeadersRead, ct);
                resp.EnsureSuccessStatusCode();
                await using (var src = await resp.Content.ReadAsStreamAsync(ct))
                await using (var dst = File.Create(tmpPath))
                    await src.CopyToAsync(dst, ct);
                if (new FileInfo(tmpPath).Length < 4096)
                    throw new IOException("Downloaded file is too small.");
                File.Move(tmpPath, finalPath, overwrite: true);
                ok++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                fail++;
                Log.Write($"ambient download ({ch.Id}): {ex.Message}");
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            }
        }
        return (ok, fail);
    }

    public void ReloadLocalFiles()
    {
        lock (_lock) _provider.ReloadFiles();
    }

    public static string? ImportCustomFile(string sourcePath, string? dir = null)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath)) return null;
        var ext = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (ext is not (".mp3" or ".wav")) return null;
        var baseDir = dir ?? AmbientDir;
        Directory.CreateDirectory(baseDir);
        foreach (var oldExt in new[] { ".mp3", ".wav" })
        {
            var old = Path.Combine(baseDir, "custom" + oldExt);
            try { if (File.Exists(old) && !string.Equals(old, sourcePath, StringComparison.OrdinalIgnoreCase)) File.Delete(old); } catch { }
        }
        var target = Path.Combine(baseDir, "custom" + ext);
        if (!string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            File.Copy(sourcePath, target, overwrite: true);
        return target;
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
        if (output != null)
        {
            try { output.Stop(); } catch { }
            try { output.Dispose(); } catch { }
        }
        _provider.CloseStreams();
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

    internal static ISampleProvider CreateTestProvider(string channelId, int levelPercent = 80, int masterPercent = 80)
    {
        var p = new HybridAmbientProvider(SampleRate, disableDiskLookup: true)
        {
            Master = Math.Clamp(masterPercent, 0, 100) / 100f,
        };
        p.SetLevel(channelId, Math.Clamp(levelPercent, 0, 100) / 100f);
        return p;
    }

    // ------------------------------------------------------------------ streaming loop wrapper

    private sealed class LoopingAudioStream : IDisposable
    {
        private readonly WaveStream _reader;
        private readonly ISampleProvider _samples;
        private float[] _scratch = new float[4096];

        private LoopingAudioStream(WaveStream reader, ISampleProvider samples)
        {
            _reader = reader;
            _samples = samples;
        }

        public static LoopingAudioStream? TryOpen(string path, int targetRate)
        {
            WaveStream? reader = null;
            try
            {
                var ext = Path.GetExtension(path).ToLowerInvariant();
                reader = ext == ".mp3"
                    ? new Mp3FileReaderBase(path, wf => new AcmMp3FrameDecompressor(wf))
                    : new WaveFileReader(path);
                ISampleProvider src = WaveExtensionMethods.ToSampleProvider(reader);
                if (src.WaveFormat.Channels == 2)
                    src = new StereoToMonoSampleProvider(src);
                else if (src.WaveFormat.Channels != 1)
                {
                    reader.Dispose();
                    return null;
                }
                if (src.WaveFormat.SampleRate != targetRate)
                    src = new WdlResamplingSampleProvider(src, targetRate);
                return new LoopingAudioStream(reader, src);
            }
            catch (Exception ex)
            {
                Log.Write($"ambient stream ({Path.GetFileName(path)}): {ex.Message}");
                reader?.Dispose();
                return null;
            }
        }

        public void MixInto(Span<float> dst, float gain)
        {
            if (_scratch.Length < dst.Length) _scratch = new float[dst.Length];
            int totalRead = 0;
            int guard = 0;
            while (totalRead < dst.Length && guard++ < 4)
            {
                int need = dst.Length - totalRead;
                int got = _samples.Read(_scratch.AsSpan(totalRead, need));
                if (got <= 0)
                {
                    try { _reader.Position = 0; }
                    catch { break; }
                    continue;
                }
                totalRead += got;
            }
            for (int i = 0; i < totalRead; i++)
            {
                float v = _scratch[i];
                if (float.IsFinite(v)) dst[i] += v * gain;
            }
        }

        public void Dispose()
        {
            try { _reader.Dispose(); } catch { }
        }
    }

    // ------------------------------------------------------------------ hybrid provider

    private sealed class HybridAmbientProvider : ISampleProvider
    {
        private readonly object _lock = new();
        private readonly int _rate;
        private readonly bool _disableDiskLookup;
        private readonly Random _rnd = new(707);
        private readonly Dictionary<string, LoopingAudioStream?> _streams = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _missingFiles = new(StringComparer.OrdinalIgnoreCase);

        private float _master = 0.4f;
        private float _pad, _chimes, _rain, _fire, _ocean, _wind, _cafe, _custom;
        private float[] _mixScratch = new float[4096];

        // Warm chord pad (Fmaj7 -> Am7 -> Cmaj7 -> Dm7)
        private static readonly double[][] Chords =
        [
            [174.61, 220.00, 261.63, 329.63],
            [220.00, 261.63, 329.63, 392.00],
            [130.81, 196.00, 246.94, 329.63],
            [146.83, 220.00, 261.63, 329.63],
        ];
        private readonly double[] _padPhasesA = new double[4];
        private readonly double[] _padPhasesB = new double[4];
        private double _padClock;
        private float _padLp;

        // Soft pentatonic singing bowls / chimes
        private static readonly double[] ChimeNotes = [261.63, 293.66, 329.63, 392.00, 440.00, 523.25, 587.33, 659.25];
        private sealed class ChimeVoice { public double Phase, Freq, Env, Decay; }
        private readonly List<ChimeVoice> _chimeVoices = [];
        private int _nextChimeIn = 22050;

        // Soft nature synth fallbacks (used when real audio files aren't downloaded yet)
        private float _p0, _p1, _p2, _rainDrop, _rainDropFreq = 0.09f, _rainDropPhase;
        private float _fireLow, _firePop;
        private float _oceanPhase, _oceanLp;
        private float _windPhase, _windLp;
        private float _cafeLp1, _cafeLp2, _cafeMod;

        public WaveFormat WaveFormat { get; }

        public HybridAmbientProvider(int sampleRate, bool disableDiskLookup = false)
        {
            _rate = sampleRate;
            _disableDiskLookup = disableDiskLookup;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 1);
        }

        public float Master { get => _master; set => _master = Math.Clamp(value, 0f, 1f); }

        public bool HasAnyLevel => _pad > 0.001f || _chimes > 0.001f || _rain > 0.001f || _fire > 0.001f
                                   || _ocean > 0.001f || _wind > 0.001f || _cafe > 0.001f || _custom > 0.001f;

        public float GetLevel(string id) => id switch
        {
            "pad" => _pad,
            "chimes" => _chimes,
            "rain" => _rain,
            "fire" => _fire,
            "ocean" => _ocean,
            "wind" => _wind,
            "cafe" => _cafe,
            "custom" => _custom,
            _ => 0f,
        };

        public void SetLevel(string id, float value)
        {
            lock (_lock)
            {
                value = Math.Clamp(value, 0f, 1f);
                switch (id)
                {
                    case "pad": _pad = value; break;
                    case "chimes": _chimes = value; break;
                    case "rain": _rain = value; break;
                    case "fire": _fire = value; break;
                    case "ocean": _ocean = value; break;
                    case "wind": _wind = value; break;
                    case "cafe": _cafe = value; break;
                    case "custom": _custom = value; break;
                }
                if (value <= 0.001f && _streams.Remove(id, out var old)) old?.Dispose();
            }
        }

        public void ReloadFiles()
        {
            lock (_lock)
            {
                CloseStreamsLocked();
                _missingFiles.Clear();
            }
        }

        public void CloseStreams()
        {
            lock (_lock) CloseStreamsLocked();
        }

        private void CloseStreamsLocked()
        {
            foreach (var s in _streams.Values) s?.Dispose();
            _streams.Clear();
        }

        private LoopingAudioStream? GetOrOpenStreamLocked(string id)
        {
            if (_disableDiskLookup) return null;
            if (_streams.TryGetValue(id, out var existing)) return existing;
            if (_missingFiles.Contains(id)) return null;
            var path = FindLocalFile(id);
            if (path == null)
            {
                _missingFiles.Add(id);
                return null;
            }
            var opened = LoopingAudioStream.TryOpen(path, _rate);
            if (opened == null)
            {
                _missingFiles.Add(id);
                return null;
            }
            _streams[id] = opened;
            return opened;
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
                if (_mixScratch.Length < buffer.Length) _mixScratch = new float[buffer.Length];
                var mix = _mixScratch.AsSpan(0, buffer.Length);
                mix.Clear();

                // Real looping audio tracks (downloaded or user-provided)
                LoopingAudioStream? rainFile = _rain > 0.001f ? GetOrOpenStreamLocked("rain") : null;
                LoopingAudioStream? fireFile = _fire > 0.001f ? GetOrOpenStreamLocked("fire") : null;
                LoopingAudioStream? oceanFile = _ocean > 0.001f ? GetOrOpenStreamLocked("ocean") : null;
                LoopingAudioStream? windFile = _wind > 0.001f ? GetOrOpenStreamLocked("wind") : null;
                LoopingAudioStream? cafeFile = _cafe > 0.001f ? GetOrOpenStreamLocked("cafe") : null;
                LoopingAudioStream? customFile = _custom > 0.001f ? GetOrOpenStreamLocked("custom") : null;

                rainFile?.MixInto(mix, _rain);
                fireFile?.MixInto(mix, _fire);
                oceanFile?.MixInto(mix, _ocean);
                windFile?.MixInto(mix, _wind);
                cafeFile?.MixInto(mix, _cafe);
                customFile?.MixInto(mix, _custom);

                bool synRain = _rain > 0.001f && rainFile == null;
                bool synFire = _fire > 0.001f && fireFile == null;
                bool synOcean = _ocean > 0.001f && oceanFile == null;
                bool synWind = _wind > 0.001f && windFile == null;
                bool synCafe = _cafe > 0.001f && cafeFile == null;
                bool synPad = _pad > 0.001f;
                bool synChimes = _chimes > 0.001f;

                double invRate = 1.0 / _rate;
                for (int i = 0; i < buffer.Length; i++)
                {
                    float s = mix[i];

                    if (synPad)
                    {
                        _padClock += invRate;
                        const double chordLen = 11.0;
                        int idxA = (int)(_padClock / chordLen) % Chords.Length;
                        int idxB = (idxA + 1) % Chords.Length;
                        double phasePos = (_padClock % chordLen) / chordLen;
                        double blend = phasePos > 0.7 ? (phasePos - 0.7) / 0.3 : 0.0;
                        double breath = 0.72 + 0.28 * Math.Sin(_padClock * 0.42);
                        double padVal = 0;
                        for (int n = 0; n < 4; n++)
                        {
                            double freq = Chords[idxA][n] * (1.0 - blend) + Chords[idxB][n] * blend;
                            _padPhasesA[n] += Math.Tau * freq * invRate;
                            _padPhasesB[n] += Math.Tau * (freq * 1.0035) * invRate;
                            if (_padPhasesA[n] > Math.Tau) _padPhasesA[n] -= Math.Tau;
                            if (_padPhasesB[n] > Math.Tau) _padPhasesB[n] -= Math.Tau;
                            padVal += Math.Sin(_padPhasesA[n]) * 0.55 + Math.Sin(_padPhasesB[n]) * 0.45;
                        }
                        _padLp += ((float)(padVal * 0.095 * breath) - _padLp) * 0.06f;
                        s += _padLp * _pad;
                    }

                    if (synChimes)
                    {
                        if (--_nextChimeIn <= 0 && _chimeVoices.Count < 4)
                        {
                            double note = ChimeNotes[_rnd.Next(ChimeNotes.Length)];
                            _chimeVoices.Add(new ChimeVoice { Freq = note, Env = 0.16, Decay = 0.999935 });
                            _nextChimeIn = _rate * 2 + _rnd.Next(_rate * 4);
                        }
                        double chime = 0;
                        for (int ci = _chimeVoices.Count - 1; ci >= 0; ci--)
                        {
                            var cv = _chimeVoices[ci];
                            cv.Phase += Math.Tau * cv.Freq * invRate;
                            chime += (Math.Sin(cv.Phase) + 0.25 * Math.Sin(cv.Phase * 2.002)) * cv.Env;
                            cv.Env *= cv.Decay;
                            if (cv.Env < 0.0008) _chimeVoices.RemoveAt(ci);
                        }
                        s += (float)chime * _chimes;
                    }

                    if (synRain)
                    {
                        float n = NextNoise();
                        _p0 = 0.997f * _p0 + n * 0.025f;
                        _p1 = 0.985f * _p1 + n * 0.028f;
                        _p2 = 0.950f * _p2 + n * 0.024f;
                        float warm = (_p0 + _p1 + _p2) * 0.55f;
                        if (_rnd.NextDouble() < 0.00045)
                        {
                            _rainDrop = 0.09f + (float)_rnd.NextDouble() * 0.08f;
                            _rainDropFreq = 0.07f + (float)_rnd.NextDouble() * 0.08f;
                            _rainDropPhase = 0f;
                        }
                        float drop = 0f;
                        if (_rainDrop > 0.001f)
                        {
                            drop = MathF.Sin(_rainDropPhase) * _rainDrop;
                            _rainDropPhase += _rainDropFreq;
                            _rainDrop *= 0.991f;
                        }
                        s += (warm + drop) * _rain * 0.7f;
                    }

                    if (synFire)
                    {
                        float n = NextNoise();
                        _fireLow = _fireLow * 0.992f + n * 0.042f;
                        if (_rnd.NextDouble() < 0.00038)
                            _firePop = 0.24f + (float)_rnd.NextDouble() * 0.30f;
                        float crackle = 0f;
                        if (_firePop > 0.002f)
                        {
                            crackle = n * _firePop;
                            _firePop *= 0.93f;
                        }
                        s += (_fireLow * 1.15f + crackle * 0.28f) * _fire;
                    }

                    if (synOcean)
                    {
                        _oceanPhase += 0.000015f;
                        if (_oceanPhase > MathF.Tau) _oceanPhase -= MathF.Tau;
                        float wave = 0.25f + 0.75f * MathF.Pow(0.5f + 0.5f * MathF.Sin(_oceanPhase), 1.8f);
                        _oceanLp += (NextNoise() - _oceanLp) * (0.008f + 0.022f * wave);
                        s += _oceanLp * wave * 1.2f * _ocean;
                    }

                    if (synWind)
                    {
                        _windPhase += 0.000016f;
                        if (_windPhase > MathF.Tau) _windPhase -= MathF.Tau;
                        float gust = 0.45f + 0.55f * (0.5f + 0.5f * MathF.Sin(_windPhase));
                        _windLp += (NextNoise() - _windLp) * (0.010f + 0.022f * gust);
                        s += _windLp * gust * 0.85f * _wind;
                    }

                    if (synCafe)
                    {
                        float n = NextNoise();
                        _cafeLp1 += (n - _cafeLp1) * 0.03f;
                        _cafeLp2 += (_cafeLp1 - _cafeLp2) * 0.07f;
                        _cafeMod += 0.000040f;
                        if (_cafeMod > MathF.Tau) _cafeMod -= MathF.Tau;
                        float murmur = (_cafeLp1 - _cafeLp2 * 0.7f) * (0.65f + 0.35f * MathF.Sin(_cafeMod));
                        s += murmur * 1.05f * _cafe;
                    }

                    float outVal = s * master * 0.68f;
                    buffer[i] = float.IsFinite(outVal) ? Math.Clamp(outVal, -0.92f, 0.92f) : 0f;
                }
            }
            return buffer.Length;
        }

        private float NextNoise() => (float)(_rnd.NextDouble() * 2.0 - 1.0);
    }
}
