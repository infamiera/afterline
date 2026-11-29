// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
namespace Afterline.Services;

// Fixed-size counters only: no chat text, URLs, player names or event payloads.
internal sealed class CapturePipelineDiagnostics
{
    private readonly object _gate = new();
    private long _snapshots, _emptySnapshots, _baselines, _eventBatches, _eventRows;
    private long _acceptedRows, _overlapRows, _replayRows, _unavailable;
    private string _lastPath = "not-observed";
    private DateTime _lastLogUtc = DateTime.MinValue;

    public void Observe(string path, int rows)
    {
        lock (_gate)
        {
            _lastPath = path;
            switch (path)
            {
                case "reconciliation": _snapshots++; break;
                case "baseline": _baselines++; break;
                case "event": _eventBatches++; _eventRows += rows; break;
                case "surface-unavailable": _unavailable++; break;
            }
            if (rows == 0 && path is "reconciliation" or "baseline") _emptySnapshots++;
        }
    }

    public void RecordRows(int accepted, int overlap, int replay)
    {
        lock (_gate)
        {
            _acceptedRows += accepted;
            _overlapRows += overlap;
            _replayRows += replay;
        }
    }

    public string Describe(bool observerAvailable)
    {
        lock (_gate)
            return $"Capture pipeline: lastPath={_lastPath}; observerAvailable={observerAvailable}; " +
                $"reconciliations={_snapshots}; emptySnapshots={_emptySnapshots}; baselines={_baselines}; " +
                $"eventBatches={_eventBatches}; eventRows={_eventRows}; acceptedRows={_acceptedRows}; " +
                $"overlapRows={_overlapRows}; preventedReplayRows={_replayRows}; surfaceUnavailable={_unavailable}.";
    }

    public bool ShouldLog(DateTime utcNow)
    {
        lock (_gate)
        {
            if (utcNow - _lastLogUtc < TimeSpan.FromSeconds(30)) return false;
            _lastLogUtc = utcNow;
            return true;
        }
    }
}
