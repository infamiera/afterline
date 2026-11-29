// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Afterline.Services;

namespace Afterline;

// Log Reader > "Search all logs": text search over the saved chatlogs, with a warning first. Read-only; see LogSearch for how gently it runs.
internal sealed partial class PrivateCaptureWindow
{
    // Replaced in tests. Returns true to go ahead with the search.
    internal Func<bool>? SearchWarning;

    internal async Task OpenLogAtLineAsync(string path, int line)
    {
        if (_leanClosing) return;
        await OpenLogAsync(path);
        if (!string.Equals(_openLogPath, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) return;
        var item = _reader.FirstOrDefault(row => row.LineNumber == line);
        if (item is null) { _readerStatus.Text += Environment.NewLine + "Line " + line + " was not found in this log."; return; }
        if (!System.Windows.Data.CollectionViewSource.GetDefaultView(_reader).Contains(item)) { _readerStatus.Text += Environment.NewLine + "Line " + line + " is hidden by the current filters."; return; }
        _readerList.SelectedItems.Clear();
        _readerList.SelectedItem = item;
        _readerList.ScrollIntoView(item);
        FlashReaderLine(item);
    }

    internal bool ConfirmSearchForTest() => ConfirmSearch();

    private bool ConfirmSearch()
    {
        return (SearchWarning ?? ShowSearchWarning)();
    }

    private Window NewDialog(string title, double width)
        => new()
        {
            Title = title, Width = width, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStyle = WindowStyle.None,
            ShowInTaskbar = false, Background = (System.Windows.Media.Brush)FindResource("Panel"), BorderBrush = (System.Windows.Media.Brush)FindResource("Border"), BorderThickness = new Thickness(1),
            WindowStartupLocation = IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen, Owner = IsVisible ? this : null
        };

    private bool ShowSearchWarning()
    {
        bool go = false;
        var dialog = NewDialog("Search all logs", 460);
        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = "Search all logs", Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(new TextBlock { Text = "Searching many logs reads a lot of files. It may slow Afterline or your game while it runs. It runs gently in the background and you can cancel it at any time.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16) });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = SettingButton("Cancel", () => dialog.Close()); cancel.IsDefault = true; cancel.IsCancel = true;
        var proceed = SettingButton("Proceed", () => { go = true; dialog.Close(); }); proceed.Margin = new Thickness(10, 0, 0, 0);
        buttons.Children.Add(cancel); buttons.Children.Add(proceed);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        dialog.ShowDialog();
        return go;
    }

    internal void ShowSearchAllLogs()
    {
        if (_leanClosing) return;
        string root = _settings.ArchiveRoot;
        var hits = new List<LogSearch.Hit>();
        CancellationTokenSource? running = null;
        var dialog = NewDialog("Search all logs", 640);
        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = "Search all logs", Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0, 0, 0, 8) });
        var query = new TextBox { Height = ButtonHeight, Padding = new Thickness(8, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center, MaxLength = 100, ToolTip = "Search text" };
        var range = new ComboBox { Height = ButtonHeight, Width = 170, Margin = new Thickness(10, 0, 0, 0), ToolTip = "Date range" };
        foreach (string item in new[] { "All time", "Last 7 days", "Last 30 days", "Last year" }) range.Items.Add(item);
        range.SelectedIndex = 0;
        var go = SettingButton("Search", () => { });
        go.IsDefault = true; go.Margin = new Thickness(10, 0, 0, 0);
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(go, Dock.Right); DockPanel.SetDock(range, Dock.Right);
        row.Children.Add(go); row.Children.Add(range); row.Children.Add(query);
        panel.Children.Add(row);
        var status = new TextBlock { Style = (Style)FindResource("MutedSmall"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), Text = "Type what to look for. Matching ignores case." };
        panel.Children.Add(status);
        var list = new ListBox { Height = 280, HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0) };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        panel.Children.Add(list);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var cancelSearch = SettingButton("Cancel search", () => running?.Cancel()); cancelSearch.IsEnabled = false;
        var close = SettingButton("Close", () => dialog.Close()); close.IsCancel = true; close.Margin = new Thickness(10, 0, 0, 0);
        buttons.Children.Add(cancelSearch); buttons.Children.Add(close);
        panel.Children.Add(buttons);
        dialog.Content = panel;

        void Open()
        {
            if (list.SelectedIndex < 0 || list.SelectedIndex >= hits.Count) return;
            var hit = hits[list.SelectedIndex];
            running?.Cancel();
            dialog.Close();
            _ = OpenLogAtLineAsync(hit.Path, hit.Line);
        }
        list.MouseDoubleClick += (_, _) => Open();
        list.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Open(); } };

        go.Click += (_, _) =>
        {
            string text = query.Text.Trim();
            if (text.Length < 2) { status.Text = "Type at least 2 characters."; return; }
            if (running is not null) return;
            if (!ConfirmSearch()) { status.Text = "Search not started."; return; }
            DateTime? from = range.SelectedIndex switch { 1 => DateTime.Today.AddDays(-7), 2 => DateTime.Today.AddDays(-30), 3 => DateTime.Today.AddYears(-1), _ => null };
            hits.Clear(); list.Items.Clear();
            var cancel = new CancellationTokenSource(); running = cancel;
            go.IsEnabled = false; cancelSearch.IsEnabled = true; status.Text = "Looking for logs...";
            var dispatcher = Dispatcher;
            var thread = new Thread(() =>
            {
                bool capped = false; string? failure = null; int files = 0;
                try
                {
                    var found = LogSearch.FindFiles(root, from, null);
                    files = found.Count;
                    dispatcher.BeginInvoke(() => { if (running == cancel) status.Text = "Searching " + files + " logs..."; });
                    capped = LogSearch.Run(found, text, cancel.Token,
                        batch => dispatcher.BeginInvoke(() => { if (running != cancel) return; foreach (var hit in batch) { hits.Add(hit); list.Items.Add(HitRow(hit)); } }),
                        (done, total) => dispatcher.BeginInvoke(() => { if (running == cancel) status.Text = "Searched " + done + " of " + total + " logs. " + hits.Count + " matches."; }));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException) { failure = "The search stopped: " + ex.Message; }
                dispatcher.BeginInvoke(() =>
                {
                    if (running != cancel) return;
                    running = null; go.IsEnabled = true; cancelSearch.IsEnabled = false;
                    status.Text = failure ?? (cancel.IsCancellationRequested ? "Search cancelled. " + hits.Count + " matches." : (capped ? "Stopped at " + LogSearch.MaxResults + " matches. Narrow the search." : "Done. " + hits.Count + " matches in " + files + " logs.") );
                });
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Afterline log search" };
            thread.Start();
        };
        dialog.Loaded += (_, _) => query.Focus();
        dialog.Closed += (_, _) => { var current = running; running = null; current?.Cancel(); };
        dialog.ShowDialog();
    }

    private UIElement HitRow(LogSearch.Hit hit)
    {
        var panel = new StackPanel { Margin = new Thickness(2, 3, 2, 3) };
        panel.Children.Add(new TextBlock { Text = Path.GetFileNameWithoutExtension(hit.Path) + "   line " + hit.Line, Style = (Style)FindResource("MutedSmall") });
        panel.Children.Add(new TextBlock { Text = hit.Text, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (System.Windows.Media.Brush)FindResource("Text") });
        return panel;
    }
}
