using System.Text.Json;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class ScheduleAndIpTests
{
    [Theory]
    [InlineData("09:00", 9, 0)]
    [InlineData("9:05", 9, 5)]
    [InlineData(" 23:59 ", 23, 59)]
    [InlineData("00:00", 0, 0)]
    public void ParseTime_AcceptsValidHhMm(string input, int hours, int minutes)
    {
        var parsed = ScheduleService.ParseTime(input);
        Assert.Equal(new TimeSpan(hours, minutes, 0), parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("24:00")]
    [InlineData("12:60")]
    [InlineData("-1:00")]
    [InlineData("abc")]
    public void ParseTime_RejectsInvalidValues(string input)
    {
        Assert.Null(ScheduleService.ParseTime(input));
    }

    [Fact]
    public void GetStatus_FindsCurrentWithProgressAndRemaining()
    {
        var items = new List<ScheduleItem>
        {
            new() { Id = "1", Title = "Математика", StartTime = "09:00", EndTime = "10:00", DayOfWeek = -1 },
            new() { Id = "2", Title = "Физика", StartTime = "10:15", EndTime = "11:45", DayOfWeek = -1 },
        };

        // Wednesday 09:30 -> halfway through Математика
        var now = new DateTime(2026, 12, 23, 9, 30, 0);
        var status = ScheduleService.GetStatus(items, now);

        Assert.NotNull(status.Current);
        Assert.Equal("Математика", status.Current!.Title);
        Assert.Equal(TimeSpan.FromMinutes(30), status.Remaining);
        Assert.InRange(status.Progress, 0.49, 0.51);
        Assert.Equal("Физика", status.Next?.Title);
        Assert.Equal(TimeSpan.FromMinutes(45), status.StartsIn);
        Assert.Equal("Математика · 30 мин", ScheduleService.FormatPillText(status));
    }

    [Fact]
    public void GetStatus_RespectsWeekdayFilterAndDailyItems()
    {
        // 2026-12-23 is Wednesday (ISO day 3)
        var wednesday = new DateTime(2026, 12, 23, 8, 45, 0);
        var items = new List<ScheduleItem>
        {
            new() { Id = "mon", Title = "История", StartTime = "08:50", EndTime = "10:00", DayOfWeek = 1 },
            new() { Id = "wed", Title = "Информатика", StartTime = "09:00", EndTime = "10:30", DayOfWeek = 3 },
            new() { Id = "all", Title = "Физкультура", StartTime = "12:00", EndTime = "13:00", DayOfWeek = -1 },
        };

        var status = ScheduleService.GetStatus(items, wednesday);
        Assert.Null(status.Current);
        Assert.Equal("Информатика", status.Next?.Title);
        Assert.Equal(TimeSpan.FromMinutes(15), status.StartsIn);
        Assert.Equal("Далее: Информатика · через 15 мин", ScheduleService.FormatPillText(status));

        // 2026-12-27 is Sunday (ISO day 7) -> only daily item applies
        var sunday = new DateTime(2026, 12, 27, 8, 45, 0);
        var sunStatus = ScheduleService.GetStatus(items, sunday);
        Assert.Null(sunStatus.Current);
        Assert.Equal("Физкультура", sunStatus.Next?.Title);
    }

    [Fact]
    public void FormatCountdown_FormatsSubMinuteMinutesAndHours()
    {
        Assert.Equal("< 1 мин", ScheduleService.FormatCountdown(TimeSpan.FromSeconds(25)));
        Assert.Equal("15 мин", ScheduleService.FormatCountdown(TimeSpan.FromMinutes(15)));
        Assert.Equal("1 ч", ScheduleService.FormatCountdown(TimeSpan.FromMinutes(60)));
        Assert.Equal("1 ч 15 мин", ScheduleService.FormatCountdown(TimeSpan.FromMinutes(75)));
    }

    [Fact]
    public void FormatCompactKaraokeText_FormatsShortCurrentAndNextCountdown()
    {
        Assert.Equal("<1м", ScheduleService.FormatShortCountdown(TimeSpan.FromSeconds(20)));
        Assert.Equal("42м", ScheduleService.FormatShortCountdown(TimeSpan.FromMinutes(42)));
        Assert.Equal("1ч", ScheduleService.FormatShortCountdown(TimeSpan.FromMinutes(60)));
        Assert.Equal("1ч 15м", ScheduleService.FormatShortCountdown(TimeSpan.FromMinutes(75)));

        var curItem = new ScheduleItem { Id = "1", Title = "1 лента", StartTime = "08:30", EndTime = "10:00" };
        var active = new ScheduleStatus(curItem, TimeSpan.FromMinutes(27), 0.7, null, TimeSpan.Zero);
        Assert.Equal("27м", ScheduleService.FormatCompactKaraokeText(active));

        var upcoming = new ScheduleStatus(null, TimeSpan.Zero, 0, curItem, TimeSpan.FromMinutes(12));
        Assert.Equal("→ 12м", ScheduleService.FormatCompactKaraokeText(upcoming));

        var empty = new ScheduleStatus(null, TimeSpan.Zero, 0, null, TimeSpan.Zero);
        Assert.Equal("", ScheduleService.FormatCompactKaraokeText(empty));
    }

    [Fact]
    public void IsPausedForDate_MatchesSameDayOnlyAndAutoResumesNextDay()
    {
        var today = new DateTime(2026, 12, 24, 13, 0, 0);
        var tomorrow = today.AddDays(1);
        var key = ScheduleService.TodayPauseKey(today);

        Assert.Equal("2026-12-24", key);
        Assert.True(ScheduleService.IsPausedForDate(key, today));
        Assert.True(ScheduleService.IsPausedForDate(" 2026-12-24 ", today));
        Assert.False(ScheduleService.IsPausedForDate(key, tomorrow));
        Assert.False(ScheduleService.IsPausedForDate("", today));
        Assert.False(ScheduleService.IsPausedForDate(null, today));
    }

    [Theory]
    [InlineData("RU", "🇷🇺")]
    [InlineData("us", "🇺🇸")]
    [InlineData(" de ", "🇩🇪")]
    [InlineData("NL", "🇳🇱")]
    [InlineData("", "")]
    [InlineData("R", "")]
    [InlineData("RUS", "")]
    [InlineData("12", "")]
    public void CountryCodeToFlag_ConvertsValidIsoCodesOnly(string input, string expected)
    {
        Assert.Equal(expected, IpInfoService.CountryCodeToFlag(input));
    }

    [Fact]
    public void ParseIpWhoIs_ParsesSuccessAndRejectsFailure()
    {
        var t = new DateTimeOffset(2026, 12, 24, 2, 0, 0, TimeSpan.Zero);
        var okJson = """{"success":true,"ip":"203.0.113.10","country":"Germany","country_code":"de","city":"Frankfurt"}""";
        var snap = IpInfoService.ParseIpWhoIs(okJson, t);
        Assert.NotNull(snap);
        Assert.Equal("203.0.113.10", snap!.Ip);
        Assert.Equal("Germany", snap.Country);
        Assert.Equal("DE", snap.CountryCode);
        Assert.Equal("Frankfurt", snap.City);
        Assert.Equal(t, snap.FetchedAt);

        Assert.Null(IpInfoService.ParseIpWhoIs("""{"success":false,"message":"invalid"}""", t));
        Assert.Null(IpInfoService.ParseIpWhoIs("not-json", t));
    }

    [Fact]
    public void ParseIpApi_ParsesSuccessAndRejectsError()
    {
        var t = new DateTimeOffset(2026, 12, 24, 2, 0, 0, TimeSpan.Zero);
        var okJson = """{"ip":"198.51.100.7","country_name":"Netherlands","country_code":"NL","city":"Amsterdam"}""";
        var snap = IpInfoService.ParseIpApi(okJson, t);
        Assert.NotNull(snap);
        Assert.Equal("198.51.100.7", snap!.Ip);
        Assert.Equal("Netherlands", snap.Country);
        Assert.Equal("NL", snap.CountryCode);
        Assert.Equal("Amsterdam", snap.City);

        Assert.Null(IpInfoService.ParseIpApi("""{"error":true,"reason":"RateLimited"}""", t));
    }

    [Fact]
    public void Settings_ScheduleAndIpFieldsRoundTrip()
    {
        var s = new Settings();
        Assert.True(s.ScheduleEnabled);
        Assert.True(s.ShowScheduleInPill);
        Assert.False(s.ShowScheduleWithKaraoke);
        Assert.Equal("Ctrl+Alt+L", s.ScheduleToggleHotkey);
        Assert.Equal("", s.SchedulePausedDate);
        Assert.True(s.ShowCountryIndicator);
        Assert.Empty(s.ScheduleItems);

        s.ScheduleEnabled = false;
        s.ShowScheduleInPill = false;
        s.ShowScheduleWithKaraoke = true;
        s.ScheduleToggleHotkey = "Alt+Shift+L";
        s.SchedulePausedDate = "2026-12-24";
        s.ShowCountryIndicator = false;
        s.ScheduleItems =
        [
            new ScheduleItem { Id = "a1", Title = "Алгебра", StartTime = "08:30", EndTime = "10:00", Room = "304", DayOfWeek = 2 },
        ];

        var loaded = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(s))!;
        Assert.False(loaded.ScheduleEnabled);
        Assert.False(loaded.ShowScheduleInPill);
        Assert.True(loaded.ShowScheduleWithKaraoke);
        Assert.Equal("Alt+Shift+L", loaded.ScheduleToggleHotkey);
        Assert.Equal("2026-12-24", loaded.SchedulePausedDate);
        Assert.False(loaded.ShowCountryIndicator);
        Assert.Single(loaded.ScheduleItems);
        Assert.Equal("Алгебра", loaded.ScheduleItems[0].Title);
        Assert.Equal("08:30", loaded.ScheduleItems[0].StartTime);
        Assert.Equal("10:00", loaded.ScheduleItems[0].EndTime);
        Assert.Equal("304", loaded.ScheduleItems[0].Room);
        Assert.Equal(2, loaded.ScheduleItems[0].DayOfWeek);
    }

    [Theory]
    [InlineData(new int[0], "Каждый день")]
    [InlineData(new[] { 1, 2, 3, 4, 5, 6, 7 }, "Каждый день")]
    [InlineData(new[] { 1 }, "Пн")]
    [InlineData(new[] { 2, 3, 4, 5, 6, 7 }, "Вт–Вс")]
    [InlineData(new[] { 1, 2, 3, 4, 5 }, "Пн–Пт")]
    [InlineData(new[] { 1, 3, 5 }, "Пн, Ср, Пт")]
    [InlineData(new[] { 1, 2 }, "Пн, Вт")]
    public void FormatDays_FormatsRangesCompactly(int[] days, string expected)
    {
        Assert.Equal(expected, ScheduleService.FormatDays(days));
    }

    [Fact]
    public void GetStatus_SpecificDayOverridesDailyWithSameTitle()
    {
        // User's scenario: "1 лента" has one time normally and a different time on Mondays.
        var items = new List<ScheduleItem>
        {
            new() { Id = "def1", Title = "1 лента", StartTime = "08:30", EndTime = "10:00", Days = [] },
            new() { Id = "def2", Title = "2 лента", StartTime = "10:15", EndTime = "11:45", Days = [] },
            new() { Id = "mon1", Title = "1 лента", StartTime = "09:00", EndTime = "10:10", Days = [1] },
        };

        // Monday 08:45 -> overridden "1 лента" hasn't started yet; "2 лента" still applies.
        var mon = new DateTime(2026, 12, 21, 8, 45, 0);
        Assert.Equal(DayOfWeek.Monday, mon.DayOfWeek);
        var (monActive, monOverridden) = ScheduleService.ResolveForDay(items, mon.DayOfWeek);
        Assert.Contains("def1", monOverridden);
        Assert.Equal(2, monActive.Count);
        var monStatus = ScheduleService.GetStatus(items, mon);
        Assert.Null(monStatus.Current);
        Assert.Equal("mon1", monStatus.Next?.Id);
        Assert.Equal(TimeSpan.FromMinutes(15), monStatus.StartsIn);

        // Tuesday 08:45 -> default "1 лента" (08:30-10:00) is active.
        var tue = new DateTime(2026, 12, 22, 8, 45, 0);
        var tueStatus = ScheduleService.GetStatus(items, tue);
        Assert.Equal("def1", tueStatus.Current?.Id);
        Assert.Equal("def2", tueStatus.Next?.Id);
    }

    [Fact]
    public void GetStatus_MultiDayMaskMatchesConfiguredDaysOnly()
    {
        var items = new List<ScheduleItem>
        {
            new() { Id = "mon", Title = "1 лента", StartTime = "09:00", EndTime = "10:20", Days = [1] },
            new() { Id = "other", Title = "1 лента", StartTime = "08:30", EndTime = "10:00", Days = [2, 3, 4, 5, 6] },
        };

        var mon = new DateTime(2026, 12, 21, 9, 10, 0);
        var wed = new DateTime(2026, 12, 23, 8, 40, 0);
        var sun = new DateTime(2026, 12, 27, 9, 10, 0);

        Assert.Equal("mon", ScheduleService.GetStatus(items, mon).Current?.Id);
        Assert.Equal("other", ScheduleService.GetStatus(items, wed).Current?.Id);
        Assert.Null(ScheduleService.GetStatus(items, sun).Current);
        Assert.Null(ScheduleService.GetStatus(items, sun).Next);
    }

    [Theory]
    [InlineData("RU", "https://flagcdn.com/w40/ru.png")]
    [InlineData("de", "https://flagcdn.com/w40/de.png")]
    [InlineData(" US ", "https://flagcdn.com/w40/us.png")]
    [InlineData("", "")]
    [InlineData("12", "")]
    [InlineData("RUS", "")]
    public void GetFlagImageUrl_BuildsValidUrlsOnly(string code, string expected)
    {
        Assert.Equal(expected, IpInfoService.GetFlagImageUrl(code));
    }

    [Fact]
    public async Task EnsureFlagImageAsync_ReturnsCachedValidPngWithoutNetwork()
    {
        var tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lfi-flags-" + Guid.NewGuid().ToString("N"));
        try
        {
            System.IO.Directory.CreateDirectory(tmpDir);
            byte[] fakePng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];
            var path = IpInfoService.GetFlagCachePath("RU", tmpDir);
            await System.IO.File.WriteAllBytesAsync(path, fakePng);

            Assert.True(IpInfoService.IsValidPng(fakePng));
            Assert.False(IpInfoService.IsValidPng([1, 2, 3, 4, 5, 6, 7, 8]));

            using var svc = new IpInfoService();
            var resolved = await svc.EnsureFlagImageAsync("ru", tmpDir);
            Assert.Equal(path, resolved);
            Assert.Null(await svc.EnsureFlagImageAsync("INVALID", tmpDir));
        }
        finally
        {
            try { System.IO.Directory.Delete(tmpDir, true); } catch { }
        }
    }

    [Fact]
    public void ScheduleSets_MigrateSwitchRenameDuplicateAndDelete()
    {
        var items = new List<ScheduleItem>
        {
            new() { Id = "s1", Title = "1 пара", StartTime = "08:30", EndTime = "10:00", Days = [1, 2, 3] },
        };
        var sets = new List<ScheduleSet>();
        string activeId = "";

        // Legacy items migrate into the initial default set.
        var first = ScheduleService.EnsureSets(sets, items, ref activeId);
        Assert.Single(sets);
        Assert.Equal(first.Id, activeId);
        Assert.Single(first.Items);
        Assert.Equal("1 пара", first.Items[0].Title);

        // Add and switch to a second set ("Работа").
        var work = ScheduleService.AddSet(sets, "Работа");
        var switched = ScheduleService.SwitchSet(sets, items, work.Id, ref activeId);
        Assert.NotNull(switched);
        Assert.Equal(work.Id, activeId);
        Assert.Empty(items);

        // Add an item to "Работа" and sync.
        items.Add(new ScheduleItem { Id = "w1", Title = "Стендап", StartTime = "10:00", EndTime = "10:15" });
        ScheduleService.SyncActiveSetItems(sets, activeId, items);

        // Rename and duplicate.
        Assert.True(ScheduleService.RenameSet(sets, work.Id, "Офис"));
        Assert.Equal("Офис", sets.First(s => s.Id == work.Id).Name);
        var copy = ScheduleService.DuplicateSet(sets, work.Id);
        Assert.NotNull(copy);
        Assert.Single(copy!.Items);
        Assert.NotEqual("w1", copy.Items[0].Id);

        // Switch back to the study set -> original item preserved.
        ScheduleService.SwitchSet(sets, items, first.Id, ref activeId);
        Assert.Single(items);
        Assert.Equal("1 пара", items[0].Title);

        // Delete copy and work; cannot delete the last remaining set.
        Assert.True(ScheduleService.DeleteSet(sets, items, copy.Id, ref activeId));
        Assert.True(ScheduleService.DeleteSet(sets, items, work.Id, ref activeId));
        Assert.False(ScheduleService.DeleteSet(sets, items, first.Id, ref activeId));
        Assert.Single(sets);
    }

    [Fact]
    public void Settings_TinyAsrAutoPasteAndScheduleSetsRoundTrip()
    {
        var s = new Settings();
        Assert.True(s.TinyAsrAutoPaste);
        Assert.Contains(nameof(Settings.TinyAsrAutoPaste), Settings.ShareableConfigKeys);
        Assert.DoesNotContain(nameof(Settings.ScheduleSets), Settings.ShareableConfigKeys);
        Assert.DoesNotContain(nameof(Settings.ActiveScheduleSetId), Settings.ShareableConfigKeys);

        s.TinyAsrAutoPaste = false;
        s.ActiveScheduleSetId = "work";
        s.ScheduleSets =
        [
            new ScheduleSet
            {
                Id = "study",
                Name = "Учёба",
                Items = [new ScheduleItem { Id = "1", Title = "Матан", StartTime = "09:00", EndTime = "10:30" }],
            },
            new ScheduleSet
            {
                Id = "work",
                Name = "Работа",
                Items = [new ScheduleItem { Id = "2", Title = "Дейли", StartTime = "11:00", EndTime = "11:15" }],
            },
        ];

        var loaded = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(s))!;
        Assert.False(loaded.TinyAsrAutoPaste);
        Assert.Equal("work", loaded.ActiveScheduleSetId);
        Assert.Equal(2, loaded.ScheduleSets.Count);
        Assert.Equal("Работа", loaded.ScheduleSets[1].Name);
        Assert.Equal("Дейли", loaded.ScheduleSets[1].Items[0].Title);
    }
}
