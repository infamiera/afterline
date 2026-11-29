// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Afterline;

// "Not working? Find out why": static help text and links only. It reads no capture state and changes nothing.
internal sealed partial class PrivateCaptureWindow
{
    private Window? _helpWindow;

    internal static readonly string[] HelpSteps =
    {
        "Join a server and make sure the chat is showing.",
        "Close any other chat logger. Only one can run.",
        "Run FiveM and Afterline the same way, both normal or both as administrator.",
        "Restart Afterline while FiveM is open."
    };

    // The small line under the status dot.
    private TextBlock BuildHelpLine()
    {
        var link = new Hyperlink(new Run("Find out why")) { Foreground = (Brush)FindResource("Text"), TextDecorations = TextDecorations.Underline };
        link.Click += (_, _) => { if (!_leanClosing) OpenHelpWindow().Show(); };
        var line = new TextBlock { Style = (Style)FindResource("MutedSmall"), Margin = new Thickness(20, 4, 0, 0) };
        line.Inlines.Add(new Run("Not working? "));
        line.Inlines.Add(link);
        return line;
    }

    internal Window OpenHelpWindow()
    {
        if (_helpWindow is not null) { _helpWindow.Activate(); return _helpWindow; }
        var window = new Window
        {
            Title = "Chat not connecting?", Owner = this, Width = 420, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Background = (Brush)FindResource("Bg"), Foreground = (Brush)FindResource("Text")
        };
        var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        window.Content = panel;
        panel.Children.Add(new TextBlock { Text = "Try these, in order:", Style = (Style)FindResource("MutedSmall"), FontSize = 12, Margin = new Thickness(0, 0, 0, 8) });
        for (int i = 0; i < HelpSteps.Length; i++)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var number = new TextBlock { Text = (i + 1).ToString(), Style = (Style)FindResource("MutedSmall"), FontSize = 12, Width = 22 };
            DockPanel.SetDock(number, Dock.Left);
            row.Children.Add(number);
            row.Children.Add(new TextBlock { Text = HelpSteps[i], TextWrapping = TextWrapping.Wrap, FontSize = 13 });
            panel.Children.Add(row);
        }
        panel.Children.Add(new Border { Height = 1, Background = (Brush)FindResource("Border"), Margin = new Thickness(0, 12, 0, 12) });
        var footer = new DockPanel();
        var close = new Button { Content = "Close", Height = ButtonHeight, Padding = ButtonPadding };
        close.Click += (_, _) => window.Close();
        DockPanel.SetDock(close, Dock.Right);
        footer.Children.Add(close);
        var report = new Hyperlink(new Run("Report an issue")) { NavigateUri = IssuesUri, Foreground = (Brush)FindResource("Text") };
        report.RequestNavigate += (_, e) =>
        {
            e.Handled = true;
            try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        };
        var still = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Style = (Style)FindResource("MutedSmall") };
        still.Inlines.Add(new Run("Still stuck? "));
        still.Inlines.Add(report);
        footer.Children.Add(still);
        panel.Children.Add(footer);
        window.Closed += (_, _) => _helpWindow = null;
        _helpWindow = window;
        return window;
    }
}
