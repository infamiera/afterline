// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Text.Json;

namespace Afterline.Services;

// The four main-app keyboard shortcuts, remembered between launches. They only drive window actions; capture never reads this file.
// Stored beside the other private-profile preferences and written the same way (owner check, atomic write).
internal static class KeybindPreference
{
    internal sealed record Choice(int Version, string ProfileId, string Find, string OpenLog, string Copy, string CopyContext);

    internal static string PathFor(PrivateProfile profile) => Path.Combine(profile.DataRoot, "keybinds.json");

    private static void CheckOwner(PrivateProfile profile)
    {
        if (!profile.OwnsLease) throw new IOException("Profile ownership is required to save shortcuts.");
        PrivateProfile.CheckPath(profile.Root, PathFor(profile));
        PrivateProfile.CheckPath(profile.Root, PathFor(profile) + ".tmp");
    }

    // Returns null and a warning when the file is unreadable; the caller then uses the defaults and does not save over it.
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
            var fields = new HashSet<string>(new[] { "Version", "ProfileId", "Find", "OpenLog", "Copy", "CopyContext" }, StringComparer.Ordinal);
            foreach (var field in document.RootElement.EnumerateObject())
                if (!fields.Remove(field.Name)) throw new IOException("Unsupported fields.");
            if (fields.Count != 0) throw new IOException("Incomplete file.");
            var value = document.RootElement.Deserialize<Choice>() ?? throw new IOException("Empty file.");
            if (value.Version != 1 || value.ProfileId != profile.Id) throw new IOException("Unsupported file identity.");
            foreach (string keys in new[] { value.Find, value.OpenLog, value.Copy, value.CopyContext })
                if (string.IsNullOrWhiteSpace(keys) || keys.Length > 40) throw new IOException("Invalid shortcut.");
            return value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            warning = "Saved shortcuts could not be read. Defaults are used and changes are not saved this launch.";
            return null;
        }
    }

    internal static void Save(PrivateProfile profile, string find, string openLog, string copy, string copyContext)
    {
        CheckOwner(profile);
        PrivateProfile.WriteAtomic(PathFor(profile), new Choice(1, profile.Id, find, openLog, copy, copyContext));
    }
}
