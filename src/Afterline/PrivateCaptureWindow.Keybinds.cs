// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Afterline.Models;
using Afterline.Services;

namespace Afterline;

// Keyboard shortcuts for the main app: Find, Open log, Copy and Copy with context. They only act on what is on screen
// (the Live Chat list or the Log Reader); none of them touches capture. Rebinding is on Settings > Keybinds.
internal sealed partial class PrivateCaptureWindow
{
    internal const string DefaultFind = "Ctrl+F", DefaultOpenLog = "Ctrl+O", DefaultCopy = "Ctrl+C", DefaultCopyContext = "Ctrl+Shift+C";
    internal static readonly string[] KeybindNames = { "Find", "Open log", "Copy", "Copy with context" };
    private const int ContextLines = 5;

    private PageKind _currentPage = PageKind.Live;
    private bool _capturingKeybind, _keybindSaveBlocked;
    private string _findText = string.Empty;
    private Border? _findBar;
    private TextBox? _findBox;
    private TextBlock? _findCount;
    internal TextBox? FindBox => _findBox;
    internal PageKind CurrentPage => _currentPage;
    internal bool FindBarVisible => _findBar?.Visibility == Visibility.Visible;
    internal Func<Task>? PickLogOverride;
    internal Action<string> SetClipboardText = text => Clipboard.SetText(text);

    // ---- key text ----------------------------------------------------------------------------------------------
    internal static string FormatKeys(Key key, ModifierKeys modifiers)
    {
        var parts = new List<string>();
        if ((modifiers & ModifierKeys.Control) != 0) parts.Add("Ctrl");
        if ((modifiers & ModifierKeys.Shift) != 0) parts.Add("Shift");
        if ((modifiers & ModifierKeys.Alt) != 0) parts.Add("Alt");
        parts.Add(key == Key.Return ? "Enter" : key == Key.Escape ? "Esc" : key.ToString());
        return string.Join('+', parts);
    }

    internal static bool TryParseKeys(string? text, out Key key, out ModifierKeys modifiers)
    {
        key = Key.None; modifiers = ModifierKeys.None;
        if (string.IsNullOrWhiteSpace(text)) return false;
        foreach (string part in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)) modifiers |= ModifierKeys.Control;
            else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase)) modifiers |= ModifierKeys.Shift;
            else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase)) modifiers |= ModifierKeys.Alt;
            else if (!Enum.TryParse(part.Equals("Enter", StringComparison.OrdinalIgnoreCase) ? nameof(Key.Return) : part.Equals("Esc", StringComparison.OrdinalIgnoreCase) ? nameof(Key.Escape) : part, true, out key)) return false;
        }
        return key != Key.None;
    }

    private static bool KeysMatch(string? text, KeyEventArgs e)
        => TryParseKeys(text, out Key key, out ModifierKeys modifiers) && (e.Key == Key.System ? e.SystemKey : e.Key) == key && Keyboard.Modifiers == modifiers;

    private string KeybindValue(string name) => name switch
    {
        "Find" => _settings.FindKeybind, "Open log" => _settings.OpenLogKeybind, "Copy" => _settings.CopyKeybind, _ => _settings.CopyContextKeybind
    };

    private void SetKeybindValue(string name, string value)
    {
        switch (name)
        {
            case "Find": _settings.FindKeybind = value; break;
            case "Open log": _settings.OpenLogKeybind = value; break;
            case "Copy": _settings.CopyKeybind = value; break;
            default: _settings.CopyContextKeybind = value; break;
        }
    }

    internal static string KeybindDefault(string name) => name switch { "Find" => DefaultFind, "Open log" => DefaultOpenLog, "Copy" => DefaultCopy, _ => DefaultCopyContext };

    // ---- load, save, rebind ------------------------------------------------------------------------------------
    private void InitializeKeybinds()
    {
        _settings.FindKeybind = DefaultFind; _settings.OpenLogKeybind = DefaultOpenLog; _settings.CopyKeybind = DefaultCopy; _settings.CopyContextKeybind = DefaultCopyContext;
        if (_leanSession.PrivateProfile is { } profile)
        {
            var saved = KeybindPreference.Load(profile, out string warning);
            if (warning.Length != 0) { _keybindSaveBlocked = true; ShowNotice(warning); }
            if (saved is not null && saved.Find.Length > 0 && TryParseKeys(saved.Find, out _, out _) && TryParseKeys(saved.OpenLog, out _, out _) && TryParseKeys(saved.Copy, out _, out _) && TryParseKeys(saved.CopyContext, out _, out _))
            { _settings.FindKeybind = saved.Find; _settings.OpenLogKeybind = saved.OpenLog; _settings.CopyKeybind = saved.Copy; _settings.CopyContextKeybind = saved.CopyContext; }
        }
        PreviewKeyDown += HandleKeybinds;
    }

    // Name of another shortcut already using these keys, or null.
    internal string? KeybindClash(string keys, string ownName)
        => KeybindNames.FirstOrDefault(name => name != ownName && string.Equals(KeybindValue(name), keys, StringComparison.OrdinalIgnoreCase));

    // Used by the Settings fields. Returns false with the name of the clashing shortcut, or with null when it could not be saved.
    internal bool TryRebind(string name, string keys, out string? clash)
    {
        clash = KeybindClash(keys, name);
        if (clash is not null || !TryParseKeys(keys, out _, out _)) return false;
        string previous = KeybindValue(name);
        SetKeybindValue(name, keys);
        if (!SaveKeybinds()) { SetKeybindValue(name, previous); return false; }
        return true;
    }

    private bool SaveKeybinds()
    {
        if (_keybindSaveBlocked || _leanSession.PrivateProfile is not { } profile) return true;
        try { KeybindPreference.Save(profile, _settings.FindKeybind, _settings.OpenLogKeybind, _settings.CopyKeybind, _settings.CopyContextKeybind); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { SettingNotice("Find", "Could not save shortcuts. " + ex.Message); return false; }
    }

    // A click-then-press field for Settings > Keybinds.
    private TextBox BuildKeybindField(string name)
    {
        var field = new TextBox { Text = KeybindValue(name), IsReadOnly = true, Height = SettingControlHeight, Width = 180, Padding = new Thickness(10, 0, 10, 0), TextAlignment = TextAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, ToolTip = "Click, then press the shortcut. Delete or Backspace restores the default." };
        string previous = field.Text;
        field.PreviewMouseLeftButtonDown += (_, e) => { e.Handled = true; previous = KeybindValue(name); _capturingKeybind = true; field.Text = "Press keys…"; field.Focus(); };
        field.PreviewKeyDown += (_, e) =>
        {
            if (!_capturingKeybind) return;
            Key pressed = e.Key == Key.System ? e.SystemKey : e.Key;
            e.Handled = true;
            if (pressed is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;
            _capturingKeybind = false;
            if (pressed == Key.Escape) { field.Text = previous; return; }
            string keys = pressed is Key.Delete or Key.Back ? KeybindDefault(name) : FormatKeys(pressed, Keyboard.Modifiers);
            if (TryRebind(name, keys, out string? clash)) { field.Text = keys; SetRowMessage(name, ""); }
            else { field.Text = previous; SettingNotice(name, clash is null ? "That shortcut could not be saved." : $"{keys} is already used by {clash}. Pick another shortcut."); }
        };
        field.LostKeyboardFocus += (_, _) => { if (_capturingKeybind) { _capturingKeybind = false; field.Text = KeybindValue(name); } };
        return field;
    }
    private const double OptionsRowHeight = 28;

    // ---- key handling ------------------------------------------------------------------------------------------
    private void HandleKeybinds(object sender, KeyEventArgs e)
    {
        if (_leanClosing || _capturingKeybind) return;
        if (KeysMatch(_settings.FindKeybind, e))
        {
            if (_currentPage is PageKind.Live or PageKind.Reader) { ShowFindBar(); e.Handled = true; }
            return;
        }
        if (e.Key == Key.Escape && FindBarVisible && Keyboard.FocusedElement is TextBox focused && ReferenceEquals(focused, _findBox)) { HideFindBar(); e.Handled = true; return; }
        // F3 / Shift+F3 step through the lines Find shows (also while the Find box has the keyboard).
        if (e.Key == Key.F3 && _currentPage == PageKind.Reader && (Keyboard.Modifiers == ModifierKeys.None || Keyboard.Modifiers == ModifierKeys.Shift)) { StepMatch(Keyboard.Modifiers == ModifierKeys.None); e.Handled = true; return; }
        if (Keyboard.FocusedElement is TextBox { IsVisible: true }) return;
        if (KeysMatch(_settings.OpenLogKeybind, e)) { e.Handled = true; ShowReader(); _ = (PickLogOverride ?? PickLogAsync)(); }
        else if (KeysMatch(_settings.CopyContextKeybind, e)) { if (CopySelection(ContextLines)) e.Handled = true; }
        else if (KeysMatch(_settings.CopyKeybind, e)) { if (CopySelection(0)) e.Handled = true; }
        // Fixed shortcut (not rebindable): Ctrl+B bookmarks the selected lines in the Log Reader. A shortcut the user chose above wins.
        else if (_currentPage == PageKind.Reader && KeysMatch("Ctrl+B", e)) { ToggleBookmarkOnSelection(); e.Handled = true; }
        else if (_currentPage == PageKind.Reader && KeysMatch("Ctrl+G", e)) { AskGoToLine(); e.Handled = true; }
    }

    // Copies the selected lines of the page on screen, with N lines around them for "with context". Returns whether anything was copied.
    internal bool CopySelection(int context)
    {
        string[] lines;
        if (_currentPage == PageKind.Reader)
        {
            var selected = _readerList.SelectedItems.OfType<LogReaderLineItem>().ToList();
            if (selected.Count == 0) return false;
            int first = selected.Min(row => row.LineNumber) - context, last = selected.Max(row => row.LineNumber) + context;
            lines = _reader.Where(row => row.LineNumber >= first && row.LineNumber <= last).OrderBy(row => row.LineNumber).Select(row => row.RawLine).ToArray();
        }
        else if (_currentPage == PageKind.Live)
        {
            var selected = _liveList.SelectedItems.OfType<ChatEntry>().ToList();
            if (selected.Count == 0) return false;
            var all = _live.ToList();
            int first = Math.Max(0, selected.Min(entry => all.IndexOf(entry)) - context), last = Math.Min(all.Count - 1, selected.Max(entry => all.IndexOf(entry)) + context);
            lines = all.Skip(first).Take(last - first + 1).Select(entry => entry.Display).ToArray();
        }
        else return false;
        if (lines.Length == 0) return false;
        try { SetClipboardText(string.Join(Environment.NewLine, lines)); return true; }
        catch (System.Runtime.InteropServices.ExternalException) { ShowNotice("Clipboard busy. Try again."); return false; }
    }

    // ---- find bar ----------------------------------------------------------------------------------------------
    private Border BuildFindBar()
    {
        _findBox = new TextBox { Width = 260, Height = OptionsRowHeight, Padding = new Thickness(8, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Show only lines containing this text. Esc closes." };
        _findBox.TextChanged += (_, _) => { _findText = _findBox.Text.Trim(); RefreshFindFilters(); };
        _findCount = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0), Style = (Style)FindResource("MutedSmall") };
        var close = new Button { Content = "✕", Width = OptionsRowHeight, Height = OptionsRowHeight, Padding = new Thickness(0), ToolTip = "Close Find" };
        close.Click += (_, _) => HideFindBar();
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock { Text = "Find", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Style = (Style)FindResource("MutedSmall") });
        row.Children.Add(_findBox); row.Children.Add(_findCount); row.Children.Add(close);
        _findBar = new Border { Child = row, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
        return _findBar;
    }

    internal void ShowFindBar()
    {
        if (_findBar is null) return;
        _findBar.Visibility = Visibility.Visible;
        _findBox!.Focus(); _findBox.SelectAll();
        RefreshFindFilters();
    }

    internal void HideFindBar()
    {
        if (_findBar is null) return;
        _findBar.Visibility = Visibility.Collapsed;
        _findBox!.Text = string.Empty; _findText = string.Empty;
        RefreshFindFilters();
        // Give the keyboard back to the list, so the copy shortcuts work right after closing Find.
        (_currentPage == PageKind.Reader ? _readerList : _liveList).Focus();
    }

    internal bool FindMatches(string? text) => _findText.Length == 0 || (text ?? string.Empty).Contains(_findText, StringComparison.OrdinalIgnoreCase);

    private void RefreshFindFilters()
    {
        CollectionViewSource.GetDefaultView(_live).Refresh();
        CollectionViewSource.GetDefaultView(_reader).Refresh();
        if (_findCount is not null)
            _findCount.Text = _findText.Length == 0 ? string.Empty : $"{(_currentPage == PageKind.Reader ? CollectionViewSource.GetDefaultView(_reader).Cast<object>().Count() : _liveList.Items.Count):N0} shown";
    }
}
