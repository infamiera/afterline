// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Text.Json;
using Afterline.Models;

namespace Afterline.Services;

internal static partial class PrivateShellTests
{
    private static double ConstructorMs;
    private static long BeforeBytes;
    private static System.Diagnostics.Stopwatch Timing = null!;
    private static async Task MeasureAndVerifyReader(PrivateCaptureWindow window,AfterlineLagProductionSession session,string root)
    {
        Check(window.StudioLaunchRequests==0,"Studio launched during shell construction/startup");
        double ready=Timing.Elapsed.TotalMilliseconds;
        using var process=System.Diagnostics.Process.GetCurrentProcess();process.Refresh();long readyBytes=process.PrivateMemorySize64;
        var cpu=process.TotalProcessorTime;var idle=System.Diagnostics.Stopwatch.StartNew();await Task.Delay(20000);process.Refresh();
        var timers=typeof(PrivateCaptureWindow).GetFields(Fields).Where(f=>typeof(System.Windows.Threading.DispatcherTimer).IsAssignableFrom(f.FieldType)).Select(f=>new{Name=f.Name,Exists=f.GetValue(window)!=null,Enabled=(f.GetValue(window) as System.Windows.Threading.DispatcherTimer)?.IsEnabled}).ToArray();
        Check(typeof(PrivateCaptureWindow).BaseType==typeof(System.Windows.Window),"Private shell must not construct/inherit legacy MainWindow");
        Check(typeof(PrivateCaptureWindow).GetField("_processor",Fields) is null,"Legacy processor in private shell");
        Check(timers.Count(t=>t.Enabled==true)==1,"Unexpected private shell timer work");
        File.WriteAllText(Path.Combine(root,"MEASUREMENT.json"),JsonSerializer.Serialize(new{ConstructorMs,ReadyMs=ready,PrivateBytesBefore=BeforeBytes,PrivateBytesReady=readyBytes,PrivateBytesIdle=process.PrivateMemorySize64,IdleSeconds=idle.Elapsed.TotalSeconds,IdleCpuMs=(process.TotalProcessorTime-cpu).TotalMilliseconds,Timers=timers,LegacyMainWindowConstructed=false,RejectedServices=AfterlineLeanIsolation.RejectedAttempts},new JsonSerializerOptions{WriteIndented=true}));
        Check(window.StudioLaunchRequests==0,"Idle shell launched Studio");
        int calls=0;window.StudioOpen=()=>{calls++;return "Synthetic missing Studio";};
        window.OpenStudioButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(calls==1&&window.StudioLaunchStatus.Text=="Synthetic missing Studio","Studio button/missing message failed");
        window.StudioOpen=()=>{calls++;return null;};
        window.OpenStudioButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(calls==2&&window.StudioLaunchStatus.Text.Contains("started"),"Studio button success failed");
        int probes=0,starts=0;
        string? missing=StudioLauncher.TryOpen(root,_=>starts++,path=>{probes++;return false;});
        Check(missing is not null&&starts==0&&probes==1,"Missing Studio launched or searched extra paths");
        string? started=StudioLauncher.TryOpen(root,info=>
        {
            starts++;Check(info.FileName==Path.Combine(root,"Afterline Studio.exe")&&info.WorkingDirectory==root&&!info.UseShellExecute&&info.ArgumentList.Count==0&&info.Arguments.Length==0,"Studio launch command changed");
        },_=>true);
        Check(started is null&&starts==1,"Studio launch request failed");
        string? failed=StudioLauncher.TryOpen(root,_=>throw new System.ComponentModel.Win32Exception(5),_=>true);
        Check(failed is not null,"Studio OS failure escaped");
        Check(ReferenceEquals(window.OpenStudioButton.Style,window.LiveNav.Style),"Tool buttons do not use the navigation style.");
        Check(window.AutoScrolling&&window.PauseButton.Content?.ToString()=="⏸","Live Chat should follow new lines at first.");
        window.PauseButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(!window.AutoScrolling&&window.PauseButton.Content?.ToString()=="▶","Pause did not stop following new lines.");
        window.PauseButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(window.AutoScrolling,"Resume did not follow new lines again.");
        window.TopButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(window.AutoScrolling,"The beginning button changed auto-scroll with an empty list.");
        Check(System.Windows.Application.Current.TryFindResource(typeof(System.Windows.Controls.ToolTip)) is System.Windows.Style,"The main app has no themed tooltip style.");
        Check(PrivateCaptureWindow.ShortTip("one\nline")=="one · line"&&PrivateCaptureWindow.ShortTip(new string('x',200))!.Length==80&&PrivateCaptureWindow.ShortTip("  ") is null,"Tooltip shortening is wrong.");
        Check(Math.Abs(window.OpenStudioButton.ActualHeight-window.LiveNav.ActualHeight)<1&&window.LiveNav.ActualHeight>0,"Tool buttons are not as compact as the chat navigation items.");
        Check(window.StudioLaunchStatus.Parent is null&&window.LiveNav.Parent is System.Windows.Controls.StackPanel nav&&nav.Children.OfType<System.Windows.Controls.TextBlock>().All(text=>text.Style==window.FindResource("SectionLabel")),"Status notes still sit inside the sidebar list.");
        Check(PrivateCaptureWindow.GitHubUri.Host=="github.com"&&PrivateCaptureWindow.IssuesUri.AbsolutePath.EndsWith("/issues"),"Project links are wrong.");
        foreach((string state,bool liveStarted,bool closing,string expectedText,PrivateCaptureWindow.ConnectionKind expectedKind) in new[]
        {
            ("Capturing",true,false,"Capturing",PrivateCaptureWindow.ConnectionKind.Active),
            ("WaitingForFiveM",true,false,"Waiting for FiveM",PrivateCaptureWindow.ConnectionKind.Waiting),
            ("WaitingForNui",true,false,"Waiting for chat connection",PrivateCaptureWindow.ConnectionKind.Waiting),
            ("ReconnectGrace",true,false,"Reconnecting",PrivateCaptureWindow.ConnectionKind.Waiting),
            ("Stopped",true,false,"Stopped",PrivateCaptureWindow.ConnectionKind.Idle),
            ("Capturing",false,false,"Starting",PrivateCaptureWindow.ConnectionKind.Waiting),
            ("Capturing",true,true,"Stopping",PrivateCaptureWindow.ConnectionKind.Idle)
        })
        {
            var described=PrivateCaptureWindow.DescribeConnection(state,liveStarted,closing);
            Check(described.Text==expectedText&&described.Kind==expectedKind,"Connection status wrong for "+state);
        }
        Check(window.ConnectionText.Text.Length>0&&window.ConnectionDot.Fill is System.Windows.Media.SolidColorBrush,"Connection indicator is empty.");
        Check(window.TitleBarName.Text=="AFTERLINE"&&window.MinimizeButton.IsLoaded&&window.MaximizeButton.IsLoaded&&window.CloseButton.IsLoaded,"The title bar is missing its name or buttons.");
        Check(System.Windows.Shell.WindowChrome.GetWindowChrome(window) is {CaptionHeight:PrivateCaptureWindow.TitleBarHeight}&&System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(window.CloseButton),"The window border is not the custom chrome, or its buttons are not clickable.");
        var stateBefore=window.WindowState;
        window.MaximizeButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(window.WindowState==System.Windows.WindowState.Maximized,"The maximize button did not maximize.");
        window.MaximizeButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(window.WindowState==stateBefore,"The maximize button did not restore the window.");
        var keptRows=window.LiveRows.ToArray();
        var oocRow=new ChatEntry(DateTime.Now,"(( out of character"); var icRow=new ChatEntry(DateTime.Now,"Vivienne Zanetti says: hello"); var systemRow=new ChatEntry(DateTime.Now,"Capture started",true);
        window.ReplaceLiveRowsForTest(new[]{oocRow,icRow,systemRow});
        Check(window.LiveListBox.Items.Count==3,"Live Chat should show all lines by default.");
        window.LiveOocCheck.IsChecked=false;
        Check(window.LiveListBox.Items.Count==2&&!window.LiveListBox.Items.Cast<ChatEntry>().Contains(oocRow),"Hiding OOC should hide only OOC lines.");
        window.LiveOocCheck.IsChecked=true;window.LiveIcCheck.IsChecked=false;
        Check(window.LiveListBox.Items.Count==2&&!window.LiveListBox.Items.Cast<ChatEntry>().Contains(icRow)&&window.LiveListBox.Items.Cast<ChatEntry>().Contains(systemRow),"Hiding IC should hide only IC lines and keep system lines.");
        window.LiveIcCheck.IsChecked=true;
        Check(window.LiveRows.Count==3,"Display filters must not remove rows from the live buffer.");
        window.LiveTimestampsCheck.IsChecked=false;
        Check(!icRow.Display.StartsWith("[")&&(window.ReaderTimestampsCheck is null||window.ReaderTimestampsCheck.IsChecked==false),"Timestamps off did not apply or sync.");
        window.LiveTimestampsCheck.IsChecked=true;
        Check(icRow.Display.StartsWith("["),"Timestamps on did not apply.");
        var estimatedRow=new ChatEntry(DateTime.Now,"Natalia Zanetti says: hi",false,null,null,false,true);
        Check(!estimatedRow.Display.Contains("captured"),"The main app should not show the captured label.");
        window.LiveColorsCheck.IsChecked=false;
        Check(ChatEntry.PlainText&&icRow.Foreground==oocRow.Foreground,"Colors off should draw every line in the plain color.");
        window.LiveColorsCheck.IsChecked=true;
        Check(!ChatEntry.PlainText,"Colors on should restore colors.");
        window.ReplaceLiveRowsForTest(keptRows);
        // Parse Today's Chat: reads a disposable file, asks first, shows everything, replaces the list.
        string todayFile=Path.Combine(root,"today.txt");
        File.WriteAllLines(todayFile,new[]{"[SERVER: Test]","","[10:00:00] Vivienne Zanetti says: one","[10:00:05] (( out of character","[10:00:09] Vivienne Zanetti says: three"});
        window.ReplaceLiveRowsForTest(new[]{new ChatEntry(DateTime.Now,"old live line")});
        window.TodayLogPath=()=>todayFile;
        int asks=0;window.ConfirmParse=()=>{asks++;return false;};
        window.LiveOocCheck.IsChecked=false;window.LiveTimestampsCheck.IsChecked=false;
        await window.ParseTodayAsync();
        Check(asks==1&&window.LiveRows.Count==1&&window.LiveOocCheck.IsChecked==false,"Cancel must change nothing.");
        window.ConfirmParse=()=>{asks++;return true;};
        await window.ParseTodayAsync();
        Check(window.LiveRows.Count==3&&window.LiveRows.All(row=>!row.Text.Contains("old live line")),"Parse should replace the list with today's lines.");
        Check(window.LiveOocCheck.IsChecked==true&&window.LiveTimestampsCheck.IsChecked==true&&window.LiveListBox.Items.Count==3,"Parse should switch every display option on.");
        window.TodayLogPath=()=>null;await window.ParseTodayAsync();
        Check(window.LiveRows.Count==3,"A missing log must leave the list alone.");
        var loadedRows=window.LiveRows.ToArray();
        Check(PrivateCaptureWindow.OverlapCount(loadedRows,new[]{loadedRows[1],loadedRows[2],new ChatEntry(DateTime.Now,"[10:00:20] new line")})==2,"Overlap with the end of the file should be 2.");
        Check(PrivateCaptureWindow.OverlapCount(loadedRows,new[]{new ChatEntry(DateTime.Now,"[10:00:20] new line")})==0,"No overlap should be 0.");
        // Saved view choices: written on change, read back, and a damaged file is refused safely.
        var viewProfile=window.ViewProfile!;
        window.LiveOocCheck.IsChecked=false;window.LiveColorsCheck.IsChecked=false;
        var savedView=LiveViewPreference.Load(viewProfile,out var viewWarning);
        Check(viewWarning.Length==0&&savedView is {ShowOoc:false,ShowIc:true,ShowTimestamps:true,ShowColors:false},"The view choices were not saved.");
        window.LiveOocCheck.IsChecked=true;window.LiveColorsCheck.IsChecked=true;
        Check(LiveViewPreference.Load(viewProfile,out _) is {ShowOoc:true,ShowColors:true},"The view choices were not updated.");
        string viewFile=LiveViewPreference.PathFor(viewProfile);
        File.WriteAllText(viewFile,"{ not json");
        Check(LiveViewPreference.Load(viewProfile,out viewWarning) is null&&viewWarning.Length>0,"A damaged view file must be refused.");
        File.WriteAllText(viewFile,"{\"Version\":1,\"ProfileId\":\"other\",\"ShowOoc\":false,\"ShowIc\":true,\"ShowTimestamps\":true,\"ShowColors\":true}");
        Check(LiveViewPreference.Load(viewProfile,out viewWarning) is null&&viewWarning.Length>0,"A file for another profile must be refused.");
        window.LiveIcCheck.IsChecked=false;window.LiveIcCheck.IsChecked=true;
        Check(LiveViewPreference.Load(viewProfile,out viewWarning) is {ShowIc:true}&&viewWarning.Length==0,"A save should repair a damaged file.");
        window.ReplaceLiveRowsForTest(keptRows);
        var help=window.OpenHelpWindow();
        Check(ReferenceEquals(help,window.OpenHelpWindow())&&help.Title=="Chat not connecting?","The help popup should open once and be reused.");
        var helpText=string.Join("|",FindDescendants<System.Windows.Controls.TextBlock>(help).Select(block=>new System.Windows.Documents.TextRange(block.ContentStart,block.ContentEnd).Text));
        Check(PrivateCaptureWindow.HelpSteps.Length==4&&PrivateCaptureWindow.HelpSteps.All(step=>helpText.Contains(step))&&helpText.Contains("Still stuck?")&&FindDescendants<System.Windows.Documents.Hyperlink>(help).Any(link=>link.Inlines.FirstInline is System.Windows.Documents.Run run&&run.Text=="Report an issue"),"The help popup is missing its steps or the report link.");
        Check(FindDescendants<System.Windows.Documents.Hyperlink>(help).Any(link=>link.NavigateUri==PrivateCaptureWindow.IssuesUri),"The help popup does not link to the issues page.");
        help.Close();Check(!ReferenceEquals(help,window.OpenHelpWindow()),"The help popup was not released after closing.");window.OpenHelpWindow().Close();
        Check(window.ConnectionText.ToolTip is null&&window.ConnectionText.Text.Length<=30&&!window.ConnectionText.Text.Contains(Environment.NewLine),"The status must be only a short state word.");
        string native=Path.Combine(Path.GetDirectoryName(root)!,"NativeChild");
        Check(StudioLauncher.TryOpen(native) is null,"Native Studio fixture failed to launch");
        await Wait(()=>File.Exists(Path.Combine(native,"Studio-launch-marker.txt")));
        int prior=calls;await Task.Delay(1000);Check(calls==prior,"Studio relaunched during idle");
        File.WriteAllText(Path.Combine(root,"STUDIO_RESULT.txt"),"PASS startup/20-second idle no launch; explicit UI missing/success; fixed path/no arguments/no shell; OS failure; native generated child; no idle relaunch");
        window.LocalPackagePicker=()=>null;await window.CheckLocalPackageAsync();
        window.LocalPackagePicker=()=>"synthetic.zip";window.LocalPackageLoad=(_,_,_)=>Task.FromResult(new LocalPackageInfo("0.7.1-local.synthetic.20261113.99","2026-11-13.99","Newer package"));await window.CheckLocalPackageAsync();
        string file=Path.Combine(root,"Reader.txt"),newer=Path.Combine(root,"Newer.txt");
        const string repeated="[12:00:01] Reader repeat";
        await File.WriteAllLinesAsync(file,new[]{repeated,"",repeated});await File.WriteAllLinesAsync(newer,new[]{"[12:00:02] Newer snapshot"});
        await ChatColorSidecarService.ReplaceAsync(file,new[]{new ChatColorLineRecord{Text=repeated,ColorRuns=new(){new ChatColorRun(0,repeated.Length,100,20,30)}},new ChatColorLineRecord{Text=repeated,ColorRuns=new(){new ChatColorRun(0,repeated.Length,200,20,30)}}},default);
        await window.OpenLogAsync(file);Check(window.ReaderRows.Count==3&&window.ReaderRows[1].RawLine=="","Reader lost blank/repeated rows");
        Check(window.ReaderRows[0].Entry.CapturedColorRuns[0].Red==100&&window.ReaderRows[2].Entry.CapturedColorRuns[0].Red==200,"Reader repeated colors changed");
        var old=await LeanLogReaderLoader.LoadAsync(file,default);
        var delayed=new TaskCompletionSource<LeanLogSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        window.ReaderLoad=(_,_)=>delayed.Task;var first=window.OpenLogAsync(file);
        window.ReaderLoad=LeanLogReaderLoader.LoadAsync;await window.OpenLogAsync(newer);delayed.SetResult(old);await first;
        Check(window.ReaderRows.Count==1&&window.ReaderRows[0].RawLine.Contains("Newer snapshot"),"Superseded Reader request overwrote newer view");
        await window.OpenLogAsync(Path.Combine(root,"missing.txt"));Check(window.ReaderRows.Count==1,"Failed load cleared previous view");
        string recentRoot=Path.Combine(Path.GetTempPath(),"afl-rl-"+Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(Path.Combine(recentRoot,"srv"));
            for(int i=0;i<7;i++){var f=Path.Combine(i%2==0?recentRoot:Path.Combine(recentRoot,"srv"),"log"+i+".txt");File.WriteAllText(f,"x");File.SetLastWriteTimeUtc(f,new DateTime(2026,11,1+i,0,0,0,DateTimeKind.Utc));}
            File.WriteAllText(Path.Combine(recentRoot,"notes.log"),"x");
            var recent=PrivateCaptureWindow.FindRecentLogs(recentRoot);
            Check(recent.Count==5&&recent[0].Path.EndsWith("log6.txt")&&recent[4].Path.EndsWith("log2.txt"),"Recent logs: wrong count or order");
            Check(recent.All(item=>item.Path.EndsWith(".txt")),"Recent logs: non-txt file listed");
            Check(PrivateCaptureWindow.FindRecentLogs(Path.Combine(recentRoot,"missing")).Count==0&&PrivateCaptureWindow.FindRecentLogs(null).Count==0&&PrivateCaptureWindow.FindRecentLogs("").Count==0,"Recent logs: missing folder must give an empty list");
            Directory.CreateDirectory(Path.Combine(recentRoot,"empty"));Check(PrivateCaptureWindow.FindRecentLogs(Path.Combine(recentRoot,"empty")).Count==0,"Recent logs: empty folder must give an empty list");
            using(var held=new FileStream(Path.Combine(recentRoot,"log6.txt"),FileMode.Open,FileAccess.ReadWrite,FileShare.None)){Check(PrivateCaptureWindow.FindRecentLogs(recentRoot).Count==5,"Recent logs: a file being written must still be listed");}
            var shelf0=LogShelf.Empty(window.ViewProfile!);
            for(int i=0;i<25;i++)shelf0=LogShelf.Opened(shelf0,Path.Combine(recentRoot,"s"+i+".txt"));
            Check(shelf0.Recent.Count==20&&shelf0.Recent[0].EndsWith("s24.txt")&&shelf0.Recent[19].EndsWith("s5.txt"),"Shelf: recent list must keep the newest 20");
            shelf0=LogShelf.Opened(shelf0,Path.Combine(recentRoot,"S10.TXT"));Check(shelf0.Recent.Count==20&&shelf0.Recent[0].EndsWith("S10.TXT")&&shelf0.Recent.Count(item=>item.EndsWith("s10.txt",StringComparison.OrdinalIgnoreCase))==1,"Shelf: a repeat must move to the front, not duplicate");
            Check(LogShelf.Normalize(Path.Combine(recentRoot,"a.log")) is null&&LogShelf.Normalize("")is null&&LogShelf.Normalize(new string('x',500)+".txt")is null,"Shelf: invalid paths must be refused");
            var pinned=LogShelf.SetPinned(LogShelf.Empty(window.ViewProfile!),Path.Combine(recentRoot,"log6.txt"),true);Check(pinned.Pinned.Count==1&&LogShelf.SetPinned(pinned,Path.Combine(recentRoot,"LOG6.txt"),false).Pinned.Count==0,"Shelf: pin and unpin");
            window.RecordOpened(Path.Combine(recentRoot,"log6.txt"));window.RecordOpened(Path.Combine(recentRoot,"log5.txt"));window.TogglePin(Path.Combine(recentRoot,"log6.txt"));
            var reloaded=LogShelf.Load(window.ViewProfile!,out string shelfWarning);
            Check(shelfWarning.Length==0&&reloaded.Recent.Count>=2&&reloaded.Pinned.Count==1&&reloaded.Recent[0].EndsWith("log5.txt")&&reloaded.Recent[1].EndsWith("log6.txt"),"Shelf: lists were not saved or reloaded");
            Check(window.PinnedRowCount==1,"Shelf: the panel must show one pinned log");
            window.RecentKey(System.Windows.Input.Key.Down);Check(window.RecentKeyPath.EndsWith("log6.txt"),"Recent keys: Down must highlight the first row");
            window.RecentKey(System.Windows.Input.Key.Up);Check(window.RecentKeyPath.EndsWith("log6.txt"),"Recent keys: Up on the first row must stay on it");
            window.RecentKey(System.Windows.Input.Key.P);Check(window.PinnedRowCount==0,"Recent keys: P must unpin the highlighted log");
            window.TogglePin(Path.Combine(recentRoot,"log6.txt"));Check(window.PinnedRowCount==1,"Recent keys: pin restored");
            Check(PrivateCaptureWindow.DayOverview(new[]{"[AFTERLINE CHATLOG]","[CAPTURE STARTED] - 10:00:00","[10:02:11] a says: x","no time","[23:41:05] b says: y"},2)==" | 10:02:11 to 23:41:05 | 2 bookmarks"&&PrivateCaptureWindow.DayOverview(new[]{"plain"},0)=="","Day overview: facts only");
            var sceneRows=new[]{new LogReaderLineItem(3,"[10:00:03] B says: two",new ChatEntry(DateTime.Now,"[10:00:03] B says: two")),new LogReaderLineItem(2,"[10:00:02] ((A: ooc))",new ChatEntry(DateTime.Now,"[10:00:02] ((A: ooc))")),new LogReaderLineItem(1,"[10:00:01] A says: one",new ChatEntry(DateTime.Now,"[10:00:01] A says: one"))};
            string scenePlain=PrivateCaptureWindow.FormatScene(sceneRows,false,false,true);string sceneDiscord=PrivateCaptureWindow.FormatScene(sceneRows,true,false,false);
            Check(scenePlain.StartsWith("A says: one")&&scenePlain.EndsWith("B says: two")&&scenePlain.Contains("((A: ooc))")&&sceneDiscord.StartsWith("```")&&sceneDiscord.Contains("[10:00:01] A says: one")&&!PrivateCaptureWindow.FormatScene(sceneRows,false,true,false).Contains("ooc"),"Scene export: order, timestamps, OOC and Discord block");
            var hlWords=HighlightPreference.Parse(" Anna, bob ;ANNA,, "+new string('x',60));
            Check(hlWords.Count==3&&hlWords[0]=="Anna"&&hlWords[2].Length==HighlightPreference.MaxWordLength,"Highlight: words are trimmed, deduplicated and limited");
            HighlightPreference.Apply(new[]{"a.b","Bob"});
            Check(HighlightPreference.Current!.IsMatch("hi BOB")&&HighlightPreference.Current.IsMatch("x a.b y")&&!HighlightPreference.Current.IsMatch("axb"),"Highlight: matches words as typed, ignoring case");
            HighlightPreference.Apply(Array.Empty<string>());Check(HighlightPreference.Current is null,"Highlight: no words means no pattern");
            Check(window.SetHighlightWords("Anna, Bob")&&window.HighlightWords.Count==2&&HighlightPreference.Load(window.ViewProfile!,out string hlWarn).Count==2&&hlWarn.Length==0,"Highlight: words are saved and reloaded");
            window.SetHighlightWords("");
            string searchDir=Path.Combine(root,"search-test");Directory.CreateDirectory(searchDir);
            string searchOld=Path.Combine(searchDir,"old.txt"),searchNew=Path.Combine(searchDir,"new.txt");
            File.WriteAllText(searchOld,"[10:00:01] A says: Needle one\r\n[10:00:02] B says: nothing\r\n");File.WriteAllText(searchNew,"[10:00:01] A says: first\r\n[10:00:02] B says: another NEEDLE here\r\n");
            File.SetLastWriteTime(searchOld,DateTime.Now.AddDays(-40));File.SetLastWriteTime(searchNew,DateTime.Now);
            var searchFiles=LogSearch.FindFiles(searchDir,null,null);var searchHits=new List<LogSearch.Hit>();
            bool searchCapped=LogSearch.Run(searchFiles,"needle",CancellationToken.None,batch=>searchHits.AddRange(batch),(_,_)=>{});
            Check(!searchCapped&&searchFiles.Count==2&&searchFiles[0]==searchNew&&searchHits.Count==2&&searchHits[0].Path==searchNew&&searchHits[0].Line==2&&searchHits[1].Path==searchOld&&searchHits[1].Line==1,"Search: newest file first, case-insensitive, real line numbers");
            Check(LogSearch.FindFiles(searchDir,DateTime.Today.AddDays(-7),null).Count==1&&LogSearch.FindFiles(searchDir,null,DateTime.Today.AddDays(-30)).Count==1&&LogSearch.FindFiles(Path.Combine(searchDir,"missing"),null,null).Count==0,"Search: date range and missing folder");
            using(var searchStop=new CancellationTokenSource()){searchStop.Cancel();var stopped=new List<LogSearch.Hit>();LogSearch.Run(searchFiles,"needle",searchStop.Token,batch=>stopped.AddRange(batch),(_,_)=>{});Check(stopped.Count==0,"Search: a cancelled search must read nothing");}
            File.WriteAllText(searchNew,string.Join("\r\n",Enumerable.Range(1,LogSearch.MaxResults+50).Select(i=>"needle "+i)));
            var cappedHits=new List<LogSearch.Hit>();Check(LogSearch.Run(new List<string>{searchNew},"needle",CancellationToken.None,batch=>cappedHits.AddRange(batch),(_,_)=>{})&&cappedHits.Count==LogSearch.MaxResults,"Search: stops at the result limit");
            window.SearchWarning=()=>false;Check(!window.ConfirmSearchForTest(),"Search: Cancel on the warning must not start a search");
            string firstApp=Path.Combine(root,"fr-app"),noTemp=Path.Combine(root,"fr-no-temp"),noDownloads=Path.Combine(root,"fr-no-downloads"),foreignApp=Path.Combine(root,"fr-foreign");Directory.CreateDirectory(firstApp);Directory.CreateDirectory(Path.Combine(foreignApp,"Data"));File.WriteAllText(Path.Combine(foreignApp,"Data","x.txt"),"x");
            Check(FirstRunChecks.ProgramFolderProblem(firstApp,0,noTemp,noDownloads)==""&&FirstRunChecks.ProgramFolderProblem("",0,noTemp,noDownloads).Length>0&&FirstRunChecks.ProgramFolderProblem(@"\\server\share\x",0,noTemp,noDownloads).Contains("network")&&FirstRunChecks.ProgramFolderProblem(Path.Combine(noTemp,"a"),0,noTemp,noDownloads).Contains("temporary")&&FirstRunChecks.ProgramFolderProblem(Path.Combine(noDownloads,"a"),0,noTemp,noDownloads).Contains("Downloads")&&FirstRunChecks.ProgramFolderProblem(Path.Combine(root,"OneDrive","App"),0,noTemp,noDownloads).Contains("cloud")&&FirstRunChecks.ProgramFolderProblem(Path.Combine(root,new string('x',160)),0,noTemp,noDownloads).Contains("too long")&&FirstRunChecks.ProgramFolderProblem(foreignApp,0,noTemp,noDownloads).Contains("not Afterline's own")&&FirstRunChecks.ProgramFolderProblem(firstApp,long.MaxValue,noTemp,noDownloads).Contains("1 GB"),"First run: unsuitable program folders are refused with a reason");
            Check(!Directory.Exists(Path.Combine(firstApp,"Data"))&&Directory.GetFileSystemEntries(firstApp).Length==0&&FirstRunChecks.IsCloudSynced(@"C:\Users\x\OneDrive\Documents")&&!FirstRunChecks.IsCloudSynced(@"C:\Users\x\Documents"),"First run: checks leave nothing behind and cloud folders are detected");
            // The repair window builds for each kind of problem and does nothing until a button is used
            foreach(var problem in new[]{new ProfileProblemException(ProfileProblemKind.Missing,@"X:\gone",false,"m"),new ProfileProblemException(ProfileProblemKind.Damaged,@"X:bad",true,"m"),new ProfileProblemException(ProfileProblemKind.Damaged,"",false,"m",false)})
            {
                var repairWindow=new RepairWindow(problem,Path.Combine(root,"fr-locator.json"),firstApp);
                Check(repairWindow.Result is null&&RepairWindow.Describe(problem).Length>0&&!Directory.Exists(Path.Combine(firstApp,"Data")),"Repair window: builds and creates nothing");
            }
            var setupWindow=new FirstRunWindow(firstApp);setupWindow.OverrideProblemForTest("");setupWindow.Go(2);setupWindow.CaptureAuto=false;setupWindow.Screenshots=true;setupWindow.Go(3);
            Check(setupWindow.Step==3&&setupWindow.Result is null&&!Directory.Exists(Path.Combine(firstApp,"Data")),"First run: reaching the summary writes nothing");
            setupWindow.OverrideProblemForTest("a bad place");setupWindow.Go(1);setupWindow.Go(3);Check(setupWindow.Step==1,"First run: an unsuitable folder keeps the user on the location screen");
            setupWindow.OverrideProblemForTest("");setupWindow.Go(3);setupWindow.Next();
            Check(setupWindow.Result is {} firstChoices&&!firstChoices.CaptureAuto&&firstChoices.ScreenshotsOn&&firstChoices.ScreenshotFolder==Path.Combine(firstApp,"Screen Capture")&&!Directory.Exists(Path.Combine(firstApp,"Data")),"First run: Start Afterline returns the choices and still creates nothing");
            string shotBefore=window.ScreenshotFolderPath;
            window.ApplyFirstRunChoices(new FirstRunChoices(Path.Combine(root,"fr-shots"),false,false,false,false));
            Check(!window.CaptureAutoSaved,"First run: choices are applied through the settings");
            Check(window.ScreenshotFolderPath.EndsWith("fr-shots"),"First run: the screenshot folder choice is applied");
            window.ApplyFirstRunChoices(new FirstRunChoices(shotBefore,false,false,true,false));
            Check(window.ScreenshotFolderPath==shotBefore,"First run: the screenshot folder can be restored");File.Delete(ScreenshotFolderPreference.PathFor(window.ViewProfile!));
            string diag=window.BuildDiagnosticsText();Check(diag.Contains("Version:")&&diag.Contains("Capture:")&&diag.Contains("Recent errors:")&&!diag.Contains(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),StringComparison.OrdinalIgnoreCase),"Diagnostics: expected fields, no profile path");
            var parsed=PrivateCaptureWindow.ParseLogName(@"C:\Logs\Roleplay English\Chatlog [Manual Roleplay English 2026-11-29 14-05-33 ab12cd34ef.txt");
            Check(parsed.Server=="EN"&&parsed.Kind=="Manual"&&parsed.Start=="2026-11-29 14:05"&&parsed.Hash=="ab12cd34","Log name: parsed wrongly "+parsed);
            Check(PrivateCaptureWindow.ParseLogName(@"C:\Logs\Other\notes.txt").Short=="notes","Log name: unusual names must fall back to the file name");
            File.WriteAllText(LogShelf.PathFor(window.ViewProfile!),"{ not json");
            var broken=LogShelf.Load(window.ViewProfile!,out string brokenWarning);Check(brokenWarning.Length>0&&broken.Recent.Count==0&&File.ReadAllText(LogShelf.PathFor(window.ViewProfile!))=="{ not json","Shelf: a damaged file must give an empty list, a warning and stay untouched");
            File.Delete(LogShelf.PathFor(window.ViewProfile!));
            var bpro=window.ViewProfile!;var bpath=Path.Combine(recentRoot,"log6.txt");var now=new DateTime(2026,11,29,12,0,0,DateTimeKind.Utc);
            var book=LogBookmarks.Toggle(LogBookmarks.Empty(bpro),bpath,5,"  [12:00] John Doe says: hello there  ",now);
            book=LogBookmarks.Toggle(book,bpath,2,"first",now);
            var marks=LogBookmarks.For(book,bpath);Check(marks.Count==2&&marks[0].Line==2&&marks[1].Snippet=="[12:00] John Doe says: hello there","Bookmarks: toggle on or sort order");
            Check(LogBookmarks.Toggle(book,Path.Combine(recentRoot,"a.log"),1,"x",now)==book&&LogBookmarks.Toggle(book,bpath,0,"x",now)==book,"Bookmarks: invalid request must change nothing");
            Check(LogBookmarks.For(LogBookmarks.Toggle(LogBookmarks.Toggle(book,bpath,5,null,now),bpath,2,null,now),bpath).Count==0&&LogBookmarks.Toggle(LogBookmarks.Toggle(book,bpath,5,null,now),bpath,2,null,now).Logs.Count==0,"Bookmarks: toggle off must remove, and an empty log must disappear");
            var m5=marks[1];
            var original=new List<string>();for(int i=1;i<=10;i++)original.Add(i==5?"[12:00] John Doe says: hello there":"line "+i);
            Check(LogBookmarks.Resolve(original,m5) is {Line:5,State:LogBookmarks.State.Exact},"Bookmarks: exact line");
            var shifted=new List<string>{"new a","new b","new c"};shifted.AddRange(original);Check(LogBookmarks.Resolve(shifted,m5) is {Line:8,State:LogBookmarks.State.Moved},"Bookmarks: lines inserted above must move the bookmark");
            var edited=new List<string>(original){[4]="[12:00] John Doe says: changed"};Check(LogBookmarks.Resolve(edited,m5).State==LogBookmarks.State.Lost,"Bookmarks: an edited line must be reported lost");
            var deleted=new List<string>(original);deleted.RemoveAt(4);Check(LogBookmarks.Resolve(deleted,m5).State==LogBookmarks.State.Lost,"Bookmarks: a deleted line must be reported lost");
            var twice=Enumerable.Range(1,60).Select(i=>"x"+i).ToList();twice[4]="dup";twice[49]="dup";Check(LogBookmarks.Resolve(twice,new LogBookmarks.Bookmark("a",40,"dup","","")) is {Line:50,State:LogBookmarks.State.Moved},"Bookmarks: the nearest equal line must win");
            var far=Enumerable.Range(1,400).Select(i=>"y"+i).ToList();far[289]="faraway";Check(LogBookmarks.Resolve(far,new LogBookmarks.Bookmark("a",1,"faraway","","")) is {Line:290,State:LogBookmarks.State.Moved},"Bookmarks: a match beyond 200 lines must still be found");
            var blank=new List<string>{"a","","b"};Check(LogBookmarks.Resolve(blank,new LogBookmarks.Bookmark("a",2,"","","")).State==LogBookmarks.State.Exact&&LogBookmarks.Resolve(blank,new LogBookmarks.Bookmark("a",3,"","","")).State==LogBookmarks.State.Lost,"Bookmarks: a blank line only counts at its own line");
            Check(LogBookmarks.Resolve(new List<string>(),m5).State==LogBookmarks.State.Lost,"Bookmarks: an empty log must report lost");
            var noted=LogBookmarks.SetNote(book,bpath,m5.Id,"  "+new string('n',600)+"  ");Check(LogBookmarks.For(noted,bpath)[1].Note.Length==500,"Bookmarks: note must be trimmed and cut to 500");
            Check(LogBookmarks.For(LogBookmarks.Move(noted,bpath,m5.Id,9),bpath)[1].Line==9&&LogBookmarks.For(LogBookmarks.Remove(noted,bpath,m5.Id),bpath).Count==1,"Bookmarks: move and remove");
            string other=Path.Combine(recentRoot,"log5.txt");var relinked=LogBookmarks.Relink(book,bpath,other);Check(LogBookmarks.For(relinked,other).Count==2&&LogBookmarks.For(relinked,bpath).Count==0,"Bookmarks: relink must carry the bookmarks");
            Check(LogBookmarks.Relink(LogBookmarks.Toggle(book,other,1,"z",now),bpath,other).Logs.Count==2,"Bookmarks: relink onto a log that already has bookmarks must be refused");
            LogBookmarks.Save(bpro,noted);var reBook=LogBookmarks.Load(bpro,out string bookWarning);Check(bookWarning.Length==0&&LogBookmarks.For(reBook,bpath).Count==2&&LogBookmarks.For(reBook,bpath)[1].Note.Length==500,"Bookmarks: save and reload");
            File.WriteAllText(LogBookmarks.PathFor(bpro),"{ nope");var badBook=LogBookmarks.Load(bpro,out string badWarning);Check(badWarning.Length>0&&badBook.Logs.Count==0&&File.ReadAllText(LogBookmarks.PathFor(bpro))=="{ nope","Bookmarks: a damaged file must give an empty book, a warning and stay untouched");
            File.Delete(LogBookmarks.PathFor(bpro));
            var dirty=new LogBookmarks.Book(1,bpro.Id,new List<LogBookmarks.LogEntry>{new(bpath,new List<LogBookmarks.Bookmark>{new("a",3,"ok","",""),new("a",4,"same id","",""),new("b",0,"zero","","")}),new(Path.Combine(recentRoot,"x.log"),new List<LogBookmarks.Bookmark>{new("c",1,"bad path","","")})});
            var cleaned=LogBookmarks.Clean(dirty);Check(cleaned.Logs.Count==1&&cleaned.Logs[0].Bookmarks.Count==1,"Bookmarks: cleaning must drop repeated ids, line 0 and non-txt paths");
            string bmFile=Path.Combine(recentRoot,"bm.txt");File.WriteAllLines(bmFile,new[]{"alpha","beta","gamma","delta"});
            await window.OpenLogAsync(bmFile);
            window.SelectReaderLines();window.ToggleBookmarkOnSelection();Check(window.BookmarkHintText.Contains("Select"),"Bookmarks tab: nothing selected must say so");
            window.SelectReaderLines(2,4);window.ToggleBookmarkOnSelection();
            Check(window.BookmarkHintText.Contains("2 bookmark(s) added")&&LogBookmarks.For(window.BookView!,bmFile).Select(m=>m.Line).SequenceEqual(new[]{2,4}),"Bookmarks tab: selected lines must be bookmarked by real line number");
            window.ShowBookmarks();Check(window.BookmarkRowCount==2,"Bookmarks tab: must list the two bookmarks");
            {var firstLog=window.BookView!.Logs[0];window.RemoveBookmark(firstLog.Path,firstLog.Bookmarks[0].Id);Check(window.BookmarkRowCount==1&&window.UndoVisible,"Bookmarks tab: Remove must show Undo");window.UndoRemoveBookmark();Check(window.BookmarkRowCount==2&&!window.UndoVisible,"Bookmarks tab: Undo must restore the bookmark");}
            window.SetBookmarkFilter("zzz-no-such-text");Check(window.BookmarkRowCount==0,"Bookmarks tab: a search without hits must show no rows");window.SetBookmarkFilter("");Check(window.BookmarkRowCount==2,"Bookmarks tab: clearing the search must show all rows");
            window.SetBookmarkLostOnly(true);Check(window.BookmarkRowCount==0,"Bookmarks tab: Lost only must hide marks that were not lost");window.SetBookmarkLostOnly(false);
            for(int sortMode=0;sortMode<4;sortMode++){window.SetBookmarkSort(sortMode);Check(window.BookmarkRowCount==2,"Bookmarks tab: sorting must keep every row");}window.SetBookmarkSort(0);
            {var l=window.BookView!.Logs[0];var m=l.Bookmarks[0];string oldNote=m.Note;window.BeginInlineNote(l.Path,m.Id);window.CommitInlineNote("inline note");Check(LogBookmarks.For(window.BookView!,l.Path).First(x=>x.Id==m.Id).Note=="inline note","Bookmarks tab: inline note must be saved");window.BeginInlineNote(l.Path,m.Id);window.CommitInlineNote(null);Check(LogBookmarks.For(window.BookView!,l.Path).First(x=>x.Id==m.Id).Note=="inline note","Bookmarks tab: Esc must keep the old note");window.BeginInlineNote(l.Path,m.Id);window.CommitInlineNote(oldNote);}
            window.SelectReaderLines(2,3);window.ToggleBookmarkOnSelection();Check(LogBookmarks.For(window.BookView!,bmFile).Select(m=>m.Line).SequenceEqual(new[]{2,3,4}),"Bookmarks tab: a mixed selection must add only the missing line");
            window.SelectReaderLines(2,3,4);window.ToggleBookmarkOnSelection();Check(window.BookView!.Logs.Count==0&&window.BookmarkRowCount==0,"Bookmarks tab: all selected bookmarked must remove them");
            window.SelectReaderLines(3);window.ToggleBookmarkOnSelection();string gammaId=LogBookmarks.For(window.BookView!,bmFile)[0].Id;
            File.WriteAllLines(bmFile,new[]{"new top","alpha","beta","gamma","delta"});await window.JumpToBookmarkAsync(bmFile,gammaId);
            Check(window.SelectedReaderLine==4&&LogBookmarks.For(window.BookView!,bmFile)[0].Line==4,"Bookmarks tab: jump must follow a moved line and remember it");
            File.WriteAllLines(bmFile,new[]{"new top","alpha","beta","changed","delta"});await window.JumpToBookmarkAsync(bmFile,gammaId);
            Check(window.ReaderStatusText.Contains("not found")&&LogBookmarks.For(window.BookView!,bmFile).Count==1,"Bookmarks tab: a lost line must be reported and kept");
            window.NotePrompt=_=>"my note";window.SelectReaderLines(2);window.AddNoteToSelectedLine();
            Check(LogBookmarks.For(window.BookView!,bmFile).Any(m=>m.Line==2&&m.Note=="my note"),"Bookmark notes: Add note must bookmark the line and keep the text");
            string noteId=LogBookmarks.For(window.BookView!,bmFile).First(m=>m.Line==2).Id;window.NotePrompt=_=>null;window.EditBookmarkNote(bmFile,noteId);
            Check(LogBookmarks.For(window.BookView!,bmFile).First(m=>m.Line==2).Note=="my note","Bookmark notes: cancel must keep the note");
            window.NotePrompt=old=>old+" more";window.EditBookmarkNote(bmFile,noteId);Check(LogBookmarks.For(window.BookView!,bmFile).First(m=>m.Line==2).Note=="my note more","Bookmark notes: edit must start from the current note");
            window.SelectReaderLines(2,3);window.AddNoteToSelectedLine();Check(window.BookmarkHintText.Contains("single line"),"Bookmark notes: two lines selected must ask for one");
            Check(window.ReaderMenuItemCount==6,"Log Reader right-click menu must have its six entries");
            string navFile=Path.Combine(recentRoot,"nav.txt");File.WriteAllLines(navFile,new[]{"apple one","banana","apple two","cherry","apple three"});
            await window.OpenLogAsync(navFile);
            Check(!window.StepMatch(true)&&window.BookmarkHintText.Contains("Find first"),"Reader navigation: F3 without Find text must say so");
            window.ShowFindBar();window.FindBox!.Text="apple";
            var steps=new List<int>();for(int i=0;i<4;i++){window.StepMatch(true);steps.Add(window.SelectedReaderLine);}
            Check(steps.SequenceEqual(new[]{1,3,5,1}),"Reader navigation: F3 must step through the matches and wrap");
            window.StepMatch(false);Check(window.SelectedReaderLine==5&&window.BookmarkHintText=="Match 3 of 3","Reader navigation: Shift+F3 must step back and wrap");
            window.FindBox.Text="zzz";Check(!window.StepMatch(true)&&window.BookmarkHintText.Contains("No matches"),"Reader navigation: no match must say so");
            window.FindBox.Text="apple";Check(!window.GoToLine(2)&&window.BookmarkHintText.Contains("hidden"),"Reader navigation: a line hidden by Find must be reported");
            Check(!window.GoToLine(99)&&window.BookmarkHintText.Contains("not in this log (1 to 5)"),"Reader navigation: a missing line must be reported");
            window.LinePrompt=max=>max==5?3:null;window.AskGoToLine();Check(window.SelectedReaderLine==3,"Reader navigation: Ctrl+G must select the chosen line");
            window.LinePrompt=_=>null;window.AskGoToLine();Check(window.SelectedReaderLine==3,"Reader navigation: cancelling must keep the selection");
            window.FindBox.Text="";window.HideFindBar();Check(window.GoToLine(2)&&window.SelectedReaderLine==2,"Reader navigation: go to line without a filter");
            string exportRoot=Path.Combine(Path.GetTempPath(),"afl-ex-"+Guid.NewGuid().ToString("N")[..8]);Directory.CreateDirectory(exportRoot);
            try
            {
                string md=Path.Combine(exportRoot,"out.md"),txt=Path.Combine(exportRoot,"out.txt");
                window.ExportPicker=_=>md;window.ExportBookmarks(null);string mdText=File.ReadAllText(md);
                Check(mdText.StartsWith("# Afterline bookmarks")&&mdText.Contains("bm.txt")&&mdText.Contains("Note: my note more")&&!File.Exists(md+".tmp"),"Export: Markdown file missing parts");
                window.ExportPicker=_=>txt;window.ExportBookmarks(bmFile);string txtText=File.ReadAllText(txt);
                Check(txtText.Contains("Line 2: alpha")&&txtText.Contains("    Note: my note more")&&txtText.StartsWith("Afterline bookmarks"),"Export: text file missing parts");
                string before=File.ReadAllText(bmFile);
                window.ExportPicker=_=>bmFile;window.ExportBookmarks(null);Check(window.ExportMessage.Contains("outside the Logs folder")&&File.ReadAllText(bmFile)==before,"Export: must never overwrite a log");
                window.ExportPicker=_=>Path.Combine(window.ViewProfile!.ArchiveRoot,"export.txt");window.ExportBookmarks(null);Check(window.ExportMessage.Contains("outside the Logs folder")&&!File.Exists(Path.Combine(window.ViewProfile!.ArchiveRoot,"export.txt")),"Export: must refuse the Logs folder");
                window.ExportPicker=_=>Path.Combine(exportRoot,"out.docx");window.ExportBookmarks(null);Check(window.ExportMessage.Contains(".txt or .md")&&!File.Exists(Path.Combine(exportRoot,"out.docx")),"Export: wrong extension must be refused");
                window.ExportPicker=_=>null;window.ExportBookmarks(null);Check(Directory.GetFiles(exportRoot).Length==2,"Export: cancel must write nothing");
                Check(BookmarkExport.Escape("a*b_[c]")==@"a\*b\_\[c\]"&&BookmarkExport.Build(LogBookmarks.Empty(window.ViewProfile!),null,false,DateTime.UtcNow).Length==0,"Export: escaping or empty book");
            }
            finally{try{Directory.Delete(exportRoot,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
            File.Delete(LogBookmarks.PathFor(window.ViewProfile!));
            await window.OpenLogAsync(newer);
            await window.RefreshRecentLogsAsync();
            Check(window.RecentLogRowCount<=10&&(window.RecentLogRowCount>0||window.RecentLogNote.Length>0),"Recent logs panel shows neither rows nor a note");
        }
        finally{try{Directory.Delete(recentRoot,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
        window.UpdateLayout();
        var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);bitmap.Render(window);var png=new System.Windows.Media.Imaging.PngBitmapEncoder();png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));using(var output=File.Create(Path.Combine(root,"PrivateShell.png")))png.Save(output);
        window.ShowLivePage();window.UpdateLayout();
        var liveBitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);liveBitmap.Render(window);var livePng=new System.Windows.Media.Imaging.PngBitmapEncoder();livePng.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(liveBitmap));using(var liveStream=File.Create(Path.Combine(root,"PrivateShellLive.png")))livePng.Save(liveStream);
        string settingsBefore=System.Text.Json.JsonSerializer.Serialize(session.Settings);
        window.ShowSettingsPage();window.UpdateLayout();
        Check(window.SettingsTabCount==6&&window.SettingsVisibleTabs==1,"Settings should have six tabs with one open.");
        Check(window.SettingsInactiveControls.Count==0,"No setting should still be marked inactive.");
        // Recheck connection: available while capture runs, one at a time, reports in the notice, and capture keeps running.
        Check(window.RecheckButton is not null&&window.CanRecheck,"Recheck should be available while capture runs.");
        int rowsBeforeRecheck=window.LiveRows.Count;
        var recheck=window.RecheckConnectionAsync();var secondRecheck=window.RecheckConnectionAsync();await recheck;await secondRecheck;
        Check(window.Started&&window.CanRecheck&&(window.NoticeText.StartsWith("Up to date")||window.NoticeText.Contains("new message")||window.NoticeText.StartsWith("Check failed"))&&window.SettingMessage("recheck")==window.NoticeText,"Recheck should report its result and leave capture running: "+window.NoticeText);
        Check(window.LiveRows.Count>=rowsBeforeRecheck,"Recheck must not remove live rows.");
        // Capture automatically: the switch only saves the file for the next launch; this run keeps capturing and shows no Start button.
        Check(window.SettingsCaptureAutoCheck is not null&&window.CaptureAutoAtLaunch&&window.CaptureAutoSaved&&window.Started&&window.StartCaptureButton is {Visibility:System.Windows.Visibility.Collapsed},"Capture should start by itself by default with no Start button.");
        window.ConfirmUnsaved=()=>PrivateCaptureWindow.UnsavedChoice.Cancel;
        window.SettingsCaptureAutoCheck!.IsChecked=false;
        Check(window.HasDraft&&window.CaptureAutoSaved&&window.FooterVisible&&CaptureAutoPreference.Load(window.ViewProfile!,out _) is not {Enabled:false},"Capture automatically must be staged, not saved, until Save.");
        Check(window.SaveDraft()&&window.RestartNeeded&&window.FooterVisible&&!window.HasDraft,"Saving the draft should save the setting and ask for a restart.");
        Check(!window.CaptureAutoSaved&&window.CaptureAutoAtLaunch&&window.Started&&window.StartCaptureButton!.Visibility==System.Windows.Visibility.Collapsed&&CaptureAutoPreference.Load(window.ViewProfile!,out string captureAutoWarning) is {Enabled:false}&&captureAutoWarning.Length==0,"Turning the switch off must only save it and leave the running capture alone.");
        window.ClickStartCapture();Check(window.Started,"A Start click while capture is running must do nothing.");
        window.SettingsCaptureAutoCheck.IsChecked=true;window.SaveDraft();
        Check(window.CaptureAutoSaved&&CaptureAutoPreference.Load(window.ViewProfile!,out captureAutoWarning) is {Enabled:true},"The switch should save on again.");
        // Maximum live messages: display only; lowering trims the list at once and the choice is saved.
        Check(window.SettingsLiveLimitBox is not null&&window.LiveLimit==2000&&LiveLimitPreference.Allowed.SequenceEqual(new[]{500,1000,2000,5000}),"Live limit should start at 2000 with four choices.");
        window.ReplaceLiveRowsForTest(Enumerable.Range(0,1200).Select(i=>new ChatEntry(DateTime.Now,"line "+i)));
        window.SettingsLiveLimitBox!.SelectedItem=1000;
        Check(window.LiveLimit==1000&&window.LiveRows.Count==1000&&window.LiveRows[^1].Display.EndsWith("line 1199")&&window.LiveRows[0].Display.EndsWith("line 200"),"Lowering the limit should drop only the oldest lines.");
        Check(LiveLimitPreference.Load(window.ViewProfile!,out string limitWarning) is {Value:1000}&&limitWarning.Length==0,"The live limit should be saved.");
        window.SettingsLiveLimitBox.SelectedItem=5000;
        Check(window.LiveRows.Count==1000&&window.LiveLimit==5000&&window.SettingMessage("liveLimit").Contains("may lag"),"Raising the limit should not bring lines back and should warn beside the setting.");
        window.SettingsLiveLimitBox.SelectedItem=2000;
        Check(window.LiveLimit==2000&&window.SettingMessage("liveLimit").Length==0,"The lag warning should go away at the recommended number.");
        // Screenshots: a fake registrar and a fake capture stand in for the real hotkey and the real game window.
        var fakeHotkey=new FakeHotkeyRegistrar();window.HotkeyRegistrar=fakeHotkey;
        Check(window.SettingsScreenshotEnabledCheck is not null&&window.SettingsScreenshotFormatBox is not null&&!window.ScreenshotsEnabled&&!window.ScreenshotHotkeyRegistered,"Screenshots should start off with no hotkey taken.");
        window.SettingsScreenshotEnabledCheck!.IsChecked=true;
        Check(window.ScreenshotsEnabled&&window.ScreenshotHotkeyRegistered&&fakeHotkey.Registered&&fakeHotkey.LastModifiers==0x6&&fakeHotkey.LastKey==0x50,"Turning screenshots on should register Ctrl+Shift+P.");
        Check(!window.TrySetScreenshotHotkey("F12",out string? hotkeyProblem)&&hotkeyProblem!.Contains("F1-F12")&&!window.TrySetScreenshotHotkey("Ctrl+Shift+F12",out hotkeyProblem)&&!window.TrySetScreenshotHotkey("Ctrl+T",out hotkeyProblem)&&!window.TrySetScreenshotHotkey("Alt+F4",out hotkeyProblem)&&!window.TrySetScreenshotHotkey("Ctrl+F",out hotkeyProblem)&&hotkeyProblem!.Contains("Find"),"A hotkey without a modifier, or one used by a shortcut, must be refused.");
        Check(PrivateCaptureWindow.TryParseHotkey("NumPad1",out uint plainMods,out uint plainKey)&&plainMods==0&&plainKey==0x61&&!PrivateCaptureWindow.TryParseHotkey("Shift+T",out _,out _)&&!PrivateCaptureWindow.TryParseHotkey("Ctrl+F5",out _,out _)&&!PrivateCaptureWindow.TryParseHotkey("T",out _,out _)&&!PrivateCaptureWindow.TryParseHotkey("F5",out _,out _)&&!PrivateCaptureWindow.TryParseHotkey("W",out _,out _)&&PrivateCaptureWindow.TryParseHotkey("Ctrl+W",out _,out _)&&PrivateCaptureWindow.TryParseHotkey("D5",out _,out _)&&PrivateCaptureWindow.HotkeyRuleProblem("Ctrl+T")!.Contains("T and F1-F12")&&PrivateCaptureWindow.HotkeyRuleProblem("W")!.Contains("Letters"),"A bare key must be allowed except F1-F12, T and letters.");
        Check(window.TrySetScreenshotHotkey("Ctrl+Alt+K",out _)&&fakeHotkey.Registered&&fakeHotkey.LastModifiers==0x3&&fakeHotkey.LastKey==0x4B&&window.ScreenshotHotkeyText=="Ctrl+Alt+K","Changing the hotkey should register the new one.");
        fakeHotkey.Fail=true;
        Check(!window.TrySetScreenshotHotkey("Ctrl+Shift+J",out _)&&window.ScreenshotHotkeyText=="Ctrl+Alt+K","A hotkey another program holds must be refused and the old one kept.");
        fakeHotkey.Fail=false;
        string shotFolder="",shotFormat="";
        window.ScreenshotCapture=(folder,format)=>{shotFolder=folder;shotFormat=format;return new GameWindowCaptureService.CaptureResult(@"C:\Shots\shot.png",1920,1080,"FiveM");};
        window.OnScreenshotHotkey();await Task.Delay(400);
        Check(shotFolder==session.Settings.ScreenshotFolder&&shotFormat=="PNG"&&window.NoticeText.Contains("shot.png"),"The hotkey should save to the screenshot folder and say so.");
        window.SettingsScreenshotFormatBox!.SelectedItem="JPEG";
        Check(window.ScreenshotFormatText=="JPEG","The format should change.");
        window.ScreenshotCapture=(folder,format)=>{shotFormat=format;throw new InvalidOperationException("Start FiveM first.");};
        window.OnScreenshotHotkey();await Task.Delay(400);
        Check(shotFormat=="JPEG"&&window.NoticeText.Contains("not saved"),"A failed screenshot should say it was not saved.");
        Check(ScreenshotPreference.Load(window.ViewProfile!,out string shotWarning) is {Enabled:true,Hotkey:"Ctrl+Alt+K",Format:"JPEG"}&&shotWarning.Length==0,"The screenshot settings should be saved.");
        window.SettingsScreenshotEnabledCheck.IsChecked=false;
        Check(!window.ScreenshotsEnabled&&!fakeHotkey.Registered&&!window.ScreenshotHotkeyRegistered,"Turning screenshots off should release the hotkey.");
        bool shotRanWhileOff=false;window.ScreenshotCapture=(folder,format)=>{shotRanWhileOff=true;return new GameWindowCaptureService.CaptureResult(@"C:\Shots\off.png",1,1,"FiveM");};
        window.OnScreenshotHotkey();await Task.Delay(300);
        Check(!shotRanWhileOff,"With screenshots off the hotkey does nothing.");
        window.TrySetScreenshotHotkey(ScreenshotPreference.DefaultHotkey,out _);window.SettingsScreenshotFormatBox.SelectedItem="PNG";
        Check(ScreenshotPreference.Load(window.ViewProfile!,out shotWarning) is {Enabled:false,Hotkey:"Ctrl+Shift+P",Format:"PNG"},"The defaults should be restorable.");
        Check(!WindowPlacement.Active||WindowPlacement.SecondMonitor is null||window.Left<0,"A test window should open on the second monitor, not the main one: left="+window.Left);
        // Startup and tray: a fake registry and a fake tray icon stand in for the real ones.
        var fakeRegistry=new FakeStartupRegistry();window.StartupRegistry=fakeRegistry;window.StartupExePath=@"C:\Test Folder\Afterline.exe";
        Check(window.SettingsStartWithWindowsCheck is not null&&window.SettingsStartMinimizedCheck is not null&&window.SettingsMinimizeToTrayCheck is not null,"The three startup switches should be on the Settings page.");
        window.SettingsStartWithWindowsCheck!.IsChecked=true;
        Check(fakeRegistry.Value=="\"C:\\Test Folder\\Afterline.exe\"","Start with Windows should write one quoted path.");
        window.SettingsStartWithWindowsCheck.IsChecked=false;
        Check(fakeRegistry.Value is null,"Turning Start with Windows off should remove the entry.");
        fakeRegistry.Fail=true;window.SettingsStartWithWindowsCheck.IsChecked=true;
        Check(window.SettingsStartWithWindowsCheck.IsChecked==false&&fakeRegistry.Value is null,"A registry failure should put the box back and write nothing.");
        fakeRegistry.Fail=false;fakeRegistry.Set("\"D:\\Old Place\\Afterline.exe\"");window.StartupFileExists=_=>false;
        Check(window.RepointStartupEntry()&&fakeRegistry.Value=="\"C:\\Test Folder\\Afterline.exe\"","A startup entry for a moved copy should be repointed.");
        fakeRegistry.Set("\"D:\\Other\\Afterline.exe\"");window.StartupFileExists=_=>true;
        Check(!window.RepointStartupEntry()&&fakeRegistry.Value=="\"D:\\Other\\Afterline.exe\"","A startup entry for a copy that still exists must stay.");
        fakeRegistry.Remove();Check(!window.RepointStartupEntry()&&fakeRegistry.Value is null,"No entry means nothing to repoint.");
        window.StartupFileExists=System.IO.File.Exists;
        fakeRegistry.Fail=false;
        window.SettingsStartMinimizedCheck!.IsChecked=true;window.SettingsMinimizeToTrayCheck!.IsChecked=true;window.SaveDraft();
        Check(StartupPreference.Load(window.ViewProfile!,out string startupWarning) is {StartMinimized:true,MinimizeToTray:true}&&startupWarning.Length==0,"Start minimized and Minimize to tray should be saved.");
        var fakeTray=new FakeTrayIcon();window.TrayFactory=()=>fakeTray;
        window.WindowState=System.Windows.WindowState.Minimized;
        Check(fakeTray.Shown&&!window.IsVisible,"Minimizing with Minimize to tray on should hide the window and show the tray icon.");
        bool trayExit=false;window.TrayExit=()=>trayExit=true;fakeTray.RaiseExit();
        Check(trayExit,"The tray Exit item should ask the window to close.");
        fakeTray.RaiseOpen();
        Check(window.IsVisible&&window.WindowState==System.Windows.WindowState.Normal&&!fakeTray.Shown,"Open from the tray should bring the window back and hide the icon.");
        window.ApplyStartMinimized();
        Check(!window.IsVisible&&fakeTray.Shown,"Start minimized with the tray on should start hidden in the tray.");
        fakeTray.RaiseOpen();
        window.Close();
        Check(!window.IsVisible&&fakeTray.Shown&&window.Started,"With Minimize to tray on, closing should send the window to the tray and keep capture running.");
        fakeTray.RaiseOpen();
        Check(window.IsVisible&&window.Started&&!fakeTray.Shown,"Opening from the tray after a close should bring the window back.");
        window.SettingsMinimizeToTrayCheck.IsChecked=false;
        window.WindowState=System.Windows.WindowState.Minimized;
        Check(window.IsVisible,"Without Minimize to tray the window must stay on the taskbar when minimized.");
        window.WindowState=System.Windows.WindowState.Normal;
        window.SettingsStartMinimizedCheck.IsChecked=false;window.SaveDraft();
        Check(StartupPreference.Load(window.ViewProfile!,out startupWarning) is {StartMinimized:false,MinimizeToTray:false},"Turning both off should be saved.");
        // Auto-scroll by default: saved for the next start, and the current state is left alone.
        bool autoNow=window.AutoScrolling;
        // Screenshot folder: chosen with a picker, saved, used by the hotkey; no path text on the page.
        string defaultShotFolder=window.ScreenshotFolderPath,customShots=Path.Combine(root,"CustomShots");
        window.FolderPicker=_=>null;window.ChooseScreenshotFolder();
        Check(window.ScreenshotFolderPath==defaultShotFolder&&!File.Exists(ScreenshotFolderPreference.PathFor(window.ViewProfile!)),"Cancelling the folder picker must change nothing.");
        window.FolderPicker=_=>"not a full path";window.ChooseScreenshotFolder();
        Check(window.ScreenshotFolderPath==defaultShotFolder,"An unusable folder must be refused.");
        window.FolderPicker=_=>customShots;window.ChooseScreenshotFolder();
        Check(window.ScreenshotFolderPath==customShots&&ScreenshotFolderPreference.Load(window.ViewProfile!,out string folderWarning) is {} savedFolder&&savedFolder.Path==customShots&&folderWarning.Length==0,"A chosen screenshot folder should be used and saved.");
        string customLogs=Path.Combine(Path.GetTempPath(),"afterline-logs-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(customLogs);
        try
        {
            window.FolderPicker=_=>"not a full path";window.ChooseLogsFolder();
            Check(window.SettingMessage("logsFolder").Length>0&&!window.HasDraft&&ArchiveRootPreference.PendingRequest(window.ViewProfile!) is null,"An unusable logs folder must be refused beside the setting.");
            window.FolderPicker=_=>customLogs;window.ChooseLogsFolder();
            Check(window.HasDraft&&window.FooterVisible&&ArchiveRootPreference.PendingRequest(window.ViewProfile!) is null&&window.SettingMessage("logsFolder").Contains("Not saved")&&window.ViewProfile!.ExternalArchiveRoot is null,"A chosen logs folder should only be staged until Save.");
            // Cancel keeps the draft and the tab; closing with Cancel keeps the window open; Discard drops the draft.
            window.SelectSettingsTab(0);
            Check(!window.TrySelectSettingsTab(1)&&window.HasDraft&&window.SettingsVisibleTabs==1,"Cancel should keep the settings tab and the draft.");
            window.Close();
            Check(window.IsVisible&&window.Started&&window.HasDraft,"Closing with unsaved settings and Cancel must keep the window open.");
            window.ConfirmUnsaved=()=>PrivateCaptureWindow.UnsavedChoice.Discard;
            Check(window.TrySelectSettingsTab(1)&&!window.HasDraft&&(!window.FooterVisible||window.FooterMessage.StartsWith("Saved"))&&window.SettingMessage("logsFolder").Length==0&&ArchiveRootPreference.PendingRequest(window.ViewProfile!) is null,"Discard should drop the draft and clear the message.");
            window.SelectSettingsTab(0);
            window.FolderPicker=_=>customLogs;window.ChooseLogsFolder();
            window.ConfirmUnsaved=()=>PrivateCaptureWindow.UnsavedChoice.Save;
            Check(window.TrySelectSettingsTab(1)&&!window.HasDraft&&window.RestartNeeded&&ArchiveRootPreference.PendingRequest(window.ViewProfile!)==PrivateProfile.Full(customLogs)&&window.ViewProfile!.ExternalArchiveRoot is null,"Save should record the request for the next start, not use it now.");
            window.DismissFooter();Check(!window.FooterVisible,"Not now should hide the footer.");
            window.ConfirmUnsaved=()=>PrivateCaptureWindow.UnsavedChoice.Cancel;
            window.SelectSettingsTab(0);
            window.FolderPicker=_=>window.ViewProfile!.DefaultArchiveRoot;window.ChooseLogsFolder();
            Check(window.HasDraft&&window.FooterVisible,"Choosing the profile folder after a saved request should stage a reset.");
            Check(window.SaveDraft()&&ArchiveRootPreference.PendingRequest(window.ViewProfile!) is null,"Saving the reset should clear the request.");
        }
        finally{try{Directory.Delete(customLogs,true);}catch(IOException){}}
        window.FolderPicker=_=>defaultShotFolder;window.ChooseScreenshotFolder();
        Check(window.ScreenshotFolderPath==defaultShotFolder,"The folder should be changeable back.");
        Check(window.SettingsAutoScrollCheck is not null&&window.AutoScrollDefault,"Auto-scroll by default should start on.");
        window.SettingsAutoScrollCheck!.IsChecked=false;
        Check(!window.AutoScrollDefault&&window.AutoScrolling==autoNow,"Changing the default must not change the current auto-scroll state.");
        Check(AutoScrollPreference.Load(window.ViewProfile!,out string autoWarning) is {Default:false}&&autoWarning.Length==0,"The auto-scroll default should be saved.");
        System.IO.File.WriteAllText(AutoScrollPreference.PathFor(window.ViewProfile!),"{ broken");
        Check(AutoScrollPreference.Load(window.ViewProfile!,out autoWarning) is null&&autoWarning.Length>0,"A damaged auto-scroll file must be refused.");
        window.SettingsAutoScrollCheck.IsChecked=true;window.SettingsAutoScrollCheck.IsChecked=false;window.SettingsAutoScrollCheck.IsChecked=true;
        Check(AutoScrollPreference.Load(window.ViewProfile!,out autoWarning) is {Default:true}&&autoWarning.Length==0,"Saving should repair a damaged auto-scroll file.");
        // Keyboard shortcuts: find, copy, copy with context, open log. Modifiers cannot be pressed in a test, so single keys are bound first.
        window.LiveNav.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        var rowsBeforeKeys=window.LiveRows.ToArray();
        var keyRows=Enumerable.Range(1,15).Select(i=>new ChatEntry(DateTime.Now,$"[10:00:{i:00}] Person {i} says: line {i}")).ToList();
        keyRows.Add(new ChatEntry(DateTime.Now,"[10:00:30] Person says: hello there"));
        window.ReplaceLiveRowsForTest(keyRows);
        System.Windows.Input.KeyEventArgs PressKey(System.Windows.Input.Key key)=>new(System.Windows.Input.Keyboard.PrimaryDevice,System.Windows.PresentationSource.FromVisual(window)!,0,key){RoutedEvent=System.Windows.UIElement.PreviewKeyDownEvent};
        Check(window.TryRebind("Find","F6",out _)&&window.TryRebind("Copy","F7",out _)&&window.TryRebind("Copy with context","F8",out _)&&window.TryRebind("Open log","F9",out _),"Rebinding the four shortcuts should work.");
        window.Activate();window.Focus();
        window.RaiseEvent(PressKey(System.Windows.Input.Key.F6));
        if(!window.FindBarVisible){window.Activate();window.Focus();window.RaiseEvent(PressKey(System.Windows.Input.Key.F6));}
        Check(window.FindBarVisible,"The find shortcut should open the find bar.");
        window.FindBox!.Text="hello";
        Check(window.LiveListBox.Items.Count==1,"Find should show only the matching lines.");
        window.HideFindBar();
        Check(!window.FindBarVisible&&window.LiveListBox.Items.Count==16,"Closing find should show every line again.");
        string copied="";window.SetClipboardText=text=>copied=text;
        window.LiveListBox.SelectedItems.Clear();window.LiveListBox.SelectedItems.Add(window.LiveListBox.Items[2]);window.LiveListBox.SelectedItems.Add(window.LiveListBox.Items[3]);
        window.RaiseEvent(PressKey(System.Windows.Input.Key.F7));
        Check(copied==string.Join(Environment.NewLine,keyRows.Skip(2).Take(2).Select(row=>row.Display)),"Copy should copy the selected lines.");
        window.LiveListBox.SelectedItems.Clear();window.LiveListBox.SelectedItems.Add(window.LiveListBox.Items[8]);
        window.RaiseEvent(PressKey(System.Windows.Input.Key.F8));
        Check(copied==string.Join(Environment.NewLine,keyRows.Skip(3).Take(11).Select(row=>row.Display)),"Copy with context should add five lines on each side.");
        int pickCalls=0;window.PickLogOverride=()=>{pickCalls++;return Task.CompletedTask;};
        window.RaiseEvent(PressKey(System.Windows.Input.Key.F9));
        Check(pickCalls==1&&window.CurrentPage==PrivateCaptureWindow.PageKind.Reader,"The open log shortcut should open the Log Reader and ask for a log.");
        window.LiveNav.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(!window.TryRebind("Copy","F6",out string? clash)&&clash=="Find"&&!window.TryRebind("Copy","not a key",out _),"A clashing or invalid shortcut must be refused.");
        var savedKeys=KeybindPreference.Load(window.ViewProfile!,out string keyWarning);
        Check(keyWarning.Length==0&&savedKeys is {Find:"F6",Copy:"F7",CopyContext:"F8",OpenLog:"F9"},"The shortcuts should be saved.");
        Check(window.TryRebind("Find",PrivateCaptureWindow.KeybindDefault("Find"),out _)&&window.TryRebind("Copy",PrivateCaptureWindow.KeybindDefault("Copy"),out _)&&window.TryRebind("Copy with context",PrivateCaptureWindow.KeybindDefault("Copy with context"),out _)&&window.TryRebind("Open log",PrivateCaptureWindow.KeybindDefault("Open log"),out _),"The defaults should be restorable.");
        window.ReplaceLiveRowsForTest(rowsBeforeKeys);
        window.ShowSettingsPage();window.UpdateLayout();
        Check(window.SettingsOocCheck is not null&&window.SettingsIcCheck is not null&&window.SettingsTimestampsCheck is not null&&window.SettingsColorsCheck is not null,"The four display switches should be on the Settings page.");
        window.SettingsOocCheck!.IsChecked=false;
        Check(window.LiveOocCheck.IsChecked==false,"Turning OOC off in Settings should turn it off in Live Chat.");
        window.LiveOocCheck.IsChecked=true;
        Check(window.SettingsOocCheck.IsChecked==true,"Turning OOC on in Live Chat should show in Settings.");
        window.SettingsTimestampsCheck!.IsChecked=false;
        Check(window.LiveTimestampsCheck.IsChecked==false&&(window.ReaderTimestampsCheck is null||window.ReaderTimestampsCheck.IsChecked==false),"Timestamps off in Settings should reach Live Chat and the Log Reader.");
        window.SettingsTimestampsCheck.IsChecked=true;
        window.SettingsIcCheck!.IsChecked=false;window.SettingsIcCheck.IsChecked=true;
        window.SettingsColorsCheck!.IsChecked=false;Check(window.LiveColorsCheck.IsChecked==false,"Colors off in Settings should reach Live Chat.");window.SettingsColorsCheck.IsChecked=true;
        for(int tab=0;tab<5;tab++){window.SelectSettingsTab(tab);Check(window.SettingsVisibleTabs==1,"Only one settings tab page may show.");}
        window.SettingsLiveLimitBox!.SelectedItem=5000;
        for(int tab=0;tab<5;tab++)
        {
            window.SelectSettingsTab(tab);window.UpdateLayout();
            var settingsBitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);settingsBitmap.Render(window);var settingsPng=new System.Windows.Media.Imaging.PngBitmapEncoder();settingsPng.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(settingsBitmap));
            using(var settingsStream=File.Create(Path.Combine(root,tab==1?"PrivateShellSettings.png":$"PrivateShellSettings-{tab}.png")))settingsPng.Save(settingsStream);
        }
        window.SettingsLiveLimitBox.SelectedItem=2000;
        Check(System.Text.Json.JsonSerializer.Serialize(session.Settings)==settingsBefore,"Opening Settings changed saved options.");
        window.ShowLivePage();
        Check(session.LiveStarted&&!session.Snapshot().Closed,"Reader stopped capture owner");
        File.WriteAllText(Path.Combine(root,"READER_RESULT.txt"),"PASS: Reader blanks/repeated source colors/latest-request-wins/failure preservation; shell excludes legacy owner and has one timer");
    }
}
