// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Afterline;

// Sidebar entries: a small icon (Windows' own Segoe Fluent Icons font, Segoe MDL2 Assets on older Windows) in a fixed-width column,
// then the name, so every label starts at the same x position. The icon takes the button's text colour.
internal sealed partial class PrivateCaptureWindow
{
    internal static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets, Segoe UI Symbol");
    internal const double NavIconColumn = 26;

    internal const string GlyphLiveFeed = "", GlyphStudio = "", GlyphReader = "", GlyphBookmarks = "", GlyphSettings = "",
        GlyphScreenshots = "", GlyphLogsFolder = "";

    internal static UIElement NavContent(string glyph, string text)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NavIconColumn) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = new TextBlock { Text = glyph, FontFamily = IconFont, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(label, 1);
        grid.Children.Add(icon); grid.Children.Add(label);
        return grid;
    }

    // A sidebar button built by AddButton: drop the content-button size and use the navigation style, with an icon.
    private void MakeNav(Button button, string glyph, string text)
    {
        button.ClearValue(FrameworkElement.HeightProperty);
        button.ClearValue(Control.PaddingProperty);
        button.Style = (Style)FindResource("NavButton");
        button.Content = NavContent(glyph, text);
    }
}
