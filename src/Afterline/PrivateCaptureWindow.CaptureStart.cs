// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using System.Windows.Controls;
using Afterline.Services;

namespace Afterline;

// "Capture automatically": whether capture starts by itself when Afterline starts. The value is read once while the window is
// built and used for this run only; the Settings switch only saves the file for the next launch, so nothing here can restart
// or recreate capture. When it is off, a Start capture button calls the same single start path as the automatic start.
internal sealed partial class PrivateCaptureWindow
{
    private bool _captureAtLaunch = true, _captureAutoSaved = true, _captureAutoBlocked;
    private CheckBox? _settingsCaptureAuto;
    private Button? _startCaptureButton;
    internal CheckBox? SettingsCaptureAutoCheck => _settingsCaptureAuto;
    internal Button? StartCaptureButton => _startCaptureButton;
    internal bool CaptureAutoAtLaunch => _captureAtLaunch;
    internal bool CaptureAutoSaved => _captureAutoSaved;
    internal void ClickStartCapture() => StartCaptureClicked();
    private Button? _recheckButton;
    private bool _rechecking;
    internal Button? RecheckButton => _recheckButton;
    internal bool CanRecheck => _leanSession.LiveStarted && !_leanClosing && !_rechecking;

    // "Recheck connection": the user asks the capture to look for FiveM again and reconnect to its chat (the same reconnect the
    // older app offered). Only while capture is running, one at a time; it never starts capture and changes no setting.
    private Button BuildRecheckButton()
    {
        var button = new Button { Content = "Recheck now", Height = ButtonHeight, Padding = ButtonPadding, IsEnabled = false };
        button.Click += async (_, _) => await RecheckConnectionAsync();
        _recheckButton = button;
        return button;
    }

    private void RefreshRecheck() { if (_recheckButton is not null) _recheckButton.IsEnabled = CanRecheck; }

    internal async Task RecheckConnectionAsync()
    {
        if (!CanRecheck) return;
        _rechecking = true; RefreshRecheck(); SettingNotice("recheck", "Checking...", RowNoticeKind.Info);
        try
        {
            int added = await _leanSession.Capture.RefreshConnectionAsync();
            if (!_leanClosing) SettingNotice("recheck", added == 0 ? "Up to date." : $"{added:N0} new message{(added == 1 ? "" : "s")} added.", RowNoticeKind.Success);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!_leanClosing) SettingNotice("recheck", "Check failed: " + (ex.InnerException?.Message ?? ex.Message)); }
        finally { _rechecking = false; RefreshRecheck(); }
    }

    private Button BuildStartCaptureButton()
    {
        var button = new Button { Content = "Start capture", Height = ButtonHeight, Padding = ButtonPadding, Margin = new Thickness(0, 2, 0, 8), HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
        button.Click += (_, _) => StartCaptureClicked();
        _startCaptureButton = button;
        return button;
    }

    private void InitializeCaptureStart()
    {
        if (_leanSession.PrivateProfile is not { } profile) return;
        var saved = CaptureAutoPreference.Load(profile, out string warning);
        if (warning.Length != 0) { _captureAutoBlocked = true; ShowNotice(warning); }
        _captureAtLaunch = _captureAutoSaved = saved?.Enabled ?? true;
        RefreshStartCapture();
    }

    private bool CaptureWaitingForStart => !_captureAtLaunch && _leanStartup is null && !_leanClosing;

    // Shown only while capture was switched off for this launch and has not been started yet.
    private void RefreshStartCapture()
    {
        RefreshRecheck();
        if (_startCaptureButton is not null) _startCaptureButton.Visibility = CaptureWaitingForStart ? Visibility.Visible : Visibility.Collapsed;
        if (CaptureWaitingForStart) _status.Text = "Capture is off. Press Start capture to begin.";
    }

    private void StartCaptureClicked()
    {
        if (!CaptureWaitingForStart) return;
        _startCaptureButton!.Visibility = Visibility.Collapsed;
        _status.Text = "Starting capture...";
        _ = BeginCaptureAsync();
    }

    // The one start path: the automatic start on load and the button both end here; the guard makes a second call do nothing.
    private async Task BeginCaptureAsync()
    {
        if (_leanStartup is not null || _leanClosing) return;
        var session = _leanSession;
        _leanStartup = session.StartAsync();
        try { await _leanStartup; if (_manualLabelStatus is not null) _manualLabelStatus.Text = session.LabelWarning.Length > 0 ? session.LabelWarning : "Label: " + (session.LaunchManualLabel ?? "None"); }
        catch (OperationCanceledException) when (_leanClosing) { }
        catch (Exception ex) { _status.Text = "Startup paused: " + ex.Message; }
        Tick();
    }

    // Saves the choice for the next launch only.
    private bool SetCaptureAuto(bool value)
    {
        if (_captureAutoBlocked || _leanSession.PrivateProfile is not { } profile) { _captureAutoSaved = value; return true; }
        try { CaptureAutoPreference.Save(profile, value); _captureAutoSaved = value; return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { SettingNotice("captureAuto", "Could not save the capture setting. " + ex.Message); return false; }
    }
}
