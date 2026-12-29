using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace DynamicIsland.Services;

/// <summary>
/// Renders a compact color-coded RAM usage percentage tray icon using GDI+ with strict handle cleanup.
/// Zero PDH/WMI overhead — consumes <see cref="MemoryCleanerService.MemorySnapshot"/>.
/// </summary>
public static class RamTrayIconService
{
    public static string GetBadgeColorHex(int percent) =>
        percent >= 90 ? "#FF453A" :
        percent >= 70 ? "#FF9F0A" :
        "#30D158";

    public static string FormatTooltip(MemoryCleanerService.MemorySnapshot snap)
    {
        if (snap.TotalBytes == 0) return L.T("ОЗУ: —");
        var text = L.F("ОЗУ: {0:0.0} / {1:0} ГБ ({2}%)\nКлик — очистить", snap.UsedGb, snap.TotalGb, snap.Percent);
        // NotifyIcon.Text limit on Windows is 127 chars (older shells: 63 chars).
        return text.Length > 63 ? L.F("ОЗУ: {0}% ({1:0.0}/{2:0} ГБ)", snap.Percent, snap.UsedGb, snap.TotalGb) : text;
    }

    public static Icon RenderPercentIcon(int percent, Size size)
    {
        int w = Math.Clamp(size.Width, 16, 48);
        int h = Math.Clamp(size.Height, 16, 48);
        int clamped = Math.Clamp(percent, 0, 99);
        var color = ColorTranslator.FromHtml(GetBadgeColorHex(percent));

        using var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);

            int r = Math.Max(3, w / 4);
            using (var path = RoundedRect(new RectangleF(0.5f, 0.5f, w - 1f, h - 1f), r))
            using (var bg = new SolidBrush(Color.FromArgb(230, 18, 18, 22)))
            using (var pen = new Pen(color, Math.Max(1.2f, w / 12f)))
            {
                g.FillPath(bg, path);
                g.DrawPath(pen, path);
            }

            string text = clamped.ToString();
            float fontSize = w >= 24 ? w * 0.44f : (text.Length >= 2 ? 7.4f : 8.8f);
            using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Point);
            using var fg = new SolidBrush(color);
            using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(text, font, fg, new RectangleF(0, 0.5f, w, h), fmt);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath RoundedRect(RectangleF rect, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
