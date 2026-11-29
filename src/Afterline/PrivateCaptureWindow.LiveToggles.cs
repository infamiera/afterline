// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Afterline.Models;

namespace Afterline;

// Live Chat display toggles. They only change what the list shows. Capture, the journal and the log files never see them.
internal sealed partial class PrivateCaptureWindow
{
    private CheckBox? _liveOoc, _liveIc, _liveTimestamps, _liveColors, _readerTimestamps, _readerColors;
    private CheckBox? _settingsOoc, _settingsIc, _settingsTimestamps, _settingsColors;
    internal CheckBox? SettingsOocCheck => _settingsOoc;
    internal CheckBox? SettingsIcCheck => _settingsIc;
    internal CheckBox? SettingsTimestampsCheck => _settingsTimestamps;
    internal CheckBox? SettingsColorsCheck => _settingsColors;
    private bool _liveShowOoc = true, _liveShowIc = true, _syncingToggles, _viewSaveBlocked, _suppressViewSave;
    internal PrivateProfile? ViewProfile => _leanSession?.PrivateProfile;

    internal CheckBox LiveOocCheck => _liveOoc!;
    internal CheckBox LiveIcCheck => _liveIc!;
    internal CheckBox LiveTimestampsCheck => _liveTimestamps!;
    internal CheckBox LiveColorsCheck => _liveColors!;
    internal CheckBox? ReaderTimestampsCheck => _readerTimestamps;
    internal ListBox LiveListBox => _liveList;
    internal void ReplaceLiveRowsForTest(IEnumerable<ChatEntry> rows) => _live.ReplaceAll(rows.ToArray());

    private CheckBox MakeToggle(string title, bool initial, Action<bool> change)
    {
        var check = new CheckBox { Content = title, IsChecked = initial, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        check.Checked += (_, _) => { if (!_syncingToggles) change(true); };
        check.Unchecked += (_, _) => { if (!_syncingToggles) change(false); };
        return check;
    }

    // Four checkboxes for the bottom bar of Live Chat. System lines (capture started and so on) always stay visible.
    private StackPanel BuildLiveToggles()
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        // Restore the last choice (if any) before the boxes are built, so the list starts the way it was left.
        if (ViewProfile is { } profile)
        {
            var saved = LiveViewPreference.Load(profile, out string warning);
            if (warning.Length != 0) { _viewSaveBlocked = true; ShowNotice(warning); }
            if (saved is not null)
            {
                _liveShowOoc = saved.ShowOoc; _liveShowIc = saved.ShowIc;
                _settings.ShowLiveTimestamps = saved.ShowTimestamps; _settings.ColorizeRoleplayLines = saved.ShowColors;
                ChatEntry.ShowTimestamps = saved.ShowTimestamps; ChatEntry.ColorizeRoleplayLines = saved.ShowColors; ChatEntry.PlainText = !saved.ShowColors;
            }
        }
        _liveOoc = MakeToggle("OOC", _liveShowOoc, on => ApplyLiveFilterV3(on, null));
        _liveIc = MakeToggle("IC", _liveShowIc, on => ApplyLiveFilterV3(null, on));
        _liveTimestamps = MakeToggle("Timestamps", _settings.ShowLiveTimestamps, on => SetDisplayStyle(on, null));
        _liveColors = MakeToggle("Colors", _settings.ColorizeRoleplayLines, on => SetDisplayStyle(null, on));
        foreach (var check in new[] { _liveOoc, _liveIc, _liveTimestamps, _liveColors }) panel.Children.Add(check);
        CollectionViewSource.GetDefaultView(_live).Filter = item => item is not ChatEntry entry || (FindMatches(entry.Display) && (entry.IsSystemMessage || (entry.IsOocLine ? _liveShowOoc : _liveShowIc)));
        return panel;
    }

    // OOC and IC: one shared state for the Live Chat boxes and the Settings page boxes.
    internal void ApplyLiveFilterV3(bool? ooc, bool? ic)
    {
        if (ooc is bool o) _liveShowOoc = o;
        if (ic is bool i) _liveShowIc = i;
        _syncingToggles = true;
        try
        {
            foreach (var check in new[] { _liveOoc, _settingsOoc }) if (check is not null) check.IsChecked = _liveShowOoc;
            foreach (var check in new[] { _liveIc, _settingsIc }) if (check is not null) check.IsChecked = _liveShowIc;
        }
        finally { _syncingToggles = false; }
        CollectionViewSource.GetDefaultView(_live).Refresh();
        SaveLiveView();
    }

    // Timestamps and colors are shared with the Log Reader, so both pages' checkboxes follow each other.
    private void SetDisplayStyle(bool? timestamps, bool? colors)
    {
        if (timestamps is bool ts) { _settings.ShowLiveTimestamps = ts; ChatEntry.ShowTimestamps = ts; }
        if (colors is bool cl) { _settings.ColorizeRoleplayLines = cl; ChatEntry.ColorizeRoleplayLines = cl; ChatEntry.PlainText = !cl; }
        _syncingToggles = true;
        try
        {
            foreach (var check in new[] { _liveTimestamps, _readerTimestamps, _settingsTimestamps }) if (check is not null) check.IsChecked = _settings.ShowLiveTimestamps;
            foreach (var check in new[] { _liveColors, _readerColors, _settingsColors }) if (check is not null) check.IsChecked = _settings.ColorizeRoleplayLines;
        }
        finally { _syncingToggles = false; }
        _liveList.Items.Refresh();
        CollectionViewSource.GetDefaultView(_reader).Refresh();
        SaveLiveView();
    }

    // Remember the four choices. A failure only shows a notice; it never touches capture.
    private void SaveLiveView()
    {
        if (_viewSaveBlocked || _suppressViewSave || ViewProfile is not { } profile || _leanClosing) return;
        try { LiveViewPreference.Save(profile, _liveShowOoc, _liveShowIc, _settings.ShowLiveTimestamps, _settings.ColorizeRoleplayLines); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { SettingNotice("ooc", "Could not save view settings. " + ex.Message); }
    }

    // First and last line actually shown, so scrolling still works while a filter hides some lines.
    private object? FirstShown() => _liveList.Items.Count > 0 ? _liveList.Items[0] : null;
    private object? LastShown() => _liveList.Items.Count > 0 ? _liveList.Items[_liveList.Items.Count - 1] : null;
}
