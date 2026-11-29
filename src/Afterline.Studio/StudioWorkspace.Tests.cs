// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Afterline.Models;

namespace Afterline.Studio;

public partial class StudioWorkspace
{
    internal static async Task RunWorkspaceTestsAsync(string root)
    {
        var results = new List<string>();
        void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
        void Pass(string name) { results.Add("PASS " + name); File.WriteAllLines(Path.Combine(root,"RESULT.txt"),results); }
        var window = new StudioWorkspace { WorkspaceClosedForTest = () => { } };
        window.Show(); window.ShellEnterEditor();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
        window.VerifyEditorCreativeToolPrimitivesV081();
        Check(window._editorToolPanels.Keys.Contains("chat") && window._editorFilterPresetCanary is not null && window._editorRightSidebarV067 is not null,$"Full workspace panels missing: {string.Join(',',window._editorToolPanels.Keys)}; composition={window._editorComposition is not null}; host={window._editorToolPanelHost?.Parent?.GetType().Name}; right={window._editorRightSidebarV067 is not null}.");
        Check(!window._studioAutosave!.TimerEnabled && !window._studioDocument.Dirty,"Empty workspace started dirty/autosave.");
        Pass("workspace construction, full tool panels, geometry/alpha/proofing primitives, clean autosave");
        var source = CreateProjectBackgroundBitmapV081(320,180,"Transparent");
        window._editorBaseOriginal = source; window._editorFilterCommittedCanary = source; window._editorSyntheticBaseV081 = false;
        window.ApplyEditorImageAdjustments();
        window._editorInput!.Text = "[12:00:00] Same message\n[12:00:00] Same message";
        var lines = window._editorInput.Text.Split('\n');
        window._editorExactChatColorsV068 = new Dictionary<int,ChatColorLineRecord>
        {
            [0] = new(){ Text=lines[0],ColorRuns=new(){new ChatColorRun(0,lines[0].Length,18,171,52)} },
            [1] = new(){ Text=lines[1],ColorRuns=new(){new ChatColorRun(0,lines[1].Length,192,52,239)} }
        };
        window.RenderEditorChatOverlay();
        window.AddImageLayerFromBitmapV067(CreateProjectBackgroundBitmapV081(24,24,"White"),"Synthetic layer",12,18,width:48,height:72);
        window._editorSelectionMaskCanary = Enumerable.Range(0,320*180).Select(i => i%3==0).ToArray();
        window._editorSelectionWidthCanary=320;window._editorSelectionHeightCanary=180;
        window._editorCropNormalizedV060=new Rect(.1,.1,.8,.8);
        window.MarkStudioChanged();
        Check(window._studioDocument.Dirty && window._studioAutosave.TimerEnabled,"Edited workspace did not arm dirty protection.");
        string project=Path.Combine(root,"Synthetic.afterlineproj");
        await window.SaveEditorProjectToPathV067(project);
        Check(!window._studioDocument.Dirty && !window._studioAutosave.TimerEnabled,"Saved workspace stayed dirty.");
        var saved=StudioProjectCodec.Load(project).Snapshot();
        var json=JsonNode.Parse(saved.ManifestJson)!;
        Check(json["ExactChatColors"]!.AsArray().Count==2 && json["ImageLayers"]!.AsArray().Count==1,"Project dropped repeated color/layer data.");
        window.LoadEditorProjectFromPathV067(project);
        Check(window._editorExactChatColorsV068.Count==2 && window._editorImageLayersV067.Count==1 && window._editorSelectionMaskCanary!.Length==320*180,"Project did not restore full workspace state.");
        Check(window._editorCropNormalizedV060==new Rect(.1,.1,.8,.8),"Crop changed on project reopen.");
        Pass("actual project save/open: repeated source colors, layer geometry, crop, selection, clean revision");
        string before=window._editorInput.Text;
        var invalid=saved with{ManifestJson=saved.ManifestJson.Replace("layers/000.png","layers/missing.png")};
        string bad=Path.Combine(root,"Invalid.afterlineproj");StudioProjectCodec.Write(invalid,bad,default);
        bool refused=false;try{window.LoadEditorProjectFromPathV067(bad);}catch(InvalidDataException){refused=true;}
        Check(refused && window._editorInput.Text==before && window._editorImageLayersV067.Count==1,"Invalid project replaced existing work.");
        Pass("missing project media refused before workspace mutation");
        window.WindowState=WindowState.Minimized;
        await Task.Delay(250);
        long renders=window.ChatRenderJobs, filters=window._studioPreview.Started, gif=window.GifTicks;
        await Task.Delay(350);
        Check(window.ChatRenderJobs==renders && window._studioPreview.Started==filters && window.GifTicks==gif,"Hidden workspace started preview jobs.");
        window.WindowState=WindowState.Normal;await Task.Delay(250);
        Pass("minimized static workspace schedules no new chat/filter/GIF work");
        await RunStudioParityTestsAsync(window, root, Check, Pass);
        var picture=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);picture.Render(window);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(picture));using(var output=File.Create(Path.Combine(root,"Workspace.png")))png.Save(output);
        window.ChooseWorkspaceClose=()=>StudioCloseChoice.Discard;
        bool closed=false;window.WorkspaceClosedForTest=()=>closed=true;
        var pending=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);window.TrackStudioWork(pending.Task);
        window.Close();window.Close();await Task.Delay(60);
        Check(window.IsVisible&&!closed,"Close did not wait for requested work.");pending.SetResult();
        for(int i=0;i<50&&!closed;i++)await Task.Delay(20);
        Check(closed && EditorTextProofingService.AttachedCount==0,"Workspace did not close/detach proofing.");
        Pass("repeated actual workspace close waits for requested work and detaches proofing");
        File.WriteAllText(Path.Combine(root,"Reference.json"),JsonSerializer.Serialize(new{WorkspaceGroups=results.Count,UserData=false,Game=false,Packaging=false}));
    }
}
