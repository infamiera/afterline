// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Afterline.Models;

namespace Afterline.Studio;

public partial class StudioWorkspace
{
    private static async Task RunStudioParityTestsAsync(StudioWorkspace w,string root,Action<bool,string> check,Action<string> pass)
    {
        async Task Settle() { await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); await Task.Delay(180); }
        await RunStudioPolygonPreviewTestsAsync(w,root,check,pass);
        await RunStudioAutosaveWarningTestsAsync(w,root,check,pass);
        await RunStudioRequiredMediaTestsAsync(w,root,check,pass);
        await RunStudioHeaderLimitTestsAsync(w,root,check,pass);
        RunStudioTooltipReadabilityTests(check,pass);
        await RunStudioBasePaintTestsAsync(w,root,check,pass);
        await RunStudioTextBlockColorTestsAsync(w,root,check,pass);
        await RunStudioTextBlockLookTestsAsync(w,root,check,pass);
        await RunStudioSelectionOverlayTestsAsync(w,root,check,pass);
        await RunStudioDropRoutingTestsAsync(w,root,check,pass);
        string chat=Path.Combine(root,"Imported.txt");
        string text="[12:00:00] repeat\n[12:00:00] repeat";await File.WriteAllTextAsync(chat,text);
        await ChatColorSidecarService.ReplaceAsync(chat,new[]{
            new ChatColorLineRecord{Text=text.Split('\n')[0],ColorRuns=new(){new(0,17,17,34,51)}},
            new ChatColorLineRecord{Text=text.Split('\n')[1],ColorRuns=new(){new(0,17,221,170,119)}}},default);
        string txtHash=StudioProjectCodec.HashFile(chat),colorHash=StudioProjectCodec.HashFile(ChatColorSidecarService.GetSidecarPath(chat));
        var import=w.ImportStudioChatAsync(chat);w.TrackStudioWork(import);await import;
        var formatted=UnifiedChatFormatter.FormatLines(w._editorInput!.Text,false,exactColors:w._editorExactChatColorsV068);
        check(formatted.Count==2 && formatted[0].Segments[0].Color==Color.FromRgb(17,34,51) && formatted[1].Segments[0].Color==Color.FromRgb(221,170,119),"Imported repeated rows lost ordered source colors.");
        check(txtHash==StudioProjectCodec.HashFile(chat)&&colorHash==StudioProjectCodec.HashFile(ChatColorSidecarService.GetSidecarPath(chat)),"Studio changed imported chat evidence.");
        pass("read-only chat import preserves distinct colors on identical occurrences");

        w._editorTextColorOverridesV071.Add(new(0,11,6,"repeat",Colors.Yellow));
        w._editorTextBlurOverridesV092.Add(new(1,11,6,"repeat",4,2,1,1,1));
        w.AddExtraChatLayerCanary();w._editorExtraChatsCanary[^1].Text="Extra block";
        var layer=w._editorImageLayersV067[0];layer.IsLocked=true;layer.CornerRadius=5;layer.Opacity=.6;
        w.MarkStudioChanged();
        string rich=Path.Combine(root,"Rich.afterlineproj");await w.SaveEditorProjectToPathV067(rich);
        var envelope=StudioProjectCodec.Load(rich).Snapshot();var unknown=JsonNode.Parse(envelope.ManifestJson)!.AsObject();
        unknown["FutureTool"] = new JsonObject{["Keep"]="opaque"};
        string future=Path.Combine(root,"Future.afterlineproj");
        StudioProjectCodec.Write(envelope with{ManifestJson=unknown.ToJsonString(),Assets=envelope.Assets.Add("future/tool.bin",ImmutableArray.Create<byte>(1,2,3))},future,default);
        w.LoadEditorProjectFromPathV067(future);
        check(w._editorTextColorOverridesV071.Count==1&&w._editorTextBlurOverridesV092.Count==1&&w._editorExtraChatsCanary.Count==1,"Rich project dropped range colors/blur/extra chat.");
        check(w._editorImageLayersV067[0].IsLocked&&w._editorImageLayersV067[0].CornerRadius==5&&w._editorImageLayersV067[0].Opacity==.6,"Rich project changed layer properties.");
        w._editorFontSizeSlider!.Value=23;
        await w.SaveEditorProjectToPathV067(future);
        var roundTrip=StudioProjectCodec.Load(future).Snapshot();
        check(JsonNode.Parse(roundTrip.ManifestJson)!["FutureTool"]!["Keep"]!.GetValue<string>()=="opaque"&&roundTrip.Assets["future/tool.bin"].SequenceEqual(new byte[]{1,2,3}),"Actual workspace save dropped unknown fields/assets.");
        pass("actual rich project round trip: range colors, blur, extra chat, layer properties and opaque extensions");
        var legacyJson=JsonNode.Parse(roundTrip.ManifestJson)!.AsObject();legacyJson.Remove("StudioWorkspace");
        string legacy=Path.Combine(root,"LegacyFormat1.afterlineproj");
        StudioProjectCodec.Write(roundTrip with{ManifestJson=legacyJson.ToJsonString()},legacy,default);
        w.LoadEditorProjectFromPathV067(legacy);
        check(w._editorImageLayersV067.Count==1&&w._editorExtraChatsCanary.Count==1&&w._editorExactChatColorsV068.Count==2,"Legacy format-1 fixture did not open.");
        pass("legacy-shaped format-1 project opens without a Studio extension");

        await Settle();
        long revision=w._studioDocument.Snapshot().Revision;
        w.SetEditorZoom(.75);w._editorPreviewScroll!.ScrollToHorizontalOffset(10);w.MarkStudioChanged();await Settle();
        check(w._studioDocument.Snapshot().Revision==revision&&!w._studioAutosave!.TimerEnabled,"Viewport-only movement dirtied the project.");
        w.WindowState=WindowState.Minimized;w._studioAutosave!.Configure(TimeSpan.FromMilliseconds(40));
        w._editorInput.Text += "\nDirty while minimized";
        for(int i=0;i<100&&w._studioDocument.Dirty;i++)await Task.Delay(20);
        check(!w._studioDocument.Dirty&&!w._studioAutosave.TimerEnabled,"Minimized named document was not autosaved cleanly.");
        w._studioAutosave.Configure(TimeSpan.FromMinutes(5));w.WindowState=WindowState.Normal;await Settle();
        pass("viewport changes stay clean; minimized dirty named project autosaves on deadline");

        w.ResetEditorProjectV067();w._editorBaseOriginal=CreateProjectBackgroundBitmapV081(40,20,"White");
        w._editorFilterCommittedCanary=w._editorBaseOriginal;w._editorSyntheticBaseV081=false;w.UpdateEditorCanvasSize();
        w.RunEditorTransformWithHistoryCanaryV2("rotate-right");
        check(w._editorBaseOriginal.PixelWidth==20&&w._editorBaseOriginal.PixelHeight==40,"Rotate failed.");
        w.UndoActiveEditorHistoryV080(false);check(w._editorBaseOriginal!.PixelWidth==40,"Image undo failed.");
        w.UndoActiveEditorHistoryV080(true);check(w._editorBaseOriginal!.PixelWidth==20,"Image redo failed.");
        var added=w.AddImageLayerFromBitmapV067(CreateProjectBackgroundBitmapV081(4,4,"White"),"History",2,3);
        w.PushLayerEditHistoryV068(added,"position");added.X=19;w.UndoActiveEditorHistoryV080(false);
        check(added.X==2,"Layer undo failed.");w.UndoActiveEditorHistoryV080(true);check(added.X==19,"Layer redo failed.");
        pass("mixed image/layer history preserves rotate and position undo/redo");

        w._editorSelectedImageLayerV067=null;w.ClearSelectionCanarySilently();w.ResetCanaryFilterSource();
        w._editorFilterBrightnessCanary!.Value=30;w._editorPixelateSliderCanaryV2!.Value=4;
        w._editorFilterTimerCanary!.Stop();await w.ApplyCanaryFilterPreviewBackgroundV070();
        for(int i=0;i<100&&w._studioPreview.Active;i++)await Task.Delay(10);
        check(w._studioPreview.LastError is null&&w._editorFilterPreviewCanary is not null,"Scheduled filter did not finish.");
        var rendered=w._editorFilterPreviewCanary!;
        var settings=w.CaptureCanaryFilterRenderSettingsV070();
        var expected=PixelateStudioSnapshot(BuildFilteredBitmapCanary(w._editorFilterCommittedCanary!,settings),4,settings.SelectionMask,settings.SelectionWidth,settings.SelectionHeight);
        byte[] Pixels(BitmapSource bitmap){var converted=new FormatConvertedBitmap(bitmap,PixelFormats.Bgra32,null,0);var bytes=new byte[converted.PixelWidth*converted.PixelHeight*4];converted.CopyPixels(bytes,converted.PixelWidth*4,0);return bytes;}
        check(Pixels(rendered).SequenceEqual(Pixels(expected)),"Scheduled filter/pixelation differs from the shared pixel algorithm.");
        w.ApplyFilterWithHistoryCanaryV2();check(w._editorFilterCommittedCanary is not null,"Filter commit failed.");
        pass("scheduled filter plus pixelation matches exact pixels and commits");

        w._editorCollagePresetV081!.SelectedItem=EditorCollagePresetsV081[0];w.CreateCollageV081();
        check(w._editorImageLayersV067.Count==2&&w._editorImageLayersV067.All(l=>l.IsCollageFrame),"Collage did not create frames.");
        string imagePath=Path.Combine(root,"Drop.png");var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(CreateProjectBackgroundBitmapV081(20,10,"White")));
        using(var output=File.Create(imagePath))png.Save(output);
        var slot=w._editorImageLayersV067[0];
        check(w.TryAssignDroppedImagesToCollageFrameV081(new[]{imagePath},new Point(slot.X+1,slot.Y+1))&&slot.CollageSource is not null,"Collage drop did not fill a slot.");
        w.TrimContentToBaseImageV084();check(w._editorContentBoundaryV083.HasValue,"Trim boundary failed.");
        w.UndoActiveEditorHistoryV080(false);check(!w._editorContentBoundaryV083.HasValue,"Trim undo failed.");
        pass("collage creation/drop/crop primitives and trim document undo");

        w.ResetEditorProjectV067();w._editorBaseOriginal=CreateProjectBackgroundBitmapV081(64,32,"Transparent");
        w._editorFilterCommittedCanary=w._editorBaseOriginal;w._editorSyntheticBaseV081=false;w.UpdateEditorCanvasSize();w.ApplyEditorImageAdjustments();
        var composite=w.CaptureEditorCompositeBitmap()!;byte[] corner=new byte[4];composite.CopyPixels(new Int32Rect(32,16,1,1),corner,4,0);
        check(corner[3]==0&&composite.PixelWidth==64&&composite.PixelHeight==32&&composite.DpiX==96,"PNG composite lost alpha, pixel size or output DPI.");
        w._editorCropNormalizedV060=new Rect(.25,0,.5,1);var cropped=w.ApplyEditorOutputTransformV060(composite);
        check(cropped.PixelWidth==32&&cropped.PixelHeight==32,"PNG crop changed pixel dimensions.");
        pass("actual composite preserves transparent PNG alpha/DPI and crop dimensions");

        w.ResetEditorProjectV067();
        var gifEncoder=new GifBitmapEncoder();
        for(int i=0;i<3;i++)gifEncoder.Frames.Add(BitmapFrame.Create(CreateProjectBackgroundBitmapV081(8,8,i==0?"White":"Black"),null,CreateGifMetadataV060(TimeSpan.FromMilliseconds((i+1)*100),i==0?2:null),null));
        string gifPath=Path.Combine(root,"Source.gif");using(var output=File.Create(gifPath))gifEncoder.Save(output);
        // Supply a fixture with independently written GCE delays; WPF's encoder
        // did not preserve these metadata objects on this runtime.
        byte[] fixture=File.ReadAllBytes(gifPath);int frameNumber=0;
        for(int i=0;i+7<fixture.Length;i++)if(fixture[i]==0x21&&fixture[i+1]==0xF9&&fixture[i+2]==4)
        {fixture[i+4]=(byte)(++frameNumber*10);fixture[i+5]=0;i+=7;}
        check(frameNumber==3,"GIF fixture layout changed.");File.WriteAllBytes(gifPath,fixture);
        int palette=(fixture[10]&128)==0?0:3*(1<<((fixture[10]&7)+1));int insertion=13+palette;
        byte[] loop={0x21,0xFF,11,78,69,84,83,67,65,80,69,50,46,48,3,1,2,0,0};
        fixture=fixture[..insertion].Concat(loop).Concat(fixture[insertion..]).ToArray();File.WriteAllBytes(gifPath,fixture);
        w.LoadEditorMediaV060(gifPath);check(w._editorGifFrames?.Count==3,"GIF import lost frames.");
        w.StopEditorGifPreviewV060();w._editorGifFrameIndex=1;
        string animated=Path.Combine(root,"Animated.afterlineproj");await w.SaveEditorProjectToPathV067(animated);
        w.LoadEditorProjectFromPathV067(animated);
        check(w._editorGifFrames?.Count==3&&w._editorGifDelays![2]==TimeSpan.FromMilliseconds(300)&&w._editorGifFrameIndex==1&&!w._studioGifIntent&&w._editorGifLoopCount==2,$"Project lost GIF timing/position/pause intent: count={w._editorGifFrames?.Count}; delay={w._editorGifDelays?[2]}; index={w._editorGifFrameIndex}; playing={w._studioGifIntent}; loops={w._editorGifLoopCount}.");
        w.WindowState=WindowState.Minimized;long ticks=w.GifTicks;await Task.Delay(150);w.WindowState=WindowState.Normal;await Settle();
        check(w.GifTicks==ticks&&!w._editorGifTimer!.IsEnabled,"Restore started a user-paused GIF.");
        string exported=Path.Combine(root,"Export.gif");var export=w.ExportStudioGifAsync(exported);w.TrackStudioWork(export);await export;
        using(var input=File.OpenRead(exported))
        {var decoder=new GifBitmapDecoder(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);input.Position=0;var metadata=StudioGifMetadata.Read(input);check(decoder.Frames.Count==3&&ReadGifDelayV060(decoder.Frames[2])==TimeSpan.FromMilliseconds(300)&&metadata.Loops==2,"GIF export lost frames/timing/loops.");}
        byte[] exportedBytes=File.ReadAllBytes(exported);
        check(Enumerable.Range(0,exportedBytes.Length-loop.Length+1).Any(i=>exportedBytes.AsSpan(i,loop.Length).SequenceEqual(loop)),"Exported NETSCAPE loop extension differs from the independent fixture.");
        check(!w._studioGifIntent&&!w._editorGifTimer!.IsEnabled,"GIF export resumed paused playback.");
        pass("GIF import/project/export preserves frames, timing, position and paused/minimize intent");

        var cropper=new EditorCropWindow(w,w._editorBaseOriginal!,new Rect(0,0,1,1),8,8);cropper.Show();cropper.Close();
        var size=new EditorBaseSizeWindowV081(w,1920,1080);size.Show();size.Close();
        var shortcuts=new CanaryEditorShortcutsWindow(w);shortcuts.Show();shortcuts.Close();
        w.EnterEditorFullscreenCanary();check(w.WindowStyle==WindowStyle.None,"Fullscreen did not enter.");w.ExitEditorFullscreenCanary();
        check(w.WindowStyle!=WindowStyle.None,"Fullscreen did not restore window chrome.");
        pass("crop/base-size/shortcut dialogs and full workspace fullscreen lifecycle");

        w._editorInput!.Text="Close protection";w.ChooseWorkspaceClose=()=>StudioCloseChoice.Cancel;w.Close();
        check(w.IsVisible&&!w._studioClosing,"Cancel closed the workspace.");
        w.ChooseWorkspaceClose=()=>StudioCloseChoice.Save;w.SaveWorkspaceForTest=()=>Task.FromResult(false);w.Close();await Settle();
        check(w.IsVisible&&!w._studioClosing&&w._studioDocument.Dirty,"Save failure discarded work or closed the window.");
        w.SaveWorkspaceForTest=null;
        pass("actual window Cancel and failed-save close retain dirty work");
    }
    private static async Task RunStudioPolygonPreviewTestsAsync(StudioWorkspace w,string root,Action<bool,string> check,Action<string> pass)
    {
        string prior=Path.Combine(root,"BeforePolygonPreviewTests.afterlineproj");await w.SaveEditorProjectToPathV067(prior);
        w._editorBaseOriginal=CreateProjectBackgroundBitmapV081(320,180,"White");w._editorFilterCommittedCanary=w._editorBaseOriginal;
        w._editorSyntheticBaseV081=false;w.ApplyEditorImageAdjustments();
        var path=w._editorSelectionPreviewPathCanary!;var originalDashes=path.StrokeDashArray.ToArray();double originalThickness=path.StrokeThickness;
        Point[] Vertices()
        {
            var geometry=path.Data as PathGeometry??throw new InvalidOperationException("Expected a polygon preview.");
            var figure=geometry.Figures.Single();
            check(!figure.IsClosed&&!figure.IsFilled,"Open polygon preview became closed/filled.");
            var result=new List<Point>{figure.StartPoint};
            foreach(var segment in figure.Segments)
            {
                check(segment.IsStroked,"Preview segment lost its stroke.");
                if(segment is LineSegment line)result.Add(line.Point);else if(segment is PolyLineSegment poly)result.AddRange(poly.Points);
                else check(false,"Unexpected polygon preview segment.");
            }
            return result.ToArray();
        }
        void Verify(Point hover)=>check(Vertices().SequenceEqual(w._editorSelectionPointsCanary.Append(hover)),"Preview changed committed/hover coordinates.");
        foreach(int count in new[]{1,2,4,16,256})
        {
            w.ActivateSelectionToolCanary(CanarySelectionTool.Polygonal);
            for(int i=0;i<count;i++)w._editorSelectionPointsCanary.Add(new Point(160+100*Math.Cos(i*2*Math.PI/count),90+60*Math.Sin(i*2*Math.PI/count)));
            var fixedPoints=w._editorSelectionPointsCanary.ToArray();w.UpdatePolygonPreviewCanary(new Point(30,40));Verify(new Point(30,40));
            var geometry=path.Data;
            for(int i=0;i<20;i++)
            {
                var hover=new Point(30+i,40+i);w.UpdatePolygonPreviewCanary(hover);Verify(hover);
                check(ReferenceEquals(geometry,path.Data),"Hover rebuilt the full polygon geometry.");
                check(fixedPoints.SequenceEqual(w._editorSelectionPointsCanary),"Moving preview tip changed a committed point.");
            }
            w._editorSelectionPointsCanary[0]=new Point(11,12);w.UpdatePolygonPreviewCanary(new Point(50,60));Verify(new Point(50,60));
            check(!ReferenceEquals(geometry,path.Data),"Same-count point edit reused stale fixed vertices.");
            w._editorSelectionPointsCanary.Add(new Point(13,14));w.UpdatePolygonPreviewCanary(new Point(51,61));Verify(new Point(51,61));
        }
        check(originalDashes.SequenceEqual(path.StrokeDashArray)&&path.StrokeThickness==originalThickness,"Preview optimization changed stroke styling.");
        pass("polygon hover reuses geometry while preserving exact fixed/tip points, edits, additions and dashed styling");

        foreach(Action clear in new Action[]{w.ClearSelectionCanary,w.ClearSelectionCanarySilently,w.DeactivateSelectionInteractionCanary})
        {
            w.ActivateSelectionToolCanary(CanarySelectionTool.Polygonal);w._editorSelectionPointsCanary.AddRange(new[]{new Point(10,20),new Point(30,20),new Point(30,50),new Point(10,50)});
            w.UpdatePolygonPreviewCanary(new Point(20,30));clear();
            check(path.Data is null&&w._editorPolygonPreviewGeometryCanary is null&&w._editorPolygonPreviewLineCanary is null&&w._editorPolygonPreviewPointsCanary.Length==0,"Clear/cancel retained unused polygon preview cache.");
            w.ActivateSelectionToolCanary(CanarySelectionTool.Polygonal);w._editorSelectionPointsCanary.AddRange(new[]{new Point(1,2),new Point(3,4)});
            w.UpdatePolygonPreviewCanary(new Point(5,6));Verify(new Point(5,6));
        }
        pass("polygon clear, silent reset and cancel release cache; subsequent selection has no stale points");

        w.ActivateSelectionToolCanary(CanarySelectionTool.Polygonal);w._editorSelectionPointsCanary.AddRange(new[]{new Point(10,20),new Point(30,20),new Point(30,50),new Point(10,50)});
        w.UpdatePolygonPreviewCanary(new Point(20,30));w.CommitPolygonSelectionCanary();w._editorFilterTimerCanary!.Stop();
        check(w._editorSelectionMaskCanary?.Count(x=>x)==600&&w._editorSelectionMaskCanary[20*320+10]&&!w._editorSelectionMaskCanary[20*320+30],"Polygon completion changed exact mask coverage.");
        check(w._editorSelectionPointsCanary.Count==0&&path.Data is null&&w._editorPolygonPreviewGeometryCanary is null,"Polygon completion retained live preview/cache.");
        w.MarkStudioChanged();string selected=Path.Combine(root,"PolygonSelection.afterlineproj");await w.SaveEditorProjectToPathV067(selected);w.LoadEditorProjectFromPathV067(selected);
        check(w._editorSelectionMaskCanary?.Count(x=>x)==600&&!w._studioDocument.Dirty&&w._editorPolygonPreviewGeometryCanary is null,"Saved polygon selection did not reopen cleanly without preview cache.");
        pass("polygon completion retains exact pixel mask and clean save/reopen without persisting live preview");

        w.ActivateSelectionToolCanary(CanarySelectionTool.Lasso);w._editorSelectionPointsCanary.AddRange(new[]{new Point(10,20),new Point(30,20),new Point(30,50)});
        w.UpdatePolygonPreviewCanary(new Point(20,30));Verify(new Point(20,30));
        check(path.Data is PathGeometry lassoGeometry&&lassoGeometry.Figures[0].Segments.All(x=>x is LineSegment)&&w._editorPolygonPreviewGeometryCanary is null,"Lasso entered polygon-only cache path.");
        w.ActivateSelectionToolCanary(CanarySelectionTool.Polygonal);w._editorSelectionPointsCanary.AddRange(new[]{new Point(10,20),new Point(30,20),new Point(30,50)});
        w.DrawPolygonPreviewCanary(w._editorSelectionPointsCanary,true);
        check(path.Data is PathGeometry closedGeometry&&closedGeometry.Figures[0].IsClosed&&closedGeometry.Figures[0].IsFilled&&w._editorPolygonPreviewGeometryCanary is null,"Closed polygon path changed.");
        w.ActivateSelectionToolCanary(CanarySelectionTool.Rectangular);w.DrawRectanglePreviewCanary(new Rect(1,2,3,4));
        check(path.Data is RectangleGeometry&&w._editorPolygonPreviewGeometryCanary is null,"Rectangle preview entered polygon cache path.");
        pass("lasso, closed polygon and rectangle previews retain their original renderer/semantics");
        w.DeactivateSelectionInteractionCanary();w.LoadEditorProjectFromPathV067(prior);
    }
    private static async Task RunStudioAutosaveWarningTestsAsync(StudioWorkspace w,string root,Action<bool,string> check,Action<string> pass)
    {
        string prior=Path.Combine(root,"BeforeAutosaveWarningTests.afterlineproj");await w.SaveEditorProjectToPathV067(prior);
        string path=Path.Combine(root,"AutosaveWarningTarget.afterlineproj");await w.SaveEditorProjectToPathV067(path);w._editorProjectPathV067=path;
        int interval=w._settings.Editor.ProjectAutosaveMinutes;await w._studioAutosave!.StopAsync();w._settings.Editor.ProjectAutosaveMinutes=5;
        var clock=new DateTimeOffset(2026,11,19,12,0,0,TimeSpan.Zero);int calls=0;
        var driver=new StudioAutosave(w._studioDocument,TimeSpan.FromMinutes(5),async()=>{calls++;await w.TryAutosaveEditorProjectV073(false);},()=>clock);
        bool Warning()=>w._studioStorageWarningCategory=="autosave"&&w._studioStorageWarning?.Visibility==Visibility.Visible;
        try
        {
            w._editorInput!.Text="Unsaved interrupted-write work";w.MarkStudioChanged();
            string temp=path+".studio-writing";File.WriteAllText(temp,"Generated obstruction retained for recovery test");
            string primaryHash=StudioProjectCodec.HashFile(path),tempHash=StudioProjectCodec.HashFile(temp);
            w.WindowState=WindowState.Minimized;clock=driver.Due!.Value;await driver.RunDueAsync();
            check(driver.LastError is IOException&&w._studioDocument.Dirty&&Warning()&&w.WindowState==WindowState.Minimized,
                "Failed background autosave did not retain dirty state/show a banner without restoring the window.");
            check(primaryHash==StudioProjectCodec.HashFile(path)&&tempHash==StudioProjectCodec.HashFile(temp),"Failed autosave changed primary/temp evidence.");
            check(driver.Due==clock+TimeSpan.FromMinutes(5)&&driver.TimerEnabled,"Autosave failure changed bounded retry deadline.");
            await driver.RunDueAsync();await Task.Delay(60);check(calls==1,"Autosave retried before its deadline.");
            w.WindowState=WindowState.Normal;await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            check(Warning()&&w._studioStorageWarningText!.Text.Contains("Keep Studio open"),"Restore lost the autosave warning.");
            clock=driver.Due!.Value;await driver.RunDueAsync();
            check(calls==2&&Warning()&&primaryHash==StudioProjectCodec.HashFile(path)&&tempHash==StudioProjectCodec.HashFile(temp),"Repeated failure lost warning/evidence.");
            pass("background autosave failure/restore/retry shows a non-modal warning and retains dirty work/files without early retries");
            File.Copy(temp,Path.Combine(root,"AutosaveWarning-Obstruction-Evidence.txt"));
            check(tempHash==StudioProjectCodec.HashFile(temp),"Synthetic obstruction changed before controlled removal.");File.Delete(temp);
            w._studioSaves.BeforeWriteForTest=()=>
            {
                w._editorInput.Text+="\nNewer edit during recovery save";w.MarkStudioChanged();return Task.CompletedTask;
            };
            await w.SaveEditorProjectToPathV067(path);
            check(w._studioDocument.Dirty&&Warning(),"An older successful snapshot hid the warning while newer edits remained unsaved.");
            w._studioSaves.BeforeWriteForTest=null;
            await w.SaveEditorProjectToPathV067(path);
            check(!w._studioDocument.Dirty&&!Warning()&&!driver.TimerEnabled,"Successful manual save did not clear its autosave warning/dirty timer.");
            pass("successful manual save clears the relevant autosave warning only after work is saved");

            w._editorInput.Text="Unsaved injected permission failure";w.MarkStudioChanged();primaryHash=StudioProjectCodec.HashFile(path);
            w._studioSaves.BeforeWriteForTest=()=>throw new UnauthorizedAccessException("Synthetic permission failure");
            clock=driver.Due!.Value;await driver.RunDueAsync();
            check(driver.LastError is UnauthorizedAccessException&&Warning()&&w._studioDocument.Dirty&&primaryHash==StudioProjectCodec.HashFile(path)&&!File.Exists(temp),
                "Injected permission failure lost work/files or hid its warning.");
            w._studioSaves.BeforeWriteForTest=null;clock=driver.Due!.Value;await driver.RunDueAsync();
            check(driver.LastError is null&&!w._studioDocument.Dirty&&!Warning()&&!driver.TimerEnabled&&driver.Due is null,"Successful autosave retry did not settle error/warning/protection.");
            pass("injected permission failure remains visible and a successful scheduled retry clears its warning/error with no clean polling");

            byte[] original=File.ReadAllBytes(path);File.AppendAllText(path,"Generated external modification");string externalHash=StudioProjectCodec.HashFile(path);
            w._editorInput.Text="Unsaved external conflict work";w.MarkStudioChanged();clock=driver.Due!.Value;await driver.RunDueAsync();
            check(driver.LastError is IOException&&Warning()&&w._studioDocument.Dirty&&externalHash==StudioProjectCodec.HashFile(path)&&!File.Exists(temp),"External conflict was overwritten or hidden.");
            File.Copy(path,Path.Combine(root,"AutosaveWarning-External-Evidence.afterlineproj"));File.WriteAllBytes(path,original);
            w.ShowStudioStorageWarning("settings","Generated unrelated settings warning");await w.SaveEditorProjectToPathV067(path);
            check(!w._studioDocument.Dirty&&w._studioStorageWarningCategory=="settings"&&w._studioStorageWarning?.Visibility==Visibility.Visible,"Project success cleared an unrelated settings warning.");
            w.ClearStudioStorageWarning("settings");
            pass("external-file conflict is retained and project success does not clear an unrelated storage warning");

            w._editorInput.Text="Unsaved before document replacement";w.MarkStudioChanged();
            w._studioSaves.BeforeWriteForTest=()=>throw new IOException("Synthetic failure before replacement");
            clock=driver.Due!.Value;await driver.RunDueAsync();check(Warning(),"Replacement control had no active warning.");
            w._studioSaves.BeforeWriteForTest=null;await driver.StopAsync();var previousDocument=w._studioDocument;w.ResetEditorProjectV067();
            File.WriteAllText(Path.Combine(root,"AutosaveWarning-NewDocument.json"),System.Text.Json.JsonSerializer.Serialize(new{WarningAfterReset=Warning(),DirtyAfterReset=w._studioDocument.Dirty,DocumentReplaced=!ReferenceEquals(previousDocument,w._studioDocument)}));
            check(!Warning()&&!ReferenceEquals(previousDocument,w._studioDocument),"New document retained a previous document's autosave warning.");
            pass("document replacement clears an obsolete autosave warning without changing file recovery policy");
        }
        finally
        {
            w._studioSaves.BeforeWriteForTest=null;await driver.StopAsync();w._settings.Editor.ProjectAutosaveMinutes=interval;
            w.WindowState=WindowState.Normal;w.LoadEditorProjectFromPathV067(prior);
        }
    }
    private static async Task RunStudioRequiredMediaTestsAsync(StudioWorkspace w,string root,Action<bool,string> check,Action<string> pass)
    {
        string prior=Path.Combine(root,"BeforeRequiredMediaTests.afterlineproj");
        await w.SaveEditorProjectToPathV067(prior);w.ResetEditorProjectV067();
        w._editorBaseOriginal=CreateProjectBackgroundBitmapV081(320,180,"White");
        w._editorFilterCommittedCanary=w._editorBaseOriginal;w._editorSyntheticBaseV081=false;w.ApplyEditorImageAdjustments();
        w._editorInput!.Text="Valid generated project";
        w.AddImageLayerFromBitmapV067(CreateProjectBackgroundBitmapV081(24,16,"Black"),"Valid layer",30,20,width:48,height:32);
        w.CommitRectangleSelectionCanary(new Rect(10,20,20,30));w.MarkStudioChanged();
        string valid=Path.Combine(root,"RequiredMediaValid.afterlineproj");await w.SaveEditorProjectToPathV067(valid);
        var envelope=StudioProjectCodec.Load(valid).Snapshot();
        foreach(string mode in new[]{"missing-entry","null-entry","empty-entry","whitespace-entry","absent-asset","null-layer"})
        {
            w.LoadEditorProjectFromPathV067(valid);w._editorInput.Text="Preserve unsaved work "+mode;
            w._editorImageLayersV067[0].X=53;w.CommitRectangleSelectionCanary(new Rect(20,30,15,25));w.MarkStudioChanged();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);w.FlushStudioChanges();
            string stamp=w.StudioStateStamp();var document=w._studioDocument;var state=document.Snapshot();bool dirty=document.Dirty;
            var json=JsonNode.Parse(envelope.ManifestJson)!.AsObject();var layer=json["ImageLayers"]![0]!.AsObject();
            if(mode=="missing-entry")layer.Remove("Entry");
            if(mode=="null-entry")layer["Entry"]=null;
            if(mode=="empty-entry")layer["Entry"]="";
            if(mode=="whitespace-entry")layer["Entry"]="   ";
            if(mode=="absent-asset")layer["Entry"]="layers/absent.png";
            if(mode=="null-layer")json["ImageLayers"]![0]=null;
            string path=Path.Combine(root,"RequiredMedia-"+mode+".afterlineproj");
            StudioProjectCodec.Write(envelope with{ManifestJson=json.ToJsonString()},path,default);
            string hash=StudioProjectCodec.HashFile(path);bool refused=false;
            try{w.LoadEditorProjectFromPathV067(path);}catch(InvalidDataException){refused=true;}
            check(refused,$"Malformed required-media case {mode} was not rejected as invalid data.");
            check(stamp==w.StudioStateStamp(),$"Refused {mode} replaced current text/media/layers/selection.");
            check(ReferenceEquals(document,w._studioDocument)&&state==w._studioDocument.Snapshot()&&dirty==w._studioDocument.Dirty,
                $"Refused {mode} changed current document identity/path/hash/revision/dirty state.");
            check(hash==StudioProjectCodec.HashFile(path),$"Refused {mode} modified the input project.");
        }
        pass("six malformed required-media cases preserve unsaved workspace, document state and input bytes");
        w.LoadEditorProjectFromPathV067(valid);
        check(w._editorInput.Text=="Valid generated project"&&w._editorImageLayersV067.Count==1&&
            w._editorSelectionMaskCanary?.Count(x=>x)==600&&!w._studioDocument.Dirty,"Valid project no longer loads cleanly after refused imports.");
        var optional=JsonNode.Parse(envelope.ManifestJson)!.AsObject();optional["BaseImageEntry"]=null;
        optional["ImageLayers"]![0]!["CollageSourceEntry"]=null;
        var optionalSnapshot=envelope with{ManifestJson=optional.ToJsonString()};
        var optionalManifest=System.Text.Json.JsonSerializer.Deserialize<EditorProjectManifestV067>(optionalSnapshot.ManifestJson)!;
        check(ValidateStudioManifest(optionalManifest,optionalSnapshot).ContainsKey("layers/000.png"),
            "Required-layer validation rejected absent optional base/collage media.");
        pass("valid project reload and optional base/collage references remain supported");
        w.LoadEditorProjectFromPathV067(prior);
    }
    private static int CountLooseColoredPixels(BitmapSource bitmap,Func<byte,byte,byte,bool> match)
    {
        var converted=new FormatConvertedBitmap(bitmap,PixelFormats.Bgra32,null,0);int stride=converted.PixelWidth*4;var data=new byte[stride*converted.PixelHeight];converted.CopyPixels(data,stride,0);
        int count=0;for(int i=0;i<data.Length;i+=4)if(data[i+3]>40&&match(data[i+2],data[i+1],data[i]))count++;return count;
    }
    private static int LeftmostInkColumn(BitmapSource bitmap)
    {
        var converted=new FormatConvertedBitmap(bitmap,PixelFormats.Bgra32,null,0);int stride=converted.PixelWidth*4;var data=new byte[stride*converted.PixelHeight];converted.CopyPixels(data,stride,0);
        for(int x=0;x<converted.PixelWidth;x++)for(int y=0;y<converted.PixelHeight;y++)if(data[y*stride+x*4+3]>128)return x;return -1;
    }
    private static async Task RunStudioTextBlockLookTestsAsync(StudioWorkspace w,string root,Action<bool,string> check,Action<string> pass)
    {
        string prior=Path.Combine(root,"BeforeTextBlockLookTests.afterlineproj");
        await w.SaveEditorProjectToPathV067(prior);w.ResetEditorProjectV067();
        w.AddExtraChatLayerCanary();var a=w._editorExtraChatsCanary[^1];a.Text="Hi";
        w.AddExtraChatLayerCanary();var b=w._editorExtraChatsCanary[^1];b.Text="Hi";

        // Alignment moves the ink inside the block.
        int left=LeftmostInkColumn(w.RenderCanaryChatBitmap(a.Text,a)!);
        a.Alignment=TextAlignment.Center;int center=LeftmostInkColumn(w.RenderCanaryChatBitmap(a.Text,a)!);
        a.Alignment=TextAlignment.Right;int right=LeftmostInkColumn(w.RenderCanaryChatBitmap(a.Text,a)!);
        a.Alignment=null;
        check(left>=0&&center>left+100&&right>center+100,"Block alignment did not move the text left, center and right.");

        // A different font changes the rendering at the same width.
        BitmapSource normal=w.RenderCanaryChatBitmap("Wide text sample",b)!;
        b.FontLabel="\"Courier New\", Courier, monospace";BitmapSource courier=w.RenderCanaryChatBitmap("Wide text sample",b)!;b.FontLabel=null;
        var pixelsA=new byte[normal.PixelWidth*normal.PixelHeight*4];new FormatConvertedBitmap(normal,PixelFormats.Bgra32,null,0).CopyPixels(pixelsA,normal.PixelWidth*4,0);
        var pixelsB=new byte[courier.PixelWidth*courier.PixelHeight*4];new FormatConvertedBitmap(courier,PixelFormats.Bgra32,null,0).CopyPixels(pixelsB,courier.PixelWidth*4,0);
        check(normal.PixelWidth==courier.PixelWidth&&!pixelsA.SequenceEqual(pixelsB),"A block font did not change the rendering.");

        // Stroke and shadow per block, independent of the main chat.
        BitmapSource plain=w.RenderCanaryChatBitmap(a.Text,a)!;
        a.StrokeEnabled=true;a.StrokeWidth=3;a.StrokeColor=Color.FromRgb(255,0,0);
        check(CountColoredPixels(w.RenderCanaryChatBitmap(a.Text,a)!,(r,g,bl)=>r>200&&g<90&&bl<90)>20,"A block stroke color did not show.");
        a.StrokeEnabled=null;a.StrokeWidth=null;a.StrokeColor=null;
        a.ShadowEnabled=true;a.ShadowColor=Color.FromRgb(0,0,255);
        check(CountLooseColoredPixels(w.RenderCanaryChatBitmap(a.Text,a)!,(r,g,bl)=>bl>r+60&&bl>g+60)>20,"A block shadow color did not show.");
        a.ShadowEnabled=null;a.ShadowColor=null;
        w._editorStrokeEnabledCheck!.IsChecked=true;
        BitmapSource mainStroke=w.RenderCanaryChatBitmap(a.Text,a)!;
        a.StrokeEnabled=false;BitmapSource blockOff=w.RenderCanaryChatBitmap(a.Text,a)!;a.StrokeEnabled=null;
        w._editorStrokeEnabledCheck.IsChecked=false;
        check(mainStroke.PixelWidth>plain.PixelWidth&&blockOff.PixelWidth==plain.PixelWidth,"A block could not turn off the main chat stroke.");
        pass("a block has its own alignment, font, stroke and shadow, and can differ from the main chat");

        // Colors for highlighted text inside a block, with splitting and pruning.
        a.Text="Alpha one\nBeta two";w.SelectExtraChatLayerCanary(a);
        var input=w._editorExtraChatInputCanary!;
        input.Select(0,5);w.ApplyBlockColorV1(Color.FromRgb(255,0,0));
        check(a.TextRanges.Count==1&&a.TextRanges[0].Start==0&&a.TextRanges[0].Length==5&&a.TextRanges[0].Text=="Alpha","Highlighted text did not get a range color.");
        int partial=CountColoredPixels(w.RenderCanaryChatBitmap(a.Text,a)!,(r,g,bl)=>r>200&&g<90&&bl<90);
        a.TextColor=Color.FromRgb(255,0,0);int whole=CountColoredPixels(w.RenderCanaryChatBitmap(a.Text,a)!,(r,g,bl)=>r>200&&g<90&&bl<90);a.TextColor=null;
        check(partial>0&&partial<whole,"A highlighted range colored the wrong amount of text.");
        input.Select(2,2);w.ApplyBlockColorV1(Color.FromRgb(0,0,255));
        check(a.TextRanges.Count==3&&a.TextRanges.Count(r=>r.Color==Color.FromRgb(255,0,0))==2&&a.TextRanges.Count(r=>r.Color==Color.FromRgb(0,0,255))==1,"Recoloring inside a range did not split it.");
        input.Select(0,0);
        a.Text="Zeta one\nBeta two";w.PruneBlockStyleV1(a);
        check(a.TextRanges.Count==0,"Stale range colors were not dropped after the text changed.");
        a.Text="Alpha one\nBeta two";input.Text=a.Text;
        pass("highlighted text in a block takes its own colors, splits ranges and drops stale ones after edits");

        // Save and reopen, and an older project without the new fields.
        a.FontLabel="Tahoma";a.Alignment=TextAlignment.Center;a.StrokeEnabled=true;a.StrokeWidth=2;a.StrokeColor=Color.FromRgb(255,255,255);a.ShadowEnabled=false;a.ShadowColor=Color.FromRgb(0,0,0);
        input.Select(0,5);w.ApplyBlockColorV1(Color.FromRgb(255,165,0));input.Select(0,0);
        string saved=Path.Combine(root,"TextBlockLookSaved.afterlineproj");await w.SaveEditorProjectToPathV067(saved);
        w.LoadEditorProjectFromPathV067(saved);
        CanaryChatLayer restored=w._editorExtraChatsCanary[0];
        check(restored.FontLabel=="Tahoma"&&restored.Alignment==TextAlignment.Center&&restored.StrokeEnabled==true&&restored.StrokeWidth==2&&restored.StrokeColor==Color.FromRgb(255,255,255)&&restored.ShadowEnabled==false&&restored.ShadowColor==Color.FromRgb(0,0,0)&&restored.TextRanges.Count==1&&restored.TextRanges[0].Text=="Alpha"&&restored.TextRanges[0].Color==Color.FromRgb(255,165,0),"Block look did not survive save and reopen.");
        check(w._editorExtraChatsCanary[1].FontLabel is null&&w._editorExtraChatsCanary[1].Alignment is null&&w._editorExtraChatsCanary[1].TextRanges.Count==0,"An unstyled block gained a look on reopen.");
        var envelope=StudioProjectCodec.Load(saved).Snapshot();var json=JsonNode.Parse(envelope.ManifestJson)!.AsObject();
        foreach(JsonNode? chat in json["ExtraChats"]!.AsArray())foreach(string key in new[]{"FontLabel","Alignment","StrokeEnabled","StrokeWidth","StrokeColor","ShadowEnabled","ShadowColor","TextRanges"})chat!.AsObject().Remove(key);
        string legacy=Path.Combine(root,"TextBlockLookLegacy.afterlineproj");StudioProjectCodec.Write(envelope with{ManifestJson=json.ToJsonString()},legacy,default);
        w.LoadEditorProjectFromPathV067(legacy);
        check(w._editorExtraChatsCanary.All(c=>c.FontLabel is null&&c.Alignment is null&&c.StrokeEnabled is null&&c.TextRanges.Count==0),"A project without the look fields did not open with default looks.");
        pass("block look saves and reopens; projects without the new fields open with default looks");
        w.LoadEditorProjectFromPathV067(prior);
    }

    private static int CountColoredPixels(BitmapSource bitmap,Func<byte,byte,byte,bool> match)
    {
        var converted=new FormatConvertedBitmap(bitmap,PixelFormats.Bgra32,null,0);int stride=converted.PixelWidth*4;var data=new byte[stride*converted.PixelHeight];converted.CopyPixels(data,stride,0);
        int count=0;for(int i=0;i<data.Length;i+=4)if(data[i+3]>128&&match(data[i+2],data[i+1],data[i]))count++;return count;
    }
    private static async Task RunStudioTextBlockColorTestsAsync(StudioWorkspace w,string root,Action<bool,string> check,Action<string> pass)
    {
        // Hex parsing and recent colors.
        foreach((string? text,bool ok,byte alpha,byte red,byte green,byte blue) in new (string?,bool,byte,byte,byte,byte)[]{("#FF8800",true,255,255,136,0),("ff8800",true,255,255,136,0),("#F80",true,255,255,136,0),("#80FF8800",true,128,255,136,0),("  #00ff00 ",true,255,0,255,0),("#GG0000",false,0,0,0,0),("",false,0,0,0,0),("#12345",false,0,0,0,0),(null,false,0,0,0,0)})
        {
            bool parsed=TryParseHexColorV1(text,out Color color);
            check(parsed==ok&&(!ok||(color.A==alpha&&color.R==red&&color.G==green&&color.B==blue)),$"Hex parsing failed for '{text}'.");
        }
        check(FormatHexColorV1(Color.FromRgb(255,136,0))=="#FF8800"&&FormatHexColorV1(Color.FromArgb(128,255,136,0))=="#80FF8800","Hex formatting is wrong.");
        for(int i=0;i<10;i++)w.RememberRecentColorV1(Color.FromRgb((byte)i,(byte)i,(byte)i));
        check(w.RecentColorsV1.Count==8&&w.RecentColorsV1[0]==Color.FromRgb(9,9,9),"Recent colors did not keep the newest eight.");
        w.RememberRecentColorV1(Color.FromRgb(5,5,5));
        check(w.RecentColorsV1.Count==8&&w.RecentColorsV1[0]==Color.FromRgb(5,5,5)&&w.RecentColorsV1.Count(c=>c==Color.FromRgb(5,5,5))==1,"A reused recent color did not move to the front once.");
        pass("hex colors parse (#RGB, #RRGGBB, #AARRGGBB) and recent colors keep the newest eight without duplicates");

        // Main chat: a hex color applies to the selected line.
        string prior=Path.Combine(root,"BeforeTextBlockTests.afterlineproj");
        await w.SaveEditorProjectToPathV067(prior);w.ResetEditorProjectV067();
        w._editorInput!.Text="Line one\nLine two";w.RenderEditorChatOverlay();
        check(w._editorLineColorList is {Items.Count:>=2},"Main chat line list was not populated.");
        w._editorLineColorList!.SelectedIndex=1;w.ApplyMainChatChooserColorV1(Color.FromRgb(10,200,30));
        check(w._editorLineColorOverrides.Values.Contains(Color.FromRgb(10,200,30)),"A chooser color did not apply to the selected main chat line.");
        pass("a chosen hex color applies to the selected main chat line");

        // Extra text blocks: own size, width, spacing, color, per-line color.
        w.ResetEditorProjectV067();
        w.AddExtraChatLayerCanary();var a=w._editorExtraChatsCanary[^1];a.Text="Alpha one\nBeta two";
        w.AddExtraChatLayerCanary();var b=w._editorExtraChatsCanary[^1];b.Text=a.Text;
        BitmapSource plain=w.RenderCanaryChatBitmap(a.Text,a)!;
        a.FontSize=36;BitmapSource big=w.RenderCanaryChatBitmap(a.Text,a)!;a.FontSize=null;
        check(big.PixelHeight>plain.PixelHeight,"A larger block font size did not make the block taller.");
        a.Width=500;BitmapSource narrow=w.RenderCanaryChatBitmap(a.Text,a)!;a.Width=null;
        check(narrow.PixelWidth<plain.PixelWidth&&narrow.PixelWidth>=320,"A block width override did not change the block width.");
        check(CountColoredPixels(plain,(r,g,bl)=>r>200&&g<90&&bl<90)==0,"The default block already contained red text.");
        a.TextColor=Color.FromRgb(255,0,0);
        check(CountColoredPixels(w.RenderCanaryChatBitmap(a.Text,a)!,(r,g,bl)=>r>200&&g<90&&bl<90)>20,"A whole-block color did not color the text.");
        a.TextColor=null;a.LineColors[1]=Color.FromRgb(0,0,255);
        check(CountColoredPixels(w.RenderCanaryChatBitmap(a.Text,a)!,(r,g,bl)=>bl>200&&r<90&&g<90)>20,"A per-line block color did not color the line.");
        check(CountColoredPixels(w.RenderCanaryChatBitmap(b.Text,b)!,(r,g,bl)=>bl>200&&r<90&&g<90)==0,"One block's color leaked into another block.");
        a.TextColor=Color.FromRgb(0,255,0);var map=w.BuildBlockColorOverridesV1(a,a.Text,false);
        check(map[0]==Color.FromRgb(0,255,0)&&map[1]==Color.FromRgb(0,0,255),"A per-line color did not take priority over the whole-block color.");
        a.TextColor=null;a.LineColors.Clear();
        pass("extra text blocks render with their own font size, width, whole-block color and per-line colors, without leaking into other blocks");

        // UI actions: line selected colors that line; none selected colors the block; Auto clears.
        w.SelectExtraChatLayerCanary(a);
        check(w._editorBlockLineListV1 is {Items.Count:2},"The block line list was not populated.");
        w._editorBlockLineListV1!.SelectedIndex=1;w.ApplyBlockColorV1(Color.FromRgb(1,2,3));
        check(a.LineColors.TryGetValue(1,out Color lineColor)&&lineColor==Color.FromRgb(1,2,3)&&a.TextColor is null,"A color with a line selected did not color only that line.");
        w._editorBlockLineListV1.SelectedItem=null;w.ApplyBlockColorV1(Color.FromRgb(4,5,6));
        check(a.TextColor==Color.FromRgb(4,5,6),"A color with no line selected did not color the block.");
        w.ApplyBlockColorV1(null);
        check(a.TextColor is null&&a.LineColors.Count==0,"Auto did not clear the block colors.");
        pass("block color actions: selected line, whole block and Auto");

        // Save/reopen keeps block style; a project without the new fields still opens.
        a.FontSize=30;a.Width=640;a.LineSpacing=4;a.TextColor=Color.FromRgb(255,165,0);a.LineColors[0]=Color.FromRgb(0,0,255);
        string saved=Path.Combine(root,"TextBlocksSaved.afterlineproj");await w.SaveEditorProjectToPathV067(saved);
        w.LoadEditorProjectFromPathV067(saved);
        CanaryChatLayer restored=w._editorExtraChatsCanary[0];
        check(w._editorExtraChatsCanary.Count==2&&restored.FontSize==30&&restored.Width==640&&restored.LineSpacing==4&&restored.TextColor==Color.FromRgb(255,165,0)&&restored.LineColors[0]==Color.FromRgb(0,0,255),"Block style did not survive save and reopen.");
        check(w._editorExtraChatsCanary[1].FontSize is null&&w._editorExtraChatsCanary[1].TextColor is null&&w._editorExtraChatsCanary[1].LineColors.Count==0,"An unstyled block gained a style on reopen.");
        var envelope=StudioProjectCodec.Load(saved).Snapshot();var json=JsonNode.Parse(envelope.ManifestJson)!.AsObject();
        foreach(JsonNode? chat in json["ExtraChats"]!.AsArray())foreach(string key in new[]{"FontSize","Width","LineSpacing","TextColor","LineColors"})chat!.AsObject().Remove(key);
        string legacy=Path.Combine(root,"TextBlocksLegacy.afterlineproj");StudioProjectCodec.Write(envelope with{ManifestJson=json.ToJsonString()},legacy,default);
        w.LoadEditorProjectFromPathV067(legacy);
        check(w._editorExtraChatsCanary.Count==2&&w._editorExtraChatsCanary.All(c=>c.FontSize is null&&c.TextColor is null&&c.LineColors.Count==0)&&w._editorExtraChatsCanary[0].Text=="Alpha one\nBeta two","A project without block style fields did not open unchanged.");
        pass("block style saves and reopens; projects without the new fields open with default styles");
        w.LoadEditorProjectFromPathV067(prior);
    }

    private static byte[] BasePx(BitmapSource bitmap,int x,int y)
    {var p=new byte[4];new FormatConvertedBitmap(bitmap,PixelFormats.Pbgra32,null,0).CopyPixels(new Int32Rect(x,y,1,1),p,4,0);return p;}
    private static async Task RunStudioBasePaintTestsAsync(StudioWorkspace w,string root,Action<bool,string> check,Action<string> pass)
    {
        string prior=Path.Combine(root,"BeforeBasePaintTests.afterlineproj");
        await w.SaveEditorProjectToPathV067(prior);w.ResetEditorProjectV067();
        w._editorBaseOriginal=CreateProjectBackgroundBitmapV081(320,180,"White");
        w._editorFilterCommittedCanary=w._editorBaseOriginal;w._editorSyntheticBaseV081=false;w.ApplyEditorImageAdjustments();
        w._editorInput!.Text="Base paint project";
        w._editorLayerPaintColorV068??=new System.Windows.Controls.ComboBox();
        if(!w._editorLayerPaintColorV068.Items.Contains("Black"))w._editorLayerPaintColorV068.Items.Add("Black");
        w._editorLayerPaintColorV068.SelectedItem="Black";
        if(w._editorLayerBrushSizeV068 is not null)w._editorLayerBrushSizeV068.Value=20;else w._settings.Editor.BrushSize=20;
        async Task Settle(){await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);w.FlushStudioChanges();}

        // Paint, then erase, directly on the base.
        check(w.CanPaintBaseV1(out _),"A still base was not paintable.");
        check(w.TryBeginBasePaintStrokeV1(new Point(100,90),false),"Base paint stroke did not start.");
        w.ContinueBasePaintStrokeV1(new Point(140,90));w.EndBasePaintStrokeV1();await Settle();
        var painted=BasePx(w._editorBaseOriginal!,120,90);var untouched=BasePx(w._editorBaseOriginal!,10,10);
        check(painted[0]<40&&painted[1]<40&&painted[2]<40&&painted[3]==255,"Base paint did not darken the stroke.");
        check(untouched[0]==255&&untouched[3]==255,"Base paint changed pixels outside the stroke.");
        check(w._editorBaseOriginal is WriteableBitmap&&ReferenceEquals(w._editorBaseOriginal,w._editorFilterCommittedCanary),"Base bitmap references diverged after painting.");
        check(w.BasePaintUndoCountV1==1&&w.BasePaintLastEditTileCountV1>=1&&w.BasePaintLastEditTileCountV1<=8,"Undo entry did not store only the touched tiles.");
        check(w._studioDocument.Dirty,"Painting the base did not mark the project changed.");
        check(w.TryBeginBasePaintStrokeV1(new Point(120,90),true),"Base erase stroke did not start.");
        w.EndBasePaintStrokeV1();await Settle();
        check(BasePx(w._editorBaseOriginal!,120,90)[3]<40,"Base erase did not make pixels transparent.");
        pass("base paint and erase edit only the stroke, keep one bitmap, store tile history and mark the project changed");

        // Undo/redo order across base paint, paint layer add and layer paint.
        w.AddPaintLayerV1();var layer=w._editorSelectedImageLayerV067;
        check(layer is not null&&layer.Name=="Paint layer 1"&&layer.Bitmap.PixelWidth==320&&layer.Bitmap.PixelHeight==180&&BasePx(layer.Bitmap,160,90)[3]==0&&w._editorImageLayersV067.Count==1,"Blank paint layer was not created at base size, transparent and selected.");
        w.PushLayerEditHistoryV068(layer!,"layer painting");w.BeginLayerPixelStrokeV068(layer!,new Point(40,40));w.EndLayerPointerInteractionV068();
        check(BasePx(layer!.Bitmap,40,40)[3]==255,"Painting on the blank layer did not work.");
        w.UndoActiveEditorHistoryV080(false);
        check(BasePx(w._editorSelectedImageLayerV067!.Bitmap,40,40)[3]==0,"Undo did not remove the layer stroke first.");
        w.UndoActiveEditorHistoryV080(false);
        check(w._editorImageLayersV067.Count==0,"Second undo did not remove the added paint layer.");
        w.UndoActiveEditorHistoryV080(false);
        check(BasePx(w._editorBaseOriginal!,120,90)[3]==255&&BasePx(w._editorBaseOriginal!,120,90)[0]<40,"Third undo did not restore the painted (pre-erase) base.");
        w.UndoActiveEditorHistoryV080(false);
        var restored=BasePx(w._editorBaseOriginal!,120,90);
        check(restored[0]==255&&restored[1]==255&&restored[2]==255&&restored[3]==255,"Fourth undo did not restore the original base.");
        w.UndoActiveEditorHistoryV080(true);
        check(BasePx(w._editorBaseOriginal!,120,90)[0]<40,"Redo did not repaint the stroke.");
        pass("undo and redo follow edit order across base strokes, layer additions and layer strokes");

        // Save and reopen keeps the painted pixels.
        string saved=Path.Combine(root,"BasePaintSaved.afterlineproj");await w.SaveEditorProjectToPathV067(saved);
        w.LoadEditorProjectFromPathV067(saved);
        var reopened=BasePx(w._editorBaseOriginal!,120,90);
        check(reopened[0]<40&&reopened[3]==255&&!w._studioDocument.Dirty,"Painted base did not survive save and reopen cleanly.");
        pass("painted base saves and reopens with the same pixels and a clean document");

        // Refusals: animated GIF base and pending filter preview.
        string gif=Path.Combine(root,"base-paint.gif");
        {var enc=new GifBitmapEncoder();for(int i=0;i<3;i++)enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(32,24,96,96,PixelFormats.Indexed8,new BitmapPalette(new[]{Colors.Black,Colors.White}),new byte[32*24],32)));using var f=File.Create(gif);enc.Save(f);}
        w.LoadEditorMediaV060(gif);
        check(w.EditorHasAnimatedGifV060&&!w.CanPaintBaseV1(out string gifReason)&&gifReason.Contains("GIF",StringComparison.Ordinal),"Animated GIF base was not refused with a message.");
        int undoBefore=w.BasePaintUndoCountV1;
        check(!w.TryBeginBasePaintStrokeV1(new Point(5,5),false)&&w.BasePaintUndoCountV1==undoBefore,"A refused GIF stroke changed history.");
        w.LoadEditorProjectFromPathV067(saved);
        w._editorFilterPreviewCanary=w._editorBaseOriginal;
        check(!w.CanPaintBaseV1(out string previewReason)&&previewReason.Contains("filter preview",StringComparison.Ordinal),"A pending filter preview did not block base painting.");
        w._editorFilterPreviewCanary=null;
        pass("animated GIF bases and pending filter previews refuse base painting with a message");

        // Large base: a stroke stores a handful of tiles, not a copy of the base.
        w.ResetEditorProjectV067();
        w._editorBaseOriginal=CreateProjectBackgroundBitmapV081(4000,3000,"White");w._editorFilterCommittedCanary=w._editorBaseOriginal;w._editorSyntheticBaseV081=false;w.ApplyEditorImageAdjustments();
        check(w.TryBeginBasePaintStrokeV1(new Point(2000,1500),false),"Large base stroke did not start.");w.ContinueBasePaintStrokeV1(new Point(2100,1500));w.EndBasePaintStrokeV1();
        check(w.BasePaintLastEditTileCountV1>=1&&w.BasePaintLastEditTileCountV1<=8,"A stroke on a large base stored more than a few tiles.");
        w.UndoActiveEditorHistoryV080(false);check(BasePx(w._editorBaseOriginal!,2050,1500)[0]==255,"Undo on a large base did not restore the pixels.");
        pass("a stroke on a 4000 x 3000 base stores only a few tiles and undoes exactly");
        w.LoadEditorProjectFromPathV067(prior);
    }

    private static void RunStudioTooltipReadabilityTests(Action<bool,string> check,Action<string> pass)
    {
        static double Luminance(Color c)
        {
            static double Channel(byte v){double s=v/255.0;return s<=0.03928?s/12.92:Math.Pow((s+0.055)/1.055,2.4);}
            return 0.2126*Channel(c.R)+0.7152*Channel(c.G)+0.0722*Channel(c.B);
        }
        check(Application.Current?.TryFindResource(typeof(System.Windows.Controls.ToolTip)) is Style,"Studio has no ToolTip style, so tooltips use the light system background with light text.");
        var shortTip=new System.Windows.Controls.ToolTip{Content="Short tip"};
        var longTip=new System.Windows.Controls.ToolTip{Content=string.Join(" ",Enumerable.Repeat("This is a long explanatory tooltip sentence that must wrap instead of running off the screen.",6))};
        foreach(var tip in new[]{shortTip,longTip}){tip.ApplyTemplate();tip.Measure(new Size(5000,5000));}
        foreach(var tip in new[]{shortTip,longTip})
        {
            check(tip.Background is SolidColorBrush&&tip.Foreground is SolidColorBrush,"Tooltip brushes were not themed.");
            double l1=Luminance(((SolidColorBrush)tip.Background).Color),l2=Luminance(((SolidColorBrush)tip.Foreground).Color);
            double ratio=(Math.Max(l1,l2)+0.05)/(Math.Min(l1,l2)+0.05);
            check(ratio>=7.0,$"Tooltip text/background contrast {ratio:0.0}:1 is below 7:1.");
        }
        check(longTip.DesiredSize.Width<=442&&longTip.DesiredSize.Height>shortTip.DesiredSize.Height*3,"Long tooltip did not wrap within the maximum width.");
        pass("tooltips use the themed dark style: contrast at least 7:1 and long text wraps within 440 px");
    }

    // Compact 1-bit PNG: small file, large claimed pixel count, so limits are exercised without large buffers.
    private static byte[] LargeDimensionPng(int width,int height)
    {
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width,height,96,96,PixelFormats.BlackWhite,null,new byte[(width+7)/8*height],(width+7)/8)));
        using var stream=new MemoryStream();encoder.Save(stream);return stream.ToArray();
    }
    private static async Task RunStudioHeaderLimitTestsAsync(StudioWorkspace w,string root,Action<bool,string> check,Action<string> pass)
    {
        string prior=Path.Combine(root,"BeforeHeaderLimitTests.afterlineproj");
        await w.SaveEditorProjectToPathV067(prior);w.ResetEditorProjectV067();
        w._editorBaseOriginal=CreateProjectBackgroundBitmapV081(320,180,"White");
        w._editorFilterCommittedCanary=w._editorBaseOriginal;w._editorSyntheticBaseV081=false;w.ApplyEditorImageAdjustments();
        w._editorInput!.Text="Header limit project";
        w.AddImageLayerFromBitmapV067(CreateProjectBackgroundBitmapV081(24,16,"Black"),"Valid layer",30,20,width:48,height:32);w.MarkStudioChanged();
        string valid=Path.Combine(root,"HeaderLimitValid.afterlineproj");await w.SaveEditorProjectToPathV067(valid);
        var envelope=StudioProjectCodec.Load(valid).Snapshot();

        // Standalone media: within-limit files still load; over-limit files are refused with the unchanged message.
        string okPng=Path.Combine(root,"within-limit.png");await File.WriteAllBytesAsync(okPng,LargeDimensionPng(64,48));
        var loaded=PrepareStudioMedia(okPng);check(loaded.Source.PixelWidth==64&&loaded.Source.PixelHeight==48&&loaded.Frames is null,"Within-limit PNG did not load.");
        string bigPng=Path.Combine(root,"over-limit.png");await File.WriteAllBytesAsync(bigPng,LargeDimensionPng(10000,10000));
        string message="";try{PrepareStudioMedia(bigPng);}catch(InvalidDataException ex){message=ex.Message;}
        check(message=="Media exceeds the provisional decoded-image budget.","Over-limit standalone image was not refused with the existing message.");
        string gif=Path.Combine(root,"within-limit.gif");
        {var enc=new GifBitmapEncoder();for(int i=0;i<3;i++)enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(32,24,96,96,PixelFormats.Indexed8,new BitmapPalette(new[]{Colors.Black,Colors.White}),new byte[32*24],32)));using var f=File.Create(gif);enc.Save(f);}
        var animated=PrepareStudioMedia(gif);check(animated.Frames is {Count:3}&&animated.Delays is {Count:3},"Within-limit GIF did not load all frames.");
        pass("standalone images/GIFs: within-limit media loads unchanged; over-limit media refused with the existing message");

        // Project: per-image and aggregate limits refuse before the workspace is reset, preserving live work and input bytes.
        foreach(string mode in new[]{"image-over-64mp","aggregate-over-128mp"})
        {
            w.LoadEditorProjectFromPathV067(valid);w._editorInput.Text="Preserve unsaved work "+mode;w.MarkStudioChanged();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);w.FlushStudioChanges();
            string stamp=w.StudioStateStamp();var document=w._studioDocument;var state=document.Snapshot();bool dirty=document.Dirty;
            var json=JsonNode.Parse(envelope.ManifestJson)!.AsObject();var layers=json["ImageLayers"]!.AsArray();var assets=envelope.Assets.ToBuilder();
            if(mode=="image-over-64mp")assets["layers/000.png"]=System.Collections.Immutable.ImmutableArray.Create(LargeDimensionPng(10000,10000));
            else
            {
                byte[] part=LargeDimensionPng(8000,8000);assets["layers/000.png"]=System.Collections.Immutable.ImmutableArray.Create(part);
                for(int i=1;i<3;i++){var copy=layers[0]!.DeepClone().AsObject();copy["Entry"]=$"layers/{i:000}.png";layers.Add(copy);assets[$"layers/{i:000}.png"]=System.Collections.Immutable.ImmutableArray.Create(LargeDimensionPng(8000,8000+i));}
            }
            string path=Path.Combine(root,"HeaderLimit-"+mode+".afterlineproj");
            StudioProjectCodec.Write(envelope with{ManifestJson=json.ToJsonString(),Assets=assets.ToImmutable()},path,default);
            string hash=StudioProjectCodec.HashFile(path);string error="";
            try{w.LoadEditorProjectFromPathV067(path);}catch(InvalidDataException ex){error=ex.Message;}
            check(error==(mode=="image-over-64mp"?"A project image exceeds the provisional 64-megapixel decode budget.":"Project exceeds the provisional aggregate decode budget."),$"Case {mode} refused with an unexpected result: {error}");
            check(stamp==w.StudioStateStamp()&&ReferenceEquals(document,w._studioDocument)&&state==w._studioDocument.Snapshot()&&dirty==w._studioDocument.Dirty,$"Refused {mode} changed live work or document state.");
            check(hash==StudioProjectCodec.HashFile(path),$"Refused {mode} modified the input project.");
        }
        pass("project per-image and aggregate pixel limits refuse with the existing messages, preserving live work, document state and input bytes");
        w.LoadEditorProjectFromPathV067(valid);
        check(w._editorInput.Text=="Header limit project"&&w._editorImageLayersV067.Count==1&&!w._studioDocument.Dirty,"Valid project no longer loads after limit refusals.");
        w.LoadEditorProjectFromPathV067(prior);
    }
    private static async Task RunStudioSelectionOverlayTestsAsync(StudioWorkspace w,string root,Action<bool,string> check,Action<string> pass)
    {
        string prior=Path.Combine(root,"BeforeSelectionTests.afterlineproj");
        await w.SaveEditorProjectToPathV067(prior);
        foreach(var size in new[]{new Size(800,450),new Size(320,180),new Size(401,257)})
        {
            w._editorBaseOriginal=CreateProjectBackgroundBitmapV081((int)size.Width,(int)size.Height,"White");
            w._editorFilterCommittedCanary=w._editorBaseOriginal;w._editorSyntheticBaseV081=false;
            w.ApplyEditorImageAdjustments();
            foreach(double zoom in new[]{.5,1,1.5})
            {
                w.SetEditorZoom(zoom);w.UpdateLayout();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                foreach(FrameworkElement overlay in new FrameworkElement[]{w._editorSelectionOverlayCanary!,w._editorSnapGuideCanvasCanary!,w._editorSelectionBoundaryImageCanary!})
                {
                    Point origin=overlay.TranslatePoint(new Point(0,0),w._editorComposition!);
                    check(Math.Abs(origin.X)<.01&&Math.Abs(origin.Y)<.01,
                        $"Pasteboard shifted {overlay.GetType().Name} by {origin} for {size} at zoom {zoom}.");
                }
                Point a=w._editorComposition!.TranslatePoint(new Point(30.25,40.25),w._editorSelectionOverlayCanary!);
                Point b=w._editorComposition.TranslatePoint(new Point(69.75,69.75),w._editorSelectionOverlayCanary!);
                w.CommitRectangleSelectionCanary(NormalizeRectCanary(w.ClampSelectionPointCanary(a),w.ClampSelectionPointCanary(b)));
                check(w._editorSelectionMaskCanary?.Count(value=>value)==1200,
                    $"Visible image rectangle mapped to the wrong selection for {size} at zoom {zoom}.");
                check(w._editorSelectionMaskCanary![40*(int)size.Width+30]&&!w._editorSelectionMaskCanary[0],
                    "Selection moved away from the requested image pixels.");
                w.ClearSelectionCanary();
            }
        }
        pass("selection, boundary and snap overlays share the image origin across three sizes and zoom levels");
        pass("image-to-selection coordinates preserve the requested 40x30 pixel mask across pasteboard layouts");
        w.LoadEditorProjectFromPathV067(prior);w.SetEditorZoom(1);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }
    private static async Task RunStudioDropRoutingTestsAsync(StudioWorkspace w,string root,Action<bool,string> check,Action<string> pass)
    {
        string prior=Path.Combine(root,"BeforeDropTests.afterlineproj");await w.SaveEditorProjectToPathV067(prior);
        w.AddImageLayerFromBitmapV067(CreateProjectBackgroundBitmapV081(16,12,"White"),"Routing layer",30,25,width:32,height:24);
        var constructor=typeof(DragEventArgs).GetConstructors(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic).Single();
        DragEventArgs Event(IDataObject data,RoutedEvent routed,DependencyObject target)
        {
            var args=(DragEventArgs)constructor.Invoke(new object[]{data,DragDropKeyStates.LeftMouseButton,DragDropEffects.Copy|DragDropEffects.Move,target,new Point(20,20)});args.RoutedEvent=routed;return args;
        }
        DragEventArgs Over(IDataObject data,UIElement target){var args=Event(data,DragDrop.PreviewDragOverEvent,target);target.RaiseEvent(args);return args;}
        void Drop(IDataObject data,UIElement target){var args=Event(data,DragDrop.PreviewDropEvent,target);target.RaiseEvent(args);if(!args.Handled){args.RoutedEvent=DragDrop.DropEvent;target.RaiseEvent(args);}}
        var moving=w._editorImageLayersV067[^1];var internalData=new DataObject(EditorLayerDragFormatV069,moving.Id);
        check(Over(internalData,w._editorLayerListV067!).Effects==DragDropEffects.Move,"Ancestor preview rejected the internal row format.");
        Drop(internalData,w._editorLayerListV067!);
        check(ReferenceEquals(w._editorImageLayersV067[0],moving),"Internal drop did not reach row reorder handler.");
        w.MarkStudioChanged();string ordered=Path.Combine(root,"Reordered.afterlineproj");await w.SaveEditorProjectToPathV067(ordered);
        var names=w._editorImageLayersV067.Select(l=>l.Name).ToArray();w.LoadEditorProjectFromPathV067(ordered);
        check(names.SequenceEqual(w._editorImageLayersV067.Select(l=>l.Name)),"Reordered stack did not persist.");
        pass("internal layer preview/drop routes reorder and preserve saved stack");
        string image=Path.Combine(root,"Dropped.png");var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(CreateProjectBackgroundBitmapV081(12,10,"White")));using(var output=File.Create(image))encoder.Save(output);
        string hash=StudioProjectCodec.HashFile(image);var files=new DataObject(DataFormats.FileDrop,new[]{image});int count=w._editorImageLayersV067.Count;
        check(Over(files,w._editorLayerListV067!).Effects==DragDropEffects.Copy,"External image drop was stolen by row reordering.");
        Drop(files,w._editorLayerListV067!);
        check(w._editorImageLayersV067.Count==count+1&&w._editorImageLayersV067[^1].Name=="Dropped.png"&&StudioProjectCodec.HashFile(image)==hash,"External image import changed/refused its source.");
        pass("external file drop still imports as image without modifying source");
        string unsupported=Path.Combine(root,"Unsupported.txt");File.WriteAllText(unsupported,"Generated unsupported file");count=w._editorImageLayersV067.Count;
        foreach(var data in new IDataObject[]{new DataObject(DataFormats.Text,"Generated text"),new DataObject(DataFormats.FileDrop,new[]{unsupported}),new DataObject(DataFormats.FileDrop,new[]{Path.Combine(root,"Missing.png")})})
        {check(Over(data,w._editorLayerListV067!).Effects==DragDropEffects.None,"Unsupported payload accepted.");Drop(data,w._editorLayerListV067!);}
        check(w._editorImageLayersV067.Count==count&&File.ReadAllText(unsupported)=="Generated unsupported file","Rejected drop mutated document/input.");
        pass("text, unsupported and missing file drops remain refused");
        moving=w._editorImageLayersV067[0];internalData=new DataObject(EditorLayerDragFormatV069,moving.Id);
        check(Over(internalData,w._editorPreviewScroll!).Effects==DragDropEffects.None,"Row payload bypassed file policy outside Layers.");
        Drop(internalData,w._editorPreviewScroll!);check(w._editorImageLayersV067.Count==count,"Outside-list row drop imported media.");
        pass("internal drag bypass is limited to the Layers list");
        w.LoadEditorProjectFromPathV067(prior);
    }

}
