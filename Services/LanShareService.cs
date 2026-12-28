using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace DynamicIsland.Services;

/// <summary>
/// Temporary, token-protected HTTP/1.1 file server on the local network (LAN/Wi-Fi)
/// so files from the Island shelf can be downloaded on a phone by scanning a QR code.
/// Zero idle overhead; stops automatically on expiry, manual stop, or app shutdown.
/// </summary>
public sealed class LanShareService : IDisposable
{
    public static readonly TimeSpan DefaultDuration = TimeSpan.FromMinutes(10);
    private const int MaxHeaderBytes = 8192;
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public sealed record SharedEntry(string FullPath, string DisplayName, bool IsDirectory, long SizeBytes);

    public sealed record ShareSession(
        string Url,
        string Token,
        int Port,
        string HostIp,
        DateTime ExpiresAtUtc,
        IReadOnlyList<SharedEntry> Entries);

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private ShareSession? _session;
    private int _downloads;
    private bool _autoStopAfterDownload;
    private string _receiveDir = DropProtocol.DefaultReceiveDir;
    private readonly object _sync = new();

    public bool IsRunning => _listener != null && _session != null && DateTime.UtcNow < _session.ExpiresAtUtc;
    public ShareSession? Current => IsRunning ? _session : null;
    public int DownloadCount => Volatile.Read(ref _downloads);
    public bool AutoStopAfterDownload { get => _autoStopAfterDownload; set => _autoStopAfterDownload = value; }
    public string ReceiveDir { get => _receiveDir; set => _receiveDir = string.IsNullOrWhiteSpace(value) ? DropProtocol.DefaultReceiveDir : value; }

    public event Action? Changed;
    public event Action<string>? FileUploaded;

    /// <summary>Lists all active non-loopback IPv4 network adapters so the user can choose Wi-Fi vs VPN.</summary>
    public static List<(string Name, string Ip)> ListLanAdapters()
    {
        var list = new List<(string Name, string Ip)>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var b = ua.Address.GetAddressBytes();
                    if (b[0] == 127 || (b[0] == 169 && b[1] == 254)) continue;
                    list.Add((ni.Name, ua.Address.ToString()));
                }
            }
        }
        catch { }
        return list;
    }

    /// <summary>Downloads a file or archive from another LFI LAN share URL into <paramref name="destDir"/>.</summary>
    public static async Task<(string? FilePath, string? Error)> DownloadFromUrlAsync(
        string rawUrl, string destDir, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(rawUrl?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp)
            return (null, L.T("Укажите корректную ссылку http://…"));

        // Allow only private/loopback LAN addresses for safety.
        if (IPAddress.TryParse(uri.Host, out var ip))
        {
            var b = ip.GetAddressBytes();
            bool isLan = IPAddress.IsLoopback(ip)
                || b[0] == 10
                || (b[0] == 172 && b[1] is >= 16 and <= 31)
                || (b[0] == 192 && b[1] == 168);
            if (!isLan)
                return (null, L.T("Разрешены только локальные адреса (LAN)"));
        }

        // If user pasted the share root page URL, download all.zip? No: inspect HTML first or follow f/0.
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            var targetUri = uri;
            if (!uri.AbsolutePath.Contains("/f/", StringComparison.Ordinal)
                && !uri.AbsolutePath.EndsWith("all.zip", StringComparison.OrdinalIgnoreCase))
            {
                var html = await http.GetStringAsync(uri, ct).ConfigureAwait(false);
                if (html.Contains("href=\"all.zip\"", StringComparison.Ordinal))
                    targetUri = new Uri(uri, "all.zip");
                else if (html.Contains("href=\"f/0\"", StringComparison.Ordinal))
                    targetUri = new Uri(uri, "f/0");
            }

            using var resp = await http.GetAsync(targetUri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return (null, $"HTTP {(int)resp.StatusCode}");

            var fileName = ExtractFileName(resp.Content.Headers.ContentDisposition?.FileNameStar
                                           ?? resp.Content.Headers.ContentDisposition?.FileName
                                           ?? Path.GetFileName(targetUri.AbsolutePath));
            var destPath = DropProtocol.GetUniqueDestPath(destDir, fileName);
            var tmpPath = destPath + ".lfipart";
            long? total = resp.Content.Headers.ContentLength;
            long received = 0;

            await using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var dst = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
            {
                var buf = new byte[65536];
                int n;
                while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    received += n;
                    if (total is > 0) progress?.Report(Math.Clamp((double)received / total.Value, 0, 1));
                }
            }
            File.Move(tmpPath, destPath, overwrite: true);
            return (destPath, null);
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }

    private static string ExtractFileName(string raw)
    {
        var s = raw.Trim().Trim('"');
        if (s.StartsWith("UTF-8''", StringComparison.OrdinalIgnoreCase))
            s = Uri.UnescapeDataString(s[7..]);
        return DropProtocol.SanitizeFileName(s);
    }

    /// <summary>Returns the preferred local LAN IPv4 address for sharing (no packets sent).</summary>
    public static string? DetectLanIp()
    {
        try
        {
            // UDP Connect doesn't transmit anything; Windows selects the outbound LAN interface.
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0);
            s.Connect("8.8.8.8", 65530);
            if (s.LocalEndPoint is IPEndPoint ep && ep.Address.AddressFamily == AddressFamily.InterNetwork
                && !IPAddress.IsLoopback(ep.Address))
                return ep.Address.ToString();
        }
        catch { }

        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var bytes = ua.Address.GetAddressBytes();
                    if (bytes[0] == 127 || (bytes[0] == 169 && bytes[1] == 254)) continue;
                    return ua.Address.ToString();
                }
            }
        }
        catch { }
        return null;
    }

    public static string GenerateToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    /// <summary>Starts sharing the given existing files/folders on the local network for <paramref name="duration"/>.</summary>
    public (ShareSession? Session, string? Error) Start(
        IEnumerable<string> paths,
        TimeSpan? duration = null,
        string? hostIpOverride = null,
        int port = 0)
    {
        Stop();

        var entries = new List<SharedEntry>();
        foreach (var raw in paths)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var full = Path.GetFullPath(raw);
            if (File.Exists(full))
            {
                entries.Add(new SharedEntry(full, Path.GetFileName(full), IsDirectory: false, new FileInfo(full).Length));
            }
            else if (Directory.Exists(full))
            {
                var name = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                entries.Add(new SharedEntry(full, string.IsNullOrEmpty(name) ? "folder" : name, IsDirectory: true, 0));
            }
        }

        if (entries.Count == 0)
            return (null, L.T("Нет доступных файлов для отправки"));

        var hostIp = hostIpOverride ?? DetectLanIp();
        if (string.IsNullOrWhiteSpace(hostIp))
            return (null, L.T("Не найден локальный IP (проверьте Wi-Fi или сеть)"));

        var token = GenerateToken();
        var ttl = duration ?? DefaultDuration;
        var bindAddr = string.Equals(hostIpOverride, "127.0.0.1", StringComparison.Ordinal)
            ? IPAddress.Loopback
            : IPAddress.Any;

        try
        {
            var listener = new TcpListener(bindAddr, port);
            listener.Start();
            int actualPort = ((IPEndPoint)listener.LocalEndpoint).Port;
            var url = $"http://{hostIp}:{actualPort}/s/{token}/";
            var session = new ShareSession(url, token, actualPort, hostIp, DateTime.UtcNow + ttl, entries);

            lock (_sync)
            {
                _listener = listener;
                _session = session;
                _downloads = 0;
                _cts = new CancellationTokenSource();
            }

            var ct = _cts.Token;
            _ = AcceptLoopAsync(listener, ct);
            _ = AutoStopAsync(session.ExpiresAtUtc, ct);
            Log.Write($"lan-share: serving {entries.Count} item(s) on {hostIp}:{actualPort}");
            Changed?.Invoke();
            return (session, null);
        }
        catch (Exception ex)
        {
            Log.Write("lan-share start failed: " + ex.Message);
            return (null, ex.Message);
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        TcpListener? listener;
        bool hadSession;
        lock (_sync)
        {
            cts = _cts;
            listener = _listener;
            hadSession = _session != null;
            _cts = null;
            _listener = null;
            _session = null;
        }
        try { cts?.Cancel(); } catch { }
        try { listener?.Stop(); } catch { }
        try { cts?.Dispose(); } catch { }
        if (hadSession)
        {
            Log.Write("lan-share: stopped");
            Changed?.Invoke();
        }
    }

    public void Dispose() => Stop();

    private async Task AutoStopAsync(DateTime expiresAtUtc, CancellationToken ct)
    {
        var delay = expiresAtUtc - DateTime.UtcNow;
        if (delay > TimeSpan.Zero)
        {
            try { await Task.Delay(delay, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
        if (!ct.IsCancellationRequested) Stop();
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false); }
            catch { break; }
            _ = HandleClientAsync(client, ct);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            client.ReceiveTimeout = 5000;
            client.SendTimeout = 30000;
            try
            {
                await using var stream = client.GetStream();
                var req = await ReadRequestLineAsync(stream, ct).ConfigureAwait(false);
                if (req == null) return;

                var (method, rawPath, reqHeaders, bodyStart, contentLength) = req.Value;
                if (method is not ("GET" or "HEAD" or "POST"))
                {
                    await WriteTextAsync(stream, 405, "Method Not Allowed", "text/plain", "Method Not Allowed", headOnly: true, ct).ConfigureAwait(false);
                    return;
                }

                bool headOnly = method == "HEAD";
                var path = rawPath;
                int q = path.IndexOf('?');
                if (q >= 0) path = path[..q];

                var session = Current;
                if (session == null || !path.StartsWith("/s/", StringComparison.Ordinal))
                {
                    await WriteTextAsync(stream, 404, "Not Found", "text/plain; charset=utf-8", "Link expired", headOnly, ct).ConfigureAwait(false);
                    return;
                }

                var rest = path[3..];
                int slash = rest.IndexOf('/');
                var providedToken = slash >= 0 ? rest[..slash] : rest;
                var sub = slash >= 0 ? rest[(slash + 1)..] : "";

                if (!FixedTokenEquals(session.Token, providedToken))
                {
                    await WriteTextAsync(stream, 404, "Not Found", "text/plain; charset=utf-8", "Not found", headOnly, ct).ConfigureAwait(false);
                    return;
                }

                if (sub.Length == 0 || sub == "index.html")
                {
                    var html = BuildDownloadPageHtml(session);
                    await WriteTextAsync(stream, 200, "OK", "text/html; charset=utf-8", html, headOnly, ct).ConfigureAwait(false);
                    return;
                }

                if (method == "POST" && sub == "upload")
                {
                    await HandlePhoneUploadAsync(stream, reqHeaders, bodyStart, contentLength, ct).ConfigureAwait(false);
                    return;
                }

                if (sub == "all.zip")
                {
                    await SendZipAsync(stream, session.Entries, headOnly, ct).ConfigureAwait(false);
                    return;
                }

                if (sub.StartsWith("f/", StringComparison.Ordinal) && int.TryParse(sub[2..], out int idx)
                    && idx >= 0 && idx < session.Entries.Count)
                {
                    var entry = session.Entries[idx];
                    if (entry.IsDirectory)
                        await SendZipAsync(stream, [entry], headOnly, ct).ConfigureAwait(false);
                    else
                        await SendFileAsync(stream, entry, headOnly, ct).ConfigureAwait(false);
                    return;
                }

                await WriteTextAsync(stream, 404, "Not Found", "text/plain; charset=utf-8", "Not found", headOnly, ct).ConfigureAwait(false);
            }
            catch { }
        }
    }

    private async Task SendFileAsync(NetworkStream stream, SharedEntry entry, bool headOnly, CancellationToken ct)
    {
        if (!File.Exists(entry.FullPath))
        {
            await WriteTextAsync(stream, 404, "Not Found", "text/plain", "File removed", headOnly, ct).ConfigureAwait(false);
            return;
        }

        await using var fs = new FileStream(entry.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, useAsync: true);
        var disposition = BuildContentDisposition(entry.DisplayName);
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 200 OK\r\n" +
            $"Content-Type: application/octet-stream\r\n" +
            $"Content-Disposition: {disposition}\r\n" +
            $"Content-Length: {fs.Length}\r\n" +
            $"X-Content-Type-Options: nosniff\r\n" +
            $"Connection: close\r\n\r\n");
        await stream.WriteAsync(head, ct).ConfigureAwait(false);

        if (!headOnly)
        {
            await fs.CopyToAsync(stream, 65536, ct).ConfigureAwait(false);
            Interlocked.Increment(ref _downloads);
            Changed?.Invoke();
            if (_autoStopAfterDownload)
                _ = Task.Run(async () => { await Task.Delay(800); Stop(); });
        }
    }

    private async Task HandlePhoneUploadAsync(
        NetworkStream stream, Dictionary<string, string> headers, byte[] alreadyRead, long contentLength, CancellationToken ct)
    {
        // Cap single phone upload to 512 MB.
        const long maxUpload = 512L * 1024 * 1024;
        if (contentLength <= 0 || contentLength > maxUpload)
        {
            await WriteTextAsync(stream, 400, "Bad Request", "text/plain; charset=utf-8", "Invalid file size", false, ct).ConfigureAwait(false);
            return;
        }

        string rawName = "upload.bin";
        if (headers.TryGetValue("x-file-name", out var hdrName) && !string.IsNullOrWhiteSpace(hdrName))
            rawName = Uri.UnescapeDataString(hdrName);

        var destPath = DropProtocol.GetUniqueDestPath(_receiveDir, rawName);
        var tmpPath = destPath + ".lfipart";
        long remaining = contentLength;
        try
        {
            await using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
            {
                if (alreadyRead.Length > 0 && remaining > 0)
                {
                    int take = (int)Math.Min(alreadyRead.Length, remaining);
                    await fs.WriteAsync(alreadyRead.AsMemory(0, take), ct).ConfigureAwait(false);
                    remaining -= take;
                }
                var buf = new byte[65536];
                while (remaining > 0)
                {
                    int n = await stream.ReadAsync(buf.AsMemory(0, (int)Math.Min(buf.Length, remaining)), ct).ConfigureAwait(false);
                    if (n == 0) break;
                    await fs.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    remaining -= n;
                }
            }
            if (remaining != 0)
            {
                try { File.Delete(tmpPath); } catch { }
                await WriteTextAsync(stream, 400, "Bad Request", "text/plain; charset=utf-8", "Upload incomplete", false, ct).ConfigureAwait(false);
                return;
            }
            File.Move(tmpPath, destPath, overwrite: true);
            FileUploaded?.Invoke(destPath);
            await WriteTextAsync(stream, 200, "OK", "application/json; charset=utf-8", "{\"ok\":true}", false, ct).ConfigureAwait(false);
        }
        catch
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            await WriteTextAsync(stream, 500, "Error", "text/plain; charset=utf-8", "Upload failed", false, ct).ConfigureAwait(false);
        }
    }

    private async Task SendZipAsync(NetworkStream stream, IReadOnlyList<SharedEntry> entries, bool headOnly, CancellationToken ct)
    {
        string tmpZip = Path.Combine(Path.GetTempPath(), $"lfi-share-{Guid.NewGuid():N}.zip");
        try
        {
            await Task.Run(() =>
            {
                using var archive = ZipFile.Open(tmpZip, ZipArchiveMode.Create);
                foreach (var e in entries)
                {
                    if (!e.IsDirectory && File.Exists(e.FullPath))
                        archive.CreateEntryFromFile(e.FullPath, e.DisplayName, CompressionLevel.Fastest);
                    else if (e.IsDirectory && Directory.Exists(e.FullPath))
                        AddDirectoryToZip(archive, e.FullPath, e.DisplayName);
                }
            }, ct).ConfigureAwait(false);

            var zipName = entries.Count == 1 ? $"{entries[0].DisplayName}.zip" : "LeFleur-Shelf.zip";
            await SendFileAsync(stream, new SharedEntry(tmpZip, zipName, false, new FileInfo(tmpZip).Length), headOnly, ct).ConfigureAwait(false);
        }
        finally
        {
            try { if (File.Exists(tmpZip)) File.Delete(tmpZip); } catch { }
        }
    }

    private static void AddDirectoryToZip(ZipArchive archive, string dir, string rootName)
    {
        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(dir, file).Replace('\\', '/');
            archive.CreateEntryFromFile(file, $"{rootName}/{rel}", CompressionLevel.Fastest);
        }
    }

    internal static string BuildContentDisposition(string fileName)
    {
        var safeAscii = new StringBuilder(fileName.Length);
        foreach (var ch in fileName)
            safeAscii.Append(ch is >= ' ' and <= '~' && ch is not '"' and not '\\' and not ';' ? ch : '_');
        var utf8Encoded = Uri.EscapeDataString(fileName);
        return $"attachment; filename=\"{safeAscii}\"; filename*=UTF-8''{utf8Encoded}";
    }

    internal static string BuildDownloadPageHtml(ShareSession session)
    {
        var sb = new StringBuilder();
        sb.Append("""
            <!doctype html>
            <html lang="ru">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width,initial-scale=1">
            <title>LeFleur Island — Файлы</title>
            <style>
              body{margin:0;padding:24px;font-family:-apple-system,Segoe UI,Roboto,sans-serif;background:#0e0f12;color:#f5f5f7;display:flex;justify-content:center}
              .card{width:100%;max-width:440px;background:#1c1d22;border:1px solid #2e3038;border-radius:20px;padding:20px;box-sizing:border-box}
              h1{margin:0 0 4px;font-size:18px;font-weight:600}
              .sub{color:#9a9ca6;font-size:13px;margin:0 0 16px}
              .item{display:flex;align-items:center;justify-content:space-between;gap:12px;background:#262830;border-radius:12px;padding:12px 14px;margin-bottom:10px}
              .meta{min-width:0}
              .name{font-size:14px;font-weight:500;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
              .size{color:#9a9ca6;font-size:12px;margin-top:2px}
              a.btn{flex:none;background:#0a84ff;color:#fff;text-decoration:none;font-size:13px;font-weight:600;padding:8px 14px;border-radius:10px}
              a.all{display:block;text-align:center;margin-top:12px;background:#30d158;color:#051a0a;text-decoration:none;font-size:14px;font-weight:600;padding:11px;border-radius:12px}
            </style>
            </head>
            <body><div class="card">
            <h1>LeFleur Island</h1>
            <p class="sub">Файлы с полки ПК · локальная сеть</p>
            """);

        for (int i = 0; i < session.Entries.Count; i++)
        {
            var e = session.Entries[i];
            var sizeText = e.IsDirectory ? "Папка (.zip)" : DownloadWatcher.FormatBytes(e.SizeBytes);
            sb.Append($"<div class=\"item\"><div class=\"meta\"><div class=\"name\">{WebUtility.HtmlEncode(e.DisplayName)}</div>");
            sb.Append($"<div class=\"size\">{WebUtility.HtmlEncode(sizeText)}</div></div>");
            sb.Append($"<a class=\"btn\" href=\"f/{i}\">Скачать</a></div>");
        }

        if (session.Entries.Count > 1)
            sb.Append("<a class=\"all\" href=\"all.zip\">Скачать всё (.zip)</a>");

        sb.Append("""
            <hr style="border:0;border-top:1px solid #2e3038;margin:18px 0 12px">
            <p class="sub" style="margin-bottom:8px">Отправить файл с телефона на ПК</p>
            <input id="up" type="file" style="display:none">
            <a class="btn" style="display:block;text-align:center;background:#2c2f3a" href="#" onclick="document.getElementById('up').click();return false">Выбрать файл…</a>
            <p id="st" class="sub" style="margin:8px 0 0;text-align:center"></p>
            <script>
            document.getElementById('up').addEventListener('change', async e => {
              const f = e.target.files[0]; if (!f) return;
              const st = document.getElementById('st'); st.textContent = 'Отправка…';
              try {
                const r = await fetch('upload', { method:'POST', headers:{'X-File-Name': encodeURIComponent(f.name)}, body: f });
                st.textContent = r.ok ? 'Готово: ' + f.name : 'Ошибка загрузки';
              } catch { st.textContent = 'Нет связи с ПК'; }
            });
            </script>
            </div></body></html>
            """);
        return sb.ToString();
    }

    private static bool FixedTokenEquals(string expected, string provided)
    {
        if (expected.Length == 0 || expected.Length != provided.Length) return false;
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(expected),
            Encoding.ASCII.GetBytes(provided));
    }

    private static async Task<(string Method, string Path, Dictionary<string, string> Headers, byte[] BodyStart, long ContentLength)?> ReadRequestLineAsync(NetworkStream stream, CancellationToken ct)
    {
        var buf = new byte[MaxHeaderBytes];
        int total = 0;
        while (total < buf.Length)
        {
            int n = await stream.ReadAsync(buf.AsMemory(total, buf.Length - total), ct).ConfigureAwait(false);
            if (n == 0) return null;
            total += n;
            var s = Encoding.ASCII.GetString(buf, 0, total);
            int end = s.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (end >= 0)
            {
                var head = s[..end];
                var lines = head.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length == 0) return null;
                var parts = lines[0].Split(' ');
                if (parts.Length < 2) return null;
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                long contentLength = 0;
                for (int i = 1; i < lines.Length; i++)
                {
                    int colon = lines[i].IndexOf(':');
                    if (colon <= 0) continue;
                    var k = lines[i][..colon].Trim();
                    var v = lines[i][(colon + 1)..].Trim();
                    headers[k] = v;
                    if (k.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                        long.TryParse(v, out contentLength);
                }
                int bodyOff = end + 4;
                var extra = total > bodyOff ? buf[bodyOff..total] : [];
                return (parts[0].ToUpperInvariant(), parts[1], headers, extra, contentLength);
            }
        }
        return null;
    }

    private static async Task WriteTextAsync(
        NetworkStream stream, int status, string reason, string contentType, string bodyText, bool headOnly, CancellationToken ct)
    {
        var body = Utf8NoBom.GetBytes(bodyText);
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status} {reason}\r\n" +
            $"Content-Type: {contentType}\r\n" +
            $"Content-Length: {body.Length}\r\n" +
            $"Connection: close\r\n\r\n");
        await stream.WriteAsync(head, ct).ConfigureAwait(false);
        if (!headOnly) await stream.WriteAsync(body, ct).ConfigureAwait(false);
    }
}
