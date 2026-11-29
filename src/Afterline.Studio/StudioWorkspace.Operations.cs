// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Afterline.Studio;

public partial class StudioWorkspace
{
    private sealed record StudioMedia(BitmapSource Source, List<BitmapFrame>? Frames, List<TimeSpan>? Delays, int Loops);
    private static StudioMedia PrepareStudioMedia(string path)
    {
        // Read only the frame sizes first (no pixel buffers), so an over-limit file is
        // refused before the full decode allocates for it. Limits and message unchanged.
        using (var header = File.OpenRead(path))
        {
            var sizes = BitmapDecoder.Create(header, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);
            long headerPixels = 0;
            foreach(var frame in sizes.Frames)
            {
                headerPixels += (long)frame.PixelWidth*frame.PixelHeight;
                if ((long)frame.PixelWidth*frame.PixelHeight > 64L*1024*1024 || headerPixels > 128L*1024*1024)
                    throw new InvalidDataException("Media exceeds the provisional decoded-image budget.");
            }
        }
        using var input = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        long pixels = 0;
        foreach(var frame in decoder.Frames)
        {
            pixels += (long)frame.PixelWidth*frame.PixelHeight;
            if ((long)frame.PixelWidth*frame.PixelHeight > 64L*1024*1024 || pixels > 128L*1024*1024)
                throw new InvalidDataException("Media exceeds the provisional decoded-image budget.");
        }
        if (decoder is GifBitmapDecoder)
        {
            var frames = decoder.Frames.Select(FreezeEditorFrameV060).ToList();
            input.Position=0;var metadata=StudioGifMetadata.Read(input);
            var delays=metadata.Delays.ToList();
            if(frames.Count==0)throw new InvalidDataException("No GIF frames.");
            if(delays.Count!=frames.Count)throw new InvalidDataException("GIF timing and image frame counts differ.");
            return new(frames[0],frames,delays,metadata.Loops);
        }
        var source = decoder.Frames[0]; if(source.CanFreeze)source.Freeze();
        return new(source,null,null,0);
    }
    private CancellationTokenSource? _studioImportCancel;
    private int _studioImportVersion;
    private bool _studioExportRendering;

    private async Task ImportStudioChatAsync(string path)
    {
        _studioImportCancel?.Cancel();
        var cancel = CancellationTokenSource.CreateLinkedTokenSource(_studioCancel.Token);
        _studioImportCancel = cancel;
        int version = ++_studioImportVersion;
        var identity = _studioDocument.Snapshot().DocumentId;
        try
        {
            string text = await File.ReadAllTextAsync(path, cancel.Token);
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var colors = await ChatColorSidecarService.MatchLinesAsync(path, lines, cancel.Token);
            if (cancel.IsCancellationRequested || version != _studioImportVersion || identity != _studioDocument.Snapshot().DocumentId || _studioClosing) return;
            _editorExactChatColorsV068 = colors;
            _editorInput!.Text = text; _editorInput.CaretIndex = 0;
            SetEditorStatus($"Imported {Path.GetFileName(path)} · {colors.Count:N0} line(s) with source colors.");
        }
        finally { if (ReferenceEquals(cancel, _studioImportCancel)) _studioImportCancel = null; cancel.Dispose(); }
    }

    private async Task ExportStudioGifAsync(string path)
    {
        if (!EditorHasAnimatedGifV060 || _editorGifFrames is null || _editorGifDelays is null)
            throw new InvalidOperationException("Load an animated GIF before exporting.");
        if (_editorGifExporting) throw new InvalidOperationException("A GIF export is already running.");
        bool play = _studioGifIntent;
        int restore = _editorGifFrameIndex;
        string temporary = path + ".studio-exporting";
        _editorGifExporting = true; _workspaceHost.IsEnabled = false; _editorGifTimer?.Stop();
        try
        {
            _editorChatRenderTimer?.Stop();
            _studioExportRendering = true; RenderEditorChatOverlay();
            var encoder = new GifBitmapEncoder();
            for (int i = 0; i < _editorGifFrames.Count; i++)
            {
                _editorBaseOriginal = _editorGifFrames[i];
                var full = CaptureEditorCompositeBitmap(refreshChatOverlay: false) ?? throw new InvalidOperationException("GIF frame rendering failed.");
                var output = ApplyEditorOutputTransformV060(full);
                encoder.Frames.Add(BitmapFrame.Create(output, null, CreateGifMetadataV060(_editorGifDelays[i], i == 0 ? _editorGifLoopCount : null), null));
                if (!_studioHidden) SetEditorStatus($"Rendering GIF frame {i+1:N0} / {_editorGifFrames.Count:N0}…");
                await Dispatcher.Yield(DispatcherPriority.Background);
            }
            // Retain an interrupted export rather than deleting evidence or
            // truncating a previously successful output.
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { encoder.Save(stream); stream.Flush(true); }
            string prepared=path+".studio-timed";
            StudioGifMetadata.PrepareFile(temporary,prepared,_editorGifDelays,_editorGifLoopCount);
            File.Move(prepared, path, true);
            File.Delete(temporary);
            SetEditorStatus($"Animated GIF exported to {path}");
        }
        finally
        {
            _studioExportRendering = false; _editorGifExporting = false;
            _editorGifFrameIndex = restore; _editorBaseOriginal = _editorGifFrames[restore];
            ApplyEditorGifPreviewFrameV060();
            _studioGifIntent = play;
            if (!_studioClosing) _workspaceHost.IsEnabled = true;
            if (play && !_studioHidden && !_studioClosing) StartEditorGifPreviewV060(false);
        }
    }

    private void ToggleStudioGifPreview()
    {
        if (_studioGifIntent) StopEditorGifPreviewV060();
        else StartEditorGifPreviewV060(false);
    }
}
