// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using Afterline.Services;

namespace Afterline;

// A custom screenshot folder: chosen with a folder picker, saved in the private profile, and used by the screenshot hotkey and
// every Screenshots link. The logs folder is not changeable here: it lives inside the private profile that capture owns.
internal sealed partial class PrivateCaptureWindow
{
    private bool _shotFolderBlocked;
    // Replaced in tests. Receives the current folder and returns the chosen folder, or null when cancelled.
    internal Func<string?, string?> FolderPicker = current =>
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choose the screenshot folder" };
        if (!string.IsNullOrWhiteSpace(current) && Directory.Exists(current)) dialog.InitialDirectory = current;
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    };
    internal string ScreenshotFolderPath => _settings.ScreenshotFolder;

    private void InitializeFolders()
    {
        if (_leanSession.PrivateProfile is not { } profile) return;
        var saved = ScreenshotFolderPreference.Load(profile, out string warning);
        if (warning.Length != 0) { _shotFolderBlocked = true; ShowNotice(warning); }
        if (saved is not null) _settings.ScreenshotFolder = saved.Path;
        else if (profile.BesideProgram) _settings.ScreenshotFolder = FirstRunChecks.ScreenshotFolderFor(AppFolder.Root);
        if (profile.ArchiveRootWarning.Length != 0) ShowNotice(profile.ArchiveRootWarning);
    }

    // Set path for the logs: only records the request; the folder is used from the next start, after a safety check.
    internal void ChooseLogsFolder()
    {
        if (_leanClosing || _leanSession.PrivateProfile is not { } profile) return;
        string? chosen;
        try { chosen = FolderPicker(profile.ArchiveRoot); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { SettingNotice("logsFolder", "Could not open the folder picker."); return; }
        if (chosen is null) return;
        bool useDefault = Path.IsPathFullyQualified(chosen) && PrivateProfile.Same(chosen, profile.BesideProgram ? ArchiveRootPreference.LogsBesideProgram : profile.DefaultArchiveRoot);
        if (!useDefault && ArchiveRootPreference.Validate(profile, chosen) is { } problem) { SettingNotice("logsFolder", problem); return; }
        string target = useDefault ? "" : PrivateProfile.Full(chosen);
        string future = ArchiveRootPreference.PendingRequest(profile) ?? profile.ExternalArchiveRoot ?? "";
        // The Logs folder next to the program is the default for this kind of profile, so it counts as "nothing chosen".
        if (profile.BesideProgram && future.Length != 0 && PrivateProfile.Same(future, ArchiveRootPreference.LogsBesideProgram)) future = "";
        bool besideProgram = target.Length != 0 && PrivateProfile.Same(target, ArchiveRootPreference.LogsBesideProgram);
        string moveHint = besideProgram ? " Close Afterline first, then move your existing log folders (such as 2025 and 2026) into it yourself; Afterline does not move them." : " Old logs stay where they are.";
        string stagedMessage = target.Length == 0 ? "Not saved yet. The default folder is used from the next start." : "Not saved yet. Used from the next start." + moveHint;
        Stage("logsFolder", !string.Equals(future, target, StringComparison.OrdinalIgnoreCase), () =>
        {
            ArchiveRootPreference.SetRequest(profile, target);
            SettingNotice("logsFolder", target.Length == 0 ? "Saved. The default folder is used from the next start." : "Saved. Used from the next start." + moveHint, RowNoticeKind.Info);
            return true;
        }, () => SetRowMessage("logsFolder", ""));
        SettingNotice("logsFolder", _draft.ContainsKey("logsFolder") ? stagedMessage : "", RowNoticeKind.Info);
    }

    internal void ShowStartupNotice(string text) => ShowNotice(text);

    internal void ChooseScreenshotFolder()
    {
        if (_leanClosing) return;
        string? chosen;
        try { chosen = FolderPicker(_settings.ScreenshotFolder); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { SettingNotice("shotsFolder", "Could not open the folder picker."); return; }
        if (chosen is null) return;
        if (!ScreenshotFolderPreference.IsUsable(chosen)) { SettingNotice("shotsFolder", "That folder cannot be used."); return; }
        if (!_shotFolderBlocked && _leanSession.PrivateProfile is { } profile)
        {
            try
            {
                // The default folder next to the program is not saved, so it keeps following the program when its folder is moved.
                if (profile.BesideProgram && PrivateProfile.Same(chosen, FirstRunChecks.ScreenshotFolderFor(AppFolder.Root))) ScreenshotFolderPreference.Clear(profile);
                else ScreenshotFolderPreference.Save(profile, chosen);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { SettingNotice("shotsFolder", "Could not save the folder. " + ex.Message); return; }
        }
        _settings.ScreenshotFolder = chosen;
        SetRowMessage("shotsFolder", ""); SetRowMessage("shotFolder", "");
        SettingNotice("shotsFolder", "Screenshot folder set.", RowNoticeKind.Success);
    }
}
