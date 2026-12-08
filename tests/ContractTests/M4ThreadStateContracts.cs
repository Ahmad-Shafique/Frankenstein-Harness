using System.Security.Cryptography;
using System.Text.Json;
using Harness.Coordinator.M4.Threads;
using Harness.Core;
using Harness.Core.M4.Contracts;
using Harness.Infrastructure;
using Harness.Infrastructure.M4.Threads;

// B1 card-local contract check for host-side concurrent thread state, legacy migration,
// interrupted-migration retry, review projection, upstream auto-settle hold, and K0 vectors.
internal static class M4ThreadStateContracts
{
    private const string EnvStudio = "env-studio-7f3a";
    private const string EnvLaptop = "env-laptop-2c9d";
    private const string OwnerAccount = "acct-owner-001";

    private static readonly M4ActorContext OwnerDesktop = new(
        AccountId: OwnerAccount,
        ClientId: "client-desktop-shell",
        DeviceLabel: "Studio PC",
        ViewerTokenId: "vtok-desktop",
        ViewerRevoked: false);

    private static readonly M4ActorContext OwnerPhone = new(
        AccountId: OwnerAccount,
        ClientId: "client-phone-companion",
        DeviceLabel: "Pixel 9",
        ViewerTokenId: "vtok-phone",
        ViewerRevoked: false);

    private static readonly M4ActorContext RevokedViewer = new(
        AccountId: OwnerAccount,
        ClientId: "client-tablet-companion",
        DeviceLabel: "Old iPad",
        ViewerTokenId: "vtok-revoked",
        ViewerRevoked: true);

    public static void Run(string? scratchRoot, string? explicitRepoRoot, Action<bool, string> check)
    {
        var repoRoot = ResolveRepoRoot(explicitRepoRoot);
        var fixtureRoot = Path.Combine(repoRoot, "tests", "fixtures", "m4", "contracts");
        var ownedTemp = string.IsNullOrWhiteSpace(scratchRoot);
        var workRoot = ownedTemp
            ? Path.Combine(Path.GetTempPath(), $"harness-m4-b1-{Guid.NewGuid():N}")
            : Path.Combine(scratchRoot!, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workRoot);

        try
        {
            VerifyAtomicJsonFile(Path.Combine(workRoot, "atomic-json"), check);
            VerifyLegacyActiveAndArchiveMigration(Path.Combine(workRoot, "legacy-migration"), check);
            VerifyInterruptedMigrationRetry(Path.Combine(workRoot, "interrupted-migration"), check);
            VerifyConcurrentThreadsAndIsolation(Path.Combine(workRoot, "concurrent-threads"), check);
            VerifyUpstreamAutoSettleHoldAndPersistence(Path.Combine(workRoot, "upstream-hold"), check);
            VerifyApprovalSurvivesSettlingDistinctResult(Path.Combine(workRoot, "approval-survives"), check);
            VerifyAuthorizationDenialsUndoExpiryAndClientBinding(Path.Combine(workRoot, "authorization-and-undo"), check);
            VerifyK0ReviewVectorsAgainstRealCoordinator(Path.Combine(workRoot, "k0-review"), fixtureRoot, check);
            VerifyK0IdempotencyVectorsAgainstRealCoordinator(Path.Combine(workRoot, "k0-idempotency"), fixtureRoot, check);
            VerifyK0CursorVectorsAgainstRealCoordinator(Path.Combine(workRoot, "k0-cursor"), fixtureRoot, check);
            VerifyPostRestartDuplicateAndStaleRace(Path.Combine(workRoot, "post-restart-race"), check);
        }
        finally
        {
            if (ownedTemp)
            {
                try { Directory.Delete(workRoot, recursive: true); } catch { }
            }
        }
    }

    internal static void VerifyAtomicJsonFile(string directory, Action<bool, string> check)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "document.json");
        AtomicJsonFile.WriteText(path, "{\"revision\":7,\"status\":\"saved\"}");
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        check(document.RootElement.GetProperty("revision").GetInt32() == 7 &&
              document.RootElement.GetProperty("status").GetString() == "saved" &&
              Directory.GetFiles(directory).SequenceEqual([path]),
            "b1 atomic JSON file round-trips valid JSON and leaves no temporary file");
    }

    internal static void VerifyLegacyActiveAndArchiveMigration(string root, Action<bool, string> check)
    {
        // Part A: 2 archived runs + 1 active running run.
        var journalDir = Path.Combine(root, "active-running");
        var (run1Id, run2Id, run3Id) = SeedLegacyJournal(journalDir, completeActiveRun: false);
        var fixtureFile = Path.Combine(journalDir, "fixture.json");
        var fixtureHashBefore = FileSha256(fixtureFile);

        var store = new M4ThreadStore(journalDir, EnvStudio, OwnerAccount);
        var characterized = store.CharacterizeLegacyFixture();
        check(characterized.FixtureExists &&
              characterized.ActiveRunId == run3Id &&
              characterized.ActiveLifecycle == RunLifecycle.Running &&
              !characterized.ActiveIsTerminal &&
              characterized.ArchivedRunIds.Length == 2 &&
              characterized.ArchivedRunIds.Contains(run1Id) &&
              characterized.ArchivedRunIds.Contains(run2Id) &&
              FileSha256(fixtureFile) == fixtureHashBefore,
            "b1 characterizes legacy fixture.json read-only with active and archived runs");

        var migratedAt = new DateTimeOffset(2026, 12, 4, 15, 0, 0, TimeSpan.Zero);
        var migration = store.MigrateFromLegacyFixture(migratedAt);
        var fixtureHashAfter = FileSha256(fixtureFile);

        check(migration.Status == "completed" &&
              migration.ArchivedMigratedCount == 2 &&
              migration.ActiveMigratedCount == 1 &&
              migration.MigratedLegacyRunIds.Length == 3 &&
              fixtureHashBefore == fixtureHashAfter &&
              File.Exists(store.StorePath),
            "b1 sidecar migration completes without modifying legacy fixture.json");

        var coordinator = new M4ThreadCoordinator(store, () => migratedAt);
        var sidebar = coordinator.ListSidebar(OwnerDesktop);
        check(sidebar.AccessAllowed && sidebar.Sidebar != null &&
              sidebar.Sidebar.NeedsAttention.Length == 0 &&
              sidebar.Sidebar.Working.Length == 1 &&
              sidebar.Sidebar.Settled.Length == 2,
            "b1 legacy archived runs migrate as settled without flooding needs_attention while active run stays working");

        foreach (var archivedId in new[] { run1Id, run2Id })
        {
            var key = store.LegacyThreadKey(archivedId);
            var stored = store.Find(key);
            var proj = coordinator.GetProjection(key, OwnerDesktop);
            check(stored != null && proj != null &&
                  stored.Identity.LegacyReadOnly &&
                  stored.Identity.LegacyRunId == archivedId.ToString("D") &&
                  stored.RecordedCompletions.Length == 0 &&
                  proj.Group == M4ThreadGroup.Settled &&
                  !proj.PendingReview &&
                  proj.PendingReviewCount == 0 &&
                  proj.ReadPosition != null &&
                  proj.ReadPosition.LastReadEventSequence == stored.CurrentCursor,
                $"b1 archived legacy run {archivedId:D} migrates as read-only settled/read with zero retroactive reviews");

            var writeRefused = coordinator.SubmitTurn(key, OwnerDesktop, $"cmd-write-{archivedId:N}", "mutate archive");
            check(writeRefused.Receipt.Outcome == M4CommandOutcome.RejectedUnavailable &&
                  writeRefused.Receipt.ReasonCode == "legacy_read_only" &&
                  !writeRefused.Receipt.EffectApplied &&
                  writeRefused.Projection == null &&
                  writeRefused.Receipt.ResultingGroup == null &&
                  writeRefused.Receipt.ResultingCursor == null,
                $"b1 archived legacy run {archivedId:D} refuses writes with legacy_read_only");
        }

        // Legacy FixtureJournal callers remain completely unaffected.
        var reopenedLegacy = new FixtureJournal(journalDir, coding: true);
        var legacySessions = reopenedLegacy.ListSessions();
        check(legacySessions.Sessions.Length == 3 &&
              legacySessions.Sessions[0].RunId == run3Id && !legacySessions.Sessions[0].Archived &&
              FileSha256(fixtureFile) == fixtureHashBefore,
            "b1 legacy FixtureJournal callers see identical sessions alongside m4-threads.json");

        // Part B: active completed run migrates with one genuine pending review that survives restart.
        var completedDir = Path.Combine(root, "active-completed");
        var (_, _, completedRunId) = SeedLegacyJournal(completedDir, completeActiveRun: true);
        var completedStore = new M4ThreadStore(completedDir, EnvStudio, OwnerAccount);
        completedStore.MigrateFromLegacyFixture(migratedAt);

        // Reopen from disk to prove durability across restart.
        var reopenedStore = new M4ThreadStore(completedDir, EnvStudio, OwnerAccount);
        var reopenedCoord = new M4ThreadCoordinator(reopenedStore, () => migratedAt);
        var completedKey = reopenedStore.LegacyThreadKey(completedRunId);
        var completedProj = reopenedCoord.GetProjection(completedKey, OwnerDesktop);
        var completedSidebar = reopenedCoord.ListSidebar(OwnerDesktop);

        check(completedProj != null &&
              completedProj.Group == M4ThreadGroup.NeedsAttention &&
              completedProj.AttentionReason == M4AttentionReason.ReadyForReview &&
              completedProj.PendingReview &&
              completedProj.PendingReviewCount == 1 &&
              completedProj.LatestRootCompletionId == $"legacy-active-{completedRunId:D}" &&
              completedSidebar.Sidebar != null &&
              completedSidebar.Sidebar.NeedsAttention.Length == 1 &&
              completedSidebar.Sidebar.Settled.Length == 2,
            "b1 active completed legacy run preserves one pending review across restart while archives stay settled");
    }

    internal static void VerifyInterruptedMigrationRetry(string root, Action<bool, string> check)
    {
        var sourceDir = Path.Combine(root, "source");
        SeedLegacyJournal(sourceDir, completeActiveRun: true);
        var sourceFixture = Path.Combine(sourceDir, "fixture.json");

        var cleanDir = Path.Combine(root, "clean");
        var retryDir = Path.Combine(root, "retry");
        Directory.CreateDirectory(cleanDir);
        Directory.CreateDirectory(retryDir);
        File.Copy(sourceFixture, Path.Combine(cleanDir, "fixture.json"));
        File.Copy(sourceFixture, Path.Combine(retryDir, "fixture.json"));

        var fixedTime = new DateTimeOffset(2026, 12, 4, 15, 30, 0, TimeSpan.Zero);

        // Clean single-pass reference migration.
        var cleanStore = new M4ThreadStore(cleanDir, EnvStudio, OwnerAccount);
        var cleanMig = cleanStore.MigrateFromLegacyFixture(fixedTime);

        // Interrupted migration: crash after committing 1 of 3 legacy runs.
        var firstAttemptStore = new M4ThreadStore(retryDir, EnvStudio, OwnerAccount);
        var threw = false;
        try
        {
            firstAttemptStore.MigrateFromLegacyFixture(fixedTime, onBeforeCommitLegacyRun: (_, committedSoFar) =>
            {
                if (committedSoFar == 1)
                    throw new IOException("Simulated power loss mid-migration.");
            });
        }
        catch (IOException)
        {
            threw = true;
        }

        // Reopen from disk to inspect partial checkpoint state.
        var recoveredStore = new M4ThreadStore(retryDir, EnvStudio, OwnerAccount);
        var midSnapshot = recoveredStore.Snapshot();
        check(threw &&
              midSnapshot.Migration != null &&
              midSnapshot.Migration.Status == "in_progress" &&
              midSnapshot.Migration.MigratedLegacyRunIds.Length == 1 &&
              midSnapshot.Threads.Length == 1,
            "b1 interrupted migration leaves checkpointed in_progress state on disk without corruption");

        // Retry migration from the recovered store.
        var retriedMig = recoveredStore.MigrateFromLegacyFixture(fixedTime);
        // Call a third time to prove post-completion idempotency.
        var thirdMig = recoveredStore.MigrateFromLegacyFixture(fixedTime);

        var cleanCanonical = M4CanonicalJson.Serialize(cleanStore.Snapshot());
        var retryCanonical = M4CanonicalJson.Serialize(recoveredStore.Snapshot());

        check(cleanMig.Status == "completed" &&
              retriedMig.Status == "completed" &&
              thirdMig.Status == "completed" &&
              recoveredStore.ListAll().Length == 3 &&
              recoveredStore.ListAll().Sum(t => t.RecordedCompletions.Length) == 1 &&
              cleanCanonical == retryCanonical,
            "b1 retried migration converges byte-for-byte to clean migration with zero duplicate threads or reviews");
    }

    internal static void VerifyConcurrentThreadsAndIsolation(string root, Action<bool, string> check)
    {
        var t0 = new DateTimeOffset(2026, 12, 4, 16, 0, 0, TimeSpan.Zero);
        var store = new M4ThreadStore(root, EnvStudio, OwnerAccount);
        var coord = new M4ThreadCoordinator(store, () => t0);

        var keyA = new M4ThreadKey(EnvStudio, "thread-alpha");
        var keyB = new M4ThreadKey(EnvStudio, "thread-beta");
        var keyRemoteSameLocal = new M4ThreadKey(EnvLaptop, "thread-alpha");

        coord.CreateOrBindThread(keyA, "F:/work/repo-a", "Alpha billing",
            new M4ExecutionSegmentBinding("seg-a", "inst-codex", M4HarnessKind.Codex, "codex-acct",
                M4SessionOwnership.Managed, "native-codex-a", "turn-a1", "codex-standard", 0, 0),
            startWorking: false, createdAt: t0);
        coord.CreateOrBindThread(keyB, "F:/work/repo-b", "Beta docs",
            new M4ExecutionSegmentBinding("seg-b", "inst-claude", M4HarnessKind.ClaudeCode, "claude-acct",
                M4SessionOwnership.Managed, "native-claude-b", "turn-b1", "claude-sonnet", 0, 0),
            startWorking: false, createdAt: t0.AddSeconds(1));
        coord.CreateOrBindThread(keyRemoteSameLocal, "D:/repos/laptop-a", "Laptop alpha",
            new M4ExecutionSegmentBinding("seg-r", "inst-dsh", M4HarnessKind.DeepSeekHarness, "dsh-acct",
                M4SessionOwnership.Managed, "native-dsh-r", "turn-r1", "dsh-chat", 0, 0),
            startWorking: false, createdAt: t0.AddSeconds(2));

        // Submit turns concurrently on all three: each thread independently starts at sequence 1.
        var subA = coord.SubmitTurn(keyA, OwnerDesktop, "cmd-a-1", "Run alpha export", "turn-a2", "codex-mini", timestamp: t0.AddSeconds(10));
        var subB = coord.SubmitTurn(keyB, OwnerDesktop, "cmd-b-1", "Update beta docs", "turn-b2", "claude-sonnet", timestamp: t0.AddSeconds(11));
        var subR = coord.SubmitTurn(keyRemoteSameLocal, OwnerDesktop, "cmd-r-1", "Run laptop alpha", "turn-r2", "dsh-chat", timestamp: t0.AddSeconds(12));

        check(subA.Receipt.ResultingCursor == 1 && subB.Receipt.ResultingCursor == 1 && subR.Receipt.ResultingCursor == 1 &&
              subA.Projection?.Group == M4ThreadGroup.Working &&
              subB.Projection?.Group == M4ThreadGroup.Working &&
              subR.Projection?.Group == M4ThreadGroup.Working,
            "b1 concurrent threads maintain independent sequence cursors starting at 1 across hosts");

        // Child completion on thread-alpha keeps it Working; root completion on thread-alpha moves it to ReadyForReview;
        // approval request on thread-beta promotes thread-beta to ApprovalNeeded while still running.
        var childA = coord.RecordCompletion(keyA, OwnerDesktop, "cmd-a-child",
            new M4CompletionRecord("comp-a-child", keyA, "seg-a", "turn-a2-sub", IsRootCompletion: false,
                M4TerminalStatus.Completed, t0.AddSeconds(15), "Child lint done", 1, 0, 2),
            timestamp: t0.AddSeconds(15));
        check(childA.Projection?.Group == M4ThreadGroup.Working && !childA.Projection.PendingReview,
            "b1 child completion keeps running parent thread in working without creating review");

        var rootA = coord.RecordCompletion(keyA, OwnerDesktop, "cmd-a-root",
            new M4CompletionRecord("comp-a-root", keyA, "seg-a", "turn-a2", IsRootCompletion: true,
                M4TerminalStatus.Completed, t0.AddSeconds(20), "Alpha export finished", 3, 1, 3),
            timestamp: t0.AddSeconds(20));
        var decB = coord.RecordDecisionRequested(keyB, OwnerDesktop, "cmd-b-dec",
            M4AttentionReason.ApprovalNeeded, "dec-beta-1", "Approve file delete?", timestamp: t0.AddSeconds(21));

        // Reopen from disk and check sidebar priority order + isolated cursor replay.
        var reopened = new M4ThreadCoordinator(new M4ThreadStore(root, EnvStudio, OwnerAccount), () => t0);
        var sidebar = reopened.ListSidebar(OwnerDesktop);
        check(sidebar.AccessAllowed && sidebar.Sidebar != null &&
              sidebar.Sidebar.NeedsAttention.Length == 2 &&
              sidebar.Sidebar.NeedsAttention[0].Identity.ThreadKey == keyB &&
              sidebar.Sidebar.NeedsAttention[0].Projection.AttentionReason == M4AttentionReason.ApprovalNeeded &&
              sidebar.Sidebar.NeedsAttention[1].Identity.ThreadKey == keyA &&
              sidebar.Sidebar.NeedsAttention[1].Projection.AttentionReason == M4AttentionReason.ReadyForReview &&
              sidebar.Sidebar.Working.Length == 1 &&
              sidebar.Sidebar.Working[0].Identity.ThreadKey == keyRemoteSameLocal,
            "b1 sidebar projects approval_needed ahead of ready_for_review and isolates same localThreadId across hosts");

        var replayA = reopened.ReplayEvents(new M4CursorReplayRequest(keyA, OwnerPhone, ClientLastSequence: 1));
        var replayR = reopened.ReplayEvents(new M4CursorReplayRequest(keyRemoteSameLocal, OwnerPhone, ClientLastSequence: 0));
        check(replayA.Status == M4ReplayStatus.Ok &&
              replayA.Events.Select(e => e.Sequence).SequenceEqual([2L, 3L]) &&
              replayA.Events.All(e => e.ThreadKey == keyA) &&
              replayR.Status == M4ReplayStatus.Ok &&
              replayR.Events.Select(e => e.Sequence).SequenceEqual([1L]) &&
              replayR.Events.All(e => e.ThreadKey == keyRemoteSameLocal) &&
              rootA.Receipt.EffectApplied && decB.Receipt.EffectApplied,
            "b1 per-thread replay returns only target thread events across restart without cross-thread leakage");

        // Revoked viewer cannot list sidebar.
        var revokedSidebar = reopened.ListSidebar(RevokedViewer);
        check(!revokedSidebar.AccessAllowed && revokedSidebar.DenialReasonCode == "viewer_revoked" &&
              revokedSidebar.Sidebar == null,
            "b1 revoked viewer is refused sidebar access");
    }

    internal static void VerifyUpstreamAutoSettleHoldAndPersistence(string root, Action<bool, string> check)
    {
        var t0 = new DateTimeOffset(2026, 12, 4, 17, 0, 0, TimeSpan.Zero);
        var key = new M4ThreadKey(EnvStudio, "thread-hold");
        var store = new M4ThreadStore(root, EnvStudio, OwnerAccount);
        var coord = new M4ThreadCoordinator(store, () => t0);

        coord.CreateOrBindThread(key, "F:/work/hold-repo", "Hold test",
            new M4ExecutionSegmentBinding("seg-h", "inst-codex", M4HarnessKind.Codex, "codex-acct",
                M4SessionOwnership.Managed, "native-h", "turn-h1", "codex-standard", 0, 0),
            startWorking: true, createdAt: t0);

        // Active work blocks upstream auto-settle.
        var holdWhileWorking = coord.TryUpstreamAutoSettle(key, "inactivity_days");
        check(!holdWhileWorking.Allowed && holdWhileWorking.RefusalReasonCode == "active_work_running",
            "b1 upstream auto-settle blocked while thread is working");

        // Root completion enters pending-review hold.
        coord.RecordCompletion(key, OwnerDesktop, "cmd-h-comp",
            new M4CompletionRecord("comp-hold-1", key, "seg-h", "turn-h1", IsRootCompletion: true,
                M4TerminalStatus.Completed, t0.AddMinutes(1), "Work done", 2, 1, 1),
            timestamp: t0.AddMinutes(1));

        // Reading transcript + advancing clock (7 days later) + upstream PR merge hint MUST NOT clear pending review!
        coord.UpdateReadPosition(key, OwnerPhone, "cmd-h-read", readSequence: 1, timestamp: t0.AddDays(7));
        var reopened = new M4ThreadCoordinator(new M4ThreadStore(root, EnvStudio, OwnerAccount), () => t0.AddDays(7));
        var holdPrMerge = reopened.TryUpstreamAutoSettle(key, "pr_merged");
        var holdInactivity = reopened.TryUpstreamAutoSettle(key, "inactivity_days");
        var projAfterReadAndTime = reopened.GetProjection(key, OwnerPhone);

        check(!holdPrMerge.Allowed && holdPrMerge.RefusalReasonCode == "pending_review_hold" &&
              !holdInactivity.Allowed && holdInactivity.RefusalReasonCode == "pending_review_hold" &&
              projAfterReadAndTime != null &&
              projAfterReadAndTime.PendingReview &&
              projAfterReadAndTime.Group == M4ThreadGroup.NeedsAttention &&
              projAfterReadAndTime.AttentionReason == M4AttentionReason.ReadyForReview,
            "b1 durable pending-review hold blocks upstream ThreadSettlementService auto-settle across reading, elapsed time, and restart");

        // Once explicitly settled by the user, upstream auto-settle is no longer blocked.
        var settled = reopened.MarkReviewedAndSettle(key, OwnerPhone, "cmd-h-settle", "comp-hold-1", timestamp: t0.AddDays(7).AddMinutes(1));
        var afterSettle = reopened.TryUpstreamAutoSettle(key, "inactivity_days");
        check(settled.Receipt.Outcome == M4CommandOutcome.Applied &&
              settled.Projection?.Group == M4ThreadGroup.Settled &&
              afterSettle.Allowed && afterSettle.RefusalReasonCode == null,
            "b1 explicit mark_reviewed_and_settle releases pending-review hold cleanly");
    }

    internal static void VerifyApprovalSurvivesSettlingDistinctResult(string root, Action<bool, string> check)
    {
        var t0 = new DateTimeOffset(2026, 12, 4, 18, 0, 0, TimeSpan.Zero);
        var key = new M4ThreadKey(EnvStudio, "thread-approval-survives");
        var coord = new M4ThreadCoordinator(new M4ThreadStore(root, EnvStudio, OwnerAccount), () => t0);

        coord.CreateOrBindThread(key, "F:/work/repo-c", "Dual action thread",
            new M4ExecutionSegmentBinding("seg-c", "inst-claude", M4HarnessKind.ClaudeCode, "claude-acct",
                M4SessionOwnership.Managed, "native-c", "turn-c1", "claude-sonnet", 0, 0),
            startWorking: true, createdAt: t0);

        // Root completion finishes AND an outstanding approval remains open on the same thread.
        coord.RecordCompletion(key, OwnerDesktop, "cmd-c-comp",
            new M4CompletionRecord("comp-distinct-1", key, "seg-c", "turn-c1", IsRootCompletion: true,
                M4TerminalStatus.Completed, t0.AddSeconds(5), "Patch ready", 1, 0, 1),
            timestamp: t0.AddSeconds(5));
        coord.RecordDecisionRequested(key, OwnerDesktop, "cmd-c-dec",
            M4AttentionReason.ApprovalNeeded, "dec-open-1", "Approve deploy script?", timestamp: t0.AddSeconds(6));

        // User settles the distinct completion while approval is still pending.
        var settledResult = coord.MarkReviewedAndSettle(key, OwnerPhone, "cmd-c-settle", "comp-distinct-1",
            timestamp: t0.AddSeconds(10));
        var autoHold = coord.TryUpstreamAutoSettle(key, "inactivity_days");

        check(settledResult.Receipt.Outcome == M4CommandOutcome.Applied &&
              settledResult.Projection != null &&
              settledResult.Projection.ReviewedCompletionId == "comp-distinct-1" &&
              !settledResult.Projection.PendingReview &&
              settledResult.Projection.Group == M4ThreadGroup.NeedsAttention &&
              settledResult.Projection.AttentionReason == M4AttentionReason.ApprovalNeeded &&
              !autoHold.Allowed && autoHold.RefusalReasonCode == "pending_decision_hold",
            "b1 outstanding approval survives settling a distinct root completion on the same thread");

        // Resolving the approval finally moves the thread to Settled (no active work left).
        var resolved = coord.ResolveDecision(key, OwnerPhone, "cmd-c-approve", "dec-open-1", approved: true,
            timestamp: t0.AddSeconds(15));
        check(resolved.Receipt.Outcome == M4CommandOutcome.Applied &&
              resolved.Projection?.Group == M4ThreadGroup.Settled &&
              resolved.Projection.AttentionReason == null,
            "b1 resolving the remaining approval transitions thread to settled");

        // A denied decision stays visible for review rather than silently settling.
        coord.SubmitTurn(key, OwnerPhone, "cmd-c-turn2", "Second step", timestamp: t0.AddSeconds(20));
        coord.RecordDecisionRequested(key, OwnerDesktop, "cmd-c-dec2",
            M4AttentionReason.ApprovalNeeded, "dec-deny-2", "Approve destructive reset?", timestamp: t0.AddSeconds(21));
        var denied = coord.ResolveDecision(key, OwnerPhone, "cmd-c-deny", "dec-deny-2", approved: false,
            timestamp: t0.AddSeconds(25));
        check(denied.Receipt.Outcome == M4CommandOutcome.Applied &&
              denied.Projection?.Group == M4ThreadGroup.NeedsAttention &&
              denied.Projection.AttentionReason == M4AttentionReason.ReadyForReview &&
              denied.Projection.PendingReview,
            "b1 denying a decision keeps the denial visible in needs_attention for review");
    }

    internal static void VerifyAuthorizationDenialsUndoExpiryAndClientBinding(string root, Action<bool, string> check)
    {
        var t0 = new DateTimeOffset(2026, 12, 4, 18, 30, 0, TimeSpan.Zero);
        var key = new M4ThreadKey(EnvStudio, "thread-denial-expiry");
        var store = new M4ThreadStore(root, EnvStudio, OwnerAccount);
        var coord = new M4ThreadCoordinator(store, () => t0);
        coord.CreateOrBindThread(key, "F:/work/authorization", "Authorization and undo expiry",
            new M4ExecutionSegmentBinding("seg-auth", "inst-codex", M4HarnessKind.Codex, "codex-acct",
                M4SessionOwnership.Managed, "native-auth", "turn-auth-1", "codex-standard", 0, 0),
            startWorking: true, createdAt: t0);

        var revoked = coord.SubmitTurn(key, RevokedViewer, "cmd-denied-revoked", "should not reveal thread state",
            timestamp: t0.AddSeconds(1));
        var foreignActor = new M4ActorContext("acct-foreign", "client-foreign", "Foreign device", null, false);
        var foreign = coord.SubmitTurn(key, foreignActor, "cmd-denied-account", "should not reveal thread state",
            timestamp: t0.AddSeconds(2));
        var missing = coord.SubmitTurn(new M4ThreadKey(EnvStudio, "thread-does-not-exist"), foreignActor,
            "cmd-denied-missing", "should not reveal thread state", timestamp: t0.AddSeconds(3));
        check(revoked.Receipt is { Outcome: M4CommandOutcome.RejectedDenied, ReasonCode: "viewer_revoked",
                ResultingGroup: null, ResultingCursor: null } && revoked.Projection == null &&
              foreign.Receipt is { Outcome: M4CommandOutcome.RejectedDenied, ReasonCode: "account_mismatch",
                ResultingGroup: null, ResultingCursor: null } && foreign.Projection == null &&
              missing.Receipt.Outcome == foreign.Receipt.Outcome &&
              missing.Receipt.ReasonCode == foreign.Receipt.ReasonCode &&
              missing.Receipt.ReasonDetail == foreign.Receipt.ReasonDetail && missing.Projection == null,
            "b1 revoked-viewer and account-mismatch denials expose no projection, group, or cursor");

        coord.RecordCompletion(key, OwnerDesktop, "cmd-auth-completion",
            new M4CompletionRecord("comp-auth-expiry", key, "seg-auth", "turn-auth-1", true,
                M4TerminalStatus.Completed, t0.AddSeconds(5), "Ready for review", 1, 0, 1),
            timestamp: t0.AddSeconds(5));
        var settled = coord.MarkReviewedAndSettle(key, OwnerDesktop, "cmd-auth-settle", "comp-auth-expiry",
            settlementIdOverride: "stl-auth-expiry", timestamp: t0.AddSeconds(10));
        var cursorAtSettlement = settled.Receipt.ResultingCursor;
        var expiredUndo = coord.UndoSettlement(key, OwnerDesktop, "cmd-auth-expired-undo", "stl-auth-expiry",
            targetCompletionId: "comp-auth-expiry", timestamp: t0.AddSeconds(26));
        var persistedAfterExpiry = store.Find(key);
        check(expiredUndo.Receipt.Outcome == M4CommandOutcome.RejectedStale &&
              expiredUndo.Receipt.ReasonCode == "undo_expired" && !expiredUndo.Receipt.EffectApplied &&
              expiredUndo.Receipt.ResultingCursor == cursorAtSettlement &&
              persistedAfterExpiry is { CurrentCursor: var currentCursor,
                  ActiveSettlement: { UndoneAt: null }, ReviewedCompletionId: "comp-auth-expiry" } &&
              currentCursor == cursorAtSettlement,
            "b1 undo after its 15-second window is rejected as undo_expired with no state effect");

        var environmentRoot = Path.Combine(root, "environment-client-binding");
        var environments = new M4EnvironmentRegistry(environmentRoot);
        environments.EnrollHost(new M4EnrollHostRequest(
            EnvironmentId: EnvLaptop,
            FriendlyName: "Client binding host",
            OwnerAccountId: OwnerAccount,
            EnrollmentSecret: "client-binding-host-secret",
            EnrolledAt: t0));
        var registered = environments.RegisterViewer(new M4ViewerRegistrationRequest(
            EnvironmentId: EnvLaptop,
            AccountId: OwnerAccount,
            ClientId: OwnerDesktop.ClientId,
            DeviceLabel: OwnerDesktop.DeviceLabel,
            RequestedAt: t0.AddSeconds(1)));
        var authorized = environments.AuthorizeActor(EnvLaptop, OwnerAccount, OwnerDesktop.ClientId,
            OwnerDesktop.DeviceLabel, registered.RawViewerToken);
        var mismatched = environments.DispatchCommand(new M4CommandEnvelope(
            ContractVersion: M4ContractVersion.Current,
            CommandId: "cmd-client-mismatch",
            ThreadKey: new M4ThreadKey(EnvLaptop, "thread-client-binding"),
            Actor: authorized.Actor! with { ClientId = "client-spoofed" },
            Kind: M4CommandKind.SubmitTurn,
            IssuedAt: t0.AddSeconds(2)), "rcpt-client-mismatch");
        check(authorized.Allowed &&
              mismatched.Receipt is { Outcome: M4CommandOutcome.RejectedDenied, ReasonCode: "client_mismatch",
                  EffectApplied: false, ResultingGroup: null, ResultingCursor: null } &&
              mismatched.HostLastConfirmedAt is null,
            "b1 a viewer token cannot dispatch as another ClientId and the denial exposes no environment or thread state");
    }

    internal static void VerifyK0ReviewVectorsAgainstRealCoordinator(string root, string fixtureRoot,
        Action<bool, string> check, string? selectedCase = null)
    {
        foreach (var caseName in new[] { "active", "completion", "stale", "duplicate", "denied" }
                     .Where(name => selectedCase == null || name == selectedCase))
        {
            var path = Path.Combine(fixtureRoot, "review", $"{caseName}.json");
            var fixture = M4ContractJson.Deserialize<M4ContractFixture<M4ReviewScenarioInput, M4ReviewExpectation>>(
                File.ReadAllText(path));

            var caseDir = Path.Combine(root, caseName);
            var init = fixture.Input.InitialState;
            var seedStore = new M4ThreadStore(caseDir, init.ThreadKey.EnvironmentId, init.HostOwnerAccountId);
            var seedCoord = new M4ThreadCoordinator(seedStore);
            seedCoord.SeedFromReviewState(init, title: fixture.FixtureId);

            for (var i = 0; i < fixture.Input.Steps.Length; i++)
            {
                var step = fixture.Input.Steps[i];
                var expected = fixture.Expectation.StepExpectations[i];

                // Reopen from disk before EVERY step to prove durable persistence across restarts!
                var store = new M4ThreadStore(caseDir, init.ThreadKey.EnvironmentId, init.HostOwnerAccountId);
                var coord = new M4ThreadCoordinator(store, () => step.Timestamp);

                var res = step.ActionType switch
                {
                    "record_completion" => coord.RecordCompletion(
                        init.ThreadKey, step.Actor, step.CommandId, step.Completion!,
                        receiptIdOverride: step.GeneratedReceiptId, timestamp: step.Timestamp),
                    "update_read_position" => coord.UpdateReadPosition(
                        init.ThreadKey, step.Actor, step.CommandId, step.NewReadSequence ?? 0L,
                        receiptIdOverride: step.GeneratedReceiptId, timestamp: step.Timestamp),
                    "mark_reviewed_and_settle" => coord.MarkReviewedAndSettle(
                        init.ThreadKey, step.Actor, step.CommandId, step.TargetCompletionId ?? string.Empty,
                        receiptIdOverride: step.GeneratedReceiptId, settlementIdOverride: step.GeneratedSettlementId,
                        timestamp: step.Timestamp),
                    "undo_settlement" => coord.UndoSettlement(
                        init.ThreadKey, step.Actor, step.CommandId, step.TargetSettlementId ?? string.Empty,
                        targetCompletionId: step.TargetCompletionId,
                        receiptIdOverride: step.GeneratedReceiptId, timestamp: step.Timestamp),
                    "request_changes" => coord.RequestChanges(
                        init.ThreadKey, step.Actor, step.CommandId, step.FollowUpPrompt ?? string.Empty,
                        receiptIdOverride: step.GeneratedReceiptId, timestamp: step.Timestamp),
                    _ => throw new InvalidDataException($"Unknown review actionType: {step.ActionType}")
                };

                var matches = res.Projection == null
                    ? res.Receipt.Outcome == expected.Outcome &&
                      res.Receipt.Deduplicated == expected.Deduplicated &&
                      res.Receipt.EffectApplied == expected.EffectApplied &&
                      res.RestartsNativeWork == expected.RestartsNativeWork &&
                      res.Receipt.ReceiptId == expected.ExpectedReceiptId &&
                      res.Receipt.ReasonCode == expected.ReasonCode &&
                      res.Receipt.ResultingGroup == null && res.Receipt.ResultingCursor == null
                    : M4CanonicalJson.Serialize(new M4ReviewStepExpectation(
                        StepId: step.StepId,
                        Outcome: res.Receipt.Outcome,
                        Deduplicated: res.Receipt.Deduplicated,
                        EffectApplied: res.Receipt.EffectApplied,
                        ResultingGroup: res.Projection.Group,
                        ResultingAttentionReason: res.Projection.AttentionReason,
                        ResultingPendingReview: res.Projection.PendingReview,
                        ResultingPendingReviewCount: res.Projection.PendingReviewCount,
                        ResultingReviewedCompletionId: res.Projection.ReviewedCompletionId,
                        RestartsNativeWork: res.RestartsNativeWork,
                        ExpectedReceiptId: res.Receipt.ReceiptId,
                        ReasonCode: res.Receipt.ReasonCode)) == M4CanonicalJson.Serialize(expected);

                check(matches,
                    $"b1 K0 review vector passes on persisted coordinator: review/{caseName}#{step.StepId}");
            }
        }
    }

    internal static void VerifyK0IdempotencyVectorsAgainstRealCoordinator(string root, string fixtureRoot,
        Action<bool, string> check, string? selectedCase = null)
    {
        foreach (var caseName in new[] { "active", "completion", "stale", "duplicate", "denied" }
                     .Where(name => selectedCase == null || name == selectedCase))
        {
            var path = Path.Combine(fixtureRoot, "idempotency", $"{caseName}.json");
            var fixture = M4ContractJson.Deserialize<M4ContractFixture<M4IdempotencyScenarioInput, M4IdempotencyExpectation>>(
                File.ReadAllText(path));

            var input = fixture.Input;
            var cmd = input.IncomingCommand;
            var expected = fixture.Expectation;
            var caseDir = Path.Combine(root, caseName);
            var store = new M4ThreadStore(caseDir, cmd.ThreadKey.EnvironmentId, input.HostOwnerAccountId);
            var coord = new M4ThreadCoordinator(store, () => cmd.IssuedAt);

            // The input contains a simplified current group and the live pending decision, while the
            // persisted projector derives its own group from the actual pending-decision record.
            // In particular, the stale vector says currentGroup=Working but names dec-0007 as live
            // and sends a delayed command for dec-0005. Seed the live decision; never infer pre-state
            // from the expected post-command group.
            var approvals = input.CurrentPendingDecisionId is { } currentDecision
                ? new[] { currentDecision }
                : Array.Empty<string>();
            var seedState = new M4ThreadReviewState(
                ThreadKey: cmd.ThreadKey,
                HostOwnerAccountId: input.HostOwnerAccountId,
                ActiveWorkRunning: input.CurrentGroup == M4ThreadGroup.Working || input.CurrentPendingDecisionId != null,
                PendingApprovalIds: approvals,
                PendingQuestionIds: [],
                PendingRecoveryDecisionIds: [],
                RecordedCompletions: [],
                CurrentCursor: input.CurrentCursor,
                SettledReceipts: input.SettledReceipts,
                LatestRootCompletionId: input.CurrentLatestCompletionId,
                ReviewedCompletionId: input.CurrentLatestCompletionId != null &&
                    (input.CurrentGroup != M4ThreadGroup.NeedsAttention || input.CurrentPendingDecisionId != null)
                    ? input.CurrentLatestCompletionId
                    : null);

            coord.SeedFromReviewState(seedState, title: fixture.FixtureId);

            // Reopen from disk before dispatching the incoming command.
            var reopenedCoord = new M4ThreadCoordinator(
                new M4ThreadStore(caseDir, cmd.ThreadKey.EnvironmentId, input.HostOwnerAccountId),
                () => cmd.IssuedAt);
            var beforeThread = reopenedCoord.GetThread(cmd.ThreadKey, cmd.Actor)!;
            var beforeProjection = reopenedCoord.GetProjection(cmd.ThreadKey, cmd.Actor)!;
            var res = reopenedCoord.ExecuteCommand(cmd, receiptIdOverride: input.NextGeneratedReceiptId);

            if (caseName == "stale")
            {
                check(input.CurrentGroup == M4ThreadGroup.Working && input.CurrentPendingDecisionId == "dec-0007" &&
                      cmd.ExpectedDecisionId == "dec-0005" && beforeProjection.Group == M4ThreadGroup.NeedsAttention &&
                      beforeProjection.AttentionReason == M4AttentionReason.ApprovalNeeded,
                    "persisted stale-decision setup keeps the K0 Working input while projecting live dec-0007 as Needs attention");
                var afterCoord = new M4ThreadCoordinator(
                    new M4ThreadStore(caseDir, cmd.ThreadKey.EnvironmentId, input.HostOwnerAccountId),
                    () => cmd.IssuedAt);
                var afterThread = afterCoord.GetThread(cmd.ThreadKey, cmd.Actor)!;
                var afterProjection = afterCoord.GetProjection(cmd.ThreadKey, cmd.Actor)!;
                check(res.Receipt is { Outcome: M4CommandOutcome.RejectedStale, ReceiptId: "rcpt-2101-x",
                          ReasonCode: "stale_fence", EffectApplied: false, ResultingCursor: 58,
                          ResultingGroup: M4ThreadGroup.NeedsAttention } &&
                      afterProjection.Group == beforeProjection.Group &&
                      afterThread.CurrentCursor == beforeThread.CurrentCursor &&
                      afterThread.PendingApprovalIds.SequenceEqual(["dec-0007"]) &&
                      afterThread.SettledReceipts.SequenceEqual(beforeThread.SettledReceipts) &&
                      afterThread.SettledReceipts.All(receipt => receipt.CommandId != cmd.CommandId),
                    "persisted stale decision preserves the live decision, cursor and receipt ledger while returning its fenced receipt");
            }

            var expectedPersistedGroup = caseName == "stale"
                ? M4ThreadGroup.NeedsAttention
                : expected.ResultingGroup;
            check(res.Receipt.Outcome == expected.Outcome &&
                  res.Receipt.ReceiptId == expected.ExpectedReceiptId &&
                  res.Receipt.Deduplicated == expected.Deduplicated &&
                  res.Receipt.EffectApplied == expected.EffectApplied &&
                  (res.Receipt.Outcome == M4CommandOutcome.RejectedDenied
                      ? res.Projection == null && res.Receipt.ResultingGroup == null && res.Receipt.ResultingCursor == null
                      : res.Receipt.ResultingGroup == expectedPersistedGroup &&
                        res.Receipt.ResultingCursor == expected.ResultingCursor) &&
                  res.Receipt.ReasonCode == expected.ReasonCode,
                $"b1 K0 idempotency vector passes on persisted coordinator: idempotency/{caseName}");
        }
    }

    internal static void VerifyK0CursorVectorsAgainstRealCoordinator(string root, string fixtureRoot,
        Action<bool, string> check, string? selectedCase = null)
    {
        foreach (var caseName in new[] { "active", "completion", "stale", "duplicate", "denied" }
                     .Where(name => selectedCase == null || name == selectedCase))
        {
            var path = Path.Combine(fixtureRoot, "cursor", $"{caseName}.json");
            var fixture = M4ContractJson.Deserialize<M4ContractFixture<M4CursorScenarioInput, M4CursorExpectation>>(
                File.ReadAllText(path));

            var input = fixture.Input;
            var key = input.Request.ThreadKey;
            var caseDir = Path.Combine(root, caseName);
            var store = new M4ThreadStore(caseDir, key.EnvironmentId, input.HostOwnerAccountId);
            var coord = new M4ThreadCoordinator(store);

            var targetEvents = input.HostEvents.Where(e => e.ThreadKey == key).ToArray();
            var seedState = new M4ThreadReviewState(
                ThreadKey: key,
                HostOwnerAccountId: input.HostOwnerAccountId,
                ActiveWorkRunning: true,
                PendingApprovalIds: [],
                PendingQuestionIds: [],
                PendingRecoveryDecisionIds: [],
                RecordedCompletions: [],
                CurrentCursor: input.LatestSequence,
                SettledReceipts: [],
                ReadPosition: input.ReadPosition);

            coord.SeedFromReviewState(
                seedState,
                title: fixture.FixtureId,
                events: targetEvents,
                earliestAvailableSequence: input.EarliestAvailableSequence);

            // Also seed any secondary thread present in HostEvents to verify strict cross-thread isolation.
            foreach (var otherKey in input.HostEvents.Select(e => e.ThreadKey).Where(k => k != key).Distinct())
            {
                var otherEvents = input.HostEvents.Where(e => e.ThreadKey == otherKey).ToArray();
                coord.SeedFromReviewState(
                    seedState with { ThreadKey = otherKey, CurrentCursor = otherEvents.Max(e => e.Sequence), ReadPosition = null },
                    title: "Other thread",
                    events: otherEvents,
                    earliestAvailableSequence: otherEvents.Min(e => e.Sequence));
            }

            var reopened = new M4ThreadCoordinator(new M4ThreadStore(caseDir, key.EnvironmentId, input.HostOwnerAccountId));
            var resp = reopened.ReplayEvents(input.Request);
            var exp = fixture.Expectation;

            check(resp.Status == exp.Status &&
                  resp.GapDetected == exp.GapDetected &&
                  (resp.ResyncRequest != null) == exp.ResyncRequested &&
                  resp.Events.Length == exp.FreshEventsAppliedCount &&
                  resp.Events.Select(e => e.Sequence).SequenceEqual(exp.ExpectedFreshSequences) &&
                  resp.NextCursor == exp.ExpectedNextCursor &&
                  resp.DenialReasonCode == exp.DenialReasonCode,
                $"b1 K0 cursor vector passes on persisted coordinator: cursor/{caseName}");
        }
    }

    internal static void VerifyPostRestartDuplicateAndStaleRace(string root, Action<bool, string> check)
    {
        var t0 = new DateTimeOffset(2026, 12, 4, 19, 0, 0, TimeSpan.Zero);
        var key = new M4ThreadKey(EnvStudio, "thread-race");
        var coord1 = new M4ThreadCoordinator(new M4ThreadStore(root, EnvStudio, OwnerAccount), () => t0);

        coord1.CreateOrBindThread(key, "F:/work/race", "Race thread",
            new M4ExecutionSegmentBinding("seg-race", "inst-codex", M4HarnessKind.Codex, "codex-acct",
                M4SessionOwnership.Managed, "native-race", "turn-1", "codex-standard", 0, 0),
            startWorking: true, createdAt: t0);

        coord1.RecordCompletion(key, OwnerDesktop, "cmd-r-c1",
            new M4CompletionRecord("comp-race-1", key, "seg-race", "turn-1", true, M4TerminalStatus.Completed,
                t0.AddSeconds(5), "First completion", 1, 0, 1),
            timestamp: t0.AddSeconds(5));

        var settled1 = coord1.MarkReviewedAndSettle(key, OwnerPhone, "cmd-race-settle-1", "comp-race-1",
            receiptIdOverride: "rcpt-race-1", settlementIdOverride: "stl-race-1", timestamp: t0.AddSeconds(10));
        var cursorAfterSettle = settled1.Receipt.ResultingCursor;

        // Reopen from disk and replay the exact same commandId -> MUST return identical receiptId with zero second effect.
        var coord2 = new M4ThreadCoordinator(new M4ThreadStore(root, EnvStudio, OwnerAccount), () => t0.AddSeconds(12));
        var replayed = coord2.MarkReviewedAndSettle(key, OwnerPhone, "cmd-race-settle-1", "comp-race-1",
            receiptIdOverride: "rcpt-race-unused", settlementIdOverride: "stl-unused", timestamp: t0.AddSeconds(12));

        check(replayed.Receipt.Outcome == M4CommandOutcome.Replayed &&
              replayed.Receipt.ReceiptId == "rcpt-race-1" &&
              replayed.Receipt.Deduplicated &&
              !replayed.Receipt.EffectApplied &&
              replayed.Receipt.ResultingCursor == cursorAfterSettle,
            "b1 duplicate command retry across restart replays identical persisted receipt with no second effect");

        // Second completion arrives; delayed click for comp-race-1 MUST NOT clear comp-race-2.
        coord2.RecordCompletion(key, OwnerDesktop, "cmd-r-c2",
            new M4CompletionRecord("comp-race-2", key, "seg-race", "turn-2", true, M4TerminalStatus.Completed,
                t0.AddSeconds(20), "Newer completion", 2, 0, 10),
            timestamp: t0.AddSeconds(20));

        var staleAttempt = coord2.MarkReviewedAndSettle(key, OwnerDesktop, "cmd-race-stale-old", "comp-race-1",
            timestamp: t0.AddSeconds(25));
        check(staleAttempt.Receipt.Outcome == M4CommandOutcome.RejectedStale &&
              staleAttempt.Receipt.ReasonCode == "stale_completion_id" &&
              !staleAttempt.Receipt.EffectApplied &&
              staleAttempt.Projection != null &&
              staleAttempt.Projection.Group == M4ThreadGroup.NeedsAttention &&
              staleAttempt.Projection.AttentionReason == M4AttentionReason.ReadyForReview &&
              staleAttempt.Projection.PendingReview &&
              staleAttempt.Projection.LatestRootCompletionId == "comp-race-2" &&
              staleAttempt.Projection.ReviewedCompletionId == "comp-race-1",
            "b1 stale review for older completion rejected and newer completion remains ready_for_review");
    }

    private static (Guid Run1Id, Guid Run2Id, Guid Run3Id) SeedLegacyJournal(string journalDir, bool completeActiveRun)
    {
        Directory.CreateDirectory(journalDir);
        var routeA = new ModelRoute("codex-main", "codex-standard");
        var routeB = new ModelRoute("claude-main", "claude-sonnet");
        var projectA = new ProjectContext(Path.Combine(journalDir, "repo-alpha"), new string('1', 40), false);
        var projectB = new ProjectContext(Path.Combine(journalDir, "repo-beta"), new string('2', 40), false);

        var journal = new FixtureJournal(journalDir, coding: true);
        journal.SetCatalog([routeA, routeB]);
        journal.SaveWorkflow("wf-alpha",
            [new PlannedTask("t1", "Build alpha", [], "Alpha passes.")],
            new TokenBudget(20_000, 100), planner: routeA, worker: routeA, reviewer: routeA);
        journal.SaveWorkflow("wf-beta",
            [new PlannedTask("t1", "Build beta", [], "Beta passes.")],
            new TokenBudget(20_000, 100), planner: routeB, worker: routeB, reviewer: routeB);

        journal.Execute(new(Guid.NewGuid(), "", SelectProject: new(projectA.Root, "HEAD")), projectA);
        var run1 = journal.StartWorkflow("wf-alpha");
        journal.RecordCodingEvent("alpha progress");
        journal.RecordCodingEvent("alpha completed", terminal: true);

        journal.Execute(new(Guid.NewGuid(), "", SelectProject: new(projectB.Root, "HEAD")), projectB);
        var run2 = journal.StartWorkflow("wf-beta");
        journal.RecordCodingEvent("beta progress");
        journal.RecordCodingEvent("beta completed", terminal: true);

        var run3 = journal.StartWorkflow("wf-alpha");
        journal.RecordCodingEvent("run3 progress");
        if (completeActiveRun)
        {
            journal.RecordCodingEvent("run3 completed", terminal: true);
        }

        return (run1.Id, run2.Id, run3.Id);
    }

    private static string ResolveRepoRoot(string? explicitRoot)
    {
        if (!string.IsNullOrWhiteSpace(explicitRoot))
        {
            var full = Path.GetFullPath(explicitRoot);
            if (Directory.Exists(Path.Combine(full, "tests", "fixtures", "m4", "contracts")))
                return full;
            throw new DirectoryNotFoundException($"Could not locate M4 fixtures under '{full}'.");
        }

        foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            var dir = new DirectoryInfo(start);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "tests", "fixtures", "m4", "contracts")))
                    return dir.FullName;
                dir = dir.Parent;
            }
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing tests/fixtures/m4/contracts.");
    }

    private static string FileSha256(string path) =>
        Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
}
