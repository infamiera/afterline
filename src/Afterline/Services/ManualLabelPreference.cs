// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Security.Cryptography;
using System.Text.Json;

namespace Afterline.Services;

// Optional next-launch choice. It is never authoritative for recovered rows.
internal static class ManualLabelPreference
{
    internal sealed record Choice(int Version, string ProfileId, string? Label, string? UpgradeMarkerSha256);
    internal sealed record Loaded(Choice? Value, string Warning, string? PreferenceSha256 = null);
    private static string FileFor(PrivateProfile profile) => Path.Combine(profile.DataRoot, "capture-label.json");
    private static void CheckOwner(PrivateProfile profile)
    {
        if (!profile.OwnsLease) throw new IOException("Profile ownership is required to save a label.");
        PrivateProfile.CheckPath(profile.Root, FileFor(profile));
        PrivateProfile.CheckPath(profile.Root, FileFor(profile) + ".tmp");
    }
    internal static string MarkerHash(PrivateProfile profile)
    {
        CheckOwner(profile);
        string marker = Path.Combine(profile.Root, "private-profile.json");
        PrivateProfile.CheckPath(profile.Root, marker);
        using var stream = new FileStream(marker, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > 16384) throw new IOException("Profile marker exceeds its supported size.");
        return Convert.ToHexString(SHA256.HashData(stream));
    }
    internal static Loaded Load(PrivateProfile profile)
    {
        try
        {
            CheckOwner(profile);
            string path = FileFor(profile);
            if (File.Exists(path + ".tmp")) throw new IOException("Interrupted label preference retained.");
            if (!File.Exists(path)) return new(null, "");
            byte[] bytes;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Length > 4096) throw new IOException("Label preference exceeds its supported size.");
                using var memory = new MemoryStream(); stream.CopyTo(memory); bytes = memory.ToArray();
            }
            using var document = JsonDocument.Parse(bytes);
            var json = document.RootElement;
            var fields = new HashSet<string>(new[] { "Version", "ProfileId", "Label", "UpgradeMarkerSha256" }, StringComparer.Ordinal);
            foreach (var field in json.EnumerateObject())
                if (!fields.Remove(field.Name)) throw new IOException("Unsupported label preference fields.");
            if (fields.Count != 0) throw new IOException("Incomplete label preference.");
            var value = json.Deserialize<Choice>() ?? throw new IOException("Empty label preference.");
            if (value.Version != 1 || value.ProfileId != profile.Id) throw new IOException("Unsupported label preference identity.");
            if (value.Label is not null) ManualArchivePolicy.ValidateLabel(value.Label);
            if (value.UpgradeMarkerSha256 is not null && !System.Text.RegularExpressions.Regex.IsMatch(value.UpgradeMarkerSha256, @"^[A-F0-9]{64}$"))
                throw new IOException("Invalid label consent record.");
            if (value.Label is not null && profile.StorageVersion == 1 && value.UpgradeMarkerSha256 != MarkerHash(profile))
                throw new IOException("Label consent does not match this profile.");
            return new(value, "", Convert.ToHexString(SHA256.HashData(bytes)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return new(null, "Saved label could not be read. It is disabled for this launch. Check Data/capture-label.json; retained files must be reviewed before saving a new choice.");
        }
    }
    private static string? LoadPrimaryForCommit(PrivateProfile profile)
    {
        string path = FileFor(profile);
        if (!File.Exists(path)) return null;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > 4096) throw new IOException("The saved choice changed before publication.");
        return Convert.ToHexString(SHA256.HashData(stream));
    }
    internal static void Save(PrivateProfile profile, string? text, bool upgradeConsent, Action? beforePublish = null)
    {
        CheckOwner(profile);
        var previous = Load(profile);
        if (previous.Warning.Length != 0) throw new IOException(previous.Warning);
        string? label = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        if (label is not null) ManualArchivePolicy.ValidateLabel(label);
        string? hash = null;
        if (label is not null && profile.StorageVersion == 1)
        {
            if (!upgradeConsent) throw new InvalidOperationException("Approve the storage upgrade before saving this label.");
            hash = MarkerHash(profile);
        }
        var choice = new Choice(1, profile.Id, label, hash);
        PrivateProfile.WriteAtomic(FileFor(profile), choice, () =>
        {
            beforePublish?.Invoke();
            CheckOwner(profile);
            var current = LoadPrimaryForCommit(profile);
            if (current != previous.PreferenceSha256) throw new IOException("The saved choice changed before publication. Primary and temporary evidence were retained.");
            if (hash is not null && MarkerHash(profile) != hash) throw new IOException("Profile changed before label consent was saved.");
        });
    }
}
