// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Diagnostics;
using System.Windows.Media;
using Afterline.Models;

namespace Afterline;

// Settings page shell: tabs with the options laid out. Only folder paths and Open buttons act; every other option is shown
// disabled with its current value, is not bound to anything and never writes settings.
internal sealed partial class PrivateCaptureWindow
{
    internal enum PageKind { Live, Reader, Bookmarks, Settings }

    private DockPanel? _livePage;
    private Grid? _settingsPage;
    private Button? _settingsNav;
    private readonly List<Button> _settingsTabs = new();
    private readonly List<StackPanel> _settingsTabPages = new();
    private readonly List<Control> _settingsInactive = new();

    internal int SettingsTabCount => _settingsTabs.Count;
    internal int SettingsVisibleTabs => _settingsTabPages.Count(page => page.Visibility == Visibility.Visible);
    internal IReadOnlyList<Control> SettingsInactiveControls => _settingsInactive;
    internal void ShowSettingsPage() => ShowSettings();
    // A tab click: leaving a tab with unsaved restart-needed changes asks Save / Discard / Cancel first.
    internal bool TrySelectSettingsTab(int index)
    {
        int current = _settingsTabPages.FindIndex(page => page.Visibility == Visibility.Visible);
        if (index != current && !ConfirmLeaveSettings()) return false;
        SelectSettingsTab(index);
        return true;
    }
    internal void SelectSettingsTab(int index)
    {
        if (index < 0 || index >= _settingsTabs.Count) return;
        for (int i = 0; i < _settingsTabs.Count; i++)
        {
            bool active = i == index;
            _settingsTabPages[i].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            if (_settingsTabs[i].Content is TextBlock label) label.Foreground = (Brush)FindResource(active ? "Text" : "MutedText");
            _settingsTabs[i].BorderBrush = active ? (Brush)FindResource("Accent") : Brushes.Transparent;
        }
    }

    private void ShowPage(PageKind kind)
    {
        if (_currentPage == PageKind.Settings && kind != PageKind.Settings && !ConfirmLeaveSettings()) return;
        foreach (UIElement page in _pages.Children)
            page.Visibility = (kind == PageKind.Live && ReferenceEquals(page, _livePage)) ||
                              (kind == PageKind.Reader && ReferenceEquals(page, _readerPage)) ||
                              (kind == PageKind.Bookmarks && ReferenceEquals(page, _bookmarksPage)) ||
                              (kind == PageKind.Settings && ReferenceEquals(page, _settingsPage)) ? Visibility.Visible : Visibility.Collapsed;
        SetActivePage(kind);
    }

    private void SetActivePage(PageKind kind)
    {
        _currentPage = kind;
        ApplyNoticeVisibility();
        _pageTitle.Style = (Style)FindResource("PageTitle");
        _pageTitle.Text = kind switch { PageKind.Reader => "LOG READER", PageKind.Bookmarks => "BOOKMARKS & PINS", PageKind.Settings => "SETTINGS", _ => "LIVE FEED" };
        _crumb.Text = kind switch { PageKind.Reader => "Log Reader", PageKind.Bookmarks => "Bookmarks & Pins", PageKind.Settings => "Settings", _ => "Live Feed" };
        foreach ((Button? button, bool active) in new[] { (LiveNav, kind == PageKind.Live), (_readerNav, kind == PageKind.Reader), (_bookmarksNav, kind == PageKind.Bookmarks), (_settingsNav, kind == PageKind.Settings) })
        {
            if (button is null) continue;
            button.Background = active ? (Brush)FindResource("AccentSoft") : Brushes.Transparent;
            button.BorderBrush = active ? (Brush)FindResource("Accent") : Brushes.Transparent;
            button.BorderThickness = new Thickness(2, 0, 0, 0);
        }
    }

    private void ShowSettings()
    {
        if (_settingsPage is null) BuildSettingsPage();
        ShowPage(PageKind.Settings);
    }

    // ---- layout ---------------------------------------------------------------------------------------------------------
    // One row: name (with a one-line hint under it) | control | inline message. No status column; a message appears only when
    // there is something to say, right next to the setting it belongs to. Every control uses the same height.
    // One size for every button in the main app (the size of Copy): same height and side padding, width follows the text.
    internal const double ButtonHeight = 28;
    internal static readonly Thickness ButtonPadding = new(12, 0, 12, 0);
    private const double SettingControlHeight = 34, SettingLabelWidth = 250, SettingControlWidth = 300;
    private readonly Dictionary<string, TextBlock> _rowMessages = new();
    private readonly Dictionary<string, System.Windows.Threading.DispatcherTimer> _rowTimers = new();
    private string _lastNotice = "";
    internal string NoticeText => _lastNotice;
    internal string SettingMessage(string key) => _rowMessages.TryGetValue(key, out var box) ? box.Text : "";

    private enum RowNoticeKind { Info, Success, Warning, Error }

    private Grid SettingRow(string key, string label, FrameworkElement control, string? hint = null)
    {
        var row = new Grid { MinHeight = 44, Margin = new Thickness(0, 0, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SettingLabelWidth) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SettingControlWidth) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        name.Children.Add(new TextBlock { Text = label });
        if (!string.IsNullOrEmpty(hint)) name.Children.Add(new TextBlock { Text = hint, Style = (Style)FindResource("MutedSmall"), Margin = new Thickness(0, 2, 12, 0) });
        Grid.SetColumn(control, 1); control.VerticalAlignment = VerticalAlignment.Center; control.HorizontalAlignment = HorizontalAlignment.Left;
        var message = new TextBlock { Style = (Style)FindResource("MutedSmall"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), FontSize = 12, Visibility = Visibility.Collapsed };
        Grid.SetColumn(message, 2);
        _rowMessages[key] = message;
        row.Children.Add(name); row.Children.Add(control); row.Children.Add(message);
        return row;
    }

    // Shows a short message beside a setting. Success fades after a few seconds; warnings stay until the next action.
    private void SetRowMessage(string key, string text, RowNoticeKind kind = RowNoticeKind.Info)
    {
        if (!_rowMessages.TryGetValue(key, out var box)) return;
        if (_rowTimers.Remove(key, out var old)) old.Stop();
        box.Text = text;
        box.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        box.Foreground = (Brush)FindResource(kind switch { RowNoticeKind.Success => "Success", RowNoticeKind.Warning => "Warning", RowNoticeKind.Error => "AccentHover", _ => "MutedText" });
        if (kind == RowNoticeKind.Success && text.Length != 0)
        {
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            timer.Tick += (_, _) => { timer.Stop(); _rowTimers.Remove(key); box.Text = ""; box.Visibility = Visibility.Collapsed; };
            _rowTimers[key] = timer; timer.Start();
        }
    }

    // Settings messages go beside their setting when the page exists; otherwise (for example at start-up) to the page notice.
    private void SettingNotice(string key, string text, RowNoticeKind kind = RowNoticeKind.Warning)
    {
        if (_rowMessages.ContainsKey(key)) { _lastNotice = text; SetRowMessage(key, text, kind); }
        else ShowNotice(text);
    }

    private Border Hairline() => new() { Height = 1, Background = (Brush)FindResource("Border"), Margin = new Thickness(0, 0, 0, 0) };
    private TextBlock Section(string text) => new() { Text = text, Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0, 22, 0, 6) };
    private TextBlock ValueText(string text) => new() { Text = text, Style = (Style)FindResource("MutedSmall"), TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 200, VerticalAlignment = VerticalAlignment.Center, ToolTip = text };

    internal const string AboutDisclaimerText = "Afterline is an independent, unofficial tool. It is not affiliated with, endorsed by, or approved by Rockstar Games, Cfx.re, FiveM, or any server or community; those names are used only to describe compatibility.";
    internal const string AboutPrivacyText = "Afterline works on your own computer and saves your chat logs and screenshots there. It does not upload anything and contacts the internet only when you press Check for updates, which asks GitHub for the latest release. Logs contain other players' messages, so be careful about what you share, and follow the rules of the servers you play on. Using any third-party tool is at your own risk.";
    internal static readonly Uri OwnerUri = new("https://github.com/infamiera");

    private Hyperlink AboutLink(string title, Uri uri)
    {
        var link = new Hyperlink(new Run(title)) { NavigateUri = uri, Foreground = (Brush)FindResource("Text") };
        link.RequestNavigate += (_, e) =>
        {
            e.Handled = true;
            try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        };
        return link;
    }

    // The three disclaimer paragraphs; the project and owner names are links.
    private TextBlock BuildDisclaimerBlock()
    {
        var block = new TextBlock { Style = (Style)FindResource("MutedSmall"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        block.Inlines.Add(new Run(AboutDisclaimerText));
        block.Inlines.Add(new LineBreak()); block.Inlines.Add(new LineBreak());
        block.Inlines.Add(new Run(AboutPrivacyText));
        block.Inlines.Add(new LineBreak()); block.Inlines.Add(new LineBreak());
        block.Inlines.Add(new Run("Afterline is provided as is, without warranty. Please download it only from the official "));
        block.Inlines.Add(AboutLink("GitHub project", GitHubUri));
        block.Inlines.Add(new Run(" by "));
        block.Inlines.Add(AboutLink("infamiera", OwnerUri));
        block.Inlines.Add(new Run("."));
        return block;
    }

    private TextBlock BuildCopyrightBlock()
    {
        var block = new TextBlock { Style = (Style)FindResource("MutedSmall"), Margin = new Thickness(0, 8, 0, 0) };
        block.Inlines.Add(new Run("\u00A9 2026 "));
        block.Inlines.Add(AboutLink("infamiera", OwnerUri));
        block.Inlines.Add(new Run(". All rights reserved."));
        return block;
    }

    private Button SettingButton(string text, Action click)
    {
        var button = new Button { Content = text, Height = ButtonHeight, Padding = ButtonPadding, VerticalAlignment = VerticalAlignment.Center };
        button.Click += (_, _) => click();
        return button;
    }

    // A folder row: the path (trimmed, full path on hover) and an Open button that acts.
    private Grid FolderRow(string key, string label, Action open, Action? choose = null, string? hint = null)
    {
        var holder = new StackPanel { Orientation = Orientation.Horizontal };
        holder.Children.Add(SettingButton("Open", open));
        if (choose is not null) { var set = SettingButton("Set path", choose); set.Margin = new Thickness(10, 0, 0, 0); holder.Children.Add(set); }
        return SettingRow(key, label, holder, hint);
    }

    private StackPanel NewSettingsTab(params UIElement[] items)
    {
        var panel = new StackPanel { Visibility = Visibility.Collapsed };
        if (items.Length > 0 && items[0] is TextBlock first) first.Margin = new Thickness(0, 12, 0, 6);
        bool previousWasRow = false;
        foreach (UIElement item in items)
        {
            bool isRow = item is Grid;
            if (previousWasRow && isRow) panel.Children.Add(Hairline());
            panel.Children.Add(item);
            previousWasRow = isRow;
        }
        return panel;
    }

    private void BuildSettingsPage()
    {
        _settingsPage = new Grid();
        _settingsPage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _settingsPage.RowDefinitions.Add(new RowDefinition());
        _settingsPage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var tabBar = new Border { BorderBrush = (Brush)FindResource("Border"), BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 0, 0, 4) };
        var tabRow = new StackPanel { Orientation = Orientation.Horizontal };
        tabBar.Child = tabRow;
        var content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(content, 1);
        var tabContent = new Grid(); content.Content = tabContent;
        _settingsPage.Children.Add(tabBar); _settingsPage.Children.Add(content);
        var restartFooter = BuildRestartFooter(); Grid.SetRow(restartFooter, 2); _settingsPage.Children.Add(restartFooter);

        void Tab(string title, StackPanel page)
        {
            int index = _settingsTabs.Count;
            var button = new Button { Content = new TextBlock { Text = title }, Style = (Style)FindResource("TabButton"), Margin = new Thickness(0, 0, 22, -1) };
            button.Click += (_, _) => TrySelectSettingsTab(index);
            _settingsTabs.Add(button); _settingsTabPages.Add(page);
            tabRow.Children.Add(button); tabContent.Children.Add(page);
        }

        // The four display switches are the same ones as in Live Chat: one shared state, remembered between launches.
        _settingsOoc = MakeToggle(string.Empty, _liveShowOoc, on => ApplyLiveFilterV3(on, null));
        _settingsIc = MakeToggle(string.Empty, _liveShowIc, on => ApplyLiveFilterV3(null, on));
        _settingsTimestamps = MakeToggle(string.Empty, _settings.ShowLiveTimestamps, on => SetDisplayStyle(on, null));
        _settingsColors = MakeToggle(string.Empty, _settings.ColorizeRoleplayLines, on => SetDisplayStyle(null, on));
        _settingsStartWithWindows = MakeToggle(string.Empty, StartWithWindowsEnabled(), SetStartWithWindows);
        _settingsStartMinimized = MakeToggle(string.Empty, _startMinimized, SetStartMinimized);
        _settingsMinimizeToTray = MakeToggle(string.Empty, _minimizeToTray, SetMinimizeToTray);
        _settingsShotEnabled = MakeToggle(string.Empty, _shotEnabled, SetScreenshotsEnabled);
        _settingsCaptureAuto = MakeToggle(string.Empty, _captureAutoSaved, on => Stage("captureAuto", on != _captureAutoSaved, () => SetCaptureAuto(on), () => Revert(_settingsCaptureAuto, _captureAutoSaved)));
        _settingsAutoScroll = MakeToggle(string.Empty, _autoScrollDefault, on => { if (!SetAutoScrollDefault(on)) { _syncingToggles = true; _settingsAutoScroll!.IsChecked = !on; _autoScrollDefault = !on; _syncingToggles = false; } });

        Tab("General", NewSettingsTab(
            Section("FOLDERS"),
            FolderRow("logsFolder", "Logs", OpenLogsFolder, ChooseLogsFolder, "Set path applies at next start"),
            FolderRow("shotsFolder", "Screenshots", OpenScreenshotsFolder, ChooseScreenshotFolder),
            Section("STARTUP"),
            SettingRow("startWithWindows", "Start with Windows", _settingsStartWithWindows!),
            SettingRow("startMinimized", "Start minimized", _settingsStartMinimized!, "Applies at next start"),
            SettingRow("minimizeToTray", "Minimize to tray", _settingsMinimizeToTray!, "Close also hides it; capture keeps running")));
        Tab("Capture and display", NewSettingsTab(
            Section("DISPLAY"),
            SettingRow("ooc", "Show OOC", _settingsOoc),
            SettingRow("ic", "Show IC", _settingsIc),
            SettingRow("timestamps", "Timestamps", _settingsTimestamps),
            SettingRow("colors", "Automatic chat colors", _settingsColors),
            SettingRow("autoScroll", "Auto-scroll by default", _settingsAutoScroll!, "Applies at next start"),
            Section("LIVE FEED"),
            SettingRow("liveLimit", "Maximum live messages", BuildLiveLimitBox(), "Display only, logs keep everything"),
            SettingRow("captureAuto", "Capture automatically", _settingsCaptureAuto!, "Applies at next start"),
            SettingRow("recheck", "FiveM connection", BuildRecheckButton(), "Use if capture seems stuck"),
            Section("LOG READER"),
            SettingRow("highlight", "Highlight words", BuildHighlightBox(), "Names or words, separated by commas. Log Reader only")));
        Tab("Screenshots", NewSettingsTab(
            Section("SCREENSHOTS"),
            SettingRow("shotEnabled", "Enable screenshot capture", _settingsShotEnabled!, "Use windowed or borderless"),
            SettingRow("shotHotkey", "Hotkey", BuildScreenshotHotkeyField(), "Needs Ctrl, Alt or Shift"),
            SettingRow("shotFormat", "Format", BuildScreenshotFormatBox()),
            FolderRow("shotFolder", "Folder", OpenScreenshotsFolder, ChooseScreenshotFolder)));
        Tab("Keybinds", NewSettingsTab(
            Section("SHORTCUTS"),
            SettingRow("Find", "Find", BuildKeybindField("Find")),
            SettingRow("Open log", "Open log", BuildKeybindField("Open log")),
            SettingRow("Copy", "Copy", BuildKeybindField("Copy")),
            SettingRow("Copy with context", "Copy with context", BuildKeybindField("Copy with context")),
            new TextBlock { Text = "Click a shortcut, then press the keys. Delete resets it.", Style = (Style)FindResource("MutedSmall"), Margin = new Thickness(0, 8, 0, 0) }));
        string version = CurrentVersionText();
        Tab("Updates", BuildUpdatesTab());
        var links = new StackPanel { Orientation = Orientation.Horizontal };
        links.Children.Add(MakeLink("GitHub", GitHubUri));
        links.Children.Add(new TextBlock { Text = "  |  ", Style = (Style)FindResource("MutedSmall") });
        links.Children.Add(MakeLink("Report Issues", IssuesUri));
        Tab("About", NewSettingsTab(
            Section("AFTERLINE"),
            SettingRow("version", "Version", ValueText(version)),
            SettingRow("project", "Project", links),
            SettingRow("diagnostics", "Diagnostics", SettingButton("Copy diagnostics", CopyDiagnostics)),
            new TextBlock { Text = "For bug reports: version, capture state, storage and recent errors. No chat lines.", Style = (Style)FindResource("MutedSmall"), Margin = new Thickness(0, 8, 0, 0) },
            Section("DISCLAIMER"),
            BuildDisclaimerBlock(),
            BuildCopyrightBlock()));
        _pages.Children.Add(_settingsPage);
        SelectSettingsTab(0);
        RefreshLiveLimitWarning();
    }
}
