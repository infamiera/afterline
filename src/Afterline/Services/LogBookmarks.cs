// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Text.Json;

namespace Afterline.Services;

// Bookmarks on lines of chatlogs, kept in their own small file in the private profile (owner check, atomic write, strict fields).
// Only the line number, the first 80 characters of the line, an optional note and the date are stored; the log files are never changed.
// If a log is edited later, a bookmark is found again by its text (see Resolve); one that cannot be found is kept and reported as lost.
internal static class LogBookmarks
{
    internal const int MaxLogs = 200, MaxPerLog = 500, MaxNote = 500, SnippetLength = 80, NearLines = 200;

    internal sealed record Bookmark(string Id, int Line, string Snippet, string Note, string Created);
    internal sealed record LogEntry(string Path, List<Bookmark> Bookmarks);
    internal sealed record Book(int Version, string ProfileId, List<LogEntry> Logs);

    internal enum State { Exact, Moved, Lost }
    internal readonly record struct Resolved(int Line, State State);

    internal static string PathFor(PrivateProfile profile) => Path.Combine(profile.DataRoot, "log-bookmarks.json");
    internal static Book Empty(PrivateProfile profile) => new(1, profile.Id, new List<LogEntry>());

    // The text a bookmark remembers: the line trimmed and cut to 80 characters.
    internal static string SnippetOf(string? line)
    {
        string text = (line ?? "").Trim();
        return text.Length <= SnippetLength ? text : text[..SnippetLength];
    }

    // Finds where a bookmark is now. lines[0] is line 1.
    // 1) the same text at the saved line; 2) the nearest same text within 200 lines; 3) the nearest same text anywhere; otherwise lost.
    // A bookmark on a blank line only counts at its own line, because a blank line matches everywhere.
    internal static Resolved Resolve(IReadOnlyList<string> lines, Bookmark mark)
    {
        bool Same(int line) => line >= 1 && line <= lines.Count && SnippetOf(lines[line - 1]) == mark.Snippet;
        if (Same(mark.Line)) return new Resolved(mark.Line, State.Exact);
        if (mark.Snippet.Length == 0) return new Resolved(mark.Line, State.Lost);
        for (int distance = 1; distance <= NearLines; distance++)
        {
            if (Same(mark.Line - distance)) return new Resolved(mark.Line - distance, State.Moved);
            if (Same(mark.Line + distance)) return new Resolved(mark.Line + distance, State.Moved);
        }
        int best = -1, bestDistance = int.MaxValue;
        for (int line = 1; line <= lines.Count; line++)
            if (Same(line) && Math.Abs(line - mark.Line) < bestDistance) { best = line; bestDistance = Math.Abs(line - mark.Line); }
        return best > 0 ? new Resolved(best, State.Moved) : new Resolved(mark.Line, State.Lost);
    }

    internal static string? NormalizePath(string? path) => LogShelf.Normalize(path);

    private static LogEntry? Find(Book book, string full) => book.Logs.FirstOrDefault(log => string.Equals(log.Path, full, StringComparison.OrdinalIgnoreCase));

    internal static IReadOnlyList<Bookmark> For(Book book, string path) =>
        NormalizePath(path) is { } full && Find(book, full) is { } entry ? entry.Bookmarks.OrderBy(mark => mark.Line).ToList() : new List<Bookmark>();

    // Adds a bookmark at the line, or removes it when one with the same line already exists (toggle). Unchanged for an invalid request.
    internal static Book Toggle(Book book, string path, int line, string? lineText, DateTime nowUtc)
    {
        if (NormalizePath(path) is not { } full || line < 1) return book;
        var entry = Find(book, full);
        var marks = entry?.Bookmarks ?? new List<Bookmark>();
        if (marks.Any(mark => mark.Line == line)) return With(book, full, marks.Where(mark => mark.Line != line).ToList());
        if (marks.Count >= MaxPerLog || (entry is null && book.Logs.Count >= MaxLogs)) return book;
        var added = new Bookmark(Guid.NewGuid().ToString("N")[..12], line, SnippetOf(lineText), "", nowUtc.ToString("yyyy-MM-ddTHH:mm:ssZ"));
        return With(book, full, marks.Append(added).ToList());
    }

    internal static Book SetNote(Book book, string path, string id, string note)
    {
        if (NormalizePath(path) is not { } full || Find(book, full) is not { } entry) return book;
        string text = (note ?? "").Trim();
        if (text.Length > MaxNote) text = text[..MaxNote];
        return With(book, full, entry.Bookmarks.Select(mark => mark.Id == id ? mark with { Note = text } : mark).ToList());
    }

    internal static Book Remove(Book book, string path, string id)
    {
        if (NormalizePath(path) is not { } full || Find(book, full) is not { } entry) return book;
        return With(book, full, entry.Bookmarks.Where(mark => mark.Id != id).ToList());
    }

    // After a bookmark was found again at a new line, remember the new line.
    internal static Book Move(Book book, string path, string id, int line)
    {
        if (NormalizePath(path) is not { } full || Find(book, full) is not { } entry || line < 1) return book;
        return With(book, full, entry.Bookmarks.Select(mark => mark.Id == id ? mark with { Line = line } : mark).ToList());
    }

    // A log was renamed or moved: its bookmarks follow it. Refused when the new path already has bookmarks.
    internal static Book Relink(Book book, string oldPath, string newPath)
    {
        if (NormalizePath(oldPath) is not { } from || NormalizePath(newPath) is not { } to || Find(book, from) is not { } entry || Find(book, to) is not null) return book;
        return book with { Logs = book.Logs.Select(log => ReferenceEquals(log, entry) ? log with { Path = to } : log).ToList() };
    }

    private static Book With(Book book, string full, List<Bookmark> marks)
    {
        var logs = book.Logs.Where(log => !string.Equals(log.Path, full, StringComparison.OrdinalIgnoreCase)).ToList();
        if (marks.Count > 0) logs.Add(new LogEntry(full, marks));
        return book with { Logs = logs.OrderBy(log => log.Path, StringComparer.OrdinalIgnoreCase).ToList() };
    }

    private static void CheckOwner(PrivateProfile profile)
    {
        if (!profile.OwnsLease) throw new IOException("Profile ownership is required to save bookmarks.");
        PrivateProfile.CheckPath(profile.Root, PathFor(profile));
        PrivateProfile.CheckPath(profile.Root, PathFor(profile) + ".tmp");
    }

    // A missing file gives an empty book. A file that cannot be trusted also gives an empty book plus a warning, and is left untouched.
    internal static Book Load(PrivateProfile profile, out string warning)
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
                if (stream.Length > 2 * 1024 * 1024) throw new IOException("The file is larger than expected.");
                using var memory = new MemoryStream(); stream.CopyTo(memory); bytes = memory.ToArray();
            }
            using var document = JsonDocument.Parse(bytes);
            var fields = new HashSet<string>(new[] { "Version", "ProfileId", "Logs" }, StringComparer.Ordinal);
            foreach (var field in document.RootElement.EnumerateObject())
                if (!fields.Remove(field.Name)) throw new IOException("Unsupported fields.");
            if (fields.Count != 0) throw new IOException("Incomplete file.");
            var value = document.RootElement.Deserialize<Book>() ?? throw new IOException("Empty file.");
            if (value.Version != 1 || value.ProfileId != profile.Id || value.Logs is null) throw new IOException("Unsupported file identity.");
            return Clean(value);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            warning = "The saved bookmarks could not be read. They start empty and changes are not saved this launch.";
            return Empty(profile);
        }
    }

    // Drops invalid paths, repeats, over-limit entries and malformed bookmarks.
    internal static Book Clean(Book book)
    {
        var logs = new List<LogEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var log in book.Logs ?? new List<LogEntry>())
        {
            if (logs.Count >= MaxLogs || NormalizePath(log?.Path) is not { } full || !seen.Add(full)) continue;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var marks = new List<Bookmark>();
            foreach (var mark in log!.Bookmarks ?? new List<Bookmark>())
            {
                if (marks.Count >= MaxPerLog || mark is null || mark.Line < 1 || string.IsNullOrWhiteSpace(mark.Id) || mark.Id.Length > 32 || !ids.Add(mark.Id)) continue;
                string note = (mark.Note ?? "").Length > MaxNote ? mark.Note![..MaxNote] : mark.Note ?? "";
                string snippet = SnippetOf(mark.Snippet);
                marks.Add(mark with { Snippet = snippet, Note = note, Created = mark.Created ?? "" });
            }
            if (marks.Count > 0) logs.Add(new LogEntry(full, marks.OrderBy(mark => mark.Line).ToList()));
        }
        return book with { Logs = logs.OrderBy(log => log.Path, StringComparer.OrdinalIgnoreCase).ToList() };
    }

    internal static void Save(PrivateProfile profile, Book book)
    {
        CheckOwner(profile);
        PrivateProfile.WriteAtomic(PathFor(profile), Clean(book with { ProfileId = profile.Id }));
    }
}
