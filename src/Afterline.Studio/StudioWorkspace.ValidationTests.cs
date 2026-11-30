// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Afterline.Studio;

public partial class StudioWorkspace
{
    internal static async Task RunReleaseProbeAsync(string root)
    {
        var samples=new List<object>();
        foreach(string mode in new[]{"plain","studio"})
        {
            var refs=new List<WeakReference>();
            for(int i=0;i<2;i++)refs.Add(mode=="plain"?await OpenClosePlainForValidationAsync():await OpenCloseForValidationAsync());
            for(int i=0;i<5;i++){await Task.Delay(300);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();}
            samples.Add(new{Mode=mode,Alive=refs.Select(w=>w.IsAlive).ToArray(),Main=refs.Select(w=>ReferenceEquals(w.Target,Application.Current.MainWindow)).ToArray()});
        }
        File.WriteAllText(Path.Combine(root,"Static-Root-Trace.txt"),TraceValidationRoots());
        File.WriteAllText(Path.Combine(root,"Release-Probe.json"),JsonSerializer.Serialize(samples,new JsonSerializerOptions{WriteIndented=true}));
    }
    private static string TraceValidationRoots()
    {
        var pending=new Queue<(object Value,string Path,int Depth)>();
        var visited=new HashSet<object>(ReferenceEqualityComparer.Instance);var output=new List<string>();
        void Add(object? value,string path,int depth)
        {
            if(value is null||value is string||value is WeakReference||value.GetType().IsPrimitive||value.GetType().IsEnum||depth>14||visited.Count>250000||!visited.Add(value))return;
            if(value is StudioWorkspace){output.Add(path);return;}pending.Enqueue((value,path,depth));
        }
        var names=new HashSet<string>{"PresentationFramework","PresentationCore","WindowsBase","System.Xaml","System.ComponentModel.TypeConverter","Afterline Studio","System.Private.CoreLib"};
        foreach(var assembly in AppDomain.CurrentDomain.GetAssemblies().Where(a=>names.Contains(a.GetName().Name!)))
        {
            Type[] types;try{types=assembly.GetTypes();}catch{continue;}
            foreach(var type in types)
            {
                if(type.ContainsGenericParameters)continue;
                foreach(var field in type.GetFields(System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic))
                {try{if(!field.IsLiteral&&!field.FieldType.IsPointer)Add(field.GetValue(null),type.FullName+"."+field.Name,0);}catch{}}
            }
        }
        while(pending.Count>0)
        {
            var item=pending.Dequeue();Type? type=item.Value.GetType();
            if(type.IsGenericType&&type.GetGenericTypeDefinition()==typeof(WeakReference<>))continue;
            if(item.Value is Array array)
            {if(array.Rank==1&&!type.GetElementType()!.IsPrimitive)for(int i=0;i<Math.Min(array.Length,10000);i++)Add(array.GetValue(i),item.Path+$"[{i}]",item.Depth+1);continue;}
            while(type is not null)
            {
                foreach(var field in type.GetFields(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.DeclaredOnly))
                {try{if(!field.FieldType.IsPointer&&!field.FieldType.IsPrimitive&&!field.FieldType.IsEnum)Add(field.GetValue(item.Value),item.Path+" -> "+type.Name+"."+field.Name,item.Depth+1);}catch{}}
                type=type.BaseType;
            }
        }
        return "Visited="+visited.Count+"\n"+string.Join("\n",output.Take(40));
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> OpenClosePlainForValidationAsync()
    {
        Window? window=new Window{Width=300,Height=150,Content=new TextBox{Text="Plain control"}};window.Show();await Task.Delay(80);window.Close();
        if(ReferenceEquals(Application.Current.MainWindow,window))Application.Current.MainWindow=null;
        var result=new WeakReference(window);window=null;return result;
    }
    internal static async Task RunValidationAsync(string root)
    {
        var results=new List<string>();var metrics=new List<object>();
        void Check(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
        void Pass(string name){results.Add("PASS "+name);File.WriteAllLines(Path.Combine(root,"RESULT.txt"),results);}
        async Task Settle(){await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);await Task.Delay(250);}
        async Task Close(StudioWorkspace window)
        {
            bool closed=false;window.WorkspaceClosedForTest=()=>closed=true;window.ChooseWorkspaceClose=()=>StudioCloseChoice.Discard;
            window.Close();for(int i=0;i<500&&!closed;i++)await Task.Delay(10);Check(closed,"Validation window did not settle close.");
        }
        var w=new StudioWorkspace{WorkspaceClosedForTest=()=>{},ChooseWorkspaceClose=()=>StudioCloseChoice.Discard};w.Show();w.ShellEnterEditor();await Settle();
        w._editorInput!.Text="Initial";string path=Path.Combine(root,"Queued.afterlineproj");await w.SaveEditorProjectToPathV067(path);
        var held=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);int calls=0;
        w._studioSaves.BeforeWriteForTest=()=>++calls==1?held.Task:Task.CompletedTask;
        w._editorInput.Text="First queued revision";var first=w.SaveEditorProjectToPathV067(path);
        w._editorInput.Text="Second queued revision";var second=w.SaveEditorProjectToPathV067(path);
        held.SetResult();await first;await second;w._studioSaves.BeforeWriteForTest=null;
        Check(JsonNode.Parse(StudioProjectCodec.Load(path).Snapshot().ManifestJson)!["ChatText"]!.GetValue<string>()=="Second queued revision"&&!w._studioDocument.Dirty,"Queued UI snapshots did not publish the newest revision.");
        Pass("actual queued UI saves publish in order without false external conflicts");
        bool stale=false;try{await w._studioSaves.SaveAsync(w._studioDocument,path,preparedSnapshot:w._studioDocument.Snapshot() with{Revision=0});}catch(IOException){stale=true;}
        Check(stale,"A stale snapshot overwrote a newer saved revision.");Pass("stale prepared revision is refused after a newer save");

        // A genuinely changed file must remain a conflict, even after queued-save repair.
        string original=StudioProjectCodec.HashFile(path);await File.AppendAllTextAsync(path,"external");
        string external=StudioProjectCodec.HashFile(path);bool conflict=false;
        try{await w.SaveEditorProjectToPathV067(path);}catch(IOException){conflict=true;}
        Check(conflict&&StudioProjectCodec.HashFile(path)==external&&original!=external,"External file change was overwritten.");
        await Close(w);Pass("actual workspace save refuses an external primary change");

        w=new StudioWorkspace{WorkspaceClosedForTest=()=>{}};w.Show();w.ShellEnterEditor();await Settle();
        w._editorInput!.Text="Pending before failed close";w.ScheduleEditorChatRender();
        w.ChooseWorkspaceClose=()=>StudioCloseChoice.Save;w.SaveWorkspaceForTest=()=>Task.FromResult(false);w.Close();await Settle();
        Check(!w._studioClosing&&w.IsVisible&&w._editorChatBitmap is not null,"Failed close did not resume pending chat preview.");
        await Close(w);Pass("failed actual close resumes pending debounced work");

        w=new StudioWorkspace{WorkspaceClosedForTest=()=>{}};w.Show();w.ShellEnterEditor();await Settle();w._editorInput!.Text="Keep current document";
        var malformed=w.CaptureStudioProjectSnapshot();var badJson=JsonNode.Parse(malformed.ManifestJson)!.AsObject();
        var extension=badJson["StudioWorkspace"]!.AsObject();string baseEntry=badJson["BaseImageEntry"]!.GetValue<string>();
        extension["GifFrames"]=new JsonArray(new JsonObject{["Entry"]=baseEntry,["DelayTicks"]=1000000},new JsonObject{["Entry"]=baseEntry,["DelayTicks"]=1000000});
        extension["GifFrameIndex"]="invalid typed frame index";
        string malformedPath=Path.Combine(root,"MalformedExtension.afterlineproj");StudioProjectCodec.Write(malformed with{ManifestJson=badJson.ToJsonString()},malformedPath,default);
        var originalBase=w._editorBaseOriginal;
        bool malformedRefused=false;try{w.LoadEditorProjectFromPathV067(malformedPath);}catch{malformedRefused=true;}
        Check(malformedRefused&&w._editorInput.Text=="Keep current document"&&w._editorGifFrames is null&&ReferenceEquals(originalBase,w._editorBaseOriginal),"Malformed typed extension changed current media before refusal.");
        await Close(w);Pass("malformed Studio extension is refused before replacing current work");

        w=new StudioWorkspace{WorkspaceClosedForTest=()=>{}};w.Show();w.ShellEnterEditor();await Settle();
        string settingsPath=Path.Combine(StudioPaths.LocalDataRoot,"editor-settings.json");
        w._settingsService.Save(w._settings);string settingsHash=StudioProjectCodec.HashFile(settingsPath);
        string settingsTemp=settingsPath+".writing";await File.WriteAllTextAsync(settingsTemp,"retained interrupted settings");
        var keyRow=w.CreateKeybindFieldCanaryV4("Test","Synthetic key capture",()=>w._settings.Editor.UndoKeybind,value=>w._settings.Editor.UndoKeybind=value,"Ctrl+Z");
        // Drive the real binding UI: start capture, then restore its default.
        var field=FindLogicalInputs(keyRow).OfType<TextBox>().Single();
        field.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,System.Windows.Input.MouseButton.Left){RoutedEvent=UIElement.PreviewMouseLeftButtonDownEvent});
        field.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(w)!,0,System.Windows.Input.Key.Delete){RoutedEvent=UIElement.PreviewKeyDownEvent});
        Check(StudioProjectCodec.HashFile(settingsPath)==settingsHash&&File.ReadAllText(settingsTemp)=="retained interrupted settings"&&w._studioStorageWarning?.Visibility==Visibility.Visible,"Failed settings UI damaged files or hid the error.");
        w.UpdateLayout();var warningImage=new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);warningImage.Render(w);var warningPng=new PngBitmapEncoder();warningPng.Frames.Add(BitmapFrame.Create(warningImage));using(var output=File.Create(Path.Combine(root,"Storage-Warning.png")))warningPng.Save(output);
        await Close(w);Pass("real shortcut UI handles an interrupted settings save without losing files");

        // Remove only this fixture's known synthetic obstruction, preserving its evidence copy.
        File.Copy(settingsTemp,Path.Combine(root,"Interrupted-Settings-Evidence.txt"));File.Delete(settingsTemp);
        w=new StudioWorkspace{WorkspaceClosedForTest=()=>{}};w.Show();w.ShellEnterEditor();await Settle();
        var source=CreateProjectBackgroundBitmapV081(3840,2160,"Transparent");
        w._editorBaseOriginal=source;w._editorFilterCommittedCanary=source;w._editorSyntheticBaseV081=false;w.UpdateEditorCanvasSize();w.ApplyEditorImageAdjustments();
        for(int i=0;i<3;i++)w.AddImageLayerFromBitmapV067(i==0?ValidationTexture():CreateProjectBackgroundBitmapV081(1024,512,i%2==0?"White":"Black"),"Large layer "+i,30+i*80,40+i*40);
        w._editorInput!.Text=string.Join('\n',Enumerable.Range(0,80).Select(i=>$"[12:00:{i%60:00}] Synthetic chat row {i}."));
        w.MarkStudioChanged();string large=Path.Combine(root,"Large4K.afterlineproj");
        var timer=Stopwatch.StartNew();await w.SaveEditorProjectToPathV067(large);double saveMs=timer.Elapsed.TotalMilliseconds;
        timer.Restart();w.LoadEditorProjectFromPathV067(large);double loadMs=timer.Elapsed.TotalMilliseconds;await Settle();
        Check(w._editorBaseOriginal?.PixelWidth==3840&&w._editorImageLayersV067.Count==3,"4K multilayer round trip lost content.");
        metrics.Add(new{State="4K+3layers+80chat",SaveMs=saveMs,LoadMs=loadMs,ProjectBytes=new FileInfo(large).Length});
        Pass("4K multilayer project saves and opens with original dimensions/content");

        async Task Idle(string state)
        {
            await Settle();var process=Process.GetCurrentProcess();process.Refresh();
            long chat=w.ChatRenderJobs,basis=w.BaseRenderJobs,gif=w.GifTicks,filters=w._studioPreview.Started;
            var cpu=process.TotalProcessorTime;var elapsed=Stopwatch.StartNew();
            await Task.Delay(4000);process.Refresh();
            metrics.Add(new{State=state,Seconds=elapsed.Elapsed.TotalSeconds,CpuMilliseconds=(process.TotalProcessorTime-cpu).TotalMilliseconds,PrivateBytes=process.PrivateMemorySize64,WorkingSet=process.WorkingSet64,ChatJobs=w.ChatRenderJobs-chat,BaseJobs=w.BaseRenderJobs-basis,GifTicks=w.GifTicks-gif,FilterJobs=w._studioPreview.Started-filters});
            File.WriteAllText(Path.Combine(root,"Metrics.json"),JsonSerializer.Serialize(metrics,new JsonSerializerOptions{WriteIndented=true}));
            Check(chat==w.ChatRenderJobs&&basis==w.BaseRenderJobs&&gif==w.GifTicks&&filters==w._studioPreview.Started&&!w._studioAutosave!.TimerEnabled,"Clean idle/minimized workspace scheduled application work.");
        }
        await Idle("4K-static-visible-initial");await Idle("4K-static-visible-warm");w.WindowState=WindowState.Minimized;await Idle("4K-static-minimized");w.WindowState=WindowState.Normal;await Settle();
        Pass("4K static visible/minimized idle starts zero render/filter/GIF/autosave jobs");

        w._editorSelectedImageLayerV067=null;w.ResetCanaryFilterSource();
        var renderStarted=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var renderRelease=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);int renderCalls=0;
        w._studioPreview.BeforeRenderForTest=async _=>{if(Interlocked.Increment(ref renderCalls)==1){renderStarted.SetResult();await renderRelease.Task;}};
        w._editorFilterBrightnessCanary!.Value=15;w._editorFilterTimerCanary!.Stop();await w.ApplyCanaryFilterPreviewBackgroundV070();await renderStarted.Task;
        w.WindowState=WindowState.Minimized;long filterStarts=w._studioPreview.Started;w._editorFilterBrightnessCanary.Value=25;await Task.Delay(150);
        Check(w._studioPreview.Started==filterStarts,"A hidden edit started a second actual filter job.");
        w.WindowState=WindowState.Normal;await Task.Delay(180);renderRelease.SetResult();for(int i=0;i<500&&w._studioPreview.Active;i++)await Task.Delay(10);
        w._studioPreview.BeforeRenderForTest=null;Check(w._studioPreview.LastError is null&&w._editorFilterPreviewCanary is not null,"Latest actual filter did not publish after restore.");
        Pass("actual immutable filter request pauses on minimize and resumes the latest edit");

        string slowChat=Path.Combine(root,"Superseded.txt"),latestChat=Path.Combine(root,"Latest.txt");await File.WriteAllTextAsync(slowChat,new string('x',1024*1024));await File.WriteAllTextAsync(latestChat,"Newest imported chat");
        Task oldImport=w.ImportStudioChatAsync(slowChat);w.TrackStudioWork(oldImport);Task newImport=w.ImportStudioChatAsync(latestChat);w.TrackStudioWork(newImport);try{await oldImport;}catch(OperationCanceledException){}await newImport;
        Check(w._editorInput!.Text=="Newest imported chat","A superseded import replaced the latest input.");Pass("actual overlapping imports preserve the latest requested chat");

        // Use an actual worker-held immutable filter request, then replace the document.
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var finish=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);bool staleApplied=false;
        w._studioPreview.Request(async _=>{started.SetResult();await finish.Task;return new object();},_=>staleApplied=true);
        await started.Task;w.ResetEditorProjectV067();finish.SetResult();for(int i=0;i<100&&w._studioPreview.Active;i++)await Task.Delay(10);
        Check(!staleApplied,"Old document filter result reached its replacement.");
        Pass("document replacement rejects a late uncancelable preview result");

        // Temporary recent-index obstruction is optional: project publication must still succeed.
        string recentPath=Path.Combine(StudioPaths.LocalDataRoot,"recent-projects.json");
        string recentTemp=recentPath+".writing";await File.WriteAllTextAsync(recentTemp,"retained recent index");
        w._editorInput!.Text="Untitled protection";w._studioAutosave!.Configure(TimeSpan.FromMilliseconds(35));
        for(int i=0;i<200&&w._studioDocument.Dirty;i++)await Task.Delay(20);
        string recovery=w.GetStudioRecoveryPath();
        Check(File.Exists(recovery)&&!w._studioDocument.Dirty&&w._editorProjectPathV067 is null&&File.ReadAllText(recentTemp)=="retained recent index","Optional recents failure broke untitled protection.");
        w._studioAutosave.Configure(TimeSpan.FromMinutes(5));await Close(w);
        Pass("untitled autosave survives optional recent-index publication failure");

        // Windows are created/closed in a non-inlined helper so the fixture's own
        // async locals do not keep the tested window alive during collection.
        var weak=new List<WeakReference>();
        for(int i=0;i<3;i++){weak.Add(await OpenCloseForValidationAsync());await Settle();}
        for(int i=0;i<3;i++){GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();await Settle();}
        var beforeFocusChange=weak.Select(reference=>reference.IsAlive).ToArray();
        await OpenClosePlainForValidationAsync();
        for(int i=0;i<3;i++){GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();await Settle();}
        File.WriteAllText(Path.Combine(root,"Release-Diagnostics.json"),JsonSerializer.Serialize(new{BeforeFocusChange=beforeFocusChange,Alive=weak.Select(reference=>reference.IsAlive).ToArray(),MainWindow=weak.Select(reference=>ReferenceEquals(Application.Current.MainWindow,reference.Target)).ToArray(),Proofing=EditorTextProofingService.AttachedCount,AppWindows=Application.Current.Windows.Count}));
        // The unassisted observation above is evidence, not a passing assertion.
        // Native UI Automation clients can retain WPF peers after windows close.
        // Release providers only in this isolated validation process, never in
        // normal application close behavior or during a synchronous input call.
        Check(Application.Current.Windows.Count==0&&ValidationInSendMessageEx(IntPtr.Zero)==0,"Unsafe UI Automation test cleanup context.");
        int disconnectResult=ValidationDisconnectAllProviders();
        Check(disconnectResult==0,"UI Automation test cleanup failed: "+disconnectResult);
        for(int i=0;i<6;i++){await Task.Delay(500);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();}
        File.WriteAllText(Path.Combine(root,"Release-AfterAutomationCleanup.json"),JsonSerializer.Serialize(new{DisconnectResult=disconnectResult,Alive=weak.Select(reference=>reference.IsAlive).ToArray(),Proofing=EditorTextProofingService.AttachedCount,AppWindows=Application.Current.Windows.Count}));
        Check(weak.All(reference=>!reference.IsAlive)&&EditorTextProofingService.AttachedCount==0,"Closed editor windows remained rooted.");
        Pass("three native open/close cycles release window/proofing references after explicit test-process automation cleanup");
        File.WriteAllText(Path.Combine(root,"Metrics.json"),JsonSerializer.Serialize(metrics,new JsonSerializerOptions{WriteIndented=true}));
    }
    [System.Runtime.InteropServices.DllImport("UIAutomationCore.dll",EntryPoint="UiaDisconnectAllProviders",ExactSpelling=true)]
    private static extern int ValidationDisconnectAllProviders();
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="InSendMessageEx",ExactSpelling=true)]
    private static extern uint ValidationInSendMessageEx(IntPtr reserved);
    // After a manual save, nothing has changed, so closing must not ask to save (as in Photoshop).
    private static bool IsVisualOrLogicalDescendantV3(DependencyObject ancestor, DependencyObject node)
    {
        for (DependencyObject? current = node; current is not null; current = LogicalTreeHelper.GetParent(current) ?? (current is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(current) : null))
            if (ReferenceEquals(current, ancestor)) return true;
        return false;
    }

    internal async Task RunSaveCleanTestAsync(string root)
    {
        var log=new List<string>();
        void Require(bool condition,string message){if(!condition)throw new InvalidOperationException(message+" | "+string.Join(" ; ",log));}
        void ClickLikeUser(){_editorPage!.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,System.Windows.Input.MouseButton.Left){RoutedEvent=System.Windows.Input.Mouse.MouseUpEvent});}
        await Task.Delay(1500);ShellEnterEditor();
        string path=Path.Combine(root,"probe.afterlineproj");
        _editorInput!.Text="Probe Person says: first line";await Task.Delay(600);
        Require(_studioDocument.Dirty,"An edit should make the document dirty.");
        _editorProjectPathV067=path;
        await SaveStudioExplicitAsync();
        log.Add("saved: dirty="+_studioDocument.Dirty);
        Require(!_studioDocument.Dirty,"Dirty right after saving.");
        ClickLikeUser();await Task.Delay(500);ClickLikeUser();await Task.Delay(500);
        log.Add("after clicks: dirty="+_studioDocument.Dirty);
        Require(!NeedsClosePrompt,"Saved project asks to save after a click.");
        // Reopen the saved project, wait for it to settle, and the project must be clean again.
        LoadEditorProjectFromPathV067(path);await Task.Delay(2500);
        log.Add("loaded: dirty="+_studioDocument.Dirty);
        ClickLikeUser();await Task.Delay(500);
        log.Add("loaded+click: dirty="+_studioDocument.Dirty);
        Require(!NeedsClosePrompt,"A freshly opened project asks to save.");
        // Closing the project tab after saving must not ask; after a real change it must.
        int asks=0;ChooseProjectClose=()=>{asks++;return NewProjectChoiceV067.Cancel;};
        _editorProjectPathV067=path;await SaveStudioExplicitAsync();ClickLikeUser();await Task.Delay(400);
        await CloseProjectToHomeAsync();
        Require(asks==0&&HomeVisible,"Closing a saved project tab must not ask.");
        ShellEnterEditor();
        _editorInput.Text+=" more";await Task.Delay(600);
        Require(NeedsClosePrompt,"A change after saving must ask to save.");
        await CloseProjectToHomeAsync();
        Require(asks==1&&!HomeVisible,"Closing a changed project tab must ask, and Cancel must keep it open.");
        // Renaming a layer counts as a change, is ignored when empty, and is saved with the project.
        AddPaintLayerV1();await Task.Delay(300);
        var renamed=_editorImageLayersV067[^1];
        FlushStudioChanges();long renameEditsBefore=_studioEditSequence;
        Require(!CommitLayerNameV3(renamed,"   ")&&renamed.Name.StartsWith("Paint layer"),"An empty layer name should be ignored.");
        Require(CommitLayerNameV3(renamed,"Sky layer")&&renamed.Name=="Sky layer",_studioEditSequence+" rename failed");
        FlushStudioChanges();Require(_studioEditSequence>renameEditsBefore,"A rename should count as a project change.");
        string originalName=renamed.Name=="Sky layer"?_editorLayerUndoV068.Peek().Name??"":"";
        UndoActiveEditorHistoryV080(redo:false);Require(renamed.Name==originalName&&originalName.StartsWith("Paint layer"),"Undo should bring the old layer name back: "+renamed.Name);
        UndoActiveEditorHistoryV080(redo:true);Require(renamed.Name=="Sky layer","Redo should bring the new layer name back.");
        _editorProjectPathV067=path;await SaveStudioExplicitAsync();
        LoadEditorProjectFromPathV067(path);await Task.Delay(1500);
        Require(_editorImageLayersV067.Any(layer=>layer.Name=="Sky layer"),"The new layer name should be saved with the project.");
        // Optional: a copy of a real project (given by the AFTERLINE_PROBE_PROJECT variable) goes through open, click, save, click.
        string? real=Environment.GetEnvironmentVariable("AFTERLINE_PROBE_PROJECT");
        if(!string.IsNullOrWhiteSpace(real)&&File.Exists(real))
        {
            string copy=Path.Combine(root,"real.afterlineproj");File.Copy(real,copy);
            _editorProjectPathV067=null;
            LoadEditorProjectFromPathV067(copy);await Task.Delay(3000);
            log.Add("real loaded: dirty="+_studioDocument.Dirty);
            ClickLikeUser();await Task.Delay(500);log.Add("real loaded+click: dirty="+_studioDocument.Dirty);
            await SaveStudioExplicitAsync();log.Add("real saved: dirty="+_studioDocument.Dirty);
            ClickLikeUser();await Task.Delay(800);log.Add("real saved+click: dirty="+_studioDocument.Dirty);
            await Task.Delay(2500);ClickLikeUser();await Task.Delay(500);log.Add("real saved+wait+click: dirty="+_studioDocument.Dirty);
            // Which ordinary actions after a save make the project look changed?
            async Task Probe(string name,Action act)
            {
                await SaveStudioExplicitAsync();
                act();ClickLikeUser();await Task.Delay(700);
                log.Add("after "+name+": dirty="+_studioDocument.Dirty);
            }
            await Probe("open image panel",()=>ShowEditorToolPanel("image",true));
            await Probe("open chat panel",()=>ShowEditorToolPanel("chat",true));
            await Probe("open layer paint panel",()=>ShowEditorToolPanel("layer-paint",true));
            await Probe("zoom to 50%",()=>{_editorFitZoom=false;SetEditorZoom(0.5);});
            await Probe("fit",()=>FitEditorPreviewToWindow());
            if(_editorLayerBrushSizeV068 is not null)await Probe("brush size",()=>_editorLayerBrushSizeV068.Value=Math.Min(_editorLayerBrushSizeV068.Maximum,_editorLayerBrushSizeV068.Value+7));
            if(_editorLayerPaintColorV068 is not null&&_editorLayerPaintColorV068.Items.Count>1)await Probe("paint color",()=>_editorLayerPaintColorV068.SelectedIndex=(_editorLayerPaintColorV068.SelectedIndex+1)%_editorLayerPaintColorV068.Items.Count);
            Require(!log.Any(line=>(line.StartsWith("after brush size")||line.StartsWith("after paint color"))&&line.EndsWith("True")),"Brush size or paint color made the saved project look changed.");
            await Probe("toggle rulers",()=>ToggleEditorRulersV068());
            await Probe("close tool panel",()=>CloseEditorToolPanel());
            await SaveStudioExplicitAsync();
            File.WriteAllText(Path.Combine(root,"RESULT.txt"),string.Join(Environment.NewLine,log));
            Require(!NeedsClosePrompt,"A saved real project asks to save.");
        }
        File.WriteAllText(Path.Combine(root,"RESULT.txt"),string.Join(Environment.NewLine,log));
    }

    internal async Task RunNormalStartupTestAsync(string root,bool closeEarly)
    {
        void Require(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
        var button=_editorCloseRailButtonV072!;
        if(closeEarly)
        {
            ChooseWorkspaceClose=()=>StudioCloseChoice.Discard;
            Close();
            await Task.Delay(4200);
            Require(!IsVisible&&_studioAllowClose,"Early normal-order close did not finish.");
            Require(EditorTextProofingService.AttachedCount==0,"Early close retained proofing.");
        }
        else
        {
            Require(HomeVisible&&!TabVisible,"Studio should start on Home.");
            Require(!WindowPlacement.Active||WindowPlacement.SecondMonitor is null||Left<0,"A test window should open on the second monitor, not the main one.");
            Require(!NeedsClosePrompt,"Closing from Home must not ask to save.");
            Require(TabBelowMenuV3,"The project tab should sit under the menu and options bar.");
            Require(string.Join(",",EditorMenuTitlesV2)=="File,Edit,Image,Layer,Type,Select,Filter,View,Window,Help","The menu bar is not File, Edit, Image, Layer, Type, Select, Filter, View, Window, Help: "+string.Join(",",EditorMenuTitlesV2));
            Require(new[]{"chat","image","layer-paint","collage","selection","settings"}.All(_editorToolButtons.ContainsKey),"The tool column is missing a tool: "+string.Join(",",_editorToolButtons.Keys));
            ShowEditorToolPanel("image",true);Require(!OptionsStripVisible&&!PaintOptionsVisibleV3&&CropOptionsVisibleV3&&_cropOptionsHostV3!.Children.OfType<WrapPanel>().SelectMany(w=>w.Children.OfType<Button>()).Count()==2,"The image tool should show only the two crop buttons in the bar.");
            ShowEditorToolPanel("layer-paint",true);Require(PaintOptionsVisibleV3&&!OptionsStripVisible&&!SelectOptionsVisibleV3,"The paint options should show for the paint tool.");
            ShowEditorToolPanel("selection",true);Require(SelectOptionsVisibleV3&&!PaintOptionsVisibleV3&&!OptionsStripVisible&&_selectOptionsHostV3!.Children.OfType<WrapPanel>().SelectMany(w=>w.Children.OfType<Button>()).Any(b=>b.Content as string=="Lasso")&&_selectOptionsHostV3.Children.OfType<WrapPanel>().SelectMany(w=>w.Children.OfType<Button>()).Any(b=>b.Content as string=="Invert"),"The selection options should show for the selection tool.");
            ShowEditorToolPanel("chat",true);Require(OptionsStripVisible,"The text options should show for the chat tool.");
            CloseEditorToolPanel();Require(OptionsStripVisible&&!PaintOptionsVisibleV3,"The text options should show when no tool is open.");
            Require(ShellTitle.Text=="AFTERLINE STUDIO"&&MinimizeButton.IsLoaded&&MaximizeButton.IsLoaded&&CloseButton.IsLoaded&&HomeNewButton.IsLoaded&&HomeOpenButton.IsLoaded,"The title bar or Home buttons are missing.");
            Require(System.Windows.Shell.WindowChrome.GetWindowChrome(this) is {CaptionHeight:ShellTitleHeight}&&System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(CloseButton),"The custom window frame is not active.");
            var askBuilt=StudioDialog.Build(this,"Close Studio?","Test",new[]{"Save","Discard","Cancel"},2);
            Require(askBuilt.Buttons.Count==3&&askBuilt.Chosen()==2,"The dialog should default to its cancel button.");
            askBuilt.Buttons[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(askBuilt.Chosen()==1,"The dialog button was not chosen.");
            Require(StudioDialog.Result(MessageBoxButton.YesNoCancel,0)==MessageBoxResult.Yes&&StudioDialog.Result(MessageBoxButton.YesNo,1)==MessageBoxResult.No&&StudioDialog.Result(MessageBoxButton.OKCancel,1)==MessageBoxResult.Cancel,"Dialog results are wrong.");
            SaveWindowPng(Path.Combine(root,"StudioHome.png"));
            ShellEnterEditor();
            SaveWindowPng(Path.Combine(root,"StudioEditor.png"));
            ShowEditorToolPanel("chat",true);await Task.Delay(300);SaveWindowPng(Path.Combine(root,"StudioChatPanel.png"));ShowEditorToolPanel("image",true);await Task.Delay(300);SaveWindowPng(Path.Combine(root,"StudioImagePanel.png"));CloseEditorToolPanel();
            Require(!HomeVisible&&TabVisible,"Opening a project should hide Home and show the tab.");
            await CloseProjectToHomeAsync();
            Require(HomeVisible&&!TabVisible,"Closing the tab should return to Home.");
            ShellEnterEditor();
            Require(string.Join(",",DockPanelTitlesV3)=="Properties,Text,Layers,History","The right dock is not Properties, Text, Layers, History: "+string.Join(",",DockPanelTitlesV3));
            ShowEditorToolPanel("layer-paint",true);await Task.Delay(300);SaveWindowPng(Path.Combine(root,"StudioPaintBar.png"));ShowEditorToolPanel("selection",true);await Task.Delay(300);SaveWindowPng(Path.Combine(root,"StudioSelectBar.png"));CloseEditorToolPanel();DeactivateSelectionInteractionCanary();
            KeyEventArgs Press(Key key)=>new(Keyboard.PrimaryDevice,PresentationSource.FromVisual(this)!,0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent};
            StudioShortcut(this,Press(Key.T));Require(_editorActiveToolKey=="chat","T should open the type tool.");
            StudioShortcut(this,Press(Key.E));Require(_editorActiveToolKey=="layer-paint"&&_editorLayerPixelToolV068==EditorLayerPixelToolV068.Erase,"E should select the eraser.");
            StudioShortcut(this,Press(Key.B));Require(_editorLayerPixelToolV068==EditorLayerPixelToolV068.Paint,"B should select the brush.");
            StudioShortcut(this,Press(Key.M));Require(_editorSelectionToolCanary==CanarySelectionTool.Rectangular,"M should select the rectangle tool.");
            StudioShortcut(this,Press(Key.L));Require(_editorSelectionToolCanary==CanarySelectionTool.Lasso,"L should select the lasso.");
            CloseEditorToolPanel();DeactivateSelectionInteractionCanary();
            Require(ShortcutClashV3("T","Brush")=="Type tool"&&ShortcutClashV3("B","Brush") is null&&ShortcutClashV3("Ctrl+Z","Brush")=="Undo","Shortcut clash detection is wrong.");
            // Properties follows the work: text tools show the Text card, image work shows the image settings.
            ShowEditorToolPanel("chat",true);Require(DockPanelVisibleV3("Text")&&!DockPanelVisibleV3("Properties"),"A text tool should show the Text card and hide the image settings.");
            ShowEditorToolPanel("image",true);Require(!DockPanelVisibleV3("Text")&&DockPanelVisibleV3("Properties"),"Image work should show the image settings and hide the Text card.");
            ToggleDockPanelV3("Text");Require(DockPanelVisibleV3("Text")&&!DockPanelVisibleV3("Properties"),"Choosing a panel from the other context should switch to it.");
            ToggleDockPanelV3("Text");Require(!DockPanelVisibleV3("Text"),"Choosing a visible panel should hide it.");
            ShowAllDockPanelsV3();CloseEditorToolPanel();Require(DockPanelVisibleV3("Properties")&&!DockPanelVisibleV3("Text"),"Show All should return to the image context.");
            // Chat blocks are listed in Layers and mirror the (hidden) block selector.
            Require(BlockRowsV3==0&&!BlockPanelVisibleV3&&_editorExtraChatSelectorCanary!.Parent is FrameworkElement { Visibility: Visibility.Collapsed },"With one chat block the Layers card should list no text blocks, and the old selector should be hidden.");
            _editorMultipleChatsCheckCanary!.IsChecked=true;await Task.Delay(300);
            AddExtraChatLayerCanary();await Task.Delay(200);
            Require(BlockRowsV3==2&&BlockPanelVisibleV3,"Two extra chat blocks should be listed in Layers.");
            CanaryChatLayer firstBlock=_editorExtraChatsCanary[0];
            _blockListV3!.SelectedItem=_blockListV3.Items.OfType<ListBoxItem>().First(item=>ReferenceEquals(item.Tag,firstBlock));await Task.Delay(200);
            Require(ReferenceEquals(_editorSelectedExtraChatCanary,firstBlock)&&ReferenceEquals(_editorExtraChatSelectorCanary!.SelectedItem,firstBlock),"Choosing a block in Layers should choose it in the editor.");
            RemoveSelectedExtraChatCanary();await Task.Delay(200);
            Require(BlockRowsV3==1,"Removing the selected block should drop it from the Layers list.");
            RemoveSelectedExtraChatCanary();await Task.Delay(200);
            _editorMultipleChatsCheckCanary.IsChecked=false;await Task.Delay(200);
            Require(BlockRowsV3==0&&!BlockPanelVisibleV3&&_editorExtraChatsCanary.Count==0,"Turning multiple blocks off and removing them should empty the Layers list.");
            // Text Layout moved into the Text card: position sliders must still move the chat and count as a change.
            Require(_textLayoutExpanderV3 is not null&&IsVisualOrLogicalDescendantV3(_dockCardsV3["Text"],_editorChatXSlider!)&&!IsVisualOrLogicalDescendantV3(_editorToolPanels["chat"],_editorChatXSlider!),"Chat position should live in the Text card, out of the chat panel.");
            FlushStudioChanges();long layoutEditsBefore=_studioEditSequence;double xBefore=_editorChatXSlider!.Value;
            _editorChatXSlider.Value=xBefore+37;await Task.Delay(300);FlushStudioChanges();
            Require(Math.Abs(CaptureEditorPreferences().ChatHorizontalPosition-(xBefore+37))<0.5&&_studioEditSequence>layoutEditsBefore,"Moving the chat position in the Text card should change the preferences and count as a change.");
            _editorChatXSlider.Value=xBefore;await Task.Delay(200);
            // Text Effects moved into the Text card: stroke must still drive the preferences and the change tracking.
            Require(!_editorToolPanels.ContainsKey("effects")&&!_editorToolButtons.ContainsKey("effects")&&_textEffectsExpanderV3 is not null&&IsVisualOrLogicalDescendantV3(_dockCardsV3["Text"],_editorStrokeEnabledCheck!),"Text Effects should live in the Text card, with the fx rail button gone.");
            ShowTextEffectsV3();Require(DockPanelVisibleV3("Text")&&_textEffectsExpanderV3!.IsExpanded,"Type > Text Effects should open the effects section.");
            await Task.Delay(300);SaveWindowPng(Path.Combine(root,"StudioTextCard.png"));
            FlushStudioChanges();long fxEditsBefore=_studioEditSequence;
            _editorStrokeEnabledCheck!.IsChecked=true;await Task.Delay(300);FlushStudioChanges();
            Require(CaptureEditorPreferences().StrokeEnabled&&_studioEditSequence>fxEditsBefore,"Turning on stroke in the Text card should change the preferences and count as a change.");
            _editorStrokeEnabledCheck.IsChecked=false;await Task.Delay(200);CloseEditorToolPanel();ShowAllDockPanelsV3();
            // Line Colors now lives in the Text card; its controls must still drive the chat, the change tracking and the colors.
            Require(_dockCardsV3.TryGetValue("Text",out Border? textCard)&&IsVisualOrLogicalDescendantV3(textCard,_editorChatColorsExpanderV071!)&&!IsVisualOrLogicalDescendantV3(_editorToolPanels["chat"],_editorChatColorsExpanderV071!),"Line Colors should be inside the Text card and out of the chat panel.");
            _editorInput!.Text="Alex Example says: hello there";await Task.Delay(700);
            FlushStudioChanges();long editsBefore=_studioEditSequence;
            _editorLineColorList!.SelectedIndex=0;
            EditorPresetChoice? colored=_editorLineColorPresetBox!.Items.OfType<EditorPresetChoice>().FirstOrDefault(choice=>choice.Color.HasValue);
            Require(colored is not null,"There should be a color preset to choose.");
            _editorLineColorPresetBox.SelectedItem=colored;await Task.Delay(400);
            FlushStudioChanges();
            Require(_editorLineColorOverrides.Count==1&&_studioEditSequence>editsBefore,$"Choosing a line color in the Text card should color the line and mark the project changed (overrides {_editorLineColorOverrides.Count}, edits {editsBefore}->{_studioEditSequence}, list items {_editorLineColorList.Items.Count}).");
            // Tool groups: the Paint and Selection buttons list their tools, and picking one selects it.
            Require(ToolFlyoutItemsV3("selection").Count==4&&ToolFlyoutItemsV3("layer-paint").Count==2&&_editorToolButtons["selection"].Content is Grid&&_editorToolButtons["layer-paint"].Content is Grid,"The Paint and Selection buttons should carry a tool group.");
            ToolFlyoutItemsV3("layer-paint")[1].Action();Require(_editorActiveToolKey=="layer-paint"&&_editorLayerPixelToolV068==EditorLayerPixelToolV068.Erase,"The flyout Eraser should select the eraser.");
            ToolFlyoutItemsV3("selection")[1].Action();Require(_editorSelectionToolCanary==CanarySelectionTool.Lasso,"The flyout Lasso should select the lasso.");
            CloseEditorToolPanel();DeactivateSelectionInteractionCanary();
            // Options bar polish: one control height, a smaller font box, size as a dropdown, working Undo and Redo buttons.
            Require(_editorFontBox!.Height==OptionsBarHeightV3&&_editorFontBox.Width<=120&&_editorUndoButton!.Height==OptionsBarHeightV3&&_editorRedoButton!.Height==OptionsBarHeightV3&&_editorLayerPaintToolV068!.Height==OptionsBarHeightV3&&_editorLayerPaintColorV068!.Height==OptionsBarHeightV3,"Options bar controls should share one height and the font box should be small.");
            Require(_fontSizeComboV3 is not null&&_editorFontSizeSlider!.Visibility==Visibility.Collapsed,"Font size should be a dropdown with the slider hidden behind it.");
            _fontSizeComboV3!.SelectedItem="24";Require(Math.Abs(_editorFontSizeSlider!.Value-24)<0.1&&Math.Abs(CaptureEditorPreferences().FontSize-24)<0.1,"Choosing 24 in the size dropdown should set the font size.");
            double oldSize=_editorFontSizeSlider!.Value;_editorFontSizeSlider.Value=30;Require((string?)_fontSizeComboV3!.SelectedItem=="30","The size dropdown should follow the slider value.");
            _fontSizeComboV3.SelectedItem="18";
            Require(_leadingComboV3 is not null&&_widthComboV3 is not null&&_editorLineSpacingSlider!.Visibility==Visibility.Collapsed&&_editorChatWidthSlider!.Visibility==Visibility.Collapsed,"Leading and Width should be dropdowns with the sliders hidden behind them.");
            _leadingComboV3!.SelectedItem="3";_widthComboV3!.SelectedItem="1200";
            Require(Math.Abs(_editorLineSpacingSlider!.Value-3)<0.01&&Math.Abs(_editorChatWidthSlider!.Value-1200)<0.01&&Math.Abs(CaptureEditorPreferences().ChatWidth-1200)<0.01,"Choosing Leading and Width presets should set the sliders and the saved preferences.");
            _editorChatWidthSlider!.Value=950;Require((string?)_widthComboV3.SelectedItem=="950"&&_widthComboV3.Items.Contains("950"),"A width that is not a preset should still show in the dropdown.");
            _leadingComboV3.SelectedItem="1";_widthComboV3.SelectedItem="900";
            // Recover project files dialog: one row per leftover; Open copy only for a valid one; empty list says so.
            static IEnumerable<Button> ButtonsIn(DependencyObject parent){foreach(object child in LogicalTreeHelper.GetChildren(parent)){if(child is Button b)yield return b;if(child is DependencyObject d)foreach(var inner in ButtonsIn(d))yield return inner;}}
            var recoveryWindow=BuildRecoveryWindowV1(new[]{new Leftover("x.afterlineproj.studio-writing","Unfinished save",1048576,DateTime.UtcNow,true,"Valid project"),new Leftover("y.afterlineproj.studio-writing","Unfinished save",10,DateTime.UtcNow,false,"Damaged")});
            var openCopyButtons=ButtonsIn(recoveryWindow).Where(b=>(b.Content as string)=="Open copy").ToList();
            Require(openCopyButtons.Count==2&&openCopyButtons.Count(b=>b.IsEnabled)==1&&ButtonsIn(recoveryWindow).Count(b=>(b.Content as string)=="Save a copy as…")==2,"The recovery dialog should list each leftover with Save a copy, and Open copy only for a valid one.");
            Require(!ButtonsIn(BuildRecoveryWindowV1(Array.Empty<Leftover>())).Any(b=>(b.Content as string)=="Save a copy as…"),"The recovery dialog should list nothing when there are no leftovers.");
            RefreshHistoryV3();int historyBefore=HistoryTextsV3.Count;
            AddPaintLayerV1();RefreshHistoryV3();
            Require(UndoButtonEnabledV3,"The Undo button should be enabled after an edit.");
            _editorUndoButton!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));RefreshHistoryV3();
            Require(HistoryAppliedCountV3==historyBefore&&RedoButtonEnabledV3,"The Undo button should undo the step and enable Redo.");
            _editorRedoButton!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));RefreshHistoryV3();
            Require(HistoryAppliedCountV3==historyBefore+1,"The Redo button should redo the step.");
            UndoActiveEditorHistoryV080(redo:false);RefreshHistoryV3();
            historyBefore=HistoryTextsV3.Count-1;
            AddPaintLayerV1();RefreshHistoryV3();
            Require(HistoryTextsV3.Count==historyBefore+1&&HistoryTextsV3[^1].Contains("paint layer",StringComparison.OrdinalIgnoreCase)&&HistoryAppliedCountV3==HistoryTextsV3.Count,"A new step should appear in History and be applied.");
            UndoActiveEditorHistoryV080(redo:false);RefreshHistoryV3();
            Require(HistoryTextsV3.Count==historyBefore+1&&HistoryAppliedCountV3==historyBefore,"Undo should keep the step in History but not applied.");
            UndoActiveEditorHistoryV080(redo:true);RefreshHistoryV3();
            Require(HistoryAppliedCountV3==HistoryTextsV3.Count,"Redo should apply the step again.");
            ToggleDockPanelV3("History");Require(!DockPanelVisibleV3("History")&&DockPanelVisibleV3("Layers"),"The Window menu should hide only the chosen panel.");
            Require(_settings.Editor.HiddenDockPanels.SequenceEqual(new[]{"History"}),"A panel hidden from the Window menu should be remembered.");
            ShowAllDockPanelsV3();Require(DockPanelVisibleV3("History")&&DockPanelVisibleV3("Properties")&&_settings.Editor.HiddenDockPanels.Count==0,"Show All Panels should bring them back and forget the choice.");
            Require(ShortcutListTextV3().Contains("Brush  B")&&ShortcutListTextV3().Contains("Undo  Ctrl+Z"),"The shortcut list is incomplete.");
            JumpHistoryToV3(_historyEntriesV3[Math.Max(0,historyBefore-1)]);
            await Task.Delay(4200);
            Require(IsVisible&&button.BorderThickness==new Thickness(1.5),"Normal startup highlight did not return to resting style.");
            _editorInput!.Text="Alex Example says: Generated normal-start test.";
            await Task.Delay(400);
            Require(ChatRenderJobs>0,"Normal-start chat edit did not render.");
            WindowState=WindowState.Minimized;
            await Task.Delay(400);
            long jobs=ChatRenderJobs;
            await Task.Delay(3200);
            Require(ChatRenderJobs==jobs,"Minimized startup fixture rendered new chat.");
            WindowState=WindowState.Normal;
            await Task.Delay(4200);
            Require(IsVisible&&button.BorderThickness==new Thickness(1.5),"Restore highlight did not settle.");
            ChooseWorkspaceClose=()=>StudioCloseChoice.Discard;
            Close();
            for(int i=0;i<100&&(!_studioAllowClose||IsVisible);i++)await Task.Delay(20);
            Require(_studioAllowClose&&!IsVisible,"Normal-start close did not finish.");
        }
        File.WriteAllText(Path.Combine(root,"RESULT.txt"),"PASS normal-order startup "+(closeEarly?"early close/cancellation":"delayed highlight, chat edit, minimized idle, restore and close"));
    }
    private static BitmapSource ValidationTexture()
    {
        var pixels=new byte[1024*512*4];uint value=1234567;
        for(int i=0;i<pixels.Length;i+=4){value=unchecked(value*1664525+1013904223);pixels[i]=(byte)value;pixels[i+1]=(byte)(value>>8);pixels[i+2]=(byte)(value>>16);pixels[i+3]=255;}
        var bitmap=BitmapSource.Create(1024,512,96,96,PixelFormats.Bgra32,null,pixels,1024*4);bitmap.Freeze();return bitmap;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Task<WeakReference> OpenCloseForValidationAsync()
    {
        var window=new StudioWorkspace{WorkspaceClosedForTest=()=>{}};window.Show();window.ShellEnterEditor();
        var ready=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(80)};
        timer.Tick+=(_,_)=>{timer.Stop();ready.Continue=false;};timer.Start();Dispatcher.PushFrame(ready);
        var closing=new DispatcherFrame();window.WorkspaceClosedForTest=()=>closing.Continue=false;window.ChooseWorkspaceClose=()=>StudioCloseChoice.Discard;
        window.Close();Dispatcher.PushFrame(closing);
        if(ReferenceEquals(Application.Current.MainWindow,window))Application.Current.MainWindow=null;
        return Task.FromResult(new WeakReference(window));
    }
}
