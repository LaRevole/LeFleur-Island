using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace DynamicIsland.Views;

/// <summary>
/// The line being sung, in the folded island. The whole line is shown (the island sizes itself to it), light
/// runs across the words as they are sung, and a new line springs up from below while the old one leaves.
/// Drawn in code and animated while visible with frame-rate throttling and zero-allocation brush reuse.
/// </summary>
public sealed class KaraokeView : FrameworkElement
{
    /// <summary>The widest a line may be; longer ones are set a little smaller, then cut with an ellipsis.</summary>
    public double MaxLineWidth { get; set; } = 620;
    /// <summary>The colour of the light's leading edge (the album's colour); null = the app accent.</summary>
    public Color? Tint { get; set; }
    /// <summary>True when a heavy fullscreen game is in front: keeps karaoke lightweight without changing render cadence.</summary>
    public bool LowOverhead { get; set; }

    private string _text = "";
    private FormattedText? _line, _old;
    private double _scale = 1, _oldScale = 1;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _changedAt = -10;
    private TimeSpan _start, _length = TimeSpan.FromSeconds(3), _position;
    private double _positionAt;
    private bool _playing;
    private bool _ticking;
    private double _lastDrawAt = -1;
    /// <summary>How long each character takes (pauses at dashes and commas), and the width sung after k characters.</summary>
    private double[] _weights = [];
    private double[] _prefix = [0];

    // Cached drawing & formatting objects to eliminate per-frame allocations in CompositionTarget.Rendering
    private Typeface? _cachedFace;
    private FontFamily? _cachedFontFamily;
    private double _cachedDpi = 1.0;
    private Color _cachedFg = Colors.White;
    private Color _cachedAccent = Colors.White;
    private long _paletteAt = -10000;

    private readonly SolidColorBrush _oldBrush = new(Colors.White);
    private readonly SolidColorBrush _fgBrush = new(Colors.White);
    private readonly ScaleTransform _growTransform = new(1, 1);
    private readonly GradientStop _stop0 = new(Colors.White, 0);
    private readonly GradientStop _stop1 = new(Colors.White, 0);
    private readonly GradientStop _stop2 = new(Colors.White, 0);
    private readonly GradientStop _stop3 = new(Colors.White, 0.05);
    private readonly GradientStop _stop4 = new(Colors.White, 1);
    private readonly LinearGradientBrush _sungBrush;

    public KaraokeView()
    {
        Height = 20;
        ClipToBounds = true;
        IsHitTestVisible = false;
        _sungBrush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            GradientStops = new GradientStopCollection([_stop0, _stop1, _stop2, _stop3, _stop4]),
        };
        IsVisibleChanged += (_, _) => Hook();
    }

    public string Text => _text;

    /// <summary>Where the view books the time its frames take (the island's performance report).</summary>
    public Action<string, long>? Spent { get; set; }

    private void RefreshFormatContext()
    {
        var ff = TextElement.GetFontFamily(this);
        if (_cachedFace == null || !Equals(ff, _cachedFontFamily))
        {
            _cachedFontFamily = ff;
            _cachedFace = new Typeface(ff, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        }
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (dpi > 0) _cachedDpi = dpi;
    }

    private void RefreshPaletteIfNeeded()
    {
        long now = Environment.TickCount64;
        if (now - _paletteAt < 500 && _paletteAt >= 0) return;
        _paletteAt = now;
        _cachedFg = (TryFindResource("Fg") as SolidColorBrush)?.Color ?? Colors.White;
        _cachedAccent = Tint ?? (TryFindResource("Accent") as SolidColorBrush)?.Color ?? _cachedFg;
    }

    /// <summary>A new line starts: its words, when it starts in the song and when the next one does.</summary>
    public void SetLine(string text, TimeSpan start, TimeSpan next)
    {
        // the same words again (a repeated "Hey!", a chorus line twice) are a new line all the same: the light starts over
        if (text == _text && start == _start) return;
        RefreshFormatContext();
        _paletteAt = -10000;
        RefreshPaletteIfNeeded();

        _old = _line; _oldScale = _scale;
        _text = text;
        _line = Format(text, out _scale);
        _weights = KaraokeTiming.Weights(text);
        _prefix = new double[text.Length + 1];
        if (text.Length > 0)
        {
            // Sample every 2-3 chars on longer lines to reduce synchronous FormattedText work on line switches
            int step = text.Length > 36 ? 3 : text.Length > 16 ? 2 : 1;
            for (int k = step; k <= text.Length; k += step)
                _prefix[k] = Format(text[..k], out _, _scale).WidthIncludingTrailingWhitespace;
            if (step > 1)
            {
                _prefix[text.Length] = Format(text, out _, _scale).WidthIncludingTrailingWhitespace;
                for (int b = 0; b < text.Length; b += step)
                {
                    int end = Math.Min(b + step, text.Length);
                    double a = _prefix[b], z = _prefix[end];
                    for (int j = b + 1; j < end; j++)
                        _prefix[j] = a + (z - a) * (j - b) / (end - b);
                }
            }
        }
        _changedAt = _clock.Elapsed.TotalSeconds;
        _lastDrawAt = -1;
        _start = start;
        // the light fills the time to the next line (the singing does), with pauses at dashes and commas;
        // earlier it ran at a fixed letter speed and finished before the singer (seen on a photo of the island)
        _length = TimeSpan.FromSeconds(KaraokeTiming.Duration(text, (next - start).TotalSeconds));
        InvalidateMeasure();
        InvalidateVisual();
        Hook();
    }

    /// <summary>Where the song is now (called a few times a second; in between the view counts by itself).</summary>
    public void Sync(TimeSpan position, bool playing)
    {
        _position = position;
        _positionAt = _clock.Elapsed.TotalSeconds;
        _playing = playing;
        _lastDrawAt = -1;
        Hook();
    }

    private FormattedText Format(string text, out double scale, double? fixedScale = null)
    {
        if (_cachedFace == null) RefreshFormatContext();
        var face = _cachedFace!;
        double dpi = _cachedDpi;
        if (fixedScale is { } fs) { scale = fs; return new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 13 * fs, Brushes.White, dpi); }
        var f = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 13, Brushes.White, dpi);
        scale = 1;
        if (f.Width > MaxLineWidth)
        {
            scale = Math.Max(0.8, MaxLineWidth / f.Width);
            f = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 13 * scale, Brushes.White, dpi)
            { MaxTextWidth = MaxLineWidth, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        }
        return f;
    }

    protected override Size MeasureOverride(Size availableSize) => new(_line == null ? 0 : Math.Ceiling(Math.Min(_line.Width, MaxLineWidth)) + 2, 20);

    /// <summary>Paused, or the line fully lit and the new one arrived: nothing moves.</summary>
    private bool Still => _clock.Elapsed.TotalSeconds - _changedAt > 0.8 && (!_playing || Progress() >= 1);

    /// <summary>
    /// Frames only while the line moves. A handler on CompositionTarget.Rendering makes WPF draw every frame
    /// even when it returns at once, so a still line keeps none (1.8.0 kept it while visible: CPU load).
    /// </summary>
    private void Hook()
    {
        bool want = IsVisible && !Still;
        if (want == _ticking) return;
        _ticking = want;
        if (want) CompositionTarget.Rendering += OnFrame; else CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        double now = _clock.Elapsed.TotalSeconds;
        // Run 60 fps only during the initial line-entry spring, then 30 fps (18 fps under LowOverhead) to avoid 120 Hz layered repaints.
        double minStep = (now - _changedAt) < 0.42 ? (1.0 / 60.0) : (LowOverhead ? (1.0 / 18.0) : (1.0 / 30.0));
        if (_lastDrawAt >= 0 && now - _lastDrawAt < minStep && !Still) return;
        _lastDrawAt = now;
        long t0 = Stopwatch.GetTimestamp();
        Step();
        Spent?.Invoke("frame: karaoke", Stopwatch.GetTimestamp() - t0);
    }

    private void Step()
    {
        InvalidateVisual();   // the last frame draws the line as it stays
        if (Still) Hook();
    }

    private double Progress()
    {
        double now = _position.TotalSeconds + (_playing ? _clock.Elapsed.TotalSeconds - _positionAt : 0);
        return Math.Clamp((now - _start.TotalSeconds) / Math.Max(0.3, _length.TotalSeconds), 0, 1);
    }

    protected override void OnRender(DrawingContext dc)
    {
        long t0 = Stopwatch.GetTimestamp();
        Draw(dc);
        Spent?.Invoke("karaoke draw", Stopwatch.GetTimestamp() - t0);
    }

    private void Draw(DrawingContext dc)
    {
        if (_line == null) return;
        RefreshPaletteIfNeeded();
        double w = ActualWidth, h = ActualHeight;
        double t = _clock.Elapsed.TotalSeconds - _changedAt;
        var fg = _cachedFg;
        var accent = Tint ?? _cachedAccent;

        // the line that was: lifts off and fades
        if (_old != null)
        {
            if (t < 0.22)
            {
                double k = t / 0.22, ease = 1 - (1 - k) * (1 - k);
                _oldBrush.Color = Color.FromArgb((byte)(fg.A * 0.55 * (1 - k)), fg.R, fg.G, fg.B);
                _old.SetForegroundBrush(_oldBrush);
                dc.DrawText(_old, new Point((w - _old.Width) / 2, (h - _old.Height) / 2 - 11 * ease));
            }
            else _old = null;
        }

        // the line that is: springs up from below, light running across it as it is sung; the share of time is
        // turned into the share of the line's width actually sung (pauses hold the light after a dash)
        double p = Progress();
        if (p < 1 && _prefix.Length > 1 && _line.Width > 0)
        {
            double c = KaraokeTiming.CharAt(_weights, p);
            int k = Math.Clamp((int)c, 0, _prefix.Length - 1), k2 = Math.Min(k + 1, _prefix.Length - 1);
            p = Math.Clamp((_prefix[k] + (_prefix[k2] - _prefix[k]) * (c - k)) / _line.Width, 0, 1);
        }

        double x = (w - _line.Width) / 2, y = (h - _line.Height) / 2;
        var dim = Color.FromArgb((byte)(fg.A * 0.42), fg.R, fg.G, fg.B);
        _line.SetForegroundBrush(UpdateSungBrush(fg, accent, dim, p, x, _line.Width));

        if (t < 0.38)
        {
            double rise = 13 * Math.Exp(-8.5 * t) * Math.Cos(13 * t);
            double grow = 1 - 0.07 * Math.Exp(-9 * t);
            double alpha = Math.Clamp(t / 0.16, 0, 1);
            bool pushAlpha = alpha < 0.995;
            if (pushAlpha) dc.PushOpacity(alpha);
            _growTransform.ScaleX = grow;
            _growTransform.ScaleY = grow;
            _growTransform.CenterX = w / 2;
            _growTransform.CenterY = h / 2;
            dc.PushTransform(_growTransform);
            dc.DrawText(_line, new Point(x, y + rise));
            dc.Pop();
            if (pushAlpha) dc.Pop();
        }
        else
        {
            dc.DrawText(_line, new Point(x, y));
        }
    }

    private Brush UpdateSungBrush(Color fg, Color accent, Color dim, double p, double x, double width)
    {
        if (p >= 1)
        {
            _fgBrush.Color = fg;
            return _fgBrush;
        }
        const double edge = 0.05;
        _sungBrush.StartPoint = new Point(x, 0);
        _sungBrush.EndPoint = new Point(x + Math.Max(1, width), 0);
        _stop0.Color = fg; _stop0.Offset = 0;
        _stop1.Color = fg; _stop1.Offset = Math.Max(0, p - edge);
        _stop2.Color = Blend(fg, accent, 0.75); _stop2.Offset = p;
        _stop3.Color = dim; _stop3.Offset = Math.Min(1, p + edge);
        _stop4.Color = dim; _stop4.Offset = 1;
        return _sungBrush;
    }

    /// <summary>
    /// The light over a line drawn from <paramref name="x"/> and <paramref name="width"/> wide, lit up to share
    /// <paramref name="p"/>. In absolute coordinates: relative to its bounding box the gradient restarts on every
    /// glyph run, and Chinese, Japanese or Korean drawn by a fallback font is split into several runs.
    /// </summary>
    public static Brush SungBrush(Color fg, Color accent, Color dim, double p, double x, double width)
    {
        if (p >= 1) return new SolidColorBrush(fg);
        const double edge = 0.05;
        var g = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(x, 0), EndPoint = new Point(x + Math.Max(1, width), 0) };
        g.GradientStops.Add(new GradientStop(fg, 0));
        g.GradientStops.Add(new GradientStop(fg, Math.Max(0, p - edge)));
        g.GradientStops.Add(new GradientStop(Blend(fg, accent, 0.75), p));
        g.GradientStops.Add(new GradientStop(dim, Math.Min(1, p + edge)));
        g.GradientStops.Add(new GradientStop(dim, 1));
        return g;
    }

    private static Color Blend(Color a, Color b, double t) => Color.FromArgb(255,
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}
