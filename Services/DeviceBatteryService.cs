using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Power;
using Windows.Gaming.Input;
using Windows.System.Power;

namespace DynamicIsland.Services;

/// <summary>
/// Universal external device battery monitor covering:
/// 1) Connected Bluetooth Classic &amp; BLE devices exposing Windows PnP battery level;
/// 2) Logitech wireless receivers (HID++ 2.0) and G HUB WebSocket via <see cref="HeadsetBattery"/>;
/// 3) Sony DualSense, DualSense Edge and DualShock 4 over read-only HID reports (USB &amp; Bluetooth);
/// 4) Wireless Xbox / generic gamepads via WinRT <see cref="RawGameController"/> battery reports.
/// </summary>
public sealed class DeviceBatteryService : IDisposable
{
    public enum DeviceKind
    {
        Headset,
        Mouse,
        Keyboard,
        Gamepad,
        Phone,
        Watch,
        Other,
    }

    public sealed record DeviceInfo(
        string Name,
        int Percent,
        bool Charging,
        DeviceKind Kind,
        string Glyph,
        string Source);

    private const string BatteryLevelKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    private const string ContainerIdKey = "System.Devices.ContainerId";
    private const string AepConnectedKey = "System.Devices.Aep.IsConnected";
    private const string AepContainerIdKey = "System.Devices.Aep.ContainerId";

    private const ushort SonyVendorId = 0x054C;
    private static readonly HashSet<ushort> DualSensePids = [0x0CE6, 0x0DF2]; // DualSense, DualSense Edge
    private static readonly HashSet<ushort> DualShock4Pids = [0x05C4, 0x09CC]; // DS4 v1, v2

    private const ushort YjxWirelessVid = 0xA8A5;
    private const ushort YjxWiredVid = 0xA8A4;
    private const ushort AjazzAj139V2Pid = 0x2255;
    private const ushort YjxVendorUsagePage = 0xFF01;
    private const ushort YjxVendorUsage = 0x0010;

    private readonly Dictionary<string, int> _warnedThresholds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DeviceInfo> _knownDevices = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _lastStablePercent = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _pendingJumpPercent = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (Guid ContainerId, string Name, bool Connected)> _btWatchState = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Guid, int> _btLastPercent = [];
    private readonly object _btStateLock = new();
    private readonly object _knownLock = new();
    private readonly List<DeviceWatcher> _watchers = [];
    private readonly object _debounceLock = new();
    private CancellationTokenSource? _debounceCts;
    private bool _primed;
    private int _busy;
    private int _refreshPending;

    public IReadOnlyList<DeviceInfo> Current { get; private set; } = [];

    public event Action? Changed;
    public event Action<DeviceInfo>? LowBattery;
    public event Action<DeviceInfo>? DeviceConnected;
    public event Action<DeviceInfo>? DeviceDisconnected;

    /// <summary>Starts event-driven Bluetooth connect/disconnect watchers (zero idle polling).</summary>
    public void StartWatchers()
    {
        if (_watchers.Count > 0) return;
        string[] props = [AepConnectedKey, AepContainerIdKey];
        string[] selectors =
        [
            BluetoothDevice.GetDeviceSelectorFromPairingState(true),
            BluetoothLEDevice.GetDeviceSelectorFromPairingState(true),
        ];

        foreach (string selector in selectors)
        {
            try
            {
                var watcher = DeviceInformation.CreateWatcher(selector, props, DeviceInformationKind.AssociationEndpoint);
                watcher.Added += (_, info) => OnBluetoothEndpointEvent(info.Id, info.Name, info.Properties);
                watcher.Updated += (_, update) => OnBluetoothEndpointEvent(update.Id, null, update.Properties);
                watcher.Removed += (_, update) => OnBluetoothEndpointRemoved(update.Id);
                watcher.Start();
                _watchers.Add(watcher);
            }
            catch { /* Bluetooth adapter absent or unavailable */ }
        }
    }

    /// <summary>Stops Bluetooth watchers and cancels pending debounced refreshes.</summary>
    public void StopWatchers()
    {
        lock (_debounceLock)
        {
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = null;
        }
        foreach (var w in _watchers)
        {
            try
            {
                if (w.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                    w.Stop();
            }
            catch { }
        }
        _watchers.Clear();
    }

    public void Dispose() => StopWatchers();

    private void OnBluetoothEndpointEvent(string id, string? name, IReadOnlyDictionary<string, object> props)
    {
        string? resolvedName;
        bool? wasConnected = null;
        bool? nowConnected = null;
        Guid containerId = Guid.Empty;

        lock (_btStateLock)
        {
            bool hadPrev = _btWatchState.TryGetValue(id, out var prev);
            if (hadPrev)
            {
                wasConnected = prev.Connected;
                containerId = prev.ContainerId;
            }
            resolvedName = !string.IsNullOrWhiteSpace(name) ? name.Trim() : hadPrev ? prev.Name : null;
            if (props.TryGetValue(AepContainerIdKey, out var cidObj) && cidObj is Guid cid)
                containerId = cid;
            if (props.TryGetValue(AepConnectedKey, out var connObj) && connObj is bool conn)
                nowConnected = conn;

            if (!string.IsNullOrWhiteSpace(resolvedName) && nowConnected.HasValue)
                _btWatchState[id] = (containerId, resolvedName, nowConnected.Value);
        }

        if (!_primed || string.IsNullOrWhiteSpace(resolvedName) || !nowConnected.HasValue || wasConnected == nowConnected)
            return;

        // Fast path: emit instant connect/disconnect notification without waiting for PnP/G HUB/HID scans.
        int cachedPct = 0;
        if (containerId != Guid.Empty)
        {
            lock (_btStateLock) _btLastPercent.TryGetValue(containerId, out cachedPct);
        }

        if (nowConnected.Value)
        {
            // Only emit instant connect for devices we already know report battery (prevents phantom popups for non-battery BT profiles).
            DeviceInfo? quick = null;
            lock (_knownLock)
            {
                if (cachedPct > 0 && !_knownDevices.ContainsKey(resolvedName))
                {
                    var kind = ClassifyDevice(resolvedName);
                    quick = new DeviceInfo(resolvedName, cachedPct, false, kind, GlyphFor(kind), "Bluetooth");
                    _knownDevices[resolvedName] = quick;
                    Current = Current.Where(d => !d.Name.Equals(resolvedName, StringComparison.OrdinalIgnoreCase)).Append(quick).ToList();
                }
            }
            if (quick != null)
            {
                Changed?.Invoke();
                DeviceConnected?.Invoke(quick);
            }
        }
        else
        {
            DeviceInfo? removed = null;
            lock (_knownLock)
            {
                if (_knownDevices.Remove(resolvedName, out removed))
                {
                    Current = Current.Where(d => !d.Name.Equals(resolvedName, StringComparison.OrdinalIgnoreCase)).ToList();
                    _lastStablePercent.Remove(resolvedName);
                    _pendingJumpPercent.Remove(resolvedName);
                }
            }
            if (removed != null)
            {
                Changed?.Invoke();
                DeviceDisconnected?.Invoke(removed);
            }
        }

        NotifyHardwareChanged(delayMs: 250);
    }

    private void OnBluetoothEndpointRemoved(string id)
    {
        string? name = null;
        lock (_btStateLock)
        {
            if (_btWatchState.Remove(id, out var prev) && prev.Connected)
                name = prev.Name;
        }
        if (!_primed || string.IsNullOrWhiteSpace(name)) return;

        DeviceInfo? removed = null;
        lock (_knownLock)
        {
            if (_knownDevices.Remove(name, out removed))
            {
                Current = Current.Where(d => !d.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
                _lastStablePercent.Remove(name);
                _pendingJumpPercent.Remove(name);
            }
        }
        if (removed != null)
        {
            Changed?.Invoke();
            DeviceDisconnected?.Invoke(removed);
        }
        NotifyHardwareChanged(delayMs: 250);
    }

    /// <summary>Schedules a debounced refresh when Windows reports a USB/HID or Bluetooth change.</summary>
    public void NotifyHardwareChanged(int delayMs = 250)
    {
        CancellationToken token;
        lock (_debounceLock)
        {
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = new CancellationTokenSource();
            token = _debounceCts.Token;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delayMs, token);
                if (!token.IsCancellationRequested)
                    await RefreshAsync();
            }
            catch (OperationCanceledException) { }
        }, token);
    }

    /// <summary>Clears cached readings and warning state (e.g. when toggled off in Settings).</summary>
    public void Reset()
    {
        StopWatchers();
        Current = [];
        _warnedThresholds.Clear();
        _knownDevices.Clear();
        _lastStablePercent.Clear();
        _pendingJumpPercent.Clear();
        lock (_btStateLock) { _btWatchState.Clear(); _btLastPercent.Clear(); }
        _primed = false;
        Changed?.Invoke();
    }

    /// <summary>Polls all supported battery sources safely on background threads.</summary>
    public async Task RefreshAsync()
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0)
        {
            Interlocked.Exchange(ref _refreshPending, 1);
            return;
        }
        try
        {
            do
            {
                Interlocked.Exchange(ref _refreshPending, 0);

                var btTask = ScanBluetoothAndPnpAsync();
                var sonyTask = Task.Run(ReadSonyGamepadsAsync);
                var logitechTask = Task.Run(ReadLogitechDevicesAsync);
                var yjxTask = Task.Run(ReadAjazzMiceAsync);
                var rawPads = ReadWirelessGamepads();

                var collected = new List<DeviceInfo>();
                collected.AddRange(await btTask);
                collected.AddRange(await sonyTask);
                collected.AddRange(await logitechTask);
                collected.AddRange(await yjxTask);
                collected.AddRange(rawPads);

                List<DeviceInfo> stabilized;
                List<DeviceInfo> connected;
                List<DeviceInfo> disconnected;
                bool changed;
                lock (_knownLock)
                {
                    stabilized = Deduplicate(collected)
                        .Select(d => d with { Percent = StabilizePercent(d.Name, d.Percent, d.Charging) })
                        .ToList();

                    (connected, disconnected) = DiffConnections(stabilized, _knownDevices, ref _primed);

                    changed = stabilized.Count != Current.Count
                        || stabilized.Where((item, idx) => item != Current[idx]).Any();
                    Current = stabilized;

                    foreach (var gone in disconnected)
                    {
                        _lastStablePercent.Remove(gone.Name);
                        _pendingJumpPercent.Remove(gone.Name);
                    }
                }

                if (changed) Changed?.Invoke();

                foreach (var c in connected) DeviceConnected?.Invoke(c);
                foreach (var gone in disconnected) DeviceDisconnected?.Invoke(gone);

                foreach (var low in EvaluateLowBatteryAlerts(stabilized, _warnedThresholds))
                    LowBattery?.Invoke(low);
            }
            while (Interlocked.Exchange(ref _refreshPending, 0) != 0);
        }
        catch (Exception ex)
        {
            Log.Write("device battery: " + ex.Message);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    internal int StabilizePercent(string name, int rawPercent, bool charging)
    {
        if (charging || !_lastStablePercent.TryGetValue(name, out int prev))
        {
            _lastStablePercent[name] = rawPercent;
            _pendingJumpPercent.Remove(name);
            return rawPercent;
        }

        // Reject a single unconfirmed jump > 25% while discharging (e.g. a wireless wake voltage spike like 12% -> 80%).
        if (Math.Abs(rawPercent - prev) > 25)
        {
            if (_pendingJumpPercent.TryGetValue(name, out int pending) && Math.Abs(rawPercent - pending) <= 10)
            {
                _pendingJumpPercent.Remove(name);
                _lastStablePercent[name] = rawPercent;
                return rawPercent;
            }
            _pendingJumpPercent[name] = rawPercent;
            Log.Write($"device battery: suppressed single-sample jump for {name}: {prev}% -> {rawPercent}%");
            return prev;
        }

        _pendingJumpPercent.Remove(name);
        _lastStablePercent[name] = rawPercent;
        return rawPercent;
    }

    internal static (List<DeviceInfo> Connected, List<DeviceInfo> Disconnected) DiffConnections(
        IReadOnlyList<DeviceInfo> current,
        Dictionary<string, DeviceInfo> known,
        ref bool primed)
    {
        var connected = new List<DeviceInfo>();
        var disconnected = new List<DeviceInfo>();
        var currentMap = current.ToDictionary(d => d.Name, StringComparer.OrdinalIgnoreCase);

        if (!primed)
        {
            known.Clear();
            foreach (var d in current) known[d.Name] = d;
            primed = true;
            return (connected, disconnected);
        }

        foreach (var d in current)
        {
            if (!known.ContainsKey(d.Name))
                connected.Add(d);
        }

        foreach (var kv in known)
        {
            if (!currentMap.ContainsKey(kv.Key))
                disconnected.Add(kv.Value);
        }

        known.Clear();
        foreach (var d in current) known[d.Name] = d;
        return (connected, disconnected);
    }

    public static DeviceKind ClassifyDevice(string? name)
    {
        string s = (name ?? "").ToLowerInvariant();
        if (s.Contains("mouse") || s.Contains("мыш") || s.Contains("mx master") || s.Contains("mx anywhere")
            || s.Contains("viper") || s.Contains("deathadder") || s.Contains("basilisk") || s.Contains("superlight")
            || s.Contains("g pro") || s.Contains("g502") || s.Contains("g305") || s.Contains("pulsar")
            || s.Contains("lamzu") || s.Contains("ajazz"))
            return DeviceKind.Mouse;
        if (s.Contains("keyboard") || s.Contains("клав") || s.Contains("keychron") || s.Contains("mx keys")
            || s.Contains("nuphy") || s.Contains("epomaker") || s.Contains("akko") || s.Contains("g915") || s.Contains(" kb"))
            return DeviceKind.Keyboard;
        if (s.Contains("controller") || s.Contains("gamepad") || s.Contains("dualsense") || s.Contains("dualshock")
            || s.Contains("xbox") || s.Contains("8bitdo") || s.Contains("геймпад"))
            return DeviceKind.Gamepad;
        if (s.Contains("phone") || s.Contains("iphone") || s.Contains("galaxy s") || s.Contains("pixel") || s.Contains("телефон"))
            return DeviceKind.Phone;
        if (s.Contains("watch") || s.Contains("band") || s.Contains("часы"))
            return DeviceKind.Watch;
        return DeviceKind.Headset;
    }

    public static string GlyphFor(DeviceKind kind) => kind switch
    {
        DeviceKind.Mouse => "\uE962",
        DeviceKind.Keyboard => "\uE765",
        DeviceKind.Gamepad => "\uE7FC",
        DeviceKind.Phone => "\uE8EA",
        DeviceKind.Watch => "\uE916",
        _ => "\uE7F6",
    };

    internal static List<DeviceInfo> Deduplicate(IEnumerable<DeviceInfo> items) =>
        items
            .Where(i => !string.IsNullOrWhiteSpace(i.Name) && i.Percent is > 0 and <= 100)
            .GroupBy(i => i.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => g
                .OrderByDescending(i => i.Charging)
                .ThenBy(i => i.Percent)
                .First())
            .OrderBy(i => i.Kind)
            .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    internal static List<DeviceInfo> EvaluateLowBatteryAlerts(
        IEnumerable<DeviceInfo> devices,
        Dictionary<string, int> warnedThresholds)
    {
        var alerts = new List<DeviceInfo>();
        foreach (var d in devices)
        {
            if (d.Charging)
            {
                warnedThresholds.Remove(d.Name);
                continue;
            }

            int threshold = d.Percent <= 10 ? 10 : d.Percent <= 20 ? 20 : 0;
            if (threshold == 0)
            {
                if (d.Percent >= 30) warnedThresholds.Remove(d.Name);
                continue;
            }

            if (!warnedThresholds.TryGetValue(d.Name, out int prev) || prev > threshold)
            {
                warnedThresholds[d.Name] = threshold;
                alerts.Add(d);
            }
        }
        return alerts;
    }

    /// <summary>Decodes battery percent and charging flag from a Sony DualSense HID input report.</summary>
    internal static (int Percent, bool Charging)? DecodeDualSenseReport(ReadOnlySpan<byte> report, int inputLength)
    {
        int offset = report.Length >= 54 && report[0] == 0x01 && inputLength == 64 ? 53
            : report.Length >= 55 && report[0] == 0x31 ? 54
            : -1;
        if (offset < 0 || offset >= report.Length) return null;

        int levelNibble = report[offset] & 0x0F;
        int stateNibble = (report[offset] >> 4) & 0x0F;
        bool charging = stateNibble == 1;
        int percent = stateNibble == 2 ? 100 : Math.Min(100, levelNibble * 10 + 5);
        return percent > 0 ? (percent, charging) : null;
    }

    /// <summary>Decodes battery percent and charging flag from a Sony DualShock 4 HID input report.</summary>
    internal static (int Percent, bool Charging)? DecodeDualShock4Report(ReadOnlySpan<byte> report, int inputLength)
    {
        int offset = report.Length >= 31 && report[0] == 0x01 && inputLength == 64 ? 30
            : report.Length >= 33 && report[0] == 0x11 ? 32
            : -1;
        if (offset < 0 || offset >= report.Length) return null;

        int levelNibble = report[offset] & 0x0F;
        bool cableConnected = (report[offset] & 0x10) != 0;
        bool charging = cableConnected && levelNibble < 11;
        int percent = Math.Min(100, cableConnected ? levelNibble * 10 : levelNibble * 10 + 5);
        return percent > 0 ? (percent, charging) : null;
    }

    private async Task<List<DeviceInfo>> ScanBluetoothAndPnpAsync()
    {
        var result = new List<DeviceInfo>();
        var connected = new Dictionary<Guid, string>();
        string[] aepProps = [AepConnectedKey, AepContainerIdKey];
        string[] selectors =
        [
            BluetoothDevice.GetDeviceSelectorFromPairingState(true),
            BluetoothLEDevice.GetDeviceSelectorFromPairingState(true),
        ];

        foreach (string selector in selectors)
        {
            try
            {
                var found = await DeviceInformation.FindAllAsync(selector, aepProps, DeviceInformationKind.AssociationEndpoint);
                foreach (var dev in found)
                {
                    if (dev.Properties.TryGetValue(AepConnectedKey, out var isConnObj)
                        && isConnObj is true
                        && !string.IsNullOrWhiteSpace(dev.Name)
                        && dev.Properties.TryGetValue(AepContainerIdKey, out var cidObj)
                        && cidObj is Guid cid
                        && !connected.ContainsKey(cid))
                    {
                        connected[cid] = dev.Name.Trim();
                    }
                }
            }
            catch { /* Bluetooth adapter absent or disabled */ }
        }

        if (connected.Count == 0) return result;

        try
        {
            var devices = await DeviceInformation.FindAllAsync("", [BatteryLevelKey, ContainerIdKey], DeviceInformationKind.Device);
            foreach (var dev in devices)
            {
                if (!dev.Properties.TryGetValue(BatteryLevelKey, out var batObj) || batObj == null) continue;
                if (!dev.Properties.TryGetValue(ContainerIdKey, out var cidObj) || cidObj is not Guid cid) continue;
                if (!connected.TryGetValue(cid, out var name)) continue;

                int pct;
                try { pct = Convert.ToInt32(batObj); }
                catch { continue; }
                if (pct is <= 0 or > 100) continue;

                var kind = ClassifyDevice(name);
                lock (_btStateLock) _btLastPercent[cid] = pct;
                result.Add(new DeviceInfo(name, pct, false, kind, GlyphFor(kind), "Bluetooth"));
            }
        }
        catch (Exception ex) { Log.Write("device battery pnp: " + ex.Message); }

        return result;
    }

    private static bool IsGHubRunning()
    {
        try
        {
            var procs = System.Diagnostics.Process.GetProcessesByName("lghub_agent");
            bool alive = procs.Length > 0;
            foreach (var p in procs) p.Dispose();
            return alive;
        }
        catch { return false; }
    }

    private static async Task<List<DeviceInfo>> ReadLogitechDevicesAsync()
    {
        var list = new List<DeviceInfo>();
        // Skip the 3 s WebSocket connect timeout when Logitech G HUB is not running.
        if (IsGHubRunning())
        {
            try
            {
                var ghub = await HeadsetBattery.ReadFromGHubAsync();
                foreach (var r in ghub)
                {
                    if (string.IsNullOrWhiteSpace(r.Device) || r.Percent is <= 0 or > 100) continue;
                    var kind = ClassifyDevice(r.Device);
                    list.Add(new DeviceInfo(r.Device.Trim(), r.Percent, r.Charging, kind, GlyphFor(kind), r.Method));
                }
            }
            catch { /* G HUB unreachable */ }
        }

        if (list.Count == 0)
        {
            try
            {
                if (HeadsetBattery.Read() is { Percent: > 0 and <= 100 } direct)
                {
                    var kind = ClassifyDevice(direct.Device);
                    list.Add(new DeviceInfo(direct.Device, direct.Percent, direct.Charging, kind, GlyphFor(kind), direct.Method));
                }
            }
            catch { /* no Logitech receiver */ }
        }
        return list;
    }

    private static IEnumerable<DeviceInfo> ReadWirelessGamepads()
    {
        var list = new List<DeviceInfo>();
        try
        {
            foreach (var pad in RawGameController.RawGameControllers)
            {
                if (!pad.IsWireless) continue;
                var report = pad.TryGetBatteryReport();
                if (report?.RemainingCapacityInMilliwattHours is not int rem) continue;
                if (report.FullChargeCapacityInMilliwattHours is not int full || full <= 0) continue;

                int pct = Math.Clamp((int)Math.Round(rem * 100.0 / full), 1, 100);
                string name = string.IsNullOrWhiteSpace(pad.DisplayName) ? "Gamepad" : pad.DisplayName.Trim();
                bool charging = report.Status == BatteryStatus.Charging;
                list.Add(new DeviceInfo(name, pct, charging, DeviceKind.Gamepad, GlyphFor(DeviceKind.Gamepad), "Gamepad"));
            }
        }
        catch { /* WinRT gaming input unavailable */ }
        return list;
    }

    /// <summary>Builds the read-only 65-byte status/battery query for YJX-based wireless mice (Report ID 0x00).</summary>
    internal static byte[] BuildYjxBatteryQuery(byte target = 0xA5)
    {
        var packet = new byte[65];
        packet[0] = 0x00; // Report ID
        packet[1] = 0x55; // Request header
        packet[2] = 0x30; // Status / battery opcode
        packet[3] = target;
        packet[4] = 0x0B;
        packet[5] = 0x2E;
        packet[6] = 0x01;
        packet[7] = 0x01;
        return packet;
    }

    /// <summary>Decodes battery percent and charging state from a YJX 0xAA 0x30 response (64B or 65B with Report ID).</summary>
    internal static (int Percent, bool Charging)? DecodeYjxBatteryResponse(ReadOnlySpan<byte> report)
    {
        int offset = report.Length >= 10 && report[0] == 0x00 && report[1] == 0xAA && report[2] == 0x30 ? 1
            : report.Length >= 9 && report[0] == 0xAA && report[1] == 0x30 ? 0
            : -1;
        if (offset < 0 || offset + 8 >= report.Length) return null;

        // Strictly validate the status-response frame signature so stray wake/heartbeat packets aren't misread as battery %.
        byte target = report[offset + 2];
        if (target is not (0xA5 or 0xA4)) return null;
        if (report[offset + 3] != 0x0B || report[offset + 4] != 0x0A || report[offset + 5] != 0x01)
            return null;

        bool charging = report[offset + 7] != 0;
        int percent = report[offset + 8];
        return percent is > 0 and <= 100 ? (percent, charging) : null;
    }

    private static async Task<List<DeviceInfo>> ReadAjazzMiceAsync()
    {
        var list = new List<DeviceInfo>();
        try
        {
            foreach (var path in EnumerateHidPaths())
            {
                if (!path.Contains("a8a5", StringComparison.OrdinalIgnoreCase)
                    && !path.Contains("a8a4", StringComparison.OrdinalIgnoreCase))
                    continue;

                try
                {
                    using var info = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                    if (info.IsInvalid) continue;

                    var attrs = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                    if (!HidD_GetAttributes(info, ref attrs)) continue;
                    bool isWireless = attrs.VendorID == YjxWirelessVid && attrs.ProductID == AjazzAj139V2Pid;
                    bool isWired = attrs.VendorID == YjxWiredVid && attrs.ProductID == AjazzAj139V2Pid;
                    if (!isWireless && !isWired) continue;
                    if (!HidD_GetPreparsedData(info, out var preparsed)) continue;

                    HidP_GetCaps(preparsed, out var caps);
                    HidD_FreePreparsedData(preparsed);
                    if (caps.UsagePage != YjxVendorUsagePage || caps.Usage != YjxVendorUsage
                        || caps.InputReportByteLength < 65 || caps.OutputReportByteLength < 65)
                        continue;

                    var rwHandle = CreateFile(path, 0xC0000000u, 3, IntPtr.Zero, 3, 0x40000000u, IntPtr.Zero);
                    if (rwHandle.IsInvalid) { rwHandle.Dispose(); continue; }

                    using var fs = new FileStream(rwHandle, FileAccess.ReadWrite, caps.OutputReportByteLength, isAsync: true);
                    byte[] query = BuildYjxBatteryQuery(0xA5);
                    await fs.WriteAsync(query, 0, query.Length);
                    await fs.FlushAsync();

                    var buf = new byte[caps.InputReportByteLength];
                    for (int attempt = 0; attempt < 4; attempt++)
                    {
                        var readTask = fs.ReadAsync(buf, 0, buf.Length);
                        if (await Task.WhenAny(readTask, Task.Delay(500)) != readTask) break;
                        int count = readTask.Result;
                        if (DecodeYjxBatteryResponse(buf.AsSpan(0, count)) is { } decoded)
                        {
                            list.Add(new DeviceInfo(
                                "AJAZZ AJ139 V2",
                                decoded.Percent,
                                decoded.Charging || isWired,
                                DeviceKind.Mouse,
                                GlyphFor(DeviceKind.Mouse),
                                isWired ? "USB HID" : "2.4G HID"));
                            break;
                        }
                    }
                }
                catch { /* device busy (e.g. open in browser) or asleep */ }
            }
        }
        catch (Exception ex) { Log.Write("device battery ajazz: " + ex.Message); }
        return list;
    }

    private static async Task<List<DeviceInfo>> ReadSonyGamepadsAsync()
    {
        var list = new List<DeviceInfo>();
        try
        {
            foreach (var path in EnumerateHidPaths())
            {
                if (!path.Contains("054c", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    using var info = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                    if (info.IsInvalid) continue;

                    var attrs = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                    if (!HidD_GetAttributes(info, ref attrs) || attrs.VendorID != SonyVendorId) continue;

                    bool isDualSense = DualSensePids.Contains(attrs.ProductID);
                    bool isDualShock = DualShock4Pids.Contains(attrs.ProductID);
                    if (!isDualSense && !isDualShock) continue;
                    if (!HidD_GetPreparsedData(info, out var preparsed)) continue;

                    HidP_GetCaps(preparsed, out var caps);
                    HidD_FreePreparsedData(preparsed);
                    if (caps.InputReportByteLength < 32) continue;

                    var readHandle = CreateFile(path, 0x80000000u, 3, IntPtr.Zero, 3, 0x40000000u, IntPtr.Zero);
                    if (readHandle.IsInvalid) { readHandle.Dispose(); continue; }

                    using var fs = new FileStream(readHandle, FileAccess.Read, caps.InputReportByteLength, isAsync: true);
                    var buf = new byte[caps.InputReportByteLength];
                    (int Percent, bool Charging)? decoded = null;

                    for (int attempt = 0; attempt < 4 && decoded == null; attempt++)
                    {
                        var readTask = fs.ReadAsync(buf, 0, buf.Length);
                        if (await Task.WhenAny(readTask, Task.Delay(400)) != readTask) break;
                        int count = readTask.Result;
                        decoded = isDualSense
                            ? DecodeDualSenseReport(buf.AsSpan(0, count), caps.InputReportByteLength)
                            : DecodeDualShock4Report(buf.AsSpan(0, count), caps.InputReportByteLength);
                    }

                    if (decoded is { } d)
                    {
                        string name = isDualSense
                            ? (attrs.ProductID == 0x0DF2 ? "DualSense Edge" : "DualSense")
                            : "DualShock 4";
                        list.Add(new DeviceInfo(name, d.Percent, d.Charging, DeviceKind.Gamepad, GlyphFor(DeviceKind.Gamepad), "Sony HID"));
                    }
                }
                catch { /* device busy or unplugged */ }
            }
        }
        catch (Exception ex) { Log.Write("device battery sony: " + ex.Message); }
        return list;
    }

    // ------------------------------------------------------------------ Win32 HID enumeration

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDD_ATTRIBUTES
    {
        public int Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_CAPS
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
            NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices,
            NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }

    [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll")] private static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
    [DllImport("hid.dll")] private static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
    [DllImport("hid.dll")] private static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr data, out HIDP_CAPS caps);
    [DllImport("setupapi.dll", SetLastError = true)] private static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, int flags);
    [DllImport("setupapi.dll", SetLastError = true)] private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid g, int i, ref SP_DEVICE_INTERFACE_DATA d);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, int size, out int req, IntPtr info);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr template);

    private static List<string> EnumerateHidPaths()
    {
        var list = new List<string>();
        HidD_GetHidGuid(out var guid);
        IntPtr set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, 0x10 | 0x02);
        if (set == IntPtr.Zero || set == new IntPtr(-1)) return list;

        try
        {
            for (int i = 0; i < 512; i++)
            {
                var data = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data)) break;
                SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out int req, IntPtr.Zero);
                if (req <= 0) continue;

                IntPtr buf = Marshal.AllocHGlobal(req);
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (SetupDiGetDeviceInterfaceDetail(set, ref data, buf, req, out _, IntPtr.Zero))
                    {
                        string? path = Marshal.PtrToStringUni(buf + 4);
                        if (!string.IsNullOrEmpty(path)) list.Add(path);
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return list;
    }
}
