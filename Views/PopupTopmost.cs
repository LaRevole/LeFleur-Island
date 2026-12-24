using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland.Views;

/// <summary>
/// Attached behavior for <c>SoftCombo</c> popups so floating dropdowns stay above the always-on-top island
/// and notify <see cref="MainWindow"/> to pause auto-collapse / Z-order reassertion while open.
/// </summary>
public static class PopupTopmost
{
    private static readonly HashSet<Popup> OpenPopups = [];

    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(PopupTopmost), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject obj) => (bool)obj.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject obj, bool value) => obj.SetValue(EnabledProperty, value);

    public static event Action<bool>? StateChanged;

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Popup popup) return;
        if ((bool)e.NewValue)
        {
            popup.Opened += OnOpened;
            popup.Closed += OnClosed;
            popup.Unloaded += OnUnloaded;
        }
        else
        {
            popup.Opened -= OnOpened;
            popup.Closed -= OnClosed;
            popup.Unloaded -= OnUnloaded;
            Release(popup);
        }
    }

    private static void OnOpened(object? sender, EventArgs e)
    {
        if (sender is not Popup popup) return;
        if (OpenPopups.Add(popup))
            StateChanged?.Invoke(true);
        if (popup.Child != null && PresentationSource.FromVisual(popup.Child) is HwndSource src)
            Native.KeepTopmost(src.Handle);
    }

    private static void OnClosed(object? sender, EventArgs e)
    {
        if (sender is Popup popup) Release(popup);
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is Popup popup) Release(popup);
    }

    private static void Release(Popup popup)
    {
        if (OpenPopups.Remove(popup))
            StateChanged?.Invoke(false);
    }
}
