using System.IO;
using NAudio.Wave;

namespace DynamicIsland.Services;

/// <summary>
/// Lightweight energy-gated microphone listener for hands-free wake-word activation.
/// Only emits buffered 16 kHz mono float32 utterances after speech energy rises above threshold
/// and pauses — zero ASR/ONNX CPU usage during silence.
/// </summary>
public sealed class VoiceWakeService : IDisposable
{
    public const int SampleRate = TinyAsrService.TargetSampleRate;
    private const int ChunkMs = 60;
    private const int PreRollBytes = SampleRate * 2 * 300 / 1000; // 300 ms pre-roll
    private const float MinSpeechRms = 0.022f;
    private const float MaxOnsetRms = 0.16f;
    private const int MinSpeechMs = 180;
    private const int EndSilenceMs = 380;
    private const int MaxUtteranceMs = 3000;

    private readonly object _sync = new();
    private WaveIn? _waveIn;
    private MemoryStream? _utterance;
    private readonly Queue<byte[]> _preRoll = new();
    private int _preRollBytes;
    private bool _inSpeech;
    private int _speechMs;
    private int _silenceMs;
    private int _totalSpeechMs;
    private float _noiseFloor = 0.008f;
    private float _peakRms;
    private float _activeOnsetThreshold = MinSpeechRms;

    public bool IsRunning => _waveIn != null;
    public volatile bool IsMuted;

    public event Action<float[]>? UtteranceCaptured;

    public bool Start(out string? error)
    {
        error = null;
        lock (_sync)
        {
            if (_waveIn != null) return true;
            try
            {
                _utterance = new MemoryStream(SampleRate * 2 * 5);
                var wi = new WaveIn
                {
                    WaveFormat = new WaveFormat(SampleRate, 16, 1),
                    BufferMilliseconds = ChunkMs,
                };
                wi.DataAvailable += OnDataAvailable;
                wi.StartRecording();
                _waveIn = wi;
                Log.Write("wake: listener started");
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                StopLocked();
                Log.Write("wake: failed to start: " + ex.Message);
                return false;
            }
        }
    }

    public void Stop()
    {
        lock (_sync) StopLocked();
    }

    public void Dispose() => Stop();

    public static float ComputeRms(ReadOnlySpan<byte> pcm16)
    {
        int count = pcm16.Length / 2;
        if (count == 0) return 0f;
        double sumSq = 0;
        for (int i = 0; i < count; i++)
        {
            short s = (short)(pcm16[i * 2] | (pcm16[i * 2 + 1] << 8));
            double norm = s / 32768.0;
            sumSq += norm * norm;
        }
        return (float)Math.Sqrt(sumSq / count);
    }

    /// <summary>Computes adaptive speech-onset threshold above an estimated background noise floor (e.g. music playback).</summary>
    internal static float ComputeOnsetThreshold(float noiseFloor) =>
        Math.Clamp(Math.Max(MinSpeechRms, noiseFloor * 2.3f), MinSpeechRms, MaxOnsetRms);

    /// <summary>Computes end-of-speech silence threshold relative to both the noise floor and the utterance peak.</summary>
    internal static float ComputeKeepThreshold(float onsetThreshold, float peakRms) =>
        Math.Max(onsetThreshold * 0.85f, peakRms * 0.28f);

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (IsMuted || e.BytesRecorded <= 0)
        {
            lock (_sync) ResetSegmentLocked();
            return;
        }

        byte[]? readyBytes = null;
        int chunkMs = Math.Max(10, e.BytesRecorded * 1000 / (SampleRate * 2));
        float rms = ComputeRms(e.Buffer.AsSpan(0, e.BytesRecorded));

        lock (_sync)
        {
            if (_utterance == null) return;

            if (!_inSpeech)
            {
                // Track ambient noise floor (fast drop on quiet, slow rise on steady music/fan noise).
                if (rms < _noiseFloor)
                    _noiseFloor = _noiseFloor * 0.65f + rms * 0.35f;
                else if (rms < _noiseFloor * 1.8f)
                    _noiseFloor = _noiseFloor * 0.96f + rms * 0.04f;
                _noiseFloor = Math.Clamp(_noiseFloor, 0.002f, 0.08f);

                float onsetThreshold = ComputeOnsetThreshold(_noiseFloor);
                bool voiced = rms >= onsetThreshold;

                var copy = new byte[e.BytesRecorded];
                Buffer.BlockCopy(e.Buffer, 0, copy, 0, e.BytesRecorded);
                _preRoll.Enqueue(copy);
                _preRollBytes += copy.Length;
                while (_preRollBytes > PreRollBytes && _preRoll.Count > 1)
                    _preRollBytes -= _preRoll.Dequeue().Length;

                if (voiced)
                {
                    _speechMs += chunkMs;
                    if (_speechMs >= MinSpeechMs)
                    {
                        _inSpeech = true;
                        _silenceMs = 0;
                        _totalSpeechMs = _speechMs;
                        _activeOnsetThreshold = onsetThreshold;
                        _peakRms = rms;
                        _utterance.SetLength(0);
                        while (_preRoll.Count > 0)
                        {
                            var pr = _preRoll.Dequeue();
                            _utterance.Write(pr, 0, pr.Length);
                        }
                        _preRollBytes = 0;
                    }
                }
                else
                {
                    _speechMs = 0;
                }
            }
            else
            {
                _utterance.Write(e.Buffer, 0, e.BytesRecorded);
                _totalSpeechMs += chunkMs;
                if (rms > _peakRms) _peakRms = rms;
                bool voiced = rms >= ComputeKeepThreshold(_activeOnsetThreshold, _peakRms);
                if (voiced) _silenceMs = 0;
                else _silenceMs += chunkMs;

                if (_silenceMs >= EndSilenceMs || _totalSpeechMs >= MaxUtteranceMs)
                {
                    if (_utterance.Length >= SampleRate * 2 / 3) // >= ~330 ms
                        readyBytes = _utterance.ToArray();
                    ResetSegmentLocked();
                }
            }
        }

        if (readyBytes != null)
            UtteranceCaptured?.Invoke(TinyAsrService.Pcm16ToFloat(readyBytes));
    }

    private void ResetSegmentLocked()
    {
        _inSpeech = false;
        _speechMs = 0;
        _silenceMs = 0;
        _totalSpeechMs = 0;
        _peakRms = 0;
        _utterance?.SetLength(0);
        _preRoll.Clear();
        _preRollBytes = 0;
    }

    private void StopLocked()
    {
        try { _waveIn?.StopRecording(); } catch { }
        try { _waveIn?.Dispose(); } catch { }
        _waveIn = null;
        ResetSegmentLocked();
        _utterance?.Dispose();
        _utterance = null;
    }
}
