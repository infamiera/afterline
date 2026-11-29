// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace Afterline;

// Custom window border: a slim title bar with the program name and minimize, maximize and close buttons.
// WindowChrome keeps edge resizing, dragging, snapping, double-click maximize and the window shadow.
// Rounded corners for every window the app opens, popups and dialogs included (Windows 11 and later; ignored elsewhere).
internal static class RoundedCorners
{
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;
    private static int ColorRef(byte r, byte g, byte b) => r | (g << 8) | (b << 16);
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    internal static void Install() => EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, args) =>
    {
        if (sender is not Window window || !OperatingSystem.IsWindows()) return;
        try
        {
            var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            int round = 2, dark = 1, border = ColorRef(0x26, 0x26, 0x2A), caption = ColorRef(0x09, 0x09, 0x0A), text = ColorRef(0xFA, 0xFA, 0xFB);
            // Dark frame colors for active and inactive windows, so nothing flashes white or shows a light border.
            _ = DwmSetWindowAttribute(handle, DwmwaWindowCornerPreference, ref round, sizeof(int));
            _ = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
            _ = DwmSetWindowAttribute(handle, DwmwaCaptionColor, ref caption, sizeof(int));
            _ = DwmSetWindowAttribute(handle, DwmwaTextColor, ref text, sizeof(int));
            _ = DwmSetWindowAttribute(handle, DwmwaBorderColor, ref border, sizeof(int));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
    }));
}

internal sealed partial class PrivateCaptureWindow
{
    internal const double TitleBarHeight = 34;
    private Grid? _shell;
    private Button? _maximizeButton;

    internal Button MinimizeButton { get; } = new();
    internal Button MaximizeButton => _maximizeButton!;
    internal Button CloseButton { get; } = new();
    internal TextBlock TitleBarName { get; } = new() { Text = "AFTERLINE" };

    // Wraps the existing layout under a title bar. The window keeps its Title for the taskbar.
    private Grid BuildChromeShell(UIElement content)
    {
        WindowStyle = WindowStyle.SingleBorderWindow;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = TitleBarHeight,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false
        });
        var shell = new Grid { Background = (Brush)FindResource("Bg") };
        shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(TitleBarHeight) });
        shell.RowDefinitions.Add(new RowDefinition());

        var bar = new DockPanel { Background = (Brush)FindResource("TitleBar") };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(buttons, Dock.Right);
        MinimizeButton.Content = ""; MinimizeButton.Click += (_, _) => WindowState = WindowState.Minimized;
        _maximizeButton = new Button { Content = "" };
        _maximizeButton.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        CloseButton.Content = ""; CloseButton.Click += (_, _) => Close();
        MinimizeButton.Style = _maximizeButton.Style = (Style)FindResource("CaptionButton");
        CloseButton.Style = (Style)FindResource("CaptionCloseButton");
        foreach (Button caption in new[] { MinimizeButton, _maximizeButton, CloseButton })
        {
            WindowChrome.SetIsHitTestVisibleInChrome(caption, true);
            buttons.Children.Add(caption);
        }
        bar.Children.Add(buttons);
        TitleBarName.FontSize = 12; TitleBarName.FontWeight = FontWeights.SemiBold; TitleBarName.VerticalAlignment = VerticalAlignment.Center; TitleBarName.Margin = new Thickness(14, 0, 0, 0);
        bar.Children.Add(TitleBarName);
        var barBorder = new Border { Child = bar, BorderBrush = (Brush)FindResource("Border"), BorderThickness = new Thickness(0, 0, 0, 1) };
        shell.Children.Add(barBorder);
        Grid.SetRow((FrameworkElement)content, 1);
        shell.Children.Add(content);
        _shell = shell;
        StateChanged += (_, _) => UpdateMaximizeState();
        return shell;
    }

    // A borderless maximized window overhangs the screen by the resize border; pad it back in and swap the glyph.
    private void UpdateMaximizeState()
    {
        bool maximized = WindowState == WindowState.Maximized;
        if (_maximizeButton is not null) _maximizeButton.Content = maximized ? "" : "";
        if (_shell is not null) _shell.Margin = maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
    }

    private static ImageSource? LoadLogo()
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri("pack://application:,,,/Assets/Afterline-Logo.png", UriKind.Absolute);
            image.DecodePixelHeight = 192;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException or InvalidOperationException) { return null; }
    }
}
