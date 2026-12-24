using System.IO;
using System.Text.Json.Nodes;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

[Collection("settings file")]
public sealed class ConfigExportTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lfi-cfg-" + Guid.NewGuid().ToString("N"));
    private readonly string _wasFile = Settings.FilePath;

    public ConfigExportTests()
    {
        Directory.CreateDirectory(_dir);
        Settings.FilePath = Path.Combine(_dir, "settings.json");
    }

    public void Dispose()
    {
        Settings.FilePath = _wasFile;
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void ExportConfigJson_ContainsOnlyShareableSettings_AndStripsAllPersonalData()
    {
        var source = new Settings
        {
            // Shareable settings
            DarkTheme = false,
            Roundness = 33,
            ThemeId = "larcorp",
            MusicPlayerWave = false,
            WidgetTheme = "lefleur",
            // Personal / secret / path / runtime data
            GeminiVoiceApiKey = "sk-secret-value",
            City = "Moscow",
            CalendarIcs = "https://calendar.example.com/private/token.ics",
            Command = "powershell -c echo secret",
            LikedTracks = ["Artist — Secret Track"],
            LikedFrom = new() { ["Artist — Secret Track"] = "AIMP" },
            LikedPaths = new() { ["Artist — Secret Track"] = @"D:\Music\secret.flac" },
            LikedLinks = new() { ["Artist — Secret Track"] = "https://music.yandex.ru/track/1" },
            LikedHere = ["Artist — Secret Track"],
            RadioLiked = [new RadioDirectory.Station("Secret FM", "https://stream.example.com", "RU", "")],
            MusicSource = "aimp",
            MusicFolder = @"D:\Music",
            DockApps = [@"C:\Users\Alice\AppData\Local\app.exe"],
            FolderApps = [@"C:\Users\Alice\Desktop\secret.lnk"],
            FolderName = "Private",
            Shelf = [@"C:\Users\Alice\Documents\contract.pdf"],
            VpnAppPath = @"C:\Program Files\Hiddify\Hiddify.exe",
            VpnAppName = "Hiddify",
            HideInApps = ["secretgame"],
            GameStatsApps = ["secretgame"],
            LayoutFixApps = "myide",
            LayoutFixKeep = "mysecretword",
            PhotoFolder = @"C:\Users\Alice\Pictures",
            PhotoFile = @"C:\Users\Alice\Pictures\me.jpg",
            PhotoFocus = new() { [@"C:\Users\Alice\Pictures\me.jpg"] = [0.4, 0.3] },
            WidgetPictureOf = new() { ["clock"] = @"C:\Users\Alice\Pictures\bg.png" },
            IslandPhoto = true,
            ScheduleItems = [new ScheduleItem { Title = "Secret Lecture", Room = "301" }],
            SchedulePausedDate = "2026-12-24",
            WidgetTodos = [new WidgetTodo { Text = "Buy gift" }],
            Reminders = [new Reminder { Title = "Doctor", When = DateTime.Now.AddDays(1) }],
            Alarms = [new Alarm { Time = new TimeSpan(7, 30, 0), Label = "Wake up" }],
            CountdownTitle = "Birthday",
            CountdownDate = new DateTime(2027, 5, 1),
            StickyNote = DateTime.Now,
            NotifyRules = [new NotifyRule { Match = "Boss" }],
            ImportantWords = "urgent",
            Outfits = [new IslandOutfit { Name = "Work", Apps = "slack" }],
            OutfitOn = "Work",
            OutfitBefore = new IslandOutfit { Name = "Before" },
            EqCustom = new() { ["MyHeadphones"] = new double[10] },
            WorldCities = ["Paris"],
            CenterX = 960,
            Top = 12,
            Hidden = true,
            AttachAt = [500, 10],
            AppPlaces = new() { ["code"] = [100, 20] },
            WidgetPlaces = new() { ["clock"] = [100, 100] },
            WidgetLayouts = new() { ["1920x1080@0,0"] = new() { ["clock"] = [100, 100] } },
            WidgetsHidden = true,
            WidgetsPaused = true,
            TabHabits = new() { ["TabMusic"] = new int[24] },
            WaterDay = "2026-12-24",
            WaterCount = 5,
            PomodoroCountedOn = DateTime.Today,
            PomodoroDone = 3,
            TreeSeason = 2026,
            TreeOpened = [1, 2, 3],
            ClaudeLastEvent = DateTime.Now,
            CodexLastEvent = DateTime.Now,
            AntigravityLastEvent = DateTime.Now,
            Onboarded = true,
            SeenVersion = "2.5.2",
            StartRescues = 2,
        };

        var json = source.ExportConfigJson();
        var obj = JsonNode.Parse(json)!.AsObject();

        // Every exported key must be inside the strict allowlist.
        foreach (var kv in obj)
            Assert.True(Settings.ShareableConfigKeys.Contains(kv.Key), $"Unexpected exported key: {kv.Key}");

        // Spot-check that shareable settings are present.
        Assert.False(obj["DarkTheme"]!.GetValue<bool>());
        Assert.Equal(33, obj["Roundness"]!.GetValue<int>());
        Assert.Equal("larcorp", obj["ThemeId"]!.GetValue<string>());
        Assert.False(obj["MusicPlayerWave"]!.GetValue<bool>());
        Assert.Equal("lefleur", obj["WidgetTheme"]!.GetValue<string>());

        // No personal strings or paths may appear anywhere in exported JSON.
        string[] forbiddenValues =
        [
            "sk-secret-value", "Moscow", "token.ics", "echo secret",
            "Secret Track", @"secret.flac", "Secret FM", @"D:\Music",
            "Alice", "contract.pdf", "Hiddify", "secretgame", "mysecretword",
            "Secret Lecture", "Buy gift", "Doctor", "Wake up", "Birthday",
            "Boss", "urgent", "MyHeadphones", "1920x1080@0,0",
        ];
        foreach (var secret in forbiddenValues)
            Assert.DoesNotContain(secret, json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ImportConfigJson_PreservesLocalPersonalData_AndOnlyUpdatesPresentShareableKeys()
    {
        var target = new Settings
        {
            DarkTheme = true,
            Roundness = 100,
            MusicPlayerWave = true,
            GeminiVoiceApiKey = "my-local-key",
            City = "Berlin",
            CalendarIcs = "https://local/cal.ics",
            LikedTracks = ["My Song"],
            DockApps = [@"C:\MyApp\app.exe"],
            FolderApps = [@"C:\MyDocs\doc.lnk"],
            ScheduleItems = [new ScheduleItem { Title = "My Class" }],
            WidgetTodos = [new WidgetTodo { Text = "My Task" }],
            PhotoFolder = @"C:\MyPhotos",
            VpnAppPath = @"C:\MyVPN\vpn.exe",
            VpnAppName = "MyVPN",
            CenterX = 777,
            WidgetPlaces = new() { ["clock"] = [50, 50] },
        };

        // Simulate importing a full legacy settings.json containing someone else's personal data
        // and only a subset of shareable keys.
        const string incoming = """
        {
          "DarkTheme": false,
          "Roundness": 40,
          "City": "SomeoneElsesCity",
          "CalendarIcs": "https://other/cal.ics",
          "LikedTracks": ["Other Song"],
          "DockApps": ["C:\\Other\\app.exe"],
          "FolderApps": ["C:\\Other\\folder.lnk"],
          "ScheduleItems": [{"Title": "Other Class"}],
          "WidgetTodos": [{"Text": "Other Task"}],
          "PhotoFolder": "C:\\OtherPhotos",
          "VpnAppPath": "C:\\OtherVPN\\vpn.exe",
          "VpnAppName": "OtherVPN",
          "CenterX": 123,
          "WidgetPlaces": {"clock": [999, 999]},
          "GeminiVoiceApiKey": "stolen-key"
        }
        """;

        Assert.True(target.ImportConfigJson(incoming));

        // Present shareable settings applied.
        Assert.False(target.DarkTheme);
        Assert.Equal(40, target.Roundness);
        // Missing shareable setting NOT reset to default.
        Assert.True(target.MusicPlayerWave);

        // All local personal/machine data untouched.
        Assert.Equal("my-local-key", target.GeminiVoiceApiKey);
        Assert.Equal("Berlin", target.City);
        Assert.Equal("https://local/cal.ics", target.CalendarIcs);
        Assert.Equal(["My Song"], target.LikedTracks);
        Assert.Equal([@"C:\MyApp\app.exe"], target.DockApps);
        Assert.Equal([@"C:\MyDocs\doc.lnk"], target.FolderApps);
        Assert.Single(target.ScheduleItems);
        Assert.Equal("My Class", target.ScheduleItems[0].Title);
        Assert.Single(target.WidgetTodos);
        Assert.Equal("My Task", target.WidgetTodos[0].Text);
        Assert.Equal(@"C:\MyPhotos", target.PhotoFolder);
        Assert.Equal(@"C:\MyVPN\vpn.exe", target.VpnAppPath);
        Assert.Equal("MyVPN", target.VpnAppName);
        Assert.Equal(777, target.CenterX);
        Assert.Equal([50, 50], target.WidgetPlaces["clock"]);
    }

    [Fact]
    public void ShareableConfigKeys_OnlyContainsRealWritableSettingsProperties()
    {
        var props = typeof(Settings)
            .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite && !Attribute.IsDefined(p, typeof(System.Text.Json.Serialization.JsonIgnoreAttribute)))
            .Select(p => p.Name)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var key in Settings.ShareableConfigKeys)
            Assert.Contains(key, props);
    }
}
