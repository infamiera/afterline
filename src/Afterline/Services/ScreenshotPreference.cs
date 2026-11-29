// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Text.Json;

namespace Afterline.Services;

// Screenshot settings: on or off, the global hotkey and the image format. Stored in the private profile like the other
// preferences (owner check, atomic write). The folder is the existing screenshot folder; capture of chat never reads this file.
internal static class ScreenshotPreference
{
    internal const string DefaultHotkey = "Ctrl+Shift+P";
    internal sealed record Choice(int Version, string ProfileId, bool Enabled, string Hotkey, string Format);

    internal static string PathFor(PrivateProfile profile) => Path.Combine(profile.DataRoot, "screenshots.json");

    private static void CheckOwner(PrivateProfile profile)
    {
        if (!profile.OwnsLease) throw new IOException("Profile ownership is required to save this setting.");
        PrivateProfile.CheckPath(profile.Root, PathFor(profile));
        PrivateProfile.CheckPath(profile.Root, PathFor(profile) + ".tmp");
    }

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
                if (stream.Length > 2048) throw new IOException("The file is larger than expected.");
                using var memory = new MemoryStream(); stream.CopyTo(memory); bytes = memory.ToArray();
            }
            using var document = JsonDocument.Parse(bytes);
            var fields = new HashSet<string>(new[] { "Version", "ProfileId", "Enabled", "Hotkey", "Format" }, StringComparer.Ordinal);
            foreach (var field in document.RootElement.EnumerateObject())
                if (!fields.Remove(field.Name)) throw new IOException("Unsupported fields.");
            if (fields.Count != 0) throw new IOException("Incomplete file.");
            var value = document.RootElement.Deserialize<Choice>() ?? throw new IOException("Empty file.");
            if (value.Version != 1 || value.ProfileId != profile.Id) throw new IOException("Unsupported file identity.");
            if (string.IsNullOrWhiteSpace(value.Hotkey) || value.Hotkey.Length > 40 || (value.Format != "PNG" && value.Format != "JPEG")) throw new IOException("Invalid value.");
            return value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            warning = "Saved screenshot settings could not be read. Defaults are used (screenshots off) and changes are not saved this launch.";
            return null;
        }
    }

    internal static void Save(PrivateProfile profile, bool enabled, string hotkey, string format)
    {
        CheckOwner(profile);
        PrivateProfile.WriteAtomic(PathFor(profile), new Choice(1, profile.Id, enabled, hotkey, format));
    }
}
