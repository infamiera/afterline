// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Afterline.Models;

namespace Afterline;

// Log Reader navigation: F3 / Shift+F3 step through the lines that Find shows, Ctrl+G jumps to a line number.
// Both use the real line numbers of the log and only select; nothing in the log or the capture is touched.
internal sealed partial class PrivateCaptureWindow
{
    // Replaced in tests. Receives the highest line number and returns the chosen line, or null when cancelled.
    internal Func<int, int?> LinePrompt = _ => null;

    private List<LogReaderLineItem> ShownReaderLines() => CollectionViewSource.GetDefaultView(_reader).Cast<LogReaderLineItem>().ToList();

    private void SelectReaderLine(LogReaderLineItem item)
    {
        _readerList.SelectedItems.Clear();
        _readerList.SelectedItem = item;
        _readerList.ScrollIntoView(item);
    }

    // Selects the next (or previous) line shown by Find, wrapping around at the ends. Returns whether a line was selected.
    internal bool StepMatch(bool forward)
    {
        if (_leanClosing || _currentPage != PageKind.Reader) return false;
        if (_findText.Length == 0) { _bookmarkHint.Text = "Type in Find first (Ctrl+F)."; return false; }
        var shown = ShownReaderLines();
        if (shown.Count == 0) { _bookmarkHint.Text = "No matches."; return false; }
        int current = _readerList.SelectedItem is LogReaderLineItem selected ? shown.IndexOf(selected) : -1;
        int next = current < 0 ? (forward ? 0 : shown.Count - 1) : (current + (forward ? 1 : shown.Count - 1)) % shown.Count;
        SelectReaderLine(shown[next]);
        _bookmarkHint.Text = "Match " + (next + 1) + " of " + shown.Count;
        return true;
    }

    // Selects a line by its real number in the log. Reports a number that does not exist or that the filters hide.
    internal bool GoToLine(int number)
    {
        if (_leanClosing) return false;
        if (_reader.Count == 0) { _bookmarkHint.Text = "Open a log first."; return false; }
        int max = _reader.Max(row => row.LineNumber);
        var item = _reader.FirstOrDefault(row => row.LineNumber == number);
        if (item is null) { _bookmarkHint.Text = "Line " + number + " is not in this log (1 to " + max + ")."; return false; }
        if (!CollectionViewSource.GetDefaultView(_reader).Contains(item)) { _bookmarkHint.Text = "Line " + number + " is hidden by the current filters."; return false; }
        SelectReaderLine(item);
        _bookmarkHint.Text = "Line " + number;
        return true;
    }

    internal void AskGoToLine()
    {
        if (_leanClosing || _currentPage != PageKind.Reader) return;
        if (_reader.Count == 0) { _bookmarkHint.Text = "Open a log first."; return; }
        if (LinePrompt(_reader.Max(row => row.LineNumber)) is int number) GoToLine(number);
    }

    private int? ShowLineDialog(int max)
    {
        int? result = null;
        var dialog = new Window
        {
            Title = "Go to line", Width = 340, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStyle = WindowStyle.None,
            ShowInTaskbar = false, Background = (System.Windows.Media.Brush)FindResource("Panel"), BorderBrush = (System.Windows.Media.Brush)FindResource("Border"), BorderThickness = new Thickness(1),
            WindowStartupLocation = IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
        };
        if (IsVisible) dialog.Owner = this;
        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = "Go to line (1 to " + max + ")", Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0, 0, 0, 8) });
        var box = new TextBox { MaxLength = 9, Margin = new Thickness(0, 0, 0, 16) };
        panel.Children.Add(box);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var go = SettingButton("Go", () => { if (int.TryParse(box.Text.Trim(), out int value) && value >= 1) { result = value; dialog.Close(); } else box.SelectAll(); });
        go.IsDefault = true; go.Margin = new Thickness(10, 0, 0, 0);
        var cancel = SettingButton("Cancel", () => dialog.Close()); cancel.IsCancel = true; cancel.Margin = new Thickness(10, 0, 0, 0);
        buttons.Children.Add(go); buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        dialog.Loaded += (_, _) => box.Focus();
        dialog.ShowDialog();
        return result;
    }
}
