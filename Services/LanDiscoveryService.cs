using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace DynamicIsland.Services;

/// <summary>
/// Lightweight UDP multicast/broadcast discovery for finding other LeFleur Island instances on the same LAN.
/// Zero sockets and zero CPU when stopped.
/// </summary>
public sealed class LanDiscoveryService : IDisposable
{
    private static readonly TimeSpan PeerTtl = TimeSpan.FromSeconds(65);
    private static readonly TimeSpan AnnounceInterval = TimeSpan.FromSeconds(25);
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private sealed class BeaconPacket
    {
        public int v { get; set; } = DropProtocol.Version;
        public string id { get; set; } = "";
        public string name { get; set; } = "";
        public int port { get; set; }
        public string fp { get; set; } = "";
        public string[] caps { get; set; } = ["file", "text"];
    }

    private UdpClient? _udp;
    private CancellationTokenSource? _cts;
    private string _ownId = "";
    private string _ownName = "";
    private int _ownPort;
    private string _ownFp = "";
    private readonly object _sync = new();
    private readonly Dictionary<string, DropPeer> _peers = new(StringComparer.Ordinal);

    public bool IsRunning => _udp != null;
    public event Action? PeersChanged;

    public List<DropPeer> GetPeers()
    {
        var now = DateTime.UtcNow;
        lock (_sync)
        {
            PruneLocked(now);
            return _peers.Values
                .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
    }

    public bool Start(string ownId, string ownName, int dropPort, string certFingerprint, int discoveryPort = DropProtocol.DiscoveryPort)
    {
        Stop();

        _ownId = ownId;
        _ownName = DropProtocol.ResolveDeviceName(ownName);
        _ownPort = dropPort;
        _ownFp = certFingerprint;

        try
        {
            var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, discoveryPort));
            udp.EnableBroadcast = true;

            try
            {
                var group = IPAddress.Parse(DropProtocol.MulticastGroup);
                udp.JoinMulticastGroup(group);
            }
            catch (Exception ex)
            {
                Log.Write("lan-discovery: multicast join skipped: " + ex.Message);
            }

            _udp = udp;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _ = ReceiveLoopAsync(udp, ct);
            _ = AnnounceLoopAsync(udp, discoveryPort, ct);
            Log.Write($"lan-discovery: active as '{_ownName}' (port {discoveryPort} -> drop {_ownPort})");
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("lan-discovery start failed: " + ex.Message);
            Stop();
            return false;
        }
    }

    public void UpdateIdentity(string ownName, int dropPort, string certFingerprint)
    {
        _ownName = DropProtocol.ResolveDeviceName(ownName);
        _ownPort = dropPort;
        _ownFp = certFingerprint;
        AnnounceNow();
    }

    public void AnnounceNow(int discoveryPort = DropProtocol.DiscoveryPort)
    {
        var udp = _udp;
        if (udp == null) return;
        _ = Task.Run(() => SendBeaconAsync(udp, discoveryPort));
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        UdpClient? udp;
        bool hadPeers;
        lock (_sync)
        {
            cts = _cts;
            udp = _udp;
            hadPeers = _peers.Count > 0;
            _cts = null;
            _udp = null;
            _peers.Clear();
        }
        try { cts?.Cancel(); } catch { }
        try { udp?.Dispose(); } catch { }
        try { cts?.Dispose(); } catch { }
        if (hadPeers) PeersChanged?.Invoke();
    }

    public void Dispose() => Stop();

    private async Task AnnounceLoopAsync(UdpClient udp, int discoveryPort, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await SendBeaconAsync(udp, discoveryPort).ConfigureAwait(false);
            try { await Task.Delay(AnnounceInterval, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            bool changed;
            lock (_sync) changed = PruneLocked(DateTime.UtcNow);
            if (changed) PeersChanged?.Invoke();
        }
    }

    private async Task SendBeaconAsync(UdpClient udp, int discoveryPort)
    {
        if (string.IsNullOrEmpty(_ownId) || _ownPort <= 0) return;
        try
        {
            var payload = Utf8NoBom.GetBytes(JsonSerializer.Serialize(new BeaconPacket
            {
                v = DropProtocol.Version,
                id = _ownId,
                name = _ownName,
                port = _ownPort,
                fp = _ownFp,
                caps = ["file", "text"],
            }));

            // Send across EVERY active IPv4 adapter (Wi-Fi, Ethernet, Radmin VPN 26.x, Tailscale, ZeroTier).
            var groupEp = new IPEndPoint(IPAddress.Parse(DropProtocol.MulticastGroup), discoveryPort);
            var bcastEp = new IPEndPoint(IPAddress.Broadcast, discoveryPort);
            try { await udp.SendAsync(payload, payload.Length, groupEp).ConfigureAwait(false); } catch { }
            try { await udp.SendAsync(payload, payload.Length, bcastEp).ConfigureAwait(false); } catch { }

            foreach (var (localIp, subnetBcast) in ListInterfaceBroadcasts())
            {
                try
                {
                    using var ifaceUdp = new UdpClient(new IPEndPoint(localIp, 0));
                    ifaceUdp.EnableBroadcast = true;
                    try { await ifaceUdp.SendAsync(payload, payload.Length, groupEp).ConfigureAwait(false); } catch { }
                    if (subnetBcast != null)
                        try { await ifaceUdp.SendAsync(payload, payload.Length, new IPEndPoint(subnetBcast, discoveryPort)).ConfigureAwait(false); } catch { }
                }
                catch { }
            }
        }
        catch { }
    }

    private static List<(IPAddress LocalIp, IPAddress? Broadcast)> ListInterfaceBroadcasts()
    {
        var list = new List<(IPAddress, IPAddress?)>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var ipBytes = ua.Address.GetAddressBytes();
                    if (ipBytes[0] == 127 || (ipBytes[0] == 169 && ipBytes[1] == 254)) continue;

                    IPAddress? bcast = null;
                    if (ua.IPv4Mask != null)
                    {
                        var maskBytes = ua.IPv4Mask.GetAddressBytes();
                        if (maskBytes.Length == 4)
                        {
                            var bc = new byte[4];
                            for (int i = 0; i < 4; i++) bc[i] = (byte)(ipBytes[i] | ~maskBytes[i]);
                            bcast = new IPAddress(bc);
                        }
                    }
                    list.Add((ua.Address, bcast));
                }
            }
        }
        catch { }
        return list;
    }

    private async Task ReceiveLoopAsync(UdpClient udp, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult res;
            try { res = await udp.ReceiveAsync(ct).ConfigureAwait(false); }
            catch { break; }

            if (res.Buffer.Length == 0 || res.Buffer.Length > 1024) continue;
            var peer = ParseBeacon(res.Buffer, res.RemoteEndPoint.Address.ToString(), _ownId, DateTime.UtcNow);
            if (peer == null) continue;

            bool changed;
            lock (_sync)
            {
                changed = !_peers.TryGetValue(peer.Id, out var prev)
                    || prev.Name != peer.Name
                    || prev.Host != peer.Host
                    || prev.Port != peer.Port
                    || prev.CertFingerprint != peer.CertFingerprint;
                _peers[peer.Id] = peer;
            }
            if (changed) PeersChanged?.Invoke();
        }
    }

    internal static DropPeer? ParseBeacon(byte[] bytes, string remoteIp, string ownId, DateTime utcNow)
    {
        try
        {
            var p = JsonSerializer.Deserialize<BeaconPacket>(Encoding.UTF8.GetString(bytes));
            if (p == null || p.v != DropProtocol.Version) return null;
            if (string.IsNullOrWhiteSpace(p.id) || string.Equals(p.id, ownId, StringComparison.Ordinal)) return null;
            if (p.port is < 1024 or > 65535) return null;
            var name = string.IsNullOrWhiteSpace(p.name) ? remoteIp : p.name.Trim();
            if (name.Length > 64) name = name[..64];
            var fp = (p.fp ?? "").Trim().ToLowerInvariant();
            return new DropPeer(p.id.Trim(), name, remoteIp, p.port, fp, utcNow, p.caps ?? ["file"]);
        }
        catch
        {
            return null;
        }
    }

    private bool PruneLocked(DateTime utcNow)
    {
        List<string>? stale = null;
        foreach (var kv in _peers)
        {
            if (utcNow - kv.Value.LastSeenUtc > PeerTtl)
                (stale ??= []).Add(kv.Key);
        }
        if (stale == null) return false;
        foreach (var k in stale) _peers.Remove(k);
        return true;
    }
}
