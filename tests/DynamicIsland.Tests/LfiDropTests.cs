using System.IO;
using System.Net.Http;
using System.Text;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class LfiDropTests
{
    [Theory]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("CON.txt", "_CON.txt")]
    [InlineData("nul", "_nul")]
    [InlineData("a<b>c:d.png", "a_b_c_d.png")]
    [InlineData("   ...  ", "file")]
    public void SanitizeFileName_StripsTraversalAndReservedNames(string input, string expected)
    {
        Assert.Equal(expected, DropProtocol.SanitizeFileName(input));
    }

    [Fact]
    public void ComputePairingCode_IsSymmetricAndSixDigits()
    {
        var c1 = DropProtocol.ComputePairingCode("aaaa1111", "bbbb2222", "tx-1");
        var c2 = DropProtocol.ComputePairingCode("bbbb2222", "aaaa1111", "tx-1");
        Assert.Equal(c1, c2);
        Assert.Equal(6, c1.Length);
        Assert.All(c1, ch => Assert.InRange(ch, '0', '9'));
    }

    [Fact]
    public void ParseBeacon_RejectsSelfAndInvalidPackets()
    {
        var ok = Encoding.UTF8.GetBytes("""{"v":1,"id":"peer-2","name":"PC-Friend","port":29346,"fp":"abc123"}""");
        var parsed = LanDiscoveryService.ParseBeacon(ok, "192.168.1.55", "peer-1", DateTime.UtcNow);
        Assert.NotNull(parsed);
        Assert.Equal("PC-Friend", parsed!.Name);
        Assert.Equal("192.168.1.55", parsed.Host);
        Assert.Equal(29346, parsed.Port);

        Assert.Null(LanDiscoveryService.ParseBeacon(ok, "192.168.1.55", "peer-2", DateTime.UtcNow));
        Assert.Null(LanDiscoveryService.ParseBeacon(Encoding.UTF8.GetBytes("""{"v":99,"id":"x","port":29346}"""), "192.168.1.55", "peer-1", DateTime.UtcNow));
    }

    [Fact]
    public async Task LfiDrop_EndToEndTlsTransfer_VerifiesHashPairsAndSendsText()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "lfi-drop-e2e-" + Guid.NewGuid().ToString("N"));
        var recvDir = Path.Combine(tmp, "recv");
        Directory.CreateDirectory(tmp);
        Directory.CreateDirectory(recvDir);
        var srcFile = Path.Combine(tmp, "документ.txt");
        await File.WriteAllTextAsync(srcFile, "Секретное сообщение по TLS!");

        try
        {
            using var sender = new LfiDropService();
            using var receiver = new LfiDropService { ReceiveDir = recvDir, AutoAcceptTrusted = true };

            Assert.True(sender.Start("sender-id", "SENDER-PC", port: 0, loopbackOnly: true,
                certPath: Path.Combine(tmp, "sender.pfx"), trustedPath: Path.Combine(tmp, "sender-trust.json")));
            Assert.True(receiver.Start("recv-id", "RECV-PC", port: 0, loopbackOnly: true,
                certPath: Path.Combine(tmp, "recv.pfx"), trustedPath: Path.Combine(tmp, "recv-trust.json")));

            string? capturedPin = null;
            receiver.OnOfferPrompt = (offer, pin, trusted) =>
            {
                capturedPin = pin;
                return Task.FromResult(new LfiDropService.IncomingOfferDecision(Accepted: true, TrustPeer: true));
            };

            string? receivedFile = null;
            receiver.FilesReceived += (_, paths) => receivedFile = paths.FirstOrDefault();

            var recvPeer = new DropPeer("recv-id", "RECV-PC", "127.0.0.1", receiver.Port, receiver.Fingerprint, DateTime.UtcNow, ["file", "text"]);
            var hash = await DropProtocol.ComputeSha256Async(srcFile, CancellationToken.None);
            var offer = new DropOffer("tx-42", "sender-id", "SENDER-PC", sender.Fingerprint,
                [new DropFileMeta("документ.txt", new FileInfo(srcFile).Length, hash)],
                [srcFile]);

            var resp = await sender.OfferAsync(recvPeer, offer, CancellationToken.None);
            Assert.True(resp.Accepted);
            Assert.True(resp.Trusted);
            Assert.Equal(DropProtocol.ComputePairingCode(sender.Fingerprint, receiver.Fingerprint, "tx-42"), capturedPin);

            bool sent = await sender.SendFilesAsync(recvPeer, offer, resp.TransferToken, progress: null, CancellationToken.None);
            Assert.True(sent);
            Assert.NotNull(receivedFile);
            Assert.Equal("Секретное сообщение по TLS!", await File.ReadAllTextAsync(receivedFile!));

            // Trusted peer text transfer works immediately
            string? gotText = null;
            receiver.TextReceived += (_, txt) => gotText = txt;
            Assert.True(await sender.SendTextAsync(recvPeer, "привет с другого ПК", CancellationToken.None));
            Assert.Equal("привет с другого ПК", gotText);

            // Second offer from trusted peer auto-accepts without prompting
            receiver.OnOfferPrompt = (_, _, _) => throw new InvalidOperationException("Should auto-accept trusted peer");
            var resp2 = await sender.OfferAsync(recvPeer, offer with { TransferId = "tx-43" }, CancellationToken.None);
            Assert.True(resp2.Accepted);
            Assert.True(resp2.Trusted);
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    [Fact]
    public async Task LanShare_SupportsPhoneUploadAndDownloadFromUrl()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "lfi-share-ext-" + Guid.NewGuid().ToString("N"));
        var recvDir = Path.Combine(tmp, "recv");
        Directory.CreateDirectory(tmp);
        Directory.CreateDirectory(recvDir);
        var src = Path.Combine(tmp, "shared.txt");
        await File.WriteAllTextAsync(src, "lan-url-payload");

        try
        {
            using var svc = new LanShareService { ReceiveDir = recvDir };
            string? uploadedPath = null;
            svc.FileUploaded += p => uploadedPath = p;

            var (session, err) = svc.Start([src], duration: TimeSpan.FromMinutes(2), hostIpOverride: "127.0.0.1", port: 0);
            Assert.Null(err);
            Assert.NotNull(session);

            // PC-to-PC receive by pasted share URL
            var (dlPath, dlErr) = await LanShareService.DownloadFromUrlAsync(session!.Url, recvDir);
            Assert.Null(dlErr);
            Assert.NotNull(dlPath);
            Assert.Equal("lan-url-payload", await File.ReadAllTextAsync(dlPath!));

            // Phone-to-PC upload
            using var http = new HttpClient();
            using var req = new HttpRequestMessage(HttpMethod.Post, session.Url + "upload")
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("from-phone")),
            };
            req.Headers.Add("X-File-Name", Uri.EscapeDataString("фото.txt"));
            var upResp = await http.SendAsync(req);
            Assert.True(upResp.IsSuccessStatusCode);
            Assert.NotNull(uploadedPath);
            Assert.Equal("from-phone", await File.ReadAllTextAsync(uploadedPath!));
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }
}
