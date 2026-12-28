using System.Diagnostics;
using System.IO;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DynamicIsland.Services;

/// <summary>
/// Real E2EE WebSocket relay transport implementing <see cref="IDropTransport"/>.
/// Connects PCs across the internet (without Radmin VPN or port forwarding) through any compatible
/// WebSocket relay server. All payloads (presence, chat, file metadata, file chunks) are encrypted
/// end-to-end with AES-256-GCM using a key derived from the shared room code, and the server only
/// sees a hashed room identifier. Shared clipboard is intentionally never routed over relay.
/// </summary>
public sealed class RelayDropTransport : IDropTransport, IDisposable
{
    public const int ChunkSize = 48 * 1024;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private sealed class WireEnvelope
    {
        public string room { get; set; } = "";
        public string from { get; set; } = "";
        public string to { get; set; } = "*"; // "*" = broadcast to room
        public string data { get; set; } = ""; // base64(nonce[12] || tag[16] || ciphertext)
    }

    private sealed class InnerMessage
    {
        public string type { get; set; } = ""; // hello, msg, offer, offer_resp, file_start, file_chunk, file_end, timer
        public string fromId { get; set; } = "";
        public string fromName { get; set; } = "";
        public string fromFp { get; set; } = "";
        public string transferId { get; set; } = "";
        public int fileIdx { get; set; }
        public string fileName { get; set; } = "";
        public long fileSize { get; set; }
        public string sha256 { get; set; } = "";
        public string kind { get; set; } = "";
        public string text { get; set; } = "";
        public string extra { get; set; } = "";
        public string chunk { get; set; } = "";
        public bool accepted { get; set; }
        public string token { get; set; } = "";
        public int seconds { get; set; }
        public ConnectPresence? presence { get; set; }
        public List<DropFileMeta>? files { get; set; }
    }

    private sealed class IncomingRelayFile
    {
        public required FileStream Stream { get; init; }
        public required IncrementalHash Hasher { get; init; }
        public required string TempPath { get; init; }
        public required string DestPath { get; init; }
        public required string ExpectedSha { get; init; }
        public required long TotalBytes { get; init; }
        public required string PeerName { get; init; }
        public long ReceivedBytes;
        public Stopwatch Clock { get; } = Stopwatch.StartNew();
    }

    private ClientWebSocket? _ws;
    private CancellationTokenSource? _cts;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly object _sync = new();
    private readonly Dictionary<string, DropPeer> _peers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TaskCompletionSource<DropOfferResponse>> _pendingOffers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IncomingRelayFile> _incomingFiles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _acceptedTokens = new(StringComparer.Ordinal);

    private byte[] _key = [];
    private string _roomHash = "";
    private string _ownId = "";
    private string _ownName = Environment.MachineName;
    private string _ownFp = "";
    private string _serverUrl = "";
    private string _receiveDir = DropProtocol.DefaultReceiveDir;

    public bool IsConnected => _ws?.State == WebSocketState.Open;
    public string StatusText { get; private set; } = "";
    public string ReceiveDir { get => _receiveDir; set => _receiveDir = string.IsNullOrWhiteSpace(value) ? DropProtocol.DefaultReceiveDir : value; }

    public Func<ConnectPresence>? PresenceProvider { get; set; }
    public Func<DropOffer, string, bool, Task<LfiDropService.IncomingOfferDecision>>? OnOfferPrompt { get; set; }
    public event Action? StatusChanged;
    public event Action? PeersChanged;
    public event Action<DropProgress>? ProgressChanged;
    public event Action<string, IReadOnlyList<string>>? FilesReceived;
    public event Action<string, string, string, string, string>? ConnectMessageReceived;
    public event Action<string, string, int>? TimerSyncReceived;

    public static string GenerateRoomCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var bytes = RandomNumberGenerator.GetBytes(8);
        var chars = new char[9];
        for (int i = 0; i < 4; i++) chars[i] = alphabet[bytes[i] % alphabet.Length];
        chars[4] = '-';
        for (int i = 0; i < 4; i++) chars[5 + i] = alphabet[bytes[4 + i] % alphabet.Length];
        return new string(chars);
    }

    public static string DeriveRoomHash(string roomCode)
    {
        var norm = (roomCode ?? "").Trim().ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("lfi-room:" + norm));
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    public static byte[] DeriveKey(string roomCode)
    {
        var norm = (roomCode ?? "").Trim().ToUpperInvariant();
        return SHA256.HashData(Encoding.UTF8.GetBytes("lfi-relay-v1-e2ee:" + norm));
    }

    public static byte[] EncryptBytes(byte[] key, byte[] plaintext)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var tag = new byte[TagSize];
        var cipher = new byte[plaintext.Length];
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plaintext, cipher, tag);

        var outBuf = new byte[NonceSize + TagSize + cipher.Length];
        Buffer.BlockCopy(nonce, 0, outBuf, 0, NonceSize);
        Buffer.BlockCopy(tag, 0, outBuf, NonceSize, TagSize);
        Buffer.BlockCopy(cipher, 0, outBuf, NonceSize + TagSize, cipher.Length);
        return outBuf;
    }

    public static byte[]? DecryptBytes(byte[] key, byte[] envelope)
    {
        if (envelope.Length < NonceSize + TagSize) return null;
        try
        {
            var nonce = envelope.AsSpan(0, NonceSize);
            var tag = envelope.AsSpan(NonceSize, TagSize);
            var cipher = envelope.AsSpan(NonceSize + TagSize);
            var plain = new byte[cipher.Length];
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, cipher, tag, plain);
            return plain;
        }
        catch { return null; }
    }

    public List<DropPeer> GetPeers()
    {
        lock (_sync)
            return _peers.Values.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public bool IsRelayPeer(string peerId)
    {
        lock (_sync) return _peers.ContainsKey(peerId);
    }

    public void Start(string serverUrl, string roomCode, string ownId, string ownName, string ownFingerprint)
    {
        Stop();
        if (string.IsNullOrWhiteSpace(serverUrl) || string.IsNullOrWhiteSpace(roomCode))
        {
            SetStatus(L.T("Укажите адрес Relay и код комнаты"));
            return;
        }
        if (!Uri.TryCreate(serverUrl.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("ws" or "wss"))
        {
            SetStatus(L.T("Адрес должен начинаться с wss:// или ws://"));
            return;
        }

        _serverUrl = uri.AbsoluteUri;
        _key = DeriveKey(roomCode);
        _roomHash = DeriveRoomHash(roomCode);
        _ownId = ownId;
        _ownName = DropProtocol.ResolveDeviceName(ownName);
        _ownFp = ownFingerprint;
        _cts = new CancellationTokenSource();
        _ = RunLoopAsync(_cts.Token);
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        ClientWebSocket? ws;
        lock (_sync)
        {
            cts = _cts;
            ws = _ws;
            _cts = null;
            _ws = null;
            _peers.Clear();
            foreach (var f in _incomingFiles.Values)
            {
                try { f.Stream.Dispose(); } catch { }
                try { f.Hasher.Dispose(); } catch { }
                try { if (File.Exists(f.TempPath)) File.Delete(f.TempPath); } catch { }
            }
            _incomingFiles.Clear();
            foreach (var tcs in _pendingOffers.Values)
                tcs.TrySetResult(new DropOfferResponse(false, "", false, "disconnected"));
            _pendingOffers.Clear();
        }
        try { cts?.Cancel(); } catch { }
        try { ws?.Dispose(); } catch { }
        try { cts?.Dispose(); } catch { }
        SetStatus(L.T("Отключён"));
        PeersChanged?.Invoke();
    }

    public void Dispose() => Stop();

    private void SetStatus(string status)
    {
        StatusText = status;
        StatusChanged?.Invoke();
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        int attempt = 0;
        while (!ct.IsCancellationRequested)
        {
            using var ws = new ClientWebSocket();
            ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(25);
            try
            {
                SetStatus(L.T("Подключение к Relay…"));
                var sep = _serverUrl.Contains('?') ? "&" : "?";
                var connectUri = new Uri($"{_serverUrl}{sep}room={_roomHash}&id={Uri.EscapeDataString(_ownId)}");
                await ws.ConnectAsync(connectUri, ct).ConfigureAwait(false);
                lock (_sync) _ws = ws;
                attempt = 0;
                SetStatus(L.T("Подключён"));
                await BroadcastHelloAsync(ct).ConfigureAwait(false);

                var buf = new byte[128 * 1024];
                using var ms = new MemoryStream();
                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    ms.SetLength(0);
                    WebSocketReceiveResult res;
                    do
                    {
                        res = await ws.ReceiveAsync(buf, ct).ConfigureAwait(false);
                        if (res.MessageType == WebSocketMessageType.Close) break;
                        ms.Write(buf, 0, res.Count);
                    } while (!res.EndOfMessage && ms.Length < 4 * 1024 * 1024);

                    if (res.MessageType == WebSocketMessageType.Close) break;
                    if (res.MessageType == WebSocketMessageType.Text && ms.Length > 0)
                        _ = HandleEnvelopeAsync(Encoding.UTF8.GetString(ms.ToArray()), ct);
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                SetStatus(L.F("Ошибка: {0}", ex.Message));
            }
            finally
            {
                lock (_sync)
                {
                    if (ReferenceEquals(_ws, ws)) _ws = null;
                    _peers.Clear();
                }
                PeersChanged?.Invoke();
            }

            if (ct.IsCancellationRequested) break;
            attempt = Math.Min(attempt + 1, 5);
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, 3 * attempt)), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task SendInnerAsync(string toId, InnerMessage inner, CancellationToken ct)
    {
        var ws = _ws;
        if (ws == null || ws.State != WebSocketState.Open) return;

        inner.fromId = _ownId;
        inner.fromName = _ownName;
        inner.fromFp = _ownFp;
        var plain = Utf8NoBom.GetBytes(JsonSerializer.Serialize(inner));
        var enc = EncryptBytes(_key, plain);
        var envJson = JsonSerializer.Serialize(new WireEnvelope
        {
            room = _roomHash,
            from = _ownId,
            to = toId,
            data = Convert.ToBase64String(enc),
        });
        var envBytes = Utf8NoBom.GetBytes(envJson);

        await _sendLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (ws.State == WebSocketState.Open)
                await ws.SendAsync(envBytes, WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
        }
        finally { _sendLock.Release(); }
    }

    public Task BroadcastHelloAsync(CancellationToken ct = default) =>
        SendInnerAsync("*", new InnerMessage { type = "hello", presence = PresenceProvider?.Invoke() ?? new ConnectPresence() }, ct);

    private async Task HandleEnvelopeAsync(string raw, CancellationToken ct)
    {
        try
        {
            var env = JsonSerializer.Deserialize<WireEnvelope>(raw, JsonOpts);
            if (env == null || string.IsNullOrEmpty(env.data) || env.from == _ownId) return;
            if (env.room != _roomHash) return;
            var plain = DecryptBytes(_key, Convert.FromBase64String(env.data));
            if (plain == null) return;
            var msg = JsonSerializer.Deserialize<InnerMessage>(Encoding.UTF8.GetString(plain), JsonOpts);
            if (msg == null || string.IsNullOrEmpty(msg.fromId) || msg.fromId == _ownId) return;

            bool isNewPeer;
            lock (_sync)
            {
                isNewPeer = !_peers.ContainsKey(msg.fromId);
                _peers[msg.fromId] = new DropPeer(
                    msg.fromId,
                    string.IsNullOrWhiteSpace(msg.fromName) ? msg.fromId : msg.fromName,
                    "relay",
                    0,
                    msg.fromFp ?? "",
                    DateTime.UtcNow,
                    ["file", "text", "chat", "relay"]);
            }
            if (isNewPeer)
            {
                PeersChanged?.Invoke();
                if (msg.type == "hello")
                    await SendInnerAsync(msg.fromId, new InnerMessage { type = "hello_ack", presence = PresenceProvider?.Invoke() ?? new ConnectPresence() }, ct).ConfigureAwait(false);
            }

            switch (msg.type)
            {
                case "msg":
                    ConnectMessageReceived?.Invoke(msg.fromId, msg.fromName, msg.kind, msg.text, msg.extra);
                    break;
                case "timer":
                    TimerSyncReceived?.Invoke(msg.fromName, msg.text, msg.seconds);
                    break;
                case "offer":
                    await HandleIncomingOfferAsync(msg, ct).ConfigureAwait(false);
                    break;
                case "offer_resp":
                    TaskCompletionSource<DropOfferResponse>? tcs;
                    lock (_sync) _pendingOffers.TryGetValue(msg.transferId, out tcs);
                    tcs?.TrySetResult(new DropOfferResponse(msg.accepted, msg.token, false, msg.accepted ? "" : "declined"));
                    break;
                case "file_start":
                    HandleFileStart(msg);
                    break;
                case "file_chunk":
                    HandleFileChunk(msg);
                    break;
                case "file_end":
                    HandleFileEnd(msg);
                    break;
            }
        }
        catch { }
    }

    private async Task HandleIncomingOfferAsync(InnerMessage msg, CancellationToken ct)
    {
        var files = msg.files ?? [];
        if (files.Count == 0) return;
        var offer = new DropOffer(msg.transferId, msg.fromId, msg.fromName, msg.fromFp, files, []);
        var pin = DropProtocol.ComputePairingCode(_ownFp, msg.fromFp, msg.transferId);

        var decision = OnOfferPrompt != null
            ? await OnOfferPrompt(offer, pin, false).ConfigureAwait(false)
            : new LfiDropService.IncomingOfferDecision(false, false);

        var tok = decision.Accepted ? Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant() : "";
        if (decision.Accepted)
            lock (_sync) _acceptedTokens[msg.transferId] = tok;

        await SendInnerAsync(msg.fromId, new InnerMessage
        {
            type = "offer_resp",
            transferId = msg.transferId,
            accepted = decision.Accepted,
            token = tok,
        }, ct).ConfigureAwait(false);
    }

    private void HandleFileStart(InnerMessage msg)
    {
        lock (_sync)
        {
            if (!_acceptedTokens.TryGetValue(msg.transferId, out var expected) || expected != msg.token)
                return;
        }
        var key = $"{msg.transferId}:{msg.fileIdx}";
        var dest = DropProtocol.GetUniqueDestPath(_receiveDir, msg.fileName);
        var tmp = dest + ".lfipart";
        var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 65536);
        lock (_sync)
        {
            _incomingFiles[key] = new IncomingRelayFile
            {
                Stream = fs,
                Hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256),
                TempPath = tmp,
                DestPath = dest,
                ExpectedSha = (msg.sha256 ?? "").ToLowerInvariant(),
                TotalBytes = msg.fileSize,
                PeerName = msg.fromName,
            };
        }
    }

    private void HandleFileChunk(InnerMessage msg)
    {
        var key = $"{msg.transferId}:{msg.fileIdx}";
        IncomingRelayFile? f;
        lock (_sync) _incomingFiles.TryGetValue(key, out f);
        if (f == null || string.IsNullOrEmpty(msg.chunk)) return;

        var data = Convert.FromBase64String(msg.chunk);
        f.Stream.Write(data, 0, data.Length);
        f.Hasher.AppendData(data);
        f.ReceivedBytes += data.Length;
        double bps = f.ReceivedBytes / Math.Max(0.05, f.Clock.Elapsed.TotalSeconds);
        ProgressChanged?.Invoke(new DropProgress(msg.transferId, true, f.PeerName, Path.GetFileName(f.DestPath), f.ReceivedBytes, f.TotalBytes, bps));
    }

    private void HandleFileEnd(InnerMessage msg)
    {
        var key = $"{msg.transferId}:{msg.fileIdx}";
        IncomingRelayFile? f;
        lock (_sync)
        {
            if (!_incomingFiles.Remove(key, out f)) return;
        }
        try
        {
            f.Stream.Dispose();
            var actual = Convert.ToHexString(f.Hasher.GetHashAndReset()).ToLowerInvariant();
            f.Hasher.Dispose();
            if (!string.IsNullOrEmpty(f.ExpectedSha) && !string.Equals(actual, f.ExpectedSha, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(f.TempPath); } catch { }
                return;
            }
            File.Move(f.TempPath, f.DestPath, overwrite: true);
            FilesReceived?.Invoke(f.PeerName, [f.DestPath]);
        }
        catch { try { if (File.Exists(f.TempPath)) File.Delete(f.TempPath); } catch { } }
    }

    // ------------------------------------------------------------------ IDropTransport

    public async Task<DropOfferResponse> OfferAsync(DropPeer peer, DropOffer offer, CancellationToken ct)
    {
        if (!IsConnected) return new DropOfferResponse(false, "", false, "relay_disconnected");
        var tcs = new TaskCompletionSource<DropOfferResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_sync) _pendingOffers[offer.TransferId] = tcs;

        try
        {
            await SendInnerAsync(peer.Id, new InnerMessage
            {
                type = "offer",
                transferId = offer.TransferId,
                files = offer.Files.ToList(),
            }, ct).ConfigureAwait(false);

            var done = await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromSeconds(60), ct)).ConfigureAwait(false);
            return done == tcs.Task ? await tcs.Task : new DropOfferResponse(false, "", false, "timeout");
        }
        finally
        {
            lock (_sync) _pendingOffers.Remove(offer.TransferId);
        }
    }

    public async Task<bool> SendFilesAsync(
        DropPeer peer, DropOffer offer, string transferToken, IProgress<DropProgress>? progress, CancellationToken ct)
    {
        if (!IsConnected) return false;
        long total = offer.Files.Sum(f => f.SizeBytes);
        long sent = 0;
        var sw = Stopwatch.StartNew();

        for (int i = 0; i < offer.Files.Count; i++)
        {
            var path = offer.LocalPaths[i];
            var meta = offer.Files[i];
            if (!File.Exists(path)) return false;

            await SendInnerAsync(peer.Id, new InnerMessage
            {
                type = "file_start",
                transferId = offer.TransferId,
                fileIdx = i,
                fileName = meta.Name,
                fileSize = meta.SizeBytes,
                sha256 = meta.Sha256,
                token = transferToken,
            }, ct).ConfigureAwait(false);

            await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, ChunkSize, useAsync: true);
            var buf = new byte[ChunkSize];
            int n;
            while ((n = await fs.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                await SendInnerAsync(peer.Id, new InnerMessage
                {
                    type = "file_chunk",
                    transferId = offer.TransferId,
                    fileIdx = i,
                    chunk = Convert.ToBase64String(buf.AsSpan(0, n)),
                }, ct).ConfigureAwait(false);

                sent += n;
                double bps = sent / Math.Max(0.05, sw.Elapsed.TotalSeconds);
                var p = new DropProgress(offer.TransferId, false, peer.Name, meta.Name, sent, total, bps);
                progress?.Report(p);
                ProgressChanged?.Invoke(p);
            }

            await SendInnerAsync(peer.Id, new InnerMessage
            {
                type = "file_end",
                transferId = offer.TransferId,
                fileIdx = i,
            }, ct).ConfigureAwait(false);
        }
        return true;
    }

    public async Task<bool> SendTextAsync(DropPeer peer, string text, CancellationToken ct) =>
        await SendConnectMessageAsync(peer, "msg", text, "", ct).ConfigureAwait(false);

    public async Task<bool> SendConnectMessageAsync(DropPeer peer, string kind, string text, string extra, CancellationToken ct)
    {
        if (!IsConnected) return false;
        await SendInnerAsync(peer.Id, new InnerMessage { type = "msg", kind = kind, text = text, extra = extra }, ct).ConfigureAwait(false);
        return true;
    }

    public async Task<bool> SendTimerSyncAsync(DropPeer peer, string label, int seconds, CancellationToken ct)
    {
        if (!IsConnected) return false;
        await SendInnerAsync(peer.Id, new InnerMessage { type = "timer", text = label, seconds = seconds }, ct).ConfigureAwait(false);
        return true;
    }
}
