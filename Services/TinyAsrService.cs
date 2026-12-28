using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DynamicIsland.Services;

/// <summary>
/// Lazy-loaded native wrapper around the TinyASR v10 C API (<c>tinyasr.dll</c>).
/// Zero RAM overhead while disabled; streams the <c>.tzf</c> model from disk via <c>tinyasr_load_file</c>.
/// </summary>
public sealed class TinyAsrService : IDisposable
{
    public const int TargetSampleRate = 16000;
    public const uint ExpectedApiVersion = 10;

    public sealed record AvailabilityStatus(bool Ready, string Message);

    private const int ErrorBufSize = 512;

    // Function pointer delegates matching tinyasr.h (v10)
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint VersionFn();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr LoadFileFn(byte[] asrPath, byte[] vadPath, byte[] err, nuint errLen);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void FreeModelsFn(IntPtr models);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void SetThreadsFn(IntPtr models, uint threads);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr FileNewFn(IntPtr models, byte[] lang, uint beam, byte[] err, nuint errLen);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void FilePushFn(IntPtr file, float[] pcm, nuint count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void FileFinishFn(IntPtr file);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr FileNextFn(IntPtr file);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void FileFreeFn(IntPtr file);

    private readonly object _sync = new();
    private IntPtr _lib;
    private IntPtr _models;
    private string _loadedKey = "";

    private VersionFn? _version;
    private LoadFileFn? _loadFile;
    private FreeModelsFn? _freeModels;
    private SetThreadsFn? _setThreads;
    private FileNewFn? _fileNew;
    private FilePushFn? _filePush;
    private FileFinishFn? _fileFinish;
    private FileNextFn? _fileNext;
    private FileFreeFn? _fileFree;

    public bool IsLoaded => _models != IntPtr.Zero;

    public static string DefaultDataDir => Path.Combine(
        Path.GetDirectoryName(Settings.FilePath) ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "tinyasr");

    public static string ResolveDllPath(string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath)) return configuredPath.Trim();
        string besideApp = Path.Combine(AppContext.BaseDirectory, "tinyasr.dll");
        if (File.Exists(besideApp)) return besideApp;
        return Path.Combine(DefaultDataDir, "tinyasr.dll");
    }

    public static string NormalizeLanguage(string? lang) => (lang ?? "").Trim().ToLowerInvariant() switch
    {
        "en" or "eng" or "english" => "en",
        "uk" or "ukr" or "ua" or "ukrainian" => "uk",
        _ => "ru",
    };

    public static AvailabilityStatus CheckStatus(string? modelPath, string? vadPath, string? dllPath)
    {
        string resolvedDll = ResolveDllPath(dllPath);
        if (!File.Exists(resolvedDll))
            return new AvailabilityStatus(false, L.T("Не найден tinyasr.dll"));
        if (string.IsNullOrWhiteSpace(modelPath) || !File.Exists(modelPath))
            return new AvailabilityStatus(false, L.T("Не выбрана модель .tzf"));
        if (string.IsNullOrWhiteSpace(vadPath) || !File.Exists(vadPath))
            return new AvailabilityStatus(false, L.T("Не выбран silero_vad.onnx"));
        return new AvailabilityStatus(true, L.T("Готово к работе"));
    }

    /// <summary>Converts 16-bit mono PCM bytes to normalized float32 samples in [-1, 1].</summary>
    public static float[] Pcm16ToFloat(ReadOnlySpan<byte> pcm16Bytes)
    {
        int samples = pcm16Bytes.Length / 2;
        var output = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            short s = (short)(pcm16Bytes[i * 2] | (pcm16Bytes[i * 2 + 1] << 8));
            output[i] = s / 32768f;
        }
        return output;
    }

    /// <summary>Parses a JSON array returned by <c>tinyasr_file_next</c> into clean joined text.</summary>
    internal static string ParseSegmentJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return "";
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return "";
            var parts = new List<string>();
            foreach (var elem in doc.RootElement.EnumerateArray())
            {
                if (elem.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String)
                {
                    string word = t.GetString()?.Trim() ?? "";
                    if (word.Length > 0) parts.Add(word);
                }
            }
            return string.Join(' ', parts);
        }
        catch { return ""; }
    }

    /// <summary>Loads a WAV file and resamples it to 16 kHz mono float32 PCM.</summary>
    public static float[] ReadWavAs16kMono(string wavPath)
    {
        using var reader = new WaveFileReader(wavPath);
        ISampleProvider provider = reader.ToSampleProvider();
        if (provider.WaveFormat.Channels > 1)
            provider = new StereoToMonoSampleProvider(provider);
        if (provider.WaveFormat.SampleRate != TargetSampleRate)
            provider = new WdlResamplingSampleProvider(provider, TargetSampleRate);

        var samples = new List<float>();
        var buffer = new float[TargetSampleRate];
        int read;
        while ((read = provider.Read(buffer.AsSpan())) > 0)
        {
            for (int i = 0; i < read; i++)
                samples.Add(Math.Clamp(buffer[i], -1f, 1f));
        }
        return samples.ToArray();
    }

    /// <summary>Writes normalized float32 16 kHz mono samples to a 16-bit PCM WAV file.</summary>
    public static void WriteWav16kMono(string outputPath, ReadOnlySpan<float> samples)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        using var writer = new WaveFileWriter(outputPath, new WaveFormat(TargetSampleRate, 16, 1));
        var pcm = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++)
        {
            short v = (short)Math.Round(Math.Clamp(samples[i], -1f, 1f) * 32767f);
            pcm[i * 2] = (byte)(v & 0xFF);
            pcm[i * 2 + 1] = (byte)((v >> 8) & 0xFF);
        }
        writer.Write(pcm, 0, pcm.Length);
    }

    /// <summary>Transcribes a WAV file on a background thread.</summary>
    public Task<(string? Text, string? Error)> TranscribeWavFileAsync(
        string wavPath,
        string modelPath,
        string vadPath,
        string? dllPath,
        string language,
        CancellationToken ct = default) =>
        Task.Run(() =>
        {
            if (ct.IsCancellationRequested) return ((string?)null, L.T("Отменено"));
            try
            {
                var pcm = ReadWavAs16kMono(wavPath);
                return TranscribePcmCore(pcm, modelPath, vadPath, dllPath, language);
            }
            catch (Exception ex) { return ((string?)null, ex.Message); }
        }, ct);

    /// <summary>Transcribes 16 kHz mono float32 samples on a background thread.</summary>
    public Task<(string? Text, string? Error)> TranscribePcmAsync(
        float[] pcm16k,
        string modelPath,
        string vadPath,
        string? dllPath,
        string language,
        CancellationToken ct = default) =>
        Task.Run(() =>
        {
            if (ct.IsCancellationRequested) return ((string?)null, L.T("Отменено"));
            return TranscribePcmCore(pcm16k, modelPath, vadPath, dllPath, language);
        }, ct);

    /// <summary>Unloads the active model and releases native memory.</summary>
    public void Unload()
    {
        lock (_sync)
        {
            if (_models != IntPtr.Zero && _freeModels != null)
            {
                try { _freeModels(_models); } catch { }
            }
            _models = IntPtr.Zero;
            _loadedKey = "";

            if (_lib != IntPtr.Zero)
            {
                try { NativeLibrary.Free(_lib); } catch { }
                _lib = IntPtr.Zero;
            }
            _version = null;
            _loadFile = null;
            _freeModels = null;
            _setThreads = null;
            _fileNew = null;
            _filePush = null;
            _fileFinish = null;
            _fileNext = null;
            _fileFree = null;
        }
    }

    public void Dispose() => Unload();

    private (string? Text, string? Error) TranscribePcmCore(
        float[] pcm16k,
        string modelPath,
        string vadPath,
        string? dllPath,
        string language)
    {
        if (pcm16k.Length < TargetSampleRate / 5) // < 200 ms of audio
            return (null, L.T("Слишком короткая запись"));

        string singleLang = NormalizeLanguage(language);
        lock (_sync)
        {
            string? loadErr = EnsureLoadedLocked(modelPath, vadPath, dllPath);
            if (loadErr != null) return (null, loadErr);

            var errBuf = new byte[ErrorBufSize];
            IntPtr file = _fileNew!(_models, NullTerminatedUtf8(singleLang), 0, errBuf, (nuint)errBuf.Length);
            if (file == IntPtr.Zero)
                return (null, ReadCString(errBuf) ?? L.T("Не удалось создать сессию TinyASR"));

            try
            {
                const int chunkSize = TargetSampleRate * 4;
                for (int offset = 0; offset < pcm16k.Length; offset += chunkSize)
                {
                    int len = Math.Min(chunkSize, pcm16k.Length - offset);
                    if (offset == 0 && len == pcm16k.Length)
                    {
                        _filePush!(file, pcm16k, (nuint)len);
                    }
                    else
                    {
                        var slice = new float[len];
                        Array.Copy(pcm16k, offset, slice, 0, len);
                        _filePush!(file, slice, (nuint)len);
                    }
                }

                _fileFinish!(file);

                var sb = new StringBuilder();
                while (true)
                {
                    IntPtr ptr = _fileNext!(file);
                    if (ptr == IntPtr.Zero) break;
                    string? json = Marshal.PtrToStringUTF8(ptr);
                    string segment = ParseSegmentJson(json);
                    if (segment.Length > 0)
                    {
                        if (sb.Length > 0) sb.Append(' ');
                        sb.Append(segment);
                    }
                }

                string result = sb.ToString().Trim();
                return result.Length > 0 ? (result, null) : (null, L.T("Речь не распознана"));
            }
            catch (Exception ex)
            {
                return (null, ex.Message);
            }
            finally
            {
                _fileFree!(file);
            }
        }
    }

    private string? EnsureLoadedLocked(string modelPath, string vadPath, string? dllPath)
    {
        var status = CheckStatus(modelPath, vadPath, dllPath);
        if (!status.Ready) return status.Message;

        string resolvedDll = ResolveDllPath(dllPath);
        string key = $"{resolvedDll}|{modelPath}|{vadPath}";
        if (_models != IntPtr.Zero && string.Equals(_loadedKey, key, StringComparison.OrdinalIgnoreCase))
            return null;

        Unload();

        try
        {
            _lib = NativeLibrary.Load(resolvedDll);
            _version = Bind<VersionFn>("tinyasr_version");
            _loadFile = Bind<LoadFileFn>("tinyasr_load_file");
            _freeModels = Bind<FreeModelsFn>("tinyasr_free");
            _setThreads = Bind<SetThreadsFn>("tinyasr_set_threads");
            _fileNew = Bind<FileNewFn>("tinyasr_file_new");
            _filePush = Bind<FilePushFn>("tinyasr_file_push");
            _fileFinish = Bind<FileFinishFn>("tinyasr_file_finish");
            _fileNext = Bind<FileNextFn>("tinyasr_file_next");
            _fileFree = Bind<FileFreeFn>("tinyasr_file_free");

            uint apiVer = _version();
            if (apiVer < ExpectedApiVersion)
            {
                Unload();
                return L.F("Неподдерживаемая версия tinyasr.dll ({0}, нужна >= {1})", apiVer, ExpectedApiVersion);
            }

            var errBuf = new byte[ErrorBufSize];
            _models = _loadFile(NullTerminatedUtf8(modelPath), NullTerminatedUtf8(vadPath), errBuf, (nuint)errBuf.Length);
            if (_models == IntPtr.Zero)
            {
                string reason = ReadCString(errBuf) ?? L.T("Ошибка загрузки модели");
                Unload();
                return reason;
            }

            uint threads = (uint)Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
            _setThreads(_models, threads);
            _loadedKey = key;
            Log.Write($"tinyasr: loaded {Path.GetFileName(modelPath)} (api v{apiVer}, threads={threads})");
            return null;
        }
        catch (Exception ex)
        {
            Unload();
            return ex.Message;
        }
    }

    private T Bind<T>(string exportName) where T : Delegate
    {
        IntPtr proc = NativeLibrary.GetExport(_lib, exportName);
        return Marshal.GetDelegateForFunctionPointer<T>(proc);
    }

    private static byte[] NullTerminatedUtf8(string value)
    {
        int len = Encoding.UTF8.GetByteCount(value);
        var buf = new byte[len + 1];
        Encoding.UTF8.GetBytes(value, 0, value.Length, buf, 0);
        return buf;
    }

    private static string? ReadCString(byte[] buf)
    {
        int zero = Array.IndexOf(buf, (byte)0);
        int len = zero >= 0 ? zero : buf.Length;
        return len > 0 ? Encoding.UTF8.GetString(buf, 0, len).Trim() : null;
    }
}
