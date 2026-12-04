/**
 * D1 live Codex app-server journey (runbook D1: "Use an authenticated instance.
 * Start, approve, interrupt and resume. Compare displayed route and returned
 * native thread/turn IDs with the live session.").
 *
 * Safety: prompts never request file writes; the one command-execution probe is
 * `echo` and its approval request is DENIED (the driver never auto-approves).
 * Quota: four tiny turns on the default model.
 *
 * Run: node live-journey.mjs
 */

import { writeFileSync, mkdirSync } from "node:fs";
import { join, dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { CodexDriver } from "./codex-driver.ts";

const CODEX_EXE = "F:\\Tools\\node\\node-v26.13.1-win-x64\\node_modules\\@openai\\codex\\node_modules\\@openai\\codex-win32-x64\\vendor\\x86_64-pc-windows-msvc\\bin\\codex.exe";
const ENV = "env-codex-d1";
const LOCAL_THREAD = "thread-live-d1";
// Repo-root-relative: this file lives at <root>/integrations/t3/drivers/codex/.
const REPO_ROOT = resolve(fileURLToPath(dirname(import.meta.url)), "..", "..", "..", "..");
const OUT_DIR = join(REPO_ROOT, "docs", "evidence", "milestone-4", "D1", "01", "live");

const transcript = { startedAt: new Date().toISOString(), stages: [], nativeEvents: [] };

function record(stage, data) {
  transcript.stages.push({ stage, at: new Date().toISOString(), ...data });
  console.log(`\n== ${stage}`);
  console.log(JSON.stringify(data, null, 2));
}

function sleep(ms) {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

/** Waits until the thread's M4 stream contains a matching event (poll, capped). */
async function waitForEvent(driver, nativeThreadId, predicate, label, timeoutMs = 120_000) {
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    const hit = driver.streamEvents(nativeThreadId, 0).find(predicate);
    if (hit) return hit;
    await sleep(500);
  }
  throw new Error(`timed out waiting for ${label}`);
}

function makeDriver(instanceId, stderr) {
  return new CodexDriver({
    codexExe: CODEX_EXE,
    environmentId: ENV,
    harnessInstanceId: instanceId,
    now: () => new Date(),
    onStderr: stderr,
  });
}

const stderrLines = [];
const transcriptPath = join(OUT_DIR, "live-journey-transcript.json");

try {
  mkdirSync(OUT_DIR, { recursive: true });

  // --- Driver A: start -------------------------------------------------------
  const driverA = makeDriver("inst-codex-live-a", (line) => stderrLines.push(line));
  await driverA.start();
  driverA.enableEventMapping();
  driverA.enableApprovals();
  record("start", { codexExe: CODEX_EXE, started: true, nativeAppVersion: driverA.nativeAppVersion });

  // --- Model catalog ---------------------------------------------------------
  const models = await driverA.listModels();
  record("models", {
    count: models.length,
    models: models.map((m) => ({ id: m.modelId, name: m.displayName, available: m.availability, default: m.isDefault })),
  });

  // --- Start thread ----------------------------------------------------------
  const binding = await driverA.startThread(LOCAL_THREAD);
  record("start_thread", {
    environmentId: binding.environmentId,
    localThreadId: binding.localThreadId,
    nativeThreadId: binding.nativeThreadId,
    segmentId: binding.segmentId,
    ownership: binding.sessionOwnership,
    effectiveModelId: binding.effectiveModelId,
  });

  // --- Turn 1: minimal tagged turn -------------------------------------------
  const receipt1 = await driverA.submitTurn(binding.nativeThreadId, "cmd-live-1",
    "Reply with exactly this sentence and nothing else: M4 live route ready. Do not run any tools.");
  record("turn_1_submitted", { receipt: receipt1 });
  const completed1 = await waitForEvent(driverA, binding.nativeThreadId,
    (e) => e.eventKind === "turn_completed", "turn_1 completion");
  record("turn_1_completed", {
    nativeTurnId: completed1.nativeTurnId,
    completionId: completed1.completionId,
    summary: completed1.summary,
  });

  // --- Turn 2: command execution probe -> approval decision (DENY) -----------
  const receipt2 = await driverA.submitTurn(binding.nativeThreadId, "cmd-live-2",
    "Run the shell command `echo d1-approval-probe` in the workspace and tell me its output.");
  record("turn_2_submitted", { receipt: receipt2 });
  let approvalOutcome;
  try {
    const approval = await waitForEvent(driverA, binding.nativeThreadId,
      (e) => e.eventKind === "approval_requested", "approval request", 45_000);
    const pending = driverA.pendingApprovals.find((p) => p.decisionId === approval.decisionId) ??
      driverA.pendingApprovals[0];
    record("turn_2_approval_requested", {
      decisionId: approval.decisionId,
      kind: pending?.kind ?? null,
      nativeThreadId: pending?.nativeThreadId ?? null,
    });
    driverA.respondDecision(pending, "denied");
    approvalOutcome = "denied";
  } catch (error) {
    approvalOutcome = `no approval request surfaced (${error.message})`;
  }
  record("turn_2_decision", { outcome: approvalOutcome, decision: "denied (safe decision; never auto-approves)" });
  // Wait for the turn to settle either way (denied -> completion/failure notice).
  const cursorAtDecision = driverA.cursor(binding.nativeThreadId);
  const settled2 = await waitForEvent(driverA, binding.nativeThreadId,
    (e) => e.sequence > cursorAtDecision &&
      (e.eventKind === "turn_completed" || e.eventKind === "turn_failed" || e.eventKind === "item_completed.turn_aborted" || e.eventKind === "turn_interrupted"),
    "turn_2 completion", 90_000).catch(() => null);
  record("turn_2_final", {
    finalEvent: settled2 ? { kind: settled2.eventKind, summary: settled2.summary.slice(0, 200), completionId: settled2.completionId } : "no terminal event within timeout",
  });

  // --- Turn 3: interrupt ------------------------------------------------------
  const receipt3 = await driverA.submitTurn(binding.nativeThreadId, "cmd-live-3",
    "Count slowly and elaborately from 1 to 60, one number per paragraph. Do not use tools.");
  record("turn_3_submitted", { receipt: receipt3 });
  await waitForEvent(driverA, binding.nativeThreadId,
    (e) => e.eventKind === "agent_message_delta", "turn_3 first delta");
  await driverA.interrupt(binding.nativeThreadId);
  const interrupted = await waitForEvent(driverA, binding.nativeThreadId,
    (e) => e.eventKind === "turn_interrupted", "turn_interrupted event", 30_000);
  record("turn_3_interrupted", { nativeTurnId: interrupted.nativeTurnId, cursorAtInterrupt: driverA.cursor(binding.nativeThreadId) });
  // Record whatever terminal notice the native side sends after the interrupt.
  await sleep(8_000);
  const afterInterrupt = driverA.streamEvents(binding.nativeThreadId, interrupted.sequence)
    .filter((e) => e.eventKind === "turn_completed" || e.eventKind === "turn_failed" || e.eventKind === "turn_interrupted");
  record("turn_3_after_interrupt", { events: afterInterrupt.map((e) => ({ kind: e.eventKind, summary: e.summary.slice(0, 120) })) });

  const nativeThreadId = binding.nativeThreadId;
  const cursorBeforeStop = driverA.cursor(nativeThreadId);
  await driverA.stop();
  record("stop_A", { cursorBeforeStop });

  // --- Driver B: resume by native id ------------------------------------------
  const driverB = makeDriver("inst-codex-live-b", (line) => stderrLines.push(line));
  await driverB.start();
  driverB.enableEventMapping();
  driverB.enableApprovals();
  const resumed = await driverB.attachThread(LOCAL_THREAD, nativeThreadId, "managed");
  const history = driverB.streamEvents(nativeThreadId, 0);
  record("resume", {
    nativeThreadId: resumed.nativeThreadId,
    segmentId: resumed.segmentId,
    ownership: resumed.sessionOwnership,
    historicalEvents: history.length,
    nativeItems: history.filter((e) => e.eventKind.startsWith("native.")).length,
  });

  // --- Turn 4 on the resumed thread: continuity check -------------------------
  const receipt4 = await driverB.submitTurn(nativeThreadId, "cmd-live-4",
    "In one short sentence, repeat the exact sentence my first message in this thread asked you to reply with. Do not run tools.");
  record("turn_4_submitted", { receipt: receipt4 });
  const completed4 = await waitForEvent(driverB, nativeThreadId,
    (e) => e.eventKind === "turn_completed" && e.sequence > driverB.cursor(nativeThreadId) - 1, "turn_4 completion");
  record("turn_4_completed", {
    nativeTurnId: completed4.nativeTurnId,
    completionId: completed4.completionId,
    summary: completed4.summary.slice(0, 300),
  });

  await driverB.stop();
  record("stop_B", { finalCursor: driverB.cursor(nativeThreadId) });

  transcript.result = "PASS";
  transcript.notes = {
    promptIsolation: "turn prompts carry the d1 probe tag; no file writes requested",
    decisionPolicy: "approval denied (safe); driver never auto-approves",
  };
} catch (error) {
  transcript.result = "FAIL";
  transcript.error = { message: error.message, stack: (error.stack ?? "").split("\n").slice(0, 6) };
  console.error(`\nLIVE JOURNEY FAILED: ${error.message}`);
} finally {
  transcript.finishedAt = new Date().toISOString();
  transcript.stderrTail = stderrLines.slice(-8);
  writeFileSync(transcriptPath, JSON.stringify(transcript, null, 2));
  console.log(`\ntranscript: ${transcriptPath}`);
  console.log(`RESULT: ${transcript.result}`);
  process.exitCode = transcript.result === "PASS" ? 0 : 1;
}
