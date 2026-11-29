// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Afterline.Services;

namespace Afterline;

// Settings > Capture and display > Highlight words: names and words the Log Reader draws on a soft background.
internal sealed partial class PrivateCaptureWindow
{
    private List<string> _highlightWords = new();
    private bool _highlightSaveBlocked;
    private TextBox? _highlightBox;

    internal IReadOnlyList<string> HighlightWords => _highlightWords;

    private void InitializeHighlights()
    {
        if (_leanSession.PrivateProfile is not { } profile) return;
        _highlightWords = HighlightPreference.Load(profile, out string warning);
        if (warning.Length != 0) { _highlightSaveBlocked = true; ShowNotice(warning); }
        HighlightPreference.Apply(_highlightWords);
    }

    // Returns false when the words could not be saved (they still apply for this launch).
    internal bool SetHighlightWords(string? text)
    {
        _highlightWords = HighlightPreference.Parse(text);
        HighlightPreference.Apply(_highlightWords);
        if (_highlightBox is not null) _highlightBox.Text = string.Join(", ", _highlightWords);
        RefreshReaderHighlights();
        if (_highlightSaveBlocked || _leanSession.PrivateProfile is not { } profile) return false;
        try { HighlightPreference.Save(profile, _highlightWords); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { ShowNotice("The highlight words could not be saved."); return false; }
    }

    private void RefreshReaderHighlights()
    {
        if (_leanClosing) return;
        ConfigureList(_readerList, true);
        CollectionViewSource.GetDefaultView(_reader).Refresh();
    }

    private FrameworkElement BuildHighlightBox()
    {
        _highlightBox = new TextBox
        {
            Width = 300, Height = ButtonHeight, Padding = new Thickness(8, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center,
            Text = string.Join(", ", _highlightWords), MaxLength = 600, ToolTip = "Highlight words"
        };
        _highlightBox.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; SetHighlightWords(_highlightBox.Text); } };
        _highlightBox.LostKeyboardFocus += (_, _) => { if (!string.Equals(string.Join(", ", HighlightPreference.Parse(_highlightBox.Text)), string.Join(", ", _highlightWords), StringComparison.Ordinal)) SetHighlightWords(_highlightBox.Text); };
        return _highlightBox;
    }
}
