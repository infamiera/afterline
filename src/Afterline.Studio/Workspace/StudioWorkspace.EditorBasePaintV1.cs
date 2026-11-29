// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Afterline.Studio;

// Paint and erase directly on the Base Image (still images), plus blank paint layers.
// Undo stores only the 64-pixel tiles a stroke touched, never a copy of the whole base.
public partial class StudioWorkspace
{
    private const int BasePaintTileV1 = 64;
    private const int BasePaintHistoryLimitV1 = 40;
    private const long PaintLayerPixelCapV1 = 64L * 1024 * 1024;
    private const long ProjectPixelCapV1 = 128L * 1024 * 1024;

    private sealed class BasePaintEditV1
    {
        public long Sequence;
        public string Description = string.Empty;
        public string? MediaPath;
        public Guid DocumentId;
        public int Width, Height;
        public readonly Dictionary<(int X, int Y), byte[]> Tiles = new();
    }

    private readonly Stack<BasePaintEditV1> _editorBasePaintUndoV1 = new();
    private readonly Stack<BasePaintEditV1> _editorBasePaintRedoV1 = new();
    private bool _editorPaintTargetBaseV1;
    private long _editorPixelEditRevisionV1;
    private WriteableBitmap? _editorBasePaintBitmapV1;
    private BasePaintEditV1? _editorBasePaintStrokeV1;
    private bool _editorBaseStrokeActiveV1;
    private bool _editorBaseStrokeErasesV1;
    private Point _editorBasePaintLastV1;
    private Button? _editorPaintTargetLayerButtonV1;
    private Button? _editorPaintTargetBaseButtonV1;

    internal int BasePaintUndoCountV1 => _editorBasePaintUndoV1.Count;
    internal int BasePaintLastEditTileCountV1 => _editorBasePaintUndoV1.Count == 0 ? 0 : _editorBasePaintUndoV1.Peek().Tiles.Count;

    private void SetPaintTargetV1(bool baseTarget)
    {
        _editorPaintTargetBaseV1 = baseTarget;
        Brush raised = (Brush)FindResource("Raised");
        Brush accent = (Brush)FindResource("Accent");
        if (_editorPaintTargetLayerButtonV1 is not null) _editorPaintTargetLayerButtonV1.Background = baseTarget ? raised : accent;
        if (_editorPaintTargetBaseButtonV1 is not null) _editorPaintTargetBaseButtonV1.Background = baseTarget ? accent : raised;
        SetEditorStatus(baseTarget
            ? "Painting on the Base Image (still images only)."
            : "Painting on the selected image layer.");
    }

    // Returns false and explains why when the base cannot be painted right now.
    private bool CanPaintBaseV1(out string reason)
    {
        reason = string.Empty;
        if (_editorBaseOriginal is null) { reason = "Load or create a base image before painting on it."; return false; }
        if (EditorHasAnimatedGifV060) { reason = "Painting on the Base Image works for still images; animated GIF bases are not supported yet."; return false; }
        if (_editorFilterPreviewCanary is not null && ReferenceEquals(_editorBaseOriginal, _editorFilterPreviewCanary))
        { reason = "Apply or revert the pending filter preview before painting on the Base Image."; return false; }
        return true;
    }

    private WriteableBitmap EnsureBasePaintBitmapV1()
    {
        BitmapSource source = _editorFilterCommittedCanary ?? _editorBaseOriginal!;
        if (_editorBasePaintBitmapV1 is not null &&
            ReferenceEquals(_editorBaseOriginal, _editorBasePaintBitmapV1) &&
            ReferenceEquals(source, _editorBasePaintBitmapV1))
            return _editorBasePaintBitmapV1;

        BitmapSource ready = source.Format == PixelFormats.Pbgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
        var working = new WriteableBitmap(ready);
        _editorBasePaintBitmapV1 = working;
        _editorBaseOriginal = working;
        _editorFilterCommittedCanary = working;
        _editorFilterPreviewCanary = null;
        _editorFilterTrackedMediaCanary = _editorLoadedMediaPath;
        // Painting turns a blank canvas into real content.
        _editorSyntheticBaseV081 = false;
        ApplyEditorImageAdjustments();
        return working;
    }

    private bool TryBeginBasePaintStrokeV1(Point point, bool erase)
    {
        if (!CanPaintBaseV1(out string reason)) { SetEditorStatus(reason); return false; }
        WriteableBitmap bitmap = EnsureBasePaintBitmapV1();
        if (point.X < 0 || point.Y < 0 || point.X >= bitmap.PixelWidth || point.Y >= bitmap.PixelHeight) return false;

        _editorBasePaintStrokeV1 = new BasePaintEditV1
        {
            Description = erase ? "base erasing" : "base painting",
            MediaPath = _editorLoadedMediaPath,
            DocumentId = _studioDocument.Snapshot().DocumentId,
            Width = bitmap.PixelWidth,
            Height = bitmap.PixelHeight
        };
        _editorBaseStrokeActiveV1 = true;
        _editorBaseStrokeErasesV1 = erase;
        _editorBasePaintLastV1 = point;
        _editorPixelEditRevisionV1++;
        MarkStudioChanged();
        StampBasePaintV1(bitmap, point);
        return true;
    }

    private void ContinueBasePaintStrokeV1(Point point)
    {
        WriteableBitmap? bitmap = _editorBasePaintBitmapV1;
        if (!_editorBaseStrokeActiveV1 || bitmap is null) return;
        double brush = Math.Max(1, _editorLayerBrushSizeV068?.Value ?? _settings.Editor.BrushSize);
        double distance = (point - _editorBasePaintLastV1).Length;
        int steps = Math.Max(1, (int)Math.Ceiling(distance / Math.Max(1, brush * 0.22)));
        Point start = _editorBasePaintLastV1;
        for (int i = 1; i <= steps; i++)
        {
            double t = i / (double)steps;
            StampBasePaintV1(bitmap, new Point(start.X + (point.X - start.X) * t, start.Y + (point.Y - start.Y) * t));
        }
        _editorBasePaintLastV1 = point;
    }

    private void EndBasePaintStrokeV1()
    {
        BasePaintEditV1? edit = _editorBasePaintStrokeV1;
        _editorBaseStrokeActiveV1 = false;
        _editorBasePaintStrokeV1 = null;
        if (edit is null || edit.Tiles.Count == 0) return;
        edit.Sequence = NextEditorHistorySequenceV081();
        _editorBasePaintUndoV1.Push(edit);
        if (_editorBasePaintUndoV1.Count > BasePaintHistoryLimitV1)
        {
            BasePaintEditV1[] keep = _editorBasePaintUndoV1.Take(BasePaintHistoryLimitV1).Reverse().ToArray();
            _editorBasePaintUndoV1.Clear();
            foreach (BasePaintEditV1 entry in keep) _editorBasePaintUndoV1.Push(entry);
        }
        ClearAllEditorRedoV081();
        _editorPixelEditRevisionV1++;
        MarkStudioChanged();
    }

    private void StampBasePaintV1(WriteableBitmap bitmap, Point center)
    {
        BasePaintEditV1? edit = _editorBasePaintStrokeV1;
        if (edit is null) return;
        double brush = Math.Max(1, _editorLayerBrushSizeV068?.Value ?? _settings.Editor.BrushSize);
        double radius = Math.Max(0.6, brush * 0.5);
        int minX = Math.Max(0, (int)Math.Floor(center.X - radius - 1));
        int maxX = Math.Min(bitmap.PixelWidth - 1, (int)Math.Ceiling(center.X + radius + 1));
        int minY = Math.Max(0, (int)Math.Floor(center.Y - radius - 1));
        int maxY = Math.Min(bitmap.PixelHeight - 1, (int)Math.Ceiling(center.Y + radius + 1));
        if (minX > maxX || minY > maxY) return;

        // Keep the original pixels of every tile this stroke touches, once, for undo.
        for (int ty = minY / BasePaintTileV1; ty <= maxY / BasePaintTileV1; ty++)
            for (int tx = minX / BasePaintTileV1; tx <= maxX / BasePaintTileV1; tx++)
            {
                if (edit.Tiles.ContainsKey((tx, ty))) continue;
                Int32Rect tile = TileRectV1(bitmap, tx, ty);
                var saved = new byte[tile.Width * tile.Height * 4];
                bitmap.CopyPixels(tile, saved, tile.Width * 4, 0);
                edit.Tiles[(tx, ty)] = saved;
            }

        var rect = new Int32Rect(minX, minY, maxX - minX + 1, maxY - minY + 1);
        int stride = rect.Width * 4;
        var pixels = new byte[stride * rect.Height];
        bitmap.CopyPixels(rect, pixels, stride, 0);
        Color color = ResolveLayerPaintColorV068();
        bool erase = _editorBaseStrokeErasesV1;
        for (int y = 0; y < rect.Height; y++)
        {
            double dy = (rect.Y + y + 0.5 - center.Y) / radius;
            for (int x = 0; x < rect.Width; x++)
            {
                double dx = (rect.X + x + 0.5 - center.X) / radius;
                double coverage = Math.Clamp((1.08 - Math.Sqrt(dx * dx + dy * dy)) * 7.0, 0, 1);
                if (coverage <= 0) continue;
                int index = y * stride + x * 4;
                double keep = 1 - coverage;
                if (erase)
                {
                    pixels[index] = (byte)Math.Round(pixels[index] * keep);
                    pixels[index + 1] = (byte)Math.Round(pixels[index + 1] * keep);
                    pixels[index + 2] = (byte)Math.Round(pixels[index + 2] * keep);
                    pixels[index + 3] = (byte)Math.Round(pixels[index + 3] * keep);
                }
                else
                {
                    pixels[index] = (byte)Math.Clamp(Math.Round(color.B * coverage + pixels[index] * keep), 0, 255);
                    pixels[index + 1] = (byte)Math.Clamp(Math.Round(color.G * coverage + pixels[index + 1] * keep), 0, 255);
                    pixels[index + 2] = (byte)Math.Clamp(Math.Round(color.R * coverage + pixels[index + 2] * keep), 0, 255);
                    pixels[index + 3] = (byte)Math.Clamp(Math.Round(255 * coverage + pixels[index + 3] * keep), 0, 255);
                }
            }
        }
        bitmap.WritePixels(rect, pixels, stride, 0);
    }

    private static Int32Rect TileRectV1(WriteableBitmap bitmap, int tx, int ty)
    {
        int x = tx * BasePaintTileV1, y = ty * BasePaintTileV1;
        return new Int32Rect(x, y, Math.Min(BasePaintTileV1, bitmap.PixelWidth - x), Math.Min(BasePaintTileV1, bitmap.PixelHeight - y));
    }

    // Swaps the stored tiles with the current pixels, so the same entry serves undo and redo.
    private bool ApplyBasePaintEditV1(BasePaintEditV1 edit)
    {
        if (_editorBaseOriginal is null || EditorHasAnimatedGifV060 ||
            edit.MediaPath != _editorLoadedMediaPath || edit.DocumentId != _studioDocument.Snapshot().DocumentId ||
            edit.Width != _editorBaseOriginal.PixelWidth || edit.Height != _editorBaseOriginal.PixelHeight)
            return false;
        WriteableBitmap bitmap = EnsureBasePaintBitmapV1();
        foreach ((int X, int Y) key in edit.Tiles.Keys.ToArray())
        {
            Int32Rect tile = TileRectV1(bitmap, key.X, key.Y);
            var current = new byte[tile.Width * tile.Height * 4];
            bitmap.CopyPixels(tile, current, tile.Width * 4, 0);
            bitmap.WritePixels(tile, edit.Tiles[key], tile.Width * 4, 0);
            edit.Tiles[key] = current;
        }
        _editorPixelEditRevisionV1++;
        MarkStudioChanged();
        return true;
    }

    private void UndoBasePaintEditV1()
    {
        if (_editorBasePaintUndoV1.Count == 0) { SetEditorStatus("Nothing to undo for the Base Image."); return; }
        BasePaintEditV1 edit = _editorBasePaintUndoV1.Pop();
        if (!ApplyBasePaintEditV1(edit)) { ClearBasePaintHistoryV1(); SetEditorStatus("Base paint history was cleared because the image or project changed."); return; }
        _editorBasePaintRedoV1.Push(edit);
        SetEditorStatus($"Undid {edit.Description} on the Base Image.");
    }

    private void RedoBasePaintEditV1()
    {
        if (_editorBasePaintRedoV1.Count == 0) { SetEditorStatus("Nothing to redo for the Base Image."); return; }
        BasePaintEditV1 edit = _editorBasePaintRedoV1.Pop();
        if (!ApplyBasePaintEditV1(edit)) { ClearBasePaintHistoryV1(); SetEditorStatus("Base paint history was cleared because the image or project changed."); return; }
        _editorBasePaintUndoV1.Push(edit);
        SetEditorStatus("Redid the last Base Image edit.");
    }

    private void ClearBasePaintHistoryV1()
    {
        _editorBasePaintUndoV1.Clear();
        _editorBasePaintRedoV1.Clear();
    }

    // Blank, transparent layer the size of the base (or the default canvas) that can be painted on separately.
    private void AddPaintLayerV1()
    {
        if (_editorComposition is null) return;
        (double boundsWidth, double boundsHeight) = GetBaseImageBoundsV068();
        int width = Math.Max(1, (int)Math.Round(boundsWidth)), height = Math.Max(1, (int)Math.Round(boundsHeight));
        long pixels = (long)width * height;
        long total = pixels + (_editorBaseOriginal is null ? 0 : (long)_editorBaseOriginal.PixelWidth * _editorBaseOriginal.PixelHeight)
            + _editorImageLayersV067.Sum(layer => (long)layer.Bitmap.PixelWidth * layer.Bitmap.PixelHeight);
        if (pixels > PaintLayerPixelCapV1 || total > ProjectPixelCapV1)
        {
            SetEditorStatus("A new paint layer would exceed the project image size limit. Remove or shrink a layer first.");
            return;
        }
        PushEditorDocumentHistoryV081("add paint layer");
        var bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
        int number = _editorImageLayersV067.Count(layer => layer.Name.StartsWith("Paint layer", StringComparison.Ordinal)) + 1;
        EditorImageLayerV067 added = AddImageLayerFromBitmapV067(bitmap, $"Paint layer {number}", 0, 0, width: width, height: height);
        SelectImageLayerV068(added);
        SetPaintTargetV1(false);
        _editorPixelEditRevisionV1++;
        MarkStudioChanged();
        SetEditorStatus($"Added ‘{added.Name}’ ({width:N0} × {height:N0}). Paint and Erase now work on it.");
    }
}
