// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
namespace Afterline.Services;

// The choices made in the first-launch setup. Nothing is created until the user finishes.
internal sealed record FirstRunChoices(string DataFolder, string ScreenshotFolder, bool StartWithWindows, bool MinimizeToTray, bool CaptureAuto, bool ScreenshotsOn);

// Read-only checks used by the first-launch setup. They never create or write anything.
internal static class FirstRunChecks
{
    // Suggested folder for data and logs: Documents\Afterline, or the user profile folder when Documents is synced to a cloud service.
    internal static string SuggestedDataFolder()
    {
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (documents.Length == 0 || IsCloudSynced(documents))
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Afterline");
        return Path.Combine(documents, "Afterline");
    }

    // Any folder may be chosen. When it already holds files, Afterline keeps its own files in an "Afterline" subfolder of it
    // (existing files are never touched or adopted). Otherwise the chosen folder itself is used.
    internal static string EffectiveFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return path ?? "";
        try
        {
            string full = Path.GetFullPath(path);
            if (Directory.Exists(full) && Directory.EnumerateFileSystemEntries(full).Any(entry => Path.GetFileName(entry) != ".afterline-instance.lock"))
                return Path.Combine(full, "Afterline");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or PathTooLongException) { }
        return path;
    }

    internal static string SuggestedScreenshotFolder(string dataFolder) => Path.Combine(dataFolder, "Screenshots");

    internal static bool IsCloudSynced(string path)
        => path.Contains("OneDrive", StringComparison.OrdinalIgnoreCase) || path.Contains("Dropbox", StringComparison.OrdinalIgnoreCase)
           || path.Contains("Google Drive", StringComparison.OrdinalIgnoreCase) || path.Contains("iCloudDrive", StringComparison.OrdinalIgnoreCase);

    private static bool IsInside(string root, string path)
    {
        try
        {
            string a = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)), b = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    // A message when the folder cannot hold the Afterline data and logs, otherwise an empty string.
    internal static string DataFolderProblem(string? path, string appFolder, long minimumFreeBytes = 1L * 1024 * 1024 * 1024)
    {
        if (string.IsNullOrWhiteSpace(path)) return "Choose a folder.";
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return "That path is not valid."; }
        if (!Path.IsPathFullyQualified(path) || full.Length > ArchiveRootPreference.MaximumPathLength) return "That path is not valid or is too long.";
        if (full.StartsWith(@"\\", StringComparison.Ordinal)) return "Network folders are not supported. Choose a folder on this PC.";
        if (string.Equals(Path.TrimEndingDirectorySeparator(full), Path.TrimEndingDirectorySeparator(Path.GetPathRoot(full) ?? ""), StringComparison.OrdinalIgnoreCase))
            return "Choose a folder, not a whole drive.";
        if (appFolder.Length > 0 && IsInside(appFolder, full)) return "Choose a folder outside the Afterline program folder.";
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (IsInside(Path.Combine(local, "Afterline"), full)) return "That folder is reserved. Choose another one.";
        if (IsInside(Path.GetTempPath(), full)) return "Choose a permanent folder, not a temporary one.";
        try
        {
            if (Directory.Exists(full) && Directory.EnumerateFileSystemEntries(full).Any(entry => Path.GetFileName(entry) != ".afterline-instance.lock"))
                return "That folder is not empty. Choose a new or empty folder.";
            string? root = Path.GetPathRoot(full);
            if (root is not null)
            {
                var drive = new DriveInfo(root);
                if (!drive.IsReady) return "That drive is not available.";
                if (drive.AvailableFreeSpace < minimumFreeBytes) return "That drive has less than 1 GB free.";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return "That folder cannot be checked: " + ex.Message; }
        return "";
    }

    // A warning that does not block: running from a temporary or Downloads folder or from inside a ZIP.
    internal static string AppFolderWarning(string appFolder)
    {
        string temp = Path.GetTempPath();
        string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (IsInside(temp, appFolder) || appFolder.Contains(@"\AppData\Local\Temp\", StringComparison.OrdinalIgnoreCase))
            return "Afterline is running from a temporary folder. Extract the whole ZIP to a permanent folder first, then start it from there.";
        if (IsInside(downloads, appFolder))
            return "Afterline is running from your Downloads folder. Moving it to a permanent folder first keeps updates and startup working.";
        return "";
    }

    internal static string CloudWarning(string path) => IsCloudSynced(path) ? "This folder is synced to the cloud, which can lock files while Afterline writes. A local folder is safer." : "";
}
