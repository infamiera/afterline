// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows.Controls;
using Afterline.Services;

namespace Afterline;

// "Maximum live messages": how many lines the Live Chat list keeps on screen. Display only: capture, the pending queue
// and the saved logs are untouched, and lowering the number only drops the oldest lines from the list.
internal sealed partial class PrivateCaptureWindow
{
    private int _liveLimit = LiveLimitPreference.Default;
    private bool _liveLimitBlocked;
    private ComboBox? _settingsLiveLimit;
    internal ComboBox? SettingsLiveLimitBox => _settingsLiveLimit;
    internal int LiveLimit => _liveLimit;

    private void InitializeLiveLimit()
    {
        if (_leanSession.PrivateProfile is not { } profile) return;
        var saved = LiveLimitPreference.Load(profile, out string warning);
        if (warning.Length != 0) { _liveLimitBlocked = true; ShowNotice(warning); }
        if (saved is not null) _liveLimit = saved.Value;
    }

    private void SetLiveLimit(int value)
    {
        int previous = _liveLimit;
        _liveLimit = value;
        if (!_liveLimitBlocked && _leanSession.PrivateProfile is { } profile)
        {
            try { LiveLimitPreference.Save(profile, value); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                SettingNotice("liveLimit", "Could not save the maximum live messages setting. " + ex.Message);
                _liveLimit = previous;
                if (_settingsLiveLimit is not null) { _syncingToggles = true; _settingsLiveLimit.SelectedItem = previous; _syncingToggles = false; }
                return;
            }
        }
        if (_live.Count > _liveLimit) _live.ReplaceAll(_live.TakeLast(_liveLimit).ToArray());
        RefreshLiveLimitWarning();
    }

    // Shown beside the setting only while the chosen number is above the recommended one.
    private void RefreshLiveLimitWarning() => SetRowMessage("liveLimit", _liveLimit > LiveLimitPreference.Recommended ? "Above " + LiveLimitPreference.Recommended + " may lag." : "", RowNoticeKind.Warning);

    private ComboBox BuildLiveLimitBox()
    {
        var box = new ComboBox { Width = 120, Height = SettingControlHeight };
        foreach (int option in LiveLimitPreference.Allowed) box.Items.Add(option);
        box.SelectedItem = _liveLimit;
        box.SelectionChanged += (_, _) => { if (!_syncingToggles && box.SelectedItem is int value && value != _liveLimit) SetLiveLimit(value); };
        _settingsLiveLimit = box;
        return box;
    }
}
