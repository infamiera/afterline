// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.IO;
using System.Text.Json;

namespace Afterline.Studio;

// Leftover project files from an interrupted or conflicted save, found and checked without touching them. Nothing here deletes,
// replaces or promotes a file: the only write is a byte-for-byte copy to a new name the user chose.
internal sealed record Leftover(string Path, string Kind, long Bytes, DateTime ModifiedUtc, bool Valid, string Detail);

internal static class StudioRecovery
{
    internal const string WritingSuffix = ".afterlineproj.studio-writing";
    private const string DisplacedMarker = ".afterlineproj.studio-displaced-";

    internal static string? KindOf(string fileName)
    {
        if (fileName.EndsWith(WritingSuffix, StringComparison.OrdinalIgnoreCase)) return "Unfinished save";
        if (fileName.Contains(DisplacedMarker, StringComparison.OrdinalIgnoreCase) && fileName.EndsWith(".afterlineproj", StringComparison.OrdinalIgnoreCase)) return "Replaced version";
        return null;
    }

    // Looks only at the files directly inside the given folders (never deeper, never through links) and checks each read-only, in memory.
    internal static IReadOnlyList<Leftover> Scan(IEnumerable<string?> folders)
    {
        var found = new List<Leftover>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? folder in folders)
        {
            if (string.IsNullOrWhiteSpace(folder)) continue;
            string full;
            try { full = System.IO.Path.GetFullPath(folder); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            if (!seen.Add(full) || !Directory.Exists(full)) continue;
            try { if ((new DirectoryInfo(full).Attributes & FileAttributes.ReparsePoint) != 0) continue; } catch (IOException) { continue; } catch (UnauthorizedAccessException) { continue; }
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(full).ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (string file in files)
            {
                string? kind = KindOf(System.IO.Path.GetFileName(file));
                if (kind is null) continue;
                FileInfo info;
                try { info = new FileInfo(file); if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                bool valid = true; string detail = "Valid project";
                try { StudioProjectCodec.Load(file, requireProjectExtension: false); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException)
                { valid = false; detail = "Damaged"; }
                found.Add(new Leftover(file, kind, info.Length, info.LastWriteTimeUtc, valid, detail));
            }
        }
        return found.OrderByDescending(item => item.ModifiedUtc).ToList();
    }

    // The target must be a new .afterlineproj name; the copy must be byte-identical to the leftover, which stays where it is.
    internal static void SaveCopy(string leftover, string target)
    {
        if (StudioRecovery.KindOf(System.IO.Path.GetFileName(leftover)) is null) throw new InvalidDataException("That is not a leftover project file.");
        target = System.IO.Path.GetFullPath(target);
        StudioProjectCodec.ProjectPath(target);
        if (KindOf(System.IO.Path.GetFileName(target)) is not null) throw new InvalidDataException("Choose a normal project name.");
        if (File.Exists(target) || Directory.Exists(target)) throw new IOException("A file with that name already exists. Choose a new name.");
        string? directory = System.IO.Path.GetDirectoryName(target);
        if (directory is null || !Directory.Exists(directory)) throw new DirectoryNotFoundException("That folder does not exist.");
        string expected = StudioProjectCodec.HashFile(leftover);
        File.Copy(leftover, target, overwrite: false);
        if (StudioProjectCodec.HashFile(target) != expected) throw new IOException("The copy does not match the original. It was kept at " + target + " for review.");
    }
}
