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
        bool unreadable = false;
        string file = PathFor(profile);
        PrivateProfile.CheckPath(profile.Root, file);
        try { if (File.Exists(file)) old = PrivateProfile.ReadJson<Record>(file, 4096).Folder ?? ""; }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { old = ""; }
        if (string.Equals(old, current, StringComparison.OrdinalIgnoreCase)) return 0;
        int changed = 0;
        if (old.Length > 0 && Path.IsPathFullyQualified(old))
        {
            string prefix = Path.EndsInDirectorySeparator(old) ? old : old + Path.DirectorySeparatorChar;
            string Move(string path) => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? Path.Join(current, path.Substring(prefix.Length)) : path;
            var shelf = LogShelf.Load(profile, out string shelfWarning);
            var book = LogBookmarks.Load(profile, out string bookWarning);
            unreadable = shelfWarning.Length != 0 || bookWarning.Length != 0;
            int shelfChanges = shelf.Recent.Count(p => Move(p) != p) + shelf.Pinned.Count(p => Move(p) != p);
            if (!unreadable && shelfChanges > 0)
            {
                changed += shelfChanges;
                LogShelf.Save(profile, shelf with { Recent = shelf.Recent.Select(Move).ToList(), Pinned = shelf.Pinned.Select(Move).ToList() });
            }
            int bookChanges = book.Logs.Count(l => Move(l.Path) != l.Path);
            if (!unreadable && bookChanges > 0)
            {
                changed += bookChanges;
                LogBookmarks.Save(profile, book with { Logs = book.Logs.Select(l => l with { Path = Move(l.Path) }).ToList() });
            }
        }
        // A list that could not be read is retried at the next start, so the move is not recorded yet.
        if (!unreadable) PrivateProfile.WriteAtomic(file, new Record(1, current));
        return changed;
    }
}
