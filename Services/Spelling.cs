using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace DynamicIsland.Services;

/// <summary>
/// Windows' own spell checker (the one Edge, Word's web and the touch keyboard use): is this a word in that language?
/// Local, nothing leaves the computer. Use one on one thread.
/// </summary>
public sealed class Spelling : IDisposable
{
    private bool _disposed;
    [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellCheckerFactory
    {
        IEnumString SupportedLanguages();
        [return: MarshalAs(UnmanagedType.Bool)] bool IsSupported([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
        ISpellChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
    }

    // only the first three of its methods are called: the rest of the table needn't be spelled out
    [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellChecker
    {
        IntPtr LanguageTag();
        IEnumSpellingError Check([MarshalAs(UnmanagedType.LPWStr)] string text);
        IEnumString Suggest([MarshalAs(UnmanagedType.LPWStr)] string word);
    }

    [ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumSpellingError
    {
        [PreserveSig] int Next(out IntPtr error);   // S_OK with a mistake, S_FALSE (1) when there are none
    }

    private readonly ISpellCheckerFactory? _factory;
    private readonly Dictionary<string, ISpellChecker?> _checkers = new(StringComparer.OrdinalIgnoreCase);
    private List<string>? _supported;

    public Spelling()
    {
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC"));
            if (type != null) _factory = (ISpellCheckerFactory?)Activator.CreateInstance(type);
        }
        catch (Exception e) { Log.Write("spelling: " + e.GetType().Name + ": " + e.Message); }
    }

    /// <summary>The languages Windows has a dictionary for ("en-US", "ru-RU"…).</summary>
    public IReadOnlyList<string> Supported()
    {
        if (_supported != null) return _supported;
        _supported = [];
        if (_factory == null) return _supported;
        try
        {
            var e = _factory.SupportedLanguages();
            try
            {
                var one = new string[1];
                while (e.Next(1, one, IntPtr.Zero) == 0) _supported.Add(one[0]);
            }
            finally { Marshal.ReleaseComObject(e); }
        }
        catch (Exception ex) { Log.Write("spelling: languages: " + ex.Message); }
        return _supported;
    }

    /// <summary>The dictionary for a keyboard layout's language (LANGID), the same language of another country when that's all there is ("en-GB" → "en-US"), or null.</summary>
    public string? DictionaryFor(int langId)
    {
        string name;
        try { name = new CultureInfo(langId).Name; }
        catch (CultureNotFoundException) { return null; }
        var all = Supported();
        if (all.Contains(name, StringComparer.OrdinalIgnoreCase)) return name;
        var lang = name.Split('-')[0] + "-";
        return all.FirstOrDefault(t => t.Equals(lang + "US", StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(t => t.StartsWith(lang, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Is it a word? Capitals are checked as small letters (a checker lets anything in capitals pass).</summary>
    public bool IsWord(string tag, string word)
    {
        if (word.Length == 0) return false;
        var checker = Checker(tag);
        if (checker == null) return false;
        var culture = CultureInfo.GetCultureInfo(tag);
        if (word.Length > 1 && word == word.ToUpper(culture))
        {
            var lower = word.ToLower(culture);
            return Check(checker, lower) || Check(checker, char.ToUpper(lower[0], culture) + lower[1..]);
        }
        return Check(checker, word);
    }

    /// <summary>Spelling suggestions from Windows' local spell checker for <paramref name="word"/>.</summary>
    public IReadOnlyList<string> Suggest(string tag, string word, int max = 8)
    {
        var list = new List<string>();
        if (word.Length == 0 || max <= 0) return list;
        var checker = Checker(tag);
        if (checker == null) return list;
        try
        {
            var e = checker.Suggest(word);
            try
            {
                var one = new string[1];
                while (list.Count < max && e.Next(1, one, IntPtr.Zero) == 0)
                    if (!string.IsNullOrWhiteSpace(one[0])) list.Add(one[0].Trim());
            }
            finally { Marshal.ReleaseComObject(e); }
        }
        catch (Exception ex) { Log.Write($"spelling suggest: {ex.Message}"); }
        return list;
    }

    /// <summary>Safe T9-style auto-correction for a misspelled word using Windows' dictionary.</summary>
    public string? BestCorrection(string tag, string word)
    {
        var suggestions = Suggest(tag, word);
        if (suggestions.Count == 0) return null;
        return PickTypoCorrection(word, suggestions, CultureInfo.GetCultureInfo(tag));
    }

    internal static string? PickTypoCorrection(string word, IReadOnlyList<string> suggestions, CultureInfo? culture = null)
    {
        if (word.Length < 4 || suggestions.Count == 0) return null;
        culture ??= CultureInfo.InvariantCulture;
        string w = word.ToLower(culture);
        int maxDist = w.Length >= 6 ? 2 : 1;

        var matches = new List<(string Cand, int Dist, int Index)>();
        for (int i = 0; i < suggestions.Count; i++)
        {
            var cand = suggestions[i];
            if (string.IsNullOrWhiteSpace(cand) || cand.Any(char.IsWhiteSpace)) continue;
            if (!word.Contains('-') && cand.Contains('-')) continue;
            string c = cand.ToLower(culture);
            if (c == w) continue;
            int d = DamerauLevenshtein(w, c, maxDist);
            if (d <= maxDist) matches.Add((cand, d, i));
        }
        if (matches.Count == 0) return null;

        matches.Sort((a, b) => a.Dist != b.Dist ? a.Dist.CompareTo(b.Dist) : a.Index.CompareTo(b.Index));
        var best = matches[0];
        if (best.Dist == 2)
        {
            // Two-edit corrections only when top-ranked by Windows spellchecker and anchored at word start
            if (best.Index > 0) return null;
            string bc = best.Cand.ToLower(culture);
            bool startOk = bc[0] == w[0] || (bc.Length > 1 && w.Length > 1 && bc[0] == w[1] && bc[1] == w[0]);
            if (!startOk) return null;
        }

        string chosen = best.Cand;
        if (word.Length > 1 && word == word.ToUpper(culture))
            return chosen.ToUpper(culture);
        if (char.IsUpper(word[0]))
            return char.ToUpper(chosen[0], culture) + chosen[1..].ToLower(culture);
        return chosen.ToLower(culture);
    }

    internal static int DamerauLevenshtein(string a, string b, int limit)
    {
        int n = a.Length, m = b.Length;
        if (Math.Abs(n - m) > limit) return limit + 1;
        var d = new int[n + 1, m + 1];
        for (int i = 0; i <= n; i++) d[i, 0] = i;
        for (int j = 0; j <= m; j++) d[0, j] = j;
        for (int i = 1; i <= n; i++)
        {
            int rowMin = int.MaxValue;
            for (int j = 1; j <= m; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                int val = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    val = Math.Min(val, d[i - 2, j - 2] + 1);
                d[i, j] = val;
                if (val < rowMin) rowMin = val;
            }
            if (rowMin > limit && i < n)
            {
                // Keep scanning when a transposition could still resolve on the next char
                if (rowMin > limit + 1) return limit + 1;
            }
        }
        return d[n, m];
    }

    private static bool Check(ISpellChecker checker, string word)
    {
        var errors = checker.Check(word);
        try
        {
            int hr = errors.Next(out var error);
            if (error != IntPtr.Zero) Marshal.Release(error);
            return hr == 1;
        }
        finally { Marshal.ReleaseComObject(errors); }
    }

    private ISpellChecker? Checker(string tag)
    {
        if (_disposed) return null;
        if (_checkers.TryGetValue(tag, out var c)) return c;
        try { c = _factory != null && _factory.IsSupported(tag) ? _factory.CreateSpellChecker(tag) : null; }
        catch (Exception e) { Log.Write($"spelling: {tag}: {e.Message}"); c = null; }
        return _checkers[tag] = c;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var c in _checkers.Values)
            if (c != null && Marshal.IsComObject(c))
                try { Marshal.ReleaseComObject(c); } catch { }
        _checkers.Clear();
        _supported = null;
        if (_factory != null && Marshal.IsComObject(_factory))
            try { Marshal.ReleaseComObject(_factory); } catch { }
    }
}
