using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace DynamicIsland.Services;

/// <summary>
/// Direct PC-to-PC LAN transfer service implementing <see cref="IDropTransport"/> over self-signed TLS
/// with pinned certificate fingerprints, 6-digit pairing verification, SHA-256 integrity checks,
/// trusted peer persistence, and streaming progress.
/// </summary>
public sealed class LfiDropService : IDropTransport, IDisposable
{
    public const int DefaultPort = DropProtocol.DefaultPort;
    private const int MaxHeaderBytes = 16384;
    private const int MaxJsonBytes = 256 * 1024;
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private sealed class IncomingTransfer
    {
        public required DropOffer Offer { get; init; }
        public required string Token { get; init; }
        public required string SenderFingerprint { get; init; }
        public required DateTime ExpiresAtUtc { get; init; }
        public long BytesReceived;
        public long TotalBytes;
        public int FilesCompleted;
    }

    public sealed record IncomingOfferDecision(bool Accepted, bool TrustPeer);

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private X509Certificate2? _cert;
    private string _fingerprint = "";
    private string _ownId = "";
    private string _ownName = Environment.MachineName;
    private string _receiveDir = DropProtocol.DefaultReceiveDir;
    private bool _autoAcceptTrusted = true;
    private string _trustedPath = DefaultTrustedPeersPath;

    private readonly object _sync = new();
    private readonly Dictionary<string, IncomingTransfer> _incoming = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime> _lastOfferByPeer = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime> _lastActionByPeer = new(StringComparer.Ordinal);
    private List<TrustedPeer> _trusted = [];

    public bool IsRunning => _listener != null;
    public int Port { get; private set; } = DefaultPort;
    public string Fingerprint => _fingerprint;
    public string ReceiveDir { get => _receiveDir; set => _receiveDir = string.IsNullOrWhiteSpace(value) ? DropProtocol.DefaultReceiveDir : value; }
    public bool AutoAcceptTrusted { get => _autoAcceptTrusted; set => _autoAcceptTrusted = value; }

    public static string DefaultCertPath => Path.Combine(Path.GetDirectoryName(Settings.FilePath)!, "drop-cert.pfx");
    public static string DefaultTrustedPeersPath => Path.Combine(Path.GetDirectoryName(Settings.FilePath)!, "trusted-peers.json");

    /// <summary>Raised when an untrusted (or non-auto-accepted) PC offers files. Return decision within 60 s.</summary>
    public Func<DropOffer, string, bool, Task<IncomingOfferDecision>>? OnOfferPrompt { get; set; }
    public event Action<DropProgress>? ProgressChanged;
    public event Action<string, IReadOnlyList<string>>? FilesReceived;
    public event Action<string, string>? TextReceived;
    public event Action? TrustedPeersChanged;
    /// <summary>Returns this PC's current presence snapshot for LFI Connect hello/ping responses.</summary>
    public Func<ConnectPresence>? PresenceProvider { get; set; }
    /// <summary>Raised on incoming Connect message: (fromId, fromName, kind, text, extra).</summary>
    public event Action<string, string, string, string, string>? ConnectMessageReceived;
    /// <summary>Raised on incoming synchronized timer request: (fromName, label, seconds).</summary>
    public event Action<string, string, int>? TimerSyncReceived;
    /// <summary>Raised when another peer says hello or pings with updated presence.</summary>
    public event Action<DropPeer, ConnectPresence>? PeerPresenceUpdated;
    /// <summary>Raised on LAN-only shared clipboard update: (fromName, kind, text, imageBytes, hash).</summary>
    public event Action<string, string, string, byte[]?, string>? ClipboardReceived;
    /// <summary>Allows unit tests to permit loopback as LAN for clipboard sync verification.</summary>
    internal bool AllowLoopbackForClipboard { get; set; }

    public IReadOnlyList<TrustedPeer> GetTrustedPeers()
    {
        lock (_sync) return _trusted.ToList();
    }

    public bool IsTrusted(string peerId, string fingerprint)
    {
        lock (_sync)
        {
            return _trusted.Any(t =>
                string.Equals(t.Id, peerId, StringComparison.Ordinal)
                && string.Equals(t.Fingerprint, fingerprint, StringComparison.OrdinalIgnoreCase));
        }
    }

    public void AddTrustedPeer(string id, string name, string fingerprint)
    {
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(fingerprint)) return;
        lock (_sync)
        {
            _trusted.RemoveAll(t => string.Equals(t.Id, id, StringComparison.Ordinal));
            _trusted.Add(new TrustedPeer
            {
                Id = id,
                Name = string.IsNullOrWhiteSpace(name) ? id : name.Trim(),
                Fingerprint = fingerprint.ToLowerInvariant(),
                AddedAtUtc = DateTime.UtcNow,
            });
            SaveTrustedLocked();
        }
        TrustedPeersChanged?.Invoke();
    }

    public void RemoveTrustedPeer(string id)
    {
        bool removed;
        lock (_sync)
        {
            removed = _trusted.RemoveAll(t => string.Equals(t.Id, id, StringComparison.Ordinal)) > 0;
            if (removed) SaveTrustedLocked();
        }
        if (removed) TrustedPeersChanged?.Invoke();
    }

    public bool Start(
        string ownId,
        string ownName,
        int port = DefaultPort,
        bool loopbackOnly = false,
        string? certPath = null,
        string? trustedPath = null)
    {
        Stop();

        _ownId = ownId;
        _ownName = DropProtocol.ResolveDeviceName(ownName);
        _trustedPath = trustedPath ?? DefaultTrustedPeersPath;
        LoadTrusted();

        try
        {
            _cert = LoadOrCreateCertificate(certPath ?? DefaultCertPath);
            _fingerprint = Convert.ToHexString(_cert.GetCertHash(HashAlgorithmName.SHA256)).ToLowerInvariant();
        }
        catch (Exception ex)
        {
            Log.Write("lfi-drop cert error: " + ex.Message);
            return false;
        }

        var bind = loopbackOnly ? IPAddress.Loopback : IPAddress.Any;
        try
        {
            TcpListener listener;
            try
            {
                listener = new TcpListener(bind, port);
                listener.Start();
            }
            catch when (port != 0)
            {
                listener = new TcpListener(bind, 0);
                listener.Start();
            }

            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            _listener = listener;
            _cts = new CancellationTokenSource();
            _ = AcceptLoopAsync(listener, _cts.Token);
            Log.Write($"lfi-drop: TLS listening on {bind}:{Port} (fp {_fingerprint[..12]}…)");
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("lfi-drop start failed: " + ex.Message);
            Stop();
            return false;
        }
    }

    public void UpdateDeviceName(string name) => _ownName = DropProtocol.ResolveDeviceName(name);

    public void Stop()
    {
        CancellationTokenSource? cts;
        TcpListener? listener;
        lock (_sync)
        {
            cts = _cts;
            listener = _listener;
            _cts = null;
            _listener = null;
            _incoming.Clear();
            _lastOfferByPeer.Clear();
        }
        try { cts?.Cancel(); } catch { }
        try { listener?.Stop(); } catch { }
        try { cts?.Dispose(); } catch { }
        try { _cert?.Dispose(); } catch { }
        _cert = null;
    }

    public void Dispose() => Stop();

    // ------------------------------------------------------------------ client side (IDropTransport)

    public async Task<DropOfferResponse> OfferAsync(DropPeer peer, DropOffer offer, CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(peer.Host, peer.Port, ct).ConfigureAwait(false);
            await using var ssl = await OpenClientTlsAsync(client, peer.CertFingerprint, ct).ConfigureAwait(false);

            var payload = JsonSerializer.Serialize(new
            {
                transferId = offer.TransferId,
                fromId = offer.FromId,
                fromName = offer.FromName,
                fromFingerprint = offer.FromFingerprint,
                files = offer.Files,
            });
            await WriteHttpRequestAsync(ssl, "POST", "/lfi-drop/v1/offer", payload, headers: null, ct).ConfigureAwait(false);
            var (status, body) = await ReadHttpResponseAsync(ssl, ct).ConfigureAwait(false);
            if (status != 200)
                return new DropOfferResponse(false, "", false, $"HTTP {status}");

            var parsed = JsonSerializer.Deserialize<DropOfferResponse>(body, JsonOpts);
            return parsed ?? new DropOfferResponse(false, "", false, "invalid_response");
        }
        catch (Exception ex)
        {
            return new DropOfferResponse(false, "", false, ex.Message);
        }
    }

    public async Task<bool> SendFilesAsync(
        DropPeer peer, DropOffer offer, string transferToken, IProgress<DropProgress>? progress, CancellationToken ct)
    {
        long totalBytes = offer.Files.Sum(f => f.SizeBytes);
        long sentTotal = 0;
        var sw = Stopwatch.StartNew();

        for (int i = 0; i < offer.Files.Count; i++)
        {
            var path = offer.LocalPaths[i];
            var meta = offer.Files[i];
            if (!File.Exists(path)) return false;

            using var client = new TcpClient();
            await client.ConnectAsync(peer.Host, peer.Port, ct).ConfigureAwait(false);
            await using var ssl = await OpenClientTlsAsync(client, peer.CertFingerprint, ct).ConfigureAwait(false);
            await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, useAsync: true);

            var head = Encoding.ASCII.GetBytes(
                $"PUT /lfi-drop/v1/file/{offer.TransferId}/{i} HTTP/1.1\r\n" +
                $"Host: {peer.Host}:{peer.Port}\r\n" +
                $"X-Drop-Token: {transferToken}\r\n" +
                $"Content-Type: application/octet-stream\r\n" +
                $"Content-Length: {fs.Length}\r\n" +
                $"Connection: close\r\n\r\n");
            await ssl.WriteAsync(head, ct).ConfigureAwait(false);

            var buf = new byte[65536];
            int n;
            long lastReportMs = 0;
            while ((n = await fs.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                await ssl.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                sentTotal += n;
                if (sw.ElapsedMilliseconds - lastReportMs >= 120 || sentTotal >= totalBytes)
                {
                    lastReportMs = sw.ElapsedMilliseconds;
                    double bps = sentTotal / Math.Max(0.05, sw.Elapsed.TotalSeconds);
                    var p = new DropProgress(offer.TransferId, Incoming: false, peer.Name, meta.Name, sentTotal, totalBytes, bps);
                    progress?.Report(p);
                    ProgressChanged?.Invoke(p);
                }
            }

            var (status, _) = await ReadHttpResponseAsync(ssl, ct).ConfigureAwait(false);
            if (status != 200) return false;
        }
        return true;
    }

    public async Task<bool> SendTextAsync(DropPeer peer, string text, CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(peer.Host, peer.Port, ct).ConfigureAwait(false);
            await using var ssl = await OpenClientTlsAsync(client, peer.CertFingerprint, ct).ConfigureAwait(false);

            var payload = JsonSerializer.Serialize(new { fromId = _ownId, fromName = _ownName, fromFingerprint = _fingerprint, text });
            await WriteHttpRequestAsync(ssl, "POST", "/lfi-drop/v1/text", payload, headers: null, ct).ConfigureAwait(false);
            var (status, _) = await ReadHttpResponseAsync(ssl, ct).ConfigureAwait(false);
            return status == 200;
        }
        catch { return false; }
    }

    private static async Task<SslStream> OpenClientTlsAsync(TcpClient client, string expectedFingerprint, CancellationToken ct)
    {
        var ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false, (_, cert, _, _) =>
        {
            if (cert == null) return false;
            var actual = Convert.ToHexString(cert.GetCertHash(HashAlgorithmName.SHA256)).ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(expectedFingerprint)) return false;
            return CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(actual),
                Encoding.ASCII.GetBytes(expectedFingerprint.Trim().ToLowerInvariant()));
        });

        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "lfi-drop",
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
        }, ct).ConfigureAwait(false);
        return ssl;
    }

    // ------------------------------------------------------------------ server side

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
            client.ReceiveTimeout = 30000;
            client.SendTimeout = 30000;
            try
            {
                var cert = _cert;
                if (cert == null) return;
                await using var ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
                await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = cert,
                    ClientCertificateRequired = false,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                }, ct).ConfigureAwait(false);

                var req = await ReadHttpRequestHeadAsync(ssl, ct).ConfigureAwait(false);
                if (req == null) return;
                var (method, path, headers, bodyStartBytes, contentLength) = req.Value;

                if (method == "POST" && path == "/lfi-drop/v1/offer")
                {
                    var body = await ReadBodyStringAsync(ssl, bodyStartBytes, Math.Min(contentLength, MaxJsonBytes), ct).ConfigureAwait(false);
                    await HandleOfferAsync(ssl, body, ct).ConfigureAwait(false);
                    return;
                }

                if (method == "POST" && path == "/lfi-drop/v1/text")
                {
                    var body = await ReadBodyStringAsync(ssl, bodyStartBytes, Math.Min(contentLength, MaxJsonBytes), ct).ConfigureAwait(false);
                    await HandleTextAsync(ssl, body, ct).ConfigureAwait(false);
                    return;
                }

                if (method == "POST" && path == "/lfi-connect/v1/hello")
                {
                    var body = await ReadBodyStringAsync(ssl, bodyStartBytes, Math.Min(contentLength, MaxJsonBytes), ct).ConfigureAwait(false);
                    var remoteIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "";
                    await HandleConnectHelloAsync(ssl, body, remoteIp, ct).ConfigureAwait(false);
                    return;
                }

                if (method == "POST" && path == "/lfi-connect/v1/ping")
                {
                    var body = await ReadBodyStringAsync(ssl, bodyStartBytes, Math.Min(contentLength, MaxJsonBytes), ct).ConfigureAwait(false);
                    var remoteIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "";
                    await HandleConnectPingAsync(ssl, body, remoteIp, ct).ConfigureAwait(false);
                    return;
                }

                if (method == "POST" && path == "/lfi-connect/v1/msg")
                {
                    var body = await ReadBodyStringAsync(ssl, bodyStartBytes, Math.Min(contentLength, MaxJsonBytes), ct).ConfigureAwait(false);
                    await HandleConnectMsgAsync(ssl, body, ct).ConfigureAwait(false);
                    return;
                }

                if (method == "POST" && path == "/lfi-connect/v1/timer")
                {
                    var body = await ReadBodyStringAsync(ssl, bodyStartBytes, Math.Min(contentLength, MaxJsonBytes), ct).ConfigureAwait(false);
                    await HandleConnectTimerAsync(ssl, body, ct).ConfigureAwait(false);
                    return;
                }

                if (method == "POST" && path == "/lfi-connect/v1/clipboard")
                {
                    const long maxClipBody = 12L * 1024 * 1024;
                    var remoteIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "";
                    if (contentLength <= 0 || contentLength > maxClipBody)
                    {
                        await WriteJsonResponseAsync(ssl, 400, """{"error":"invalid_size"}""", ct).ConfigureAwait(false);
                        return;
                    }
                    var body = await ReadBodyStringAsync(ssl, bodyStartBytes, contentLength, ct).ConfigureAwait(false);
                    await HandleConnectClipboardAsync(ssl, body, remoteIp, ct).ConfigureAwait(false);
                    return;
                }

                if (method == "PUT" && path.StartsWith("/lfi-drop/v1/file/", StringComparison.Ordinal))
                {
                    var parts = path["/lfi-drop/v1/file/".Length..].Split('/');
                    if (parts.Length == 2 && int.TryParse(parts[1], out int fileIdx))
                    {
                        await HandleFileUploadAsync(ssl, parts[0], fileIdx, headers, bodyStartBytes, contentLength, ct).ConfigureAwait(false);
                        return;
                    }
                }

                await WriteJsonResponseAsync(ssl, 404, """{"error":"not_found"}""", ct).ConfigureAwait(false);
            }
            catch { }
        }
    }

    private sealed class OfferPayload
    {
        public string transferId { get; set; } = "";
        public string fromId { get; set; } = "";
        public string fromName { get; set; } = "";
        public string fromFingerprint { get; set; } = "";
        public List<DropFileMeta> files { get; set; } = [];
    }

    private async Task HandleOfferAsync(SslStream ssl, string body, CancellationToken ct)
    {
        OfferPayload? p;
        try { p = JsonSerializer.Deserialize<OfferPayload>(body, JsonOpts); }
        catch { await WriteJsonResponseAsync(ssl, 400, """{"error":"invalid_json"}""", ct).ConfigureAwait(false); return; }

        if (p == null || string.IsNullOrWhiteSpace(p.transferId) || string.IsNullOrWhiteSpace(p.fromId)
            || string.IsNullOrWhiteSpace(p.fromFingerprint) || p.files.Count == 0 || p.files.Count > 50)
        {
            await WriteJsonResponseAsync(ssl, 400, """{"error":"invalid_offer"}""", ct).ConfigureAwait(false);
            return;
        }

        bool trusted = IsTrusted(p.fromId, p.fromFingerprint);

        // Basic spam protection for untrusted peers (trusted peers may send back-to-back files quickly).
        if (!trusted)
        {
            var now = DateTime.UtcNow;
            lock (_sync)
            {
                if (_lastOfferByPeer.TryGetValue(p.fromId, out var prev) && now - prev < TimeSpan.FromSeconds(1.5))
                {
                    _lastOfferByPeer[p.fromId] = now;
                    goto RateLimited;
                }
                _lastOfferByPeer[p.fromId] = now;
            }
        }

        var safeFiles = p.files.Select(f => new DropFileMeta(
            DropProtocol.SanitizeFileName(f.Name),
            Math.Max(0, f.SizeBytes),
            (f.Sha256 ?? "").Trim().ToLowerInvariant())).ToList();

        var offer = new DropOffer(p.transferId, p.fromId, string.IsNullOrWhiteSpace(p.fromName) ? p.fromId : p.fromName.Trim(),
            p.fromFingerprint.Trim().ToLowerInvariant(), safeFiles, []);

        IncomingOfferDecision decision;
        if (trusted && _autoAcceptTrusted)
        {
            decision = new IncomingOfferDecision(Accepted: true, TrustPeer: false);
        }
        else if (OnOfferPrompt != null)
        {
            var pin = DropProtocol.ComputePairingCode(_fingerprint, offer.FromFingerprint, offer.TransferId);
            decision = await OnOfferPrompt(offer, pin, trusted).ConfigureAwait(false);
        }
        else
        {
            decision = new IncomingOfferDecision(Accepted: false, TrustPeer: false);
        }

        if (!decision.Accepted)
        {
            await WriteJsonResponseAsync(ssl, 200, JsonSerializer.Serialize(new DropOfferResponse(false, "", trusted, "declined")), ct).ConfigureAwait(false);
            return;
        }

        if (decision.TrustPeer && !trusted)
        {
            AddTrustedPeer(offer.FromId, offer.FromName, offer.FromFingerprint);
            trusted = true;
        }

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        lock (_sync)
        {
            _incoming[offer.TransferId] = new IncomingTransfer
            {
                Offer = offer,
                Token = token,
                SenderFingerprint = offer.FromFingerprint,
                ExpiresAtUtc = DateTime.UtcNow.AddMinutes(15),
                TotalBytes = safeFiles.Sum(f => f.SizeBytes),
            };
        }

        await WriteJsonResponseAsync(ssl, 200, JsonSerializer.Serialize(new DropOfferResponse(true, token, trusted, "")), ct).ConfigureAwait(false);
        return;

    RateLimited:
        await WriteJsonResponseAsync(ssl, 429, """{"error":"rate_limited"}""", ct).ConfigureAwait(false);
    }

    private sealed class TextPayload
    {
        public string fromId { get; set; } = "";
        public string fromName { get; set; } = "";
        public string fromFingerprint { get; set; } = "";
        public string text { get; set; } = "";
    }

    private async Task HandleTextAsync(SslStream ssl, string body, CancellationToken ct)
    {
        TextPayload? p;
        try { p = JsonSerializer.Deserialize<TextPayload>(body, JsonOpts); }
        catch { await WriteJsonResponseAsync(ssl, 400, """{"error":"invalid_json"}""", ct).ConfigureAwait(false); return; }

        if (p == null || string.IsNullOrWhiteSpace(p.text) || p.text.Length > 32768)
        {
            await WriteJsonResponseAsync(ssl, 400, """{"error":"invalid_text"}""", ct).ConfigureAwait(false);
            return;
        }

        if (!IsTrusted(p.fromId, p.fromFingerprint))
        {
            await WriteJsonResponseAsync(ssl, 403, """{"error":"untrusted"}""", ct).ConfigureAwait(false);
            return;
        }

        TextReceived?.Invoke(string.IsNullOrWhiteSpace(p.fromName) ? p.fromId : p.fromName.Trim(), p.text);
        await WriteJsonResponseAsync(ssl, 200, """{"ok":true}""", ct).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ LFI Connect v1 client & server

    private sealed class ConnectHelloPayload
    {
        public string id { get; set; } = "";
        public string name { get; set; } = "";
        public int port { get; set; }
        public string fp { get; set; } = "";
        public ConnectPresence? presence { get; set; }
    }

    private sealed class ConnectMsgPayload
    {
        public string fromId { get; set; } = "";
        public string fromName { get; set; } = "";
        public string fromFingerprint { get; set; } = "";
        public string kind { get; set; } = "msg";
        public string text { get; set; } = "";
        public string extra { get; set; } = "";
    }

    private bool CheckCooldown(string key, TimeSpan cooldown)
    {
        var now = DateTime.UtcNow;
        lock (_sync)
        {
            if (_lastActionByPeer.TryGetValue(key, out var prev) && now - prev < cooldown)
                return false;
            _lastActionByPeer[key] = now;
            return true;
        }
    }

    private async Task HandleConnectHelloAsync(SslStream ssl, string body, string remoteIp, CancellationToken ct)
    {
        ConnectHelloPayload? p;
        try { p = JsonSerializer.Deserialize<ConnectHelloPayload>(body, JsonOpts); }
        catch { await WriteJsonResponseAsync(ssl, 400, """{"error":"invalid_json"}""", ct).ConfigureAwait(false); return; }

        if (p != null && !string.IsNullOrWhiteSpace(p.id) && !string.IsNullOrWhiteSpace(p.fp) && !string.IsNullOrEmpty(remoteIp))
        {
            var peer = new DropPeer(p.id.Trim(), string.IsNullOrWhiteSpace(p.name) ? remoteIp : p.name.Trim(),
                remoteIp, p.port is >= 1024 and <= 65535 ? p.port : DefaultPort, p.fp.Trim().ToLowerInvariant(),
                DateTime.UtcNow, ["file", "text", "chat"]);
            PeerPresenceUpdated?.Invoke(peer, p.presence ?? new ConnectPresence());
        }

        var ownPresence = PresenceProvider?.Invoke() ?? new ConnectPresence();
        var resp = JsonSerializer.Serialize(new ConnectHelloPayload
        {
            id = _ownId,
            name = _ownName,
            port = Port,
            fp = _fingerprint,
            presence = ownPresence,
        });
        await WriteJsonResponseAsync(ssl, 200, resp, ct).ConfigureAwait(false);
    }

    private async Task HandleConnectPingAsync(SslStream ssl, string body, string remoteIp, CancellationToken ct)
    {
        await HandleConnectHelloAsync(ssl, body, remoteIp, ct).ConfigureAwait(false);
    }

    private async Task HandleConnectMsgAsync(SslStream ssl, string body, CancellationToken ct)
    {
        ConnectMsgPayload? p;
        try { p = JsonSerializer.Deserialize<ConnectMsgPayload>(body, JsonOpts); }
        catch { await WriteJsonResponseAsync(ssl, 400, """{"error":"invalid_json"}""", ct).ConfigureAwait(false); return; }

        if (p == null || string.IsNullOrWhiteSpace(p.fromId) || string.IsNullOrWhiteSpace(p.fromFingerprint))
        {
            await WriteJsonResponseAsync(ssl, 400, """{"error":"invalid_msg"}""", ct).ConfigureAwait(false);
            return;
        }

        var kind = (p.kind ?? "msg").Trim().ToLowerInvariant();
        if (kind is not ("msg" or "invite" or "track" or "poke"))
        {
            await WriteJsonResponseAsync(ssl, 400, """{"error":"invalid_kind"}""", ct).ConfigureAwait(false);
            return;
        }

        var cooldown = kind switch
        {
            "poke" => TimeSpan.FromSeconds(15),
            "invite" => TimeSpan.FromSeconds(10),
            _ => TimeSpan.FromMilliseconds(350),
        };
        if (!CheckCooldown($"{p.fromId}:{kind}", cooldown))
        {
            await WriteJsonResponseAsync(ssl, 429, """{"error":"cooldown"}""", ct).ConfigureAwait(false);
            return;
        }

        var text = (p.text ?? "").Trim();
        if (text.Length > 4096) text = text[..4096];
        var extra = (p.extra ?? "").Trim();
        if (extra.Length > 1024) extra = extra[..1024];
        if (kind == "msg" && text.Length == 0)
        {
            await WriteJsonResponseAsync(ssl, 400, """{"error":"empty_msg"}""", ct).ConfigureAwait(false);
            return;
        }

        ConnectMessageReceived?.Invoke(
            p.fromId.Trim(),
            string.IsNullOrWhiteSpace(p.fromName) ? p.fromId.Trim() : p.fromName.Trim(),
            kind,
            text,
            extra);
        await WriteJsonResponseAsync(ssl, 200, """{"ok":true}""", ct).ConfigureAwait(false);
    }

    private async Task HandleConnectTimerAsync(SslStream ssl, string body, CancellationToken ct)
    {
        TimerSyncRequest? req;
        try { req = JsonSerializer.Deserialize<TimerSyncRequest>(body, JsonOpts); }
        catch { await WriteJsonResponseAsync(ssl, 400, """{"error":"invalid_json"}""", ct).ConfigureAwait(false); return; }

        if (req == null || string.IsNullOrWhiteSpace(req.FromId) || req.Seconds is < 10 or > 14400)
        {
            await WriteJsonResponseAsync(ssl, 400, """{"error":"invalid_timer"}""", ct).ConfigureAwait(false);
            return;
        }
        if (!CheckCooldown($"{req.FromId}:timer", TimeSpan.FromSeconds(10)))
        {
            await WriteJsonResponseAsync(ssl, 429, """{"error":"cooldown"}""", ct).ConfigureAwait(false);
            return;
        }

        var label = string.IsNullOrWhiteSpace(req.Label) ? "Таймер" : req.Label.Trim();
        if (label.Length > 64) label = label[..64];
        TimerSyncReceived?.Invoke(
            string.IsNullOrWhiteSpace(req.FromName) ? req.FromId.Trim() : req.FromName.Trim(),
            label,
            req.Seconds);
        await WriteJsonResponseAsync(ssl, 200, """{"ok":true}""", ct).ConfigureAwait(false);
    }

    private sealed class ConnectClipboardPayload
    {
        public string fromId { get; set; } = "";
        public string fromName { get; set; } = "";
        public string fromFingerprint { get; set; } = "";
        public string kind { get; set; } = "text";
        public string text { get; set; } = "";
        public string imageBase64 { get; set; } = "";
        public string hash { get; set; } = "";
    }

    private async Task HandleConnectClipboardAsync(SslStream ssl, string body, string remoteIp, CancellationToken ct)
    {
        // Strict LAN-only guard: never accept shared clipboard over Radmin VPN, Tailscale, VLAN, or Internet.
        if (!DropProtocol.IsStrictLan(remoteIp, AllowLoopbackForClipboard))
        {
            await WriteJsonResponseAsync(ssl, 403, """{"error":"lan_only"}""", ct).ConfigureAwait(false);
            return;
        }

        // Both PCs must explicitly enable ClipboardSync.
        var ownPresence = PresenceProvider?.Invoke();
        if (ownPresence is not { ClipboardSync: true })
        {
            await WriteJsonResponseAsync(ssl, 403, """{"error":"clipboard_disabled"}""", ct).ConfigureAwait(false);
            return;
        }

        ConnectClipboardPayload? p;
        try { p = JsonSerializer.Deserialize<ConnectClipboardPayload>(body, JsonOpts); }
        catch { await WriteJsonResponseAsync(ssl, 400, """{"error":"invalid_json"}""", ct).ConfigureAwait(false); return; }

        if (p == null || string.IsNullOrWhiteSpace(p.fromId) || string.IsNullOrWhiteSpace(p.fromFingerprint))
        {
            await WriteJsonResponseAsync(ssl, 400, """{"error":"invalid_payload"}""", ct).ConfigureAwait(false);
            return;
        }

        if (!IsTrusted(p.fromId, p.fromFingerprint))
        {
            await WriteJsonResponseAsync(ssl, 403, """{"error":"untrusted"}""", ct).ConfigureAwait(false);
            return;
        }

        if (!CheckCooldown($"{p.fromId}:clip", TimeSpan.FromMilliseconds(400)))
        {
            await WriteJsonResponseAsync(ssl, 429, """{"error":"cooldown"}""", ct).ConfigureAwait(false);
            return;
        }

        var kind = (p.kind ?? "text").Trim().ToLowerInvariant();
        if (kind == "text")
        {
            if (string.IsNullOrEmpty(p.text) || p.text.Length > DropProtocol.MaxClipboardTextChars)
            {
                await WriteJsonResponseAsync(ssl, 400, """{"error":"invalid_text"}""", ct).ConfigureAwait(false);
                return;
            }
            ClipboardReceived?.Invoke(string.IsNullOrWhiteSpace(p.fromName) ? p.fromId : p.fromName.Trim(), "text", p.text, null, p.hash ?? "");
            await WriteJsonResponseAsync(ssl, 200, """{"ok":true}""", ct).ConfigureAwait(false);
            return;
        }

        if (kind == "image")
        {
            if (string.IsNullOrEmpty(p.imageBase64))
            {
                await WriteJsonResponseAsync(ssl, 400, """{"error":"empty_image"}""", ct).ConfigureAwait(false);
                return;
            }
            byte[] imgBytes;
            try { imgBytes = Convert.FromBase64String(p.imageBase64); }
            catch { await WriteJsonResponseAsync(ssl, 400, """{"error":"invalid_base64"}""", ct).ConfigureAwait(false); return; }
            if (imgBytes.Length == 0 || imgBytes.Length > DropProtocol.MaxClipboardImageBytes)
            {
                await WriteJsonResponseAsync(ssl, 400, """{"error":"image_too_large"}""", ct).ConfigureAwait(false);
                return;
            }
            ClipboardReceived?.Invoke(string.IsNullOrWhiteSpace(p.fromName) ? p.fromId : p.fromName.Trim(), "image", "", imgBytes, p.hash ?? "");
            await WriteJsonResponseAsync(ssl, 200, """{"ok":true}""", ct).ConfigureAwait(false);
            return;
        }

        await WriteJsonResponseAsync(ssl, 400, """{"error":"invalid_kind"}""", ct).ConfigureAwait(false);
    }

    public async Task<bool> SendClipboardAsync(
        DropPeer peer, string kind, string text, byte[]? imageBytes, string hash, CancellationToken ct)
    {
        if (!DropProtocol.IsStrictLan(peer.Host, AllowLoopbackForClipboard))
            return false;
        try
        {
            using var client = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(6));
            await client.ConnectAsync(peer.Host, peer.Port, timeoutCts.Token).ConfigureAwait(false);
            await using var ssl = await OpenClientTlsAsync(client, peer.CertFingerprint, timeoutCts.Token).ConfigureAwait(false);

            var payload = JsonSerializer.Serialize(new ConnectClipboardPayload
            {
                fromId = _ownId,
                fromName = _ownName,
                fromFingerprint = _fingerprint,
                kind = kind,
                text = kind == "text" ? text : "",
                imageBase64 = kind == "image" && imageBytes != null ? Convert.ToBase64String(imageBytes) : "",
                hash = hash,
            });
            await WriteHttpRequestAsync(ssl, "POST", "/lfi-connect/v1/clipboard", payload, null, timeoutCts.Token).ConfigureAwait(false);
            var (status, _) = await ReadHttpResponseAsync(ssl, timeoutCts.Token).ConfigureAwait(false);
            return status == 200;
        }
        catch { return false; }
    }

    /// <summary>
    /// Connects to a peer by IP/port (e.g. Radmin VPN 26.x.x.x) using trust-on-first-use TLS,
    /// returning the peer's verified fingerprint, device name, and live presence.
    /// </summary>
    public async Task<(DropPeer? Peer, ConnectPresence? Presence, string? Error)> ProbeHelloAsync(
        string host, int port, ConnectPresence? ownPresence, CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));
            await client.ConnectAsync(host, port, timeoutCts.Token).ConfigureAwait(false);

            string observedFp = "";
            await using var ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false, (_, cert, _, _) =>
            {
                if (cert == null) return false;
                observedFp = Convert.ToHexString(cert.GetCertHash(HashAlgorithmName.SHA256)).ToLowerInvariant();
                return observedFp.Length == 64;
            });
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "lfi-drop",
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            }, timeoutCts.Token).ConfigureAwait(false);

            var payload = JsonSerializer.Serialize(new ConnectHelloPayload
            {
                id = _ownId,
                name = _ownName,
                port = Port,
                fp = _fingerprint,
                presence = ownPresence ?? PresenceProvider?.Invoke() ?? new ConnectPresence(),
            });
            await WriteHttpRequestAsync(ssl, "POST", "/lfi-connect/v1/hello", payload, null, timeoutCts.Token).ConfigureAwait(false);
            var (status, body) = await ReadHttpResponseAsync(ssl, timeoutCts.Token).ConfigureAwait(false);
            if (status != 200) return (null, null, $"HTTP {status}");

            var parsed = JsonSerializer.Deserialize<ConnectHelloPayload>(body, JsonOpts);
            if (parsed == null || string.IsNullOrWhiteSpace(parsed.id))
                return (null, null, "invalid_response");

            var fp = string.IsNullOrWhiteSpace(observedFp) ? (parsed.fp ?? "").Trim().ToLowerInvariant() : observedFp;
            var peer = new DropPeer(parsed.id.Trim(), string.IsNullOrWhiteSpace(parsed.name) ? host : parsed.name.Trim(),
                host, parsed.port is >= 1024 and <= 65535 ? parsed.port : port, fp, DateTime.UtcNow, ["file", "text", "chat"]);
            return (peer, parsed.presence ?? new ConnectPresence(), null);
        }
        catch (Exception ex)
        {
            return (null, null, ex.Message);
        }
    }

    public async Task<(bool Online, ConnectPresence? Presence)> PingPeerAsync(
        DropPeer peer, ConnectPresence? ownPresence, CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(3));
            await client.ConnectAsync(peer.Host, peer.Port, timeoutCts.Token).ConfigureAwait(false);
            await using var ssl = await OpenClientTlsAsync(client, peer.CertFingerprint, timeoutCts.Token).ConfigureAwait(false);

            var payload = JsonSerializer.Serialize(new ConnectHelloPayload
            {
                id = _ownId,
                name = _ownName,
                port = Port,
                fp = _fingerprint,
                presence = ownPresence ?? PresenceProvider?.Invoke() ?? new ConnectPresence(),
            });
            await WriteHttpRequestAsync(ssl, "POST", "/lfi-connect/v1/ping", payload, null, timeoutCts.Token).ConfigureAwait(false);
            var (status, body) = await ReadHttpResponseAsync(ssl, timeoutCts.Token).ConfigureAwait(false);
            if (status != 200) return (false, null);

            var parsed = JsonSerializer.Deserialize<ConnectHelloPayload>(body, JsonOpts);
            return (true, parsed?.presence ?? new ConnectPresence());
        }
        catch { return (false, null); }
    }

    public async Task<bool> SendConnectMessageAsync(
        DropPeer peer, string kind, string text, string extra, CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
            await client.ConnectAsync(peer.Host, peer.Port, timeoutCts.Token).ConfigureAwait(false);
            await using var ssl = await OpenClientTlsAsync(client, peer.CertFingerprint, timeoutCts.Token).ConfigureAwait(false);

            var payload = JsonSerializer.Serialize(new ConnectMsgPayload
            {
                fromId = _ownId,
                fromName = _ownName,
                fromFingerprint = _fingerprint,
                kind = kind,
                text = text,
                extra = extra,
            });
            await WriteHttpRequestAsync(ssl, "POST", "/lfi-connect/v1/msg", payload, null, timeoutCts.Token).ConfigureAwait(false);
            var (status, _) = await ReadHttpResponseAsync(ssl, timeoutCts.Token).ConfigureAwait(false);
            return status == 200;
        }
        catch { return false; }
    }

    public async Task<bool> SendTimerSyncAsync(DropPeer peer, string label, int seconds, CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
            await client.ConnectAsync(peer.Host, peer.Port, timeoutCts.Token).ConfigureAwait(false);
            await using var ssl = await OpenClientTlsAsync(client, peer.CertFingerprint, timeoutCts.Token).ConfigureAwait(false);

            var payload = JsonSerializer.Serialize(new TimerSyncRequest
            {
                FromId = _ownId,
                FromName = _ownName,
                FromFingerprint = _fingerprint,
                Label = label,
                Seconds = seconds,
            });
            await WriteHttpRequestAsync(ssl, "POST", "/lfi-connect/v1/timer", payload, null, timeoutCts.Token).ConfigureAwait(false);
            var (status, _) = await ReadHttpResponseAsync(ssl, timeoutCts.Token).ConfigureAwait(false);
            return status == 200;
        }
        catch { return false; }
    }

    private async Task HandleFileUploadAsync(
        SslStream ssl, string transferId, int fileIdx, Dictionary<string, string> headers,
        byte[] alreadyRead, long contentLength, CancellationToken ct)
    {
        IncomingTransfer? tr;
        lock (_sync)
        {
            if (!_incoming.TryGetValue(transferId, out tr) || DateTime.UtcNow > tr.ExpiresAtUtc)
                tr = null;
        }
        if (tr == null || !headers.TryGetValue("x-drop-token", out var tok) || tok != tr.Token
            || fileIdx < 0 || fileIdx >= tr.Offer.Files.Count)
        {
            await WriteJsonResponseAsync(ssl, 403, """{"error":"forbidden"}""", ct).ConfigureAwait(false);
            return;
        }

        var meta = tr.Offer.Files[fileIdx];
        var destPath = DropProtocol.GetUniqueDestPath(_receiveDir, meta.Name);
        var tmpPath = destPath + ".lfipart";
        long remaining = contentLength;
        var sw = Stopwatch.StartNew();

        try
        {
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
            {
                if (alreadyRead.Length > 0 && remaining > 0)
                {
                    int take = (int)Math.Min(alreadyRead.Length, remaining);
                    await fs.WriteAsync(alreadyRead.AsMemory(0, take), ct).ConfigureAwait(false);
                    hasher.AppendData(alreadyRead, 0, take);
                    remaining -= take;
                    Interlocked.Add(ref tr.BytesReceived, take);
                }

                var buf = new byte[65536];
                long lastReport = 0;
                while (remaining > 0)
                {
                    int n = await ssl.ReadAsync(buf.AsMemory(0, (int)Math.Min(buf.Length, remaining)), ct).ConfigureAwait(false);
                    if (n == 0) break;
                    await fs.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    hasher.AppendData(buf, 0, n);
                    remaining -= n;
                    long totalSoFar = Interlocked.Add(ref tr.BytesReceived, n);
                    if (sw.ElapsedMilliseconds - lastReport >= 120 || remaining == 0)
                    {
                        lastReport = sw.ElapsedMilliseconds;
                        double bps = totalSoFar / Math.Max(0.05, sw.Elapsed.TotalSeconds);
                        ProgressChanged?.Invoke(new DropProgress(transferId, Incoming: true, tr.Offer.FromName, meta.Name, totalSoFar, tr.TotalBytes, bps));
                    }
                }
            }

            if (remaining != 0)
            {
                try { File.Delete(tmpPath); } catch { }
                await WriteJsonResponseAsync(ssl, 400, """{"error":"incomplete"}""", ct).ConfigureAwait(false);
                return;
            }

            if (!string.IsNullOrEmpty(meta.Sha256))
            {
                var actualHash = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
                if (!string.Equals(actualHash, meta.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(tmpPath); } catch { }
                    await WriteJsonResponseAsync(ssl, 400, """{"error":"hash_mismatch"}""", ct).ConfigureAwait(false);
                    return;
                }
            }

            File.Move(tmpPath, destPath, overwrite: true);
            int done = Interlocked.Increment(ref tr.FilesCompleted);
            if (done >= tr.Offer.Files.Count)
            {
                lock (_sync) _incoming.Remove(transferId);
            }

            FilesReceived?.Invoke(tr.Offer.FromName, [destPath]);
            await WriteJsonResponseAsync(ssl, 200, """{"ok":true}""", ct).ConfigureAwait(false);
        }
        catch
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            throw;
        }
    }

    // ------------------------------------------------------------------ certificate & trusted persistence

    private static X509Certificate2 LoadOrCreateCertificate(string pfxPath)
    {
        if (File.Exists(pfxPath))
        {
            try
            {
                var existing = X509CertificateLoader.LoadPkcs12FromFile(pfxPath, password: null, X509KeyStorageFlags.Exportable);
                if (existing.NotAfter > DateTime.UtcNow.AddDays(7))
                    return existing;
                existing.Dispose();
            }
            catch { }
        }

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest("CN=LeFleurIslandDrop", key, HashAlgorithmName.SHA256);
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(5));
        var pfx = cert.Export(X509ContentType.Pfx);
        var dir = Path.GetDirectoryName(pfxPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(pfxPath, pfx);
        return X509CertificateLoader.LoadPkcs12(pfx, password: null, X509KeyStorageFlags.Exportable);
    }

    private void LoadTrusted()
    {
        lock (_sync)
        {
            try
            {
                if (File.Exists(_trustedPath))
                {
                    var list = JsonSerializer.Deserialize<List<TrustedPeer>>(File.ReadAllText(_trustedPath), JsonOpts);
                    _trusted = list ?? [];
                }
                else _trusted = [];
            }
            catch { _trusted = []; }
        }
    }

    private void SaveTrustedLocked()
    {
        try
        {
            var dir = Path.GetDirectoryName(_trustedPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = _trustedPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_trusted, new JsonSerializerOptions { WriteIndented = true }), Utf8NoBom);
            File.Move(tmp, _trustedPath, overwrite: true);
        }
        catch (Exception ex) { Log.Write("lfi-drop save trusted: " + ex.Message); }
    }

    // ------------------------------------------------------------------ minimal HTTP/1.1 framing over SslStream

    private static async Task WriteHttpRequestAsync(
        SslStream ssl, string method, string path, string jsonBody, Dictionary<string, string>? headers, CancellationToken ct)
    {
        var body = Utf8NoBom.GetBytes(jsonBody);
        var sb = new StringBuilder();
        sb.Append($"{method} {path} HTTP/1.1\r\nHost: lfi-drop\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n");
        if (headers != null)
            foreach (var kv in headers)
                sb.Append($"{kv.Key}: {kv.Value}\r\n");
        sb.Append("\r\n");
        await ssl.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), ct).ConfigureAwait(false);
        if (body.Length > 0) await ssl.WriteAsync(body, ct).ConfigureAwait(false);
    }

    private static async Task WriteJsonResponseAsync(SslStream ssl, int status, string json, CancellationToken ct)
    {
        var body = Utf8NoBom.GetBytes(json);
        var reason = status switch { 200 => "OK", 400 => "Bad Request", 403 => "Forbidden", 404 => "Not Found", 429 => "Too Many Requests", _ => "Error" };
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status} {reason}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        await ssl.WriteAsync(head, ct).ConfigureAwait(false);
        await ssl.WriteAsync(body, ct).ConfigureAwait(false);
    }

    private static async Task<(string Method, string Path, Dictionary<string, string> Headers, byte[] BodyStart, long ContentLength)?> ReadHttpRequestHeadAsync(
        SslStream ssl, CancellationToken ct)
    {
        var buf = new byte[MaxHeaderBytes];
        int total = 0;
        int end = -1;
        while (total < buf.Length)
        {
            int n = await ssl.ReadAsync(buf.AsMemory(total, buf.Length - total), ct).ConfigureAwait(false);
            if (n == 0) return null;
            total += n;
            end = FindHeaderEnd(buf, total);
            if (end >= 0) break;
        }
        if (end < 0) return null;

        var headText = Encoding.ASCII.GetString(buf, 0, end);
        var lines = headText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0) return null;
        var reqParts = lines[0].Split(' ');
        if (reqParts.Length < 2) return null;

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

        int bodyOffset = end + 4;
        int extra = total - bodyOffset;
        var startBytes = extra > 0 ? buf[bodyOffset..total] : [];
        return (reqParts[0].ToUpperInvariant(), reqParts[1], headers, startBytes, contentLength);
    }

    private static async Task<string> ReadBodyStringAsync(SslStream ssl, byte[] alreadyRead, long length, CancellationToken ct)
    {
        if (length <= 0) return "";
        var data = new byte[length];
        int copy = (int)Math.Min(alreadyRead.Length, length);
        if (copy > 0) Buffer.BlockCopy(alreadyRead, 0, data, 0, copy);
        int off = copy;
        while (off < data.Length)
        {
            int n = await ssl.ReadAsync(data.AsMemory(off, data.Length - off), ct).ConfigureAwait(false);
            if (n == 0) break;
            off += n;
        }
        return Encoding.UTF8.GetString(data, 0, off);
    }

    private static async Task<(int Status, string Body)> ReadHttpResponseAsync(SslStream ssl, CancellationToken ct)
    {
        var buf = new byte[MaxHeaderBytes];
        int total = 0;
        int end = -1;
        while (total < buf.Length)
        {
            int n = await ssl.ReadAsync(buf.AsMemory(total, buf.Length - total), ct).ConfigureAwait(false);
            if (n == 0) break;
            total += n;
            end = FindHeaderEnd(buf, total);
            if (end >= 0) break;
        }
        if (end < 0) return (0, "");

        var headText = Encoding.ASCII.GetString(buf, 0, end);
        var lines = headText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        int status = 0;
        if (lines.Length > 0)
        {
            var sp = lines[0].Split(' ');
            if (sp.Length >= 2) int.TryParse(sp[1], out status);
        }

        long contentLength = 0;
        foreach (var line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            if (line[..colon].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                long.TryParse(line[(colon + 1)..].Trim(), out contentLength);
        }

        int bodyOffset = end + 4;
        var extra = total > bodyOffset ? buf[bodyOffset..total] : [];
        var body = contentLength > 0
            ? await ReadBodyStringAsync(ssl, extra, Math.Min(contentLength, MaxJsonBytes), ct).ConfigureAwait(false)
            : Encoding.UTF8.GetString(extra);
        return (status, body);
    }

    private static int FindHeaderEnd(byte[] buf, int len)
    {
        for (int i = 0; i <= len - 4; i++)
            if (buf[i] == '\r' && buf[i + 1] == '\n' && buf[i + 2] == '\r' && buf[i + 3] == '\n')
                return i;
        return -1;
    }
}
