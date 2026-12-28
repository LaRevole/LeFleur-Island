using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DynamicIsland.Services;

/// <summary>
/// Shared protocol contracts for LFI Drop (local LAN now, optional E2EE relay transport later).
/// Keeping transport behind <see cref="IDropTransport"/> lets a future RelayDropTransport drop in cleanly.
/// </summary>
public interface IDropTransport
{
    Task<DropOfferResponse> OfferAsync(DropPeer peer, DropOffer offer, CancellationToken ct);
    Task<bool> SendFilesAsync(DropPeer peer, DropOffer offer, string transferToken, IProgress<DropProgress>? progress, CancellationToken ct);
    Task<bool> SendTextAsync(DropPeer peer, string text, CancellationToken ct);
}

public sealed record DropPeer(
    string Id,
    string Name,
    string Host,
    int Port,
    string CertFingerprint,
    DateTime LastSeenUtc,
    IReadOnlyList<string> Capabilities);

public sealed record DropFileMeta(
    string Name,
    long SizeBytes,
    string Sha256);

public sealed record DropOffer(
    string TransferId,
    string FromId,
    string FromName,
    string FromFingerprint,
    IReadOnlyList<DropFileMeta> Files,
    IReadOnlyList<string> LocalPaths);

public sealed record DropOfferResponse(
    bool Accepted,
    string TransferToken,
    bool Trusted,
    string Error);

public sealed record DropProgress(
    string TransferId,
    bool Incoming,
    string PeerName,
    string CurrentFile,
    long BytesTransferred,
    long TotalBytes,
    double BytesPerSecond)
{
    public double Fraction => TotalBytes > 0 ? Math.Clamp((double)BytesTransferred / TotalBytes, 0, 1) : 0;
}

public sealed class TrustedPeer
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Fingerprint { get; set; } = "";
    public DateTime AddedAtUtc { get; set; } = DateTime.UtcNow;
}

public static class DropProtocol
{
    public const int Version = 1;
    public const int DefaultPort = 29346;
    public const int DiscoveryPort = 29345;
    public const string MulticastGroup = "239.255.77.88";

    private static readonly HashSet<string> ReservedWindowsNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static string DefaultReceiveDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "LeFleur Drop");

    /// <summary>Sanitizes an untrusted filename from the network so it can never escape the target directory.</summary>
    public static string SanitizeFileName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "file";
        var name = Path.GetFileName(raw.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar)).Trim();
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name)
            sb.Append(Array.IndexOf(invalid, ch) >= 0 || ch < 32 ? '_' : ch);

        var cleaned = sb.ToString().Trim(' ', '.');
        if (cleaned.Length == 0 || cleaned is "." or "..") return "file";

        var stem = Path.GetFileNameWithoutExtension(cleaned);
        var ext = Path.GetExtension(cleaned);
        if (ReservedWindowsNames.Contains(stem))
            cleaned = "_" + cleaned;

        if (cleaned.Length > 180)
        {
            var maxStem = Math.Max(1, 180 - ext.Length);
            cleaned = cleaned[..Math.Min(cleaned.Length, maxStem)] + ext;
        }
        return cleaned;
    }

    /// <summary>Returns a non-colliding file path inside <paramref name="dir"/> (e.g. photo (1).png).</summary>
    public static string GetUniqueDestPath(string dir, string rawFileName)
    {
        Directory.CreateDirectory(dir);
        var safe = SanitizeFileName(rawFileName);
        var full = Path.Combine(dir, safe);
        if (!File.Exists(full)) return full;

        var stem = Path.GetFileNameWithoutExtension(safe);
        var ext = Path.GetExtension(safe);
        for (int i = 1; i < 10000; i++)
        {
            var candidate = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
        return Path.Combine(dir, $"{stem}_{Guid.NewGuid():N}{ext}");
    }

    /// <summary>Deterministic 6-digit pairing PIN derived from both certificate fingerprints and transfer ID.</summary>
    public static string ComputePairingCode(string fpA, string fpB, string transferId)
    {
        var a = (fpA ?? "").Trim().ToLowerInvariant();
        var b = (fpB ?? "").Trim().ToLowerInvariant();
        var ordered = string.CompareOrdinal(a, b) <= 0 ? $"{a}|{b}" : $"{b}|{a}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{ordered}|{transferId}"));
        uint num = BitConverter.ToUInt32(bytes, 0) % 1_000_000;
        return num.ToString("000000");
    }

    public static async Task<string> ComputeSha256Async(string filePath, CancellationToken ct)
    {
        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, useAsync: true);
        var hash = await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string ResolveDeviceName(string? customName) =>
        string.IsNullOrWhiteSpace(customName) ? Environment.MachineName : customName.Trim();

    /// <summary>Classifies an IPv4 address into a human-friendly network badge (LAN, Radmin VPN, Tailscale, VLAN).</summary>
    public static string ClassifyNetwork(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip) || !System.Net.IPAddress.TryParse(ip.Trim(), out var addr))
            return "IP";
        var b = addr.GetAddressBytes();
        if (b.Length != 4) return "IP";
        if (b[0] == 26) return "Radmin";
        if (b[0] == 100 && b[1] is >= 64 and <= 127) return "Tailscale";
        if (b[0] == 192 && b[1] == 168) return "LAN";
        if (b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31)) return "LAN";
        if (b[0] == 127) return "Local";
        return "VLAN";
    }

    /// <summary>True strictly for private LAN IPv4 addresses (192.168.x.x, 10.x.x.x, 172.16-31.x.x); false for Radmin VPN, Tailscale, VLAN, and relay.</summary>
    public static bool IsStrictLan(string? ip, bool allowLoopback = false)
    {
        if (string.IsNullOrWhiteSpace(ip) || !System.Net.IPAddress.TryParse(ip.Trim(), out var addr))
            return false;
        var b = addr.GetAddressBytes();
        if (b.Length != 4) return false;
        if (allowLoopback && b[0] == 127) return true;
        return (b[0] == 192 && b[1] == 168)
               || b[0] == 10
               || (b[0] == 172 && b[1] is >= 16 and <= 31);
    }

    public const int MaxClipboardTextChars = 65536;
    public const int MaxClipboardImageBytes = 8 * 1024 * 1024;

    /// <summary>Parses "ip" or "ip:port" safely, returning defaultPort when omitted.</summary>
    public static (string Host, int Port)? ParseHostPort(string? raw, int defaultPort = DefaultPort)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim();
        int colon = s.LastIndexOf(':');
        if (colon > 0 && colon < s.Length - 1)
        {
            var h = s[..colon].Trim();
            if (!int.TryParse(s[(colon + 1)..], out int p) || p is < 1024 or > 65535) return null;
            return System.Net.IPAddress.TryParse(h, out _) ? (h, p) : null;
        }
        return System.Net.IPAddress.TryParse(s, out _) ? (s, defaultPort) : null;
    }
}

// ------------------------------------------------------------------ LFI Connect v1 models

public sealed class ConnectPresence
{
    public bool Invisible { get; set; }
    public bool ClipboardSync { get; set; }
    public string Game { get; set; } = "";
    public string Track { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Version { get; set; } = "";
}

public sealed class ConnectContact
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Host { get; set; } = "";
    public int Port { get; set; } = DropProtocol.DefaultPort;
    public string Fingerprint { get; set; } = "";
    public bool Manual { get; set; }
    public DateTime LastSeenUtc { get; set; }
    public ConnectPresence? Presence { get; set; }
}

public sealed class ConnectMessage
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string PeerId { get; set; } = "";
    public bool Outgoing { get; set; }
    /// <summary>"msg", "file", "invite", "track", "poke", "timer".</summary>
    public string Kind { get; set; } = "msg";
    public string Text { get; set; } = "";
    public string Extra { get; set; } = "";
    public string FilePath { get; set; } = "";
    public DateTime AtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class TimerSyncRequest
{
    public string FromId { get; set; } = "";
    public string FromName { get; set; } = "";
    public string FromFingerprint { get; set; } = "";
    public string Label { get; set; } = "Pomodoro";
    public int Seconds { get; set; } = 1500;
}
