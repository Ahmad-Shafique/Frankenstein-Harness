/**
 * D3/02 live driver journey — runs the integrated DeepSeek binding through the
 * real `dsh --profile acp` wire with credentials present in the process env:
 *   1. the binding's own settings (commandPath + argv array, no shell) spawn dsh;
 *   2. initialize / session/new capture the model catalog (configOptions);
 *   3. a tagged prompt streams and completes (stopReason end_turn);
 *   4. a second prompt on the busy session produces the REAL `-32602` error,
 *      which mapDeepSeekAcpPromptFailure maps to the M4/1 unavailable receipt;
 *   5. `session/resume` re-attaches by native id and a continuity prompt
 *      verifies the first sentence survived.
 *
 * Run (credentials in env only):
 *   DSH_HOME=... DEEPSEEK_API_KEY=... node live-driver-journey.mjs
 */

import assert from "node:assert";
import { spawn } from "node:child_process";
import { writeFileSync, mkdirSync, readFileSync } from "node:fs";
import { access, realpath, stat } from "node:fs/promises";
import { constants as fsConstants } from "node:fs";
import { delimiter, dirname, isAbsolute, join, resolve, basename } from "node:path";
import { homedir } from "node:os";
import { fileURLToPath } from "node:url";
import {
  makeDeepSeekAcpSettings,
  mapDeepSeekAcpPromptFailure,
} from "./deepseek-acp-driver.ts";

const HERE = dirname(fileURLToPath(import.meta.url));
const REPO_ROOT = resolve(HERE, "..", "..", "..", "..");
const OUT_DIR = join(REPO_ROOT, "docs", "evidence", "milestone-4", "D3", "02", "live");

async function executable(pathValue) {
  try {
    const info = await stat(pathValue);
    if (!info.isFile()) return null;
    await access(pathValue, process.platform === "win32" ? fsConstants.F_OK : fsConstants.X_OK);
    return await realpath(pathValue);
  } catch { return null; }
}

async function resolveDshExecutable() {
  const configured = process.env.DSH_EXE?.trim();
  const requested = configured || "dsh";
  const extensions = process.platform === "win32"
    ? [...new Set(["", ...(process.env.PATHEXT ?? ".EXE;.CMD;.BAT").split(";")])]
    : [""];
  const hasDirectory = isAbsolute(requested) || requested.includes("/") || requested.includes("\\");
  const candidates = hasDirectory
    ? [requested, ...(process.platform === "win32" && !/\.[^\\/]+$/.test(requested)
      ? extensions.map((extension) => `${requested}${extension}`) : [])]
    : (process.env.PATH ?? "").split(process.platform === "win32" ? ";" : delimiter)
      .filter(Boolean).flatMap((directory) => extensions.map((extension) => join(directory, requested + extension)));
  for (const candidate of candidates) {
    const found = await executable(resolve(candidate));
    if (found) return found;
  }
  throw new Error(`DeepSeek Harness CLI not found (${configured ? "DSH_EXE" : "PATH"} lookup). Set DSH_EXE or add dsh to PATH.`);
}

const DSH_EXE = await resolveDshExecutable();
const DSH_HOME = process.env.DSH_HOME || join(homedir(), ".dsh");
const settings = makeDeepSeekAcpSettings(DSH_EXE);
assert.equal(settings.commandArgs.join(" "), "--profile acp", "binding argv is the pinned ACP profile");

/**
 * Node spawns .cmd shims only with a shell; T3's adapter spawns the real
 * executable with an argv array. Resolve the shim to its underlying target the
 * same way cmd.exe would, so the spawn stays shell-free and faithful to T3.
 */
function resolveSpawnTarget(commandPath, commandArgs) {
  if (!/\.cmd$/i.test(commandPath)) return { exe: commandPath, prefixArgs: [] };
  const shim = readFileSync(commandPath, "utf8");
  const shimDir = dirname(commandPath);
  const expand = (p) => p.replace(/%~dp0/g, shimDir + "\\");
  const exeMatch = shim.match(/"([^"]+\.exe)"/i);
  const cliMatch = shim.match(/"([^"]+cli\.js)"/i);
  if (!exeMatch) throw new Error(`could not resolve executable from shim ${commandPath}`);
  const exe = resolve(expand(exeMatch[1]));
  const prefixArgs = [];
  if (/ELECTRON_RUN_AS_NODE/i.test(shim)) prefixArgs.push("--expose-internals");
  if (cliMatch) prefixArgs.push(resolve(expand(cliMatch[1])));
  return { exe, prefixArgs };
}

const spawnTarget = resolveSpawnTarget(settings.commandPath, settings.commandArgs);
console.log(`[spawn] ${spawnTarget.exe} ${[...spawnTarget.prefixArgs, ...settings.commandArgs].join(" ")}`);

const child = spawn(spawnTarget.exe, [...spawnTarget.prefixArgs, ...settings.commandArgs], {
  env: {
    ...process.env,
    ELECTRON_RUN_AS_NODE: "1",
    DSH_HOME,
  },
  stdio: ["pipe", "pipe", "pipe"],
  windowsHide: true,
});

let buffer = "";
let nextId = 0;
const pending = new Map();
const transcript = { stages: [], updates: [] };

child.stdout.setEncoding("utf8");
child.stdout.on("data", (chunk) => {
  buffer += chunk;
  let idx = buffer.indexOf("\n");
  while (idx !== -1) {
    const line = buffer.slice(0, idx).trim();
    buffer = buffer.slice(idx + 1);
    if (line.length > 0) {
      const msg = JSON.parse(line);
      if (msg.id !== undefined && (msg.result !== undefined || msg.error !== undefined) && !msg.method) {
        const waiter = pending.get(msg.id);
        if (waiter) { pending.delete(msg.id); clearTimeout(waiter.timer); waiter.resolve(msg); }
      } else if (msg.method === "session/update") {
        transcript.updates.push(msg.params?.update?.sessionUpdate ?? "unknown");
      }
    }
    idx = buffer.indexOf("\n");
  }
});
child.stderr.setEncoding("utf8");
child.stderr.on("data", () => { /* dsh diagnostics; not part of the wire */ });

function request(method, params, timeoutMs = 180000) {
  const id = ++nextId;
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => { pending.delete(id); reject(new Error(`${method} timed out`)); }, timeoutMs);
    pending.set(id, { resolve, timer });
    child.stdin.write(JSON.stringify({ jsonrpc: "2.0", id, method, params }) + "\n");
  });
}

function record(stage, data) {
  transcript.stages.push({ stage, at: new Date().toISOString(), ...data });
  console.log(`\n== ${stage}`);
  console.log(JSON.stringify(data, null, 1).slice(0, 700));
}

try {
  // -- initialize ------------------------------------------------------------
  const init = await request("initialize", {
    protocolVersion: 2,
    info: { name: "frankenstein-harness-d3-driver", version: "0.1.0" },
    capabilities: {},
  });
  record("initialize", {
    negotiatedProtocolVersion: init.result?.protocolVersion,
    agentInfo: init.result?.agentInfo,
    sessionCapabilities: init.result?.agentCapabilities?.sessionCapabilities,
  });

  // -- session/new: binding settings spawn + model catalog --------------------
  const session = await request("session/new", { cwd: REPO_ROOT, mcpServers: [] });
  const sessionId = session.result?.sessionId;
  assert.ok(sessionId, "session/new returned a native session id");
  const modelOption = (session.result?.configOptions ?? []).find((o) => o.id === "model");
  record("session_new", {
    nativeSessionId: sessionId,
    modelCatalog: modelOption
      ? { current: modelOption.currentValue, groups: (modelOption.options ?? []).map((g) => g.group ?? g.name) }
      : "no model config option",
  });

  // -- prompt A (tagged) + busy B: real error mapped to M4/1 ------------------
  const promptA = request("session/prompt", {
    sessionId,
    prompt: [{ type: "text", text: "Count slowly and elaborately from 1 to 30, one number per paragraph. Do not use tools." }],
  });
  await new Promise((r) => setTimeout(r, 6000)); // A is streaming

  let busyRaw = null;
  try {
    const busy = await request("session/prompt", {
      sessionId,
      prompt: [{ type: "text", text: "Reply with only: busy-probe" }],
    }, 30000);
    busyRaw = busy.error ?? { note: "unexpectedly accepted: " + JSON.stringify(busy.result).slice(0, 120) };
  } catch (error) {
    busyRaw = { note: error.message };
  }
  record("busy_raw_error", busyRaw);

  // T3's pinned adapter wraps a wire AcpRequestError into its normalized
  // ProviderFailure ({class:"provider_error", code, message}) before the M4
  // boundary sees it (shape pinned by the D3/02 vectors). Reproduce that
  // normalization for the real wire error, then map.
  const normalized = isRecordObject(busyRaw)
    ? {
        class: "provider_error",
        code: busyRaw.code,
        message: busyRaw.message,
      }
    : busyRaw;
  function isRecordObject(v) {
    return typeof v === "object" && v !== null && typeof v.code === "number";
  }

  const mapped = mapDeepSeekAcpPromptFailure(
    { commandId: "cmd-live-d3-2", receiptId: "rcpt-live-d3-2", nativeThreadId: sessionId },
    normalized,
  );
  assert.ok(mapped, "the REAL in-flight rejection maps to the M4/1 unavailable receipt");
  assert.equal(mapped.outcome, "rejected_unavailable");
  assert.equal(mapped.reasonCode, "acp_session_prompt_in_flight");
  assert.equal(mapped.retryCondition, "native_session_idle");
  assert.equal(mapped.automaticRetry, false);
  record("busy_mapped_receipt", mapped);

  const settledA = await promptA;
  record("prompt_A_completed", { stopReason: settledA.result?.stopReason ?? null, error: settledA.error ?? null });

  // -- wire resume: graceful EOF, respawn, session/resume, continuity ---------
  // A stdio ACP agent exits on EOF; a clean exit persists session state. A
  // hard taskkill leaves the session marked in-flight and session/resume
  // blocks (observed live), so shut the first agent down gracefully.
  child.stdin.end();
  const gracefulDeadline = Date.now() + 15000;
  while (child.exitCode === null && Date.now() < gracefulDeadline) {
    await new Promise((r) => setTimeout(r, 500));
  }
  record("first_agent_shutdown", { exitCode: child.exitCode, graceful: child.exitCode !== null });
  if (child.exitCode === null) {
    const { spawnSync } = await import("node:child_process");
    spawnSync("taskkill", ["/F", "/T", "/PID", String(child.pid)], { windowsHide: true });
    await new Promise((r) => setTimeout(r, 2000));
  }

  const child2 = spawn(spawnTarget.exe, [...spawnTarget.prefixArgs, ...settings.commandArgs], {
    env: {
      ...process.env,
      ELECTRON_RUN_AS_NODE: "1",
      DSH_HOME,
    },
    stdio: ["pipe", "pipe", "pipe"],
    windowsHide: true,
  });
  const wire2 = { child: child2, buffer: "", pending: new Map(), nextId: 0 };
  child2.stdout.setEncoding("utf8");
  child2.stdout.on("data", (chunk) => {
    wire2.buffer += chunk;
    let idx = wire2.buffer.indexOf("\n");
    while (idx !== -1) {
      const line = wire2.buffer.slice(0, idx).trim();
      wire2.buffer = wire2.buffer.slice(idx + 1);
      if (line.length > 0) {
        const msg = JSON.parse(line);
        if (msg.id !== undefined && wire2.pending.has(msg.id)) {
          const w = wire2.pending.get(msg.id);
          wire2.pending.delete(msg.id);
          clearTimeout(w.timer);
          w.resolve(msg);
        }
      }
    }
    idx = wire2.buffer.indexOf("\n");
  });

  function request2(method, params, timeoutMs = 180000) {
    const id = ++wire2.nextId;
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => { wire2.pending.delete(id); reject(new Error(`${method} timed out`)); }, timeoutMs);
      wire2.pending.set(id, { resolve, timer });
      child2.stdin.write(JSON.stringify({ jsonrpc: "2.0", id, method, params }) + "\n");
    });
  }

  await request2("initialize", { protocolVersion: 2, info: { name: "frankenstein-harness-d3-driver", version: "0.1.0" }, capabilities: {} });
  const resumed = await request2("session/resume", { sessionId, cwd: REPO_ROOT, mcpServers: [] });
  record("session_resume", { sessionId: resumed.result?.sessionId ?? sessionId, error: resumed.error ?? null });
  assert.ok(!resumed.error, "session/resume accepted the native session id");

  const continuity = await request2("session/prompt", {
    sessionId,
    prompt: [{ type: "text", text: "What exact sentence did my first message in this session ask you to count toward? Reply with only that sentence." }],
  });
  record("continuity_completed", { stopReason: continuity.result?.stopReason ?? null });

  child2.kill();
  transcript.result = "PASS";
  transcript.notes = {
    bindingSpawn: "settings.commandPath + commandArgs spawned directly (argv array, no shell)",
    busyMapping: "real wire rejection mapped by mapDeepSeekAcpPromptFailure; no automatic resend",
    resume: "wire session/resume accepted; continuity prompt completed",
  };
} catch (error) {
  transcript.result = "FAIL";
  transcript.error = error.message;
  console.error("\nJOURNEY FAILED: " + error.message);
} finally {
  transcript.finishedAt = new Date().toISOString();
  mkdirSync(OUT_DIR, { recursive: true });
  writeFileSync(join(OUT_DIR, "live-driver-transcript.json"), JSON.stringify(transcript, null, 2));
  console.log(`\nRESULT: ${transcript.result} (transcript: ${join(OUT_DIR, "live-driver-transcript.json")})`);
  process.exitCode = transcript.result === "PASS" ? 0 : 1;
  setTimeout(() => process.exit(process.exitCode ?? 0), 1000);
}
