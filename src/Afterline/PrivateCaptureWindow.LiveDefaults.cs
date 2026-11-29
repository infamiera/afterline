// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows.Controls;
using Afterline.Services;

namespace Afterline;

// "Auto-scroll by default": the state the pause button has when Live Chat starts. It does not change the current state,
// and it never touches capture. Applied at the next launch.
internal sealed partial class PrivateCaptureWindow
{
    private bool _autoScrollDefault = true, _autoScrollDefaultBlocked;
    private CheckBox? _settingsAutoScroll;
    internal CheckBox? SettingsAutoScrollCheck => _settingsAutoScroll;
    internal bool AutoScrollDefault => _autoScrollDefault;

    // Called while the window is built; returns the state Live Chat should start with.
    private bool LoadAutoScrollDefault()
    {
        if (_leanSession.PrivateProfile is not { } profile) return true;
        var saved = AutoScrollPreference.Load(profile, out string warning);
        if (warning.Length != 0) { _autoScrollDefaultBlocked = true; ShowNotice(warning); }
        _autoScrollDefault = saved?.Default ?? true;
        return _autoScrollDefault;
    }

    private bool SetAutoScrollDefault(bool value)
    {
        _autoScrollDefault = value;
        if (_autoScrollDefaultBlocked || _leanSession.PrivateProfile is not { } profile) return true;
        try { AutoScrollPreference.Save(profile, value); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { SettingNotice("autoScroll", "Could not save the auto-scroll setting. " + ex.Message); return false; }
    }
}
