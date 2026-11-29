// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Text.Json;

namespace Afterline.Services;

// How many messages the Live Chat list keeps on screen. Display only: capture and the saved logs never read it.
// Kept in its own small file in the private profile (owner check, atomic write) so other builds ignore it.
internal static class LiveLimitPreference
{
    internal static readonly int[] Allowed = { 500, 1000, 2000, 5000 };
    internal const int Default = 2000;
    internal const int Recommended = 2000;

    internal sealed record Choice(int Version, string ProfileId, int Value);

    internal static string PathFor(PrivateProfile profile) => Path.Combine(profile.DataRoot, "live-limit.json");

    private static void CheckOwner(PrivateProfile profile)
    {
        if (!profile.OwnsLease) throw new IOException("Profile ownership is required to save this setting.");
        PrivateProfile.CheckPath(profile.Root, PathFor(profile));
        PrivateProfile.CheckPath(profile.Root, PathFor(profile) + ".tmp");
    }

    // Returns null (use the default) when there is no file or it cannot be trusted; warning says why in the second case.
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
                if (stream.Length > 1024) throw new IOException("The file is larger than expected.");
                using var memory = new MemoryStream(); stream.CopyTo(memory); bytes = memory.ToArray();
            }
            using var document = JsonDocument.Parse(bytes);
            var fields = new HashSet<string>(new[] { "Version", "ProfileId", "Value" }, StringComparer.Ordinal);
            foreach (var field in document.RootElement.EnumerateObject())
                if (!fields.Remove(field.Name)) throw new IOException("Unsupported fields.");
            if (fields.Count != 0) throw new IOException("Incomplete file.");
            var value = document.RootElement.Deserialize<Choice>() ?? throw new IOException("Empty file.");
            if (value.Version != 1 || value.ProfileId != profile.Id || Array.IndexOf(Allowed, value.Value) < 0) throw new IOException("Unsupported file identity or value.");
            return value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            warning = "The saved maximum live messages setting could not be read. The default is used and changes are not saved this launch.";
            return null;
        }
    }

    internal static void Save(PrivateProfile profile, int value)
    {
        if (Array.IndexOf(Allowed, value) < 0) throw new ArgumentException("Unsupported value.");
        CheckOwner(profile);
        PrivateProfile.WriteAtomic(PathFor(profile), new Choice(1, profile.Id, value));
    }
}
