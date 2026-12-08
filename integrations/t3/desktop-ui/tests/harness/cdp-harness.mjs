import { spawn } from "node:child_process";
import { once } from "node:events";
import { createServer } from "node:http";
import { createServer as createNetServer } from "node:net";
import { readFile, rm } from "node:fs/promises";
import path from "node:path";

export function mimeType(filePath) {
  if (filePath.endsWith(".html")) return "text/html; charset=utf-8";
  if (filePath.endsWith(".css")) return "text/css; charset=utf-8";
  if (filePath.endsWith(".js") || filePath.endsWith(".mjs")) return "text/javascript; charset=utf-8";
  if (filePath.endsWith(".json")) return "application/json; charset=utf-8";
  return "application/octet-stream";
}

export async function unusedPort() {
  const server = createNetServer();
  server.listen(0, "127.0.0.1");
  await once(server, "listening");
  const { port } = server.address();
  await new Promise((resolve, reject) => server.close((error) => error ? reject(error) : resolve()));
  return port;
}

export async function startStaticServer(root, { transform = (_relative, body) => body,
  cacheControl = null } = {}) {
  const resolvedRoot = path.resolve(root);
  const server = createServer(async (request, response) => {
    try {
      const requestUrl = new URL(request.url ?? "/", "http://127.0.0.1");
      const relative = decodeURIComponent(requestUrl.pathname).replace(/^\/+/, "") || "index.html";
      const filePath = path.resolve(resolvedRoot, relative);
      if (filePath !== resolvedRoot && !filePath.startsWith(`${resolvedRoot}${path.sep}`)) {
        response.writeHead(403).end("Forbidden");
        return;
      }
      const body = transform(relative, await readFile(filePath));
      const headers = { "Content-Type": mimeType(filePath) };
      if (cacheControl != null) headers["Cache-Control"] = cacheControl;
      response.writeHead(200, headers).end(body);
    } catch {
      response.writeHead(404).end("Not found");
    }
  });
  server.listen(0, "127.0.0.1");
  await once(server, "listening");
  return { server, port: server.address().port };
}

export async function waitFor(predicate, label, timeoutMs = 15000) {
  const deadline = Date.now() + timeoutMs;
  let lastError;
  while (Date.now() < deadline) {
    try {
      const result = await predicate();
      if (result) return result;
    } catch (error) {
      lastError = error;
    }
    await new Promise((resolve) => setTimeout(resolve, 100));
  }
  throw new Error(`Timed out waiting for ${label}${lastError ? `: ${lastError.message}` : ""}`);
}

export function createCdpClient(socketUrl, { requestTimeoutMs = 10000 } = {}) {
  const socket = new WebSocket(socketUrl);
  const pending = new Map();
  let nextId = 0;
  let closed = false;
  const rejectPending = (error) => {
    for (const waiting of pending.values()) {
      clearTimeout(waiting.timer);
      waiting.reject(error);
    }
    pending.clear();
  };
  socket.addEventListener("message", (event) => {
    let message;
    try { message = JSON.parse(String(event.data)); }
    catch (error) { rejectPending(error); return; }
    if (message.id === undefined) return;
    const waiting = pending.get(message.id);
    if (!waiting) return;
    pending.delete(message.id);
    clearTimeout(waiting.timer);
    if (message.error) waiting.reject(new Error(message.error.message));
    else waiting.resolve(message.result ?? {});
  });
  socket.addEventListener("close", () => {
    closed = true;
    rejectPending(new Error("CDP socket closed"));
  });
  socket.addEventListener("error", () => rejectPending(new Error("CDP socket error")));
  return {
    socket,
    connect() {
      if (socket.readyState === WebSocket.OPEN) return Promise.resolve();
      return new Promise((resolve, reject) => {
        socket.addEventListener("open", resolve, { once: true });
        socket.addEventListener("error", reject, { once: true });
        socket.addEventListener("close", () => reject(new Error("CDP socket closed before connect")), { once: true });
      });
    },
    send(method, params = {}) {
      const id = ++nextId;
      return new Promise((resolve, reject) => {
        if (closed || socket.readyState !== WebSocket.OPEN) {
          reject(new Error("CDP socket is not open"));
          return;
        }
        const timer = setTimeout(() => {
          pending.delete(id);
          reject(new Error(`CDP request timed out: ${method}`));
        }, requestTimeoutMs);
        pending.set(id, { resolve, reject, timer });
        try { socket.send(JSON.stringify({ id, method, params })); }
        catch (error) {
          clearTimeout(timer);
          pending.delete(id);
          reject(error);
        }
      });
    },
    close() {
      closed = true;
      rejectPending(new Error("CDP socket closed"));
      if (socket.readyState === WebSocket.OPEN || socket.readyState === WebSocket.CONNECTING) socket.close();
    },
  };
}

export function startBrowser(browserPath, debugPort, profileDir, startUrl, extraArgs = []) {
  return spawn(browserPath, [
    ...extraArgs,
    "--headless=new",
    "--disable-gpu",
    "--hide-scrollbars",
    "--no-first-run",
    "--disable-extensions",
    `--remote-debugging-port=${debugPort}`,
    `--user-data-dir=${profileDir}`,
    startUrl,
  ], { windowsHide: true, stdio: "ignore" });
}

export async function connectBrowser(browserProcess, debugPort, { timeoutMs = 15000, requestTimeoutMs = 10000 } = {}) {
  let spawnError;
  browserProcess?.once("error", (error) => { spawnError = error; });
  const targets = await waitFor(async () => {
    if (spawnError) throw spawnError;
    if (browserProcess?.exitCode !== null || browserProcess?.signalCode !== null)
      throw new Error(`browser exited with ${browserProcess?.exitCode ?? browserProcess?.signalCode}`);
    const response = await fetch(`http://127.0.0.1:${debugPort}/json/list`);
    return response.ok ? response.json() : null;
  }, "browser DevTools endpoint", timeoutMs);
  const page = targets.find((target) => target.type === "page");
  if (!page?.webSocketDebuggerUrl) throw new Error("browser did not expose a page target");
  const cdp = createCdpClient(page.webSocketDebuggerUrl, { requestTimeoutMs });
  await cdp.connect();
  try {
    await cdp.send("Page.enable");
    await cdp.send("Runtime.enable");
    return cdp;
  } catch (error) {
    cdp.close();
    throw error;
  }
}

export async function cleanupBrowser(browserProcess, cdp, server, profileDir, { profileRoot } = {}) {
  const isRunning = () => Boolean(browserProcess?.pid) && browserProcess.exitCode === null && browserProcess.signalCode === null;
  const waitForExit = async () => {
    if (!isRunning()) return;
    try { await once(browserProcess, "exit", { signal: AbortSignal.timeout(3000) }); }
    catch (error) { if (error.name !== "AbortError") throw error; }
  };
  const cleanup = async (label, action) => {
    try { await action(); }
    catch (error) { console.warn(`${label}: ${error.message}`); }
  };

  await cleanup("Chromium shutdown", async () => {
    if (!isRunning()) return;
    if (cdp?.socket.readyState === WebSocket.OPEN) {
      cdp.socket.send(JSON.stringify({ id: 999999, method: "Browser.close" }));
      await waitForExit();
    }
  });
  await cleanup("Chromium termination", async () => {
    if (!isRunning()) return;
    browserProcess.kill();
    await waitForExit();
    if (isRunning()) {
      browserProcess.kill("SIGKILL");
      await waitForExit();
    }
  });
  await cleanup("DevTools disconnect", () => cdp?.close());
  await cleanup("Fixture server shutdown", async () => {
    if (!server?.listening) return;
    const closed = new Promise((resolve, reject) => server.close((error) => error ? reject(error) : resolve()));
    server.closeAllConnections?.();
    await closed;
  });
  if (!profileDir) return;
  if (isRunning()) {
    console.warn(`Chromium still running after shutdown timeout (PID ${browserProcess.pid}); retained profile ${profileDir}`);
    return;
  }
  const resolvedProfile = path.resolve(profileDir);
  const allowedRoot = path.resolve(profileRoot ?? path.dirname(resolvedProfile));
  if (resolvedProfile !== allowedRoot && resolvedProfile.startsWith(`${allowedRoot}${path.sep}`))
    await cleanup(`Chromium profile cleanup ${resolvedProfile}`, () => rm(resolvedProfile, { recursive: true, force: true, maxRetries: 4, retryDelay: 250 }));
}
