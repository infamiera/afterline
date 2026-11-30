// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Text.Json;

namespace Afterline.Services;

internal sealed class PrivateProfile : IDisposable
{
    internal sealed record Marker(int Version,string Kind,string ProfileId,string Root);
    internal sealed record Configuration(int Version,string ProfileId,string Data,string Chatlogs);
    private ProfileInstanceLease? _lease;
    // True for a profile that lives in the Data folder next to the program: its marker stores "." instead of the folder path,
    // so the whole program folder can be moved and everything keeps working.
    internal bool BesideProgram {get;}
    internal const string RelativeRoot=".";
    internal static bool MarkerRootMatches(string markerRoot,string root,bool besideProgram)
        =>(besideProgram&&markerRoot==RelativeRoot)||(markerRoot!=RelativeRoot&&Same(markerRoot,root));
    internal int StorageVersion {get;private set;}=1;
    internal void RecordVersion2Commit()=>StorageVersion=2;
    internal string Root {get;}
    internal string Id {get;}
    internal string DataRoot => Path.Combine(Root,"Data");
    // The profile's own log folder always exists; a verified custom folder (applied at open) replaces it for new logs only.
    internal string DefaultArchiveRoot => Path.Combine(Root,"Chatlogs");
    internal string? ExternalArchiveRoot {get;set;}
    internal string ArchiveRoot => ExternalArchiveRoot ?? DefaultArchiveRoot;
    internal string ArchiveRootWarning {get;set;}="";
    private static bool IsInside(string root,string path){root=Full(root);path=Full(path);return Same(root,path)||path.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);}
    // For paths that belong to the logs: inside the profile, or inside the verified custom log folder and nowhere else.
    internal void CheckOwnedPath(string path)
    {
        if(ExternalArchiveRoot is {} external&&IsInside(external,path)){CheckPath(external,path);return;}
        CheckPath(Root,path);
    }
    internal string ReportFile {get;}
    internal bool OwnsLease => _lease is not null;
    private PrivateProfile(string root,string id,ProfileInstanceLease lease,int storageVersion=1,bool besideProgram=false)
    {
        Root=root;Id=id;_lease=lease;StorageVersion=storageVersion;BesideProgram=besideProgram;
        ReportFile=Path.Combine(DataRoot,"Diagnostics",DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")+".json");
    }
    internal static string Full(string path)=>Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    internal static bool Same(string left,string right)=>string.Equals(Full(left),Full(right),StringComparison.OrdinalIgnoreCase);
    internal static void CheckPath(string root,string path)
    {
        root=Full(root);path=Full(path);
        if(!Same(root,path)&&!path.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new IOException("A private profile path escapes its owned folder.");
        NoReparse(path);
    }
    internal static void NoReparse(string path)
    {
        string? current=Path.GetFullPath(path);
        while(current is not null)
        {
            try
            {
                if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("Reparse-point storage is not supported by this private test.");
            }
            catch(FileNotFoundException) { }
            catch(DirectoryNotFoundException) { }
            current=Path.GetDirectoryName(current);
        }
    }
    internal static T ReadJson<T>(string path,int maximum=128*1024)
    {
        NoReparse(path);
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length>maximum)throw new IOException("Private metadata exceeds its supported size.");
        return JsonSerializer.Deserialize<T>(stream)??throw new IOException("Private metadata is empty.");
    }
    internal static void WriteAtomic<T>(string path,T value,Action? beforePublish=null)
    {
        NoReparse(path);
        string temp=path+".tmp";
        if(File.Exists(temp))throw new IOException("An interrupted metadata write was retained for review.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {
            JsonSerializer.Serialize(stream,value);stream.Flush(true);
        }
        beforePublish?.Invoke();
        File.Move(temp,path,true);
    }
    // Reads one of the two files that identify a profile. Text that is not valid JSON means the profile is damaged.
    private static T ReadProfileJson<T>(string path,string root,bool besideProgram)
    {
        try{return ReadJson<T>(path);}
        catch(JsonException){throw new ProfileProblemException(ProfileProblemKind.Damaged,root,besideProgram,"The saved profile files cannot be read.");}
    }
    internal static PrivateProfile Open(string selected,string? expectedId=null,Action? beforePublish=null,bool besideProgram=false)
    {
        string root=Full(selected);
        if(root.StartsWith(@"\\",StringComparison.Ordinal)||Same(root,Path.GetPathRoot(root)!))
            throw new IOException("Choose a new local private folder, not a drive or network root.");
        string legacy=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Afterline");
        if(Same(root,legacy)||root.StartsWith(Full(legacy)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new IOException("The existing Afterline profile cannot be adopted.");
        NoReparse(root);
        CheckPath(root,Path.Combine(root,".afterline-instance.lock"));
        string markerPath=Path.Combine(root,"private-profile.json");
        bool existing=File.Exists(markerPath);
        if(expectedId is not null&&!existing)throw new ProfileProblemException(ProfileProblemKind.Damaged,root,besideProgram,"The saved profile data is missing; no replacement was created.");
        if(!existing&&Directory.Exists(root)&&Directory.EnumerateFileSystemEntries(root).Any(path=>Path.GetFileName(path)!=".afterline-instance.lock"))
            throw new IOException("Choose a new empty folder. Existing data is not adopted.");
        if(!ProfileInstanceLease.TryAcquire(root,out var lease))throw new ProfileAlreadyRunningException(root);
        PrivateProfile? result=null;
        try
        {
            if(existing)
            {
                if(File.Exists(markerPath+".tmp"))throw new IOException("Interrupted private metadata was retained.");
                if(besideProgram)PrivateProfileLocator.RequireNotMoved(root);
                var marker=ReadProfileJson<Marker>(markerPath,root,besideProgram);
                if(marker.Version>2)throw new IOException("This profile was made by a newer Afterline. Update Afterline to open it; nothing was changed.");
                if((marker.Version!=1&&marker.Version!=2)||marker.Kind!="Afterline.Private.Lean.Test"||!Guid.TryParseExact(marker.ProfileId,"N",out _)||
                    !MarkerRootMatches(marker.Root,root,besideProgram)||(expectedId is not null&&marker.ProfileId!=expectedId))
                    throw new ProfileProblemException(ProfileProblemKind.Damaged,root,besideProgram,"Private profile identity or schema is unsupported.");
                if(marker.Version==2)ManualLabelProfileUpgrade.ValidateVersion2(markerPath,marker.ProfileId,root,besideProgram);
                result=new(root,marker.ProfileId,lease!,marker.Version,besideProgram);
                CheckPath(root,result.DataRoot);CheckPath(root,result.DefaultArchiveRoot);
                if(!Directory.Exists(result.DataRoot)||!Directory.Exists(result.DefaultArchiveRoot))throw new ProfileProblemException(ProfileProblemKind.Damaged,root,besideProgram,"Private storage is unavailable; no fallback was selected.");
                string config=Path.Combine(result.DataRoot,"lean-profile.json");
                if(File.Exists(config+".tmp"))throw new IOException("Interrupted private configuration was retained.");
                var settings=ReadProfileJson<Configuration>(config,root,besideProgram);
                if(settings.Version>1)throw new IOException("This profile was made by a newer Afterline. Update Afterline to open it; nothing was changed.");
                if(settings.Version!=1||settings.ProfileId!=marker.ProfileId||settings.Data!="Data"||settings.Chatlogs!="Chatlogs")
                    throw new ProfileProblemException(ProfileProblemKind.Damaged,root,besideProgram,"Private storage configuration is unsupported.");
            }
            else
            {
                if(Directory.EnumerateFileSystemEntries(root).Any(path=>Path.GetFileName(path)!=".afterline-instance.lock"))
                    throw new IOException("The new private folder changed before initialization.");
                result=new(root,Guid.NewGuid().ToString("N"),lease!,1,besideProgram);
                Directory.CreateDirectory(result.DataRoot);Directory.CreateDirectory(result.DefaultArchiveRoot);
                foreach(string folder in new[]{"Cache","Active Sessions","Recovery Backups","Diagnostics","Logs"})
                    Directory.CreateDirectory(Path.Combine(result.DataRoot,folder));
                WriteAtomic(Path.Combine(result.DataRoot,"lean-profile.json"),new Configuration(1,result.Id,"Data","Chatlogs"),beforePublish);
                WriteAtomic(markerPath,new Marker(1,"Afterline.Private.Lean.Test",result.Id,besideProgram?RelativeRoot:root),beforePublish);
                if(besideProgram)
                {
                    // Apply creates the Logs folder again and reports a problem as a warning, so a blocked Logs folder cannot fail the first start.
                    try{ArchiveRootPreference.EnsureBesideLogs(result);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
                }
            }
            if(existing||besideProgram)ArchiveRootPreference.Apply(result);
            PrivateProfilePreflight.Validate(result);
            return result;
        }
        catch {lease!.Dispose();throw;}
    }
    public void Dispose(){var lease=Interlocked.Exchange(ref _lease,null);lease?.Dispose();}
}

internal static class PrivateProfileRuntime
{
    private static PrivateProfile? _current;
    internal static PrivateProfile? Current => Volatile.Read(ref _current);
    internal static void Select(PrivateProfile profile)
    {
        if(!profile.OwnsLease||Interlocked.CompareExchange(ref _current,profile,null) is not null)
            throw new InvalidOperationException("Private runtime context can be selected only once with ownership.");
    }
    internal static void Release()=>Current?.Dispose();
}

internal static class PrivateProfileLocator
{
    internal sealed record Location(int Version,string ProfileId,string Root);
    internal const string BesideFolderName="Data";
    // New installs keep their private storage in the Data folder next to the program (no pointer file is written).
    internal static string BesideRoot(string appFolder)=>Path.Combine(PrivateProfile.Full(appFolder),BesideFolderName);
    internal static bool HasPointer(string locator)=>File.Exists(locator)||File.Exists(locator+".tmp");
    internal static bool BesideProfileExists(string appFolder)=>File.Exists(Path.Combine(BesideRoot(appFolder),"private-profile.json"));
    // Opens the profile that lives next to the program, creating it on a first launch. It never writes a pointer file.
    // True when the folder is only what an unfinished first setup leaves: no marker, and no file except Afterline's own configuration and temporary files.
    internal static bool IsOwnSkeleton(string root)
    {
        try
        {
            if(!Directory.Exists(root)||File.Exists(Path.Combine(root,"private-profile.json")))return false;
            var own=new HashSet<string>(StringComparer.OrdinalIgnoreCase){"lean-profile.json","lean-profile.json.tmp","private-profile.json.tmp",".afterline-instance.lock"};
            bool config=false;
            foreach(string file in Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories))
            {
                string name=Path.GetFileName(file);
                if(!own.Contains(name))return false;
                if(name.StartsWith("lean-profile.json",StringComparison.OrdinalIgnoreCase))config=true;
            }
            return config;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return false;}
    }
    // After a crash, a recovery checkpoint holds the old absolute paths. When the folder was moved meanwhile, say so plainly instead of the technical refusal.
    internal static void RequireNotMoved(string root)
    {
        string active=Path.Combine(root,"Data","Active Sessions"),record=Path.Combine(root,"Data","program-folder.json");
        if(!Directory.Exists(active)||!File.Exists(record))return;
        string old;
        try{old=PrivateProfile.ReadJson<JsonElement>(record,4096).GetProperty("Folder").GetString()??"";}
        catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException or KeyNotFoundException or InvalidOperationException){return;}
        string current=Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(root)!);
        if(old.Length==0||string.Equals(Path.TrimEndingDirectorySeparator(old),current,StringComparison.OrdinalIgnoreCase))return;
        string prefix=Path.EndsInDirectorySeparator(old)?old:old+Path.DirectorySeparatorChar;
        foreach(string state in Directory.EnumerateFiles(active,"*.state.json"))
        {
            JsonElement json;
            try{json=PrivateProfile.ReadJson<JsonElement>(state,4*1024*1024);}catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException){continue;}
            if(json.ValueKind!=JsonValueKind.Object||!json.TryGetProperty("ArchiveFile",out var file)||file.ValueKind!=JsonValueKind.String)continue;
            string? path=file.GetString();
            if(!string.IsNullOrEmpty(path)&&path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
                throw new IOException("Afterline stopped without closing and its folder was moved afterwards. Move the folder back to "+old+", start and close Afterline once, then move it again.");
        }
    }
    internal static PrivateProfile OpenBeside(string appFolder)
    {
        string root=BesideRoot(appFolder);
        if(!BesideProfileExists(appFolder)&&IsOwnSkeleton(root))
        {
            // A setup that stopped before it finished (power loss, disk full): it holds no user data, so it is started again.
            foreach(string entry in Directory.EnumerateFileSystemEntries(root).Where(path=>Path.GetFileName(path)!=".afterline-instance.lock").ToList())
            {
                if(Directory.Exists(entry))Directory.Delete(entry,true);else File.Delete(entry);
            }
        }
        if(!BesideProfileExists(appFolder)&&Directory.Exists(root)&&Directory.EnumerateFileSystemEntries(root).Any(path=>Path.GetFileName(path)!=".afterline-instance.lock"))
            throw new ProfileProblemException(ProfileProblemKind.Damaged,root,true,"A folder named Data next to Afterline is not Afterline's own. Move Afterline.exe and Afterline Studio.exe into their own folder, then start again.",false);
        return PrivateProfile.Open(root,null,null,true);
    }
    internal static PrivateProfile? Resolve(string locator,Func<string?> choose,Action? beforePublish=null)
    {
        PrivateProfile.NoReparse(locator);
        if(File.Exists(locator+".tmp"))throw new IOException("Interrupted private locator was retained; no fallback selected.");
        if(File.Exists(locator))
        {
            Location location;
            try{location=PrivateProfile.ReadJson<Location>(locator);}
            catch(JsonException){throw new ProfileProblemException(ProfileProblemKind.Damaged,"",false,"The Afterline location file cannot be read.");}
            if(location.Version!=1||!Guid.TryParseExact(location.ProfileId,"N",out _)||!Path.IsPathFullyQualified(location.Root))
                throw new IOException("Private locator is invalid or unsupported.");
            if(!Directory.Exists(location.Root))throw new ProfileProblemException(ProfileProblemKind.Missing,location.Root,false,"Private storage is unavailable; no replacement was created.");
            return PrivateProfile.Open(location.Root,location.ProfileId);
        }
        string? selected=choose();
        if(string.IsNullOrWhiteSpace(selected))return null;
        var profile=PrivateProfile.Open(selected);
        try {PrivateProfile.WriteAtomic(locator,new Location(1,profile.Id,profile.Root),beforePublish);return profile;}
        catch {profile.Dispose();throw;}
    }
}
