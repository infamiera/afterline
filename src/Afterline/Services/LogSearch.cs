// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Text;

namespace Afterline.Services;

// Search across saved chatlogs. Read-only, started by the user, cancelable, and deliberately slow-and-gentle: it is meant to run on a
// low-priority thread, pauses between files and every few thousand lines, and stops at a result limit. There is no index and nothing is stored.
internal static class LogSearch
{
    internal const int MaxResults = 500, MaxLineChars = 300, BatchSize = 20, LinesPerPause = 4000;

    internal sealed record Hit(string Path, int Line, string Text);

    // Files under the Logs folder, newest first. The date range uses each file's last-modified date (inclusive); null means open-ended.
    internal static List<string> FindFiles(string root, DateTime? from, DateTime? to)
    {
        var files = new List<(string Path, DateTime Time)>();
        try
        {
            if (!Directory.Exists(root)) return new List<string>();
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
            foreach (string path in Directory.EnumerateFiles(root, "*.txt", options))
            {
                try
                {
                    var time = File.GetLastWriteTime(path);
                    if (from is { } start && time.Date < start.Date) continue;
                    if (to is { } end && time.Date > end.Date) continue;
                    files.Add((path, time));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return files.OrderByDescending(item => item.Time).Select(item => item.Path).ToList();
    }

    // Synchronous; the caller runs it on a background thread. Reports hits in small batches and progress after each file.
    // Returns true when it stopped because the result limit was reached.
    internal static bool Run(IReadOnlyList<string> files, string query, CancellationToken cancel, Action<IReadOnlyList<Hit>> onBatch, Action<int, int> onProgress)
    {
        int total = 0, done = 0;
        var batch = new List<Hit>();
        foreach (string path in files)
        {
            if (cancel.IsCancellationRequested) return false;
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, new UTF8Encoding(false), true);
                int number = 0;
                string? line;
                while ((line = reader.ReadLine()) is not null)
                {
                    number++;
                    if (number % LinesPerPause == 0) { if (cancel.IsCancellationRequested) return false; Thread.Sleep(1); }
                    if (line.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    batch.Add(new Hit(path, number, line.Length <= MaxLineChars ? line : line[..MaxLineChars] + "…"));
                    total++;
                    if (batch.Count >= BatchSize) { onBatch(batch.ToArray()); batch.Clear(); }
                    if (total >= MaxResults) { if (batch.Count > 0) onBatch(batch.ToArray()); onProgress(done + 1, files.Count); return true; }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            if (batch.Count > 0) { onBatch(batch.ToArray()); batch.Clear(); }
            done++;
            onProgress(done, files.Count);
            Thread.Sleep(5);
        }
        return false;
    }
}
