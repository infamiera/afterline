// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Afterline.Services;

// Read-only before existing recovery mutators. This confines only the new
// private profile; it does not change the legacy damaged-state recovery policy.
internal static class PrivateProfilePreflight
{
    internal static void Validate(PrivateProfile profile)
    {
        if(!profile.OwnsLease)throw new IOException("Private profile ownership is required.");
        long recoveryBytes=0;
        void Budget(string path)
        {
            if(File.Exists(path))recoveryBytes+=new FileInfo(path).Length;
            if(recoveryBytes>128L*1024*1024)throw new IOException("Recovery exceeds the private test's aggregate startup budget; files retained for review.");
        }
        string data=profile.DataRoot,active=Path.Combine(data,"Active Sessions"),cache=Path.Combine(data,"Cache");
        foreach(string folder in new[]{data,active,cache,profile.DefaultArchiveRoot,Path.Combine(data,"Recovery Backups"),Path.Combine(data,"Diagnostics"),Path.Combine(data,"Logs")})
            PrivateProfile.CheckPath(profile.Root,folder);
        if(File.Exists(Path.Combine(data,"settings.json")))throw new IOException("Ordinary Afterline settings are not accepted in a private profile.");
        foreach(string file in Directory.EnumerateFileSystemEntries(cache))
        {
            PrivateProfile.CheckPath(cache,file);
            if(file.EndsWith(".tmp",StringComparison.OrdinalIgnoreCase)||file.EndsWith(".recovering",StringComparison.OrdinalIgnoreCase))
                throw new IOException("Temporary cache data was retained for review.");
        }
        string[] states=Directory.GetFiles(active,"*.state.json");
        if(states.Length>1000)throw new IOException("Too many recovery checkpoints require review.");
        foreach(string file in Directory.EnumerateFiles(active))
        {
            PrivateProfile.CheckPath(active,file);
            if(file.EndsWith(".state.json.tmp",StringComparison.OrdinalIgnoreCase))throw new IOException("Temporary session state was retained for review.");
            if(file.Contains(".append.json",StringComparison.OrdinalIgnoreCase))
            {
                string state=file[..file.IndexOf(".append.json",StringComparison.OrdinalIgnoreCase)];
                if(!File.Exists(state))throw new IOException("An append record has no checkpoint; files retained.");
            }
        }
        foreach(string statePath in states)
        {
            Budget(statePath);
            var state=PrivateProfile.ReadJson<JsonElement>(statePath,4*1024*1024);
            ManualArchivePolicy.ValidateCheckpoint(profile,state);
            DateTime started=Required(state,"StartedAt").GetDateTime();
            if(started==default||Required(state,"MessageCount").GetInt32()<0)throw new IOException("Invalid session checkpoint retained.");
            string archive=Required(state,"ArchiveFile").GetString()??"";
            string backup=Required(state,"BackupFile").GetString()??"";
            if(!Path.IsPathFullyQualified(archive)||!Path.IsPathFullyQualified(backup))throw new IOException("Recovery targets are not absolute.");
            PrivateProfile.CheckPath(profile.ArchiveRoot,archive);
            PrivateProfile.CheckPath(Path.Combine(data,"Recovery Backups"),backup);
            profile.CheckOwnedPath(ChatColorSidecarService.GetSidecarPath(archive));
            PrivateProfile.CheckPath(profile.Root,ChatColorSidecarService.GetSidecarPath(backup));
            if(File.Exists(backup+".recovering"))throw new IOException("Interrupted backup reconciliation was retained for review.");
            LimitFile(archive,64*1024*1024);LimitFile(backup,64*1024*1024);
            Budget(archive);Budget(backup);
            RequireArray(state,"LastVisibleSnapshot");RequireArray(state,"RecentCaptureEventIds");
            string prepared=statePath+".append.json",temporary=prepared+".tmp";
            if(File.Exists(prepared)&&File.Exists(temporary))throw new IOException("Conflicting prepared records retained.");
            if(File.Exists(prepared)||File.Exists(temporary))
            {
                Budget(File.Exists(prepared)?prepared:temporary);
                var envelope=PrivateProfile.ReadJson<JsonElement>(File.Exists(prepared)?prepared:temporary,8*1024*1024);
                string payload=Required(envelope,"Payload").GetString()??"";
                if(Required(envelope,"Version").GetInt32()!=1||
                    Required(envelope,"Sha256").GetString()!=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))))
                    throw new IOException("Prepared append checksum/schema is invalid.");
                var intent=JsonSerializer.Deserialize<CaptureAppendIntent>(payload)??throw new IOException("Empty prepared append.");
                if(intent.SessionStartedAt!=started||string.IsNullOrWhiteSpace(intent.EventId)||intent.MessageCount<1||
                    intent.Archive is null||!PrivateProfile.Same(intent.Archive.Path,archive)||
                    (intent.Backup is not null&&!PrivateProfile.Same(intent.Backup.Path,backup))||
                    (intent.Colors is not null&&!PrivateProfile.Same(intent.Colors.Path,ChatColorSidecarService.GetSidecarPath(archive))))
                    throw new IOException("Prepared append targets do not match the owned checkpoint.");
                foreach(var target in intent.Targets())
                {
                    profile.CheckOwnedPath(target.Path);
                    if(target.Offset<0||target.Bytes is null||target.Bytes.Length==0||target.Bytes.Length>2*1024*1024||
                        target.PrefixHash is null||target.TailHash is null)throw new IOException("Invalid prepared append boundary.");
                }
            }
        }
        foreach(string file in new[]{"raw-capture.json","raw-capture.previous.json","capture-run.json","event-capture.jsonl"})
        {
            string path=Path.Combine(cache,file);PrivateProfile.CheckPath(cache,path);
            if(File.Exists(path+".tmp"))throw new IOException("Temporary raw state was retained for review.");
            LimitFile(path,16*1024*1024);
            Budget(path);
        }
        CaptureRunManifest? manifest=null;
        string manifestPath=Path.Combine(cache,"capture-run.json");
        if(File.Exists(manifestPath))
        {
            manifest=PrivateProfile.ReadJson<CaptureRunManifest>(manifestPath);
            if(!Guid.TryParseExact(manifest.RunId,"N",out _)||manifest.StartedAt==default)throw new IOException("Invalid run manifest retained.");
        }
        var rawFiles=new[]{Path.Combine(cache,"raw-capture.json"),Path.Combine(cache,"raw-capture.previous.json")}
            .Concat(Directory.EnumerateFiles(Path.Combine(data,"Recovery Backups"),"Raw Capture [*].json")).ToArray();
        if(rawFiles.Length>1000)throw new IOException("Too many raw recovery files require review.");
        foreach(string path in rawFiles)
        {
            PrivateProfile.CheckPath(profile.Root,path);LimitFile(path,16*1024*1024);
            if(!path.StartsWith(cache+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))Budget(path);
            if(!File.Exists(path))continue;
            var raw=PrivateProfile.ReadJson<RawCaptureSnapshot>(path,16*1024*1024);
            ManualArchivePolicy.ValidateRaw(profile,raw.ManualArchiveLabel,raw.ServerKey);
            if(raw.Lines is null||raw.StyledLines is null||raw.Lines.Any(line=>line is null)||
                raw.StyledLines.Any(line=>line is null||line.Text is null||line.ColorRuns is null||line.ColorRuns.Any(run=>run is null)))
                throw new IOException("Invalid raw capture retained.");
        }
        string journal=Path.Combine(cache,"event-capture.jsonl");
        if(File.Exists(journal))
        {
            var observed=new Dictionary<string,CaptureEventJournalRecord>(StringComparer.Ordinal);
            var processed=new HashSet<string>(StringComparer.Ordinal);int count=0;
            foreach(string line in File.ReadLines(journal))
            {
                if(string.IsNullOrWhiteSpace(line))continue;
                if(++count>100000||line.Length>2*1024*1024)throw new IOException("Recovery journal exceeds its supported budget.");
                var record=JsonSerializer.Deserialize<CaptureEventJournalRecord>(line)??throw new IOException("Empty event record.");
                if(!Enum.IsDefined(record.Kind)||string.IsNullOrWhiteSpace(record.EventId)||record.Lines is null||
                    record.Lines.Any(row=>row is null||row.Text is null||row.ColorRuns is null||row.ColorRuns.Any(run=>run is null)))
                    throw new IOException("Damaged event record retained.");
                ManualArchivePolicy.ValidateRaw(profile,record.ManualArchiveLabel,record.ServerKey);
                if(record.Kind==CaptureEventRecordKind.Observed)observed[record.EventId]=record;
                else processed.Add(record.EventId);
            }
            foreach(var pending in observed.Values.Where(record=>!processed.Contains(record.EventId)))
                if(manifest is null||manifest.CleanShutdown||pending.RunId!=manifest.RunId)
                    throw new IOException("Unassigned pending recovery events require review.");
        }
    }
    private static void LimitFile(string path,long maximum)
    {
        if(File.Exists(path)&&new FileInfo(path).Length>maximum)throw new IOException("Mandatory recovery data exceeds its supported budget; files retained.");
    }
    private static JsonElement Required(JsonElement value,string name)
        =>value.TryGetProperty(name,out var result)?result:throw new IOException("Incomplete recovery checkpoint retained.");
    private static void RequireArray(JsonElement value,string name)
    {
        var array=Required(value,name);
        if(array.ValueKind!=JsonValueKind.Array||array.GetArrayLength()>10000||
            array.EnumerateArray().Any(item=>item.ValueKind!=JsonValueKind.String))
            throw new IOException("Invalid recovery checkpoint array retained.");
    }
}
