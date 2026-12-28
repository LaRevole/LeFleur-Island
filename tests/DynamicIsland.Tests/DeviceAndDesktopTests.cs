using System.IO;
using System.Text.Json.Nodes;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

[Collection("settings file")]
public sealed class DeviceAndDesktopTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lfi-devdesk-" + Guid.NewGuid().ToString("N"));
    private readonly string _wasSettingsFile = Settings.FilePath;

    public DeviceAndDesktopTests()
    {
        Directory.CreateDirectory(_dir);
        Settings.FilePath = Path.Combine(_dir, "settings.json");
    }

    public void Dispose()
    {
        Settings.FilePath = _wasSettingsFile;
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    // ================================================================ CleanDesktop icons

    [Fact]
    public void CleanDesktop_DisambiguatesDuplicateNamesAndPacksCoordinates()
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        Assert.Equal("Notes", CleanDesktop.DisambiguateName("Notes", used));
        Assert.Equal("Notes#2", CleanDesktop.DisambiguateName("Notes", used));
        Assert.Equal("Notes#3", CleanDesktop.DisambiguateName("Notes", used));

        IntPtr packed = CleanDesktop.PackPosition(120, 340);
        int raw = (int)packed.ToInt64();
        Assert.Equal(120, raw & 0xFFFF);
        Assert.Equal(340, (raw >> 16) & 0xFFFF);
    }

    [Fact]
    public void CleanDesktop_SnapshotRoundTrip_WithoutBomAndHandlesMissing()
    {
        string path = Path.Combine(_dir, "desktop-icons.json");
        Assert.Empty(CleanDesktop.LoadSnapshot(path));

        var saved = new Dictionary<string, CleanDesktop.IconPosition>(StringComparer.Ordinal)
        {
            ["Recycle Bin"] = new(24, 16),
            ["Steam"] = new(24, 128),
            ["Notes#2"] = new(140, 128),
        };
        CleanDesktop.SaveSnapshot(saved, path);

        byte[] bytes = File.ReadAllBytes(path);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);

        var loaded = CleanDesktop.LoadSnapshot(path);
        Assert.Equal(3, loaded.Count);
        Assert.Equal(new CleanDesktop.IconPosition(24, 128), loaded["Steam"]);
        Assert.Equal(new CleanDesktop.IconPosition(140, 128), loaded["Notes#2"]);
    }

    // ================================================================ DeviceBatteryService

    [Theory]
    [InlineData("AJAZZ AJ139 V2", DeviceBatteryService.DeviceKind.Mouse)]
    [InlineData("MX Master 3S", DeviceBatteryService.DeviceKind.Mouse)]
    [InlineData("Razer Viper V3 Pro", DeviceBatteryService.DeviceKind.Mouse)]
    [InlineData("Keychron K2 Keyboard", DeviceBatteryService.DeviceKind.Keyboard)]
    [InlineData("Беспроводная клавиатура", DeviceBatteryService.DeviceKind.Keyboard)]
    [InlineData("DualSense Wireless Controller", DeviceBatteryService.DeviceKind.Gamepad)]
    [InlineData("Xbox Wireless Controller", DeviceBatteryService.DeviceKind.Gamepad)]
    [InlineData("WH-1000XM5", DeviceBatteryService.DeviceKind.Headset)]
    [InlineData("iPhone 16 Pro", DeviceBatteryService.DeviceKind.Phone)]
    [InlineData("Galaxy Watch 7", DeviceBatteryService.DeviceKind.Watch)]
    public void DeviceBattery_ClassifiesCommonPeripherals(string name, DeviceBatteryService.DeviceKind expected)
    {
        Assert.Equal(expected, DeviceBatteryService.ClassifyDevice(name));
    }

    [Fact]
    public void DeviceBattery_DeduplicatesAndEvaluatesLowAlerts()
    {
        var items = new[]
        {
            new DeviceBatteryService.DeviceInfo("MX Master 3S", 0, false, DeviceBatteryService.DeviceKind.Mouse, "\uE962", "Bluetooth"),
            new DeviceBatteryService.DeviceInfo("MX Master 3S", 80, false, DeviceBatteryService.DeviceKind.Mouse, "\uE962", "Bluetooth"),
            new DeviceBatteryService.DeviceInfo("MX Master 3S", 82, true, DeviceBatteryService.DeviceKind.Mouse, "\uE962", "G HUB"),
            new DeviceBatteryService.DeviceInfo("WH-1000XM5", 19, false, DeviceBatteryService.DeviceKind.Headset, "\uE7F6", "Bluetooth"),
            new DeviceBatteryService.DeviceInfo("DualSense", 120, false, DeviceBatteryService.DeviceKind.Gamepad, "\uE7FC", "Sony HID"),
        };

        var deduped = DeviceBatteryService.Deduplicate(items);
        Assert.Equal(2, deduped.Count);
        Assert.Equal("WH-1000XM5", deduped[0].Name);
        Assert.Equal("MX Master 3S", deduped[1].Name);
        Assert.True(deduped[1].Charging);

        var warned = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        // 19% triggers 20% alert once.
        Assert.Single(DeviceBatteryService.EvaluateLowBatteryAlerts([deduped[0]], warned));
        Assert.Empty(DeviceBatteryService.EvaluateLowBatteryAlerts([deduped[0]], warned));

        // Dropping to 9% triggers 10% alert once.
        var critical = deduped[0] with { Percent = 9 };
        Assert.Single(DeviceBatteryService.EvaluateLowBatteryAlerts([critical], warned));
        Assert.Empty(DeviceBatteryService.EvaluateLowBatteryAlerts([critical], warned));

        // Charging clears threshold so future discharge alerts again.
        Assert.Empty(DeviceBatteryService.EvaluateLowBatteryAlerts([critical with { Charging = true }], warned));
        Assert.Single(DeviceBatteryService.EvaluateLowBatteryAlerts([critical], warned));
    }

    [Fact]
    public void DeviceBattery_DecodesSonyDualSenseAndDualShock4Reports()
    {
        // DualSense USB (0x01, len 64): byte 53 = (state << 4) | level
        var ds5Usb = new byte[64];
        ds5Usb[0] = 0x01;
        ds5Usb[53] = (0 << 4) | 7; // discharging, 75%
        var r1 = DeviceBatteryService.DecodeDualSenseReport(ds5Usb, 64);
        Assert.Equal((75, false), r1);

        ds5Usb[53] = (1 << 4) | 4; // charging, 45%
        Assert.Equal((45, true), DeviceBatteryService.DecodeDualSenseReport(ds5Usb, 64));

        ds5Usb[53] = (2 << 4) | 10; // full
        Assert.Equal((100, false), DeviceBatteryService.DecodeDualSenseReport(ds5Usb, 64));

        // DualSense BT (0x31, offset 54)
        var ds5Bt = new byte[78];
        ds5Bt[0] = 0x31;
        ds5Bt[54] = (0 << 4) | 5;
        Assert.Equal((55, false), DeviceBatteryService.DecodeDualSenseReport(ds5Bt, 78));

        // DualShock 4 USB (0x01, offset 30) & BT (0x11, offset 32)
        var ds4Usb = new byte[64];
        ds4Usb[0] = 0x01;
        ds4Usb[30] = 0x10 | 6; // cable connected, 60%, charging
        Assert.Equal((60, true), DeviceBatteryService.DecodeDualShock4Report(ds4Usb, 64));

        var ds4Bt = new byte[78];
        ds4Bt[0] = 0x11;
        ds4Bt[32] = 3; // wireless, 35%
        Assert.Equal((35, false), DeviceBatteryService.DecodeDualShock4Report(ds4Bt, 78));

        // Truncated report returns null safely.
        Assert.Null(DeviceBatteryService.DecodeDualSenseReport(new byte[10], 64));
        Assert.Null(DeviceBatteryService.DecodeDualShock4Report(new byte[10], 64));
    }

    [Fact]
    public void DeviceBattery_BuildsAndDecodesAjazzYjxBatteryPackets()
    {
        var query = DeviceBatteryService.BuildYjxBatteryQuery();
        Assert.Equal(65, query.Length);
        Assert.Equal(0x00, query[0]);
        Assert.Equal(0x55, query[1]);
        Assert.Equal(0x30, query[2]);
        Assert.Equal(0xA5, query[3]);
        Assert.Equal(0x0B, query[4]);
        Assert.Equal(0x2E, query[5]);
        Assert.Equal(0x01, query[6]);
        Assert.Equal(0x01, query[7]);

        // Real captured 65-byte Windows HID response (0x0D = 13%, discharging)
        var winResp = new byte[65];
        winResp[0] = 0x00;
        winResp[1] = 0xAA;
        winResp[2] = 0x30;
        winResp[3] = 0xA5;
        winResp[4] = 0x0B;
        winResp[5] = 0x0A;
        winResp[6] = 0x01;
        winResp[7] = 0x01;
        winResp[8] = 0x00;
        winResp[9] = 0x0D;
        Assert.Equal((13, false), DeviceBatteryService.DecodeYjxBatteryResponse(winResp));

        // Real captured 64-byte WebHID response (0x12 = 18%)
        var webResp = new byte[64];
        webResp[0] = 0xAA;
        webResp[1] = 0x30;
        webResp[2] = 0xA5;
        webResp[3] = 0x0B;
        webResp[4] = 0x0A;
        webResp[5] = 0x01;
        webResp[7] = 0x01; // charging
        webResp[8] = 0x12;
        Assert.Equal((18, true), DeviceBatteryService.DecodeYjxBatteryResponse(webResp));

        // Stray wake/wrong-header packet with 80% must be rejected.
        var badHeader = (byte[])winResp.Clone();
        badHeader[5] = 0x07;
        badHeader[9] = 80;
        Assert.Null(DeviceBatteryService.DecodeYjxBatteryResponse(badHeader));

        // Invalid / zero / wrong opcode rejected cleanly.
        Assert.Null(DeviceBatteryService.DecodeYjxBatteryResponse(new byte[65]));
        winResp[9] = 0x00;
        Assert.Null(DeviceBatteryService.DecodeYjxBatteryResponse(winResp));
        winResp[9] = 150;
        Assert.Null(DeviceBatteryService.DecodeYjxBatteryResponse(winResp));
    }

    [Fact]
    public void DeviceBattery_StabilizesSingleSpikeAndDetectsHotplugDiff()
    {
        var svc = new DeviceBatteryService();
        Assert.Equal(12, svc.StabilizePercent("AJAZZ AJ139 V2", 12, charging: false));
        // Single transient wake spike 12% -> 80% is suppressed.
        Assert.Equal(12, svc.StabilizePercent("AJAZZ AJ139 V2", 80, charging: false));
        // Back to 12% stays 12% and clears pending jump.
        Assert.Equal(12, svc.StabilizePercent("AJAZZ AJ139 V2", 12, charging: false));
        // Two consecutive consistent readings at ~80% are accepted.
        Assert.Equal(12, svc.StabilizePercent("AJAZZ AJ139 V2", 80, charging: false));
        Assert.Equal(79, svc.StabilizePercent("AJAZZ AJ139 V2", 79, charging: false));

        // Hotplug diff: first scan primes silently, second detects connect/disconnect.
        var known = new Dictionary<string, DeviceBatteryService.DeviceInfo>(StringComparer.OrdinalIgnoreCase);
        bool primed = false;
        var mouse = new DeviceBatteryService.DeviceInfo("AJAZZ AJ139 V2", 13, false, DeviceBatteryService.DeviceKind.Mouse, "\uE962", "2.4G HID");
        var headset = new DeviceBatteryService.DeviceInfo("JBL TUNE125BT", 70, false, DeviceBatteryService.DeviceKind.Headset, "\uE7F6", "Bluetooth");

        var d1 = DeviceBatteryService.DiffConnections([mouse], known, ref primed);
        Assert.Empty(d1.Connected);
        Assert.Empty(d1.Disconnected);

        var d2 = DeviceBatteryService.DiffConnections([mouse, headset], known, ref primed);
        Assert.Single(d2.Connected);
        Assert.Equal("JBL TUNE125BT", d2.Connected[0].Name);
        Assert.Empty(d2.Disconnected);

        var d3 = DeviceBatteryService.DiffConnections([mouse], known, ref primed);
        Assert.Empty(d3.Connected);
        Assert.Single(d3.Disconnected);
        Assert.Equal("JBL TUNE125BT", d3.Disconnected[0].Name);
    }

    [Fact]
    public void Settings_DeviceBatteries_DefaultExportAndSafeMode()
    {
        var s = new Settings();
        Assert.True(s.DeviceBatteries);

        var exported = s.ExportConfigJson();
        var obj = JsonNode.Parse(exported)!.AsObject();
        Assert.True(obj.ContainsKey(nameof(Settings.DeviceBatteries)));

        s.EnterSafeMode();
        Assert.False(s.DeviceBatteries);
    }
}
