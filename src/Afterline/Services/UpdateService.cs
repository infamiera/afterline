// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Globalization;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Afterline.Services;

// A version such as 2.0.0 or 2.1.0-rc.1, ordered by the SemVer rules.
internal sealed class UpdateVersion : IComparable<UpdateVersion>
{
    internal int Major, Minor, Patch;
    internal string[] Pre = [];
    internal bool IsPrerelease => Pre.Length > 0;

    internal static bool TryParse(string? text, out UpdateVersion version)
    {
        version = new UpdateVersion();
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim();
        if (text.Length > 0 && (text[0] == 'v' || text[0] == 'V')) text = text[1..];
        int plus = text.IndexOf('+');
        if (plus >= 0) text = text[..plus];
        string pre = "";
        int dash = text.IndexOf('-');
        if (dash >= 0) { pre = text[(dash + 1)..]; text = text[..dash]; }
        if (dash >= 0 && pre.Length == 0) return false;
        string[] parts = text.Split('.');
        if (parts.Length != 3) return false;
        var numbers = new int[3];
        for (int i = 0; i < 3; i++)
            if (parts[i].Length == 0 || parts[i].Length > 6 || !parts[i].All(char.IsAsciiDigit) || !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i])) return false;
        string[] ids = pre.Length == 0 ? [] : pre.Split('.');
        if (pre.Length > 0 && ids.Any(id => id.Length == 0 || id.Length > 20 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))) return false;
        version = new UpdateVersion { Major = numbers[0], Minor = numbers[1], Patch = numbers[2], Pre = ids };
        return true;
    }

    public int CompareTo(UpdateVersion? other)
    {
        if (other is null) return 1;
        int c = Major.CompareTo(other.Major);
        if (c == 0) c = Minor.CompareTo(other.Minor);
        if (c == 0) c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;
        if (Pre.Length == 0 && other.Pre.Length == 0) return 0;
        if (Pre.Length == 0) return 1;
        if (other.Pre.Length == 0) return -1;
        for (int i = 0; i < Math.Min(Pre.Length, other.Pre.Length); i++)
        {
            bool an = Pre[i].All(char.IsAsciiDigit), bn = other.Pre[i].All(char.IsAsciiDigit);
            int d = an && bn ? decimal.Parse(Pre[i], CultureInfo.InvariantCulture).CompareTo(decimal.Parse(other.Pre[i], CultureInfo.InvariantCulture))
                : an ? -1 : bn ? 1 : string.CompareOrdinal(Pre[i], other.Pre[i]);
            if (d != 0) return d;
        }
        return Pre.Length.CompareTo(other.Pre.Length);
    }

    public override string ToString() => Major + "." + Minor + "." + Patch + (Pre.Length > 0 ? "-" + string.Join('.', Pre) : "");
}

internal sealed record UpdateRelease(UpdateVersion Version, string Tag, string Notes, bool Prerelease, string ZipName, Uri ZipUrl, long ZipSize, Uri SumsUrl);

internal enum UpdateCheckStatus { UpToDate, Available, Failed }

internal sealed record UpdateCheckResult(UpdateCheckStatus Status, UpdateRelease? Release, string Message);

internal sealed class UpdateException(string message) : Exception(message);

// Looks for a newer Afterline release, downloads it, checks its SHA-256 and unpacks it beside the program.
// It only runs when the user asks. It never touches the profile folder or the profile locator.
internal sealed class ReleaseUpdater
{
    internal const string DefaultFeed = "https://api.github.com/repos/infamiera/afterline/releases?per_page=20";
    internal const string ReleaseDownloadPrefix = "/infamiera/afterline/releases/download/";
    internal const long MaximumDownloadBytes = 1_500_000_000;
    internal const long MaximumUnpackedBytes = 2_500_000_000;
    internal const int MaximumEntries = 20000;
    private static readonly Regex ZipNamePattern = new(@"^Afterline-(?<v>[0-9A-Za-z.\-+]+)-Windows-x64\.zip$", RegexOptions.CultureInvariant);

    // Replaced in tests, which use stand-in program files.
    internal Func<string, string> ProgramVersion = path => System.Diagnostics.FileVersionInfo.GetVersionInfo(path).ProductVersion ?? "";

    private readonly HttpClient _http;
    private readonly string _feed;
    private readonly bool _strict;

    // The test constructor accepts any feed and any asset address; the normal one accepts only the Afterline GitHub project.
    internal ReleaseUpdater(HttpClient? http = null, string? feed = null)
    {
        _strict = feed is null;
        _feed = feed ?? DefaultFeed;
        _http = http ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        if (!_http.DefaultRequestHeaders.UserAgent.Any()) _http.DefaultRequestHeaders.UserAgent.ParseAdd("Afterline-Updater");
    }

    private bool AllowedAsset(Uri uri)
        => !_strict || (uri.Scheme == Uri.UriSchemeHttps && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            && uri.AbsolutePath.StartsWith(ReleaseDownloadPrefix, StringComparison.OrdinalIgnoreCase));

    internal async Task<UpdateCheckResult> CheckAsync(string currentVersionText, CancellationToken cancel)
    {
        if (!UpdateVersion.TryParse(currentVersionText, out var current)) return new UpdateCheckResult(UpdateCheckStatus.Failed, null, "This version number cannot be compared.");
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            using var request = new HttpRequestMessage(HttpMethod.Get, _feed);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new UpdateCheckResult(UpdateCheckStatus.Failed, null, response.StatusCode == System.Net.HttpStatusCode.Forbidden || (int)response.StatusCode == 429
                    ? "GitHub is limiting requests right now. Try again in a few minutes." : "GitHub answered with an error (" + (int)response.StatusCode + "). Try again later.");
            byte[] bytes = await ReadLimitedAsync(response, 2_000_000, timeout.Token).ConfigureAwait(false);
            UpdateRelease? best = PickRelease(bytes, current);
            return best is null ? new UpdateCheckResult(UpdateCheckStatus.UpToDate, null, "You are up to date.") : new UpdateCheckResult(UpdateCheckStatus.Available, best, "Version " + best.Version + " is available.");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { return new UpdateCheckResult(UpdateCheckStatus.Failed, null, "Cancelled."); }
        catch (OperationCanceledException) { return new UpdateCheckResult(UpdateCheckStatus.Failed, null, "GitHub did not answer in time. Check your connection and try again."); }
        catch (HttpRequestException) { return new UpdateCheckResult(UpdateCheckStatus.Failed, null, "Could not reach GitHub. Check your connection and try again."); }
        catch (JsonException) { return new UpdateCheckResult(UpdateCheckStatus.Failed, null, "GitHub sent an answer Afterline could not read."); }
        catch (UpdateException ex) { return new UpdateCheckResult(UpdateCheckStatus.Failed, null, ex.Message); }
    }

    private static async Task<byte[]> ReadLimitedAsync(HttpResponseMessage response, int limit, CancellationToken cancel)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        using var memory = new MemoryStream();
        byte[] buffer = new byte[16384];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
        {
            memory.Write(buffer, 0, read);
            if (memory.Length > limit) throw new UpdateException("The answer was larger than expected and was ignored.");
        }
        return memory.ToArray();
    }

    // The newest suitable release that is newer than the running version. Pre-releases are only offered to pre-release users.
    internal UpdateRelease? PickRelease(byte[] json, UpdateVersion current)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array) throw new UpdateException("GitHub sent an answer Afterline could not read.");
        UpdateRelease? best = null;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            if (item.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) continue;
            bool pre = item.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True;
            string tag = item.TryGetProperty("tag_name", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
            if (!UpdateVersion.TryParse(tag, out var version)) continue;
            if ((pre || version.IsPrerelease) && !current.IsPrerelease) continue;
            if (version.CompareTo(current) <= 0 || (best is not null && version.CompareTo(best.Version) <= 0)) continue;
            if (!item.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) continue;
            string zipName = "";
            Uri? zipUrl = null, sumsUrl = null;
            long zipSize = 0;
            foreach (var asset in assets.EnumerateArray())
            {
                string name = asset.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : "";
                string url = asset.TryGetProperty("browser_download_url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() ?? "" : "";
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !AllowedAsset(uri)) continue;
                var m = ZipNamePattern.Match(name);
                if (m.Success && UpdateVersion.TryParse(m.Groups["v"].Value, out var named) && named.CompareTo(version) == 0)
                {
                    zipName = name; zipUrl = uri;
                    zipSize = asset.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt64(out long size) ? size : 0;
                }
                else if (name == "SHA256SUMS.txt") sumsUrl = uri;
            }
            if (zipUrl is null || sumsUrl is null || zipSize < 0 || zipSize > MaximumDownloadBytes) continue;
            string notes = item.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() ?? "" : "";
            if (notes.Length > 4000) notes = notes[..4000] + "...";
            best = new UpdateRelease(version, tag, notes.Replace("\r\n", "\n"), pre || version.IsPrerelease, zipName, zipUrl, zipSize, sumsUrl);
        }
        return best;
    }

    // A message when updates cannot be installed into this program folder, otherwise an empty string. Creates and removes a small test file.
    internal static string FolderProblem(string appFolder, long zipSize)
    {
        try
        {
            if (!File.Exists(Path.Combine(appFolder, "Afterline.exe"))) return "Afterline cannot find its own program files.";
            string dir = Path.Combine(appFolder, UpdateApplier.FolderName);
            bool existed = Directory.Exists(dir);
            Directory.CreateDirectory(dir);
            string probe = Path.Combine(dir, "write-test.tmp");
            File.WriteAllText(probe, "x");
            File.Delete(probe);
            if (!existed) { try { Directory.Delete(dir); } catch (IOException) { } }
            string? root = Path.GetPathRoot(Path.GetFullPath(appFolder));
            if (root is not null && new DriveInfo(root).AvailableFreeSpace < zipSize * 6 + 100_000_000) return "There is not enough free space on this drive for the update.";
            return "";
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return "Afterline cannot write to its own folder, so it cannot update itself here. Move the whole Afterline folder to a folder you own, such as Documents, and try again.";
        }
    }

    // Downloads the release and keeps it only when its SHA-256 matches the one in SHA256SUMS.txt. Returns the ZIP path.
    internal async Task<string> DownloadAsync(UpdateRelease release, string updateDir, IProgress<double>? progress, CancellationToken cancel)
    {
        Directory.CreateDirectory(updateDir);
        string expected = ParseChecksum(await DownloadTextAsync(release.SumsUrl, cancel).ConfigureAwait(false), release.ZipName);
        string part = Path.Combine(updateDir, release.ZipName + ".part"), final = Path.Combine(updateDir, release.ZipName);
        try
        {
            using var response = await _http.GetAsync(release.ZipUrl, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw new UpdateException("The download failed (" + (int)response.StatusCode + ").");
            long total = response.Content.Headers.ContentLength ?? release.ZipSize;
            if (total > MaximumDownloadBytes) throw new UpdateException("The download is larger than expected and was refused.");
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long done = 0;
            await using (var source = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false))
            await using (var target = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
            {
                byte[] buffer = new byte[81920];
                int read;
                while ((read = await source.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                    hash.AppendData(buffer, 0, read);
                    done += read;
                    if (done > MaximumDownloadBytes) throw new UpdateException("The download is larger than expected and was refused.");
                    if (total > 0) progress?.Report(Math.Min(1.0, (double)done / total));
                }
            }
            if (!string.Equals(Convert.ToHexString(hash.GetHashAndReset()), expected, StringComparison.OrdinalIgnoreCase))
                throw new UpdateException("The download did not match its checksum and was deleted. Nothing was installed.");
            File.Move(part, final, true);
            progress?.Report(1.0);
            return final;
        }
        catch
        {
            try { if (File.Exists(part)) File.Delete(part); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    private async Task<string> DownloadTextAsync(Uri uri, CancellationToken cancel)
    {
        using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new UpdateException("The checksum file could not be downloaded (" + (int)response.StatusCode + ").");
        return Encoding.UTF8.GetString(await ReadLimitedAsync(response, 100_000, cancel).ConfigureAwait(false));
    }

    // Lines look like "<64 hex digits>  <file name>" (sha256sum format).
    internal static string ParseChecksum(string text, string fileName)
    {
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length < 66) continue;
            string hex = line[..64];
            string name = line[64..].Trim().TrimStart('*').Trim();
            if (name == fileName && hex.All(Uri.IsHexDigit)) return hex.ToUpperInvariant();
        }
        throw new UpdateException("The release has no checksum for the download, so it was not installed.");
    }

    // Unpacks the ZIP into <updateDir>\staging, checks the program inside, deletes the ZIP and returns the folder that holds Afterline.exe.
    internal string Stage(UpdateRelease release, string zipPath, string updateDir, IProgress<double>? progress, CancellationToken cancel)
    {
        string staging = Path.Combine(updateDir, "staging");
        UpdateApplier.DeleteFolder(staging);
        Directory.CreateDirectory(staging);
        string stagingFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(staging)) + Path.DirectorySeparatorChar;
        using (var archive = ZipFile.OpenRead(zipPath))
        {
            if (archive.Entries.Count > MaximumEntries) throw new UpdateException("The update package has too many files and was refused.");
            long total = 0;
            foreach (var entry in archive.Entries) total += entry.Length;
            if (total > MaximumUnpackedBytes) throw new UpdateException("The update package is larger than expected and was refused.");
            long done = 0;
            foreach (var entry in archive.Entries)
            {
                cancel.ThrowIfCancellationRequested();
                string target = Path.GetFullPath(Path.Combine(staging, entry.FullName));
                if (!target.StartsWith(stagingFull, StringComparison.OrdinalIgnoreCase)) throw new UpdateException("The update package contains an unsafe path and was refused.");
                if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')) { Directory.CreateDirectory(target); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, true);
                done += entry.Length;
                if (total > 0) progress?.Report(Math.Min(1.0, (double)done / total));
            }
        }
        string root = FindProgramRoot(staging) ?? throw new UpdateException("The update package does not contain Afterline.exe.");
        string versionText = ProgramVersion(Path.Combine(root, "Afterline.exe"));
        if (!UpdateVersion.TryParse(versionText, out var inside) || inside.CompareTo(release.Version) != 0)
            throw new UpdateException("The program inside the package does not match version " + release.Version + " and was refused.");
        File.Delete(zipPath);
        progress?.Report(1.0);
        return root;
    }

    internal static string? FindProgramRoot(string staging)
    {
        if (File.Exists(Path.Combine(staging, "Afterline.exe"))) return staging;
        var dirs = Directory.GetDirectories(staging);
        return dirs.Length == 1 && File.Exists(Path.Combine(dirs[0], "Afterline.exe")) ? dirs[0] : null;
    }
}
