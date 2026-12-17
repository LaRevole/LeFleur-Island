using System.Collections.Concurrent;
using System.IO;
using System.Text;

namespace DynamicIsland.Services;

/// <summary>Tiny log at %LOCALAPPDATA%\DynamicIsland\log.txt for "it didn't work" moments.</summary>
public static class Log
{
    internal static string FilePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DynamicIsland", "log.txt");

    /// <summary>When true (runtime), lines are batched in memory and flushed periodically instead of hitting disk on every message.</summary>
    internal static bool Buffered { get; set; }

    private static volatile string _secret = "";
    private static readonly Dictionary<string, int> Repeats = [];
    private static readonly ConcurrentQueue<string> Pending = new();
    private static readonly object FileLock = new();
    private static string? _dirCreatedFor;
    private static Timer? _flushTimer;

    /// <summary>
    /// An error where something runs again and again (a poll, a timer): the first 3 times are written, then every
    /// 100th, so a lasting failure doesn't fill the log.
    /// </summary>
    public static void Error(string where, Exception e)
    {
        int n;
        lock (Repeats) Repeats[where] = n = Repeats.GetValueOrDefault(where) + 1;
        if (n > 3 && n % 100 != 0) return;
        Write($"{where} (#{n}): {e.GetType().Name}: {e.Message}");
    }

    /// <summary>A secret (the Gemini key) that must never reach the log: it is cut out of every line.</summary>
    public static void Hide(string secret) => _secret = secret.Trim().Length >= 8 ? secret.Trim() : "";

    public static void Write(string message)
    {
        try
        {
            var secret = _secret;
            if (secret.Length > 0) message = message.Replace(secret, "<key>");
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}";
            if (!Buffered)
            {
                WriteBatch(line);
                return;
            }
            Pending.Enqueue(line);
            if (Pending.Count >= 64) { Flush(); return; }
            _flushTimer ??= new Timer(_ => Flush(), null, 5000, 5000);
        }
        catch { /* the log itself never breaks the app */ }
    }

    /// <summary>Writes any buffered log lines to disk now (on exit or crash).</summary>
    public static void Flush()
    {
        try
        {
            if (Pending.IsEmpty) return;
            var sb = new StringBuilder();
            while (Pending.TryDequeue(out var line)) sb.Append(line);
            if (sb.Length > 0) WriteBatch(sb.ToString());
        }
        catch { /* the log itself never breaks the app */ }
    }

    private static void WriteBatch(string text)
    {
        lock (FileLock)
        {
            var path = FilePath;
            var dir = Path.GetDirectoryName(path)!;
            if (!string.Equals(_dirCreatedFor, dir, StringComparison.OrdinalIgnoreCase))
            {
                Directory.CreateDirectory(dir);
                _dirCreatedFor = dir;
            }
            if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024) File.Delete(path);
            File.AppendAllText(path, text);
        }
    }
}
