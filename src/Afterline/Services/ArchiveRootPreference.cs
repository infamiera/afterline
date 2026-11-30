// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Afterline.Services;

// A custom folder for the chat logs. Safety rules (from the design review):
// - A change is only requested here ("Pending"); it is applied while the profile opens, before capture or recovery starts,
//   and only when no recovery is outstanding. It is never switched live.
// - Old logs stay where they are; the new folder simply starts receiving new logs. Nothing is moved or deleted.
// - Recovery state and every other private file stay inside the profile. Only the log text and its colour sidecars live in
//   the custom folder, and only that folder is added as an allowed root (never a link into the profile).
// - The choice is recorded in Data/archive-root.json with a checksum and the folder carries a marker naming this profile.
//   Anything missing, changed or invalid falls back to the profile's own Chatlogs folder with a warning; nothing is guessed.
internal static class ArchiveRootPreference
{
    internal sealed record Choice(int Version, string ProfileId, string Current, string? Pending, string Sha256);
    internal sealed record Marker(int Version, string Kind, string ProfileId);

    internal const string MarkerName = ".afterline-archive-root.json";
    internal const long MinimumFreeBytes = 1L * 1024 * 1024 * 1024;
    internal const int MaximumPathLength = 200;
    internal const string LogsFolderName = "Logs";

    // Creates the Logs folder next to the program and its marker (a new profile that lives next to the program).
    internal static void EnsureBesideLogs(PrivateProfile profile)
    {
        Directory.CreateDirectory(LogsBesideProgram);
        WriteMarker(profile, LogsBesideProgram);
    }

    // The profile next to the program logs into the Logs folder next to the program, found again from wherever the program is.
    private static void UseBesideLogs(PrivateProfile profile)
    {
        try
        {
            if (!Directory.Exists(LogsBesideProgram)) Directory.CreateDirectory(LogsBesideProgram);
            if (!File.Exists(Path.Combine(LogsBesideProgram, MarkerName))) WriteMarker(profile, LogsBesideProgram);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            profile.ArchiveRootWarning = "The Logs folder next to the program could not be prepared. " + ex.Message + " The default logs folder is used until it works.";
            return;
        }
        string? bad = Validate(profile, LogsBesideProgram, true);
        if (bad is null && !OwnMarker(profile, LogsBesideProgram)) bad = "The Afterline marker in that folder belongs to another profile.";
        if (bad is not null) { profile.ArchiveRootWarning = "The Logs folder next to the program is not available. " + bad + " The default logs folder is used until it is back."; return; }
        profile.ExternalArchiveRoot = PrivateProfile.Full(LogsBesideProgram);
    }

    // The Logs folder next to the program: the only place inside the program folder that may hold logs.
    internal static string LogsBesideProgram => Path.Combine(PrivateProfile.Full(AppFolder.Root), LogsFolderName);

    internal static string PathFor(PrivateProfile profile) => Path.Combine(profile.DataRoot, "archive-root.json");

    private static string HashOf(string profileId, string current, string? pending)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(profileId + "|" + current + "|" + (pending is null ? "<none>" : "=" + pending))));

    private static Choice Make(PrivateProfile profile, string current, string? pending) => new(1, profile.Id, current, pending, HashOf(profile.Id, current, pending));

    private static void CheckOwner(PrivateProfile profile)
    {
        if (!profile.OwnsLease) throw new IOException("Profile ownership is required to save this setting.");
        PrivateProfile.CheckPath(profile.Root, PathFor(profile));
        PrivateProfile.CheckPath(profile.Root, PathFor(profile) + ".tmp");
    }

    // null when there is no file; throws IOException when the file cannot be trusted.
    private static Choice? Read(PrivateProfile profile)
    {
        CheckOwner(profile);
        string path = PathFor(profile);
        if (File.Exists(path + ".tmp")) throw new IOException("An interrupted save was retained.");
        if (!File.Exists(path)) return null;
        byte[] bytes;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (stream.Length > 8192) throw new IOException("The file is larger than expected.");
            using var memory = new MemoryStream(); stream.CopyTo(memory); bytes = memory.ToArray();
        }
        try
        {
            using var document = JsonDocument.Parse(bytes);
            var fields = new HashSet<string>(new[] { "Version", "ProfileId", "Current", "Pending", "Sha256" }, StringComparer.Ordinal);
            foreach (var field in document.RootElement.EnumerateObject())
                if (!fields.Remove(field.Name)) throw new IOException("Unsupported fields.");
            if (fields.Count != 0) throw new IOException("Incomplete file.");
            var value = document.RootElement.Deserialize<Choice>() ?? throw new IOException("Empty file.");
            if (value.Version != 1 || value.ProfileId != profile.Id || value.Current is null || value.Sha256 != HashOf(profile.Id, value.Current, value.Pending))
                throw new IOException("The file does not match this profile.");
            return value;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException or ArgumentException) { throw new IOException("The file is damaged."); }
    }

    // ---- validation ---------------------------------------------------------------------------------------------------------

    // Returns null when the folder can be used, otherwise a short reason for the user.
    // existingChoice is true for a folder that is already in use (checked again at every start): a folder that contains the program,
    // which an earlier version accepted, keeps working. New requests must not contain the program folder.
    internal static string? Validate(PrivateProfile profile, string? folder, bool existingChoice = false)
    {
        if (string.IsNullOrWhiteSpace(folder) || folder.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !Path.IsPathFullyQualified(folder)) return "Choose a full folder path.";
        if (folder.StartsWith(@"\\", StringComparison.Ordinal)) return "Network folders are not supported.";
        string full;
        try { full = PrivateProfile.Full(folder); } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return "That path cannot be used."; }
        string? driveRoot = Path.GetPathRoot(full);
        if (driveRoot is null || PrivateProfile.Same(full, driveRoot)) return "Choose a folder, not a whole drive.";
        if (full.Length > MaximumPathLength) return "That path is too long.";
        try { if (new DriveInfo(driveRoot).DriveType != DriveType.Fixed) return "Only folders on a fixed drive in this computer are supported."; }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { return "That drive cannot be used."; }
        string appRoot = PrivateProfile.Full(AppFolder.Root), appLogs = Path.Combine(appRoot, LogsFolderName);
        if (!existingChoice && Inside(full, appRoot)) return "Choose a folder that does not contain Afterline's program files. Use the Logs folder next to them instead.";
        if (!Inside(full, appRoot) && Inside(appRoot, full) && !PrivateProfile.Same(full, appLogs)) return "Next to the program, only a folder named Logs can be used: " + appLogs;
        foreach (var special in new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
            if (Environment.GetFolderPath(special) is { Length: > 0 } system && Inside(system, full)) return "Choose a folder that is not a system folder.";
        if (Inside(profile.Root, full)) return "Choose a folder outside the private profile.";
        try { PrivateProfile.NoReparse(full); } catch (IOException) { return "Folders that use links or cloud sync are not supported."; }
        if (!Directory.Exists(full)) return "That folder does not exist.";
        string markerPath = Path.Combine(full, MarkerName);
        if (File.Exists(markerPath))
        {
            try
            {
                var marker = PrivateProfile.ReadJson<Marker>(markerPath, 4096);
                if (marker.Version != 1 || marker.Kind != "Afterline.ArchiveRoot" || marker.ProfileId != profile.Id) return "That folder belongs to another Afterline profile.";
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return "That folder has an unreadable Afterline marker."; }
        }
        try { if (new DriveInfo(driveRoot).AvailableFreeSpace < MinimumFreeBytes) return "That drive has less than 1 GB free."; }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { return "That drive cannot be used."; }
        string probe = Path.Combine(full, ".afterline-probe-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { stream.WriteByte(1); stream.Flush(true); }
            File.Delete(probe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { try { if (File.Exists(probe)) File.Delete(probe); } catch (IOException) { } return "Afterline cannot write to that folder."; }
        return null;
    }

    // True when the folder holds the Afterline marker of this profile.
    private static bool OwnMarker(PrivateProfile profile, string folder)
    {
        try
        {
            string markerPath = Path.Combine(folder, MarkerName);
            if (!File.Exists(markerPath)) return false;
            var marker = PrivateProfile.ReadJson<Marker>(markerPath, 4096);
            return marker.Version == 1 && marker.Kind == "Afterline.ArchiveRoot" && marker.ProfileId == profile.Id;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return false; }
    }

    private static bool Inside(string root, string path)
    {
        root = PrivateProfile.Full(root); path = PrivateProfile.Full(path);
        return PrivateProfile.Same(root, path) || path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    // ---- requesting a change (any time) and applying it (while the profile opens) ------------------------------------

    // An empty path asks for the profile's own folder again. Takes effect at the next start.
    internal static void SetRequest(PrivateProfile profile, string path)
    {
        var existing = Read(profile);
        string current = existing?.Current ?? "";
        string? pending = string.Equals(path, current, StringComparison.OrdinalIgnoreCase) ? null : path;
        PrivateProfile.WriteAtomic(PathFor(profile), Make(profile, current, pending));
    }

    internal static string? PendingRequest(PrivateProfile profile)
    {
        try { return Read(profile)?.Pending; } catch (IOException) { return null; }
    }

    // Anything left from an unfinished session means a recovery may be outstanding, so a change must wait.
    internal static bool RecoveryPending(PrivateProfile profile)
    {
        string active = Path.Combine(profile.DataRoot, "Active Sessions");
        if (Directory.Exists(active) && Directory.EnumerateFileSystemEntries(active).Any()) return true;
        string run = Path.Combine(profile.DataRoot, "Cache", "capture-run.json");
        if (File.Exists(run))
        {
            try { return !PrivateProfile.ReadJson<CaptureRunManifest>(run).CleanShutdown; }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return true; }
        }
        return false;
    }

    private static void WriteMarker(PrivateProfile profile, string folder)
    {
        string path = Path.Combine(folder, MarkerName);
        if (File.Exists(path)) return;
        PrivateProfile.WriteAtomic(path, new Marker(1, "Afterline.ArchiveRoot", profile.Id));
    }

    // Called while an existing profile opens, before its folders are checked for recovery. Sets the effective log folder
    // (or leaves the default) and records a warning for the window to show. Never throws for a bad custom folder.
    internal static void Apply(PrivateProfile profile)
    {
        Choice? choice;
        try { choice = Read(profile); }
        catch (IOException)
        {
            profile.ArchiveRootWarning = "The custom logs folder setting could not be read. The default logs folder is used.";
            return;
        }
        if (choice is null) { if (profile.BesideProgram) UseBesideLogs(profile); return; }
        string current = choice.Current;
        try
        {
            if (choice.Pending is not null)
            {
                if (RecoveryPending(profile)) profile.ArchiveRootWarning = "A logs folder change is waiting until recovery from the last session is finished.";
                else
                {
                    string? problem = choice.Pending.Length == 0 ? null : Validate(profile, choice.Pending);
                    if (problem is null)
                    {
                        if (choice.Pending.Length != 0) WriteMarker(profile, PrivateProfile.Full(choice.Pending));
                        PrivateProfile.WriteAtomic(PathFor(profile), Make(profile, choice.Pending, null));
                        current = choice.Pending;
                    }
                    else
                    {
                        PrivateProfile.WriteAtomic(PathFor(profile), Make(profile, current, null));
                        profile.ArchiveRootWarning = "The new logs folder was not used. " + problem;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            profile.ArchiveRootWarning = "The logs folder change could not be saved. " + ex.Message;
            return;
        }
        if (current.Length == 0) { if (profile.BesideProgram) UseBesideLogs(profile); return; }
        string? bad = Validate(profile, current, true);
        if (bad is null && !File.Exists(Path.Combine(current, MarkerName))) bad = "The Afterline marker in that folder is missing.";
        if (bad is not null)
        {
            string hint = OwnMarker(profile, LogsBesideProgram) && !Inside(current, LogsBesideProgram)
                ? " A Logs folder from this profile exists next to the program: use Set path to choose it." : "";
            profile.ArchiveRootWarning = "The custom logs folder is not available. " + bad + " The default logs folder is used until it is back." + hint;
            return;
        }
        profile.ExternalArchiveRoot = PrivateProfile.Full(current);
    }
}
