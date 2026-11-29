// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Afterline.Studio;

// Stage 1 of the Studio redesign: a custom title bar, a Home page with recent projects, and a one-document tab.
// The editor itself is unchanged and sits underneath. Home only starts, opens or closes projects through the existing commands.
public partial class StudioWorkspace
{
    internal const double ShellTitleHeight = 34;
    private Grid? _shell, _homePage;
    private Border? _tabStrip;
    private Button? _maximizeButton;
    private TextBlock? _tabTitle, _homeEmpty;
    private WrapPanel? _recentCards;
    private DispatcherTimer? _tabTimer;
    private CancellationTokenSource? _homeThumbs;

    internal Button MinimizeButton { get; } = new();
    internal Button MaximizeButton => _maximizeButton!;
    internal Button CloseButton { get; } = new();
    internal Button TabCloseButton { get; } = new() { Content = "✕" };
    internal Button HomeNewButton { get; } = new() { Content = "New project" };
    internal Button HomeOpenButton { get; } = new() { Content = "Open" };
    internal TextBlock ShellTitle { get; } = new() { Text = "AFTERLINE STUDIO" };
    internal bool HomeVisible => _homePage is { Visibility: Visibility.Visible };
    internal bool TabVisible => _tabStrip is { Visibility: Visibility.Visible };
    internal int HomeCardCount => _recentCards?.Children.Count ?? 0;

    // Wraps the editor in the shell. Home is shown first; the editor stays loaded underneath.
    private UIElement BuildStudioShell(UIElement editor)
    {
        WindowStyle = WindowStyle.SingleBorderWindow;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = ShellTitleHeight, ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false
        });
        SourceInitialized += (_, _) => ApplyShellFrame();
        var shell = new Grid { Background = (Brush)FindResource("Bg") };
        shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(ShellTitleHeight) });
        shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        shell.RowDefinitions.Add(new RowDefinition());

        // Title bar
        var bar = new DockPanel { Background = (Brush)FindResource("TitleBar") };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(buttons, Dock.Right);
        MinimizeButton.Content = ""; MinimizeButton.Click += (_, _) => WindowState = WindowState.Minimized;
        _maximizeButton = new Button { Content = "" };
        _maximizeButton.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        CloseButton.Content = ""; CloseButton.Click += (_, _) => Close();
        MinimizeButton.Style = _maximizeButton.Style = (Style)FindResource("CaptionButton");
        CloseButton.Style = (Style)FindResource("CaptionCloseButton");
        foreach (Button caption in new[] { MinimizeButton, _maximizeButton, CloseButton })
        { WindowChrome.SetIsHitTestVisibleInChrome(caption, true); buttons.Children.Add(caption); }
        bar.Children.Add(buttons);
        ShellTitle.FontSize = 12; ShellTitle.FontWeight = FontWeights.SemiBold; ShellTitle.VerticalAlignment = VerticalAlignment.Center; ShellTitle.Margin = new Thickness(14, 0, 0, 0);
        bar.Children.Add(ShellTitle);
        shell.Children.Add(new Border { Child = bar, BorderBrush = (Brush)FindResource("Border"), BorderThickness = new Thickness(0, 0, 0, 1) });
        StateChanged += (_, _) => UpdateShellMaximize();
        Loaded += (_, _) => UpdateShellMaximize();
        // A running timer keeps its window alive; stop it and any thumbnail loading when the window closes.
        Closed += (_, _) => { _tabTimer?.Stop(); _homeThumbs?.Cancel(); };

        // One-document tab: project name, unsaved dot, close.
        _tabTitle = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 12, Margin = new Thickness(0, 0, 10, 0), MaxWidth = 360, TextTrimming = TextTrimming.CharacterEllipsis };
        TabCloseButton.Style = (Style)FindResource("CaptionButton"); TabCloseButton.FontFamily = new FontFamily("Segoe UI Symbol"); TabCloseButton.Width = 22; TabCloseButton.Height = 22; TabCloseButton.FontSize = 11;
        TabCloseButton.ToolTip = "Close project"; TabCloseButton.Click += async (_, _) => await CloseProjectToHomeAsync();
        var tab = new Border { Background = (Brush)FindResource("Panel"), BorderBrush = (Brush)FindResource("Accent"), BorderThickness = new Thickness(0, 0, 0, 2), Padding = new Thickness(14, 3, 6, 3), HorizontalAlignment = HorizontalAlignment.Left };
        var tabRow = new StackPanel { Orientation = Orientation.Horizontal };
        tabRow.Children.Add(_tabTitle); tabRow.Children.Add(TabCloseButton); tab.Child = tabRow;
        _tabStrip = new Border { Child = tab, Visibility = Visibility.Collapsed, BorderBrush = (Brush)FindResource("Border"), BorderThickness = new Thickness(0, 0, 0, 1), Background = (Brush)FindResource("TitleBar") };
        Grid.SetRow(_tabStrip, 1); shell.Children.Add(_tabStrip);

        // Content: editor underneath, Home on top.
        var content = new Grid();
        content.Children.Add(editor);
        _homePage = BuildHomePage();
        content.Children.Add(_homePage);
        Grid.SetRow(content, 2); shell.Children.Add(content);
        _shell = shell;

        _tabTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _tabTimer.Tick += (_, _) => UpdateTabTitle();
        ShowHome();
        return shell;
    }

    private Grid BuildHomePage()
    {
        var page = new Grid { Background = (Brush)FindResource("Bg") };
        page.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        page.ColumnDefinitions.Add(new ColumnDefinition());
        var side = new StackPanel { Margin = new Thickness(18, 18, 18, 0) };
        var side0 = new Border { Background = (Brush)FindResource("Panel"), BorderBrush = (Brush)FindResource("Border"), BorderThickness = new Thickness(0, 0, 1, 0), Child = side };
        var logo = LoadStudioLogo();
        if (logo is not null) side.Children.Add(new Image { Source = logo, Height = 56, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(2, 0, 0, 20) });
        HomeNewButton.Style = (Style)FindResource("PrimaryButton"); HomeNewButton.Padding = new Thickness(0, 8, 0, 8); HomeNewButton.Margin = new Thickness(0, 0, 0, 8);
        HomeNewButton.Click += (_, _) => { NewEditorProjectV067(); ShellEnterEditor(); };
        HomeOpenButton.Padding = new Thickness(0, 8, 0, 8);
        HomeOpenButton.Click += (_, _) => LoadEditorProjectV067();
        side.Children.Add(HomeNewButton); side.Children.Add(HomeOpenButton);
        side.Children.Add(new Border { Height = 1, Background = (Brush)FindResource("Border"), Margin = new Thickness(0, 18, 0, 10) });
        side.Children.Add(new Border
        {
            Background = (Brush)FindResource("AfterlineAccentSoft"), BorderBrush = (Brush)FindResource("Accent"), BorderThickness = new Thickness(2, 0, 0, 0),
            Padding = new Thickness(12, 8, 8, 8), Child = new TextBlock { Text = "Home" }
        });
        Grid.SetColumn(side0, 0); page.Children.Add(side0);

        var main = new DockPanel { Margin = new Thickness(36, 28, 36, 0) };
        var title = new TextBlock { Text = "RECENT", FontFamily = new FontFamily("Bahnschift SemiCondensed, Segoe UI"), FontSize = 26, Margin = new Thickness(0, 0, 0, 4) };
        DockPanel.SetDock(title, Dock.Top); main.Children.Add(title);
        var rule = new Border { Height = 1, Background = (Brush)FindResource("Border"), Margin = new Thickness(0, 6, 0, 18) };
        DockPanel.SetDock(rule, Dock.Top); main.Children.Add(rule);
        _homeEmpty = new TextBlock { Text = "No recent projects yet. Create one to get started.", Style = (Style)FindResource("MutedTextStyle"), Visibility = Visibility.Collapsed };
        DockPanel.SetDock(_homeEmpty, Dock.Top); main.Children.Add(_homeEmpty);
        _recentCards = new WrapPanel();
        main.Children.Add(new ScrollViewer { Content = _recentCards, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Grid.SetColumn(main, 1); page.Children.Add(main);
        return page;
    }

    // Rebuilds the recent cards (up to 24). Thumbnails load one at a time in the background, only while Home is shown.
    private void RefreshHomeCards()
    {
        if (_recentCards is null) return;
        _homeThumbs?.Cancel(); _homeThumbs = new CancellationTokenSource();
        var token = _homeThumbs.Token;
        RefreshStudioRecents();
        _recentCards.Children.Clear();
        var pending = new List<(Image image, string path)>();
        foreach (var item in RecentEditorProjectsV073)
        {
            var picture = new Image { Stretch = Stretch.Uniform, Height = 118 };
            var name = new TextBlock { Text = item.FileName, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12, Margin = new Thickness(2, 8, 2, 0) };
            var age = new TextBlock { Text = item.IsAutosave ? "Autosave · " + item.Detail : item.Detail, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 11, Style = (Style)FindResource("MutedTextStyle"), Margin = new Thickness(2, 1, 2, 0) };
            var stack = new StackPanel(); stack.Children.Add(new Border { Background = (Brush)FindResource("Raised"), CornerRadius = new CornerRadius(6), Padding = new Thickness(4), Child = picture });
            stack.Children.Add(name); stack.Children.Add(age);
            var card = new Border { Child = stack, Width = 176, Margin = new Thickness(0, 0, 16, 18), Padding = new Thickness(6), CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = item.FilePath };
            card.MouseEnter += (_, _) => card.Background = (Brush)FindResource("Panel");
            card.MouseLeave += (_, _) => card.Background = Brushes.Transparent;
            var captured = item;
            card.MouseLeftButtonUp += (_, _) => { RecentEditorProjectsList.SelectedItem = captured; RecentEditorProjectsList_MouseDoubleClick(this, null!); };
            card.ContextMenu = BuildHomeCardMenu(captured);
            _recentCards.Children.Add(card);
            pending.Add((picture, item.FilePath));
        }
        _homeEmpty!.Visibility = pending.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _ = LoadHomeThumbnailsAsync(pending, token);
    }

    // Right-click menu of a recent card: open the project, or show it in its folder.
    private ContextMenu BuildHomeCardMenu(RecentEditorProjectItemV073 item)
    {
        var menu = new ContextMenu();
        var open = new MenuItem { Header = "Open" };
        open.Click += (_, _) => { RecentEditorProjectsList.SelectedItem = item; RecentEditorProjectsList_MouseDoubleClick(this, null!); };
        var folder = new MenuItem { Header = "Open file location" };
        folder.Click += (_, _) =>
        {
            try
            {
                if (File.Exists(item.FilePath)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + item.FilePath + "\"") { UseShellExecute = true });
                else System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + (Path.GetDirectoryName(item.FilePath) ?? "") + "\"") { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        };
        menu.Items.Add(open); menu.Items.Add(folder);
        return menu;
    }

    // Loads the thumbnails one at a time after the window has had a chance to draw. A card that fails to load is retried a few
    // times (the machine may be busy), and the picture is always set on the window's own thread.
    private async Task LoadHomeThumbnailsAsync(List<(Image image, string path)> pending, CancellationToken token)
    {
        await Dispatcher.Yield(DispatcherPriority.Background);
        // At most three cards load at the same time, each picture appears as soon as it is ready.
        using var gate = new SemaphoreSlim(3);
        await Task.WhenAll(pending.Select(async item =>
        {
            var (image, path) = item;
            try { await gate.WaitAsync(token); } catch (OperationCanceledException) { return; }
            try
            {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                if (token.IsCancellationRequested) return;
                BitmapSource? thumb = null;
                try { thumb = await Task.Run(() => ReadProjectThumbnailV073(path, 320), CancellationToken.None); } catch (Exception) { }
                if (token.IsCancellationRequested) return;
                if (thumb is not null) { await Dispatcher.InvokeAsync(() => image.Source = thumb); break; }
                if (!File.Exists(path)) break;
                try { await Task.Delay(500 * (attempt + 1), token); } catch (OperationCanceledException) { return; }
            }
            }
            finally { gate.Release(); }
        }));
    }

    private void ShowHome()
    {
        if (_homePage is null) return;
        _homePage.Visibility = Visibility.Visible;
        if (_tabStrip is not null) _tabStrip.Visibility = Visibility.Collapsed;
        _tabTimer?.Stop();
        RefreshHomeCards();
    }

    // Called when a project is opened or created: hide Home, show the tab.
    private void ShellEnterEditor()
    {
        if (_homePage is null) return;
        _homeThumbs?.Cancel();
        _homePage.Visibility = Visibility.Collapsed;
        if (_tabStrip is not null) _tabStrip.Visibility = Visibility.Visible;
        UpdateTabTitle(); _tabTimer?.Start();
    }

    private void UpdateTabTitle()
    {
        if (_tabTitle is null) return;
        string name = string.IsNullOrWhiteSpace(_editorProjectPathV067) ? "Untitled project" : Path.GetFileNameWithoutExtension(_editorProjectPathV067);
        _tabTitle.Text = _studioDocument.Dirty ? name + " •" : name;
    }

    // Closing the tab goes back to Home. Unsaved work asks first (save, discard or cancel); closing the window uses the normal close flow.
    private Func<NewProjectChoiceV067>? ChooseProjectClose;
    internal async Task CloseProjectToHomeAsync()
    {
        FlushStudioChanges();
        // Only unsaved changes need a question; a project saved since its last change just closes.
        if (_studioDocument.Dirty)
        {
            NewProjectChoiceV067 choice;
            if (ChooseProjectClose is not null) choice = ChooseProjectClose();
            else
            {
                var warning = new NewProjectWarningWindowV067(this, "Close this project?");
                choice = warning.ShowDialog() == true ? warning.Choice : NewProjectChoiceV067.Cancel;
            }
            if (choice == NewProjectChoiceV067.Cancel) return;
            if (choice == NewProjectChoiceV067.Save && !await SaveCurrentEditorProjectV067()) return;
        }
        ResetEditorProjectV067();
        ShowHome();
    }

    // Test evidence: a picture of the window as drawn (no Windows frame).
    internal void SaveWindowPng(string path)
    {
        UpdateLayout();
        int width = (int)Math.Max(1, ActualWidth), height = (int)Math.Max(1, ActualHeight);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render((Visual)Content);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path); encoder.Save(file);
    }

    // Stage 2 helpers: Save As, selection tools from the menu, the grouped tool column, and the tool options strip.
    internal readonly List<string> EditorMenuTitlesV2 = new();

    private async Task SaveProjectAsAsync()
    {
        string? previous = _editorProjectPathV067;
        _editorProjectPathV067 = null; // makes the save ask for a new file; restored if that is cancelled or fails
        try { await SaveStudioExplicitAsync(); }
        finally { if (string.IsNullOrWhiteSpace(_editorProjectPathV067)) _editorProjectPathV067 = previous; }
    }

    private void SelectToolFromMenuV2(CanarySelectionTool tool)
    {
        ShowEditorToolPanel("selection", true);
        ActivateSelectionToolCanary(tool);
    }

    // Tool shortcuts: name, description, current value, setter and default. One list feeds settings, conflicts and key handling.
    private IEnumerable<(string Name, string Tip, Func<string> Get, Action<string> Set, string Default)> ToolShortcutsV3()
    {
        yield return ("Type tool", "Open Chat & Font.", () => _settings.Editor.TypeKeybind, v => _settings.Editor.TypeKeybind = v, "T");
        yield return ("Brush", "Paint on the selected layer.", () => _settings.Editor.BrushKeybind, v => _settings.Editor.BrushKeybind = v, "B");
        yield return ("Eraser", "Erase on the selected layer.", () => _settings.Editor.EraserKeybind, v => _settings.Editor.EraserKeybind = v, "E");
        yield return ("Rectangular select", "Select a rectangle.", () => _settings.Editor.SelectKeybind, v => _settings.Editor.SelectKeybind = v, "M");
        yield return ("Lasso select", "Select by drawing freehand.", () => _settings.Editor.LassoKeybind, v => _settings.Editor.LassoKeybind = v, "L");
        yield return ("Crop", "Adjust the crop.", () => _settings.Editor.CropKeybind, v => _settings.Editor.CropKeybind = v, "C");
    }

    // Name of another shortcut already using these keys, or null.
    internal string? ShortcutClashV3(string formatted, string ownName)
    {
        var all = new List<(string Name, string Value)>
        {
            ("Export", _settings.Editor.ExportKeybind), ("Undo", _settings.Editor.UndoKeybind), ("Redo", _settings.Editor.RedoKeybind),
            ("Full Screen Editor", _settings.Editor.FullscreenKeybind), ("Canvas Rulers", _settings.Editor.RulerKeybind)
        };
        foreach (var tool in ToolShortcutsV3()) all.Add((tool.Name, tool.Get()));
        return all.FirstOrDefault(item => !string.Equals(item.Name, ownName, StringComparison.Ordinal) && string.Equals(item.Value, formatted, StringComparison.OrdinalIgnoreCase)).Name;
    }

    private bool RunToolShortcutV3(KeyEventArgs e)
    {
        if (ShortcutMatchesCanaryV3(_settings.Editor.TypeKeybind, e)) ShowEditorToolPanel("chat", true);
        else if (ShortcutMatchesCanaryV3(_settings.Editor.BrushKeybind, e)) { ShowEditorToolPanel("layer-paint", true); SetLayerPixelToolV068(EditorLayerPixelToolV068.Paint); }
        else if (ShortcutMatchesCanaryV3(_settings.Editor.EraserKeybind, e)) { ShowEditorToolPanel("layer-paint", true); SetLayerPixelToolV068(EditorLayerPixelToolV068.Erase); }
        else if (ShortcutMatchesCanaryV3(_settings.Editor.SelectKeybind, e)) SelectToolFromMenuV2(CanarySelectionTool.Rectangular);
        else if (ShortcutMatchesCanaryV3(_settings.Editor.LassoKeybind, e)) SelectToolFromMenuV2(CanarySelectionTool.Lasso);
        else if (ShortcutMatchesCanaryV3(_settings.Editor.CropKeybind, e)) EditorAdjustCrop_ClickV060(this, new RoutedEventArgs());
        else return false;
        return true;
    }

    // Photoshop shows a tool's shortcut on hover; the text follows the current setting each time it opens.
    private void AttachToolShortcutTooltipsV3(StackPanel tools)
    {
        foreach (Button button in tools.Children.OfType<Button>())
        {
            string? name = button.ToolTip?.ToString();
            Func<string>? key = name switch
            {
                "Chat" => () => _settings.Editor.TypeKeybind,
                "Layer Paint" => () => $"{_settings.Editor.BrushKeybind} / {_settings.Editor.EraserKeybind}",
                "Selection Tools" => () => $"{_settings.Editor.SelectKeybind} / {_settings.Editor.LassoKeybind}",
                _ => null
            };
            if (key is null || name is null) continue;
            button.ToolTipOpening += (_, _) => button.ToolTip = $"{name} ({key()})";
            button.ToolTipClosing += (_, _) => button.ToolTip = name;
        }
    }

    // Text tools | image tools | selection and filters, with a hairline between the groups.
    private void GroupToolColumnV2()
    {
        if (_editorToolPanelHost?.Parent is not Grid body) return;
        Border? rail = body.Children.OfType<Border>().FirstOrDefault(border => Grid.GetColumn(border) == 0);
        if (rail is null) return;
        StackPanel? tools = FindVisualChildrenCanary<StackPanel>(rail).FirstOrDefault(stack => stack.Children.OfType<Button>().Any(b => b.ToolTip?.ToString() == "Image & Canvas"));
        if (tools is null) return;
        foreach (string first in new[] { "Image & Canvas", "Selection Tools" })
        {
            Button? target = tools.Children.OfType<Button>().FirstOrDefault(b => b.ToolTip?.ToString() == first);
            if (target is null) continue;
            int at = tools.Children.IndexOf(target);
            if (at > 0 && tools.Children[at - 1] is not Border) tools.Children.Insert(at, CreateRailSeparatorV2());
        }
        AttachToolShortcutTooltipsV3(tools);
        AttachToolFlyoutsV3();
    }

    // The project tab sits directly under the menu and options bar, above the canvas, as in Photoshop.
    // It takes the empty gap row of the editor page, so only its place changes.
    internal bool TabBelowMenuV3 => _tabStrip is not null && ReferenceEquals(_tabStrip.Parent, _editorPage) && Grid.GetRow(_tabStrip) == 1;
    private void PlaceTabBelowMenuV3()
    {
        if (_tabStrip is null || _editorPage is null || _editorPage.RowDefinitions.Count < 3) return;
        (_tabStrip.Parent as Panel)?.Children.Remove(_tabStrip);
        _editorPage.RowDefinitions[1].Height = GridLength.Auto;
        _tabStrip.Background = Brushes.Transparent;
        _tabStrip.BorderThickness = new Thickness(0);
        _tabStrip.Margin = new Thickness(0, 2, 0, 2);
        Grid.SetRow(_tabStrip, 1);
        Grid.SetColumnSpan(_tabStrip, Math.Max(1, _editorPage.ColumnDefinitions.Count));
        _editorPage.Children.Add(_tabStrip);
    }

    private Border CreateRailSeparatorV2()
        => new() { Height = 1, Width = 22, Background = (Brush)FindResource("Border"), Margin = new Thickness(0, 3, 0, 8), HorizontalAlignment = HorizontalAlignment.Center };

    // The font, size, leading, width and timestamp controls only matter for text tools, so they show for those and hide for the others.
    internal bool OptionsStripVisible => _editorContextOptionsHostV092?.Visibility == Visibility.Visible;
    internal bool PaintOptionsVisibleV3 => _paintOptionsHostV3?.Visibility == Visibility.Visible;
    internal bool SelectOptionsVisibleV3 => _selectOptionsHostV3?.Visibility == Visibility.Visible;
    internal bool CropOptionsVisibleV3 => _cropOptionsHostV3?.Visibility == Visibility.Visible;
    private void UpdateOptionsStripV2(string? key)
    {
        if (_editorContextOptionsHostV092 is null) return;
        bool textTool = key is null or "chat" or "effects" or "colors";
        _editorContextOptionsHostV092.Visibility = textTool ? Visibility.Visible : Visibility.Collapsed;
        if (_paintOptionsHostV3 is not null) _paintOptionsHostV3.Visibility = key == "layer-paint" ? Visibility.Visible : Visibility.Collapsed;
        if (_selectOptionsHostV3 is not null) _selectOptionsHostV3.Visibility = key == "selection" ? Visibility.Visible : Visibility.Collapsed;
        if (_cropOptionsHostV3 is not null) _cropOptionsHostV3.Visibility = key == "image" ? Visibility.Visible : Visibility.Collapsed;
        SetDockContextV3(key is "chat" or "effects" or "colors");
    }

    private void UpdateShellMaximize()
    {
        bool maximized = WindowState == WindowState.Maximized;
        if (_maximizeButton is not null) _maximizeButton.Content = maximized ? "" : "";
        if (_shell is not null) _shell.Margin = maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
    }

    private static ImageSource? LoadStudioLogo()
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri("pack://application:,,,/Assets/Afterline-Logo.png", UriKind.Absolute);
            image.DecodePixelHeight = 168; image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit(); image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException or InvalidOperationException) { return null; }
    }

    // Rounded corners and dark frame colors for this window and every popup Studio opens (Windows 11; ignored elsewhere).
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    private static bool _framesInstalled;
    internal static void InstallStudioFrames()
    {
        if (_framesInstalled) return;
        _framesInstalled = true;
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, args) =>
        {
            if (sender is Window window) ApplyFrame(window);
        }));
    }
    private void ApplyShellFrame() => ApplyFrame(this);
    private static void ApplyFrame(Window window)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            IntPtr handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return;
            int round = 2, dark = 1, border = 0x26 | (0x26 << 8) | (0x2A << 16), caption = 0x09 | (0x09 << 8) | (0x0A << 16), text = 0xFA | (0xFA << 8) | (0xFB << 16);
            _ = DwmSetWindowAttribute(handle, 33, ref round, sizeof(int));
            _ = DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
            _ = DwmSetWindowAttribute(handle, 35, ref caption, sizeof(int));
            _ = DwmSetWindowAttribute(handle, 36, ref text, sizeof(int));
            _ = DwmSetWindowAttribute(handle, 34, ref border, sizeof(int));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
    }
}
