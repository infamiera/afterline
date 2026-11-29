// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
namespace Afterline.Services;

public sealed partial class FiveMDevToolsChatReader
{
    private readonly object _admissionGate=new();
    private long _admitted,_dequeued,_completed,_queuedRows,_flightRows;
    private bool _intakeSealed;
    private Task? _quiesce;
    internal string CutoffStatus {get;private set;}="Not requested";
    private volatile bool _quiescing;
    private string _streamId="";
    private long _streamSequence,_staleEvents,_lateEvents;
    private bool _streamGap,_cutoffUnconfirmed;
    internal long AdmittedEvents {get {lock(_admissionGate)return _admitted;}}
    internal long DequeuedEvents {get {lock(_admissionGate)return _dequeued;}}
    internal long LateEvents {get {lock(_admissionGate)return _lateEvents;}}
    internal long StaleEvents {get {lock(_admissionGate)return _staleEvents;}}
    internal long PendingEvents { get {lock(_admissionGate)return _admitted-_dequeued;} }
    internal long OutstandingEvents { get {lock(_admissionGate)return _admitted-_completed;} }
    internal long PendingRows { get {lock(_admissionGate)return _queuedRows+_flightRows;} }
    internal long CompletedEvents { get {lock(_admissionGate)return _completed;} }
    internal bool IntakeSealed { get {lock(_admissionGate)return _intakeSealed;} }
    private void Admit(ObservedChatSnapshot snapshot)
    {
        snapshot=NormalizeObserved(snapshot);
        lock(_admissionGate)
        {
            if(_intakeSealed){_lateEvents++;return;}
            if(_observedSnapshots.Writer.TryWrite(snapshot)){_admitted++;_queuedRows+=snapshot.AddedLines?.Count??0;}
            else if(_lagMode is not null)Interlocked.Increment(ref AfterlineLagDiagnostics.DroppedSnapshots);
        }
    }
    private void Dequeued(ObservedChatSnapshot snapshot)
    {
        lock(_admissionGate){_dequeued++;int rows=snapshot.AddedLines?.Count??0;_queuedRows-=rows;_flightRows+=rows;}
    }
    internal void CompleteObserved(ObservedChatSnapshot snapshot)
    {
        lock(_admissionGate){_completed++;_flightRows-=snapshot.AddedLines?.Count??0;}
    }
    internal ObservedChatSnapshot? TakeAccepted()
    {
        if(!_observedSnapshots.Reader.TryRead(out var snapshot))return null;
        Dequeued(snapshot);return snapshot;
    }
    private ObservedChatSnapshot NormalizeObserved(ObservedChatSnapshot snapshot)
    {
        var lines=snapshot.Lines.Where(line=>!string.IsNullOrWhiteSpace(line.Text)).Select(NormalizeCapturedLine).ToArray();
        var added=snapshot.AddedLines?.Where(line=>!string.IsNullOrWhiteSpace(line.Text)).Select(NormalizeCapturedLine).ToArray()??Array.Empty<Models.CapturedChatLine>();
        return snapshot with {Lines=lines,AddedLines=added};
    }
    internal Task QuiesceAsync()
    {
        lock(_admissionGate)return _quiesce??=QuiesceCoreAsync();
    }
    private async Task QuiesceCoreAsync()
    {
        _quiescing=true;CutoffStatus="Waiting for browser flush";
        await _connectionGate.WaitAsync();
        try { await RemoveObserverAsync(); }
        finally { _connectionGate.Release(); }
        // The receiver processes binding emissions preceding the cleanup reply
        // before completing its request. No disk work happens under this lock.
        lock(_admissionGate)_intakeSealed=true;
    }
}
