// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows.Threading;

namespace Afterline.Studio;

internal sealed class StudioPreviewScheduler
{
    private sealed record Work(long Generation,Func<CancellationToken,Task<object>> Render,Action<object> Apply);
    private readonly object _gate=new();
    private readonly Func<Action,Task> _dispatch;
    private Work? _pending,_active;
    private CancellationTokenSource? _cancel;
    private Task _loop=Task.CompletedTask;
    private bool _visible=true,_running,_stopped;
    private long _generation;
    internal long Started {get;private set;}
    internal Func<CancellationToken,Task>? BeforeRenderForTest;
    internal bool Active { get { lock(_gate) return _running; } }
    internal void Invalidate() { lock(_gate) { _generation++; _pending=null; _cancel?.Cancel(); } }
    internal Exception? LastError {get;private set;}
    internal StudioPreviewScheduler(Func<Action,Task>? dispatch=null)=>_dispatch=dispatch??(a=>{a();return Task.CompletedTask;});
    internal void Request(Func<CancellationToken,Task<object>> render,Action<object> apply)
    {lock(_gate){if(_stopped)throw new ObjectDisposedException(nameof(StudioPreviewScheduler));_pending=new(++_generation,render,apply);_cancel?.Cancel();Start();}}
    internal void SetVisible(bool visible)
    {
        lock(_gate)
        {
            if(_stopped)return;_visible=visible;
            if(!visible){_pending??=_active;_cancel?.Cancel();}
            else Start();
        }
    }
    private void Start(){if(_running||!_visible||_pending is null||_stopped)return;_running=true;_loop=Task.Run(LoopAsync);}
    private async Task LoopAsync()
    {
        while(true)
        {
            Work work;CancellationTokenSource cancel;
            lock(_gate)
            {
                if(_stopped||!_visible||_pending is null){_running=false;return;}
                work=_pending;_pending=null;_active=work;_cancel=cancel=new();Started++;
            }
            try
            {
                if(BeforeRenderForTest is not null)await BeforeRenderForTest(cancel.Token);
                object result=await work.Render(cancel.Token);
                await _dispatch(()=>{lock(_gate){if(!_stopped&&_visible&&!cancel.IsCancellationRequested&&work.Generation==_generation){LastError=null;work.Apply(result);}}});
            }
            catch(OperationCanceledException)when(cancel.IsCancellationRequested){}
            catch(Exception ex){lock(_gate)LastError=ex;}
            finally{lock(_gate){_active=null;_cancel=null;cancel.Dispose();}}
        }
    }
    internal Task StopAsync()
    {lock(_gate){_stopped=true;_generation++;_pending=null;_cancel?.Cancel();return _loop;}}
}

// Dispatcher-owned, one-shot dirty deadline. Never ticks for a clean document.
internal sealed class StudioAutosave
{
    private readonly StudioDocument _document;
    private readonly Func<Task> _save;
    private readonly Func<DateTimeOffset> _now;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer=new();
    private TimeSpan _interval;
    private Task? _saving;
    private bool _stopped;
    internal DateTimeOffset? Due {get;private set;}
    internal bool TimerEnabled=>_timer.IsEnabled;
    internal bool Saving=>_saving is { IsCompleted:false };
    internal void Configure(TimeSpan interval)
    { if(interval<TimeSpan.Zero)throw new ArgumentOutOfRangeException(nameof(interval));_interval=interval;Due=null;Update(); }
    internal Exception? LastError {get;private set;}
    internal StudioAutosave(StudioDocument document,TimeSpan interval,Func<Task> save,Func<DateTimeOffset>? clock=null)
    {
        if(interval<TimeSpan.Zero)throw new ArgumentOutOfRangeException(nameof(interval));
        _document=document;_interval=interval;_save=save;var origin=DateTimeOffset.UtcNow;long started=System.Diagnostics.Stopwatch.GetTimestamp();
        _now=clock??(()=>origin+System.Diagnostics.Stopwatch.GetElapsedTime(started));_dispatcher=Dispatcher.CurrentDispatcher;
        _timer.Tick+=async(_,_)=>await RunDueAsync();_document.Changed+=Changed;Update();
    }
    private void Changed(){if(_dispatcher.CheckAccess())Update();else _dispatcher.BeginInvoke(new Action(Update));}
    private void Update()
    {
        if(_stopped||!_document.Dirty||_interval==TimeSpan.Zero){_timer.Stop();Due=null;return;}
        if(_saving is {IsCompleted:false})return;
        Due??=_now()+_interval;
        _timer.Interval=Due>_now()?Due.Value-_now():TimeSpan.FromMilliseconds(1);_timer.Start();
    }
    internal Task RunDueAsync()
    {
        if(_saving is {IsCompleted:false})return _saving;
        if(_stopped||!_document.Dirty||Due is null||_now()<Due)return Task.CompletedTask;
        _timer.Stop();Due=null;return _saving=SaveCoreAsync();
    }
    private async Task SaveCoreAsync()
    {
        try{await _save();LastError=null;}
        catch(Exception ex){LastError=ex;}
        finally{_saving=null;Update();}
    }
    internal async Task StopAsync(){_stopped=true;_timer.Stop();Due=null;_document.Changed-=Changed;if(_saving is not null)await _saving;}
    internal void Resume(){if(!_stopped)return;_stopped=false;_document.Changed+=Changed;Update();}
}
