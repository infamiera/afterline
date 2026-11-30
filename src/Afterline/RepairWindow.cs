// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Afterline.Services;

namespace Afterline;

// Shown instead of an error box when the saved profile folder is gone or its data looks damaged. Nothing happens without a click,
// and nothing is deleted or overwritten.
internal sealed class RepairWindow : Window
{
    private readonly string _locator, _appFolder;
    private readonly ProfileProblemException _problem;
    private readonly TextBlock _result = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
    private readonly Button _lookFor = new() { Content = "Look for it...", Height = 32, Padding = new Thickness(16, 0, 16, 0), Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _fresh = new() { Content = "Start fresh", Height = 32, Padding = new Thickness(16, 0, 16, 0), Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _close = new() { Content = "Close", Height = 32, Padding = new Thickness(16, 0, 16, 0), IsCancel = true };

    // Replaced in tests.
    internal Func<string?> FolderPicker = () =>
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choose the folder that holds your Afterline data" };
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    };
    internal Func<bool> ConfirmFresh;

    internal PrivateProfile? Result { get; private set; }

    internal static string Describe(ProfileProblemException problem)
    {
        if (problem.Kind == ProfileProblemKind.Missing)
            return "The folder where Afterline saved your data is gone:\n" + problem.Root + "\n\nIf it is on a USB stick or another disk, connect it and press Look for it.";
        return problem.Beside
            ? "The saved data next to Afterline looks damaged:\n" + problem.Root + "\n\nNothing was changed."
            : "Afterline's saved data looks damaged" + (problem.Root.Length > 0 ? ":\n" + problem.Root : ".") + "\n\nNothing was changed.";
    }

    internal static string FreshExplanation(ProfileProblemException problem) => problem.Beside
        ? "Start fresh renames the damaged folder to \"Data (old <date>)\" so you can recover files from it, and makes a new empty profile."
        : "Start fresh makes a new empty profile next to Afterline. Your old folder is not touched.";

    internal RepairWindow(ProfileProblemException problem, string locator, string appFolder)
    {
        _problem = problem; _locator = locator; _appFolder = appFolder;
        ConfirmFresh = () => MessageBox.Show(this, FreshExplanation(_problem) + "\n\nContinue?", "Start fresh", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        Title = "Afterline";
        Width = 560; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = (Brush)FindResource("Panel");
        var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
        panel.Children.Add(new TextBlock { Text = "Afterline can't find your saved data", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Text"), Margin = new Thickness(0, 0, 0, 10) });
        panel.Children.Add(new TextBlock { Text = Describe(problem), TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("Text") });
        var hint = new TextBlock { Text = FreshExplanation(problem), TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("MutedSmall"), Margin = new Thickness(0, 12, 0, 0) };
        if (problem.CanStartFresh) panel.Children.Add(hint);
        _result.Foreground = (Brush)FindResource("Text");
        panel.Children.Add(_result);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        _fresh.Style = (Style)FindResource("PrimaryButton");
        if (!problem.Beside) buttons.Children.Add(_lookFor);
        if (problem.CanStartFresh) buttons.Children.Add(_fresh);
        buttons.Children.Add(_close);
        panel.Children.Add(buttons);
        Content = panel;
        _lookFor.Click += (_, _) => LookFor();
        _fresh.Click += (_, _) => StartFresh();
        _close.Click += (_, _) => Close();
    }

    internal void LookFor()
    {
        string? chosen = FolderPicker();
        if (string.IsNullOrWhiteSpace(chosen)) return;
        Run(() => ProfileRepair.LookFor(_locator, chosen));
    }

    internal void StartFresh()
    {
        if (!ConfirmFresh()) return;
        Run(() => ProfileRepair.StartFresh(_locator, _appFolder, _problem));
    }

    private void Run(Func<PrivateProfile> action)
    {
        try
        {
            Result = action();
            try { DialogResult = true; } catch (InvalidOperationException) { }
            Close();
        }
        catch (ProfileAlreadyRunningException) { _result.Text = "Afterline is already open. Close it first, then try again."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { _result.Text = ex.Message; }
    }
}
