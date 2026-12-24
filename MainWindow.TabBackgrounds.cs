using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Lightweight per-tab and shared tile background images: downscaled once on import into JPEG under
/// <c>%APPDATA%\DynamicIsland\tab-bgs\</c>, lazily loaded as frozen bitmaps/brushes, zero timers or blur shaders.
/// </summary>
public partial class MainWindow
{
    private const int DefaultTabBgOpacity = 38;
    private const int DefaultTileBgOpacity = 30;
    private const int MaxTabBgDecodeWidth = 800;
    private const int MaxTileBgDecodeWidth = 640;

    private readonly Dictionary<string, BitmapImage?> _tabBgCache = new(StringComparer.OrdinalIgnoreCase);
    private string _activeTabBgKey = "";
    private string _cachedTileBgKey = "";
    private ImageBrush? _cachedTileBgBrush;

    private string? ActiveTabName =>
        Array.Find(Tabs, t => t.IsChecked == true)?.Name;

    private int GetTabBgOpacity(string tabName) =>
        _settings.TabBackgroundOpacity.TryGetValue(tabName, out var op)
            ? Math.Clamp(op, 5, 85)
            : DefaultTabBgOpacity;

    private BitmapImage? LoadCachedBg(string? fileName, int decodeWidth)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        var safe = Path.GetFileName(fileName);
        if (_tabBgCache.TryGetValue(safe, out var cached)) return cached;

        var path = Path.Combine(Settings.TabBgsDir, safe);
        if (!File.Exists(path))
        {
            _tabBgCache[safe] = null;
            return null;
        }
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            img.DecodePixelWidth = decodeWidth;
            img.StreamSource = new MemoryStream(File.ReadAllBytes(path));
            img.EndInit();
            img.Freeze();
            _tabBgCache[safe] = img;
            return img;
        }
        catch (Exception ex)
        {
            Log.Write("tab bg load: " + ex.Message);
            _tabBgCache[safe] = null;
            return null;
        }
    }

    private string? ImportBgImage(string sourcePath, string targetFileName, int maxWidth)
    {
        try
        {
            var src = new BitmapImage();
            src.BeginInit();
            src.CacheOption = BitmapCacheOption.OnLoad;
            src.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            src.DecodePixelWidth = maxWidth;
            src.StreamSource = new MemoryStream(File.ReadAllBytes(sourcePath));
            src.EndInit();
            src.Freeze();

            Directory.CreateDirectory(Settings.TabBgsDir);
            var safe = Path.GetFileName(targetFileName);
            var dest = Path.Combine(Settings.TabBgsDir, safe);
            var tmp = dest + ".tmp";
            var enc = new JpegBitmapEncoder { QualityLevel = 85 };
            enc.Frames.Add(BitmapFrame.Create(src));
            using (var fs = File.Create(tmp)) enc.Save(fs);
            File.Move(tmp, dest, overwrite: true);

            _tabBgCache.Remove(safe);
            _cachedTileBgKey = "";
            _activeTabBgKey = "";
            return safe;
        }
        catch (Exception ex)
        {
            Log.Write("tab bg import: " + ex.Message);
            ShowToast("\uE783", L.T("Не получилось открыть фото"), ex.Message);
            return null;
        }
    }

    private void DeleteBgFile(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return;
        var safe = Path.GetFileName(fileName);
        _tabBgCache.Remove(safe);
        try
        {
            var path = Path.Combine(Settings.TabBgsDir, safe);
            if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }

    private void PickTabBackground(string tabName)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("Фон для вкладки"),
            Filter = L.T("Изображения") + "|*.jpg;*.jpeg;*.png;*.bmp;*.webp",
        };
        if (!RunWithModalDialog(() => dlg.ShowDialog() == true)) return;
        var oldFile = _settings.TabBackgrounds.TryGetValue(tabName, out var prev) ? prev : null;
        var saved = ImportBgImage(dlg.FileName, $"{tabName}-{Guid.NewGuid():N}.jpg", MaxTabBgDecodeWidth);
        if (saved == null) return;
        _settings.TabBackgrounds[tabName] = saved;
        if (oldFile != null && !string.Equals(oldFile, saved, StringComparison.OrdinalIgnoreCase))
            DeleteBgFile(oldFile);
        if (!_settings.TabBackgroundOpacity.ContainsKey(tabName))
            _settings.TabBackgroundOpacity[tabName] = DefaultTabBgOpacity;
        _settings.Save();
        ApplyTabBackground();
    }

    private void RemoveTabBackground(string tabName)
    {
        if (_settings.TabBackgrounds.Remove(tabName, out var oldFile))
            DeleteBgFile(oldFile);
        _settings.TabBackgroundOpacity.Remove(tabName);
        _activeTabBgKey = "";
        _settings.Save();
        ApplyTabBackground();
    }

    private void PickTileBackground()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("Фон для блоков (плиток)"),
            Filter = L.T("Изображения") + "|*.jpg;*.jpeg;*.png;*.bmp;*.webp",
        };
        if (!RunWithModalDialog(() => dlg.ShowDialog() == true)) return;
        var oldFile = _settings.TileBackground;
        var saved = ImportBgImage(dlg.FileName, $"tiles-{Guid.NewGuid():N}.jpg", MaxTileBgDecodeWidth);
        if (saved == null) return;
        _settings.TileBackground = saved;
        if (!string.IsNullOrWhiteSpace(oldFile) && !string.Equals(oldFile, saved, StringComparison.OrdinalIgnoreCase))
            DeleteBgFile(oldFile);
        _settings.Save();
        ApplyTheme();
    }

    private void RemoveTileBackground()
    {
        DeleteBgFile(_settings.TileBackground);
        _settings.TileBackground = "";
        _cachedTileBgKey = "";
        _cachedTileBgBrush = null;
        _settings.Save();
        ApplyTheme();
    }

    /// <summary>Updates the single lightweight image layer behind the active expanded tab (zero cost when collapsed or unset).</summary>
    private void ApplyTabBackground()
    {
        if (TabBgHost == null || TabBgImage == null) return;
        bool want = _mode == Mode.Expanded && ActiveTabName is { } tab
            && _settings.TabBackgrounds.TryGetValue(tab, out var file)
            && !string.IsNullOrWhiteSpace(file);
        if (!want)
        {
            if (TabBgHost.Visibility != Visibility.Collapsed)
            {
                TabBgHost.Visibility = Visibility.Collapsed;
                TabBgImage.Source = null;
                _activeTabBgKey = "";
            }
            return;
        }

        var tabName = ActiveTabName!;
        var fileName = _settings.TabBackgrounds[tabName];
        int op = GetTabBgOpacity(tabName);
        var key = $"{tabName}:{fileName}:{op}";
        if (key == _activeTabBgKey && TabBgHost.Visibility == Visibility.Visible) return;

        var img = LoadCachedBg(fileName, MaxTabBgDecodeWidth);
        if (img == null)
        {
            TabBgHost.Visibility = Visibility.Collapsed;
            TabBgImage.Source = null;
            _activeTabBgKey = "";
            return;
        }
        _activeTabBgKey = key;
        TabBgImage.Source = img;
        TabBgImage.Opacity = op / 100.0;
        TabBgHost.Visibility = Visibility.Visible;
    }

    /// <summary>Applies a single shared frozen <see cref="ImageBrush"/> across all Tile borders when configured.</summary>
    private void ApplyTileBackground()
    {
        var file = _settings.TileBackground;
        if (string.IsNullOrWhiteSpace(file))
        {
            _cachedTileBgKey = "";
            _cachedTileBgBrush = null;
            return;
        }

        int op = Math.Clamp(_settings.TileBackgroundOpacity, 5, 85);
        var key = $"{file}:{op}";
        if (key != _cachedTileBgKey || _cachedTileBgBrush == null)
        {
            var img = LoadCachedBg(file, MaxTileBgDecodeWidth);
            if (img == null)
            {
                _cachedTileBgKey = "";
                _cachedTileBgBrush = null;
                return;
            }
            var brush = new ImageBrush(img)
            {
                Stretch = Stretch.UniformToFill,
                AlignmentX = AlignmentX.Center,
                AlignmentY = AlignmentY.Center,
                Opacity = op / 100.0,
            };
            brush.Freeze();
            _cachedTileBgBrush = brush;
            _cachedTileBgKey = key;
        }
        Application.Current.Resources["TileBg"] = _cachedTileBgBrush;
    }

    private void TrimUnusedTabBackgrounds()
    {
        // Keep only the active tab's bitmap and the shared tile bitmap in RAM when memory trimming is requested.
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (ActiveTabName is { } tab && _settings.TabBackgrounds.TryGetValue(tab, out var f) && !string.IsNullOrWhiteSpace(f))
            keep.Add(Path.GetFileName(f));
        if (!string.IsNullOrWhiteSpace(_settings.TileBackground))
            keep.Add(Path.GetFileName(_settings.TileBackground));
        foreach (var k in _tabBgCache.Keys.Where(k => !keep.Contains(k)).ToList())
            _tabBgCache.Remove(k);
    }
}
