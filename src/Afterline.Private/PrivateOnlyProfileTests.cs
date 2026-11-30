// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using Afterline.Models;

namespace Afterline.Services;

// Explicit workspace fixtures only; never resolves the real AppData locator,
// registers input, detects game processes or accesses a real game endpoint.
internal static class PrivateOnlyProfileTests
{
    private static void Check(bool value,string message){if(!value)throw new InvalidOperationException(message);}
    private static async Task Wait(Func<bool> ready)
    {
        var clock=System.Diagnostics.Stopwatch.StartNew();
        while(!ready()&&clock.Elapsed.TotalSeconds<10)await Task.Delay(20);
        Check(ready(),"Private fixture condition exceeded deadline");
    }
    private static void Root(string root)=>typeof(AfterlineLagDiagnostics).GetProperty(nameof(AfterlineLagDiagnostics.ProfileRoot),BindingFlags.NonPublic|BindingFlags.Static)!.SetValue(null,root);
    private static string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    private static void Refused(Action action,string message)
    {
        bool refused=false;
        try{action();}catch(Exception ex)when(ex is IOException or JsonException or InvalidOperationException or UnauthorizedAccessException or ArgumentException){refused=true;}
        Check(refused,message);
    }
    private static void RejectOpen(string folder)=>Refused(()=>{using var invalid=PrivateProfile.Open(folder);},"Invalid profile was accepted");
    private static void Save(string file,object value)=>File.WriteAllText(file,JsonSerializer.Serialize(value));
    private static void ArchiveRootChecks(string root,List<string> passed)
    {
        // Short disposable path under Temp: the custom folder limit is 200 characters and the report folders are longer.
        string cases=Path.Combine(Path.GetTempPath(),"afl-ar-"+Guid.NewGuid().ToString("N")[..8]);Directory.CreateDirectory(cases);
        try{ArchiveRootCasesRun(root,cases,passed);}finally{try{string link=Path.Combine(cases,"Junction");if(Directory.Exists(link))Directory.Delete(link,false);Directory.Delete(cases,true);}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){}}
    }
    private static void ArchiveRootCasesRun(string root,string cases,List<string> passed)
    {
        string New(string name)=>Path.Combine(cases,name);
        string ext=New("ExternalLogs"),home=New("Profile"),id;Directory.CreateDirectory(ext);
        string manifest(string profileHome)=>Path.Combine(profileHome,"Data","archive-root.json");
        using(var profile=PrivateProfile.Open(home))
        {
            id=profile.Id;
            Check(profile.ArchiveRoot==profile.DefaultArchiveRoot&&profile.ExternalArchiveRoot is null&&profile.ArchiveRootWarning.Length==0,"A new profile must use its own logs folder");
            Check(ArchiveRootPreference.Validate(profile,"relative\\path") is not null&&ArchiveRootPreference.Validate(profile,@"\\server\share\logs") is not null&&ArchiveRootPreference.Validate(profile,Path.GetPathRoot(root)!) is not null,"Relative, network and drive-root folders must be refused");
            Check(ArchiveRootPreference.Validate(profile,Path.Combine(home,"Data")) is not null&&ArchiveRootPreference.Validate(profile,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Temp")) is not null,"Folders inside the profile or Windows must be refused");
            string appFolder=New("FakeProgram"),appLogs=Path.Combine(appFolder,"Logs"),appOther=Path.Combine(appFolder,"Other");
            Afterline.Services.AppFolder.TestRoot=appFolder;
            try
            {
                Directory.CreateDirectory(appLogs);Directory.CreateDirectory(appOther);
                Check(ArchiveRootPreference.Validate(profile,appFolder) is not null&&ArchiveRootPreference.Validate(profile,Path.GetDirectoryName(appFolder)!) is not null,"The program folder and any folder containing it must be refused");
                Check(ArchiveRootPreference.Validate(profile,appOther) is not null&&ArchiveRootPreference.Validate(profile,Path.Combine(appFolder,".update")) is not null,"Next to the program only a Logs folder may be used");
                Check(ArchiveRootPreference.Validate(profile,appLogs) is null,"A Logs folder next to the program should be accepted: "+ArchiveRootPreference.Validate(profile,appLogs));
                Check(ArchiveRootPreference.Validate(profile,Path.GetDirectoryName(appFolder)!,true) is null,"A folder that already contains the program keeps working after an update");
            }
            finally { Afterline.Services.AppFolder.TestRoot=null; }
            Check(ArchiveRootPreference.Validate(profile,New("Missing")) is not null,"A missing folder must be refused");
            string target=New("JunctionTarget"),link=New("Junction");Directory.CreateDirectory(target);
            using(var mk=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe","/c mklink /J \""+link+"\" \""+target+"\""){CreateNoWindow=true,UseShellExecute=false})!)mk.WaitForExit();
            if(Directory.Exists(link))Check(ArchiveRootPreference.Validate(profile,link) is not null,"A folder behind a junction must be refused");
            string foreign=New("ForeignLogs");Directory.CreateDirectory(foreign);Save(Path.Combine(foreign,ArchiveRootPreference.MarkerName),new ArchiveRootPreference.Marker(1,"Afterline.ArchiveRoot",Guid.NewGuid().ToString("N")));
            Check(ArchiveRootPreference.Validate(profile,foreign) is not null,"A folder marked for another profile must be refused");
            Check(ArchiveRootPreference.Validate(profile,ext) is null,"A normal local folder should be accepted: "+ArchiveRootPreference.Validate(profile,ext));
            ArchiveRootPreference.SetRequest(profile,ext);
            Check(profile.ArchiveRoot==profile.DefaultArchiveRoot,"A request must not switch the folder while the profile is open");
        }
        passed.Add("Custom logs folder validation refuses unsafe folders and a request never switches live");
        using(var applied=PrivateProfile.Open(home,id))
        {
            Check(PrivateProfile.Same(applied.ArchiveRoot,ext)&&applied.ArchiveRootWarning.Length==0&&File.Exists(Path.Combine(ext,ArchiveRootPreference.MarkerName))&&Directory.Exists(applied.DefaultArchiveRoot),"The requested folder should be applied at the next open with a marker");
            applied.CheckOwnedPath(Path.Combine(ext,"2026","log.txt"));applied.CheckOwnedPath(Path.Combine(home,"Data","x.json"));
            Refused(()=>applied.CheckOwnedPath(Path.Combine(cases,"Elsewhere","x.txt")),"A path outside both roots was accepted");
            ArchiveRootPreference.SetRequest(applied,"");
        }
        using(var reset=PrivateProfile.Open(home,id)){Check(reset.ExternalArchiveRoot is null&&PrivateProfile.Same(reset.ArchiveRoot,Path.Combine(home,"Chatlogs")),"An empty request should return to the profile folder");ArchiveRootPreference.SetRequest(reset,ext);}
        string note=Path.Combine(home,"Data","Active Sessions","note.txt");File.WriteAllText(note,"unfinished");
        using(var waiting=PrivateProfile.Open(home,id)){Check(waiting.ExternalArchiveRoot is null&&waiting.ArchiveRootWarning.Contains("recovery"),"A change must wait while recovery data exists");}
        File.Delete(note);
        using(var later=PrivateProfile.Open(home,id))Check(PrivateProfile.Same(later.ArchiveRoot,ext),"The waiting change should apply once recovery is clear");
        passed.Add("A logs folder change applies only at open, only when no recovery data exists, and can be reset");
        string saved=File.ReadAllText(manifest(home));
        File.WriteAllText(manifest(home),saved.Replace(Path.GetFileName(ext),"Tampered"));
        using(var tampered=PrivateProfile.Open(home,id))Check(tampered.ExternalArchiveRoot is null&&tampered.ArchiveRootWarning.Length>0,"A changed manifest must fall back to the profile folder with a warning");
        File.WriteAllText(manifest(home),saved);
        string moved=New("ExternalLogsMoved");Directory.Move(ext,moved);
        using(var missing=PrivateProfile.Open(home,id))Check(missing.ExternalArchiveRoot is null&&missing.ArchiveRootWarning.Contains("not available"),"A missing custom folder must fall back with a warning");
        Directory.Move(moved,ext);
        string markerFile=Path.Combine(ext,ArchiveRootPreference.MarkerName),markerOriginal=File.ReadAllText(markerFile);
        Save(markerFile,new ArchiveRootPreference.Marker(1,"Afterline.ArchiveRoot",Guid.NewGuid().ToString("N")));
        using(var foreignMarker=PrivateProfile.Open(home,id))Check(foreignMarker.ExternalArchiveRoot is null&&foreignMarker.ArchiveRootWarning.Length>0,"A folder claimed by another profile must not be used");
        File.WriteAllText(markerFile,markerOriginal);
        using(var restored=PrivateProfile.Open(home,id))Check(PrivateProfile.Same(restored.ArchiveRoot,ext)&&restored.ArchiveRootWarning.Length==0,"The custom folder should be used again once it is valid");
        passed.Add("Tampered manifest, missing folder and foreign marker fall back to the profile folder with a warning; the folder is used again when valid");
    }
    private static async Task Guards(string root,List<string> passed)
    {
        string cases=Path.Combine(root,"Cases");Directory.CreateDirectory(cases);
        string New(string name)=>Path.Combine(cases,name);
        Check(PrivateProfileLocator.Resolve(New("canceled.json"),()=>null) is null&&!File.Exists(New("canceled.json")),"Canceled selector wrote a locator");
        passed.Add("Canceled first selection has no profile or locator side effect");
        string foreign=New("Foreign");Directory.CreateDirectory(foreign);File.WriteAllText(Path.Combine(foreign,"keep.txt"),"foreign");RejectOpen(foreign);
        RejectOpen(Path.GetPathRoot(root)!);
        RejectOpen(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Afterline"));
        passed.Add("Foreign nonempty, drive-root and legacy paths refused without adoption");
        string owned=New("Owned");string id;
        using(var profile=PrivateProfile.Open(owned))
        {
            id=profile.Id;
            Refused(()=>{using var duplicate=PrivateProfile.Open(Path.Combine(owned,"."));},"Alias bypassed profile ownership");
            int activations=0;
            using(var listener=ActivationSignal.Listen(owned,()=>System.Threading.Interlocked.Increment(ref activations)))
            {
                Check(listener is not null&&ActivationSignal.TrySignal(owned),"A running copy should accept the second-launch signal");
                for(int wait=0;wait<150&&System.Threading.Volatile.Read(ref activations)==0;wait++)System.Threading.Thread.Sleep(20);
                Check(System.Threading.Volatile.Read(ref activations)==1,"The running copy should be asked to show its window once");
                Check(!ActivationSignal.TrySignal(New("NoListener")),"A profile with no running copy has nothing to signal");
            }
            Check(!ActivationSignal.TrySignal(owned),"A copy that has closed cannot be signalled");
            bool reportedRunning=false;
            try{using var again=PrivateProfile.Open(owned);}catch(ProfileAlreadyRunningException){reportedRunning=true;}
            Check(reportedRunning,"A second open must report that the profile is already running");
            string changelogSample="# Changelog\n\n## 2.0.1\n### New\n- A\n- B\n### Fixed\n- C\n\n## 2.0.0\n### New\n- Old\n";
            var entry201=Afterline.Services.WhatsNew.Parse(changelogSample,"2.0.1");
            Check(entry201 is not null&&entry201.Groups.Count==2&&entry201.Groups[0].Items.Count==2&&entry201.Groups[1].Heading=="Fixed"&&Afterline.Services.WhatsNew.Parse(changelogSample,"2.0.0")!.Groups[0].Items[0]=="Old"&&Afterline.Services.WhatsNew.Parse(changelogSample,"3.0.0") is null&&Afterline.Services.WhatsNew.Parse("","2.0.1") is null,"The changelog parser should return exactly the section of one version");
            using(var seenProfile=PrivateProfile.Open(New("WhatsNewProfile")))
            {
                Check(Afterline.Services.WhatsNew.Pending(seenProfile,"2.0.1",changelogSample) is not null&&Afterline.Services.WhatsNew.LoadSeen(seenProfile) is null,"Looking at the pending section must not record it");
                Check(Afterline.Services.WhatsNew.Take(seenProfile,"2.0.1",changelogSample) is not null,"A profile without a record (from 2.0.0) should see the new section");
                Check(Afterline.Services.WhatsNew.Take(seenProfile,"2.0.1",changelogSample) is null&&Afterline.Services.WhatsNew.LoadSeen(seenProfile)=="2.0.1","The new section should be shown only once");
                Check(Afterline.Services.WhatsNew.Take(seenProfile,"2.0.0",changelogSample) is null&&Afterline.Services.WhatsNew.LoadSeen(seenProfile)=="2.0.1","An older version must not show anything or lower the record");
                Check(Afterline.Services.WhatsNew.Take(seenProfile,"2.0.2",changelogSample) is null&&Afterline.Services.WhatsNew.LoadSeen(seenProfile)=="2.0.2","A version without an entry shows nothing but is recorded");
            }
            // A profile next to the program: its marker holds "." so the whole program folder can be moved.
            static void CopyTree(string from,string to){Directory.CreateDirectory(to);foreach(string f in Directory.GetFiles(from))File.Copy(f,Path.Combine(to,Path.GetFileName(f)),true);foreach(string d in Directory.GetDirectories(from))CopyTree(d,Path.Combine(to,Path.GetFileName(d)));}
            string progA=New("ProgramA"),progB=New("ProgramB");
            Afterline.Services.AppFolder.TestRoot=progA;
            try
            {
                Directory.CreateDirectory(progA);
                string besideData=Path.Combine(progA,"Data"),besideId;
                Check(!Afterline.Services.PrivateProfileLocator.BesideProfileExists(progA),"No profile exists next to a new program folder");
                using(var beside=Afterline.Services.PrivateProfileLocator.OpenBeside(progA))
                {
                    besideId=beside.Id;
                    Check(beside.BesideProgram&&beside.Root==besideData&&File.ReadAllText(Path.Combine(besideData,"private-profile.json")).Contains("\".\""),"A profile next to the program stores a relative root in its marker");
                    Check(beside.ExternalArchiveRoot==Path.Combine(progA,"Logs")&&File.Exists(Path.Combine(progA,"Logs",ArchiveRootPreference.MarkerName)),"A profile next to the program logs into the Logs folder next to the program");
                    Check(!Directory.Exists(Path.Combine(progA,"Screen Capture")),"The screenshot folder is created only when it is used");
                }
                Check(Afterline.Services.PrivateProfileLocator.BesideProfileExists(progA),"The profile next to the program is found again");
                using(var again=Afterline.Services.PrivateProfileLocator.OpenBeside(progA))Check(again.Id==besideId,"Opening again must use the same profile");
                Refused(()=>{using var wrong=PrivateProfile.Open(besideData);},"A relative marker must be refused for a profile that is not next to the program");
                // Moving the whole program folder keeps everything working
                CopyTree(progA,progB);Directory.Delete(progA,true);
                Afterline.Services.AppFolder.TestRoot=progB;
                using(var moved=Afterline.Services.PrivateProfileLocator.OpenBeside(progB))
                    Check(moved.Id==besideId&&moved.ExternalArchiveRoot==Path.Combine(progB,"Logs")&&moved.Root==Path.Combine(progB,"Data"),"A moved program folder opens the same profile and logs next to the moved program");
                // A folder named Data that is not Afterline's own is never adopted
                string foreignProgram=New("ForeignProgram");Directory.CreateDirectory(Path.Combine(foreignProgram,"Data"));File.WriteAllText(Path.Combine(foreignProgram,"Data","mine.txt"),"keep");
                Refused(()=>{using var p=Afterline.Services.PrivateProfileLocator.OpenBeside(foreignProgram);},"A Data folder that is not Afterline's own must be refused");
                Check(File.ReadAllText(Path.Combine(foreignProgram,"Data","mine.txt"))=="keep","A refused Data folder is left untouched");
                // An unfinished first setup (no marker, only Afterline's own configuration) is started again; user files are never removed
                string halfProgram=New("HalfProgram"),halfData=Path.Combine(halfProgram,"Data");
                Directory.CreateDirectory(Path.Combine(halfData,"Data"));File.WriteAllText(Path.Combine(halfData,"Data","lean-profile.json"),"{}");
                Check(Afterline.Services.PrivateProfileLocator.IsOwnSkeleton(halfData),"An unfinished setup is recognised as Afterline's own");
                File.WriteAllText(Path.Combine(halfData,"mine.txt"),"keep");
                Check(!Afterline.Services.PrivateProfileLocator.IsOwnSkeleton(halfData),"A folder with a user file is never treated as an unfinished setup");
                File.Delete(Path.Combine(halfData,"mine.txt"));
                Afterline.Services.AppFolder.TestRoot=halfProgram;
                using(var resumed=Afterline.Services.PrivateProfileLocator.OpenBeside(halfProgram))Check(File.Exists(Path.Combine(halfData,"private-profile.json")),"An unfinished setup is completed on the next start");
                Afterline.Services.AppFolder.TestRoot=progB;
                // Saved log paths follow a moved program folder
                using(var shelfProfile=Afterline.Services.PrivateProfileLocator.OpenBeside(progB))
                {
                    string oldFolder=New("OldProgramFolder");
                    Afterline.Services.ProgramFolderMove.Rebase(shelfProfile,oldFolder);
                    string oldLog=Path.Combine(oldFolder,"Logs","2026","chatlog.txt"),otherLog=Path.Combine(New("Elsewhere"),"x.txt");
                    LogShelf.Save(shelfProfile,LogShelf.Opened(LogShelf.Opened(LogShelf.Empty(shelfProfile),oldLog),otherLog));
                    Check(Afterline.Services.ProgramFolderMove.Rebase(shelfProfile,progB)==1,"A moved program folder updates the saved log paths that pointed into it");
                    var shelfAfter=LogShelf.Load(shelfProfile,out string shelfWarning);
                    Check(shelfWarning.Length==0&&shelfAfter.Recent.Contains(Path.Combine(progB,"Logs","2026","chatlog.txt"))&&shelfAfter.Recent.Contains(otherLog),"Saved log paths are rebased and other paths are left alone");
                    Check(Afterline.Services.ProgramFolderMove.Rebase(shelfProfile,progB)==0,"Rebasing again changes nothing");
                }
                // ---- Repair window actions (profile folder gone or damaged) ----
                {
                    static void WritePointer(string locator,string target){Directory.CreateDirectory(Path.GetDirectoryName(locator)!);Afterline.Services.PrivateProfile.WriteAtomic(locator,new Afterline.Services.PrivateProfileLocator.Location(1,Guid.NewGuid().ToString("N"),target));}
                    // A pointer whose folder is gone is a repairable problem, not a dead end
                    string repairProgram=New("RepairProgram"),repairLocatorFolder=New("RepairLocator"),deadRoot=New("DeadProfile"),repairLocator=Path.Combine(repairLocatorFolder,"profile-location.json");
                    Directory.CreateDirectory(repairProgram);WritePointer(repairLocator,deadRoot);
                    Afterline.Services.ProfileProblemException? missing=null;
                    try{Afterline.Services.PrivateProfileLocator.Resolve(repairLocator,()=>null)?.Dispose();}catch(Afterline.Services.ProfileProblemException ex){missing=ex;}
                    Check(missing is {Kind:Afterline.Services.ProfileProblemKind.Missing,Beside:false}&&missing.Root==deadRoot&&!Directory.Exists(deadRoot),"A pointer to a missing folder is reported as a missing profile and nothing is created");
                    // Start fresh keeps the old pointer as a backup and creates the profile next to the program
                    Afterline.Services.AppFolder.TestRoot=repairProgram;
                    try
                    {
                        Directory.CreateDirectory(deadRoot);
                        Refused(()=>{using var back=Afterline.Services.ProfileRepair.StartFresh(repairLocator,repairProgram,missing!);},"Start fresh must refuse when the old folder is back");
                        Check(File.Exists(repairLocator)&&!Directory.Exists(Path.Combine(repairProgram,"Data")),"A refused Start fresh changes nothing");
                        Directory.Delete(deadRoot);
                        using(var fresh=Afterline.Services.ProfileRepair.StartFresh(repairLocator,repairProgram,missing!))
                            Check(fresh.BesideProgram&&Directory.Exists(Path.Combine(repairProgram,"Data"))&&!File.Exists(repairLocator)&&Directory.GetFiles(repairLocatorFolder,"profile-location.json.bak-*").Length==1&&!Directory.Exists(deadRoot),"Start fresh creates the profile next to the program and keeps the old pointer as a backup");
                    }
                    finally{Afterline.Services.AppFolder.TestRoot=null;}
                    // A damaged profile next to the program: the damaged folder is renamed, never deleted
                    string damagedProgram=New("DamagedProgram"),damagedLocator=Path.Combine(New("DamagedLocator"),"profile-location.json");
                    Afterline.Services.AppFolder.TestRoot=damagedProgram;
                    try
                    {
                        Directory.CreateDirectory(damagedProgram);
                        using(Afterline.Services.PrivateProfileLocator.OpenBeside(damagedProgram)){}
                        string damagedData=Path.Combine(damagedProgram,"Data"),damagedMarker=Path.Combine(damagedData,"private-profile.json");
                        File.WriteAllText(damagedMarker,"{ not json");
                        byte[] damagedBytes=File.ReadAllBytes(damagedMarker);
                        Afterline.Services.ProfileProblemException? damagedProblem=null;
                        try{Afterline.Services.PrivateProfileLocator.OpenBeside(damagedProgram).Dispose();}catch(Afterline.Services.ProfileProblemException ex){damagedProblem=ex;}
                        Check(damagedProblem is {Kind:Afterline.Services.ProfileProblemKind.Damaged,Beside:true,CanStartFresh:true},"An unreadable marker next to the program is reported as damaged");
                        using(var fresh=Afterline.Services.ProfileRepair.StartFresh(damagedLocator,damagedProgram,damagedProblem!))
                            Check(fresh.BesideProgram&&File.Exists(damagedMarker),"Start fresh makes a new profile next to the program");
                        string[] oldFolders=Directory.GetDirectories(damagedProgram,"Data (old *");
                        Check(oldFolders.Length==1&&File.ReadAllBytes(Path.Combine(oldFolders[0],"private-profile.json")).SequenceEqual(damagedBytes),"The damaged folder is kept byte for byte under a new name");
                    }
                    finally{Afterline.Services.AppFolder.TestRoot=null;}
                    // A Data folder that is not Afterline's own cannot be started fresh
                    string foreignRepair=New("ForeignRepair");Directory.CreateDirectory(Path.Combine(foreignRepair,"Data"));File.WriteAllText(Path.Combine(foreignRepair,"Data","mine.txt"),"keep");
                    Afterline.Services.AppFolder.TestRoot=foreignRepair;
                    try
                    {
                        Afterline.Services.ProfileProblemException? foreignProblem=null;
                        try{Afterline.Services.PrivateProfileLocator.OpenBeside(foreignRepair).Dispose();}catch(Afterline.Services.ProfileProblemException ex){foreignProblem=ex;}
                        Check(foreignProblem is {CanStartFresh:false},"A foreign Data folder is reported without a Start fresh option");
                        Refused(()=>{using var p=Afterline.Services.ProfileRepair.StartFresh(damagedLocator,foreignRepair,foreignProblem!);},"Start fresh must refuse a foreign Data folder");
                        Check(File.ReadAllText(Path.Combine(foreignRepair,"Data","mine.txt"))=="keep"&&Directory.GetDirectories(foreignRepair).Length==1,"A foreign Data folder is left untouched");
                    }
                    finally{Afterline.Services.AppFolder.TestRoot=null;}
                    // Start fresh on a profile that has been repaired meanwhile opens it and renames nothing
                    string healthyProgram=New("HealthyProgram");Directory.CreateDirectory(healthyProgram);
                    Afterline.Services.AppFolder.TestRoot=healthyProgram;
                    try
                    {
                        using(Afterline.Services.PrivateProfileLocator.OpenBeside(healthyProgram)){}
                        var stale=new Afterline.Services.ProfileProblemException(Afterline.Services.ProfileProblemKind.Damaged,Path.Combine(healthyProgram,"Data"),true,"stale");
                        using(var again=Afterline.Services.ProfileRepair.StartFresh(damagedLocator,healthyProgram,stale))
                            Check(again.BesideProgram&&Directory.GetDirectories(healthyProgram,"Data (old *").Length==0,"Start fresh opens a profile that is healthy again instead of renaming it");
                    }
                    finally{Afterline.Services.AppFolder.TestRoot=null;}
                    // A configuration from a newer version is a plain refusal
                    string newerConfigFolder=New("NewerConfig");
                    using(Afterline.Services.PrivateProfile.Open(newerConfigFolder)){}
                    string newerConfig=Path.Combine(newerConfigFolder,"Data","lean-profile.json");
                    File.WriteAllText(newerConfig,File.ReadAllText(newerConfig).Replace("\"Version\":1","\"Version\":2"));
                    bool newerConfigPlain=false;
                    try{Afterline.Services.PrivateProfile.Open(newerConfigFolder,null).Dispose();}catch(Afterline.Services.ProfileProblemException){}catch(IOException){newerConfigPlain=true;}
                    Check(newerConfigPlain,"A configuration from a newer Afterline is refused plainly, without a repair offer");
                    // A profile made by a newer version is a plain refusal
                    string newerFolder=New("NewerProfile");
                    using(Afterline.Services.PrivateProfile.Open(newerFolder)){}
                    string newerMarker=Path.Combine(newerFolder,"private-profile.json");
                    File.WriteAllText(newerMarker,File.ReadAllText(newerMarker).Replace("\"Version\":1","\"Version\":3"));
                    bool newerPlain=false;
                    try{Afterline.Services.PrivateProfile.Open(newerFolder,null).Dispose();}catch(Afterline.Services.ProfileProblemException){}catch(IOException){newerPlain=true;}
                    Check(newerPlain,"A profile from a newer Afterline is refused plainly, without a repair offer");
                    // Look for it never creates a profile
                    string emptyPick=New("EmptyPick");Directory.CreateDirectory(emptyPick);
                    Refused(()=>{using var p=Afterline.Services.ProfileRepair.LookFor(repairLocator,emptyPick);},"Look for it must refuse a folder without a profile");
                    Check(Directory.GetFileSystemEntries(emptyPick).Length==0,"Look for it leaves an empty folder empty");
                    string besideOnly=New("BesideOnly");Directory.CreateDirectory(besideOnly);
                    Afterline.Services.AppFolder.TestRoot=besideOnly;
                    try{using(Afterline.Services.PrivateProfileLocator.OpenBeside(besideOnly)){}}finally{Afterline.Services.AppFolder.TestRoot=null;}
                    Refused(()=>{using var p=Afterline.Services.ProfileRepair.LookFor(repairLocator,Path.Combine(besideOnly,"Data"));},"Look for it must refuse a profile that belongs to another program folder");
                    // Look for it reconnects a real profile and keeps the old pointer
                    string realProfile=New("RealProfile");string oldProfileId;
                    using(var made=Afterline.Services.PrivateProfile.Open(realProfile))oldProfileId=made.Id;
                    WritePointer(repairLocator,deadRoot);
                    using(var found=Afterline.Services.ProfileRepair.LookFor(repairLocator,realProfile))
                        Check(found.Id==oldProfileId&&File.ReadAllText(repairLocator).Contains(oldProfileId)&&Directory.GetFiles(repairLocatorFolder,"profile-location.json.bak-*").Length==2,"Look for it reconnects the profile and keeps the old pointer");
                    Afterline.Services.AppFolder.TestRoot=progB;
                }
                // A folder moved after a crash gets a plain message; a crash without a move opens normally
                using(var crashProfile=Afterline.Services.PrivateProfileLocator.OpenBeside(progB))
                {
                    Afterline.Services.ProgramFolderMove.Rebase(crashProfile,progB);
                    string crashActive=Path.Combine(crashProfile.DataRoot,"Active Sessions");Directory.CreateDirectory(crashActive);
                    File.WriteAllText(Path.Combine(crashActive,"x.state.json"),"{\"ArchiveFile\":\""+Path.Combine("D:\\","Logs","a.txt").Replace("\\","\\\\")+"\"}");
                    Afterline.Services.PrivateProfileLocator.RequireNotMoved(crashProfile.Root);
                    File.WriteAllText(Path.Combine(crashProfile.DataRoot,"program-folder.json"),"{\"Version\":1,\"Folder\":\"D:\\\\\"}");
                    Refused(()=>Afterline.Services.PrivateProfileLocator.RequireNotMoved(crashProfile.Root),"A crash followed by a move gives a plain message");
                    File.Delete(Path.Combine(crashActive,"x.state.json"));
                }
                // A program folder at a drive root
                using(var rootProfile=Afterline.Services.PrivateProfileLocator.OpenBeside(progB))
                {
                    File.WriteAllText(Path.Combine(rootProfile.DataRoot,"program-folder.json"),"{\"Version\":1,\"Folder\":\"D:\\\\\"}");
                    LogShelf.Save(rootProfile,LogShelf.Opened(LogShelf.Empty(rootProfile),@"D:\Logs\2026\c.txt"));
                    Check(Afterline.Services.ProgramFolderMove.Rebase(rootProfile,progB)==1&&LogShelf.Load(rootProfile,out _).Recent.Contains(Path.Combine(progB,"Logs","2026","c.txt")),"Saved log paths follow a program folder that was at a drive root");
                }
                Check(Afterline.Services.PrivateProfileLocator.HasPointer(Path.Combine(progB,"no-pointer.json"))==false&&!Directory.GetFiles(progB,"*.json",SearchOption.TopDirectoryOnly).Any(),"A profile next to the program never writes a pointer file");
            }
            finally{Afterline.Services.AppFolder.TestRoot=null;}
            string? embeddedChangelog=Afterline.Services.WhatsNew.EmbeddedText();
            Check(embeddedChangelog is not null&&Afterline.Services.WhatsNew.Parse(embeddedChangelog,Afterline.PrivateCaptureWindow.CurrentVersionText()) is not null,"CHANGELOG.md must have an entry for the version being built");
            using var other=PrivateProfile.Open(New("Other"));
            Check(profile.OwnsLease&&other.OwnsLease&&profile.Id!=other.Id,"Independent profiles share ownership");
        }
        using(var reopened=PrivateProfile.Open(owned,id))Check(reopened.Id==id,"Owned profile did not reopen");
        passed.Add("Root aliases cannot duplicate ownership; independent roots and release/reopen work");
        string marker=Path.Combine(owned,"private-profile.json"),original=File.ReadAllText(marker);
        Save(marker,new PrivateProfile.Marker(2,"Afterline.Private.Lean.Test",id,owned));string damaged=Hash(marker);RejectOpen(owned);Check(Hash(marker)==damaged,"Newer marker overwritten");
        File.WriteAllText(marker,"{");RejectOpen(owned);Check(File.ReadAllText(marker)=="{","Corrupt marker overwritten");
        File.WriteAllText(marker,original);File.WriteAllText(marker+".tmp","interrupted");RejectOpen(owned);File.Delete(marker+".tmp");
        string config=Path.Combine(owned,"Data","lean-profile.json"),configOriginal=File.ReadAllText(config);
        Save(config,new PrivateProfile.Configuration(1,id,"../Other","Chatlogs"));RejectOpen(owned);File.WriteAllText(config,configOriginal);
        passed.Add("Newer/corrupt/temporary marker and escaping config retain bytes and refuse startup");
        string locator=New("offline.json");Save(locator,new PrivateProfileLocator.Location(1,id,New("Unavailable")));string locatorHash=Hash(locator);
        Refused(()=>PrivateProfileLocator.Resolve(locator,()=>throw new Exception("Fallback selector called")),"Offline root accepted");
        Check(Hash(locator)==locatorHash&&!Directory.Exists(New("Unavailable")),"Offline pointer fell back");
        File.WriteAllText(locator+".tmp","interrupted");Refused(()=>PrivateProfileLocator.Resolve(locator,()=>null),"Temporary locator accepted");
        passed.Add("Unavailable root and interrupted locator retain evidence without fallback");
        string atomic=New("atomic.json");File.WriteAllText(atomic,"original");
        Refused(()=>PrivateProfile.WriteAtomic(atomic,new{Value=2},()=>throw new IOException("injected before publication")),"Atomic interruption ignored");
        Check(File.ReadAllText(atomic)=="original"&&File.Exists(atomic+".tmp"),"Atomic failure replaced primary or lost temporary");
        string failedLocator=New("failed-locator.json"),failedRoot=New("Initialized");
        Refused(()=>PrivateProfileLocator.Resolve(failedLocator,()=>failedRoot,()=>throw new IOException("injected locator failure")),"Locator failure ignored");
        Check(!File.Exists(failedLocator)&&File.Exists(failedLocator+".tmp"),"Failed locator published");
        using(var released=PrivateProfile.Open(failedRoot))Check(released.OwnsLease,"Locator failure leaked root lease");
        string failedConfig=New("InterruptedConfig");Refused(()=>PrivateProfile.Open(failedConfig,beforePublish:()=>throw new IOException("injected config failure")),"Config interruption ignored");
        RejectOpen(failedConfig);
        passed.Add("Atomic metadata/locator/config failures preserve primary/temporary evidence and release ownership");
        string state=Path.Combine(owned,"Data","Active Sessions","damaged.state.json");File.WriteAllText(state,"{");RejectOpen(owned);Check(File.ReadAllText(state)=="{","Damaged state deleted");File.Delete(state);
        string raw=Path.Combine(owned,"Data","Cache","raw-capture.json");File.WriteAllText(raw,"{");RejectOpen(owned);Check(File.ReadAllText(raw)=="{","Damaged raw deleted");File.Delete(raw);
        File.WriteAllText(raw+".tmp","{");RejectOpen(owned);File.Delete(raw+".tmp");
        passed.Add("Damaged mandatory checkpoint/raw state and arbitrary cache temporary files are retained");
        using(var profile=PrivateProfile.Open(New("Recovery")))
        {
            Root(profile.DataRoot);
            var server=new ServerSessionInfo{Name="Synthetic",Address="fixture://known"};
            var journal=new SessionJournal(_=>{},phase=>{if(phase=="archive")throw new IOException("synthetic interrupted append");},strictRecovery:true);
            DateTime at=new(2026,11,10,12,0,0);
            await journal.EnsureStartedAsync(profile.ArchiveRoot,at,server,CancellationToken.None);
            string archive=journal.ActiveFile!;
            var entry=new ChatEntry(at,"[12:00:00] Exact repeated synthetic row",capturedColorRuns:new[]{new ChatColorRun(0,37,255,0,0)});
            bool interrupted=false;try{await journal.AppendAsync(entry,CancellationToken.None,"event-1");}catch(IOException){interrupted=true;}
            Check(interrupted,"Append failure did not trigger");
            PrivateProfilePreflight.Validate(profile);
            var repaired=new SessionJournal(_=>{},strictRecovery:true);
            await repaired.RecoverAsync(profile.ArchiveRoot,CancellationToken.None);
            string recovered=Hash(archive);
            await repaired.AppendAsync(entry,CancellationToken.None,"event-1");Check(Hash(archive)==recovered,"Recovered event replayed");
            await repaired.AppendAsync(entry,CancellationToken.None,"event-2");
            Check(File.ReadAllLines(archive).Count(line=>line.Contains("Exact repeated synthetic row"))==2,"Legitimate repeat lost");
            var colors=await ChatColorSidecarService.MatchLinesAsync(archive,File.ReadAllLines(archive),CancellationToken.None);
            Check(colors.Count==2&&colors.Values.All(record=>record.ColorRuns[0].Red==255),"Recovery source colors lost");
            passed.Add("Owned interrupted archive-before-checkpoint append recovers once; genuine repeat and source colors retained");
            string checkpoint=Directory.GetFiles(AppPaths.ActiveSessionsDirectory,"*.state.json").Single();
            string checkpointOriginal=File.ReadAllText(checkpoint);
            using(var doc=JsonDocument.Parse(checkpointOriginal))
            {
                var map=JsonSerializer.Deserialize<Dictionary<string,JsonElement>>(checkpointOriginal)!;
                map["ArchiveFile"]=JsonSerializer.SerializeToElement(Path.Combine(root,"foreign-target.txt"));Save(checkpoint,map);
            }
            Refused(()=>PrivateProfilePreflight.Validate(profile),"Copied archive target escaped root");
            Check(!File.Exists(Path.Combine(root,"foreign-target.txt")),"Foreign target was written");File.WriteAllText(checkpoint,checkpointOriginal);
            File.WriteAllLines(archive,new[]{"[SERVER: Synthetic]","[NEW LOGIN] - 12:00:00","conflicting synthetic row"});string before=Hash(checkpoint),archiveBefore=Hash(archive);
            bool ambiguous=false;try{await new SessionJournal(_=>{},strictRecovery:true).RecoverAsync(profile.ArchiveRoot,CancellationToken.None);}catch(IOException){ambiguous=true;}
            Check(ambiguous&&Hash(checkpoint)==before&&Hash(archive)==archiveBefore,"Ambiguous checkpoint was mutated/deleted");
            passed.Add("Escaping recovery targets refused; ambiguous strict reconciliation retains checkpoint and archive");
        }
        Root(root);
        await Task.CompletedTask;
    }
    internal static async Task Run(string root)
    {
        var passed=new List<string>();
        var assembly=typeof(App).Assembly;
        foreach(string name in new[]{"Afterline.MainWindow","Afterline.Services.UpdateService","Afterline.Services.CanaryUpdateInstaller","Afterline.Services.ThemeService","Afterline.Services.BackgroundProcessor","Afterline.ProfilePictureWindow","Afterline.Services.ProfilePictureService","Afterline.Services.ArchiveService","Afterline.Services.SearchService","Afterline.Services.ApplicationHealthMonitor","Afterline.Services.StartupService","Afterline.Services.AfterlineLagProductionWindow"})Check(assembly.GetType(name) is null,"Excluded legacy feature present: "+name);
        Check(assembly.GetManifestResourceNames().All(name=>!name.Contains("CanaryBuildHistory")&&!name.Contains("StableReleaseDate")),"Legacy release payload present");
        await Guards(root,passed);
        ArchiveRootChecks(root,passed);
        string versioned=Path.Combine(root,"Version2"),id;
        using(var owner=PrivateProfile.Open(versioned))
        {
            id=owner.Id;
            ManualLabelProfileUpgrade.Commit(ManualLabelProfileUpgrade.Prepare(owner),true);
            Check(owner.StorageVersion==2,"Version-2 commit not reflected by owner");
            Refused(()=>{using var duplicate=PrivateProfile.Open(versioned);},"Version-2 ownership gate bypassed");
        }
        using(var reopened=PrivateProfile.Open(versioned,id))Check(reopened.StorageVersion==2,"Valid version-2 root did not reopen");
        string marker=Path.Combine(versioned,"private-profile.json");
        var fields=JsonSerializer.Deserialize<Dictionary<string,JsonElement>>(File.ReadAllText(marker))!;fields["StoragePolicy"]=JsonSerializer.SerializeToElement("unknown-future-policy");Save(marker,fields);string evidence=Hash(marker);RejectOpen(versioned);Check(Hash(marker)==evidence,"Unsupported v2 policy overwritten");
        passed.Add("Valid v2 upgrade/reopen/exclusive ownership pass; unsupported policy retained and refused");
        File.WriteAllLines(Path.Combine(root,"RESULT.txt"),passed.Select(line=>"PASS: "+line).Append("PASS: Legacy editor/window/update/theme/profile/worker types and release payloads absent"));
    }
}
