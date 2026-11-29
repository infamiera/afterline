// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Afterline.Services;
using Forms = System.Windows.Forms;

namespace Afterline.Studio;

public partial class StudioWorkspace
{
    private Popup? _editorOpenMenuPopupCanaryV4;
    private void RebuildEditorTaskbarCanaryV4()
    {
        if (_editorPage is null) return;
        Border? header = _editorPage.Children
            .OfType<Border>()
            .FirstOrDefault(border => Grid.GetRow(border) == 0);
        if (header is null) return;

        var menus = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };

        menus.Children.Add(CreateEditorMenuButtonCanaryV4("File",
            ("Open Image / GIF…", OpenEditorMediaWithPrewarmCanaryV4),
            ("Import Chat Text…", () => EditorImportText_Click(this, new RoutedEventArgs())),
            ("Copy Current Frame", () => EditorCopyImageV060_Click(this, new RoutedEventArgs())),
            ("Export PNG…", () => EditorExportPngV060_Click(this, new RoutedEventArgs())),
            ("Export GIF…", () => EditorExportGifV060_Click(this, new RoutedEventArgs())),
            ("Remove Media", () =>
            {
                EditorRemoveMediaV060_Click(this, new RoutedEventArgs());
                Dispatcher.BeginInvoke(new Action(ResetCanaryFilterSource), DispatcherPriority.Background);
            })));

        menus.Children.Add(CreateEditorMenuButtonCanaryV4("Image",
            ("Image & Canvas", () => ShowEditorToolPanel("image", true)),
            ("Adjust Crop…", () => EditorAdjustCrop_ClickV060(this, new RoutedEventArgs())),
            ("Reset Crop", () => EditorResetCrop_ClickV060(this, new RoutedEventArgs())),
            ("Rotate Left", () => RunEditorTransformWithHistoryCanaryV2("rotate-left")),
            ("Rotate Right", () => RunEditorTransformWithHistoryCanaryV2("rotate-right")),
            ("Flip Horizontal", () => RunEditorTransformWithHistoryCanaryV2("flip-h")),
            ("Flip Vertical", () => RunEditorTransformWithHistoryCanaryV2("flip-v"))));

        menus.Children.Add(CreateEditorMenuButtonCanaryV4("Filter",
            ("Filters & Adjustments", () =>
            {
                PrepareEditorFiltersCanaryV4();
                OpenEditorFiltersV092();
            }),
            ("Apply Changes", ApplyFilterWithHistoryCanaryV2),
            ("Revert Preview", RevertCanaryFilterPreview),
            ("Save Current Filter…", SaveCurrentFilterPresetCanaryV2)));

        menus.Children.Add(CreateEditorMenuButtonCanaryV4("View",
            ("Fit Canvas", FitEditorPreviewToWindow),
            ("Zoom 100%", () => { _editorFitZoom = false; SetEditorZoom(1.0); }),
            ("Chat", () => ShowEditorToolPanel("chat", true)),
            ("Selection Tools", () =>
            {
                ShowEditorToolPanel("selection", true);
                ActivateSelectionToolCanary(_editorSelectionToolCanary == CanarySelectionTool.None
                    ? CanarySelectionTool.Rectangular
                    : _editorSelectionToolCanary);
            }),
            ("Full Screen Editor", ToggleEditorFullscreenCanary)));

        menus.Children.Add(CreateEditorMenuButtonCanaryV4("Help",
            ("Editor Shortcuts", () => new CanaryEditorShortcutsWindow(this).ShowDialog()),
            ("About Afterline", () => ShowStudioAbout())));

        // The V041 header already owns the compact contextual controls (font,
        // size, leading, width, timestamps, undo/redo/export). Replacing its
        // child here silently removed those controls and produced the blank
        // strip reported in the Editor. Put menus in its reserved first column
        // instead so all command surfaces share the same header.
        if (header.Child is not Grid headerGrid)
            return;

        StackPanel? menuHost = headerGrid.Children.OfType<StackPanel>()
            .FirstOrDefault(panel => Grid.GetColumn(panel) == 0);
        if (menuHost is null)
        {
            menuHost = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(menuHost, 0);
            headerGrid.Children.Add(menuHost);
        }
        menuHost.Children.Clear();
        menuHost.Orientation = Orientation.Horizontal;
        menuHost.Visibility = Visibility.Visible;
        menuHost.Children.Add(menus);

        header.Background = (Brush)FindResource("Panel");
        header.BorderBrush = (Brush)FindResource("Border");
        header.BorderThickness = new Thickness(1);
        header.Padding = new Thickness(6, 4, 6, 4);
        if (_editorPage.RowDefinitions.Count > 1)
            _editorPage.RowDefinitions[1].Height = new GridLength(5);
    }

    private Button CreateEditorMenuButtonCanaryV4(string title, params (string Label, Action Action)[] items)
    {
        EditorMenuTitlesV2.Add(title);
        var button = new Button
        {
            Content = title,
            Height = 32,
            MinWidth = 46,
            Padding = new Thickness(10, 3, 10, 3),
            Margin = new Thickness(0),
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = (Brush)FindResource("Text"),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = $"{title} menu"
        };

        button.Click += (_, _) => OpenEditorPopupMenuCanaryV4(button, items);
        return button;
    }

    private void OpenEditorPopupMenuCanaryV4(Button owner, IEnumerable<(string Label, Action Action)> items, PlacementMode placement = PlacementMode.Bottom)
    {
        if (_editorOpenMenuPopupCanaryV4 is not null)
        {
            _editorOpenMenuPopupCanaryV4.IsOpen = false;
            _editorOpenMenuPopupCanaryV4 = null;
        }

        var stack = new StackPanel { Margin = new Thickness(3) };
        var popup = new Popup
        {
            PlacementTarget = owner,
            Placement = placement,
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.Fade
        };

        foreach ((string label, Action action) in items)
        {
            if (label == "-")
            {
                stack.Children.Add(new Border { Height = 1, Background = (Brush)FindResource("Border"), Margin = new Thickness(8, 4, 8, 4) });
                continue;
            }
            var text = new TextBlock
            {
                Text = label,
                Foreground = (Brush)FindResource("Text"),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            var item = new Border
            {
                Child = text,
                Background = Brushes.Transparent,
                Padding = new Thickness(10, 7, 18, 7),
                CornerRadius = new CornerRadius(5),
                Cursor = Cursors.Hand,
                MinWidth = 200
            };
            item.MouseEnter += (_, _) => item.Background = (Brush)FindResource("Panel");
            item.MouseLeave += (_, _) => item.Background = Brushes.Transparent;
            item.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                popup.IsOpen = false;
                _editorOpenMenuPopupCanaryV4 = null;
                action();
            };
            stack.Children.Add(item);
        }

        popup.Child = new Border
        {
            Background = (Brush)FindResource("Raised"),
            BorderBrush = (Brush)FindResource("Border"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(1),
            Child = stack
        };
        popup.Closed += (_, _) =>
        {
            if (ReferenceEquals(_editorOpenMenuPopupCanaryV4, popup))
                _editorOpenMenuPopupCanaryV4 = null;
        };

        _editorOpenMenuPopupCanaryV4 = popup;
        popup.IsOpen = true;
    }

    private void OpenEditorMediaWithPrewarmCanaryV4()
    {
        EditorLoadMediaV060_Click(this, new RoutedEventArgs());
        Dispatcher.BeginInvoke(new Action(() =>
        {
            ResetCanaryFilterSource();
            PrepareEditorFiltersCanaryV4();
        }), DispatcherPriority.Background);
    }

    private void RebuildSelectionPanelCanaryV4()
    {
        DeactivateSelectionInteractionCanary();
        if (_editorSelectionOverlayCanary is not null)
        {
            _editorSelectionOverlayCanary.RemoveHandler(
                Mouse.PreviewMouseDownEvent,
                new MouseButtonEventHandler(ObjectSelectionMouseDownRefinedCanaryV2));
            _editorSelectionOverlayCanary.RemoveHandler(
                Mouse.PreviewMouseMoveEvent,
                new MouseEventHandler(ObjectSelectionMouseMoveRefinedCanaryV2));
        }
        ClearObjectHoverPreviewCanaryV2();
        if (_editorObjectHoverImageCanaryV2?.Parent is Panel hoverParent)
            hoverParent.Children.Remove(_editorObjectHoverImageCanaryV2);
        _editorObjectHoverImageCanaryV2 = null;
        _editorObjectThresholdSliderCanary = null;

        var content = new StackPanel();
        content.Children.Add(EditorHelpText(
            "Selections limit Filters & Adjustments to part of a still screenshot. Selected edges are outlined on the canvas."));

        var tools = new WrapPanel();
        tools.Children.Add(CreateSelectionButtonCanary("Rectangular", CanarySelectionTool.Rectangular,
            "Drag a rectangular marquee around the area you want to edit."));
        tools.Children.Add(CreateSelectionButtonCanary("Lasso", CanarySelectionTool.Lasso,
            "Hold the left mouse button and draw a freehand selection."));
        tools.Children.Add(CreateSelectionButtonCanary("Polygonal", CanarySelectionTool.Polygonal,
            "Click points around the subject. Double-click or press Enter to close the polygon."));
        content.Children.Add(tools);

        var actions = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
        actions.Children.Add(CreateSmallEditorButton("Select All", (_, _) => SelectAllCanary()));
        actions.Children.Add(CreateSmallEditorButton("Invert", (_, _) => InvertSelectionCanary()));
        actions.Children.Add(CreateSmallEditorButton("Clear", (_, _) => ClearSelectionCanary()));
        content.Children.Add(actions);

        content.Children.Add(EditorSubtleNote(
            "Selection borders and snapping guides are editor-only overlays and are never included in exported screenshots."));

        _editorToolPanels["selection"] = WrapEditorToolPanel(content);
    }

    private void RebuildExportPanelCanaryV4()
    {
        var content = new StackPanel();
        content.Children.Add(EditorHelpText(
            "Export uses the crop and exact output size selected in Image & Canvas. Full Screen Editor expands the entire workspace rather than opening a separate preview window."));

        var copy = CreateSmallEditorButton("Copy Current Frame", EditorCopyImageV060_Click);
        copy.HorizontalAlignment = HorizontalAlignment.Stretch;
        content.Children.Add(copy);

        var fullscreen = CreateSmallEditorButton("Full Screen Editor", (_, _) => ToggleEditorFullscreenCanary());
        fullscreen.HorizontalAlignment = HorizontalAlignment.Stretch;
        fullscreen.ToolTip = "Full screen (Esc to leave)";
        content.Children.Add(fullscreen);

        var exportPng = CreateSmallEditorButton("Export PNG", EditorExportPngV060_Click);
        exportPng.HorizontalAlignment = HorizontalAlignment.Stretch;
        content.Children.Add(exportPng);

        _editorExportGifButton = CreateSmallEditorButton("Export GIF", EditorExportGifV060_Click);
        _editorExportGifButton.Style = (Style)FindResource("PrimaryButton");
        _editorExportGifButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        _editorExportGifButton.IsEnabled = EditorHasAnimatedGifV060;
        content.Children.Add(_editorExportGifButton);
        content.Children.Add(EditorSubtleNote(
            "PNG captures the currently displayed frame. GIF preserves animation and applies the same edit settings to every frame."));

        _editorToolPanels["export"] = WrapEditorToolPanel(content);
    }

    private void RebuildEditorSettingsPanelCanaryV4()
    {
        var content = new StackPanel();
        content.Children.Add(EditorHelpText(
            "Editor settings are stored locally. Image-specific selections and edits are not saved as defaults."));

        content.Children.Add(BuildEditorNewProjectBackgroundSettingsV081());
        content.Children.Add(CreateEditorDivider());

        content.Children.Add(new TextBlock
        {
            Text = "PROJECTS FOLDER",
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("MutedText"),
            Margin = new Thickness(0, 0, 0, 6)
        });

        var projectFolderRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        projectFolderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        projectFolderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(7) });
        projectFolderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var projectFolder = new TextBox
        {
            Text = GetEditorProjectsFolderV070(createDirectory: false),
            IsReadOnly = true,
            MinHeight = 32,
            Padding = new Thickness(7, 5, 7, 5),
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "Projects folder"
        };
        projectFolderRow.Children.Add(projectFolder);

        var browseProjects = CreateSmallEditorButton("Browse…", (_, _) =>
        {
            using var dialog = new Forms.FolderBrowserDialog
            {
                Description = "Choose where Afterline stores Editor projects",
                SelectedPath = Directory.Exists(projectFolder.Text)
                    ? projectFolder.Text
                    : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                UseDescriptionForTitle = true
            };
            if (dialog.ShowDialog() != Forms.DialogResult.OK || string.IsNullOrWhiteSpace(dialog.SelectedPath))
                return;

            Directory.CreateDirectory(dialog.SelectedPath);
            _settings.Editor.ProjectsFolder = dialog.SelectedPath;
            projectFolder.Text = dialog.SelectedPath;
            SaveStudioSettings();

            SetEditorStatus("Editor projects folder updated.");
        });
        browseProjects.MinWidth = 72;
        Grid.SetColumn(browseProjects, 2);
        projectFolderRow.Children.Add(browseProjects);
        content.Children.Add(projectFolderRow);
        content.Children.Add(EditorSubtleNote(
            "Defaults to Studio’s own Projects folder. You can still choose a different location in the Save dialog."));

        content.Children.Add(CreateEditorDivider());
        content.Children.Add(BuildEditorAutosaveSettingsV159());

        content.Children.Add(CreateEditorDivider());

        var save = new Button
        {
            Content = "Save Editor Settings",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 7, 10, 7),
            ToolTip = "Save preferences"
        };
        save.Click += EditorSavePreferences_Click;
        content.Children.Add(save);

        var reset = new Button
        {
            Content = "Reset Editor Controls",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 7, 0, 0),
            ToolTip = "Reset controls"
        };
        reset.Click += EditorResetPreferences_Click;
        content.Children.Add(reset);

        content.Children.Add(CreateEditorDivider());
        var fullscreen = new Button
        {
            Content = "Enter Full Screen Editor",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 7, 10, 7),
            ToolTip = "Full screen"
        };
        fullscreen.Click += (_, _) => ToggleEditorFullscreenCanary();
        content.Children.Add(fullscreen);

        content.Children.Add(CreateEditorDivider());
        content.Children.Add(new TextBlock
        {
            Text = "EDITOR KEYBINDS",
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("MutedText"),
            Margin = new Thickness(0, 0, 0, 8)
        });
        content.Children.Add(EditorSubtleNote(
            "Click a shortcut field, then press the desired key combination. Delete or Backspace restores its default."));
        content.Children.Add(CreateKeybindEditorRowCanaryV4("Export", "Export the current result.",
            () => _settings.Editor.ExportKeybind, value => _settings.Editor.ExportKeybind = value, "Ctrl+S"));
        content.Children.Add(CreateKeybindEditorRowCanaryV4("Undo", "Undo the latest Editor change.",
            () => _settings.Editor.UndoKeybind, value => _settings.Editor.UndoKeybind = value, "Ctrl+Z"));
        content.Children.Add(CreateKeybindEditorRowCanaryV4("Redo", "Redo the latest reverted Editor change.",
            () => _settings.Editor.RedoKeybind, value => _settings.Editor.RedoKeybind = value, "Ctrl+Shift+Z"));
        content.Children.Add(CreateKeybindEditorRowCanaryV4("Full Screen Editor", "Enter or leave the full Editor workspace.",
            () => _settings.Editor.FullscreenKeybind, value => _settings.Editor.FullscreenKeybind = value, "F11"));
        content.Children.Add(CreateKeybindEditorRowCanaryV4("Canvas Rulers", "Show or hide the pixel rulers around the canvas.",
            () => _settings.Editor.RulerKeybind, value => _settings.Editor.RulerKeybind = value, "R"));

        content.Children.Add(CreateEditorDivider());
        content.Children.Add(new TextBlock
        {
            Text = "TOOL SHORTCUTS",
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("MutedText"),
            Margin = new Thickness(0, 0, 0, 8)
        });
        foreach ((string name, string tip, Func<string> get, Action<string> set, string dflt) in ToolShortcutsV3())
            content.Children.Add(CreateKeybindEditorRowCanaryV4(name, tip, get, set, dflt));

        _editorToolPanels["settings"] = WrapEditorToolPanel(content);
    }

    private FrameworkElement CreateKeybindEditorRowCanaryV4(
        string label,
        string description,
        Func<string> getter,
        Action<string> setter,
        string defaultValue)
        => CreateKeybindFieldCanaryV4(label, description, getter, setter, defaultValue, 0);

    private FrameworkElement CreateKeybindFieldCanaryV4(
        string label,
        string description,
        Func<string> getter,
        Action<string> setter,
        string defaultValue,
        double bottomMargin = 10)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, bottomMargin) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(155) });

        var copy = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        copy.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        copy.Children.Add(new TextBlock
        {
            Text = description,
            FontSize = 10,
            Foreground = (Brush)FindResource("MutedText"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0)
        });
        grid.Children.Add(copy);

        var field = new TextBox
        {
            Text = getter(),
            IsReadOnly = true,
            MinHeight = 34,
            Padding = new Thickness(8, 6, 8, 6),
            TextAlignment = TextAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            ToolTip = "Shortcut"
        };
        Grid.SetColumn(field, 2);
        grid.Children.Add(field);

        bool capturing = false;
        string previous = getter();
        field.PreviewMouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            previous = getter();
            capturing = true;
            field.Text = "Press keys…";
            field.Focus();
            field.SelectAll();
        };
        field.PreviewKeyDown += (_, e) =>
        {
            if (!capturing) return;
            Key pressed = e.Key == Key.System ? e.SystemKey : e.Key;
            if (IsModifierKeyCanaryV3(pressed))
            {
                e.Handled = true;
                return;
            }
            if (pressed == Key.Escape)
            {
                capturing = false;
                field.Text = previous;
                e.Handled = true;
                return;
            }
            if (pressed is Key.Delete or Key.Back)
            {
                setter(defaultValue);
                SaveStudioSettings();
                capturing = false;
                field.Text = defaultValue;
                e.Handled = true;
                return;
            }

            string formatted = FormatShortcutCanaryV3(pressed, Keyboard.Modifiers);
            string? clash = ShortcutClashV3(formatted, label);
            if (clash is not null)
            {
                capturing = false;
                field.Text = previous;
                SetEditorStatus($"{formatted} is already used by {clash}. Pick another shortcut.");
                e.Handled = true;
                return;
            }
            setter(formatted);
            SaveStudioSettings();
            capturing = false;
            field.Text = formatted;
            e.Handled = true;
        };
        field.LostKeyboardFocus += (_, _) =>
        {
            if (!capturing) return;
            capturing = false;
            field.Text = getter();
        };
        return grid;
    }

    private void PrepareEditorFiltersCanaryV4()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_editorBaseOriginal is null || EditorHasAnimatedGifV060) return;
            // Initialize only the committed source here. The previous warm-up ran a
            // full-resolution filter pass on the dispatcher and blocked first slider
            // and scrollbar interactions for large screenshots.
            PrewarmEditorFiltersCanaryV3();
        }), DispatcherPriority.ContextIdle);
    }
}
