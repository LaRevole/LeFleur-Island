using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// "Cat / Cleaning Mode" keyboard lock UI inside the System tab plus an always-on-top floating unlock pill.
/// </summary>
public partial class MainWindow
{
    private readonly KeyboardLockService _keyboardLock = new();
    private Window? _kbLockOverlay;

    private void InitKeyboardLock()
    {
        _keyboardLock.Changed += locked => Dispatcher.BeginInvoke(() =>
        {
            RefreshKeyboardLockUi();
            if (locked) ShowKeyboardLockOverlay();
            else CloseKeyboardLockOverlay();
        });
        _keyboardLock.UnlockRequested += () => Dispatcher.BeginInvoke(() =>
        {
            _keyboardLock.Unlock();
            ShowToast("\uE785", L.T("Клавиатура разблокирована"), null);
        });
        RefreshKeyboardLockUi();
    }

    private void RefreshKeyboardLockUi()
    {
        if (KbLockToggle == null || KbLockStatus == null) return;
        bool locked = _keyboardLock.IsLocked;
        KbLockToggle.IsChecked = locked;
        if (locked)
        {
            KbLockStatus.Text = L.T("Заблокирована · Esc ×5 или клик");
            KbLockStatus.SetResourceReference(TextBlock.ForegroundProperty, "Warm");
        }
        else
        {
            KbLockStatus.Text = L.T("Для чистки или кота на клавишах");
            KbLockStatus.SetResourceReference(TextBlock.ForegroundProperty, "Fg3");
        }
    }

    private void KbLockToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_keyboardLock.IsLocked)
        {
            _keyboardLock.Unlock();
        }
        else
        {
            if (!_keyboardLock.Lock())
                ShowToast("\uE783", L.T("Не удалось заблокировать клавиатуру"), null);
        }
        RefreshKeyboardLockUi();
    }

    private void ShowKeyboardLockOverlay()
    {
        if (_kbLockOverlay != null) return;

        var icon = new TextBlock
        {
            Text = "\uE72E",
            FontFamily = (FontFamily)FindResource("IconFont"),
            FontSize = 15,
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
        };
        var title = new TextBlock
        {
            Text = L.T("Клавиатура заблокирована"),
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
        };
        var sub = new TextBlock
        {
            Text = L.T("Нажмите «Разблокировать» или Esc ×5"),
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF)),
        };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        text.Children.Add(title);
        text.Children.Add(sub);

        var unlockBtn = new Button
        {
            Content = L.T("Разблокировать"),
            Padding = new Thickness(14, 7, 14, 7),
            Cursor = Cursors.Hand,
            Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)),
            FontWeight = FontWeights.SemiBold,
            BorderThickness = new Thickness(0),
        };
        unlockBtn.Style = (Style)FindResource("AccentPill");
        unlockBtn.Click += (_, _) =>
        {
            _keyboardLock.Unlock();
            ShowToast("\uE785", L.T("Клавиатура разблокирована"), null);
        };

        var row = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(unlockBtn, Dock.Right);
        row.Children.Add(icon);
        row.Children.Add(unlockBtn);
        row.Children.Add(text);

        var card = new Border
        {
            CornerRadius = new CornerRadius(22),
            Padding = new Thickness(16, 12, 12, 12),
            Background = new SolidColorBrush(Color.FromArgb(0xEB, 0x16, 0x16, 0x1C)),
            BorderThickness = new Thickness(1.2),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0x9F, 0x0A)),
            Child = row,
        };

        var wa = SystemParameters.WorkArea;
        var win = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            Topmost = true,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.WidthAndHeight,
            Title = "LeFleur Island keyboard lock",
            Content = card,
        };
        win.Loaded += (_, _) =>
        {
            win.Left = wa.Left + (wa.Width - win.ActualWidth) / 2;
            win.Top = wa.Top + 88;
        };
        win.Closed += (_, _) =>
        {
            if (ReferenceEquals(_kbLockOverlay, win)) _kbLockOverlay = null;
        };
        _kbLockOverlay = win;
        win.Show();
    }

    private void CloseKeyboardLockOverlay()
    {
        var w = _kbLockOverlay;
        _kbLockOverlay = null;
        w?.Close();
    }
}
