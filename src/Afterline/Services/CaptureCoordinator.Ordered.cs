// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
namespace Afterline.Services;

public sealed partial class CaptureCoordinator
{
    private volatile bool _stopping;
    private Task? _gracefulStop;
    private bool _gracefulComplete,_fallbackBaseline;
    private ObservedChatSnapshot? _pendingObserved;
    private long _pendingSequence;
    private string? _pendingRawId;
    private Models.ServerSessionInfo? _pendingServer;
    internal bool Finishing => _stopping&&!_gracefulComplete;
    internal Task StopGracefullyAsync()
    {
        if(_gracefulStop?.IsFaulted==true)_gracefulStop=null;
        return _gracefulStop??=StopGracefullyCoreAsync();
    }
    private async Task StopGracefullyCoreAsync()
    {
        _stopping=true;
        await _reader.QuiesceAsync();
        if(_worker is not null)await _worker;
        if(_reader.OutstandingEvents!=0||_pendingObserved is not null)throw new IOException("Accepted chat is still pending. Keep this window open.");
        if(_rawRunStarted&&(!_strictStartup||_durableRecoveryComplete))
        {
            await _rawCaptureFailsafe.MarkRunCleanlyClosedAsync(CancellationToken.None);
            if((await _rawCaptureFailsafe.ReadRunManifestAsync(CancellationToken.None))?.CleanShutdown!=true)
                throw new IOException("The clean run record could not be verified. Keep the window open and check storage.");
        }
        await _reader.DisposeAsync();
        _gracefulComplete=true;
    }
}
