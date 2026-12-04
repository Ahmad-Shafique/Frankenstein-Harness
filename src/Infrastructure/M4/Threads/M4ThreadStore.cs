using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Harness.Core;
using Harness.Core.M4.Contracts;

namespace Harness.Infrastructure.M4.Threads;

/// <summary>
/// Durable sidecar store (`m4-threads.json`) for M4 concurrent multi-thread state alongside
/// the legacy single-active-run `fixture.json`. Never mutates `fixture.json`; serializes all
/// writes atomically via temp-file swap and checkpoints legacy migration per run so interrupted
/// migrations can be retried idempotently to the exact same end state.
/// </summary>
public sealed class M4ThreadStore
{
    public const string SidecarFileName = "m4-threads.json";
    public const string LegacyFixtureFileName = "fixture.json";
    public const int CurrentSchemaVersion = 1;

    private readonly object gate = new();
    private M4ThreadStoreDocument document;

    public string DirectoryPath { get; }
    public string StorePath { get; }
    public string LegacyFixturePath { get; }
    public string EnvironmentId { get; }
    public string HostOwnerAccountId { get; }

    public M4ThreadStore(string directory, string environmentId, string hostOwnerAccountId)
    {
        if (string.IsNullOrWhiteSpace(directory))
            throw new ArgumentException("Directory is required.", nameof(directory));
        if (string.IsNullOrWhiteSpace(environmentId))
            throw new ArgumentException("Environment ID is required.", nameof(environmentId));
        if (string.IsNullOrWhiteSpace(hostOwnerAccountId))
            throw new ArgumentException("Host owner account ID is required.", nameof(hostOwnerAccountId));

        Directory.CreateDirectory(directory);
        DirectoryPath = Path.GetFullPath(directory);
        StorePath = Path.Combine(DirectoryPath, SidecarFileName);
        LegacyFixturePath = Path.Combine(DirectoryPath, LegacyFixtureFileName);
        EnvironmentId = environmentId;
        HostOwnerAccountId = hostOwnerAccountId;

        CleanupOrphanedTempFile();
        document = LoadOrInitialize();
    }

    public M4ThreadStoreDocument Snapshot()
    {
        lock (gate) return document;
    }

    public M4StoredThread? Find(M4ThreadKey threadKey)
    {
        lock (gate)
        {
            return document.Threads.SingleOrDefault(t => t.ThreadKey == threadKey);
        }
    }

    public M4StoredThread[] ListAll()
    {
        lock (gate)
        {
            return document.Threads.ToArray();
        }
    }

    public M4StoredThread UpsertThread(M4StoredThread thread)
    {
        lock (gate)
        {
            SaveThreadLocked(thread);
            return thread;
        }
    }

    public T UpdateThread<T>(M4ThreadKey threadKey, Func<M4StoredThread?, (M4StoredThread? Updated, T Result)> mutator)
    {
        lock (gate)
        {
            var existing = document.Threads.SingleOrDefault(t => t.ThreadKey == threadKey);
            var (updated, result) = mutator(existing);
            if (updated != null && !ReferenceEquals(updated, existing))
            {
                if (updated.ThreadKey != threadKey)
                    throw new InvalidOperationException($"Mutator attempted to change thread key from {threadKey.ToCompositeKey()} to {updated.ThreadKey.ToCompositeKey()}.");
                SaveThreadLocked(updated);
            }
            return result;
        }
    }

    /// <summary>Read-only characterization of legacy `fixture.json` without mutating either file.</summary>
    public M4LegacyJournalCharacterization CharacterizeLegacyFixture()
    {
        lock (gate)
        {
            var alreadyMigrated = document.Migration?.MigratedLegacyRunIds ?? [];
            if (!File.Exists(LegacyFixturePath))
            {
                return new M4LegacyJournalCharacterization(
                    FixtureExists: false,
                    FixtureSha256: null,
                    ActiveRunId: null,
                    ActiveLifecycle: null,
                    ActiveIsTerminal: false,
                    ActiveEventCount: 0,
                    ArchivedRunIds: [],
                    UnboundRouteRunIds: [],
                    AlreadyMigratedRunIds: alreadyMigrated);
            }

            var raw = File.ReadAllBytes(LegacyFixturePath);
            var sha = Convert.ToHexStringLower(SHA256.HashData(raw));
            var legacy = JsonSerializer.Deserialize<FixtureJournal.State>(raw)
                ?? throw new InvalidDataException("Empty legacy fixture.json.");

            var archived = (legacy.ArchivedSessions ?? [])
                .Where(item => legacy.Run == null || item.Run.Id != legacy.Run.Id)
                .ToArray();

            var unbound = new List<Guid>();
            if (legacy.Run is { } activeRun)
            {
                var (_, display) = SessionRouteDisplay.Resolve(activeRun, legacy.Bindings, legacy.Attempts);
                if (display == SessionRouteDisplay.Unknown)
                    unbound.Add(activeRun.Id);
            }
            foreach (var item in archived)
            {
                var (_, display) = SessionRouteDisplay.Resolve(item.Run, item.Bindings, legacy.Attempts, item.RecordedRoute);
                if (display == SessionRouteDisplay.Unknown)
                    unbound.Add(item.Run.Id);
            }

            var activeTerminal = legacy.Run is { } run &&
                (run.Steps == 20 || run.Lifecycle is RunLifecycle.Completed or RunLifecycle.Cancelled or RunLifecycle.Rejected);

            return new M4LegacyJournalCharacterization(
                FixtureExists: true,
                FixtureSha256: sha,
                ActiveRunId: legacy.Run?.Id,
                ActiveLifecycle: legacy.Run?.Lifecycle,
                ActiveIsTerminal: activeTerminal,
                ActiveEventCount: legacy.Run?.Events.Length ?? 0,
                ArchivedRunIds: archived.Select(item => item.Run.Id).ToArray(),
                UnboundRouteRunIds: unbound.ToArray(),
                AlreadyMigratedRunIds: alreadyMigrated);
        }
    }

    /// <summary>
    /// Migrates legacy active and archived runs from `fixture.json` into the sidecar store without
    /// modifying `fixture.json`. Legacy archived sessions migrate as Settled + read-only + already-read
    /// with zero retroactive review items to prevent inbox flooding. Checkpoints progress per legacy run
    /// so an interrupted migration can be safely retried to the exact same end state.
    /// </summary>
    public M4LegacyMigrationState MigrateFromLegacyFixture(
        DateTimeOffset? now = null,
        Action<Guid, int>? onBeforeCommitLegacyRun = null)
    {
        lock (gate)
        {
            var timestamp = now ?? DateTimeOffset.UtcNow;
            if (!File.Exists(LegacyFixturePath))
            {
                var emptyState = new M4LegacyMigrationState(
                    Status: "completed",
                    SourceFixtureSha256: null,
                    MigratedLegacyRunIds: document.Migration?.MigratedLegacyRunIds ?? [],
                    ArchivedMigratedCount: document.Migration?.ArchivedMigratedCount ?? 0,
                    ActiveMigratedCount: document.Migration?.ActiveMigratedCount ?? 0,
                    StartedAt: document.Migration?.StartedAt ?? timestamp,
                    CompletedAt: timestamp);
                SaveDocumentLocked(document with { Migration = emptyState });
                return emptyState;
            }

            var raw = File.ReadAllBytes(LegacyFixturePath);
            var fixtureSha = Convert.ToHexStringLower(SHA256.HashData(raw));
            var legacy = JsonSerializer.Deserialize<FixtureJournal.State>(raw)
                ?? throw new InvalidDataException("Empty legacy fixture.json.");

            var existingMigrated = new HashSet<Guid>(document.Migration?.MigratedLegacyRunIds ?? []);
            var archivedEntries = (legacy.ArchivedSessions ?? [])
                .Where(item => legacy.Run == null || item.Run.Id != legacy.Run.Id)
                .ToArray();

            var allExpectedIds = archivedEntries.Select(a => a.Run.Id)
                .Concat(legacy.Run is { } r ? [r.Id] : [])
                .ToArray();

            // Fast idempotent no-op if already completed for this exact fixture.json digest and run set.
            if (document.Migration is { Status: "completed" } done &&
                string.Equals(done.SourceFixtureSha256, fixtureSha, StringComparison.Ordinal) &&
                allExpectedIds.All(existingMigrated.Contains))
            {
                return done;
            }

            var startedAt = document.Migration?.StartedAt ?? timestamp;
            var archivedCount = document.Migration?.ArchivedMigratedCount ?? 0;
            var activeCount = document.Migration?.ActiveMigratedCount ?? 0;

            var inProgress = new M4LegacyMigrationState(
                Status: "in_progress",
                SourceFixtureSha256: fixtureSha,
                MigratedLegacyRunIds: existingMigrated.OrderBy(id => id).ToArray(),
                ArchivedMigratedCount: archivedCount,
                ActiveMigratedCount: activeCount,
                StartedAt: startedAt,
                CompletedAt: null);
            SaveDocumentLocked(document with { Migration = inProgress });

            var committedThisPass = 0;

            // 1. Migrate archived sessions first — Settled, read-only, already read, ZERO retroactive review items.
            foreach (var archived in archivedEntries)
            {
                var runId = archived.Run.Id;
                var threadKey = LegacyThreadKey(runId);
                if (existingMigrated.Contains(runId) || document.Threads.Any(t => t.ThreadKey == threadKey))
                {
                    if (existingMigrated.Add(runId))
                    {
                        inProgress = inProgress with { MigratedLegacyRunIds = existingMigrated.OrderBy(id => id).ToArray() };
                        SaveDocumentLocked(document with { Migration = inProgress });
                    }
                    continue;
                }

                onBeforeCommitLegacyRun?.Invoke(runId, committedThisPass);

                var migratedThread = BuildLegacyArchivedThread(archived, legacy.Attempts, timestamp);
                existingMigrated.Add(runId);
                archivedCount++;
                committedThisPass++;

                inProgress = inProgress with
                {
                    MigratedLegacyRunIds = existingMigrated.OrderBy(id => id).ToArray(),
                    ArchivedMigratedCount = archivedCount
                };
                SaveThreadAndMigrationLocked(migratedThread, inProgress);
            }

            // 2. Migrate the legacy active run if present.
            if (legacy.Run is { } activeRun)
            {
                var runId = activeRun.Id;
                var threadKey = LegacyThreadKey(runId);
                if (existingMigrated.Contains(runId) || document.Threads.Any(t => t.ThreadKey == threadKey))
                {
                    if (existingMigrated.Add(runId))
                    {
                        inProgress = inProgress with { MigratedLegacyRunIds = existingMigrated.OrderBy(id => id).ToArray() };
                        SaveDocumentLocked(document with { Migration = inProgress });
                    }
                }
                else
                {
                    onBeforeCommitLegacyRun?.Invoke(runId, committedThisPass);

                    var migratedThread = BuildLegacyActiveThread(activeRun, legacy, timestamp);
                    existingMigrated.Add(runId);
                    activeCount++;
                    committedThisPass++;

                    inProgress = inProgress with
                    {
                        MigratedLegacyRunIds = existingMigrated.OrderBy(id => id).ToArray(),
                        ActiveMigratedCount = activeCount
                    };
                    SaveThreadAndMigrationLocked(migratedThread, inProgress);
                }
            }

            var completed = inProgress with
            {
                Status = "completed",
                CompletedAt = timestamp
            };
            SaveDocumentLocked(document with { Migration = completed });
            return completed;
        }
    }

    public M4ThreadKey LegacyThreadKey(Guid legacyRunId) =>
        new(EnvironmentId, $"legacy-{legacyRunId:D}");

    private M4StoredThread BuildLegacyArchivedThread(
        ArchivedSession archived,
        ModelAttempt[]? attempts,
        DateTimeOffset migratedAt)
    {
        var run = archived.Run;
        var threadKey = LegacyThreadKey(run.Id);
        var (recordedRoute, routeDisplay) = SessionRouteDisplay.Resolve(run, archived.Bindings, attempts, archived.RecordedRoute);
        var segmentId = $"seg-legacy-{run.Id:N}";
        var events = ConvertLegacyEvents(threadKey, segmentId, run.Events, archived.ArchivedAt ?? migratedAt);
        var cursor = events.Length > 0 ? events[^1].Sequence : 0L;
        var earliest = events.Length > 0 ? events[0].Sequence : 0L;

        var segment = new M4ExecutionSegmentBinding(
            SegmentId: segmentId,
            HarnessInstanceId: recordedRoute == null ? "legacy-unbound" : $"legacy-{recordedRoute.ConnectionId}",
            HarnessKind: InferLegacyHarnessKind(recordedRoute?.ConnectionId),
            AccountRef: recordedRoute == null ? "legacy-unknown" : $"legacy-{recordedRoute.ConnectionId}",
            SessionOwnership: M4SessionOwnership.Managed,
            NativeSessionId: $"legacy-run-{run.Id:D}",
            NativeTurnId: null,
            EffectiveModelId: recordedRoute?.ModelId,
            SegmentStartSequence: earliest,
            SegmentCursor: cursor);

        var identity = new M4ThreadIdentityRecord(
            ThreadKey: threadKey,
            WorkspacePath: run.Project?.Root ?? "legacy-unbound",
            Title: string.IsNullOrWhiteSpace(run.Goal) ? $"Legacy run {run.Id:D}" : run.Goal,
            OwnerAccountId: HostOwnerAccountId,
            ActiveSegment: segment,
            PriorSegments: null,
            LegacyReadOnly: true,
            LegacyRunId: run.Id.ToString("D"));

        // Crucial anti-flood invariant:
        // Historic archives migrate as Settled + read-only + already-read with ZERO retroactive review items
        // (RecordedCompletions = [], LatestRootCompletionId = null, ReviewedCompletionId = null).
        var readPos = new M4ReadPosition(
            AccountId: HostOwnerAccountId,
            ThreadKey: threadKey,
            LastReadEventSequence: cursor,
            UpdatedAt: archived.ArchivedAt ?? migratedAt,
            UnseenAnchorSequence: null);

        var createdAt = run.Events.FirstOrDefault()?.RecordedAt ?? run.Staffing?.StartedAt ?? archived.ArchivedAt ?? migratedAt;
        var updatedAt = run.Events.LastOrDefault()?.RecordedAt ?? archived.ArchivedAt ?? migratedAt;
        _ = routeDisplay;

        return new M4StoredThread(
            Identity: identity,
            ActiveWorkRunning: false,
            PendingApprovalIds: [],
            PendingQuestionIds: [],
            PendingRecoveryDecisionIds: [],
            RecordedCompletions: [],
            ReadPositions: [readPos],
            EarliestAvailableSequence: earliest,
            CurrentCursor: cursor,
            Events: events,
            SettledReceipts: [],
            CreatedAt: createdAt,
            UpdatedAt: updatedAt,
            LatestRootCompletionId: null,
            ReviewedCompletionId: null,
            ActiveSettlement: null);
    }

    private M4StoredThread BuildLegacyActiveThread(
        FixtureRun run,
        FixtureJournal.State legacy,
        DateTimeOffset migratedAt)
    {
        var threadKey = LegacyThreadKey(run.Id);
        var (recordedRoute, _) = SessionRouteDisplay.Resolve(run, legacy.Bindings, legacy.Attempts);
        var segmentId = $"seg-legacy-{run.Id:N}";
        var events = ConvertLegacyEvents(threadKey, segmentId, run.Events, migratedAt);
        var cursor = events.Length > 0 ? events[^1].Sequence : 0L;
        var earliest = events.Length > 0 ? events[0].Sequence : 0L;

        var pendingApprovals = (legacy.Actions ?? [])
            .Where(a => a.RunId == run.Id && a.Approval == ApprovalDecision.Pending)
            .Select(a => $"legacy-action-{a.Id:D}")
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var isTerminal = run.Steps == 20 ||
            run.Lifecycle is RunLifecycle.Completed or RunLifecycle.Cancelled or RunLifecycle.Rejected;
        var isPaused = !isTerminal && run.Lifecycle == RunLifecycle.Paused;
        var isRunning = !isTerminal && !isPaused;

        string[] pendingRecovery = isPaused ? [$"legacy-paused-{run.Id:D}"] : [];
        M4CompletionRecord[] completions = [];
        string? latestRootCompletionId = null;

        if (isTerminal)
        {
            var completionId = $"legacy-active-{run.Id:D}";
            var terminalStatus = run.Lifecycle switch
            {
                RunLifecycle.Cancelled => M4TerminalStatus.Stopped,
                RunLifecycle.Rejected => M4TerminalStatus.Denied,
                _ => M4TerminalStatus.Completed
            };
            var eventSeq = Math.Max(1L, cursor);
            cursor = eventSeq;
            if (earliest == 0) earliest = 1;

            var completion = new M4CompletionRecord(
                CompletionId: completionId,
                ThreadKey: threadKey,
                SegmentId: segmentId,
                NativeTurnId: $"legacy-turn-{run.Id:D}",
                IsRootCompletion: true,
                TerminalStatus: terminalStatus,
                CompletedAt: run.Events.LastOrDefault()?.RecordedAt ?? migratedAt,
                Summary: string.IsNullOrWhiteSpace(run.Goal) ? "Legacy active run finished." : run.Goal,
                ChangedFilesCount: 0,
                ArtifactsCount: (legacy.Artifacts ?? []).Count(a => a.RunId == run.Id),
                EventSequence: eventSeq);
            completions = [completion];
            latestRootCompletionId = completionId;
        }

        var segment = new M4ExecutionSegmentBinding(
            SegmentId: segmentId,
            HarnessInstanceId: recordedRoute == null ? "legacy-unbound" : $"legacy-{recordedRoute.ConnectionId}",
            HarnessKind: InferLegacyHarnessKind(recordedRoute?.ConnectionId),
            AccountRef: recordedRoute == null ? "legacy-unknown" : $"legacy-{recordedRoute.ConnectionId}",
            SessionOwnership: M4SessionOwnership.Managed,
            NativeSessionId: $"legacy-run-{run.Id:D}",
            NativeTurnId: $"legacy-turn-{run.Id:D}",
            EffectiveModelId: recordedRoute?.ModelId,
            SegmentStartSequence: earliest,
            SegmentCursor: cursor);

        var identity = new M4ThreadIdentityRecord(
            ThreadKey: threadKey,
            WorkspacePath: run.Project?.Root ?? "legacy-unbound",
            Title: string.IsNullOrWhiteSpace(run.Goal) ? $"Legacy run {run.Id:D}" : run.Goal,
            OwnerAccountId: HostOwnerAccountId,
            ActiveSegment: segment,
            PriorSegments: null,
            LegacyReadOnly: false,
            LegacyRunId: run.Id.ToString("D"));

        var createdAt = run.Events.FirstOrDefault()?.RecordedAt ?? run.Staffing?.StartedAt ?? migratedAt;
        var updatedAt = run.Events.LastOrDefault()?.RecordedAt ?? migratedAt;

        return new M4StoredThread(
            Identity: identity,
            ActiveWorkRunning: isRunning,
            PendingApprovalIds: pendingApprovals,
            PendingQuestionIds: [],
            PendingRecoveryDecisionIds: pendingRecovery,
            RecordedCompletions: completions,
            ReadPositions: [],
            EarliestAvailableSequence: earliest,
            CurrentCursor: cursor,
            Events: events,
            SettledReceipts: [],
            CreatedAt: createdAt,
            UpdatedAt: updatedAt,
            LatestRootCompletionId: latestRootCompletionId,
            ReviewedCompletionId: null,
            ActiveSettlement: null);
    }

    private static M4ThreadEvent[] ConvertLegacyEvents(
        M4ThreadKey threadKey,
        string segmentId,
        RunEvent[] legacyEvents,
        DateTimeOffset fallbackTimestamp)
    {
        var list = new List<M4ThreadEvent>(legacyEvents.Length);
        var nextSequence = 1L;
        foreach (var ev in legacyEvents)
        {
            var seq = ev.Number > 0 ? ev.Number : nextSequence;
            if (seq < nextSequence) seq = nextSequence;
            list.Add(new M4ThreadEvent(
                ThreadKey: threadKey,
                Sequence: seq,
                SegmentId: segmentId,
                EventKind: $"legacy.{NormalizeKind(ev.Kind)}",
                Summary: ev.Text,
                RecordedAt: ev.RecordedAt ?? fallbackTimestamp,
                NativeTurnId: null,
                CompletionId: null,
                DecisionId: ev.ActionId?.ToString("D")));
            nextSequence = seq + 1;
        }
        return list.ToArray();
    }

    private static string NormalizeKind(string kind)
    {
        if (string.IsNullOrWhiteSpace(kind)) return "event";
        var sb = new StringBuilder(kind.Length);
        foreach (var ch in kind.Trim().ToLowerInvariant())
        {
            sb.Append(char.IsLetterOrDigit(ch) ? ch : '_');
        }
        return sb.ToString();
    }

    private static M4HarnessKind InferLegacyHarnessKind(string? connectionId)
    {
        if (string.IsNullOrWhiteSpace(connectionId)) return M4HarnessKind.DeepSeekHarness;
        var lower = connectionId.ToLowerInvariant();
        if (lower.Contains("codex", StringComparison.Ordinal)) return M4HarnessKind.Codex;
        if (lower.Contains("claude", StringComparison.Ordinal)) return M4HarnessKind.ClaudeCode;
        if (lower.Contains("kimi", StringComparison.Ordinal)) return M4HarnessKind.KimiDesktop;
        if (lower.Contains("zcode", StringComparison.Ordinal) || lower.Contains("zai", StringComparison.Ordinal))
            return M4HarnessKind.ZCode;
        return M4HarnessKind.DeepSeekHarness;
    }

    private M4ThreadStoreDocument LoadOrInitialize()
    {
        if (!File.Exists(StorePath))
        {
            return new M4ThreadStoreDocument(
                ContractVersion: M4ContractVersion.Current,
                SchemaVersion: CurrentSchemaVersion,
                EnvironmentId: EnvironmentId,
                HostOwnerAccountId: HostOwnerAccountId,
                Migration: null,
                Threads: []);
        }

        var json = File.ReadAllText(StorePath, Encoding.UTF8);
        var loaded = M4ContractJson.Deserialize<M4ThreadStoreDocument>(json);
        if (!string.Equals(loaded.EnvironmentId, EnvironmentId, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Sidecar store environmentId '{loaded.EnvironmentId}' does not match host environmentId '{EnvironmentId}'.");
        }
        return loaded;
    }

    private void SaveThreadLocked(M4StoredThread thread)
    {
        var list = document.Threads.ToList();
        var index = list.FindIndex(t => t.ThreadKey == thread.ThreadKey);
        if (index >= 0) list[index] = thread;
        else list.Add(thread);
        list.Sort((a, b) => string.CompareOrdinal(a.ThreadKey.ToCompositeKey(), b.ThreadKey.ToCompositeKey()));
        SaveDocumentLocked(document with { Threads = list.ToArray() });
    }

    private void SaveThreadAndMigrationLocked(M4StoredThread thread, M4LegacyMigrationState migration)
    {
        var list = document.Threads.ToList();
        var index = list.FindIndex(t => t.ThreadKey == thread.ThreadKey);
        if (index >= 0) list[index] = thread;
        else list.Add(thread);
        list.Sort((a, b) => string.CompareOrdinal(a.ThreadKey.ToCompositeKey(), b.ThreadKey.ToCompositeKey()));
        SaveDocumentLocked(document with { Migration = migration, Threads = list.ToArray() });
    }

    private void SaveDocumentLocked(M4ThreadStoreDocument next)
    {
        var tmp = StorePath + ".tmp";
        var json = M4ContractJson.Serialize(next);
        File.WriteAllText(tmp, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tmp, StorePath, overwrite: true);
        document = next;
    }

    private void CleanupOrphanedTempFile()
    {
        var tmp = StorePath + ".tmp";
        if (File.Exists(tmp))
        {
            try { File.Delete(tmp); } catch { }
        }
    }
}
