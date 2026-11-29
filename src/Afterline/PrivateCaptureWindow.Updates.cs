// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Afterline.Services;

namespace Afterline;

// Settings > Updates. Everything here starts from a button the user presses; nothing runs in the background.
internal sealed partial class PrivateCaptureWindow
{
    private CancellationTokenSource? _updateCancel;
    private UpdateRelease? _updateRelease;
    private string _updateStagedRoot = "";
    private bool _updateBusy;
    private TextBlock? _updateStatus, _updateNotes, _updateBarLabel;
    private ProgressBar? _updateBar;
    private Button? _updateCheckButton, _updateDownloadButton, _updateCancelButton, _updateRestartButton;
    private StackPanel? _updateDetails;

    // Replaced in tests.
    internal ReleaseUpdater UpdateClient = new();
    internal string UpdateAppFolder = AppContext.BaseDirectory;
    internal Func<string> UpdateCurrentVersion = CurrentVersionText;
    internal Func<UpdateRelease, bool> ConfirmUpdateRestart = release =>
        MessageBox.Show("Afterline " + release.Version + " is ready.\n\nRestart now to finish the update? Capture pauses for a few seconds.", "Afterline update", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    // Starts the new program from the staging folder; it waits for this process to exit, swaps the files and starts the new version.
    internal Func<string, bool> UpdateHelperLauncher = stagedRoot =>
    {
        try
        {
            string app = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
            Process.Start(new ProcessStartInfo(Path.Combine(stagedRoot, "Afterline.exe"), "--apply-update " + Environment.ProcessId + " \"" + app + "\"") { UseShellExecute = false, WorkingDirectory = stagedRoot });
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    };
    internal string UpdateNotice { get; private set; } = "";
    internal string UpdateStatusText => _updateStatus?.Text ?? "";
    internal bool UpdateBusy => _updateBusy;
    internal bool UpdateDownloadVisible => _updateDownloadButton is { Visibility: Visibility.Visible };
    internal bool UpdateRestartVisible => _updateRestartButton is { Visibility: Visibility.Visible };

    internal static string CurrentVersionText()
        => typeof(PrivateCaptureWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "Unknown";

    // Called at startup: removes leftovers of an earlier update, reports an undone update, and tells a freshly updated
    // program's helper that this version really started (so the rollback copy can go).
    private void InitializeUpdates()
    {
        try { UpdateNotice = UpdateApplier.StartupClean(UpdateAppFolder); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        Loaded += (_, _) =>
        {
            if (UpdateNotice.Length > 0) Dispatcher.BeginInvoke(() => MessageBox.Show(this, UpdateNotice, "Afterline update", MessageBoxButton.OK, MessageBoxImage.Information));
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            timer.Tick += (_, _) => { timer.Stop(); UpdateApplier.Confirm(UpdateAppFolder); };
            timer.Start();
        };
    }

    private StackPanel BuildUpdatesTab()
    {
        _updateStatus = new TextBlock { Style = (Style)FindResource("MutedSmall"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
        _updateNotes = new TextBlock { Style = (Style)FindResource("MutedSmall"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        _updateBar = new ProgressBar { Height = 8, Minimum = 0, Maximum = 100, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed, Foreground = (Brush)FindResource("Accent"), Background = (Brush)FindResource("Raised"), BorderThickness = new Thickness(0) };
        _updateBarLabel = new TextBlock { Style = (Style)FindResource("MutedSmall"), Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
        _updateCheckButton = SettingButton("Check for updates", () => _ = CheckForUpdatesAsync());
        _updateCancelButton = SettingButton("Cancel", () => _updateCancel?.Cancel());
        _updateCancelButton.Visibility = Visibility.Collapsed; _updateCancelButton.Margin = new Thickness(10, 0, 0, 0);
        var holder = new StackPanel { Orientation = Orientation.Horizontal };
        holder.Children.Add(_updateCheckButton); holder.Children.Add(_updateCancelButton);
        _updateDownloadButton = SettingButton("Download and update", () => _ = DownloadAndStageAsync());
        _updateDownloadButton.Visibility = Visibility.Collapsed; _updateDownloadButton.Margin = new Thickness(0, 10, 0, 0); _updateDownloadButton.HorizontalAlignment = HorizontalAlignment.Left;
        _updateRestartButton = SettingButton("Restart and finish update", () => ApplyUpdate());
        _updateRestartButton.Visibility = Visibility.Collapsed; _updateRestartButton.Margin = new Thickness(0, 10, 0, 0); _updateRestartButton.HorizontalAlignment = HorizontalAlignment.Left;
        _updateDetails = new StackPanel();
        _updateDetails.Children.Add(_updateStatus); _updateDetails.Children.Add(_updateNotes);
        _updateDetails.Children.Add(_updateBar); _updateDetails.Children.Add(_updateBarLabel);
        _updateDetails.Children.Add(_updateDownloadButton); _updateDetails.Children.Add(_updateRestartButton);
        return NewSettingsTab(
            Section("UPDATES"),
            SettingRow("updateVersion", "Installed version", ValueText(CurrentVersionText())),
            SettingRow("updateCheck", "Check for updates", holder, "Contacts GitHub only when you press this"),
            _updateDetails);
    }

    internal void CancelUpdate() => _updateCancel?.Cancel();

    private void SetUpdateBusy(bool busy)
    {
        _updateBusy = busy;
        if (_updateCheckButton is not null) _updateCheckButton.IsEnabled = !busy;
        if (_updateCancelButton is not null) _updateCancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (_updateDownloadButton is not null && busy) _updateDownloadButton.Visibility = Visibility.Collapsed;
    }

    private void ShowBar(string label, double value)
    {
        if (_updateBar is null || _updateBarLabel is null) return;
        _updateBar.Visibility = Visibility.Visible; _updateBarLabel.Visibility = Visibility.Visible;
        _updateBar.Value = Math.Max(0, Math.Min(100, value * 100));
        _updateBarLabel.Text = label + " " + (int)(value * 100) + "%";
    }

    private void HideBar()
    {
        if (_updateBar is not null) _updateBar.Visibility = Visibility.Collapsed;
        if (_updateBarLabel is not null) _updateBarLabel.Visibility = Visibility.Collapsed;
    }

    internal async Task CheckForUpdatesAsync()
    {
        if (_updateBusy || _updateStatus is null) return;
        SetUpdateBusy(true);
        _updateCancel = new CancellationTokenSource();
        _updateRelease = null; _updateStagedRoot = "";
        HideBar();
        if (_updateNotes is not null) _updateNotes.Visibility = Visibility.Collapsed;
        if (_updateRestartButton is not null) _updateRestartButton.Visibility = Visibility.Collapsed;
        _updateStatus.Text = "Checking GitHub...";
        try
        {
            var result = await UpdateClient.CheckAsync(UpdateCurrentVersion(), _updateCancel.Token);
            _updateStatus.Text = result.Message;
            if (result.Status == UpdateCheckStatus.Available && result.Release is { } release)
            {
                string problem = ReleaseUpdater.FolderProblem(UpdateAppFolder, release.ZipSize);
                if (problem.Length > 0) { _updateStatus.Text = "Version " + release.Version + " is available, but " + char.ToLowerInvariant(problem[0]) + problem[1..]; return; }
                _updateRelease = release;
                if (_updateNotes is not null && release.Notes.Length > 0) { _updateNotes.Text = release.Notes; _updateNotes.Visibility = Visibility.Visible; }
                _updateStatus.Text = "Version " + release.Version + (release.Prerelease ? " (pre-release)" : "") + " is available. Your logs and settings are not touched.";
                if (_updateDownloadButton is not null) _updateDownloadButton.Visibility = Visibility.Visible;
            }
        }
        finally { SetUpdateBusy(false); _updateCancel?.Dispose(); _updateCancel = null; }
    }

    private void DiscardUpdateFiles()
    {
        _updateStagedRoot = "";
        try { UpdateApplier.DeleteFolder(UpdateApplier.UpdateDir(UpdateAppFolder)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal async Task DownloadAndStageAsync()
    {
        if (_updateBusy || _updateRelease is not { } release || _updateStatus is null) return;
        SetUpdateBusy(true);
        _updateCancel = new CancellationTokenSource();
        var token = _updateCancel.Token;
        string dir = UpdateApplier.UpdateDir(UpdateAppFolder);
        try
        {
            _updateStatus.Text = "Downloading version " + release.Version + "...";
            ShowBar("Downloading", 0);
            string zip = await UpdateClient.DownloadAsync(release, dir, new Progress<double>(v => ShowBar("Downloading", v)), token);
            _updateStatus.Text = "Checksum verified. Preparing the update...";
            ShowBar("Preparing", 0);
            string root = await Task.Run(() => UpdateClient.Stage(release, zip, dir, new Progress<double>(v => Dispatcher.BeginInvoke(() => ShowBar("Preparing", v))), token), token);
            _updateStagedRoot = root;
            HideBar();
            _updateStatus.Text = "Version " + release.Version + " is ready. Restart Afterline to finish the update.";
            if (_updateRestartButton is not null) _updateRestartButton.Visibility = Visibility.Visible;
            SetUpdateBusy(false);
            if (ConfirmUpdateRestart(release)) ApplyUpdate();
        }
        catch (OperationCanceledException) { DiscardUpdateFiles(); HideBar(); _updateStatus.Text = "Cancelled. Nothing was changed."; }
        catch (UpdateException ex) { DiscardUpdateFiles(); HideBar(); _updateStatus.Text = ex.Message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.IO.InvalidDataException or HttpRequestException)
        { DiscardUpdateFiles(); HideBar(); _updateStatus.Text = "The update could not be prepared: " + ex.Message + " Nothing was changed."; }
        finally { SetUpdateBusy(false); _updateCancel?.Dispose(); _updateCancel = null; }
    }

    // Closes Afterline and lets the helper swap the files. Returns false when it cannot start.
    internal bool ApplyUpdate()
    {
        if (_updateStagedRoot.Length == 0 || _updateStatus is null || _leanClosing) return false;
        if (StudioRunningFrom(UpdateAppFolder)) { _updateStatus.Text = "Close Afterline Studio first, then press Restart and finish update."; return false; }
        if (!SaveDraft()) { _updateStatus.Text = "Some settings could not be saved. Fix that first."; return false; }
        try { UpdateApplier.MarkApplying(UpdateAppFolder); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _updateStatus.Text = "The update could not be started: " + ex.Message; return false; }
        if (!UpdateHelperLauncher(_updateStagedRoot)) { _updateStatus.Text = "The update could not be started. Nothing was changed."; return false; }
        _allowExit = true;
        Close();
        return true;
    }

    private static bool StudioRunningFrom(string appFolder)
    {
        string studio = Path.Combine(Path.GetFullPath(appFolder), "Studio") + Path.DirectorySeparatorChar;
        foreach (var process in Process.GetProcessesByName("Afterline Studio"))
        {
            using (process)
            {
                try { if (process.MainModule?.FileName.StartsWith(studio, StringComparison.OrdinalIgnoreCase) == true) return true; }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { return true; }
            }
        }
        return false;
    }
}
