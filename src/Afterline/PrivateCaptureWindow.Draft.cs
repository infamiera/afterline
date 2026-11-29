// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Afterline;

// Settings that only apply after a restart (Logs folder, Start minimized, Capture automatically) are staged here instead of saved
// at once. Everything else still saves the moment it changes. The draft is saved or dropped as a whole:
// - Save writes each staged setting to its own small file, in order; one that fails stays staged and the rest are kept.
// - Leaving the Settings page or a settings tab, closing the window, or choosing Exit in the tray asks Save / Discard / Cancel.
// - A footer offers Restart (save, close capture cleanly, start the same program again) or Not now.
internal sealed partial class PrivateCaptureWindow
{
    internal enum UnsavedChoice { Save, Discard, Cancel }
    private sealed record DraftItem(Func<bool> Commit, Action Revert);

    private readonly Dictionary<string, DraftItem> _draft = new();
    private bool _restartNeeded, _footerDismissed, _restartRequested;
    private DateTime _restartArmedUtc;
    // If capture could not be closed after Restart was pressed, a much later manual close must not suddenly relaunch the program.
    private static readonly TimeSpan RestartWindow = TimeSpan.FromSeconds(90);
    private Border? _footer;
    private TextBlock? _footerText;

    internal bool HasDraft => _draft.Count > 0;
    internal bool RestartNeeded => _restartNeeded;
    internal bool FooterVisible => _footer is { Visibility: Visibility.Visible };
    internal string FooterMessage => _footerText?.Text ?? "";
    // Replaced in tests. Shows the Save / Discard / Cancel question.
    internal Func<UnsavedChoice> ConfirmUnsaved = () => UnsavedChoice.Cancel;
    // Replaced in tests. Starts the same program again, which waits for this process to finish before it opens the profile.
    internal Func<bool> RestartLauncher = () =>
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return false;
        try { Process.Start(new ProcessStartInfo(exe, "--wait-for-pid " + Environment.ProcessId) { UseShellExecute = false }); return true; }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    };

    private void InitializeDraft()
    {
        ConfirmUnsaved = ShowUnsavedDialog;
        Closed += (_, _) => { if (_restartRequested && DateTime.UtcNow - _restartArmedUtc < RestartWindow) RestartLauncher(); };
    }

    // Stages (or unstages, when the value is back to what is saved) one restart-needed setting.
    private void Stage(string key, bool differs, Func<bool> commit, Action revert)
    {
        if (differs) _draft[key] = new DraftItem(commit, revert); else _draft.Remove(key);
        _footerDismissed = false;
        RefreshFooter();
    }

    internal bool SaveDraft()
    {
        bool allSaved = true, savedAny = false;
        foreach (var (key, item) in _draft.ToList())
        {
            bool ok;
            try { ok = item.Commit(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { SettingNotice(key, "Could not save. " + ex.Message); ok = false; }
            if (ok) { _draft.Remove(key); savedAny = true; } else allSaved = false;
        }
        if (savedAny) { _restartNeeded = true; _footerDismissed = false; }
        RefreshFooter();
        return allSaved;
    }

    internal void DiscardDraft()
    {
        foreach (var item in _draft.Values.ToList()) item.Revert();
        _draft.Clear();
        RefreshFooter();
    }

    // True when it is fine to go on (nothing staged, saved, or discarded); false when the user cancelled or a save failed.
    private bool ConfirmLeaveSettings()
    {
        if (_draft.Count == 0) return true;
        switch (ConfirmUnsaved())
        {
            case UnsavedChoice.Save: return SaveDraft();
            case UnsavedChoice.Discard: DiscardDraft(); return true;
            default: return false;
        }
    }

    // Save, then close capture the normal way; the same program is started once this window has really closed.
    internal void RestartNow()
    {
        if (_leanClosing || !SaveDraft()) return;
        _restartRequested = true;
        _restartArmedUtc = DateTime.UtcNow;
        _allowExit = true;
        Close();
    }

    internal void DismissFooter() { _footerDismissed = true; RefreshFooter(); }

    private void RefreshFooter()
    {
        if (_footer is null || _footerText is null) return;
        bool show = (_draft.Count > 0 || _restartNeeded) && !_footerDismissed;
        _footerText.Text = _draft.Count > 0 ? "Changes apply after a restart." : "Saved. Restart to apply the changes.";
        _footer.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private Border BuildRestartFooter()
    {
        _footerText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("Text"), TextWrapping = TextWrapping.Wrap };
        var restart = SettingButton("Restart", RestartNow);
        var later = SettingButton("Not now", DismissFooter);
        later.Margin = new Thickness(10, 0, 0, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 0, 0, 0) };
        buttons.Children.Add(restart); buttons.Children.Add(later);
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons); row.Children.Add(_footerText);
        _footer = new Border
        {
            Child = row, Visibility = Visibility.Collapsed, Padding = new Thickness(16, 10, 16, 10), Margin = new Thickness(0, 8, 0, 0),
            Background = (Brush)FindResource("Raised"), BorderBrush = (Brush)FindResource("Accent"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8)
        };
        return _footer;
    }

    private UnsavedChoice ShowUnsavedDialog()
    {
        var choice = UnsavedChoice.Cancel;
        var dialog = new Window
        {
            Title = "Unsaved settings", Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStyle = WindowStyle.None,
            ShowInTaskbar = false, Background = (Brush)FindResource("Panel"), BorderBrush = (Brush)FindResource("Border"), BorderThickness = new Thickness(1),
            WindowStartupLocation = IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
        };
        if (IsVisible) dialog.Owner = this;
        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = "Unsaved settings", Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(new TextBlock { Text = "You changed settings that apply after a restart. Save them, discard them, or stay here.", Foreground = (Brush)FindResource("Text"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18) });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        Button Make(string text, UnsavedChoice value, bool isDefault = false, bool isCancel = false)
        {
            var b = SettingButton(text, () => { choice = value; dialog.Close(); });
            b.IsDefault = isDefault; b.IsCancel = isCancel; b.Margin = new Thickness(10, 0, 0, 0);
            return b;
        }
        buttons.Children.Add(Make("Save", UnsavedChoice.Save, isDefault: true));
        buttons.Children.Add(Make("Discard", UnsavedChoice.Discard));
        buttons.Children.Add(Make("Cancel", UnsavedChoice.Cancel, isCancel: true));
        panel.Children.Add(buttons);
        dialog.Content = panel;
        dialog.ShowDialog();
        return choice;
    }
}
