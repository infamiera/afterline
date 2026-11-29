// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Collections.Immutable;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Afterline.Studio;

public partial class StudioWorkspace
{
    private sealed record StudioGifFrameMetadata(string Entry,long DelayTicks);
    private sealed record StudioExtensionMetadata(int Version,Models.EditorPreferences? Preferences,
        IReadOnlyList<StudioGifFrameMetadata>? GifFrames,int GifLoopCount,int GifFrameIndex,bool GifPlaying,string? InkEntry);
    private string StudioStateStamp()
    {
        static int Identity(object? value) => value is null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
        var controls = CaptureEditorPreferences();
        controls.ProjectsFolder = string.Empty; controls.ProjectAutosaveMinutes = 0;
        // Tool settings (brush size, paint color) are not document content: changing them is not an unsaved change.
        controls.PaintColor = string.Empty; controls.BrushSize = 0;
        controls.HiddenDockPanels = new List<string>();
        controls.TypeKeybind = controls.BrushKeybind = controls.EraserKeybind = controls.SelectKeybind = controls.LassoKeybind = controls.CropKeybind = string.Empty;
        controls.ExportKeybind = controls.UndoKeybind = controls.RedoKeybind = controls.FullscreenKeybind = controls.RulerKeybind = string.Empty;
        return JsonSerializer.Serialize(new
        {
            Text = _editorInput?.Text, Controls = controls,
            Base = Identity(EditorHasAnimatedGifV060 ? _editorGifFrames : _editorFilterCommittedCanary ?? _editorBaseOriginal),
            PixelEdits = _editorPixelEditRevisionV1,
            Selection = Identity(_editorSelectionMaskCanary), _editorSelectionWidthCanary, _editorSelectionHeightCanary,
            Layers = _editorImageLayersV067.Select(l => new { l.Id, Bitmap=Identity(l.Bitmap), l.Name,l.X,l.Y,l.Width,l.Height,l.Opacity,l.IsLocked,l.IsVisible,l.CornerRadius,l.CollageOffsetX,l.CollageOffsetY }),
            Chats = _editorExtraChatsCanary.Select(c => new {c.Text,c.X,c.Y,c.FontSize,c.Width,c.LineSpacing,Color=c.TextColor?.ToString(),Lines=c.LineColors.OrderBy(p=>p.Key).Select(p=>p.Key+":"+p.Value),c.FontLabel,Align=c.Alignment?.ToString(),c.StrokeEnabled,c.StrokeWidth,Stroke=c.StrokeColor?.ToString(),c.ShadowEnabled,Shadow=c.ShadowColor?.ToString(),Ranges=c.TextRanges.Select(r=>r.SourceIndex+":"+r.Start+":"+r.Length+":"+r.Color)}),
            Colors = _editorExactChatColorsV068, Overrides = _editorLineColorOverrides, Ranges = _editorTextColorOverridesV071,
            Blur = _editorTextBlurOverridesV092, Crop = _editorCropNormalizedV060.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Boundary = _editorContentBoundaryV083?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Ink = _editorInkCanvas?.Strokes.Count, Labels = _editorInkCanvas?.Children.Count,
            Filter = new { Preset=_editorFilterPresetCanary?.SelectedItem?.ToString(), Strength=_editorFilterStrengthCanary?.Value,
                Brightness=_editorFilterBrightnessCanary?.Value,Contrast=_editorFilterContrastCanary?.Value,
                Saturation=_editorFilterSaturationCanary?.Value,Temperature=_editorFilterTemperatureCanary?.Value,
                Fade=_editorFilterFadeCanary?.Value,Blur=_editorFilterBlurCanary?.Value },
            Pixelate = _editorPixelateSliderCanaryV2?.Value
        });
    }
    private StudioDocument _studioDocument = new("{\"FormatVersion\":1}");
    private readonly StudioSaveCoordinator _studioSaves = new();
    private bool _studioExplicitSave, _studioApplying = true;
    private long _studioEditSequence;
    private readonly List<string> _studioRecent = new();
    private string? _studioRecovery;
    private string? _studioLastPublishedManifest;

    private ProjectSnapshot BuildStudioSnapshot(EditorProjectManifestV067 manifest, BitmapSource? image, string? baseEntry, string? selectionEntry)
    {
        ProjectSnapshot current = _studioDocument.Snapshot();
        var assets = current.Assets.ToBuilder();
        var prior = JsonNode.Parse(current.ManifestJson)!.AsObject();
        // Remove only entries explicitly owned by the previous known manifest.
        // Unknown extension assets survive; deleted layers are not kept as hidden copies.
        void Remove(string? name) { if (name is not null) assets.Remove(name); }
        var published=JsonNode.Parse(_studioLastPublishedManifest??current.ManifestJson)!.AsObject();
        Remove(published["BaseImageEntry"]?.GetValue<string>());
        Remove(published["SelectionEntry"]?.GetValue<string>());
        if (published["ImageLayers"] is JsonArray oldLayers)
            foreach (var layer in oldLayers.OfType<JsonObject>())
            { Remove(layer["Entry"]?.GetValue<string>()); Remove(layer["CollageSourceEntry"]?.GetValue<string>()); }
        foreach (string name in assets.Keys.Where(k => k.StartsWith("studio/frames/", StringComparison.Ordinal) || k == "studio/ink.isf").ToArray()) assets.Remove(name);
        void PutBitmap(string entry, BitmapSource bitmap)
        {
            using var memory = new MemoryStream();
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); encoder.Save(memory);
            assets[entry] = ImmutableArray.CreateRange(memory.ToArray());
        }
        if (image is not null && baseEntry is not null) PutBitmap(baseEntry, image);
        for (int i = 0; i < _editorImageLayersV067.Count; i++)
        {
            PutBitmap($"layers/{i:D3}.png", _editorImageLayersV067[i].Bitmap);
            if (_editorImageLayersV067[i].CollageSource is { } source) PutBitmap($"collage/{i:D3}-source.png", source);
        }
        if (_editorSelectionMaskCanary is not null && selectionEntry is not null)
            assets[selectionEntry] = ImmutableArray.CreateRange(PackSelectionMaskV067(_editorSelectionMaskCanary));
        var known = JsonSerializer.SerializeToNode(manifest)!.AsObject();
        foreach (var field in known) prior[field.Key] = field.Value?.DeepClone();
        prior.Remove("StudioEditRevision");
        var extension = prior["StudioWorkspace"] as JsonObject ?? new JsonObject();
        extension["Version"] = 1;
        var controls = CaptureEditorPreferences(); controls.ProjectsFolder = string.Empty;
        extension["Preferences"] = JsonSerializer.SerializeToNode(controls);
        extension["GifLoopCount"] = _editorGifLoopCount;
        extension["GifFrameIndex"] = _editorGifFrameIndex;
        extension["GifPlaying"] = _studioGifIntent;
        var frames = new JsonArray();
        if (_editorGifFrames is not null && _editorGifDelays is not null)
            for (int i = 0; i < _editorGifFrames.Count; i++)
            {
                string name = $"studio/frames/{i:D5}.png";
                PutBitmap(name, _editorGifFrames[i]);
                frames.Add(new JsonObject { ["Entry"] = name, ["DelayTicks"] = _editorGifDelays[i].Ticks });
            }
        extension["GifFrames"] = frames;
        if (_editorInkCanvas is { Strokes.Count: > 0 })
        {
            using var ink = new MemoryStream(); _editorInkCanvas.Strokes.Save(ink);
            assets["studio/ink.isf"] = ImmutableArray.CreateRange(ink.ToArray());
            extension["InkEntry"] = "studio/ink.isf";
        }
        else extension["InkEntry"] = null;
        prior["StudioWorkspace"] = extension;
        return current with { ManifestJson = prior.ToJsonString(), Assets = assets.ToImmutable() };
    }

    private static BitmapSource DecodeStudioBitmap(ProjectSnapshot snapshot, string entry)
    {
        if (!snapshot.Assets.TryGetValue(entry, out var bytes)) throw new InvalidDataException("A referenced project image is missing.");
        // Decode straight from the immutable array's storage (read-only stream, no copy).
        var array = ImmutableCollectionsMarshal.AsArray(bytes) ?? throw new InvalidDataException("A referenced project image is missing.");
        using var memory = new MemoryStream(array, false);
        var decoder = BitmapDecoder.Create(memory, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];
        if (frame.PixelWidth < 1 || frame.PixelHeight < 1 || (long)frame.PixelWidth * frame.PixelHeight > 64L * 1024 * 1024)
            throw new InvalidDataException("A project image exceeds the provisional 64-megapixel decode budget.");
        if (frame.CanFreeze) frame.Freeze(); return frame;
    }

    // Header-only size check of every referenced image, before any pixel buffer is allocated.
    // Same per-image and aggregate limits and messages as the decode loop below; entries that
    // are blank or absent are left for the existing checks to refuse.
    private static void PrecheckStudioImageHeaders(EditorProjectManifestV067 manifest, ProjectSnapshot snapshot, JsonElement root)
    {
        var entries = new List<string>(); var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string? entry) { if (!string.IsNullOrWhiteSpace(entry) && seen.Add(entry)) entries.Add(entry); }
        Add(manifest.BaseImageEntry);
        foreach (var layer in manifest.ImageLayers ?? Array.Empty<EditorProjectImageLayerDataV067>())
            if (layer is not null) { Add(layer.Entry); Add(layer.CollageSourceEntry); }
        try
        {
            if (root.TryGetProperty("StudioWorkspace", out var extra) && extra.ValueKind == JsonValueKind.Object &&
                extra.TryGetProperty("GifFrames", out var frames) && frames.ValueKind == JsonValueKind.Array)
                foreach (var frame in frames.EnumerateArray())
                    if (frame.ValueKind == JsonValueKind.Object && frame.TryGetProperty("Entry", out var e) && e.ValueKind == JsonValueKind.String) Add(e.GetString());
        }
        catch (InvalidOperationException) { /* malformed extension: the later validation refuses it */ }
        long pixels = 0;
        foreach (var entry in entries)
        {
            if (!snapshot.Assets.TryGetValue(entry, out var bytes)) continue;
            var array = ImmutableCollectionsMarshal.AsArray(bytes); if (array is null) continue;
            int width, height;
            using (var memory = new MemoryStream(array, false))
            {
                var decoder = BitmapDecoder.Create(memory, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);
                var frame = decoder.Frames[0]; width = frame.PixelWidth; height = frame.PixelHeight;
            }
            if (width < 1 || height < 1 || (long)width * height > 64L * 1024 * 1024)
                throw new InvalidDataException("A project image exceeds the provisional 64-megapixel decode budget.");
            pixels += (long)width * height;
            if (pixels > 128L * 1024 * 1024) throw new InvalidDataException("Project exceeds the provisional aggregate decode budget.");
        }
    }

    private static Dictionary<string,BitmapSource> ValidateStudioManifest(EditorProjectManifestV067 manifest, ProjectSnapshot snapshot)
    {
        using var json = JsonDocument.Parse(snapshot.ManifestJson);
        void Finite(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Number && (!element.TryGetDouble(out double value) || !double.IsFinite(value)))
                throw new InvalidDataException("Project geometry contains an invalid number.");
            if (element.ValueKind == JsonValueKind.Object) foreach (var field in element.EnumerateObject()) Finite(field.Value);
            if (element.ValueKind == JsonValueKind.Array) foreach (var child in element.EnumerateArray()) Finite(child);
        }
        Finite(json.RootElement);
        if ((manifest.ExtraChats ?? Array.Empty<EditorProjectChatLayerDataV067>()).Any(x=>x is null || x.LineColors?.Any(l=>l is null)==true || x.TextRanges?.Any(r=>r is null)==true) ||
            (manifest.ExactChatColors ?? Array.Empty<EditorProjectExactChatLineV068>()).Any(x=>x is null || x.ColorRuns is null || x.ColorRuns.Any(c=>c is null)) ||
            (manifest.LineColors ?? Array.Empty<EditorProjectLineColorV071>()).Any(x=>x is null) ||
            (manifest.TextColors ?? Array.Empty<EditorProjectTextColorV071>()).Any(x=>x is null) ||
            (manifest.TextBlurs ?? Array.Empty<EditorProjectTextBlurV092>()).Any(x=>x is null))
            throw new InvalidDataException("Project contains an invalid chat/color entry.");
        PrecheckStudioImageHeaders(manifest, snapshot, json.RootElement);
        long pixels = 0;
        var decoded=new Dictionary<string,BitmapSource>(StringComparer.Ordinal);
        void Image(string? entry)
        {
            if (entry is null || decoded.ContainsKey(entry)) return;
            var bitmap = DecodeStudioBitmap(snapshot, entry);
            decoded.Add(entry,bitmap);
            pixels += (long)bitmap.PixelWidth * bitmap.PixelHeight;
            if (pixels > 128L * 1024 * 1024) throw new InvalidDataException("Project exceeds the provisional aggregate decode budget.");
        }
        Image(manifest.BaseImageEntry);
        foreach (var layer in manifest.ImageLayers ?? Array.Empty<EditorProjectImageLayerDataV067>())
        {
            if (layer is null || layer.Width is <= 0 || layer.Height is <= 0 || layer.Scale <= 0 || layer.Opacity is < 0 or > 1 || layer.CornerRadius < 0)
                throw new InvalidDataException("Invalid image layer geometry.");
            // Unlike the optional base/collage image, every layer needs an image.
            // Refuse it here, before loading clears the current workspace.
            if (string.IsNullOrWhiteSpace(layer.Entry))
                throw new InvalidDataException("A project image layer is missing its required image reference.");
            Image(layer.Entry); Image(layer.CollageSourceEntry);
        }
        if (manifest.CropWidth <= 0 || manifest.CropHeight <= 0) throw new InvalidDataException("Invalid crop rectangle.");
        if (manifest.SelectionEntry is not null)
        {
            long count = (long)manifest.SelectionWidth * manifest.SelectionHeight;
            if (manifest.SelectionWidth <= 0 || manifest.SelectionHeight <= 0 || count > 64L * 1024 * 1024 ||
                !snapshot.Assets.TryGetValue(manifest.SelectionEntry, out var selection) || selection.Length != (count + 7) / 8)
                throw new InvalidDataException("Invalid project selection data.");
        }
        if (json.RootElement.TryGetProperty("StudioWorkspace", out var extra))
        {
            // Parse every typed extension field before resetting any live UI.
            // JSON type checks on just the referenced media are not sufficient.
            var typed=extra.Deserialize<StudioExtensionMetadata>()??throw new InvalidDataException("Invalid Studio extension.");
            if(typed.Version!=1||typed.GifLoopCount<0||typed.GifLoopCount>ushort.MaxValue||typed.GifFrameIndex<0||
                (typed.GifFrames is {Count:>0} typedFrames&&typed.GifFrameIndex>=typedFrames.Count)||
                typed.GifFrames?.Any(frame=>frame is null||string.IsNullOrWhiteSpace(frame.Entry)||frame.DelayTicks<=0)==true)
                throw new InvalidDataException("Invalid Studio animation metadata.");
            if (extra.GetProperty("Version").GetInt32() != 1) throw new InvalidDataException("Unsupported Studio workspace extension.");
            if (extra.TryGetProperty("GifFrames", out var frames))
                foreach (var frame in frames.EnumerateArray())
                {
                    Image(frame.GetProperty("Entry").GetString());
                    if (frame.GetProperty("DelayTicks").GetInt64() <= 0) throw new InvalidDataException("Invalid GIF timing.");
                }
            if (extra.TryGetProperty("InkEntry", out var ink) && ink.ValueKind == JsonValueKind.String)
            { using var memory = new MemoryStream(snapshot.Assets[ink.GetString()!].ToArray()); _ = new StrokeCollection(memory); }
            if (extra.TryGetProperty("Preferences", out var prefs))
            { var value = prefs.Deserialize<Models.EditorPreferences>(); if (value is null) throw new InvalidDataException("Invalid editor controls."); }
        }
        return decoded;
    }

    private void RestoreStudioExtension(ProjectSnapshot snapshot,IReadOnlyDictionary<string,BitmapSource> decoded)
    {
        var root = JsonNode.Parse(snapshot.ManifestJson)!.AsObject();
        if (root["StudioWorkspace"] is not JsonObject extra) return;
        if (extra["Preferences"]?.Deserialize<Models.EditorPreferences>() is { } preferences) ApplyEditorPreferences(preferences);
        if (extra["GifFrames"] is JsonArray { Count: > 1 } frames)
        {
            _editorGifFrames = new(); _editorGifDelays = new();
            foreach (var frame in frames.OfType<JsonObject>())
            {
                _editorGifFrames.Add(BitmapFrame.Create(decoded[frame["Entry"]!.GetValue<string>()]));
                _editorGifDelays.Add(TimeSpan.FromTicks(frame["DelayTicks"]!.GetValue<long>()));
            }
            _editorGifLoopCount = extra["GifLoopCount"]?.GetValue<int>() ?? 0;
            _editorGifFrameIndex = Math.Clamp(extra["GifFrameIndex"]?.GetValue<int>() ?? 0, 0, _editorGifFrames.Count - 1);
            _studioGifIntent = extra["GifPlaying"]?.GetValue<bool>() ?? false;
            _editorBaseOriginal = _editorGifFrames[_editorGifFrameIndex];
            ApplyEditorGifPreviewFrameV060();
            if (_studioGifIntent) StartEditorGifPreviewV060(false);
        }
        if (extra["InkEntry"]?.GetValue<string>() is { } name && _editorInkCanvas is not null)
        { using var memory = new MemoryStream(snapshot.Assets[name].ToArray()); _editorInkCanvas.Strokes = new StrokeCollection(memory); }
    }

    private async Task SaveStudioExplicitAsync()
    {
        if (_studioExplicitSave) return;
        _studioExplicitSave = true;
        try { await SaveCurrentEditorProjectV067(); }
        finally { _studioExplicitSave = false; }
    }
    private string GetStudioRecoveryPath() => _studioRecovery ??= Path.Combine(StudioPaths.LocalDataRoot, "Recovery", $"Untitled-{_studioDocument.Snapshot().DocumentId:N}.afterlineproj");

    private string StudioRecentsPath => Path.Combine(StudioPaths.LocalDataRoot, "recent-projects.json");
    private void UpdateStudioRecent(string path)
    {
        path = Path.GetFullPath(path);
        _studioRecent.RemoveAll(p => string.Equals(path, p, StringComparison.OrdinalIgnoreCase));
        _studioRecent.Insert(0, path);
        if (_studioRecent.Count > 24) _studioRecent.RemoveRange(24, _studioRecent.Count - 24);
        string temp = StudioRecentsPath + ".writing";
        try
        {
            Directory.CreateDirectory(StudioPaths.LocalDataRoot);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { JsonSerializer.Serialize(stream, _studioRecent); stream.Flush(true); }
            File.Move(temp, StudioRecentsPath, true);
            ClearStudioStorageWarning("recents");
        }
        catch (Exception ex) { DiagnosticLogger.Error("Project saved; recent-project index could not be updated.", ex); ShowStudioStorageWarning("recents","The project was saved, but Recent Projects could not be updated. Existing index/temporary files were retained. "+ex.Message); }
    }
    private void RefreshStudioRecents()
    {
        // Called only by the explicit Recent Projects command. No folder scan.
        if (File.Exists(StudioRecentsPath))
        {
            try { foreach (string path in JsonSerializer.Deserialize<string[]>(File.ReadAllText(StudioRecentsPath)) ?? Array.Empty<string>()) if (!_studioRecent.Contains(path, StringComparer.OrdinalIgnoreCase)) _studioRecent.Add(path); }
            catch (Exception ex) { DiagnosticLogger.Error("Studio recent-project list could not be read.", ex); }
        }
        RecentEditorProjectsV073.Clear();
        foreach (string path in _studioRecent.Take(24).Where(File.Exists))
        {
            var file = new FileInfo(path);
            RecentEditorProjectsV073.Add(new RecentEditorProjectItemV073
            { FilePath = path, FileName = file.Name, Detail = $"{file.LastWriteTime:g} · {FormatProjectSizeV073(file.Length)}", IsAutosave = path.StartsWith(Path.Combine(StudioPaths.LocalDataRoot,"Recovery") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) });
        }
    }
    private void ShowStudioRecents()
    {
        RefreshStudioRecents();
        var window = new Window { Owner = this, Title = "Recent Studio projects", Width = 680, Height = 470, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        StudioTheme.ApplyWindow(window);
        var list = new ListBox { ItemsSource = RecentEditorProjectsV073, DisplayMemberPath = nameof(RecentEditorProjectItemV073.FileName), Margin = new Thickness(16) };
        list.MouseDoubleClick += (_, _) =>
        {
            if (list.SelectedItem is not RecentEditorProjectItemV073 selected) return;
            RecentEditorProjectsList.SelectedItem = selected; window.Close();
            RecentEditorProjectsList_MouseDoubleClick(this, null!);
        };
        // Thumbnails are loaded for visible rows only, on the user's selection.
        var panel = new DockPanel(); var preview = new Image { Height = 100, Margin = new Thickness(16), Stretch = Stretch.Uniform };
        DockPanel.SetDock(preview, Dock.Bottom); panel.Children.Add(preview); panel.Children.Add(list);
        list.SelectionChanged += (_, _) => preview.Source = list.SelectedItem is RecentEditorProjectItemV073 selected ? ReadProjectThumbnailV073(selected.FilePath) : null;
        window.Content = panel; window.ShowDialog();
    }
}
