using System.Text.Json;
using Harness.Core.M4.Contracts;
using Harness.Infrastructure.M4.Threads;

namespace Harness.Coordinator.M4.Threads;

/// <summary>Outcome of executing a host-authoritative thread or review command.</summary>
public sealed record M4ThreadCommandResult(
    M4CommandReceipt Receipt,
    M4ThreadReviewProjection? Projection,
    bool RestartsNativeWork = false);

/// <summary>
/// Host-side concurrent thread state and review coordinator backed by `M4ThreadStore`.
/// Enforces per-thread isolation keyed by `(environmentId, localThreadId)`, priority-ordered
/// review projection, commandId idempotency, completion/decision fences, viewer revocation,
/// legacy read-only archival fences, and the pending-review hold over upstream auto-settlement.
/// </summary>
public sealed class M4ThreadCoordinator
{
    private readonly M4ThreadStore store;
    private readonly Func<DateTimeOffset> clock;
    private readonly Func<string> idGenerator;

    public M4ThreadCoordinator(
        M4ThreadStore store,
        Func<DateTimeOffset>? clock = null,
        Func<string>? idGenerator = null)
    {
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.clock = clock ?? (() => DateTimeOffset.UtcNow);
        this.idGenerator = idGenerator ?? (() => Guid.NewGuid().ToString("N")[..12]);
    }

    public M4ThreadStore Store => store;

    /// <summary>Creates or updates a durable thread binding keyed strictly by (environmentId, localThreadId).</summary>
    public M4StoredThread CreateOrBindThread(
        M4ThreadKey threadKey,
        string workspacePath,
        string title,
        M4ExecutionSegmentBinding initialSegment,
        bool startWorking = false,
        bool legacyReadOnly = false,
        string? legacyRunId = null,
        DateTimeOffset? createdAt = null)
    {
        if (string.IsNullOrWhiteSpace(threadKey.EnvironmentId) || string.IsNullOrWhiteSpace(threadKey.LocalThreadId))
            throw new ArgumentException("Thread key requires non-empty environmentId and localThreadId.", nameof(threadKey));

        var now = createdAt ?? clock();
        var identity = new M4ThreadIdentityRecord(
            ThreadKey: threadKey,
            WorkspacePath: workspacePath,
            Title: title,
            OwnerAccountId: store.HostOwnerAccountId,
            ActiveSegment: initialSegment,
            PriorSegments: null,
            LegacyReadOnly: legacyReadOnly,
            LegacyRunId: legacyRunId);

        var thread = new M4StoredThread(
            Identity: identity,
            ActiveWorkRunning: startWorking,
            PendingApprovalIds: [],
            PendingQuestionIds: [],
            PendingRecoveryDecisionIds: [],
            RecordedCompletions: [],
            ReadPositions: [],
            EarliestAvailableSequence: initialSegment.SegmentStartSequence,
            CurrentCursor: initialSegment.SegmentCursor,
            Events: [],
            SettledReceipts: [],
            CreatedAt: now,
            UpdatedAt: now,
            LatestRootCompletionId: null,
            ReviewedCompletionId: null,
            ActiveSettlement: null);

        return store.UpsertThread(thread);
    }

    /// <summary>Seeds a durable thread directly from a K0 `M4ThreadReviewState` (useful for tests and replay).</summary>
    public M4StoredThread SeedFromReviewState(
        M4ThreadReviewState reviewState,
        M4ExecutionSegmentBinding? segment = null,
        string workspacePath = "workspace",
        string title = "Seeded thread",
        M4ThreadEvent[]? events = null,
        long? earliestAvailableSequence = null,
        DateTimeOffset? createdAt = null)
    {
        var now = createdAt ?? clock();
        var seg = segment ?? new M4ExecutionSegmentBinding(
            SegmentId: $"seg-{reviewState.ThreadKey.LocalThreadId}",
            HarnessInstanceId: "inst-host-default",
            HarnessKind: M4HarnessKind.Codex,
            AccountRef: reviewState.HostOwnerAccountId,
            SessionOwnership: M4SessionOwnership.Managed,
            NativeSessionId: $"native-{reviewState.ThreadKey.LocalThreadId}",
            NativeTurnId: null,
            EffectiveModelId: "codex-standard",
            SegmentStartSequence: earliestAvailableSequence ?? (reviewState.CurrentCursor > 0 ? 1 : 0),
            SegmentCursor: reviewState.CurrentCursor);

        var identity = new M4ThreadIdentityRecord(
            ThreadKey: reviewState.ThreadKey,
            WorkspacePath: workspacePath,
            Title: title,
            OwnerAccountId: reviewState.HostOwnerAccountId,
            ActiveSegment: seg,
            PriorSegments: null,
            LegacyReadOnly: false,
            LegacyRunId: null);

        var storedEvents = events ?? [];
        var earliest = earliestAvailableSequence
            ?? (storedEvents.Length > 0 ? storedEvents.Min(e => e.Sequence) : (reviewState.CurrentCursor > 0 ? 1L : 0L));

        var thread = new M4StoredThread(
            Identity: identity,
            ActiveWorkRunning: reviewState.ActiveWorkRunning,
            PendingApprovalIds: reviewState.PendingApprovalIds.ToArray(),
            PendingQuestionIds: reviewState.PendingQuestionIds.ToArray(),
            PendingRecoveryDecisionIds: reviewState.PendingRecoveryDecisionIds.ToArray(),
            RecordedCompletions: reviewState.RecordedCompletions.ToArray(),
            ReadPositions: reviewState.ReadPosition == null ? [] : [reviewState.ReadPosition],
            EarliestAvailableSequence: earliest,
            CurrentCursor: reviewState.CurrentCursor,
            Events: storedEvents,
            SettledReceipts: reviewState.SettledReceipts.ToArray(),
            CreatedAt: now,
            UpdatedAt: now,
            LatestRootCompletionId: reviewState.LatestRootCompletionId,
            ReviewedCompletionId: reviewState.ReviewedCompletionId,
            ActiveSettlement: reviewState.ActiveSettlement);

        return store.UpsertThread(thread);
    }

    public M4SidebarQueryResult ListSidebar(M4ActorContext actor, string? environmentFilter = null)
    {
        if (actor.ViewerRevoked)
            return new M4SidebarQueryResult(false, "viewer_revoked", null);
        if (!string.Equals(actor.AccountId, store.HostOwnerAccountId, StringComparison.Ordinal))
            return new M4SidebarQueryResult(false, "account_mismatch", null);

        var threads = store.ListAll()
            .Where(t => string.Equals(t.Identity.OwnerAccountId, actor.AccountId, StringComparison.Ordinal));
        if (!string.IsNullOrWhiteSpace(environmentFilter))
        {
            threads = threads.Where(t =>
                string.Equals(t.ThreadKey.EnvironmentId, environmentFilter, StringComparison.Ordinal));
        }

        return new M4SidebarQueryResult(true, null, M4ReviewProjector.GroupForSidebar(threads, actor.AccountId));
    }

    public M4ThreadReviewProjection? GetProjection(M4ThreadKey threadKey, M4ActorContext actor)
    {
        if (actor.ViewerRevoked) return null;
        var thread = store.Find(threadKey);
        if (thread == null || !string.Equals(thread.Identity.OwnerAccountId, actor.AccountId, StringComparison.Ordinal))
            return null;
        return M4ReviewProjector.Project(thread, actor.AccountId);
    }

    public M4StoredThread? GetThread(M4ThreadKey threadKey, M4ActorContext actor)
    {
        if (actor.ViewerRevoked) return null;
        var thread = store.Find(threadKey);
        if (thread == null || !string.Equals(thread.Identity.OwnerAccountId, actor.AccountId, StringComparison.Ordinal))
            return null;
        return thread;
    }

    /// <summary>Per-thread cursor replay enforcing authorization, gap detection, and independent sequences.</summary>
    public M4CursorReplayResponse ReplayEvents(M4CursorReplayRequest request)
    {
        var thread = store.Find(request.ThreadKey);
        if (thread == null)
        {
            return new M4CursorReplayResponse(
                ThreadKey: request.ThreadKey,
                Status: M4ReplayStatus.Denied,
                EarliestAvailableSequence: 0,
                LatestSequence: 0,
                NextCursor: request.ClientLastSequence,
                GapDetected: false,
                HasMore: false,
                ReconcileStatus: M4ReconcileStatus.None,
                Events: [],
                DenialReasonCode: "thread_not_found");
        }

        var readPos = thread.ReadPositions.FirstOrDefault(r =>
            string.Equals(r.AccountId, request.Actor.AccountId, StringComparison.Ordinal));

        var input = new M4CursorScenarioInput(
            HostOwnerAccountId: thread.Identity.OwnerAccountId,
            EarliestAvailableSequence: thread.EarliestAvailableSequence,
            LatestSequence: thread.CurrentCursor,
            HostEvents: thread.Events,
            Request: request,
            ReadPosition: readPos);

        return M4ContractRules.EvaluateCursorReplay(input);
    }

    /// <summary>
    /// Host-side gate blocking upstream T3 `ThreadSettlementService` auto-settlement when a thread
    /// holds a pending review, pending decision, or active work.
    /// </summary>
    public M4UpstreamAutoSettleDecision TryUpstreamAutoSettle(M4ThreadKey threadKey, string reason)
    {
        _ = reason;
        var thread = store.Find(threadKey)
            ?? throw new InvalidOperationException($"Unknown thread {threadKey.ToCompositeKey()}.");
        return M4ReviewProjector.EvaluateUpstreamAutoSettle(thread);
    }

    public M4ThreadCommandResult SubmitTurn(
        M4ThreadKey threadKey,
        M4ActorContext actor,
        string commandId,
        string prompt,
        string? nativeTurnId = null,
        string? effectiveModelId = null,
        string? receiptIdOverride = null,
        DateTimeOffset? timestamp = null)
    {
        var now = timestamp ?? clock();
        var nextReceiptId = receiptIdOverride ?? $"rcpt-{idGenerator()}";

        return store.UpdateThread(threadKey, existing =>
        {
            if (TryGateCommand(existing, threadKey, actor, commandId, nextReceiptId, now, allowLegacyReadOnly: false) is { } gated)
                return (null, gated);

            var thread = existing!;
            var nextSeq = thread.CurrentCursor + 1;
            var updatedSegment = thread.Identity.ActiveSegment with
            {
                NativeTurnId = nativeTurnId ?? thread.Identity.ActiveSegment.NativeTurnId,
                EffectiveModelId = effectiveModelId ?? thread.Identity.ActiveSegment.EffectiveModelId,
                SegmentCursor = nextSeq
            };

            var ev = new M4ThreadEvent(
                ThreadKey: threadKey,
                Sequence: nextSeq,
                SegmentId: updatedSegment.SegmentId,
                EventKind: "turn_submitted",
                Summary: prompt,
                RecordedAt: now,
                NativeTurnId: updatedSegment.NativeTurnId);

            var updated = thread with
            {
                Identity = thread.Identity with { ActiveSegment = updatedSegment },
                ActiveWorkRunning = true,
                EarliestAvailableSequence = thread.EarliestAvailableSequence == 0 ? nextSeq : thread.EarliestAvailableSequence,
                CurrentCursor = nextSeq,
                Events = [.. thread.Events, ev],
                UpdatedAt = now
            };

            var projection = M4ReviewProjector.Project(updated, actor.AccountId);
            var receipt = new M4CommandReceipt(
                CommandId: commandId,
                ReceiptId: nextReceiptId,
                ThreadKey: threadKey,
                Outcome: M4CommandOutcome.Applied,
                Deduplicated: false,
                EffectApplied: true,
                OriginalCommandId: commandId,
                AppliedAt: now,
                ResultingGroup: projection.Group,
                ResultingCursor: nextSeq);

            updated = updated with { SettledReceipts = [.. updated.SettledReceipts, receipt] };
            return (updated, new M4ThreadCommandResult(receipt, projection, RestartsNativeWork: true));
        });
    }

    /// <summary>
    /// Appends one producer delta to the currently bound turn. The expected chunk index is
    /// derived from durable events, so replay after a process restart returns the prior chunk
    /// instead of allocating another sequence. A delayed producer for an older turn is ignored.
    /// </summary>
    public M4ThreadEvent? AppendTurnDelta(
        M4ThreadKey threadKey,
        M4ActorContext actor,
        string nativeTurnId,
        int expectedChunkIndex,
        string literalText,
        DateTimeOffset? timestamp = null)
    {
        if (string.IsNullOrWhiteSpace(nativeTurnId)) throw new ArgumentException("Native turn ID is required.", nameof(nativeTurnId));
        if (expectedChunkIndex < 0) throw new ArgumentOutOfRangeException(nameof(expectedChunkIndex));
        ArgumentNullException.ThrowIfNull(literalText);
        var now = timestamp ?? clock();

        return store.UpdateThread<M4ThreadEvent?>(threadKey, existing =>
        {
            if (existing == null || actor.ViewerRevoked ||
                !string.Equals(actor.AccountId, existing.Identity.OwnerAccountId, StringComparison.Ordinal) ||
                !existing.ActiveWorkRunning ||
                !string.Equals(existing.Identity.ActiveSegment.NativeTurnId, nativeTurnId, StringComparison.Ordinal))
                return (null, (M4ThreadEvent?)null);

            var turnDeltas = existing.Events
                .Where(e => e.EventKind == "turn_delta" &&
                    string.Equals(e.NativeTurnId, nativeTurnId, StringComparison.Ordinal))
                .OrderBy(e => e.Sequence)
                .ToArray();
            if (expectedChunkIndex < turnDeltas.Length)
                return (null, turnDeltas[expectedChunkIndex]);
            if (expectedChunkIndex != turnDeltas.Length)
                return (null, (M4ThreadEvent?)null);

            var nextSequence = existing.CurrentCursor + 1;
            var segment = existing.Identity.ActiveSegment with { SegmentCursor = nextSequence };
            var delta = new M4ThreadEvent(
                ThreadKey: threadKey,
                Sequence: nextSequence,
                SegmentId: segment.SegmentId,
                EventKind: "turn_delta",
                Summary: literalText,
                RecordedAt: now,
                NativeTurnId: nativeTurnId);
            var updated = existing with
            {
                Identity = existing.Identity with { ActiveSegment = segment },
                EarliestAvailableSequence = existing.EarliestAvailableSequence == 0 ? nextSequence : existing.EarliestAvailableSequence,
                CurrentCursor = nextSequence,
                Events = [.. existing.Events, delta],
                UpdatedAt = now
            };
            return (updated, delta);
        });
    }

    /// <summary>Stops the currently active native turn and records its disposition durably.</summary>
    public M4ThreadCommandResult InterruptTurn(
        M4ThreadKey threadKey,
        M4ActorContext actor,
        string commandId,
        string nativeTurnId,
        string? receiptIdOverride = null,
        DateTimeOffset? timestamp = null)
    {
        if (string.IsNullOrWhiteSpace(nativeTurnId))
            throw new ArgumentException("Native turn ID is required.", nameof(nativeTurnId));

        var now = timestamp ?? clock();
        var nextReceiptId = receiptIdOverride ?? $"rcpt-{idGenerator()}";

        return store.UpdateThread(threadKey, existing =>
        {
            if (TryGateCommand(existing, threadKey, actor, commandId, nextReceiptId, now,
                    allowLegacyReadOnly: false) is { } gated)
                return (null, gated);

            var thread = existing!;
            if (!thread.ActiveWorkRunning ||
                !string.Equals(thread.Identity.ActiveSegment.NativeTurnId, nativeTurnId, StringComparison.Ordinal))
            {
                var projection = M4ReviewProjector.Project(thread, actor.AccountId);
                var staleReceipt = new M4CommandReceipt(
                    CommandId: commandId,
                    ReceiptId: nextReceiptId,
                    ThreadKey: threadKey,
                    Outcome: M4CommandOutcome.RejectedStale,
                    Deduplicated: false,
                    EffectApplied: false,
                    OriginalCommandId: commandId,
                    AppliedAt: now,
                    ResultingGroup: projection.Group,
                    ResultingCursor: thread.CurrentCursor,
                    ReasonCode: "stale_fence",
                    ReasonDetail: "The requested native turn is no longer active.");
                return (null, new M4ThreadCommandResult(staleReceipt, projection));
            }

            var nextSequence = thread.CurrentCursor + 1;
            var decisionId = $"stopped-{commandId}";
            var ev = new M4ThreadEvent(
                ThreadKey: threadKey,
                Sequence: nextSequence,
                SegmentId: thread.Identity.ActiveSegment.SegmentId,
                EventKind: "recovery_decision_requested",
                Summary: "Stopped",
                RecordedAt: now,
                NativeTurnId: nativeTurnId,
                DecisionId: decisionId);
            var updatedSegment = thread.Identity.ActiveSegment with
            {
                NativeTurnId = null,
                SegmentCursor = nextSequence
            };
            var updated = thread with
            {
                Identity = thread.Identity with { ActiveSegment = updatedSegment },
                ActiveWorkRunning = false,
                PendingApprovalIds = [],
                PendingQuestionIds = [],
                PendingRecoveryDecisionIds = [decisionId],
                EarliestAvailableSequence = thread.EarliestAvailableSequence == 0
                    ? nextSequence
                    : thread.EarliestAvailableSequence,
                CurrentCursor = nextSequence,
                Events = [.. thread.Events, ev],
                UpdatedAt = now
            };

            var resultingProjection = M4ReviewProjector.Project(updated, actor.AccountId);
            var receipt = new M4CommandReceipt(
                CommandId: commandId,
                ReceiptId: nextReceiptId,
                ThreadKey: threadKey,
                Outcome: M4CommandOutcome.Applied,
                Deduplicated: false,
                EffectApplied: true,
                OriginalCommandId: commandId,
                AppliedAt: now,
                ResultingGroup: resultingProjection.Group,
                ResultingCursor: nextSequence,
                ReasonCode: "stopped",
                ReasonDetail: "Stopped");

            updated = updated with { SettledReceipts = [.. updated.SettledReceipts, receipt] };
            return (updated, new M4ThreadCommandResult(receipt, resultingProjection));
        });
    }

    public M4ThreadCommandResult RecordDecisionRequested(
        M4ThreadKey threadKey,
        M4ActorContext actor,
        string commandId,
        M4AttentionReason decisionKind,
        string decisionId,
        string summary,
        string? receiptIdOverride = null,
        DateTimeOffset? timestamp = null)
    {
        if (decisionKind is not (M4AttentionReason.ApprovalNeeded or M4AttentionReason.Question or M4AttentionReason.RecoveryDecision))
            throw new ArgumentException("Decision kind must be ApprovalNeeded, Question, or RecoveryDecision.", nameof(decisionKind));

        var now = timestamp ?? clock();
        var nextReceiptId = receiptIdOverride ?? $"rcpt-{idGenerator()}";

        return store.UpdateThread(threadKey, existing =>
        {
            if (TryGateCommand(existing, threadKey, actor, commandId, nextReceiptId, now, allowLegacyReadOnly: false) is { } gated)
                return (null, gated);

            var thread = existing!;
            var nextSeq = thread.CurrentCursor + 1;

            var approvals = thread.PendingApprovalIds;
            var questions = thread.PendingQuestionIds;
            var recovery = thread.PendingRecoveryDecisionIds;
            string eventKind;

            switch (decisionKind)
            {
                case M4AttentionReason.ApprovalNeeded:
                    if (!approvals.Contains(decisionId, StringComparer.Ordinal))
                        approvals = [.. approvals, decisionId];
                    eventKind = "approval_requested";
                    break;
                case M4AttentionReason.Question:
                    if (!questions.Contains(decisionId, StringComparer.Ordinal))
                        questions = [.. questions, decisionId];
                    eventKind = "question_requested";
                    break;
                default:
                    if (!recovery.Contains(decisionId, StringComparer.Ordinal))
                        recovery = [.. recovery, decisionId];
                    eventKind = "recovery_decision_requested";
                    break;
            }

            var ev = new M4ThreadEvent(
                ThreadKey: threadKey,
                Sequence: nextSeq,
                SegmentId: thread.Identity.ActiveSegment.SegmentId,
                EventKind: eventKind,
                Summary: summary,
                RecordedAt: now,
                NativeTurnId: thread.Identity.ActiveSegment.NativeTurnId,
                DecisionId: decisionId);

            var updated = thread with
            {
                PendingApprovalIds = approvals,
                PendingQuestionIds = questions,
                PendingRecoveryDecisionIds = recovery,
                EarliestAvailableSequence = thread.EarliestAvailableSequence == 0 ? nextSeq : thread.EarliestAvailableSequence,
                CurrentCursor = nextSeq,
                Events = [.. thread.Events, ev],
                UpdatedAt = now
            };

            var projection = M4ReviewProjector.Project(updated, actor.AccountId);
            var receipt = new M4CommandReceipt(
                CommandId: commandId,
                ReceiptId: nextReceiptId,
                ThreadKey: threadKey,
                Outcome: M4CommandOutcome.Applied,
                Deduplicated: false,
                EffectApplied: true,
                OriginalCommandId: commandId,
                AppliedAt: now,
                ResultingGroup: projection.Group,
                ResultingCursor: nextSeq);

            updated = updated with { SettledReceipts = [.. updated.SettledReceipts, receipt] };
            return (updated, new M4ThreadCommandResult(receipt, projection));
        });
    }

    public M4ThreadCommandResult ResolveDecision(
        M4ThreadKey threadKey,
        M4ActorContext actor,
        string commandId,
        string expectedDecisionId,
        bool approved,
        string? summary = null,
        string? receiptIdOverride = null,
        DateTimeOffset? timestamp = null)
    {
        var now = timestamp ?? clock();
        var nextReceiptId = receiptIdOverride ?? $"rcpt-{idGenerator()}";

        return store.UpdateThread(threadKey, existing =>
        {
            if (TryGateCommand(existing, threadKey, actor, commandId, nextReceiptId, now, allowLegacyReadOnly: false) is { } gated)
                return (null, gated);

            var thread = existing!;
            var inApprovals = thread.PendingApprovalIds.Contains(expectedDecisionId, StringComparer.Ordinal);
            var inQuestions = thread.PendingQuestionIds.Contains(expectedDecisionId, StringComparer.Ordinal);
            var inRecovery = thread.PendingRecoveryDecisionIds.Contains(expectedDecisionId, StringComparer.Ordinal);

            if (!inApprovals && !inQuestions && !inRecovery)
            {
                var currentProj = M4ReviewProjector.Project(thread, actor.AccountId);
                var staleReceipt = new M4CommandReceipt(
                    CommandId: commandId,
                    ReceiptId: nextReceiptId,
                    ThreadKey: threadKey,
                    Outcome: M4CommandOutcome.RejectedStale,
                    Deduplicated: false,
                    EffectApplied: false,
                    OriginalCommandId: commandId,
                    AppliedAt: now,
                    ResultingGroup: currentProj.Group,
                    ResultingCursor: thread.CurrentCursor,
                    ReasonCode: "stale_fence",
                    ReasonDetail: "Expected pending decision is no longer active.");
                return (null, new M4ThreadCommandResult(staleReceipt, currentProj));
            }

            var nextSeq = thread.CurrentCursor + 1;
            var approvals = thread.PendingApprovalIds.Where(id => id != expectedDecisionId).ToArray();
            var questions = thread.PendingQuestionIds.Where(id => id != expectedDecisionId).ToArray();
            var recovery = thread.PendingRecoveryDecisionIds.Where(id => id != expectedDecisionId).ToArray();

            var ev = new M4ThreadEvent(
                ThreadKey: threadKey,
                Sequence: nextSeq,
                SegmentId: thread.Identity.ActiveSegment.SegmentId,
                EventKind: approved ? "decision_approved" : "decision_denied",
                Summary: summary ?? (approved ? $"Approved {expectedDecisionId}." : $"Denied {expectedDecisionId}."),
                RecordedAt: now,
                NativeTurnId: thread.Identity.ActiveSegment.NativeTurnId,
                DecisionId: expectedDecisionId);

            // If a decision is denied, record a root completion needing review so the denial stays visible for disposition.
            var completions = thread.RecordedCompletions;
            var latestRoot = thread.LatestRootCompletionId;
            var activeRunning = thread.ActiveWorkRunning;
            if (!approved)
            {
                activeRunning = false;
                var denialCompletionId = $"denial-{expectedDecisionId}";
                if (!completions.Any(c => string.Equals(c.CompletionId, denialCompletionId, StringComparison.Ordinal)))
                {
                    var denialRecord = new M4CompletionRecord(
                        CompletionId: denialCompletionId,
                        ThreadKey: threadKey,
                        SegmentId: thread.Identity.ActiveSegment.SegmentId,
                        NativeTurnId: thread.Identity.ActiveSegment.NativeTurnId ?? $"turn-{expectedDecisionId}",
                        IsRootCompletion: true,
                        TerminalStatus: M4TerminalStatus.Denied,
                        CompletedAt: now,
                        Summary: summary ?? $"Decision {expectedDecisionId} was denied.",
                        ChangedFilesCount: 0,
                        ArtifactsCount: 0,
                        EventSequence: nextSeq);
                    completions = [.. completions, denialRecord];
                    latestRoot = denialCompletionId;
                }
            }

            var updated = thread with
            {
                ActiveWorkRunning = activeRunning,
                PendingApprovalIds = approvals,
                PendingQuestionIds = questions,
                PendingRecoveryDecisionIds = recovery,
                RecordedCompletions = completions,
                LatestRootCompletionId = latestRoot,
                EarliestAvailableSequence = thread.EarliestAvailableSequence == 0 ? nextSeq : thread.EarliestAvailableSequence,
                CurrentCursor = nextSeq,
                Events = [.. thread.Events, ev],
                UpdatedAt = now
            };

            var projection = M4ReviewProjector.Project(updated, actor.AccountId);
            var receipt = new M4CommandReceipt(
                CommandId: commandId,
                ReceiptId: nextReceiptId,
                ThreadKey: threadKey,
                Outcome: M4CommandOutcome.Applied,
                Deduplicated: false,
                EffectApplied: true,
                OriginalCommandId: commandId,
                AppliedAt: now,
                ResultingGroup: projection.Group,
                ResultingCursor: nextSeq);

            updated = updated with { SettledReceipts = [.. updated.SettledReceipts, receipt] };
            return (updated, new M4ThreadCommandResult(receipt, projection));
        });
    }

    /// <summary>
    /// Records a root or child completion event.
    /// Root completions create exactly one pending review item; child completions leave the running parent
    /// in Working; duplicate completion events dedupe by (threadKey, completionId).
    /// </summary>
    public M4ThreadCommandResult RecordCompletion(
        M4ThreadKey threadKey,
        M4ActorContext actor,
        string commandId,
        M4CompletionRecord completion,
        string? receiptIdOverride = null,
        DateTimeOffset? timestamp = null)
    {
        if (completion.ThreadKey != threadKey)
            throw new ArgumentException("Completion threadKey does not match target threadKey.", nameof(completion));

        var now = timestamp ?? clock();
        var nextReceiptId = receiptIdOverride ?? $"rcpt-{idGenerator()}";

        return store.UpdateThread(threadKey, existing =>
        {
            if (TryGateCommand(existing, threadKey, actor, commandId, nextReceiptId, now, allowLegacyReadOnly: false) is { } gated)
                return (null, gated);

            var thread = existing!;

            // Deduplicate by (threadKey, completionId) even when delivered under a new commandId.
            var alreadyRecorded = thread.RecordedCompletions.Any(c =>
                string.Equals(c.CompletionId, completion.CompletionId, StringComparison.Ordinal));
            if (alreadyRecorded)
            {
                var projDup = M4ReviewProjector.Project(thread, actor.AccountId);
                var dupReceipt = new M4CommandReceipt(
                    CommandId: commandId,
                    ReceiptId: nextReceiptId,
                    ThreadKey: threadKey,
                    Outcome: M4CommandOutcome.Replayed,
                    Deduplicated: true,
                    EffectApplied: false,
                    OriginalCommandId: commandId,
                    AppliedAt: now,
                    ResultingGroup: projDup.Group,
                    ResultingCursor: thread.CurrentCursor,
                    ReasonCode: "duplicate_completion",
                    ReasonDetail: $"Completion '{completion.CompletionId}' was already recorded for this thread.");
                var updatedDup = thread with { SettledReceipts = [.. thread.SettledReceipts, dupReceipt] };
                return (updatedDup, new M4ThreadCommandResult(dupReceipt, projDup));
            }

            var nextCursor = Math.Max(thread.CurrentCursor, completion.EventSequence);
            var eventSeq = completion.EventSequence > thread.CurrentCursor
                ? completion.EventSequence
                : thread.CurrentCursor + 1;
            nextCursor = Math.Max(nextCursor, eventSeq);

            var ev = new M4ThreadEvent(
                ThreadKey: threadKey,
                Sequence: eventSeq,
                SegmentId: completion.SegmentId,
                EventKind: completion.IsRootCompletion ? "root_completed" : "child_completed",
                Summary: completion.Summary,
                RecordedAt: completion.CompletedAt,
                NativeTurnId: completion.NativeTurnId,
                CompletionId: completion.CompletionId);

            var updated = completion.IsRootCompletion
                ? thread with
                {
                    Identity = thread.Identity with
                    {
                        ActiveSegment = thread.Identity.ActiveSegment with { SegmentCursor = nextCursor }
                    },
                    ActiveWorkRunning = false,
                    RecordedCompletions = [.. thread.RecordedCompletions, completion],
                    LatestRootCompletionId = completion.CompletionId,
                    EarliestAvailableSequence = thread.EarliestAvailableSequence == 0 ? eventSeq : thread.EarliestAvailableSequence,
                    CurrentCursor = nextCursor,
                    Events = [.. thread.Events, ev],
                    UpdatedAt = now
                }
                : thread with
                {
                    Identity = thread.Identity with
                    {
                        ActiveSegment = thread.Identity.ActiveSegment with { SegmentCursor = nextCursor }
                    },
                    // Child completion while parent continues: ActiveWorkRunning & LatestRootCompletionId unchanged!
                    RecordedCompletions = [.. thread.RecordedCompletions, completion],
                    EarliestAvailableSequence = thread.EarliestAvailableSequence == 0 ? eventSeq : thread.EarliestAvailableSequence,
                    CurrentCursor = nextCursor,
                    Events = [.. thread.Events, ev],
                    UpdatedAt = now
                };

            var projection = M4ReviewProjector.Project(updated, actor.AccountId);
            var receipt = new M4CommandReceipt(
                CommandId: commandId,
                ReceiptId: nextReceiptId,
                ThreadKey: threadKey,
                Outcome: M4CommandOutcome.Applied,
                Deduplicated: false,
                EffectApplied: true,
                OriginalCommandId: commandId,
                AppliedAt: now,
                ResultingGroup: projection.Group,
                ResultingCursor: nextCursor);

            updated = updated with { SettledReceipts = [.. updated.SettledReceipts, receipt] };
            return (updated, new M4ThreadCommandResult(receipt, projection));
        });
    }

    /// <summary>
    /// Marks the latest root completion reviewed and settles it if no other decisions or active work remain.
    /// Fenced strictly to `expectedCompletionId == LatestRootCompletionId`; idempotent by `commandId`.
    /// </summary>
    public M4ThreadCommandResult MarkReviewedAndSettle(
        M4ThreadKey threadKey,
        M4ActorContext actor,
        string commandId,
        string expectedCompletionId,
        string? receiptIdOverride = null,
        string? settlementIdOverride = null,
        DateTimeOffset? timestamp = null)
    {
        var now = timestamp ?? clock();
        var nextReceiptId = receiptIdOverride ?? $"rcpt-{idGenerator()}";

        return store.UpdateThread(threadKey, existing =>
        {
            if (TryGateCommand(existing, threadKey, actor, commandId, nextReceiptId, now, allowLegacyReadOnly: false) is { } gated)
                return (null, gated);

            var thread = existing!;

            if (string.IsNullOrWhiteSpace(thread.LatestRootCompletionId) ||
                !string.Equals(expectedCompletionId, thread.LatestRootCompletionId, StringComparison.Ordinal))
            {
                var projStale = M4ReviewProjector.Project(thread, actor.AccountId);
                var staleReceipt = new M4CommandReceipt(
                    CommandId: commandId,
                    ReceiptId: nextReceiptId,
                    ThreadKey: threadKey,
                    Outcome: M4CommandOutcome.RejectedStale,
                    Deduplicated: false,
                    EffectApplied: false,
                    OriginalCommandId: commandId,
                    AppliedAt: now,
                    ResultingGroup: projStale.Group,
                    ResultingCursor: thread.CurrentCursor,
                    ReasonCode: "stale_completion_id",
                    ReasonDetail: "Expected completion ID does not match latest root completion.");
                return (null, new M4ThreadCommandResult(staleReceipt, projStale));
            }

            var nextSeq = thread.CurrentCursor + 1;
            var settlement = new M4SettlementRecord(
                SettlementId: settlementIdOverride ?? $"stl-{idGenerator()}",
                ReviewedCompletionId: expectedCompletionId,
                SettledByAccountId: actor.AccountId,
                SettledByClientId: actor.ClientId,
                SettledAt: now,
                Undoable: true,
                UndoExpiresAt: now.AddSeconds(15),
                UndoneAt: null);

            var ev = new M4ThreadEvent(
                ThreadKey: threadKey,
                Sequence: nextSeq,
                SegmentId: thread.Identity.ActiveSegment.SegmentId,
                EventKind: "review_settled",
                Summary: $"Marked completion {expectedCompletionId} reviewed & settled.",
                RecordedAt: now,
                CompletionId: expectedCompletionId);

            var updated = thread with
            {
                ReviewedCompletionId = expectedCompletionId,
                ActiveSettlement = settlement,
                EarliestAvailableSequence = thread.EarliestAvailableSequence == 0 ? nextSeq : thread.EarliestAvailableSequence,
                CurrentCursor = nextSeq,
                Events = [.. thread.Events, ev],
                UpdatedAt = now
            };

            // Note: If an approval/question/recovery decision is STILL open on this thread, Project() keeps
            // the thread in NeedsAttention (ApprovalNeeded/Question/RecoveryDecision) while persisting ReviewedCompletionId!
            var projection = M4ReviewProjector.Project(updated, actor.AccountId);
            var receipt = new M4CommandReceipt(
                CommandId: commandId,
                ReceiptId: nextReceiptId,
                ThreadKey: threadKey,
                Outcome: M4CommandOutcome.Applied,
                Deduplicated: false,
                EffectApplied: true,
                OriginalCommandId: commandId,
                AppliedAt: now,
                ResultingGroup: projection.Group,
                ResultingCursor: nextSeq);

            updated = updated with { SettledReceipts = [.. updated.SettledReceipts, receipt] };
            return (updated, new M4ThreadCommandResult(receipt, projection));
        });
    }

    /// <summary>
    /// Requests changes on the same durable thread, transitioning it back to Working.
    /// Idempotent by `commandId`; optionally fenced to `expectedCompletionId`.
    /// </summary>
    public M4ThreadCommandResult RequestChanges(
        M4ThreadKey threadKey,
        M4ActorContext actor,
        string commandId,
        string prompt,
        string? expectedCompletionId = null,
        string? receiptIdOverride = null,
        DateTimeOffset? timestamp = null)
    {
        var now = timestamp ?? clock();
        var nextReceiptId = receiptIdOverride ?? $"rcpt-{idGenerator()}";

        return store.UpdateThread(threadKey, existing =>
        {
            if (TryGateCommand(existing, threadKey, actor, commandId, nextReceiptId, now, allowLegacyReadOnly: false) is { } gated)
                return (null, gated);

            var thread = existing!;

            if (expectedCompletionId != null &&
                !string.Equals(expectedCompletionId, thread.LatestRootCompletionId, StringComparison.Ordinal))
            {
                var projStale = M4ReviewProjector.Project(thread, actor.AccountId);
                var staleReceipt = new M4CommandReceipt(
                    CommandId: commandId,
                    ReceiptId: nextReceiptId,
                    ThreadKey: threadKey,
                    Outcome: M4CommandOutcome.RejectedStale,
                    Deduplicated: false,
                    EffectApplied: false,
                    OriginalCommandId: commandId,
                    AppliedAt: now,
                    ResultingGroup: projStale.Group,
                    ResultingCursor: thread.CurrentCursor,
                    ReasonCode: "stale_completion_id",
                    ReasonDetail: "Expected completion ID does not match latest root completion.");
                return (null, new M4ThreadCommandResult(staleReceipt, projStale));
            }

            var nextSeq = thread.CurrentCursor + 1;
            var ev = new M4ThreadEvent(
                ThreadKey: threadKey,
                Sequence: nextSeq,
                SegmentId: thread.Identity.ActiveSegment.SegmentId,
                EventKind: "changes_requested",
                Summary: prompt,
                RecordedAt: now,
                CompletionId: thread.LatestRootCompletionId);

            var updated = thread with
            {
                ActiveWorkRunning = true,
                ReviewedCompletionId = thread.LatestRootCompletionId,
                EarliestAvailableSequence = thread.EarliestAvailableSequence == 0 ? nextSeq : thread.EarliestAvailableSequence,
                CurrentCursor = nextSeq,
                Events = [.. thread.Events, ev],
                UpdatedAt = now
            };

            var projection = M4ReviewProjector.Project(updated, actor.AccountId);
            var receipt = new M4CommandReceipt(
                CommandId: commandId,
                ReceiptId: nextReceiptId,
                ThreadKey: threadKey,
                Outcome: M4CommandOutcome.Applied,
                Deduplicated: false,
                EffectApplied: true,
                OriginalCommandId: commandId,
                AppliedAt: now,
                ResultingGroup: projection.Group,
                ResultingCursor: nextSeq);

            updated = updated with { SettledReceipts = [.. updated.SettledReceipts, receipt] };
            return (updated, new M4ThreadCommandResult(receipt, projection, RestartsNativeWork: true));
        });
    }

    /// <summary>
    /// Undoes an exact active settlement, restoring Ready for review without restarting native work.
    /// Rejected as stale if a newer completion, newer running work, or pending decision exists.
    /// </summary>
    public M4ThreadCommandResult UndoSettlement(
        M4ThreadKey threadKey,
        M4ActorContext actor,
        string commandId,
        string targetSettlementId,
        string? targetCompletionId = null,
        string? receiptIdOverride = null,
        DateTimeOffset? timestamp = null)
    {
        var now = timestamp ?? clock();
        var nextReceiptId = receiptIdOverride ?? $"rcpt-{idGenerator()}";

        return store.UpdateThread(threadKey, existing =>
        {
            if (TryGateCommand(existing, threadKey, actor, commandId, nextReceiptId, now, allowLegacyReadOnly: false) is { } gated)
                return (null, gated);

            var thread = existing!;
            var hasOutstandingDecisions = thread.PendingApprovalIds.Length > 0 ||
                thread.PendingQuestionIds.Length > 0 ||
                thread.PendingRecoveryDecisionIds.Length > 0;

            var matchesSettlement = thread.ActiveSettlement != null &&
                string.Equals(thread.ActiveSettlement.SettlementId, targetSettlementId, StringComparison.Ordinal) &&
                string.Equals(thread.ActiveSettlement.ReviewedCompletionId, thread.LatestRootCompletionId, StringComparison.Ordinal) &&
                (targetCompletionId == null ||
                 string.Equals(targetCompletionId, thread.ActiveSettlement.ReviewedCompletionId, StringComparison.Ordinal));

            if (matchesSettlement && thread.ActiveSettlement!.UndoneAt == null &&
                (thread.ActiveSettlement!.UndoExpiresAt is not { } undoExpiresAt || now > undoExpiresAt))
            {
                var expiredProjection = M4ReviewProjector.Project(thread, actor.AccountId);
                var expiredReceipt = new M4CommandReceipt(
                    CommandId: commandId,
                    ReceiptId: nextReceiptId,
                    ThreadKey: threadKey,
                    Outcome: M4CommandOutcome.RejectedStale,
                    Deduplicated: false,
                    EffectApplied: false,
                    OriginalCommandId: commandId,
                    AppliedAt: now,
                    ResultingGroup: expiredProjection.Group,
                    ResultingCursor: thread.CurrentCursor,
                    ReasonCode: "undo_expired",
                    ReasonDetail: "Settlement can no longer be undone because its undo window expired.");
                return (null, new M4ThreadCommandResult(expiredReceipt, expiredProjection));
            }

            var matchesActiveSettlement = matchesSettlement &&
                thread.ActiveSettlement!.Undoable &&
                thread.ActiveSettlement.UndoneAt == null;

            if (!matchesActiveSettlement || thread.ActiveWorkRunning || hasOutstandingDecisions)
            {
                var projStale = M4ReviewProjector.Project(thread, actor.AccountId);
                var reason = hasOutstandingDecisions
                    ? "newer_decision_present"
                    : thread.ActiveWorkRunning
                        ? "newer_work_running"
                        : "stale_settlement_id";
                var staleReceipt = new M4CommandReceipt(
                    CommandId: commandId,
                    ReceiptId: nextReceiptId,
                    ThreadKey: threadKey,
                    Outcome: M4CommandOutcome.RejectedStale,
                    Deduplicated: false,
                    EffectApplied: false,
                    OriginalCommandId: commandId,
                    AppliedAt: now,
                    ResultingGroup: projStale.Group,
                    ResultingCursor: thread.CurrentCursor,
                    ReasonCode: reason,
                    ReasonDetail: "Settlement can no longer be undone because thread state advanced.");
                return (null, new M4ThreadCommandResult(staleReceipt, projStale));
            }

            var nextSeq = thread.CurrentCursor + 1;
            var undoneSettlement = thread.ActiveSettlement! with { Undoable = false, UndoneAt = now };
            var ev = new M4ThreadEvent(
                ThreadKey: threadKey,
                Sequence: nextSeq,
                SegmentId: thread.Identity.ActiveSegment.SegmentId,
                EventKind: "settlement_undone",
                Summary: $"Undid settlement {targetSettlementId} for completion {undoneSettlement.ReviewedCompletionId}.",
                RecordedAt: now,
                CompletionId: undoneSettlement.ReviewedCompletionId);

            var updated = thread with
            {
                ReviewedCompletionId = null,
                ActiveSettlement = undoneSettlement,
                EarliestAvailableSequence = thread.EarliestAvailableSequence == 0 ? nextSeq : thread.EarliestAvailableSequence,
                CurrentCursor = nextSeq,
                Events = [.. thread.Events, ev],
                UpdatedAt = now
            };

            var projection = M4ReviewProjector.Project(updated, actor.AccountId);
            var receipt = new M4CommandReceipt(
                CommandId: commandId,
                ReceiptId: nextReceiptId,
                ThreadKey: threadKey,
                Outcome: M4CommandOutcome.Applied,
                Deduplicated: false,
                EffectApplied: true,
                OriginalCommandId: commandId,
                AppliedAt: now,
                ResultingGroup: projection.Group,
                ResultingCursor: nextSeq);

            updated = updated with { SettledReceipts = [.. updated.SettledReceipts, receipt] };
            return (updated, new M4ThreadCommandResult(receipt, projection, RestartsNativeWork: false));
        });
    }

    /// <summary>
    /// Advances per-account read position monotonically. Reading NEVER clears a pending review.
    /// </summary>
    public M4ThreadCommandResult UpdateReadPosition(
        M4ThreadKey threadKey,
        M4ActorContext actor,
        string commandId,
        long readSequence,
        long? unseenAnchorSequence = null,
        string? receiptIdOverride = null,
        DateTimeOffset? timestamp = null)
    {
        var now = timestamp ?? clock();
        var nextReceiptId = receiptIdOverride ?? $"rcpt-{idGenerator()}";

        return store.UpdateThread(threadKey, existing =>
        {
            if (TryGateCommand(existing, threadKey, actor, commandId, nextReceiptId, now, allowLegacyReadOnly: true) is { } gated)
                return (null, gated);

            var thread = existing!;
            var positions = thread.ReadPositions.ToList();
            var idx = positions.FindIndex(p => string.Equals(p.AccountId, actor.AccountId, StringComparison.Ordinal));
            var prior = idx >= 0 ? positions[idx] : null;
            var clampedSeq = Math.Max(prior?.LastReadEventSequence ?? 0L, readSequence);

            var nextPos = new M4ReadPosition(
                AccountId: actor.AccountId,
                ThreadKey: threadKey,
                LastReadEventSequence: clampedSeq,
                UpdatedAt: now,
                UnseenAnchorSequence: unseenAnchorSequence ?? prior?.UnseenAnchorSequence);

            if (idx >= 0) positions[idx] = nextPos;
            else positions.Add(nextPos);

            var updated = thread with
            {
                ReadPositions = positions.ToArray(),
                UpdatedAt = now
            };

            var projection = M4ReviewProjector.Project(updated, actor.AccountId);
            var receipt = new M4CommandReceipt(
                CommandId: commandId,
                ReceiptId: nextReceiptId,
                ThreadKey: threadKey,
                Outcome: M4CommandOutcome.Applied,
                Deduplicated: false,
                EffectApplied: true,
                OriginalCommandId: commandId,
                AppliedAt: now,
                ResultingGroup: projection.Group,
                ResultingCursor: thread.CurrentCursor);

            updated = updated with { SettledReceipts = [.. updated.SettledReceipts, receipt] };
            return (updated, new M4ThreadCommandResult(receipt, projection));
        });
    }

    /// <summary>Dispatches a K0 `M4CommandEnvelope` through the coordinator.</summary>
    public M4ThreadCommandResult ExecuteCommand(
        M4CommandEnvelope envelope,
        string? receiptIdOverride = null,
        string? settlementIdOverride = null)
    {
        var prompt = ExtractStringPayload(envelope.Payload, "prompt") ?? string.Empty;
        var settlementId = ExtractStringPayload(envelope.Payload, "settlementId") ?? string.Empty;
        var readSeq = ExtractLongPayload(envelope.Payload, "readSequence");

        return envelope.Kind switch
        {
            M4CommandKind.SubmitTurn => SubmitTurn(
                envelope.ThreadKey, envelope.Actor, envelope.CommandId, prompt,
                receiptIdOverride: receiptIdOverride, timestamp: envelope.IssuedAt),

            M4CommandKind.ApproveDecision => ResolveDecision(
                envelope.ThreadKey, envelope.Actor, envelope.CommandId,
                envelope.ExpectedDecisionId ?? string.Empty, approved: true,
                receiptIdOverride: receiptIdOverride, timestamp: envelope.IssuedAt),

            M4CommandKind.DenyDecision => ResolveDecision(
                envelope.ThreadKey, envelope.Actor, envelope.CommandId,
                envelope.ExpectedDecisionId ?? string.Empty, approved: false,
                receiptIdOverride: receiptIdOverride, timestamp: envelope.IssuedAt),

            M4CommandKind.MarkReviewedAndSettle => MarkReviewedAndSettle(
                envelope.ThreadKey, envelope.Actor, envelope.CommandId,
                envelope.ExpectedCompletionId ?? string.Empty,
                receiptIdOverride: receiptIdOverride, settlementIdOverride: settlementIdOverride,
                timestamp: envelope.IssuedAt),

            M4CommandKind.RequestChanges => RequestChanges(
                envelope.ThreadKey, envelope.Actor, envelope.CommandId, prompt,
                expectedCompletionId: envelope.ExpectedCompletionId,
                receiptIdOverride: receiptIdOverride, timestamp: envelope.IssuedAt),

            M4CommandKind.UndoSettlement => UndoSettlement(
                envelope.ThreadKey, envelope.Actor, envelope.CommandId, settlementId,
                targetCompletionId: envelope.ExpectedCompletionId,
                receiptIdOverride: receiptIdOverride, timestamp: envelope.IssuedAt),

            M4CommandKind.UpdateReadPosition => UpdateReadPosition(
                envelope.ThreadKey, envelope.Actor, envelope.CommandId,
                readSeq ?? 0L, receiptIdOverride: receiptIdOverride, timestamp: envelope.IssuedAt),

            _ => throw new NotSupportedException($"Command kind '{envelope.Kind}' is not handled by M4ThreadCoordinator.")
        };
    }

    private M4ThreadCommandResult? TryGateCommand(
        M4StoredThread? existing,
        M4ThreadKey threadKey,
        M4ActorContext actor,
        string commandId,
        string nextReceiptId,
        DateTimeOffset now,
        bool allowLegacyReadOnly)
    {
        if (actor.ViewerRevoked)
        {
            return new M4ThreadCommandResult(
                new M4CommandReceipt(
                    CommandId: commandId,
                    ReceiptId: nextReceiptId,
                    ThreadKey: threadKey,
                    Outcome: M4CommandOutcome.RejectedDenied,
                    Deduplicated: false,
                    EffectApplied: false,
                    OriginalCommandId: commandId,
                    AppliedAt: now,
                    ResultingGroup: null,
                    ResultingCursor: null,
                    ReasonCode: "viewer_revoked",
                    ReasonDetail: "Viewer access has been revoked."),
                null);
        }

        if (!string.Equals(actor.AccountId, store.HostOwnerAccountId, StringComparison.Ordinal))
        {
            return new M4ThreadCommandResult(
                new M4CommandReceipt(
                    CommandId: commandId,
                    ReceiptId: nextReceiptId,
                    ThreadKey: threadKey,
                    Outcome: M4CommandOutcome.RejectedDenied,
                    Deduplicated: false,
                    EffectApplied: false,
                    OriginalCommandId: commandId,
                    AppliedAt: now,
                    ResultingGroup: null,
                    ResultingCursor: null,
                    ReasonCode: "account_mismatch",
                    ReasonDetail: "Caller account does not own this thread."),
                null);
        }

        if (existing == null)
        {
            return new M4ThreadCommandResult(
                new M4CommandReceipt(
                    CommandId: commandId,
                    ReceiptId: nextReceiptId,
                    ThreadKey: threadKey,
                    Outcome: M4CommandOutcome.RejectedUnavailable,
                    Deduplicated: false,
                    EffectApplied: false,
                    OriginalCommandId: commandId,
                    AppliedAt: now,
                    ResultingGroup: null,
                    ResultingCursor: null,
                    ReasonCode: "thread_not_found",
                    ReasonDetail: $"Unknown thread {threadKey.ToCompositeKey()}."),
                null);
        }

        if (!string.Equals(actor.AccountId, existing.Identity.OwnerAccountId, StringComparison.Ordinal))
        {
            return new M4ThreadCommandResult(
                new M4CommandReceipt(
                    CommandId: commandId,
                    ReceiptId: nextReceiptId,
                    ThreadKey: threadKey,
                    Outcome: M4CommandOutcome.RejectedDenied,
                    Deduplicated: false,
                    EffectApplied: false,
                    OriginalCommandId: commandId,
                    AppliedAt: now,
                    ResultingGroup: null,
                    ResultingCursor: null,
                    ReasonCode: "account_mismatch",
                    ReasonDetail: "Caller account does not own this thread."),
                null);
        }

        if (!allowLegacyReadOnly && existing.Identity.LegacyReadOnly)
        {
            return new M4ThreadCommandResult(
                new M4CommandReceipt(
                    CommandId: commandId,
                    ReceiptId: nextReceiptId,
                    ThreadKey: threadKey,
                    Outcome: M4CommandOutcome.RejectedUnavailable,
                    Deduplicated: false,
                    EffectApplied: false,
                    OriginalCommandId: commandId,
                    AppliedAt: now,
                    ResultingGroup: null,
                    ResultingCursor: null,
                    ReasonCode: "legacy_read_only",
                    ReasonDetail: "Legacy archived sessions are read-only; start a continuation thread instead."),
                null);
        }

        // Exact commandId deduplication: replay the identical settled receipt with zero second effect.
        var prior = existing.SettledReceipts.FirstOrDefault(r =>
            string.Equals(r.CommandId, commandId, StringComparison.Ordinal) &&
            r.ThreadKey == threadKey);
        if (prior != null)
        {
            var proj = M4ReviewProjector.Project(existing, actor.AccountId);
            var replayed = prior with
            {
                Outcome = M4CommandOutcome.Replayed,
                Deduplicated = true,
                EffectApplied = false
            };
            return new M4ThreadCommandResult(replayed, proj);
        }

        return null;
    }

    private static string? ExtractStringPayload(JsonElement? payload, string propertyName)
    {
        if (payload is not { ValueKind: JsonValueKind.Object } obj) return null;
        return obj.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;
    }

    private static long? ExtractLongPayload(JsonElement? payload, string propertyName)
    {
        if (payload is not { ValueKind: JsonValueKind.Object } obj) return null;
        return obj.TryGetProperty(propertyName, out var prop) && prop.TryGetInt64(out var val)
            ? val
            : null;
    }
}
