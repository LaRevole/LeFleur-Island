using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace DynamicIsland.Services;

public sealed record ActivityEventRow(
    long Id,
    string BucketId,
    long TsStart,
    int DurationSec,
    string App,
    string Title,
    bool IsAfk,
    long? CategoryId,
    string? ExtraJson = null);

public sealed record ActivitySummary(
    long ActiveSec,
    long AfkSec,
    long ProductiveSec,
    long NeutralSec,
    long DistractingSec,
    long LongestSessionSec)
{
    public double ProductivityPercent =>
        ActiveSec > 0 ? Math.Round(ProductiveSec * 100.0 / ActiveSec, 1) : 0;
}

public sealed record AppUsageItem(string App, long Seconds, long? CategoryId, string CategoryName, string ColorHex);
public sealed record TitleUsageItem(string Title, string? Domain, long Seconds);
public sealed record CategoryUsageItem(long? CategoryId, string Name, string ColorHex, int IsProductive, long Seconds);
public sealed record TimelineSegment(long TsStart, int DurationSec, string App, string Title, bool IsAfk, string ColorHex, string CategoryName);
public sealed record DayTrendItem(DateOnly Date, long ActiveSec, long AfkSec, long ProductiveSec);

public sealed record ActivitySnapshot(
    ActivitySummary Summary,
    List<AppUsageItem> TopApps,
    List<CategoryUsageItem> Categories,
    List<TimelineSegment> Timeline,
    List<DayTrendItem> Trend);

/// <summary>
/// Lightweight SQLite store for App Pulse (full ActivityWatch-compatible replacement).
/// Uses WAL mode, NORMAL synchronous, in-memory temp store, cached categories, incremental
/// rollup upserts, and pre-aggregated daily rollups for instant week/month/year queries.
/// </summary>
public sealed class ActivityDb : IDisposable
{
    public const string WindowBucketId = "lfi-watcher-window";
    public const string AfkBucketId = "lfi-watcher-afk";
    public const string WebBucketId = "lfi-watcher-web";

    private readonly object _lock = new();
    private readonly SqliteConnection _conn;
    private List<ActivityCategory>? _categoriesCache;
    private Dictionary<long, ActivityCategory>? _categoriesByIdCache;
    private bool _disposed;

    public string DbPath { get; }

    public ActivityDb(string? dbPath = null)
    {
        DbPath = dbPath ?? DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(DbPath)!);
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = DbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();
        _conn = new SqliteConnection(cs);
        _conn.Open();
        InitSchema();
    }

    public static string DefaultPath =>
        Path.Combine(Path.GetDirectoryName(Settings.FilePath)!, "activity.db");

    private void InitSchema()
    {
        lock (_lock)
        {
            Exec("""
                PRAGMA journal_mode = WAL;
                PRAGMA synchronous = NORMAL;
                PRAGMA temp_store = MEMORY;
                PRAGMA cache_size = -8000;
                PRAGMA foreign_keys = ON;

                CREATE TABLE IF NOT EXISTS buckets (
                    id TEXT PRIMARY KEY,
                    type TEXT NOT NULL,
                    client TEXT NOT NULL,
                    hostname TEXT NOT NULL,
                    created_at INTEGER NOT NULL
                );

                CREATE TABLE IF NOT EXISTS categories (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    name TEXT NOT NULL UNIQUE,
                    parent_id INTEGER NULL REFERENCES categories(id) ON DELETE SET NULL,
                    color_hex TEXT NOT NULL,
                    rule_regex TEXT NOT NULL DEFAULT '',
                    match_field TEXT NOT NULL DEFAULT 'both',
                    is_productive INTEGER NOT NULL DEFAULT 0
                );

                CREATE TABLE IF NOT EXISTS events (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    bucket_id TEXT NOT NULL,
                    ts_start INTEGER NOT NULL,
                    duration_sec INTEGER NOT NULL,
                    app TEXT NOT NULL DEFAULT '',
                    title TEXT NOT NULL DEFAULT '',
                    is_afk INTEGER NOT NULL DEFAULT 0,
                    category_id INTEGER NULL,
                    extra_json TEXT NULL
                );

                CREATE INDEX IF NOT EXISTS idx_events_bucket_ts ON events(bucket_id, ts_start);
                CREATE INDEX IF NOT EXISTS idx_events_ts_app ON events(ts_start, app);

                CREATE TABLE IF NOT EXISTS daily_rollups (
                    date TEXT NOT NULL,
                    app TEXT NOT NULL,
                    category_id INTEGER NOT NULL DEFAULT 0,
                    total_sec INTEGER NOT NULL DEFAULT 0,
                    active_sec INTEGER NOT NULL DEFAULT 0,
                    afk_sec INTEGER NOT NULL DEFAULT 0,
                    PRIMARY KEY (date, app, category_id)
                );

                CREATE INDEX IF NOT EXISTS idx_rollups_date ON daily_rollups(date);
                """);

            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            string host = Environment.MachineName;
            using (var cmd = _conn.CreateCommand())
            {
                cmd.CommandText = """
                    INSERT OR IGNORE INTO buckets (id, type, client, hostname, created_at) VALUES
                    ($w, 'currentwindow', 'lfi-app-pulse', $h, $t),
                    ($a, 'afkstatus', 'lfi-app-pulse', $h, $t),
                    ($b, 'web.tab.current', 'lfi-app-pulse', $h, $t);
                    """;
                cmd.Parameters.AddWithValue("$w", WindowBucketId);
                cmd.Parameters.AddWithValue("$a", AfkBucketId);
                cmd.Parameters.AddWithValue("$b", WebBucketId);
                cmd.Parameters.AddWithValue("$h", host);
                cmd.Parameters.AddWithValue("$t", now);
                cmd.ExecuteNonQuery();
            }

            if (ScalarLong("SELECT COUNT(*) FROM categories;") == 0)
            {
                foreach (var c in ActivityCategories.Defaults())
                    UpsertCategoryInternal(c);
            }
            else
            {
                DeduplicateCategoriesCaseInsensitiveInternal();
            }
            InvalidateCategoriesLocked();
        }
    }

    private void InvalidateCategoriesLocked()
    {
        _categoriesCache = null;
        _categoriesByIdCache = null;
    }

    private List<ActivityCategory> GetCategoriesLocked()
    {
        if (_categoriesCache != null) return _categoriesCache;
        var list = new List<ActivityCategory>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, parent_id, color_hex, rule_regex, match_field, is_productive FROM categories;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new ActivityCategory
            {
                Id = r.GetInt64(0),
                Name = r.GetString(1),
                ParentId = r.IsDBNull(2) ? null : r.GetInt64(2),
                ColorHex = r.GetString(3),
                RuleRegex = r.GetString(4),
                MatchField = r.GetString(5),
                IsProductive = r.GetInt32(6),
            });
        }
        list.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
        _categoriesCache = list;
        _categoriesByIdCache = list.ToDictionary(c => c.Id);
        return list;
    }

    private Dictionary<long, ActivityCategory> GetCategoriesByIdLocked()
    {
        if (_categoriesByIdCache != null) return _categoriesByIdCache;
        _ = GetCategoriesLocked();
        return _categoriesByIdCache!;
    }

    /// <summary>Merges any legacy categories that differ only by letter case (ASCII or Cyrillic).</summary>
    private void DeduplicateCategoriesCaseInsensitiveInternal()
    {
        InvalidateCategoriesLocked();
        var all = GetCategoriesLocked();
        var canonicalByKey = new Dictionary<string, ActivityCategory>(StringComparer.OrdinalIgnoreCase);
        var merges = new List<(long DupId, long KeepId)>();

        foreach (var cat in all)
        {
            string key = cat.Name.Trim();
            if (canonicalByKey.TryGetValue(key, out var existing))
            {
                merges.Add((cat.Id, existing.Id));
            }
            else
            {
                canonicalByKey[key] = cat;
            }
        }

        if (merges.Count == 0) return;

        using var tx = _conn.BeginTransaction();
        using (var upd = _conn.CreateCommand())
        {
            upd.Transaction = tx;
            upd.CommandText = "UPDATE events SET category_id = $keep WHERE category_id = $dup;";
            var pk = upd.Parameters.Add("$keep", SqliteType.Integer);
            var pd = upd.Parameters.Add("$dup", SqliteType.Integer);
            foreach (var (dupId, keepId) in merges)
            {
                pk.Value = keepId;
                pd.Value = dupId;
                upd.ExecuteNonQuery();
            }
        }
        using (var del = _conn.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM categories WHERE id = $dup;";
            var pd = del.Parameters.Add("$dup", SqliteType.Integer);
            foreach (var (dupId, _) in merges)
            {
                pd.Value = dupId;
                del.ExecuteNonQuery();
            }
        }
        RebuildRollupsInternal(tx);
        tx.Commit();
        InvalidateCategoriesLocked();
    }

    private void Exec(string sql)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private long ScalarLong(string sql)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        var res = cmd.ExecuteScalar();
        return res is long l ? l : Convert.ToInt64(res ?? 0);
    }

    // ------------------------------------------------------------------ categories

    public List<ActivityCategory> GetCategories()
    {
        lock (_lock) return GetCategoriesLocked().ToList();
    }

    public long UpsertCategory(ActivityCategory cat)
    {
        lock (_lock) return UpsertCategoryInternal(cat);
    }

    public void UpdateCategory(ActivityCategory cat)
    {
        lock (_lock)
        {
            string name = cat.Name.Trim();
            string regex = cat.RuleRegex ?? "";
            if (!ActivityCategories.IsValidRegex(regex, out var rxErr))
                throw new ArgumentException(L.F("Ошибка в regex: {0}", rxErr ?? ""));
            var clash = GetCategoriesLocked().FirstOrDefault(c => c.Id != cat.Id && string.Equals(c.Name.Trim(), name, StringComparison.OrdinalIgnoreCase));
            if (clash != null)
                throw new InvalidOperationException(L.F("Категория «{0}» уже существует", clash.Name));

            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                UPDATE categories SET
                    name = $name,
                    parent_id = $pid,
                    color_hex = $color,
                    rule_regex = $regex,
                    match_field = $field,
                    is_productive = $prod
                WHERE id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", cat.Id);
            cmd.Parameters.AddWithValue("$name", name);
            cmd.Parameters.AddWithValue("$pid", (object?)cat.ParentId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$color", string.IsNullOrWhiteSpace(cat.ColorHex) ? "#8E8E93" : cat.ColorHex.Trim());
            cmd.Parameters.AddWithValue("$regex", cat.RuleRegex ?? "");
            cmd.Parameters.AddWithValue("$field", string.IsNullOrWhiteSpace(cat.MatchField) ? "both" : cat.MatchField);
            cmd.Parameters.AddWithValue("$prod", Math.Clamp(cat.IsProductive, -1, 1));
            cmd.ExecuteNonQuery();
            InvalidateCategoriesLocked();
        }
    }

    private long UpsertCategoryInternal(ActivityCategory cat)
    {
        string name = cat.Name.Trim();
        string regex = cat.RuleRegex ?? "";
        if (!ActivityCategories.IsValidRegex(regex, out var rxErr))
            throw new ArgumentException(L.F("Ошибка в regex: {0}", rxErr ?? ""));
        var existing = GetCategoriesLocked().FirstOrDefault(c => string.Equals(c.Name.Trim(), name, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            using var upd = _conn.CreateCommand();
            upd.CommandText = """
                UPDATE categories SET
                    parent_id = $pid,
                    color_hex = $color,
                    rule_regex = $regex,
                    match_field = $field,
                    is_productive = $prod
                WHERE id = $id;
                """;
            upd.Parameters.AddWithValue("$id", existing.Id);
            upd.Parameters.AddWithValue("$pid", (object?)cat.ParentId ?? DBNull.Value);
            upd.Parameters.AddWithValue("$color", string.IsNullOrWhiteSpace(cat.ColorHex) ? "#8E8E93" : cat.ColorHex.Trim());
            upd.Parameters.AddWithValue("$regex", cat.RuleRegex ?? "");
            upd.Parameters.AddWithValue("$field", string.IsNullOrWhiteSpace(cat.MatchField) ? "both" : cat.MatchField);
            upd.Parameters.AddWithValue("$prod", Math.Clamp(cat.IsProductive, -1, 1));
            upd.ExecuteNonQuery();
            InvalidateCategoriesLocked();
            return existing.Id;
        }

        using var cmd = _conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO categories (name, parent_id, color_hex, rule_regex, match_field, is_productive)
            VALUES ($name, $pid, $color, $regex, $field, $prod);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$name", name);
        cmd.Parameters.AddWithValue("$pid", (object?)cat.ParentId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$color", string.IsNullOrWhiteSpace(cat.ColorHex) ? "#8E8E93" : cat.ColorHex.Trim());
        cmd.Parameters.AddWithValue("$regex", cat.RuleRegex ?? "");
        cmd.Parameters.AddWithValue("$field", string.IsNullOrWhiteSpace(cat.MatchField) ? "both" : cat.MatchField);
        cmd.Parameters.AddWithValue("$prod", Math.Clamp(cat.IsProductive, -1, 1));
        long id = Convert.ToInt64(cmd.ExecuteScalar());
        InvalidateCategoriesLocked();
        return id;
    }

    public void DeleteCategory(long id)
    {
        lock (_lock)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "DELETE FROM categories WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
            InvalidateCategoriesLocked();
        }
    }

    public void RecategorizeAll()
    {
        lock (_lock)
        {
            var cats = GetCategories();
            using var tx = _conn.BeginTransaction();
            var updates = new List<(long Id, long? CatId)>();
            using (var sel = _conn.CreateCommand())
            {
                sel.Transaction = tx;
                sel.CommandText = "SELECT id, app, title FROM events WHERE bucket_id = $b;";
                sel.Parameters.AddWithValue("$b", WindowBucketId);
                using var r = sel.ExecuteReader();
                while (r.Read())
                {
                    var match = ActivityCategories.MatchCategory(cats, r.GetString(1), r.GetString(2));
                    updates.Add((r.GetInt64(0), match?.Id));
                }
            }
            using (var upd = _conn.CreateCommand())
            {
                upd.Transaction = tx;
                upd.CommandText = "UPDATE events SET category_id = $c WHERE id = $id;";
                var pc = upd.Parameters.Add("$c", SqliteType.Integer);
                var pid = upd.Parameters.Add("$id", SqliteType.Integer);
                foreach (var (id, catId) in updates)
                {
                    pc.Value = (object?)catId ?? DBNull.Value;
                    pid.Value = id;
                    upd.ExecuteNonQuery();
                }
            }
            RebuildRollupsInternal(tx);
            tx.Commit();
        }
    }

    // ------------------------------------------------------------------ writing & rollups

    public void FlushEvents(IReadOnlyList<ActivityEventRow> batch)
    {
        if (batch.Count == 0) return;
        lock (_lock)
        {
            if (_disposed) return;
            var cats = GetCategoriesLocked();
            var matchCache = new Dictionary<(string App, string Title), long?>();
            var rollupDelta = new Dictionary<(string Date, string App, long CatId), (long Total, long Active, long Afk)>();

            using var tx = _conn.BeginTransaction();
            using var ins = _conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = """
                INSERT INTO events (bucket_id, ts_start, duration_sec, app, title, is_afk, category_id, extra_json)
                VALUES ($b, $ts, $dur, $app, $title, $afk, $cat, $extra);
                """;
            var pb = ins.Parameters.Add("$b", SqliteType.Text);
            var pts = ins.Parameters.Add("$ts", SqliteType.Integer);
            var pdur = ins.Parameters.Add("$dur", SqliteType.Integer);
            var papp = ins.Parameters.Add("$app", SqliteType.Text);
            var ptitle = ins.Parameters.Add("$title", SqliteType.Text);
            var pafk = ins.Parameters.Add("$afk", SqliteType.Integer);
            var pcat = ins.Parameters.Add("$cat", SqliteType.Integer);
            var pextra = ins.Parameters.Add("$extra", SqliteType.Text);

            foreach (var ev in batch)
            {
                if (ev.DurationSec <= 0) continue;
                string app = ev.App ?? "";
                string title = ev.Title ?? "";
                var catId = ev.CategoryId;
                if (catId == null && ev.BucketId == WindowBucketId)
                {
                    var mk = (app, title);
                    if (!matchCache.TryGetValue(mk, out catId))
                    {
                        catId = ActivityCategories.MatchCategory(cats, app, title)?.Id;
                        matchCache[mk] = catId;
                    }
                }

                pb.Value = ev.BucketId;
                pts.Value = ev.TsStart;
                pdur.Value = ev.DurationSec;
                papp.Value = app;
                ptitle.Value = title;
                pafk.Value = ev.IsAfk ? 1 : 0;
                pcat.Value = (object?)catId ?? DBNull.Value;
                pextra.Value = (object?)ev.ExtraJson ?? DBNull.Value;
                ins.ExecuteNonQuery();

                if (ev.BucketId == WindowBucketId)
                {
                    // Incremental O(batch) rollup accumulation clipped to local day boundaries.
                    long evStart = ev.TsStart;
                    long evEnd = ev.TsStart + ev.DurationSec;
                    var dStart = DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(evStart).LocalDateTime);
                    var dEnd = DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(Math.Max(evStart, evEnd - 1)).LocalDateTime);
                    long cid = catId ?? 0;

                    for (var d = dStart; d <= dEnd; d = d.AddDays(1))
                    {
                        var (dayStart, dayEnd) = LocalDayBounds(d);
                        long clipped = Math.Min(evEnd, dayEnd) - Math.Max(evStart, dayStart);
                        if (clipped <= 0) continue;
                        var key = (d.ToString("yyyy-MM-dd"), app, cid);
                        rollupDelta.TryGetValue(key, out var cur);
                        rollupDelta[key] = (
                            cur.Total + clipped,
                            cur.Active + (ev.IsAfk ? 0 : clipped),
                            cur.Afk + (ev.IsAfk ? clipped : 0));
                    }
                }
            }

            if (rollupDelta.Count > 0)
            {
                using var up = _conn.CreateCommand();
                up.Transaction = tx;
                up.CommandText = """
                    INSERT INTO daily_rollups (date, app, category_id, total_sec, active_sec, afk_sec)
                    VALUES ($d, $app, $cat, $tot, $act, $afk)
                    ON CONFLICT(date, app, category_id) DO UPDATE SET
                        total_sec = total_sec + excluded.total_sec,
                        active_sec = active_sec + excluded.active_sec,
                        afk_sec = afk_sec + excluded.afk_sec;
                    """;
                var rd = up.Parameters.Add("$d", SqliteType.Text);
                var ra = up.Parameters.Add("$app", SqliteType.Text);
                var rc = up.Parameters.Add("$cat", SqliteType.Integer);
                var rt = up.Parameters.Add("$tot", SqliteType.Integer);
                var rac = up.Parameters.Add("$act", SqliteType.Integer);
                var raf = up.Parameters.Add("$afk", SqliteType.Integer);
                foreach (var ((dateKey, app, cid), (tot, act, afk)) in rollupDelta)
                {
                    rd.Value = dateKey;
                    ra.Value = app;
                    rc.Value = cid;
                    rt.Value = tot;
                    rac.Value = act;
                    raf.Value = afk;
                    up.ExecuteNonQuery();
                }
            }

            tx.Commit();
        }
    }

    private static string LocalDateKey(long unixSeconds) =>
        DateTimeOffset.FromUnixTimeSeconds(unixSeconds).LocalDateTime.ToString("yyyy-MM-dd");

    private static (long StartUnix, long EndUnix) LocalDayBounds(DateOnly date)
    {
        var startLocal = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeZoneInfo.Local.GetUtcOffset(date.ToDateTime(TimeOnly.MinValue)));
        var endLocal = startLocal.AddDays(1);
        return (startLocal.ToUnixTimeSeconds(), endLocal.ToUnixTimeSeconds());
    }

    private void RebuildRollupsInternal(SqliteTransaction tx)
    {
        using var del = _conn.CreateCommand();
        del.Transaction = tx;
        del.CommandText = "DELETE FROM daily_rollups;";
        del.ExecuteNonQuery();

        var dates = new HashSet<string>(StringComparer.Ordinal);
        using (var sel = _conn.CreateCommand())
        {
            sel.Transaction = tx;
            sel.CommandText = "SELECT ts_start, duration_sec FROM events WHERE bucket_id = $b;";
            sel.Parameters.AddWithValue("$b", WindowBucketId);
            using var r = sel.ExecuteReader();
            while (r.Read())
            {
                dates.Add(LocalDateKey(r.GetInt64(0)));
                dates.Add(LocalDateKey(r.GetInt64(0) + r.GetInt32(1)));
            }
        }
        foreach (var d in dates)
            RebuildRollupForDateInternal(tx, d);
    }

    private void RebuildRollupForDateInternal(SqliteTransaction tx, string dateKey)
    {
        if (!DateOnly.TryParse(dateKey, out var date)) return;
        var (startUnix, endUnix) = LocalDayBounds(date);

        using (var del = _conn.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM daily_rollups WHERE date = $d;";
            del.Parameters.AddWithValue("$d", dateKey);
            del.ExecuteNonQuery();
        }

        var agg = new Dictionary<(string App, long CatId), (long Total, long Active, long Afk)>();
        using (var sel = _conn.CreateCommand())
        {
            sel.Transaction = tx;
            sel.CommandText = """
                SELECT ts_start, duration_sec, app, is_afk, COALESCE(category_id, 0)
                FROM events
                WHERE bucket_id = $b AND ts_start < $end AND (ts_start + duration_sec) > $start;
                """;
            sel.Parameters.AddWithValue("$b", WindowBucketId);
            sel.Parameters.AddWithValue("$start", startUnix);
            sel.Parameters.AddWithValue("$end", endUnix);
            using var r = sel.ExecuteReader();
            while (r.Read())
            {
                long ts = r.GetInt64(0);
                long dur = r.GetInt32(1);
                long clipped = Math.Min(ts + dur, endUnix) - Math.Max(ts, startUnix);
                if (clipped <= 0) continue;
                var app = r.GetString(2);
                bool afk = r.GetInt32(3) != 0;
                long catId = r.GetInt64(4);
                var key = (app, catId);
                agg.TryGetValue(key, out var cur);
                agg[key] = (cur.Total + clipped, cur.Active + (afk ? 0 : clipped), cur.Afk + (afk ? clipped : 0));
            }
        }

        if (agg.Count == 0) return;
        using var ins = _conn.CreateCommand();
        ins.Transaction = tx;
        ins.CommandText = """
            INSERT INTO daily_rollups (date, app, category_id, total_sec, active_sec, afk_sec)
            VALUES ($d, $app, $cat, $tot, $act, $afk);
            """;
        var pd = ins.Parameters.Add("$d", SqliteType.Text);
        var pa = ins.Parameters.Add("$app", SqliteType.Text);
        var pc = ins.Parameters.Add("$cat", SqliteType.Integer);
        var pt = ins.Parameters.Add("$tot", SqliteType.Integer);
        var pac = ins.Parameters.Add("$act", SqliteType.Integer);
        var paf = ins.Parameters.Add("$afk", SqliteType.Integer);
        pd.Value = dateKey;
        foreach (var ((app, catId), (tot, act, afk)) in agg)
        {
            pa.Value = app;
            pc.Value = catId;
            pt.Value = tot;
            pac.Value = act;
            paf.Value = afk;
            ins.ExecuteNonQuery();
        }
    }

    // ------------------------------------------------------------------ analytics queries

    /// <summary>Loads summary, top apps, category breakdown, timeline and daily bars in a single lock acquisition.</summary>
    public ActivitySnapshot GetSnapshot(DateOnly from, DateOnly to, DateOnly timelineDate, DateOnly trendFrom, DateOnly trendTo, int topAppsLimit = 20)
    {
        lock (_lock)
        {
            var summary = GetSummaryInternal(from, to);
            var topApps = GetTopAppsInternal(from, to, topAppsLimit);
            var categories = GetCategoryBreakdownInternal(from, to);
            var timeline = GetTimelineInternal(timelineDate);
            var trend = GetDailyTrendInternal(trendFrom, trendTo);
            return new ActivitySnapshot(summary, topApps, categories, timeline, trend);
        }
    }

    public ActivitySummary GetSummary(DateOnly from, DateOnly to)
    {
        lock (_lock) return GetSummaryInternal(from, to);
    }

    private ActivitySummary GetSummaryInternal(DateOnly from, DateOnly to)
    {
        var cats = GetCategoriesByIdLocked();
        long active = 0, afk = 0, prod = 0, neutral = 0, distract = 0;

        using (var cmd = _conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT category_id, SUM(active_sec), SUM(afk_sec)
                FROM daily_rollups
                WHERE date >= $f AND date <= $t
                GROUP BY category_id;
                """;
            cmd.Parameters.AddWithValue("$f", from.ToString("yyyy-MM-dd"));
            cmd.Parameters.AddWithValue("$t", to.ToString("yyyy-MM-dd"));
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                long catId = r.GetInt64(0);
                long act = r.GetInt64(1);
                long af = r.GetInt64(2);
                active += act;
                afk += af;
                int score = cats.TryGetValue(catId, out var c) ? c.IsProductive : 0;
                if (score > 0) prod += act;
                else if (score < 0) distract += act;
                else neutral += act;
            }
        }

        long longest = ComputeLongestSessionInternal(from, to);
        return new ActivitySummary(active, afk, prod, neutral, distract, longest);
    }

    private long ComputeLongestSessionInternal(DateOnly from, DateOnly to)
    {
        var (startUnix, _) = LocalDayBounds(from);
        var (_, endUnix) = LocalDayBounds(to);
        long longest = 0, current = 0, lastEnd = -1;
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = """
            SELECT ts_start, duration_sec FROM events
            WHERE bucket_id = $b AND is_afk = 0 AND ts_start < $end AND (ts_start + duration_sec) > $start
            ORDER BY ts_start;
            """;
        cmd.Parameters.AddWithValue("$b", WindowBucketId);
        cmd.Parameters.AddWithValue("$start", startUnix);
        cmd.Parameters.AddWithValue("$end", endUnix);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            long s = Math.Max(r.GetInt64(0), startUnix);
            long e = Math.Min(r.GetInt64(0) + r.GetInt32(1), endUnix);
            if (e <= s) continue;
            if (lastEnd >= 0 && s - lastEnd <= 30)
                current += e - Math.Max(s, lastEnd);
            else
                current = e - s;
            lastEnd = Math.Max(lastEnd, e);
            if (current > longest) longest = current;
        }
        return longest;
    }

    public List<AppUsageItem> GetTopApps(DateOnly from, DateOnly to, int limit = 25)
    {
        lock (_lock) return GetTopAppsInternal(from, to, limit);
    }

    private List<AppUsageItem> GetTopAppsInternal(DateOnly from, DateOnly to, int limit)
    {
        var cats = GetCategoriesByIdLocked();
        var byApp = new Dictionary<string, (long TotalSec, long BestCatId, long BestCatSec)>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = _conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT app, category_id, SUM(active_sec) AS sec
                FROM daily_rollups
                WHERE date >= $f AND date <= $t AND active_sec > 0
                GROUP BY app, category_id;
                """;
            cmd.Parameters.AddWithValue("$f", from.ToString("yyyy-MM-dd"));
            cmd.Parameters.AddWithValue("$t", to.ToString("yyyy-MM-dd"));
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                string app = r.GetString(0);
                long catId = r.GetInt64(1);
                long sec = r.GetInt64(2);
                byApp.TryGetValue(app, out var cur);
                long total = cur.TotalSec + sec;
                long bestCat = cur.BestCatId;
                long bestSec = cur.BestCatSec;
                // Prefer any categorized bucket over 0, or the category with more seconds.
                if (bestCat == 0 && catId != 0)
                {
                    bestCat = catId;
                    bestSec = sec;
                }
                else if (catId != 0 && (bestCat == 0 || sec > bestSec))
                {
                    bestCat = catId;
                    bestSec = sec;
                }
                byApp[app] = (total, bestCat, bestSec);
            }
        }

        return byApp
            .OrderByDescending(kv => kv.Value.TotalSec)
            .Take(Math.Clamp(limit, 1, 200))
            .Select(kv =>
            {
                var cat = cats.GetValueOrDefault(kv.Value.BestCatId);
                return new AppUsageItem(
                    kv.Key,
                    kv.Value.TotalSec,
                    cat?.Id,
                    cat?.Name ?? L.T("Прочее"),
                    cat?.ColorHex ?? "#8E8E93");
            })
            .ToList();
    }

    public List<TitleUsageItem> GetTopTitlesForApp(DateOnly from, DateOnly to, string app, int limit = 15)
    {
        lock (_lock)
        {
            var (startUnix, _) = LocalDayBounds(from);
            var (_, endUnix) = LocalDayBounds(to);
            var agg = new Dictionary<string, (string? Domain, long Sec)>(StringComparer.OrdinalIgnoreCase);
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                SELECT ts_start, duration_sec, title, extra_json
                FROM events
                WHERE bucket_id = $b AND app = $app AND is_afk = 0
                  AND ts_start < $end AND (ts_start + duration_sec) > $start;
                """;
            cmd.Parameters.AddWithValue("$b", WindowBucketId);
            cmd.Parameters.AddWithValue("$app", app);
            cmd.Parameters.AddWithValue("$start", startUnix);
            cmd.Parameters.AddWithValue("$end", endUnix);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                long ts = r.GetInt64(0);
                long dur = r.GetInt32(1);
                long clipped = Math.Min(ts + dur, endUnix) - Math.Max(ts, startUnix);
                if (clipped <= 0) continue;
                var title = r.GetString(2);
                string? domain = null;
                if (!r.IsDBNull(3))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(r.GetString(3));
                        if (doc.RootElement.TryGetProperty("domain", out var dv)) domain = dv.GetString();
                    }
                    catch { }
                }
                if (string.IsNullOrWhiteSpace(title)) title = L.T("(без заголовка)");
                agg.TryGetValue(title, out var cur);
                agg[title] = (cur.Domain ?? domain, cur.Sec + clipped);
            }
            return agg
                .OrderByDescending(kv => kv.Value.Sec)
                .Take(limit)
                .Select(kv => new TitleUsageItem(kv.Key, kv.Value.Domain, kv.Value.Sec))
                .ToList();
        }
    }

    public List<CategoryUsageItem> GetCategoryBreakdown(DateOnly from, DateOnly to)
    {
        lock (_lock) return GetCategoryBreakdownInternal(from, to);
    }

    private List<CategoryUsageItem> GetCategoryBreakdownInternal(DateOnly from, DateOnly to)
    {
        var cats = GetCategoriesByIdLocked();
        var list = new List<CategoryUsageItem>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = """
            SELECT category_id, SUM(active_sec) AS sec
            FROM daily_rollups
            WHERE date >= $f AND date <= $t AND active_sec > 0
            GROUP BY category_id
            ORDER BY sec DESC;
            """;
        cmd.Parameters.AddWithValue("$f", from.ToString("yyyy-MM-dd"));
        cmd.Parameters.AddWithValue("$t", to.ToString("yyyy-MM-dd"));
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            long catId = r.GetInt64(0);
            var cat = cats.GetValueOrDefault(catId);
            list.Add(new CategoryUsageItem(
                cat?.Id,
                cat?.Name ?? L.T("Прочее"),
                cat?.ColorHex ?? "#8E8E93",
                cat?.IsProductive ?? 0,
                r.GetInt64(1)));
        }
        return list;
    }

    public List<TimelineSegment> GetTimeline(DateOnly date)
    {
        lock (_lock) return GetTimelineInternal(date);
    }

    private List<TimelineSegment> GetTimelineInternal(DateOnly date)
    {
        var cats = GetCategoriesByIdLocked();
        var (startUnix, endUnix) = LocalDayBounds(date);
        var list = new List<TimelineSegment>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = """
            SELECT ts_start, duration_sec, app, title, is_afk, COALESCE(category_id, 0)
            FROM events
            WHERE bucket_id = $b AND ts_start < $end AND (ts_start + duration_sec) > $start
            ORDER BY ts_start;
            """;
        cmd.Parameters.AddWithValue("$b", WindowBucketId);
        cmd.Parameters.AddWithValue("$start", startUnix);
        cmd.Parameters.AddWithValue("$end", endUnix);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            long ts = r.GetInt64(0);
            long dur = r.GetInt32(1);
            long s = Math.Max(ts, startUnix);
            long e = Math.Min(ts + dur, endUnix);
            if (e <= s) continue;
            bool afk = r.GetInt32(4) != 0;
            long catId = r.GetInt64(5);
            var cat = cats.GetValueOrDefault(catId);
            string app = r.GetString(2);
            string title = r.GetString(3);
            string colorHex = afk ? "#3A3A3C" : (cat?.ColorHex ?? "#8E8E93");
            string catName = afk ? "AFK" : (cat?.Name ?? L.T("Прочее"));

            // Coalesce adjacent same-app/same-category segments so WPF renders far fewer Borders.
            if (list.Count > 0)
            {
                var prev = list[^1];
                if (prev.IsAfk == afk
                    && string.Equals(prev.App, app, StringComparison.OrdinalIgnoreCase)
                    && prev.ColorHex == colorHex
                    && s - (prev.TsStart + prev.DurationSec) <= 60)
                {
                    int mergedDur = (int)(Math.Max(prev.TsStart + prev.DurationSec, e) - prev.TsStart);
                    list[^1] = prev with { DurationSec = mergedDur };
                    continue;
                }
            }
            list.Add(new TimelineSegment(s, (int)(e - s), app, title, afk, colorHex, catName));
        }
        return list;
    }

    public List<DayTrendItem> GetDailyTrend(DateOnly from, DateOnly to)
    {
        lock (_lock) return GetDailyTrendInternal(from, to);
    }

    private List<DayTrendItem> GetDailyTrendInternal(DateOnly from, DateOnly to)
    {
        var cats = GetCategoriesByIdLocked();
        var map = new Dictionary<string, (long Act, long Afk, long Prod)>(StringComparer.Ordinal);
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = """
            SELECT date, category_id, SUM(active_sec), SUM(afk_sec)
            FROM daily_rollups
            WHERE date >= $f AND date <= $t
            GROUP BY date, category_id;
            """;
        cmd.Parameters.AddWithValue("$f", from.ToString("yyyy-MM-dd"));
        cmd.Parameters.AddWithValue("$t", to.ToString("yyyy-MM-dd"));
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var d = r.GetString(0);
            long catId = r.GetInt64(1);
            long act = r.GetInt64(2);
            long afk = r.GetInt64(3);
            long prod = cats.TryGetValue(catId, out var c) && c.IsProductive > 0 ? act : 0;
            map.TryGetValue(d, out var cur);
            map[d] = (cur.Act + act, cur.Afk + afk, cur.Prod + prod);
        }

        var list = new List<DayTrendItem>();
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            map.TryGetValue(d.ToString("yyyy-MM-dd"), out var v);
            list.Add(new DayTrendItem(d, v.Act, v.Afk, v.Prod));
        }
        return list;
    }

    // ------------------------------------------------------------------ retention & clear

    public int PruneRawEvents(int keepDays)
    {
        if (keepDays <= 0) return 0;
        lock (_lock)
        {
            long cutoff = DateTimeOffset.UtcNow.AddDays(-keepDays).ToUnixTimeSeconds();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "DELETE FROM events WHERE ts_start + duration_sec < $c;";
            cmd.Parameters.AddWithValue("$c", cutoff);
            return cmd.ExecuteNonQuery();
        }
    }

    public void ClearAll()
    {
        lock (_lock)
        {
            using var tx = _conn.BeginTransaction();
            Exec("DELETE FROM events;");
            Exec("DELETE FROM daily_rollups;");
            tx.Commit();
        }
    }

    public void ClearRange(DateOnly from, DateOnly to)
    {
        lock (_lock)
        {
            var (startUnix, _) = LocalDayBounds(from);
            var (_, endUnix) = LocalDayBounds(to);
            using var tx = _conn.BeginTransaction();
            using (var cmd = _conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "DELETE FROM events WHERE ts_start >= $s AND ts_start < $e;";
                cmd.Parameters.AddWithValue("$s", startUnix);
                cmd.Parameters.AddWithValue("$e", endUnix);
                cmd.ExecuteNonQuery();
            }
            using (var cmd = _conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "DELETE FROM daily_rollups WHERE date >= $f AND date <= $t;";
                cmd.Parameters.AddWithValue("$f", from.ToString("yyyy-MM-dd"));
                cmd.Parameters.AddWithValue("$t", to.ToString("yyyy-MM-dd"));
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    // ------------------------------------------------------------------ ActivityWatch import / export

    public string ExportActivityWatchJson(DateOnly? from = null, DateOnly? to = null)
    {
        lock (_lock)
        {
            long? startUnix = from.HasValue ? LocalDayBounds(from.Value).StartUnix : null;
            long? endUnix = to.HasValue ? LocalDayBounds(to.Value).EndUnix : null;
            var windowEvents = new List<object>();
            var afkEvents = new List<object>();

            using (var cmd = _conn.CreateCommand())
            {
                var sb = new StringBuilder("SELECT bucket_id, ts_start, duration_sec, app, title, is_afk, extra_json FROM events WHERE 1=1");
                if (startUnix.HasValue) sb.Append(" AND ts_start >= $s");
                if (endUnix.HasValue) sb.Append(" AND ts_start < $e");
                sb.Append(" ORDER BY ts_start;");
                cmd.CommandText = sb.ToString();
                if (startUnix.HasValue) cmd.Parameters.AddWithValue("$s", startUnix.Value);
                if (endUnix.HasValue) cmd.Parameters.AddWithValue("$e", endUnix.Value);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    string bucket = r.GetString(0);
                    string iso = DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(1)).ToString("o");
                    double dur = r.GetInt32(2);
                    if (bucket == AfkBucketId)
                    {
                        afkEvents.Add(new
                        {
                            timestamp = iso,
                            duration = dur,
                            data = new { status = r.GetInt32(5) != 0 ? "afk" : "not-afk" },
                        });
                    }
                    else
                    {
                        var data = new Dictionary<string, object?>
                        {
                            ["app"] = r.GetString(3),
                            ["title"] = r.GetString(4),
                        };
                        if (!r.IsDBNull(6))
                        {
                            try
                            {
                                var extra = JsonSerializer.Deserialize<Dictionary<string, object?>>(r.GetString(6));
                                if (extra != null)
                                    foreach (var kv in extra) data[kv.Key] = kv.Value;
                            }
                            catch { }
                        }
                        windowEvents.Add(new { timestamp = iso, duration = dur, data });
                    }
                }
            }

            var host = Environment.MachineName;
            var payload = new
            {
                buckets = new Dictionary<string, object>
                {
                    [WindowBucketId] = new { id = WindowBucketId, type = "currentwindow", client = "lfi-app-pulse", hostname = host, events = windowEvents },
                    [AfkBucketId] = new { id = AfkBucketId, type = "afkstatus", client = "lfi-app-pulse", hostname = host, events = afkEvents },
                },
            };
            return JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
        }
    }

    public int ImportActivityWatchJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return 0;
        var batch = new List<ActivityEventRow>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("buckets", out var buckets) || buckets.ValueKind != JsonValueKind.Object)
            return 0;

        foreach (var bProp in buckets.EnumerateObject())
        {
            var bObj = bProp.Value;
            string type = bObj.TryGetProperty("type", out var tEl) ? tEl.GetString() ?? "" : "";
            if (!bObj.TryGetProperty("events", out var evs) || evs.ValueKind != JsonValueKind.Array) continue;

            bool isAfkBucket = type.Contains("afk", StringComparison.OrdinalIgnoreCase);
            bool isWindowBucket = type.Contains("window", StringComparison.OrdinalIgnoreCase);
            if (!isAfkBucket && !isWindowBucket) continue;

            foreach (var ev in evs.EnumerateArray())
            {
                if (!ev.TryGetProperty("timestamp", out var tsEl) || !DateTimeOffset.TryParse(tsEl.GetString(), out var ts))
                    continue;
                double durD = ev.TryGetProperty("duration", out var durEl) ? durEl.GetDouble() : 0;
                int dur = (int)Math.Round(durD);
                if (dur <= 0) continue;

                string app = "", title = "";
                bool isAfk = false;
                string? extraJson = null;

                if (ev.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
                {
                    if (isAfkBucket)
                    {
                        var st = data.TryGetProperty("status", out var stEl) ? stEl.GetString() : "";
                        isAfk = string.Equals(st, "afk", StringComparison.OrdinalIgnoreCase);
                    }
                    else
                    {
                        app = data.TryGetProperty("app", out var aEl) ? ActivityCategories.NormalizeApp(aEl.GetString()) : "unknown";
                        title = data.TryGetProperty("title", out var tiEl) ? tiEl.GetString() ?? "" : "";
                        var (_, domain) = ActivityCategories.ParseBrowserTitle(app, title);
                        if (domain != null) extraJson = JsonSerializer.Serialize(new { domain });
                    }
                }

                batch.Add(new ActivityEventRow(
                    0,
                    isAfkBucket ? AfkBucketId : WindowBucketId,
                    ts.ToUnixTimeSeconds(),
                    dur,
                    app,
                    title,
                    isAfk,
                    null,
                    extraJson));
            }
        }

        FlushEvents(batch);
        return batch.Count;
    }

    public string ExportCsv(DateOnly from, DateOnly to)
    {
        var sb = new StringBuilder();
        sb.AppendLine("date,app,category,seconds,hours");
        foreach (var row in GetTopApps(from, to, 200))
        {
            static string Esc(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
            sb.AppendLine($"{from:yyyy-MM-dd}..{to:yyyy-MM-dd},{Esc(row.App)},{Esc(row.CategoryName)},{row.Seconds},{row.Seconds / 3600.0:0.00}");
        }
        return sb.ToString();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            try { _conn.Dispose(); } catch { }
        }
    }
}
