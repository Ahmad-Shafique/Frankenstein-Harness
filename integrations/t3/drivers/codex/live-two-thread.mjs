/**
 * D1 two-native-thread Codex continuity probe.
 *
 * Live: node integrations/t3/drivers/codex/live-two-thread.mjs
 * Offline: node integrations/t3/drivers/codex/live-two-thread.mjs --offline-self-test
 *
 * The live path uses the installed Codex CLI's authenticated app-server and an
 * empty disposable cwd. Prompts are harmless and explicitly prohibit tools.
 * Native ids and turns are hashed before they are printed; marker text is never
 * printed or written to disk.
 */

import assert from "node:assert/strict";
import { access, mkdtemp, readdir, realpath, rm, stat } from "node:fs/promises";
import { constants as fsConstants } from "node:fs";
import { createHash, randomBytes } from "node:crypto";
import { delimiter, isAbsolute, join, resolve } from "node:path";
import { tmpdir } from "node:os";
import { CodexDriver } from "./codex-driver.ts";
import { CodexOfflineStub } from "./codex-app-server-stub.ts";

const ENVIRONMENT_ID = "env-codex-two-thread-probe";
const STARTUP_TIMEOUT_MS = 45_000;
const TURN_COMPLETION_TIMEOUT_MS = 75_000;
const JOURNEY_TIMEOUT_MS = 300_000;
const POLL_INTERVAL_MS = 200;
const MARKER_PATTERN = /M4CONT-[A-F0-9]{32}/g;

function digest(value) {
  return createHash("sha256").update(String(value)).digest("hex").slice(0, 12);
}

function redactedId(kind, value) {
  return `${kind}#${digest(value)}`;
}

function newMarker() {
  return `M4CONT-${randomBytes(16).toString("hex").toUpperCase()}`;
}

function newLocalThreadId(label) {
  return `codex-two-${label}-${randomBytes(5).toString("hex")}`;
}

function extractText(input) {
  if (Array.isArray(input)) return input.map((part) => String(part?.text ?? "")).join("");
  return String(input ?? "");
}

function assertDistinctBindings(bindings) {
  assert.equal(bindings.length, 2, "exactly two local bindings are required");
  const localIds = bindings.map((binding) => String(binding.localThreadId ?? ""));
  const nativeIds = bindings.map((binding) => String(binding.nativeThreadId ?? ""));
  assert.ok(localIds.every(Boolean), "each binding must have a local thread id");
  assert.ok(nativeIds.every(Boolean), "each binding must have a native thread id");
  assert.equal(new Set(localIds).size, bindings.length, "local thread ids must be distinct");
  assert.equal(new Set(nativeIds).size, bindings.length,
    "distinct local threads must have distinct native thread ids");
}

function compareNativeModelTelemetry(startModel, resumedModel, localThreadId) {
  const start = typeof startModel === "string" && startModel.length > 0 ? startModel : null;
  const resumed = typeof resumedModel === "string" && resumedModel.length > 0 ? resumedModel : null;
  if (start !== null && resumed !== null) {
    assert.equal(resumed, start,
      `native model route changed for ${localThreadId}: thread/start=${start}, thread/resume=${resumed}`);
    return { status: "matched", threadStartResponse: start, threadResumeResponse: resumed };
  }
  return {
    status: "unavailable telemetry",
    threadStartResponse: start ?? "unavailable",
    threadResumeResponse: resumed ?? "unavailable",
  };
}

function correlationFailures({ record, attachedBinding, turnReceipt, turnEvents, responseText, allMarkers }) {
  const failures = [];
  if (attachedBinding.localThreadId !== record.localThreadId) failures.push("local-thread binding changed");
  if (attachedBinding.nativeThreadId !== record.nativeThreadId) failures.push("resumed native thread differs from its recorded id");
  if (turnReceipt.nativeThreadId !== record.nativeThreadId) failures.push("turn receipt belongs to a different native thread");
  if (turnEvents.length === 0) failures.push("no native turn events were observed");
  if (turnEvents.some((event) => event.nativeThreadId !== record.nativeThreadId)) {
    failures.push("native turn event belongs to a different native thread");
  }
  if (!turnEvents.some((event) => event.eventKind === "turn_completed")) {
    failures.push("native turn did not complete");
  }
  if (turnEvents.some((event) => event.nativeTurnId !== turnReceipt.nativeTurnId)) {
    failures.push("native events do not match the observed native turn id");
  }
  const observedMarkers = allMarkers.filter((marker) => responseText.includes(marker));
  if (!observedMarkers.includes(record.marker)) failures.push("the result omitted its own continuity marker");
  if (observedMarkers.some((marker) => marker !== record.marker)) {
    failures.push("the result contains another thread's continuity marker");
  }
  if (observedMarkers.length !== 1) failures.push("the result did not contain exactly its own continuity marker");
  return failures;
}

function assertCorrelatedResult(result) {
  const failures = correlationFailures(result);
  assert.deepEqual(failures, [], failures.join("; ") || "native thread and marker correlation passed");
}

function assertDuplicateControl(records) {
  const duplicate = [
    records[0],
    { ...records[1], nativeThreadId: records[0].nativeThreadId },
  ];
  let followupRequests = 0;
  let rejected = false;
  try {
    assertDistinctBindings(duplicate);
    followupRequests += 1;
  } catch (error) {
    rejected = /distinct local threads must have distinct native thread ids/.test(error.message);
  }
  assert.equal(rejected, true, "duplicate native ids must fail the distinct-bindings assertion");
  assert.equal(followupRequests, 0, "the duplicate-id guard must fail before follow-up turns");
}

function createOfflineContinuityStub() {
  const wireStub = new CodexOfflineStub();
  const markerByThread = new Map();
  return {
    get models() { return wireStub.models; },
    nextThreadId() { return wireStub.nextThreadId(); },
    attachClient(handle) { wireStub.attachClient(handle); },
    start() { wireStub.start(); },
    stop() { wireStub.stop(); },
    feedClientLine(line) {
      const message = JSON.parse(line);
      if (message.method === "turn/start") {
        const threadId = String(message.params?.threadId ?? "");
        const prompt = extractText(message.params?.input);
        const marker = prompt.match(MARKER_PATTERN)?.[0] ?? null;
        if (marker) {
          markerByThread.set(threadId, marker);
        } else if (prompt.includes("repeat the exact continuity marker from your earlier turn")) {
          const remembered = markerByThread.get(threadId);
          if (!remembered) throw new Error("offline stub has no marker stored for this native thread");
          // Model native continuity while still exercising the real CodexDriver
          // and CodexOfflineStub wire path. The follow-up sent by the driver
          // itself does not contain this marker.
          message.params.input = [{ type: "text", text: `Offline remembered marker: ${remembered}` }];
        }
      }
      wireStub.feedClientLine(JSON.stringify(message));
    },
  };
}

function tryExecutable(pathValue) {
  return (async () => {
    try {
      const info = await stat(pathValue);
      if (!info.isFile()) return null;
      if (process.platform !== "win32") await access(pathValue, fsConstants.X_OK);
      return await realpath(pathValue);
    } catch {
      return null;
    }
  })();
}

async function findOnPath(command) {
  const pathValue = process.env.PATH ?? "";
  const extensions = process.platform === "win32"
    ? [...new Set(["", ...(process.env.PATHEXT ?? ".EXE;.CMD;.BAT").split(";")])]
    : [""];
  for (const directory of pathValue.split(delimiter).filter(Boolean)) {
    for (const extension of extensions) {
      const candidate = join(directory, command + extension);
      const found = await tryExecutable(candidate);
      if (found) return found;
    }
  }
  return null;
}

async function resolveCodexExecutable() {
  const configured = process.env.CODEX_EXE?.trim();
  const requested = configured || "codex";
  const hasDirectory = isAbsolute(requested) || requested.includes("/") || requested.includes("\\");
  if (!hasDirectory) {
    const found = await findOnPath(requested);
    if (found) return found;
  } else {
    const candidates = [resolve(requested)];
    if (process.platform === "win32" && !/\.[^\\/]+$/.test(requested)) {
      candidates.push(...(process.env.PATHEXT ?? ".EXE;.CMD;.BAT").split(";")
        .map((extension) => resolve(`${requested}${extension}`)));
    }
    for (const candidate of candidates) {
      const found = await tryExecutable(candidate);
      if (found) return found;
    }
  }
  throw new Error(`Codex executable not found (${configured ? "CODEX_EXE" : "PATH"} lookup)`);
}

function promptForInitialMarker(marker) {
  return `This is a harmless continuity check. Remember the unique continuity marker ${marker} for the next turn in this same thread. Do not run any tools. Reply with exactly: READY.`;
}

function promptForEarlierMarker() {
  return "Without quoting or guessing from this message, repeat the exact continuity marker from your earlier turn in this same conversation. Do not run any tools.";
}

function remainingMs(deadline, label) {
  const remaining = deadline - Date.now();
  if (remaining <= 0) throw new Error(`probe exceeded its ${JOURNEY_TIMEOUT_MS}ms cap during ${label}`);
  return remaining;
}

async function capped(promise, ms, label) {
  let timer;
  const timeout = new Promise((_, reject) => {
    timer = setTimeout(() => reject(new Error(`${label} timed out after ${ms}ms`)), ms);
  });
  try {
    return await Promise.race([Promise.resolve(promise), timeout]);
  } finally {
    clearTimeout(timer);
  }
}

function phaseCursors(driver, nativeIds) {
  return new Map(nativeIds.map((nativeId) => [nativeId, driver.cursor(nativeId)]));
}

async function waitForTurnCompletion(driver, nativeIds, cursors, nativeTurnId, deadline, label) {
  const end = Math.min(deadline, Date.now() + TURN_COMPLETION_TIMEOUT_MS);
  while (Date.now() < end) {
    const events = nativeIds.flatMap((nativeId) =>
      driver.streamEvents(nativeId, cursors.get(nativeId) ?? 0)
        .filter((event) => event.nativeTurnId === nativeTurnId));
    const completed = events.find((event) => event.eventKind === "turn_completed");
    if (completed) return { completed, events };
    await new Promise((resolvePromise) => setTimeout(resolvePromise, POLL_INTERVAL_MS));
  }
  throw new Error(`timed out waiting for ${label} completion`);
}

function responseText(events) {
  const deltas = events.filter((event) => event.eventKind === "agent_message_delta");
  if (deltas.length > 0) return deltas.map((event) => event.summary).join("");
  return events.filter((event) => event.eventKind === "item_completed.agent_message")
    .map((event) => event.summary).join("");
}

function sanitizeError(error, sensitiveValues, temporaryDirectory) {
  let message = String(error?.message ?? error);
  for (const value of [...sensitiveValues, temporaryDirectory].filter(Boolean)) {
    message = message.split(String(value)).join("[redacted]");
  }
  if (process.env.HOME) message = message.split(process.env.HOME).join("[home]");
  message = message.replace(/\b(?:sk|sess|tok)-[A-Za-z0-9_-]{12,}\b/g, "[redacted-token]");
  return message.slice(0, 500);
}

async function runTwoThreadJourney({ offline = false, interchangePersistedIds = false } = {}) {
  const deadline = Date.now() + JOURNEY_TIMEOUT_MS;
  const temporaryDirectory = await mkdtemp(join(tmpdir(), "m4-codex-two-thread-"));
  const sensitiveValues = [];
  const drivers = [];
  let executable = null;
  let duplicateControlPassed = false;
  const records = [
    { localThreadId: newLocalThreadId("a"), marker: newMarker() },
    { localThreadId: newLocalThreadId("b"), marker: newMarker() },
  ];
  sensitiveValues.push(...records.map((record) => record.marker));

  try {
    assert.deepEqual(await readdir(temporaryDirectory), [], "temporary working directory must start empty");
    if (!offline) executable = await resolveCodexExecutable();
    const stub = offline ? createOfflineContinuityStub() : undefined;
    const createDriver = (name) => new CodexDriver({
      codexExe: executable ?? "offline-stub",
      environmentId: ENVIRONMENT_ID,
      harnessInstanceId: `inst-codex-two-${name}-${randomBytes(4).toString("hex")}`,
      ...(stub ? { offlineStub: stub } : {}),
    });

    const driverA = createDriver("phase-a");
    drivers.push(driverA);
    await capped(driverA.start(), Math.min(STARTUP_TIMEOUT_MS, remainingMs(deadline, "driver A startup")),
      "driver A startup");
    driverA.enableEventMapping();

    for (const record of records) {
      const binding = await capped(
        driverA.startThread(record.localThreadId, undefined, temporaryDirectory),
        Math.min(STARTUP_TIMEOUT_MS, remainingMs(deadline, "native thread start")),
        `start ${record.localThreadId}`,
      );
      record.nativeThreadId = binding.nativeThreadId;
      record.startModel = binding.effectiveModelId;
      sensitiveValues.push(binding.nativeThreadId);
    }
    assertDistinctBindings(records);

    const phaseAThreadIds = records.map((record) => record.nativeThreadId);
    for (const record of records) {
      const cursors = phaseCursors(driverA, phaseAThreadIds);
      record.phaseACursorBeforeInitialTurn = cursors.get(record.nativeThreadId);
      const receipt = await capped(
        driverA.submitTurn(record.nativeThreadId, `initial-${record.localThreadId}`, promptForInitialMarker(record.marker)),
        Math.min(STARTUP_TIMEOUT_MS, remainingMs(deadline, "initial turn submission")),
        `initial turn for ${record.localThreadId}`,
      );
      assert.equal(receipt.outcome, "applied", `initial turn for ${record.localThreadId} must be applied`);
      assert.ok(receipt.nativeTurnId, `initial turn for ${record.localThreadId} must expose its native turn id`);
      record.initialNativeTurnId = receipt.nativeTurnId;
      sensitiveValues.push(receipt.nativeTurnId);
      const observed = await waitForTurnCompletion(
        driverA, phaseAThreadIds, cursors, receipt.nativeTurnId, deadline,
        `initial turn for ${record.localThreadId}`,
      );
      assert.equal(observed.completed.nativeThreadId, record.nativeThreadId,
        `initial turn for ${record.localThreadId} must complete on its own native thread`);
      assert.ok(!observed.events.some((event) =>
        event.eventKind === "approval_requested" ||
        event.eventKind.startsWith("item_completed.commandExecution") ||
        event.eventKind.startsWith("item_completed.fileChange")),
      `initial turn for ${record.localThreadId} must not request or complete a tool action`);
    }

    assertDuplicateControl(records);
    duplicateControlPassed = true;
    const phaseACursorsAtStop = phaseCursors(driverA, phaseAThreadIds);
    await capped(driverA.stop(), 5_000, "driver A shutdown");

    const driverB = createDriver("phase-b");
    drivers.push(driverB);
    await capped(driverB.start(), Math.min(STARTUP_TIMEOUT_MS, remainingMs(deadline, "driver B startup")),
      "driver B startup");
    driverB.enableEventMapping();

    const persistedNativeIds = interchangePersistedIds
      ? [records[1].nativeThreadId, records[0].nativeThreadId]
      : records.map((record) => record.nativeThreadId);
    const attachedBindings = new Map();
    for (let index = 0; index < records.length; index += 1) {
      const record = records[index];
      const attached = await capped(
        driverB.attachThread(record.localThreadId, persistedNativeIds[index], "managed"),
        Math.min(STARTUP_TIMEOUT_MS, remainingMs(deadline, "native thread resume")),
        `resume ${record.localThreadId}`,
      );
      record.resumeModel = attached.effectiveModelId;
      attachedBindings.set(record.localThreadId, attached);
    }

    const phaseBThreadIds = [...new Set(persistedNativeIds)];
    const phaseBCursorsAtResume = phaseCursors(driverB, phaseBThreadIds);
    const followupResults = [];
    for (const record of records) {
      const attached = attachedBindings.get(record.localThreadId);
      const cursors = new Map(phaseBCursorsAtResume);
      const receipt = await capped(
        driverB.submitTurn(attached.nativeThreadId, `continuity-${record.localThreadId}`, promptForEarlierMarker()),
        Math.min(STARTUP_TIMEOUT_MS, remainingMs(deadline, "continuity turn submission")),
        `continuity turn for ${record.localThreadId}`,
      );
      assert.equal(receipt.outcome, "applied", `continuity turn for ${record.localThreadId} must be applied`);
      assert.ok(receipt.nativeTurnId, `continuity turn for ${record.localThreadId} must expose its native turn id`);
      record.continuityNativeTurnId = receipt.nativeTurnId;
      sensitiveValues.push(receipt.nativeTurnId);
      const observed = await waitForTurnCompletion(
        driverB, phaseBThreadIds, cursors, receipt.nativeTurnId, deadline,
        `continuity turn for ${record.localThreadId}`,
      );
      const result = {
        record,
        attachedBinding: attached,
        turnReceipt: receipt,
        turnEvents: observed.events,
        completedEvent: observed.completed,
        responseText: responseText(observed.events),
        allMarkers: records.map((item) => item.marker),
      };
      result.failures = correlationFailures(result);
      followupResults.push(result);
      if (!interchangePersistedIds) assertCorrelatedResult(result);
    }

    const modelComparisons = records.map((record) => ({
      localThreadId: record.localThreadId,
      comparison: compareNativeModelTelemetry(record.startModel, record.resumeModel, record.localThreadId),
    }));
    const finalPhaseBCursors = phaseCursors(driverB, phaseBThreadIds);
    const nativeTurns = records.map((record) => ({
      localThreadId: record.localThreadId,
      nativeThreadId: redactedId("thread", record.nativeThreadId),
      initialTurnId: redactedId("turn", record.initialNativeTurnId),
      resumedContinuityTurnId: redactedId("turn", record.continuityNativeTurnId),
    }));
    const modelTelemetry = records.map((record) => ({
      localThreadId: record.localThreadId,
      threadStartResponse: record.startModel ?? "unavailable",
      threadResumeResponse: record.resumeModel ?? "unavailable",
    }));
    const markerFingerprints = records.map((record) => ({
      localThreadId: record.localThreadId,
      sha256Prefix: digest(record.marker),
    }));

    return {
      executable,
      nativeTurns,
      modelTelemetry,
      modelComparisons,
      markerFingerprints,
      duplicateControlPassed,
      followupResults,
      phaseACursors: [...phaseACursorsAtStop.entries()].map(([nativeId, cursor]) => ({
        nativeThreadId: redactedId("thread", nativeId), cursor,
      })),
      phaseBCursorsAtResume: [...phaseBCursorsAtResume.entries()].map(([nativeId, cursor]) => ({
        nativeThreadId: redactedId("thread", nativeId), cursor,
      })),
      phaseBFinalCursors: [...finalPhaseBCursors.entries()].map(([nativeId, cursor]) => ({
        nativeThreadId: redactedId("thread", nativeId), cursor,
      })),
      driverBufferSequencesClaimedAcrossRestart: false,
    };
  } catch (error) {
    error.safeMessage = sanitizeError(error, sensitiveValues, temporaryDirectory);
    throw error;
  } finally {
    for (const driver of drivers.reverse()) {
      try {
        await capped(driver.stop(), 5_000, "driver cleanup");
      } catch {
        // The primary failure is more useful; stop() already attempts a forced
        // child shutdown after its own two-second grace period.
      }
    }
    await rm(temporaryDirectory, { recursive: true, force: true });
  }
}

async function offlineSelfTest() {
  const normal = await runTwoThreadJourney({ offline: true });
  assert.equal(normal.followupResults.length, 2);
  assert.equal(normal.duplicateControlPassed, true);
  assert.ok(normal.modelTelemetry.every((item) =>
    item.threadStartResponse !== "unavailable" && item.threadResumeResponse !== "unavailable"));

  const swapped = await runTwoThreadJourney({ offline: true, interchangePersistedIds: true });
  assert.equal(swapped.followupResults.length, 2);
  assert.ok(swapped.followupResults.every((result) =>
    result.failures.includes("resumed native thread differs from its recorded id") &&
    result.failures.includes("the result omitted its own continuity marker") &&
    result.failures.includes("the result contains another thread's continuity marker")),
  "interchanging persisted ids must fail both native-thread and marker correlation");

  const firstModel = normal.modelTelemetry[0];
  const mutatedModel = "offline-model-telemetry-mutated";
  assert.throws(
    () => compareNativeModelTelemetry(firstModel.threadStartResponse, mutatedModel, firstModel.localThreadId),
    /native model route changed/,
    "mutated server model telemetry must fail route comparison",
  );

  console.log("OFFLINE SELF TEST (Codex app-server stub; no live requests)");
  console.log("PASS journey: distinct native threads resumed and each result contains only its own continuity marker");
  console.log("PASS control: swapped persisted native IDs rejected by native-thread and marker correlation");
  console.log("PASS control: duplicate native IDs rejected before follow-up turns");
  console.log("PASS control: mutated server model telemetry rejected by route comparison");
  console.log("RESULT: PASS (4 checks; no live requests)");
}

async function liveProbe() {
  const result = await runTwoThreadJourney();
  console.log("LIVE TWO-THREAD PROBE");
  console.log(`codexExecutable: ${result.executable}`);
  console.log(`observedNativeTurns: ${JSON.stringify(result.nativeTurns)}`);
  console.log(`nativeModelTelemetryFromServerResponses: ${JSON.stringify(result.modelTelemetry)}`);
  console.log(`nativeModelRouteComparisons: ${JSON.stringify(result.modelComparisons)}`);
  console.log(`markerFingerprints: ${JSON.stringify(result.markerFingerprints)}`);
  console.log(`duplicateBindingControl: ${result.duplicateControlPassed ? "PASS before follow-up" : "FAIL"}`);
  console.log(`phaseACursorsBeforeDriverStop: ${JSON.stringify(result.phaseACursors)}`);
  console.log(`phaseBCursorsAtAttach: ${JSON.stringify(result.phaseBCursorsAtResume)}`);
  console.log(`phaseBFinalCursors: ${JSON.stringify(result.phaseBFinalCursors)}`);
  console.log("driverBufferSequencesAcrossRestart: not compared; cursors are phase-local");
  console.log("RESULT: PASS");
}

const args = process.argv.slice(2);
if (args.length === 1 && args[0] === "--offline-self-test") {
  try {
    await offlineSelfTest();
  } catch (error) {
    console.error(`OFFLINE SELF TEST FAILED: ${error.safeMessage ?? sanitizeError(error, [], "")}`);
    process.exitCode = 1;
  }
} else if (args.length === 0) {
  try {
    await liveProbe();
  } catch (error) {
    console.error(`LIVE TWO-THREAD PROBE FAILED: ${error.safeMessage ?? sanitizeError(error, [], "")}`);
    process.exitCode = 1;
  }
} else {
  console.error("Usage: node live-two-thread.mjs [--offline-self-test]");
  process.exitCode = 2;
}
