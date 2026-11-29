// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Collections.Immutable;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Afterline.Studio;

internal sealed record ProjectLimits(long MaxBytes=512L*1024*1024,int MaxEntries=4096,int ManifestBytes=16*1024*1024);

internal static class StudioProjectCodec
{
    internal static void ValidateManifest(string json)
    {
        using var document=JsonDocument.Parse(json,new JsonDocumentOptions{MaxDepth=64});
        void Unique(JsonElement element)
        {
            if(element.ValueKind==JsonValueKind.Object)
            {var names=new HashSet<string>(StringComparer.Ordinal);foreach(var field in element.EnumerateObject()){if(!names.Add(field.Name))throw new InvalidDataException("Duplicate project field.");Unique(field.Value);}}
            else if(element.ValueKind==JsonValueKind.Array)foreach(var child in element.EnumerateArray())Unique(child);
        }
        Unique(document.RootElement);
        if(document.RootElement.ValueKind!=JsonValueKind.Object || !document.RootElement.TryGetProperty("FormatVersion",out var version) || !version.TryGetInt32(out int number) || number!=1)
            throw new InvalidDataException("Unsupported project format; original retained.");
    }
    private static void EntryName(string name)
    {
        if(name.Length==0||name.StartsWith('/')||name.Contains('\\')||name.Contains(':')||(name.EndsWith('/')?name[..^1]:name).Split('/').Any(p=>p is ".." or "." or ""))
            throw new InvalidDataException("Invalid project entry name.");
    }
    internal static void ProjectPath(string path)
    {
        if(!string.Equals(Path.GetExtension(path),".afterlineproj",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Project writes/imports require .afterlineproj; chat logs are not project targets.");
    }
    internal static string HashFile(string path)
    {using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);return Convert.ToHexString(SHA256.HashData(file));}
    internal static StudioDocument Load(string path,ProjectLimits? limits=null,CancellationToken token=default,bool requireProjectExtension=true)
    {
        limits??=new();path=Path.GetFullPath(path);if(requireProjectExtension)ProjectPath(path);token.ThrowIfCancellationRequested();
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(file.Length>limits.MaxBytes)throw new InvalidDataException("Project exceeds the configured file budget.");
        string hash=Convert.ToHexString(SHA256.HashData(file));file.Position=0;
        using var zip=new ZipArchive(file,ZipArchiveMode.Read);
        if(zip.Entries.Count>limits.MaxEntries)throw new InvalidDataException("Too many project entries.");
        long total=0;var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var assets=ImmutableDictionary.CreateBuilder<string,ImmutableArray<byte>>(StringComparer.Ordinal);
        string? json=null;
        foreach(var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();EntryName(entry.FullName);
            if(!names.Add(entry.FullName))throw new InvalidDataException("Duplicate/ambiguous project entry.");
            if(entry.Length<0||entry.Length>limits.MaxBytes-total)throw new InvalidDataException("Expanded project exceeds budget.");
            total+=entry.Length;
            if(entry.FullName=="project.json"&&entry.Length>limits.ManifestBytes)throw new InvalidDataException("Manifest exceeds budget.");
            // Deflate cannot expand more than about 1032:1, so a larger claimed size is a lie; refuse it
            // before allocating the exact-size buffer.
            if(entry.Length>entry.CompressedLength*1100L+64)throw new InvalidDataException("Entry length mismatch.");
            using var input=entry.Open();var data=new byte[entry.Length];int filled=0,count;
            while(filled<data.Length&&(count=input.Read(data,filled,Math.Min(81920,data.Length-filled)))!=0){token.ThrowIfCancellationRequested();filled+=count;}
            if(filled!=data.Length)throw new InvalidDataException("Truncated project entry.");
            if(input.ReadByte()!=-1)throw new InvalidDataException("Entry length mismatch.");
            if(entry.FullName=="project.json")json=new UTF8Encoding(false,true).GetString(data);
            else assets.Add(entry.FullName,System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(data)); // adopts the array, no copy
        }
        if(json is null)throw new InvalidDataException("Missing project.json.");
        ValidateManifest(json);return new(json,assets.ToImmutable(),path,hash);
    }
    // PNG, GIF and JPEG data is already compressed: deflating it again costs a lot of time for no size gain, so those entries are stored
    // (deflate "no compression"). Everything else, including the manifest, is still compressed. Readers handle both the same way.
    private static CompressionLevel LevelFor(string name)
    {
        string ext=Path.GetExtension(name);
        return ext.Equals(".png",StringComparison.OrdinalIgnoreCase)||ext.Equals(".gif",StringComparison.OrdinalIgnoreCase)||ext.Equals(".jpg",StringComparison.OrdinalIgnoreCase)||ext.Equals(".jpeg",StringComparison.OrdinalIgnoreCase)
            ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
    }
    internal static void Write(ProjectSnapshot snapshot,string temporary,CancellationToken token,ProjectLimits? limits=null)
    {
        limits??=new();ValidateManifest(snapshot.ManifestJson);
        byte[] manifest=Encoding.UTF8.GetBytes(snapshot.ManifestJson);long total=manifest.Length;
        if(manifest.Length>limits.ManifestBytes||total>limits.MaxBytes||snapshot.Assets.Count+1>limits.MaxEntries)throw new InvalidDataException("Output project exceeds configured budget.");
        foreach(var asset in snapshot.Assets){if(asset.Value.Length>limits.MaxBytes-total)throw new InvalidDataException("Expanded output exceeds budget.");total+=asset.Value.Length;}
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase){"project.json"};
        foreach(var asset in snapshot.Assets){EntryName(asset.Key);if(!names.Add(asset.Key))throw new InvalidDataException("Duplicate/ambiguous output entry.");}
        using var file=new FileStream(temporary,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None);
        using(var zip=new ZipArchive(file,ZipArchiveMode.Create,true))
        {
            void Put(string name,ReadOnlySpan<byte> bytes){EntryName(name);token.ThrowIfCancellationRequested();using var output=zip.CreateEntry(name,LevelFor(name)).Open();output.Write(bytes);}
            Put("project.json",manifest);
            foreach(var asset in snapshot.Assets){if(asset.Key=="project.json")throw new InvalidDataException("Reserved manifest asset.");Put(asset.Key,asset.Value.AsSpan());}
        }
        if(file.Length>limits.MaxBytes)throw new InvalidDataException("Compressed output exceeds budget.");
        file.Flush(true);
    }
}

internal sealed class StudioSaveCoordinator
{
    internal Func<Task>? BeforeWriteForTest;
    internal Func<Task>? AfterDestinationCheckForTest;
    internal Action? AfterReplacementForTest;
    private readonly SemaphoreSlim _gate=new(1,1);
    private readonly ProjectLimits _limits;
    internal StudioSaveCoordinator(ProjectLimits? limits=null)=>_limits=limits??new();
    internal async Task SaveAsync(StudioDocument document,string path,bool allowOverwrite=false,CancellationToken token=default,Action? beforePublish=null,ProjectSnapshot? preparedSnapshot=null)
    {
        path=Path.GetFullPath(path);StudioProjectCodec.ProjectPath(path);await _gate.WaitAsync(token);
        try
        {
            var snapshot=preparedSnapshot??document.Snapshot();
            var currentDocument=document.Snapshot();
            if(snapshot.DocumentId!=currentDocument.DocumentId||snapshot.Revision>currentDocument.Revision)throw new InvalidOperationException("Wrong document snapshot.");
            if(snapshot.Revision<document.SavedRevision)throw new IOException("A newer document revision was already saved; stale snapshot refused.");
            string? initial=File.Exists(path)?StudioProjectCodec.HashFile(path):null;
            bool same=snapshot.Path is not null&&string.Equals(snapshot.Path,path,StringComparison.OrdinalIgnoreCase);
            // A prepared UI snapshot may have waited behind this document's own
            // save. Use its latest acknowledged origin after acquiring the gate.
            string? expected=same&&string.Equals(currentDocument.Path,path,StringComparison.OrdinalIgnoreCase)
                ? currentDocument.FileHash : snapshot.FileHash;
            if(same && initial!=expected)throw new IOException("Project changed on disk; save conflict retained.");
            if(!same&&initial is not null&&!allowOverwrite)throw new IOException("Explicit overwrite approval required.");
            string temp=path+".studio-writing";
            if(File.Exists(temp))throw new IOException("Interrupted project write retained for review.");
            if(BeforeWriteForTest is not null)await BeforeWriteForTest();
            await Task.Run(()=>StudioProjectCodec.Write(snapshot,temp,token,_limits),token);
            token.ThrowIfCancellationRequested();beforePublish?.Invoke();token.ThrowIfCancellationRequested();
            string publishedHash=StudioProjectCodec.HashFile(temp);
            string? current=File.Exists(path)?StudioProjectCodec.HashFile(path):null;
            if(current!=initial)throw new IOException("Project changed during saving; primary and temporary retained.");
            if(AfterDestinationCheckForTest is not null)await AfterDestinationCheckForTest();
            // Keep the exact displaced file until publication has been checked.
            // This is preservation and conflict detection, not compare-and-swap.
            string? displaced=initial is null?null:path+".studio-displaced-"+Guid.NewGuid().ToString("N")+".afterlineproj";
            try
            {
                if(displaced is null)File.Move(temp,path,false);
                else File.Replace(temp,path,displaced);
                AfterReplacementForTest?.Invoke();
                if(displaced is not null && StudioProjectCodec.HashFile(displaced)!=initial)
                    throw new IOException("A late external project change was preserved in "+displaced);
                if(StudioProjectCodec.HashFile(path)!=publishedHash)
                    throw new IOException("Project changed immediately after publication.");
            }
            catch(Exception publicationError) when(publicationError is IOException or UnauthorizedAccessException)
            {
                // Replacement may already have consumed the original temp. Preserve
                // the attempted snapshot as a separate project; never roll back over
                // another writer or discard the displaced version automatically.
                try
                {
                    if(!File.Exists(temp))StudioProjectCodec.Write(snapshot,temp,CancellationToken.None,_limits);
                }
                catch(Exception retentionError) when(retentionError is IOException or UnauthorizedAccessException)
                {
                    throw new IOException("Save publication needs review. Displaced file: "+(displaced??"none")+
                        "; attempted snapshot could not be retained at "+temp+". Keep the open project.",
                        new AggregateException(publicationError,retentionError));
                }
                throw new IOException("Save conflict or publication failure; keep the open project. Attempted snapshot: "+temp+
                    "; displaced file (if created): "+(displaced??"none")+". Save a separate copy for review.",publicationError);
            }
            document.Saved(snapshot,path,publishedHash);
            if(displaced is not null)
            {
                // Retire only our verified, unchanged pre-save copy. Keep anything
                // uncertain; successful autosaves must not accumulate full projects.
                try
                {
                    using var prior=new FileStream(displaced,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
                    if(Convert.ToHexString(SHA256.HashData(prior))==initial)File.Delete(displaced);
                }
                catch(Exception cleanupError) when(cleanupError is IOException or UnauthorizedAccessException){ }
            }
        }
        finally{_gate.Release();}
    }
}
