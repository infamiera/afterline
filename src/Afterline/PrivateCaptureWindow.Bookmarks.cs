// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Afterline.Models;

namespace Afterline;

// The Bookmarks tab (left sidebar): every bookmarked log and line in one place, with a jump into the Log Reader.
// Bookmarks are added from the Log Reader (Bookmark button on the selected lines). Storage and matching are in Services/LogBookmarks.cs.
internal sealed partial class PrivateCaptureWindow
{
    private Button? _bookmarksNav;
    private ScrollViewer? _bookmarksPage;
    private StackPanel? _bookmarkList;
    private LogBookmarks.Book? _book;
    private bool _bookLocked;
    private string _bookNote = "";
    private string _openLogPath = "";
    private readonly TextBlock _bookmarkHint = new();

    internal int BookmarkRowCount { get; private set; }
    internal LogBookmarks.Book? BookView => _book;
    internal string BookmarkHintText => _bookmarkHint.Text;
    internal int ReaderMenuItemCount => _readerList.ContextMenu?.Items.Count ?? 0;
    internal int SelectedReaderLine => (_readerList.SelectedItem as LogReaderLineItem)?.LineNumber ?? 0;
    internal string ReaderStatusText => _readerStatus.Text;
    internal void SelectReaderLines(params int[] numbers)
    {
        _readerList.SelectedItems.Clear();
        foreach (var row in _reader.Where(row => numbers.Contains(row.LineNumber))) _readerList.SelectedItems.Add(row);
    }

    private void InitializeBookmarks()
    {
        NotePrompt = ShowNoteDialog;
        ExportPicker = PickExportPath;
        LinePrompt = ShowLineDialog;
        _bookmarksNav = new Button { Content = NavContent(GlyphBookmarks, "Bookmarks & Pins"), Style = (Style)FindResource("NavButton"), Margin = new Thickness(0, 2, 0, 0) };
        _bookmarksNav.Click += (_, _) => ShowBookmarks();
        _bookmarkHint.Style = (Style)FindResource("MutedSmall");
        _bookmarkHint.VerticalAlignment = VerticalAlignment.Center;
        _bookmarkHint.Margin = new Thickness(12, 0, 0, 0);
    }

    // Adds the Bookmark button (and its short hint) to the Log Reader's button row.
    private void AddBookmarkButton(StackPanel actions)
    {
        var button = SettingButton("📌", ToggleBookmarkOnSelection);
        button.ToolTip = "Bookmark the selected lines (Ctrl+B)";
        button.Margin = new Thickness(0, 0, 8, 0);
        actions.Children.Add(button);
        actions.Children.Add(_bookmarkHint);
        BuildReaderContextMenu();
    }

    private LogBookmarks.Book EnsureBook()
    {
        if (_book is not null) return _book;
        var profile = _leanSession.PrivateProfile;
        if (profile is null) return _book = new LogBookmarks.Book(1, "", new List<LogBookmarks.LogEntry>());
        _book = LogBookmarks.Load(profile, out string warning);
        if (warning.Length > 0) { _bookLocked = true; _bookNote = warning; }
        return _book;
    }

    private void StoreBook(LogBookmarks.Book next)
    {
        _book = next;
        if (_bookLocked || _leanSession.PrivateProfile is not { } profile) return;
        try { LogBookmarks.Save(profile, next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { _bookNote = "The bookmarks could not be saved."; }
    }

    // The line text by real file line number (blank where a number is missing), as Resolve expects.
    private List<string> ReaderLinesByNumber()
    {
        int max = _reader.Count == 0 ? 0 : _reader.Max(row => row.LineNumber);
        var lines = Enumerable.Repeat("", max).ToList();
        foreach (var row in _reader) if (row.LineNumber >= 1 && row.LineNumber <= max) lines[row.LineNumber - 1] = row.RawLine;
        return lines;
    }

    // Selected lines: if all are already bookmarked they are un-bookmarked, otherwise the missing ones are added. Uses real line numbers.
    internal void ToggleBookmarkOnSelection()
    {
        if (_leanClosing) return;
        if (_openLogPath.Length == 0) { _bookmarkHint.Text = "Open a log first."; return; }
        var selected = _readerList.SelectedItems.OfType<LogReaderLineItem>().OrderBy(row => row.LineNumber).ToList();
        if (selected.Count == 0) { _bookmarkHint.Text = "Select one or more lines first."; return; }
        var book = EnsureBook();
        var existing = LogBookmarks.For(book, _openLogPath).Select(mark => mark.Line).ToHashSet();
        bool removeAll = selected.All(row => existing.Contains(row.LineNumber));
        int changed = 0;
        foreach (var row in selected)
        {
            if (removeAll == existing.Contains(row.LineNumber))
            {
                var next = LogBookmarks.Toggle(book, _openLogPath, row.LineNumber, row.RawLine, DateTime.UtcNow);
                if (!ReferenceEquals(next, book)) { book = next; changed++; }
            }
        }
        StoreBook(book);
        _bookmarkHint.Text = changed == 0 ? "Nothing changed (limit reached?)." : removeAll ? changed + " bookmark(s) removed." : changed + " bookmark(s) added.";
        RenderBookmarks();
    }

    internal void ShowBookmarks()
    {
        if (_bookmarksPage is null)
        {
            _bookmarkList = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            var root = new StackPanel();
            root.Children.Add(BuildBookmarkToolbar()); root.Children.Add(_bookmarkList);
            _bookmarksPage = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _pages.Children.Add(_bookmarksPage);
        }
        RenderBookmarks();
        ShowPage(PageKind.Bookmarks);
    }

    // ---- toolbar: search, Lost only, sort, Export all ----------------------------------------------------------------------
    private string _bmFilter = "";
    private bool _bmLostOnly;
    private int _bmSort;
    private (string Path, string Id)? _inlineNote;
    private bool Filtering => _bmFilter.Length > 0 || _bmLostOnly;

    internal void SetBookmarkFilter(string text) { _bmFilter = text.Trim(); RenderBookmarks(); }
    internal void SetBookmarkLostOnly(bool on) { _bmLostOnly = on; RenderBookmarks(); }
    internal void SetBookmarkSort(int index) { _bmSort = index; RenderBookmarks(); }
    internal void MarkBookmarkLost(string id) { _lostMarks.Add(id); RenderBookmarks(); }
    internal IReadOnlyList<string> BookmarkLogOrder => _bookmarkList?.Children.OfType<DockPanel>().Select(panel => panel.ToolTip as string ?? "").ToList() ?? new List<string>();

    private bool MatchesBookmarkFilter(LogBookmarks.Bookmark mark)
    {
        if (_bmLostOnly && !_lostMarks.Contains(mark.Id)) return false;
        return _bmFilter.Length == 0 || mark.Snippet.Contains(_bmFilter, StringComparison.OrdinalIgnoreCase) || mark.Note.Contains(_bmFilter, StringComparison.OrdinalIgnoreCase);
    }

    private IEnumerable<LogBookmarks.LogEntry> OrderedLogs(LogBookmarks.Book book)
    {
        DateTime Written(string path) { try { return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return DateTime.MinValue; } }
        return _bmSort switch
        {
            1 => book.Logs.OrderBy(log => Written(log.Path)),
            2 => book.Logs.OrderByDescending(log => log.Bookmarks.Count),
            3 => book.Logs.OrderByDescending(log => log.Bookmarks.Count == 0 ? "" : log.Bookmarks.Max(mark => mark.Created)),
            _ => book.Logs.OrderByDescending(log => Written(log.Path))
        };
    }

    private UIElement BuildBookmarkToolbar()
    {
        var search = new TextBox { Width = 220, Height = ButtonHeight, Padding = new Thickness(8, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Search the bookmarked lines and notes" };
        search.TextChanged += (_, _) => SetBookmarkFilter(search.Text);
        var lost = new CheckBox { Content = "Lost only", Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Only bookmarks that were not found when opened this session" };
        lost.Checked += (_, _) => SetBookmarkLostOnly(true);
        lost.Unchecked += (_, _) => SetBookmarkLostOnly(false);
        var sort = new ComboBox { Width = 170, Height = ButtonHeight, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Order of the logs" };
        foreach (string item in new[] { "Newest log first", "Oldest log first", "Most bookmarks", "Last bookmarked" }) sort.Items.Add(item);
        sort.SelectedIndex = 0;
        sort.SelectionChanged += (_, _) => { if (sort.SelectedIndex >= 0) SetBookmarkSort(sort.SelectedIndex); };
        var all = SettingButton("Export all", () => ExportBookmarks(null));
        var bar = new DockPanel { Margin = new Thickness(0, 0, 8, 6), LastChildFill = false };
        DockPanel.SetDock(all, Dock.Right);
        bar.Children.Add(all);
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(search); left.Children.Add(lost); left.Children.Add(sort);
        bar.Children.Add(left);
        return bar;
    }

    // ---- inline note, folder ------------------------------------------------------------------------------------------------
    internal void BeginInlineNote(string path, string id)
    {
        if (_leanClosing || LogBookmarks.For(EnsureBook(), path).All(item => item.Id != id)) return;
        _inlineNote = (path, id);
        RenderBookmarks();
    }

    internal void CommitInlineNote(string? text)
    {
        if (_inlineNote is not { } edit) return;
        _inlineNote = null;
        if (text is not null) StoreBook(LogBookmarks.SetNote(EnsureBook(), edit.Path, edit.Id, text));
        RenderBookmarks();
    }

    private static void ShowFileInFolder(string path)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    // Session-only view state: logs collapsed in the list, marks found missing when a jump failed, and the last removed mark (for Undo).
    private readonly HashSet<string> _collapsedLogs = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _lostMarks = new();
    private (string Path, LogBookmarks.Bookmark Mark)? _undoMark;
    private System.Windows.Threading.DispatcherTimer? _undoTimer;
    internal bool UndoVisible => _undoMark is not null;

    internal void RemoveBookmark(string path, string id)
    {
        var mark = LogBookmarks.For(EnsureBook(), path).FirstOrDefault(item => item.Id == id);
        if (mark is null) return;
        StoreBook(LogBookmarks.Remove(EnsureBook(), path, id));
        _undoMark = (path, mark);
        _undoTimer?.Stop();
        _undoTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _undoTimer.Tick += (_, _) => { _undoTimer?.Stop(); _undoMark = null; if (!_leanClosing) RenderBookmarks(); };
        _undoTimer.Start();
        RenderBookmarks();
    }

    // Puts the last removed bookmark back (same line, snippet and note; it gets a new id).
    internal void UndoRemoveBookmark()
    {
        if (_undoMark is not { } undo) return;
        _undoTimer?.Stop(); _undoMark = null;
        var book = LogBookmarks.Toggle(EnsureBook(), undo.Path, undo.Mark.Line, undo.Mark.Snippet, DateTime.UtcNow);
        var restored = LogBookmarks.For(book, undo.Path).FirstOrDefault(item => item.Line == undo.Mark.Line);
        if (restored is not null && undo.Mark.Note.Length > 0) book = LogBookmarks.SetNote(book, undo.Path, restored.Id, undo.Mark.Note);
        StoreBook(book);
        RenderBookmarks();
    }

    private Button BookmarkIcon(string glyph, string tip, Action click)
    {
        var button = new Button { Content = new TextBlock { Text = glyph, FontFamily = IconFont, FontSize = 12 }, Width = 26, Height = 26, Padding = new Thickness(0), ToolTip = tip, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        button.Click += (_, e) => { e.Handled = true; click(); };
        return button;
    }

    private void RenderBookmarks()
    {
        if (_bookmarkList is null) return;
        var book = EnsureBook();
        var muted = (System.Windows.Media.Brush)FindResource("MutedText"); var accent = (System.Windows.Media.Brush)FindResource("Accent");
        var textBrush = (System.Windows.Media.Brush)FindResource("Text"); var raised = (System.Windows.Media.Brush)FindResource("Raised");
        _bookmarkList.Children.Clear();
        BookmarkRowCount = 0;
        if (_undoMark is not null)
        {
            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 8), LastChildFill = true };
            var undo = SettingButton("Undo", UndoRemoveBookmark);
            DockPanel.SetDock(undo, Dock.Right);
            bar.Children.Add(undo);
            bar.Children.Add(new TextBlock { Text = "Bookmark removed.", VerticalAlignment = VerticalAlignment.Center, Foreground = textBrush });
            _bookmarkList.Children.Add(new Border { Child = bar, Background = raised, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 4, 6, 4), Margin = new Thickness(0, 0, 0, 4) });
        }
        var pinnedLogs = EnsureShelf().Pinned.ToList();
        if (pinnedLogs.Count > 0)
        {
            _bookmarkList.Children.Add(new TextBlock { Text = "Pinned logs", Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0, 0, 0, 6) });
            foreach (string pinnedPath in pinnedLogs) _bookmarkList.Children.Add(BuildLogRow(pinnedPath, null, null, true));
            _bookmarkList.Children.Add(new TextBlock { Text = "Bookmarks", Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0, 12, 0, 6) });
        }
        if (book.Logs.Count == 0)
            _bookmarkList.Children.Add(new TextBlock { Text = "No bookmarks yet. In the Log Reader, press Ctrl+B, use the pin button, or right-click a line.", Style = (Style)FindResource("MutedSmall"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        foreach (var log in OrderedLogs(book))
        {
            var shownMarks = log.Bookmarks.Where(MatchesBookmarkFilter).ToList();
            if (shownMarks.Count == 0 && Filtering) continue;
            bool exists = File.Exists(log.Path);
            string logPath = log.Path;
            bool collapsed = _collapsedLogs.Contains(logPath) && !Filtering;
            var name = ParseLogName(logPath);
            int lost = log.Bookmarks.Count(item => _lostMarks.Contains(item.Id));
            var head = new DockPanel { Margin = new Thickness(0, 14, 0, 4), LastChildFill = true, Background = System.Windows.Media.Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = log.Path };
            var exportLog = SettingButton("Export", () => ExportBookmarks(logPath));
            DockPanel.SetDock(exportLog, Dock.Right);
            head.Children.Add(exportLog);
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new TextBlock { Text = collapsed ? "" : "", FontFamily = IconFont, FontSize = 11, Foreground = muted, Width = 18, VerticalAlignment = VerticalAlignment.Center });
            left.Children.Add(new TextBlock { Text = name.Kind.Length > 0 ? name.Server : name.Short, FontWeight = FontWeights.SemiBold, Foreground = textBrush, VerticalAlignment = VerticalAlignment.Center });
            if (name.Kind.Length > 0)
            {
                bool manual = name.Kind == "Manual";
                left.Children.Add(new Border
                {
                    Child = new TextBlock { Text = name.Kind, FontSize = 10, Foreground = manual ? accent : muted }, BorderBrush = manual ? accent : (System.Windows.Media.Brush)FindResource("Border"),
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center
                });
                left.Children.Add(new TextBlock { Text = name.Start, Foreground = muted, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            }
            string count = log.Bookmarks.Count + (log.Bookmarks.Count == 1 ? " mark" : " marks");
            left.Children.Add(new TextBlock { Text = count, FontSize = 11, Foreground = muted, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            if (lost > 0) left.Children.Add(new TextBlock { Text = lost + " lost", FontSize = 11, Foreground = accent, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            if (!exists) left.Children.Add(new TextBlock { Text = "log missing", FontSize = 11, Foreground = accent, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            head.Children.Add(left);
            head.MouseLeftButtonUp += (_, _) => { if (!_collapsedLogs.Remove(logPath)) _collapsedLogs.Add(logPath); RenderBookmarks(); };
            _bookmarkList.Children.Add(head);
            if (collapsed) continue;
            foreach (var mark in shownMarks.OrderBy(item => _lostMarks.Contains(item.Id) ? 1 : 0).ThenBy(item => item.Line))
            {
                string path = log.Path; string id = mark.Id;
                bool isLost = _lostMarks.Contains(id);
                var icons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Hidden };
                icons.Children.Add(BookmarkIcon("", mark.Note.Length > 0 ? "Edit note" : "Add note", () => BeginInlineNote(path, id)));
                icons.Children.Add(BookmarkIcon("", "Copy the line", () => { try { System.Windows.Clipboard.SetText(mark.Snippet); } catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { } }));
                icons.Children.Add(BookmarkIcon("", "Remove", () => RemoveBookmark(path, id)));
                var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var first = new StackPanel { Orientation = Orientation.Horizontal };
                first.Children.Add(new TextBlock { Text = "L" + mark.Line, Foreground = muted, FontSize = 12, Width = 44, VerticalAlignment = VerticalAlignment.Center });
                first.Children.Add(new TextBlock { Text = isLost ? "Line not found" : mark.Snippet.Length == 0 ? "(blank line)" : mark.Snippet, Foreground = isLost ? muted : textBrush, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 900 });
                lines.Children.Add(first);
                if (_inlineNote is { } editing && editing.Path == path && editing.Id == id)
                {
                    var box = new TextBox { Text = mark.Note, MaxLength = LogBookmarks.MaxNote, Height = 26, Padding = new Thickness(8, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(44, 4, 0, 0) };
                    box.KeyDown += (_, e) =>
                    {
                        if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; CommitInlineNote(box.Text); }
                        else if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; CommitInlineNote(null); }
                    };
                    box.LostKeyboardFocus += (_, _) => { if (_inlineNote is not null) CommitInlineNote(box.Text); };
                    box.MouseLeftButtonUp += (_, e) => e.Handled = true;
                    box.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
                    lines.Children.Add(box);
                }
                else if (mark.Note.Length > 0)
                    lines.Children.Add(new TextBlock { Text = mark.Note, Foreground = muted, FontSize = 11, FontStyle = FontStyles.Italic, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(44, 2, 0, 0), MaxWidth = 900 });
                var grid = new Grid { MinHeight = 34, Margin = new Thickness(0, 4, 8, 4) };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(icons, 1);
                grid.Children.Add(lines); grid.Children.Add(icons);
                var rowBorder = new Border
                {
                    Child = grid, Background = System.Windows.Media.Brushes.Transparent, CornerRadius = new CornerRadius(4), Margin = new Thickness(18, 0, 0, 2), Padding = new Thickness(8, 0, 0, 0),
                    BorderBrush = isLost ? accent : System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(2, 0, 0, 0), ToolTip = mark.Snippet.Length > 0 ? mark.Snippet : null,
                    Cursor = exists ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow, Opacity = exists ? 1 : 0.55
                };
                rowBorder.MouseEnter += (_, _) => { rowBorder.Background = raised; icons.Visibility = Visibility.Visible; };
                rowBorder.MouseLeave += (_, _) => { rowBorder.Background = System.Windows.Media.Brushes.Transparent; icons.Visibility = Visibility.Hidden; };
                if (exists) rowBorder.MouseLeftButtonUp += (_, _) => _ = JumpToBookmarkAsync(path, id);
                var menu = new ContextMenu();
                MenuItem Item(string header, Action act, bool enabled = true) { var item = new MenuItem { Header = header, IsEnabled = enabled }; item.Click += (_, _) => act(); return item; }
                menu.Items.Add(Item("Open in Log Reader", () => _ = JumpToBookmarkAsync(path, id), exists));
                menu.Items.Add(Item("Show log in folder", () => ShowFileInFolder(path), exists));
                menu.Items.Add(Item(mark.Note.Length > 0 ? "Edit note..." : "Add note...", () => BeginInlineNote(path, id)));
                menu.Items.Add(Item("Copy the line", () => { try { System.Windows.Clipboard.SetText(mark.Snippet); } catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { } }));
                menu.Items.Add(new Separator());
                menu.Items.Add(Item("Remove", () => RemoveBookmark(path, id)));
                rowBorder.ContextMenu = menu;
                _bookmarkList.Children.Add(rowBorder);
                BookmarkRowCount++;
            }
        }
        if (Filtering && BookmarkRowCount == 0 && book.Logs.Count > 0)
            _bookmarkList.Children.Add(new TextBlock { Text = _bmLostOnly && _bmFilter.Length == 0 ? "No lost bookmarks this session." : "No matches.", Style = (Style)FindResource("MutedSmall"), Margin = new Thickness(0, 8, 0, 0) });
        if (_bookNote.Length > 0) _bookmarkList.Children.Add(new TextBlock { Text = _bookNote, Style = (Style)FindResource("MutedSmall"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
    }

    // Opens the log in the Log Reader and selects the bookmarked line, found again by its text if the log changed.
    internal async Task JumpToBookmarkAsync(string path, string id)
    {
        if (_leanClosing) return;
        var mark = LogBookmarks.For(EnsureBook(), path).FirstOrDefault(item => item.Id == id);
        if (mark is null) return;
        await OpenLogAsync(path);
        if (!string.Equals(_openLogPath, path, StringComparison.OrdinalIgnoreCase)) return;
        var found = LogBookmarks.Resolve(ReaderLinesByNumber(), mark);
        if (found.State == LogBookmarks.State.Lost) { _lostMarks.Add(id); RenderBookmarks(); _readerStatus.Text += Environment.NewLine + "The bookmarked line was not found any more (kept in Bookmarks)."; return; }
        if (_lostMarks.Remove(id)) RenderBookmarks();
        if (found.State == LogBookmarks.State.Moved) { StoreBook(LogBookmarks.Move(EnsureBook(), path, id, found.Line)); RenderBookmarks(); }
        var item = _reader.FirstOrDefault(row => row.LineNumber == found.Line);
        if (item is null) return;
        if (!CollectionViewSource.GetDefaultView(_reader).Contains(item)) { _readerStatus.Text += Environment.NewLine + "Line " + found.Line + " is hidden by the current filters."; return; }
        _readerList.SelectedItems.Clear();
        _readerList.SelectedItem = item;
        _readerList.ScrollIntoView(item);
        FlashReaderLine(item);
    }

    // Facts about the opened log: first and last timestamp found, and how many bookmarks it has. Nothing is guessed.
    internal static string DayOverview(IEnumerable<string> lines, int bookmarks)
    {
        string first = "", last = "";
        foreach (string line in lines)
        {
            if (line.Length < 10 || line[0] != '[' || line[9] != ']' || line[3] != ':' || line[6] != ':') continue;
            string stamp = line.Substring(1, 8);
            if (!char.IsDigit(stamp[0]) || !char.IsDigit(stamp[1]) || !char.IsDigit(stamp[4]) || !char.IsDigit(stamp[7])) continue;
            if (first.Length == 0) first = stamp;
            last = stamp;
        }
        string text = first.Length > 0 ? " | " + first + " to " + last : "";
        return text + (bookmarks > 0 ? " | " + bookmarks + (bookmarks == 1 ? " bookmark" : " bookmarks") : "");
    }

    // A short fade on the line the jump landed on, so the eye finds it.
    private void FlashReaderLine(object item)
    {
        try
        {
            _readerList.UpdateLayout();
            if (_readerList.ItemContainerGenerator.ContainerFromItem(item) is not FrameworkElement container) return;
            var fade = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(900) };
            fade.KeyFrames.Add(new System.Windows.Media.Animation.LinearDoubleKeyFrame(0.2, TimeSpan.FromMilliseconds(0)));
            fade.KeyFrames.Add(new System.Windows.Media.Animation.LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(250)));
            fade.KeyFrames.Add(new System.Windows.Media.Animation.LinearDoubleKeyFrame(0.35, TimeSpan.FromMilliseconds(450)));
            fade.KeyFrames.Add(new System.Windows.Media.Animation.LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(900)));
            container.BeginAnimation(UIElement.OpacityProperty, fade);
        }
        catch (InvalidOperationException) { }
    }

    // ---- notes ---------------------------------------------------------------------------------------------------------
    // Replaced in tests. Receives the current note and returns the new text, or null when cancelled.
    internal Func<string, string?> NotePrompt = _ => null;

    internal void EditBookmarkNote(string path, string id)
    {
        if (_leanClosing) return;
        var mark = LogBookmarks.For(EnsureBook(), path).FirstOrDefault(item => item.Id == id);
        if (mark is null) return;
        string? text = NotePrompt(mark.Note);
        if (text is null) return;
        StoreBook(LogBookmarks.SetNote(EnsureBook(), path, id, text));
        RenderBookmarks();
    }

    // Right-click menu or menu key on the Log Reader: bookmark the selection, add a note to one line, copy.
    internal void AddNoteToSelectedLine()
    {
        if (_openLogPath.Length == 0) { _bookmarkHint.Text = "Open a log first."; return; }
        var selected = _readerList.SelectedItems.OfType<LogReaderLineItem>().ToList();
        if (selected.Count != 1) { _bookmarkHint.Text = "Select a single line to add a note."; return; }
        var row = selected[0];
        var book = EnsureBook();
        var mark = LogBookmarks.For(book, _openLogPath).FirstOrDefault(item => item.Line == row.LineNumber);
        if (mark is null)
        {
            StoreBook(LogBookmarks.Toggle(book, _openLogPath, row.LineNumber, row.RawLine, DateTime.UtcNow));
            mark = LogBookmarks.For(EnsureBook(), _openLogPath).FirstOrDefault(item => item.Line == row.LineNumber);
            if (mark is null) { _bookmarkHint.Text = "Nothing changed (limit reached?)."; return; }
        }
        EditBookmarkNote(_openLogPath, mark.Id);
        RenderBookmarks();
    }

    private void BuildReaderContextMenu()
    {
        var menu = new ContextMenu();
        MenuItem Item(string header, Action act) { var item = new MenuItem { Header = header }; item.Click += (_, _) => act(); return item; }
        menu.Items.Add(Item("Bookmark / remove bookmark   Ctrl+B", ToggleBookmarkOnSelection));
        menu.Items.Add(Item("Add note...", AddNoteToSelectedLine));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Copy", () => CopySelection(0)));
        menu.Items.Add(Item("Copy with context", () => CopySelection(ContextLines)));
        menu.Items.Add(Item("Copy as scene...", CopyAsScene));
        _readerList.ContextMenu = menu;
        // A right-click on a line that is not selected selects just that line first, like most lists.
        _readerList.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(_readerList, (DependencyObject)e.OriginalSource) is ListBoxItem item && !item.IsSelected)
            { _readerList.SelectedItems.Clear(); item.IsSelected = true; }
        };
    }

    private string? ShowNoteDialog(string current)
    {
        string? result = null;
        var dialog = new Window
        {
            Title = "Bookmark note", Width = 440, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStyle = WindowStyle.None,
            ShowInTaskbar = false, Background = (System.Windows.Media.Brush)FindResource("Panel"), BorderBrush = (System.Windows.Media.Brush)FindResource("Border"), BorderThickness = new Thickness(1),
            WindowStartupLocation = IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
        };
        if (IsVisible) dialog.Owner = this;
        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = "Bookmark note", Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0, 0, 0, 8) });
        var box = new TextBox { Text = current, MaxLength = LogBookmarks.MaxNote, AcceptsReturn = false, TextWrapping = TextWrapping.Wrap, MinHeight = 34, Margin = new Thickness(0, 0, 0, 16) };
        panel.Children.Add(box);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var save = SettingButton("Save", () => { result = box.Text; dialog.Close(); }); save.IsDefault = true; save.Margin = new Thickness(10, 0, 0, 0);
        var cancel = SettingButton("Cancel", () => dialog.Close()); cancel.IsCancel = true; cancel.Margin = new Thickness(10, 0, 0, 0);
        buttons.Children.Add(save); buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        dialog.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        dialog.ShowDialog();
        return result;
    }

    // ---- export --------------------------------------------------------------------------------------------------------
    // Replaced in tests. Receives a suggested file name and returns the chosen path (.txt or .md), or null when cancelled.
    internal Func<string, string?> ExportPicker = _ => null;
    internal string ExportMessage => _bookmarkHint.Text;

    private string? PickExportPath(string suggested)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export bookmarks", Filter = "Text (*.txt)|*.txt|Markdown (*.md)|*.md", DefaultExt = ".txt", AddExtension = true, OverwritePrompt = true, FileName = suggested
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    // Writes the bookmarks of one log (or of all logs) to a .txt or .md file the user chose. Never writes into the Logs folder or over a log.
    internal void ExportBookmarks(string? logPath)
    {
        if (_leanClosing) return;
        var book = EnsureBook();
        string? chosen = ExportPicker(logPath is null ? "Afterline bookmarks.txt" : Path.GetFileNameWithoutExtension(logPath) + " bookmarks.txt");
        if (chosen is null) return;
        try
        {
            string target = Path.GetFullPath(chosen);
            bool markdown = target.EndsWith(".md", StringComparison.OrdinalIgnoreCase);
            if (!markdown && !target.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) { _bookmarkHint.Text = "Choose a .txt or .md file name."; return; }
            string logs = Path.GetFullPath(_settings.ArchiveRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (target.StartsWith(logs, StringComparison.OrdinalIgnoreCase) || book.Logs.Any(log => string.Equals(log.Path, target, StringComparison.OrdinalIgnoreCase)))
            { _bookmarkHint.Text = "Choose a place outside the Logs folder, so the export is not mistaken for a chatlog."; return; }
            string text = BookmarkExport.Build(book, logPath, markdown, DateTime.UtcNow);
            if (text.Length == 0) { _bookmarkHint.Text = "There are no bookmarks to export."; return; }
            string temporary = target + ".tmp";
            File.WriteAllText(temporary, text, new System.Text.UTF8Encoding(false));
            File.Move(temporary, target, true);
            _bookmarkHint.Text = "Exported to " + target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { _bookmarkHint.Text = "Could not export: " + ex.Message; }
    }
}
