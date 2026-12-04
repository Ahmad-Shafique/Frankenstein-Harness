/**
 * D2 offline vector runner for the Claude driver binding (plain Node, node:assert only;
 * D1 runner pattern). Exercises identifiers, capabilities, cursor, idempotency,
 * resume-by-native-session-id, permission decisions and the interrupt path against the
 * scripted claude-agent-sdk transport — no auth, no real process.
 *
 * Run: node run-vector-tests.mjs
 */

import assert from "node:assert";
import { ClaudeDriverAdapter } from "./src/driver.ts";
import { applyCommandEnvelope } from "./src/mapping.ts";
import { ScriptedClaudeTransport } from "./src/transport.ts";

let passed = 0;
const failures = [];

async function check(name, fn) {
  try {
    await fn();
    passed += 1;
    console.log(`PASS ${name}`);
  } catch (error) {
    failures.push({ name, error });
    console.log(`FAIL ${name}: ${error.message}`);
  }
}

const ENV = "env-claude-d2";
const INSTANCE = "inst-claude-d1";
const CONFIG_DIR = "F:/probe/claude-d2-config";
const ACTOR = { accountId: "acct-owner", clientId: "client-tests", deviceLabel: "Studio PC" };

function makeOptions() {
  return { harnessInstanceId: INSTANCE, environmentId: ENV, configDir: CONFIG_DIR };
}

function makeAdapter(transport) {
  return new ClaudeDriverAdapter(makeOptions(), transport ?? new ScriptedClaudeTransport({ sessionSeed: 4100 }));
}

await check("identifiers: resolution binds the native session id and instance scope key", () => {
  const driver = makeAdapter();
  const threadKey = { environmentId: ENV, localThreadId: "thread-0001" };
  const input = {
    hosts: [
      { environmentId: ENV, friendlyName: "Studio PC", disambiguator: null, displayLabel: "Studio PC", isCurrentDevice: true, ownerAccountId: ACTOR.accountId, connectionStatus: "online" },
      { environmentId: `${ENV}-b`, friendlyName: "Studio PC", disambiguator: null, displayLabel: "Studio PC", isCurrentDevice: false, ownerAccountId: ACTOR.accountId, connectionStatus: "online" },
    ],
    threads: [
      {
        threadKey, title: "Billing export", ownerAccountId: ACTOR.accountId,
        activeSegment: { harnessInstanceId: INSTANCE, nativeSessionId: "native-claude-s-0001", nativeTurnId: "native-claude-t-0001", sessionOwnership: "managed" },
        priorSegments: null,
      },
    ],
    requestingActor: { accountId: ACTOR.accountId },
    targetThreadKey: threadKey,
    renameEvent: null,
  };
  const resolved = driver.resolveIdentity(input);
  assert.equal(resolved.accessAllowed, true);
  assert.equal(resolved.resolvedNativeSessionId, "native-claude-s-0001");
  assert.equal(resolved.resolvedScopeKey, `${INSTANCE}:native-claude-s-0001`, "scope key is instance-scoped");
  assert.equal(resolved.resolvedHarnessInstanceId, INSTANCE);
  assert.equal(resolved.threadKeysDistinct, true);
  // Duplicate friendly names disambiguate with the environmentId tail.
  assert.match(resolved.expectedDisplayLabels[0], /Studio PC \(.+\)$/);
  // A rename touches labels only; ids still resolve.
  const renamed = driver.resolveIdentity({ ...input, renameEvent: { environmentId: ENV, newFriendlyName: "Render Box" } });
  assert.equal(renamed.renamePreservesIds, true);
  assert.equal(renamed.resolvedNativeSessionId, "native-claude-s-0001");
  // Cross-account and revoked viewers are refused before any native id resolves.
  const other = driver.resolveIdentity({ ...input, requestingActor: { accountId: "acct-other" } });
  assert.equal(other.accessAllowed, false);
  assert.equal(other.denialReasonCode, "cross_account_denied");
  assert.equal(other.resolvedNativeSessionId, null);
  const revoked = driver.resolveIdentity({ ...input, requestingActor: { accountId: ACTOR.accountId, viewerRevoked: true } });
  assert.equal(revoked.accessAllowed, false);
  assert.equal(revoked.denialReasonCode, "viewer_revoked");
});

await check("capabilities: descriptor hides no reason and route selection never substitutes silently", () => {
  const driver = makeAdapter();
  const instance = driver.describeInstance();
  assert.equal(instance.harnessKind, "claude_code");
  assert.equal(instance.bridgeStatus, "ready");
  const bad = instance.capabilities.filter((c) => c.status === "unavailable" && !c.reason);
  assert.equal(bad.length, 0, "unavailable capabilities carry reasons");
  const handoff = instance.capabilities.find((c) => c.capability === "cross_harness_handoff");
  assert.equal(handoff.status, "unavailable");
  assert.ok(handoff.reason && handoff.reason.length > 0);

  const request = {
    threadKey: { environmentId: ENV, localThreadId: "thread-0001" },
    actor: { accountId: ACTOR.accountId, clientId: "client-tests", deviceLabel: "Studio PC" },
    targetHarnessInstanceId: INSTANCE,
    targetModelId: "claude-sonnet",
    requiredCapability: "submit_turn",
  };
  const accepted = driver.selectRoute([instance], request);
  assert.equal(accepted.selectionAccepted, true);
  assert.equal(accepted.silentSubstitutionAllowed, false);
  assert.equal(accepted.draftPreserved, true);
  // A model outside this instance's catalog is refused, not substituted.
  const unknownModel = driver.selectRoute([instance], { ...request, targetModelId: "claude-nonexistent" });
  assert.equal(unknownModel.selectionAccepted, false);
  assert.equal(unknownModel.rejectionReasonCode, "model_not_in_catalog");
  // A cancelled mid-run switch keeps the in-flight recipient.
  const cancelled = driver.selectRoute([instance], { ...request, userCancelledSwitch: true, hasInFlightTurn: true });
  assert.equal(cancelled.selectionAccepted, false);
  assert.equal(cancelled.rejectionReasonCode, "switch_cancelled");
  assert.equal(cancelled.inFlightRecipientUnchanged, true);
  // A revoked viewer cannot route at all.
  const revoked = driver.selectRoute([instance], { ...request, actor: { ...request.actor, viewerRevoked: true } });
  assert.equal(revoked.selectionAccepted, false);
  assert.equal(revoked.rejectionReasonCode, "viewer_revoked");
});

await check("cursor: submit assigns monotonic sequences; replay dedupes and detects gaps", async () => {
  const driver = makeAdapter();
  const threadKey = { environmentId: ENV, localThreadId: "thread-cursor" };
  const { handle } = driver.startSession("seg-cursor");
  const currentCursor = 7;
  const { events, nextCursor } = await driver.submitTurn({
    handle, segmentId: "seg-cursor", threadKey, prompt: "Export the billing CSV", currentCursor,
  });
  assert.equal(events.length, 4, "scripted export turn yields four events");
  assert.deepEqual(events.map((e) => e.sequence), [8, 9, 10, 11]);
  assert.equal(nextCursor, 11);
  for (const event of events) {
    assert.deepEqual(event.threadKey, threadKey);
    assert.equal(event.segmentId, "seg-cursor");
  }
  assert.equal(events.at(-1).completionId, "comp-claude-0001");
  assert.ok(events.at(-1).nativeTurnId.startsWith("native-claude-t-"));

  // Replay from a lagging client returns only the unseen suffix (idempotent page).
  const replay = driver.replay({
    threadKey, actor: { viewerRevoked: false },
    earliestAvailableSequence: 8, latestSequence: 11,
    hostEvents: events,
    request: { threadKey, actor: { accountId: ACTOR.accountId }, clientLastSequence: 9, clientAppliedSequences: [9], maxEvents: 100 },
  });
  assert.equal(replay.status, "ok");
  assert.deepEqual(replay.events.map((e) => e.sequence), [10, 11]);
  assert.equal(replay.nextCursor, 11);
  const upToDate = driver.replay({
    threadKey, actor: {}, earliestAvailableSequence: 8, latestSequence: 11, hostEvents: events,
    request: { threadKey, actor: { accountId: ACTOR.accountId }, clientLastSequence: 11 },
  });
  assert.equal(upToDate.status, "up_to_date");
  assert.equal(upToDate.events.length, 0);
  // Retention gap: client expects sequence the host no longer holds → resync, draft kept.
  const gapped = driver.replay({
    threadKey, actor: {}, earliestAvailableSequence: 8, latestSequence: 11, hostEvents: events,
    request: { threadKey, actor: { accountId: ACTOR.accountId }, clientLastSequence: 2, hasUnsentLocalDraft: true },
  });
  assert.equal(gapped.status, "gap_detected");
  assert.equal(gapped.reconcileStatus, "resync_required");
  assert.equal(gapped.resyncRequest.preserveLocalDraft, true);
  assert.equal(gapped.nextCursor, 2, "cursor does not advance across a gap");
});

await check("idempotency: duplicate decision replays the receipt; stale fence rejects", async () => {
  const driver = makeAdapter();
  const threadKey = { environmentId: ENV, localThreadId: "thread-approval" };
  const { handle } = driver.startSession("seg-approval");
  // Scripted permission request on this thread.
  const turn = await driver.submitTurn({
    handle, segmentId: "seg-approval", threadKey, prompt: "push the release branch", currentCursor: 0,
  });
  const request = turn.events.find((e) => e.eventKind === "approval_requested");
  assert.ok(request, "permission request surfaced");
  assert.equal(request.decisionId, "dec-claude-0001");
  // The request carries the originating thread key (never another thread's).
  assert.deepEqual(request.threadKey, threadKey);

  const idempotency = {
    currentGroup: "needs_attention",
    currentCursor: turn.nextCursor,
    settledReceipts: [],
    nextGeneratedReceiptId: "rcpt-dec-1",
    currentPendingDecisionId: request.decisionId,
  };
  const first = driver.applyPermissionDecision({
    threadKey, segmentId: "seg-approval", handle,
    decisionId: request.decisionId, approve: true,
    idempotency, commandId: "cmd-dec-1", actor: ACTOR,
    issuedAt: "2026-12-04T12:01:00.000Z", currentCursor: turn.nextCursor,
  });
  assert.equal(first.receipt.outcome, "applied");
  assert.equal(first.receipt.effectApplied, true);
  assert.equal(first.events[0].eventKind, "approval_granted");
  assert.deepEqual(first.events[0].threadKey, threadKey, "decision follows the originating thread");
  assert.equal(first.nextCursor, turn.nextCursor + 1);

  // Retry of the same commandId replays the original receipt with no second effect.
  const retry = driver.applyPermissionDecision({
    threadKey, segmentId: "seg-approval", handle,
    decisionId: request.decisionId, approve: true,
    idempotency: { ...idempotency, settledReceipts: [first.receipt] },
    commandId: "cmd-dec-1", actor: ACTOR,
    issuedAt: "2026-12-04T12:01:05.000Z", currentCursor: first.nextCursor,
  });
  assert.equal(retry.receipt.outcome, "replayed");
  assert.equal(retry.receipt.deduplicated, true);
  assert.equal(retry.receipt.effectApplied, false);
  assert.equal(retry.receipt.receiptId, first.receipt.receiptId);
  assert.equal(retry.nextCursor, first.nextCursor, "no cursor advance on replay");

  // Acting on a decision id that is no longer pending is a stale rejection
  // (the applied decision cleared the pending decision).
  const stale = driver.applyPermissionDecision({
    threadKey, segmentId: "seg-approval", handle,
    decisionId: "dec-claude-0001", approve: false,
    idempotency: { ...idempotency, settledReceipts: [first.receipt], nextGeneratedReceiptId: "rcpt-dec-2", currentPendingDecisionId: null },
    commandId: "cmd-dec-2", actor: ACTOR,
    issuedAt: "2026-12-04T12:02:00.000Z", currentCursor: first.nextCursor,
  });
  assert.equal(stale.receipt.outcome, "rejected_stale");
  assert.equal(stale.receipt.reasonCode, "stale_fence");
  assert.equal(stale.events[0].eventKind, "approval_requested", "unapplied decision leaves the request open");
  assert.equal(stale.nextCursor, first.nextCursor);
});

await check("resume-by-native-id: binding survives reconnect; foreign sessions attach read-only-owned", async () => {
  const transport = new ScriptedClaudeTransport({ sessionSeed: 4200 });
  const driverA = makeAdapter(transport);
  const threadKey = { environmentId: ENV, localThreadId: "thread-resume" };
  const started = driverA.startSession("seg-1");
  await driverA.submitTurn({
    handle: started.handle, segmentId: "seg-1", threadKey, prompt: "export invoices", currentCursor: 0,
  });
  const nativeSessionId = started.handle.nativeSessionId;
  assert.ok(nativeSessionId.startsWith("native-claude-s-"), "native session id recorded at start");

  // A second adapter (fresh driver object, same native scope) resumes by native id.
  const driverB = makeAdapter(transport);
  const resolved = driverB.resolveBinding({ active: started.binding, prior: null });
  assert.equal(resolved.nativeSessionId, nativeSessionId);
  assert.equal(resolved.scopeKey, `${INSTANCE}:${nativeSessionId}`);

  const resumed = driverB.resumeSession(nativeSessionId, "seg-2", 100);
  assert.equal(resumed.handle.nativeSessionId, nativeSessionId, "resume keys off the native session id");
  assert.equal(resumed.handle.ownership, "managed", "own sessions resume as managed");
  assert.equal(resumed.binding.segmentId, "seg-2", "resume opens a new segment");
  assert.equal(resumed.binding.segmentStartSequence, 100);

  const followUp = await driverB.submitTurn({
    handle: resumed.handle, segmentId: "seg-2", threadKey, prompt: "resume", currentCursor: 100,
  });
  assert.equal(followUp.events.at(-1).eventKind, "turn_completed");
  assert.equal(followUp.events.at(-1).completionId, "comp-claude-0002", "turn completes on the resumed session");
  assert.equal(followUp.events[0].nativeTurnId, followUp.events.at(-1).nativeTurnId, "one native turn id across the turn");

  // Attaching a session this instance did not create marks attached_desktop ownership.
  const foreign = driverB.resumeSession("native-desktop-session-9", "seg-3", 0);
  assert.equal(foreign.handle.ownership, "attached_desktop");
  assert.equal(driverB.scopeKey(foreign.handle), `${INSTANCE}:native-desktop-session-9`);
});

await check("interrupt: command envelope applies cleanly; interrupted stream demands a recovery decision", async () => {
  const custom = new ScriptedClaudeTransport({
    sessionSeed: 4300,
    turns: [
      {
        matches: "stop",
        events: [
          { eventKind: "turn_submitted", summary: "Long streaming answer started." },
          { eventKind: "turn_interrupted", summary: "Interrupted by user." },
        ],
      },
    ],
  });
  const driver = makeAdapter(custom);
  const threadKey = { environmentId: ENV, localThreadId: "thread-interrupt" };
  const { handle } = driver.startSession("seg-interrupt");

  // The interrupt rides the same command envelope path as every driver mutation.
  const applied = applyCommandEnvelope({
    currentGroup: "working",
    currentCursor: 3,
    settledReceipts: [],
    nextGeneratedReceiptId: "rcpt-int-1",
    incomingCommand: {
      contractVersion: "M4/1",
      commandId: "cmd-int-1",
      threadKey,
      actor: ACTOR,
      kind: "interrupt",
      issuedAt: "2026-12-04T12:03:00.000Z",
      expectedDecisionId: null,
      expectedCompletionId: null,
      expectedSequence: null,
      payload: null,
    },
  });
  assert.equal(applied.outcome, "applied");
  assert.equal(applied.effectApplied, true);
  assert.equal(applied.resultingGroup, "working", "interrupt returns the thread to working");
  assert.equal(applied.resultingCursor, 4, "interrupt is a cursor-advancing command");

  // The interrupted stream projects as needs_attention/recovery_decision.
  const turn = await driver.submitTurn({
    handle, segmentId: "seg-interrupt", threadKey, prompt: "stop", currentCursor: 4,
  });
  assert.equal(turn.events.at(-1).eventKind, "turn_interrupted");
  assert.deepEqual(turn.groups.at(-1), { group: "needs_attention", attentionReason: "recovery_decision" });
  assert.equal(turn.nextCursor, 6);
});

console.log("");
if (failures.length > 0) {
  console.log(`RESULT: ${passed} passed, ${failures.length} failed`);
  process.exitCode = 1;
} else {
  console.log(`RESULT: ${passed} passed, 0 failed`);
}
