// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Afterline.Models;

namespace Afterline;

// Log Reader > right-click > "Copy as scene...": the selected lines, formatted for pasting into a forum post or Discord. Read-only on the log.
internal sealed partial class PrivateCaptureWindow
{
    internal const int DiscordLimit = 2000;
    private static readonly Regex LeadingTime = new(@"^\[\d\d:\d\d:\d\d\]\s?", RegexOptions.Compiled);

    // plainText false = Discord: the lines go in a code block so Discord does not turn characters such as * and _ into formatting.
    internal static string FormatScene(IEnumerable<LogReaderLineItem> rows, bool discord, bool dropOoc, bool dropTimestamps)
    {
        var lines = new List<string>();
        foreach (var row in rows.OrderBy(item => item.LineNumber))
        {
            if (dropOoc && row.IsOocLine) continue;
            string line = dropTimestamps ? LeadingTime.Replace(row.RawLine, "") : row.RawLine;
            if (line.Trim().Length > 0) lines.Add(line);
        }
        string text = string.Join(Environment.NewLine, lines);
        return discord && text.Length > 0 ? "```" + Environment.NewLine + text.Replace("```", "'''") + Environment.NewLine + "```" : text;
    }

    private void CopyAsScene()
    {
        if (_leanClosing) return;
        var rows = _readerList.SelectedItems.OfType<LogReaderLineItem>().ToList();
        if (rows.Count == 0) { _readerStatus.Text += Environment.NewLine + "Select the scene's lines first (click the first line, then Shift+click the last)."; return; }
        ShowSceneDialog(rows);
    }

    private void ShowSceneDialog(IReadOnlyList<LogReaderLineItem> rows)
    {
        var dialog = new Window
        {
            Title = "Copy as scene", Width = 440, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStyle = WindowStyle.None,
            ShowInTaskbar = false, Background = (System.Windows.Media.Brush)FindResource("Panel"), BorderBrush = (System.Windows.Media.Brush)FindResource("Border"), BorderThickness = new Thickness(1),
            WindowStartupLocation = IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
        };
        if (IsVisible) dialog.Owner = this;
        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = "Copy as scene", Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0, 0, 0, 8) });
        var format = new ComboBox { Margin = new Thickness(0, 0, 0, 10), Height = ButtonHeight };
        format.Items.Add("Plain text (forums)"); format.Items.Add("Discord (code block)"); format.SelectedIndex = 0;
        var ooc = new CheckBox { Content = "Leave out OOC lines", Margin = new Thickness(0, 0, 0, 6), IsChecked = true };
        var time = new CheckBox { Content = "Leave out timestamps", Margin = new Thickness(0, 0, 0, 10), IsChecked = true };
        var info = new TextBlock { Style = (Style)FindResource("MutedSmall"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) };
        void Update()
        {
            string text = FormatScene(rows, format.SelectedIndex == 1, ooc.IsChecked == true, time.IsChecked == true);
            info.Text = text.Length + " characters" + (format.SelectedIndex == 1 && text.Length > DiscordLimit ? ". Over Discord's 2,000 character limit; split it into several posts." : ".");
        }
        format.SelectionChanged += (_, _) => Update();
        ooc.Click += (_, _) => Update(); time.Click += (_, _) => Update();
        Update();
        panel.Children.Add(format); panel.Children.Add(ooc); panel.Children.Add(time); panel.Children.Add(info);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var copy = SettingButton("Copy", () =>
        {
            string text = FormatScene(rows, format.SelectedIndex == 1, ooc.IsChecked == true, time.IsChecked == true);
            try { if (text.Length > 0) Clipboard.SetText(text); dialog.Close(); }
            catch (System.Runtime.InteropServices.ExternalException) { info.Text = "Clipboard busy. Try again."; }
        });
        copy.IsDefault = true; copy.Margin = new Thickness(10, 0, 0, 0);
        var cancel = SettingButton("Cancel", () => dialog.Close()); cancel.IsCancel = true; cancel.Margin = new Thickness(10, 0, 0, 0);
        buttons.Children.Add(copy); buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        dialog.ShowDialog();
    }
}
