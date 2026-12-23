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
/// Pure scheduling helpers for classes/lessons: time parsing, active/next lookup,
/// weekday filtering, and pill/countdown formatting.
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

    public static bool AppliesToDay(ScheduleItem item, DayOfWeek day) =>
        item.DayOfWeek < 1 || item.DayOfWeek > 7 || item.DayOfWeek == IsoDayOfWeek(day);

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

    public static ScheduleStatus GetStatus(IReadOnlyList<ScheduleItem>? items, DateTime now)
    {
        if (items == null || items.Count == 0)
            return new ScheduleStatus(null, TimeSpan.Zero, 0, null, TimeSpan.Zero);

        var tod = now.TimeOfDay;
        ScheduleItem? current = null;
        TimeSpan currentEnd = TimeSpan.MaxValue;
        TimeSpan currentRemaining = TimeSpan.Zero;
        double currentProgress = 0;

        ScheduleItem? next = null;
        TimeSpan nextStart = TimeSpan.MaxValue;

        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.Title)) continue;
            if (!AppliesToDay(item, now.DayOfWeek)) continue;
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
        return items
            .OrderBy(i => AppliesToDay(i, today) ? 0 : 1)
            .ThenBy(i => i.DayOfWeek < 1 || i.DayOfWeek > 7 ? 0 : i.DayOfWeek)
            .ThenBy(i => ParseTime(i.StartTime) ?? TimeSpan.MaxValue)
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
}
