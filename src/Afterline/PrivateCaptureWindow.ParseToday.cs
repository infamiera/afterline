// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Afterline.Models;
using Afterline.Services;

namespace Afterline;

// "Parse Today's Chat": reloads the Live Chat list from today's saved log of the current server.
// Read-only. It never asks FiveM for chat, never writes to the log, and replaces the list instead of merging into it.
internal sealed partial class PrivateCaptureWindow
{
    internal const int ParseRowLimit = 5000;
    private bool _parseHold, _parsing;
    internal Button ParseTodayButton { get; } = new() { Content = "Parse Today's Chat", Padding = new Thickness(10, 5, 10, 5) };

    // The saved log of the session being captured now. Replaceable so tests can point at a disposable file.
    internal Func<string?> TodayLogPath = () => null;
    // Asks before showing everything. Replaceable for tests.
    internal Func<bool> ConfirmParse = () => false;

    private void InitializeParseToday()
    {
        TodayLogPath = () => _leanSession.Journal.ActiveFile;
        ConfirmParse = ShowParseConfirm;
        ParseTodayButton.Click += async (_, _) => await ParseTodayAsync();
    }

    private bool ShowParseConfirm()
    {
        bool accepted = false;
        var window = new Window
        {
            Title = "Parse Today's Chat", Owner = this, Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Background = (Brush)FindResource("Bg"), Foreground = (Brush)FindResource("Text")
        };
        var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        window.Content = panel;
        panel.Children.Add(new TextBlock { Text = "This shows all messages.", FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        panel.Children.Add(new TextBlock { Text = "OOC, IC, Timestamps and Colors will be switched on. Turn them off again yourself if you want.", TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("MutedSmall"), FontSize = 12 });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var cancel = new Button { Content = "Cancel", Height = ButtonHeight, Padding = ButtonPadding, Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        var ok = new Button { Content = "Parse", Height = ButtonHeight, Padding = ButtonPadding, Style = (Style)FindResource("PrimaryButton"), IsDefault = true };
        ok.Click += (_, _) => { accepted = true; window.Close(); };
        cancel.Click += (_, _) => window.Close();
        buttons.Children.Add(cancel); buttons.Children.Add(ok);
        panel.Children.Add(buttons);
        window.ShowDialog();
        return accepted;
    }

    internal async Task ParseTodayAsync()
    {
        if (_parsing || _leanClosing || !_leanSession.LiveStarted) return;
        string? path = TodayLogPath();
        if (path is null || !File.Exists(path)) { ShowNotice("No chat saved for today yet."); return; }
        if (!ConfirmParse()) return;
        _parsing = true; _parseHold = true; ParseTodayButton.IsEnabled = false;
        try
        {
            // Show everything first, so the result matches what the user asked for.
            // Parse shows everything for now; the saved choice is left as the user had it.
            _suppressViewSave = true;
            try { foreach (var check in new[] { _liveOoc, _liveIc, _liveTimestamps, _liveColors }) if (check is not null) check.IsChecked = true; }
            finally { _suppressViewSave = false; }
            var snapshot = await LeanLogReaderLoader.LoadAsync(path, CancellationToken.None);
            if (_leanClosing) return;
            // The file's own [SERVER: ...] header and blank lines are not chat.
            var chatRows = snapshot.Rows.Where(row => !string.IsNullOrWhiteSpace(row.RawLine) && !row.RawLine.TrimStart().StartsWith("[SERVER: ", StringComparison.OrdinalIgnoreCase) && !row.RawLine.TrimStart().StartsWith("[AFTERLINE CHATLOG]", StringComparison.Ordinal)).ToArray();
            var rows = chatRows.Select(row => row.Entry).TakeLast(ParseRowLimit).ToArray();
            // Lines captured while the file was read may also be in it. Drop that overlap, then keep the rest.
            ChatEntry[] later;
            lock (_pendingGate) { later = _pending.ToArray(); }
            int overlap = OverlapCount(rows, later);
            lock (_pendingGate) { _pending.Clear(); foreach (var entry in later.Skip(overlap)) _pending.Enqueue(entry); }
            _live.ReplaceAll(rows);
            ShowNotice(chatRows.Length > ParseRowLimit
                ? $"Parsed today's chat: showing the latest {ParseRowLimit:N0} of {chatRows.Length:N0} lines."
                : $"Parsed today's chat: {rows.Length:N0} lines.");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            ShowNotice("Could not parse today's chat. " + ex.Message);
        }
        finally
        {
            _parseHold = false; _parsing = false; ParseTodayButton.IsEnabled = true;
            if (!_leanClosing) { Drain(); SetAutoScroll(true, true); }
        }
    }

    // How many leading lines of 'later' repeat the end of 'loaded' (same text, ignoring the time prefix).
    internal static int OverlapCount(IReadOnlyList<ChatEntry> loaded, IReadOnlyList<ChatEntry> later)
    {
        for (int k = Math.Min(loaded.Count, later.Count); k > 0; k--)
        {
            bool same = true;
            for (int i = 0; i < k && same; i++)
                same = string.Equals(loaded[loaded.Count - k + i].ContentWithoutTimestamp.Trim(), later[i].ContentWithoutTimestamp.Trim(), StringComparison.Ordinal);
            if (same) return k;
        }
        return 0;
    }
}
