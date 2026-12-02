using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class TrackLyricsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "Atoll_TrackLyrics_" + Guid.NewGuid().ToString("N")[..8]);

    public TrackLyricsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    // ------------------------------------------------------------------ TrackLyrics format parsers

    [Fact]
    public void ReadsSidecarLrc_AndStripsEnhancedWordTags()
    {
        var mp3 = Path.Combine(_dir, "song.mp3");
        File.WriteAllBytes(mp3, []);
        File.WriteAllText(Path.Combine(_dir, "song.lrc"),
            "[00:05.00]<00:05.10>Привет, <00:05.50>мир\n[00:10.00]Вторая строка\n",
            Encoding.UTF8);

        var res = TrackLyrics.ReadSynced(mp3);
        Assert.NotNull(res);
        Assert.True(res.Synced);
        Assert.Equal(["Привет, мир", "Вторая строка"], res.Lines.Select(l => l.Text));
        Assert.Equal([TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)], res.Lines.Select(l => l.Time));
    }

    [Fact]
    public void ReadsMp3Id3v23Uslt_Utf16()
    {
        var lrc = "[00:12.34]First line\n[00:24.50]Second line";
        var uslt = BuildUslt(encoding: 1, lang: "rus", desc: "", text: lrc, Encoding.Unicode, bom: true);
        var mp3 = BuildId3Tag(version: 3, ("USLT", uslt));

        using var ms = new MemoryStream(mp3);
        var res = TrackLyrics.ReadFromStream(ms, ".mp3");

        Assert.NotNull(res);
        Assert.True(res.Synced);
        Assert.Equal(["First line", "Second line"], res.Lines.Select(l => l.Text));
    }

    [Fact]
    public void ReadsMp3Id3v24TxxxSyncedLyrics_Utf8()
    {
        var lrc = "[00:01.00]Line A\n[00:02.00]Line B";
        var txxx = BuildTxxx(encoding: 3, desc: "SYNCEDLYRICS", text: lrc, Encoding.UTF8);
        var plainUslt = BuildUslt(encoding: 3, lang: "eng", desc: "", text: "Plain text only\nNo stamps", Encoding.UTF8, bom: false);
        var mp3 = BuildId3Tag(version: 4, ("USLT", plainUslt), ("TXXX", txxx));

        using var ms = new MemoryStream(mp3);
        var res = TrackLyrics.ReadFromStream(ms, ".mp3");

        Assert.NotNull(res);
        Assert.True(res.Synced);
        Assert.Equal(["Line A", "Line B"], res.Lines.Select(l => l.Text));
    }

    [Fact]
    public void ReadsMp3Id3SyltBinaryFrames_LineAndSyllableModes()
    {
        // Syllable-synced SYLT where lines are separated by newlines
        var sylt = BuildSylt([
            (1000, "Hel"),
            (1300, "lo\n"),
            (2500, "World\n"),
        ]);
        var mp3 = BuildId3Tag(version: 3, ("SYLT", sylt));

        using var ms = new MemoryStream(mp3);
        var res = TrackLyrics.ReadFromStream(ms, ".mp3");

        Assert.NotNull(res);
        Assert.True(res.Synced);
        Assert.Equal([TimeSpan.FromMilliseconds(1000), TimeSpan.FromMilliseconds(2500)], res.Lines.Select(l => l.Time));
        Assert.Equal(["Hello", "World"], res.Lines.Select(l => l.Text));
    }

    [Fact]
    public void UnsyncedEmbeddedTextIsSkipped()
    {
        var plain = BuildUslt(encoding: 3, lang: "eng", desc: "", text: "Just plain text\nWithout timestamps", Encoding.UTF8, bom: false);
        var mp3 = BuildId3Tag(version: 3, ("USLT", plain));

        using var ms = new MemoryStream(mp3);
        Assert.Null(TrackLyrics.ReadFromStream(ms, ".mp3"));
    }

    [Fact]
    public void ReadsFlacVorbisComment()
    {
        var commentBlock = BuildVorbisCommentBlock([
            ("UNSYNCEDLYRICS", "Plain text ignored"),
            ("LYRICS", "[00:08.00]Flac line one\n[00:16.00]Flac line two"),
        ]);
        using var ms = new MemoryStream();
        ms.Write("fLaC"u8);
        // Header: last block = 1, type = 4 (VORBIS_COMMENT)
        ms.WriteByte(0x84);
        ms.WriteByte((byte)((commentBlock.Length >> 16) & 0xFF));
        ms.WriteByte((byte)((commentBlock.Length >> 8) & 0xFF));
        ms.WriteByte((byte)(commentBlock.Length & 0xFF));
        ms.Write(commentBlock);
        ms.Write(new byte[16]); // fake audio frame tail

        var res = TrackLyrics.ReadFromStream(ms, ".flac");
        Assert.NotNull(res);
        Assert.True(res.Synced);
        Assert.Equal(["Flac line one", "Flac line two"], res.Lines.Select(l => l.Text));
    }

    [Fact]
    public void ReadsOpusOggCommentPacket()
    {
        var commentBody = BuildVorbisCommentBlock([("LYRICS", "[00:03.50]Opus synced")]);
        var packet0 = Encoding.ASCII.GetBytes("OpusHead\x01\x02");
        var packet1 = new byte[8 + commentBody.Length];
        "OpusTags"u8.CopyTo(packet1);
        commentBody.CopyTo(packet1, 8);

        using var ms = new MemoryStream();
        WriteOggPage(ms, serial: 1, seq: 0, packet0);
        WriteOggPage(ms, serial: 1, seq: 1, packet1);

        var res = TrackLyrics.ReadFromStream(ms, ".opus");
        Assert.NotNull(res);
        Assert.True(res.Synced);
        Assert.Equal(["Opus synced"], res.Lines.Select(l => l.Text));
    }

    [Fact]
    public void ReadsMp4LyricsAtom()
    {
        var text = "[00:20.00]M4A karaoke";
        var textBytes = Encoding.UTF8.GetBytes(text);
        var dataPayload = new byte[8 + textBytes.Length];
        dataPayload[3] = 1; // UTF-8 type indicator
        textBytes.CopyTo(dataPayload, 8);

        var dataBox = Box("data", dataPayload);
        var lyrBox = Box([(byte)0xA9, (byte)'l', (byte)'y', (byte)'r'], dataBox);
        var ilst = Box("ilst", lyrBox);
        var metaPayload = new byte[4 + ilst.Length]; // 4-byte FullBox version/flags
        ilst.CopyTo(metaPayload, 4);
        var meta = Box("meta", metaPayload);
        var udta = Box("udta", meta);
        var moov = Box("moov", udta);
        var ftyp = Box("ftyp", "M4A "u8.ToArray());

        using var ms = new MemoryStream();
        ms.Write(ftyp);
        ms.Write(moov);

        var res = TrackLyrics.ReadFromStream(ms, ".m4a");
        Assert.NotNull(res);
        Assert.True(res.Synced);
        Assert.Equal(["M4A karaoke"], res.Lines.Select(l => l.Text));
    }

    [Fact]
    public void IgnoresHttpUrls()
    {
        Assert.Null(TrackLyrics.ReadSynced("https://example.com/stream.mp3"));
    }

    // ------------------------------------------------------------------ LyricsService priority order

    [Fact]
    public async Task PriorityOrder_CacheFirst_ThenTrack_ThenOnline()
    {
        var cacheDir = Path.Combine(_dir, "cache");
        int httpCalls = 0;
        var handler = new StubHandler(req =>
        {
            httpCalls++;
            if (req.RequestUri!.AbsoluteUri.Contains("lrclib.net/api/get"))
                return StubHandler.Json("""{"syncedLyrics":"[00:30.00]From LRCLIB"}""");
            return StubHandler.Json("[]");
        });
        using var http = new HttpClient(handler);
        var svc = new LyricsService(cacheDir, http);

        var trackPath = Path.Combine(_dir, "track.mp3");
        File.WriteAllBytes(trackPath, BuildId3Tag(3,
            ("USLT", BuildUslt(3, "eng", "", "[00:10.00]From track tag", Encoding.UTF8, bom: false))));

        // 1) Cache miss -> reads track file (0 HTTP calls) and saves to cache
        var first = await svc.GetAsync("Artist", "Song", TimeSpan.FromSeconds(180), filePath: trackPath);
        Assert.NotNull(first);
        Assert.Equal("From track tag", first.Lines[0].Text);
        Assert.Equal(0, httpCalls);

        // 2) Replace track file lyrics -> second lookup MUST hit cache first (new instance checks disk cache)
        File.WriteAllBytes(trackPath, BuildId3Tag(3,
            ("USLT", BuildUslt(3, "eng", "", "[00:10.00]Modified track tag", Encoding.UTF8, bom: false))));
        var svc2 = new LyricsService(cacheDir, http);
        var second = await svc2.GetAsync("Artist", "Song", TimeSpan.FromSeconds(180), filePath: trackPath);
        Assert.NotNull(second);
        Assert.Equal("From track tag", second.Lines[0].Text);
        Assert.Equal(0, httpCalls);

        // 3) Unsynced embedded text on a new track -> skipped, falls through to LRCLIB
        var unsyncedPath = Path.Combine(_dir, "unsynced.mp3");
        File.WriteAllBytes(unsyncedPath, BuildId3Tag(3,
            ("USLT", BuildUslt(3, "eng", "", "Unsynced plain text", Encoding.UTF8, bom: false))));
        var third = await svc2.GetAsync("Other Artist", "Other Song", TimeSpan.FromSeconds(180), filePath: unsyncedPath);
        Assert.NotNull(third);
        Assert.Equal("From LRCLIB", third.Lines[0].Text);
        Assert.True(httpCalls > 0);
    }

    // ------------------------------------------------------------------ Binary fixture builders

    private static byte[] BuildUslt(byte encoding, string lang, string desc, string text, Encoding enc, bool bom)
    {
        using var ms = new MemoryStream();
        ms.WriteByte(encoding);
        ms.Write(Encoding.ASCII.GetBytes(lang.PadRight(3)[..3]));
        WriteNullTerminated(ms, desc, encoding, enc, bom);
        WriteEncoded(ms, text, enc, bom);
        return ms.ToArray();
    }

    private static byte[] BuildTxxx(byte encoding, string desc, string text, Encoding enc)
    {
        using var ms = new MemoryStream();
        ms.WriteByte(encoding);
        WriteNullTerminated(ms, desc, encoding, enc, bom: encoding == 1);
        WriteEncoded(ms, text, enc, bom: encoding == 1);
        return ms.ToArray();
    }

    private static byte[] BuildSylt((uint msTime, string chunk)[] entries)
    {
        using var ms = new MemoryStream();
        ms.WriteByte(3); // UTF-8
        ms.Write("eng"u8);
        ms.WriteByte(2); // milliseconds
        ms.WriteByte(1); // lyrics
        ms.WriteByte(0); // empty descriptor
        Span<byte> t = stackalloc byte[4];
        foreach (var (time, chunk) in entries)
        {
            ms.Write(Encoding.UTF8.GetBytes(chunk));
            ms.WriteByte(0);
            BinaryPrimitives.WriteUInt32BigEndian(t, time);
            ms.Write(t);
        }
        return ms.ToArray();
    }

    private static void WriteNullTerminated(Stream s, string text, byte id3Enc, Encoding enc, bool bom)
    {
        WriteEncoded(s, text, enc, bom);
        s.WriteByte(0);
        if (id3Enc is 1 or 2) s.WriteByte(0);
    }

    private static void WriteEncoded(Stream s, string text, Encoding enc, bool bom)
    {
        if (bom) s.Write(enc.GetPreamble());
        s.Write(enc.GetBytes(text));
    }

    private static byte[] BuildId3Tag(byte version, params (string id, byte[] payload)[] frames)
    {
        using var body = new MemoryStream();
        Span<byte> hdr = stackalloc byte[10];
        foreach (var (id, payload) in frames)
        {
            Encoding.ASCII.GetBytes(id).CopyTo(hdr);
            if (version == 4) WriteSynchsafe(hdr[4..8], payload.Length);
            else BinaryPrimitives.WriteUInt32BigEndian(hdr[4..8], (uint)payload.Length);
            hdr[8] = 0; hdr[9] = 0;
            body.Write(hdr);
            body.Write(payload);
        }
        var tagBytes = body.ToArray();
        var result = new byte[10 + tagBytes.Length];
        "ID3"u8.CopyTo(result);
        result[3] = version;
        result[4] = 0;
        result[5] = 0;
        WriteSynchsafe(result.AsSpan(6, 4), tagBytes.Length);
        tagBytes.CopyTo(result, 10);
        return result;
    }

    private static void WriteSynchsafe(Span<byte> dst, int val)
    {
        dst[0] = (byte)((val >> 21) & 0x7F);
        dst[1] = (byte)((val >> 14) & 0x7F);
        dst[2] = (byte)((val >> 7) & 0x7F);
        dst[3] = (byte)(val & 0x7F);
    }

    private static byte[] BuildVorbisCommentBlock(params (string k, string v)[] pairs)
    {
        using var ms = new MemoryStream();
        Span<byte> u32 = stackalloc byte[4];
        var vendor = "AtollTest"u8.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(u32, (uint)vendor.Length);
        ms.Write(u32);
        ms.Write(vendor);
        BinaryPrimitives.WriteUInt32LittleEndian(u32, (uint)pairs.Length);
        ms.Write(u32);
        foreach (var (k, v) in pairs)
        {
            var entry = Encoding.UTF8.GetBytes($"{k}={v}");
            BinaryPrimitives.WriteUInt32LittleEndian(u32, (uint)entry.Length);
            ms.Write(u32);
            ms.Write(entry);
        }
        return ms.ToArray();
    }

    private static void WriteOggPage(Stream s, uint serial, uint seq, byte[] packet)
    {
        s.Write("OggS"u8);
        s.WriteByte(0); // version
        s.WriteByte(seq == 0 ? (byte)2 : (byte)0); // BOS on page 0
        s.Write(new byte[8]); // granule
        Span<byte> u32 = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(u32, serial); s.Write(u32);
        BinaryPrimitives.WriteUInt32LittleEndian(u32, seq); s.Write(u32);
        BinaryPrimitives.WriteUInt32LittleEndian(u32, 0); s.Write(u32); // crc
        var segs = new List<byte>();
        int left = packet.Length;
        while (left >= 255) { segs.Add(255); left -= 255; }
        segs.Add((byte)left);
        s.WriteByte((byte)segs.Count);
        foreach (var seg in segs) s.WriteByte(seg);
        s.Write(packet);
    }

    private static byte[] Box(string type, byte[] payload) => Box(Encoding.ASCII.GetBytes(type), payload);

    private static byte[] Box(byte[] type, byte[] payload)
    {
        var buf = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(buf, (uint)buf.Length);
        type.CopyTo(buf, 4);
        payload.CopyTo(buf, 8);
        return buf;
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(respond(request));

        public static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
    }
}
