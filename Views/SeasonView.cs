using System.Windows;
using System.Windows.Media;

namespace DynamicIsland.Views;

/// <summary>
/// Animated season scenes inside the island (Settings › Appearance › Themes): a sakura branch and tumbling
/// petals in the morning light; a sunset over the sea with glittering waves and gulls; maple leaves falling
/// through low golden light and gathering in the corners; a winter night with the northern lights, soft snow,
/// slow crystals and drifts. Everything is drawn in code, kept to the edges so the island's text stays readable, and
/// only a few dozen shapes a frame. <see cref="Step"/> moves it; with light graphics it is drawn once, still.
/// </summary>
public sealed class SeasonView : FrameworkElement
{
    public static readonly string[] Kinds = ["liquid", "spring", "summer", "autumn", "winter", "lefleur", "larcorp"];

    private string _kind = "";
    public string Kind
    {
        get => _kind;
        set { if (_kind == value) return; _kind = value; Reset(); InvalidateVisual(); }
    }

    /// <summary>The island is folded: a quieter scene (no flowers or umbrella over the pill's text).</summary>
    public bool Compact { get; set; }
    /// <summary>Light theme: liquid glass's edge is brighter there.</summary>
    public bool Light { get; set; }

    /// <summary>The island's real outline right now (it bulges towards the cursor, grows ears when docked): the glass's rim light follows it.</summary>
    public Geometry? Outline { get; set; }

    private sealed class Bit
    {
        /// <summary>X is a fraction of the width (the island keeps changing width), Y is in pixels.</summary>
        public double X, Y, Vx, Vy, Size, Angle, Spin, Phase, Hue;
        public bool Resting;
    }

    private readonly List<Bit> _bits = [];
    private readonly Random _rnd = new(7);
    private double _t;


    private void Reset()
    {
        _bits.Clear();
        _t = 0;
        int n = _kind switch { "winter" => 46, "spring" => 18, "autumn" => 16, "lefleur" => 16, "larcorp" => 20, _ => 0 };
        for (int i = 0; i < n; i++) _bits.Add(NewBit(true));
    }

    private Bit NewBit(bool anywhere)
    {
        double h = Math.Max(ActualHeight, 36);
        var b = new Bit
        {
            X = _rnd.NextDouble(),
            Y = anywhere
                ? _rnd.NextDouble() * h
                : (_kind == "larcorp" ? h + 6 + _rnd.NextDouble() * 14 : -8 - _rnd.NextDouble() * 20),
            Phase = _rnd.NextDouble() * 6.28,
            Angle = _rnd.NextDouble() * 360,
            Spin = (_rnd.NextDouble() - 0.5) * 160,
            Hue = _rnd.NextDouble(),
        };
        switch (_kind)
        {
            case "winter":
                b.Size = 0.7 + _rnd.NextDouble() * 2.1;          // near flakes are bigger and faster (the biggest are crystals)
                b.Vy = 9 + b.Size * 9;
                b.Vx = -3 - _rnd.NextDouble() * 4;
                break;
            case "spring":
                b.Size = 2.6 + _rnd.NextDouble() * 2.2;
                b.Vy = 11 + _rnd.NextDouble() * 9;
                b.Vx = 8 + _rnd.NextDouble() * 10;
                break;
            case "autumn":
                b.Size = 6.5 + _rnd.NextDouble() * 4;
                b.Vy = 10 + _rnd.NextDouble() * 10;
                b.Vx = -4 + _rnd.NextDouble() * 8;
                break;
            case "lefleur":
                b.Size = 2.4 + _rnd.NextDouble() * 2.3;
                b.Vy = 8 + _rnd.NextDouble() * 8;
                b.Vx = 4 + _rnd.NextDouble() * 8;
                break;
            case "larcorp":
                b.Size = 1.0 + _rnd.NextDouble() * 2.0;
                b.Vy = -(8 + _rnd.NextDouble() * 12);             // glowing embers & motes drift upward
                b.Vx = -3 + _rnd.NextDouble() * 6;
                break;
        }
        return b;
    }

    /// <summary>Advance the scene by dt seconds (called ~30 times a second while it's visible).</summary>
    public void Step(double dt)
    {
        if (_kind.Length == 0) return;
        dt = Math.Min(dt, 0.1);
        _t += dt;
        double w = ActualWidth, h = ActualHeight;
        if (w < 2 || h < 2) return;
        double floor = h - (Compact ? 1 : 4);
        for (int i = 0; i < _bits.Count; i++)
        {
            var b = _bits[i];
            if (b.Resting)
            {
                // an autumn leaf on the ground stays a while, then makes room
                b.Phase += dt;
                if (b.Phase > 9) _bits[i] = NewBit(false);
                continue;
            }
            double sway = Math.Sin(_t * (_kind == "winter" ? 1.3 : 1.8) + b.Phase);
            b.X += (b.Vx + sway * (_kind == "winter" ? 6 : 14)) * dt / w;
            b.Y += b.Vy * dt * (_kind == "autumn" ? 0.75 + 0.35 * Math.Abs(sway) : 1);
            b.Angle += b.Spin * dt * (0.6 + 0.4 * sway);
            if (_kind == "autumn" && !Compact && b.Y > floor - 3 && _rnd.NextDouble() < 0.5) { b.Y = floor - 2 - _rnd.NextDouble() * 3; b.Resting = true; b.Phase = 0; continue; }
            if (b.Y > h + 16 || b.Y < -18 || b.X < -0.06 || b.X > 1.06) _bits[i] = NewBit(false);
        }

        InvalidateVisual();
    }

    // ------------------------------------------------------------------ drawing

    private static SolidColorBrush B(byte a, byte r, byte g, byte b2) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b2)); x.Freeze(); return x; }
    private static Pen P(Brush b, double t) { var p = new Pen(b, t) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 2 || h < 2 || _kind.Length == 0) return;
        if (_bits.Count == 0 && _kind is "winter" or "spring" or "autumn" or "lefleur" or "larcorp") Reset();
        switch (_kind)
        {
            case "spring": DrawSpring(dc, w, h); break;
            case "summer": DrawSummer(dc, w, h); break;
            case "autumn": DrawAutumn(dc, w, h); break;
            case "winter": DrawWinter(dc, w, h); break;
            case "liquid": DrawLiquid(dc, w, h); break;
            case "lefleur": DrawLeFleur(dc, w, h); break;
            case "larcorp": DrawLaRCorp(dc, w, h); break;
        }
    }

    // ---- shared: soft light

    private static readonly Dictionary<(Color, byte), RadialGradientBrush> Glows = [];

    /// <summary>A soft round light of this colour, strongest in the middle, fading to nothing.</summary>
    private static Brush Glow(Color c, byte alpha)
    {
        if (Glows.TryGetValue((c, alpha), out var b)) return b;
        b = new RadialGradientBrush([new GradientStop(Color.FromArgb(alpha, c.R, c.G, c.B), 0), new GradientStop(Color.FromArgb((byte)(alpha * 0.45), c.R, c.G, c.B), 0.45), new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1)]);
        b.Freeze();
        return Glows[(c, alpha)] = b;
    }

    private static Color C(byte r, byte g, byte b) => Color.FromRgb(r, g, b);

    // ---- spring: a sakura branch reaching in from the corner, petals tumbling down, morning light

    private static readonly Brush[] PetalFills =
    [
        Gradient(C(0xFF, 0xF4, 0xF8), C(0xFF, 0xB7, 0xD0)), Gradient(C(0xFF, 0xFF, 0xFF), C(0xFF, 0xC9, 0xDC)), Gradient(C(0xFF, 0xE0, 0xEC), C(0xF4, 0x8F, 0xB6)),
    ];
    private static Brush Gradient(Color a, Color b) { var g = new LinearGradientBrush(a, b, 90); g.Freeze(); return g; }
    private static readonly Pen Bark = P(B(0xFF, 0x5B, 0x3A, 0x34), 2.2), Twig = P(B(0xFF, 0x6E, 0x47, 0x3E), 1.2);
    private static readonly SolidColorBrush Stamen = B(0xFF, 0xFF, 0xD3, 0x6E), StamenDark = B(0xFF, 0xE0, 0x6C, 0x8C);

    /// <summary>A five-petal blossom.</summary>
    private static void Blossom(DrawingContext dc, Point at, double r, double turn, Brush fill)
    {
        for (int i = 0; i < 5; i++)
        {
            double a = turn + i * 72;
            dc.PushTransform(new RotateTransform(a, at.X, at.Y));
            dc.DrawEllipse(fill, null, new Point(at.X, at.Y - r * 0.62), r * 0.5, r * 0.62);
            dc.Pop();
        }
        dc.DrawEllipse(StamenDark, null, at, r * 0.32, r * 0.32);
        for (int i = 0; i < 5; i++)
        {
            double a = (turn + 36 + i * 72) * Math.PI / 180;
            dc.DrawEllipse(Stamen, null, new Point(at.X + Math.Sin(a) * r * 0.42, at.Y - Math.Cos(a) * r * 0.42), r * 0.1, r * 0.1);
        }
    }

    private void DrawSpring(DrawingContext dc, double w, double h)
    {
        // morning light: pink low on the left, fresh green low on the right
        dc.DrawEllipse(Glow(C(0xFF, 0x9E, 0xC4), Compact ? (byte)0x30 : (byte)0x38), null, new Point(w * 0.12, h * 1.02), w * 0.45, h * (Compact ? 1.1 : 0.55));
        dc.DrawEllipse(Glow(C(0x9E, 0xE6, 0xA8), 0x22), null, new Point(w * 0.9, h * 1.05), w * 0.4, h * (Compact ? 1 : 0.4));
        // the branch from the top right corner, swaying a little (open only: folded, it would sit over the text)
        double s = Math.Clamp(h / 380, 0.5, 0.8);
        if (Compact) s = 0;
        dc.PushOpacity(0.8);
        dc.PushTransform(new RotateTransform(Math.Sin(_t * 0.7) * 1.6, w, 0));
        dc.PushTransform(new TranslateTransform(w, 0));
        dc.PushTransform(new ScaleTransform(s, s));
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(6, -4), false, false);
            c.BezierTo(new Point(-30, 8), new Point(-70, 4), new Point(-118, 22), true, true);
            c.BeginFigure(new Point(-52, 8), false, false);
            c.BezierTo(new Point(-62, 22), new Point(-70, 30), new Point(-84, 38), true, true);
            c.BeginFigure(new Point(-96, 14), false, false);
            c.BezierTo(new Point(-104, 4), new Point(-118, 0), new Point(-132, 2), true, true);
        }
        g.Freeze();
        dc.DrawGeometry(null, Bark, g);
        dc.DrawLine(Twig, new Point(-24, 4), new Point(-30, -6));
        foreach (var (x, y, r, turn, k) in new[] { (-20.0, 8.0, 7.0, 10.0, 0), (-44, 2, 6, 40, 1), (-60, 14, 8, 70, 2), (-84, 38, 7, 15, 0), (-100, 18, 6.5, 55, 1), (-118, 22, 7.5, 25, 2), (-132, 2, 5.5, 5, 1), (-74, 26, 5, 80, 0) })
            Blossom(dc, new Point(x, y), r, turn + Math.Sin(_t * 0.9 + x) * 4, PetalFills[k]);
        dc.Pop(); dc.Pop(); dc.Pop(); dc.Pop();
        // petals tumbling down: each turns over as it falls
        foreach (var b in _bits)
        {
            double flip = Math.Cos(b.Angle * Math.PI / 180);
            dc.PushTransform(new TranslateTransform(b.X * w, b.Y));
            dc.PushTransform(new RotateTransform(b.Phase * 50 + b.Angle * 0.3));
            dc.PushTransform(new ScaleTransform(Math.Max(0.15, Math.Abs(flip)), 1));
            dc.DrawEllipse(PetalFills[(int)(b.Hue * 3) % 3], null, new Point(0, 0), b.Size * 0.62, b.Size);
            dc.Pop(); dc.Pop(); dc.Pop();
        }
    }

    // ---- summer: a sunset over the sea, waves rolling in, the sun glittering on them

    private void DrawSummer(DrawingContext dc, double w, double h)
    {
        double sea = Compact ? h - 9 : h - Math.Clamp(h * 0.07, 14, 30);
        var sun = new Point(w * 0.84, sea + (Compact ? 2 : 5));
        // the evening sky: a warm glow round the sun, deeper colour above
        dc.DrawEllipse(Glow(C(0xFF, 0x9A, 0x4D), Compact ? (byte)0x55 : (byte)0x3A), null, sun, w * 0.42, (h - sea) * 3.2 + h * 0.12);
        dc.DrawEllipse(Glow(C(0xFF, 0x5E, 0x8A), 0x22), null, new Point(w * 0.35, sea), w * 0.5, h * 0.5);
        double sr = Compact ? 6 : Math.Clamp(h * 0.035, 8, 14);
        dc.DrawEllipse(Glow(C(0xFF, 0xE4, 0x9A), 0xFF), null, sun, sr * 2.2, sr * 2.2);
        dc.DrawEllipse(new SolidColorBrush(C(0xFF, 0xF0, 0xC8)), null, sun, sr, sr);
        // the sea: three bands of waves, the far ones lighter and slower
        for (int layer = 0; layer < 3; layer++)
        {
            double y0 = sea + layer * (h - sea) * 0.28, amp = Compact ? 0.8 + layer * 0.4 : 1.6 + layer * 1.3, len = 60 + layer * 30, speed = 0.6 + layer * 0.35;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(0, h + 2), true, true);
                for (double x = 0; x <= w + 6; x += 6)
                    c.LineTo(new Point(x, y0 + Math.Sin(x / len * 6.283 + _t * speed + layer * 1.7) * amp), true, true);
                c.LineTo(new Point(w + 6, h + 2), true, true);
            }
            g.Freeze();
            var fill = new LinearGradientBrush(
                Color.FromArgb((byte)(0x80 + layer * 0x28), (byte)(0x2E - layer * 0x08), (byte)(0x9C - layer * 0x18), (byte)(0xC8 - layer * 0x10)),
                Color.FromArgb(0xF0, 0x0B, 0x3A, 0x5E), 90);
            dc.DrawGeometry(fill, new Pen(new SolidColorBrush(Color.FromArgb((byte)(0x50 + layer * 0x20), 0xFF, 0xF2, 0xE0)), 0.9), g);
        }
        // the sun's road on the water: glints that twinkle
        int glints = Compact ? 7 : 16;
        for (int i = 0; i < glints; i++)
        {
            double tw = Math.Sin(_t * 2.4 + i * 1.9);
            if (tw < 0.2) continue;
            double x = sun.X + Math.Sin(i * 2.3) * (Compact ? 30 : 70) * (0.4 + (i % 4) * 0.2);
            double y = sea + 3 + (i % 5) * (h - sea - 4) / 5;
            double len = (Compact ? 2.2 : 3.6) * tw;
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(0xC0 * tw), 0xFF, 0xF4, 0xD8)), null, new Rect(x - len, y - 0.45, len * 2, 0.9));
        }
        // two gulls far away, gliding slowly
        if (!Compact)
            for (int i = 0; i < 2; i++)
            {
                double x = (w * 0.15 + _t * (9 + i * 4) + i * 120) % (w + 60) - 30, y = sea * (0.35 + i * 0.12) + Math.Sin(_t * 0.8 + i) * 4, f = Math.Sin(_t * 3 + i) * 1.6;
                var gull = new StreamGeometry();
                using (var c = gull.Open())
                {
                    c.BeginFigure(new Point(x - 6, y - 1 - f), false, false);
                    c.QuadraticBezierTo(new Point(x - 3, y - 3 - f), new Point(x, y), true, true);
                    c.QuadraticBezierTo(new Point(x + 3, y - 3 - f), new Point(x + 6, y - 1 - f), true, true);
                }
                gull.Freeze();
                dc.DrawGeometry(null, P(B(0x90, 0x3A, 0x2A, 0x3A), 1.1), gull);
            }
    }

    // ---- autumn: maple leaves tumbling down and gathering in the corners, warm low sunlight

    private static readonly Color[,] LeafTones =
    {
        { C(0xFF, 0x6A, 0x2C), C(0xC8, 0x2A, 0x1E) }, { C(0xFF, 0xB3, 0x3C), C(0xE0, 0x6A, 0x1A) },
        { C(0xFF, 0xD7, 0x5E), C(0xD9, 0x96, 0x24) }, { C(0xE8, 0x4A, 0x3A), C(0x9C, 0x1E, 0x24) },
    };
    private static readonly Brush[] LeafFills = Enumerable.Range(0, 4).Select(i => Gradient(LeafTones[i, 0], LeafTones[i, 1])).ToArray();
    private static readonly Pen LeafVein = P(B(0x60, 0x5A, 0x1E, 0x08), 0.5);
    private static Geometry? _maple, _mapleVeins;

    /// <summary>A maple leaf on a unit circle: five pointed lobes with small teeth, and its veins.</summary>
    private static (Geometry Leaf, Geometry Veins) Maple()
    {
        if (_maple != null) return (_maple, _mapleVeins!);
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            bool first = true;
            for (int i = 0; i <= 360; i += 3)
            {
                double a = (i - 90) * Math.PI / 180;
                double lobe = Math.Pow(Math.Abs(Math.Cos(2.5 * (i * Math.PI / 180))), 0.6);       // five lobes
                double teeth = 0.06 * Math.Abs(Math.Sin(i * Math.PI / 180 * 25));                 // a saw edge
                double r = (i is > 150 and < 210 ? 0.35 : 0.42 + 0.58 * lobe) - teeth;            // a notch at the stem
                var p = new Point(Math.Cos(a) * r, Math.Sin(a) * r);
                if (first) { c.BeginFigure(p, true, true); first = false; } else c.LineTo(p, true, true);
            }
        }
        g.Freeze();
        var v = new StreamGeometry();
        using (var c = v.Open())
        {
            foreach (double deg in new[] { -90.0, -18, 54, 126, 198 })
            {
                double a = deg * Math.PI / 180;
                c.BeginFigure(new Point(0, 0.05), false, false);
                c.LineTo(new Point(Math.Cos(a) * 0.85, Math.Sin(a) * 0.85 * (deg == -90 ? 1 : 0.95)), true, false);
            }
            c.BeginFigure(new Point(0, 0.05), false, false);
            c.LineTo(new Point(0.02, 0.55), true, false);   // the stem
        }
        v.Freeze();
        _maple = g; _mapleVeins = v;
        return (g, v);
    }

    private static void MapleLeaf(DrawingContext dc, double x, double y, double size, double angle, double flip, int tone)
    {
        var (leaf, veins) = Maple();
        dc.PushTransform(new TranslateTransform(x, y));
        dc.PushTransform(new RotateTransform(angle));
        dc.PushTransform(new ScaleTransform(size * Math.Max(0.18, Math.Abs(flip)), size));
        dc.DrawGeometry(LeafFills[tone % 4], null, leaf);
        dc.DrawGeometry(null, new Pen(LeafVein.Brush, LeafVein.Thickness / size), veins);
        dc.Pop(); dc.Pop(); dc.Pop();
    }

    private void DrawAutumn(DrawingContext dc, double w, double h)
    {
        // low golden sunlight from the upper left, with a couple of soft rays
        dc.DrawEllipse(Glow(C(0xFF, 0xB8, 0x4D), 0x40), null, new Point(w * 0.05, -h * 0.1), w * 0.55, h * (Compact ? 2.4 : 0.9));
        if (!Compact)
            foreach (var (a, wid) in new[] { (28.0, 0.10), (40.0, 0.07), (52.0, 0.05) })
            {
                double r = Math.Sqrt(w * w + h * h);
                var ray = new StreamGeometry();
                using (var c = ray.Open())
                {
                    c.BeginFigure(new Point(0, 0), true, true);
                    c.LineTo(new Point(Math.Cos((a - wid * 30) * Math.PI / 180) * r, Math.Sin((a - wid * 30) * Math.PI / 180) * r), true, true);
                    c.LineTo(new Point(Math.Cos((a + wid * 30) * Math.PI / 180) * r, Math.Sin((a + wid * 30) * Math.PI / 180) * r), true, true);
                }
                ray.Freeze();
                dc.PushOpacity(0.05 + 0.03 * Math.Sin(_t * 0.4 + a));
                dc.DrawGeometry(new LinearGradientBrush(Color.FromArgb(0xFF, 0xFF, 0xD9, 0x8A), Color.FromArgb(0, 0xFF, 0xD9, 0x8A), 35), null, ray);
                dc.Pop();
            }
        // leaves gathered in the bottom corners
        if (!Compact)
        {
            var pile = new Random(11);
            foreach (var cornerX in new[] { 0.0, w })
                for (int i = 0; i < 9; i++)
                {
                    double x = cornerX + (cornerX == 0 ? 1 : -1) * (4 + pile.NextDouble() * 46 - i * 1.5), y = h - 2 - pile.NextDouble() * (12 - i);
                    MapleLeaf(dc, x, y, 6 + pile.NextDouble() * 3, pile.NextDouble() * 360, 0.4 + pile.NextDouble() * 0.6, pile.Next(4));
                }
        }
        foreach (var b in _bits)
            MapleLeaf(dc, b.X * w, b.Y, b.Size, b.Angle, b.Resting ? 0.8 : Math.Cos(b.Angle * Math.PI / 90 + b.Phase), (int)(b.Hue * 4));
    }

    // ---- winter: a still night, soft snow and a few crystals, the northern lights, snowdrifts catching the light

    private static readonly Brush SnowSoft = Glow(C(0xFF, 0xFF, 0xFF), 0xF0);
    private static readonly Pen CrystalPen = P(B(0xD8, 0xF4, 0xFA, 0xFF), 0.7);
    private static readonly Brush DriftFill = Gradient(C(0xFF, 0xFF, 0xFF), C(0xC6, 0xD8, 0xF2));

    private void DrawWinter(DrawingContext dc, double w, double h)
    {
        // the northern lights: two slow ribbons near the top
        if (!Compact)
            for (int r = 0; r < 2; r++)
            {
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    double top(double x) => h * (0.08 + r * 0.07) + Math.Sin(x / w * 5 + _t * (0.25 + r * 0.1) + r) * h * 0.05;
                    c.BeginFigure(new Point(0, top(0)), true, true);
                    for (double x = 8; x <= w; x += 8) c.LineTo(new Point(x, top(x)), true, true);
                    for (double x = w; x >= 0; x -= 8) c.LineTo(new Point(x, top(x) + h * 0.16 + Math.Sin(x / w * 7 - _t * 0.3) * h * 0.03), true, true);
                }
                g.Freeze();
                var fill = new LinearGradientBrush(Color.FromArgb(0x28, (byte)(r == 0 ? 0x5C : 0x8A), 0xFF, (byte)(r == 0 ? 0xB8 : 0xE6)), Color.FromArgb(0, 0x5C, 0xC8, 0xFF), 90);
                dc.DrawGeometry(fill, null, g);
            }
        dc.DrawEllipse(Glow(C(0x8F, 0xC2, 0xFF), 0x26), null, new Point(w * 0.5, h * 1.05), w * 0.6, h * (Compact ? 1.2 : 0.5));
        // stars that twinkle
        var stars = new Random(5);
        int n = Compact ? 6 : 18;
        for (int i = 0; i < n; i++)
        {
            double x = stars.NextDouble() * w, y = stars.NextDouble() * h * (Compact ? 0.4 : 0.35), tw = 0.5 + 0.5 * Math.Sin(_t * (1 + stars.NextDouble()) + i);
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(0x30 + 0x90 * tw), 0xFF, 0xFF, 0xFF)), null, new Point(x, y), 0.6, 0.6);
        }
        // snowdrifts along the bottom, with a cold shine
        double bank = Compact ? 3.2 : Math.Clamp(h * 0.07, 10, 26);
        var drift = new StreamGeometry();
        using (var c = drift.Open())
        {
            c.BeginFigure(new Point(0, h + 1), true, true);
            for (double x = 0; x <= w + 6; x += 6)
                c.LineTo(new Point(x, h - bank * (0.55 + 0.25 * Math.Sin(x / w * 9.4 + 1) + 0.2 * Math.Sin(x / w * 23))), true, true);
            c.LineTo(new Point(w + 6, h + 1), true, true);
        }
        drift.Freeze();
        dc.DrawGeometry(DriftFill, new Pen(new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)), 0.8), drift);
        // the snow: soft flakes, and now and then a crystal turning slowly
        foreach (var b in _bits)
        {
            var p = new Point(b.X * w, b.Y);
            if (b.Size > 2.3)
            {
                double r = b.Size * 1.7;
                dc.PushTransform(new RotateTransform(b.Angle, p.X, p.Y));
                for (int i = 0; i < 3; i++)
                {
                    double a = i * Math.PI / 3;
                    Vector d = new(Math.Cos(a) * r, Math.Sin(a) * r), n2 = new(-d.Y * 0.28, d.X * 0.28);
                    dc.DrawLine(CrystalPen, p - d, p + d);
                    dc.DrawLine(CrystalPen, p + d * 0.55, p + d * 0.75 + n2); dc.DrawLine(CrystalPen, p + d * 0.55, p + d * 0.75 - n2);
                    dc.DrawLine(CrystalPen, p - d * 0.55, p - d * 0.75 + n2); dc.DrawLine(CrystalPen, p - d * 0.55, p - d * 0.75 - n2);
                }
                dc.Pop();
            }
            else dc.DrawEllipse(SnowSoft, null, p, b.Size * 1.5, b.Size * 1.5);
        }
    }

    // ---- liquid glass: colours drifting and blending under the glass, an iridescent rim, a specular sheen

    /// <summary>HSV (hue in degrees) to a colour with this alpha.</summary>
    private static Color Hsv(double hue, double sat, double val, byte alpha)
    {
        hue = ((hue % 360) + 360) % 360;
        double c = val * sat, x = c * (1 - Math.Abs(hue / 60 % 2 - 1)), m = val - c;
        (double r, double g, double b) = hue switch
        {
            < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x),
            < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x),
        };
        return Color.FromArgb(alpha, (byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    // the palette the blobs wander through: pink, magenta, violet, blue, cyan (no greens or browns: blends stay clean)
    private static readonly double[] LiquidHues = [335, 300, 265, 225, 192];

    private void DrawLiquid(DrawingContext dc, double w, double h)
    {
        // the glass itself (the bending and the colour fringe) is done on the backdrop picture, see MainWindow.LiquidGlass;
        // here only the light on it: a 1 px ring all round and a brighter specular line along the top, fading down the sides
        double radius = Math.Min(h / 2, 28);
        byte ring = (byte)(Light ? 0x59 : 0x2E), line = (byte)(Light ? 0x8C : 0x4D);
        var edge = new SolidColorBrush(Color.FromArgb(ring, 0xFF, 0xFF, 0xFF));
        var top = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(0, Math.Min(h * 0.6, 30)), MappingMode = BrushMappingMode.Absolute,
            GradientStops = { new GradientStop(Color.FromArgb(line, 0xFF, 0xFF, 0xFF), 0), new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1) },
        };
        var sheen = new LinearGradientBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 90);
        if (Outline != null)
        {
            // along the outline itself (the view is clipped to it, so the inner half of the line shows):
            // when the island stretches towards the cursor or its corners are made squarer, the rim goes with it
            dc.DrawGeometry(Compact ? sheen : null, new Pen(edge, 2), Outline);
            dc.DrawGeometry(null, new Pen(top, 3), Outline);
            if (!Compact) dc.DrawRectangle(sheen, null, new Rect(0, 0, w, Math.Min(h, 60)));   // open: the sheen stays near the top
            return;
        }
        dc.DrawRoundedRectangle(null, new Pen(edge, 1), new Rect(0.5, 0.5, w - 1, h - 1), radius - 0.5, radius - 0.5);
        dc.DrawRoundedRectangle(null, new Pen(top, 1.4), new Rect(0.8, 0.8, w - 1.6, h - 1.6), radius - 0.8, radius - 0.8);
        // a soft sheen on the upper part of the glass
        dc.DrawRoundedRectangle(sheen, null, new Rect(0, 0, w, Math.Min(h, Compact ? h : 60)), radius, radius);
    }

    // ---- shared: 4-petal geometric diamond star (matches BrandArt signature motif)

    private static readonly Dictionary<(long Rx, long Ry), Geometry> StarPetalCache = [];

    private static Geometry StarPetal(double rx, double ry)
    {
        var key = ((long)Math.Round(rx * 10), (long)Math.Round(ry * 10));
        if (StarPetalCache.TryGetValue(key, out var cached)) return cached;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(0, -ry), true, true);
            c.QuadraticBezierTo(new Point(rx * 0.52, -ry * 0.52), new Point(rx, 0), true, true);
            c.QuadraticBezierTo(new Point(rx * 0.52, ry * 0.52), new Point(0, ry), true, true);
            c.QuadraticBezierTo(new Point(-rx * 0.52, ry * 0.52), new Point(-rx, 0), true, true);
            c.QuadraticBezierTo(new Point(-rx * 0.52, -ry * 0.52), new Point(0, -ry), true, true);
        }
        g.Freeze();
        if (StarPetalCache.Count > 64) StarPetalCache.Clear();
        return StarPetalCache[key] = g;
    }

    // ---- LeFleur Light: pearlescent floral blush, botanical silk flourish & 4-petal couture star-flowers

    private static readonly Brush[] LeFleurPetals =
    [
        Gradient(C(0xFF, 0xFA, 0xFC), C(0xFF, 0x9E, 0xC6)),
        Gradient(C(0xFF, 0xF0, 0xF7), C(0xE0, 0x3E, 0x7B)),
        Gradient(C(0xF6, 0xEC, 0xFF), C(0xD8, 0xB4, 0xFE)),
    ];
    private static readonly Pen LeFleurStem = P(B(0x90, 0x8F, 0x3A, 0x5C), 1.4);
    private static readonly Pen LeFleurThin = P(B(0x70, 0xE0, 0x3E, 0x7B), 0.9);
    private static readonly Pen LeFleurGoldPen = P(B(0x7A, 0xF5, 0xC2, 0x6B), 0.85);
    private static readonly SolidColorBrush LeFleurGold = B(0xCC, 0xF5, 0xC2, 0x6B);
    private static readonly SolidColorBrush LeFleurCore = B(0xD8, 0xE0, 0x3E, 0x7B);
    private static readonly SolidColorBrush LeFleurPearl = B(0xEA, 0xFF, 0xFA, 0xFC);
    private static readonly Pen LeFleurRimPen = P(B(0x52, 0xFF, 0xF5, 0xFA), 1.4);

    private static void DrawFourPetalFlower(DrawingContext dc, Point at, double r, double deg, Brush fill, Brush? centerBrush = null, Pen? rim = null)
    {
        dc.PushTransform(new TranslateTransform(at.X, at.Y));
        dc.PushTransform(new RotateTransform(deg));
        dc.DrawGeometry(fill, rim, StarPetal(r, r));
        dc.DrawEllipse(centerBrush ?? LeFleurCore, null, new Point(0, 0), r * 0.22, r * 0.22);
        dc.Pop(); dc.Pop();
    }

    private static void DrawButterfly(DrawingContext dc, Point at, double size, double tiltDeg, double flap)
    {
        double wingScale = 0.36 + 0.64 * Math.Abs(flap);
        dc.PushTransform(new TranslateTransform(at.X, at.Y));
        dc.PushTransform(new RotateTransform(tiltDeg));
        dc.PushTransform(new ScaleTransform(wingScale, 1));
        for (int side = -1; side <= 1; side += 2)
        {
            dc.DrawEllipse(LeFleurPetals[1], LeFleurGoldPen, new Point(side * size * 0.55, -size * 0.28), size * 0.56, size * 0.42);
            dc.DrawEllipse(LeFleurPetals[2], LeFleurGoldPen, new Point(side * size * 0.40, size * 0.28), size * 0.40, size * 0.30);
        }
        dc.Pop();
        dc.DrawEllipse(LeFleurCore, null, new Point(0, 0), Math.Max(0.7, size * 0.12), size * 0.42);
        dc.Pop(); dc.Pop();
    }

    private void DrawLeFleur(DrawingContext dc, double w, double h)
    {
        // Smooth transition factor so artwork never snaps or vanishes while opening/closing
        double openK = Math.Clamp((h - 44.0) / 86.0, 0.0, 1.0);
        double capK = Math.Clamp(1.0 - openK * 1.15, 0.0, 1.0);

        // pearlescent floral gradients: rose blush upper-left + soft lavender glow lower-right + champagne warmth
        dc.DrawEllipse(Glow(C(0xFF, 0x9E, 0xC8), (byte)(0x38 + 0x0A * openK)), null, new Point(w * 0.14, h * 0.08), w * 0.45, h * (1.25 - 0.65 * openK));
        dc.DrawEllipse(Glow(C(0xD8, 0xB4, 0xFE), (byte)(0x30 + 0x0E * openK)), null, new Point(w * 0.88, h * 0.94), w * 0.42, h * (1.15 - 0.60 * openK));
        dc.DrawEllipse(Glow(C(0xFF, 0xF8, 0xFB), (byte)(0x2A + 0x0C * openK)), null, new Point(w * 0.5, 0), w * 0.55, h * (0.9 - 0.54 * openK));

        // top silk pearl sheen + luminous contour rim
        var pearlSheen = new LinearGradientBrush(Color.FromArgb((byte)(0x38 + 0x0E * openK), 0xFF, 0xFF, 0xFF), Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 90);
        if (Outline != null)
            dc.DrawGeometry(null, LeFleurRimPen, Outline);
        dc.DrawRectangle(pearlSheen, null, new Rect(0, 0, w, Math.Min(h * 0.45, 42)));

        // Compact / pill-cap botanical framing (always visible in folded pill, smoothly fades into expanded branches)
        if (capK > 0.02)
        {
            dc.PushOpacity(capK);
            // left cap: delicate curving stem + 5-petal blossom + sage leaf
            var lc = new StreamGeometry();
            using (var c = lc.Open())
            {
                c.BeginFigure(new Point(-1, h * 0.88), false, false);
                c.BezierTo(new Point(8, h * 0.52), new Point(18, h * 0.36), new Point(30, h * 0.24), true, true);
            }
            lc.Freeze();
            dc.DrawGeometry(null, LeFleurThin, lc);
            Blossom(dc, new Point(11, h * 0.46), 4.2, 18 + Math.Sin(_t * 0.8) * 4, LeFleurPetals[0]);
            dc.DrawEllipse(LeFleurPearl, LeFleurThin, new Point(25, h * 0.28), 1.6, 1.6);

            // right cap: 4-petal LeFleur star + miniature golden-rose blossom + bud
            var rc = new StreamGeometry();
            using (var c = rc.Open())
            {
                c.BeginFigure(new Point(w + 1, h * 0.16), false, false);
                c.BezierTo(new Point(w - 10, h * 0.42), new Point(w - 20, h * 0.62), new Point(w - 32, h * 0.78), true, true);
            }
            rc.Freeze();
            dc.DrawGeometry(null, LeFleurThin, rc);
            DrawFourPetalFlower(dc, new Point(w - 12, h * 0.46), 5.6, _t * 14, B(0xC8, 0xFF, 0xF5, 0xFA), LeFleurCore, LeFleurGoldPen);
            Blossom(dc, new Point(w - 24, h * 0.70), 3.4, -12, LeFleurPetals[1]);
            dc.Pop();
        }

        // Expanded & morphing full botanical flora, lace filigree arch, butterflies & blossoms
        if (openK > 0.02)
        {
            double s = Math.Clamp(h / 360.0, 0.48, 0.88) * (0.45 + 0.55 * openK);
            dc.PushOpacity(0.88 * openK);
            dc.PushTransform(new TranslateTransform(w, 0));
            dc.PushTransform(new RotateTransform(Math.Sin(_t * 0.65) * 1.4));
            dc.PushTransform(new ScaleTransform(s, s));

            var branch = new StreamGeometry();
            using (var c = branch.Open())
            {
                c.BeginFigure(new Point(4, -2), false, false);
                c.BezierTo(new Point(-26, 12), new Point(-62, 6), new Point(-106, 28), true, true);
                c.BeginFigure(new Point(-42, 10), false, false);
                c.BezierTo(new Point(-54, 24), new Point(-64, 34), new Point(-78, 44), true, true);
                c.BeginFigure(new Point(-78, 14), false, false);
                c.BezierTo(new Point(-92, 4), new Point(-110, 4), new Point(-124, 10), true, true);
            }
            branch.Freeze();
            dc.DrawGeometry(null, LeFleurStem, branch);

            // sage leaves along the stem
            foreach (var (lx, ly, la) in new[] { (-28.0, 12.0, -35.0), (-58, 16, 40), (-92, 10, -25) })
            {
                dc.PushTransform(new TranslateTransform(lx, ly));
                dc.PushTransform(new RotateTransform(la));
                dc.DrawEllipse(B(0x55, 0x9C, 0xD4, 0xA8), null, new Point(0, 0), 7.5, 2.8);
                dc.Pop(); dc.Pop();
            }

            // rich mix of 5-petal LeFleur camellias + 4-petal diamond star blossoms
            Blossom(dc, new Point(-24, 14), 8.2, 15 + Math.Sin(_t * 0.7) * 4, PetalFills[0]);
            DrawFourPetalFlower(dc, new Point(-56, 12), 9.0, 38 - Math.Sin(_t * 0.7) * 3, LeFleurPetals[2], LeFleurGold, LeFleurThin);
            Blossom(dc, new Point(-106, 28), 8.8, 22 + Math.Sin(_t * 0.9) * 3, PetalFills[2]);
            DrawFourPetalFlower(dc, new Point(-78, 44), 8.2, 45, LeFleurPetals[0], LeFleurCore, LeFleurGoldPen);
            DrawFourPetalFlower(dc, new Point(-124, 10), 6.8, 18, LeFleurPetals[1], LeFleurGold);

            dc.Pop(); dc.Pop(); dc.Pop(); dc.Pop();

            // bottom-left curving stem + 5-petal camellia & 4-petal star + pearl beads
            dc.PushOpacity(0.65 * openK);
            var bl = new StreamGeometry();
            using (var c = bl.Open())
            {
                c.BeginFigure(new Point(-2, h + 2), false, false);
                c.BezierTo(new Point(16, h - 22), new Point(36, h - 14), new Point(62, h - 30), true, true);
            }
            bl.Freeze();
            dc.DrawGeometry(null, LeFleurThin, bl);
            Blossom(dc, new Point(22, h - 19), 6.5 * s, 10, PetalFills[1]);
            DrawFourPetalFlower(dc, new Point(62, h - 30), 7.0 * s, 32, LeFleurPetals[0], LeFleurGold, LeFleurThin);
            dc.DrawEllipse(LeFleurPearl, LeFleurGoldPen, new Point(40, h - 19), 2.1, 2.1);
            dc.Pop();

            // champagne-gold filigree corner arc with pearl beads + couture watermark flower in lower-right
            dc.PushOpacity(0.55 * openK);
            var lace = new StreamGeometry();
            using (var c = lace.Open())
            {
                c.BeginFigure(new Point(w - 64, h - 4), false, false);
                c.QuadraticBezierTo(new Point(w - 18, h - 10), new Point(w - 5, h - 58), true, true);
            }
            lace.Freeze();
            dc.DrawGeometry(null, LeFleurGoldPen, lace);
            foreach (var (px, py) in new[] { (w - 46, h - 11), (w - 22, h - 22), (w - 11, h - 42) })
                dc.DrawEllipse(LeFleurPearl, LeFleurGoldPen, new Point(px, py), 1.8, 1.8);
            dc.Pop();

            dc.PushOpacity(0.24 * openK);
            DrawFourPetalFlower(dc, new Point(w - 28, h - 26), 22, _t * 6, B(0x80, 0xFF, 0xFA, 0xFC), B(0x90, 0xE0, 0x3E, 0x7B),
                P(B(0xAA, 0xE0, 0x3E, 0x7B), 0.9));
            dc.Pop();

            // twin fluttering rose-gold butterflies gently drifting near the corners
            dc.PushOpacity(0.75 * openK);
            DrawButterfly(dc, new Point(26 + Math.Sin(_t * 0.7) * 8, 28 + Math.Cos(_t * 0.9) * 5), 5.8,
                -18 + Math.Sin(_t * 1.1) * 10, Math.Sin(_t * 5.4));
            DrawButterfly(dc, new Point(w - 62 + Math.Cos(_t * 0.6) * 7, h - 44 + Math.Sin(_t * 0.8) * 6), 5.2,
                22 + Math.Cos(_t * 1.0) * 10, Math.Sin(_t * 5.0 + 1.4));
            dc.Pop();
        }

        // drifting silk petals & tiny champagne sparkles (always present across pill, morph & expanded)
        int idx = 0;
        foreach (var b in _bits)
        {
            double px = b.X * w, py = Math.Clamp(b.Y, -6, h + 6);
            if (idx++ % 4 == 0)
            {
                double tw = 0.4 + 0.6 * Math.Abs(Math.Sin(_t * 2.2 + b.Phase));
                dc.PushOpacity((0.45 + 0.2 * openK) * tw);
                DrawFourPetalFlower(dc, new Point(px, py), b.Size * 0.72, b.Angle * 0.25, LeFleurGold, B(0xFF, 0xFF, 0xFF, 0xFF));
                dc.Pop();
            }
            else
            {
                double flip = Math.Cos(b.Angle * Math.PI / 180);
                dc.PushOpacity(0.55 + 0.23 * openK);
                dc.PushTransform(new TranslateTransform(px, py));
                dc.PushTransform(new RotateTransform(b.Phase * 45 + b.Angle * 0.3));
                dc.PushTransform(new ScaleTransform(Math.Max(0.2, Math.Abs(flip)), 1));
                dc.DrawEllipse(LeFleurPetals[(int)(b.Hue * 3) % 3], null, new Point(0, 0), b.Size * 0.58, b.Size);
                dc.Pop(); dc.Pop(); dc.Pop(); dc.Pop();
            }
        }
    }

    // ---- LaRCorp Dark: crimson-obsidian core, biometric turquoise HUD brackets & rotating prism

    private static readonly SolidColorBrush LaRCyan = B(0xFF, 0x14, 0xD4, 0xC4);
    private static readonly SolidColorBrush LaRCyanSoft = B(0x66, 0x2D, 0xD4, 0xBF);
    private static readonly SolidColorBrush LaRCrimson = B(0xFF, 0xC8, 0x1E, 0x3A);
    private static readonly SolidColorBrush LaRDiamondFill = B(0x55, 0xC8, 0x1E, 0x3A);
    private static readonly Pen LaRCyanPen = P(B(0x78, 0x14, 0xD4, 0xC4), 1.0);
    private static readonly Pen LaRCrimsonPen = P(B(0x68, 0xC8, 0x1E, 0x3A), 1.0);
    private static readonly Pen LaRRimPen = P(B(0x42, 0x14, 0xD4, 0xC4), 1.2);
    private static readonly Pen LaRGridPen = P(B(0x28, 0x14, 0xD4, 0xC4), 0.7);
    private static readonly Brush LaRTopBevelCompact = CreateHorizontalGlow(0x3A, 0x14, 0xD4, 0xC4);
    private static readonly Brush LaRTopBevelExpanded = CreateHorizontalGlow(0x48, 0x14, 0xD4, 0xC4);

    private static Brush CreateHorizontalGlow(byte a, byte r, byte g, byte b)
    {
        var br = new LinearGradientBrush(Color.FromArgb(a, r, g, b), Color.FromArgb(0, r, g, b), 0);
        br.Freeze();
        return br;
    }

    private void DrawLaRCorp(DrawingContext dc, double w, double h)
    {
        double openK = Math.Clamp((h - 44.0) / 86.0, 0.0, 1.0);
        double capK = Math.Clamp(1.0 - openK * 1.15, 0.0, 1.0);

        // deep burgundy glow bottom-left + electric turquoise glow upper-right
        dc.DrawEllipse(Glow(C(0xC8, 0x1E, 0x3A), (byte)(0x38 + 0x0A * openK)), null, new Point(w * 0.10, h * 0.96), w * 0.48, h * (1.3 - 0.65 * openK));
        dc.DrawEllipse(Glow(C(0x14, 0xD4, 0xC4), (byte)(0x2A + 0x08 * openK)), null, new Point(w * 0.90, h * 0.08), w * 0.42, h * (1.15 - 0.63 * openK));

        // top cyan razor sheen & subtle outline rim
        if (Outline != null)
            dc.DrawGeometry(null, LaRRimPen, Outline);
        dc.DrawRectangle(openK > 0.5 ? LaRTopBevelExpanded : LaRTopBevelCompact, null, new Rect(0, 0, w, 1.5));

        double pulse = 0.5 + 0.5 * Math.Sin(_t * 2.4);

        // Compact / pill-cap HUD brackets & rotating micro-reactor (always visible in pill, fades smoothly as full HUD expands)
        if (capK > 0.02)
        {
            dc.PushOpacity(capK);
            var lCap = new StreamGeometry();
            using (var c = lCap.Open())
            {
                c.BeginFigure(new Point(8, h * 0.72), false, false);
                c.LineTo(new Point(8, h * 0.34), true, true);
                c.LineTo(new Point(13, h * 0.24), true, true);
                c.LineTo(new Point(28, h * 0.24), true, true);
            }
            lCap.Freeze();
            dc.DrawGeometry(null, LaRCrimsonPen, lCap);
            dc.DrawEllipse(B((byte)(0x70 + 0x70 * pulse), 0xC8, 0x1E, 0x3A), null, new Point(28, h * 0.24), 1.3, 1.3);

            DrawFourPetalFlower(dc, new Point(w - 13, h * 0.5), 5.0, _t * 20, LaRCyanSoft, LaRCyan, LaRCrimsonPen);
            dc.Pop();
        }

        if (openK > 0.02)
        {
            dc.PushOpacity(openK);
            // top-left precision circuit trace & chamfered HUD bracket
            var tl = new StreamGeometry();
            using (var c = tl.Open())
            {
                c.BeginFigure(new Point(12, 26), false, false);
                c.LineTo(new Point(12, 16), true, true);
                c.LineTo(new Point(18, 10), true, true);
                c.LineTo(new Point(46, 10), true, true);
                c.BeginFigure(new Point(22, 16), false, false);
                c.LineTo(new Point(36, 16), true, true);
                c.LineTo(new Point(42, 22), true, true);
            }
            tl.Freeze();
            dc.DrawGeometry(null, LaRCyanPen, tl);
            dc.DrawEllipse(B((byte)(0x70 + 0x70 * pulse), 0x14, 0xD4, 0xC4), null, new Point(46, 10), 1.6, 1.6);

            // subtle diagonal lattice in upper-right corner
            var grid = new StreamGeometry();
            using (var c = grid.Open())
            {
                for (int i = 0; i < 4; i++)
                {
                    double off = 14 + i * 11;
                    c.BeginFigure(new Point(w - off, 0), false, false);
                    c.LineTo(new Point(w, off), true, true);
                }
            }
            grid.Freeze();
            dc.DrawGeometry(null, LaRGridPen, grid);

            // bottom-left crimson HUD underline
            var bl = new StreamGeometry();
            using (var c = bl.Open())
            {
                c.BeginFigure(new Point(12, h - 20), false, false);
                c.LineTo(new Point(12, h - 11), true, true);
                c.LineTo(new Point(58, h - 11), true, true);
                c.LineTo(new Point(64, h - 16), true, true);
            }
            bl.Freeze();
            dc.DrawGeometry(null, LaRCrimsonPen, bl);
            dc.DrawEllipse(B((byte)(0x60 + 0x60 * pulse), 0xC8, 0x1E, 0x3A), null, new Point(64, h - 16), 1.5, 1.5);

            // lower-right LaRCorp rotating reactor emblem (matches BrandArt icon)
            var core = new Point(w - 28, h - 26);
            double rOuter = Math.Clamp(h * 0.08, 11, 18) * (0.55 + 0.45 * openK);

            // rotating segmented turquoise outer arcs
            dc.PushTransform(new TranslateTransform(core.X, core.Y));
            dc.PushTransform(new RotateTransform(_t * 18));
            for (int seg = 0; seg < 3; seg++)
            {
                double a0 = seg * 120 * Math.PI / 180;
                double a1 = (seg * 120 + 70) * Math.PI / 180;
                var arc = new StreamGeometry();
                using (var c = arc.Open())
                {
                    c.BeginFigure(new Point(Math.Cos(a0) * rOuter, Math.Sin(a0) * rOuter), false, false);
                    c.ArcTo(new Point(Math.Cos(a1) * rOuter, Math.Sin(a1) * rOuter), new Size(rOuter, rOuter), 0, false, SweepDirection.Clockwise, true, true);
                }
                arc.Freeze();
                dc.DrawGeometry(null, LaRCyanPen, arc);
            }
            dc.Pop();

            // counter-rotating crimson inner ring
            dc.PushTransform(new RotateTransform(-_t * 24));
            double rInner = rOuter * 0.68;
            for (int seg = 0; seg < 2; seg++)
            {
                double a0 = seg * 180 * Math.PI / 180;
                double a1 = (seg * 180 + 110) * Math.PI / 180;
                var arc = new StreamGeometry();
                using (var c = arc.Open())
                {
                    c.BeginFigure(new Point(Math.Cos(a0) * rInner, Math.Sin(a0) * rInner), false, false);
                    c.ArcTo(new Point(Math.Cos(a1) * rInner, Math.Sin(a1) * rInner), new Size(rInner, rInner), 0, false, SweepDirection.Clockwise, true, true);
                }
                arc.Freeze();
                dc.DrawGeometry(null, LaRCrimsonPen, arc);
            }
            dc.Pop();

            // central crimson-turquoise prism diamond
            dc.PushOpacity(0.65);
            dc.DrawGeometry(LaRDiamondFill, LaRCyanPen, StarPetal(rInner * 0.72, rInner * 0.72));
            dc.DrawEllipse(B((byte)(0xA0 + 0x55 * pulse), 0x14, 0xD4, 0xC4), null, new Point(0, 0), 2.1, 2.1);
            dc.Pop();
            dc.Pop();
            dc.Pop();
        }

        // upward-drifting crimson & turquoise sparks (always present)
        int i2 = 0;
        foreach (var b in _bits)
        {
            bool cyan = (i2++ & 1) == 0;
            var p = new Point(b.X * w, Math.Clamp(b.Y, -6, h + 6));
            double fade = 0.45 + 0.45 * Math.Sin(_t * 2.5 + b.Phase);
            var col = cyan ? C(0x14, 0xD4, 0xC4) : C(0xE1, 0x1D, 0x48);
            dc.DrawEllipse(Glow(col, (byte)((0x60 + 0x30 * openK) * fade)), null, p, b.Size * 2.2, b.Size * 2.2);
            dc.DrawEllipse(B((byte)(0xB0 * fade), col.R, col.G, col.B), null, p, b.Size * 0.65, b.Size * 0.65);
        }
    }
}
