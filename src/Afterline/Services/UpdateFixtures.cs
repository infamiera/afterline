// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace Afterline.Services;

// Fixtures for the updater. They use a fake release feed in memory and fake program folders inside the disposable test folder.
internal static class UpdateFixtures
{
    private sealed class Handler(Func<Uri, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => respond(request.RequestUri!, cancel);
    }

    private static void Check(bool condition, string message) { if (!condition) throw new IOException("Updates: " + message); }

    private static byte[] BuildZip(string version, string? extraEntry = null)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
        {
            void Add(string name, string text) { var e = zip.CreateEntry(name); using var w = new StreamWriter(e.Open()); w.Write(text); }
            Add("Afterline-" + version + "-Windows-x64/Afterline.exe", "new program " + version);
            Add("Afterline-" + version + "-Windows-x64/Studio/Afterline Studio.exe", "new studio " + version);
            Add("Afterline-" + version + "-Windows-x64/README.txt", "readme " + version);
            if (extraEntry is not null) Add(extraEntry, "evil");
        }
        return memory.ToArray();
    }

    private static string Hex(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    private static string Json(string tag, bool pre, bool draft, string zipName, long size, bool withSums = true, string host = "http://fake")
        => "{\"tag_name\":\"" + tag + "\",\"prerelease\":" + (pre ? "true" : "false") + ",\"draft\":" + (draft ? "true" : "false") + ",\"body\":\"Notes for " + tag + "\",\"assets\":["
           + "{\"name\":\"" + zipName + "\",\"size\":" + size + ",\"browser_download_url\":\"" + host + "/zip/" + zipName + "\"}"
           + (withSums ? ",{\"name\":\"SHA256SUMS.txt\",\"size\":100,\"browser_download_url\":\"" + host + "/sums\"}" : "") + "]}";

    private static HttpResponseMessage Ok(byte[] data) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };

    private static string Snapshot(string folder)
        => string.Join("|", Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal)
            .Select(x => Path.GetRelativePath(folder, x) + (File.Exists(x) ? ":" + Hex(File.ReadAllBytes(x)) : "")));

    internal static async Task Run(PrivateCaptureWindow window, string root)
    {
        string work = Path.Combine(root, "updates");
        Directory.CreateDirectory(work);

        // Versions
        UpdateVersion.TryParse("v2.0.0", out var v200); UpdateVersion.TryParse("2.0.0-rc.1", out var rc1); UpdateVersion.TryParse("2.0.0-rc.10", out var rc10); UpdateVersion.TryParse("0.7.1-rc.20", out var old);
        UpdateVersion.TryParse("2.0.1", out var v201); UpdateVersion.TryParse("2.0.0-rc.2", out var rc2); UpdateVersion.TryParse("2.0.0+build5", out var build);
        Check(v200.CompareTo(rc1) > 0 && rc2.CompareTo(rc10) < 0 && rc1.CompareTo(old) > 0 && v201.CompareTo(v200) > 0 && v200.CompareTo(build) == 0 && v200.ToString() == "2.0.0", "version order");
        Check(!UpdateVersion.TryParse("2.0", out _) && !UpdateVersion.TryParse("x.y.z", out _) && !UpdateVersion.TryParse("", out _) && !UpdateVersion.TryParse("1.2.3-", out _) && !UpdateVersion.TryParse("1.2.3.4", out _), "bad versions refused");

        byte[] zip900 = BuildZip("9.0.0");
        string zipName = "Afterline-9.0.0-Windows-x64.zip";
        string sums = Hex(zip900) + "  " + zipName + "\n";
        string feed = "[" + Json("v9.0.0", false, false, zipName, zip900.Length) + "," + Json("v9.5.0", false, true, "Afterline-9.5.0-Windows-x64.zip", 10) + ","
            + Json("v9.9.0-rc.1", true, false, "Afterline-9.9.0-rc.1-Windows-x64.zip", 10) + "," + Json("v9.1.0", false, false, "Afterline-9.1.0-Windows-x64.zip", 10, false) + ","
            + Json("v1.0.0", false, false, "Afterline-1.0.0-Windows-x64.zip", 10) + "]";
        Func<byte[], Func<Uri, CancellationToken, Task<HttpResponseMessage>>> serve = zipBytes => (uri, ct) =>
        {
            if (uri.AbsolutePath == "/feed") return Task.FromResult(Ok(Encoding.UTF8.GetBytes(feed)));
            if (uri.AbsolutePath == "/sums") return Task.FromResult(Ok(Encoding.UTF8.GetBytes(sums)));
            if (uri.AbsolutePath == "/zip/" + zipName) return Task.FromResult(Ok(zipBytes));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        };
        ReleaseUpdater Service(Func<Uri, CancellationToken, Task<HttpResponseMessage>> respond) => new(new HttpClient(new Handler(respond)), "http://fake/feed") { ProgramVersion = _ => "9.0.0" };

        // Check: drafts, releases without checksums and older releases are skipped; pre-releases only for pre-release users
        var service = Service(serve(zip900));
        var found = await service.CheckAsync("0.7.1", CancellationToken.None);
        Check(found.Status == UpdateCheckStatus.Available && found.Release!.Version.ToString() == "9.0.0" && found.Release.Notes == "Notes for v9.0.0" && !found.Release.Prerelease, "newest stable release is offered");
        var pre = await service.CheckAsync("0.7.1-rc.20", CancellationToken.None);
        Check(pre.Status == UpdateCheckStatus.Available && pre.Release!.Version.ToString() == "9.9.0-rc.1" && pre.Release.Prerelease, "pre-release users also see pre-releases");
        Check((await service.CheckAsync("9.0.0", CancellationToken.None)).Status == UpdateCheckStatus.UpToDate && (await service.CheckAsync("10.0.0", CancellationToken.None)).Status == UpdateCheckStatus.UpToDate, "no update when current or newer");
        Check((await Service((u, c) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden))).CheckAsync("0.7.1", CancellationToken.None)).Message.Contains("limiting"), "rate limit message");
        Check((await Service((u, c) => throw new HttpRequestException("offline")).CheckAsync("0.7.1", CancellationToken.None)).Status == UpdateCheckStatus.Failed, "offline gives a message");
        Check((await Service((u, c) => Task.FromResult(Ok(Encoding.UTF8.GetBytes("not json")))).CheckAsync("0.7.1", CancellationToken.None)).Status == UpdateCheckStatus.Failed, "garbage answer gives a message");
        // Strict mode (the real one) accepts only the project's GitHub release downloads
        var strict = new ReleaseUpdater(new HttpClient(new Handler((u, c) => throw new HttpRequestException())));
        string good = "https://github.com/infamiera/afterline/releases/download/v9.0.0/";
        string strictFeed = "[{\"tag_name\":\"v9.0.0\",\"assets\":[{\"name\":\"" + zipName + "\",\"size\":5,\"browser_download_url\":\"" + good + zipName + "\"},{\"name\":\"SHA256SUMS.txt\",\"browser_download_url\":\"" + good + "SHA256SUMS.txt\"}]}]";
        Check(strict.PickRelease(Encoding.UTF8.GetBytes(strictFeed), old) is not null, "real project downloads are accepted");
        Check(strict.PickRelease(Encoding.UTF8.GetBytes(strictFeed.Replace("github.com/infamiera", "github.com/someone")), old) is null
            && strict.PickRelease(Encoding.UTF8.GetBytes(strictFeed.Replace("https://github.com", "http://github.com")), old) is null
            && strict.PickRelease(Encoding.UTF8.GetBytes(strictFeed.Replace("https://github.com", "https://evil.example")), old) is null, "other projects, http and other hosts are refused");

        // Download: good file, bad checksum, missing checksum, cancel, zip-slip, wrong version inside
        string dir1 = Path.Combine(work, "d1");
        var release = found.Release!;
        var progress = new List<double>();
        string zipPath = await service.DownloadAsync(release, dir1, new Progress<double>(progress.Add), CancellationToken.None);
        await Task.Delay(100);
        Check(File.Exists(zipPath) && !File.Exists(zipPath + ".part") && progress.Count > 0 && progress.Max() >= 0.99, "good download kept with progress");
        string stagedRoot = service.Stage(release, zipPath, dir1, null, CancellationToken.None);
        Check(File.ReadAllText(Path.Combine(stagedRoot, "Afterline.exe")) == "new program 9.0.0" && File.Exists(Path.Combine(stagedRoot, "Studio", "Afterline Studio.exe")) && !File.Exists(zipPath), "staged files present and the ZIP deleted");
        string dir2 = Path.Combine(work, "d2");
        sums = new string('A', 64) + "  " + zipName + "\n";
        bool mismatch = false;
        try { await service.DownloadAsync(release, dir2, null, CancellationToken.None); } catch (UpdateException ex) { mismatch = ex.Message.Contains("checksum"); }
        Check(mismatch && Directory.GetFiles(dir2).Length == 0, "a wrong checksum is refused and nothing stays behind");
        sums = "";
        bool missing = false;
        try { await service.DownloadAsync(release, dir2, null, CancellationToken.None); } catch (UpdateException) { missing = true; }
        Check(missing && Directory.GetFiles(dir2).Length == 0, "a missing checksum is refused");
        sums = Hex(zip900) + " *" + zipName + "\r\n";
        string again = await service.DownloadAsync(release, dir2, null, CancellationToken.None);
        Check(File.Exists(again), "checksum file with a star and CRLF is understood");
        byte[] slip = BuildZip("9.0.0", "../evil.txt");
        sums = Hex(slip) + "  " + zipName + "\n";
        var slipService = Service(serve(slip));
        string slipZip = await slipService.DownloadAsync(release, Path.Combine(work, "d3"), null, CancellationToken.None);
        bool refusedSlip = false;
        try { slipService.Stage(release, slipZip, Path.Combine(work, "d3"), null, CancellationToken.None); } catch (UpdateException ex) { refusedSlip = ex.Message.Contains("unsafe"); }
        Check(refusedSlip && !File.Exists(Path.Combine(work, "d3", "evil.txt")) && !File.Exists(Path.Combine(work, "evil.txt")), "a ZIP that escapes its folder is refused");
        sums = Hex(zip900) + "  " + zipName + "\n";
        var wrongVersion = Service(serve(zip900)); wrongVersion.ProgramVersion = _ => "8.0.0";
        string wvDir = Path.Combine(work, "d4");
        string wvZip = await wrongVersion.DownloadAsync(release, wvDir, null, CancellationToken.None);
        bool refusedVersion = false;
        try { wrongVersion.Stage(release, wvZip, wvDir, null, CancellationToken.None); } catch (UpdateException ex) { refusedVersion = ex.Message.Contains("does not match"); }
        Check(refusedVersion, "a program with the wrong version inside is refused");

        // The whole window flow with a fake program folder
        string app = Path.Combine(work, "app"), profile = Path.Combine(work, "profile");
        Directory.CreateDirectory(Path.Combine(app, "Studio")); Directory.CreateDirectory(profile);
        File.WriteAllText(Path.Combine(app, "Afterline.exe"), "old program"); File.WriteAllText(Path.Combine(app, "Studio", "Afterline Studio.exe"), "old studio"); File.WriteAllText(Path.Combine(app, "old-only.txt"), "stays after update");
        File.WriteAllText(Path.Combine(profile, "chat.txt"), "my chat"); File.WriteAllText(Path.Combine(work, "profile-location.json"), "{}");
        string profileBefore = Snapshot(profile), locatorBefore = File.ReadAllText(Path.Combine(work, "profile-location.json"));
        string appBefore = Snapshot(app);
        string oldFolder = window.UpdateAppFolder; var oldClient = window.UpdateClient; var oldConfirm = window.ConfirmUpdateRestart; var oldLauncher = window.UpdateHelperLauncher;
        try
        {
            window.UpdateAppFolder = app; window.UpdateClient = service; window.UpdateCurrentVersion = () => "0.7.1";
            string stagedForLauncher = "";
            window.ConfirmUpdateRestart = _ => false;
            window.UpdateHelperLauncher = staged => { stagedForLauncher = staged; return true; };
            await window.CheckForUpdatesAsync();
            Check(window.UpdateDownloadVisible && window.UpdateStatusText.Contains("9.0.0"), "the tab offers the download");
            await window.DownloadAndStageAsync();
            Check(window.UpdateRestartVisible && window.UpdateStatusText.Contains("ready") && Directory.Exists(Path.Combine(app, ".update", "staging")), "update staged, waiting for the restart");
            Check(File.ReadAllText(Path.Combine(app, "Afterline.exe")) == "old program", "the running program is untouched until the restart");
            // Declining the restart popup and quitting: the next start removes the staged files
            Check(UpdateApplier.StartupClean(app, () => false, false) == "" && !Directory.Exists(Path.Combine(app, ".update")) && Snapshot(app) == appBefore, "unused staged files are removed at the next start");

            // Cancel while downloading leaves nothing
            sums = Hex(zip900) + "  " + zipName + "\n";
            var slow = Service((uri, ct) => uri.AbsolutePath.StartsWith("/zip/") ? Task.Delay(Timeout.Infinite, ct).ContinueWith<HttpResponseMessage>(_ => throw new OperationCanceledException(), TaskScheduler.Default) : serve(zip900)(uri, ct));
            window.UpdateClient = slow;
            await window.CheckForUpdatesAsync();
            var running = window.DownloadAndStageAsync();
            await Task.Delay(400);
            Check(window.UpdateBusy, "busy while downloading");
            window.CancelUpdate();
            await running;
            Check(window.UpdateStatusText.Contains("Cancelled") && !Directory.Exists(Path.Combine(app, ".update")) && Snapshot(app) == appBefore && !window.UpdateBusy, "cancel leaves no files behind");
            // A failed download leaves nothing behind either
            sums = new string('B', 64) + "  " + zipName + "\n";
            window.UpdateClient = service;
            await window.CheckForUpdatesAsync();
            await window.DownloadAndStageAsync();
            Check(window.UpdateStatusText.Contains("checksum") && !window.UpdateRestartVisible && !Directory.Exists(Path.Combine(app, ".update")) && Snapshot(app) == appBefore, "a checksum failure leaves no files behind");
            sums = Hex(zip900) + "  " + zipName + "\n";
            // Accepting the popup starts the helper and closes nothing here (the test launcher does not close the window)
            await window.CheckForUpdatesAsync();
            window.ConfirmUpdateRestart = _ => true;
            window.UpdateHelperLauncher = staged => { stagedForLauncher = staged; return false; };
            await window.DownloadAndStageAsync();
            Check(window.UpdateStatusText.Contains("could not be started"), "a helper that cannot start changes nothing");
            Check(File.ReadAllText(Path.Combine(app, "Afterline.exe")) == "old program", "program untouched when the helper cannot start");
            UpdateApplier.StartupClean(app, () => false, false);
            Check(!Directory.Exists(Path.Combine(app, ".update")), "cleaned after a failed start");
        }
        finally { window.UpdateAppFolder = oldFolder; window.UpdateCurrentVersion = PrivateCaptureWindow.CurrentVersionText; window.UpdateClient = oldClient; window.ConfirmUpdateRestart = oldConfirm; window.UpdateHelperLauncher = oldLauncher; }

        // Protected folder
        string readOnly = Path.Combine(work, "protected");
        Directory.CreateDirectory(readOnly); File.WriteAllText(Path.Combine(readOnly, "Afterline.exe"), "x"); File.WriteAllText(Path.Combine(readOnly, ".update"), "a file, so no folder can be made");
        Check(ReleaseUpdater.FolderProblem(readOnly, 10).Contains("cannot write") && ReleaseUpdater.FolderProblem(Path.Combine(work, "nowhere"), 10).Contains("cannot find") && ReleaseUpdater.FolderProblem(app, 10) == "" && !Directory.Exists(Path.Combine(app, ".update")), "a folder that cannot be written is explained");
        Check(ReleaseUpdater.FolderProblem(app, long.MaxValue / 8).Contains("free space"), "not enough disk space is explained");

        // Swap: success
        Stage(app, "9.0.0");
        var outcome = UpdateApplier.Apply(app, () => { UpdateApplier.Confirm(app); return UpdateApplier.IsConfirmed(app); }, () => throw new IOException("must not start the old program"));
        Check(outcome == UpdateOutcome.Installed && File.ReadAllText(Path.Combine(app, "Afterline.exe")) == "new program 9.0.0" && File.Exists(Path.Combine(app, "Studio", "Afterline Studio.exe"))
            && File.ReadAllText(Path.Combine(app, "old-only.txt")) == "stays after update" && !Directory.Exists(Path.Combine(app, ".update", "rollback")), "swap installs the new files, keeps files that are not part of the program and drops the rollback copy");
        Check(UpdateApplier.StartupClean(app, () => false, false) == "" && !Directory.Exists(Path.Combine(app, ".update")) && !Directory.GetFileSystemEntries(app).Any(x => x.Contains(".update") || x.Contains("rollback") || x.EndsWith(".part")), "nothing is left after a successful update");
        Check(Snapshot(profile) == profileBefore && File.ReadAllText(Path.Combine(work, "profile-location.json")) == locatorBefore, "profile folder and locator untouched");

        // Swap: the new version does not start -> previous version restored exactly
        ResetApp(app);
        appBefore = Snapshot(app);
        Stage(app, "9.0.0");
        bool oldStarted = false;
        outcome = UpdateApplier.Apply(app, () => false, () => oldStarted = true);
        Check(outcome == UpdateOutcome.RolledBack && oldStarted && Snapshot(app, true) == appBefore, "a new version that does not start is undone");
        string message = UpdateApplier.StartupClean(app, () => false, false);
        Check(message.Contains("did not start") && !Directory.Exists(Path.Combine(app, ".update")) && Snapshot(app) == appBefore, "the undone update is reported and cleaned up");

        // Swap: a locked file stops the move -> nothing lost
        ResetApp(app);
        appBefore = Snapshot(app);
        Stage(app, "9.0.0");
        oldStarted = false;
        using (var locked = new FileStream(Path.Combine(app, "old-only.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
            outcome = UpdateApplier.Apply(app, () => throw new IOException("must not start the new program"), () => oldStarted = true);
        Check(outcome == UpdateOutcome.RolledBack && oldStarted && Snapshot(app, true) == appBefore, "a locked file undoes the update without losing anything");
        UpdateApplier.StartupClean(app, () => false, false);
        Check(Snapshot(app) == appBefore && !Directory.Exists(Path.Combine(app, ".update")), "cleaned after a locked-file undo");

        // The user's Logs and screenshot folders beside the program are never moved, replaced or deleted
        ResetApp(app); AddUserFolders(app);
        appBefore = Snapshot(app);
        string logFile = Path.Combine(app, "Logs", "2026", "11 - November", "Chatlog 29-November-2026.txt");
        Stage(app, "9.0.0");
        using (var openLog = new FileStream(logFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            outcome = UpdateApplier.Apply(app, () => { UpdateApplier.Confirm(app); return UpdateApplier.IsConfirmed(app); }, () => throw new IOException("must not start the old program"));
        Check(outcome == UpdateOutcome.Installed && File.ReadAllText(Path.Combine(app, "Afterline.exe")) == "new program 9.0.0" && File.ReadAllText(logFile) == "my chat line"
            && File.ReadAllText(Path.Combine(app, "Logs", "2019-note.txt")) == "old year" && File.ReadAllText(Path.Combine(app, "Screen Capture", "shot.png")) == "image", "an update keeps the logs and screenshots beside the program, even a log that is open");
        UpdateApplier.StartupClean(app, () => false, false);
        ResetApp(app); AddUserFolders(app);
        appBefore = Snapshot(app);
        Stage(app, "9.0.0");
        oldStarted = false;
        outcome = UpdateApplier.Apply(app, () => false, () => oldStarted = true);
        Check(outcome == UpdateOutcome.RolledBack && oldStarted && Snapshot(app, true) == appBefore, "a new version that does not start is undone and the user folders are unchanged");
        UpdateApplier.StartupClean(app, () => false, false);
        ResetApp(app); AddUserFolders(app);
        appBefore = Snapshot(app);
        Stage(app, "9.0.0");
        using (var lockedExe = new FileStream(Path.Combine(app, "Afterline.exe"), FileMode.Open, FileAccess.Read, FileShare.None))
            outcome = UpdateApplier.Apply(app, () => throw new IOException("must not start the new program"), () => oldStarted = true);
        Check(outcome == UpdateOutcome.RolledBack && Snapshot(app, true) == appBefore, "a locked program file undoes the update and the user folders are unchanged");
        UpdateApplier.StartupClean(app, () => false, false);
        ResetApp(app); AddUserFolders(app);
        appBefore = Snapshot(app);
        Stage(app, "9.0.0");
        File.WriteAllText(Path.Combine(app, ".update", "staging", "Afterline-9.0.0-Windows-x64", "Logs"), "a package file with the name of the user's folder");
        oldStarted = false;
        outcome = UpdateApplier.Apply(app, () => throw new IOException("must not start the new program"), () => oldStarted = true);
        Check(outcome == UpdateOutcome.NotStarted && oldStarted && Snapshot(app, true) == appBefore && UpdateApplier.StartupClean(app, () => false, false).Contains("not an Afterline file"), "a package file that would replace a user folder is refused and nothing changes");
        UpdateApplier.StartupClean(app, () => false, false);
        ResetApp(app); AddUserFolders(app);
        appBefore = Snapshot(app);
        Stage(app, "9.0.0");
        Directory.CreateDirectory(Path.Combine(app, ".update", "staging", "Afterline-9.0.0-Windows-x64", "Logs"));
        oldStarted = false;
        outcome = UpdateApplier.Apply(app, () => throw new IOException("must not start the new program"), () => oldStarted = true);
        Check(outcome == UpdateOutcome.NotStarted && oldStarted && Snapshot(app, true) == appBefore, "a package folder named Logs is refused and the user's Logs folder is untouched");
        UpdateApplier.StartupClean(app, () => false, false);
        foreach (string userName in new[] { "Data", "Screen Capture" })
        {
            ResetApp(app); AddUserFolders(app);
            appBefore = Snapshot(app);
            Stage(app, "9.0.0");
            Directory.CreateDirectory(Path.Combine(app, ".update", "staging", "Afterline-9.0.0-Windows-x64", userName));
            oldStarted = false;
            outcome = UpdateApplier.Apply(app, () => throw new IOException("must not start the new program"), () => oldStarted = true);
            Check(outcome == UpdateOutcome.NotStarted && oldStarted && Snapshot(app, true) == appBefore, "a package folder named " + userName + " is refused and the user's folder is untouched");
            UpdateApplier.StartupClean(app, () => false, false);
        }
        UpdateApplier.StartupClean(app, () => false, false);

        // A helper that is still running keeps its folder; an unconfirmed rollback copy is never deleted
        ResetApp(app);
        Stage(app, "9.0.0");
        Directory.CreateDirectory(Path.Combine(app, ".update", "rollback"));
        UpdateApplier.StartupClean(app, () => false, false);
        Check(Directory.Exists(Path.Combine(app, ".update", "rollback")), "an unconfirmed rollback copy is kept");
        Check(UpdateApplier.RunHelper(app, 1) == 3, "the helper refuses to run from outside the staging folder");
        UpdateApplier.DeleteFolder(Path.Combine(app, ".update"));
    }

    private static void ResetApp(string app)
    {
        UpdateApplier.DeleteFolder(app);
        Directory.CreateDirectory(Path.Combine(app, "Studio"));
        File.WriteAllText(Path.Combine(app, "Afterline.exe"), "old program"); File.WriteAllText(Path.Combine(app, "Studio", "Afterline Studio.exe"), "old studio"); File.WriteAllText(Path.Combine(app, "old-only.txt"), "stays after update");
    }

    // The user's own logs and screenshot folders beside the program, as in a real install.
    private static void AddUserFolders(string app)
    {
        string month = Path.Combine(app, "Logs", "2026", "11 - November");
        Directory.CreateDirectory(month); Directory.CreateDirectory(Path.Combine(app, "Screen Capture")); Directory.CreateDirectory(Path.Combine(app, "Data", "Data"));
        File.WriteAllText(Path.Combine(app, "Data", "private-profile.json"), "marker");
        File.WriteAllText(Path.Combine(month, "Chatlog 29-November-2026.txt"), "my chat line");
        File.WriteAllText(Path.Combine(app, "Logs", "2019-note.txt"), "old year");
        File.WriteAllText(Path.Combine(app, "Screen Capture", "shot.png"), "image");
    }

    private static string Snapshot(string folder, bool ignoreUpdate)
    {
        var entries = Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories).Where(x => !Path.GetRelativePath(folder, x).StartsWith(".update", StringComparison.Ordinal)).OrderBy(x => x, StringComparer.Ordinal);
        return string.Join("|", entries.Select(x => Path.GetRelativePath(folder, x) + (File.Exists(x) ? ":" + Hex(File.ReadAllBytes(x)) : "")));
    }

    // Puts a staged update (an extracted package) in place, as the download step would have.
    private static void Stage(string app, string version)
    {
        string root = Path.Combine(app, ".update", "staging", "Afterline-" + version + "-Windows-x64");
        Directory.CreateDirectory(Path.Combine(root, "Studio"));
        File.WriteAllText(Path.Combine(root, "Afterline.exe"), "new program " + version);
        File.WriteAllText(Path.Combine(root, "Studio", "Afterline Studio.exe"), "new studio " + version);
    }
}
