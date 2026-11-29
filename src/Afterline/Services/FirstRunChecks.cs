// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
namespace Afterline.Services;

// The choices made in the first-launch setup. Nothing is created until the user finishes. The data, logs and screenshots live
// next to the program, so there is no folder to choose here.
internal sealed record FirstRunChoices(string ScreenshotFolder, bool StartWithWindows, bool MinimizeToTray, bool CaptureAuto, bool ScreenshotsOn);

// Read-only checks used by the first-launch setup. They never create or write anything permanent.
internal static class FirstRunChecks
{
    internal const string MoveAdvice = " Move Afterline.exe and Afterline Studio.exe to the folder where you want to keep them, then start again.";
    internal const int MaximumProgramFolderLength = 150;

    internal static string ScreenshotFolderFor(string appFolder) => Path.Combine(appFolder, "Screen Capture");

    internal static bool IsCloudSynced(string path)
        => path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part =>
            part.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase) || part.StartsWith("Dropbox", StringComparison.OrdinalIgnoreCase)
            || part.Equals("Google Drive", StringComparison.OrdinalIgnoreCase) || part.Equals("iCloudDrive", StringComparison.OrdinalIgnoreCase));

    private static bool IsInside(string root, string path)
    {
        try
        {
            string a = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)), b = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    // A message when the program folder cannot hold the Afterline data (it lives next to the program), otherwise an empty string.
    // The temporary and Downloads folders can be replaced for tests.
    internal static string ProgramFolderProblem(string? appFolder, long minimumFreeBytes = 1L * 1024 * 1024 * 1024, string? tempPath = null, string? downloadsPath = null)
    {
        if (string.IsNullOrWhiteSpace(appFolder)) return "Afterline could not find its own folder." + MoveAdvice;
        string full;
        try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(appFolder)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return "This folder path is not valid." + MoveAdvice; }
        if (full.StartsWith(@"\\", StringComparison.Ordinal)) return "Afterline cannot keep its data on a network folder." + MoveAdvice;
        if (full.Length > MaximumProgramFolderLength) return "This folder path is too long." + MoveAdvice;
        if (IsCloudSynced(full)) return "This folder is synced to the cloud, which can lock files while Afterline writes." + MoveAdvice;
        string temp = tempPath ?? Path.GetTempPath();
        string downloads = downloadsPath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (IsInside(temp, full) || (tempPath is null && full.Contains(@"\AppData\Local\Temp\", StringComparison.OrdinalIgnoreCase) || full.EndsWith(@"\AppData\Local\Temp", StringComparison.OrdinalIgnoreCase)))
            return "Afterline is running from a temporary folder (for example inside a ZIP)." + MoveAdvice;
        if (IsInside(downloads, full)) return "Afterline is running from your Downloads folder." + MoveAdvice;
        foreach (var special in new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
            if (Environment.GetFolderPath(special) is { Length: > 0 } system && IsInside(system, full)) return "Windows does not allow Afterline to save its data in this folder." + MoveAdvice;
        string legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Afterline");
        if (IsInside(legacy, full)) return "This folder belongs to an earlier Afterline version." + MoveAdvice;
        try { PrivateProfile.NoReparse(full); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "Folders that use links are not supported." + MoveAdvice; }
        try
        {
            string? root = Path.GetPathRoot(full);
            if (root is null) return "This drive cannot be used." + MoveAdvice;
            var drive = new DriveInfo(root);
            if (drive.DriveType != DriveType.Fixed) return "Afterline needs a fixed drive in this PC, not a removable or network drive." + MoveAdvice;
            if (!drive.IsReady) return "That drive is not available." + MoveAdvice;
            if (drive.AvailableFreeSpace < minimumFreeBytes) return "That drive has less than 1 GB free." + MoveAdvice;
            string data = Path.Combine(full, PrivateProfileLocator.BesideFolderName);
            if (Directory.Exists(data) && !File.Exists(Path.Combine(data, "private-profile.json")) && !PrivateProfileLocator.IsOwnSkeleton(data)
                && Directory.EnumerateFileSystemEntries(data).Any(entry => Path.GetFileName(entry) != ".afterline-instance.lock"))
                return "A folder named Data next to Afterline is not Afterline's own." + MoveAdvice;
            string probe = Path.Combine(full, ".afterline-probe-" + Guid.NewGuid().ToString("N") + ".tmp");
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return "Afterline cannot write to this folder." + MoveAdvice; }
        return "";
    }
}
