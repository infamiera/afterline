// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Afterline.Studio;

internal static class FoundationTests
{
    private static void Check(bool value,string reason){if(!value)throw new Exception(reason);}
    private static async Task Refuse(Func<Task> action)
    {bool failed=false;try{await action();}catch(Exception ex)when(ex is IOException or InvalidDataException or OperationCanceledException or System.Text.Json.JsonException){failed=true;}Check(failed,"Invalid operation accepted");}
    private static async Task Wait(Func<bool> condition)
    {var clock=System.Diagnostics.Stopwatch.StartNew();while(!condition()&&clock.Elapsed.TotalSeconds<5)await Task.Delay(10);Check(condition(),"Fixture deadline");}
    private static TaskCompletionSource<object> Signal()=>new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static void Fixture(string path,string json,params (string Name,byte[] Bytes)[] assets)
    {
        using var zip=ZipFile.Open(path,ZipArchiveMode.Create);
        using(var writer=new StreamWriter(zip.CreateEntry("project.json").Open(),new UTF8Encoding(false)))writer.Write(json);
        foreach(var asset in assets){using var output=zip.CreateEntry(asset.Name).Open();output.Write(asset.Bytes);}
    }
    private const string Manifest="""
    {"FormatVersion":1,"ChatText":"repeat\nrepeat","ChatX":12,"ChatY":34,"BaseImageEntry":"media/base.png","CanvasBackground":"Transparent","ImageLayers":[{"Name":"Layer","Entry":"layers/000.png","X":4,"Y":8,"Scale":1,"Opacity":0.5,"Visible":true,"Locked":true}],"ExactChatLines":[{"SourceIndex":0,"Text":"repeat","ColorRuns":[{"Start":0,"Length":6,"Red":255,"Green":0,"Blue":0}]},{"SourceIndex":1,"Text":"repeat","ColorRuns":[{"Start":0,"Length":6,"Red":0,"Green":255,"Blue":0}]}],"FutureExtension":{"keep":[1,true,"unicode 日本語"]},"SelectionEntry":"selection.bin"}
    """;
    internal static async Task RunAsync(string root)
    {
        var passes=new List<string>();
        byte[] png;using(var image=new MemoryStream()){var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(2,2,96,96,PixelFormats.Bgra32,null,new byte[16],8)));encoder.Save(image);png=image.ToArray();}
        string original=Path.Combine(root,"legacy-synthetic.afterlineproj");Fixture(original,Manifest,("media/base.png",png),("layers/000.png",png),("selection.bin",new byte[]{0,1,0,1}),("media/",Array.Empty<byte>()));
        string originalHash=StudioProjectCodec.HashFile(original);
        var document=StudioProjectCodec.Load(original);var snapshot=document.Snapshot();
        Check(!document.Dirty&&snapshot.Assets.Count==4,"Loaded document state invalid");
        var saves=new StudioSaveCoordinator();string roundtrip=Path.Combine(root,"roundtrip.afterlineproj");await saves.SaveAsync(document,roundtrip);
        var loaded=StudioProjectCodec.Load(roundtrip).Snapshot();
        Check(JsonNode.DeepEquals(JsonNode.Parse(Manifest),JsonNode.Parse(loaded.ManifestJson)),"Manifest fields/occurrences changed");
        Check(loaded.Assets["media/base.png"].AsSpan().SequenceEqual(png)&&loaded.Assets["selection.bin"].Length==4,"Media bytes changed");
        Check(StudioProjectCodec.HashFile(original)==originalHash,"Import modified original");
        document.Edit(j=>j["ChatX"]=12);Check(!document.Dirty,"No-op marked document dirty");
        // Already-compressed media is stored, other data is still compressed, and both read back byte for byte.
        var zeros=new byte[1<<20];string mixed=Path.Combine(root,"entry-compression.afterlineproj");
        StudioProjectCodec.Write(new ProjectSnapshot(Guid.NewGuid(),0,Manifest,System.Collections.Immutable.ImmutableDictionary<string,System.Collections.Immutable.ImmutableArray<byte>>.Empty.Add("media/x.png",System.Collections.Immutable.ImmutableArray.Create(zeros)).Add("media/y.GIF",System.Collections.Immutable.ImmutableArray.Create(zeros)).Add("data/z.bin",System.Collections.Immutable.ImmutableArray.Create(zeros)),null,null),mixed,CancellationToken.None);
        using(var mixedZip=System.IO.Compression.ZipFile.OpenRead(mixed))
        {
            Check(mixedZip.GetEntry("media/x.png")!.CompressedLength>zeros.Length*9/10&&mixedZip.GetEntry("media/y.GIF")!.CompressedLength>zeros.Length*9/10,"Compressed media should be stored, not deflated again");
            Check(mixedZip.GetEntry("data/z.bin")!.CompressedLength<zeros.Length/10,"Other data should still be compressed");
        }
        var mixedLoaded=StudioProjectCodec.Load(mixed).Snapshot();
        Check(mixedLoaded.Assets["media/x.png"].AsSpan().SequenceEqual(zeros)&&mixedLoaded.Assets["media/y.GIF"].AsSpan().SequenceEqual(zeros)&&mixedLoaded.Assets["data/z.bin"].AsSpan().SequenceEqual(zeros),"Mixed-compression project did not read back identically");
        // Recovery: leftovers are found and checked read-only, Save a copy is byte-identical, nothing is deleted or replaced.
        string rec=Path.Combine(root,"recovery");Directory.CreateDirectory(rec);
        string recWriting=Path.Combine(rec,"a.afterlineproj.studio-writing"),recDisplaced=Path.Combine(rec,"a.afterlineproj.studio-displaced-abc.afterlineproj"),recBad=Path.Combine(rec,"b.afterlineproj.studio-writing"),recNormal=Path.Combine(rec,"c.afterlineproj");
        File.Copy(roundtrip,recWriting);File.Copy(roundtrip,recDisplaced);File.WriteAllText(recBad,"not a zip");File.WriteAllText(recNormal,"a normal project is not a leftover");
        Directory.CreateDirectory(Path.Combine(rec,"sub"));File.Copy(roundtrip,Path.Combine(rec,"sub","d.afterlineproj.studio-writing"));
        var leftovers=StudioRecovery.Scan(new string?[]{rec,rec,null,Path.Combine(rec,"missing")});
        Check(leftovers.Count==3&&leftovers.Count(item=>item.Valid)==2&&leftovers.Single(item=>!item.Valid).Path==recBad&&leftovers.All(item=>item.Path!=recNormal&&!item.Path.Contains("sub")),"Recovery scan should list only direct leftover files with the right check result");
        string writingHash=StudioProjectCodec.HashFile(recWriting),copyTarget=Path.Combine(rec,"copy.afterlineproj");
        StudioRecovery.SaveCopy(recWriting,copyTarget);
        Check(StudioProjectCodec.HashFile(copyTarget)==writingHash&&StudioProjectCodec.HashFile(recWriting)==writingHash&&StudioProjectCodec.Load(copyTarget).Snapshot().Assets.Count==snapshot.Assets.Count,"A recovered copy should be identical and leave the leftover alone");
        bool Refuses(Action act){try{act();return false;}catch(Exception ex)when(ex is IOException or InvalidDataException){return true;}}
        Check(Refuses(()=>StudioRecovery.SaveCopy(recWriting,copyTarget))&&Refuses(()=>StudioRecovery.SaveCopy(recWriting,Path.Combine(rec,"x.txt")))&&Refuses(()=>StudioRecovery.SaveCopy(recNormal,Path.Combine(rec,"y.afterlineproj")))&&Refuses(()=>StudioRecovery.SaveCopy(recWriting,Path.Combine(rec,"z.afterlineproj.studio-writing"))),"Copying over an existing name, to a non-project name, or from a normal project must be refused");
        Check(File.Exists(recWriting)&&File.Exists(recDisplaced)&&File.Exists(recBad)&&File.Exists(recNormal)&&File.ReadAllText(recBad)=="not a zip","Recovery must not delete or change any leftover");
        passes.Add("Legacy-shaped format-1 envelope round-trips all manifest fields, repeated colors, unknown data, PNG and selection bytes without editing original");

        document.Edit(j=>j["ChatText"]="first revision");
        await saves.SaveAsync(document,roundtrip,beforePublish:()=>document.Edit(j=>j["ChatText"]="newer revision"));
        Check(document.Dirty&&JsonNode.Parse(StudioProjectCodec.Load(roundtrip).Snapshot().ManifestJson)!["ChatText"]!.GetValue<string>()=="first revision","Save cleared newer edits");
        Task? queued=null;
        await saves.SaveAsync(document,roundtrip,beforePublish:()=>{document.Edit(j=>j["ChatX"]=77);queued=saves.SaveAsync(document,roundtrip);Check(!queued.IsCompleted,"Concurrent save was not serialized");});
        await queued!;Check(!document.Dirty,"Queued revision not saved");
        passes.Add("Snapshot revisions retain newer edits and serial saves publish latest state without racing");

        foreach(string failure in new[]{"interruption","external","cancel"})
        {
            string path=Path.Combine(root,failure+".afterlineproj");Fixture(path,Manifest);var d=StudioProjectCodec.Load(path);d.Edit(j=>j["ChatX"]=90);string before=StudioProjectCodec.HashFile(path);using var cancel=new CancellationTokenSource();
            await Refuse(()=>saves.SaveAsync(d,path,token:cancel.Token,beforePublish:()=>{if(failure=="interruption")throw new IOException("Synthetic pre-publication failure");if(failure=="external")File.WriteAllText(path,"external primary retained");else if(failure=="cancel")cancel.Cancel();}));
            Check(d.Dirty&&File.Exists(path+".studio-writing"),"Failure lost dirty state/temporary evidence");
            Check(failure=="external"?File.ReadAllText(path)=="external primary retained":StudioProjectCodec.HashFile(path)==before,"Failure overwrote primary");
            await Refuse(()=>saves.SaveAsync(d,path));
        }
        using(var canceled=new CancellationTokenSource()){canceled.Cancel();await Refuse(()=>saves.SaveAsync(document,Path.Combine(root,"no-write.afterlineproj"),token:canceled.Token));Check(!File.Exists(Path.Combine(root,"no-write.afterlineproj")),"Canceled save created primary");}
        passes.Add("Interrupted, externally changed and canceled writes retain primary/temporary evidence and refuse unsafe retry");

        foreach(string scenario in new[]{"late-existing","late-new","late-delete","post-replace","late-cancel"})
        {
            string path=Path.Combine(root,scenario+".afterlineproj");
            bool existing=scenario!="late-new";
            if(existing)Fixture(path,Manifest);
            var d=existing?StudioProjectCodec.Load(path):new StudioDocument(Manifest);
            d.Edit(j=>j["ChatX"]=91);long savedBefore=d.SavedRevision;
            string other=Path.Combine(root,scenario+"-external.afterlineproj");
            Fixture(other,Manifest.Replace("ChatX\":12","ChatX\":99"));string externalHash=StudioProjectCodec.HashFile(other);
            using var cancel=new CancellationTokenSource();
            var coordinator=new StudioSaveCoordinator{AfterDestinationCheckForTest=()=>{
                if(scenario is "late-existing" or "late-new")File.Move(other,path,true);
                if(scenario=="late-delete")File.Delete(path);
                if(scenario=="late-cancel")cancel.Cancel();
                return Task.CompletedTask;
            }};
            if(scenario=="post-replace")coordinator.AfterReplacementForTest=()=>File.Move(other,path,true);
            if(scenario=="late-cancel")
            {
                // Once publication begins, finish bookkeeping rather than report
                // cancellation after a successful replacement.
                await coordinator.SaveAsync(d,path,token:cancel.Token);
                Check(!d.Dirty&&!File.Exists(path+".studio-writing"),"Post-check cancellation lost publication bookkeeping");
            }
            else
            {
                await Refuse(()=>coordinator.SaveAsync(d,path));
                Check(d.Dirty&&d.SavedRevision==savedBefore&&File.Exists(path+".studio-writing"),"Late conflict lost dirty state or attempted snapshot");
                if(scenario is "late-new" or "post-replace")Check(StudioProjectCodec.HashFile(path)==externalHash,"External primary lost");
                if(scenario=="late-delete")Check(!File.Exists(path),"Deleted target was silently recreated");
                if(scenario=="late-existing")
                {
                    var retained=Directory.GetFiles(root,Path.GetFileName(path)+".studio-displaced-*.afterlineproj");
                    Check(retained.Length==1&&StudioProjectCodec.HashFile(retained[0])==externalHash,"Late external version not retained exactly");
                }
            }
        }
        passes.Add("Late existing/new/deleted and post-replacement targets preserve conflicts; dirty state and attempted snapshots retained");
        passes.Add("Cancellation after publication boundary completes bookkeeping; normal saves retire only verified displaced copies");
        Check(!Directory.GetFiles(root,"roundtrip.afterlineproj.studio-displaced-*.afterlineproj").Any(),"Normal saves accumulated displaced copies");

        int index=0;
        foreach(var bad in new[]{("{\"FormatVersion\":2}","ok",new byte[1],new ProjectLimits()),("{\"FormatVersion\":1,\"FormatVersion\":1}","ok",new byte[1],new ProjectLimits()),(Manifest,"../escape",new byte[1],new ProjectLimits()),(Manifest,"project.json",new byte[1],new ProjectLimits()),(Manifest,"large",new byte[4096],new ProjectLimits(2048)),(Manifest,"ok",new byte[1],new ProjectLimits(MaxEntries:1)),(Manifest,"ok",new byte[1],new ProjectLimits(ManifestBytes:10))})
        {
            string path=Path.Combine(root,"invalid-"+(index++)+".afterlineproj");Fixture(path,bad.Item1,(bad.Item2,bad.Item3));string hash=StudioProjectCodec.HashFile(path);
            await Refuse(()=>Task.Run(()=>StudioProjectCodec.Load(path,bad.Item4)));Check(StudioProjectCodec.HashFile(path)==hash,"Rejected import changed bytes");
        }
        var limitedSave=new StudioSaveCoordinator(new ProjectLimits(ManifestBytes:10));string limitedPath=Path.Combine(root,"budget-refused.afterlineproj");await Refuse(()=>limitedSave.SaveAsync(document,limitedPath));Check(!File.Exists(limitedPath),"Budget refusal published output");
        string beforeEdit=document.Snapshot().ManifestJson;await Refuse(()=>Task.Run(()=>document.Edit(j=>j["FormatVersion"]=2)));Check(document.Snapshot().ManifestJson==beforeEdit,"Invalid edit changed document");
        string capture=Path.Combine(root,"capture.txt");await File.WriteAllTextAsync(capture,"synthetic immutable chat");await Refuse(()=>saves.SaveAsync(document,capture,true));Check(await File.ReadAllTextAsync(capture)=="synthetic immutable chat","Project writer overwrote chat input");
        passes.Add("Unsupported/duplicate manifests, ambiguous/path entries and byte/count budgets refuse import without modifying input");

        // Memory-fix regressions: single-buffer entry reads must stay byte-exact and keep refusing bad archives.
        {
            var rng=new Random(7);var sizes=new[]{0,1,81919,81920,81921,300000};var assetSet=new List<(string,byte[])>();
            foreach(int size in sizes){var data=new byte[size];rng.NextBytes(data);assetSet.Add(("exact/noise-"+size+".bin",data));}
            assetSet.Add(("exact/zeros-4mb.bin",new byte[4*1024*1024]));assetSet.Add(("exact/empty-dir/",Array.Empty<byte>()));
            string exactPath=Path.Combine(root,"exact-entries.afterlineproj");Fixture(exactPath,Manifest,assetSet.ToArray());
            var exact=StudioProjectCodec.Load(exactPath).Snapshot();
            Check(exact.Assets.Count==assetSet.Count&&assetSet.All(a=>exact.Assets.TryGetValue(a.Item1,out var got)&&got.AsSpan().SequenceEqual(a.Item2)),"Loaded entry bytes differ from the archive contents");
            Check(exact.FileHash==StudioProjectCodec.HashFile(exactPath)&&JsonNode.Parse(exact.ManifestJson)!["ChatText"]!.GetValue<string>()=="repeat\nrepeat","Loaded hash/manifest differ");
            byte[] whole=await File.ReadAllBytesAsync(exactPath);string cut=Path.Combine(root,"truncated-archive.afterlineproj");
            await File.WriteAllBytesAsync(cut,whole.AsSpan(0,whole.Length/2).ToArray());string cutHash=StudioProjectCodec.HashFile(cut);
            await Refuse(()=>Task.Run(()=>StudioProjectCodec.Load(cut)));Check(StudioProjectCodec.HashFile(cut)==cutHash,"Truncated import changed bytes");
            using var already=new CancellationTokenSource();already.Cancel();
            await Refuse(()=>Task.Run(()=>StudioProjectCodec.Load(exactPath,null,already.Token)));Check(StudioProjectCodec.HashFile(exactPath)==exact.FileHash,"Cancelled import changed bytes");
            passes.Add("Single-buffer archive reads are byte-exact for empty, boundary, incompressible and highly compressible entries; truncated and cancelled imports refuse without changing input");
        }

        var entered=Signal();var release=Signal();var applied=new List<int>();var preview=new StudioPreviewScheduler();
        preview.Request(async _=>{entered.TrySetResult(0);return await release.Task;},x=>applied.Add((int)x));await entered.Task;
        preview.Request(_=>Task.FromResult<object>(2),x=>applied.Add((int)x));preview.Request(_=>Task.FromResult<object>(3),x=>applied.Add((int)x));release.SetResult(1);await Wait(()=>applied.Count==1);
        Check(applied.SequenceEqual(new[]{3})&&preview.Started==2,"Stale result applied or pending queue unbounded");
        preview.SetVisible(false);long starts=preview.Started;preview.Request(_=>Task.FromResult<object>(4),x=>applied.Add((int)x));await Task.Delay(80);Check(preview.Started==starts,"Hidden preview started work");preview.SetVisible(true);await Wait(()=>applied.Count==2);await preview.StopAsync();
        Check(applied.SequenceEqual(new[]{3,4}),"Restore did not apply latest work");
        var errors=new StudioPreviewScheduler();errors.Request(_=>throw new IOException("Synthetic render failure"),_=>{});await Wait(()=>errors.LastError is not null);
        var recovered=Signal();errors.Request(_=>Task.FromResult<object>(9),x=>recovered.SetResult(x));await recovered.Task;Check(errors.LastError is null,"Successful preview did not clear stale error");await errors.StopAsync();
        passes.Add("One active/latest pending preview discards stale uncancelable results, stays idle when hidden and resumes latest work");

        var clock=new DateTimeOffset(2026,11,14,12,0,0,TimeSpan.Zero);var autoDoc=new StudioDocument("{\"FormatVersion\":1}");string autoPath=Path.Combine(root,"autosave.afterlineproj");int saved=0;
        var autosave=new StudioAutosave(autoDoc,TimeSpan.FromMinutes(5),()=>saves.SaveAsync(autoDoc,autoPath,beforePublish:()=>{if(saved++==0)autoDoc.Edit(j=>j["newer"]=true);}),()=>clock);
        Check(!autosave.TimerEnabled&&autosave.Due is null,"Clean document has autosave polling");autoDoc.Edit(j=>j["edit"]=1);var due=autosave.Due;clock+=TimeSpan.FromMinutes(4);autoDoc.Edit(j=>j["edit"]=2);Check(autosave.Due==due,"Continuous edits postponed protection");var minimizedPreview=new StudioPreviewScheduler();var minimizedLife=new StudioLifetime(autoDoc,autosave,minimizedPreview);minimizedLife.SetMinimized(true);clock+=TimeSpan.FromMinutes(1);await autosave.RunDueAsync();Check(autoDoc.Dirty&&autosave.Due==clock+TimeSpan.FromMinutes(5),"Autosave lost newer edit/deadline");clock+=TimeSpan.FromMinutes(5);await autosave.RunDueAsync();Check(!autoDoc.Dirty&&!autosave.TimerEnabled&&autosave.Due is null,"Clean autosave did not stop");await autosave.StopAsync();await minimizedPreview.StopAsync();
        var off=new StudioAutosave(autoDoc,TimeSpan.Zero,()=>throw new Exception("Off autosave ran"));autoDoc.Edit(j=>j["edit"]=3);Check(!off.TimerEnabled&&off.Due is null,"Off is not off");await off.StopAsync();
        passes.Add("Clean/Off autosave has no timer; first-dirty deadline survives edits and newer revisions remain protected");

        var failedAuto=new StudioAutosave(autoDoc,TimeSpan.FromMinutes(5),()=>throw new IOException("Synthetic autosave failure"),()=>clock);clock+=TimeSpan.FromMinutes(5);await failedAuto.RunDueAsync();Check(failedAuto.LastError is IOException&&autoDoc.Dirty&&failedAuto.Due==clock+TimeSpan.FromMinutes(5),"Failed autosave lost edits or busy-retried");await failedAuto.StopAsync();
        passes.Add("Autosave failure retains dirty state and schedules bounded retry rather than an idle loop");

        var closeDoc=new StudioDocument("{\"FormatVersion\":1}");closeDoc.Edit(j=>j["dirty"]=true);var closePreview=new StudioPreviewScheduler();var closeAuto=new StudioAutosave(closeDoc,TimeSpan.FromMinutes(5),()=>Task.CompletedTask);var lifetime=new StudioLifetime(closeDoc,closeAuto,closePreview);
        Check(!await lifetime.CloseAsync(StudioCloseChoice.Cancel,()=>Task.CompletedTask)&&closeAuto.TimerEnabled,"Cancel stopped protection");
        Check(!await lifetime.CloseAsync(StudioCloseChoice.Save,()=>throw new IOException("Synthetic save failure"))&&!lifetime.Closed&&closeAuto.TimerEnabled,"Failed save closed document");
        var work=Signal();lifetime.Track(work.Task);var closing=lifetime.CloseAsync(StudioCloseChoice.Discard,()=>Task.CompletedTask);await Task.Delay(50);Check(!closing.IsCompleted,"Close abandoned requested work");work.SetResult(0);Check(await closing&&lifetime.Closed&&!closeAuto.TimerEnabled,"Close did not settle");
        var errorPreview=new StudioPreviewScheduler();var errorAuto=new StudioAutosave(closeDoc,TimeSpan.Zero,()=>Task.CompletedTask);var errorLife=new StudioLifetime(closeDoc,errorAuto,errorPreview);
        errorLife.Track(Task.FromException(new IOException("Synthetic export failure")));await Wait(()=>errorLife.LastError is not null);Check(await errorLife.CloseAsync(StudioCloseChoice.Discard,()=>Task.CompletedTask),"Observed failed job prevented explicit discard retry");
        passes.Add("Cancel/save failure keep document open and protected; explicit discard still waits for active work");

        var host=new StudioFoundationWindow();Application.Current.MainWindow=host;var closed=Signal();host.ClosedForTest=()=>closed.TrySetResult(0);host.Show();await Task.Delay(100);
        host.UpdateLayout();var hostImage=new RenderTargetBitmap((int)host.ActualWidth,(int)host.ActualHeight,96,96,PixelFormats.Pbgra32);hostImage.Render(host);var encoderHost=new PngBitmapEncoder();encoderHost.Frames.Add(BitmapFrame.Create(hostImage));using(var output=File.Create(Path.Combine(root,"FoundationHost.png")))encoderHost.Save(output);
        Check(host.Preview.Started==0&&!host.Autosave.TimerEnabled,"Empty host schedules idle work");host.WindowState=WindowState.Minimized;Check(host.Lifetime.Minimized,"Minimize state not wired");host.WindowState=WindowState.Normal;
        host.Document.Edit(j=>j["synthetic"]=true);host.ChooseClose=()=>StudioCloseChoice.Cancel;host.Close();await Task.Delay(40);Check(host.IsVisible&&!host.Lifetime.Closed,"Actual Cancel closed host");
        host.ChooseClose=()=>StudioCloseChoice.Save;host.SaveDocument=()=>throw new IOException("Synthetic host save failure");host.Close();await Wait(()=>host.Lifetime.LastError is not null);Check(host.IsVisible,"Actual save failure closed host");
        var hostWork=Signal();host.Lifetime.Track(hostWork.Task);host.ChooseClose=()=>StudioCloseChoice.Discard;host.Close();host.Close();await Task.Delay(60);Check(!closed.Task.IsCompleted,"Actual close skipped worker");hostWork.SetResult(0);await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));Check(host.Lifetime.Closed,"Host did not finish closing");Application.Current.MainWindow=null;
        Check(typeof(StudioDocument).Assembly.GetReferencedAssemblies().All(a=>a.Name!="Afterline"),"Studio depends on logger assembly");
        passes.Add("Actual standalone host stays idle, wires minimize, preserves canceled/failed close, and exits after pending work without capture dependency");
        await File.WriteAllLinesAsync(Path.Combine(root,"RESULT.txt"),passes.Select(p=>"PASS: "+p));
    }
}
