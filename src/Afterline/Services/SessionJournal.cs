// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Afterline.Models;

namespace Afterline.Services;

public sealed class SessionJournal
{
    private static readonly Regex TimestampPrefix = new(
        @"^\[\d{1,2}:\d{2}:\d{2}\]\s+",
        RegexOptions.Compiled);

    private ManualArchivePolicy? _manualPolicy;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Action<string> _reportRecovery;
    private readonly Action<string>? _appendBoundary;
    private readonly string? _recoveryCacheFile;
    private readonly bool _strictRecovery;
    private readonly CaptureStorageHealth? _health;

    public SessionJournal() : this(DiagnosticLogger.Warn) { }
    internal SessionJournal(Action<string> reportRecovery, Action<string>? appendBoundary = null, string? recoveryCacheFile = null, bool strictRecovery = false, CaptureStorageHealth? health = null, ManualArchivePolicy? manualPolicy = null)
    {
        _reportRecovery = reportRecovery;
        _appendBoundary = appendBoundary;
        _recoveryCacheFile = recoveryCacheFile;
        _strictRecovery = strictRecovery;
        _health=health;_manualPolicy=manualPolicy;
    }

    private string? _activeFile;
    private string? _stateFile;
    private string? _backupFile;
    private string? _archiveRoot;
    private SessionState? _state;

    internal string? LabelForNewRun(ServerSessionInfo server) => server.IsUnassigned ? _manualPolicy?.Label : null;
    internal void ConfigureManualPolicy(ManualArchivePolicy policy)
    {
        if (_state is not null || HasActiveSession) throw new IOException("Finish the recovered segment before changing its launch policy.");
        _manualPolicy = policy;
    }
    internal void ValidateRecoveredLabel(ServerSessionInfo server, string? label, string archiveRoot)
    {
        if (label is not null)
        {
            if (!server.IsUnassigned || _manualPolicy is null) throw new IOException("Invalid recovered manual context.");
            _manualPolicy.ValidateOwner(archiveRoot, label);
        }
        if (_state is not null && _state.ServerKey == server.StableKey && _state.ManualArchiveLabel != label)
            throw new IOException("Recovered event label conflicts with the saved segment. Evidence retained.");
    }

    public bool HasActiveSession => _activeFile is not null && File.Exists(_activeFile);
    public DateTime? StartedAt => _state?.StartedAt;
    public DateTime? LastMessageAt => _state?.LastMessageAt;
    public DateTime? ActiveDate => _state is null
        ? null
        : (_state.ArchiveDate == default ? _state.StartedAt.Date : _state.ArchiveDate.Date);
    public int MessageCount => _state?.MessageCount ?? 0;
    public string? ActiveFile => _activeFile;
    public string? ActiveServerName => _state?.ServerName;
    public ServerSessionInfo? ResumedServer { get; private set; }

    public event EventHandler<DailyLogRolloverEventArgs>? DailyLogRolledOver;

    public async Task<IReadOnlyList<string>> RecoverAsync(
        string archiveRoot,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(AppPaths.ActiveSessionsDirectory);
        Directory.CreateDirectory(AppPaths.RecoveryBackupsDirectory);

        string[] stateFiles = Directory.GetFiles(
                AppPaths.ActiveSessionsDirectory,
                "*.state.json")
            .OrderBy(File.GetLastWriteTimeUtc)
            .ToArray();

        var recoverable = new List<(string Path, SessionState State)>();
        foreach (string stateFile in stateFiles)
        {
            SessionState? state = await LoadStateAsync(stateFile, cancellationToken);
            if (state is null)
            {
                if (_strictRecovery) throw new IOException("An unreadable session checkpoint was retained for review.");
                if (CaptureAppendIntent.Exists(stateFile))
                    throw new IOException("A capture append has no readable session checkpoint; recovery files were retained for review.");
                DeleteIfExists(stateFile);
                continue;
            }

            ValidateManualState(state,archiveRoot);
            await ResolveAppendIntentAsync(state, stateFile, cancellationToken);
            recoverable.Add((stateFile, state));
        }

        if (recoverable.Count == 0)
        {
            ClearActiveState();
            return Array.Empty<string>();
        }

        // Only the newest checkpoint can represent the still-running FiveM
        // session. Consolidate older abandoned checkpoints, then reopen the
        // newest one in-place so restarting or updating Afterline does not
        // manufacture a disconnect/new-login boundary.
        foreach ((string stateFile, SessionState state) in recoverable.Take(recoverable.Count - 1))
        {
            if (!await RecoverSessionAsync(state, archiveRoot, cancellationToken, _reportRecovery))
            {
                if (_strictRecovery) throw new IOException("Ambiguous recovery files were retained for review.");
                continue;
            }
            DeleteTextAndColorSidecarIfExists(state.BackupFile);
            DeleteIfExists(stateFile);
        }

        (string latestPath, SessionState latest) = recoverable[^1];
        if (!await RecoverSessionAsync(latest, archiveRoot, cancellationToken, _reportRecovery) && _strictRecovery)
            throw new IOException("Ambiguous recovery files were retained for review.");

        string archiveFile = latest.ArchiveFile;
        if (string.IsNullOrWhiteSpace(archiveFile))
        {
            DateTime archiveDate = latest.ArchiveDate == default
                ? latest.StartedAt
                : latest.ArchiveDate;
            archiveFile = GetSessionArchivePath(archiveRoot, latest.ServerName, latest.ServerKey, archiveDate, latest.StartedAt,latest.ManualArchiveLabel);
            latest.ArchiveFile = archiveFile;
        }

        if (!File.Exists(archiveFile))
        {
            if (_strictRecovery) throw new IOException("A missing recovery archive requires review; checkpoint retained.");
            DeleteTextAndColorSidecarIfExists(latest.BackupFile);
            DeleteIfExists(latestPath);
            ClearActiveState();
            return latest.LastVisibleSnapshot.ToArray();
        }

        _archiveRoot = archiveRoot;
        _activeFile = archiveFile;
        _stateFile = latestPath;
        _backupFile = latest.BackupFile;
        _state = latest;
        ResumedServer = CreateServerFromState(latest);

        if (string.IsNullOrWhiteSpace(_backupFile) || !File.Exists(_backupFile))
        {
            _backupFile = Path.Combine(
                AppPaths.RecoveryBackupsDirectory,
                $"Afterline Recovery [{latest.StartedAt:yyyy-MM-dd - HH-mm-ss}].txt");
            latest.BackupFile = _backupFile;
            await WriteNewFileAsync(
                _backupFile,
                $"[AFTERLINE RECOVERY: {latest.ServerName} · {latest.StartedAt:yyyy-MM-dd HH:mm:ss}]",
                cancellationToken);
        }

        await ReconcileLastSessionCacheAsync(latest, cancellationToken, _recoveryCacheFile, _reportRecovery);
        await SaveStateAsync(cancellationToken);
        return latest.LastVisibleSnapshot.ToArray();
    }

    public async Task<ChatEntry?> EnsureStartedAsync(
        string archiveRoot,
        DateTime startedAt,
        ServerSessionInfo server,
        CancellationToken cancellationToken)
        => await EnsureStartedWithPolicyAsync(archiveRoot, startedAt, server, cancellationToken, false, null);

    internal async Task<ChatEntry?> EnsureStartedWithPolicyAsync(string archiveRoot, DateTime startedAt,
        ServerSessionInfo server, CancellationToken cancellationToken, bool useStoredPolicy, string? storedLabel)
    {
        if (HasActiveSession) return null;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (HasActiveSession) return null;

            Directory.CreateDirectory(AppPaths.ActiveSessionsDirectory);
            Directory.CreateDirectory(AppPaths.RecoveryBackupsDirectory);

            _archiveRoot = archiveRoot;

            string serverKey = server.IsUnassigned
                ? "unassigned:" + (ServerSessionInfo.UnassignedIdFromKey(server.StableKey) ?? Guid.NewGuid().ToString("N"))
                : server.StableKey;
            string serverName = server.ArchiveLabel;
            string? manualLabel=server.IsUnassigned?(useStoredPolicy?storedLabel:_manualPolicy?.Label):null;
            if (manualLabel is not null && _manualPolicy is null) throw new IOException("An owned policy is required for manual archives.");
            _manualPolicy?.ValidateOwner(archiveRoot,manualLabel);
            string requestedPath = GetSessionArchivePath(archiveRoot, serverName, serverKey, startedAt, startedAt,manualLabel);
            // One file per day: a later login the same day appends to it (a new file starts only when the server day changes).
            _activeFile = requestedPath;
            bool continuingSameServerDay = File.Exists(_activeFile);
            Directory.CreateDirectory(Path.GetDirectoryName(_activeFile)!);

            _backupFile = Path.Combine(
                AppPaths.RecoveryBackupsDirectory,
                $"Afterline Recovery [{startedAt:yyyy-MM-dd - HH-mm-ss}] [{Guid.NewGuid():N}].txt");
            _stateFile = Path.Combine(
                AppPaths.ActiveSessionsDirectory,
                $"Afterline [{startedAt:yyyy-MM-dd - HH-mm-ss}] [{Guid.NewGuid():N}].state.json");

            _state = new SessionState
            {
                StartedAt = startedAt,
                ArchiveDate = startedAt.Date,
                ArchiveFile = _activeFile,
                BackupFile = _backupFile,
                ServerName = serverName,
                ManualArchiveLabel = manualLabel,
                ServerKey = serverKey
            };

            await WriteNewFileAsync(
                _backupFile,
                $"[AFTERLINE RECOVERY: {serverName} · {startedAt:yyyy-MM-dd HH:mm:ss}]",
                cancellationToken);

            if (!continuingSameServerDay)
            {
                await WriteNewFileAsync(
                    _activeFile,
                    "[AFTERLINE CHATLOG]",
                    cancellationToken);
            }

            ChatEntry marker = await AppendLoginMarkerCoreAsync(startedAt, cancellationToken);
            await SaveStateAsync(cancellationToken);
            return marker;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _health?.Failed(StorageArea.PrimarySave,ex);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ChatEntry?> MarkDisconnectedAsync(
        DateTime observedAt,
        CancellationToken cancellationToken)
    {
        if (!HasActiveSession || _state is null || _activeFile is null) return null;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!HasActiveSession || _state is null || _activeFile is null) return null;
            ValidateActiveManualOwner();
            await ResolveActiveAppendAsync(cancellationToken);

            // A disconnect is an event in its own right. The last chat message may
            // be many minutes old, so use the coordinator's resolved server clock
            // instead of copying LastMessageAt into the boundary marker.
            DateTime timestamp = observedAt;
            string marker =
                $"==================== [DISCONNECTED] - {timestamp:HH:mm:ss} ====================";

            await AppendMarkerToBothAsync(marker, cancellationToken);
            await SaveStateAsync(cancellationToken);
            return ChatEntry.System(timestamp, marker);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task AppendAsync(
        ChatEntry entry,
        CancellationToken cancellationToken,
        string? captureEventId = null)
    {
        if (!HasActiveSession || _state is null || _activeFile is null) return;

        DailyLogRolloverEventArgs? rollover = null;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!HasActiveSession || _state is null || _activeFile is null) return;
            ValidateActiveManualOwner();
            await ResolveActiveAppendAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(captureEventId) &&
                _state.RecentCaptureEventIds.Contains(captureEventId, StringComparer.Ordinal))
            {
                return;
            }

            DateTime activeDate = _state.ArchiveDate == default
                ? _state.StartedAt.Date
                : _state.ArchiveDate.Date;

            if (entry.CapturedAt.Date > activeDate)
                rollover = await RollOverDayCoreAsync(entry.CapturedAt, cancellationToken);

            if (_state is null || _activeFile is null) return;

            string line = TimestampPrefix.IsMatch(entry.Text)
                ? entry.Text
                : $"[{entry.CapturedAt:HH:mm:ss}] {entry.Text}";

            if (!string.IsNullOrWhiteSpace(captureEventId))
            {
                if (_stateFile is null) throw new IOException("An event append requires a session checkpoint.");
                var entryColors=entry.GetColorRunsForText(line);
                CaptureAppendIntent intent = await CaptureAppendIntent.PrepareAsync(
                    _stateFile, _state.StartedAt, captureEventId, _state.MessageCount + 1,
                    entry.CapturedAt, _activeFile, _backupFile, line,
                    entryColors, cancellationToken, _reportRecovery);
                if(entryColors.Count>0&&intent.Colors is null)_health?.Failed(StorageArea.ArchiveColors,new IOException());
                _appendBoundary?.Invoke("prepared");
                await CompleteAppendIntentAsync(_state, _stateFile, intent, cancellationToken);
            }
            else
            {

                try
                {
                    await AppendLineAsync(_activeFile, line, cancellationToken);
                    try
                    {
                        await ChatColorSidecarService.AppendAsync(
                            _activeFile,
                            line,
                            entry.GetColorRunsForText(line),
                            cancellationToken);
                        if(entry.GetColorRunsForText(line).Count>0)_health?.Succeeded(StorageArea.ArchiveColors);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // The plain-text journal is authoritative. Exact server colors
                        // are optional presentation metadata and must never block it.
                        _health?.Failed(StorageArea.ArchiveColors,ex);
                        DiagnosticLogger.Error(
                            "Exact FiveM chat colors could not be saved for Log Reader playback.",
                            ex);
                    }
                }
                catch
                {
                    if (_backupFile is not null)
                    {
                        try
                        {
                            await AppendLineAsync(_backupFile, line, cancellationToken);
                        }
                        catch (Exception backupEx) when (backupEx is not OperationCanceledException)
                        {
                            // The primary failure is rethrown below; the backup failure is recorded, never hidden.
                            _health?.Failed(StorageArea.Backup,backupEx);
                            DiagnosticLogger.Error("Failsafe chatlog backup write failed after a primary write failure.", backupEx);
                        }
                    }
                    throw;
                }

                if (_backupFile is not null)
                {
                    try
                    {
                        await AppendLineAsync(_backupFile, line, cancellationToken);
                        _health?.Succeeded(StorageArea.Backup);
                    }
                    catch (Exception ex)
                    {
                        _health?.Failed(StorageArea.Backup,ex);
                        DiagnosticLogger.Error("Failsafe chatlog backup write failed.", ex);
                    }
                }

                _state.MessageCount++;
                _state.LastMessageAt = entry.CapturedAt;
                RememberCaptureEventId(_state, captureEventId);
                await SaveStateAsync(cancellationToken);
                _health?.Succeeded(StorageArea.PrimarySave);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _health?.Failed(StorageArea.PrimarySave,ex);
            throw;
        }
        finally
        {
            _gate.Release();
        }

        if (rollover is not null)
            DailyLogRolledOver?.Invoke(this, rollover);
    }

    public async Task UpdateVisibleSnapshotAsync(
        IReadOnlyList<string> snapshot,
        CancellationToken cancellationToken)
    {
        if (_state is null) return;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_state is null) return;
            ValidateActiveManualOwner();
            await ResolveActiveAppendAsync(cancellationToken);
            _state.LastVisibleSnapshot = snapshot.TakeLast(250).ToList();
            await SaveStateAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<string>> ReadRecentCommittedLinesAsync(
        int maximum,
        CancellationToken cancellationToken)
    {
        maximum = Math.Clamp(maximum, 1, 5000);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_activeFile is null || !File.Exists(_activeFile))
                return Array.Empty<string>();

            // This path is reached only after the in-memory guard sees the
            // timestamp-collapse signature. Streaming the active journal here
            // confirms the candidate against what was actually committed while
            // keeping ordinary capture free of extra disk reads.
            return File.ReadLines(_activeFile)
                .TakeLast(maximum)
                .ToArray();
        }
        finally
        {
            _gate.Release();
        }
    }

    // Event IDs are local provenance only: they make interrupted Afterline
    // runs idempotent without treating identical roleplay text as a duplicate.
    public async Task<bool> HasCommittedCaptureEventAsync(
        string captureEventId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(captureEventId)) return false;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            ValidateActiveManualOwner();
            await ResolveActiveAppendAsync(cancellationToken);
            return _state?.RecentCaptureEventIds.Contains(
                captureEventId,
                StringComparer.Ordinal) == true;
        }
        finally
        {
            _gate.Release();
        }
    }

    // A finalized same-day file is authoritative history, not new capture input.
    // This lightweight tail read lets a fresh Afterline launch establish its
    // baseline without replaying an earlier login into the active journal.
    public Task<IReadOnlyList<string>> ReadExistingArchiveTailAsync(
        string archiveRoot,
        ServerSessionInfo server,
        DateTime date,
        int maximum,
        CancellationToken cancellationToken)
    {
        maximum = Math.Clamp(maximum, 1, 5000);
        if (server.IsUnassigned)
            return Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
        return Task.Run<IReadOnlyList<string>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = GetArchivePath(archiveRoot, server.ArchiveLabel, date);
            if (!File.Exists(path))
                return Array.Empty<string>();
            return File.ReadLines(path)
                .TakeLast(maximum)
                .ToArray();
        }, cancellationToken);
    }

    public async Task<string> ExportCurrentLogAsync(
        string archiveRoot,
        string downloadsFolder,
        CancellationToken cancellationToken,
        DateTime? serverNow = null)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(downloadsFolder);
            DateTime now = serverNow ?? _state?.LastMessageAt ?? DateTime.UtcNow;
            string destination = UniquePath(
                downloadsFolder,
                "Chatlog Export [" + now.ToString("dd-MMMM-yyyy - HH-mm-ss", CultureInfo.InvariantCulture) + "]",
                ".txt");
            if (_state is not null &&
                File.Exists(AppPaths.LastSessionCacheFile))
            {
                string[] sessionLines = File.ReadLines(AppPaths.LastSessionCacheFile)
                    .Skip(1)
                    .ToArray();

                if (sessionLines.Length > 0)
                {
                    await WriteExportAsync(
                        destination,
                        _state.ServerName,
                        now,
                        sessionLines,
                        cancellationToken);
                    return destination;
                }
            }

            if (_state is not null &&
                !string.IsNullOrWhiteSpace(_backupFile) &&
                File.Exists(_backupFile))
            {
                string[] sessionLines = File.ReadLines(_backupFile).Skip(1).ToArray();
                if (sessionLines.Length == 0)
                    throw new InvalidOperationException(
                        "The current server session does not contain any captured chat yet.");

                await WriteExportAsync(
                    destination,
                    _state.ServerName,
                    now,
                    sessionLines,
                    cancellationToken);
                return destination;
            }

            string? latest = FindLatestSameDayArchive(archiveRoot, now);
            if (latest is null)
                throw new InvalidOperationException(
                    "No captured chatlog is available to export yet.");

            File.Copy(latest, destination, false);
            return destination;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<string>> ReadCurrentSessionLinesAsync(
        string archiveRoot,
        CancellationToken cancellationToken)
        => (await ReadCurrentSessionSnapshotAsync(archiveRoot, cancellationToken)).Lines;

    internal async Task<CurrentSessionChatSnapshot> ReadCurrentSessionSnapshotAsync(
        string archiveRoot,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_state is not null && File.Exists(AppPaths.LastSessionCacheFile))
            {
                string[] cached = File.ReadLines(AppPaths.LastSessionCacheFile).Skip(1).ToArray();
                if (cached.Length > 0)
                    return await ReadSessionColorsAsync(AppPaths.LastSessionCacheFile, cached, cancellationToken);
            }

            if (_state is not null &&
                !string.IsNullOrWhiteSpace(_backupFile) &&
                File.Exists(_backupFile))
            {
                string[] backup = File.ReadLines(_backupFile).Skip(1).ToArray();
                if (backup.Length > 0)
                    return await ReadSessionColorsAsync(_backupFile, backup, cancellationToken);
            }

            DateTime archiveDate = _state?.LastMessageAt ?? DateTime.UtcNow;
            string? latest = FindLatestSameDayArchive(archiveRoot, archiveDate);
            return latest is null
                ? new CurrentSessionChatSnapshot(Array.Empty<string>(), new Dictionary<int, ChatColorLineRecord>())
                : await ReadSessionColorsAsync(latest, File.ReadLines(latest).Skip(1).ToArray(), cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task<CurrentSessionChatSnapshot> ReadSessionColorsAsync(
        string sourcePath,
        IReadOnlyList<string> lines,
        CancellationToken cancellationToken)
        => new(lines, await ChatColorSidecarService.MatchLinesAsync(sourcePath, lines, cancellationToken));

    public async Task<string?> FinalizeAsync(
        string archiveRoot,
        CancellationToken cancellationToken)
    {
        if (!HasActiveSession || _activeFile is null) return null;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            string destination = _activeFile;
            ValidateActiveManualOwner();
            await ResolveActiveAppendAsync(cancellationToken);
            bool recovered = _state is null || await RecoverSessionAsync(_state, archiveRoot, cancellationToken, _reportRecovery);
            if (recovered)
            {
                DeleteIfExists(_stateFile);
                DeleteTextAndColorSidecarIfExists(_backupFile);
            }
            ClearActiveState();
            return destination;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<DailyLogRolloverEventArgs?> RollOverDayCoreAsync(
        DateTime observedAt,
        CancellationToken cancellationToken)
    {
        if (_state is null ||
            _activeFile is null ||
            string.IsNullOrWhiteSpace(_archiveRoot))
            return null;

        DateTime previousDate = _state.ArchiveDate == default
            ? _state.StartedAt.Date
            : _state.ArchiveDate.Date;
        DateTime newDate = observedAt.Date;

        if (newDate <= previousDate) return null;

        ValidateManualState(_state,_archiveRoot);
        string? manualLabel=_state.ManualArchiveLabel;
        string previousLogPath = _activeFile;
        DateTime dayEndedAt = previousDate.AddDays(1).AddSeconds(-1);
        string dayEndedMarker =
            $"==================== [DAY ENDED] - {dayEndedAt:HH:mm:ss} ====================";

        await AppendMarkerToBothAsync(dayEndedMarker, cancellationToken);
        await SaveStateAsync(cancellationToken);
        bool recovered = await RecoverSessionAsync(_state, _archiveRoot, cancellationToken, _reportRecovery);

        DateTime sessionStartedAt = _state.StartedAt;
        DateTime? lastMessageAt = _state.LastMessageAt;
        int messageCount = _state.MessageCount;
        string serverName = _state.ServerName;
        string serverKey = _state.ServerKey;
        List<string> visibleSnapshot = _state.LastVisibleSnapshot.ToList();
        List<string> recentCaptureEventIds = _state.RecentCaptureEventIds.ToList();

        if (recovered)
        {
            DeleteIfExists(_stateFile);
            DeleteTextAndColorSidecarIfExists(_backupFile);
        }

        string requestedPath = GetSessionArchivePath(_archiveRoot, serverName, serverKey, newDate, sessionStartedAt,manualLabel);
        _activeFile = requestedPath;
        bool continuingSameServerDay = File.Exists(_activeFile);
        Directory.CreateDirectory(Path.GetDirectoryName(_activeFile)!);

        _backupFile = Path.Combine(
            AppPaths.RecoveryBackupsDirectory,
            $"Afterline Recovery [{observedAt:yyyy-MM-dd - HH-mm-ss}] [{Guid.NewGuid():N}].txt");
        _stateFile = Path.Combine(
            AppPaths.ActiveSessionsDirectory,
            $"Afterline [{observedAt:yyyy-MM-dd - HH-mm-ss}] [{Guid.NewGuid():N}].state.json");

        _state = new SessionState
        {
            StartedAt = sessionStartedAt,
            ArchiveDate = newDate,
            LastMessageAt = lastMessageAt,
            MessageCount = messageCount,
            ArchiveFile = _activeFile,
            BackupFile = _backupFile,
            ServerName = serverName,
            ManualArchiveLabel = manualLabel,
            ServerKey = serverKey,
            LastVisibleSnapshot = visibleSnapshot,
            RecentCaptureEventIds = recentCaptureEventIds
        };

        await WriteNewFileAsync(
            _backupFile,
            $"[AFTERLINE RECOVERY: {serverName} · {observedAt:yyyy-MM-dd HH:mm:ss}]",
            cancellationToken);

        if (!continuingSameServerDay)
        {
            await WriteNewFileAsync(
                _activeFile,
                "[AFTERLINE CHATLOG]",
                cancellationToken);
        }

        DateTime rolloverAt = newDate;
        string rolloverMarker =
            $"==================== [DATE ROLLOVER] - {rolloverAt:HH:mm:ss} ====================";
        await AppendMarkerToBothAsync(rolloverMarker, cancellationToken);
        await AppendRolloverMarkersToLastSessionCacheAsync(
            dayEndedMarker,
            rolloverMarker,
            cancellationToken);
        await SaveStateAsync(cancellationToken);

        return new DailyLogRolloverEventArgs(
            previousDate,
            newDate,
            previousLogPath,
            _activeFile);
    }

    private async Task<ChatEntry> AppendLoginMarkerCoreAsync(
        DateTime startedAt,
        CancellationToken cancellationToken)
    {
        if (_activeFile is null)
            throw new InvalidOperationException(
                "No active chatlog is available for a login marker.");

        string marker =
            $"==================== [CAPTURE STARTED] - {startedAt:HH:mm:ss} ====================";
        await AppendMarkerToBothAsync(marker, cancellationToken);
        return ChatEntry.System(startedAt, marker);
    }

    private async Task AppendMarkerToBothAsync(
        string marker,
        CancellationToken cancellationToken)
    {
        if (_activeFile is null) return;

        await AppendLineAsync(_activeFile, string.Empty, cancellationToken);
        await AppendLineAsync(_activeFile, marker, cancellationToken);

        if (_backupFile is not null)
        {
            try
            {
                await AppendLineAsync(_backupFile, string.Empty, cancellationToken);
                await AppendLineAsync(_backupFile, marker, cancellationToken);
            }
            catch (Exception ex)
            {
                DiagnosticLogger.Error("Failsafe marker backup write failed.", ex);
            }
        }
    }

    private static async Task AppendRolloverMarkersToLastSessionCacheAsync(
        string dayEndedMarker,
        string rolloverMarker,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(AppPaths.LastSessionCacheFile)) return;

            await AppendLineAsync(
                AppPaths.LastSessionCacheFile,
                string.Empty,
                cancellationToken);
            await AppendLineAsync(
                AppPaths.LastSessionCacheFile,
                dayEndedMarker,
                cancellationToken);
            await AppendLineAsync(
                AppPaths.LastSessionCacheFile,
                string.Empty,
                cancellationToken);
            await AppendLineAsync(
                AppPaths.LastSessionCacheFile,
                rolloverMarker,
                cancellationToken);
        }
        catch (Exception ex)
        {
            DiagnosticLogger.Error(
                "Unable to add daily rollover markers to the session cache.",
                ex);
        }
    }

    private static async Task WriteExportAsync(
        string destination,
        string serverName,
        DateTime exportedAt,
        IReadOnlyList<string> lines,
        CancellationToken cancellationToken)
    {
        await using FileStream stream = new(
            destination,
            FileMode.Create,
            FileAccess.Write,
            FileShare.Read,
            4096,
            FileOptions.Asynchronous | FileOptions.WriteThrough);
        await using StreamWriter writer = new(stream, new UTF8Encoding(false));

        await writer.WriteLineAsync(
            $"[AFTERLINE LIVE EXPORT: {serverName} · {exportedAt:yyyy-MM-dd HH:mm:ss}]"
                .AsMemory(),
            cancellationToken);

        foreach (string line in lines)
            await writer.WriteLineAsync(line.AsMemory(), cancellationToken);

        await writer.FlushAsync(cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    private static async Task<bool> RecoverSessionAsync(
        SessionState state,
        string archiveRoot,
        CancellationToken cancellationToken,
        Action<string>? report = null)
    {
        if (string.IsNullOrWhiteSpace(state.BackupFile) ||
            !File.Exists(state.BackupFile))
            return true;

        string archiveFile = state.ArchiveFile;
        if (string.IsNullOrWhiteSpace(archiveFile))
        {
            DateTime archiveDate = state.ArchiveDate == default
                ? state.StartedAt
                : state.ArchiveDate;
            archiveFile = GetSessionArchivePath(
                archiveRoot, state.ServerName, state.ServerKey, archiveDate, state.StartedAt,state.ManualArchiveLabel);
        }

        string[] allBackupLines = File.ReadAllLines(state.BackupFile);
        string[] backupLines = allBackupLines.Skip(1).ToArray();
        if (backupLines.Length == 0) return true;
        if (!File.Exists(archiveFile))
        {
            await WriteNewFileAsync(
                archiveFile,
                "[AFTERLINE CHATLOG]",
                cancellationToken);

            foreach (string line in backupLines)
                await AppendLineAsync(archiveFile, line, cancellationToken);
            return true;
        }

        SessionRecoveryPlan plan = SessionRecoveryPlan.Create(
            File.ReadLines(archiveFile).Skip(1).Where(line => !string.IsNullOrWhiteSpace(line)).ToArray(),
            backupLines.Where(line => !string.IsNullOrWhiteSpace(line)).ToArray());
        if (plan.NeedsReview)
        {
            (report ?? DiagnosticLogger.Warn)(
                "Recovery archive and backup could not be matched to one ordered session; original backup and checkpoint were retained for review.");
            return false;
        }
        foreach (string line in plan.AppendLines)
            await AppendLineAsync(archiveFile, line, cancellationToken);
        if (!plan.SessionLines.SequenceEqual(backupLines.Where(line => !string.IsNullOrWhiteSpace(line)), StringComparer.Ordinal))
        {
            // Carry archive-only committed rows forward into the next backup
            // append. Replace only after the complete proven scene is flushed.
            string temporaryBackup = state.BackupFile + ".recovering";
            await WriteNewFileAsync(temporaryBackup, allBackupLines[0], cancellationToken);
            foreach (string line in plan.SessionLines)
                await AppendLineAsync(temporaryBackup, line, cancellationToken);
            File.Move(temporaryBackup, state.BackupFile, true);
        }
        return true;
    }

    private static async Task ReconcileLastSessionCacheAsync(
        SessionState state,
        CancellationToken cancellationToken,
        string? cacheFileOverride = null,
        Action<string>? report = null)
    {
        if (string.IsNullOrWhiteSpace(state.BackupFile) || !File.Exists(state.BackupFile))
            return;

        string[] backupLines = File.ReadLines(state.BackupFile)
            .Skip(1)
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .ToArray();
        if (backupLines.Length == 0)
            return;

        if (string.IsNullOrWhiteSpace(state.ArchiveFile) || !File.Exists(state.ArchiveFile)) return;
        string[] archiveLines = File.ReadLines(state.ArchiveFile).Skip(1)
            .Where(line => !string.IsNullOrWhiteSpace(line)).ToArray();
        SessionRecoveryPlan plan = SessionRecoveryPlan.Create(archiveLines, backupLines);
        if (plan.NeedsReview || plan.AppendLines.Count > 0) return;
        string cacheFile = cacheFileOverride ?? AppPaths.LastSessionCacheFile;

        string expectedHeader =
            $"[AFTERLINE LAST SESSION: {state.ServerName} · {state.StartedAt:yyyy-MM-dd HH:mm:ss}]";

        // The archive may have committed rows that never reached its backup.
        // Rebuild only this proven session, preserving newer archive rows.
        string temporaryCache = cacheFile + ".recovering";
        await WriteNewFileAsync(
            temporaryCache,
            expectedHeader,
            cancellationToken);
        foreach (string line in plan.SessionLines)
            await AppendLineAsync(temporaryCache, line, cancellationToken);
        File.Move(temporaryCache, cacheFile, true);
        try
        {
            var colors = await ChatColorSidecarService.MatchLinesAsync(state.ArchiveFile, archiveLines, cancellationToken);
            await ChatColorSidecarService.ReplaceAsync(cacheFile, colors
                .Where(pair => pair.Key >= plan.SessionStart && pair.Key < plan.SessionStart + plan.SessionLines.Count)
                .OrderBy(pair => pair.Key).Select(pair => pair.Value), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            (report ?? DiagnosticLogger.Warn)("Recovered cache text was saved, but optional archive colors could not be copied: " + ex.Message);
        }
    }

    private async Task SaveStateAsync(CancellationToken cancellationToken)
    {
        if (_stateFile is null || _state is null) return;
        await SaveStateFileAsync(_state, _stateFile, cancellationToken);
    }

    private static async Task SaveStateFileAsync(SessionState state, string path, CancellationToken cancellationToken)
    {
        string temp = path + ".tmp";
        string json = JsonSerializer.Serialize(
            state,
            new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(temp, json, cancellationToken);
        File.Move(temp, path, true);
    }

    private async Task ResolveActiveAppendAsync(CancellationToken cancellationToken)
    {
        if (_state is null || _stateFile is null) return;
        if (await ResolveAppendIntentAsync(_state, _stateFile, cancellationToken))
            await ReconcileLastSessionCacheAsync(_state, cancellationToken, _recoveryCacheFile, _reportRecovery);
    }

    private async Task<bool> ResolveAppendIntentAsync(SessionState state, string path, CancellationToken cancellationToken)
    {
        CaptureAppendIntent? intent = await CaptureAppendIntent.LoadAsync(
            path, state.StartedAt, state.ArchiveFile, state.BackupFile, cancellationToken);
        if (intent is null) return false;
        await CompleteAppendIntentAsync(state, path, intent, cancellationToken);
        return true;
    }

    private async Task CompleteAppendIntentAsync(SessionState state, string path,
        CaptureAppendIntent intent, CancellationToken cancellationToken)
    {
        bool committed = state.RecentCaptureEventIds.Contains(intent.EventId, StringComparer.Ordinal);
        if (state.MessageCount != intent.MessageCount - (committed ? 0 : 1))
            throw new IOException("Capture append count no longer matches its checkpoint; files were retained for review.");
        // Validate both authoritative text boundaries before altering either.
        await CaptureAppendIntent.ValidateAsync(intent.Archive, cancellationToken);
        if (intent.Backup is not null) await CaptureAppendIntent.ValidateAsync(intent.Backup, cancellationToken);
        await CaptureAppendIntent.ApplyAsync(intent.Archive, cancellationToken);
        _appendBoundary?.Invoke("archive");
        if (intent.Backup is not null)
        {
            try { await CaptureAppendIntent.ApplyAsync(intent.Backup, cancellationToken); _health?.Succeeded(StorageArea.Backup); }
            catch(Exception ex) when(ex is not OperationCanceledException){_health?.Failed(StorageArea.Backup,ex);throw;}
        }
        _appendBoundary?.Invoke("backup");
        if (intent.Colors is not null)
        {
            try { await CaptureAppendIntent.ApplyAsync(intent.Colors, cancellationToken); _health?.Succeeded(StorageArea.ArchiveColors); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _health?.Failed(StorageArea.ArchiveColors,ex);
                _reportRecovery("Committed chat was retained, but optional capture colors could not be restored: " + ex.Message);
            }
        }
        _appendBoundary?.Invoke("colors");
        state.MessageCount = intent.MessageCount;
        state.LastMessageAt = intent.CapturedAt;
        RememberCaptureEventId(state, intent.EventId);
        await SaveStateFileAsync(state, path, cancellationToken);
        _appendBoundary?.Invoke("checkpoint");
        File.Delete(CaptureAppendIntent.FilePath(path));
        _health?.Succeeded(StorageArea.PrimarySave);
        _appendBoundary?.Invoke("retired");
    }

    private static async Task<SessionState?> LoadStateAsync(
        string path,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(path)) return null;
            string json = await File.ReadAllTextAsync(path, cancellationToken);
            return JsonSerializer.Deserialize<SessionState>(json);
        }
        catch
        {
            return null;
        }
    }

    private static async Task WriteNewFileAsync(
        string path,
        string firstLine,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        ChatColorSidecarService.DeleteForTextFile(path);

        await using FileStream stream = new(
            path,
            FileMode.Create,
            FileAccess.Write,
            FileShare.Read,
            4096,
            FileOptions.Asynchronous | FileOptions.WriteThrough);
        await using StreamWriter writer = new(stream, new UTF8Encoding(false));

        await writer.WriteLineAsync(firstLine.AsMemory(), cancellationToken);
        await writer.FlushAsync(cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    private static async Task AppendLineAsync(
        string path,
        string line,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        await using FileStream stream = new(
            path,
            FileMode.Append,
            FileAccess.Write,
            FileShare.Read,
            4096,
            FileOptions.Asynchronous | FileOptions.WriteThrough);
        await using StreamWriter writer = new(stream, new UTF8Encoding(false));

        await writer.WriteLineAsync(line.AsMemory(), cancellationToken);
        await writer.FlushAsync(cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    private static void RememberCaptureEventId(SessionState state, string? captureEventId)
    {
        if (string.IsNullOrWhiteSpace(captureEventId)) return;

        state.RecentCaptureEventIds.RemoveAll(id =>
            string.Equals(id, captureEventId, StringComparison.Ordinal));
        state.RecentCaptureEventIds.Add(captureEventId);
        const int maximum = 4096;
        if (state.RecentCaptureEventIds.Count > maximum)
            state.RecentCaptureEventIds.RemoveRange(
                0,
                state.RecentCaptureEventIds.Count - maximum);
    }

    private void ValidateActiveManualOwner()
    {
        if (_state?.ManualArchiveLabel is not { } frozenLabel) return;
        if (_manualPolicy is null || _archiveRoot is null)
            throw new IOException("Manual writes require the owned policy.");
        _manualPolicy.ValidateOwner(_archiveRoot, frozenLabel);
    }

    private void ValidateManualState(SessionState state,string root)
    {
        if(state.ManualArchiveLabel is not null)
        {
            if(_manualPolicy is null)throw new IOException("An owned version-2 archive policy is required for manual state.");
            _manualPolicy.ValidateOwner(root,state.ManualArchiveLabel);
        }
        ManualArchivePolicy.ValidateStoredPath(root,state.ManualArchiveLabel,state.ServerKey,state.ArchiveDate==default?state.StartedAt:state.ArchiveDate,state.StartedAt,state.ArchiveFile);
    }

    private static string GetSessionArchivePath(string root, string name, string key, DateTime date, DateTime started,string? manualLabel=null)
    {
        // Every session of a server day shares one file, whatever its server name, label or session id.
        return ManualArchivePolicy.DailyPath(root, date);
    }

    private static string GetArchivePath(
        string archiveRoot,
        string serverName,
        DateTime date)
    {
        string year = date.ToString("yyyy", CultureInfo.InvariantCulture);
        string month = date.ToString("MM - MMMM", CultureInfo.InvariantCulture);
        string monthDir = Path.Combine(archiveRoot, year, month);
        string safeServer = SanitizeFileComponent(serverName);
        string displayDate = date.ToString("dd-MMMM-yyyy", CultureInfo.InvariantCulture);

        return Path.Combine(
            monthDir,
            $"Chatlog [{safeServer}] [{displayDate}].txt");
    }

    private static string? FindLatestSameDayArchive(
        string archiveRoot,
        DateTime date)
    {
        string year = date.ToString("yyyy", CultureInfo.InvariantCulture);
        string month = date.ToString("MM - MMMM", CultureInfo.InvariantCulture);
        string monthDir = Path.Combine(archiveRoot, year, month);
        if (!Directory.Exists(monthDir)) return null;

        string suffix =
            $"[{date.ToString("dd-MMMM-yyyy", CultureInfo.InvariantCulture)}].txt";
        string dailyName = "Chatlog " + date.ToString("dd-MMMM-yyyy", CultureInfo.InvariantCulture) + ".txt";

        IEnumerable<string> files = Directory.GetFiles(
                monthDir,
                "Chatlog *.txt",
                SearchOption.TopDirectoryOnly);
        string unassigned = Path.Combine(monthDir, "Unassigned");
        if (Directory.Exists(unassigned))
            files = files.Concat(Directory.GetFiles(unassigned, "Chatlog *.txt", SearchOption.TopDirectoryOnly));
        return files.Where(path => Path.GetFileName(path).EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Path.GetFileName(path), dailyName, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(path => string.Equals(Path.GetFileName(path), dailyName, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    private static string SanitizeFileComponent(string value)
    {
        string source = string.IsNullOrWhiteSpace(value)
            ? "Unknown Server"
            : value.Trim();
        char[] invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(source.Length);

        foreach (char c in source)
        {
            if (invalid.Contains(c) || c == '[' || c == ']')
            {
                builder.Append(' ');
                continue;
            }

            builder.Append(c);
        }

        string safe = string.Join(
                " ",
                builder.ToString()
                    .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Trim(' ', '.');

        if (string.IsNullOrWhiteSpace(safe))
            safe = "Unknown Server";
        if (safe.Length > 80)
            safe = safe[..80].TrimEnd();

        return safe;
    }

    private static int FindOverlap(
        IReadOnlyList<string> oldLines,
        IReadOnlyList<string> newLines)
    {
        int max = Math.Min(oldLines.Count, newLines.Count);

        for (int length = max; length > 0; length--)
        {
            bool same = true;
            for (int i = 0; i < length; i++)
            {
                if (!string.Equals(
                        oldLines[oldLines.Count - length + i],
                        newLines[i],
                        StringComparison.Ordinal))
                {
                    same = false;
                    break;
                }
            }

            if (same) return length;
        }

        return 0;
    }

    private static string UniquePath(
        string folder,
        string baseName,
        string extension)
    {
        string path = Path.Combine(folder, baseName + extension);
        if (!File.Exists(path)) return path;

        for (int i = 2; ; i++)
        {
            string candidate = Path.Combine(
                folder,
                $"{baseName} ({i}){extension}");
            if (!File.Exists(candidate)) return candidate;
        }
    }

    private static void DeleteIfExists(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            File.Delete(path);
    }

    private static void DeleteTextAndColorSidecarIfExists(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        DeleteIfExists(path);
        ChatColorSidecarService.DeleteForTextFile(path);
    }

    private void ClearActiveState()
    {
        _activeFile = null;
        _stateFile = null;
        _backupFile = null;
        _archiveRoot = null;
        _state = null;
        ResumedServer = null;
    }

    private static ServerSessionInfo CreateServerFromState(SessionState state)
    {
        string key = state.ServerKey ?? string.Empty;
        string? address = key.StartsWith("address:", StringComparison.OrdinalIgnoreCase)
            ? key["address:".Length..]
            : null;
        string? name = !string.IsNullOrWhiteSpace(state.ServerName) &&
                       !string.Equals(state.ServerName, "Unknown Server", StringComparison.OrdinalIgnoreCase) &&
                       !state.ServerName.StartsWith("Unresolved Server ", StringComparison.OrdinalIgnoreCase)
            ? state.ServerName
            : null;
        return new ServerSessionInfo { Name = name, Address = address, UnassignedSessionId = ServerSessionInfo.UnassignedIdFromKey(key) };
    }

    private sealed class SessionState
    {
        public DateTime StartedAt { get; set; }
        public DateTime ArchiveDate { get; set; }
        public DateTime? LastMessageAt { get; set; }
        public int MessageCount { get; set; }
        public string ArchiveFile { get; set; } = string.Empty;
        public string BackupFile { get; set; } = string.Empty;
        public string ServerName { get; set; } = "Unknown Server";
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? ManualArchiveLabel {get;set;}
        public string ServerKey { get; set; } = "unknown";
        public List<string> LastVisibleSnapshot { get; set; } = new();
        public List<string> RecentCaptureEventIds { get; set; } = new();
    }
}
