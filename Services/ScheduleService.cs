using System.Globalization;

namespace DynamicIsland.Services;

/// <summary>Snapshot of the current and next scheduled class/lesson at a given moment.</summary>
public sealed record ScheduleStatus(
    ScheduleItem? Current,
    TimeSpan Remaining,
    double Progress,
    ScheduleItem? Next,
    TimeSpan StartsIn);

/// <summary>
/// Pure scheduling helpers for classes/lessons: time parsing, multi-day masks,
/// day-specific overrides, active/next lookup, and pill/countdown formatting.
/// </summary>
public static class ScheduleService
{
    public static TimeSpan? ParseTime(string? hhmm)
    {
        if (string.IsNullOrWhiteSpace(hhmm)) return null;
        var s = hhmm.Trim();
        if (TimeSpan.TryParseExact(s, [@"hh\:mm", @"h\:mm"], CultureInfo.InvariantCulture, out var ts)
            && ts >= TimeSpan.Zero && ts < TimeSpan.FromDays(1))
            return ts;
        return null;
    }

    public static int IsoDayOfWeek(DayOfWeek day) =>
        day == DayOfWeek.Sunday ? 7 : (int)day;

    public static string TodayPauseKey(DateTime now) =>
        now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static bool IsPausedForDate(string? pausedDate, DateTime now) =>
        !string.IsNullOrWhiteSpace(pausedDate)
        && string.Equals(pausedDate.Trim(), TodayPauseKey(now), StringComparison.Ordinal);

    public static List<int> NormalizeDays(IEnumerable<int>? days)
    {
        if (days == null) return [];
        return days.Where(d => d is >= 1 and <= 7).Distinct().OrderBy(d => d).ToList();
    }

    /// <summary>Returns sorted ISO weekdays (1..7) for an item, or empty if it applies every day.</summary>
    public static IReadOnlyList<int> EffectiveDays(ScheduleItem item)
    {
        if (item.Days is { Count: > 0 })
        {
            var norm = NormalizeDays(item.Days);
            if (norm.Count > 0) return norm.Count == 7 ? [] : norm;
        }
        return item.DayOfWeek is >= 1 and <= 7 ? [item.DayOfWeek] : [];
    }

    public static bool IsDaily(ScheduleItem item) => EffectiveDays(item).Count == 0;

    public static bool AppliesToDay(ScheduleItem item, DayOfWeek day)
    {
        var days = EffectiveDays(item);
        return days.Count == 0 || days.Contains(IsoDayOfWeek(day));
    }

    public static string DayLabel(int dayOfWeek) => dayOfWeek switch
    {
        1 => L.T("Пн"),
        2 => L.T("Вт"),
        3 => L.T("Ср"),
        4 => L.T("Чт"),
        5 => L.T("Пт"),
        6 => L.T("Сб"),
        7 => L.T("Вс"),
        _ => L.T("Каждый день"),
    };

    /// <summary>Formats a weekday mask compactly, e.g. "Пн", "Вт–Сб", "Пн, Ср, Пт", or "Каждый день".</summary>
    public static string FormatDays(ScheduleItem item) => FormatDays(EffectiveDays(item));

    public static string FormatDays(IEnumerable<int>? days)
    {
        var norm = NormalizeDays(days);
        if (norm.Count == 0 || norm.Count == 7) return L.T("Каждый день");

        var parts = new List<string>();
        int start = norm[0], prev = norm[0];
        for (int i = 1; i < norm.Count; i++)
        {
            if (norm[i] == prev + 1)
            {
                prev = norm[i];
                continue;
            }
            parts.Add(FormatRange(start, prev));
            start = prev = norm[i];
        }
        parts.Add(FormatRange(start, prev));
        return string.Join(", ", parts);
    }

    private static string FormatRange(int start, int end)
    {
        if (start == end) return DayLabel(start);
        if (end == start + 1) return $"{DayLabel(start)}, {DayLabel(end)}";
        return $"{DayLabel(start)}–{DayLabel(end)}";
    }

    /// <summary>
    /// Resolves effective entries for a given weekday.
    /// Specific-day entries automatically override daily entries with the same title (case-insensitive).
    /// </summary>
    public static (List<ScheduleItem> Active, HashSet<string> OverriddenIds) ResolveForDay(
        IReadOnlyList<ScheduleItem>? items, DayOfWeek day)
    {
        var active = new List<ScheduleItem>();
        var overridden = new HashSet<string>(StringComparer.Ordinal);
        if (items == null || items.Count == 0) return (active, overridden);

        var overriddenTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var specific = new List<ScheduleItem>();
        var daily = new List<ScheduleItem>();

        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.Title)) continue;
            if (!AppliesToDay(item, day)) continue;
            if (IsDaily(item))
            {
                daily.Add(item);
            }
            else
            {
                specific.Add(item);
                overriddenTitles.Add(item.Title.Trim());
            }
        }

        active.AddRange(specific);
        foreach (var item in daily)
        {
            if (overriddenTitles.Contains(item.Title.Trim()))
                overridden.Add(item.Id);
            else
                active.Add(item);
        }

        return (active, overridden);
    }

    public static ScheduleStatus GetStatus(IReadOnlyList<ScheduleItem>? items, DateTime now)
    {
        var (effective, _) = ResolveForDay(items, now.DayOfWeek);
        if (effective.Count == 0)
            return new ScheduleStatus(null, TimeSpan.Zero, 0, null, TimeSpan.Zero);

        var tod = now.TimeOfDay;
        ScheduleItem? current = null;
        TimeSpan currentEnd = TimeSpan.MaxValue;
        TimeSpan currentRemaining = TimeSpan.Zero;
        double currentProgress = 0;

        ScheduleItem? next = null;
        TimeSpan nextStart = TimeSpan.MaxValue;

        foreach (var item in effective)
        {
            if (ParseTime(item.StartTime) is not { } start) continue;
            if (ParseTime(item.EndTime) is not { } end || end <= start) continue;

            if (tod >= start && tod < end)
            {
                if (end < currentEnd)
                {
                    current = item;
                    currentEnd = end;
                    currentRemaining = end - tod;
                    var total = (end - start).TotalSeconds;
                    currentProgress = total > 0 ? Math.Clamp((tod - start).TotalSeconds / total, 0, 1) : 0;
                }
            }
            else if (start > tod && start < nextStart)
            {
                next = item;
                nextStart = start;
            }
        }

        var startsIn = next != null ? nextStart - tod : TimeSpan.Zero;
        return new ScheduleStatus(current, currentRemaining, currentProgress, next, startsIn);
    }

    public static List<ScheduleItem> SortedEntries(IReadOnlyList<ScheduleItem>? items, DayOfWeek today)
    {
        if (items == null || items.Count == 0) return [];
        var (_, overridden) = ResolveForDay(items, today);
        return items
            .OrderBy(i => !AppliesToDay(i, today) ? 2 : overridden.Contains(i.Id) ? 1 : 0)
            .ThenBy(i => ParseTime(i.StartTime) ?? TimeSpan.MaxValue)
            .ThenBy(i => EffectiveDays(i).Count == 0 ? 0 : EffectiveDays(i)[0])
            .ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static string FormatCountdown(TimeSpan span)
    {
        if (span < TimeSpan.FromMinutes(1)) return L.T("< 1 мин");
        int totalMinutes = (int)Math.Ceiling(span.TotalMinutes);
        if (totalMinutes < 60) return L.F("{0} мин", totalMinutes);
        int hours = totalMinutes / 60;
        int mins = totalMinutes % 60;
        return mins == 0 ? L.F("{0} ч", hours) : L.F("{0} ч {1} мин", hours, mins);
    }

    public static string FormatShortCountdown(TimeSpan span)
    {
        if (span < TimeSpan.FromMinutes(1)) return L.T("<1м");
        int totalMinutes = (int)Math.Ceiling(span.TotalMinutes);
        if (totalMinutes < 60) return L.F("{0}м", totalMinutes);
        int hours = totalMinutes / 60;
        int mins = totalMinutes % 60;
        return mins == 0 ? L.F("{0}ч", hours) : L.F("{0}ч {1}м", hours, mins);
    }

    public static string FormatCompactKaraokeText(ScheduleStatus status)
    {
        if (status.Current != null)
            return FormatShortCountdown(status.Remaining);
        if (status.Next != null)
            return $"→ {FormatShortCountdown(status.StartsIn)}";
        return "";
    }

    public static string FormatPillText(ScheduleStatus status, int maxTitleLength = 22)
    {
        if (status.Current is { } cur)
            return L.F("{0} · {1}", Shorten(cur.Title, maxTitleLength), FormatCountdown(status.Remaining));
        if (status.Next is { } nxt)
            return L.F("Далее: {0} · через {1}", Shorten(nxt.Title, Math.Max(10, maxTitleLength - 4)), FormatCountdown(status.StartsIn));
        return "";
    }

    private static string Shorten(string text, int max)
    {
        var s = text.Trim();
        return s.Length <= max ? s : s[..(max - 1)].TrimEnd() + "…";
    }

    // ------------------------------------------------------------------ schedule sets

    public static ScheduleItem CloneItem(ScheduleItem src, bool newId = false) => new()
    {
        Id = newId ? Guid.NewGuid().ToString("N")[..8] : src.Id,
        Title = src.Title,
        StartTime = src.StartTime,
        EndTime = src.EndTime,
        Room = src.Room,
        DayOfWeek = src.DayOfWeek,
        Days = src.Days != null ? [.. src.Days] : [],
    };

    /// <summary>
    /// Ensures at least one schedule set exists, migrating legacy <paramref name="items"/> into the first set.
    /// Keeps <paramref name="items"/> synchronized with the active set.
    /// </summary>
    public static ScheduleSet EnsureSets(List<ScheduleSet> sets, List<ScheduleItem> items, ref string activeId)
    {
        if (sets.Count == 0)
        {
            var initial = new ScheduleSet
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Name = L.T("Основное"),
                Items = items.Select(i => CloneItem(i)).ToList(),
            };
            sets.Add(initial);
            activeId = initial.Id;
            return initial;
        }

        string currentActiveId = activeId;
        var active = sets.FirstOrDefault(s => s.Id == currentActiveId);
        if (active == null)
        {
            active = sets[0];
            activeId = active.Id;
            // If legacy items existed while ActiveScheduleSetId was empty and the first set is empty, migrate them.
            if (active.Items.Count == 0 && items.Count > 0)
            {
                active.Items = items.Select(i => CloneItem(i)).ToList();
            }
            else
            {
                ReplaceItems(items, active.Items);
            }
        }
        else if (active.Items.Count == 0 && items.Count > 0)
        {
            active.Items = items.Select(i => CloneItem(i)).ToList();
        }
        else
        {
            ReplaceItems(items, active.Items);
        }
        return active;
    }

    public static void SyncActiveSetItems(List<ScheduleSet> sets, string activeId, List<ScheduleItem> items)
    {
        string currentActiveId = activeId;
        var active = sets.FirstOrDefault(s => s.Id == currentActiveId);
        if (active == null) return;
        active.Items = items.Select(i => CloneItem(i)).ToList();
    }

    public static ScheduleSet? SwitchSet(List<ScheduleSet> sets, List<ScheduleItem> items, string targetSetId, ref string activeId)
    {
        var target = sets.FirstOrDefault(s => s.Id == targetSetId);
        if (target == null) return null;
        if (activeId != target.Id)
            SyncActiveSetItems(sets, activeId, items);
        activeId = target.Id;
        ReplaceItems(items, target.Items);
        return target;
    }

    public static ScheduleSet AddSet(List<ScheduleSet> sets, string name)
    {
        var trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0) trimmed = L.T("Новый сет");
        var set = new ScheduleSet
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Name = trimmed,
            Items = [],
        };
        sets.Add(set);
        return set;
    }

    public static bool RenameSet(List<ScheduleSet> sets, string setId, string newName)
    {
        var trimmed = (newName ?? "").Trim();
        if (trimmed.Length == 0) return false;
        var set = sets.FirstOrDefault(s => s.Id == setId);
        if (set == null) return false;
        set.Name = trimmed;
        return true;
    }

    public static ScheduleSet? DuplicateSet(List<ScheduleSet> sets, string setId)
    {
        var src = sets.FirstOrDefault(s => s.Id == setId);
        if (src == null) return null;
        var copy = new ScheduleSet
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Name = L.F("{0} (копия)", string.IsNullOrWhiteSpace(src.Name) ? L.T("Сет") : src.Name.Trim()),
            Items = src.Items.Select(i => CloneItem(i, newId: true)).ToList(),
        };
        sets.Add(copy);
        return copy;
    }

    public static bool DeleteSet(List<ScheduleSet> sets, List<ScheduleItem> items, string setId, ref string activeId)
    {
        if (sets.Count <= 1) return false;
        int idx = sets.FindIndex(s => s.Id == setId);
        if (idx < 0) return false;
        sets.RemoveAt(idx);
        if (activeId == setId)
        {
            var next = sets[Math.Clamp(idx, 0, sets.Count - 1)];
            activeId = next.Id;
            ReplaceItems(items, next.Items);
        }
        return true;
    }

    private static void ReplaceItems(List<ScheduleItem> dest, List<ScheduleItem> source)
    {
        dest.Clear();
        dest.AddRange(source.Select(i => CloneItem(i)));
    }
}
