using Harness.Coordinator.M4.Reading;
using Harness.Coordinator.M4.Threads;
using Harness.Core;
using Harness.Core.M4.Contracts;
using Harness.Infrastructure.M4.Reading;
using Harness.Infrastructure.M4.Threads;

// R1 card-local contract check for shared reading position, review undo with HARD expiry,
// persistent recover-review, deep-link capture/restore, reconnect suppression, lazy per-account
// positions, two-client races, and restart durability — all against B1's durable thread sidecar.
internal static class M4ReadingContracts
{
    private const string EnvStudio = "env-studio-7f3a";
    private const string OwnerAccount = "acct-owner-001";
    private const string HostName = "Studio PC";

    private static readonly M4ActorContext Desktop = new(OwnerAccount, "client-desktop-shell", HostName, "vtok-desk", false);
    private static readonly M4ActorContext Phone = new(OwnerAccount, "client-phone-companion", "Pixel 9", "vtok-phone", false);
    private static readonly M4ActorContext Revoked = new(OwnerAccount, "client-tablet-companion", "Old iPad", "vtok-revoked", true);

    private static readonly DateTimeOffset T0 = new(2026, 12, 4, 20, 0, 0, TimeSpan.Zero);

    public static void Run(string? scratchRoot, string? explicitRepoRoot, Action<bool, string> check)
    {
        _ = explicitRepoRoot;
        var ownedTemp = string.IsNullOrWhiteSpace(scratchRoot);
        var workRoot = ownedTemp
            ? Path.Combine(Path.GetTempPath(), $"harness-m4-r1-{Guid.NewGuid():N}")
            : Path.Combine(scratchRoot!, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workRoot);

        try
        {
            VerifyLazyPositionsAndLiveAnchor(Path.Combine(workRoot, "lazy-live"), check);
            VerifyDeepLinkCaptureRestoreAndCommit(Path.Combine(workRoot, "deep-link"), check);
            VerifyJumpToLatest(Path.Combine(workRoot, "jump"), check);
            VerifyReconnectSuppressionAndAnnouncementDedupe(Path.Combine(workRoot, "reconnect"), check);
            VerifyUndoHappyPathAndNativeWorkUntouched(Path.Combine(workRoot, "undo-happy"), check);
            VerifyUndoHardExpiryAndReceiptReplay(Path.Combine(workRoot, "undo-expiry"), check);
            VerifyUndoBarsNewerCompletionAndDecision(Path.Combine(workRoot, "undo-bars"), check);
            VerifyDeniedReceiptReplayCannotLeakProjection(Path.Combine(workRoot, "denied-replay"), check);
            VerifyTwoClientRacesConverge(Path.Combine(workRoot, "races"), check);
            VerifyRecoverReviewPersistentAction(Path.Combine(workRoot, "recover"), check);
            VerifyRestartDurability(Path.Combine(workRoot, "restart"), check);
            VerifyK0VectorReuse(Path.Combine(workRoot, "k0-vectors"), check);
        }
        finally
        {
            if (ownedTemp)
            {
                try { Directory.Delete(workRoot, recursive: true); } catch { }
            }
        }
    }

    private static M4ThreadKey NewKey(string localThreadId) => new(EnvStudio, localThreadId);

    private static (M4ThreadCoordinator Threads, M4ReadingCoordinator Reading) Compose(string dir, DateTimeOffset? now = null)
    {
        var threadStore = new M4ThreadStore(dir, EnvStudio, OwnerAccount);
        var threadCoord = new M4ThreadCoordinator(threadStore, () => now ?? T0);
        var readingStore = new M4ReadingStore(dir, OwnerAccount);
        var reading = new M4ReadingCoordinator(threadCoord, readingStore, () => now ?? T0);
        return (threadCoord, reading);
    }

    /// <summary>Seeds a thread with events 1..eventCount-1 and a root completion landing at sequence `eventCount`, not running.</summary>
    private static M4StoredThread SeedReviewedThread(M4ThreadCoordinator threads, M4ThreadKey key, long eventCount, string completionId)
    {
        var segmentId = $"seg-{key.LocalThreadId}";
        var events = new List<M4ThreadEvent>();
        for (long i = 1; i < eventCount; i++)
        {
            events.Add(new M4ThreadEvent(key, i, segmentId, "progress", $"Event {i}", T0.AddSeconds(i)));
        }

        var state = new M4ThreadReviewState(
            ThreadKey: key, HostOwnerAccountId: OwnerAccount, ActiveWorkRunning: false,
            PendingApprovalIds: [], PendingQuestionIds: [], PendingRecoveryDecisionIds: [],
            RecordedCompletions: [], CurrentCursor: eventCount - 1, SettledReceipts: [], ReadPosition: null);
        threads.SeedFromReviewState(state,
            title: key.LocalThreadId,
            segment: new M4ExecutionSegmentBinding(segmentId, "inst-codex", M4HarnessKind.Codex, "codex-acct",
                M4SessionOwnership.Managed, $"native-{key.LocalThreadId}", null, "codex-standard", 0, eventCount - 1),
            workspacePath: "F:/work/r1",
            events: events.ToArray(),
            earliestAvailableSequence: 1,
            createdAt: T0);

        threads.RecordCompletion(key, Desktop, $"cmd-seed-{completionId}",
            new M4CompletionRecord(completionId, key, segmentId, $"turn-{completionId}", true,
                M4TerminalStatus.Completed, T0.AddSeconds(eventCount), "Root result", 1, 0, eventCount),
            timestamp: T0.AddSeconds(eventCount));
        return threads.GetThread(key, Desktop)!;
    }

    internal static void VerifyDeniedReceiptReplayCannotLeakProjection(string root, Action<bool, string> check)
    {
        var (threads, reading) = Compose(root);
        var key = NewKey("thread-denied-replay");
        var seeded = SeedReviewedThread(threads, key, eventCount: 3, completionId: "comp-denied-replay");
        var foreign = new M4ActorContext("acct-foreign", "client-foreign", "Foreign device", null, false);

        foreach (var (actor, commandId, label) in new[]
        {
            (Revoked, "cmd-denied-replay-revoked", "revoked"),
            (foreign, "cmd-denied-replay-foreign", "foreign")
        })
        {
            var first = reading.RecordRead(key, actor, commandId, seeded.CurrentCursor, T0.AddMinutes(1));
            var retry = reading.RecordRead(key, actor, commandId, seeded.CurrentCursor, T0.AddMinutes(2));
            check(first.Projection == null && first.Receipt.ResultingCursor == null && first.EffectiveReadPosition == null &&
                  retry.Projection == null && retry.Receipt.ResultingGroup == null &&
                  retry.Receipt.ResultingCursor == null && retry.EffectiveReadPosition == null,
                $"r1 {label} command replay never exposes a thread projection or cursor");
        }
    }

    internal static void VerifyLazyPositionsAndLiveAnchor(string root, Action<bool, string> check)
    {
        var (threads, reading) = Compose(Path.Combine(root, "migrated"));
        var key = NewKey("thread-lazy");

        // Seed WITHOUT any read: no per-account positions exist after creation/migration-equivalent seed.
        var seeded = SeedReviewedThread(threads, key, eventCount: 5, completionId: "comp-lazy-1");
        check(seeded.ReadPositions.Length == 0,
            "r1 lazily-created positions: migrated/seeded threads start with no per-account read positions");

        // First open from the owner account lazily creates exactly one frozen divider for that account.
        var first = reading.OpenReadingView(key, Phone);
        check(first.AccessAllowed && first.DurableReadPosition == 0 &&
              first.SinceYouLastLooked != null &&
              first.SinceYouLastLooked.AnchorSequence == 1 &&
              first.SinceYouLastLooked.Events.Length == 5 &&
              !first.SinceYouLastLooked.FrozenFromReconnect,
            "r1 first open creates the Since-you-last-looked divider lazily at lastRead+1");

        // Live reader anchored above the tail: new host events do NOT move durable position or the frozen anchor.
        threads.RecordCompletion(key, Desktop, "cmd-lazy-new",
            new M4CompletionRecord("comp-lazy-2", key, "seg-thread-lazy", "turn-new", true, M4TerminalStatus.Completed,
                T0.AddMinutes(1), "Newer result", 1, 0, 6),
            timestamp: T0.AddMinutes(1));
        var afterNew = reading.OpenReadingView(key, Phone);
        check(afterNew.DurableReadPosition == 0 &&
              afterNew.SinceYouLastLooked != null &&
              afterNew.SinceYouLastLooked.AnchorSequence == 1 &&
              afterNew.SinceYouLastLooked.Events.Length == 6 &&
              afterNew.SinceYouLastLooked.FrozenFromReconnect &&
              afterNew.Projection != null &&
              afterNew.Projection.PendingReview &&
              afterNew.Projection.LatestRootCompletionId == "comp-lazy-2",
            "r1 live reader stays anchored above the tail: new events grow the divider without moving position");

        // Registry-side laziness across accounts (store level): account B has no entry until its own read.
        var store = new M4ReadingStore(Path.Combine(root, "migrated"), OwnerAccount);
        check(store.FindActiveUnseenAnchor("acct-other", key) == null && store.FindActiveUnseenAnchor(OwnerAccount, key) != null,
            "r1 read positions and dividers are keyed per account and created lazily on first read from that account");
    }

    internal static void VerifyDeepLinkCaptureRestoreAndCommit(string root, Action<bool, string> check)
    {
        var (threads, reading) = Compose(Path.Combine(root, "a"));
        var key = NewKey("thread-link");
        SeedReviewedThread(threads, key, eventCount: 5, completionId: "comp-link-1");
        reading.RecordRead(key, Phone, "cmd-link-pre", readSequence: 2, timestamp: T0);

        // Deep-link entry: target shown, durable position NOT advanced.
        var entry = reading.BeginDeepLinkEntry(key, Phone, "anchor-token-1", targetSequence: 5, timestamp: T0.AddSeconds(1));
        check(entry.Receipt.Outcome == M4CommandOutcome.Applied &&
              entry.DeepLink != null &&
              entry.DeepLink.PreEntryLastReadSequence == 2 &&
              entry.EffectiveReadPosition == 2,
            "r1 deep-link entry captures the pre-link position without advancing past skipped content");

        // Provisional read inside the linked view does not move the durable position.
        var provisional = reading.RecordProvisionalRead(key, Phone, "anchor-token-1", readSequence: 5, timestamp: T0.AddSeconds(2));
        check(provisional.DeepLink != null && provisional.DeepLink.ProvisionalReadSequence == 5 &&
              provisional.EffectiveReadPosition == 2,
            "r1 reads inside a deep-link session stay provisional above the pre-link position");

        // Back: exact restore.
        var back = reading.RestoreDeepLinkAnchor(key, Phone, "anchor-token-1", timestamp: T0.AddSeconds(3));
        var viewAfterBack = reading.OpenReadingView(key, Phone);
        check(back.Receipt.Outcome == M4CommandOutcome.Applied &&
              back.EffectiveReadPosition == 2 &&
              viewAfterBack.ActiveDeepLink == null &&
              viewAfterBack.DurableReadPosition == 2,
            "r1 back from a deep link restores the exact pre-link position");

        // Second session: explicit continue commits forward exactly to what was read.
        reading.BeginDeepLinkEntry(key, Phone, "anchor-token-2", targetSequence: 6, timestamp: T0.AddSeconds(4));
        threads.RecordCompletion(key, Desktop, "cmd-link-new",
            new M4CompletionRecord("comp-link-2", key, "seg-thread-link", "turn-link-2", true, M4TerminalStatus.Completed,
                T0.AddSeconds(5), "Second result", 1, 0, 6),
            timestamp: T0.AddSeconds(5));
        reading.RecordProvisionalRead(key, Phone, "anchor-token-2", readSequence: 6, timestamp: T0.AddSeconds(6));
        var commit = reading.CommitDeepLinkProgress(key, Phone, "anchor-token-2", "cmd-link-commit", timestamp: T0.AddSeconds(7));
        var viewAfterCommit = reading.OpenReadingView(key, Phone);
        check(commit.Receipt.Outcome == M4CommandOutcome.Applied &&
              commit.EffectiveReadPosition == 6 &&
              viewAfterCommit.ActiveDeepLink == null &&
              viewAfterCommit.DurableReadPosition == 6,
            "r1 explicit continue commits deep-link progress forward exactly to the read position");
    }

    internal static void VerifyJumpToLatest(string root, Action<bool, string> check)
    {
        var (threads, reading) = Compose(Path.Combine(root, "d"));
        var key = NewKey("thread-jump");
        SeedReviewedThread(threads, key, eventCount: 6, completionId: "comp-jump-1");
        reading.OpenReadingView(key, Phone);

        var jump = reading.JumpToLatest(key, Phone, "cmd-jump-1", timestamp: T0.AddSeconds(1));
        var view = reading.OpenReadingView(key, Phone);
        check(jump.Receipt.Outcome == M4CommandOutcome.Applied &&
              jump.EffectiveReadPosition == 6 &&
              view.DurableReadPosition == 6 &&
              view.JumpOfferSuppressedReason == "no_unseen",
            "r1 jump-to-latest advances the durable position to the live tail and closes the divider");
    }

    internal static void VerifyReconnectSuppressionAndAnnouncementDedupe(string root, Action<bool, string> check)
    {
        var (threads, reading) = Compose(Path.Combine(root, "e"));
        var key = NewKey("thread-reconnect");
        SeedReviewedThread(threads, key, eventCount: 4, completionId: "comp-reconnect-1");

        var firstOpen = reading.OpenReadingView(key, Phone);
        check(firstOpen.JumpOfferSuppressedReason == null &&
              firstOpen.SinceYouLastLooked != null &&
              firstOpen.SinceYouLastLooked.Events.Length == 4,
            "r1 first open offers the unseen window without reconnect suppression");

        // Announcement dedupe mirror of U1: same kind+title within 5 s is suppressed for any client.
        var a1 = reading.ObserveAnnouncement(key, Desktop, "ready_for_review", "R1 thread", T0.AddSeconds(10));
        var b1 = reading.ObserveAnnouncement(key, Phone, "ready_for_review", "R1 thread", T0.AddSeconds(12));
        var a2 = reading.ObserveAnnouncement(key, Desktop, "ready_for_review", "R1 thread", T0.AddSeconds(16));
        check(a1.Announce && !b1.Announce && a2.Announce &&
              a1.DedupeKey == "ready_for_review:R1 thread" &&
              b1.SuppressedUntil != null,
            "r1 two clients converge on the host-side 5s announcement dedupe window (mirror of U1)");

        // Reconnect inside the quiet window: divider frozen, jump offer suppressed.
        reading.JumpToLatest(key, Phone, "cmd-reconnect-read", timestamp: T0.AddSeconds(20));
        threads.RecordCompletion(key, Desktop, "cmd-reconnect-new",
            new M4CompletionRecord("comp-reconnect-2", key, "seg-thread-reconnect", "turn-r2", true,
                M4TerminalStatus.Completed, T0.AddSeconds(25), "Later result", 1, 0, 5),
            timestamp: T0.AddSeconds(25));
        (threads, reading) = Compose(Path.Combine(root, "e"), T0.AddSeconds(25)); // client returns at T0+25s
        var reconnect = reading.OpenReadingView(key, Phone);
        check(reconnect.DurableReadPosition == 4 &&
              reconnect.SinceYouLastLooked != null &&
              reconnect.SinceYouLastLooked.AnchorSequence == 5 &&
              reconnect.SinceYouLastLooked.FrozenFromReconnect &&
              reconnect.JumpOfferSuppressedReason == "reconnect_quiet" &&
              reconnect.ReconnectQuietUntil == T0.AddSeconds(25).AddMilliseconds(M4ReadingCoordinator.ReconnectQuietMs),
            "r1 reconnect restores position, freezes the divider over new content, and suppresses jump re-offers (U1 1500ms)");
    }

    internal static void VerifyUndoHappyPathAndNativeWorkUntouched(string root, Action<bool, string> check)
    {
        var (threads, reading) = Compose(Path.Combine(root, "f"));
        var key = NewKey("thread-undo-happy");
        SeedReviewedThread(threads, key, eventCount: 3, completionId: "comp-undo-1");

        var settle = reading.SettleReview(key, Phone, "cmd-undo-settle", "comp-undo-1", timestamp: T0.AddSeconds(5));
        check(settle.Receipt.Outcome == M4CommandOutcome.Applied &&
              settle.SettlementId != null &&
              settle.Projection?.Group == M4ThreadGroup.Settled &&
              settle.Projection.ReviewedCompletionId == "comp-undo-1",
            "r1 settle creates a reviewed settlement with a first-class undo record");

        var undo = reading.UndoSettlement(key, Desktop, "cmd-undo-1", settle.SettlementId!, "comp-undo-1",
            timestamp: T0.AddSeconds(8));
        var threadAfter = threads.GetThread(key, Desktop)!;
        check(undo.Receipt.Outcome == M4CommandOutcome.Applied &&
              !undo.RestartsNativeWork &&
              undo.Projection?.Group == M4ThreadGroup.NeedsAttention &&
              undo.Projection.AttentionReason == M4AttentionReason.ReadyForReview &&
              undo.Projection.PendingReview &&
              undo.Projection.ReviewedCompletionId == null &&
              threadAfter.ActiveWorkRunning == false &&
              threadAfter.ActiveSettlement != null &&
              threadAfter.ActiveSettlement.UndoneAt != null,
            "r1 undo inside the window restores ready_for_review exactly without restarting native work");
    }

    internal static void VerifyUndoHardExpiryAndReceiptReplay(string root, Action<bool, string> check)
    {
        var (threads, reading) = Compose(Path.Combine(root, "g"));
        var key = NewKey("thread-undo-expiry");
        SeedReviewedThread(threads, key, eventCount: 3, completionId: "comp-exp-1");

        var settle = reading.SettleReview(key, Phone, "cmd-exp-settle", "comp-exp-1", timestamp: T0);
        var expired = reading.UndoSettlement(key, Desktop, "cmd-exp-late", settle.SettlementId!, "comp-exp-1",
            timestamp: T0.AddSeconds(M4ReadingCoordinator.UndoWindowSeconds + 1));
        check(expired.Receipt.Outcome == M4CommandOutcome.RejectedStale &&
              expired.Receipt.ReasonCode == "undo_expired" &&
              !expired.Receipt.EffectApplied &&
              expired.Projection?.Group == M4ThreadGroup.Settled,
            $"r1 undo past the {M4ReadingCoordinator.UndoWindowSeconds}s window is a HARD host-side rejection (B1 question answered)");

        var persisted = reading.UndoSettlement(key, Desktop, "cmd-exp-late", settle.SettlementId!, "comp-exp-1",
            timestamp: T0.AddSeconds(60));
        check(persisted.Receipt.Outcome == M4CommandOutcome.Replayed &&
              persisted.Receipt.ReceiptId == expired.Receipt.ReceiptId &&
              persisted.Receipt.ReasonCode == "undo_expired" &&
              !persisted.Receipt.EffectApplied,
            "r1 retry of a rejected undo replays the identical persisted receipt with no second effect");

        var boundary = reading.UndoSettlement(key, Desktop, "cmd-exp-boundary", settle.SettlementId!, "comp-exp-1",
            timestamp: T0.AddSeconds(M4ReadingCoordinator.UndoWindowSeconds));
        check(boundary.Receipt.Outcome == M4CommandOutcome.Applied,
            "r1 undo exactly at the expiry boundary is still admitted (expiry is strictly after)");
    }

    internal static void VerifyUndoBarsNewerCompletionAndDecision(string root, Action<bool, string> check)
    {
        var (threads, reading) = Compose(Path.Combine(root, "h"));
        var key = NewKey("thread-undo-bars");
        SeedReviewedThread(threads, key, eventCount: 3, completionId: "comp-bar-1");

        var settle = reading.SettleReview(key, Phone, "cmd-bar-settle", "comp-bar-1", timestamp: T0);

        // Newer completion permanently bars undo even inside the window (completion beats undo).
        threads.RecordCompletion(key, Desktop, "cmd-bar-new",
            new M4CompletionRecord("comp-bar-2", key, "seg-thread-undo-bars", "turn-bar-2", true,
                M4TerminalStatus.Completed, T0.AddSeconds(2), "Newer result", 1, 0, 4),
            timestamp: T0.AddSeconds(2));
        var barred = reading.UndoSettlement(key, Desktop, "cmd-bar-undo", settle.SettlementId!, "comp-bar-1",
            timestamp: T0.AddSeconds(3));
        check(barred.Receipt.Outcome == M4CommandOutcome.RejectedStale &&
              barred.Receipt.ReasonCode == "newer_completion_present" &&
              barred.Projection != null &&
              barred.Projection.LatestRootCompletionId == "comp-bar-2" &&
              barred.Projection.PendingReview,
            "r1 a newer completion permanently bars undo of the older settlement (completion beats undo)");

        // Newer decision bar on a fresh thread.
        var key2 = NewKey("thread-undo-bars-dec");
        SeedReviewedThread(threads, key2, eventCount: 3, completionId: "comp-bar-3");
        var settle2 = reading.SettleReview(key2, Phone, "cmd-bar-settle-2", "comp-bar-3", timestamp: T0.AddSeconds(4));
        threads.RecordDecisionRequested(key2, Desktop, "cmd-bar-dec", M4AttentionReason.ApprovalNeeded,
            "dec-bar-1", "Approve deploy?", timestamp: T0.AddSeconds(5));
        var decisionBarred = reading.UndoSettlement(key2, Desktop, "cmd-bar-undo-2", settle2.SettlementId!, "comp-bar-3",
            timestamp: T0.AddSeconds(6));
        check(decisionBarred.Receipt.Outcome == M4CommandOutcome.RejectedStale &&
              decisionBarred.Receipt.ReasonCode == "newer_decision_present",
            "r1 a newer pending decision bars undo so the older settlement cannot mask it");

        // Expiry with both bars absent behaves (fresh thread, late undo).
        var key3 = NewKey("thread-undo-bars-time");
        SeedReviewedThread(threads, key3, eventCount: 3, completionId: "comp-bar-4");
        var settle3 = reading.SettleReview(key3, Phone, "cmd-bar-settle-3", "comp-bar-4", timestamp: T0.AddSeconds(7));
        var expired = reading.UndoSettlement(key3, Desktop, "cmd-bar-undo-3", settle3.SettlementId!, "comp-bar-4",
            timestamp: T0.AddSeconds(7).AddSeconds(M4ReadingCoordinator.UndoWindowSeconds + 1));
        check(expired.Receipt.Outcome == M4CommandOutcome.RejectedStale &&
              expired.Receipt.ReasonCode == "undo_expired",
            "r1 with no newer completion or decision the expiry rule alone rejects a late undo");
    }

    internal static void VerifyTwoClientRacesConverge(string root, Action<bool, string> check)
    {
        var (threads, reading) = Compose(Path.Combine(root, "i"));
        var key = NewKey("thread-race-undo");
        SeedReviewedThread(threads, key, eventCount: 3, completionId: "comp-race-1");

        var settle = reading.SettleReview(key, Phone, "cmd-race-settle", "comp-race-1", timestamp: T0);

        // Two clients undo the same settlement with different commandIds: first wins, second converges.
        var undoA = reading.UndoSettlement(key, Phone, "cmd-race-undo-a", settle.SettlementId!, "comp-race-1",
            timestamp: T0.AddSeconds(2));
        var undoB = reading.UndoSettlement(key, Desktop, "cmd-race-undo-b", settle.SettlementId!, "comp-race-1",
            timestamp: T0.AddSeconds(2).AddMilliseconds(200));
        var viewA = reading.OpenReadingView(key, Phone);
        var viewB = reading.OpenReadingView(key, Desktop);
        check(undoA.Receipt.Outcome == M4CommandOutcome.Applied &&
              undoB.Receipt.Outcome == M4CommandOutcome.RejectedStale &&
              undoB.Receipt.ReasonCode == "already_undone" &&
              viewA.Projection != null && viewB.Projection != null &&
              viewA.Projection.PendingReview && viewB.Projection.PendingReview &&
              viewA.Projection.ReviewedCompletionId == null && viewB.Projection.ReviewedCompletionId == null,
            "r1 concurrent undo from two clients produces exactly one effective outcome with both views converging");

        // Same commandId from both clients (retry race): identical receipt replays.
        var replayA = reading.UndoSettlement(key, Phone, "cmd-race-undo-a", settle.SettlementId!, "comp-race-1",
            timestamp: T0.AddSeconds(3));
        var replayB = reading.UndoSettlement(key, Desktop, "cmd-race-undo-a", settle.SettlementId!, "comp-race-1",
            timestamp: T0.AddSeconds(3).AddMilliseconds(100));
        check(replayA.Receipt.Outcome == M4CommandOutcome.Replayed &&
              replayB.Receipt.ReceiptId == replayA.Receipt.ReceiptId &&
              replayA.Receipt.ReceiptId == undoA.Receipt.ReceiptId,
            "r1 duplicate undo command replays the original receipt id on both clients");

        // Race completion vs undo: completion lands first, undo loses — order rule completion beats undo.
        var key2 = NewKey("thread-race-comp");
        SeedReviewedThread(threads, key2, eventCount: 3, completionId: "comp-rc-1");
        var settle2 = reading.SettleReview(key2, Phone, "cmd-rc-settle", "comp-rc-1", timestamp: T0.AddSeconds(10));
        threads.RecordCompletion(key2, Desktop, "cmd-rc-new",
            new M4CompletionRecord("comp-rc-2", key2, "seg-thread-race-comp", "turn-rc-2", true,
                M4TerminalStatus.Completed, T0.AddSeconds(11), "Racing completion", 1, 0, 4),
            timestamp: T0.AddSeconds(11));
        var losingUndo = reading.UndoSettlement(key2, Desktop, "cmd-rc-undo", settle2.SettlementId!, "comp-rc-1",
            timestamp: T0.AddSeconds(12));
        var viewBoth = reading.OpenReadingView(key2, Desktop);
        check(losingUndo.Receipt.Outcome == M4CommandOutcome.RejectedStale &&
              losingUndo.Receipt.ReasonCode == "newer_completion_present" &&
              viewBoth.Projection != null &&
              viewBoth.Projection.LatestRootCompletionId == "comp-rc-2" &&
              viewBoth.Projection.PendingReview,
            "r1 when a completion lands before undo adjudicates, completion wins and both clients converge on it");
    }

    internal static void VerifyRecoverReviewPersistentAction(string root, Action<bool, string> check)
    {
        var (threads, reading) = Compose(Path.Combine(root, "j"));
        var key = NewKey("thread-recover");
        SeedReviewedThread(threads, key, eventCount: 3, completionId: "comp-recov-1");

        var settle = reading.SettleReview(key, Phone, "cmd-recov-settle", "comp-recov-1", timestamp: T0);

        // Long after the transient undo window disappeared, Settled still offers recovery.
        var recovered = reading.RecoverReview(key, Desktop, "cmd-recov-1", settle.SettlementId!, "comp-recov-1",
            timestamp: T0.AddMinutes(5));
        var view = reading.OpenReadingView(key, Phone);
        var thread = threads.GetThread(key, Desktop)!;
        check(recovered.Receipt.Outcome == M4CommandOutcome.Applied &&
              recovered.ReviewReopened &&
              !recovered.RestartsNativeWork &&
              view.ReviewReopened &&
              thread.ReviewedCompletionId == "comp-recov-1" &&
              thread.ActiveSettlement != null &&
              thread.ActiveSettlement.UndoneAt == null &&
              thread.ActiveWorkRunning == false,
            "r1 persistent recover-review re-opens a settled item as review without unsetting or restarting native work");

        var replay = reading.RecoverReview(key, Desktop, "cmd-recov-1", settle.SettlementId!, "comp-recov-1",
            timestamp: T0.AddMinutes(6));
        check(replay.Receipt.Outcome == M4CommandOutcome.Replayed &&
              replay.Receipt.ReceiptId == recovered.Receipt.ReceiptId,
            "r1 recover-review is idempotent by commandId across restarts");

        var unknown = reading.RecoverReview(key, Desktop, "cmd-recov-unknown", settle.SettlementId!, "comp-does-not-exist",
            timestamp: T0.AddMinutes(7));
        check(unknown.Receipt.Outcome == M4CommandOutcome.RejectedUnavailable &&
              unknown.Receipt.ReasonCode == "unknown_completion",
            "r1 recover-review refuses unknown completions");
    }

    internal static void VerifyRestartDurability(string root, Action<bool, string> check)
    {
        var key = NewKey("thread-restart");
        var dir = Path.Combine(root, "k");

        // Session 1: seed, settle, open deep link.
        var (threads1, reading1) = Compose(dir);
        SeedReviewedThread(threads1, key, eventCount: 3, completionId: "comp-restart-1");
        var settle = reading1.SettleReview(key, Phone, "cmd-restart-settle", "comp-restart-1", timestamp: T0);
        reading1.BeginDeepLinkEntry(key, Phone, "anchor-restart", targetSequence: 3, timestamp: T0.AddSeconds(1));

        // Session 2: everything reloaded from the sidecars.
        var (threads2, reading2) = Compose(dir, T0.AddSeconds(10));
        var view = reading2.OpenReadingView(key, Phone);
        check(view.Projection != null &&
              view.Projection.Group == M4ThreadGroup.Settled &&
              view.Projection.ReviewedCompletionId == "comp-restart-1" &&
              view.ActiveDeepLink != null &&
              view.ActiveDeepLink.AnchorToken == "anchor-restart" &&
              view.ActiveDeepLink.Active,
            "r1 settlements, projections, and deep-link anchors survive a coordinator restart from the sidecars");

        // Undo record survives and is still enforceable across restart (inside window).
        var undo = reading2.UndoSettlement(key, Desktop, "cmd-restart-undo", settle.SettlementId!, "comp-restart-1",
            timestamp: T0.AddSeconds(11));
        check(undo.Receipt.Outcome == M4CommandOutcome.Applied &&
              undo.Receipt.ReceiptId.StartsWith("rund-", StringComparison.Ordinal),
            "r1 undo adjudicates from the persisted record after restart");

        // Back restores the anchor after restart too.
        var back = reading2.RestoreDeepLinkAnchor(key, Phone, "anchor-restart", timestamp: T0.AddSeconds(12));
        var final = reading2.OpenReadingView(key, Phone);
        check(back.Receipt.Outcome == M4CommandOutcome.Applied &&
              final.ActiveDeepLink == null &&
              final.DurableReadPosition == 0,
            "r1 deep-link back after restart restores the captured pre-link position");

        // Revoked viewer refused everywhere.
        var revokedView = reading2.OpenReadingView(key, Revoked);
        check(!revokedView.AccessAllowed && revokedView.DenialReasonCode == "viewer_revoked",
            "r1 revoked viewer is refused reading views");
    }

    internal static void VerifyK0VectorReuse(string root, Action<bool, string> check)
    {
        var fixtureRoot = FindFixtureRoot();
        var key = NewKey("thread-k0-reuse");
        var dir = Path.Combine(root, "l");
        var (threads, reading) = Compose(dir);

        // K0 review/active#step-read-transcript: reading never clears a pending review (through R1 RecordRead).
        var active = M4ContractJson.Deserialize<M4ContractFixture<M4ReviewScenarioInput, M4ReviewExpectation>>(
            File.ReadAllText(Path.Combine(fixtureRoot, "review", "active.json")));
        var readStep = active.Input.Steps.Single(s => s.StepId == "step-read-transcript");
        var readExpectation = active.Expectation.StepExpectations.Single(s => s.StepId == "step-read-transcript");
        var initState = active.Input.InitialState with { ThreadKey = key };
        threads.SeedFromReviewState(initState, title: "K0 reuse");

        threads.RecordCompletion(key, Desktop, "cmd-k0-root",
            new M4CompletionRecord("comp-k0-root", key, "seg", "turn-k0", true, M4TerminalStatus.Completed,
                readStep.Timestamp.AddSeconds(-1), "K0 root", 3, 1, 20),
            timestamp: readStep.Timestamp.AddSeconds(-1));
        var readResult = reading.RecordRead(key, readStep.Actor, readStep.CommandId,
            readStep.NewReadSequence ?? 0L, timestamp: readStep.Timestamp);
        check(readResult.Receipt.Outcome == readExpectation.Outcome &&
              readResult.Receipt.EffectApplied == readExpectation.EffectApplied &&
              readResult.Projection != null &&
              readResult.Projection.PendingReview == readExpectation.ResultingPendingReview &&
              readResult.Projection.PendingReviewCount == readExpectation.ResultingPendingReviewCount &&
              readResult.Projection.Group == readExpectation.ResultingGroup,
            "r1 K0 review vector review/active#step-read-transcript passes through the reading coordinator");

        // K0 review/completion settle + undo steps through SettleReview/UndoSettlement wrappers.
        var completionFixture = M4ContractJson.Deserialize<M4ContractFixture<M4ReviewScenarioInput, M4ReviewExpectation>>(
            File.ReadAllText(Path.Combine(fixtureRoot, "review", "completion.json")));
        var compKey = NewKey("thread-k0-lc");
        threads.SeedFromReviewState(completionFixture.Input.InitialState with { ThreadKey = compKey }, title: "K0 reuse lc");
        threads.RecordCompletion(compKey, Desktop, "cmd-k0-lc-root",
            new M4CompletionRecord("comp-root-010", compKey, "seg", "turn-010", true, M4TerminalStatus.Completed,
                T0.AddSeconds(1), "Implemented region-grouped billing totals.", 2, 1, 35),
            timestamp: T0.AddSeconds(1));

        var settleStep = completionFixture.Input.Steps.Single(s => s.StepId == "step-2-settle");
        var settleExp = completionFixture.Expectation.StepExpectations.Single(s => s.StepId == "step-2-settle");
        var settle = reading.SettleReview(compKey, settleStep.Actor, settleStep.CommandId, "comp-root-010",
            settlementIdOverride: settleStep.GeneratedSettlementId,
            timestamp: settleStep.Timestamp);
        check(settle.Receipt.Outcome == settleExp.Outcome &&
              settle.Projection != null &&
              settle.Projection.Group == settleExp.ResultingGroup &&
              settle.Projection.ReviewedCompletionId == settleExp.ResultingReviewedCompletionId &&
              settle.SettlementId == settleStep.GeneratedSettlementId,
            "r1 K0 review vector review/completion#step-2-settle passes through SettleReview");

        var undoStep = completionFixture.Input.Steps.Single(s => s.StepId == "step-3-undo");
        var undoExp = completionFixture.Expectation.StepExpectations.Single(s => s.StepId == "step-3-undo");
        var undo = reading.UndoSettlement(compKey, undoStep.Actor, undoStep.CommandId,
            undoStep.TargetSettlementId!, undoStep.TargetCompletionId, timestamp: undoStep.Timestamp);
        check(undo.Receipt.Outcome == undoExp.Outcome &&
              !undo.RestartsNativeWork &&
              undo.Projection != null &&
              undo.Projection.Group == undoExp.ResultingGroup &&
              undo.Projection.PendingReview == undoExp.ResultingPendingReview &&
              undo.Projection.ReviewedCompletionId == undoExp.ResultingReviewedCompletionId,
            "r1 K0 review vector review/completion#step-3-undo passes through UndoSettlement");

        // K0 cursor/active: reading view divider events align with the fixture's fresh-event window.
        var cursorFixture = M4ContractJson.Deserialize<M4ContractFixture<M4CursorScenarioInput, M4CursorExpectation>>(
            File.ReadAllText(Path.Combine(fixtureRoot, "cursor", "active.json")));
        var cursorKey = cursorFixture.Input.Request.ThreadKey;
        var cursorThread = cursorFixture.Input.HostEvents.Where(e => e.ThreadKey == cursorKey).ToArray();
        threads.SeedFromReviewState(
            new M4ThreadReviewState(cursorKey, OwnerAccount, ActiveWorkRunning: true, [], [], [],
                [], cursorFixture.Input.LatestSequence, [], ReadPosition: null),
            title: "K0 reuse cursor",
            events: cursorThread,
            earliestAvailableSequence: cursorFixture.Input.EarliestAvailableSequence);
        threads.UpdateReadPosition(cursorKey, Phone, "cmd-k0-cursor-seed",
            cursorFixture.Input.Request.ClientLastSequence, timestamp: T0);
        var view = reading.OpenReadingView(cursorKey, Phone);
        check(view.SinceYouLastLooked != null &&
              view.SinceYouLastLooked.AnchorSequence == cursorFixture.Input.Request.ClientLastSequence + 1 &&
              view.SinceYouLastLooked.Events.Select(e => e.Sequence)
                  .SequenceEqual(cursorFixture.Expectation.ExpectedFreshSequences),
            "r1 K0 cursor vector cursor/active aligns with the Since-you-last-looked divider");
    }

    private static string FindFixtureRoot()
    {
        foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            foreach (var origin in new[] { start, Path.Combine(start, "tests", "ContractTests") })
            {
                var dir = new DirectoryInfo(origin);
                while (dir != null)
                {
                    if (Directory.Exists(Path.Combine(dir.FullName, "tests", "fixtures", "m4", "contracts")))
                        return Path.Combine(dir.FullName, "tests", "fixtures", "m4", "contracts");
                    dir = dir.Parent;
                }
            }
        }
        throw new DirectoryNotFoundException("Could not locate tests/fixtures/m4/contracts.");
    }
}
