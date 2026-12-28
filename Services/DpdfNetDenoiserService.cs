using System.Globalization;
using System.IO;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace DynamicIsland.Services;

/// <summary>
/// Optional lazy-loaded DPDFNet ONNX speech enhancer (16 kHz causal streaming).
/// Runs strictly on CPU with zero RAM overhead while disabled; removes background voices,
/// street traffic and fan noise before TinyASR recognition.
/// </summary>
public sealed class DpdfNetDenoiserService : IDisposable
{
    public const int SampleRate = 16000;
    public const int FftSize = 320;
    public const int HopSize = 160;
    public const int FreqBins = FftSize / 2 + 1; // 161

    private const int RadixA = 5;
    private const int RadixB = 64; // RadixA * RadixB == FftSize (320)

    private static readonly float[] VorbisWindow = BuildVorbisWindow(FftSize);
    private static readonly int[] BitRev64 = BuildBitRev64();
    private static readonly float[] Cos64 = BuildUnitCircle(RadixB, cos: true);
    private static readonly float[] Sin64 = BuildUnitCircle(RadixB, cos: false);
    private static readonly float[] TwCos320 = BuildUnitCircle(FftSize, cos: true);
    private static readonly float[] TwSin320 = BuildUnitCircle(FftSize, cos: false);

    private readonly object _sync = new();
    private InferenceSession? _session;
    private string _loadedPath = "";
    private string _inSpecName = "";
    private string _inStateName = "";
    private string _outSpecName = "";
    private string _outStateName = "";
    private int[] _specShape = [1, 1, FreqBins, 2];
    private float[] _initState = [];

    public bool IsLoaded => _session != null;

    public static string? ResolveModelPath(string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath)) return configuredPath.Trim();
        foreach (string name in new[] { "baseline.onnx", "dpdfnet_baseline.onnx", "dpdfnet2.onnx", "dpdfnet4.onnx" })
        {
            string beside = Path.Combine(AppContext.BaseDirectory, name);
            if (File.Exists(beside)) return beside;
            string data = Path.Combine(TinyAsrService.DefaultDataDir, name);
            if (File.Exists(data)) return data;
        }
        return null;
    }

    public static (bool Ready, string Message) CheckStatus(string? configuredPath)
    {
        string? path = ResolveModelPath(configuredPath);
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return (false, L.T("Не выбрана модель DPDFNet (.onnx)"));
        return (true, L.F("Готово: {0}", Path.GetFileName(path)));
    }

    /// <summary>Enhances a 16 kHz mono float32 utterance in place-safe copy. Returns original on failure.</summary>
    public (float[] Audio, string? Error) Enhance(float[] pcm16k, string? modelPath)
    {
        if (pcm16k.Length < FftSize) return (pcm16k, null);
        lock (_sync)
        {
            string? err = EnsureLoadedLocked(modelPath);
            if (err != null) return (pcm16k, err);

            try
            {
                var sess = _session!;
                var state = (float[])_initState.Clone();
                var inBuf = new float[FftSize];
                var framed = new float[FftSize];
                var specRe = new float[FreqBins];
                var specIm = new float[FreqBins];
                var specIn = new float[FreqBins * 2];
                var outTime = new float[FftSize];
                var olaTail = new float[HopSize];

                int origLen = pcm16k.Length;
                int totalFrames = (origLen + HopSize - 1) / HopSize + 1;
                var padded = new float[totalFrames * HopSize + HopSize];
                Array.Copy(pcm16k, 0, padded, HopSize, origLen);

                var output = new float[totalFrames * HopSize];

                var specTensor = new DenseTensor<float>(specIn, _specShape);
                var stateTensor = new DenseTensor<float>(state, [state.Length]);
                var inputs = new List<NamedOnnxValue>(2)
                {
                    NamedOnnxValue.CreateFromTensor(_inSpecName, specTensor),
                    NamedOnnxValue.CreateFromTensor(_inStateName, stateTensor),
                };

                for (int frame = 0; frame < totalFrames; frame++)
                {
                    int pos = frame * HopSize;
                    Array.Copy(padded, pos, inBuf, 0, FftSize);
                    for (int i = 0; i < FftSize; i++)
                        framed[i] = inBuf[i] * VorbisWindow[i];

                    ForwardRealDft(framed, specRe, specIm);
                    for (int k = 0; k < FreqBins; k++)
                    {
                        specIn[k * 2] = specRe[k];
                        specIn[k * 2 + 1] = specIm[k];
                    }

                    using var results = sess.Run(inputs);
                    var outSpec = results.First(r => r.Name == _outSpecName).AsTensor<float>().ToDenseTensor().Buffer.Span;
                    var nextState = results.First(r => r.Name == _outStateName).AsTensor<float>().ToDenseTensor().Buffer.Span;
                    int copyState = Math.Min(state.Length, nextState.Length);
                    nextState[..copyState].CopyTo(state);

                    for (int k = 0; k < FreqBins; k++)
                    {
                        specRe[k] = outSpec[k * 2];
                        specIm[k] = outSpec[k * 2 + 1];
                    }

                    InverseRealDft(specRe, specIm, outTime);
                    for (int i = 0; i < HopSize; i++)
                        output[pos + i] = Math.Clamp(olaTail[i] + outTime[i] * VorbisWindow[i], -1f, 1f);
                    for (int i = 0; i < HopSize; i++)
                        olaTail[i] = outTime[HopSize + i] * VorbisWindow[HopSize + i];
                }

                // Compensate for the 1-hop causal framing lead.
                var trimmed = new float[origLen];
                int copyStart = Math.Min(HopSize, Math.Max(0, output.Length - origLen));
                Array.Copy(output, copyStart, trimmed, 0, Math.Min(origLen, output.Length - copyStart));
                return (trimmed, null);
            }
            catch (Exception ex)
            {
                Log.Write("dpdfnet enhance: " + ex.Message);
                return (pcm16k, ex.Message);
            }
        }
    }

    public void Unload()
    {
        lock (_sync)
        {
            _session?.Dispose();
            _session = null;
            _loadedPath = "";
            _initState = [];
        }
    }

    public void Dispose() => Unload();

    private string? EnsureLoadedLocked(string? configuredPath)
    {
        string? path = ResolveModelPath(configuredPath);
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return L.T("Не выбрана модель DPDFNet (.onnx)");

        if (_session != null && string.Equals(_loadedPath, path, StringComparison.OrdinalIgnoreCase))
            return null;

        Unload();

        try
        {
            var opts = new SessionOptions
            {
                IntraOpNumThreads = 1,
                InterOpNumThreads = 1,
                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            };
            var session = new InferenceSession(path, opts);
            var inKeys = session.InputMetadata.Keys.ToList();
            var outKeys = session.OutputMetadata.Keys.ToList();
            if (inKeys.Count < 2 || outKeys.Count < 2)
            {
                session.Dispose();
                return L.T("Неподдерживаемая сигнатура ONNX модели DPDFNet");
            }

            var meta = session.ModelMetadata.CustomMetadataMap;
            int stateSize = int.Parse(meta["state_size"], CultureInfo.InvariantCulture);
            int erbSize = int.Parse(meta["erb_norm_state_size"], CultureInfo.InvariantCulture);
            int specSize = int.Parse(meta["spec_norm_state_size"], CultureInfo.InvariantCulture);
            float[] erbInit = ParseFloatList(meta["erb_norm_init"]);
            float[] specInit = ParseFloatList(meta["spec_norm_init"]);

            var initState = new float[stateSize];
            Array.Copy(erbInit, 0, initState, 0, Math.Min(erbSize, erbInit.Length));
            Array.Copy(specInit, 0, initState, erbSize, Math.Min(specSize, specInit.Length));

            _inSpecName = inKeys[0];
            _inStateName = inKeys[1];
            _outSpecName = outKeys[0];
            _outStateName = outKeys[1];

            int rank = session.InputMetadata[_inSpecName].Dimensions.Length;
            _specShape = rank == 3 ? [1, FreqBins, 2] : [1, 1, FreqBins, 2];

            _initState = initState;
            _session = session;
            _loadedPath = path;
            Log.Write($"dpdfnet: loaded {Path.GetFileName(path)} (state={stateSize}, specRank={rank})");
            return null;
        }
        catch (Exception ex)
        {
            Unload();
            return ex.Message;
        }
    }

    internal static float[] BuildVorbisWindow(int n)
    {
        var w = new float[n];
        for (int i = 0; i < n; i++)
        {
            double s = Math.Sin(Math.PI * (i + 0.5) / n);
            w[i] = (float)Math.Sin(0.5 * Math.PI * s * s);
        }
        return w;
    }

    /// <summary>Fast mixed-radix 320-point (5 × 64) forward real FFT using stackalloc buffers.</summary>
    internal static void ForwardRealDft(ReadOnlySpan<float> time, Span<float> re, Span<float> im)
    {
        Span<float> subRe = stackalloc float[RadixA * RadixB];
        Span<float> subIm = stackalloc float[RadixA * RadixB];

        for (int r = 0; r < RadixA; r++)
        {
            Span<float> br = subRe.Slice(r * RadixB, RadixB);
            Span<float> bi = subIm.Slice(r * RadixB, RadixB);
            for (int m = 0; m < RadixB; m++)
            {
                br[m] = time[RadixA * m + r];
                bi[m] = 0f;
            }
            Fft64(br, bi, inverse: false);
        }

        for (int k = 0; k < FreqBins; k++)
        {
            int j = k & (RadixB - 1);
            float sr = subRe[j];
            float si = subIm[j];
            for (int r = 1; r < RadixA; r++)
            {
                int p = (k * r) % FftSize;
                float wr = TwCos320[p];
                float wi = -TwSin320[p];
                float fr = subRe[r * RadixB + j];
                float fi = subIm[r * RadixB + j];
                sr += wr * fr - wi * fi;
                si += wr * fi + wi * fr;
            }
            re[k] = sr;
            im[k] = si;
        }
    }

    /// <summary>Fast mixed-radix 320-point (5 × 64) inverse real FFT using Hermitian symmetry.</summary>
    internal static void InverseRealDft(ReadOnlySpan<float> re, ReadOnlySpan<float> im, Span<float> time)
    {
        Span<float> fullRe = stackalloc float[FftSize];
        Span<float> fullIm = stackalloc float[FftSize];
        for (int k = 0; k < FreqBins; k++)
        {
            fullRe[k] = re[k];
            fullIm[k] = im[k];
        }
        for (int k = 1; k < FreqBins - 1; k++)
        {
            fullRe[FftSize - k] = re[k];
            fullIm[FftSize - k] = -im[k];
        }

        Span<float> subRe = stackalloc float[RadixA * RadixB];
        Span<float> subIm = stackalloc float[RadixA * RadixB];
        for (int r = 0; r < RadixA; r++)
        {
            Span<float> br = subRe.Slice(r * RadixB, RadixB);
            Span<float> bi = subIm.Slice(r * RadixB, RadixB);
            for (int m = 0; m < RadixB; m++)
            {
                int idx = RadixA * m + r;
                br[m] = fullRe[idx];
                bi[m] = fullIm[idx];
            }
            Fft64(br, bi, inverse: true);
        }

        const float invN = 1f / FftSize;
        for (int n = 0; n < FftSize; n++)
        {
            int j = n & (RadixB - 1);
            float sr = subRe[j];
            for (int r = 1; r < RadixA; r++)
            {
                int p = (n * r) % FftSize;
                float wr = TwCos320[p];
                float wi = TwSin320[p];
                float fr = subRe[r * RadixB + j];
                float fi = subIm[r * RadixB + j];
                sr += wr * fr - wi * fi;
            }
            time[n] = sr * invN;
        }
    }

    private static void Fft64(Span<float> re, Span<float> im, bool inverse)
    {
        for (int i = 0; i < RadixB; i++)
        {
            int j = BitRev64[i];
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (int len = 2; len <= RadixB; len <<= 1)
        {
            int half = len >> 1;
            int step = RadixB / len;
            for (int start = 0; start < RadixB; start += len)
            {
                for (int k = 0; k < half; k++)
                {
                    int tw = k * step;
                    float wr = Cos64[tw];
                    float wi = inverse ? Sin64[tw] : -Sin64[tw];
                    int a = start + k;
                    int b = a + half;
                    float tr = wr * re[b] - wi * im[b];
                    float ti = wr * im[b] + wi * re[b];
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                }
            }
        }
    }

    private static int[] BuildBitRev64()
    {
        var rev = new int[RadixB];
        for (int i = 0; i < RadixB; i++)
        {
            int x = i, r = 0;
            for (int b = 0; b < 6; b++)
            {
                r = (r << 1) | (x & 1);
                x >>= 1;
            }
            rev[i] = r;
        }
        return rev;
    }

    private static float[] BuildUnitCircle(int n, bool cos)
    {
        var table = new float[n];
        double scale = 2.0 * Math.PI / n;
        for (int k = 0; k < n; k++)
            table[k] = (float)(cos ? Math.Cos(scale * k) : Math.Sin(scale * k));
        return table;
    }

    private static float[] ParseFloatList(string csv) =>
        csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
           .Select(s => float.Parse(s, CultureInfo.InvariantCulture))
           .ToArray();
}
