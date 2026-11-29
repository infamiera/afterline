// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Afterline;

// Log Reader: one "Recent logs" list. Pinned logs come first, then the newest .txt files in the Logs folder (found by last-write time).
// Each row has two lines: server, kind (Manual or Auto), session start and size; then modified time and a short id. Click opens the log,
// the star pins or unpins it, right-click has Open folder / Copy path / Pin. Only file information is read, never log contents.
internal sealed partial class PrivateCaptureWindow
{
    internal sealed record RecentLog(string Path, string Label, DateTime ModifiedUtc, long Bytes);
    internal sealed record LogName(string Server, string Kind, string Start, string Hash, string Short);

    private const int RecentLogCount = 5, RecentLogScanCount = 20;
    private StackPanel? _recentRows;
    private TextBlock? _recentNote;
    private Border? _recentBody;
    private string _recentKeyPath = "";
    internal string RecentKeyPath => _recentKeyPath;
    private TextBlock? _recentMore;
    private long _recentVersion;
    private List<RecentLog> _recentScan = new();
    private bool _recentFolderExists = true, _recentExpanded, _recentCollapsed;
    private LogShelf.Shelf? _shelf;
    private bool _shelfLocked;
    private string _shelfNote = "";

    internal int RecentLogRowCount => _recentRows?.Children.OfType<Border>().Count(item => item.Tag is string) ?? 0;
    internal string RecentLogNote => _recentNote?.Text ?? "";
    internal int PinnedRowCount { get; private set; }
    internal LogShelf.Shelf? ShelfView => _shelf;

    // Newest first. A missing or unreadable folder, or files that vanish while scanning, give a shorter list and never an error.
    internal static IReadOnlyList<RecentLog> FindRecentLogs(string? root, int count = RecentLogCount)
    {
        var found = new List<RecentLog>();
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return found;
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            string folder = pending.Pop();
            try
            {
                foreach (string file in Directory.EnumerateFiles(folder, "*.txt"))
                {
                    try
                    {
                        var info = new FileInfo(file);
                        if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        string parent = System.IO.Path.GetFileName(folder.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
                        found.Add(new RecentLog(file, parent.Length == 0 || folder == root ? info.Name : parent + " / " + info.Name, info.LastWriteTimeUtc, info.Length));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
                foreach (string sub in Directory.EnumerateDirectories(folder))
                {
                    try { if ((new DirectoryInfo(sub).Attributes & FileAttributes.ReparsePoint) == 0) pending.Push(sub); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return found.OrderByDescending(item => item.ModifiedUtc).Take(count).ToList();
    }

    private static readonly Regex LogNamePattern = new(@"^Chatlog \[(Manual )?(.*?) (\d{4}-\d{2}-\d{2}) (\d{2})-(\d{2})-\d{2} ([0-9A-Fa-f]{6,})", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex DailyNamePattern = new(@"^Chatlog (\d{2})-([A-Za-z]+)-(\d{4})(?: \(\d+\))?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static string ShortServer(string server)
    {
        string text = server.Replace("Roleplay English", "EN").Replace("Roleplay", "RP").Trim();
        return text.Length <= 28 ? text : text[..27] + "…";
    }

    // Splits a log's folder and file name into server, kind, session start and a short id. A name that does not follow the usual pattern
    // shows the folder as the server and the file name with its middle cut out.
    internal static LogName ParseLogName(string path)
    {
        string file = System.IO.Path.GetFileNameWithoutExtension(path);
        string parent = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(path) ?? "");
        var daily = DailyNamePattern.Match(file);
        if (daily.Success) return new LogName("Chatlog", "", "", "", daily.Groups[1].Value + " " + daily.Groups[2].Value + " " + daily.Groups[3].Value);
        var match = LogNamePattern.Match(file);
        if (match.Success)
        {
            string server = ShortServer(match.Groups[2].Value.Length > 0 ? match.Groups[2].Value : parent);
            string hash = match.Groups[6].Value;
            return new LogName(server, match.Groups[1].Success ? "Manual" : "Auto", match.Groups[3].Value + " " + match.Groups[4].Value + ":" + match.Groups[5].Value, hash[..Math.Min(8, hash.Length)], "");
        }
        string shortName = file.Length <= 34 ? file : file[..20] + "…" + file[^10..];
        return new LogName(ShortServer(parent.Length > 0 ? parent : "Chatlog"), "", "", "", shortName);
    }

    private Border BuildRecentLogsPanel()
    {
        Button IconButton(string glyph, string tip, Action click)
        {
            var button = new Button { Content = new TextBlock { Text = glyph, FontFamily = IconFont, FontSize = 12 }, Width = 24, Height = 24, Padding = new Thickness(0), ToolTip = tip, Margin = new Thickness(6, 0, 0, 0) };
            button.Click += (_, _) => click();
            return button;
        }
        var title = new TextBlock { Text = "Recent logs", Style = (Style)FindResource("SectionLabel"), VerticalAlignment = VerticalAlignment.Center };
        _recentMore = new TextBlock { Foreground = (Brush)FindResource("Accent"), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, FontSize = 11, Margin = new Thickness(0, 0, 4, 0), Visibility = Visibility.Collapsed };
        _recentMore.MouseLeftButtonUp += (_, _) => { _recentExpanded = !_recentExpanded; RenderRecent(); };
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(_recentMore);
        right.Children.Add(IconButton("", "Refresh", () => _ = RefreshRecentLogsAsync()));
        right.Children.Add(IconButton("", "Show or hide the list", () => { _recentCollapsed = !_recentCollapsed; RenderRecent(); }));
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6), LastChildFill = true };
        DockPanel.SetDock(right, Dock.Right);
        header.Children.Add(right); header.Children.Add(title);
        _recentRows = new StackPanel();
        _recentNote = new TextBlock { Style = (Style)FindResource("MutedSmall"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 2, 0, 0) };
        var list = new StackPanel();
        list.Children.Add(_recentRows); list.Children.Add(_recentNote);
        _recentBody = new Border { Child = new ScrollViewer { Content = list, MaxHeight = 232, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, Focusable = true, FocusVisualStyle = null };
        _recentBody.PreviewMouseDown += (_, _) => _recentBody.Focus();
        _recentBody.KeyDown += (_, e) => { if (e.Key is Key.Up or Key.Down or Key.Enter or Key.P) { e.Handled = true; RecentKey(e.Key); } };
        var body = new StackPanel();
        body.Children.Add(header); body.Children.Add(_recentBody);
        return new Border { Child = body, Padding = new Thickness(0, 0, 0, 6), Margin = new Thickness(0, 6, 0, 6) };
    }

    // The scan runs off the window thread; an older scan that finishes late is ignored.
    internal async Task RefreshRecentLogsAsync()
    {
        if (_recentRows is null || _recentNote is null || _leanClosing) return;
        long version = ++_recentVersion;
        string root = _settings.ArchiveRoot;
        bool folderExists = false;
        var items = await Task.Run(() => { folderExists = Directory.Exists(root); return FindRecentLogs(root, RecentLogScanCount); });
        if (_leanClosing || version != _recentVersion || _recentRows is null || _recentNote is null) return;
        _recentScan = items.ToList();
        _recentFolderExists = folderExists;
        RenderRecent();
    }

    // ---- shelf (pinned and recently opened, kept in the profile) -------------------------------------------------------------
    private LogShelf.Shelf EnsureShelf()
    {
        if (_shelf is not null) return _shelf;
        var profile = _leanSession.PrivateProfile;
        if (profile is null) return _shelf = new LogShelf.Shelf(1, "", new List<string>(), new List<string>());
        _shelf = LogShelf.Load(profile, out string warning);
        if (warning.Length > 0) { _shelfLocked = true; _shelfNote = warning; }
        return _shelf;
    }

    // Called when a log has opened: it moves to the front of the recently opened list kept in the profile.
    internal void RecordOpened(string path) => UpdateShelf(shelf => LogShelf.Opened(shelf, path));

    internal void TogglePin(string path) => UpdateShelf(shelf => LogShelf.SetPinned(shelf, path, !LogShelf.IsPinned(shelf, path)));

    private void UpdateShelf(Func<LogShelf.Shelf, LogShelf.Shelf> change)
    {
        if (_leanClosing) return;
        var next = change(EnsureShelf());
        _shelf = next;
        if (!_shelfLocked && _leanSession.PrivateProfile is { } profile)
        {
            try { LogShelf.Save(profile, next); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { _shelfNote = "The log lists could not be saved."; }
        }
        RenderRecent();
        if (_bookmarksPage is not null) RenderBookmarks();
    }

    // Up/Down move a highlight through the visible rows, Enter opens the highlighted log and P pins or unpins it.
    internal void RecentKey(Key key)
    {
        if (_recentRows is null) return;
        var paths = _recentRows.Children.OfType<Border>().Where(item => item.Tag is string).Select(item => (string)item.Tag).ToList();
        if (paths.Count == 0) return;
        int at = paths.FindIndex(item => string.Equals(item, _recentKeyPath, StringComparison.OrdinalIgnoreCase));
        if (key == Key.Enter) { if (at >= 0 && File.Exists(paths[at])) _ = OpenLogAsync(paths[at]); return; }
        if (key == Key.P) { if (at >= 0) TogglePin(paths[at]); return; }
        at = key == Key.Down ? Math.Min(paths.Count - 1, at + 1) : Math.Max(0, at < 0 ? 0 : at - 1);
        _recentKeyPath = paths[at];
        RenderRecent();
        _recentRows.Children.OfType<Border>().FirstOrDefault(item => item.Tag is string tag && tag == _recentKeyPath)?.BringIntoView();
    }

    // ---- list -------------------------------------------------------------------------------------------------------------
    private void RenderRecent()
    {
        if (_recentRows is null || _recentNote is null || _recentBody is null || _recentMore is null) return;
        var shelf = EnsureShelf();
        _recentBody.Visibility = _recentCollapsed ? Visibility.Collapsed : Visibility.Visible;
        _recentRows.Children.Clear();
        PinnedRowCount = 0;
        var pinned = shelf.Pinned.ToList();
        var others = _recentScan.Where(item => !LogShelf.IsPinned(shelf, item.Path)).ToList();
        int pinnedShown = _recentExpanded ? pinned.Count : Math.Min(pinned.Count, RecentLogCount);
        int othersShown = _recentExpanded ? others.Count : Math.Min(others.Count, RecentLogCount);
        foreach (string path in pinned.Take(pinnedShown))
        {
            var known = _recentScan.FirstOrDefault(item => string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase));
            _recentRows.Children.Add(BuildLogRow(path, known?.ModifiedUtc, known?.Bytes, true));
            PinnedRowCount++;
        }
        if (pinnedShown > 0 && othersShown > 0) _recentRows.Children.Add(new Border { Height = 1, Background = (Brush)FindResource("Border"), Margin = new Thickness(4, 2, 4, 2), Opacity = 0.6 });
        foreach (var item in others.Take(othersShown)) _recentRows.Children.Add(BuildLogRow(item.Path, item.ModifiedUtc, item.Bytes, false));
        int total = pinned.Count + others.Count;
        _recentMore.Visibility = total > RecentLogCount * 2 || pinned.Count > RecentLogCount || others.Count > RecentLogCount ? Visibility.Visible : Visibility.Collapsed;
        _recentMore.Text = _recentExpanded ? "Show fewer" : "Show all (" + total + ")";
        _recentNote.Text = _shelfNote.Length > 0 ? _shelfNote
            : total > 0 ? "" : _recentFolderExists ? "No logs found in " + _settings.ArchiveRoot + "." : "The Logs folder is not available.";
    }

    private UIElement BuildLogRow(string path, DateTime? modifiedUtc, long? bytes, bool pinned)
    {
        var name = ParseLogName(path);
        bool exists = modifiedUtc is not null || File.Exists(path);
        bool isOpen = string.Equals(path, _openLogPath, StringComparison.OrdinalIgnoreCase);
        bool keyed = string.Equals(path, _recentKeyPath, StringComparison.OrdinalIgnoreCase);
        var textBrush = (Brush)FindResource("Text"); var muted = (Brush)FindResource("MutedText"); var accent = (Brush)FindResource("Accent");
        var star = new TextBlock
        {
            Text = pinned ? "" : "", FontFamily = IconFont, FontSize = 13, ToolTip = pinned ? "Unpin" : "Pin",
            Foreground = pinned ? accent : muted, Opacity = pinned ? 1 : 0, Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Width = 26, Background = Brushes.Transparent
        };
        star.MouseLeftButtonUp += (_, e) => { e.Handled = true; TogglePin(path); };
        TextBlock Line(string text, double size, Brush brush, FontWeight? weight = null) =>
            new() { Text = text, FontSize = size, Foreground = brush, FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var first = new StackPanel { Orientation = Orientation.Horizontal };
        first.Children.Add(Line(name.Server, 13, textBrush, isOpen ? FontWeights.SemiBold : FontWeights.Normal));
        if (name.Kind.Length > 0)
        {
            bool manual = name.Kind == "Manual";
            first.Children.Add(new Border
            {
                Child = Line(name.Kind, 10, manual ? accent : muted), BorderBrush = manual ? accent : (Brush)FindResource("Border"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3), Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(8, 0, 0, 0)
            });
            var start = Line(name.Start, 12, muted);
            start.Margin = new Thickness(8, 0, 0, 0);
            first.Children.Add(start);
        }
        else
        {
            var shortName = Line(name.Short, 12, muted);
            shortName.Margin = new Thickness(8, 0, 0, 0);
            first.Children.Add(shortName);
        }
        string modified = !exists ? "Missing" : "Modified " + (modifiedUtc?.ToLocalTime() ?? File.GetLastWriteTime(path)).ToString("d MMM HH:mm");
        var second = Line(modified + (name.Hash.Length > 0 ? "  ·  " + name.Hash : ""), 11, muted);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(first); texts.Children.Add(second);
        long size = 0;
        if (exists) { try { size = bytes ?? new FileInfo(path).Length; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
        var sizeText = Line(!exists ? "" : size < 1048576 ? Math.Max(1, size / 1024) + " KB" : (size / 1048576.0).ToString("0.#") + " MB", 11, muted);
        sizeText.Margin = new Thickness(10, 0, 8, 0);
        var grid = new Grid { Height = 44 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(texts, 1); Grid.SetColumn(sizeText, 2);
        grid.Children.Add(star); grid.Children.Add(texts); grid.Children.Add(sizeText);
        var raised = (Brush)FindResource("Raised");
        var row = new Border
        {
            Child = grid, Tag = path, Background = isOpen || keyed ? raised : Brushes.Transparent, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 0, 2),
            BorderBrush = accent, BorderThickness = new Thickness(isOpen || keyed ? 2 : 0, 0, 0, 0), ToolTip = path, Cursor = exists ? Cursors.Hand : Cursors.Arrow, Opacity = exists ? 1 : 0.5
        };
        row.MouseEnter += (_, _) => { if (!isOpen && !keyed) row.Background = raised; if (!pinned) star.Opacity = 1; };
        row.MouseLeave += (_, _) => { if (!isOpen && !keyed) row.Background = Brushes.Transparent; if (!pinned) star.Opacity = 0; };
        if (exists) row.MouseLeftButtonUp += (_, _) => _ = OpenLogAsync(path);
        var menu = new ContextMenu();
        MenuItem Item(string header, Action act) { var item = new MenuItem { Header = header }; item.Click += (_, _) => act(); return item; }
        menu.Items.Add(Item("Open folder", () => { try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true }); } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { } }));
        menu.Items.Add(Item("Copy path", () => { try { Clipboard.SetText(path); } catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { } }));
        menu.Items.Add(Item(pinned ? "Unpin" : "Pin", () => TogglePin(path)));
        row.ContextMenu = menu;
        return row;
    }
}
