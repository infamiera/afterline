// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Text.Json;

namespace Afterline.Services;

// Where the screenshot hotkey saves files and where the Screenshots links open (empty file means the default folder). Kept in its own small file so builds that do not know it simply ignore it.
// Stored in the private profile like the other preferences (owner check, atomic write); capture never reads it.
internal static class ScreenshotFolderPreference
{
    internal sealed record Choice(int Version, string ProfileId, string Path);

    internal static string PathFor(PrivateProfile profile) => Path.Combine(profile.DataRoot, "screenshot-folder.json");

    private static void CheckOwner(PrivateProfile profile)
    {
        if (!profile.OwnsLease) throw new IOException("Profile ownership is required to save this setting.");
        PrivateProfile.CheckPath(profile.Root, PathFor(profile));
        PrivateProfile.CheckPath(profile.Root, PathFor(profile) + ".tmp");
    }

    // Returns null (use the default folder) when there is no file or it cannot be trusted; warning says why in the second case.
    internal static Choice? Load(PrivateProfile profile, out string warning)
    {
        warning = "";
        try
        {
            CheckOwner(profile);
            string path = PathFor(profile);
            if (File.Exists(path + ".tmp")) throw new IOException("An interrupted save was retained.");
            if (!File.Exists(path)) return null;
            byte[] bytes;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Length > 4096) throw new IOException("The file is larger than expected.");
                using var memory = new MemoryStream(); stream.CopyTo(memory); bytes = memory.ToArray();
            }
            using var document = JsonDocument.Parse(bytes);
            var fields = new HashSet<string>(new[] { "Version", "ProfileId", "Path" }, StringComparer.Ordinal);
            foreach (var field in document.RootElement.EnumerateObject())
                if (!fields.Remove(field.Name)) throw new IOException("Unsupported fields.");
            if (fields.Count != 0) throw new IOException("Incomplete file.");
            var value = document.RootElement.Deserialize<Choice>() ?? throw new IOException("Empty file.");
            if (value.Version != 1 || value.ProfileId != profile.Id || !IsUsable(value.Path)) throw new IOException("Unsupported file identity or path.");
            return value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            warning = "The saved screenshot folder setting could not be read. The default folder is used and changes are not saved this launch.";
            return null;
        }
    }

    internal static bool IsUsable(string? path) => !string.IsNullOrWhiteSpace(path) && path.IndexOfAny(System.IO.Path.GetInvalidPathChars()) < 0 && System.IO.Path.IsPathFullyQualified(path);

    internal static void Clear(PrivateProfile profile)
    {
        CheckOwner(profile);
        if (File.Exists(PathFor(profile))) File.Delete(PathFor(profile));
    }

    internal static void Save(PrivateProfile profile, string value)
    {
        if (!IsUsable(value)) throw new ArgumentException("The folder path is not usable.");
        CheckOwner(profile);
        PrivateProfile.WriteAtomic(PathFor(profile), new Choice(1, profile.Id, value));
    }
}
