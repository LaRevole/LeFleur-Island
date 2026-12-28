using System.IO;
using System.Text;
using System.Text.Json;

namespace DynamicIsland.Services;

/// <summary>
/// Atomic local persistence for LFI Connect contacts (including manually added Radmin VPN / VLAN IPs),
/// per-peer chat history, and unread message counts. Everything stays local (never exported in configs).
/// </summary>
public sealed class ConnectStore
{
    public const int MaxMessagesPerPeer = 200;
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private sealed class ChatData
    {
        public Dictionary<string, List<ConnectMessage>> Messages { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, int> Unread { get; set; } = new(StringComparer.Ordinal);
    }

    private readonly object _sync = new();
    private readonly string _peersPath;
    private readonly string _chatPath;
    private List<ConnectContact> _contacts = [];
    private ChatData _chat = new();

    public event Action? Changed;

    public static string DefaultPeersPath => Path.Combine(Path.GetDirectoryName(Settings.FilePath)!, "connect-peers.json");
    public static string DefaultChatPath => Path.Combine(Path.GetDirectoryName(Settings.FilePath)!, "connect-chat.json");

    public ConnectStore(string? peersPath = null, string? chatPath = null)
    {
        _peersPath = peersPath ?? DefaultPeersPath;
        _chatPath = chatPath ?? DefaultChatPath;
        Load();
    }

    public int UnreadTotal
    {
        get
        {
            lock (_sync) return _chat.Unread.Values.Sum();
        }
    }

    public int UnreadOf(string peerId)
    {
        lock (_sync) return _chat.Unread.TryGetValue(peerId, out var c) ? c : 0;
    }

    public List<ConnectContact> GetContacts()
    {
        lock (_sync) return _contacts.Select(CloneContact).ToList();
    }

    public ConnectContact? FindContact(string peerId)
    {
        lock (_sync)
        {
            var c = _contacts.FirstOrDefault(x => x.Id == peerId);
            return c != null ? CloneContact(c) : null;
        }
    }

    public void UpsertContact(ConnectContact contact)
    {
        if (string.IsNullOrWhiteSpace(contact.Id)) return;
        lock (_sync)
        {
            var existing = _contacts.FirstOrDefault(x => x.Id == contact.Id);
            if (existing != null)
            {
                existing.Name = string.IsNullOrWhiteSpace(contact.Name) ? existing.Name : contact.Name;
                if (!string.IsNullOrWhiteSpace(contact.Host)) existing.Host = contact.Host;
                if (contact.Port > 0) existing.Port = contact.Port;
                if (!string.IsNullOrWhiteSpace(contact.Fingerprint)) existing.Fingerprint = contact.Fingerprint.ToLowerInvariant();
                existing.Manual = existing.Manual || contact.Manual;
                if (contact.LastSeenUtc > existing.LastSeenUtc) existing.LastSeenUtc = contact.LastSeenUtc;
                if (contact.Presence != null) existing.Presence = contact.Presence;
            }
            else
            {
                _contacts.Add(CloneContact(contact));
            }
            SavePeersLocked();
        }
        Changed?.Invoke();
    }

    public bool RemoveContact(string peerId)
    {
        bool removed;
        lock (_sync)
        {
            removed = _contacts.RemoveAll(x => x.Id == peerId) > 0;
            _chat.Unread.Remove(peerId);
            if (removed)
            {
                SavePeersLocked();
                SaveChatLocked();
            }
        }
        if (removed) Changed?.Invoke();
        return removed;
    }

    public List<ConnectMessage> GetMessages(string peerId)
    {
        lock (_sync)
        {
            return _chat.Messages.TryGetValue(peerId, out var list) ? list.ToList() : [];
        }
    }

    public void AddMessage(ConnectMessage msg, bool markUnread)
    {
        if (string.IsNullOrWhiteSpace(msg.PeerId)) return;
        lock (_sync)
        {
            if (!_chat.Messages.TryGetValue(msg.PeerId, out var list))
                _chat.Messages[msg.PeerId] = list = [];

            list.Add(msg);
            if (list.Count > MaxMessagesPerPeer)
                list.RemoveRange(0, list.Count - MaxMessagesPerPeer);

            if (markUnread && !msg.Outgoing)
                _chat.Unread[msg.PeerId] = (_chat.Unread.TryGetValue(msg.PeerId, out var cur) ? cur : 0) + 1;

            SaveChatLocked();
        }
        Changed?.Invoke();
    }

    public void MarkRead(string peerId)
    {
        bool changed;
        lock (_sync)
        {
            changed = _chat.Unread.Remove(peerId);
            if (changed) SaveChatLocked();
        }
        if (changed) Changed?.Invoke();
    }

    public void ClearMessages(string peerId)
    {
        lock (_sync)
        {
            _chat.Messages.Remove(peerId);
            _chat.Unread.Remove(peerId);
            SaveChatLocked();
        }
        Changed?.Invoke();
    }

    private void Load()
    {
        lock (_sync)
        {
            try
            {
                if (File.Exists(_peersPath))
                    _contacts = JsonSerializer.Deserialize<List<ConnectContact>>(File.ReadAllText(_peersPath), JsonOpts) ?? [];
            }
            catch { _contacts = []; }

            try
            {
                if (File.Exists(_chatPath))
                    _chat = JsonSerializer.Deserialize<ChatData>(File.ReadAllText(_chatPath), JsonOpts) ?? new();
            }
            catch { _chat = new(); }
        }
    }

    private void SavePeersLocked() => WriteAtomic(_peersPath, JsonSerializer.Serialize(_contacts, JsonOpts));
    private void SaveChatLocked() => WriteAtomic(_chatPath, JsonSerializer.Serialize(_chat, JsonOpts));

    private static void WriteAtomic(string path, string content)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, content, Utf8NoBom);
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) { Log.Write("connect-store save: " + ex.Message); }
    }

    private static ConnectContact CloneContact(ConnectContact c) => new()
    {
        Id = c.Id,
        Name = c.Name,
        Host = c.Host,
        Port = c.Port,
        Fingerprint = c.Fingerprint,
        Manual = c.Manual,
        LastSeenUtc = c.LastSeenUtc,
        Presence = c.Presence == null ? null : new ConnectPresence
        {
            Invisible = c.Presence.Invisible,
            Game = c.Presence.Game,
            Track = c.Presence.Track,
            Artist = c.Presence.Artist,
            Version = c.Presence.Version,
        },
    };
}
