import assert from "node:assert/strict";
import { createHash, randomBytes } from "node:crypto";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { mkdir, mkdtemp, rm } from "node:fs/promises";
import net from "node:net";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";
import { waitFor } from "../../../integrations/t3/desktop-ui/tests/harness/cdp-harness.mjs";

const repo = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../../..");
const uiDirectory = path.join(repo, "integrations/t3/desktop-ui");
const linuxHostProject = path.join(repo, "src/LinuxHost/LinuxHost.csproj");
const dotnet = process.env.DOTNET || "dotnet";

function startLinuxHost(pipeName, tempRoot) {
  const child = spawn(
    dotnet,
    [
      "run",
      "--project",
      linuxHostProject,
      "--configuration",
      "Debug",
      "--no-launch-profile",
      "--",
      "--pipe",
      pipeName,
      "--ui-dir",
      uiDirectory,
    ],
    {
      cwd: repo,
      detached: true,
      windowsHide: true,
      stdio: ["ignore", "pipe", "pipe"],
      env: { ...process.env, TMPDIR: tempRoot, DOTNET_CLI_TELEMETRY_OPTOUT: "1", DOTNET_NOLOGO: "1" },
    },
  );
  const record = { child, pid: child.pid, stdout: "", stderr: "" };
  child.stdout.setEncoding("utf8");
  child.stderr.setEncoding("utf8");
  child.stdout.on("data", (chunk) => {
    record.stdout += chunk;
  });
  child.stderr.on("data", (chunk) => {
    record.stderr += chunk;
  });
  return record;
}

async function stopChild(record) {
  if (!record?.pid) return;
  try {
    process.kill(-record.pid, "SIGTERM");
  } catch {
    return;
  }
  const exited = await Promise.race([
    once(record.child, "exit").then(() => true),
    new Promise((resolve) => setTimeout(() => resolve(false), 3000)),
  ]);
  if (!exited) {
    try {
      process.kill(-record.pid, "SIGKILL");
    } catch {}
    await Promise.race([
      once(record.child, "exit"),
      new Promise((resolve) => setTimeout(resolve, 2000)),
    ]);
  }
}

async function rawHttpUpgrade(port, requestPath, headers) {
  return new Promise((resolve, reject) => {
    const socket = net.createConnection({ host: "127.0.0.1", port });
    const timer = setTimeout(() => {
      socket.destroy();
      reject(new Error(`rawHttpUpgrade timeout for ${requestPath}`));
    }, 5000);
    let data = "";
    socket.on("connect", () => {
      const lines = [`GET ${requestPath} HTTP/1.1`];
      for (const [key, value] of Object.entries(headers)) {
        lines.push(`${key}: ${value}`);
      }
      socket.write(`${lines.join("\r\n")}\r\n\r\n`);
    });
    socket.on("data", (chunk) => {
      data += chunk.toString("utf8");
      if (data.includes("\r\n\r\n")) {
        clearTimeout(timer);
        socket.destroy();
        const statusLine = data.split("\r\n")[0] ?? "";
        const match = /^HTTP\/1\.\d\s+(\d+)/.exec(statusLine);
        resolve({ status: match ? Number(match[1]) : 0, raw: data });
      }
    });
    socket.on("end", () => {
      clearTimeout(timer);
      const statusLine = data.split("\r\n")[0] ?? "";
      const match = /^HTTP\/1\.\d\s+(\d+)/.exec(statusLine);
      resolve({ status: match ? Number(match[1]) : 0, raw: data });
    });
    socket.on("error", (err) => {
      clearTimeout(timer);
      reject(err);
    });
  });
}

test("LoopbackWebHost enforces trust boundary, method gate, origin checks, and DoS caps", async (t) => {
  const tempRoot = await mkdtemp(path.join(os.tmpdir(), "m4-loopback-sec-"));
  const pipeName = `fh-sec-${createHash("sha256").update(tempRoot).digest("hex").slice(0, 16)}`;
  await mkdir(tempRoot, { recursive: true });
  const linuxHost = startLinuxHost(pipeName, tempRoot);

  t.after(async () => {
    await stopChild(linuxHost);
    await rm(tempRoot, { recursive: true, force: true, maxRetries: 4, retryDelay: 200 });
  });

  const ready = await waitFor(() => {
    if (linuxHost.child.exitCode !== null) {
      throw new Error(`LinuxHost exited early: ${linuxHost.stderr}`);
    }
    const match = linuxHost.stdout.match(
      /(?:^|\n)READY url=(http:\/\/127\.0\.0\.1:(\d+)\/\S*) token=([0-9a-f]{64})(?:\r?\n|$)/,
    );
    return match ? { url: match[1], port: Number(match[2]), token: match[3] } : null;
  }, "LinuxHost READY line", 20000);

  const origin = `http://127.0.0.1:${ready.port}`;
  const hostHeader = `127.0.0.1:${ready.port}`;

  // 1. Unauthenticated GET /__m4_shim.js even with matching Host and Origin -> 401, no token or WebSocket.
  {
    const res = await fetch(`${origin}/__m4_shim.js`, {
      headers: { Host: hostHeader, Origin: origin, "Sec-Fetch-Site": "same-origin" },
    });
    const body = await res.text();
    assert.equal(res.status, 401, `expected 401 for unauthenticated GET /__m4_shim.js, got ${res.status}`);
    assert.equal(body.includes(ready.token), false, "401 body must not leak token");
    assert.equal(body.includes("WebSocket"), false, "401 body must not contain WebSocket");
  }

  // 2. Unauthenticated POST /__m4_shim.js -> 405 (method gate precedes route dispatch).
  {
    const res = await fetch(`${origin}/__m4_shim.js`, {
      method: "POST",
      headers: { Host: hostHeader, Origin: origin },
    });
    const body = await res.text();
    assert.equal(res.status, 405, `expected 405 for POST /__m4_shim.js, got ${res.status}`);
    assert.equal(body.includes(ready.token), false, "405 body must not leak token");
    assert.equal(body.includes("WebSocket"), false, "405 body must not contain WebSocket");
  }

  // 3. Valid credential with Origin: http://evil.example -> 403.
  {
    const authRes = await fetch(`${origin}/__m4_auth`, {
      method: "POST",
      headers: { Authorization: `Bearer ${ready.token}`, Origin: "http://evil.example" },
    });
    assert.equal(authRes.status, 403, `expected 403 for POST /__m4_auth with evil Origin, got ${authRes.status}`);
    assert.equal(authRes.headers.get("set-cookie"), null, "403 must not mint a session cookie");

    const shimRes = await fetch(`${origin}/__m4_shim.js`, {
      headers: { Authorization: `Bearer ${ready.token}`, Origin: "http://evil.example" },
    });
    const shimBody = await shimRes.text();
    assert.equal(shimRes.status, 403, `expected 403 for GET /__m4_shim.js with evil Origin, got ${shimRes.status}`);
    assert.equal(shimBody.includes("WebSocket"), false, "403 body must not contain shim script");

    const wsEvil = await rawHttpUpgrade(ready.port, "/__m4_ws", {
      Host: hostHeader,
      Connection: "Upgrade",
      Upgrade: "websocket",
      "Sec-WebSocket-Version": "13",
      "Sec-WebSocket-Key": randomBytes(16).toString("base64"),
      Authorization: `Bearer ${ready.token}`,
      Origin: "http://evil.example",
    });
    assert.equal(wsEvil.status, 403, `expected 403 for WS upgrade with evil Origin, got ${wsEvil.status}`);
  }

  // 4. GET /?a=%ZZ -> 400, and host stays alive for a subsequent good request.
  {
    const badRes = await fetch(`${origin}/?a=%ZZ`);
    assert.equal(badRes.status, 400, `expected 400 for malformed query escape GET /?a=%ZZ, got ${badRes.status}`);

    const goodRes = await fetch(`${origin}/`);
    assert.equal(goodRes.status, 200, "host must remain alive and answer 200 after malformed query");
    assert.equal(linuxHost.child.exitCode, null, "LinuxHost process must remain running");
  }

  // Positive auth flow: POST /__m4_auth mints HttpOnly; SameSite=Strict cookie; shim has CORP & zero token bytes;
  // WebSocket accepts Bearer header & cookie, and rejects ?token=.
  {
    const authRes = await fetch(`${origin}/__m4_auth`, {
      method: "POST",
      headers: { Authorization: `Bearer ${ready.token}`, Origin: origin },
    });
    assert.equal(authRes.status, 200, `expected 200 from POST /__m4_auth, got ${authRes.status}`);
    const setCookie = authRes.headers.get("set-cookie") ?? "";
    assert.match(setCookie, /^__m4_session=[0-9a-f]+;/, "Set-Cookie must mint __m4_session");
    assert.match(setCookie, /HttpOnly/i, "session cookie must be HttpOnly");
    assert.match(setCookie, /SameSite=Strict/i, "session cookie must be SameSite=Strict");
    assert.equal(setCookie.includes(ready.token), false, "session cookie must not equal raw bearer token");

    const cookiePair = setCookie.split(";")[0];
    const shimRes = await fetch(`${origin}/__m4_shim.js`, {
      headers: { Cookie: cookiePair, "Sec-Fetch-Site": "same-origin" },
    });
    const shimBody = await shimRes.text();
    assert.equal(shimRes.status, 200, `expected 200 for authenticated GET /__m4_shim.js, got ${shimRes.status}`);
    assert.equal(
      shimRes.headers.get("cross-origin-resource-policy"),
      "same-origin",
      "shim must carry Cross-Origin-Resource-Policy: same-origin",
    );
    assert.equal(shimBody.includes(ready.token), false, "shim body must contain zero token bytes");
    assert.equal(shimBody.includes("?token="), false, "shim body must not put token in query string");
    assert.equal(shimBody.includes(`ws://127.0.0.1:${ready.port}/__m4_ws`), true, "shim must open /__m4_ws");

    const wsQueryToken = await rawHttpUpgrade(ready.port, `/__m4_ws?token=${ready.token}`, {
      Host: hostHeader,
      Connection: "Upgrade",
      Upgrade: "websocket",
      "Sec-WebSocket-Version": "13",
      "Sec-WebSocket-Key": randomBytes(16).toString("base64"),
      Origin: origin,
    });
    assert.equal(wsQueryToken.status, 401, "WS upgrade with ?token= query parameter must be rejected with 401");

    const wsBearer = await rawHttpUpgrade(ready.port, "/__m4_ws", {
      Host: hostHeader,
      Connection: "Upgrade",
      Upgrade: "websocket",
      "Sec-WebSocket-Version": "13",
      "Sec-WebSocket-Key": randomBytes(16).toString("base64"),
      Authorization: `Bearer ${ready.token}`,
      Origin: origin,
    });
    assert.equal(wsBearer.status, 101, `expected 101 for WS upgrade with Bearer token, got ${wsBearer.status}`);

    const wsCookie = await rawHttpUpgrade(ready.port, "/__m4_ws", {
      Host: hostHeader,
      Connection: "Upgrade",
      Upgrade: "websocket",
      "Sec-WebSocket-Version": "13",
      "Sec-WebSocket-Key": randomBytes(16).toString("base64"),
      Cookie: cookiePair,
      Origin: origin,
    });
    assert.equal(wsCookie.status, 101, `expected 101 for WS upgrade with session cookie, got ${wsCookie.status}`);
  }

  // 5. More than 32 stalled sockets dripping a byte at a time -> excess get 429 or are closed,
  //    and a valid authenticated request still completes within 2 seconds.
  {
    const totalFlood = 42;
    const sockets = [];
    const intervals = [];
    let rejectedCount = 0;

    try {
      for (let i = 0; i < totalFlood; i++) {
        const sock = net.createConnection({ host: "127.0.0.1", port: ready.port });
        let data = "";
        let closedOrRejected = false;
        const markRejected = () => {
          if (!closedOrRejected) {
            closedOrRejected = true;
            rejectedCount++;
          }
        };
        sock.on("connect", () => {
          sock.write("GET / HTTP/1.1\r\n");
          const iv = setInterval(() => {
            if (!sock.destroyed && sock.writable) {
              sock.write("X");
            }
          }, 250);
          intervals.push(iv);
        });
        sock.on("data", (chunk) => {
          data += chunk.toString("utf8");
          if (data.startsWith("HTTP/1.1 429")) {
            markRejected();
          }
        });
        sock.on("end", markRejected);
        sock.on("close", markRejected);
        sock.on("error", markRejected);
        sockets.push(sock);
      }

      await waitFor(
        () => (rejectedCount >= totalFlood - 32 ? rejectedCount : null),
        "excess stalled sockets (>32) to receive 429 or close",
        4000,
      );

      const started = performance.now();
      const validRes = await fetch(`${origin}/__m4_auth`, {
        method: "POST",
        headers: { Authorization: `Bearer ${ready.token}`, Origin: origin },
        signal: AbortSignal.timeout(2000),
      });
      const elapsedMs = performance.now() - started;
      assert.equal(validRes.status, 200, "valid authenticated request must succeed under stalled-socket flood");
      assert.ok(elapsedMs < 2000, `valid authenticated request took ${elapsedMs.toFixed(1)} ms (limit 2000 ms)`);
    } finally {
      for (const iv of intervals) clearInterval(iv);
      for (const sock of sockets) sock.destroy();
    }
  }
});
