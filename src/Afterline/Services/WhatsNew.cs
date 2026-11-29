// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Text;
using System.Text.Json;

namespace Afterline.Services;

internal sealed record WhatsNewGroup(string Heading, IReadOnlyList<string> Items);
internal sealed record WhatsNewEntry(string Version, IReadOnlyList<WhatsNewGroup> Groups);

// The What's new window after an update. The text comes from CHANGELOG.md (built into the program): one "## <version>" section
// per release with "### New / Improved / Fixed" lists. The last version shown is kept in the profile so each version is shown once.
internal static class WhatsNew
{
    internal const string ResourceName = "CHANGELOG.md";
    // Version 2.0.0 did not record anything, so a profile without a record is treated as coming from it.
    internal const string FirstTrackedVersion = "2.0.0";
    private sealed record Seen(int Version, string ProfileId, string LastSeen);

    internal static string PathFor(PrivateProfile profile) => Path.Combine(profile.DataRoot, "whats-new.json");

    internal static string? EmbeddedText()
    {
        using var stream = typeof(WhatsNew).Assembly.GetManifestResourceStream(ResourceName);
        if (stream is null) return null;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    // The section for one version, or null when there is none.
    internal static WhatsNewEntry? Parse(string? markdown, string version)
    {
        if (string.IsNullOrWhiteSpace(markdown) || string.IsNullOrWhiteSpace(version)) return null;
        var groups = new List<WhatsNewGroup>();
        var items = new List<string>();
        string? heading = null;
        bool inVersion = false;
        void Flush()
        {
            if (heading is not null && items.Count > 0) groups.Add(new WhatsNewGroup(heading, items.ToList()));
            items.Clear();
        }
        foreach (string raw in markdown.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                if (inVersion) break;
                string title = line.Substring(3).Trim().Split(' ', 2)[0].Trim('[', ']');
                inVersion = string.Equals(title, version, StringComparison.Ordinal);
            }
            else if (!inVersion) continue;
            else if (line.StartsWith("### ", StringComparison.Ordinal)) { Flush(); heading = line.Substring(4).Trim(); }
            else if (line.StartsWith("- ", StringComparison.Ordinal) && heading is not null && line.Length > 2 && items.Count < 20) items.Add(line.Substring(2).Trim());
        }
        Flush();
        return groups.Count == 0 ? null : new WhatsNewEntry(version, groups);
    }

    internal static string? LoadSeen(PrivateProfile profile)
    {
        try
        {
            string path = PathFor(profile);
            if (!profile.OwnsLease || !File.Exists(path)) return null;
            var value = PrivateProfile.ReadJson<Seen>(path, 4096);
            return value.Version == 1 && value.ProfileId == profile.Id && !string.IsNullOrWhiteSpace(value.LastSeen) ? value.LastSeen : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException) { return null; }
    }

    // Records the version that has been shown (or needs no window). A failure only means the window may show once more.
    internal static void MarkSeen(PrivateProfile profile, string version)
    {
        try
        {
            if (!profile.OwnsLease) return;
            PrivateProfile.CheckPath(profile.Root, PathFor(profile));
            PrivateProfile.CheckPath(profile.Root, PathFor(profile) + ".tmp");
            PrivateProfile.WriteAtomic(PathFor(profile), new Seen(1, profile.Id, version));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { }
    }

    // The section for the running version when it is newer than the last one shown, otherwise null. Records nothing.
    internal static WhatsNewEntry? Pending(PrivateProfile profile, string current, string? changelog)
    {
        string last = LoadSeen(profile) ?? FirstTrackedVersion;
        if (!UpdateVersion.TryParse(current, out var now) || !UpdateVersion.TryParse(last, out var before) || now.CompareTo(before) <= 0) return null;
        return Parse(changelog, current);
    }

    // Like Pending, and records the version at once (used where nothing is shown or the window is shown right away).
    internal static WhatsNewEntry? Take(PrivateProfile profile, string current, string? changelog)
    {
        var entry = Pending(profile, current, changelog);
        string last = LoadSeen(profile) ?? FirstTrackedVersion;
        if (UpdateVersion.TryParse(current, out var now) && UpdateVersion.TryParse(last, out var before) && now.CompareTo(before) > 0) MarkSeen(profile, current);
        return entry;
    }
}
