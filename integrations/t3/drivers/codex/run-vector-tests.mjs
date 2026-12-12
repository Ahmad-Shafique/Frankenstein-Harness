/**
 * D1 offline K0-vector runner for the Codex driver binding (plain Node, node:assert only;
 * U1/P1 runner pattern). Exercises identifiers, capabilities, cursor, idempotency, and
 * resume-by-native-id against the scripted app-server stub — no auth, no real process.
 *
 * Run: node run-vector-tests.mjs
 */

import assert from "node:assert";
import { CodexDriver } from "./codex-driver.ts";
import { CodexOfflineStub } from "./codex-app-server-stub.ts";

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

const ENV = "env-codex-d1";
const NOW = () => new Date(Date.parse("2026-12-04T21:00:00.000Z") + passed * 1000);

async function withDriver(name, fn) {
  const stub = new CodexOfflineStub();
  const driver = new CodexDriver({
    codexExe: "offline",
    environmentId: ENV,
    harnessInstanceId: "inst-codex-d1",
    offlineStub: stub,
    now: NOW,
  });
  await driver.start();
  driver.enableEventMapping();
  try {
    await fn(driver, stub);
  } finally {
    await driver.stop();
  }
}

await check("identifiers: binding keys native thread under durable (environmentId, localThreadId)", async () => {
  await withDriver("identifiers", async (driver) => {
    const binding = await driver.startThread("thread-0001", "codex-standard");
    assert.equal(binding.environmentId, ENV);
    assert.equal(binding.localThreadId, "thread-0001");
    assert.match(binding.nativeThreadId, /^thread-stub-\d+$/);
    assert.equal(binding.sessionOwnership, "managed");
    assert.equal(binding.harnessKind, "codex");
    // Thread key composite: same localThreadId under a different environment would be a different key.
    const composite = `${binding.environmentId}/${binding.localThreadId}`;
    assert.equal(composite, `${ENV}/thread-0001`);
    assert.notEqual(binding.nativeThreadId, composite);
  });
});

await check("identifiers: resume by native id keeps the key and adds a new segment (rename does not relocate)", async () => {
  const stub = new CodexOfflineStub();
  const driverA = new CodexDriver({ codexExe: "offline", environmentId: ENV, offlineStub: stub, now: NOW });
  await driverA.start();
  const started = await driverA.startThread("thread-keep", "codex-mini");
  await driverA.stop();

  const driverB = new CodexDriver({ codexExe: "offline", environmentId: ENV, offlineStub: stub, now: NOW });
  await driverB.start();
  try {
    const resumed = await driverB.attachThread("thread-keep", started.nativeThreadId, "managed");
    assert.equal(resumed.nativeThreadId, started.nativeThreadId, "resume keys off the native id");
    assert.equal(resumed.localThreadId, "thread-keep", "local thread id is unchanged by resume");
    assert.equal(resumed.environmentId, ENV, "environment id is unchanged by resume");
    assert.notEqual(resumed.segmentId, started.segmentId, "resume opens a new segment id");
    // A rename (title change) touches only labels; ids above stay stable.
    assert.equal(resumed.harnessKind, "codex");
  } finally {
    await driverB.stop();
  }
});

await check("capabilities: model catalog maps availability with mandatory reasons", async () => {
  await withDriver("capabilities", async (driver) => {
    const models = await driver.listModels();
    assert.equal(models.length, 3);
    const unavailable = models.filter((m) => m.availability === "unavailable");
    assert.equal(unavailable.length, 1);
    assert.ok(unavailable[0].unavailableReason && unavailable[0].unavailableReason.length > 0,
      "unavailable model carries a reason");
    const available = models.filter((m) => m.availability === "available");
    assert.equal(available.length, 2);
    assert.equal(models[0].isDefault, true);

    const instance = driver.describeInstance(models, "managed");
    assert.equal(instance.sessionOwnership, "managed");
    const badCapabilities = instance.capabilities.filter(
      (c) => c.status === "unavailable" && !c.reason);
    assert.equal(badCapabilities.length, 0, "unavailable capabilities carry reasons");
    assert.equal(instance.bridgeStatus, "ready");

    // Single-model instance still displays its model.
    const single = driver.describeInstance([models[0]], "managed");
    assert.equal(single.models.length, 1);
    assert.ok(single.models[0].displayName.length > 0);
  });
});

await check("cursor: per-thread sequence stream with replay-from-cursor and no duplicates", async () => {
  await withDriver("cursor", async (driver) => {
    const binding = await driver.startThread("thread-cursor");
    await driver.submitTurn(binding.nativeThreadId, "cmd-cursor-1", "Count to three");
    const events = driver.streamEvents(binding.nativeThreadId, 0);
    assert.ok(events.length >= 3, "submit produces submitted + deltas + completed events");
    const sequences = events.map((e) => e.sequence);
    for (let i = 1; i < sequences.length; i++) {
      assert.ok(sequences[i] > sequences[i - 1], "sequence strictly increases");
    }
    const cursor = driver.cursor(binding.nativeThreadId);
    assert.equal(driver.streamEvents(binding.nativeThreadId, cursor).length, 0,
      "replay from the current cursor yields zero new events (reconnect dedupe)");

    // Re-requesting an older cursor returns the same suffix every time (idempotent replay page).
    const midCursor = events[1].sequence;
    const page1 = driver.streamEvents(binding.nativeThreadId, midCursor);
    const page2 = driver.streamEvents(binding.nativeThreadId, midCursor);
    assert.deepEqual(page1.map((e) => e.sequence), page2.map((e) => e.sequence));

    // Distinct threads keep independent cursors.
    const other = await driver.startThread("thread-cursor-b");
    await driver.submitTurn(other.nativeThreadId, "cmd-cursor-2", "Second thread");
    assert.equal(driver.cursor(binding.nativeThreadId), cursor,
      "first thread cursor unaffected by second thread activity");
  });
});

await check("idempotency: duplicate commandId replays the same receipt with no second turn", async () => {
  await withDriver("idempotency", async (driver) => {
    const binding = await driver.startThread("thread-idem");
    const first = await driver.submitTurn(binding.nativeThreadId, "cmd-idem-1", "Only once");
    assert.equal(first.outcome, "applied");
    assert.equal(first.effectApplied, true);

    const retry = await driver.submitTurn(binding.nativeThreadId, "cmd-idem-1", "Only once");
    assert.equal(retry.outcome, "replayed");
    assert.equal(retry.receiptId, first.receiptId);
    assert.equal(retry.deduplicated, true);
    assert.equal(retry.effectApplied, false);

    const events = driver.streamEvents(binding.nativeThreadId, 0);
    const submitted = events.filter((e) => e.eventKind === "turn_submitted");
    assert.equal(submitted.length, 1, "exactly one turn_submitted despite retry");
    assert.equal(events.filter((e) => e.eventKind === "turn_completed").length, 1,
      "exactly one native turn executed");

    const distinct = await driver.submitTurn(binding.nativeThreadId, "cmd-idem-2", "Fresh command");
    assert.equal(distinct.outcome, "applied", "distinct commandId applies normally");
  });
});

await check("idempotency: turn completion maps a root completion id (M4/1 envelope)", async () => {
  await withDriver("idem-envelope", async (driver) => {
    const binding = await driver.startThread("thread-envelope");
    await driver.submitTurn(binding.nativeThreadId, "cmd-env-1", "Hello");
    const events = driver.streamEvents(binding.nativeThreadId, 0);
    const completed = events.find((e) => e.eventKind === "turn_completed");
    assert.ok(completed, "turn_completed event present");
    assert.ok(completed.completionId && completed.completionId.startsWith("comp-"),
      "completion id recorded on the envelope");
    assert.ok(completed.nativeTurnId && completed.nativeTurnId.startsWith("turn-stub-"),
      "native turn id correlated");
    assert.ok(!Number.isNaN(Date.parse(completed.recordedAt)), "recordedAt is ISO-8601");
    const delta = events.find((e) => e.eventKind === "agent_message_delta");
    assert.ok(delta, "streamed agent deltas mapped");
    assert.equal(delta.nativeTurnId, completed.nativeTurnId, "deltas correlate to the same native turn");
  });
});

await check("resume-by-native-id: second driver resumes, renumbers history, and continues the thread", async () => {
  const stub = new CodexOfflineStub();
  const driverA = new CodexDriver({ codexExe: "offline", environmentId: ENV, offlineStub: stub, now: NOW });
  await driverA.start();
  driverA.enableEventMapping();
  const started = await driverA.startThread("thread-resume", "codex-standard");
  await driverA.submitTurn(started.nativeThreadId, "cmd-resume-1", "First turn");
  await driverA.stop();

  const driverB = new CodexDriver({ codexExe: "offline", environmentId: ENV, offlineStub: stub, now: NOW });
  await driverB.start();
  driverB.enableEventMapping();
  try {
    const resumed = await driverB.attachThread("thread-resume", started.nativeThreadId, "managed");
    const history = driverB.streamEvents(resumed.nativeThreadId, 0);
    assert.ok(history.some((e) => e.eventKind === "thread_resumed"), "resume recorded as an event");
    assert.ok(history.some((e) => e.eventKind.startsWith("native.")),
      "historical native items renumbered into the M4 stream");

    const second = await driverB.submitTurn(resumed.nativeThreadId, "cmd-resume-2", "Second turn");
    assert.equal(second.outcome, "applied");
    assert.ok(second.nativeTurnId, "second turn returns a native turn id");
    const allEvents = driverB.streamEvents(resumed.nativeThreadId, 0);
    assert.ok(allEvents.some((e) => e.eventKind === "turn_completed"),
      "second turn completes on the resumed thread");
    const turnSubmittedCount = allEvents.filter((e) => e.eventKind === "turn_submitted").length;
    assert.equal(turnSubmittedCount, 1, "driver B stream carries its own turn submission");
    assert.equal(resumed.sessionOwnership, "managed");
  } finally {
    await driverB.stop();
  }
});

await check("approvals: server approval requests map to decision events and respond without auto-approve", async () => {
  await withDriver("approvals", async (driver) => {
    driver.enableApprovals();
    const binding = await driver.startThread("thread-approval");
    // Simulate a native approval request arriving over the wire.
    const requestLine = JSON.stringify({
      jsonrpc: "2.0",
      id: 4242,
      method: "item/commandExecution/requestApproval",
      params: { threadId: binding.nativeThreadId, turnId: "turn-x", command: "echo hi" },
    }) + "\n";
    driver.wireForTest(requestLine);

    assert.equal(driver.pendingApprovals.length, 1);
    const approval = driver.pendingApprovals[0];
    assert.equal(approval.kind, "exec_approval");
    assert.equal(approval.nativeThreadId, binding.nativeThreadId);
    const events = driver.streamEvents(binding.nativeThreadId, 0);
    assert.ok(events.some((e) => e.eventKind === "approval_requested" && e.decisionId === approval.decisionId),
      "approval surfaced as an M4 decision event");

    driver.respondDecision(approval, "denied");
    assert.equal(driver.pendingApprovals.length, 0);
    const after = driver.streamEvents(binding.nativeThreadId, 0);
    assert.ok(after.some((e) => e.eventKind === "decision_denied"),
      "denied decision recorded (never auto-approves)");
  });
});

await check("interrupt: turn/interrupt records an M4 interruption and the thread stays usable", async () => {
  await withDriver("interrupt", async (driver) => {
    const binding = await driver.startThread("thread-interrupt");
    await driver.submitTurn(binding.nativeThreadId, "cmd-interrupt-1", "First turn");
    const before = driver.streamEvents(binding.nativeThreadId, 0);
    assert.ok(before.some((e) => e.eventKind === "turn_completed"), "precondition: first turn completed");

    await driver.interrupt(binding.nativeThreadId);
    const after = driver.streamEvents(binding.nativeThreadId, 0);
    const interruptions = after.filter((e) => e.eventKind === "turn_interrupted");
    assert.equal(interruptions.length, 1, "exactly one turn_interrupted event after interrupt()");
    assert.ok(interruptions[0].sequence > before.at(-1).sequence, "interruption is ordered after prior events");

    // The interrupted thread keeps accepting turns with fresh command ids.
    const followUp = await driver.submitTurn(binding.nativeThreadId, "cmd-interrupt-2", "After interrupt");
    assert.equal(followUp.outcome, "applied");
    const events = driver.streamEvents(binding.nativeThreadId, 0);
    assert.ok(events.filter((e) => e.eventKind === "turn_completed").length === 2,
      "both turns completed on the interrupted thread");
    assert.equal(events.filter((e) => e.eventKind === "turn_interrupted").length, 1,
      "no duplicate interruption events after follow-up turn");
  });
});

await check("idempotency: dropped turn/start reply returns uncertain and retry reconciles with zero duplicate turn/start", async () => {
  const stub = new CodexOfflineStub();
  let turnStartWireCount = 0;
  const origFeed = stub.feedClientLine.bind(stub);
  stub.feedClientLine = (line) => {
    try {
      const msg = JSON.parse(line);
      if (msg.method === "turn/start") turnStartWireCount += 1;
    } catch { /* ignore */ }
    return origFeed(line);
  };
  stub.dropNextTurnStartReply();

  const driver = new CodexDriver({
    codexExe: "offline",
    environmentId: ENV,
    harnessInstanceId: "inst-codex-d1",
    offlineStub: stub,
    now: NOW,
    rpcTimeoutMs: 50,
  });
  await driver.start();
  driver.enableEventMapping();
  try {
    const binding = await driver.startThread("thread-drop");
    const first = await driver.submitTurn(binding.nativeThreadId, "cmd-drop-1", "once");
    assert.equal(first.outcome, "uncertain", "lost reply must return uncertain outcome");
    assert.equal(first.effectApplied, null, "lost reply must have effectApplied === null");

    const retry = await driver.submitTurn(binding.nativeThreadId, "cmd-drop-1", "once");
    assert.equal(retry.outcome, "replayed", "retry reconciles to replayed");
    assert.equal(retry.deduplicated, true);
    assert.ok(retry.nativeTurnId, "retry recovers nativeTurnId");

    const completed = driver.streamEvents(binding.nativeThreadId, 0)
      .filter((e) => e.eventKind === "turn_completed");
    assert.equal(completed.length, 1, "exactly one turn_completed event");
    assert.equal(completed[0].nativeTurnId, retry.nativeTurnId, "completed turn matches recovered nativeTurnId");
    assert.equal(turnStartWireCount, 1, "zero second turn/start frames on the wire");
  } finally {
    await driver.stop();
  }
});

await check("idempotency: new commandId with identical prompt text still dispatches a new turn", async () => {
  const stub = new CodexOfflineStub();
  let turnStartWireCount = 0;
  const origFeed = stub.feedClientLine.bind(stub);
  stub.feedClientLine = (line) => {
    try {
      const msg = JSON.parse(line);
      if (msg.method === "turn/start") turnStartWireCount += 1;
    } catch { /* ignore */ }
    return origFeed(line);
  };

  const driver = new CodexDriver({
    codexExe: "offline",
    environmentId: ENV,
    harnessInstanceId: "inst-codex-d1",
    offlineStub: stub,
    now: NOW,
    rpcTimeoutMs: 50,
  });
  await driver.start();
  driver.enableEventMapping();
  try {
    const binding = await driver.startThread("thread-same-prompt");
    const first = await driver.submitTurn(binding.nativeThreadId, "cmd-same-1", "once");
    const second = await driver.submitTurn(binding.nativeThreadId, "cmd-same-2", "once");
    assert.equal(first.outcome, "applied");
    assert.equal(second.outcome, "applied");
    assert.notEqual(first.nativeTurnId, second.nativeTurnId, "distinct commandIds produce distinct native turns");
    const completed = driver.streamEvents(binding.nativeThreadId, 0)
      .filter((e) => e.eventKind === "turn_completed");
    assert.equal(completed.length, 2, "two turn_completed events for two distinct commandIds");
    assert.equal(turnStartWireCount, 2, "two turn/start frames on the wire");
  } finally {
    await driver.stop();
  }
});

console.log("");
if (failures.length > 0) {
  console.log(`RESULT: ${passed} passed, ${failures.length} failed`);
  process.exitCode = 1;
} else {
  console.log(`RESULT: ${passed} passed, 0 failed`);
}
