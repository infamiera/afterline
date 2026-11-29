// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
namespace Afterline.Services;

public static class AppPaths
{
    public static string LocalDataRoot => PrivateProfileRuntime.Current?.DataRoot ?? AfterlineLagDiagnostics.ProfileRoot ?? NormalRoot.Value;
    private static class NormalRoot
    {
        internal static readonly string Value = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Afterline");
    }

    public static string SettingsFile => Path.Combine(LocalDataRoot, "settings.json");
    public static string DiagnosticLog => Path.Combine(LocalDataRoot, "Logs", "afterline.log");
    public static string DiagnosticPreviousSessionLog => Path.Combine(LocalDataRoot, "Logs", "afterline.previous-session.log");
    public static string DiagnosticPreviousSessionBackup => DiagnosticPreviousSessionLog + ".1";
    public static string DiagnosticBuildMarker => Path.Combine(LocalDataRoot, "Logs", "diagnostic-build.txt");
    public static string DiagnosticRunState => Path.Combine(LocalDataRoot, "Logs", "run-state.json");
    public static string ArchiveIndexFile => Path.Combine(LocalDataRoot, "Cache", "archive-index.json");
    public static string LastSessionCacheFile => Path.Combine(LocalDataRoot, "Cache", "last-session.txt");
    public static string RawCaptureCacheFile => Path.Combine(LocalDataRoot, "Cache", "raw-capture.json");
    public static string RawCapturePreviousCacheFile => Path.Combine(LocalDataRoot, "Cache", "raw-capture.previous.json");
    public static string EventCaptureJournalFile => Path.Combine(LocalDataRoot, "Cache", "event-capture.jsonl");
    public static string CaptureRunStateFile => Path.Combine(LocalDataRoot, "Cache", "capture-run.json");
    public static string PotentialDuplicateCandidatesFile => Path.Combine(LocalDataRoot, "Cache", "potential-duplicates.json");
    public static string NotesBookmarksFile => Path.Combine(LocalDataRoot, "Cache", "notes-bookmarks.json");
    public static string SearchHistoryFile => Path.Combine(LocalDataRoot, "Cache", "search-history.json");
    public static string EditorDictionaryFile => Path.Combine(LocalDataRoot, "Editor", "dictionary.lex");
    public static string ScreenshotGalleryIndexFile => Path.Combine(LocalDataRoot, "Cache", "screenshot-gallery.json");
    public static string ActiveSessionsDirectory => Path.Combine(LocalDataRoot, "Active Sessions");
    public static string RecoveryBackupsDirectory => Path.Combine(LocalDataRoot, "Recovery Backups");
    public static string ProfileDirectory => Path.Combine(LocalDataRoot, "Profile");
    public static string ProfilePictureFile => Path.Combine(ProfileDirectory, "avatar.png");
    public static string UpdatesDirectory => Path.Combine(LocalDataRoot, "Updates");
    public static string UpdateTransactionFile => Path.Combine(UpdatesDirectory, "update-transaction.json");
    public static string UpdateTransactionTemporaryFile => UpdateTransactionFile + ".tmp";

    public static void EnsureLocalDirectories()
    {
        Directory.CreateDirectory(LocalDataRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(DiagnosticLog)!);
        Directory.CreateDirectory(Path.GetDirectoryName(ArchiveIndexFile)!);
        Directory.CreateDirectory(ActiveSessionsDirectory);
        Directory.CreateDirectory(RecoveryBackupsDirectory);
        Directory.CreateDirectory(ProfileDirectory);
        Directory.CreateDirectory(UpdatesDirectory);
    }
}
