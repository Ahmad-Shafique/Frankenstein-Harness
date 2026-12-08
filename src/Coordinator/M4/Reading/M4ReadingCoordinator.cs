using Harness.Core;
using Harness.Core.M4.Contracts;
using Harness.Coordinator.M4.Threads;
using Harness.Infrastructure.M4.Reading;
using Harness.Infrastructure.M4.Threads;

namespace Harness.Coordinator.M4.Reading;

/// <summary>Server-side "Since you last looked" window frozen at entry/reconnect.</summary>
public sealed record M4SinceYouLastLooked(
    long AnchorSequence,
    M4ThreadEvent[] Events,
    DateTimeOffset CapturedAt,
    bool FrozenFromReconnect);

/// <summary>Active deep-link entry session view (provisional reads not yet committed).</summary>
public sealed record M4DeepLinkSessionView(
    string AnchorToken,
    long PreEntryLastReadSequence,
    long TargetSequence,
    long ProvisionalReadSequence,
    bool Active);

/// <summary>Reading view for one client opening a thread: position, frozen divider, deep-link state, and suppression windows.</summary>
public sealed record M4ReadingView(
    bool AccessAllowed,
    string? DenialReasonCode,
    M4ThreadReviewProjection? Projection,
    long? DurableReadPosition,
    M4SinceYouLastLooked? SinceYouLastLooked,
    M4DeepLinkSessionView? ActiveDeepLink,
    bool ReviewReopened,
    DateTimeOffset ReconnectQuietUntil,
    string? JumpOfferSuppressedReason);

/// <summary>Result of an R1 host command (record-read, jump, undo, recover, deep-link transitions).</summary>
public sealed record M4ReadingCommandResult(
    M4CommandReceipt Receipt,
    M4ThreadReviewProjection? Projection,
    long? EffectiveReadPosition,
    bool RestartsNativeWork = false,
    M4DeepLinkSessionView? DeepLink = null,
    string? SettlementId = null,
    bool ReviewReopened = false);

/// <summary>Outcome of an announcement observation through the host-side dedupe ledger.</summary>
public sealed record M4AnnouncementDecision(
    bool Announce,
    string DedupeKey,
    DateTimeOffset? SuppressedUntil);

/// <summary>
/// Host-side shared reading position, review undo, and persistent recovery authority (M4-16/M4-17).
/// Composes over B1's `M4ThreadCoordinator` (thread state stays single-writer there); R1 owns
/// per-account read positions' session semantics (deep-link anchors, frozen Since-you-last-looked
/// dividers), first-class undo records with HARD expiry, the persistent Settled recover-review
/// action, and U1-mirrored announcement dedupe. All adjudications persist receipts so retries —
/// including of rejections — replay the identical receipt across restarts.
/// </summary>
public sealed class M4ReadingCoordinator
{
    /// <summary>Transient undo window (seconds) after settlement. Expiry is a HARD rejection.</summary>
    public const int UndoWindowSeconds = 15;
    /// <summary>Host-side mirror of U1's announcer dedupe window (ms): same kind+thread never re-announces inside it.</summary>
    public const int AnnouncementDedupeWindowMs = 5000;
    /// <summary>Host-side mirror of U1's reconnect quiet window (ms): no jump re-offers after reconnect.</summary>
    public const int ReconnectQuietMs = 1500;

    private readonly M4ThreadCoordinator threads;
    private readonly M4ReadingStore store;
    private readonly Func<DateTimeOffset> clock;
    private readonly Func<string> idGenerator;

    public M4ReadingCoordinator(
        M4ThreadCoordinator threads,
        M4ReadingStore store,
        Func<DateTimeOffset>? clock = null,
        Func<string>? idGenerator = null)
    {
        this.threads = threads ?? throw new ArgumentNullException(nameof(threads));
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.clock = clock ?? (() => DateTimeOffset.UtcNow);
        this.idGenerator = idGenerator ?? (() => Guid.NewGuid().ToString("N")[..12]);
    }

    public M4ReadingStore Store => store;

    // ------------------------------------------------------------------
    // Reading views (entry, reconnect, deep link)
    // ------------------------------------------------------------------

    /// <summary>
    /// Opens the reading view for one client. Restores the durable position after reconnect,
    /// freezes the Since-you-last-looked divider (lazily created per account on first open),
    /// and applies U1's reconnect-quiet window to jump offers.
    /// </summary>
    public M4ReadingView OpenReadingView(M4ThreadKey threadKey, M4ActorContext actor)
        => GetReadingView(threadKey, actor, persistViewState: true);

    /// <summary>Builds a point-in-time view without writing reading anchors or receipts.</summary>
    public M4ReadingView GetReadingViewSnapshot(M4ThreadKey threadKey, M4ActorContext actor)
        => GetReadingView(threadKey, actor, persistViewState: false);

    private M4ReadingView GetReadingView(M4ThreadKey threadKey, M4ActorContext actor, bool persistViewState)
    {
        var now = clock();
        var thread = threads.GetThread(threadKey, actor);
        if (thread == null)
        {
            var denial = actor.ViewerRevoked ? "viewer_revoked" : "thread_not_found_or_unauthorized";
            return new M4ReadingView(false, denial, null, null, null, null, false, now, "no_unseen");
        }

        var position = thread.ReadPositions.FirstOrDefault(p =>
            string.Equals(p.AccountId, actor.AccountId, StringComparison.Ordinal));
        var durableRead = position?.LastReadEventSequence ?? 0L;

        // Since-you-last-looked divider semantics (mirrors U1 jump-anchoring reconnect rules):
        // - an ACTIVE divider means reconnect: freeze it (never moved by new events), apply quiet;
        // - no divider + unseen content: create one (quiet applies only when a prior session exists);
        // - reader at the tail: no active divider, jump offers governed by "no_unseen".
        var priorAnchor = store.FindUnseenAnchor(actor.AccountId, threadKey);
        var priorActive = priorAnchor is { Active: true };
        var isReconnect = priorAnchor != null;
        long anchorSequence;
        var unseenEvents = Array.Empty<M4ThreadEvent>();
        var frozenFromReconnect = isReconnect;
        var unseenActive = false;

        if (priorActive)
        {
            anchorSequence = priorAnchor!.AnchorSequence;
            unseenEvents = EventsBetween(thread, anchorSequence, thread.CurrentCursor);
            frozenFromReconnect = true;
            unseenActive = true;
            if (persistViewState) store.Update(doc =>
            {
                var updated = priorAnchor with { CapturedAt = now };
                var rest = doc.UnseenAnchors.Where(a => a != priorAnchor).ToArray();
                return (doc with { UnseenAnchors = [.. rest, updated] }, 0);
            });
        }
        else if (durableRead < thread.CurrentCursor)
        {
            anchorSequence = durableRead + 1;
            unseenEvents = EventsBetween(thread, anchorSequence, thread.CurrentCursor);
            unseenActive = true;
            if (persistViewState) store.Update(doc =>
            {
                var rest = doc.UnseenAnchors.Where(a => a != priorAnchor).ToArray();
                var created = new M4UnseenAnchor(actor.AccountId, threadKey.EnvironmentId,
                    threadKey.LocalThreadId, anchorSequence, now, true);
                return (doc with { UnseenAnchors = [.. rest, created] }, 0);
            });
        }
        else
        {
            anchorSequence = thread.CurrentCursor + 1;
            if (persistViewState) store.Update(doc =>
            {
                var rest = doc.UnseenAnchors.Where(a => a != priorAnchor).ToArray();
                var marker = new M4UnseenAnchor(actor.AccountId, threadKey.EnvironmentId,
                    threadKey.LocalThreadId, anchorSequence, now, false);
                return (doc with { UnseenAnchors = [.. rest, marker] }, 0);
            });
        }

        var reconnectQuietUntil = isReconnect ? now.AddMilliseconds(ReconnectQuietMs) : now;
        string? jumpSuppressed;
        if (!unseenActive || durableRead >= thread.CurrentCursor)
        {
            jumpSuppressed = unseenActive ? null : "no_unseen";
        }
        else
        {
            jumpSuppressed = now < reconnectQuietUntil ? "reconnect_quiet" : null;
        }

        var sinceYouLastLooked = new M4SinceYouLastLooked(anchorSequence, unseenEvents, now, frozenFromReconnect);
        var entryAnchor = store.FindActiveEntryAnchor(actor.AccountId, threadKey);
        var deepLink = entryAnchor == null ? null : new M4DeepLinkSessionView(
            entryAnchor.AnchorToken, entryAnchor.PreEntryLastReadSequence, entryAnchor.TargetSequence,
            entryAnchor.ProvisionalReadSequence, entryAnchor.Active);
        var reopened = store.FindActiveReopenedReview(actor.AccountId, threadKey) != null;

        return new M4ReadingView(
            AccessAllowed: true,
            DenialReasonCode: null,
            Projection: M4ReviewProjectorHelpers.Project(threads, threadKey, actor),
            DurableReadPosition: durableRead,
            SinceYouLastLooked: sinceYouLastLooked,
            ActiveDeepLink: deepLink,
            ReviewReopened: reopened,
            ReconnectQuietUntil: reconnectQuietUntil,
            JumpOfferSuppressedReason: jumpSuppressed);
    }

    /// <summary>Explicit forward read commit (scroll-rendered content). Monotonic; clears the divider when passed.</summary>
    public M4ReadingCommandResult RecordRead(
        M4ThreadKey threadKey,
        M4ActorContext actor,
        string commandId,
        long readSequence,
        DateTimeOffset? timestamp = null)
    {
        var now = timestamp ?? clock();
        var receiptId = $"rrd-{idGenerator()}";

        var gate = Gate(threadKey, actor, commandId, receiptId, now, "record_read");
        if (gate != null) return gate;
        var replay = ReplayStoredReceipt(commandId, "record_read", threadKey, actor);
        if (replay != null) return replay;

        var committed = threads.UpdateReadPosition(threadKey, actor, commandId, readSequence,
            receiptIdOverride: receiptId, timestamp: now);
        ClearUnseenAnchorIfPassed(threadKey, actor, committed.Receipt.ResultingCursor);
        return Persist(new M4ReadingCommandResult(
            committed.Receipt, committed.Projection,
            EffectiveReadPosition: committed.Receipt.ResultingCursor),
            commandId, "record_read", threadKey, now);
    }

    /// <summary>Explicit Jump-to-latest (user action): advances to the live tail and closes the divider.</summary>
    public M4ReadingCommandResult JumpToLatest(
        M4ThreadKey threadKey,
        M4ActorContext actor,
        string commandId,
        DateTimeOffset? timestamp = null)
    {
        var now = timestamp ?? clock();
        var receiptId = "rjmp-" + idGenerator();
        var gate = Gate(threadKey, actor, commandId, receiptId, now, "jump_to_latest");
        if (gate != null) return gate;
        var replay = ReplayStoredReceipt(commandId, "jump_to_latest", threadKey, actor);
        if (replay != null) return replay;

        var thread = threads.GetThread(threadKey, actor)!;
        var committed = threads.UpdateReadPosition(threadKey, actor, commandId, thread.CurrentCursor,
            receiptIdOverride: receiptId, timestamp: now);
        DeactivateUnseenAnchor(threadKey, actor);
        return Persist(new M4ReadingCommandResult(
            committed.Receipt, committed.Projection,
            EffectiveReadPosition: committed.Receipt.ResultingCursor),
            commandId, "jump_to_latest", threadKey, now);
    }

    /// <summary>
    /// Deep-link entry: captures the pre-link position as a durable anchor. The link target is
    /// shown but the durable read position is NOT advanced past skipped content.
    /// </summary>
    public M4ReadingCommandResult BeginDeepLinkEntry(
        M4ThreadKey threadKey,
        M4ActorContext actor,
        string anchorToken,
        long targetSequence,
        DateTimeOffset? timestamp = null)
    {
        var now = timestamp ?? clock();
        var receiptId = "rdlk-" + idGenerator();

        var gate = Gate(threadKey, actor, anchorToken, receiptId, now, "deep_link_entry");
        if (gate != null) return gate;
        var replay = ReplayStoredReceipt(anchorToken, "deep_link_entry", threadKey, actor);
        if (replay != null) return replay;

        var thread = threads.GetThread(threadKey, actor)!;
        var preEntry = thread.ReadPositions.FirstOrDefault(p =>
            string.Equals(p.AccountId, actor.AccountId, StringComparison.Ordinal));

        var view = store.Update(doc =>
        {
            var rest = doc.EntryAnchors.Where(a => !a.Active ||
                !string.Equals(a.AccountId, actor.AccountId, StringComparison.Ordinal) ||
                !string.Equals(a.EnvironmentId, threadKey.EnvironmentId, StringComparison.Ordinal) ||
                !string.Equals(a.LocalThreadId, threadKey.LocalThreadId, StringComparison.Ordinal)).ToArray();
            var created = new M4EntryAnchor(
                AnchorToken: anchorToken,
                AccountId: actor.AccountId,
                EnvironmentId: threadKey.EnvironmentId,
                LocalThreadId: threadKey.LocalThreadId,
                PreEntryLastReadSequence: preEntry?.LastReadEventSequence ?? 0L,
                PreEntryUnseenAnchorSequence: preEntry?.UnseenAnchorSequence,
                TargetSequence: targetSequence,
                ProvisionalReadSequence: targetSequence,
                StartedAt: now,
                Active: true);
            return (doc with { EntryAnchors = [.. rest, created] },
                new M4DeepLinkSessionView(anchorToken, created.PreEntryLastReadSequence, targetSequence,
                    targetSequence, true));
        });

        return Persist(new M4ReadingCommandResult(
            Receipt: new M4CommandReceipt(CommandId: anchorToken, ReceiptId: receiptId, ThreadKey: threadKey,
                Outcome: M4CommandOutcome.Applied, Deduplicated: false, EffectApplied: true,
                OriginalCommandId: anchorToken, AppliedAt: now,
                ResultingGroup: M4ReviewProjectorHelpers.Project(threads, threadKey, actor)?.Group,
                ResultingCursor: view.PreEntryLastReadSequence),
            Projection: M4ReviewProjectorHelpers.Project(threads, threadKey, actor),
            EffectiveReadPosition: view.PreEntryLastReadSequence,
            DeepLink: view),
            anchorToken, "deep_link_entry", threadKey, now);
    }

    /// <summary>
    /// Back from a deep-link view: discards provisional reads and restores the pre-link position.
    /// The durable position never moved, so restore is exact.
    /// </summary>
    public M4ReadingCommandResult RestoreDeepLinkAnchor(
        M4ThreadKey threadKey,
        M4ActorContext actor,
        string anchorToken,
        DateTimeOffset? timestamp = null)
    {
        var now = timestamp ?? clock();
        var receiptId = "rbck-" + idGenerator();
        var receiptKey = $"restore:{anchorToken}";

        var gate = Gate(threadKey, actor, receiptKey, receiptId, now, "deep_link_restore");
        if (gate != null) return gate;
        var replay = ReplayStoredReceipt(receiptKey, "deep_link_restore", threadKey, actor);
        if (replay != null) return replay;

        var anchor = store.FindActiveEntryAnchor(actor.AccountId, threadKey);
        if (anchor == null || !string.Equals(anchor.AnchorToken, anchorToken, StringComparison.Ordinal))
        {
            return Persist(Reject(threadKey, receiptKey, receiptId, now,
                M4CommandOutcome.RejectedUnavailable, "anchor_not_found"), receiptKey, "deep_link_restore", threadKey, now);
        }

        store.Update(doc =>
        {
            var updated = anchor with { Active = false };
            var rest = doc.EntryAnchors.Where(a => a != anchor).ToArray();
            return (doc with { EntryAnchors = [.. rest, updated] }, 0);
        });

        var thread = threads.GetThread(threadKey, actor)!;
        var restored = thread.ReadPositions.FirstOrDefault(p =>
            string.Equals(p.AccountId, actor.AccountId, StringComparison.Ordinal))?.LastReadEventSequence ?? 0L;

        return Persist(new M4ReadingCommandResult(
            Receipt: new M4CommandReceipt(CommandId: anchorToken, ReceiptId: receiptId, ThreadKey: threadKey,
                Outcome: M4CommandOutcome.Applied, Deduplicated: false, EffectApplied: true,
                OriginalCommandId: anchorToken, AppliedAt: now,
                ResultingGroup: M4ReviewProjectorHelpers.Project(threads, threadKey, actor)?.Group,
                ResultingCursor: restored),
            Projection: M4ReviewProjectorHelpers.Project(threads, threadKey, actor),
            EffectiveReadPosition: restored),
            receiptKey, "deep_link_restore", threadKey, now);
    }

    /// <summary>
    /// Explicit "continue from here" out of a deep-link view: commits the provisional position
    /// forward through B1's monotonic read write.
    /// </summary>
    public M4ReadingCommandResult CommitDeepLinkProgress(
        M4ThreadKey threadKey,
        M4ActorContext actor,
        string anchorToken,
        string commandId,
        DateTimeOffset? timestamp = null)
    {
        var now = timestamp ?? clock();
        var receiptId = "rcmt-" + idGenerator();

        var gate = Gate(threadKey, actor, commandId, receiptId, now, "deep_link_commit");
        if (gate != null) return gate;
        var replay = ReplayStoredReceipt(commandId, "deep_link_commit", threadKey, actor);
        if (replay != null) return replay;

        var anchor = store.FindActiveEntryAnchor(actor.AccountId, threadKey);
        if (anchor == null || !string.Equals(anchor.AnchorToken, anchorToken, StringComparison.Ordinal))
        {
            return Persist(Reject(threadKey, commandId, receiptId, now,
                M4CommandOutcome.RejectedUnavailable, "anchor_not_found"), commandId, "deep_link_commit", threadKey, now);
        }

        var committed = threads.UpdateReadPosition(threadKey, actor, commandId, anchor.ProvisionalReadSequence,
            receiptIdOverride: receiptId, timestamp: now);
        store.Update(doc =>
        {
            var updated = anchor with { Active = false };
            var rest = doc.EntryAnchors.Where(a => a != anchor).ToArray();
            return (doc with { EntryAnchors = [.. rest, updated] }, 0);
        });
        ClearUnseenAnchorIfPassed(threadKey, actor, committed.Receipt.ResultingCursor);

        return Persist(new M4ReadingCommandResult(
            committed.Receipt, committed.Projection,
            EffectiveReadPosition: committed.Receipt.ResultingCursor),
            commandId, "deep_link_commit", threadKey, now);
    }

    /// <summary>Provisional read inside a deep-link view: never touches the durable position.</summary>
    public M4ReadingCommandResult RecordProvisionalRead(
        M4ThreadKey threadKey,
        M4ActorContext actor,
        string anchorToken,
        long readSequence,
        DateTimeOffset? timestamp = null)
    {
        var now = timestamp ?? clock();
        var gate = Gate(threadKey, actor, anchorToken, "rpvd-" + idGenerator(), now, "provisional_read");
        if (gate != null) return gate;
        var anchor = store.FindActiveEntryAnchor(actor.AccountId, threadKey);
        if (anchor == null || !string.Equals(anchor.AnchorToken, anchorToken, StringComparison.Ordinal))
        {
            return Persist(Reject(threadKey, commandId: anchorToken, "rpvd-" + idGenerator(), now,
                M4CommandOutcome.RejectedUnavailable, "anchor_not_found"), anchorToken, "provisional_read", threadKey, now);
        }

        var updated = store.Update(doc =>
        {
            var next = anchor with { ProvisionalReadSequence = Math.Max(anchor.ProvisionalReadSequence, readSequence) };
            var rest = doc.EntryAnchors.Where(a => a != anchor).ToArray();
            return (doc with { EntryAnchors = [.. rest, next] },
                new M4DeepLinkSessionView(next.AnchorToken, next.PreEntryLastReadSequence, next.TargetSequence,
                    next.ProvisionalReadSequence, true));
        });

        var thread = threads.GetThread(threadKey, actor)!;
        var durable = thread.ReadPositions.FirstOrDefault(p =>
            string.Equals(p.AccountId, actor.AccountId, StringComparison.Ordinal))?.LastReadEventSequence ?? 0L;

        return new M4ReadingCommandResult(
            Receipt: new M4CommandReceipt(CommandId: anchorToken, ReceiptId: $"rpvd-{anchor.AnchorToken[..8]}",
                ThreadKey: threadKey, Outcome: M4CommandOutcome.Applied, Deduplicated: false, EffectApplied: false,
                OriginalCommandId: anchorToken, AppliedAt: now,
                ResultingGroup: M4ReviewProjectorHelpers.Project(threads, threadKey, actor)?.Group,
                ResultingCursor: durable),
            Projection: M4ReviewProjectorHelpers.Project(threads, threadKey, actor),
            EffectiveReadPosition: durable,
            DeepLink: updated);
    }

    // ------------------------------------------------------------------
    // Settlement, undo, and persistent recovery
    // ------------------------------------------------------------------

    /// <summary>
    /// Marks the latest root completion reviewed and settles it, creating the first-class undo
    /// record with a HARD expiry (settledAt + 15 s).
    /// </summary>
    public M4ReadingCommandResult SettleReview(
        M4ThreadKey threadKey,
        M4ActorContext actor,
        string commandId,
        string expectedCompletionId,
        string? settlementIdOverride = null,
        DateTimeOffset? timestamp = null)
    {
        var now = timestamp ?? clock();
        var receiptId = "rstl-" + idGenerator();
        var settlementId = settlementIdOverride ?? ("stl-" + idGenerator());

        var gate = Gate(threadKey, actor, commandId, receiptId, now, "settle_review");
        if (gate != null) return gate;

        var replay = ReplayStoredReceipt(commandId, "settle_review", threadKey, actor);
        if (replay != null)
        {
            return replay with { SettlementId = replay.Projection?.ActiveSettlement?.SettlementId ?? settlementId };
        }

        var settled = threads.MarkReviewedAndSettle(threadKey, actor, commandId, expectedCompletionId,
            receiptIdOverride: receiptId, settlementIdOverride: settlementId, timestamp: now);
        if (settled.Receipt.Outcome == M4CommandOutcome.Applied && settled.Projection?.ActiveSettlement is { } settlement)
        {
            store.Update(doc =>
            {
                if (doc.UndoRecords.Any(r => string.Equals(r.SettlementId, settlement.SettlementId, StringComparison.Ordinal)))
                    return (doc, 0);
                var record = new M4UndoRecord(
                    UndoRecordId: "undo-" + idGenerator(),
                    EnvironmentId: threadKey.EnvironmentId,
                    LocalThreadId: threadKey.LocalThreadId,
                    SettlementId: settlement.SettlementId,
                    ReviewedCompletionId: settlement.ReviewedCompletionId,
                    SettledByAccountId: settlement.SettledByAccountId,
                    SettledByClientId: settlement.SettledByClientId,
                    SettledAt: settlement.SettledAt,
                    ExpiresAt: settlement.SettledAt.AddSeconds(UndoWindowSeconds));
                return (doc with { UndoRecords = [.. doc.UndoRecords, record] }, 0);
            });
        }

        return Persist(new M4ReadingCommandResult(
            settled.Receipt, settled.Projection,
            EffectiveReadPosition: null,
            RestartsNativeWork: settled.RestartsNativeWork,
            SettlementId: settled.Projection?.ActiveSettlement?.SettlementId),
            commandId, "settle_review", threadKey, now, targetId: expectedCompletionId);
    }

    /// <summary>
    /// Undoes the exact settlement. Adjudication order (documented race rule: COMPLETION BEATS UNDO):
    /// duplicate replay -> gates -> unknown settlement -> already undone (converges racers) ->
    /// newer completion (permanent bar) -> pending decision -> running work -> HARD expiry ->
    /// delegate to B1 fences. Expiry and newer-completion are both rejected_stale with distinct codes.
    /// </summary>
    public M4ReadingCommandResult UndoSettlement(
        M4ThreadKey threadKey,
        M4ActorContext actor,
        string commandId,
        string settlementId,
        string? expectedCompletionId = null,
        DateTimeOffset? timestamp = null)
    {
        var now = timestamp ?? clock();
        var receiptId = "rund-" + idGenerator();

        var gate = Gate(threadKey, actor, commandId, receiptId, now, "undo_settlement");
        if (gate != null) return gate;
        var replay = ReplayStoredReceipt(commandId, "undo_settlement", threadKey, actor);
        if (replay != null) return replay;

        var thread = threads.GetThread(threadKey, actor)!;
        var record = store.FindUndoRecord(threadKey, settlementId);
        var settlement = thread.ActiveSettlement;
        var reviewedCompletionId = record?.ReviewedCompletionId
            ?? (string.Equals(settlement?.SettlementId, settlementId, StringComparison.Ordinal)
                ? settlement!.ReviewedCompletionId : null);

        if (reviewedCompletionId == null)
        {
            return Persist(Reject(threadKey, commandId, receiptId, now,
                M4CommandOutcome.RejectedUnavailable, "unknown_settlement"), commandId, "undo_settlement", threadKey, now,
                targetId: settlementId, targetCompletionId: expectedCompletionId);
        }

        // Racer convergence: another client's undo already landed for this exact settlement.
        var alreadyUndone = (record?.UndoneAt != null) ||
            (settlement != null &&
             string.Equals(settlement.SettlementId, settlementId, StringComparison.Ordinal) &&
             settlement.UndoneAt != null);
        if (alreadyUndone)
        {
            return Persist(Reject(threadKey, commandId, receiptId, now,
                M4CommandOutcome.RejectedStale, "already_undone",
                M4ReviewProjectorHelpers.Project(threads, threadKey, actor)), commandId, "undo_settlement", threadKey, now,
                targetId: settlementId, targetCompletionId: expectedCompletionId ?? reviewedCompletionId);
        }

        // Permanent bars, checked BEFORE expiry: completion beats undo; decisions beat undo.
        // A different latest root completion after the settled one permanently bars undo of the
        // older settlement (regardless of the transient expiry window).
        if (!string.Equals(thread.LatestRootCompletionId, reviewedCompletionId, StringComparison.Ordinal) &&
            thread.RecordedCompletions.Any(c =>
                string.Equals(c.CompletionId, thread.LatestRootCompletionId, StringComparison.Ordinal)))
        {
            return Persist(Reject(threadKey, commandId, receiptId, now,
                M4CommandOutcome.RejectedStale, "newer_completion_present",
                M4ReviewProjectorHelpers.Project(threads, threadKey, actor)), commandId, "undo_settlement", threadKey, now,
                targetId: settlementId, targetCompletionId: expectedCompletionId ?? reviewedCompletionId);
        }
        if (thread.PendingApprovalIds.Length > 0 || thread.PendingQuestionIds.Length > 0 ||
            thread.PendingRecoveryDecisionIds.Length > 0)
        {
            return Persist(Reject(threadKey, commandId, receiptId, now,
                M4CommandOutcome.RejectedStale, "newer_decision_present",
                M4ReviewProjectorHelpers.Project(threads, threadKey, actor)), commandId, "undo_settlement", threadKey, now,
                targetId: settlementId, targetCompletionId: expectedCompletionId ?? reviewedCompletionId);
        }
        if (thread.ActiveWorkRunning)
        {
            return Persist(Reject(threadKey, commandId, receiptId, now,
                M4CommandOutcome.RejectedStale, "newer_work_running",
                M4ReviewProjectorHelpers.Project(threads, threadKey, actor)), commandId, "undo_settlement", threadKey, now,
                targetId: settlementId, targetCompletionId: expectedCompletionId ?? reviewedCompletionId);
        }

        // HARD expiry boundary (B1 question answered): a late client cannot undo after the window.
        var expiresAt = record?.ExpiresAt
            ?? (settlement != null && string.Equals(settlement.SettlementId, settlementId, StringComparison.Ordinal)
                ? settlement.SettledAt.AddSeconds(UndoWindowSeconds)
                : (DateTimeOffset?)null);
        if (expiresAt == null || now > expiresAt)
        {
            return Persist(Reject(threadKey, commandId, receiptId, now,
                M4CommandOutcome.RejectedStale, "undo_expired",
                M4ReviewProjectorHelpers.Project(threads, threadKey, actor)), commandId, "undo_settlement", threadKey, now,
                targetId: settlementId, targetCompletionId: expectedCompletionId ?? reviewedCompletionId);
        }

        var undone = threads.UndoSettlement(threadKey, actor, commandId, settlementId,
            targetCompletionId: expectedCompletionId ?? reviewedCompletionId,
            receiptIdOverride: receiptId, timestamp: now);
        if (undone.Receipt.Outcome == M4CommandOutcome.Applied && record != null)
        {
            store.Update(doc =>
            {
                var next = record with { UndoneAt = now, UndoneByCommandId = commandId };
                var rest = doc.UndoRecords.Where(r => r != record).ToArray();
                return (doc with { UndoRecords = [.. rest, next] }, 0);
            });
        }

        return Persist(new M4ReadingCommandResult(
            undone.Receipt, undone.Projection,
            EffectiveReadPosition: null,
            RestartsNativeWork: false),
            commandId, "undo_settlement", threadKey, now, targetId: settlementId,
            targetCompletionId: expectedCompletionId ?? reviewedCompletionId);
    }

    /// <summary>
    /// Persistent Settled recovery: re-opens a settled item as review WITHOUT unsetting it and
    /// WITHOUT restarting native work. Survives the transient undo window; idempotent by commandId.
    /// </summary>
    public M4ReadingCommandResult RecoverReview(
        M4ThreadKey threadKey,
        M4ActorContext actor,
        string commandId,
        string settlementId,
        string targetCompletionId,
        DateTimeOffset? timestamp = null)
    {
        var now = timestamp ?? clock();
        var receiptId = "rrcv-" + idGenerator();

        var gate = Gate(threadKey, actor, commandId, receiptId, now, "recover_review");
        if (gate != null) return gate;

        var replay = ReplayStoredReceipt(commandId, "recover_review", threadKey, actor);
        if (replay != null)
        {
            var reopenedView = store.FindActiveReopenedReview(actor.AccountId, threadKey) != null;
            return replay with { ReviewReopened = reopenedView };
        }

        var thread = threads.GetThread(threadKey, actor)!;
        var completionExists = thread.RecordedCompletions.Any(c =>
            string.Equals(c.CompletionId, targetCompletionId, StringComparison.Ordinal));
        if (!completionExists)
        {
            return Persist(Reject(threadKey, commandId, receiptId, now,
                M4CommandOutcome.RejectedUnavailable, "unknown_completion"), commandId, "recover_review", threadKey, now);
        }

        store.Update(doc =>
        {
            var rest = doc.ReopenedReviews.Where(r => !r.Active ||
                !string.Equals(r.AccountId, actor.AccountId, StringComparison.Ordinal) ||
                !string.Equals(r.EnvironmentId, threadKey.EnvironmentId, StringComparison.Ordinal) ||
                !string.Equals(r.LocalThreadId, threadKey.LocalThreadId, StringComparison.Ordinal)).ToArray();
            var marker = new M4ReopenedReview(
                AccountId: actor.AccountId,
                EnvironmentId: threadKey.EnvironmentId,
                LocalThreadId: threadKey.LocalThreadId,
                SettlementId: settlementId,
                CompletionId: targetCompletionId,
                CommandId: commandId,
                ReopenedAt: now,
                Active: true);
            return (doc with { ReopenedReviews = [.. rest, marker] }, 0);
        });

        var projection = M4ReviewProjectorHelpers.Project(threads, threadKey, actor);
        var receipt = new M4CommandReceipt(
            CommandId: commandId, ReceiptId: receiptId, ThreadKey: threadKey,
            Outcome: M4CommandOutcome.Applied, Deduplicated: false, EffectApplied: true,
            OriginalCommandId: commandId, AppliedAt: now,
            ResultingGroup: projection?.Group, ResultingCursor: thread.CurrentCursor);
        return Persist(new M4ReadingCommandResult(receipt, projection, EffectiveReadPosition: null,
            RestartsNativeWork: false, SettlementId: settlementId, ReviewReopened: true),
            commandId, "recover_review", threadKey, now);
    }

    // ------------------------------------------------------------------
    // Announcement dedupe (U1 mirror) — two clients converge host-side
    // ------------------------------------------------------------------

    /// <summary>
    /// Observes a transition for announcement. Mirrors U1's 5 s per-(kind, thread-title) dedupe
    /// window host-side so two clients and a reconnect never re-announce the same transition.
    /// </summary>
    public M4AnnouncementDecision ObserveAnnouncement(
        M4ThreadKey threadKey,
        M4ActorContext actor,
        string kind,
        string threadTitle,
        DateTimeOffset? timestamp = null)
    {
        var now = timestamp ?? clock();
        var title = string.IsNullOrWhiteSpace(threadTitle) ? "A thread" : threadTitle.Trim();
        var dedupeKey = $"{kind}:{title}";

        return store.Update(doc =>
        {
            var existing = doc.Announcements.FirstOrDefault(a =>
                string.Equals(a.AccountId, actor.AccountId, StringComparison.Ordinal) &&
                string.Equals(a.EnvironmentId, threadKey.EnvironmentId, StringComparison.Ordinal) &&
                string.Equals(a.LocalThreadId, threadKey.LocalThreadId, StringComparison.Ordinal) &&
                string.Equals(a.DedupeKey, dedupeKey, StringComparison.Ordinal));
            if (existing != null && (now - existing.LastAnnouncedAt).TotalMilliseconds < AnnouncementDedupeWindowMs)
            {
                return (doc, new M4AnnouncementDecision(false, dedupeKey,
                    existing.LastAnnouncedAt.AddMilliseconds(AnnouncementDedupeWindowMs)));
            }
            var entry = new M4AnnouncementEntry(actor.AccountId, threadKey.EnvironmentId,
                threadKey.LocalThreadId, dedupeKey, now);
            var rest = doc.Announcements.Where(a => a != existing).ToArray();
            return (doc with { Announcements = [.. rest, entry] },
                new M4AnnouncementDecision(true, dedupeKey, null));
        });
    }

    // ------------------------------------------------------------------
    // Internals
    // ------------------------------------------------------------------

    private M4ReadingCommandResult? ReplayStoredReceipt(string commandId, string kind, M4ThreadKey threadKey,
        M4ActorContext actor)
    {
        var stored = store.FindReceipt(commandId);
        if (stored == null) return null;
        var thread = threads.GetThread(threadKey, actor);
        var projection = thread == null ? null : M4ReviewProjectorHelpers.Project(threads, threadKey, actor);
        return new M4ReadingCommandResult(
            Receipt: new M4CommandReceipt(
                CommandId: stored.CommandId, ReceiptId: stored.ReceiptId, ThreadKey: threadKey,
                Outcome: M4CommandOutcome.Replayed, Deduplicated: true, EffectApplied: false,
                OriginalCommandId: stored.CommandId, AppliedAt: stored.AdjudicatedAt,
                ResultingGroup: projection?.Group, ResultingCursor: thread?.CurrentCursor,
                ReasonCode: stored.ReasonCode),
            Projection: projection,
            EffectiveReadPosition: stored.ResultingSequence);
    }

    private M4ReadingCommandResult? Gate(M4ThreadKey threadKey, M4ActorContext actor, string commandId,
        string receiptId, DateTimeOffset now, string kind)
    {
        if (actor.ViewerRevoked)
        {
            return Persist(Reject(threadKey, commandId, receiptId, now,
                M4CommandOutcome.RejectedDenied, "viewer_revoked"), commandId, kind, threadKey, now);
        }
        var thread = threads.GetThread(threadKey, actor);
        if (thread == null)
        {
            return Persist(Reject(threadKey, commandId, receiptId, now,
                M4CommandOutcome.RejectedUnavailable, "thread_not_found_or_unauthorized"), commandId, kind, threadKey, now);
        }
        if (!string.Equals(actor.AccountId, thread.Identity.OwnerAccountId, StringComparison.Ordinal))
        {
            return Persist(Reject(threadKey, commandId, receiptId, now,
                M4CommandOutcome.RejectedDenied, "account_mismatch"), commandId, kind, threadKey, now);
        }
        return null;
    }

    private M4ReadingCommandResult Reject(M4ThreadKey threadKey, string commandId, string receiptId,
        DateTimeOffset now, M4CommandOutcome outcome, string reasonCode,
        M4ThreadReviewProjection? projection = null) =>
        new(new M4CommandReceipt(
            CommandId: commandId, ReceiptId: receiptId, ThreadKey: threadKey,
            Outcome: outcome, Deduplicated: false, EffectApplied: false,
            OriginalCommandId: commandId, AppliedAt: now,
            ResultingGroup: projection?.Group, ResultingCursor: null, ReasonCode: reasonCode),
            Projection: projection, EffectiveReadPosition: null);

    private M4ReadingCommandResult Persist(M4ReadingCommandResult result, string commandId, string kind,
        M4ThreadKey threadKey, DateTimeOffset now, string? targetId = null, string? targetCompletionId = null)
    {
        store.Update(doc =>
        {
            if (doc.Receipts.Any(r => string.Equals(r.CommandId, commandId, StringComparison.Ordinal)))
                return (doc, 0);
            var receipt = new M4ReadingReceipt(
                CommandId: commandId, Kind: kind, Outcome: result.Receipt.Outcome.ToString(), ReceiptId: result.Receipt.ReceiptId,
                EnvironmentId: threadKey.EnvironmentId, LocalThreadId: threadKey.LocalThreadId,
                AdjudicatedAt: now, EffectApplied: result.Receipt.EffectApplied,
                ResultingSequence: result.Receipt.ResultingCursor, ResultingGroup: result.Receipt.ResultingGroup?.ToString(),
                ReasonCode: result.Receipt.ReasonCode, TargetId: targetId, TargetCompletionId: targetCompletionId);
            return (doc with { Receipts = [.. doc.Receipts, receipt] }, 0);
        });
        return result;
    }

    private void ClearUnseenAnchorIfPassed(M4ThreadKey threadKey, M4ActorContext actor, long? resultingCursor)
    {
        if (resultingCursor is not { } sequence) return;
        var anchor = store.FindActiveUnseenAnchor(actor.AccountId, threadKey);
        if (anchor != null && sequence >= anchor.AnchorSequence)
        {
            store.Update(doc =>
            {
                var next = anchor with { Active = false };
                var rest = doc.UnseenAnchors.Where(a => a != anchor).ToArray();
                return (doc with { UnseenAnchors = [.. rest, next] }, 0);
            });
        }
    }

    private void DeactivateUnseenAnchor(M4ThreadKey threadKey, M4ActorContext actor)
    {
        var anchor = store.FindActiveUnseenAnchor(actor.AccountId, threadKey);
        if (anchor == null) return;
        store.Update(doc =>
        {
            var next = anchor with { Active = false };
            var rest = doc.UnseenAnchors.Where(a => a != anchor).ToArray();
            return (doc with { UnseenAnchors = [.. rest, next] }, 0);
        });
    }

    private static M4ThreadEvent[] EventsBetween(M4StoredThread thread, long fromSequence, long toSequence) =>
        thread.Events
            .Where(e => e.Sequence >= fromSequence && e.Sequence <= toSequence)
            .OrderBy(e => e.Sequence)
            .ToArray();
}

/// <summary>Small composition adapter over B1's coordinator projection API (keeps R1 call sites terse).</summary>
public static class M4ReviewProjectorHelpers
{
    public static M4ThreadReviewProjection? Project(M4ThreadCoordinator threads, M4ThreadKey threadKey, M4ActorContext actor) =>
        threads.GetProjection(threadKey, actor);
}
