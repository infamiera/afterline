// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Afterline.Models;

namespace Afterline.Services;

internal sealed record AfterlineProductionSnapshot(string State,bool WaitingForIdentity,long ChatRows,long DeliveredRows,
    int JournalRows,int Retained,int PendingSnapshots,long ProcessChecks,long Retries,long MetadataRetries,
    string LastRetryType,double LastRetryDelaySeconds,bool Closed,string ServerLabel,string? ActiveFile,
    long RestoredRows,long RecoveredRows,string RestoreStatus,StorageHealthSnapshot Storage,long AcceptedEvents,long DequeuedEvents,long CompletedEvents,long OutstandingEvents,long PendingRows,bool Finishing,long StaleEvents,long LateEvents,string CutoffStatus);

// This session uses normal admission/retry/persistence, not AfterlineLagRunner.
// Only the profile, settings storage, outer UI and optional test dependencies differ.
internal sealed class AfterlineLagProductionSession
{
    private readonly object _gate=new();
    private readonly CaptureCoordinator _capture;
    private readonly FiveMDevToolsChatReader _reader;
    private readonly SessionJournal _journal;
    private readonly List<CapturedChatLine> _rows=new();
    private Task? _start,_stop;
    private long _chatRows,_delivered,_checks,_retries,_metadataRetries;
    private string _lastRetry="";
    private long _lastDelayTicks;
    private bool _closed;
    internal string Root {get;}
    internal bool Synthetic {get;}
    internal CaptureCoordinator Capture => _capture;
    internal SessionJournal Journal => _journal;
    internal AppSettings Settings {get;}
    internal CaptureStorageHealth Health {get;}=new();
    internal PrivateProfile? PrivateProfile {get;}
    internal bool IsPrivate => PrivateProfile is not null;
    internal ManualLabelPreference.Loaded? LabelChoice {get;}
    internal string? LaunchManualLabel {get;private set;}
    internal string LabelWarning => LabelChoice?.Warning ?? "";
    internal bool LiveStarted {get;private set;}
    internal IReadOnlyList<ChatEntry> RestoredEntries {get;private set;}=Array.Empty<ChatEntry>();
    internal Func<IReadOnlyList<ChatEntry>,CancellationToken,Task>? RestoreView;
    private readonly List<ChatEntry> _recoveredEntries=new();
    private long _recoveredChatRows;
    private string _restoreStatus="Not requested";
    internal AfterlineLagProductionSession(string root,Uri? fixture=null,Func<bool>? presence=null,PrivateProfile? privateProfile=null)
    {
        PrivateProfile=privateProfile;
        if(privateProfile is not null&&(!ReferenceEquals(PrivateProfileRuntime.Current,privateProfile)||!privateProfile.OwnsLease))
            throw new InvalidOperationException("An owned selected private context is required.");
        if(AfterlineLagDiagnostics.ProfileRoot is null&&privateProfile is null)throw new InvalidOperationException("An isolated diagnostic profile is required.");
        Root=Path.GetFullPath(root);
        if(Root!=Path.GetFullPath(AppPaths.LocalDataRoot)||!Directory.Exists(Root)||File.Exists(AppPaths.SettingsFile))
            throw new InvalidOperationException("Use the selected fresh diagnostic profile, without settings.");
        if((fixture is null)!=(presence is null))throw new ArgumentException("A fixture endpoint and synthetic presence must be paired.");
        if(fixture is not null && (!fixture.IsLoopback||fixture.Port==13172||fixture.AbsolutePath!="/json"))throw new ArgumentException("Unsafe production fixture.");
        Synthetic=fixture is not null;
        LabelChoice=privateProfile is null?null:ManualLabelPreference.Load(privateProfile);
        LaunchManualLabel=privateProfile?.StorageVersion==2?LabelChoice?.Value?.Label:null;
        _journal=new SessionJournal(DiagnosticLogger.Warn,strictRecovery:IsPrivate,health:Health,manualPolicy:privateProfile is null?null:ManualArchivePolicy.Create(privateProfile,LaunchManualLabel));
        var settings=new AppSettings{ArchiveRoot=privateProfile?.ArchiveRoot??Path.Combine(Root,"Archive"),AutoDetectFiveM=true,AutoCapture=true,
            StartWithWindows=false,EnableFiveMScreenshotCapture=false};
        Settings=settings;
        _reader=new FiveMDevToolsChatReader(AfterlineLagMode.Parse("production"),fixture);
        Func<bool> detect=presence??FiveMProcessService.IsRunning;
        _capture=new CaptureCoordinator(_journal,()=>settings,null,_reader,()=>{Interlocked.Increment(ref _checks);return detect();},health:Health);
        _capture.AutomaticRetryScheduled+=(type,delay)=>{
            Interlocked.Increment(ref _retries);
            if(type==nameof(ServerIdentityUnavailableException))Interlocked.Increment(ref _metadataRetries);
            Volatile.Write(ref _lastRetry,type);Interlocked.Exchange(ref _lastDelayTicks,delay.Ticks);
        };
        _capture.MessageCaptured+=(_,entry)=>{
            Interlocked.Increment(ref _delivered);
            if(IsPrivate&&!LiveStarted)
            {
                if(!entry.IsSystemMessage)Interlocked.Increment(ref _recoveredChatRows);
                _recoveredEntries.Add(entry);if(_recoveredEntries.Count>5000)_recoveredEntries.RemoveAt(0);
            }
            else if(!entry.IsSystemMessage)Interlocked.Increment(ref _chatRows);
            lock(_gate){_rows.Add(new CapturedChatLine(entry.Text,entry.CapturedColorRuns));if(_rows.Count>5000)_rows.RemoveRange(0,_rows.Count-5000);}
        };
    }
    internal Task StartAsync(){lock(_gate){if(_stop is not null)throw new InvalidOperationException("Session already stopped.");return _start??=StartCoreAsync();}}
    private async Task StartCoreAsync()
    {
        try
        {
            if(IsPrivate)await _capture.StartAsync(PreparePrivateViewAsync,true);else await _capture.StartAsync(_=>{LiveStarted=true;return Task.CompletedTask;},false);
            Health.Succeeded(StorageArea.Recovery);
        }
        catch(Exception ex) when(ex is not OperationCanceledException){Health.Failed(StorageArea.Recovery,ex);throw;}
    }
    private async Task PreparePrivateViewAsync(CancellationToken token)
    {
        if (PrivateProfile is {StorageVersion:1} profile && LabelChoice?.Value is {Label:not null} choice)
        {
            await _capture.CompleteRecoveryForLabelUpgradeAsync(() =>
            {
                var prepared=ManualLabelProfileUpgrade.Prepare(profile);
                if (prepared.MarkerHash!=choice.UpgradeMarkerSha256) throw new IOException("Saved label consent no longer matches this profile. Save it again after review.");
                ManualLabelProfileUpgrade.Commit(prepared,true);
                LaunchManualLabel=choice.Label;
                _journal.ConfigureManualPolicy(ManualArchivePolicy.Create(profile,choice.Label));
            },token);
        }
        IReadOnlyList<ChatEntry> restored=_recoveredEntries.ToArray();
        _restoreStatus=restored.Count>0?"Recovered saved chat":"No saved chat";
        if(File.Exists(AppPaths.LastSessionCacheFile))
        {
            try
            {
                var snapshot=await LeanLogReaderLoader.LoadAsync(AppPaths.LastSessionCacheFile,token);
                restored=snapshot.Rows.Where(row=>!row.RawLine.StartsWith("[AFTERLINE LAST SESSION:",StringComparison.OrdinalIgnoreCase))
                    .TakeLast(5000).Select(row=>row.Entry).ToArray();
                _restoreStatus="Restored saved chat · "+snapshot.ColorStatus;
                Health.Succeeded(StorageArea.CachePreview);
            }
            catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException)
            { _restoreStatus="Cache preview unavailable; saved files retained"; Health.Failed(StorageArea.CachePreview,ex); }
        }
        if(RestoreView is not null)await RestoreView(restored,token);
        token.ThrowIfCancellationRequested();
        RestoredEntries=restored;
        LiveStarted=true;
    }
    internal Task StopAsync(){lock(_gate){if(_stop?.IsFaulted==true)_stop=null;return _stop??=StopCoreAsync();}}
    private async Task StopCoreAsync()
    {
        if(!LiveStarted)_capture.RequestStop();
        try{if(_start is not null)await _start;}
        catch(OperationCanceledException){}
        catch(Exception) when(!LiveStarted){}
        if(LiveStarted)await _capture.StopGracefullyAsync();else await _capture.DisposeAsync();
        Volatile.Write(ref _closed,true);
    }
    internal IReadOnlyList<CapturedChatLine> Rows(){lock(_gate)return _rows.ToArray();}
    internal AfterlineProductionSnapshot Snapshot()
    {
        string retry=Volatile.Read(ref _lastRetry);int retained;lock(_gate)retained=_rows.Count;
        return new(_capture.State.ToString(),_capture.State==CaptureState.WaitingForNui&&_capture.LastError is not null&&retry==nameof(ServerIdentityUnavailableException),
            Interlocked.Read(ref _chatRows),Interlocked.Read(ref _delivered),_journal.MessageCount,retained,_reader.LagPendingSnapshots,
            Interlocked.Read(ref _checks),Interlocked.Read(ref _retries),Interlocked.Read(ref _metadataRetries),retry,
            TimeSpan.FromTicks(Interlocked.Read(ref _lastDelayTicks)).TotalSeconds,Volatile.Read(ref _closed),
            _capture.CurrentServer?.DisplayName ?? "No chat connection", _journal.ActiveFile,
            RestoredEntries.Count,Interlocked.Read(ref _recoveredChatRows),_restoreStatus,Health.Snapshot(_capture.State),_reader.AdmittedEvents,_reader.DequeuedEvents,_reader.CompletedEvents,_reader.OutstandingEvents,_reader.PendingRows,_capture.Finishing,_reader.StaleEvents,_reader.LateEvents,_reader.CutoffStatus);
    }
}

