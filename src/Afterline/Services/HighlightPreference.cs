// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Afterline.Services;

// Words and names the Log Reader highlights. Stored in the private profile like the other small preferences (owner check, atomic write).
// Only the words are kept, never log contents. Highlighting is display only and never changes saved text or colors.
internal static class HighlightPreference
{
    internal const int MaxWords = 30, MaxWordLength = 40;
    internal sealed record Choice(int Version, string ProfileId, List<string> Words);

    private static Regex? _current;
    internal static Regex? Current => _current;

    internal static string PathFor(PrivateProfile profile) => Path.Combine(profile.DataRoot, "highlight-words.json");

    // Splits typed text on commas, semicolons or new lines, trims, drops empties and repeats (ignoring case) and applies the limits.
    internal static List<string> Parse(string? text)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var words = new List<string>();
        foreach (string part in (text ?? "").Split(new[] { ',', '\n', '\r', ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string word = part.Trim();
            if (word.Length == 0) continue;
            if (word.Length > MaxWordLength) word = word[..MaxWordLength];
            if (seen.Add(word) && words.Count < MaxWords) words.Add(word);
        }
        return words;
    }

    // One case-insensitive pattern that matches the words exactly as typed (never as a pattern language); longer words first.
    internal static void Apply(IEnumerable<string> words)
    {
        var list = words.Where(word => word.Length > 0).OrderByDescending(word => word.Length).Select(Regex.Escape).ToList();
        _current = list.Count == 0 ? null : new Regex(string.Join("|", list), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
    }

    private static void CheckOwner(PrivateProfile profile)
    {
        if (!profile.OwnsLease) throw new IOException("Profile ownership is required to save this setting.");
        PrivateProfile.CheckPath(profile.Root, PathFor(profile));
        PrivateProfile.CheckPath(profile.Root, PathFor(profile) + ".tmp");
    }

    internal static List<string> Load(PrivateProfile profile, out string warning)
    {
        warning = "";
        try
        {
            CheckOwner(profile);
            string path = PathFor(profile);
            if (File.Exists(path + ".tmp")) throw new IOException("An interrupted save was retained.");
            if (!File.Exists(path)) return new List<string>();
            byte[] bytes;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Length > 8192) throw new IOException("The file is larger than expected.");
                using var memory = new MemoryStream(); stream.CopyTo(memory); bytes = memory.ToArray();
            }
            using var document = JsonDocument.Parse(bytes);
            var fields = new HashSet<string>(new[] { "Version", "ProfileId", "Words" }, StringComparer.Ordinal);
            foreach (var field in document.RootElement.EnumerateObject())
                if (!fields.Remove(field.Name)) throw new IOException("Unsupported fields.");
            if (fields.Count != 0) throw new IOException("Incomplete file.");
            var value = document.RootElement.Deserialize<Choice>() ?? throw new IOException("Empty file.");
            if (value.Version != 1 || value.ProfileId != profile.Id || value.Words is null) throw new IOException("Unsupported file identity.");
            return Parse(string.Join(",", value.Words));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            warning = "The saved highlight words could not be read. None are used and changes are not saved this launch.";
            return new List<string>();
        }
    }

    internal static void Save(PrivateProfile profile, IReadOnlyList<string> words)
    {
        CheckOwner(profile);
        PrivateProfile.WriteAtomic(PathFor(profile), new Choice(1, profile.Id, words.ToList()));
    }
}
