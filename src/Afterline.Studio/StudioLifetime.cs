// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.IO;
namespace Afterline.Studio;

internal enum StudioCloseChoice {Save,Discard,Cancel}

internal sealed class StudioLifetime
{
    private readonly StudioDocument _document;
    private readonly StudioAutosave _autosave;
    private readonly StudioPreviewScheduler _preview;
    private readonly HashSet<Task> _work=new();
    private readonly object _gate=new();
    private Task<bool>? _close;
    internal bool Minimized {get;private set;}
    internal bool Closed {get;private set;}
    internal bool Closing {get;private set;}
    internal Exception? LastError {get;private set;}
    internal StudioLifetime(StudioDocument document,StudioAutosave autosave,StudioPreviewScheduler preview)
    {_document=document;_autosave=autosave;_preview=preview;}
    internal void SetMinimized(bool minimized){Minimized=minimized;_preview.SetVisible(!minimized);}
    internal void Track(Task work)
    {
        lock(_gate){if(Closing||Closed)throw new InvalidOperationException("Studio is closing.");_work.Add(work);}
        _=work.ContinueWith(completed=>{lock(_gate){if(completed.IsFaulted)LastError=completed.Exception!.GetBaseException();_work.Remove(work);}},TaskScheduler.Default);
    }
    internal Task<bool> CloseAsync(StudioCloseChoice choice,Func<Task> save)
    {
        if(Closed)return Task.FromResult(true);
        if(_close is {IsCompleted:false})return _close;
        if(choice==StudioCloseChoice.Cancel)return Task.FromResult(false);
        return _close=CloseCoreAsync(choice,save);
    }
    private async Task<bool> CloseCoreAsync(StudioCloseChoice choice,Func<Task> save)
    {
        lock(_gate)Closing=true;
        LastError=null;_preview.SetVisible(false);
        try
        {
            await _autosave.StopAsync();
            Task[] work;lock(_gate)work=_work.ToArray();await Task.WhenAll(work);
            if(choice==StudioCloseChoice.Save&&_document.Dirty)
            {await save();if(_document.Dirty)throw new IOException("New edits remain unsaved.");}
            await _preview.StopAsync();Closed=true;return true;
        }
        catch(Exception ex){lock(_gate){LastError=ex;Closing=false;}_autosave.Resume();_preview.SetVisible(!Minimized);return false;}
    }
}
