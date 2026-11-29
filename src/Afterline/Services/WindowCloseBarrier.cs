// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Windows;

namespace Afterline.Services;

// Called on the window dispatcher. The initial close is cancelled synchronously;
// the final close is queued after cleanup, never inside the first Closing event.
internal sealed class WindowCloseBarrier
{
    private readonly Action<Exception> _reportError;
    private bool _waiting;
    private bool _allowClose;

    public WindowCloseBarrier(Action<Exception> reportError) => _reportError = reportError;

    public void HandleClosing(Window window, CancelEventArgs args, Func<Task> shutdown, bool requireSuccess=false)
    {
        if (_allowClose) return;
        args.Cancel = true;
        if (_waiting) return;
        _waiting = true;
        _ = CompleteAsync(window, shutdown,requireSuccess);
    }

    private async Task CompleteAsync(Window window, Func<Task> shutdown,bool requireSuccess)
    {
        try { await shutdown(); }
        catch (Exception ex) { _reportError(ex);if(requireSuccess){_waiting=false;return;} }
        {
            _ = window.Dispatcher.BeginInvoke(new Action(() =>
            {
                _allowClose = true;
                window.Close();
            }));
        }
    }
}
