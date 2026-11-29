using System.IO;

namespace Afterline.Services;

// A profile next to the program remembers where the program folder was. When the folder has been moved, the saved log paths
// (recent, pinned and bookmarked logs) that pointed into the old folder are pointed into the new one.
internal static class ProgramFolderMove
{
    private sealed record Record(int Version, string Folder);

    internal static string PathFor(PrivateProfile profile) => Path.Combine(profile.DataRoot, "program-folder.json");

    // Returns the number of saved paths that were updated.
    internal static int Rebase(PrivateProfile profile, string folder)
    {
        if (!profile.BesideProgram || !profile.OwnsLease) return 0;
        string current = Path.TrimEndingDirectorySeparator(PrivateProfile.Full(folder)), old = "";
        string file = PathFor(profile);
        PrivateProfile.CheckPath(profile.Root, file);
        try { if (File.Exists(file)) old = PrivateProfile.ReadJson<Record>(file, 4096).Folder ?? ""; }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { old = ""; }
        if (string.Equals(old, current, StringComparison.OrdinalIgnoreCase)) return 0;
        int changed = 0;
        if (old.Length > 0 && Path.IsPathFullyQualified(old))
        {
            string Move(string path)
            {
                if (!path.StartsWith(old + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return path;
                changed++;
                return current + path.Substring(old.Length);
            }
            var shelf = LogShelf.Load(profile, out string shelfWarning);
            if (shelfWarning.Length == 0 && (shelf.Recent.Any(p => Move(p) != p) || shelf.Pinned.Any(p => Move(p) != p)))
                LogShelf.Save(profile, shelf with { Recent = shelf.Recent.Select(Move).ToList(), Pinned = shelf.Pinned.Select(Move).ToList() });
            var book = LogBookmarks.Load(profile, out string bookWarning);
            if (bookWarning.Length == 0 && book.Logs.Any(l => Move(l.Path) != l.Path))
                LogBookmarks.Save(profile, book with { Logs = book.Logs.Select(l => l with { Path = Move(l.Path) }).ToList() });
        }
        PrivateProfile.WriteAtomic(file, new Record(1, current));
        return changed;
    }
}
