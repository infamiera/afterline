// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
namespace Afterline.Studio;
public partial class StudioWorkspace
{
    private bool _editorExplorerDropV091Configured;
    private void ConfigureEditorExplorerDropV091()
    {
        if (_editorExplorerDropV091Configured || _editorPage is null)
            return;

        _editorExplorerDropV091Configured = true;
        _editorPage.AllowDrop = true;
        _editorPage.PreviewDragOver += EditorExplorerDragOverV091;
        _editorPage.PreviewDrop += EditorExplorerDropV091;
        if (_editorPreviewScroll is not null)
        {
            _editorPreviewScroll.AllowDrop = true;
            _editorPreviewScroll.PreviewDragOver += EditorExplorerDragOverV091;
            _editorPreviewScroll.PreviewDrop += EditorExplorerDropV091;
        }
    }

    private void EditorExplorerDragOverV091(object sender, DragEventArgs e)
    {
        // Internal layer rows have their own reorder handlers further down the route.
        if(IsEditorLayerRowDrag(e))return;
        e.Effects = DroppedFilesV050(e, ".png", ".jpg", ".jpeg", ".bmp", ".gif").Count == 0
            ? DragDropEffects.None
            : DragDropEffects.Copy;
        e.Handled = true;
    }

    private void EditorExplorerDropV091(object sender, DragEventArgs e)
    {
        // Internal layer rows have their own reorder handlers further down the route.
        if(IsEditorLayerRowDrag(e))return;
        IReadOnlyList<string> paths = DroppedFilesV050(e, ".png", ".jpg", ".jpeg", ".bmp", ".gif");
        Point dropPoint = _editorComposition is null
            ? new Point(double.NaN, double.NaN)
            : e.GetPosition(_editorComposition);
        e.Handled = true;
        if (paths.Count > 0)
            ImportDroppedEditorImagesV078(paths, dropPoint);
    }

    private bool IsEditorLayerRowDrag(DragEventArgs e)
        => _editorLayerListV067 is not null && e.Data.GetDataPresent(EditorLayerDragFormatV069) &&
           ReferenceEquals(FindVisualParentCanary<System.Windows.Controls.ListBox>(e.OriginalSource as DependencyObject),_editorLayerListV067);

    private static string? DroppedFileV050(DragEventArgs e, params string[] extensions)
        => DroppedFilesV050(e, extensions).FirstOrDefault();

    private static IReadOnlyList<string> DroppedFilesV050(DragEventArgs e, params string[] extensions)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetData(DataFormats.FileDrop) is not string[] files)
            return Array.Empty<string>();
        return files
            .Where(path => File.Exists(path) && extensions.Any(ext => string.Equals(Path.GetExtension(path), ext, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
    }

}
