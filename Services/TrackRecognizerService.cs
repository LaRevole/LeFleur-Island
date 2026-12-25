using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DynamicIsland.Services;

public sealed record RecognizedTrack(
    string Artist,
    string Title,
    string Album = "",
    string ReleaseDate = "",
    string CoverUrl = "",
    string SourceLink = "",
    string Timecode = "",
    string Provider = "")
{
    public string DisplayName => string.IsNullOrWhiteSpace(Artist) ? Title : $"{Artist} — {Title}";
}

public sealed record RecognitionResult(bool Success, RecognizedTrack? Track = null, string Error = "");

public sealed record RecognizedHistoryItem
{
    public string Artist { get; set; } = "";
    public string Title { get; set; } = "";
    public string Album { get; set; } = "";
    public string SourceLink { get; set; } = "";
    public string CoverUrl { get; set; } = "";
    public string Provider { get; set; } = "";
    public DateTime RecognizedAt { get; set; } = DateTime.Now;
}

/// <summary>
/// Shazam-like system audio recognition: captures 5-8s via WASAPI loopback only on demand,
/// downmixes in-memory to mono 16 kHz PCM WAV (~160-250 KB), and submits to AudD or ACRCloud.
/// Uses zero CPU, zero RAM, and zero audio devices while idle.
/// </summary>
public static class TrackRecognizerService
{
    public const int TargetSampleRate = 16000;
    public const int DefaultListenSeconds = 6;
    private const int MaxHistory = 20;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public static string HistoryFilePath =>
        Path.Combine(Path.GetDirectoryName(Settings.FilePath)!, "recognized-tracks.json");

    public static Task<byte[]> RecordLoopbackWavAsync(int seconds = DefaultListenSeconds, CancellationToken ct = default) =>
        RecordAudioWavAsync("system", seconds, ct);

    public static async Task<byte[]> RecordAudioWavAsync(
        string? source,
        int seconds = DefaultListenSeconds,
        CancellationToken ct = default)
    {
        seconds = Math.Clamp(seconds, 4, 12);
        bool useMic = string.Equals(source, "mic", StringComparison.OrdinalIgnoreCase);
        using var deviceEnum = new MMDeviceEnumerator();
        using var device = deviceEnum.GetDefaultAudioEndpoint(
            useMic ? DataFlow.Capture : DataFlow.Render,
            Role.Multimedia);

#pragma warning disable CS0618
        using IWaveIn capture = useMic
            ? new WasapiCapture(device)
            : new WasapiLoopbackCapture(device);
#pragma warning restore CS0618

        using var rawStream = new MemoryStream();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        capture.DataAvailable += (_, e) =>
        {
            if (e.BytesRecorded > 0)
            {
                lock (rawStream) rawStream.Write(e.Buffer, 0, e.BytesRecorded);
            }
        };
        capture.RecordingStopped += (_, _) => done.TrySetResult();

        var fmt = capture.WaveFormat;
        capture.StartRecording();
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(seconds), ct);
        }
        catch (OperationCanceledException) { }
        finally
        {
            try { capture.StopRecording(); } catch { }
            await Task.WhenAny(done.Task, Task.Delay(1000, CancellationToken.None));
        }

        byte[] raw;
        lock (rawStream) raw = rawStream.ToArray();
        if (raw.Length == 0) return [];
        return ConvertToMono16kWav(raw, fmt);
    }

    public static byte[] ConvertToMono16kWav(byte[] rawBytes, WaveFormat sourceFormat)
    {
        if (rawBytes.Length == 0) return [];
        using var input = new RawSourceWaveStream(new MemoryStream(rawBytes), sourceFormat);
        ISampleProvider provider = input.ToSampleProvider();

        if (provider.WaveFormat.Channels == 2)
            provider = new StereoToMonoSampleProvider(provider);
        else if (provider.WaveFormat.Channels > 2)
        {
            var mono = new MultiplexingSampleProvider([provider], 1);
            mono.ConnectInputToOutput(0, 0);
            provider = mono;
        }

        if (provider.WaveFormat.SampleRate != TargetSampleRate)
            provider = new WdlResamplingSampleProvider(provider, TargetSampleRate);

        using var outStream = new MemoryStream();
        var targetFormat = new WaveFormat(TargetSampleRate, 16, 1);
        using (var writer = new WaveFileWriter(outStream, targetFormat))
        {
            var buffer = new float[4096];
            int read;
            while ((read = provider.Read(buffer.AsSpan())) > 0)
                writer.WriteSamples(buffer, 0, read);
        }
        return outStream.ToArray();
    }

    /// <summary>Builds a valid mono 16 kHz 16-bit PCM WAV from raw normalized floats (used by tests &amp; helpers).</summary>
    public static byte[] BuildMono16kWav(float[] samples, int sampleRate = TargetSampleRate)
    {
        using var outStream = new MemoryStream();
        using (var writer = new WaveFileWriter(outStream, new WaveFormat(sampleRate, 16, 1)))
        {
            writer.WriteSamples(samples, 0, samples.Length);
        }
        return outStream.ToArray();
    }

    public static bool HasAudioEnergy(byte[] wavBytes, float minRms = 0.0025f)
    {
        if (wavBytes.Length <= 44) return false;
        long count = 0;
        double sumSq = 0;
        for (int i = 44; i + 1 < wavBytes.Length; i += 2)
        {
            short pcm = BitConverter.ToInt16(wavBytes, i);
            double norm = pcm / 32768.0;
            sumSq += norm * norm;
            count++;
        }
        if (count == 0) return false;
        return Math.Sqrt(sumSq / count) >= minRms;
    }

    public static async Task<RecognitionResult> RecognizeAsync(
        byte[] wavBytes,
        Settings settings,
        CancellationToken ct = default)
    {
        if (wavBytes.Length <= 44)
            return new RecognitionResult(false, Error: L.T("Не удалось записать звук"));
        if (!HasAudioEnergy(wavBytes))
            return new RecognitionResult(false, Error: L.T("Слишком тихо — включите музыку громче"));

        var provider = (settings.TrackRecognizerProvider ?? "audd").Trim().ToLowerInvariant();
        return provider == "acrcloud"
            ? await RecognizeAcrCloudAsync(wavBytes, settings.AcrHost, settings.AcrAccessKey, settings.AcrAccessSecret, ct)
            : await RecognizeAudDAsync(wavBytes, settings.AudDApiKey, ct);
    }

    public static async Task<RecognitionResult> RecognizeAudDAsync(byte[] wavBytes, string? apiKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            return new RecognitionResult(false, Error: L.T("Укажите API-ключ AudD в Настройках"));

        try
        {
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(apiKey.Trim()), "api_token");
            form.Add(new StringContent("apple_music,spotify,deezer"), "return");
            var fileContent = new ByteArrayContent(wavBytes);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
            form.Add(fileContent, "file", "sample.wav");

            using var resp = await Http.PostAsync("https://api.audd.io/", form, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            return ParseAudDResponse(body);
        }
        catch (OperationCanceledException)
        {
            return new RecognitionResult(false, Error: L.T("Распознавание отменено"));
        }
        catch (Exception ex)
        {
            return new RecognitionResult(false, Error: ex.Message);
        }
    }

    public static RecognitionResult ParseAudDResponse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var status = root.TryGetProperty("status", out var st) ? st.GetString() : "";
            if (string.Equals(status, "error", StringComparison.OrdinalIgnoreCase))
            {
                string msg = "API error";
                if (root.TryGetProperty("error", out var err) && err.TryGetProperty("error_message", out var em))
                    msg = em.GetString() ?? msg;
                return new RecognitionResult(false, Error: msg);
            }
            if (!root.TryGetProperty("result", out var res) || res.ValueKind != JsonValueKind.Object)
                return new RecognitionResult(false, Error: L.T("Трек не найден"));

            string artist = GetStr(res, "artist");
            string title = GetStr(res, "title");
            if (string.IsNullOrWhiteSpace(title))
                return new RecognitionResult(false, Error: L.T("Трек не найден"));

            string album = GetStr(res, "album");
            string releaseDate = GetStr(res, "release_date");
            string timecode = GetStr(res, "timecode");
            string link = GetStr(res, "song_link");
            string cover = "";

            if (res.TryGetProperty("spotify", out var sp) && sp.ValueKind == JsonValueKind.Object)
            {
                if (sp.TryGetProperty("album", out var spAlb) && spAlb.TryGetProperty("images", out var imgs)
                    && imgs.ValueKind == JsonValueKind.Array && imgs.GetArrayLength() > 0)
                    cover = GetStr(imgs[0], "url");
                if (string.IsNullOrWhiteSpace(link) && sp.TryGetProperty("external_urls", out var eu))
                    link = GetStr(eu, "spotify");
            }
            if (string.IsNullOrWhiteSpace(cover) && res.TryGetProperty("deezer", out var dz) && dz.ValueKind == JsonValueKind.Object)
            {
                if (dz.TryGetProperty("album", out var dzAlb))
                    cover = GetStr(dzAlb, "cover_medium");
                if (string.IsNullOrWhiteSpace(link))
                    link = GetStr(dz, "link");
            }
            if (string.IsNullOrWhiteSpace(cover) && res.TryGetProperty("apple_music", out var am) && am.ValueKind == JsonValueKind.Object)
            {
                if (am.TryGetProperty("artwork", out var art))
                    cover = GetStr(art, "url").Replace("{w}", "300").Replace("{h}", "300");
                if (string.IsNullOrWhiteSpace(link))
                    link = GetStr(am, "url");
            }

            return new RecognitionResult(true, new RecognizedTrack(artist, title, album, releaseDate, cover, link, timecode, "AudD"));
        }
        catch (Exception ex)
        {
            return new RecognitionResult(false, Error: L.T("Ошибка ответа API: ") + ex.Message);
        }
    }

    public static string ComputeAcrSignature(
        string accessKey,
        string accessSecret,
        string timestamp,
        string httpMethod = "POST",
        string uri = "/v1/identify",
        string dataType = "audio",
        string signatureVersion = "1")
    {
        var stringToSign = $"{httpMethod}\n{uri}\n{accessKey}\n{dataType}\n{signatureVersion}\n{timestamp}";
        using var hmac = new HMACSHA1(Encoding.UTF8.GetBytes(accessSecret));
        return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(stringToSign)));
    }

    public static async Task<RecognitionResult> RecognizeAcrCloudAsync(
        byte[] wavBytes,
        string? host,
        string? accessKey,
        string? accessSecret,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(accessKey) || string.IsNullOrWhiteSpace(accessSecret))
            return new RecognitionResult(false, Error: L.T("Заполните host, access key и secret для ACRCloud"));

        try
        {
            var cleanHost = host.Trim().TrimEnd('/');
            if (!cleanHost.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !cleanHost.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                cleanHost = "https://" + cleanHost;
            var url = cleanHost + "/v1/identify";
            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
            var sig = ComputeAcrSignature(accessKey.Trim(), accessSecret.Trim(), timestamp);

            using var form = new MultipartFormDataContent();
            var sampleContent = new ByteArrayContent(wavBytes);
            sampleContent.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
            form.Add(sampleContent, "sample", "sample.wav");
            form.Add(new StringContent(accessKey.Trim()), "access_key");
            form.Add(new StringContent(wavBytes.Length.ToString()), "sample_bytes");
            form.Add(new StringContent(timestamp), "timestamp");
            form.Add(new StringContent(sig), "signature");
            form.Add(new StringContent("audio"), "data_type");
            form.Add(new StringContent("1"), "signature_version");

            using var resp = await Http.PostAsync(url, form, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            return ParseAcrCloudResponse(body);
        }
        catch (OperationCanceledException)
        {
            return new RecognitionResult(false, Error: L.T("Распознавание отменено"));
        }
        catch (Exception ex)
        {
            return new RecognitionResult(false, Error: ex.Message);
        }
    }

    public static RecognitionResult ParseAcrCloudResponse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("status", out var status))
                return new RecognitionResult(false, Error: L.T("Некорректный ответ ACRCloud"));
            int code = status.TryGetProperty("code", out var c) ? c.GetInt32() : -1;
            if (code == 1001)
                return new RecognitionResult(false, Error: L.T("Трек не найден"));
            if (code != 0)
            {
                var msg = status.TryGetProperty("msg", out var m) ? m.GetString() : "ACRCloud error";
                return new RecognitionResult(false, Error: $"{msg} ({code})");
            }
            if (!root.TryGetProperty("metadata", out var meta)
                || !meta.TryGetProperty("music", out var music)
                || music.ValueKind != JsonValueKind.Array
                || music.GetArrayLength() == 0)
                return new RecognitionResult(false, Error: L.T("Трек не найден"));

            var item = music[0];
            string title = GetStr(item, "title");
            string artist = "";
            if (item.TryGetProperty("artists", out var artists) && artists.ValueKind == JsonValueKind.Array && artists.GetArrayLength() > 0)
                artist = string.Join(", ", artists.EnumerateArray().Select(a => GetStr(a, "name")).Where(n => n.Length > 0));
            string album = item.TryGetProperty("album", out var alb) && alb.ValueKind == JsonValueKind.Object ? GetStr(alb, "name") : "";
            string releaseDate = GetStr(item, "release_date");
            string link = "";
            if (item.TryGetProperty("external_metadata", out var ext) && ext.ValueKind == JsonValueKind.Object)
            {
                if (ext.TryGetProperty("spotify", out var sp) && sp.TryGetProperty("track", out var spt))
                {
                    var id = GetStr(spt, "id");
                    if (id.Length > 0) link = $"https://open.spotify.com/track/{id}";
                }
                else if (ext.TryGetProperty("youtube", out var yt))
                {
                    var vid = GetStr(yt, "vid");
                    if (vid.Length > 0) link = $"https://www.youtube.com/watch?v={vid}";
                }
            }
            return new RecognitionResult(true, new RecognizedTrack(artist, title, album, releaseDate, "", link, "", "ACRCloud"));
        }
        catch (Exception ex)
        {
            return new RecognitionResult(false, Error: L.T("Ошибка ответа API: ") + ex.Message);
        }
    }

    public static List<RecognizedHistoryItem> LoadHistory()
    {
        try
        {
            if (!File.Exists(HistoryFilePath)) return [];
            return JsonSerializer.Deserialize<List<RecognizedHistoryItem>>(File.ReadAllText(HistoryFilePath)) ?? [];
        }
        catch { return []; }
    }

    public static void SaveHistory(List<RecognizedHistoryItem> history)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(HistoryFilePath)!);
            var trimmed = history.Take(MaxHistory).ToList();
            var tmp = HistoryFilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(trimmed, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, HistoryFilePath, overwrite: true);
        }
        catch (Exception ex) { Log.Write("recognizer history save: " + ex.Message); }
    }

    public static void AddToHistory(RecognizedTrack track)
    {
        var list = LoadHistory();
        list.RemoveAll(h => string.Equals(h.Artist, track.Artist, StringComparison.OrdinalIgnoreCase)
                         && string.Equals(h.Title, track.Title, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, new RecognizedHistoryItem
        {
            Artist = track.Artist,
            Title = track.Title,
            Album = track.Album,
            SourceLink = track.SourceLink,
            CoverUrl = track.CoverUrl,
            Provider = track.Provider,
            RecognizedAt = DateTime.Now,
        });
        SaveHistory(list);
    }

    private static string GetStr(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
