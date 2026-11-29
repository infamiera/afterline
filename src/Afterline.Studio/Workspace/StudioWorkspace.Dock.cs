// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Afterline.Studio;

// Right dock panels in the Photoshop style: Properties, Layers and History, each a collapsible card.
// Properties and Layers reuse the existing controls and handlers; History only lists the existing undo steps.
public partial class StudioWorkspace
{
    private StackPanel? _layerControlsV3;
    private WrapPanel? _paintOptionsHostV3, _selectOptionsHostV3, _cropOptionsHostV3;
    private readonly Dictionary<string, Border> _dockCardsV3 = new();
    private ListBox? _historyListV3;
    private bool _historyRefreshQueuedV3, _historyRefreshingV3, _historyJumpingV3;
    private sealed record HistoryEntryV3(long Sequence, string Text, bool Applied);
    private readonly List<HistoryEntryV3> _historyEntriesV3 = new();
    internal readonly List<string> DockPanelTitlesV3 = new();
    internal IReadOnlyList<string> HistoryTextsV3 => _historyEntriesV3.Select(entry => entry.Text).ToList();
    internal int HistoryAppliedCountV3 => _historyEntriesV3.Count(entry => entry.Applied);

    // A card with a title bar that collapses its content.
    private Border CreateDockPanelV3(string title, UIElement content, bool expanded)
    {
        DockPanelTitlesV3.Add(title);
        var chevron = new TextBlock { Text = expanded ? "▾" : "▸", FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        chevron.SetResourceReference(TextBlock.ForegroundProperty, "MutedText");
        var label = new TextBlock { Text = title, FontSize = 11.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var headerRow = new StackPanel { Orientation = Orientation.Horizontal };
        headerRow.Children.Add(chevron); headerRow.Children.Add(label);
        var header = new Border { Child = headerRow, Padding = new Thickness(10, 7, 10, 7), Cursor = Cursors.Hand, Background = (Brush)FindResource("Raised"), CornerRadius = new CornerRadius(6, 6, 0, 0) };
        var body = new Border { Child = content, Padding = new Thickness(8), Visibility = expanded ? Visibility.Visible : Visibility.Collapsed };
        header.MouseLeftButtonUp += (_, _) =>
        {
            bool open = body.Visibility != Visibility.Visible;
            body.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            chevron.Text = open ? "▾" : "▸";
            header.CornerRadius = open ? new CornerRadius(6, 6, 0, 0) : new CornerRadius(6);
        };
        var stack = new StackPanel();
        stack.Children.Add(header); stack.Children.Add(body);
        var card = new Border
        {
            Child = stack, Background = (Brush)FindResource("Panel"), BorderBrush = (Brush)FindResource("Border"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6)
        };
        _dockCardsV3[title] = card;
        return card;
    }

    internal bool DockPanelVisibleV3(string title) => _dockCardsV3.TryGetValue(title, out Border? card) && card.Visibility == Visibility.Visible;

    // Properties follows what you work on: the image settings show for image work, the Text card for the text tools.
    // The Window menu can still hide a panel; choosing a panel from the other context switches to that context.
    private bool _dockTextContextV3;
    private readonly HashSet<string> _dockUserHiddenV3 = new();

    private void ApplyDockVisibilityV3()
    {
        foreach ((string title, Border card) in _dockCardsV3)
        {
            bool inContext = title switch { "Properties" => !_dockTextContextV3, "Text" => _dockTextContextV3, _ => true };
            card.Visibility = inContext && !_dockUserHiddenV3.Contains(title) ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    // Panels hidden from the Window menu stay hidden next time. Only the user's own choice is saved, never the context.
    private void LoadDockHiddenV3()
    {
        foreach (string title in _settings.Editor.HiddenDockPanels ?? new List<string>())
            if (_dockCardsV3.ContainsKey(title)) _dockUserHiddenV3.Add(title);
    }

    private void PersistDockHiddenV3()
    {
        _settings.Editor.HiddenDockPanels = _dockUserHiddenV3.OrderBy(title => title, StringComparer.Ordinal).ToList();
        SaveStudioSettings();
    }

    private void SetDockContextV3(bool text)
    {
        if (_dockTextContextV3 == text) return;
        _dockTextContextV3 = text;
        ApplyDockVisibilityV3();
    }

    // Window menu: show or hide one panel, or bring them all back. Also reopens the right side if it was collapsed.
    private void ToggleDockPanelV3(string title)
    {
        if (!_dockCardsV3.TryGetValue(title, out Border? card)) return;
        bool inContext = title switch { "Properties" => !_dockTextContextV3, "Text" => _dockTextContextV3, _ => true };
        if (!inContext) { _dockTextContextV3 = title == "Text"; _dockUserHiddenV3.Remove(title); }
        else if (!_dockUserHiddenV3.Remove(title)) _dockUserHiddenV3.Add(title);
        ApplyDockVisibilityV3();
        PersistDockHiddenV3();
        if (card.Visibility == Visibility.Visible && _editorRightSidebarV067?.Visibility == Visibility.Collapsed) ToggleEditorRightSidebarV072();
    }

    private void ShowAllDockPanelsV3()
    {
        _dockUserHiddenV3.Clear();
        _dockTextContextV3 = false;
        ApplyDockVisibilityV3();
        PersistDockHiddenV3();
        if (_editorRightSidebarV067?.Visibility == Visibility.Collapsed) ToggleEditorRightSidebarV072();
    }

    // Paint and Erase, the paint color and the brush size move from the left panel to the options bar, as in Photoshop.
    // The same controls and handlers are used; only their place changes. The emptied rows in the left panel are hidden.
    private void MovePaintOptionsToBarV3(FrameworkElement toolRow, FrameworkElement colorField, FrameworkElement brushPanel)
    {
        if (_editorContextOptionsHostV092?.Parent is not Panel parent || _editorLayerPaintToolV068 is null || _editorLayerEraseToolV068 is null ||
            _editorLayerPaintColorV068 is null || _editorLayerBrushSizeV068 is null) return;
        var host = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
        host.Children.Add(CreateEditorContextLabelV092("BRUSH"));
        foreach (Button tool in new[] { _editorLayerPaintToolV068, _editorLayerEraseToolV068 })
        {
            DetachEditorElement(tool);
            tool.Height = OptionsBarHeightV3; tool.MinHeight = OptionsBarHeightV3; tool.MinWidth = 62; tool.Padding = new Thickness(10, 2, 10, 2); tool.Margin = new Thickness(0, 0, 6, 0);
            host.Children.Add(tool);
        }
        host.Children.Add(CreateEditorContextSliderV092("Size", _editorLayerBrushSizeV068, 110, "Brush size."));
        DetachEditorElement(_editorLayerPaintColorV068);
        _editorLayerPaintColorV068.Width = 96; _editorLayerPaintColorV068.Height = OptionsBarHeightV3; _editorLayerPaintColorV068.Margin = new Thickness(8, 0, 0, 0);
        _editorLayerPaintColorV068.ToolTip = "Paint color.";
        host.Children.Add(CreateInlineLabeledBarControlV3("Color", _editorLayerPaintColorV068, "Paint color."));
        parent.Children.Add(host);
        _paintOptionsHostV3 = host;
        toolRow.Visibility = colorField.Visibility = brushPanel.Visibility = Visibility.Collapsed;
    }

    private static IEnumerable<WrapPanel> LogicalWrapPanelsV3(DependencyObject root)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is WrapPanel wrap) yield return wrap;
            if (child is DependencyObject next) foreach (WrapPanel inner in LogicalWrapPanelsV3(next)) yield return inner;
        }
    }

    // The selection tool buttons (Rectangular, Lasso, Polygonal, Object) and Select All, Invert, Clear move to the options bar.
    // Run after every other pass has finished building the selection panel; the same buttons and handlers are used.
    private void MoveSelectionOptionsToBarV3()
    {
        if (!_editorToolPanels.TryGetValue("selection", out FrameworkElement? panel) || _editorContextOptionsHostV092?.Parent is not Panel parent) return;
        var wraps = LogicalWrapPanelsV3(panel).ToList();
        WrapPanel? toolRow = wraps.FirstOrDefault(w => w.Children.OfType<Button>().Any(b => b.Content as string == "Rectangular"));
        WrapPanel? actionRow = wraps.FirstOrDefault(w => w.Children.OfType<Button>().Any(b => b.Content as string == "Select All"));
        if (toolRow is null || actionRow is null) return;
        var host = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
        host.Children.Add(CreateEditorContextLabelV092("SELECT"));
        foreach (WrapPanel row in new[] { toolRow, actionRow })
        {
            DetachEditorElement(row);
            row.Margin = new Thickness(0, 0, 8, 0);
            foreach (Button button in row.Children.OfType<Button>()) { button.Height = OptionsBarHeightV3; button.MinHeight = OptionsBarHeightV3; button.Padding = new Thickness(10, 2, 10, 2); }
            host.Children.Add(row);
        }
        parent.Children.Add(host);
        _selectOptionsHostV3 = host;
    }

    // Text card, step 1 of moving the text settings into the right dock: the Line Colors section.
    // The same expander (and everything inside it) is re-parented; nothing is copied or rewired.
    private Border? BuildTextCardV3()
    {
        if (_editorChatColorsExpanderV071 is null) return null;
        DetachEditorElement(_editorChatColorsExpanderV071);
        _editorChatColorsExpanderV071.Margin = new Thickness(0);
        var content = new StackPanel();
        _textCardContentV3 = content;
        content.Children.Add(_editorChatColorsExpanderV071);
        // Step 3: the Text Effects panel (stroke, shadow, blur) moves in whole, as a collapsible section; its rail button goes away.
        if (_editorToolPanels.TryGetValue("effects", out FrameworkElement? effects) && effects is ScrollViewer scroll && scroll.Content is UIElement inner)
        {
            scroll.Content = null;
            _textEffectsExpanderV3 = CreateEditorSidebarExpanderV068("TEXT EFFECTS", inner, expanded: false);
            _textEffectsExpanderV3.Margin = new Thickness(0, 8, 0, 0);
            content.Children.Add(_textEffectsExpanderV3);
            _editorToolPanels.Remove("effects");
            RemoveEditorRailButtonV068("effects");
        }
        return CreateDockPanelV3("Text", content, true);
    }

    private Expander? _textEffectsExpanderV3, _textLayoutExpanderV3;
    private StackPanel? _textCardContentV3;

    // Step 4: everything the chat panel shows after the chat text box (position, alignment, snap and the multiple-blocks controls)
    // moves, in order and whole, into a TEXT LAYOUT section at the top of the Text card. The chat width slider is already in the options bar.
    // Run after every other pass has built the chat panel. The same controls are re-parented.
    private void MoveTextLayoutToTextCardV3()
    {
        if (_textCardContentV3 is null || !_editorToolPanels.TryGetValue("chat", out FrameworkElement? panel) ||
            panel is not ScrollViewer scroll || scroll.Content is not StackPanel chatContent) return;
        int heading = chatContent.Children.OfType<UIElement>().ToList().FindIndex(child => child is TextBlock { Text: "CHAT POSITION" });
        if (heading < 1) return;
        int start = chatContent.Children[heading - 1] is Border ? heading - 1 : heading;
        var moved = new StackPanel();
        while (chatContent.Children.Count > start)
        {
            UIElement child = chatContent.Children[start];
            chatContent.Children.RemoveAt(start);
            moved.Children.Add(child);
        }
        _textLayoutExpanderV3 = CreateEditorSidebarExpanderV068("TEXT LAYOUT", moved, expanded: true);
        _textLayoutExpanderV3.Margin = new Thickness(0, 0, 0, 8);
        _textCardContentV3.Children.Insert(0, _textLayoutExpanderV3);
    }

    // Type > Text Effects: show the Text card with the effects section open.
    private void ShowTextEffectsV3()
    {
        if (_editorRightSidebarV067?.Visibility == Visibility.Collapsed) ToggleEditorRightSidebarV072();
        _dockUserHiddenV3.Remove("Text");
        _dockTextContextV3 = true;
        ApplyDockVisibilityV3();
        if (_textEffectsExpanderV3 is not null) { _textEffectsExpanderV3.IsExpanded = true; _ = Dispatcher.BeginInvoke(new Action(() => _textEffectsExpanderV3.BringIntoView()), DispatcherPriority.Background); }
    }

    // Step 5: chat blocks listed in the Layers card. The list mirrors the existing block selector, which stays the one source of truth
    // (it is hidden as a fallback); choosing a block here chooses it there, and Add and Remove call the same commands.
    private ListBox? _blockListV3;
    private StackPanel? _blockPanelV3;
    private bool _blockListRefreshingV3;
    internal int BlockRowsV3 => _blockListV3?.Items.Count ?? 0;
    internal bool BlockPanelVisibleV3 => _blockPanelV3?.Visibility == Visibility.Visible;

    private StackPanel BuildBlockListV3()
    {
        var label = new TextBlock { Text = "TEXT BLOCKS", FontSize = 10, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "MutedText");
        _blockListV3 = new ListBox { MaxHeight = 110, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        _blockListV3.SelectionChanged += (_, _) =>
        {
            if (_blockListRefreshingV3 || _blockListV3.SelectedItem is not ListBoxItem { Tag: CanaryChatLayer layer }) return;
            if (_editorExtraChatSelectorCanary is not null) _editorExtraChatSelectorCanary.SelectedItem = layer;
            SetDockContextV3(true);
        };
        var buttons = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
        buttons.Children.Add(CreateSmallEditorButton("+ Text", (_, _) => AddExtraChatLayerCanary()));
        buttons.Children.Add(CreateSmallEditorButton("Remove", (_, _) => RemoveSelectedExtraChatCanary()));
        _blockPanelV3 = new StackPanel { Visibility = Visibility.Collapsed };
        _blockPanelV3.Children.Add(label); _blockPanelV3.Children.Add(_blockListV3); _blockPanelV3.Children.Add(buttons);
        if (_editorExtraChatSelectorCanary is not null) _editorExtraChatSelectorCanary.SelectionChanged += (_, _) => RefreshBlockListV3();
        return _blockPanelV3;
    }

    private void RefreshBlockListV3()
    {
        if (_blockListV3 is null || _blockPanelV3 is null) return;
        _blockListRefreshingV3 = true;
        try
        {
            _blockListV3.Items.Clear();
            for (int i = _editorExtraChatsCanary.Count - 1; i >= 0; i--)
            {
                CanaryChatLayer layer = _editorExtraChatsCanary[i];
                var text = new TextBlock { Text = layer.ToString(), FontSize = 12, Margin = new Thickness(4, 2, 4, 2) };
                var item = new ListBoxItem { Content = text, Tag = layer, Padding = new Thickness(4, 1, 4, 1) };
                _blockListV3.Items.Add(item);
                if (ReferenceEquals(layer, _editorSelectedExtraChatCanary)) _blockListV3.SelectedItem = item;
            }
            _blockPanelV3.Visibility = _editorMultipleChatsCheckCanary?.IsChecked == true && _editorExtraChatsCanary.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally { _blockListRefreshingV3 = false; }
    }

    // Double-click a layer name to rename it, as in Photoshop. Enter or leaving the box keeps the name, Escape cancels.
    private void BeginLayerRenameV3(EditorImageLayerV067 layer, TextBlock label, Grid row)
    {
        var box = new TextBox { Text = layer.Name, FontSize = 10.5, MaxLength = 60, Padding = new Thickness(2, 0, 2, 0), VerticalContentAlignment = VerticalAlignment.Center };
        Grid.SetColumn(box, Grid.GetColumn(label));
        bool done = false;
        void Finish(bool keep)
        {
            if (done) return;
            done = true;
            if (keep) CommitLayerNameV3(layer, box.Text);
            label.Text = layer.Name;
            row.Children.Remove(box);
            if (!row.Children.Contains(label)) row.Children.Add(label);
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Finish(true); }
            else if (e.Key == Key.Escape) { e.Handled = true; Finish(false); }
        };
        box.LostKeyboardFocus += (_, _) => Finish(true);
        row.Children.Remove(label);
        row.Children.Add(box);
        box.Focus();
        box.SelectAll();
    }

    // The rename itself: an empty name is ignored; a new name counts as a project change and is saved with the project.
    private bool CommitLayerNameV3(EditorImageLayerV067 layer, string text)
    {
        string name = (text ?? string.Empty).Trim();
        if (name.Length == 0 || name == layer.Name) return false;
        PushLayerEditHistoryV068(layer, "layer rename");
        layer.Name = name;
        MarkStudioChanged();
        SetEditorStatus($"Renamed the layer to ‘{name}’.");
        return true;
    }

    // Adjust Crop and Reset Crop move from the Image & Canvas panel to the options bar while that tool is open (same buttons).
    private void MoveCropOptionsToBarV3()
    {
        if (_editorAdjustCropButton?.Parent is not WrapPanel row || !ReferenceEquals(row, _editorResetCropButton?.Parent) ||
            _editorContextOptionsHostV092?.Parent is not Panel parent) return;
        DetachEditorElement(row);
        row.Margin = new Thickness(0, 0, 8, 0);
        foreach (Button button in row.Children.OfType<Button>()) { button.Height = OptionsBarHeightV3; button.MinHeight = OptionsBarHeightV3; button.Padding = new Thickness(10, 2, 10, 2); }
        var host = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
        host.Children.Add(CreateEditorContextLabelV092("CROP"));
        host.Children.Add(row);
        parent.Children.Add(host);
        _cropOptionsHostV3 = host;
    }

    // A small muted label on the left of a control, so every control in the bar sits on the same line.
    private FrameworkElement CreateInlineLabeledBarControlV3(string label, FrameworkElement control, string toolTip)
    {
        var text = new TextBlock { Text = label, FontSize = 10, ToolTip = toolTip, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        text.SetResourceReference(TextBlock.ForegroundProperty, "MutedText");
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        panel.Children.Add(text);
        panel.Children.Add(control);
        return panel;
    }

    // One height for every control in the options bar, so no tool's options look bigger than another's.
    internal const double OptionsBarHeightV3 = 28;

    // Font size as a dropdown with preset values, as in Photoshop. The size slider stays as the hidden source the dropdown drives,
    // so the chat rendering, saved preferences and change tracking keep working through the same object.
    private FrameworkElement CreateFontSizeDropdownV3()
    {
        Slider slider = _editorFontSizeSlider!;
        DetachEditorElement(slider);
        slider.Visibility = Visibility.Collapsed;
        var combo = new ComboBox { Width = 66, Height = OptionsBarHeightV3, ToolTip = "Font size." };
        foreach (int size in new[] { 12, 14, 16, 18, 20, 22, 24, 28, 32, 36, 40, 48, 56, 64, 72, 84, 100 }) combo.Items.Add(size.ToString());
        bool updating = false;
        void Show()
        {
            string value = ((int)Math.Round(slider.Value)).ToString();
            updating = true;
            try
            {
                if (!combo.Items.Contains(value))
                {
                    int at = 0;
                    while (at < combo.Items.Count && int.Parse((string)combo.Items[at]!) < int.Parse(value)) at++;
                    combo.Items.Insert(at, value);
                }
                combo.SelectedItem = value;
            }
            finally { updating = false; }
        }
        combo.SelectionChanged += (_, _) =>
        {
            if (updating || combo.SelectedItem is not string text || !int.TryParse(text, out int size)) return;
            slider.Value = Math.Clamp(size, slider.Minimum, slider.Maximum);
            MarkStudioChanged();
        };
        slider.ValueChanged += (_, _) => Show();
        Show();
        var panel = (StackPanel)CreateInlineLabeledBarControlV3("Size", combo, "Font size.");
        panel.Children.Add(slider); // collapsed; keeps the source slider alive in the options host
        _fontSizeComboV3 = combo;
        return panel;
    }
    private ComboBox? _fontSizeComboV3;

    // Leading and Width as dropdowns with preset values, like Font size. The slider stays as the hidden source the dropdown drives, so
    // rendering, saved preferences and change tracking keep working through the same object. A saved value that is not a preset is
    // added to the list so it still shows.
    private FrameworkElement CreateSliderDropdownV3(string label, Slider slider, double[] presets, double width)
    {
        DetachEditorElement(slider);
        slider.Visibility = Visibility.Collapsed;
        var combo = new ComboBox { Width = width, Height = OptionsBarHeightV3, ToolTip = label };
        string Text(double value) => value.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        foreach (double preset in presets) combo.Items.Add(Text(preset));
        bool updating = false;
        void Show()
        {
            string value = Text(slider.Value);
            updating = true;
            try
            {
                if (!combo.Items.Contains(value))
                {
                    int at = 0;
                    while (at < combo.Items.Count && double.Parse((string)combo.Items[at]!, System.Globalization.CultureInfo.InvariantCulture) < slider.Value) at++;
                    combo.Items.Insert(at, value);
                }
                combo.SelectedItem = value;
            }
            finally { updating = false; }
        }
        combo.SelectionChanged += (_, _) =>
        {
            if (updating || combo.SelectedItem is not string text || !double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double chosen)) return;
            slider.Value = Math.Clamp(chosen, slider.Minimum, slider.Maximum);
            MarkStudioChanged();
        };
        slider.ValueChanged += (_, _) => Show();
        Show();
        var panel = (StackPanel)CreateInlineLabeledBarControlV3(label, combo, label);
        panel.Children.Add(slider); // collapsed; keeps the source slider alive in the options host
        if (label == "Leading") _leadingComboV3 = combo; else if (label == "Width") _widthComboV3 = combo;
        return panel;
    }
    private ComboBox? _leadingComboV3, _widthComboV3;

    // The Undo and Redo buttons in the top bar use the same combined undo as Edit > Undo and Redo, and are enabled only when there is something to undo or redo.
    private void FixHeaderUndoRedoV3()
    {
        if (_editorUndoButton is null || _editorRedoButton is null) return;
        _editorUndoButton.Click -= EditorUndo_Click;
        _editorRedoButton.Click -= EditorRedo_Click;
        _editorUndoButton.Click += (_, _) => UndoActiveEditorHistoryV080(redo: false);
        _editorRedoButton.Click += (_, _) => UndoActiveEditorHistoryV080(redo: true);
        // Every button in that corner of the bar gets the common height.
        if (_editorUndoButton.Parent is Panel buttons)
            foreach (Button button in buttons.Children.OfType<Button>()) { button.Height = OptionsBarHeightV3; button.MinHeight = OptionsBarHeightV3; button.Padding = new Thickness(10, 2, 10, 2); }
        UpdateUndoRedoButtonsV3();
    }

    internal bool UndoButtonEnabledV3 => _editorUndoButton?.IsEnabled == true;
    internal bool RedoButtonEnabledV3 => _editorRedoButton?.IsEnabled == true;

    private void UpdateUndoRedoButtonsV3()
    {
        if (_editorUndoButton is not null) _editorUndoButton.IsEnabled = TopAppliedSequenceV3() != long.MinValue;
        if (_editorRedoButton is not null)
            _editorRedoButton.IsEnabled = _editorDocumentRedoV081.Count > 0 || _editorLayerRedoV068.Count > 0 || _editorRedoCanaryV2.Count > 0 || _editorBasePaintRedoV1.Count > 0;
    }

    // Tool groups, as in Photoshop: the Paint and Selection buttons carry a small corner mark and open a list of their tools
    // on right-click or when held. A normal click behaves as before. The options bar still offers the same tools.
    internal IReadOnlyList<(string Label, Action Action)> ToolFlyoutItemsV3(string key) => key switch
    {
        "layer-paint" => new (string, Action)[]
        {
            ($"Brush ({_settings.Editor.BrushKeybind})", () => { ShowEditorToolPanel("layer-paint", true); SetLayerPixelToolV068(EditorLayerPixelToolV068.Paint); }),
            ($"Eraser ({_settings.Editor.EraserKeybind})", () => { ShowEditorToolPanel("layer-paint", true); SetLayerPixelToolV068(EditorLayerPixelToolV068.Erase); })
        },
        "selection" => new (string, Action)[]
        {
            ($"Rectangular ({_settings.Editor.SelectKeybind})", () => SelectToolFromMenuV2(CanarySelectionTool.Rectangular)),
            ($"Lasso ({_settings.Editor.LassoKeybind})", () => SelectToolFromMenuV2(CanarySelectionTool.Lasso)),
            ("Polygonal", () => SelectToolFromMenuV2(CanarySelectionTool.Polygonal)),
            ("Object", () => SelectToolFromMenuV2(CanarySelectionTool.Object))
        },
        _ => Array.Empty<(string, Action)>()
    };

    private void AttachToolFlyoutsV3()
    {
        foreach (string key in new[] { "layer-paint", "selection" })
        {
            if (!_editorToolButtons.TryGetValue(key, out Button? button)) continue;
            var glyph = new TextBlock { Text = button.Content?.ToString() ?? string.Empty, FontFamily = button.FontFamily, FontSize = button.FontSize, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var mark = new TextBlock { Text = "◢", FontSize = 6, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 3, 2), IsHitTestVisible = false };
            mark.SetResourceReference(TextBlock.ForegroundProperty, "MutedText");
            var grid = new Grid();
            grid.Children.Add(glyph); grid.Children.Add(mark);
            button.Content = grid;
            string toolKey = key;
            void Open() => OpenEditorPopupMenuCanaryV4(button, ToolFlyoutItemsV3(toolKey), PlacementMode.Right);
            button.PreviewMouseRightButtonUp += (_, e) => { e.Handled = true; Open(); };
            DispatcherTimer? hold = null;
            bool held = false;
            button.PreviewMouseLeftButtonDown += (_, _) =>
            {
                held = false;
                hold?.Stop();
                hold = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
                hold.Tick += (_, _) => { hold!.Stop(); held = true; Open(); };
                hold.Start();
            };
            button.PreviewMouseLeftButtonUp += (_, e) =>
            {
                hold?.Stop();
                if (held) { e.Handled = true; held = false; }
            };
            button.MouseLeave += (_, _) => hold?.Stop();
            Closed += (_, _) => hold?.Stop();
        }
    }

    // Every shortcut in one place, as set now.
    private string ShortcutListTextV3()
    {
        var lines = new List<string>
        {
            $"Export  {_settings.Editor.ExportKeybind}", $"Undo  {_settings.Editor.UndoKeybind}", $"Redo  {_settings.Editor.RedoKeybind}",
            $"Full Screen Editor  {_settings.Editor.FullscreenKeybind}", $"Canvas Rulers  {_settings.Editor.RulerKeybind}"
        };
        foreach (var tool in ToolShortcutsV3()) lines.Add($"{tool.Name}  {tool.Get()}");
        lines.Add("Change them in Editor Settings (the gear in the tool column).");
        return string.Join(Environment.NewLine, lines);
    }

    private void ShowShortcutListV3() => StudioDialog.Ask(this, "Keyboard shortcuts", ShortcutListTextV3(), new[] { "Close" }, 0);

    private FrameworkElement BuildHistoryPanelV3()
    {
        _historyListV3 = new ListBox { MinHeight = 90, MaxHeight = 220, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        _historyListV3.SelectionChanged += (_, _) =>
        {
            if (_historyRefreshingV3 || _historyJumpingV3) return;
            int index = _historyListV3.SelectedIndex;
            if (index >= 0 && index < _historyEntriesV3.Count) JumpHistoryToV3(_historyEntriesV3[index]);
        };
        return _historyListV3;
    }

    // Refreshing is queued so a burst of edits updates the list once, after the edits finish.
    private void ScheduleHistoryRefreshV3()
    {
        if (_historyListV3 is null || _historyRefreshQueuedV3) return;
        _historyRefreshQueuedV3 = true;
        _ = Dispatcher.BeginInvoke(new Action(() => { _historyRefreshQueuedV3 = false; RefreshHistoryV3(); }), DispatcherPriority.Background);
    }

    private static string HistoryText(string description)
    {
        string text = (description ?? string.Empty).Trim();
        if (text.Length == 0 || text.StartsWith("redo", StringComparison.OrdinalIgnoreCase) || text.StartsWith("undo", StringComparison.OrdinalIgnoreCase)) return "Undone step";
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    internal void RefreshHistoryV3()
    {
        if (_historyListV3 is null) return;
        var all = new List<HistoryEntryV3>();
        foreach (var s in _editorDocumentUndoV081) all.Add(new(s.Sequence, HistoryText(s.Description), true));
        foreach (var s in _editorLayerUndoV068) all.Add(new(s.Sequence, HistoryText(s.Description), true));
        foreach (var s in _editorUndoCanaryV2) all.Add(new(s.Sequence, HistoryText(s.Description), true));
        foreach (var s in _editorBasePaintUndoV1) all.Add(new(s.Sequence, HistoryText(s.Description), true));
        foreach (var s in _editorDocumentRedoV081) all.Add(new(s.Sequence, HistoryText(s.Description), false));
        foreach (var s in _editorLayerRedoV068) all.Add(new(s.Sequence, HistoryText(s.Description), false));
        foreach (var s in _editorRedoCanaryV2) all.Add(new(s.Sequence, HistoryText(s.Description), false));
        foreach (var s in _editorBasePaintRedoV1) all.Add(new(s.Sequence, HistoryText(s.Description), false));
        _historyEntriesV3.Clear();
        _historyEntriesV3.AddRange(all.OrderBy(entry => entry.Sequence));
        _historyRefreshingV3 = true;
        try
        {
            _historyListV3.Items.Clear();
            foreach (var entry in _historyEntriesV3)
            {
                var text = new TextBlock { Text = entry.Text, FontSize = 12, Margin = new Thickness(4, 2, 4, 2), TextTrimming = TextTrimming.CharacterEllipsis };
                if (!entry.Applied) text.SetResourceReference(TextBlock.ForegroundProperty, "MutedText");
                _historyListV3.Items.Add(new ListBoxItem { Content = text, Padding = new Thickness(4, 1, 4, 1) });
            }
            int current = _historyEntriesV3.FindLastIndex(entry => entry.Applied);
            if (current >= 0) { _historyListV3.SelectedIndex = current; _historyListV3.ScrollIntoView(_historyListV3.SelectedItem); }
        }
        finally { _historyRefreshingV3 = false; }
        UpdateUndoRedoButtonsV3();
    }

    private long TopAppliedSequenceV3()
    {
        long top = long.MinValue;
        if (_editorDocumentUndoV081.Count > 0) top = Math.Max(top, _editorDocumentUndoV081.Peek().Sequence);
        if (_editorLayerUndoV068.Count > 0) top = Math.Max(top, _editorLayerUndoV068.Peek().Sequence);
        if (_editorUndoCanaryV2.Count > 0) top = Math.Max(top, _editorUndoCanaryV2.Peek().Sequence);
        if (_editorBasePaintUndoV1.Count > 0) top = Math.Max(top, _editorBasePaintUndoV1.Peek().Sequence);
        return top;
    }

    // Clicking a step goes to the state right after it, using the same undo and redo as the keyboard.
    private void JumpHistoryToV3(HistoryEntryV3 target)
    {
        _historyJumpingV3 = true;
        try
        {
            for (int guard = 0; guard < 300; guard++)
            {
                long top = TopAppliedSequenceV3();
                bool done = target.Applied ? top <= target.Sequence : top >= target.Sequence;
                if (done) break;
                UndoActiveEditorHistoryV080(redo: !target.Applied);
                if (TopAppliedSequenceV3() == top) break; // nothing moved; stop
            }
        }
        finally { _historyJumpingV3 = false; }
        RefreshHistoryV3();
    }
}
