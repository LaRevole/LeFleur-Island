using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

/// <summary>
/// Reads time-synced (karaoke) lyrics directly from a local audio file or a sidecar <c>.lrc</c> file:
/// MP3/ID3v2 (<c>USLT</c>, <c>TXXX</c>, <c>SYLT</c>), FLAC (<c>VORBIS_COMMENT</c>), OGG/Opus, and M4A/MP4 (<c>©lyr</c>).
/// Unsynced plain-text tags are intentionally ignored so the caller falls back to online karaoke search.
/// </summary>
public static partial class TrackLyrics
{
    private const int MaxTagBytes = 16 * 1024 * 1024;
    private static bool _codePagesReady;

    /// <summary>
    /// Returns time-synced lyrics from a sidecar <c>.lrc</c> or embedded audio tags for <paramref name="filePath"/>,
    /// or <see langword="null"/> when none are found or the embedded text has no timestamps.
    /// </summary>
    public static Lyrics? ReadSynced(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;
        if (!IsLocalPath(filePath)) return null;

        try
        {
            var lrcPath = Path.ChangeExtension(filePath, ".lrc");
            if (!string.IsNullOrEmpty(lrcPath) && File.Exists(lrcPath))
            {
                var info = new FileInfo(lrcPath);
                if (info.Length is > 0 and <= MaxTagBytes)
                {
                    var text = DecodeAuto(File.ReadAllBytes(lrcPath));
                    if (TrySyncedFromText(text) is { } sidecar) return sidecar;
                }
            }
        }
        catch (Exception e) { Log.Write("track lyrics (.lrc): " + e.Message); }

        try
        {
            if (!File.Exists(filePath)) return null;
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return ReadFromStream(fs, Path.GetExtension(filePath));
        }
        catch (Exception e)
        {
            Log.Write("track lyrics: " + e.Message);
            return null;
        }
    }

    internal static bool IsLocalPath(string path)
    {
        if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && !uri.IsFile) return false;
        return !path.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    }

    internal static Lyrics? ReadFromStream(Stream stream, string extension = "")
    {
        if (stream.Length < 12) return null;

        Span<byte> head = stackalloc byte[12];
        stream.Position = 0;
        if (ReadExact(stream, head) < 12) return null;

        if (head[0] == (byte)'I' && head[1] == (byte)'D' && head[2] == (byte)'3')
        {
            stream.Position = 0;
            if (ReadId3v2(stream, out long afterTagOffset) is { } id3) return id3;

            // Some FLAC files have a prepended ID3v2 tag before the "fLaC" stream marker.
            if (afterTagOffset > 0 && afterTagOffset + 4 <= stream.Length)
            {
                stream.Position = afterTagOffset;
                Span<byte> next4 = stackalloc byte[4];
                if (ReadExact(stream, next4) == 4 && MatchAscii(next4, "fLaC"))
                    return ReadFlac(stream, afterTagOffset + 4);
            }
            return null;
        }

        if (MatchAscii(head[..4], "fLaC"))
            return ReadFlac(stream, 4);

        if (MatchAscii(head[..4], "OggS"))
        {
            stream.Position = 0;
            return ReadOgg(stream);
        }

        if (MatchAscii(head[4..8], "ftyp")
            || extension.Equals(".m4a", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".m4b", StringComparison.OrdinalIgnoreCase))
        {
            stream.Position = 0;
            return ReadMp4(stream);
        }

        return null;
    }

    internal static Lyrics? TrySyncedFromText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        // Enhanced LRC has inline word stamps like "<00:12.34>"; strip them so line karaoke renders cleanly.
        var cleaned = EnhancedWordTag().Replace(raw, "");
        var lines = LyricsService.ParseLrc(cleaned);
        if (lines.Count == 0 || !lines.Any(l => l.Text.Length > 0)) return null;
        return new Lyrics(lines, Synced: true);
    }

    // ------------------------------------------------------------------ ID3v2 (MP3, WAV/FLAC w/ ID3)

    private static Lyrics? ReadId3v2(Stream stream, out long afterTagOffset)
    {
        afterTagOffset = 0;
        Span<byte> header = stackalloc byte[10];
        if (ReadExact(stream, header) < 10 || !MatchAscii(header[..3], "ID3")) return null;

        byte version = header[3];
        if (version is < 2 or > 4) return null;
        byte flags = header[5];
        int tagSize = ReadSynchsafe32(header[6..10]);
        if (tagSize <= 0 || tagSize > MaxTagBytes) return null;

        afterTagOffset = 10L + tagSize;
        int toRead = (int)Math.Min(tagSize, stream.Length - 10);
        if (toRead <= 0) return null;

        var raw = new byte[toRead];
        int actual = ReadExact(stream, raw);
        ReadOnlySpan<byte> body = raw.AsSpan(0, actual);

        // In ID3v2.3 (and older v2.4 global unsync), FF 00 sequences in the tag body are unsynced.
        byte[]? unsyncedBuf = null;
        if ((flags & 0x80) != 0 && version <= 3)
        {
            unsyncedBuf = RemoveUnsync(body);
            body = unsyncedBuf;
        }

        int pos = 0;
        if (version >= 3 && (flags & 0x40) != 0 && body.Length >= 4)
        {
            int extSize = version == 4 ? ReadSynchsafe32(body[..4]) : 4 + (int)BinaryPrimitives.ReadUInt32BigEndian(body[..4]);
            if (extSize > 0 && extSize <= body.Length) pos += extSize;
        }

        Lyrics? best = null;
        int bestRank = 0;

        int frameHdrLen = version == 2 ? 6 : 10;
        while (pos + frameHdrLen <= body.Length)
        {
            if (body[pos] == 0) break; // padding

            string frameId;
            int frameSize;
            ushort frameFlags = 0;

            if (version == 2)
            {
                frameId = Encoding.ASCII.GetString(body.Slice(pos, 3));
                frameSize = (body[pos + 3] << 16) | (body[pos + 4] << 8) | body[pos + 5];
            }
            else
            {
                frameId = Encoding.ASCII.GetString(body.Slice(pos, 4));
                var sz = body.Slice(pos + 4, 4);
                frameSize = version == 4 ? ReadId3v24FrameSize(sz, body, pos) : (int)BinaryPrimitives.ReadUInt32BigEndian(sz);
                frameFlags = BinaryPrimitives.ReadUInt16BigEndian(body.Slice(pos + 8, 2));
            }

            if (!IsValidFrameId(frameId) || frameSize < 0 || pos + frameHdrLen + frameSize > body.Length) break;
            var payload = body.Slice(pos + frameHdrLen, frameSize);
            pos += frameHdrLen + frameSize;

            if (version >= 3 && (frameFlags & 0x0004) != 0) continue; // encrypted
            bool compressed = version == 4 ? (frameFlags & 0x0008) != 0 : version == 3 && (frameFlags & 0x0080) != 0;
            bool frameUnsync = version == 4 && ((frameFlags & 0x0002) != 0 || (flags & 0x80) != 0);
            bool hasDataLen = version == 4 && (frameFlags & 0x0001) != 0;

            if (frameUnsync) payload = RemoveUnsync(payload);
            if (hasDataLen || (version == 3 && compressed))
            {
                if (payload.Length < 4) continue;
                payload = payload[4..];
            }
            if (compressed)
            {
                payload = TryDecompressZlib(payload);
                if (payload.IsEmpty) continue;
            }

            if (frameId is "TXXX" or "TXX" && payload.Length >= 2)
            {
                byte enc = payload[0];
                var rest = payload[1..];
                var desc = ReadNullTerminatedId3(rest, enc, out int used);
                int rank = KeyRank(desc);
                if (rank > 0) ConsiderSyncedText(ReadId3Text(rest[used..], enc), rank, ref best, ref bestRank);
            }
            else if (frameId is "USLT" or "ULT" && payload.Length >= 5)
            {
                byte enc = payload[0];
                var rest = payload[4..]; // skip encoding (1) + language (3)
                _ = ReadNullTerminatedId3(rest, enc, out int used); // content descriptor
                ConsiderSyncedText(ReadId3Text(rest[used..], enc), rank: 2, ref best, ref bestRank);
            }
            else if (frameId is "SYLT" or "SLT" && bestRank < 3 && payload.Length >= 7)
            {
                if (ParseSylt(payload) is { } sylt) { best = sylt; bestRank = 3; }
            }
        }

        return best;
    }

    private static int ReadId3v24FrameSize(ReadOnlySpan<byte> sz, ReadOnlySpan<byte> body, int pos)
    {
        if (((sz[0] | sz[1] | sz[2] | sz[3]) & 0x80) != 0)
            return (int)BinaryPrimitives.ReadUInt32BigEndian(sz);
        int sync = ReadSynchsafe32(sz);
        int be = (int)BinaryPrimitives.ReadUInt32BigEndian(sz);
        if (sync == be) return sync;

        // Some encoders write big-endian sizes even in v2.4 frames > 127 bytes; check which lands on padding/next frame.
        bool syncOk = pos + 10 + sync == body.Length || (pos + 10 + sync + 4 <= body.Length && (body[pos + 10 + sync] == 0 || IsValidFrameId(Encoding.ASCII.GetString(body.Slice(pos + 10 + sync, 4)))));
        bool beOk = pos + 10 + be == body.Length || (pos + 10 + be + 4 <= body.Length && (body[pos + 10 + be] == 0 || IsValidFrameId(Encoding.ASCII.GetString(body.Slice(pos + 10 + be, 4)))));
        return !syncOk && beOk ? be : sync;
    }

    private static Lyrics? ParseSylt(ReadOnlySpan<byte> payload)
    {
        byte enc = payload[0];
        byte timestampFormat = payload[4];
        byte contentType = payload[5];
        if (timestampFormat != 2 || contentType > 2) return null; // 2 = milliseconds; 0=other,1=lyrics,2=text

        var rest = payload[6..];
        _ = ReadNullTerminatedId3(rest, enc, out int used);
        rest = rest[used..];

        var entries = new List<(TimeSpan Time, string Text)>();
        int p = 0;
        while (p < rest.Length)
        {
            var chunk = ReadNullTerminatedId3(rest[p..], enc, out int len);
            if (p + len + 4 > rest.Length) break;
            uint ms = BinaryPrimitives.ReadUInt32BigEndian(rest.Slice(p + len, 4));
            entries.Add((TimeSpan.FromMilliseconds(ms), chunk));
            p += len + 4;
        }
        if (entries.Count == 0) return null;

        bool hasNewlines = entries.Any(e => e.Text.Contains('\n') || e.Text.Contains('\r'));
        var lines = new List<LyricLine>();

        if (!hasNewlines)
        {
            foreach (var (t, chunk) in entries)
                lines.Add(new LyricLine(t, chunk.Trim()));
        }
        else
        {
            TimeSpan? lineStart = null;
            var current = new StringBuilder();

            void Flush()
            {
                if (lineStart is { } ts)
                    lines.Add(new LyricLine(ts, current.ToString().Trim()));
                lineStart = null;
                current.Clear();
            }

            foreach (var (t, rawChunk) in entries)
            {
                var parts = rawChunk.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (i > 0) Flush();
                    if (parts[i].Length > 0 || i < parts.Length - 1)
                    {
                        lineStart ??= t;
                        current.Append(parts[i]);
                    }
                }
            }
            Flush();
        }

        lines.RemoveAll(l => l.Text.Length == 0);
        if (lines.Count == 0) return null;
        lines.Sort((a, b) => a.Time.CompareTo(b.Time));
        return new Lyrics(lines, Synced: true);
    }

    // ------------------------------------------------------------------ FLAC & OGG/Opus (Vorbis Comment)

    private static Lyrics? ReadFlac(Stream stream, long offset)
    {
        stream.Position = offset;
        Span<byte> hdr = stackalloc byte[4];
        while (ReadExact(stream, hdr) == 4)
        {
            bool isLast = (hdr[0] & 0x80) != 0;
            int blockType = hdr[0] & 0x7F;
            int length = (hdr[1] << 16) | (hdr[2] << 8) | hdr[3];
            if (length < 0 || stream.Position + length > stream.Length) break;

            if (blockType == 4 && length <= MaxTagBytes) // VORBIS_COMMENT
            {
                var data = new byte[length];
                int n = ReadExact(stream, data);
                if (ParseVorbisCommentSynced(data.AsSpan(0, n)) is { } found) return found;
            }
            else
            {
                stream.Position += length;
            }
            if (isLast) break;
        }
        return null;
    }

    private static Lyrics? ReadOgg(Stream stream)
    {
        Span<byte> pageHdr = stackalloc byte[27];
        var packets = new List<byte[]>();
        var current = new MemoryStream();
        uint? streamSerial = null;
        int pagesRead = 0;

        while (packets.Count < 2 && pagesRead++ < 512 && ReadExact(stream, pageHdr) == 27)
        {
            if (!MatchAscii(pageHdr[..4], "OggS")) break;
            uint serial = BinaryPrimitives.ReadUInt32LittleEndian(pageHdr.Slice(14, 4));
            int segCount = pageHdr[26];
            var lacing = new byte[segCount];
            if (ReadExact(stream, lacing) < segCount) break;

            int bodyLen = 0;
            for (int i = 0; i < segCount; i++) bodyLen += lacing[i];
            if (bodyLen > MaxTagBytes || stream.Position + bodyLen > stream.Length) break;

            streamSerial ??= serial;
            if (serial != streamSerial.Value)
            {
                stream.Position += bodyLen;
                continue;
            }

            var pageBody = new byte[bodyLen];
            int actual = ReadExact(stream, pageBody);
            int off = 0;
            for (int i = 0; i < segCount && off < actual; i++)
            {
                int seg = Math.Min(lacing[i], actual - off);
                if (current.Length + seg > MaxTagBytes) return null;
                current.Write(pageBody, off, seg);
                off += seg;
                if (lacing[i] < 255)
                {
                    packets.Add(current.ToArray());
                    current.SetLength(0);
                    if (packets.Count >= 2) break;
                }
            }
        }

        if (packets.Count < 2) return null;
        ReadOnlySpan<byte> pkt = packets[1];
        if (pkt.Length > 7 && pkt[0] == 0x03 && MatchAscii(pkt[1..7], "vorbis"))
            return ParseVorbisCommentSynced(pkt[7..]);
        if (pkt.Length > 8 && MatchAscii(pkt[..8], "OpusTags"))
            return ParseVorbisCommentSynced(pkt[8..]);
        if (pkt.Length > 4 && (pkt[0] & 0x7F) == 4) // Ogg FLAC VORBIS_COMMENT block
            return ParseVorbisCommentSynced(pkt[4..]);
        return null;
    }

    private static Lyrics? ParseVorbisCommentSynced(ReadOnlySpan<byte> data)
    {
        if (data.Length < 8) return null;
        int pos = 0;
        uint vendorLen = BinaryPrimitives.ReadUInt32LittleEndian(data[pos..]);
        pos += 4;
        if (vendorLen > (uint)(data.Length - pos - 4)) return null;
        pos += (int)vendorLen;

        uint count = BinaryPrimitives.ReadUInt32LittleEndian(data[pos..]);
        pos += 4;

        Lyrics? best = null;
        int bestRank = 0;

        for (uint i = 0; i < count && pos + 4 <= data.Length; i++)
        {
            uint len = BinaryPrimitives.ReadUInt32LittleEndian(data[pos..]);
            pos += 4;
            if (len > (uint)(data.Length - pos)) break;

            var entry = Encoding.UTF8.GetString(data.Slice(pos, (int)len));
            pos += (int)len;

            int eq = entry.IndexOf('=');
            if (eq <= 0) continue;
            int rank = KeyRank(entry[..eq]);
            if (rank > 0) ConsiderSyncedText(entry[(eq + 1)..], rank, ref best, ref bestRank);
        }

        return best;
    }

    // ------------------------------------------------------------------ MP4 / M4A (ISO BMFF atoms)

    private static Lyrics? ReadMp4(Stream stream)
    {
        var moov = FindBox(stream, 0, stream.Length, "moov");
        if (moov == null) return null;

        // Metadata lives under moov -> udta -> meta -> ilst (most encoders) or moov -> meta -> ilst.
        long? metaStart = null, metaEnd = null;
        if (FindBox(stream, moov.Value.DataStart, moov.Value.End, "udta") is { } udta
            && FindBox(stream, udta.DataStart, udta.End, "meta") is { } metaInUdta)
        {
            metaStart = metaInUdta.DataStart; metaEnd = metaInUdta.End;
        }
        else if (FindBox(stream, moov.Value.DataStart, moov.Value.End, "meta") is { } metaInMoov)
        {
            metaStart = metaInMoov.DataStart; metaEnd = metaInMoov.End;
        }
        if (metaStart == null || metaEnd == null) return null;

        // "meta" is an ISO FullBox (4-byte version+flags) before child boxes, though rare writers omit those 4 bytes.
        var ilst = FindBox(stream, metaStart.Value + 4, metaEnd.Value, "ilst")
                ?? FindBox(stream, metaStart.Value, metaEnd.Value, "ilst");
        if (ilst == null) return null;

        Lyrics? best = null;
        int bestRank = 0;

        long pos = ilst.Value.DataStart;
        while (ReadBoxHeader(stream, pos, ilst.Value.End, out var typeBytes, out var item))
        {
            // "©lyr" = 0xA9, 'l', 'y', 'r'
            if (typeBytes[0] == 0xA9 && typeBytes[1] == (byte)'l' && typeBytes[2] == (byte)'y' && typeBytes[3] == (byte)'r')
            {
                if (FindBox(stream, item.DataStart, item.End, "data") is { } dataBox)
                    ConsiderSyncedText(ReadMp4DataText(stream, dataBox), rank: 2, ref best, ref bestRank);
            }
            else if (typeBytes[0] == (byte)'-' && typeBytes[1] == (byte)'-' && typeBytes[2] == (byte)'-' && typeBytes[3] == (byte)'-')
            {
                var nameBox = FindBox(stream, item.DataStart, item.End, "name");
                var dataBox = FindBox(stream, item.DataStart, item.End, "data");
                if (nameBox != null && dataBox != null)
                {
                    int rank = KeyRank(ReadMp4FullBoxText(stream, nameBox.Value));
                    if (rank > 0) ConsiderSyncedText(ReadMp4DataText(stream, dataBox.Value), rank, ref best, ref bestRank);
                }
            }
            pos = item.End;
        }

        return best;
    }

    private readonly record struct Mp4Box(long DataStart, long End);

    private static bool ReadBoxHeader(Stream stream, long offset, long limit, out byte[] type, out Mp4Box box)
    {
        type = new byte[4];
        box = default;
        if (offset < 0 || offset + 8 > limit) return false;
        stream.Position = offset;
        Span<byte> hdr = stackalloc byte[8];
        if (ReadExact(stream, hdr) < 8) return false;

        uint size32 = BinaryPrimitives.ReadUInt32BigEndian(hdr[..4]);
        hdr[4..8].CopyTo(type);

        long dataStart = offset + 8;
        long totalSize;
        if (size32 == 1)
        {
            if (offset + 16 > limit) return false;
            Span<byte> ext = stackalloc byte[8];
            if (ReadExact(stream, ext) < 8) return false;
            totalSize = (long)BinaryPrimitives.ReadUInt64BigEndian(ext);
            dataStart = offset + 16;
        }
        else if (size32 == 0)
        {
            totalSize = limit - offset;
        }
        else
        {
            totalSize = size32;
        }

        if (totalSize < dataStart - offset || offset + totalSize > limit) return false;
        box = new Mp4Box(dataStart, offset + totalSize);
        return true;
    }

    private static Mp4Box? FindBox(Stream stream, long start, long end, string targetType)
    {
        long pos = start;
        while (ReadBoxHeader(stream, pos, end, out var typeBytes, out var box))
        {
            if (MatchAscii(typeBytes, targetType)) return box;
            pos = box.End;
        }
        return null;
    }

    private static string ReadMp4FullBoxText(Stream stream, Mp4Box box)
    {
        long len = box.End - box.DataStart - 4;
        if (len is <= 0 or > 4096) return "";
        stream.Position = box.DataStart + 4;
        var buf = new byte[len];
        int n = ReadExact(stream, buf);
        return Encoding.UTF8.GetString(buf, 0, n).TrimEnd('\0');
    }

    private static string? ReadMp4DataText(Stream stream, Mp4Box dataBox)
    {
        // "data" atom payload starts with 4-byte type/flags + 4-byte locale indicator.
        long textLen = dataBox.End - dataBox.DataStart - 8;
        if (textLen is <= 0 or > MaxTagBytes) return null;
        stream.Position = dataBox.DataStart;
        Span<byte> hdr = stackalloc byte[8];
        if (ReadExact(stream, hdr) < 8) return null;

        uint dataType = BinaryPrimitives.ReadUInt32BigEndian(hdr[..4]) & 0x00FFFFFF;
        var buf = new byte[textLen];
        int n = ReadExact(stream, buf);
        return dataType == 2
            ? Encoding.BigEndianUnicode.GetString(buf, 0, n)
            : DecodeAuto(buf.AsSpan(0, n));
    }

    // ------------------------------------------------------------------ Helpers

    private static int KeyRank(string key) => key.Trim().ToUpperInvariant() switch
    {
        "SYNCEDLYRICS" or "SYNCED LYRICS" or "SYNCED_LYRICS" or "LRC" => 4,
        "LYRICS" or "USLT" => 2,
        "UNSYNCEDLYRICS" or "UNSYNCED LYRICS" or "UNSYNCED_LYRICS" => 1,
        _ => 0,
    };

    private static void ConsiderSyncedText(string? raw, int rank, ref Lyrics? best, ref int bestRank)
    {
        if (rank <= bestRank) return;
        if (TrySyncedFromText(raw) is { } parsed) { best = parsed; bestRank = rank; }
    }

    private static bool IsValidFrameId(string id)
    {
        if (id.Length is not (3 or 4)) return false;
        foreach (char c in id)
            if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))) return false;
        return true;
    }

    private static bool MatchAscii(ReadOnlySpan<byte> bytes, string ascii)
    {
        if (bytes.Length != ascii.Length) return false;
        for (int i = 0; i < ascii.Length; i++)
            if (bytes[i] != (byte)ascii[i]) return false;
        return true;
    }

    private static int ReadExact(Stream stream, Span<byte> buffer)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int n = stream.Read(buffer[total..]);
            if (n <= 0) break;
            total += n;
        }
        return total;
    }

    private static int ReadSynchsafe32(ReadOnlySpan<byte> b) =>
        ((b[0] & 0x7F) << 21) | ((b[1] & 0x7F) << 14) | ((b[2] & 0x7F) << 7) | (b[3] & 0x7F);

    private static byte[] RemoveUnsync(ReadOnlySpan<byte> data)
    {
        var list = new List<byte>(data.Length);
        for (int i = 0; i < data.Length; i++)
        {
            list.Add(data[i]);
            if (data[i] == 0xFF && i + 1 < data.Length && data[i + 1] == 0x00)
                i++;
        }
        return list.ToArray();
    }

    private static byte[] TryDecompressZlib(ReadOnlySpan<byte> data)
    {
        try
        {
            using var ms = new MemoryStream(data.ToArray());
            using var z = new ZLibStream(ms, CompressionMode.Decompress);
            using var outMs = new MemoryStream();
            var buf = new byte[4096];
            int total = 0;
            while (total < MaxTagBytes)
            {
                int n = z.Read(buf, 0, Math.Min(buf.Length, MaxTagBytes - total));
                if (n <= 0) break;
                outMs.Write(buf, 0, n);
                total += n;
            }
            return outMs.ToArray();
        }
        catch { return []; }
    }

    private static string ReadNullTerminatedId3(ReadOnlySpan<byte> span, byte encoding, out int bytesConsumed)
    {
        if (encoding is 1 or 2)
        {
            for (int i = 0; i + 1 < span.Length; i += 2)
            {
                if (span[i] == 0 && span[i + 1] == 0)
                {
                    bytesConsumed = i + 2;
                    return ReadId3Text(span[..i], encoding);
                }
            }
            bytesConsumed = span.Length;
            return ReadId3Text(span, encoding);
        }

        int zero = span.IndexOf((byte)0);
        if (zero >= 0)
        {
            bytesConsumed = zero + 1;
            return ReadId3Text(span[..zero], encoding);
        }
        bytesConsumed = span.Length;
        return ReadId3Text(span, encoding);
    }

    private static string ReadId3Text(ReadOnlySpan<byte> span, byte encoding)
    {
        if (span.IsEmpty) return "";
        return encoding switch
        {
            1 => DecodeUtf16WithBom(span),
            2 => Encoding.BigEndianUnicode.GetString(span).TrimEnd('\0'),
            3 => DecodeUtf8OrAnsi(span),
            _ => DecodeLegacyId3(span),
        };
    }

    private static string DecodeUtf16WithBom(ReadOnlySpan<byte> span)
    {
        if (span.Length >= 2)
        {
            if (span[0] == 0xFF && span[1] == 0xFE) return Encoding.Unicode.GetString(span[2..]).TrimEnd('\0');
            if (span[0] == 0xFE && span[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(span[2..]).TrimEnd('\0');
        }
        return Encoding.Unicode.GetString(span).TrimEnd('\0');
    }

    private static string DecodeLegacyId3(ReadOnlySpan<byte> span)
    {
        // ID3 encoding 0 is ISO-8859-1 per spec, but legacy taggers often store UTF-8 or system ANSI (e.g. CP1251).
        return DecodeUtf8OrAnsi(span).TrimEnd('\0');
    }

    internal static string DecodeAuto(ReadOnlySpan<byte> span)
    {
        if (span.Length >= 3 && span[0] == 0xEF && span[1] == 0xBB && span[2] == 0xBF)
            return Encoding.UTF8.GetString(span[3..]).TrimEnd('\0');
        if (span.Length >= 2 && ((span[0] == 0xFF && span[1] == 0xFE) || (span[0] == 0xFE && span[1] == 0xFF)))
            return DecodeUtf16WithBom(span);
        return DecodeUtf8OrAnsi(span).TrimEnd('\0');
    }

    private static string DecodeUtf8OrAnsi(ReadOnlySpan<byte> span)
    {
        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(span);
        }
        catch (DecoderFallbackException)
        {
            if (!_codePagesReady)
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                _codePagesReady = true;
            }
            try
            {
                int cp = CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
                if (cp > 0) return Encoding.GetEncoding(cp).GetString(span);
            }
            catch { }
            return Encoding.Latin1.GetString(span);
        }
    }

    [GeneratedRegex(@"<\d+:\d+(?:[.:]\d+)?>")]
    private static partial Regex EnhancedWordTag();
}
