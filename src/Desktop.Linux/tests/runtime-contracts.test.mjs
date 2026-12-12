// Cross-process contracts owned by the Electron shell (slice S02).
// Each test asserts observable behaviour at a boundary: the value handed to the
// renderer, the frame handed to the bridge, or the exit status of the CLI.
import assert from "node:assert/strict";
import { spawn, spawnSync } from "node:child_process";
import { randomUUID } from "node:crypto";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const MAIN = path.resolve(__dirname, "..", "main.mjs");
const REPO = path.resolve(__dirname, "..", "..", "..");
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

let mainModule;
async function loadMain() {
  if (mainModule) return mainModule;
  // Importing main.mjs must not launch the CLI; prove it in a child before importing here,
  // otherwise the CLI's process.exit would kill this test file instead of failing it.
  const probe = spawnSync(process.execPath, ["--input-type=module", "-e",
    `await import(${JSON.stringify(MAIN)}); console.log("IMPORTED-CLEANLY");`], { encoding: "utf8", timeout: 15_000 });
  if (probe.status !== 0 || !probe.stdout.includes("IMPORTED-CLEANLY")) {
    throw new Error(`main.mjs runs its CLI on import (exit=${probe.status}): ${probe.stderr.trim().slice(0, 300)}`);
  }
  mainModule = await import(MAIN);
  return mainModule;
}

function tempDir(t) {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "fh-s02-"));
  t.after(() => fs.rmSync(dir, { recursive: true, force: true }));
  return dir;
}

// ---- 1. Skill picker returns { name, markdown } ----

test("skill picker returns { name, markdown } for a real file", async (t) => {
  const { pickMarkdownSkill } = await loadMain();
  const file = path.join(tempDir(t), "planner skill.md");
  const markdown = "# Planner\n\nUse ünïcode — and keep lines.\n";
  fs.writeFileSync(file, markdown, "utf8");
  const chosen = await pickMarkdownSkill(async () => ({ canceled: false, filePaths: [file] }));
  assert.deepEqual(chosen, { name: "planner skill.md", markdown });
});

test("skill picker returns null on cancel", async () => {
  const { pickMarkdownSkill } = await loadMain();
  assert.equal(await pickMarkdownSkill(async () => ({ canceled: true, filePaths: [] })), null);
  assert.equal(await pickMarkdownSkill(async () => ({ canceled: false, filePaths: [] })), null);
});

test("skill picker rejects a file over the 64 KiB cap without truncating", async (t) => {
  const { pickMarkdownSkill, SKILL_MARKDOWN_MAX_BYTES } = await loadMain();
  assert.equal(SKILL_MARKDOWN_MAX_BYTES, 65536);
  const dir = tempDir(t);
  const atLimit = path.join(dir, "at-limit.md");
  fs.writeFileSync(atLimit, "a".repeat(65536));
  const ok = await pickMarkdownSkill(async () => ({ canceled: false, filePaths: [atLimit] }));
  assert.equal(ok.markdown.length, 65536);

  const big = path.join(dir, "big.md");
  fs.writeFileSync(big, "a".repeat(65537));
  await assert.rejects(pickMarkdownSkill(async () => ({ canceled: false, filePaths: [big] })),
    (error) => error instanceof Error && /64 KiB/.test(error.message) && /big\.md/.test(error.message));
});

test("skill picker rejects an unreadable file with a readable error", async (t) => {
  const { pickMarkdownSkill } = await loadMain();
  const dir = tempDir(t);
  const locked = path.join(dir, "locked.md");
  fs.writeFileSync(locked, "# locked\n");
  fs.chmodSync(locked, 0o000);
  t.after(() => { try { fs.chmodSync(locked, 0o600); } catch {} });
  const canRead = (() => { try { fs.accessSync(locked, fs.constants.R_OK); return true; } catch { return false; } })();
  const target = canRead ? path.join(dir, "missing.md") : locked;
  await assert.rejects(pickMarkdownSkill(async () => ({ canceled: false, filePaths: [target] })),
    (error) => error instanceof Error && /could not read markdown skill/i.test(error.message) &&
      error.message.includes(path.basename(target)));
});

// ---- 2. Tray Stop emits utility.assistance.action ----

test("tray Stop with an active run emits exactly one utility.assistance.action", async () => {
  const { createAssistanceStop } = await loadMain();
  const sent = [];
  const notices = [];
  const runId = randomUUID();
  const bridgeSession = randomUUID();
  const stopper = createAssistanceStop({ sendToBridge: (m) => sent.push(m), log: (m) => notices.push(m) });
  stopper.observe({ type: "hello-ack", bridgeSession, echoMode: "coordinator" });
  stopper.observe({ type: "send-ack", bridgeSession, coordinatorRunId: runId });
  stopper.stop();
  assert.equal(sent.length, 1);
  const [frame] = sent;
  assert.equal(frame.type, "utility.assistance.action");
  assert.match(frame.requestId, UUID);
  assert.equal(frame.bridgeSession, bridgeSession);
  assert.deepEqual(frame.arguments, { action: "stop", runId });
  assert.deepEqual(Object.keys(frame).sort(), ["arguments", "bridgeSession", "requestId", "type"]);
});

test("tray Stop picks up the run id from a utility-ack reply", async () => {
  const { createAssistanceStop } = await loadMain();
  const sent = [];
  const runId = randomUUID();
  const bridgeSession = randomUUID();
  const stopper = createAssistanceStop({ sendToBridge: (m) => sent.push(m), log: () => {} });
  stopper.observe({ type: "utility-ack", bridgeSession, success: true, reply: { Run: { Id: runId } } });
  stopper.stop();
  assert.equal(sent.length, 1);
  assert.equal(sent[0].arguments.runId, runId);
});

test("tray Stop with no active run emits zero bridge messages and logs a notice", async () => {
  const { createAssistanceStop } = await loadMain();
  const sent = [];
  const notices = [];
  const stopper = createAssistanceStop({ sendToBridge: (m) => sent.push(m), log: (m) => notices.push(m) });
  stopper.stop();
  stopper.observe({ type: "hello-ack", bridgeSession: randomUUID() });
  stopper.stop();
  assert.equal(sent.length, 0);
  assert.equal(notices.length, 2);
});

// ---- 3. --smoke passes a GUID command id and compares Run.Id ----

function dotnet() {
  const local = path.join(os.homedir(), ".dotnet", "dotnet");
  return fs.existsSync(local) ? local : "dotnet";
}

function coordinatorDll() {
  const dll = path.join(REPO, "src/Coordinator/bin/Debug/net9.0/Coordinator.dll");
  assert.ok(fs.existsSync(dll), `build the Coordinator first: ${dll}`);
  return dll;
}

function runCoordinator(env, ...args) {
  const res = spawnSync(dotnet(), [coordinatorDll(), ...args], { env, encoding: "utf8", timeout: 20_000 });
  return res;
}

test("--smoke exits 0 for the active run id and 3 for a wrong one", { timeout: 90_000 }, async (t) => {
  const tmp = tempDir(t);
  const env = { ...process.env, TMPDIR: tmp };
  const pipe = `fh-s02-${process.pid}`;
  const server = spawn(dotnet(), [coordinatorDll(), "serve", path.join(tmp, "state"), pipe], { env, stdio: "ignore" });
  t.after(() => server.kill("SIGTERM"));

  let goal;
  for (let i = 0; i < 100; i += 1) {
    goal = runCoordinator(env, "send", pipe, randomUUID(), "/goal s02 smoke");
    if (goal.status === 0) break;
    await new Promise((r) => setTimeout(r, 200));
  }
  assert.equal(goal.status, 0, goal.stderr);
  const runId = JSON.parse(goal.stdout).Run.Id;
  assert.match(runId, UUID);

  const smoke = (id) => spawnSync(process.execPath, [MAIN, "--smoke", pipe, id], { env, encoding: "utf8", timeout: 30_000 });
  const match = smoke(runId);
  assert.doesNotMatch(match.stderr, /FormatException/);
  assert.equal(match.status, 0, `matching run id: stderr=${match.stderr}`);
  const wrong = smoke(randomUUID());
  assert.doesNotMatch(wrong.stderr, /FormatException/);
  assert.equal(wrong.status, 3, `wrong run id: stderr=${wrong.stderr}`);
});

// ---- 4. Shell side of the window-smoke handshake ----

test("--smoke-handshake: only a coordinator hello-ack is success", async () => {
  const { smokeHandshakeExitCode } = await loadMain();
  assert.equal(smokeHandshakeExitCode({ type: "hello-ack", echoMode: "coordinator" }), 0);
  assert.equal(smokeHandshakeExitCode({ type: "hello-ack", echoMode: "local-binding" }), 1);
  assert.equal(smokeHandshakeExitCode({ type: "hello-ack" }), 1);
  assert.equal(smokeHandshakeExitCode({ type: "theme-ack" }), null);
  assert.equal(smokeHandshakeExitCode("not-json"), null);
});
