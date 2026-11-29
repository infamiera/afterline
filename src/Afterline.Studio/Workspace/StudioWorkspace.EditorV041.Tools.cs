// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
// Ported editor reference; provenance is recorded in Port_Provenance.json.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Afterline.Services;

namespace Afterline.Studio;

public partial class StudioWorkspace
{
    private FrameworkElement BuildEditorV041ColorsPanel()
        => WrapEditorToolPanel(BuildEditorV041ColorsContent());

    private StackPanel BuildEditorV041ColorsContent()
    {
        var content = new StackPanel();
        content.Children.Add(EditorHelpText("Select text in Chat & Font to color only those characters, or select a line below to override the entire line. Presets and custom colors use the same saved project data."));
        content.Children.Add(BuildEditorChatLegendV091());

        _editorLineColorList = new ListBox
        {
            MinHeight = 220,
            MaxHeight = 360,
            BorderBrush = (Brush)FindResource("Border"),
            BorderThickness = new Thickness(1),
            Background = (Brush)FindResource("Bg"),
            Padding = new Thickness(4)
        };
        _editorLineColorList.SelectionChanged += EditorLineColorList_SelectionChanged;
        content.Children.Add(_editorLineColorList);

        _editorLineColorHint = new TextBlock
        {
            Text = "Select a line to see its detected style.",
            Foreground = (Brush)FindResource("MutedText"),
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 8)
        };
        content.Children.Add(_editorLineColorHint);

        _editorLineColorPresetBox = new ComboBox { Height = 34 };
        _editorLineColorPresetBox.Items.Add(new EditorPresetChoice(null, "Auto (recommended)", null));
        foreach (EditorColorPreset preset in EditorChatFormatter.ColorPresets)
            _editorLineColorPresetBox.Items.Add(new EditorPresetChoice(preset.Key, preset.Name, preset.Color));
        _editorLineColorPresetBox.SelectedIndex = 0;
        _editorLineColorPresetBox.SelectionChanged += EditorLineColorPreset_SelectionChanged;
        content.Children.Add(CreateEditorField("Selected text or line color", _editorLineColorPresetBox));

        var buttons = new WrapPanel { Margin = new Thickness(0, 7, 0, 0) };
        buttons.Children.Add(CreateSmallEditorButton("Use Auto", EditorUseAutoLineColor_Click));
        buttons.Children.Add(CreateSmallEditorButton("Custom Color…", EditorChooseCustomTextColorV071));
        buttons.Children.Add(CreateSmallEditorButton("Reset All", EditorResetAllLineColors_Click));
        content.Children.Add(buttons);
        content.Children.Add(BuildColorChooserV1(ApplyMainChatChooserColorV1, includeAutoAndCustom: false));

        content.Children.Add(EditorSubtleNote("Text-range colors take priority over captured and automatic colors while preserving italics. Use Auto on a selection to remove only its manual range color."));
        return content;
    }

    private FrameworkElement BuildEditorChatLegendV091()
    {
        var chips = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        (string Label, Color Color, string Hint)[] entries =
        {
            ("Speech", EditorChatFormatter.White, "Apply the standard speech color."),
            ("/me & /do", EditorChatFormatter.Purple, "Apply the action and description color."),
            ("OOC", EditorChatFormatter.SpeechLow, "Apply the out-of-character color."),
            ("Speech [low]", EditorChatFormatter.SpeechLow, "Apply the muted middle speech color."),
            ("Speech [lower]", EditorChatFormatter.SpeechLower, "Apply the dimmest speech color."),
            ("Whisper", EditorChatFormatter.Orange, "Apply the orange Whisper color."),
            ("Radio", EditorChatFormatter.Radio, "Apply the radio color."),
            ("Phone / Ad", EditorChatFormatter.Yellow, "Apply the phone and announcement color."),
            ("Success", EditorChatFormatter.Green, "Apply the success color."),
            ("Warning", EditorChatFormatter.Yellow, "Apply the warning color."),
            ("Error / Admin", EditorChatFormatter.Red, "Apply the error and admin color."),
            ("System", EditorChatFormatter.Blue, "Apply the system information color.")
        };

        foreach ((string label, Color color, string hint) in entries)
            chips.Children.Add(CreateEditorChatLegendChipV091(label, color, hint));

        var panel = new StackPanel { Margin = new Thickness(0, 4, 0, 10) };
        panel.Children.Add(new TextBlock
        {
            Text = "CHAT LEGEND",
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("MutedText")
        });
        panel.Children.Add(chips);
        panel.Children.Add(EditorSubtleNote("Choose a chip to color selected text, or select a row below to color that whole line. Auto restores the detected server style."));
        return panel;
    }

    private Button CreateEditorChatLegendChipV091(string label, Color color, string hint)
    {
        var marker = new Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = new SolidColorBrush(color),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 5, 0)
        };
        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(marker);
        content.Children.Add(text);

        var chip = new Button
        {
            Content = content,
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(0, 0, 5, 5),
            FontSize = 11,
            ToolTip = label
        };
        chip.Click += (_, _) => ApplyEditorChatLegendColorV091(color, label);
        return chip;
    }

    private void ApplyEditorChatLegendColorV091(Color color, string label)
    {
        if (_editorInput is { SelectionLength: > 0 })
        {
            ApplySelectedTextColorV071(color);
            return;
        }

        if (_editorLineColorList?.SelectedItem is EditorLineChoice selected)
        {
            _editorLineColorOverrides[selected.SourceIndex] = color;
            ScheduleEditorChatRender();
            UpdateEditorLineColorControls();
            SetEditorStatus($"Applied {label} to the selected line.");
            return;
        }

        SetEditorStatus("Select text in Chat & Font or select a line before choosing a chat legend style.");
    }

    private FrameworkElement BuildEditorV041TextEffectsPanel()
    {
        var content = new StackPanel();
        content.Children.Add(EditorHelpText("Optional readability effects for generated chat text. Both effects are applied before export and do not affect the loaded screenshot."));

        _editorStrokeEnabledCheck = new CheckBox
        {
            Content = "Text stroke",
            IsChecked = false,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 2, 0, 8)
        };
        _editorStrokeEnabledCheck.Checked += EditorTextEffectChanged;
        _editorStrokeEnabledCheck.Unchecked += EditorTextEffectChanged;
        content.Children.Add(_editorStrokeEnabledCheck);

        var stroke = CreateEditorV041Slider("Stroke width", 0, 5, 1, 0.5);
        _editorStrokeWidthSlider = stroke.Slider;
        _editorStrokeWidthSlider.ValueChanged += (_, _) => ScheduleEditorChatRender();
        content.Children.Add(stroke.Panel);

        _editorStrokeColorBox = CreateEditorEffectColorBox("Black");
        _editorStrokeColorBox.SelectionChanged += (_, _) => ScheduleEditorChatRender();
        content.Children.Add(CreateEditorField("Stroke color", _editorStrokeColorBox));

        content.Children.Add(CreateEditorDivider());
        _editorShadowEnabledCheck = new CheckBox
        {
            Content = "Drop shadow",
            IsChecked = false,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 2, 0, 8)
        };
        _editorShadowEnabledCheck.Checked += EditorTextEffectChanged;
        _editorShadowEnabledCheck.Unchecked += EditorTextEffectChanged;
        content.Children.Add(_editorShadowEnabledCheck);

        var opacity = CreateEditorV041Slider("Shadow opacity", 0, 100, 75, 5);
        _editorShadowOpacitySlider = opacity.Slider;
        _editorShadowOpacitySlider.ValueChanged += (_, _) => ScheduleEditorChatRender();
        content.Children.Add(opacity.Panel);

        var blur = CreateEditorV041Slider("Shadow softness", 0, 20, 5);
        _editorShadowBlurSlider = blur.Slider;
        _editorShadowBlurSlider.ValueChanged += (_, _) => ScheduleEditorChatRender();
        content.Children.Add(blur.Panel);

        var offsetX = CreateEditorV041Slider("Shadow X", -12, 12, 2);
        _editorShadowOffsetXSlider = offsetX.Slider;
        _editorShadowOffsetXSlider.ValueChanged += (_, _) => ScheduleEditorChatRender();
        content.Children.Add(offsetX.Panel);

        var offsetY = CreateEditorV041Slider("Shadow Y", -12, 12, 2);
        _editorShadowOffsetYSlider = offsetY.Slider;
        _editorShadowOffsetYSlider.ValueChanged += (_, _) => ScheduleEditorChatRender();
        content.Children.Add(offsetY.Panel);

        _editorShadowColorBox = CreateEditorEffectColorBox("Black");
        _editorShadowColorBox.SelectionChanged += (_, _) => ScheduleEditorChatRender();
        content.Children.Add(CreateEditorField("Shadow color", _editorShadowColorBox));

        content.Children.Add(CreateEditorDivider());
        content.Children.Add(new TextBlock
        {
            Text = "SELECTED TEXT BLUR",
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("MutedText"),
            Margin = new Thickness(0, 0, 0, 6)
        });
        content.Children.Add(EditorHelpText(
            "Right-click selected chat text and choose Blur Text… for precise placement. This slider is a fast fallback and keeps the last selected target even after you open this panel."));
        _editorTextBlurTargetHintV093 = new TextBlock
        {
            Foreground = (Brush)FindResource("MutedText"),
            FontSize = 10.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 7)
        };
        content.Children.Add(_editorTextBlurTargetHintV093);
        var textBlur = CreateEditorV041Slider("Blur strength", 1, 16, 5);
        _editorTextBlurRadiusSliderV092 = textBlur.Slider;
        _editorTextBlurRadiusSliderV092.ToolTip = "Blur strength";
        content.Children.Add(textBlur.Panel);

        var blurActions = new WrapPanel { Margin = new Thickness(0, 0, 0, 2) };
        var applyBlur = CreateSmallEditorButton("Apply to target", EditorApplySelectedTextBlurV092_Click);
        applyBlur.ToolTip = "Apply blur";
        var clearBlur = CreateSmallEditorButton("Clear target blur", EditorClearSelectedTextBlurV092_Click);
        clearBlur.ToolTip = "Clear blur";
        var clearAllBlur = CreateSmallEditorButton("Clear all text blur", EditorClearAllTextBlurV092_Click);
        clearAllBlur.ToolTip = "Clear all blur";
        blurActions.Children.Add(applyBlur);
        blurActions.Children.Add(clearBlur);
        blurActions.Children.Add(clearAllBlur);
        content.Children.Add(blurActions);
        UpdateTextBlurTargetHintV093();

        var reset = CreateSmallEditorButton("Reset Text Effects", EditorResetTextEffects_Click);
        reset.Margin = new Thickness(0, 9, 0, 0);
        content.Children.Add(reset);
        return WrapEditorToolPanel(content);
    }

    private FrameworkElement BuildEditorV041ImagePanel()
    {
        var content = new StackPanel();
        content.Children.Add(EditorHelpText("Use File → Open Image / GIF to add media. Chat-only exports still work without one."));

        var imageButtons = new WrapPanel();
        _editorRemoveImageButton = CreateSmallEditorButton("Remove Media", EditorRemoveMediaV060_Click);
        _editorRemoveImageButton.IsEnabled = _editorBaseOriginal is not null;
        imageButtons.Children.Add(_editorRemoveImageButton);
        content.Children.Add(imageButtons);

        _editorBackgroundBox = new ComboBox { Height = 34 };
        _editorBackgroundBox.Items.Add("Transparent");
        _editorBackgroundBox.Items.Add("Black");
        _editorBackgroundBox.Items.Add("White");
        _editorBackgroundBox.SelectedIndex = 0;
        _editorBackgroundBox.SelectionChanged += (_, _) => EditorProjectBackgroundChangedV081();
        content.Children.Add(CreateEditorField("New project background", _editorBackgroundBox));
        content.Children.Add(EditorSubtleNote(
            "Transparent preserves PNG alpha. This choice is used whenever the Editor opens without an active project or creates a new project."));

        var x = CreateEditorV041Slider("Chat horizontal position", 0, 600, 0, 5);
        _editorChatXSlider = x.Slider;
        _editorChatXSlider.ValueChanged += (_, _) => UpdateEditorCanvasSize();
        content.Children.Add(x.Panel);

        var y = CreateEditorV041Slider("Chat vertical position", 0, 400, 0, 5);
        _editorChatYSlider = y.Slider;
        _editorChatYSlider.ValueChanged += (_, _) => UpdateEditorCanvasSize();
        content.Children.Add(y.Panel);

        content.Children.Add(CreateEditorDivider());
        content.Children.Add(new TextBlock { Text = "IMAGE TONE", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("MutedText"), Margin = new Thickness(0, 0, 0, 8) });

        var brightness = CreateEditorV041Slider("Brightness", -100, 100, 0);
        _editorBrightnessSlider = brightness.Slider;
        _editorBrightnessSlider.ValueChanged += EditorBaseAdjustment_Changed;
        content.Children.Add(brightness.Panel);

        var contrast = CreateEditorV041Slider("Contrast", -100, 100, 0);
        _editorContrastSlider = contrast.Slider;
        _editorContrastSlider.ValueChanged += EditorBaseAdjustment_Changed;
        content.Children.Add(contrast.Panel);

        var saturation = CreateEditorV041Slider("Saturation", -100, 100, 0);
        _editorSaturationSlider = saturation.Slider;
        _editorSaturationSlider.ValueChanged += EditorBaseAdjustment_Changed;
        content.Children.Add(saturation.Panel);

        var warmth = CreateEditorV041Slider("Warmth", -100, 100, 0);
        _editorWarmthSlider = warmth.Slider;
        _editorWarmthSlider.ValueChanged += EditorBaseAdjustment_Changed;
        content.Children.Add(warmth.Panel);

        var tint = CreateEditorV041Slider("Tint", -100, 100, 0);
        _editorTintSlider = tint.Slider;
        _editorTintSlider.ValueChanged += EditorBaseAdjustment_Changed;
        content.Children.Add(tint.Panel);

        var blur = CreateEditorV041Slider("Image blur", 0, 20, 0);
        _editorBlurSlider = blur.Slider;
        _editorBlurSlider.ValueChanged += EditorBaseAdjustment_Changed;
        content.Children.Add(blur.Panel);

        content.Children.Add(CreateSmallEditorButton("Reset Image Tone", EditorResetImageTone_Click));

        content.Children.Add(CreateEditorDivider());
        content.Children.Add(new TextBlock { Text = "CROP & OUTPUT", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("MutedText"), Margin = new Thickness(0, 0, 0, 8) });
        content.Children.Add(EditorHelpText("Choose an exact output size, then frame a non-destructive crop. Animated GIFs use the same crop on every frame."));

        _editorOutputPresetBox = new ComboBox { Height = 34 };
        foreach (string preset in new[] { "Original", "1920 × 1080", "1280 × 720", "1080 × 1080", "1080 × 1350", "Custom" })
            _editorOutputPresetBox.Items.Add(preset);
        _editorOutputPresetBox.SelectedIndex = 0;
        _editorOutputPresetBox.SelectionChanged += EditorOutputPreset_ChangedV060;
        content.Children.Add(CreateEditorField("Output preset", _editorOutputPresetBox));

        var dimensions = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        dimensions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        dimensions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        dimensions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _editorOutputWidthBox = new TextBox { Height = 32, Text = "1920", ToolTip = "Width" };
        _editorOutputHeightBox = new TextBox { Height = 32, Text = "1080", ToolTip = "Height" };
        _editorOutputWidthBox.LostFocus += EditorOutputSize_LostFocusV060;
        _editorOutputHeightBox.LostFocus += EditorOutputSize_LostFocusV060;
        dimensions.Children.Add(CreateEditorField("Width (px)", _editorOutputWidthBox));
        var heightField = CreateEditorField("Height (px)", _editorOutputHeightBox);
        Grid.SetColumn(heightField, 2);
        dimensions.Children.Add(heightField);
        content.Children.Add(dimensions);

        _editorOutputLockAspectCheck = new CheckBox
        {
            Content = "Lock aspect ratio while editing size",
            IsChecked = true,
            Margin = new Thickness(0, 0, 0, 8)
        };
        _editorOutputLockAspectCheck.Checked += EditorOutputAspectLock_ChangedV060;
        content.Children.Add(_editorOutputLockAspectCheck);

        _editorCropSummaryText = new TextBlock
        {
            Text = "Full frame",
            Foreground = (Brush)FindResource("MutedText"),
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        };
        content.Children.Add(_editorCropSummaryText);

        var cropButtons = new WrapPanel();
        _editorAdjustCropButton = CreateSmallEditorButton("Adjust Crop", EditorAdjustCrop_ClickV060);
        _editorResetCropButton = CreateSmallEditorButton("Reset Crop", EditorResetCrop_ClickV060);
        _editorAdjustCropButton.IsEnabled = _editorBaseOriginal is not null;
        _editorResetCropButton.IsEnabled = _editorBaseOriginal is not null;
        cropButtons.Children.Add(_editorAdjustCropButton);
        cropButtons.Children.Add(_editorResetCropButton);
        content.Children.Add(cropButtons);

        return WrapEditorToolPanel(content);
    }

    private FrameworkElement BuildEditorV041MarkupPanel()
    {
        var content = new StackPanel();
        content.Children.Add(EditorHelpText("Simple markup only: paint, erase, or place a text label. Undo and redo are always available at the top."));

        var tools = new WrapPanel();
        _editorPaintButton = CreateSmallEditorButton("Paint", EditorPaintTool_Click);
        _editorEraseButton = CreateSmallEditorButton("Erase", EditorEraseTool_Click);
        _editorTextButton = CreateSmallEditorButton("Text", EditorTextTool_Click);
        tools.Children.Add(_editorPaintButton);
        tools.Children.Add(_editorEraseButton);
        tools.Children.Add(_editorTextButton);
        content.Children.Add(tools);

        _editorPaintColorBox = new ComboBox { Height = 34 };
        foreach (string color in new[] { "White", "Black", "Red", "Yellow", "Green", "Blue", "Purple", "Orange" })
            _editorPaintColorBox.Items.Add(color);
        _editorPaintColorBox.SelectedIndex = 0;
        _editorPaintColorBox.SelectionChanged += (_, _) => UpdateEditorDrawingAttributes();
        content.Children.Add(CreateEditorField("Paint / text color", _editorPaintColorBox));

        var brush = CreateEditorV041Slider("Brush size", 1, 50, 5);
        _editorBrushSizeSlider = brush.Slider;
        _editorBrushSizeSlider.ValueChanged += (_, _) => UpdateEditorDrawingAttributes();
        content.Children.Add(brush.Panel);

        content.Children.Add(CreateSmallEditorButton("Clear Markup", EditorClearMarkup_Click));
        return WrapEditorToolPanel(content);
    }

    private FrameworkElement BuildEditorV041ExportPanel()
    {
        var content = new StackPanel();
        content.Children.Add(EditorHelpText("Export uses the crop and exact output size selected in Image & Canvas. GIF export renders the same chat, tone, crop and markup across every animation frame."));

        var copy = CreateSmallEditorButton("Copy Current Frame", EditorCopyImageV060_Click);
        copy.HorizontalAlignment = HorizontalAlignment.Stretch;
        content.Children.Add(copy);

        var fullscreen = CreateSmallEditorButton("Full Screen Preview", EditorFullscreenPreview_Click);
        fullscreen.HorizontalAlignment = HorizontalAlignment.Stretch;
        content.Children.Add(fullscreen);

        var exportPng = CreateSmallEditorButton("Export PNG", EditorExportPngV060_Click);
        exportPng.HorizontalAlignment = HorizontalAlignment.Stretch;
        content.Children.Add(exportPng);

        _editorExportGifButton = CreateSmallEditorButton("Export GIF", EditorExportGifV060_Click);
        _editorExportGifButton.Style = (Style)FindResource("PrimaryButton");
        _editorExportGifButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        _editorExportGifButton.IsEnabled = EditorHasAnimatedGifV060;
        content.Children.Add(_editorExportGifButton);

        content.Children.Add(EditorSubtleNote("PNG captures the currently displayed frame. GIF preserves the animation and applies the same edit settings to every frame."));
        return WrapEditorToolPanel(content);
    }
}
