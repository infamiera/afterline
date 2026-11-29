// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Afterline.Models;

namespace Afterline.Studio;

public partial class StudioWorkspace : Window
{
    private readonly StudioSettingsStore _settingsService = new();
    private readonly StudioSettings _settings;
    private readonly Grid _workspaceHost = new();
    private readonly ListBox RecentEditorProjectsList = new();
    private readonly TextBlock RecentEditorProjectsEmptyText = new();

    private static string StudioVersion => typeof(StudioWorkspace).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "Unknown";

    internal StudioWorkspace()
    {
        _settings = _settingsService.Load();
        _studioPreview = new(a => Dispatcher.InvokeAsync(a).Task);
        Title = "Afterline Studio — " + StudioVersion;
        Width = 1360; Height = 900; MinWidth = 1050; MinHeight = 680;
        SetResourceReference(BackgroundProperty, "Bg");
        SetResourceReference(ForegroundProperty, "Text");
        InstallStudioFrames();
        Content = BuildStudioShell(_workspaceHost);
        RecentEditorProjectsList.ItemsSource = RecentEditorProjectsV073;
        _editorPage = BuildEditorPage();
        _workspaceHost.Children.Add(_editorPage);
        _editorChatRenderTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _editorChatRenderTimer.Tick += (_, _) => { _editorChatRenderTimer.Stop(); RenderEditorChatOverlay(); };
        _editorBaseAdjustTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        _editorBaseAdjustTimer.Tick += (_, _) => { _editorBaseAdjustTimer.Stop(); ApplyEditorImageAdjustments(); };
        ConfigureEditorContextMenus(); InitializeEditorMarkupHistory(); UpdateEditorDrawingAttributes();
        EnsureEditorV041(); ConfigureEditorExplorerDropV091(); EnsureEditorMediaV060();
        EnsureEditorPositioningV061(); EnsureEditorAlignmentV062(); EnsureEditorPreferences();
        EnsureEditorCanaryWorkspace(); MoveCanaryEditorGuidesOutsideComposition();
        EnsureEditorProjectAutosaveUiV073(); EnsureStudioEditorRefinements();
        EnsureEditorWorkspaceV067(); EnsureCompactEditorWorkspaceV078();
        GroupToolColumnV2();
        MoveSelectionOptionsToBarV3();
        MoveCropOptionsToBarV3();
        FixHeaderUndoRedoV3();
        PlaceTabBelowMenuV3();
        MoveTextLayoutToTextCardV3();
        InitializeEditorProjectAutosaveHooksV073();
        _editorPage.Visibility = Visibility.Visible;
        PreviewKeyDown += StudioShortcut;
        ConfigureStudioLifetime();
        WindowPlacement.Apply(this); // last, so the sizes set above do not override it
    }

    private void EnsureStudioEditorRefinements()
    {
        _canaryEditorRefinementV2Initialized = true;
        RemovePaintAndMarkupCanaryV2(); RebuildEditorToolRailCanaryV2(); BuildEditorTaskBarCanaryV2();
        ConfigureFilterEnhancementsCanaryV2(); ConfigureEditorHistoryCanaryV2(); ConfigureFullscreenSpacingCanaryV2();
        RebuildEditorTaskbarCanaryV4(); RebuildSelectionPanelCanaryV4(); RebuildExportPanelCanaryV4();
        RebuildEditorSettingsPanelCanaryV4();
    }

    private void CloseEditorWorkspaceV069() => Close();
    private void ShowStudioAbout() => StudioDialog.Show(this, "Afterline Studio " + StudioVersion + "\nPrivate release candidate.\nScreenshot and chat editor.", "Afterline Studio");
    private Task EnsureEditorReadyOnDemandAsync() => Task.CompletedTask;
    private void ShowPage(UIElement page, string title, string subtitle) { page.Visibility = Visibility.Visible; }
    private void PrewarmEditorFiltersCanaryV3() { if (_editorBaseOriginal is not null && !EditorHasAnimatedGifV060) EnsureCanaryFilterSource(); }
    private string GetEditorProjectsFolderV070(bool createDirectory)
    {
        string folder = _settings.Editor.ProjectsFolder;
        if (string.IsNullOrWhiteSpace(folder)) folder = Path.Combine(StudioPaths.LocalDataRoot, "Projects");
        if (createDirectory) Directory.CreateDirectory(folder);
        return folder;
    }

    private void StudioShortcut(object sender, KeyEventArgs e)
    {
        if (e.Handled || HomeVisible || Keyboard.FocusedElement is TextBox or PasswordBox or RichTextBox) return;
        if (ShortcutMatchesCanaryV3(_settings.Editor.UndoKeybind, e)) UndoActiveEditorHistoryV080(false);
        else if (ShortcutMatchesCanaryV3(_settings.Editor.RedoKeybind, e)) UndoActiveEditorHistoryV080(true);
        else if (ShortcutMatchesCanaryV3(_settings.Editor.ExportKeybind, e)) EditorExportDefaultV060_Click(this, new());
        else if (ShortcutMatchesCanaryV3(_settings.Editor.FullscreenKeybind, e)) ToggleEditorFullscreenCanary();
        else if (ShortcutMatchesCanaryV3(_settings.Editor.RulerKeybind, e)) ToggleEditorRulersV068();
        else if (!RunToolShortcutV3(e)) return;
        e.Handled = true;
    }
}
