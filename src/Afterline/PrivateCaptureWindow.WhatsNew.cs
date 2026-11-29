// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Afterline.Services;

namespace Afterline;

// The What's new window after an update (see Services/WhatsNew.cs). It waits while the window is in the tray or minimized.
internal sealed partial class PrivateCaptureWindow
{
    internal static readonly Uri ChangelogUri = new("https://github.com/infamiera/afterline/blob/main/CHANGELOG.md");
    // Replaced in tests.
    internal Action<WhatsNewEntry>? WhatsNewPresenter;
    internal Func<string?> ChangelogText = WhatsNew.EmbeddedText;
    private WhatsNewEntry? _whatsNewPending;

    internal void QueueWhatsNew()
    {
        if (_leanSession.PrivateProfile is not { } profile) return;
        string current = UpdateCurrentVersion();
        string? text = ChangelogText();
        _whatsNewPending = WhatsNew.Pending(profile, current, text);
        // Nothing to show for this version: record it so the next update is compared with it.
        if (_whatsNewPending is null) { WhatsNew.Take(profile, current, text); return; }
        void Schedule() => Dispatcher.BeginInvoke(new Action(ShowWhatsNewWhenVisible), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        StateChanged += (_, _) => Schedule();
        IsVisibleChanged += (_, _) => Schedule();
        Schedule();
    }

    internal void ShowWhatsNewWhenVisible()
    {
        if (_whatsNewPending is not { } entry || _leanClosing || !IsVisible || WindowState == WindowState.Minimized) return;
        _whatsNewPending = null;
        // Recorded when the window is about to show, so a start that is only in the tray still shows it later.
        if (_leanSession.PrivateProfile is { } profile) WhatsNew.MarkSeen(profile, entry.Version);
        (WhatsNewPresenter ?? ShowWhatsNewDialog)(entry);
    }

    private void ShowWhatsNewDialog(WhatsNewEntry entry)
    {
        var dialog = new Window
        {
            Title = "What's new", Width = 480, SizeToContent = SizeToContent.Height, MaxHeight = 640, ResizeMode = ResizeMode.NoResize, WindowStyle = WindowStyle.None,
            ShowInTaskbar = false, Background = (Brush)FindResource("Panel"), BorderBrush = (Brush)FindResource("Border"), BorderThickness = new Thickness(1),
            WindowStartupLocation = IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
        };
        if (IsVisible) dialog.Owner = this;
        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = "What's new", Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0, 0, 0, 2) });
        panel.Children.Add(new TextBlock { Text = "Afterline " + entry.Version, Foreground = (Brush)FindResource("MutedText"), Margin = new Thickness(0, 0, 0, 12) });
        var list = new StackPanel();
        foreach (var group in entry.Groups)
        {
            list.Children.Add(new TextBlock { Text = group.Heading, Foreground = (Brush)FindResource("Accent"), FontSize = 12, Margin = new Thickness(0, 6, 0, 6) });
            foreach (string item in group.Items)
                list.Children.Add(new TextBlock { Text = item, Foreground = (Brush)FindResource("Text"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        }
        panel.Children.Add(new ScrollViewer { MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var full = SettingButton("Full changelog", () =>
        {
            try { Process.Start(new ProcessStartInfo(ChangelogUri.AbsoluteUri) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        });
        var close = SettingButton("Got it", () => dialog.Close());
        close.IsDefault = true; close.IsCancel = true; close.Margin = new Thickness(10, 0, 0, 0);
        buttons.Children.Add(full); buttons.Children.Add(close);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        dialog.ShowDialog();
    }
}
