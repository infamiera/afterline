// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using System.Windows.Controls;
using Afterline.Services;
using Forms = System.Windows.Forms;

namespace Afterline;

// Startup and tray: Start with Windows, Start minimized and Minimize to tray. Window shell only: none of this reads, writes,
// starts or stops capture, and the capture timers keep running while the window is hidden.
internal interface ITrayIcon : IDisposable
{
    void Show();
    void Hide();
    event Action? Open;
    event Action? Exit;
}

internal sealed class WinFormsTrayIcon : ITrayIcon
{
    private readonly Forms.NotifyIcon _icon = new();
    private readonly Forms.ContextMenuStrip _menu = new();
    public event Action? Open;
    public event Action? Exit;

    public WinFormsTrayIcon()
    {
        try
        {
            var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/AfterlineTray.ico", UriKind.Absolute));
            if (resource is not null) _icon.Icon = new System.Drawing.Icon(resource.Stream);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UriFormatException) { _icon.Icon = System.Drawing.SystemIcons.Application; }
        _icon.Text = "Afterline";
        _menu.Items.Add("Open Afterline", null, (_, _) => Open?.Invoke());
        _menu.Items.Add("Exit", null, (_, _) => Exit?.Invoke());
        _icon.ContextMenuStrip = _menu;
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Open?.Invoke(); };
    }

    public void Show() => _icon.Visible = true;
    public void Hide() => _icon.Visible = false;
    public void Dispose() { _icon.Visible = false; _icon.Dispose(); _menu.Dispose(); }
}

internal sealed partial class PrivateCaptureWindow
{
    private bool _startMinimized, _minimizeToTray, _startupSaveBlocked, _allowExit;
    private ITrayIcon? _tray;
    private CheckBox? _settingsStartWithWindows, _settingsStartMinimized, _settingsMinimizeToTray;
    internal CheckBox? SettingsStartWithWindowsCheck => _settingsStartWithWindows;
    internal CheckBox? SettingsStartMinimizedCheck => _settingsStartMinimized;
    internal CheckBox? SettingsMinimizeToTrayCheck => _settingsMinimizeToTray;
    internal bool StartMinimizedSetting => _startMinimized;
    internal bool MinimizeToTraySetting => _minimizeToTray;
    internal Func<ITrayIcon> TrayFactory = () => new WinFormsTrayIcon();
    internal IStartupRegistry StartupRegistry = new RunKeyRegistry();
    internal Action? TrayExit;
    internal string StartupExePath = Environment.ProcessPath ?? string.Empty;
    internal Func<string, bool> StartupFileExists = File.Exists;

    private void InitializeStartup()
    {
        if (_leanSession.PrivateProfile is { } profile)
        {
            var saved = StartupPreference.Load(profile, out string warning);
            if (warning.Length != 0) { _startupSaveBlocked = true; ShowNotice(warning); }
            _startMinimized = saved?.StartMinimized ?? false;
            _minimizeToTray = saved?.MinimizeToTray ?? false;
        }
        StateChanged += (_, _) => { if (_minimizeToTray && WindowState == WindowState.Minimized && !_leanClosing) HideToTray(); };
        Loaded += (_, _) => { ApplyStartMinimized(); if (!WindowPlacement.Active) { RepointStartupEntry(); QueueWhatsNew(); } };
        Closed += (_, _) => { _tray?.Dispose(); _tray = null; };
        // Windows signing out or shutting down must never be held up by a window that hides on close.
        if (Application.Current is { } app) app.SessionEnding += (_, _) => _allowExit = true;
    }

    // With Minimize to tray on, the close button sends the window to the tray like minimizing does; Exit in the tray menu closes it for real.
    private bool TryHideOnClose(System.ComponentModel.CancelEventArgs e)
    {
        if (!_minimizeToTray || _allowExit || _leanClosing) return false;
        e.Cancel = true;
        HideToTray();
        return true;
    }

    // Start with Windows stores the exe's path. If that copy was moved or renamed, point the entry at this copy so startup keeps working.
    internal bool RepointStartupEntry()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(StartupExePath) || !StartupCommand.PointsToMissingCopy(StartupRegistry.Get(), StartupExePath, StartupFileExists)) return false;
            StartupRegistry.Set(StartupCommand.For(StartupExePath));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { return false; }
    }

    // Called when the window has loaded: start minimized if asked (to the tray when that is on).
    internal void ApplyStartMinimized()
    {
        if (_startMinimized && !_leanClosing) WindowState = WindowState.Minimized;
    }

    private void HideToTray()
    {
        if (_tray is null)
        {
            _tray = TrayFactory();
            _tray.Open += RestoreFromTray;
            _tray.Exit += () => { if (!_allowExit && !ConfirmLeaveSettings()) return; if (TrayExit is not null) TrayExit(); else { _allowExit = true; Close(); } };
        }
        _tray.Show();
        Hide();
    }

    // A second launch asks this copy to show itself instead of opening a second one.
    internal void ShowFromSecondLaunch()
    {
        if (_leanClosing) return;
        RestoreFromTray();
        Topmost = true;
        Topmost = false;
        Activate();
    }

    internal void RestoreFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
        _tray?.Hide();
    }

    private bool SaveStartupPrefs()
    {
        if (_startupSaveBlocked || _leanSession.PrivateProfile is not { } profile) return true;
        try { StartupPreference.Save(profile, _startMinimized, _minimizeToTray); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { SettingNotice("startWithWindows", "Could not save the startup settings. " + ex.Message); return false; }
    }

    // Applies at the next start, so it is staged and saved with the other restart-needed settings.
    private void SetStartMinimized(bool on)
        => Stage("startMinimized", on != _startMinimized, () =>
        {
            bool previous = _startMinimized;
            _startMinimized = on;
            if (SaveStartupPrefs()) return true;
            _startMinimized = previous; return false;
        }, () => Revert(_settingsStartMinimized, _startMinimized));

    private void SetMinimizeToTray(bool on)
    {
        bool previous = _minimizeToTray;
        _minimizeToTray = on;
        if (!SaveStartupPrefs()) { _minimizeToTray = previous; Revert(_settingsMinimizeToTray, previous); }
    }

    // Writes or removes the one Run-key entry, only when the user changes the setting. A failure shows a notice and puts the box back.
    private void SetStartWithWindows(bool on)
    {
        try
        {
            if (on)
            {
                if (string.IsNullOrWhiteSpace(StartupExePath)) throw new IOException("The program path is not known.");
                StartupRegistry.Set(StartupCommand.For(StartupExePath));
            }
            else StartupRegistry.Remove();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or InvalidOperationException)
        {
            SettingNotice("startWithWindows", "Could not change Start with Windows. " + ex.Message);
            Revert(_settingsStartWithWindows, !on);
        }
    }

    private bool StartWithWindowsEnabled()
    {
        try { return StartupCommand.Matches(StartupRegistry.Get(), StartupExePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    private void Revert(CheckBox? box, bool value)
    {
        if (box is null) return;
        _syncingToggles = true;
        try { box.IsChecked = value; }
        finally { _syncingToggles = false; }
    }
}
