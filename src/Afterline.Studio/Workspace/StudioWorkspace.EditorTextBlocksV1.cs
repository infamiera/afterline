// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Afterline.Services;

namespace Afterline.Studio;

// Batch B and C: hex entry and recent colors for chat colors, and per-block style for extra text blocks
// (font size, width, line spacing, whole-block color, per-line colors).
public partial class StudioWorkspace
{
    private const int RecentColorLimitV1 = 8;
    private readonly List<Color> _editorRecentColorsV1 = new();
    private readonly List<WrapPanel> _editorRecentHostsV1 = new();

    private Slider? _editorBlockFontSizeV1, _editorBlockWidthV1, _editorBlockSpacingV1;
    private ListBox? _editorBlockLineListV1;
    private TextBlock? _editorBlockHintV1;
    private bool _editorBlockUiUpdatingV1;
    private ComboBox? _editorBlockFontBoxV1, _editorBlockAlignBoxV1, _editorBlockStrokeBoxV1, _editorBlockStrokeColorBoxV1, _editorBlockShadowBoxV1, _editorBlockShadowColorBoxV1;
    private Slider? _editorBlockStrokeWidthV1;
    private const string SameAsMainV1 = "Same as main chat";
    private static readonly string[] BlockEffectColorNamesV1 = { "Black", "White", "Blue", "Yellow", "Green", "Purple", "Orange", "Red" };

    internal IReadOnlyList<Color> RecentColorsV1 => _editorRecentColorsV1;

    // "#RGB", "#RRGGBB" or "#AARRGGBB", with or without the leading '#'.
    internal static bool TryParseHexColorV1(string? text, out Color color)
    {
        color = default;
        string value = (text ?? string.Empty).Trim();
        if (value.StartsWith('#')) value = value[1..];
        if (value.Length is not (3 or 6 or 8) || !value.All(Uri.IsHexDigit)) return false;
        if (value.Length == 3) value = string.Concat(value.Select(c => new string(c, 2)));
        uint number = uint.Parse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        color = value.Length == 8
            ? Color.FromArgb((byte)(number >> 24), (byte)(number >> 16), (byte)(number >> 8), (byte)number)
            : Color.FromRgb((byte)(number >> 16), (byte)(number >> 8), (byte)number);
        return true;
    }

    internal static string FormatHexColorV1(Color color)
        => color.A == 255 ? $"#{color.R:X2}{color.G:X2}{color.B:X2}" : $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";

    private void RememberRecentColorV1(Color color)
    {
        _editorRecentColorsV1.Remove(color);
        _editorRecentColorsV1.Insert(0, color);
        while (_editorRecentColorsV1.Count > RecentColorLimitV1) _editorRecentColorsV1.RemoveAt(_editorRecentColorsV1.Count - 1);
        foreach (WrapPanel host in _editorRecentHostsV1.ToArray()) RebuildRecentSwatchesV1(host);
    }

    private readonly Dictionary<WrapPanel, Action<Color>> _editorRecentAppliersV1 = new();

    private void RebuildRecentSwatchesV1(WrapPanel host)
    {
        host.Children.Clear();
        if (!_editorRecentAppliersV1.TryGetValue(host, out Action<Color>? apply)) return;
        foreach (Color color in _editorRecentColorsV1)
        {
            Color captured = color;
            var swatch = new Button
            {
                Width = 22, Height = 22, Margin = new Thickness(0, 0, 5, 5), Padding = new Thickness(0),
                Background = new SolidColorBrush(color), BorderBrush = (Brush)FindResource("Border"), BorderThickness = new Thickness(1),
                ToolTip = FormatHexColorV1(color)
            };
            swatch.Click += (_, _) => apply(captured);
            host.Children.Add(swatch);
        }
    }

    // Hex entry plus recent colors. With includeAutoAndCustom it also shows Use Auto and Custom Color… buttons.
    private FrameworkElement BuildColorChooserV1(Action<Color?> apply, bool includeAutoAndCustom)
    {
        var root = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        if (includeAutoAndCustom)
        {
            var buttons = new WrapPanel();
            buttons.Children.Add(CreateSmallEditorButton("Use Auto", (_, _) => apply(null)));
            buttons.Children.Add(CreateSmallEditorButton("Custom Color…", (_, _) =>
            {
                using var dialog = new System.Windows.Forms.ColorDialog { FullOpen = true, AnyColor = true, Color = System.Drawing.Color.White };
                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                Color picked = Color.FromArgb(dialog.Color.A, dialog.Color.R, dialog.Color.G, dialog.Color.B);
                RememberRecentColorV1(picked);
                apply(picked);
            }));
            root.Children.Add(buttons);
        }

        var hexRow = new DockPanel { Margin = new Thickness(0, 4, 0, 0), LastChildFill = true };
        var hexBox = new TextBox { Text = "#", MinWidth = 96, Padding = new Thickness(6, 4, 6, 4), ToolTip = "Hex color" };
        var applyHex = CreateSmallEditorButton("Apply Hex", (_, _) =>
        {
            if (!TryParseHexColorV1(hexBox.Text, out Color parsed))
            {
                SetEditorStatus("Enter a hex color such as #FF8800, #F80 or #80FF8800.");
                return;
            }
            RememberRecentColorV1(parsed);
            apply(parsed);
        });
        DockPanel.SetDock(applyHex, Dock.Right);
        hexRow.Children.Add(applyHex);
        hexRow.Children.Add(hexBox);
        root.Children.Add(hexRow);

        var recents = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        _editorRecentHostsV1.Add(recents);
        _editorRecentAppliersV1[recents] = color => apply(color);
        RebuildRecentSwatchesV1(recents);
        root.Children.Add(recents);
        return root;
    }

    // ---- Main chat: hex/recent colors use the same targets as the legend chips and custom color. ----
    private void ApplyMainChatChooserColorV1(Color? color)
    {
        if (color is Color value) ApplyEditorChatLegendColorV091(value, "custom color");
        else EditorUseAutoLineColor_Click(this, new RoutedEventArgs());
    }

    // ---- Extra text blocks ----
    private Dictionary<int, Color> BuildBlockColorOverridesV1(CanaryChatLayer layer, string input, bool showTimestamps)
    {
        var map = new Dictionary<int, Color>(layer.LineColors);
        if (layer.TextColor is Color whole)
            foreach (EditorChatLine line in UnifiedChatFormatter.FormatLines(input, showTimestamps, new Dictionary<int, Color>()))
                map.TryAdd(line.SourceIndex, whole);
        return map;
    }

    private void BuildBlockStyleControlsV1(Panel host)
    {
        host.Children.Add(CreateEditorDivider());
        host.Children.Add(EditorSubtleNote("Block style — each additional block can differ from the main chat."));
        var size = CreateEditorV041Slider("Block font size", 8, 64, 18, 1);
        _editorBlockFontSizeV1 = size.Slider;
        var width = CreateEditorV041Slider("Block width", 320, 1600, 900, 10);
        _editorBlockWidthV1 = width.Slider;
        var spacing = CreateEditorV041Slider("Block line spacing", -4, 40, 1, 1);
        _editorBlockSpacingV1 = spacing.Slider;
        foreach (Slider slider in new[] { _editorBlockFontSizeV1, _editorBlockWidthV1, _editorBlockSpacingV1 })
            slider.ValueChanged += (_, _) => ApplyBlockSizingV1();
        host.Children.Add(size.Panel);
        host.Children.Add(width.Panel);
        host.Children.Add(spacing.Panel);
        _editorBlockFontBoxV1 = NewBlockComboV1(EditorFontChoicesV071.Select(font => font.Label), ApplyBlockLookV1);
        host.Children.Add(CreateEditorField("Block font", _editorBlockFontBoxV1));
        _editorBlockAlignBoxV1 = NewBlockComboV1(new[] { "Left", "Center", "Right" }, ApplyBlockLookV1);
        host.Children.Add(CreateEditorField("Block alignment", _editorBlockAlignBoxV1));
        _editorBlockStrokeBoxV1 = NewBlockComboV1(new[] { "On", "Off" }, ApplyBlockLookV1);
        host.Children.Add(CreateEditorField("Block stroke", _editorBlockStrokeBoxV1));
        var strokeWidth = CreateEditorV041Slider("Block stroke width", 0.5, 5, 1, 0.5);
        _editorBlockStrokeWidthV1 = strokeWidth.Slider;
        _editorBlockStrokeWidthV1.ValueChanged += (_, _) => ApplyBlockLookV1();
        host.Children.Add(strokeWidth.Panel);
        _editorBlockStrokeColorBoxV1 = NewBlockComboV1(BlockEffectColorNamesV1, ApplyBlockLookV1);
        host.Children.Add(CreateEditorField("Block stroke color", _editorBlockStrokeColorBoxV1));
        _editorBlockShadowBoxV1 = NewBlockComboV1(new[] { "On", "Off" }, ApplyBlockLookV1);
        host.Children.Add(CreateEditorField("Block shadow", _editorBlockShadowBoxV1));
        _editorBlockShadowColorBoxV1 = NewBlockComboV1(BlockEffectColorNamesV1, ApplyBlockLookV1);
        host.Children.Add(CreateEditorField("Block shadow color", _editorBlockShadowColorBoxV1));
        host.Children.Add(CreateSmallEditorButton("Match Main Chat", (_, _) => ResetBlockStyleV1()));

        _editorBlockLineListV1 = new ListBox
        {
            MinHeight = 70, MaxHeight = 160, Margin = new Thickness(0, 8, 0, 0),
            BorderBrush = (Brush)FindResource("Border"), BorderThickness = new Thickness(1),
            Background = (Brush)FindResource("Bg"), Padding = new Thickness(4)
        };
        host.Children.Add(_editorBlockLineListV1);
        _editorBlockHintV1 = new TextBlock
        {
            Foreground = (Brush)FindResource("MutedText"), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
            Text = "Highlight text in the block to color just that text, choose a line to color that line, or select neither to color the whole block."
        };
        host.Children.Add(_editorBlockHintV1);
        host.Children.Add(BuildColorChooserV1(ApplyBlockColorV1, includeAutoAndCustom: true));
    }

    private void ApplyBlockSizingV1()
    {
        CanaryChatLayer? layer = _editorSelectedExtraChatCanary;
        if (_editorBlockUiUpdatingV1 || layer is null) return;
        layer.FontSize = _editorBlockFontSizeV1?.Value;
        layer.Width = _editorBlockWidthV1?.Value;
        layer.LineSpacing = _editorBlockSpacingV1?.Value;
        MarkStudioChanged();
        ScheduleEditorChatRender();
    }

    private void ResetBlockStyleV1()
    {
        CanaryChatLayer? layer = _editorSelectedExtraChatCanary;
        if (layer is null) return;
        layer.FontSize = layer.Width = layer.LineSpacing = null;
        layer.TextColor = null;
        layer.LineColors.Clear();
        layer.TextRanges.Clear();
        layer.FontLabel = null; layer.Alignment = null; layer.StrokeEnabled = null; layer.StrokeWidth = null;
        layer.StrokeColor = null; layer.ShadowEnabled = null; layer.ShadowColor = null;
        RefreshBlockStyleUiV1();
        MarkStudioChanged();
        ScheduleEditorChatRender();
        SetEditorStatus("This block now matches the main chat style.");
    }

    private void ApplyBlockColorV1(Color? color)
    {
        CanaryChatLayer? layer = _editorSelectedExtraChatCanary;
        if (layer is null) { SetEditorStatus("Add or select a chat block first."); return; }
        if (_editorExtraChatInputCanary is { SelectionLength: > 0 })
        {
            ApplyBlockRangeColorV1(layer, color);
            return;
        }
        int? line = (_editorBlockLineListV1?.SelectedItem as EditorLineChoice)?.SourceIndex;
        if (line is int index)
        {
            if (color is Color c) layer.LineColors[index] = c; else layer.LineColors.Remove(index);
        }
        else
        {
            layer.TextColor = color;
            if (color is null) { layer.LineColors.Clear(); layer.TextRanges.Clear(); }
        }
        MarkStudioChanged();
        ScheduleEditorChatRender();
        RefreshBlockStyleUiV1();
        SetEditorStatus(color is null ? "Returned to automatic coloring." : $"Applied {FormatHexColorV1(color.Value)}.");
    }

    internal void RefreshBlockStyleUiV1()
    {
        CanaryChatLayer? layer = _editorSelectedExtraChatCanary;
        if (_editorBlockFontSizeV1 is null || _editorBlockWidthV1 is null || _editorBlockSpacingV1 is null || _editorBlockLineListV1 is null) return;
        _editorBlockUiUpdatingV1 = true;
        try
        {
            _editorBlockFontSizeV1.Value = layer?.FontSize ?? _editorFontSizeSlider?.Value ?? 18;
            _editorBlockWidthV1.Value = layer?.Width ?? _editorChatWidthSlider?.Value ?? 900;
            _editorBlockSpacingV1.Value = layer?.LineSpacing ?? _editorLineSpacingSlider?.Value ?? 1;
            SetBlockComboV1(_editorBlockFontBoxV1, layer?.FontLabel);
            SetBlockComboV1(_editorBlockAlignBoxV1, layer?.Alignment?.ToString());
            SetBlockComboV1(_editorBlockStrokeBoxV1, layer?.StrokeEnabled is bool strokeOn ? (strokeOn ? "On" : "Off") : null);
            SetBlockComboV1(_editorBlockShadowBoxV1, layer?.ShadowEnabled is bool shadowOn ? (shadowOn ? "On" : "Off") : null);
            SetBlockComboV1(_editorBlockStrokeColorBoxV1, BlockColorNameV1(layer?.StrokeColor));
            SetBlockComboV1(_editorBlockShadowColorBoxV1, BlockColorNameV1(layer?.ShadowColor));
            if (_editorBlockStrokeWidthV1 is not null) _editorBlockStrokeWidthV1.Value = layer?.StrokeWidth ?? Math.Max(0.5, _editorStrokeWidthSlider?.Value ?? 1);
            int? selected = (_editorBlockLineListV1.SelectedItem as EditorLineChoice)?.SourceIndex;
            _editorBlockLineListV1.Items.Clear();
            if (layer is not null && !string.IsNullOrWhiteSpace(layer.Text))
                foreach (EditorChatLine line in UnifiedChatFormatter.FormatLines(layer.Text, _editorShowTimestampsCheck?.IsChecked == true, layer.LineColors))
                {
                    if (string.IsNullOrWhiteSpace(line.PlainText)) continue;
                    var choice = new EditorLineChoice(line.SourceIndex, line.PlainText, line.AutoStyle);
                    _editorBlockLineListV1.Items.Add(choice);
                    if (selected == line.SourceIndex) _editorBlockLineListV1.SelectedItem = choice;
                }
        }
        finally { _editorBlockUiUpdatingV1 = false; }
    }

    // ---- block look: font, alignment, stroke and shadow (null = same as main chat) ----
    private ComboBox NewBlockComboV1(IEnumerable<string> items, Action onChanged)
    {
        var box = new ComboBox { Height = 30 };
        box.Items.Add(SameAsMainV1);
        foreach (string item in items) box.Items.Add(item);
        box.SelectedIndex = 0;
        box.SelectionChanged += (_, _) => { if (!_editorBlockUiUpdatingV1) onChanged(); };
        return box;
    }

    private static void SetBlockComboV1(ComboBox? box, string? value)
    {
        if (box is null) return;
        int index = value is null ? 0 : box.Items.IndexOf(value);
        box.SelectedIndex = index < 0 ? 0 : index;
    }

    private static string? BlockColorNameV1(Color? color)
    {
        if (color is not Color c) return null;
        foreach (string name in BlockEffectColorNamesV1)
            if (ResolveEditorEffectColor(name, Colors.Transparent) == c) return name;
        return null;
    }

    private static string? BlockComboValueV1(ComboBox? box)
        => box is { SelectedIndex: > 0 } ? box.SelectedItem?.ToString() : null;

    private void ApplyBlockLookV1()
    {
        CanaryChatLayer? layer = _editorSelectedExtraChatCanary;
        if (_editorBlockUiUpdatingV1 || layer is null) return;
        layer.FontLabel = BlockComboValueV1(_editorBlockFontBoxV1);
        layer.Alignment = BlockComboValueV1(_editorBlockAlignBoxV1) switch
        {
            "Left" => TextAlignment.Left, "Center" => TextAlignment.Center, "Right" => TextAlignment.Right, _ => null
        };
        layer.StrokeEnabled = BlockComboValueV1(_editorBlockStrokeBoxV1) switch { "On" => true, "Off" => false, _ => null };
        layer.ShadowEnabled = BlockComboValueV1(_editorBlockShadowBoxV1) switch { "On" => true, "Off" => false, _ => null };
        string? strokeName = BlockComboValueV1(_editorBlockStrokeColorBoxV1), shadowName = BlockComboValueV1(_editorBlockShadowColorBoxV1);
        layer.StrokeColor = strokeName is null ? null : ResolveEditorEffectColor(strokeName, Colors.Black);
        layer.ShadowColor = shadowName is null ? null : ResolveEditorEffectColor(shadowName, Colors.Black);
        if (layer.StrokeEnabled == true && _editorBlockStrokeWidthV1 is not null) layer.StrokeWidth = _editorBlockStrokeWidthV1.Value;
        MarkStudioChanged();
        ScheduleEditorChatRender();
    }

    // ---- colors for highlighted text inside a block ----
    private void ApplyBlockRangeColorV1(CanaryChatLayer layer, Color? color)
    {
        TextBox input = _editorExtraChatInputCanary!;
        int selectionStart = input.SelectionStart, selectionLength = input.SelectionLength;
        IReadOnlyList<EditorTextColorOverride> selected = GetSelectedTextRangesV071(color ?? EditorChatFormatter.White, input);
        string[] lines = NormalizeEditorTextV071(layer.Text).Split('\n');
        foreach (EditorTextColorOverride range in selected)
        {
            RemoveBlockRangeOverlapV1(layer, lines, range.SourceIndex, range.Start, range.End);
            if (color is Color value) layer.TextRanges.Add(range with { Color = value });
        }
        layer.TextRanges.Sort((left, right) =>
        {
            int line = left.SourceIndex.CompareTo(right.SourceIndex);
            return line != 0 ? line : left.Start.CompareTo(right.Start);
        });
        MarkStudioChanged();
        ScheduleEditorChatRender();
        input.SelectionStart = selectionStart;
        input.SelectionLength = selectionLength;
        SetEditorStatus(color is null ? "Returned the highlighted text to automatic coloring." : "Applied a color to the highlighted text.");
    }

    private static void RemoveBlockRangeOverlapV1(CanaryChatLayer layer, string[] lines, int sourceIndex, int start, int end)
    {
        for (int i = layer.TextRanges.Count - 1; i >= 0; i--)
        {
            EditorTextColorOverride existing = layer.TextRanges[i];
            if (existing.SourceIndex != sourceIndex || existing.End <= start || existing.Start >= end) continue;
            layer.TextRanges.RemoveAt(i);
            if (sourceIndex < 0 || sourceIndex >= lines.Length) continue;
            string line = lines[sourceIndex];
            if (existing.Start < start && start <= line.Length)
                layer.TextRanges.Add(new EditorTextColorOverride(sourceIndex, existing.Start, start - existing.Start, line.Substring(existing.Start, start - existing.Start), existing.Color));
            if (existing.End > end && existing.End <= line.Length)
                layer.TextRanges.Add(new EditorTextColorOverride(sourceIndex, end, existing.End - end, line.Substring(end, existing.End - end), existing.Color));
        }
    }

    // Drop colors that no longer fit the block's text after it was edited or loaded.
    private void PruneBlockStyleV1(CanaryChatLayer layer)
    {
        string[] lines = NormalizeEditorTextV071(layer.Text).Split('\n');
        layer.TextRanges.RemoveAll(range =>
            range.SourceIndex < 0 || range.SourceIndex >= lines.Length || range.Start < 0 || range.Length <= 0 ||
            range.End > lines[range.SourceIndex].Length ||
            !string.Equals(lines[range.SourceIndex].Substring(range.Start, range.Length), range.Text, StringComparison.Ordinal));
        foreach (int key in layer.LineColors.Keys.Where(key => key < 0 || key >= lines.Length).ToArray())
            layer.LineColors.Remove(key);
    }

    // ---- project save/restore helpers ----
    private static EditorProjectLineColorV071? ToProjectColorV1(Color? color)
        => color is Color c ? new EditorProjectLineColorV071(0, c.A, c.R, c.G, c.B) : null;

    private static Color? FromProjectColorV1(EditorProjectLineColorV071? value)
        => value is null ? null : Color.FromArgb(value.Alpha, value.Red, value.Green, value.Blue);

    private void RestoreBlockStyleV1(CanaryChatLayer layer, EditorProjectChatLayerDataV067 chat)
    {
        layer.FontSize = chat.FontSize is double fontSize ? Math.Clamp(fontSize, 8, 96) : null;
        layer.Width = chat.Width is double blockWidth ? Math.Clamp(blockWidth, 320, 4000) : null;
        layer.LineSpacing = chat.LineSpacing is double spacing ? Math.Clamp(spacing, -10, 100) : null;
        layer.TextColor = FromProjectColorV1(chat.TextColor);
        layer.LineColors.Clear();
        foreach (EditorProjectLineColorV071 lineColor in chat.LineColors ?? Array.Empty<EditorProjectLineColorV071>())
            if (lineColor is not null && lineColor.SourceIndex >= 0)
                layer.LineColors[lineColor.SourceIndex] = Color.FromArgb(lineColor.Alpha, lineColor.Red, lineColor.Green, lineColor.Blue);
        layer.FontLabel = chat.FontLabel is string label && EditorFontChoicesV071.Any(font => string.Equals(font.Label, label, StringComparison.OrdinalIgnoreCase)) ? label : null;
        layer.Alignment = Enum.TryParse(chat.Alignment, out TextAlignment alignment) && alignment is TextAlignment.Left or TextAlignment.Center or TextAlignment.Right ? alignment : null;
        layer.StrokeEnabled = chat.StrokeEnabled;
        layer.StrokeWidth = chat.StrokeWidth is double strokeWidth ? Math.Clamp(strokeWidth, 0, 5) : null;
        layer.StrokeColor = FromProjectColorV1(chat.StrokeColor);
        layer.ShadowEnabled = chat.ShadowEnabled;
        layer.ShadowColor = FromProjectColorV1(chat.ShadowColor);
        layer.TextRanges.Clear();
        foreach (EditorProjectTextColorV071 range in chat.TextRanges ?? Array.Empty<EditorProjectTextColorV071>())
            if (range is not null && range.SourceIndex >= 0 && range.Start >= 0 && range.Length > 0 && !string.IsNullOrEmpty(range.Text))
                layer.TextRanges.Add(new EditorTextColorOverride(range.SourceIndex, range.Start, range.Length, range.Text, Color.FromArgb(range.Alpha, range.Red, range.Green, range.Blue)));
        PruneBlockStyleV1(layer);
    }
}
