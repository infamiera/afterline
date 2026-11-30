// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using Afterline.Models;

namespace Afterline.Services;

// Explicit synthetic startup route. No locator, process detector or real endpoint.
internal static partial class PrivateShellTests
{
    private const BindingFlags Fields=BindingFlags.NonPublic|BindingFlags.Instance;
    private static void Check(bool condition,string message){if(!condition)throw new IOException(message);}
    private static IEnumerable<T> FindDescendants<T>(System.Windows.DependencyObject root) where T:class
    {
        foreach(object child in System.Windows.LogicalTreeHelper.GetChildren(root))
        {
            if(child is T match)yield return match;
            if(child is System.Windows.DependencyObject next)foreach(T inner in FindDescendants<T>(next))yield return inner;
        }
    }
    private static string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    private static async Task Wait(Func<bool> ready,Func<string>? detail=null,[System.Runtime.CompilerServices.CallerLineNumber] int line=0)
    {
        var elapsed=System.Diagnostics.Stopwatch.StartNew();
        while(!ready()&&elapsed.Elapsed.TotalSeconds<60)await Task.Delay(20);
        Check(ready(),"Manual-label fixture deadline at line "+line+(detail is null?"":" | "+detail()));
    }
    private static FiveMDevToolsChatReader Reader(AfterlineLagProductionSession session)=>(FiveMDevToolsChatReader)typeof(AfterlineLagProductionSession).GetField("_reader",Fields)!.GetValue(session)!;
    private static IEnumerable<T> Children<T>(DependencyObject parent) where T:DependencyObject
    {
        if(parent is T item)yield return item;
        foreach(var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            foreach(var item2 in Children<T>(child))yield return item2;
    }
    private static void RenderDialog(Window dialog,string path)
    {
        dialog.UpdateLayout();
        var background=((System.Windows.Media.SolidColorBrush)dialog.Background).Color;
        Check(background.R<50&&background.G<50&&background.B<50,"Dialog surface must be dark independently of owner window");
        Check(((StackPanel)dialog.Content).Background==dialog.Background,"Content surface must use the dialog palette");
        foreach(var text in Children<TextBlock>(dialog))
        {
            var color=((System.Windows.Media.SolidColorBrush)text.Foreground).Color;
            Check(color.R>140&&color.G>140&&color.B>140,"Dialog text must remain light on dark");
        }
        var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)dialog.ActualWidth,(int)dialog.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(dialog);
        var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var file=File.Create(path);encoder.Save(file);
    }
    internal static void Start(App app,string root,bool failedUpgrade=false)
    {
        FiveMDevToolsChatReader.TimeoutScale=5;
        app.Dispatcher.BeginInvoke(new Action(async()=>
        {
            PrivateCaptureWindow? window=null;AfterlineLagProductionSession? active=null;
            var results=new List<string>();
            using var profile=PrivateProfile.Open(Path.Combine(root,"Owned"));
            try
            {
                typeof(AfterlineLagDiagnostics).GetProperty(nameof(AfterlineLagDiagnostics.ProfileRoot),BindingFlags.NonPublic|BindingFlags.Static)!.SetValue(null,profile.DataRoot);
                PrivateProfileRuntime.Select(profile);
                await using var peer=new AfterlineLagFixtureServer{MissingAddress=true,MixedColors=true};
                if(failedUpgrade)
                {
                    ManualLabelPreference.Save(profile,"Alpha",true);
                    var legacy=new RawCaptureFailsafeService();await legacy.BeginRunAsync(default);
                    await legacy.WriteSnapshotAsync(new[]{new CapturedChatLine("[12:00:01] Unproven legacy viewport")},ServerSessionInfo.Unknown,default);
                    string evidence=Hash(AppPaths.RawCaptureCacheFile);
                    var blocked=new AfterlineLagProductionSession(profile.DataRoot,new Uri(peer.TargetsUrl),()=>false,profile);active=blocked;
                    CaptureAutoPreference.Save(profile,false);
                    window=new PrivateCaptureWindow(blocked);app.MainWindow=window;
                    var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);window.CloseCompleted=()=>done.TrySetResult(true);
                    window.Show();await Task.Delay(1500);
                    Check(!window.CaptureAutoAtLaunch&&window.StartCaptureButton is {Visibility:Visibility.Visible}&&typeof(PrivateCaptureWindow).GetField("_leanStartup",Fields)!.GetValue(window) is null&&!blocked.LiveStarted&&peer.Methods.IsEmpty,"With capture automatically off nothing may start until the button is used.");
                    window.ClickStartCapture();window.ClickStartCapture();
                    await Wait(()=>((Task?)typeof(PrivateCaptureWindow).GetField("_leanStartup",Fields)!.GetValue(window))?.IsFaulted==true);
                    Check(window.StartCaptureButton!.Visibility==Visibility.Collapsed,"The Start button should disappear once a start was tried.");
                    Check(!window.CanRecheck&&window.RecheckButton is null or {IsEnabled:false},"Recheck must stay unavailable while capture is not running.");
                    Check(!blocked.LiveStarted&&profile.StorageVersion==1&&Hash(AppPaths.RawCaptureCacheFile)==evidence&&peer.Methods.IsEmpty,"Failed upgrade started capture, changed version or discarded evidence");
                    window.SaveManualLabelChoice(null,false);Check(ManualLabelPreference.Load(profile).Value?.Label is null,"Cannot clear pending label after blocked startup");
                    window.Close();await done.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    File.WriteAllText(Path.Combine(root,"RESULT.txt"),"PASS: Unresolved legacy recovery refuses upgrade/live access, retains evidence and permits explicit next-launch Clear before clean UI close");app.Shutdown(0);return;
                }
                using var process=System.Diagnostics.Process.GetCurrentProcess();process.Refresh();long beforeBytes=process.PrivateMemorySize64;
                var timing=System.Diagnostics.Stopwatch.StartNew();
                var first=new AfterlineLagProductionSession(profile.DataRoot,new Uri(peer.TargetsUrl),()=>true,profile);active=first;
                window=new PrivateCaptureWindow(first);ConstructorMs=timing.Elapsed.TotalMilliseconds;BeforeBytes=beforeBytes;Timing=timing;app.MainWindow=window;
                var closed=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                window.CloseCompleted=()=>closed.TrySetResult(true);
                window.Show();await Wait(()=>first.LiveStarted&&Reader(first).CompletedEvents>=1);
                await MeasureAndVerifyReader(window,first,root);
                await UpdateFixtures.Run(window,root);
                string preference=Path.Combine(profile.DataRoot,"capture-label.json");
                var dialog=window.OpenManualLabelSettings();dialog.Show();
                RenderDialog(dialog,Path.Combine(root,"Dialog-Normal.png"));
                Children<TextBox>(dialog).Single(item=>item.Name=="LabelInput").Text="Canceled";
                dialog.Close();Check(!File.Exists(preference),"Cancel wrote preference");
                dialog=window.OpenManualLabelSettings();dialog.Show();
                var input=Children<TextBox>(dialog).Single(item=>item.Name=="LabelInput");input.Text="Alpha";
                var save=Children<Button>(dialog).Single(item=>item.Name=="SaveLabel");
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(!File.Exists(preference)&&profile.StorageVersion==1,"Missing UI consent upgraded/wrote");
                RenderDialog(dialog,Path.Combine(root,"Dialog-Error.png"));
                save.IsEnabled=false;RenderDialog(dialog,Path.Combine(root,"Dialog-Disabled.png"));save.IsEnabled=true;
                Children<CheckBox>(dialog).Single(item=>item.Name=="UpgradeConsent").IsChecked=true;
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(ManualLabelPreference.Load(profile).Value?.Label=="Alpha"&&profile.StorageVersion==1&&first.LaunchManualLabel is null,"Save altered active policy/version");
                peer.ChatRowCount=2;await Wait(()=>first.Snapshot().ChatRows==1,()=>first.Snapshot()+" peerRows="+peer.ChatRowCount);
                string oldFile=first.Journal.ActiveFile!;Check(!oldFile.Contains(Path.Combine("Manual","Alpha")),"Active unlabeled run changed folder");
                window.ReaderLoad=async(_,token)=>{await Task.Delay(Timeout.Infinite,token);throw new IOException("Unreachable fixture");};
                var pendingRead=window.OpenLogAsync(Path.Combine(root,"pending.txt"));
                window.LocalPackagePicker=()=>"synthetic.zip";
                window.LocalPackageLoad=async(_,_,token)=>{await Task.Delay(Timeout.Infinite,token);throw new IOException("Unreachable package fixture");};
                var pendingPackage=window.CheckLocalPackageAsync();
                using(var closeEntered=new ManualResetEventSlim())using(var closeRelease=new ManualResetEventSlim())
                {
                    int gateOnce=0;
                    typeof(SessionJournal).GetField("_appendBoundary",Fields)!.SetValue(first.Journal,(Action<string>)(at=>{if(at=="prepared"&&Interlocked.Exchange(ref gateOnce,1)==0){closeEntered.Set();if(!closeRelease.Wait(TimeSpan.FromSeconds(15)))throw new IOException("Synthetic close gate");}}));
                    try
                    {
                        peer.ChatRowCount=3;await Wait(()=>closeEntered.IsSet);peer.ChatRowCount=7;await Wait(()=>Reader(first).PendingRows>=5);
                        bool restarted=false;window.RestartLauncher=()=>{restarted=true;return true;};
                        window.RestartNow();window.Close();await Task.Delay(100);Check(!closed.Task.IsCompleted&&!restarted&&profile.OwnsLease,"Window released accepted backlog/ownership early");
                        closeRelease.Set();await closed.Task.WaitAsync(TimeSpan.FromSeconds(15));
                        Check(restarted,"Restart should start the program again only after the window has closed.");
                    }
                    finally{closeRelease.Set();}
                }
                await pendingRead;await pendingPackage;Check(first.Snapshot().ChatRows==6,"Window close lost accepted rows");window=null;
                string oldHash=Hash(oldFile);byte[] oldBytes=File.ReadAllBytes(oldFile);bool OldIntact()=>File.ReadAllBytes(oldFile).Take(oldBytes.Length).SequenceEqual(oldBytes);
                results.Add("Real label dialog cancel/consent/save keeps v1 capture unchanged; owned dialog and capture close cleanly");

                var second=new AfterlineLagProductionSession(profile.DataRoot,new Uri(peer.TargetsUrl),()=>true,profile);active=second;
                await second.StartAsync();await Wait(()=>Reader(second).CompletedEvents>=1);
                Check(profile.StorageVersion==2&&second.LaunchManualLabel=="Alpha"&&OldIntact(),"Recovered pre-live upgrade failed/rewrote old archive");
                peer.ChatRowCount=8;await Wait(()=>second.Snapshot().ChatRows==1);
                string alpha=second.Journal.ActiveFile!;Check(System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(alpha),@"^Chatlog \d{2}-[A-Za-z]+-\d{4}\.txt$")&&!alpha.Contains("Manual"),"A labeled session must write the one daily log file");
                using(var entered=new ManualResetEventSlim())using(var release=new ManualResetEventSlim())
                {
                    int once=0;
                    typeof(SessionJournal).GetField("_appendBoundary",Fields)!.SetValue(second.Journal,(Action<string>)(at=>
                    {if(at=="retired"&&Interlocked.Exchange(ref once,1)==0){entered.Set();if(!release.Wait(TimeSpan.FromSeconds(15)))throw new IOException("Synthetic backlog gate");}}));
                    try
                    {
                        peer.ChatRowCount=9;await Wait(()=>entered.IsSet);
                        peer.ChatRowCount=13;await Wait(()=>Reader(second).PendingRows>=5);
                        ManualLabelPreference.Save(profile,"Beta",false);
                        var stop=second.StopAsync();await Task.Delay(80);Check(!stop.IsCompleted,"Close skipped accepted work");
                        release.Set();await stop.WaitAsync(TimeSpan.FromSeconds(15));
                    }
                    finally{release.Set();}
                }
                Check(second.Snapshot().ChatRows==6&&second.Journal.ActiveFile==alpha&&!Directory.Exists(Path.Combine(Path.GetDirectoryName(alpha)!,"..","Beta")),"Backlog changed active label/lost rows");
                results.Add("Restart upgrades only after v1 recovery; next-launch Beta save cannot redirect Alpha admitted backlog or bypass awaited close");

                // Finish the synthetic checkpoint, then leave two durable events before any new journal exists.
                var recovered=new SessionJournal(_=>{},strictRecovery:true,manualPolicy:ManualArchivePolicy.Create(profile,null));
                await recovered.RecoverAsync(profile.ArchiveRoot,default);await recovered.FinalizeAsync(profile.ArchiveRoot,default);
                var raw=new RawCaptureFailsafeService();await raw.BeginRunAsync(default);
                var unknown=new ServerSessionInfo{UnassignedSessionId=Guid.NewGuid().ToString("N")};
                const string repeated="[00:00:01] Pre-checkpoint raw repeat";
                for(int i=0;i<2;i++)await raw.WriteSnapshotAsync(new[]{new CapturedChatLine(repeated,new[]{new ChatColorRun(0,repeated.Length,(byte)(100+i),20,30)})},unknown,default,true,i+1,DateTimeOffset.UtcNow,1,"Alpha");
                await raw.WriteSnapshotAsync(new[]{new CapturedChatLine("[00:00:02] Frozen known transition")},new ServerSessionInfo{Name="Known frozen fixture",Address="fixture://known"},default,true,3,DateTimeOffset.UtcNow,1);
                await raw.WriteSnapshotAsync(new[]{new CapturedChatLine("[00:00:03] Frozen unknown return")},new ServerSessionInfo{UnassignedSessionId=Guid.NewGuid().ToString("N")},default,true,4,DateTimeOffset.UtcNow,1,"Alpha");
                await raw.WriteSnapshotAsync(new[]{new CapturedChatLine("[00:00:04] Legacy unlabeled event")},new ServerSessionInfo{UnassignedSessionId=Guid.NewGuid().ToString("N")},default,true,5,DateTimeOffset.UtcNow,1);
                PrivateProfilePreflight.Validate(profile);
                var third=new AfterlineLagProductionSession(profile.DataRoot,new Uri(peer.TargetsUrl),()=>true,profile);active=third;
                await third.StartAsync();await Wait(()=>Reader(third).CompletedEvents>=1);
                Check(third.LaunchManualLabel=="Beta"&&third.Snapshot().RecoveredRows==5,"Frozen raw recovery failed");
                string rawFile=Directory.GetFiles(profile.ArchiveRoot,"*.txt",SearchOption.AllDirectories).Single(path=>File.ReadAllLines(path).Count(line=>line==repeated)==2);
                Check(System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(rawFile),@"^Chatlog \d{2}-[A-Za-z]+-\d{4}\.txt$")&&!rawFile.Contains("Beta"),"Old raw event must land in the daily log, not a folder of the new preference");
                var lines=File.ReadAllLines(rawFile);var colors=await ChatColorSidecarService.MatchLinesAsync(rawFile,lines,default);
                var indexes=Enumerable.Range(0,lines.Length).Where(i=>lines[i]==repeated).ToArray();
                Check(colors[indexes[0]].ColorRuns[0].Red==100&&colors[indexes[1]].ColorRuns[0].Red==101,"Repeated raw colors changed");
                string[] history=Directory.GetFiles(profile.ArchiveRoot,"*.txt",SearchOption.AllDirectories);
                string PathWith(string body)=>history.Single(path=>File.ReadAllText(path).Contains(body));
                Check(!PathWith("Frozen known transition").Contains(Path.DirectorySeparatorChar+"Manual"+Path.DirectorySeparatorChar),"Known raw transition used manual folder");
                Check(System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(PathWith("Frozen unknown return")),@"^Chatlog \d{2}-[A-Za-z]+-\d{4}\.txt$"),"Unknown raw return must be kept in the daily log");
                Check(!PathWith("Legacy unlabeled event").Contains(Path.DirectorySeparatorChar+"Manual"+Path.DirectorySeparatorChar),"Old unlabeled event adopted current preference");
                peer.ChatRowCount=14;await Wait(()=>third.Snapshot().ChatRows==1);
                Check(System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(third.Journal.ActiveFile!),@"^Chatlog \d{2}-[A-Za-z]+-\d{4}\.txt$")&&string.Equals(third.Journal.ActiveFile,rawFile,StringComparison.OrdinalIgnoreCase),"A new labeled run the same day must append to the same daily log");
                await third.StopAsync();PrivateProfilePreflight.Validate(profile);
                results.Add("Pre-checkpoint raw repeats, unknown/known/unknown transitions and legacy unlabeled events retain context/order/colors; new live rows use Beta");

                ManualLabelPreference.Save(profile,null,false);
                var fourth=new AfterlineLagProductionSession(profile.DataRoot,new Uri(peer.TargetsUrl),()=>true,profile);active=fourth;
                await fourth.StartAsync();await Wait(()=>Reader(fourth).CompletedEvents>=1);
                peer.ChatRowCount=15;await Wait(()=>fourth.Snapshot().ChatRows==1);
                Check(fourth.LaunchManualLabel is null&&profile.StorageVersion==2&&!fourth.Journal.ActiveFile!.Contains(Path.DirectorySeparatorChar+"Manual"+Path.DirectorySeparatorChar),"Clear changed schema/kept label");
                await fourth.StopAsync();Check(OldIntact(),"Old unlabeled archive changed");
                results.Add("Clear applies on restart without downgrade; old archive remains byte-identical");
                string malformed="{ invalid preference";File.WriteAllText(preference,malformed);
                var disabled=new AfterlineLagProductionSession(profile.DataRoot,new Uri(peer.TargetsUrl),()=>false,profile);active=disabled;
                await disabled.StartAsync();Check(disabled.LiveStarted&&disabled.LaunchManualLabel is null&&disabled.LabelWarning.Length>0&&File.ReadAllText(preference)==malformed,"Malformed optional preference blocked capture or was overwritten");
                await disabled.StopAsync();results.Add("Malformed optional preference disables labels with warning, retains evidence and permits normal capture startup");
                File.WriteAllLines(Path.Combine(root,"RESULT.txt"),results.Select(item=>"PASS: "+item));app.Shutdown(0);
            }
            catch(Exception ex)
            {
                File.WriteAllText(Path.Combine(root,"FAILED.txt"),ex.ToString());
                // Fixtures are owned by this process. A failure is evidence, never a normal profile action.
                if(active is not null)active.Capture.RequestStop();
                app.Shutdown(1);
            }
        }));
    }
}
