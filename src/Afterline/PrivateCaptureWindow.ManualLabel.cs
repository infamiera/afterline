// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using System.Windows.Controls;
using Afterline.Services;

namespace Afterline;

internal sealed partial class PrivateCaptureWindow
{
    private Button? _manualLabelButton;
    private TextBlock? _manualLabelStatus;
    private Window? _manualLabelWindow;
    private void InitializeManualLabelSettings()
    {
        if (_leanSession?.PrivateProfile is null || LiveNav.Parent is not StackPanel nav) return;
        _manualLabelButton = new Button { Content = "Folder label", Height = ButtonHeight, Padding = ButtonPadding, IsEnabled = false, Margin = new Thickness(0,8,0,0) };
        _manualLabelStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0,4,0,0),
            Text = _leanSession.LabelWarning.Length != 0 ? _leanSession.LabelWarning : "Label: " + (_leanSession.LaunchManualLabel ?? "None") };
        _manualLabelButton.Click += (_,_) => OpenManualLabelSettings().Show();
        nav.Children.Add(_manualLabelButton);
        nav.Children.Add(_manualLabelStatus);
    }
    internal Window OpenManualLabelSettings()
    {
        if (_manualLabelWindow is not null) { _manualLabelWindow.Activate(); return _manualLabelWindow; }
        var profile = _leanSession?.PrivateProfile ?? throw new InvalidOperationException("A private profile is required.");
        var loaded = ManualLabelPreference.Load(profile);
        var window = new Window { Title = "Chat folder label", Owner = this, Width = 520, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (System.Windows.Media.Brush)FindResource("Bg"), Foreground = (System.Windows.Media.Brush)FindResource("Text") };
        var panel = new StackPanel { Margin = new Thickness(20), Background = window.Background };
        window.Content = panel;
        panel.Children.Add(new TextBlock { Text = "Optional manual label for new unknown-server sessions. This does not detect or confirm the game server. Save or Clear applies after you close and reopen Afterline. Existing logs stay in place.", TextWrapping = TextWrapping.Wrap });
        var input = new TextBox { Text = loaded.Value?.Label ?? "", Margin = new Thickness(0,12,0,10), Name = "LabelInput" };
        panel.Children.Add(input);
        var consent = new CheckBox { Name = "UpgradeConsent", Visibility = profile.StorageVersion == 1 ? Visibility.Visible : Visibility.Collapsed,
            Content = new TextBlock { Text = "Allow this profile to upgrade on the next launch. Older builds (.20 and earlier) will refuse the upgraded profile. Clearing the label later does not undo the upgrade.", TextWrapping = TextWrapping.Wrap } };
        panel.Children.Add(consent);
        var status = new TextBlock { Text = loaded.Warning, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,10,0,8), Name = "LabelStatus" };
        panel.Children.Add(status);
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(actions);
        var save = new Button { Content = "Save for next launch", Height = ButtonHeight, Padding = ButtonPadding, IsEnabled = loaded.Warning.Length == 0, Name = "SaveLabel" };
        var clear = new Button { Content = "Clear for next launch", Height = ButtonHeight, Padding = ButtonPadding, IsEnabled = loaded.Warning.Length == 0, Margin = new Thickness(8,0,0,0), Name = "ClearLabel" };
        var cancel = new Button { Content = "Close", Height = ButtonHeight, Padding = ButtonPadding, Margin = new Thickness(8,0,0,0) };
        actions.Children.Add(save); actions.Children.Add(clear); actions.Children.Add(cancel);
        void Save(string? value)
        {
            try
            {
                SaveManualLabelChoice(value, consent.IsChecked == true);
                status.Text = "Saved for next launch. Current capture and existing files keep their current labels.";
                input.Text = string.IsNullOrWhiteSpace(value) ? "" : value.Trim();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException)
            {
                status.Text = ex.Message;
                if (ManualLabelPreference.Load(profile).Warning.Length != 0) { save.IsEnabled = false; clear.IsEnabled = false; }
            }
        }
        save.Click += (_,_) => Save(input.Text);
        clear.Click += (_,_) => Save(null);
        cancel.Click += (_,_) => window.Close();
        window.Closed += (_,_) => _manualLabelWindow = null;
        _manualLabelWindow = window;
        return window;
    }
    internal void SaveManualLabelChoice(string? text, bool consent)
    {
        if (_leanClosing || (_leanSession?.LiveStarted != true && _leanStartup?.IsCompleted != true) || _leanSession?.PrivateProfile is not { } profile)
            throw new InvalidOperationException("Wait until startup settles before saving a label.");
        ManualLabelPreference.Save(profile, text, consent);
        if (_manualLabelStatus is not null)
            _manualLabelStatus.Text = "Label: " + (_leanSession.LaunchManualLabel ?? "None") + "\nNext: " + (ManualLabelPreference.Load(profile).Value?.Label ?? "None");
    }
    private void StopManualLabelSettings()
    {
        if (_manualLabelButton is not null) _manualLabelButton.IsEnabled = false;
        _manualLabelWindow?.Close();
    }
}
