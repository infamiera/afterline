// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using Afterline.Services;

namespace Afterline;

// Applies the first-launch choices through the same setters the Settings page uses, so nothing new is stored.
internal sealed partial class PrivateCaptureWindow
{
    internal void ApplyFirstRunChoices(FirstRunChoices choices)
    {
        if (_leanClosing) return;
        if (choices.StartWithWindows) SetStartWithWindows(true);
        if (choices.MinimizeToTray != _minimizeToTray) SetMinimizeToTray(choices.MinimizeToTray);
        if (choices.CaptureAuto != _captureAutoSaved) SetCaptureAuto(choices.CaptureAuto);
        if (choices.ScreenshotsOn) SetScreenshotsEnabled(true);
        if (!string.Equals(choices.ScreenshotFolder, _settings.ScreenshotFolder, StringComparison.OrdinalIgnoreCase)
            && ScreenshotFolderPreference.IsUsable(choices.ScreenshotFolder) && !_shotFolderBlocked && _leanSession.PrivateProfile is { } profile)
        {
            try { ScreenshotFolderPreference.Save(profile, choices.ScreenshotFolder); _settings.ScreenshotFolder = choices.ScreenshotFolder; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { }
        }
    }
}
