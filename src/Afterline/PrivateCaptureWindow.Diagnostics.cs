// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using Afterline.Services;

namespace Afterline;

// Settings > About > Copy diagnostics: a short text for bug reports. It never contains chat lines; paths under the user's profile are shortened.
internal sealed partial class PrivateCaptureWindow
{
    private const int DiagnosticErrorCount = 15;
    private const int DiagnosticErrorLength = 240;

    internal string BuildDiagnosticsText()
    {
        string version = typeof(PrivateCaptureWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "Unknown";
        var text = new StringBuilder();
        text.AppendLine("Afterline diagnostics (no chat content)");
        text.AppendLine("Version: " + version);
        text.AppendLine("System: " + RuntimeInformation.OSDescription + ", " + RuntimeInformation.ProcessArchitecture + ", " + RuntimeInformation.FrameworkDescription);
        text.AppendLine("Time (UTC): " + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss"));
        try
        {
            var snapshot = _leanSession.Snapshot();
            (string state, _) = DescribeConnection(snapshot.State, _leanSession.LiveStarted, _leanClosing);
            text.AppendLine("Capture: " + (CaptureWaitingForStart ? "Capture off" : state));
            var health = snapshot.Storage;
            text.AppendLine("Storage: " + health.Capture + " " + health.Summary);
            foreach (var notice in health.Notices) text.AppendLine("  Notice: " + Shorten(notice.Message));
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException) { text.AppendLine("Capture: unavailable"); }
        text.AppendLine("Logs folder: " + Shorten(_settings.ArchiveRoot) + (Directory.Exists(_settings.ArchiveRoot) ? "" : " (not found)"));
        text.AppendLine("Screenshot hotkey: " + (_shotEnabled ? _shotHotkey : "off"));
        text.AppendLine();
        text.AppendLine("Recent errors:");
        IReadOnlyList<string> errors;
        try { errors = DiagnosticLogger.ReadRecentErrors(DiagnosticErrorCount); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errors = Array.Empty<string>(); }
        if (errors.Count == 0) text.AppendLine("  none");
        foreach (string error in errors) text.AppendLine("  " + Shorten(error));
        return text.ToString();
    }

    // One line, cut to a sensible length, with the Windows profile folder replaced.
    private static string Shorten(string value)
    {
        string line = value.Replace("\r", " ").Replace("\n", " ");
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (profile.Length > 0) line = line.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        return line.Length <= DiagnosticErrorLength ? line : line[..DiagnosticErrorLength] + "…";
    }

    internal void CopyDiagnostics()
    {
        try { Clipboard.SetText(BuildDiagnosticsText()); ShowNotice("Diagnostics copied. Paste them into a bug report."); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { ShowNotice("Could not copy to the clipboard."); }
    }
}
