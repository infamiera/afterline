// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Security.Cryptography;
using System.Text.Json;
namespace Afterline.Services;

// Called only after explicit next-launch consent and recovered pre-live quiescence.
// Existing recovery must finish before the version marker can be replaced.
internal static class ManualLabelProfileUpgrade
{
    internal sealed class Prepared
    {
        internal PrivateProfile Owner {get;}
        internal string MarkerHash {get;}
        internal Prepared(PrivateProfile owner,string hash){Owner=owner;MarkerHash=hash;}
    }
    internal sealed record Version2Marker(int Version,string Kind,string ProfileId,string Root,string StoragePolicy,int PreviousVersion,string PreviousMarkerSha256,DateTimeOffset EnabledAtUtc);
    internal static Prepared Prepare(PrivateProfile profile)
    {
        ValidateQuiescent(profile);
        return new(profile,Hash(ReadOriginal(profile)));
    }
    internal static void Commit(Prepared prepared,bool explicitConsent,Action? beforePublish=null)
    {
        if(!explicitConsent)throw new InvalidOperationException("Explicit profile upgrade approval is required.");
        var profile=prepared.Owner;ValidateQuiescent(profile);
        if(Hash(ReadOriginal(profile))!=prepared.MarkerHash)throw new IOException("Profile metadata changed after upgrade preparation; retained for review.");
        string marker=Path.Combine(profile.Root,"private-profile.json");
        var next=new Version2Marker(2,"Afterline.Private.Lean.Test",profile.Id,profile.BesideProgram?PrivateProfile.RelativeRoot:profile.Root,"manual-labels-v1",1,prepared.MarkerHash,DateTimeOffset.UtcNow);
        PrivateProfile.WriteAtomic(marker,next,()=>
        {
            beforePublish?.Invoke();
            // Do not replace changed primary evidence after writing the temporary marker.
            if(!profile.OwnsLease||Hash(ReadOriginal(profile))!=prepared.MarkerHash)throw new IOException("Profile ownership or metadata changed during upgrade.");
            ValidateRecoveryEmpty(profile);
        });
        profile.RecordVersion2Commit();
    }
    internal static void ValidateVersion2(string path,string id,string root,bool besideProgram=false)
    {
        var marker=PrivateProfile.ReadJson<JsonElement>(path,16384);
        var names=new HashSet<string>(new[]{"Version","Kind","ProfileId","Root","StoragePolicy","PreviousVersion","PreviousMarkerSha256","EnabledAtUtc"},StringComparer.Ordinal);
        foreach(var item in marker.EnumerateObject())if(!names.Remove(item.Name))throw new IOException("Unsupported version-2 marker fields.");
        if(names.Count!=0||marker.GetProperty("Version").GetInt32()!=2||marker.GetProperty("Kind").GetString()!="Afterline.Private.Lean.Test"||marker.GetProperty("ProfileId").GetString()!=id||!PrivateProfile.MarkerRootMatches(marker.GetProperty("Root").GetString()!,root,besideProgram)||marker.GetProperty("StoragePolicy").GetString()!="manual-labels-v1"||marker.GetProperty("PreviousVersion").GetInt32()!=1||!System.Text.RegularExpressions.Regex.IsMatch(marker.GetProperty("PreviousMarkerSha256").GetString()??"",@"^[A-F0-9]{64}$")||marker.GetProperty("EnabledAtUtc").GetDateTimeOffset()==default)
            throw new IOException("Unsupported version-2 storage policy.");
    }
    private static string Hash(byte[] value)=>Convert.ToHexString(SHA256.HashData(value));
    private static byte[] ReadOriginal(PrivateProfile profile)
    {
        string marker=Path.Combine(profile.Root,"private-profile.json");PrivateProfile.CheckPath(profile.Root,marker);
        using var stream=new FileStream(marker,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length>16384)throw new IOException("Profile marker exceeds the upgrade budget.");
        using var memory=new MemoryStream();stream.CopyTo(memory);byte[] bytes=memory.ToArray();
        using var document=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=4});var root=document.RootElement;
        var names=new HashSet<string>(new[]{"Version","Kind","ProfileId","Root"},StringComparer.Ordinal);
        foreach(var property in root.EnumerateObject())if(!names.Remove(property.Name))throw new IOException("Unexpected profile marker fields retained.");
        if(names.Count!=0||root.GetProperty("Version").GetInt32()!=1||root.GetProperty("Kind").GetString()!="Afterline.Private.Lean.Test"||root.GetProperty("ProfileId").GetString()!=profile.Id||!PrivateProfile.MarkerRootMatches(root.GetProperty("Root").GetString()!,profile.Root,profile.BesideProgram))
            throw new IOException("Profile marker does not match this version-1 owner.");
        return bytes;
    }
    private static void ValidateQuiescent(PrivateProfile profile)
    {
        if(!profile.OwnsLease)throw new IOException("Profile ownership is required for upgrade.");
        string marker=Path.Combine(profile.Root,"private-profile.json");PrivateProfile.CheckPath(profile.Root,marker);
        if(File.Exists(marker+".tmp"))throw new IOException("An interrupted profile upgrade is retained for review.");
        PrivateProfilePreflight.Validate(profile);ReadOriginal(profile);ValidateRecoveryEmpty(profile);
    }
    private static void ValidateRecoveryEmpty(PrivateProfile profile)
    {
        // An upgrade coordinator must finish old recovery and close its run first.
        // This intentionally refuses an active startup/capture run as well.
        foreach(string name in new[]{"Active Sessions","Recovery Backups"})
        {
            string folder=Path.Combine(profile.DataRoot,name);PrivateProfile.CheckPath(profile.Root,folder);
            if(Directory.EnumerateFileSystemEntries(folder).Any())throw new IOException("Finish recovery before upgrading this profile.");
        }
        string cache=Path.Combine(profile.DataRoot,"Cache"),run=Path.Combine(cache,"capture-run.json");PrivateProfile.CheckPath(profile.Root,run);
        if(File.Exists(run)&&!PrivateProfile.ReadJson<CaptureRunManifest>(run).CleanShutdown)throw new IOException("Close the active run before upgrading this profile.");
        string events=Path.Combine(cache,"event-capture.jsonl");PrivateProfile.CheckPath(profile.Root,events);
        if(File.Exists(events)&&new FileInfo(events).Length!=0)throw new IOException("Finish event-journal cleanup before upgrading this profile.");
        foreach(string name in new[]{"raw-capture.json","raw-capture.previous.json"})
        {
            string path=Path.Combine(cache,name);PrivateProfile.CheckPath(profile.Root,path);
            if(!File.Exists(path))continue;
            var raw=PrivateProfile.ReadJson<RawCaptureSnapshot>(path);
            if(raw.ProcessedAt is null&&(raw.Lines.Count>0||raw.StyledLines.Count>0))throw new IOException("Finish raw recovery before upgrading this profile.");
        }
    }
}
