using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace DynamicIsland.Services;

/// <summary>
/// Discovers, configures, installs, and supervises out-of-process LFI plugins defined by manifest.json.
/// Works with any runtime (Python, PowerShell, Node, native executables) while keeping LFI isolated from plugin crashes.
/// </summary>
public sealed class PluginManager : IDisposable
{
    public sealed class PluginSettingDef
    {
        public string Key { get; set; } = "";
        public string Label { get; set; } = "";
        /// <summary>"bool", "number", "select", or "text".</summary>
        public string Type { get; set; } = "text";
        /// <summary>CLI flag passed to the plugin (e.g. "--min-free-gb").</summary>
        public string Arg { get; set; } = "";
        public JsonElement? Default { get; set; }
        public double? Min { get; set; }
        public double? Max { get; set; }
        public List<string> Options { get; set; } = [];
    }

    public sealed class PluginManifest
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public string Version { get; set; } = "1.0.0";
        public string Author { get; set; } = "";
        /// <summary>"python", "powershell", "node", or "exe".</summary>
        public string Runtime { get; set; } = "exe";
        /// <summary>Relative entrypoint file inside the plugin directory.</summary>
        public string Entry { get; set; } = "";
        /// <summary>Optional pill IDs to clear when the plugin stops.</summary>
        public List<string> Pills { get; set; } = [];
        public List<PluginSettingDef> Settings { get; set; } = [];
    }

    public sealed record InstalledPlugin(
        PluginManifest Manifest,
        string DirectoryPath,
        string EntryFullPath,
        bool IsBundled);

    public enum RunState { Stopped, Running, Error }

    public sealed record PluginRuntimeStatus(RunState State, int? Pid, string LastError);

    private sealed class RunningEntry
    {
        public required Process Process { get; init; }
        public required InstalledPlugin Plugin { get; init; }
        public string LastError { get; set; } = "";
        public bool Stopping { get; set; }
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly object _sync = new();
    private readonly Dictionary<string, RunningEntry> _running = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _errors = new(StringComparer.Ordinal);

    public event Action? StatusChanged;

    public static string UserPluginsDir => PluginApiService.PluginsDir;
    public static string BundledPluginsDir => PluginApiService.BundledPluginsDir;
    public static string PluginDataRoot => Path.Combine(Path.GetDirectoryName(Settings.FilePath)!, "plugins-data");

    /// <summary>Scans both user and bundled plugin folders for valid manifest.json files. User plugins override bundled ones with the same ID.</summary>
    public static List<InstalledPlugin> Discover(string? bundledDir = null, string? userDir = null)
    {
        var map = new Dictionary<string, InstalledPlugin>(StringComparer.Ordinal);

        void Scan(string? dir, bool isBundled)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                var p = TryLoadManifest(sub, isBundled);
                if (p != null) map[p.Manifest.Id] = p;
            }
        }

        Scan(bundledDir ?? BundledPluginsDir, isBundled: true);
        Scan(userDir ?? UserPluginsDir, isBundled: false);

        return map.Values
            .OrderBy(p => p.IsBundled ? 0 : 1)
            .ThenBy(p => p.Manifest.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static InstalledPlugin? TryLoadManifest(string pluginDir, bool isBundled)
    {
        try
        {
            var manifestPath = Path.Combine(pluginDir, "manifest.json");
            if (!File.Exists(manifestPath)) return null;

            var json = File.ReadAllText(manifestPath);
            var m = JsonSerializer.Deserialize<PluginManifest>(json, JsonOpts);
            if (m == null) return null;

            var id = PluginApiService.SanitizeId(m.Id);
            if (id.Length == 0) return null;
            m.Id = id;
            if (string.IsNullOrWhiteSpace(m.Name)) m.Name = id;
            m.Runtime = (m.Runtime ?? "exe").Trim().ToLowerInvariant();
            if (m.Runtime is not ("python" or "powershell" or "node" or "exe")) return null;
            if (string.IsNullOrWhiteSpace(m.Entry)) return null;

            var fullDir = Path.GetFullPath(pluginDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var fullEntry = Path.GetFullPath(Path.Combine(fullDir, m.Entry));
            if (!fullEntry.StartsWith(fullDir, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullEntry))
                return null;

            return new InstalledPlugin(m, Path.GetFullPath(pluginDir), fullEntry, isBundled);
        }
        catch (Exception ex)
        {
            Log.Write($"plugins: invalid manifest in {pluginDir}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Gets the effective string value of a plugin setting (saved override or manifest default).</summary>
    public static string GetSettingValue(
        PluginSettingDef def, Dictionary<string, Dictionary<string, string>> allSaved, string pluginId)
    {
        if (allSaved.TryGetValue(pluginId, out var dict) && dict.TryGetValue(def.Key, out var saved))
            return saved;
        if (def.Default is { } d)
        {
            return d.ValueKind switch
            {
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Number => d.GetRawText(),
                JsonValueKind.String => d.GetString() ?? "",
                _ => "",
            };
        }
        return def.Type == "bool" ? "false" : "";
    }

    /// <summary>Builds safe CLI arguments (never shell-interpreted) from manifest setting definitions.</summary>
    public static List<string> BuildArgs(
        PluginManifest manifest, Dictionary<string, Dictionary<string, string>> allSaved)
    {
        var args = new List<string>();
        foreach (var def in manifest.Settings)
        {
            if (string.IsNullOrWhiteSpace(def.Arg)) continue;
            string val = GetSettingValue(def, allSaved, manifest.Id);
            switch (def.Type.ToLowerInvariant())
            {
                case "bool":
                    if (string.Equals(val, "true", StringComparison.OrdinalIgnoreCase))
                        args.Add(def.Arg);
                    break;
                case "number":
                    if (double.TryParse(val, System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out var num))
                    {
                        if (def.Min.HasValue) num = Math.Max(def.Min.Value, num);
                        if (def.Max.HasValue) num = Math.Min(def.Max.Value, num);
                        args.Add(def.Arg);
                        args.Add(num.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture));
                    }
                    break;
                case "select":
                    if (def.Options.Count == 0 || def.Options.Contains(val))
                    {
                        if (!string.IsNullOrEmpty(val))
                        {
                            args.Add(def.Arg);
                            args.Add(val);
                        }
                    }
                    break;
                default:
                    if (!string.IsNullOrEmpty(val))
                    {
                        args.Add(def.Arg);
                        args.Add(val);
                    }
                    break;
            }
        }
        return args;
    }

    public PluginRuntimeStatus GetStatus(string pluginId)
    {
        lock (_sync)
        {
            if (_running.TryGetValue(pluginId, out var r) && !r.Process.HasExited)
                return new PluginRuntimeStatus(RunState.Running, r.Process.Id, r.LastError);
            if (_errors.TryGetValue(pluginId, out var err) && !string.IsNullOrEmpty(err))
                return new PluginRuntimeStatus(RunState.Error, null, err);
            return new PluginRuntimeStatus(RunState.Stopped, null, "");
        }
    }

    public bool Start(
        InstalledPlugin plugin,
        int apiPort,
        string apiToken,
        Dictionary<string, Dictionary<string, string>> allSaved,
        out string? error)
    {
        error = null;
        Stop(plugin.Manifest.Id);

        var (exe, prefixArgs) = ResolveRuntime(plugin.Manifest.Runtime, plugin.EntryFullPath);
        if (exe == null)
        {
            error = plugin.Manifest.Runtime == "python"
                ? L.T("Python не найден в системе")
                : L.F("Среда запуска «{0}» не найдена", plugin.Manifest.Runtime);
            lock (_sync) _errors[plugin.Manifest.Id] = error;
            StatusChanged?.Invoke();
            return false;
        }

        try
        {
            var dataDir = Path.Combine(PluginDataRoot, plugin.Manifest.Id);
            Directory.CreateDirectory(dataDir);

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = plugin.DirectoryPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };

            foreach (var a in prefixArgs) psi.ArgumentList.Add(a);
            foreach (var a in BuildArgs(plugin.Manifest, allSaved)) psi.ArgumentList.Add(a);

            psi.Environment["LFI_API_URL"] = $"http://127.0.0.1:{apiPort}";
            psi.Environment["LFI_API_TOKEN"] = apiToken;
            psi.Environment["LFI_PLUGIN_ID"] = plugin.Manifest.Id;
            psi.Environment["LFI_DATA_DIR"] = dataDir;
            psi.Environment["PYTHONIOENCODING"] = "utf-8";

            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            var entry = new RunningEntry { Process = proc, Plugin = plugin };

            proc.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data))
                    entry.LastError = e.Data.Trim();
            };
            proc.Exited += (_, _) =>
            {
                lock (_sync)
                {
                    if (_running.TryGetValue(plugin.Manifest.Id, out var cur) && ReferenceEquals(cur, entry))
                    {
                        _running.Remove(plugin.Manifest.Id);
                        if (!entry.Stopping && proc.ExitCode != 0)
                            _errors[plugin.Manifest.Id] = !string.IsNullOrEmpty(entry.LastError)
                                ? entry.LastError
                                : L.F("Завершился с кодом {0}", proc.ExitCode);
                    }
                }
                try { proc.Dispose(); } catch { }
                StatusChanged?.Invoke();
            };

            if (!proc.Start())
            {
                error = L.T("Не удалось запустить процесс плагина");
                lock (_sync) _errors[plugin.Manifest.Id] = error;
                StatusChanged?.Invoke();
                return false;
            }

            proc.BeginErrorReadLine();
            proc.BeginOutputReadLine();

            lock (_sync)
            {
                _errors.Remove(plugin.Manifest.Id);
                _running[plugin.Manifest.Id] = entry;
            }
            Log.Write($"plugins: started '{plugin.Manifest.Id}' (pid {proc.Id})");
            StatusChanged?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            lock (_sync) _errors[plugin.Manifest.Id] = error;
            Log.Write($"plugins: failed to start '{plugin.Manifest.Id}': {ex.Message}");
            StatusChanged?.Invoke();
            return false;
        }
    }

    public void Stop(string pluginId)
    {
        RunningEntry? entry;
        lock (_sync)
        {
            _running.TryGetValue(pluginId, out entry);
            if (entry != null)
            {
                entry.Stopping = true;
                _running.Remove(pluginId);
            }
            _errors.Remove(pluginId);
        }

        if (entry != null)
        {
            try
            {
                if (!entry.Process.HasExited)
                    entry.Process.Kill(entireProcessTree: true);
            }
            catch { }
            try { entry.Process.Dispose(); } catch { }
            Log.Write($"plugins: stopped '{pluginId}'");
            StatusChanged?.Invoke();
        }
    }

    public void StopAll()
    {
        List<string> ids;
        lock (_sync) ids = _running.Keys.ToList();
        foreach (var id in ids) Stop(id);
    }

    public void Dispose() => StopAll();

    /// <summary>Installs a plugin from a .zip package into the user plugins directory, guarding against Zip Slip.</summary>
    public static (InstalledPlugin? Plugin, string? Error) InstallZip(string zipPath, string? userDir = null)
    {
        if (!File.Exists(zipPath)) return (null, L.T("Файл не найден"));

        var targetRoot = userDir ?? UserPluginsDir;
        var tmpDir = Path.Combine(Path.GetTempPath(), "lfi-plugin-zip-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tmpDir);
            var tmpFull = Path.GetFullPath(tmpDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

            using (var archive = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in archive.Entries)
                {
                    var dest = Path.GetFullPath(Path.Combine(tmpFull, entry.FullName));
                    if (!dest.StartsWith(tmpFull, StringComparison.OrdinalIgnoreCase))
                        return (null, L.T("Небезопасный путь в архиве плагина"));
                    if (string.IsNullOrEmpty(entry.Name))
                        Directory.CreateDirectory(dest);
                    else
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        entry.ExtractToFile(dest, overwrite: true);
                    }
                }
            }

            // Support both root-level manifest.json and single top-level folder inside zip.
            string srcDir = tmpDir;
            if (!File.Exists(Path.Combine(srcDir, "manifest.json")))
            {
                var dirs = Directory.GetDirectories(tmpDir);
                if (dirs.Length == 1 && File.Exists(Path.Combine(dirs[0], "manifest.json")))
                    srcDir = dirs[0];
            }

            var loaded = TryLoadManifest(srcDir, isBundled: false);
            if (loaded == null) return (null, L.T("В архиве не найден корректный manifest.json"));

            Directory.CreateDirectory(targetRoot);
            var finalDir = Path.Combine(targetRoot, loaded.Manifest.Id);
            if (Directory.Exists(finalDir)) Directory.Delete(finalDir, recursive: true);
            CopyDirectory(srcDir, finalDir);

            return (TryLoadManifest(finalDir, isBundled: false), null);
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
        finally
        {
            try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, recursive: true); } catch { }
        }
    }

    private static void CopyDirectory(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var file in Directory.GetFiles(src))
            File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), overwrite: true);
        foreach (var dir in Directory.GetDirectories(src))
            CopyDirectory(dir, Path.Combine(dst, Path.GetFileName(dir)));
    }

    private static (string? Exe, string[] PrefixArgs) ResolveRuntime(string runtime, string entryFullPath)
    {
        switch (runtime)
        {
            case "python":
                var py = FindOnPath("pythonw.exe") ?? FindOnPath("python.exe") ?? FindPythonLauncher();
                return py != null ? (py, [entryFullPath]) : (null, []);
            case "node":
                var node = FindOnPath("node.exe");
                return node != null ? (node, [entryFullPath]) : (null, []);
            case "powershell":
                return ("powershell.exe", ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", entryFullPath]);
            case "exe":
                return (entryFullPath, []);
            default:
                return (null, []);
        }
    }

    private static string? FindOnPath(string exeName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim(), exeName);
                if (File.Exists(candidate)) return candidate;
            }
            catch { }
        }
        return null;
    }

    private static string? FindPythonLauncher()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var pyDir = Path.Combine(local, "Programs", "Python");
        if (!Directory.Exists(pyDir)) return null;
        return Directory.EnumerateDirectories(pyDir, "Python*")
            .OrderByDescending(d => d)
            .Select(d => Path.Combine(d, "pythonw.exe"))
            .FirstOrDefault(File.Exists);
    }
}
