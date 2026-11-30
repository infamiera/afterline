// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Afterline.Services;

namespace Afterline;

// The first-launch setup: four screens (welcome, where Afterline saves, a few settings, summary). It only collects choices;
// nothing is created or written until the caller receives them after "Start Afterline".
internal sealed class FirstRunWindow : Window
{
    private readonly string _appFolder;
    private int _step;
    private bool _startWithWindows, _minimizeToTray = true, _captureAuto = true, _screenshots;
    private readonly ContentControl _body = new();
    private readonly TextBlock _stepText = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _back = new() { Content = "Back", Height = 30, Padding = new Thickness(16, 0, 16, 0) };
    private readonly Button _next = new() { Content = "Next", Height = 30, Padding = new Thickness(16, 0, 16, 0), Margin = new Thickness(8, 0, 0, 0) };
    private readonly Button _skip = new() { Content = "Skip, use suggested settings", Height = 30, Padding = new Thickness(8, 0, 8, 0), BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private bool _finished;

    internal FirstRunChoices? Result { get; private set; }
    internal int Step => _step;
    private string ShotFolder => FirstRunChecks.ScreenshotFolderFor(_appFolder);
    internal bool StartWithWindows { get => _startWithWindows; set => _startWithWindows = value; }
    internal bool CaptureAuto { get => _captureAuto; set => _captureAuto = value; }
    internal bool MinimizeToTray { get => _minimizeToTray; set => _minimizeToTray = value; }
    internal bool Screenshots { get => _screenshots; set => _screenshots = value; }
    internal string FolderProblem { get => _problemOverride ?? FirstRunChecks.ProgramFolderProblem(_appFolder); }
    private string? _problemOverride;
    // Tests replace the check.
    internal void OverrideProblemForTest(string? problem) => _problemOverride = problem;

    internal FirstRunWindow(string appFolder)
    {
        _appFolder = appFolder;
        Title = "Afterline setup";
        Width = 640; Height = 520; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = (Brush)FindResource("Panel");
        WindowPlacement.Apply(this);
        var root = new DockPanel();
        var footer = new DockPanel { Margin = new Thickness(18, 12, 18, 14) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(_back); buttons.Children.Add(_next);
        DockPanel.SetDock(buttons, Dock.Right); DockPanel.SetDock(_skip, Dock.Left);
        footer.Children.Add(buttons); footer.Children.Add(_skip); footer.Children.Add(new Border { Child = _dots, HorizontalAlignment = HorizontalAlignment.Center });
        DockPanel.SetDock(footer, Dock.Bottom);
        var header = new DockPanel { Margin = new Thickness(24, 16, 24, 0) };
        _stepText.Style = (Style)FindResource("MutedSmall");
        header.Children.Add(new TextBlock { Text = "Afterline setup", Style = (Style)FindResource("SectionLabel"), VerticalAlignment = VerticalAlignment.Center });
        DockPanel.SetDock(_stepText, Dock.Right); header.Children.Insert(0, _stepText);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(footer); root.Children.Add(header);
        _body.Margin = new Thickness(24, 14, 24, 8);
        root.Children.Add(_body);
        Content = root;
        _next.Style = (Style)FindResource("PrimaryButton");
        _next.Click += (_, _) => Next();
        _back.Click += (_, _) => Go(_step - 1);
        _skip.Click += (_, _) => Go(3);
        Closed += (_, _) => { if (!_finished) Result = null; };
        Go(0);
    }

    // Moves between screens. The folder is checked before leaving the folder screen forward.
    internal void Go(int step)
    {
        if (step < 0 || step > 3) return;
        string problem = FolderProblem;
        if (step > 1 && problem.Length > 0 && _step <= 1) step = 1;
        _step = step;
        _body.Content = step switch { 0 => WelcomePage(), 1 => FolderPage(), 2 => SettingsPage(), _ => SummaryPage() };
        _stepText.Text = "Step " + (step + 1) + " of 4";
        _back.Visibility = step == 0 ? Visibility.Hidden : Visibility.Visible;
        _skip.Visibility = step == 3 ? Visibility.Hidden : Visibility.Visible;
        _next.Content = step == 3 ? "Start Afterline" : "Next";
        _next.IsEnabled = (step != 1 && step != 3) || problem.Length == 0;
        _dots.Children.Clear();
        for (int i = 0; i < 4; i++)
            _dots.Children.Add(new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Margin = new Thickness(3, 0, 3, 0), Fill = (Brush)FindResource(i == step ? "Accent" : "Border") });
    }

    internal void Next()
    {
        if (_step < 3) { Go(_step + 1); return; }
        if (FolderProblem.Length > 0) { Go(1); return; }
        Result = new FirstRunChoices(ShotFolder, _startWithWindows, _minimizeToTray, _captureAuto, _screenshots);
        _finished = true;
        try { DialogResult = true; } catch (InvalidOperationException) { }
        Close();
    }

    private TextBlock Heading(string text) => new() { Text = text, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Text"), Margin = new Thickness(0, 0, 0, 6) };
    private TextBlock Muted(string text, double top = 0) => new() { Text = text, Style = (Style)FindResource("MutedSmall"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 8) };

    private Border Row(UIElement content) => new()
    {
        Child = content, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 8), CornerRadius = new CornerRadius(4),
        BorderBrush = (Brush)FindResource("Border"), BorderThickness = new Thickness(1), Background = (Brush)FindResource("Raised")
    };

    private FrameworkElement WelcomePage()
    {
        var panel = new StackPanel();
        panel.Children.Add(Heading("Welcome to Afterline"));
        panel.Children.Add(Muted("Afterline saves your FiveM roleplay chat into daily logs you can read, search and bookmark."));
        panel.Children.Add(Row(new TextBlock { Text = "Everything stays on your PC.", Foreground = (Brush)FindResource("Text"), TextWrapping = TextWrapping.Wrap }));
        panel.Children.Add(Row(new TextBlock { Text = "Unofficial. Not affiliated with FiveM, Rockstar Games or any server.", Foreground = (Brush)FindResource("Text"), TextWrapping = TextWrapping.Wrap }));
        panel.Children.Add(Muted("Everything can be changed later in Settings.", 6));
        return panel;
    }

    private FrameworkElement FolderPage()
    {
        var panel = new StackPanel();
        panel.Children.Add(Heading("Where Afterline saves"));
        string problem = FolderProblem;
        if (problem.Length > 0)
        {
            panel.Children.Add(new TextBlock { Text = problem, Foreground = (Brush)FindResource("AccentHover"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
            return panel;
        }
        panel.Children.Add(Muted("Everything is saved next to the program, in this folder:"));
        panel.Children.Add(Row(new TextBlock { Text = _appFolder, Foreground = (Brush)FindResource("Text"), TextWrapping = TextWrapping.Wrap }));
        panel.Children.Add(Muted("Data, Logs and Screen Capture folders are created here. You can move the whole folder wherever you like, and Afterline keeps working. Back up this folder to keep your logs safe."));
        panel.Children.Add(Muted("You can still choose a different folder for logs or screenshots later in Settings."));
        return panel;
    }

    private CheckBox Toggle(string text, bool value, Action<bool> set)
    {
        var box = new CheckBox { Content = text, IsChecked = value, Foreground = (Brush)FindResource("Text"), VerticalContentAlignment = VerticalAlignment.Center };
        box.Click += (_, _) => set(box.IsChecked == true);
        return box;
    }

    private FrameworkElement SettingsPage()
    {
        var panel = new StackPanel();
        panel.Children.Add(Heading("Settings"));
        panel.Children.Add(Muted("The suggested values suit most players."));
        panel.Children.Add(Row(Toggle("Start with Windows", _startWithWindows, on => _startWithWindows = on)));
        panel.Children.Add(Row(Toggle("Capture automatically when Afterline starts", _captureAuto, on => _captureAuto = on)));
        panel.Children.Add(Row(Toggle("Minimize to tray instead of closing", _minimizeToTray, on => _minimizeToTray = on)));
        panel.Children.Add(Row(Toggle("Screenshot hotkey (" + ScreenshotPreference.DefaultHotkey + ")", _screenshots, on => _screenshots = on)));
        return panel;
    }

    private FrameworkElement SummaryPage()
    {
        var panel = new StackPanel();
        panel.Children.Add(Heading("Ready to go"));
        panel.Children.Add(Muted("Check your choices, then start."));
        void Line(string label, string value)
        {
            var row = new DockPanel();
            var name = new TextBlock { Text = label, Style = (Style)FindResource("MutedSmall"), Width = 110, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(name, Dock.Left);
            row.Children.Add(name);
            row.Children.Add(new TextBlock { Text = value, Foreground = (Brush)FindResource("Text"), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = value });
            panel.Children.Add(Row(row));
        }
        Line("Saved in", _appFolder);
        Line("Screenshots", ShotFolder);
        Line("Startup", (_startWithWindows ? "Start with Windows" : "Start manually") + ", " + (_captureAuto ? "capture automatically" : "capture on request") + ", " + (_minimizeToTray ? "minimize to tray" : "close normally"));
        Line("Screenshot hotkey", _screenshots ? ScreenshotPreference.DefaultHotkey : "Off");
        string problem = FolderProblem;
        if (problem.Length > 0) panel.Children.Add(new TextBlock { Text = problem, Foreground = (Brush)FindResource("AccentHover"), TextWrapping = TextWrapping.Wrap });
        return panel;
    }
}
