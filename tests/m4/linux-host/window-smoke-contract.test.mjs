// Window-smoke contract between LinuxHost (--smoke-handshake) and the Electron shell (slice S02).
// The host must flush the hello-ack frame before it stops, and the shell must treat only a
// coordinator-backed hello-ack as success.
import assert from "node:assert/strict";
import { spawn, spawnSync } from "node:child_process";
import { randomBytes, randomUUID } from "node:crypto";
import fs from "node:fs";
import net from "node:net";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";

const repo = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../../..");
const MAIN = path.join(repo, "src/Desktop.Linux/main.mjs");
const uiDirectory = path.join(repo, "integrations/t3/desktop-ui");
const coordinatorDll = path.join(repo, "src/Coordinator/bin/Debug/net9.0/Coordinator.dll");
const linuxHostDll = path.join(repo, "src/LinuxHost/bin/Debug/net9.0/LinuxHost.dll");
const localDotnet = path.join(os.homedir(), ".dotnet", "dotnet");
const dotnet = process.env.DOTNET || (fs.existsSync(localDotnet) ? localDotnet : "dotnet");
const RUNS = 10;

async function loadShellDecision() {
  const probe = spawnSync(process.execPath, ["--input-type=module", "-e",
    `await import(${JSON.stringify(MAIN)}); console.log("IMPORTED-CLEANLY");`], { encoding: "utf8", timeout: 15_000 });
  if (probe.status !== 0 || !probe.stdout.includes("IMPORTED-CLEANLY")) {
    throw new Error(`main.mjs runs its CLI on import (exit=${probe.status}): ${probe.stderr.trim().slice(0, 300)}`);
  }
  const { smokeHandshakeExitCode } = await import(MAIN);
  assert.equal(typeof smokeHandshakeExitCode, "function", "main.mjs must export smokeHandshakeExitCode");
  return smokeHandshakeExitCode;
}

function startHost(pipe, env) {
  const child = spawn(dotnet, [linuxHostDll, "--pipe", pipe, "--ui-dir", uiDirectory, "--smoke-handshake"], {
    env, stdio: ["ignore", "pipe", "pipe"],
  });
  let stdout = "";
  let stderr = "";
  child.stdout.setEncoding("utf8");
  child.stderr.setEncoding("utf8");
  child.stderr.on("data", (c) => { stderr += c; });
  const exited = new Promise((resolve) => child.once("exit", (code, signal) => resolve({ code, signal })));
  const ready = new Promise((resolve, reject) => {
    const timer = setTimeout(() => reject(new Error(`READY timeout; stderr=${stderr}`)), 20_000);
    child.stdout.on("data", (chunk) => {
      stdout += chunk;
      const match = /READY url=(\S+) token=(\S+)/.exec(stdout);
      if (match) { clearTimeout(timer); resolve({ url: match[1], token: match[2] }); }
    });
    exited.then(({ code }) => { clearTimeout(timer); reject(new Error(`host exited ${code} before READY; ${stderr}`)); });
  });
  return { child, ready, exited, output: () => ({ stdout, stderr }) };
}

function withTimeout(promise, ms, label) {
  let timer;
  return Promise.race([
    promise.finally(() => clearTimeout(timer)),
    new Promise((_, reject) => { timer = setTimeout(() => reject(new Error(`${label} did not finish in ${ms} ms`)), ms); }),
  ]);
}

async function handshake(pipe, env) {
  const host = startHost(pipe, env);
  try {
    const { url, token } = await host.ready;
    const origin = new URL(url).origin;
    const frames = [];
    let socket; // held strongly for the whole exchange
    const closed = new Promise((resolve) => {
      socket = new WebSocket(`${origin.replace(/^http:/, "ws:")}/__m4_ws`, {
        headers: { Authorization: `Bearer ${token}`, Origin: origin },
      });
      socket.addEventListener("open", () => socket.send(JSON.stringify({ type: "hello", sentAt: Date.now() })));
      socket.addEventListener("message", (event) => frames.push(String(event.data)));
      socket.addEventListener("close", (event) => resolve(event.code));
      socket.addEventListener("error", () => {});
    });
    // Record timeouts as observations rather than throwing, so every run is reported.
    const closeCode = await withTimeout(closed, 10_000, "websocket close").catch(() => "no-close-within-10s");
    const exit = await withTimeout(host.exited, 10_000, "LinuxHost exit").catch(() => ({ code: "no-exit-within-10s" }));
    return { frames, closeCode, exit, ...host.output() };
  } finally {
    if (host.child.exitCode === null) host.child.kill("SIGKILL");
  }
}

function helloAck(frames) {
  for (const raw of frames) {
    try {
      const parsed = JSON.parse(raw);
      if (parsed?.type === "hello-ack") return parsed;
    } catch { /* incomplete or non-JSON frame */ }
  }
  return null;
}

function startCoordinator(t) {
  assert.ok(fs.existsSync(coordinatorDll), `build the Coordinator first: ${coordinatorDll}`);
  assert.ok(fs.existsSync(linuxHostDll), `build LinuxHost first: ${linuxHostDll}`);
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "fh-s02-smoke-"));
  const env = { ...process.env, TMPDIR: tmp };
  const pipe = `fh-s02-ws-${process.pid}`;
  const server = spawn(dotnet, [coordinatorDll, "serve", path.join(tmp, "state"), pipe], { env, stdio: "ignore" });
  t.after(() => { server.kill("SIGTERM"); fs.rmSync(tmp, { recursive: true, force: true }); });
  return { env, pipe };
}

async function waitForCoordinator(env, pipe) {
  for (let i = 0; i < 100; i += 1) {
    const res = spawnSync(dotnet, [coordinatorDll, "send", pipe, randomUUID(), "/status"], { env, encoding: "utf8", timeout: 10_000 });
    if (res.status === 0) return;
    await new Promise((r) => setTimeout(r, 200));
  }
  throw new Error("Coordinator never answered /status");
}

test(`coordinator hello-ack is flushed before the host stops, ${RUNS} consecutive runs`, { timeout: 300_000 }, async (t) => {
  const { env, pipe } = startCoordinator(t);
  await waitForCoordinator(env, pipe);
  // Host side first, so a host regression is reported even if the shell module cannot load.
  const failures = [];
  const acks = [];
  for (let run = 1; run <= RUNS; run += 1) {
    const result = await handshake(pipe, env);
    const ack = helloAck(result.frames);
    t.diagnostic(`run ${run}: frames=${result.frames.length} echoMode=${ack?.echoMode ?? "none"} ` +
      `close=${result.closeCode} hostExit=${result.exit.code}`);
    if (ack) acks.push(ack);
    if (!ack || ack.echoMode !== "coordinator" || result.exit.code !== 0 ||
        !/SMOKE-HANDSHAKE PASS echoMode=coordinator/.test(result.stdout)) {
      failures.push({ run, frames: result.frames, close: result.closeCode, exit: result.exit, stderr: result.stderr.slice(-400) });
    }
  }
  assert.deepEqual(failures, [], `${failures.length}/${RUNS} runs lost or rejected the hello-ack`);
  const decide = await loadShellDecision();
  assert.deepEqual(acks.map(decide), Array(RUNS).fill(0), "shell must exit 0 for every coordinator hello-ack");
});

test("local-binding hello-ack makes the shell exit 1", { timeout: 60_000 }, async () => {
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "fh-s02-dead-"));
  try {
    const result = await handshake(`fh-s02-dead-${randomUUID().slice(0, 8)}`, { ...process.env, TMPDIR: tmp });
    const ack = helloAck(result.frames);
    assert.ok(ack, `no hello-ack received; frames=${JSON.stringify(result.frames)}`);
    assert.equal(ack.echoMode, "local-binding");
    const decide = await loadShellDecision();
    assert.equal(decide(ack), 1);
  } finally {
    fs.rmSync(tmp, { recursive: true, force: true });
  }
});

test("a client that never reads cannot hang the host past the drain bound", { timeout: 60_000 }, async (t) => {
  const { env, pipe } = startCoordinator(t);
  await waitForCoordinator(env, pipe);
  const host = startHost(pipe, env);
  const socket = new net.Socket();
  try {
    const { url, token } = await host.ready;
    const { port, origin } = (() => { const u = new URL(url); return { port: Number(u.port), origin: u.origin }; })();
    await new Promise((resolve, reject) => socket.connect(port, "127.0.0.1", resolve).once("error", reject));
    socket.write([
      "GET /__m4_ws HTTP/1.1", `Host: 127.0.0.1:${port}`, "Upgrade: websocket", "Connection: Upgrade",
      `Sec-WebSocket-Key: ${randomBytes(16).toString("base64")}`, "Sec-WebSocket-Version: 13",
      `Authorization: Bearer ${token}`, `Origin: ${origin}`, "", "",
    ].join("\r\n"));
    await new Promise((resolve) => socket.once("data", resolve)); // 101 response
    socket.pause(); // from here on, never read again
    const payload = Buffer.from(JSON.stringify({ type: "hello" }));
    const mask = randomBytes(4);
    const masked = Buffer.from(payload.map((b, i) => b ^ mask[i % 4]));
    socket.write(Buffer.concat([Buffer.from([0x81, 0x80 | payload.length]), mask, masked]));
    const started = Date.now();
    const exit = await withTimeout(host.exited, 15_000, "LinuxHost exit with a non-reading client");
    const elapsed = Date.now() - started;
    t.diagnostic(`host exit=${exit.code} after ${elapsed} ms with a non-reading client`);
    assert.equal(exit.code, 0);
    assert.ok(elapsed < 10_000, `host took ${elapsed} ms to stop`);
  } finally {
    socket.destroy();
    if (host.child.exitCode === null) host.child.kill("SIGKILL");
  }
});
