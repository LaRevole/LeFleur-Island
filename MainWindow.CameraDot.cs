using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Standalone green camera indicator circle placed beside the island whenever any app is actively using the webcam
/// (driven by <see cref="PrivacyMonitor"/>). Hovering reveals the name(s) of the app(s) accessing the camera.
/// </summary>
public partial class MainWindow
{
    private Border? _camSideHost;
    private Border? _camSideTooltip;
    private TextBlock? _camSideTooltipText;
    private Ellipse? _camSideGlow;
    private bool _camSideShown;
    private bool _camSideHovered;
    private string _camSideApps = "";
    private readonly CameraActivityMonitor _cameraMonitor = new();

    private void InitCameraMonitor()
    {
        _cameraMonitor.Changed += () => Dispatcher.BeginInvoke(UpdateCameraSideDot);
        _cameraMonitor.Start();
    }

    internal static string FormatCameraApps(IReadOnlyList<string> apps)
    {
        if (apps.Count == 0) return "";
        return string.Join(", ", apps.Where(a => !string.IsNullOrWhiteSpace(a)).Distinct(StringComparer.OrdinalIgnoreCase));
    }

    private void UpdateCameraSideDot()
    {
        var merged = _privacy.Camera.Concat(_cameraMonitor.ActiveApps).ToList();
        string apps = FormatCameraApps(merged);
        bool want = _settings.ShowCameraSideDot && apps.Length > 0 && !_hidden && !_fullscreenHidden && IsLoaded;
        // Avoid duplicating inside the folded pill when the external circle is shown
        CamDot.Visibility = !_settings.ShowCameraSideDot && apps.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        if (!want)
        {
            if (_camSideShown) FadeCameraSideDot(false);
            if (_camSideTooltip != null) _camSideTooltip.Visibility = Visibility.Collapsed;
            _camSideHovered = false;
            return;
        }

        EnsureCameraSideDot();
        _camSideApps = apps;
        _camSideTooltipText!.Text = "📷 " + apps;

        double glowAlpha = 0.45 + 0.35 * Math.Sin(_tickCount * 0.7);
        _camSideGlow!.Opacity = glowAlpha;

        if (!PlaceBeside(_camSideHost!, SideTaken, allowLeftFallback: true))
        {
            if (_camSideShown) FadeCameraSideDot(false);
            return;
        }
        PlaceCameraTooltip();
        if (!_camSideShown) FadeCameraSideDot(true);
    }

    private void EnsureCameraSideDot()
    {
        if (_camSideHost != null) return;
        if (_sideLayer == null)
        {
            _sideLayer = new Canvas { Opacity = _invulnerable ? InvulnerableAlpha : 1.0, IsHitTestVisible = !_invulnerable };
            Root.Children.Add(_sideLayer);
        }

        var dotColor = Color.FromRgb(0x30, 0xD1, 0x58);
        _camSideGlow = new Ellipse
        {
            Width = 18,
            Height = 18,
            Fill = new RadialGradientBrush(Color.FromArgb(0x90, dotColor.R, dotColor.G, dotColor.B), Color.FromArgb(0, dotColor.R, dotColor.G, dotColor.B)),
            IsHitTestVisible = false,
        };
        var core = new Ellipse
        {
            Width = 9,
            Height = 9,
            Fill = new SolidColorBrush(dotColor),
            Stroke = new SolidColorBrush(Color.FromArgb(0xAA, 0xFF, 0xFF, 0xFF)),
            StrokeThickness = 0.8,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var dotGrid = new Grid { Width = 20, Height = 20 };
        dotGrid.Children.Add(_camSideGlow);
        dotGrid.Children.Add(core);

        _camSideHost = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            BorderThickness = new Thickness(1),
            Child = dotGrid,
            Opacity = 0,
            Visibility = Visibility.Collapsed,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new ScaleTransform(0.6, 0.6),
            Background = Brushes.Transparent,
        };
        _camSideHost.SetResourceReference(Border.BackgroundProperty, "IslandBg");
        _camSideHost.SetResourceReference(Border.BorderBrushProperty, "GlassRim");

        _camSideTooltipText = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 220,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _camSideTooltipText.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
        _camSideTooltip = new Border
        {
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(8, 3, 8, 3),
            BorderThickness = new Thickness(1),
            Child = _camSideTooltipText,
            Opacity = 0,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        _camSideTooltip.SetResourceReference(Border.BackgroundProperty, "IslandBg");
        _camSideTooltip.SetResourceReference(Border.BorderBrushProperty, "GlassRim");

        _camSideHost.MouseEnter += (_, _) =>
        {
            _camSideHovered = true;
            if (_camSideApps.Length == 0) return;
            PlaceCameraTooltip();
            _camSideTooltip.Visibility = Visibility.Visible;
            _camSideTooltip.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(140)));
        };
        _camSideHost.MouseLeave += (_, _) =>
        {
            _camSideHovered = false;
            var anim = new DoubleAnimation(0, TimeSpan.FromMilliseconds(140));
            anim.Completed += (_, _) => { if (!_camSideHovered && _camSideTooltip != null) _camSideTooltip.Visibility = Visibility.Collapsed; };
            _camSideTooltip.BeginAnimation(OpacityProperty, anim);
        };

        _sideLayer.Children.Add(_camSideHost);
        _sideLayer.Children.Add(_camSideTooltip);
    }

    private void PlaceCameraTooltip()
    {
        if (_camSideHost == null || _camSideTooltip == null) return;
        _camSideTooltip.LayoutTransform = Island.LayoutTransform;
        _camSideTooltip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double dotLeft = Canvas.GetLeft(_camSideHost);
        double dotTop = Canvas.GetTop(_camSideHost);
        double dotW = _camSideHost.Width * UiScale;
        double dotH = _camSideHost.Height * UiScale;
        double tipW = _camSideTooltip.DesiredSize.Width;
        double tipH = _camSideTooltip.DesiredSize.Height;

        double x = dotLeft + dotW + 6;
        if (x + tipW > Root.ActualWidth - 4)
            x = Math.Max(4, dotLeft - tipW - 6);
        Canvas.SetLeft(_camSideTooltip, x);
        Canvas.SetTop(_camSideTooltip, dotTop + Math.Max(0, (dotH - tipH) / 2));
    }

    private void FadeCameraSideDot(bool show)
    {
        if (_camSideHost == null) return;
        _camSideShown = show;
        if (show) _camSideHost.Visibility = Visibility.Visible;
        var fade = new DoubleAnimation(show ? 1 : 0, TimeSpan.FromMilliseconds(show ? 180 : 140));
        if (!show) fade.Completed += (_, _) => { if (!_camSideShown && _camSideHost != null) _camSideHost.Visibility = Visibility.Collapsed; };
        _camSideHost.BeginAnimation(OpacityProperty, fade);
        var pop = new DoubleAnimation(show ? 1 : 0.65, TimeSpan.FromMilliseconds(show ? 260 : 140));
        var st = (ScaleTransform)_camSideHost.RenderTransform;
        st.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        st.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
    }
}
