// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Diagnostics;

namespace Afterline.Services;

internal enum UpdateOutcome { Installed, RolledBack, NotStarted }

// Swaps the program files after the old program has exited, keeps one rollback copy until the new version has started
// successfully, and removes everything it created. Only the files that the new package ships are touched. Everything else in
// the program folder (such as the Logs folder) and the profile folder and locator are never touched.
internal static class UpdateApplier
{
    internal const string FolderName = ".update";
    // Names a package may never contain: the update folder and the folders Afterline keeps the user's data in next to the program.
    private static readonly HashSet<string> UserFolderNames = new(new[] { FolderName, "Logs", "Data", "Screen Capture" }, StringComparer.OrdinalIgnoreCase);
    private const string StagingName = "staging", RollbackName = "rollback", OkName = "started.ok", ResultName = "result.txt", ApplyName = "apply.txt";

    internal static string UpdateDir(string appFolder) => Path.Combine(appFolder, FolderName);
    private static string Staging(string appFolder) => Path.Combine(UpdateDir(appFolder), StagingName);
    private static string Rollback(string appFolder) => Path.Combine(UpdateDir(appFolder), RollbackName);
    private static string Ok(string appFolder) => Path.Combine(UpdateDir(appFolder), OkName);
    private static string Result(string appFolder) => Path.Combine(UpdateDir(appFolder), ResultName);
    private static string ApplyFile(string appFolder) => Path.Combine(UpdateDir(appFolder), ApplyName);

    internal static void DeleteFolder(string path)
    {
        if (!Directory.Exists(path)) return;
        foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            try { File.SetAttributes(file, FileAttributes.Normal); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        Directory.Delete(path, true);
    }

    private static void Retry(Action action)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { action(); return; }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < 8) { Thread.Sleep(400); }
        }
    }

    private static void CopyFolder(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
        foreach (string dir in Directory.GetDirectories(source)) CopyFolder(dir, Path.Combine(target, Path.GetFileName(dir)));
    }

    // The program files are exactly the top-level names that the new package ships (and that exist in the program folder now).
    // Any other file or folder beside the program (for example the Logs folder) is never moved, replaced or deleted.
    private static List<string> ProgramEntries(string appFolder, string packageRoot)
        => Directory.GetFileSystemEntries(packageRoot)
            .Select(entry => Path.GetFileName(entry))
            .Where(name => !string.Equals(name, FolderName, StringComparison.OrdinalIgnoreCase))
            .Select(name => Path.Combine(appFolder, name))
            .Where(path => File.Exists(path) || Directory.Exists(path))
            .ToList();

    // A package name that is a file where the user has a folder (or the other way round) would destroy or hide user data.
    private static string? NameClash(string appFolder, string packageRoot)
    {
        foreach (string entry in Directory.GetFileSystemEntries(packageRoot))
        {
            string name = Path.GetFileName(entry);
            if (UserFolderNames.Contains(name)) return name;
            string existing = Path.Combine(appFolder, name);
            if (Directory.Exists(entry) ? File.Exists(existing) : Directory.Exists(existing)) return name;
        }
        return null;
    }

    private static void MoveEntry(string from, string to)
    {
        if (Directory.Exists(from)) Directory.Move(from, to); else File.Move(from, to);
    }

    // Moves the rollback copy back. When new files were already copied in, they are removed first.
    private static void Restore(string appFolder, string packageRoot, bool clearFirst)
    {
        if (clearFirst)
            foreach (string entry in ProgramEntries(appFolder, packageRoot))
                Retry(() => { if (Directory.Exists(entry)) DeleteFolder(entry); else File.Delete(entry); });
        string rollback = Rollback(appFolder);
        if (!Directory.Exists(rollback)) return;
        foreach (string entry in Directory.GetFileSystemEntries(rollback))
        {
            string name = Path.GetFileName(entry);
            Retry(() => MoveEntry(entry, Path.Combine(appFolder, name)));
        }
        DeleteFolder(rollback);
    }

    // Runs in the helper (the new program started from the staging folder) after the old program has exited.
    // startNew starts the new program in the program folder and returns true once it has confirmed that it started (see Confirm).
    // startOld starts the previous program again after an undo.
    internal static UpdateOutcome Apply(string appFolder, Func<bool> startNew, Action startOld)
    {
        string root = ReleaseUpdater.FindProgramRoot(Staging(appFolder)) ?? "";
        if (root.Length == 0 || !File.Exists(Path.Combine(appFolder, "Afterline.exe"))) { Write(appFolder, "The update could not start because its files were missing."); return UpdateOutcome.NotStarted; }
        if (NameClash(appFolder, root) is { } clash) { Write(appFolder, "The update was not installed because \"" + clash + "\" in the program folder is not an Afterline file. Move it elsewhere and try again. Nothing was changed."); startOld(); return UpdateOutcome.NotStarted; }
        string rollback = Rollback(appFolder);
        bool copying = false;
        try
        {
            DeleteFolder(rollback);
            Directory.CreateDirectory(rollback);
            foreach (string entry in ProgramEntries(appFolder, root))
            {
                string name = Path.GetFileName(entry);
                Retry(() => MoveEntry(entry, Path.Combine(rollback, name)));
            }
            copying = true;
            CopyFolder(root, appFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Undo(appFolder, root, copying, "The update could not replace the program files (" + ex.Message + "). Your previous version was restored.", startOld);
        }
        bool started;
        try { started = startNew(); } catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { started = false; }
        if (!started) return Undo(appFolder, root, true, "The new version did not start, so your previous version was restored.", startOld);
        DeleteFolder(rollback);
        Write(appFolder, "");
        return UpdateOutcome.Installed;
    }

    private static UpdateOutcome Undo(string appFolder, string packageRoot, bool clearFirst, string message, Action startOld)
    {
        try { Restore(appFolder, packageRoot, clearFirst); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Write(appFolder, "The update failed and your previous files could not be put back automatically (" + ex.Message + "). They are in " + Rollback(appFolder) + ".");
            return UpdateOutcome.NotStarted;
        }
        Write(appFolder, message);
        startOld();
        return UpdateOutcome.RolledBack;
    }

    private static void Write(string appFolder, string message)
    {
        try { File.WriteAllText(Result(appFolder), message); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // The app calls this just before it closes for an update. It records that an update is applying so a stale folder is not swept.
    internal static void MarkApplying(string appFolder) => File.WriteAllText(ApplyFile(appFolder), DateTime.UtcNow.ToString("O"));

    // Called by the new program once it has really started. Tells the helper that the rollback copy is no longer needed.
    internal static void Confirm(string appFolder)
    {
        try { if (Directory.Exists(Rollback(appFolder))) File.WriteAllText(Ok(appFolder), "ok"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal static bool IsConfirmed(string appFolder) => File.Exists(Ok(appFolder));

    // True while an update helper (a program running from the staging folder) is still alive.
    internal static bool HelperRunning(string appFolder)
    {
        string staging = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Staging(appFolder))) + Path.DirectorySeparatorChar;
        foreach (var process in Process.GetProcessesByName("Afterline"))
        {
            using (process)
            {
                try { if (process.MainModule?.FileName.StartsWith(staging, StringComparison.OrdinalIgnoreCase) == true) return true; }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
            }
        }
        return false;
    }

    // Called when Afterline starts. Returns a message to show when an update was undone (or an empty string). Every update file is
    // deleted as soon as nothing needs it (a helper still running, or an unconfirmed rollback copy, keeps them for now).
    internal static string StartupClean(string appFolder, Func<bool>? helperRunning = null, bool background = true)
    {
        string dir = UpdateDir(appFolder);
        if (!Directory.Exists(dir)) return "";
        string message = "";
        try { if (File.Exists(Result(appFolder))) message = File.ReadAllText(Result(appFolder)).Trim(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        if (Directory.Exists(Rollback(appFolder)) && !IsConfirmed(appFolder)) return message;
        helperRunning ??= () => HelperRunning(appFolder);
        if (background) { var thread = new Thread(() => CleanWhenIdle(appFolder, helperRunning)) { IsBackground = true, Priority = ThreadPriority.BelowNormal }; thread.Start(); }
        else CleanWhenIdle(appFolder, helperRunning);
        return message;
    }

    private static void CleanWhenIdle(string appFolder, Func<bool> helperRunning)
    {
        string dir = UpdateDir(appFolder);
        for (int attempt = 0; attempt < 120 && Directory.Exists(dir); attempt++)
        {
            if (!helperRunning())
            {
                try { DeleteFolder(dir); return; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            Thread.Sleep(Pause(attempt));
        }
    }

    private static int Pause(int attempt) => attempt < 5 ? 200 : 1000;

    // The helper's whole job when started as: Afterline.exe --apply-update <old process id> <program folder>.
    // It must run from <program folder>\.update\staging, so the paths cannot be pointed at anything else.
    internal static int RunHelper(string appFolder, int oldPid)
    {
        string baseDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
        string expected = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Staging(appFolder)));
        if (!baseDir.StartsWith(expected, StringComparison.OrdinalIgnoreCase)) return 3;
        try { using var old = Process.GetProcessById(oldPid); old.WaitForExit(30000); } catch (ArgumentException) { } catch (InvalidOperationException) { }
        string exe = Path.Combine(appFolder, "Afterline.exe");
        Process? running = null;
        var outcome = Apply(appFolder, () =>
        {
            File.Delete(Ok(appFolder));
            running = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = appFolder });
            if (running is null) return false;
            for (int i = 0; i < 180; i++)
            {
                if (IsConfirmed(appFolder)) return true;
                if (running.HasExited) return false;
                Thread.Sleep(500);
            }
            try { if (!running.HasExited) running.Kill(); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            return false;
        }, () => { try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = appFolder }); } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { } });
        return outcome == UpdateOutcome.Installed ? 0 : 1;
    }
}
