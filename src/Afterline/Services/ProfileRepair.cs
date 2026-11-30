// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.IO;
using System.Text.Json;

namespace Afterline.Services;

internal enum ProfileProblemKind { Missing, Damaged }

// A profile that cannot be opened for a reason the user can act on: its folder is gone or its saved data looks damaged.
// Everything else (locked by another copy, interrupted writes, crash checkpoints) stays an ordinary refusal.
internal sealed class ProfileProblemException : IOException
{
    internal ProfileProblemKind Kind { get; }
    internal string Root { get; }
    // True when the profile is the Data folder next to the program, false when a pointer file leads to it.
    internal bool Beside { get; }
    // False when starting fresh would have to move a folder that is not Afterline's own.
    internal bool CanStartFresh { get; }
    internal ProfileProblemException(ProfileProblemKind kind, string root, bool beside, string message, bool canStartFresh = true) : base(message)
    {
        Kind = kind; Root = root; Beside = beside; CanStartFresh = canStartFresh;
    }
}

// What the repair window can do. Nothing here deletes or overwrites user data.
internal static class ProfileRepair
{
    internal static string Stamp() => DateTime.UtcNow.ToString("yyyy-MM-dd HH-mm-ss");

    // A backup name for the pointer that does not exist yet (two repairs in the same second must not collide).
    private static string BackupName(string locator)
    {
        string name = locator + ".bak-" + Stamp();
        for (int n = 2; File.Exists(name) || Directory.Exists(name); n++) name = locator + ".bak-" + Stamp() + "-" + n;
        return name;
    }

    // Reconnects a pointer install to a folder that already holds its profile. Never creates a profile.
    internal static PrivateProfile LookFor(string locator, string folder)
    {
        string root = PrivateProfile.Full(folder);
        string markerPath = Path.Combine(root, "private-profile.json");
        if (!File.Exists(markerPath)) throw new IOException("That folder does not hold an Afterline profile. Nothing was changed.");
        PrivateProfile.Marker marker;
        try { marker = PrivateProfile.ReadJson<PrivateProfile.Marker>(markerPath); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        { throw new IOException("That folder does not hold a readable Afterline profile. Nothing was changed."); }
        if (marker.Root == PrivateProfile.RelativeRoot)
            throw new IOException("That profile belongs to another Afterline folder. Start that copy of Afterline instead. Nothing was changed.");
        if (!Guid.TryParseExact(marker.ProfileId, "N", out _)) throw new IOException("That folder does not hold a readable Afterline profile. Nothing was changed.");
        PrivateProfile profile;
        try { profile = PrivateProfile.Open(root, marker.ProfileId); }
        catch (ProfileProblemException) { throw new IOException("That profile was made for a different folder or is damaged. Nothing was changed."); }
        try
        {
            // The old pointer is kept next to the new one.
            if (File.Exists(locator)) File.Copy(locator, BackupName(locator), false);
            PrivateProfile.WriteAtomic(locator, new PrivateProfileLocator.Location(1, profile.Id, profile.Root));
        }
        catch { profile.Dispose(); throw; }
        return profile;
    }

    // Makes a new empty profile next to the program. The old data is left in place: a pointer is renamed (not deleted), and a damaged
    // Data folder next to the program is renamed to "Data (old <date>)".
    internal static PrivateProfile StartFresh(string locator, string appFolder, ProfileProblemException problem)
    {
        if (!problem.CanStartFresh) throw new IOException("Afterline cannot start fresh here without moving a folder that is not its own.");
        string stamp = Stamp();
        if (problem.Beside)
        {
            string data = PrivateProfileLocator.BesideRoot(appFolder);
            // Look again under the lock: the profile may have been repaired or restored since the window opened.
            try { return PrivateProfileLocator.OpenBeside(appFolder); }
            catch (ProfileProblemException) { }
            if (Directory.Exists(data) && !PrivateProfileLocator.IsOwnSkeleton(data))
            {
                string target = data + " (old " + stamp + ")";
                if (Directory.Exists(target) || File.Exists(target)) throw new IOException("A folder named \"" + Path.GetFileName(target) + "\" already exists. Wait a second and try again.");
                Directory.Move(data, target);
            }
            return PrivateProfileLocator.OpenBeside(appFolder);
        }
        if (problem.Kind == ProfileProblemKind.Missing && problem.Root.Length > 0 && Directory.Exists(problem.Root))
            throw new IOException("The folder is back. Close this window and start Afterline again.");
        var profile = PrivateProfileLocator.OpenBeside(appFolder);
        try { if (File.Exists(locator)) File.Move(locator, BackupName(locator), false); }
        catch { profile.Dispose(); throw; }
        return profile;
    }
}
