// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Afterline.Services;

namespace Afterline;

// Screenshots: a global hotkey saves the FiveM game window to the screenshot folder. This is separate from chat capture:
// it only registers one Windows hotkey and calls the existing game-window screenshot service, nothing else.
internal sealed partial class PrivateCaptureWindow
{
    private const int ScreenshotHotkeyId = 0x4146;
    private const uint ModNoRepeat = 0x4000;
    private bool _shotEnabled, _shotRegistered, _shotSaveBlocked, _shotBusy;
    private string _shotHotkey = ScreenshotPreference.DefaultHotkey, _shotFormat = "PNG";
    private CheckBox? _settingsShotEnabled;
    private TextBox? _settingsShotHotkey;
    private ComboBox? _settingsShotFormat;
    internal CheckBox? SettingsScreenshotEnabledCheck => _settingsShotEnabled;
    internal ComboBox? SettingsScreenshotFormatBox => _settingsShotFormat;
    internal bool ScreenshotsEnabled => _shotEnabled;
    internal bool ScreenshotHotkeyRegistered => _shotRegistered;
    internal string ScreenshotHotkeyText => _shotHotkey;
    internal string ScreenshotFormatText => _shotFormat;
    internal IHotkeyRegistrar HotkeyRegistrar = new WindowsHotkeyRegistrar();
    // The capture itself; replaced in tests. Runs off the screen thread.
    internal Func<string, string, GameWindowCaptureService.CaptureResult> ScreenshotCapture = (folder, format) => GameWindowCaptureService.CaptureForegroundGameWindow(folder, format, 95);

    private IntPtr WindowHandle => new WindowInteropHelper(this).Handle;

    private void InitializeScreenshots()
    {
        if (_leanSession.PrivateProfile is { } profile)
        {
            var saved = ScreenshotPreference.Load(profile, out string warning);
            if (warning.Length != 0) { _shotSaveBlocked = true; ShowNotice(warning); }
            if (saved is not null)
            {
                _shotEnabled = saved.Enabled; _shotFormat = saved.Format;
                if (TryParseHotkey(saved.Hotkey, out _, out _)) _shotHotkey = saved.Hotkey;
                else
                {
                    // A hotkey saved by an older build that is no longer allowed (for example Ctrl+Shift+F12) goes back to the default.
                    ShowNotice("The screenshot hotkey " + saved.Hotkey + " is no longer allowed. It was reset to " + ScreenshotPreference.DefaultHotkey + ".");
                    if (!_shotSaveBlocked) { try { ScreenshotPreference.Save(profile, _shotEnabled, _shotHotkey, _shotFormat); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { } }
                }
            }
        }
        SourceInitialized += (_, _) => HwndSource.FromHwnd(WindowHandle)?.AddHook(ScreenshotMessageHook);
        Loaded += (_, _) => { if (_shotEnabled) ApplyScreenshotHotkey(); };
        Closed += (_, _) => ReleaseScreenshotHotkey();
    }

    // T and F1-F12 are never allowed (even with Ctrl, Alt or Shift): servers use them for their own features. A key on its own is allowed
    // (for example NumPad1), but letters need Ctrl, Alt or Shift. Returns the message to show when the keys break a rule, otherwise null.
    internal static string? HotkeyRuleProblem(string? text)
    {
        if (!TryParseKeys(text, out Key key, out ModifierKeys keys)) return null;
        if (key == Key.T || key is >= Key.F1 and <= Key.F12) return "T and F1-F12 can't be used for this hotkey. Servers use them for their own features.";
        if (keys == ModifierKeys.None && key is >= Key.A and <= Key.Z) return "Letters need Ctrl, Alt or Shift as well, for example Ctrl+W.";
        return null;
    }

    internal static bool TryParseHotkey(string? text, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0; virtualKey = 0;
        if (!TryParseKeys(text, out Key key, out ModifierKeys keys) || HotkeyRuleProblem(text) is not null) return false;
        if ((keys & ModifierKeys.Alt) != 0) modifiers |= 0x0001;
        if ((keys & ModifierKeys.Control) != 0) modifiers |= 0x0002;
        if ((keys & ModifierKeys.Shift) != 0) modifiers |= 0x0004;
        virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        return virtualKey != 0;
    }

    private bool SaveScreenshotPrefs()
    {
        if (_shotSaveBlocked || _leanSession.PrivateProfile is not { } profile) return true;
        try { ScreenshotPreference.Save(profile, _shotEnabled, _shotHotkey, _shotFormat); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { SettingNotice("shotEnabled", "Could not save the screenshot settings. " + ex.Message); return false; }
    }

    // Registers the hotkey only while screenshots are on; a key that is already taken shows a notice and nothing is saved as on.
    private bool ApplyScreenshotHotkey()
    {
        ReleaseScreenshotHotkey();
        if (!_shotEnabled || !TryParseHotkey(_shotHotkey, out uint modifiers, out uint virtualKey)) return true;
        IntPtr handle = WindowHandle;
        if (HotkeyRegistrar.Register(handle, ScreenshotHotkeyId, modifiers | ModNoRepeat, virtualKey) || HotkeyRegistrar.Register(handle, ScreenshotHotkeyId, modifiers, virtualKey))
        { _shotRegistered = true; return true; }
        SettingNotice("shotHotkey", "In use by another program.");
        return false;
    }

    private void ReleaseScreenshotHotkey()
    {
        if (!_shotRegistered) return;
        HotkeyRegistrar.Unregister(WindowHandle, ScreenshotHotkeyId);
        _shotRegistered = false;
    }

    private void SetScreenshotsEnabled(bool on)
    {
        _shotEnabled = on;
        if (on && !ApplyScreenshotHotkey()) { _shotEnabled = false; Revert(_settingsShotEnabled, false); return; }
        if (!on) ReleaseScreenshotHotkey();
        if (!SaveScreenshotPrefs()) { _shotEnabled = !on; ApplyScreenshotHotkey(); Revert(_settingsShotEnabled, !on); }
    }

    private void SetScreenshotFormat(string format)
    {
        string previous = _shotFormat;
        _shotFormat = format;
        if (!SaveScreenshotPrefs()) { _shotFormat = previous; if (_settingsShotFormat is not null) { _syncingToggles = true; _settingsShotFormat.SelectedItem = previous; _syncingToggles = false; } }
    }

    internal bool TrySetScreenshotHotkey(string keys, out string? problem)
    {
        problem = null;
        if (!TryParseHotkey(keys, out _, out _)) { problem = HotkeyRuleProblem(keys) ?? "That key can't be used as a hotkey."; return false; }
        if (KeybindNames.FirstOrDefault(name => string.Equals(KeybindValue(name), keys, StringComparison.OrdinalIgnoreCase)) is { } clash) { problem = $"{keys} is already used by {clash}."; return false; }
        string previous = _shotHotkey;
        _shotHotkey = keys;
        if (_shotEnabled && !ApplyScreenshotHotkey()) { _shotHotkey = previous; ApplyScreenshotHotkey(); problem = "That hotkey is already used by another program."; return false; }
        if (!SaveScreenshotPrefs()) { _shotHotkey = previous; if (_shotEnabled) ApplyScreenshotHotkey(); problem = "That hotkey could not be saved."; return false; }
        return true;
    }

    private IntPtr ScreenshotMessageHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmHotkey = 0x0312;
        if (message == WmHotkey && wParam.ToInt32() == ScreenshotHotkeyId) { handled = true; OnScreenshotHotkey(); }
        return IntPtr.Zero;
    }

    // The hotkey was pressed: save the game window to the screenshot folder off the screen thread; one at a time.
    internal async void OnScreenshotHotkey()
    {
        if (_leanClosing || !_shotEnabled || _shotBusy) return;
        _shotBusy = true;
        try
        {
            string folder = _settings.ScreenshotFolder, format = _shotFormat;
            var result = await Task.Run(() => ScreenshotCapture(folder, format));
            ShowNotice($"Saved {System.IO.Path.GetFileName(result.FilePath)} ({result.PixelWidth:N0} × {result.PixelHeight:N0})");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or ArgumentException)
        { ShowNotice("Screenshot not saved. " + ex.Message); }
        finally { _shotBusy = false; }
    }

    private TextBox BuildScreenshotHotkeyField()
    {
        var field = new TextBox { Text = _shotHotkey, IsReadOnly = true, Height = SettingControlHeight, Width = 180, Padding = new Thickness(10, 0, 10, 0), TextAlignment = TextAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, ToolTip = "Click, then press the hotkey. Digits and numpad keys work on their own; letters need Ctrl, Alt or Shift; T and F1-F12 cannot be used at all. Delete or Backspace restores the default." };
        string previous = field.Text;
        field.PreviewMouseLeftButtonDown += (_, e) => { e.Handled = true; previous = _shotHotkey; _capturingKeybind = true; field.Text = "Press keys…"; field.Focus(); };
        field.PreviewKeyDown += (_, e) =>
        {
            if (!_capturingKeybind) return;
            Key pressed = e.Key == Key.System ? e.SystemKey : e.Key;
            e.Handled = true;
            if (pressed is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;
            _capturingKeybind = false;
            if (pressed == Key.Escape) { field.Text = previous; return; }
            string keys = pressed is Key.Delete or Key.Back ? ScreenshotPreference.DefaultHotkey : FormatKeys(pressed, Keyboard.Modifiers);
            if (TrySetScreenshotHotkey(keys, out string? problem)) { field.Text = keys; SetRowMessage("shotHotkey", ""); }
            else { field.Text = previous; SettingNotice("shotHotkey", problem ?? "That hotkey could not be used.", HotkeyRuleProblem(keys) is null ? RowNoticeKind.Warning : RowNoticeKind.Error); }
        };
        field.LostKeyboardFocus += (_, _) => { if (_capturingKeybind) { _capturingKeybind = false; field.Text = _shotHotkey; } };
        _settingsShotHotkey = field;
        return field;
    }

    private ComboBox BuildScreenshotFormatBox()
    {
        var box = new ComboBox { Width = 120, Height = SettingControlHeight };
        box.Items.Add("PNG"); box.Items.Add("JPEG");
        box.SelectedItem = _shotFormat;
        box.SelectionChanged += (_, _) => { if (!_syncingToggles && box.SelectedItem is string format && format != _shotFormat) SetScreenshotFormat(format); };
        _settingsShotFormat = box;
        return box;
    }
}
