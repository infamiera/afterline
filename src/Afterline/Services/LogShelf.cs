// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Text.Json;

namespace Afterline.Services;

// The Log Reader's own small lists: logs opened lately (newest first, at most 20) and pinned logs (at most 50).
// Kept in its own file in the private profile like the other preferences (owner check, atomic write); capture never reads it.
// Only file paths are stored, never log contents. A path that no longer exists is kept and shown as missing.
internal static class LogShelf
{
    internal const int MaxRecent = 20, MaxPinned = 50, MaxPathLength = 400;

    internal sealed record Shelf(int Version, string ProfileId, List<string> Recent, List<string> Pinned);

    internal static string PathFor(PrivateProfile profile) => Path.Combine(profile.DataRoot, "log-shelf.json");

    internal static Shelf Empty(PrivateProfile profile) => new(1, profile.Id, new List<string>(), new List<string>());

    // A path the shelf accepts: absolute, .txt, not too long. Returns the full path, or null.
    internal static string? Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > MaxPathLength) return null;
        try
        {
            string full = Path.GetFullPath(path);
            return full.Length <= MaxPathLength && full.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? full : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    private static void CheckOwner(PrivateProfile profile)
    {
        if (!profile.OwnsLease) throw new IOException("Profile ownership is required to save this list.");
        PrivateProfile.CheckPath(profile.Root, PathFor(profile));
        PrivateProfile.CheckPath(profile.Root, PathFor(profile) + ".tmp");
    }

    // A missing file gives an empty shelf. A file that cannot be trusted also gives an empty shelf, with a warning, and is left untouched.
    internal static Shelf Load(PrivateProfile profile, out string warning)
    {
        warning = "";
        try
        {
            CheckOwner(profile);
            string path = PathFor(profile);
            if (File.Exists(path + ".tmp")) throw new IOException("An interrupted save was retained.");
            if (!File.Exists(path)) return Empty(profile);
            byte[] bytes;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Length > 64 * 1024) throw new IOException("The file is larger than expected.");
                using var memory = new MemoryStream(); stream.CopyTo(memory); bytes = memory.ToArray();
            }
            using var document = JsonDocument.Parse(bytes);
            var fields = new HashSet<string>(new[] { "Version", "ProfileId", "Recent", "Pinned" }, StringComparer.Ordinal);
            foreach (var field in document.RootElement.EnumerateObject())
                if (!fields.Remove(field.Name)) throw new IOException("Unsupported fields.");
            if (fields.Count != 0) throw new IOException("Incomplete file.");
            var value = document.RootElement.Deserialize<Shelf>() ?? throw new IOException("Empty file.");
            if (value.Version != 1 || value.ProfileId != profile.Id || value.Recent is null || value.Pinned is null) throw new IOException("Unsupported file identity.");
            return Clean(value);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            warning = "The saved log lists could not be read. They start empty and changes are not saved this launch.";
            return Empty(profile);
        }
    }

    // Drops entries that are not valid paths, repeats (ignoring case) and anything past the limits.
    internal static Shelf Clean(Shelf shelf)
    {
        List<string> Tidy(IEnumerable<string> items, int limit)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<string>();
            foreach (string item in items)
                if (Normalize(item) is { } full && seen.Add(full) && result.Count < limit) result.Add(full);
            return result;
        }
        return shelf with { Recent = Tidy(shelf.Recent, MaxRecent), Pinned = Tidy(shelf.Pinned, MaxPinned) };
    }

    // The log just opened goes to the front of Recent. Returns the new shelf (unchanged for an invalid path).
    internal static Shelf Opened(Shelf shelf, string path)
    {
        if (Normalize(path) is not { } full) return shelf;
        return Clean(shelf with { Recent = new[] { full }.Concat(shelf.Recent).ToList() });
    }

    internal static Shelf SetPinned(Shelf shelf, string path, bool pinned)
    {
        if (Normalize(path) is not { } full) return shelf;
        var rest = shelf.Pinned.Where(item => !string.Equals(item, full, StringComparison.OrdinalIgnoreCase));
        return Clean(shelf with { Pinned = (pinned ? new[] { full }.Concat(rest) : rest).ToList() });
    }

    internal static bool IsPinned(Shelf shelf, string path) => shelf.Pinned.Any(item => string.Equals(item, path, StringComparison.OrdinalIgnoreCase));

    internal static void Save(PrivateProfile profile, Shelf shelf)
    {
        CheckOwner(profile);
        PrivateProfile.WriteAtomic(PathFor(profile), Clean(shelf with { ProfileId = profile.Id }));
    }
}
