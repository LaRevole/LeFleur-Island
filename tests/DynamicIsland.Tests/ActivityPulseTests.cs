using System.IO;
using System.Text.Json;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class ActivityPulseTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lfi-ap-" + Guid.NewGuid().ToString("N"));
    private readonly string _dbPath;

    public ActivityPulseTests()
    {
        Directory.CreateDirectory(_dir);
        _dbPath = Path.Combine(_dir, "activity.db");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void BrowserTitleParsing_StripsSuffixAndExtractsDomain()
    {
        var (clean1, dom1) = ActivityCategories.ParseBrowserTitle("chrome", "Rick Astley - YouTube - Google Chrome");
        Assert.Equal("Rick Astley - YouTube", clean1);
        Assert.Equal("youtube.com", dom1);

        var (clean2, dom2) = ActivityCategories.ParseBrowserTitle("msedge", "github.com/LaRevole/LeFleur-Island — Microsoft Edge");
        Assert.Equal("github.com/LaRevole/LeFleur-Island", clean2);
        Assert.Equal("github.com", dom2);

        var (clean3, dom3) = ActivityCategories.ParseBrowserTitle("code", "MainWindow.xaml.cs - Visual Studio Code");
        Assert.Equal("MainWindow.xaml.cs - Visual Studio Code", clean3);
        Assert.Null(dom3);

        Assert.True(ActivityCategories.IsIncognitoTitle("Secret - Google Chrome (Incognito)"));
        Assert.True(ActivityCategories.IsIncognitoTitle("Вкладка — Режим инкогнито"));
        Assert.False(ActivityCategories.IsIncognitoTitle("Normal tab - Google Chrome"));
    }

    [Fact]
    public void Categories_ChildOverridesParent()
    {
        var cats = new List<ActivityCategory>
        {
            new() { Id = 1, Name = "Browser", RuleRegex = "chrome", MatchField = "app", IsProductive = 0 },
            new() { Id = 2, Name = "Coding Docs", ParentId = 1, RuleRegex = "github", MatchField = "title", IsProductive = 1 },
        };
        var match = ActivityCategories.MatchCategory(cats, "chrome", "github.com/foo/bar");
        Assert.NotNull(match);
        Assert.Equal(2, match!.Id);
    }

    [Fact]
    public void Tracker_MergesHeartbeats_RespectsAfkAndPrivacy()
    {
        using var tracker = new ActivityTrackerService
        {
            AfkThresholdSeconds = 120,
            ScrubIncognitoTitles = true,
            RetentionDays = 0,
        };
        tracker.SetExcludedApps("keepass, 1password.exe");
        tracker.Start(_dbPath);

        long t0 = new DateTimeOffset(DateTime.Today.AddHours(10), TimeZoneInfo.Local.GetUtcOffset(DateTime.Today)).ToUnixTimeSeconds();
        tracker.Heartbeat("code", "Program.cs", idleSeconds: 0, unixNow: t0);
        tracker.Heartbeat("code", "Program.cs", idleSeconds: 2, unixNow: t0 + 10);
        tracker.Heartbeat("code", "Program.cs", idleSeconds: 4, unixNow: t0 + 20);
        // Excluded app should never be stored
        tracker.Heartbeat("keepass", "Passwords", idleSeconds: 0, unixNow: t0 + 30);
        // Incognito title should be scrubbed
        tracker.Heartbeat("chrome", "Private page - Incognito", idleSeconds: 0, unixNow: t0 + 40);
        tracker.Heartbeat("chrome", "Private page - Incognito", idleSeconds: 0, unixNow: t0 + 50);
        // AFK interval
        tracker.Heartbeat("chrome", "Idle - Google Chrome", idleSeconds: 300, unixNow: t0 + 60);
        tracker.Heartbeat("chrome", "Idle - Google Chrome", idleSeconds: 310, unixNow: t0 + 70);
        tracker.Flush();

        var db = tracker.Db!;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var summary = db.GetSummary(today, today);
        Assert.True(summary.ActiveSec >= 30);
        Assert.True(summary.AfkSec >= 10);
        Assert.True(summary.ProductiveSec >= 20);

        var apps = db.GetTopApps(today, today);
        Assert.DoesNotContain(apps, a => a.App == "keepass");
        Assert.Contains(apps, a => a.App == "code");
        Assert.Contains(apps, a => a.App == "chrome");

        var chromeTitles = db.GetTopTitlesForApp(today, today, "chrome");
        Assert.DoesNotContain(chromeTitles, t => t.Title.Contains("Private page"));
    }

    [Fact]
    public void ActivityDb_ExportAndImportActivityWatchJson_RoundTrips()
    {
        using var db1 = new ActivityDb(_dbPath);
        long t0 = new DateTimeOffset(DateTime.Today.AddHours(9), TimeZoneInfo.Local.GetUtcOffset(DateTime.Today)).ToUnixTimeSeconds();
        db1.FlushEvents([
            new ActivityEventRow(0, ActivityDb.WindowBucketId, t0, 1800, "code", "App.xaml.cs", false, null),
            new ActivityEventRow(0, ActivityDb.WindowBucketId, t0 + 1800, 600, "chrome", "YouTube - Google Chrome", false, null),
            new ActivityEventRow(0, ActivityDb.AfkBucketId, t0, 2400, "", "", false, null),
        ]);

        var awJson = db1.ExportActivityWatchJson();
        var db2Path = Path.Combine(_dir, "activity2.db");
        using var db2 = new ActivityDb(db2Path);
        int imported = db2.ImportActivityWatchJson(awJson);
        Assert.Equal(3, imported);

        var today = DateOnly.FromDateTime(DateTime.Today);
        var summary = db2.GetSummary(today, today);
        Assert.Equal(2400, summary.ActiveSec);
        Assert.Equal(1800, summary.ProductiveSec);

        var csv = db2.ExportCsv(today, today);
        Assert.Contains("code", csv);
        Assert.Contains("chrome", csv);
    }

    [Fact]
    public void ActivityDb_Batch5000Events_FlushesQuickly()
    {
        using var db = new ActivityDb(_dbPath);
        long t0 = new DateTimeOffset(DateTime.Today.AddHours(1), TimeZoneInfo.Local.GetUtcOffset(DateTime.Today)).ToUnixTimeSeconds();
        var batch = new List<ActivityEventRow>(5000);
        for (int i = 0; i < 5000; i++)
            batch.Add(new ActivityEventRow(0, ActivityDb.WindowBucketId, t0 + i * 5, 5, i % 2 == 0 ? "code" : "chrome", $"Title {i}", false, null));

        var sw = System.Diagnostics.Stopwatch.StartNew();
        db.FlushEvents(batch);
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"5000 events took too long: {sw.Elapsed}");

        var today = DateOnly.FromDateTime(DateTime.Today);
        Assert.Equal(25000, db.GetSummary(today, today).ActiveSec);
    }

    [Fact]
    public void ActivityDb_UpdateCategory_EditsBuiltInAndRecategorizes()
    {
        using var db = new ActivityDb(_dbPath);
        long t0 = new DateTimeOffset(DateTime.Today.AddHours(11), TimeZoneInfo.Local.GetUtcOffset(DateTime.Today)).ToUnixTimeSeconds();
        db.FlushEvents([new ActivityEventRow(0, ActivityDb.WindowBucketId, t0, 600, "mytool", "Workspace", false, null)]);

        var cat = db.GetCategories().First(c => c.Name == "Работа");
        cat.Name = "Работа и проекты";
        cat.RuleRegex = @"\b(mytool|excel)\b";
        cat.MatchField = "app";
        cat.IsProductive = 1;
        cat.ColorHex = "#30D158";
        db.UpdateCategory(cat);
        db.RecategorizeAll();

        var updated = db.GetCategories().FirstOrDefault(c => c.Id == cat.Id);
        Assert.NotNull(updated);
        Assert.Equal("Работа и проекты", updated!.Name);
        Assert.Equal(600, db.GetSummary(DateOnly.FromDateTime(DateTime.Today), DateOnly.FromDateTime(DateTime.Today)).ProductiveSec);
    }

    [Fact]
    public void ActivityDb_CategoriesAreCaseInsensitive_AndDeduplicateLegacyRows()
    {
        using var db = new ActivityDb(_dbPath);
        int baseCount = db.GetCategories().Count;

        long id1 = db.UpsertCategory(new ActivityCategory { Name = "Учёба", RuleRegex = "anki", ColorHex = "#0A84FF", IsProductive = 1 });
        long id2 = db.UpsertCategory(new ActivityCategory { Name = "учёба", RuleRegex = "anki|duolingo", ColorHex = "#30D158", IsProductive = 1 });
        long id3 = db.UpsertCategory(new ActivityCategory { Name = "УЧЁБА", RuleRegex = "anki|duolingo|coursera", ColorHex = "#30D158", IsProductive = 1 });

        Assert.Equal(id1, id2);
        Assert.Equal(id1, id3);
        Assert.Equal(baseCount + 1, db.GetCategories().Count);

        // Renaming another category to collide case-insensitively is rejected cleanly.
        var otherId = db.UpsertCategory(new ActivityCategory { Name = "Хобби", RuleRegex = "paint", ColorHex = "#FF9F0A" });
        var other = db.GetCategories().First(c => c.Id == otherId);
        other.Name = "учёба";
        Assert.Throws<InvalidOperationException>(() => db.UpdateCategory(other));

        // Top titles group case-insensitively.
        long t0 = new DateTimeOffset(DateTime.Today.AddHours(12), TimeZoneInfo.Local.GetUtcOffset(DateTime.Today)).ToUnixTimeSeconds();
        db.FlushEvents([
            new ActivityEventRow(0, ActivityDb.WindowBucketId, t0, 120, "chrome", "GitHub", false, null),
            new ActivityEventRow(0, ActivityDb.WindowBucketId, t0 + 120, 180, "chrome", "github", false, null),
        ]);
        var titles = db.GetTopTitlesForApp(DateOnly.FromDateTime(DateTime.Today), DateOnly.FromDateTime(DateTime.Today), "chrome");
        Assert.Single(titles);
        Assert.Equal(300, titles[0].Seconds);
    }

    [Fact]
    public void ActivityDb_IncrementalRollupsCoalescingAndSnapshot()
    {
        using var db = new ActivityDb(_dbPath);
        var today = DateOnly.FromDateTime(DateTime.Today);
        long t0 = new DateTimeOffset(DateTime.Today.AddHours(14), TimeZoneInfo.Local.GetUtcOffset(DateTime.Today)).ToUnixTimeSeconds();

        // Two separate flushes accumulate incrementally without losing earlier counts.
        db.FlushEvents([
            new ActivityEventRow(0, ActivityDb.WindowBucketId, t0, 100, "code", "A.cs", false, null),
            new ActivityEventRow(0, ActivityDb.WindowBucketId, t0 + 110, 200, "code", "A.cs", false, null),
        ]);
        db.FlushEvents([
            new ActivityEventRow(0, ActivityDb.WindowBucketId, t0 + 320, 300, "code", "B.cs", false, null),
        ]);

        var snap = db.GetSnapshot(today, today, today, today.AddDays(-6), today, 10);
        Assert.Equal(600, snap.Summary.ActiveSec);
        Assert.Equal(7, snap.Trend.Count);
        Assert.Equal(600, snap.Trend[^1].ActiveSec);
        // Adjacent same-app segments within 60 s gap coalesce into a single timeline bar.
        Assert.Single(snap.Timeline);
        Assert.Equal(620, snap.Timeline[0].DurationSec);
    }

    [Fact]
    public void ActivityDb_RejectsInvalidRegex_AndPrefersCategorizedTopApp()
    {
        Assert.True(ActivityCategories.IsValidRegex(@"\b(terraria|steam)\b", out _));
        Assert.False(ActivityCategories.IsValidRegex(@"\b(terraria)|steam)\b", out _));

        using var db = new ActivityDb(_dbPath);
        Assert.Throws<ArgumentException>(() => db.UpsertCategory(new ActivityCategory
        {
            Name = "BadCat",
            RuleRegex = @"\b(terraria)|steam)\b",
        }));

        // Even if an app has both uncategorized (0) and categorized rollup rows, GetTopApps chooses the category.
        var today = DateOnly.FromDateTime(DateTime.Today);
        long t0 = new DateTimeOffset(DateTime.Today.AddHours(15), TimeZoneInfo.Local.GetUtcOffset(DateTime.Today)).ToUnixTimeSeconds();
        var gameCat = db.GetCategories().First(c => c.Name == "Игры");
        db.FlushEvents([
            new ActivityEventRow(0, ActivityDb.WindowBucketId, t0, 300, "terraria", "Terraria", false, 0),
            new ActivityEventRow(0, ActivityDb.WindowBucketId, t0 + 300, 120, "terraria", "Terraria", false, gameCat.Id),
        ]);
        var top = db.GetTopApps(today, today, 10).First(a => a.App == "terraria");
        Assert.Equal(420, top.Seconds);
        Assert.Equal("Игры", top.CategoryName);
    }
}
