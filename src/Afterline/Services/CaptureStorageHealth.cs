// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
namespace Afterline.Services;

internal enum StorageArea
{
    Recovery, PrimarySave, Backup, ArchiveColors, CacheText, CacheColors,
    CachePreview, RawWrite, EventCheckpoint, SnapshotCheckpoint, RunRecord, Capture
}

internal sealed record StorageNotice(string Area,bool BlocksSaving,string Message);
internal sealed record StorageHealthSnapshot(long Revision,bool SaveConfirmed,string Capture,string Summary,StorageNotice[] Notices);

// Fixed-size, in-memory observations only. No timers, file probes, callbacks or
// exception/chat text. A component may clear only its own observed failure.
internal sealed class CaptureStorageHealth
{
    private readonly object _gate=new();
    private readonly string?[] _faults=new string?[Enum.GetValues<StorageArea>().Length];
    private long _revision;
    private bool _saveConfirmed;
    internal void Failed(StorageArea area,Exception error)
    {
        if(error is OperationCanceledException)return;
        string reason=area==StorageArea.Capture?"Waiting for a successful chat read.":error is UnauthorizedAccessException?"Access denied.":error is IOException?"Storage unavailable or busy.":"Operation failed.";
        lock(_gate){if(_faults[(int)area]==reason)return;_faults[(int)area]=reason;_revision++;}
    }
    internal void Succeeded(StorageArea area)
    {
        lock(_gate)
        {
            if(area==StorageArea.PrimarySave&&!_saveConfirmed){_saveConfirmed=true;_revision++;}
            if(_faults[(int)area] is null)return;
            _faults[(int)area]=null;_revision++;
        }
    }
    internal bool HasFailure(StorageArea area){lock(_gate)return _faults[(int)area] is not null;}
    internal StorageHealthSnapshot Snapshot(CaptureState state)
    {
        lock(_gate)
        {
            var notices=Enum.GetValues<StorageArea>().Where(area=>_faults[(int)area] is not null).Select(area=>
                new StorageNotice(area.ToString(),area is StorageArea.PrimarySave or StorageArea.Recovery,Message(area)+" "+_faults[(int)area])).ToArray();
            string capture=state switch {CaptureState.WaitingForFiveM=>"Waiting for FiveM.",CaptureState.WaitingForNui=>"Waiting for readable game chat.",CaptureState.ReconnectGrace=>"Waiting to reconnect.",CaptureState.Capturing=>"Chat capture active.",_=>"Capture stopped."};
            string summary=notices.Any(notice=>notice.BlocksSaving)?"Saving blocked. Keep existing files and review the notice below.":
                _saveConfirmed?"Last chat save confirmed.":"No chat save confirmed yet.";
            if(notices.Length>0&&!notices.Any(notice=>notice.BlocksSaving))summary+=" Some capture or recovery features need attention.";
            return new(_revision,_saveConfirmed,capture,summary,notices);
        }
    }
    private static string Message(StorageArea area)=>area switch
    {
        StorageArea.Recovery=>"Startup/recovery could not finish. Keep retained files; do not delete recovery data.",
        StorageArea.PrimarySave=>"Chat saving could not finish. Check the selected drive and write access; keep retained files.",
        StorageArea.Backup=>"Recovery backup could not be updated. Check storage access.",
        StorageArea.ArchiveColors=>"Saved log colors could not be updated. Text saving is tracked separately.",
        StorageArea.CacheText=>"Restart history could not be updated. Text saving is tracked separately.",
        StorageArea.CacheColors=>"Restart history colors could not be updated. Text saving is tracked separately.",
        StorageArea.CachePreview=>"Saved history preview is unavailable. Existing files were retained.",
        StorageArea.RawWrite=>"Pre-save recovery data could not be recorded. Check storage access.",
        StorageArea.EventCheckpoint=>"Event recovery checkpoint could not be updated. Keep recovery files for review.",
        StorageArea.SnapshotCheckpoint=>"Snapshot recovery checkpoint could not be updated. Keep recovery files for review.",
        StorageArea.RunRecord=>"The run record could not be saved. Keep recovery files for review.",
        _=>"Chat capture was interrupted. It will use its existing retry behavior."
    };
}
