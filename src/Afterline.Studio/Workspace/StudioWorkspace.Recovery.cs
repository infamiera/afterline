// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Afterline.Studio;

// File > Recover project files...: lists leftover project files from an interrupted or conflicted save in the open project's folder and
// the projects folder, checks them read-only, and lets the user save a copy under a new name, open that copy or show it in the folder.
// Nothing is deleted, replaced or promoted automatically.
public partial class StudioWorkspace
{
    // Replaced in tests. Receives the suggested file name and returns the chosen new project path, or null when cancelled.
    internal Func<string, string?> RecoverySavePickerV1 = suggested =>
    {
        var dialog = new SaveFileDialog { Title = "Save a copy", Filter = "Afterline Editor Project (*.afterlineproj)|*.afterlineproj", DefaultExt = ".afterlineproj", AddExtension = true, OverwritePrompt = false, FileName = suggested };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    };

    private string?[] RecoveryFoldersV1()
    {
        string? current = _editorProjectPathV067;
        return new[] { current is null ? null : Path.GetDirectoryName(current), GetEditorProjectsFolderV070(createDirectory: false) };
    }

    internal IReadOnlyList<Leftover> ScanLeftoversV1() => StudioRecovery.Scan(RecoveryFoldersV1());

    // The scan checks each leftover file in memory, so it runs off the window thread and a large file cannot freeze Studio.
    private async void ShowRecoveryV1()
    {
        string?[] folders = RecoveryFoldersV1();
        IReadOnlyList<Leftover> items = await Task.Run(() => StudioRecovery.Scan(folders));
        BuildRecoveryWindowV1(items).ShowDialog();
    }

    internal Window BuildRecoveryWindowV1(IReadOnlyList<Leftover> items)
    {
        var window = new Window
        {
            Title = "Afterline Studio", Width = 640, MaxHeight = 560, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            WindowStartupLocation = IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
        };
        if (IsVisible) window.Owner = this; else WindowPlacement.Apply(window);
        window.SetResourceReference(Control.BackgroundProperty, "Bg");
        window.SetResourceReference(Control.ForegroundProperty, "Text");
        var root = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
        root.Children.Add(new TextBlock { Text = "Recover project files", FontSize = 18, FontWeight = FontWeights.SemiBold });
        var intro = new TextBlock { Text = items.Count == 0 ? "No leftover project files found." : "Nothing is deleted or replaced. Save a copy to keep one.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 14) };
        intro.SetResourceReference(TextBlock.ForegroundProperty, "MutedText");
        root.Children.Add(intro);
        var list = new StackPanel();
        foreach (Leftover item in items)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = Path.GetFileName(item.Path), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = item.Path });
            var info = new TextBlock { Text = $"{item.Kind}  ·  {item.Bytes / 1048576.0:0.#} MB  ·  {item.ModifiedUtc.ToLocalTime():g}  ·  {item.Detail}", FontSize = 11 };
            info.SetResourceReference(TextBlock.ForegroundProperty, item.Valid ? "MutedText" : "Warning");
            text.Children.Add(info);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0) };
            Button Make(string label, Action act, bool enabled = true)
            {
                var button = new Button { Content = label, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(6, 0, 0, 0), IsEnabled = enabled, Height = OptionsBarHeightV3 };
                button.Click += (_, _) => act();
                return button;
            }
            buttons.Children.Add(Make("Save a copy as…", () => SaveLeftoverCopyV1(item, openAfter: false)));
            buttons.Children.Add(Make("Open copy", () => SaveLeftoverCopyV1(item, openAfter: true), item.Valid));
            buttons.Children.Add(Make("Show in folder", () => ShowInFolderV1(item.Path)));
            Grid.SetColumn(buttons, 1);
            row.Children.Add(text); row.Children.Add(buttons);
            list.Children.Add(row);
        }
        root.Children.Add(new ScrollViewer { Content = list, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var close = new Button { Content = "Close", Padding = new Thickness(14, 7, 14, 7), MinWidth = 88, IsCancel = true, IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        close.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
        close.Click += (_, _) => window.Close();
        root.Children.Add(close);
        window.Content = root;
        return window;
    }

    // Copies the leftover byte for byte to a new name chosen by the user; the leftover stays. Optionally opens the copy.
    internal async void SaveLeftoverCopyV1(Leftover item, bool openAfter)
    {
        string suggested = Path.GetFileName(item.Path);
        int cut = suggested.IndexOf(".afterlineproj", StringComparison.OrdinalIgnoreCase);
        suggested = (cut > 0 ? suggested[..cut] : "Recovered") + " (recovered).afterlineproj";
        string? target = RecoverySavePickerV1(suggested);
        if (target is null) return;
        try
        {
            StudioRecovery.SaveCopy(item.Path, target);
            SetEditorStatus($"Saved a copy · {Path.GetFileName(target)}.");
            if (openAfter) await OpenProjectPathV1(target);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            StudioDialog.Show(this, ex.Message, "Could not save the copy", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // Same steps as File > Open Project for a path that is already known, including the question about unsaved work.
    internal async Task OpenProjectPathV1(string path)
    {
        if (HasEditorProjectContentV067())
        {
            var warning = new NewProjectWarningWindowV067(this, "Load another project?");
            if (warning.ShowDialog() != true || warning.Choice == NewProjectChoiceV067.Cancel) return;
            if (warning.Choice == NewProjectChoiceV067.Save && !await SaveCurrentEditorProjectV067()) return;
        }
        try
        {
            LoadEditorProjectFromPathV067(path);
            _editorProjectPathV067 = path;
            UpdateProjectLabelV067();
            SetEditorStatus($"Loaded project · {Path.GetFileName(path)}.");
            MarkEditorProjectLoadedV073(recoveredAutosave: false);
        }
        catch (Exception ex)
        {
            DiagnosticLogger.Error("Unable to load Afterline Editor project.", ex);
            StudioDialog.Show(this, "Afterline could not load this project.\n\n" + ex.Message, "Unable to load project", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static void ShowInFolderV1(string path)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }
}
