// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Collections.Immutable;
using System.Text.Json.Nodes;

namespace Afterline.Studio;

internal sealed record ProjectSnapshot(Guid DocumentId, long Revision, string ManifestJson,
    ImmutableDictionary<string,ImmutableArray<byte>> Assets, string? Path, string? FileHash);

// Foundation envelope: preserves the complete legacy manifest, not a reduced DTO.
internal sealed class StudioDocument
{
    private readonly object _gate = new();
    private readonly Guid _id = Guid.NewGuid();
    private string _json;
    private ImmutableDictionary<string,ImmutableArray<byte>> _assets;
    private long _revision, _savedRevision;
    private string? _path, _hash;
    internal event Action? Changed;
    internal StudioDocument(string json, ImmutableDictionary<string,ImmutableArray<byte>>? assets=null,
        string? path=null,string? hash=null)
    {
        StudioProjectCodec.ValidateManifest(json);
        _json=json;_assets=assets??ImmutableDictionary<string,ImmutableArray<byte>>.Empty;
        _path=path;_hash=hash;
    }
    internal bool Dirty { get { lock(_gate)return _revision!=_savedRevision; } }
    internal long SavedRevision { get { lock(_gate)return _savedRevision; } }
    internal ProjectSnapshot Snapshot()
    { lock(_gate)return new(_id,_revision,_json,_assets,_path,_hash); }
    internal void Edit(Action<JsonObject> edit)
    {
        lock(_gate)
        {
            var next=JsonNode.Parse(_json)!.AsObject();edit(next);
            string json=next.ToJsonString();StudioProjectCodec.ValidateManifest(json);
            if(JsonNode.DeepEquals(JsonNode.Parse(_json),next))return;
            _json=json;_revision++;
        }
        Changed?.Invoke();
    }
    internal void Saved(ProjectSnapshot snapshot,string path,string hash)
    {
        lock(_gate)
        {
            if(snapshot.DocumentId!=_id)throw new InvalidOperationException("Wrong document save completion.");
            _path=path;_hash=hash;_savedRevision=snapshot.Revision;
            _assets=snapshot.Assets;
            if(_revision==snapshot.Revision)_json=snapshot.ManifestJson;
        }
        Changed?.Invoke();
    }
}
