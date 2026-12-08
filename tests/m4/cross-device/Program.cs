using System.Text.Json;
using Harness.Coordinator.M4.Reading;
using Harness.Coordinator.M4.Threads;
using Harness.Core;
using Harness.Core.M4.Contracts;
using Harness.Infrastructure.M4.Reading;
using Harness.Infrastructure.M4.Threads;

var repoRoot = args.Length > 0 ? Path.GetFullPath(args[0]) : FindRepoRoot();
var fixturePath = Path.Combine(repoRoot, "tests", "m4", "cross-device", "desktop-two-route.fixture.json");
using var fixture = JsonDocument.Parse(File.ReadAllText(fixturePath));
var root = fixture.RootElement;
var routes = root.GetProperty("routes");
var codex = ReadRoute(routes.GetProperty("codex"));
var deepseek = ReadRoute(routes.GetProperty("deepseek"));
var ownerAccount = root.GetProperty("ownerAccountId").GetString()!;
var foreignAccount = root.GetProperty("foreignAccountId").GetString()!;
var expected = root.GetProperty("expectations");
var environmentId = codex.EnvironmentId;

if (root.GetProperty("contractVersion").GetString() != "M4/1" ||
    root.GetProperty("evidenceScope").GetString() != "offline-fixture-only" ||
    codex.EnvironmentId != deepseek.EnvironmentId)
    throw new InvalidOperationException("Fixture contract/scope/environment mismatch.");

var checks = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException($"FAIL {name}");
    checks++;
    Console.WriteLine($"PASS {name}");
}

var now = new DateTimeOffset(2026, 12, 6, 0, 0, 0, TimeSpan.Zero);
var temporaryRoot = Path.Combine(Path.GetTempPath(), $"m4-e1-01-{Guid.NewGuid():N}");
Directory.CreateDirectory(temporaryRoot);

try
{
    var owner = new M4ActorContext(ownerAccount, "client-desktop-shell", "Studio PC", "vtok-owner", false);
    var foreign = new M4ActorContext(foreignAccount, "client-foreign", "Other PC", "vtok-foreign", false);
    var store = new M4ThreadStore(temporaryRoot, environmentId, ownerAccount);
    var coordinator = new M4ThreadCoordinator(store, () => now, () => Guid.NewGuid().ToString("N"));
    var codexKey = new M4ThreadKey(codex.EnvironmentId, codex.LocalThreadId);
    var deepseekKey = new M4ThreadKey(deepseek.EnvironmentId, deepseek.LocalThreadId);

    var codexSegment = new M4ExecutionSegmentBinding(
        "seg-codex-e1", codex.HarnessInstanceId, M4HarnessKind.Codex, codex.AccountRef,
        M4SessionOwnership.Managed, codex.NativeSessionId, null, "codex-standard", 0, 0);
    var deepseekSegment = new M4ExecutionSegmentBinding(
        "seg-dsh-e1", deepseek.HarnessInstanceId, M4HarnessKind.DeepSeekHarness, deepseek.AccountRef,
        M4SessionOwnership.Managed, deepseek.NativeSessionId, null, "deepseek-v4-flash", 0, 0);
    coordinator.CreateOrBindThread(codexKey, "F:/fixture/codex", "Codex review route", codexSegment, createdAt: now);
    coordinator.CreateOrBindThread(deepseekKey, "F:/fixture/deepseek", "DeepSeek approval route", deepseekSegment, createdAt: now);

    // Submit through two distinct route bindings at once. RestartsNativeWork is the host's
    // dispatch signal; the fixture counts each accepted dispatch exactly once.
    var submitted = await Task.WhenAll(
        Task.Run(() => coordinator.SubmitTurn(codexKey, owner, codex.CommandId, codex.Prompt,
            nativeTurnId: codex.NativeTurnId, effectiveModelId: "codex-standard", timestamp: now.AddSeconds(1))),
        Task.Run(() => coordinator.SubmitTurn(deepseekKey, owner, deepseek.CommandId, deepseek.Prompt,
            nativeTurnId: deepseek.NativeTurnId, effectiveModelId: "deepseek-v4-flash", timestamp: now.AddSeconds(1))));
    var codexSubmit = submitted[0];
    var deepseekSubmit = submitted[1];
    var codexNativeDispatches = codexSubmit.RestartsNativeWork ? 1 : 0;
    var deepseekNativeDispatches = deepseekSubmit.RestartsNativeWork ? 1 : 0;
    Check(codexSubmit.Receipt.Outcome == M4CommandOutcome.Applied &&
          deepseekSubmit.Receipt.Outcome == M4CommandOutcome.Applied &&
          codexSubmit.Projection?.Group == M4ThreadGroup.Working &&
          deepseekSubmit.Projection?.Group == M4ThreadGroup.Working,
        "M4 host accepts both route commands concurrently into independent working threads");

    // The native command was accepted, but the desktop client disconnects before it sees the host receipt.
    // Reopen the durable host sidecar and replay the same command ID instead of redispatching it.
    var reconnectedStore = new M4ThreadStore(temporaryRoot, environmentId, ownerAccount);
    var reconnected = new M4ThreadCoordinator(reconnectedStore, () => now.AddSeconds(2), () => Guid.NewGuid().ToString("N"));
    var codexReplay = reconnected.SubmitTurn(codexKey, owner, codex.CommandId, codex.Prompt,
        nativeTurnId: codex.NativeTurnId, effectiveModelId: "codex-standard", timestamp: now.AddSeconds(2));
    if (codexReplay.RestartsNativeWork) codexNativeDispatches++;
    Check(codexReplay.Receipt.Outcome == M4CommandOutcome.Replayed &&
          codexReplay.Receipt.ReceiptId == codexSubmit.Receipt.ReceiptId &&
          !codexReplay.Receipt.EffectApplied && !codexReplay.RestartsNativeWork &&
          codexNativeDispatches == expected.GetProperty("codexAcceptedSends").GetInt32(),
        "reconnect after uncertain acknowledgement replays the original Codex receipt without a second dispatch");

    var decision = reconnected.RecordDecisionRequested(deepseekKey, owner, "cmd-record-dsh-decision-01",
        M4AttentionReason.ApprovalNeeded, deepseek.DecisionId!, "Approve the DeepSeek release step?",
        timestamp: now.AddSeconds(3));
    var completion = reconnected.RecordCompletion(codexKey, owner, "cmd-record-codex-completion-01",
        new M4CompletionRecord(codex.CompletionId!, codexKey, codexSegment.SegmentId, codex.NativeTurnId, true,
            M4TerminalStatus.Completed, now.AddSeconds(4), "Codex release summary is ready.", 2, 1, 2),
        timestamp: now.AddSeconds(4));
    Check(decision.Projection?.Group == M4ThreadGroup.NeedsAttention &&
          decision.Projection.AttentionReason == M4AttentionReason.ApprovalNeeded &&
          completion.Projection?.Group == M4ThreadGroup.NeedsAttention &&
          completion.Projection.AttentionReason == M4AttentionReason.ReadyForReview,
        "DeepSeek approval and Codex completion project to their own recipients");

    // Restart both coordinators after the decision and result reached durable storage.
    var durableStore = new M4ThreadStore(temporaryRoot, environmentId, ownerAccount);
    var durable = new M4ThreadCoordinator(durableStore, () => now.AddSeconds(5), () => Guid.NewGuid().ToString("N"));
    var codexStored = durableStore.Find(codexKey)!;
    var deepseekStored = durableStore.Find(deepseekKey)!;
    Check(codexStored.Identity.ActiveSegment.HarnessKind == M4HarnessKind.Codex &&
          codexStored.Identity.ActiveSegment.NativeSessionId == codex.NativeSessionId &&
          deepseekStored.Identity.ActiveSegment.HarnessKind == M4HarnessKind.DeepSeekHarness &&
          deepseekStored.Identity.ActiveSegment.NativeSessionId == deepseek.NativeSessionId &&
          codexStored.Identity.ActiveSegment.AccountRef == codex.AccountRef &&
          deepseekStored.Identity.ActiveSegment.AccountRef == deepseek.AccountRef,
        "reconnect preserves each original harness, provider profile, native session, and thread binding");

    var codexReplayEvents = durable.ReplayEvents(new M4CursorReplayRequest(codexKey, owner, ClientLastSequence: 0));
    var deepseekReplayEvents = durable.ReplayEvents(new M4CursorReplayRequest(deepseekKey, owner, ClientLastSequence: 0));
    Check(codexReplayEvents.Status == M4ReplayStatus.Ok && codexReplayEvents.Events.Length > 0 &&
          codexReplayEvents.Events.All(e => e.ThreadKey == codexKey) &&
          deepseekReplayEvents.Status == M4ReplayStatus.Ok && deepseekReplayEvents.Events.Length > 0 &&
          deepseekReplayEvents.Events.All(e => e.ThreadKey == deepseekKey),
        "cursor replay after reconnect returns events only for the original thread");

    var wrongThreadDecision = durable.ResolveDecision(codexKey, owner, "cmd-cross-thread-decision-01",
        deepseek.DecisionId!, approved: true, timestamp: now.AddSeconds(6));
    Check(wrongThreadDecision.Receipt.Outcome == M4CommandOutcome.RejectedStale &&
          !wrongThreadDecision.Receipt.EffectApplied &&
          durableStore.Find(deepseekKey)!.PendingApprovalIds.Contains(deepseek.DecisionId!),
        "a decision command sent to the Codex thread cannot affect the DeepSeek recipient");

    var foreignSettle = durable.MarkReviewedAndSettle(codexKey, foreign, "cmd-foreign-review-01",
        codex.CompletionId!, timestamp: now.AddSeconds(7));
    Check(foreignSettle.Receipt.Outcome == M4CommandOutcome.RejectedDenied &&
          !foreignSettle.Receipt.EffectApplied &&
          durable.GetProjection(codexKey, owner)?.PendingReview == true,
        "a different account cannot acknowledge the Codex result");

    var approveDeepSeek = durable.ResolveDecision(deepseekKey, owner, "cmd-approve-dsh-01",
        deepseek.DecisionId!, approved: true, timestamp: now.AddSeconds(8));
    Check(approveDeepSeek.Receipt.Outcome == M4CommandOutcome.Applied &&
          !durableStore.Find(deepseekKey)!.PendingApprovalIds.Contains(deepseek.DecisionId!),
        "the DeepSeek decision is handled on its own route and thread");

    var readingStore = new M4ReadingStore(temporaryRoot, ownerAccount);
    var reading = new M4ReadingCoordinator(durable, readingStore, () => now.AddSeconds(9), () => Guid.NewGuid().ToString("N"));
    var acknowledged = reading.SettleReview(codexKey, owner, "cmd-review-codex-once-01",
        codex.CompletionId!, timestamp: now.AddSeconds(9));
    var cursorAfterAcknowledgement = durableStore.Find(codexKey)!.CurrentCursor;
    var duplicateAcknowledgement = reading.SettleReview(codexKey, owner, "cmd-review-codex-once-01",
        codex.CompletionId!, timestamp: now.AddSeconds(10));
    Check(acknowledged.Receipt.Outcome == M4CommandOutcome.Applied &&
          duplicateAcknowledgement.Receipt.Outcome == M4CommandOutcome.Replayed &&
          duplicateAcknowledgement.Receipt.ReceiptId == acknowledged.Receipt.ReceiptId &&
          duplicateAcknowledgement.SettlementId == acknowledged.SettlementId &&
          !duplicateAcknowledgement.Receipt.EffectApplied &&
          durableStore.Find(codexKey)!.CurrentCursor == cursorAfterAcknowledgement &&
          durable.GetProjection(codexKey, owner)?.ReviewedCompletionId == expected.GetProperty("codexReviewCompletionId").GetString(),
        "review acknowledgement replays once with the same receipt and no cursor or state mutation");

    Check(durableStore.Find(codexKey)!.Identity.OwnerAccountId == ownerAccount &&
          durableStore.Find(deepseekKey)!.Identity.OwnerAccountId == ownerAccount &&
          codex.AccountRef != deepseek.AccountRef &&
          codexNativeDispatches == expected.GetProperty("codexAcceptedSends").GetInt32() &&
          deepseekNativeDispatches == expected.GetProperty("deepseekAcceptedSends").GetInt32(),
        "host account ownership stays common while provider profiles and accepted sends remain separate");

    Console.WriteLine($"\n{checks}/{checks} E1/01 M4 host fixture checks passed");
}
finally
{
    try { Directory.Delete(temporaryRoot, recursive: true); } catch { }
}

static (string HarnessKind, string HarnessInstanceId, string AccountRef, string EnvironmentId,
    string LocalThreadId, string NativeSessionId, string NativeTurnId, string CommandId,
    string Prompt, string? CompletionId, string? DecisionId) ReadRoute(JsonElement route) => (
    route.GetProperty("harnessKind").GetString()!,
    route.GetProperty("harnessInstanceId").GetString()!,
    route.GetProperty("accountRef").GetString()!,
    route.GetProperty("environmentId").GetString()!,
    route.GetProperty("localThreadId").GetString()!,
    route.GetProperty("nativeSessionId").GetString()!,
    route.GetProperty("nativeTurnId").GetString()!,
    route.GetProperty("commandId").GetString()!,
    route.GetProperty("prompt").GetString()!,
    route.GetProperty("completionId").ValueKind == JsonValueKind.Null ? null : route.GetProperty("completionId").GetString(),
    route.GetProperty("decisionId").ValueKind == JsonValueKind.Null ? null : route.GetProperty("decisionId").GetString());

static string FindRepoRoot()
{
    for (var path = new DirectoryInfo(Environment.CurrentDirectory); path != null; path = path.Parent)
        if (File.Exists(Path.Combine(path.FullName, "docs", "MILESTONE-4-RUNBOOK.md"))) return path.FullName;
    throw new DirectoryNotFoundException("Could not locate the Frankenstein Harness repo root.");
}
