using System.IO;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class LfiConnectTests
{
    [Theory]
    [InlineData("26.142.10.5", "Radmin")]
    [InlineData("100.80.12.34", "Tailscale")]
    [InlineData("192.168.1.42", "LAN")]
    [InlineData("10.0.0.7", "LAN")]
    [InlineData("127.0.0.1", "Local")]
    [InlineData("not-an-ip", "IP")]
    public void ClassifyNetwork_IdentifiesLanRadminAndTailscale(string ip, string expected)
    {
        Assert.Equal(expected, DropProtocol.ClassifyNetwork(ip));
    }

    [Theory]
    [InlineData("26.142.10.5", "26.142.10.5", DropProtocol.DefaultPort)]
    [InlineData("192.168.1.20:30123", "192.168.1.20", 30123)]
    public void ParseHostPort_AcceptsValidEndpoints(string input, string expectedHost, int expectedPort)
    {
        var parsed = DropProtocol.ParseHostPort(input);
        Assert.NotNull(parsed);
        Assert.Equal(expectedHost, parsed!.Value.Host);
        Assert.Equal(expectedPort, parsed.Value.Port);
    }

    [Theory]
    [InlineData("")]
    [InlineData("26.142.10.5:80")]
    [InlineData("26.142.10.5:99999")]
    [InlineData("hello.world")]
    public void ParseHostPort_RejectsInvalidEndpoints(string input)
    {
        Assert.Null(DropProtocol.ParseHostPort(input));
    }

    [Fact]
    public void ConnectStore_PersistsContactsCapsHistoryAndTracksUnread()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "lfi-connect-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        var peersPath = Path.Combine(tmp, "peers.json");
        var chatPath = Path.Combine(tmp, "chat.json");

        try
        {
            var store = new ConnectStore(peersPath, chatPath);
            store.UpsertContact(new ConnectContact
            {
                Id = "p1",
                Name = "RADMIN-PC",
                Host = "26.10.20.30",
                Port = 29346,
                Fingerprint = "abcd1234",
                Manual = true,
            });

            for (int i = 0; i < ConnectStore.MaxMessagesPerPeer + 15; i++)
                store.AddMessage(new ConnectMessage { PeerId = "p1", Outgoing = false, Kind = "msg", Text = $"m{i}" }, markUnread: true);

            Assert.Equal(ConnectStore.MaxMessagesPerPeer, store.GetMessages("p1").Count);
            Assert.Equal(ConnectStore.MaxMessagesPerPeer + 15, store.UnreadTotal);

            store.MarkRead("p1");
            Assert.Equal(0, store.UnreadTotal);

            // Reload from disk verifies atomic UTF-8 persistence
            var reloaded = new ConnectStore(peersPath, chatPath);
            Assert.Single(reloaded.GetContacts());
            Assert.Equal("RADMIN-PC", reloaded.GetContacts()[0].Name);
            Assert.Equal("26.10.20.30", reloaded.GetContacts()[0].Host);
            Assert.Equal(ConnectStore.MaxMessagesPerPeer, reloaded.GetMessages("p1").Count);
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    [Fact]
    public async Task LfiConnect_EndToEndTls_HelloPingMsgAndTimer()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "lfi-connect-e2e-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);

        try
        {
            using var a = new LfiDropService
            {
                PresenceProvider = () => new ConnectPresence { Game = "CS2", Track = "Demo Song", Version = "2.5.5" },
            };
            using var b = new LfiDropService
            {
                PresenceProvider = () => new ConnectPresence { Game = "Dota 2", Version = "2.5.5" },
            };

            Assert.True(a.Start("id-a", "PC-A", port: 0, loopbackOnly: true,
                certPath: Path.Combine(tmp, "a.pfx"), trustedPath: Path.Combine(tmp, "a-trust.json")));
            Assert.True(b.Start("id-b", "PC-B", port: 0, loopbackOnly: true,
                certPath: Path.Combine(tmp, "b.pfx"), trustedPath: Path.Combine(tmp, "b-trust.json")));

            // Add-by-IP hello
            var (peerB, presenceB, err) = await a.ProbeHelloAsync("127.0.0.1", b.Port, null, CancellationToken.None);
            Assert.Null(err);
            Assert.NotNull(peerB);
            Assert.Equal("PC-B", peerB!.Name);
            Assert.Equal("Dota 2", presenceB!.Game);

            // Ping returns updated presence
            var (online, pingPresence) = await a.PingPeerAsync(peerB, null, CancellationToken.None);
            Assert.True(online);
            Assert.Equal("Dota 2", pingPresence!.Game);

            // Messages: chat, track, invite, poke
            var got = new List<(string Kind, string Text)>();
            b.ConnectMessageReceived += (_, _, kind, text, _) => got.Add((kind, text));

            Assert.True(await a.SendConnectMessageAsync(peerB, "msg", "Привет!", "", CancellationToken.None));
            Assert.True(await a.SendConnectMessageAsync(peerB, "track", "Artist — Song", "", CancellationToken.None));
            Assert.True(await a.SendConnectMessageAsync(peerB, "invite", "Го в CS2!", "CS2", CancellationToken.None));
            Assert.True(await a.SendConnectMessageAsync(peerB, "poke", "", "", CancellationToken.None));

            Assert.Contains(got, g => g.Kind == "msg" && g.Text == "Привет!");
            Assert.Contains(got, g => g.Kind == "track" && g.Text == "Artist — Song");
            Assert.Contains(got, g => g.Kind == "invite" && g.Text == "Го в CS2!");
            Assert.Contains(got, g => g.Kind == "poke");

            // Timer sync
            string? gotTimerLabel = null;
            int gotTimerSeconds = 0;
            b.TimerSyncReceived += (_, label, sec) => { gotTimerLabel = label; gotTimerSeconds = sec; };
            Assert.True(await a.SendTimerSyncAsync(peerB, "Pomodoro", 1500, CancellationToken.None));
            Assert.Equal("Pomodoro", gotTimerLabel);
            Assert.Equal(1500, gotTimerSeconds);
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    [Fact]
    public void Settings_ConnectFieldsStayLocal()
    {
        var s = new Settings();
        Assert.True(s.ConnectEnabled);
        Assert.True(s.ConnectShareGame);
        Assert.True(s.ConnectShareMusic);
        Assert.False(s.ConnectInvisible);
        Assert.False(s.ConnectShareClipboard);
        Assert.False(s.RelayEnabled);
        Assert.DoesNotContain(nameof(Settings.LanDropDeviceId), Settings.ShareableConfigKeys);
        Assert.DoesNotContain(nameof(Settings.ConnectEnabled), Settings.ShareableConfigKeys);
        Assert.DoesNotContain(nameof(Settings.RelayRoomCode), Settings.ShareableConfigKeys);
    }

    [Theory]
    [InlineData("192.168.1.42", true)]
    [InlineData("10.0.0.7", true)]
    [InlineData("172.16.5.10", true)]
    [InlineData("26.142.10.5", false)]   // Radmin VPN excluded!
    [InlineData("100.80.12.34", false)]  // Tailscale excluded!
    [InlineData("8.8.8.8", false)]       // Internet excluded!
    [InlineData("relay", false)]         // Relay excluded!
    public void IsStrictLan_AllowsOnlyPrivateLanAndBlocksVlanAndRelay(string ip, bool expected)
    {
        Assert.Equal(expected, DropProtocol.IsStrictLan(ip));
    }

    [Fact]
    public async Task SharedClipboard_RequiresBothEnabledAndTrusted_AndTransfersTextAndImage()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "lfi-clip-e2e-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);

        try
        {
            bool bClipEnabled = false;
            using var a = new LfiDropService { AllowLoopbackForClipboard = true, PresenceProvider = () => new ConnectPresence { ClipboardSync = true } };
            using var b = new LfiDropService { AllowLoopbackForClipboard = true, PresenceProvider = () => new ConnectPresence { ClipboardSync = bClipEnabled } };

            Assert.True(a.Start("id-a", "PC-A", port: 0, loopbackOnly: true,
                certPath: Path.Combine(tmp, "a.pfx"), trustedPath: Path.Combine(tmp, "a-t.json")));
            Assert.True(b.Start("id-b", "PC-B", port: 0, loopbackOnly: true,
                certPath: Path.Combine(tmp, "b.pfx"), trustedPath: Path.Combine(tmp, "b-t.json")));

            var peerB = new DropPeer("id-b", "PC-B", "127.0.0.1", b.Port, b.Fingerprint, DateTime.UtcNow, ["file"]);
            b.AddTrustedPeer("id-a", "PC-A", a.Fingerprint);

            // Blocked when receiver has clipboard sync disabled
            Assert.False(await a.SendClipboardAsync(peerB, "text", "secret", null, "h1", CancellationToken.None));

            // Succeeds when BOTH enabled and trusted
            bClipEnabled = true;
            string? gotKind = null, gotText = null;
            byte[]? gotImg = null;
            b.ClipboardReceived += (_, kind, text, img, _) => { gotKind = kind; gotText = text; gotImg = img; };

            Assert.True(await a.SendClipboardAsync(peerB, "text", "https://example.com", null, "h2", CancellationToken.None));
            Assert.Equal("text", gotKind);
            Assert.Equal("https://example.com", gotText);

            await Task.Delay(450); // respect per-peer clipboard anti-spam cooldown
            byte[] samplePng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
            Assert.True(await a.SendClipboardAsync(peerB, "image", "", samplePng, "h3", CancellationToken.None));
            Assert.Equal("image", gotKind);
            Assert.Equal(samplePng, gotImg);
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    [Fact]
    public void RelayCrypto_EncryptsDecryptsAndRejectsWrongRoomCode()
    {
        var code = RelayDropTransport.GenerateRoomCode();
        Assert.Equal(9, code.Length);
        Assert.Equal('-', code[4]);

        var key1 = RelayDropTransport.DeriveKey(code);
        var key2 = RelayDropTransport.DeriveKey("WRONG-CODE");
        var hash = RelayDropTransport.DeriveRoomHash(code);
        Assert.DoesNotContain(code, hash, StringComparison.OrdinalIgnoreCase);

        var plain = System.Text.Encoding.UTF8.GetBytes("Секретное сообщение Relay E2EE");
        var enc = RelayDropTransport.EncryptBytes(key1, plain);
        Assert.Equal(plain, RelayDropTransport.DecryptBytes(key1, enc));
        Assert.Null(RelayDropTransport.DecryptBytes(key2, enc));
    }
}
