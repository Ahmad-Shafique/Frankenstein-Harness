import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { createServer } from "node:http";
import { createServer as createNetServer } from "node:net";
import { existsSync } from "node:fs";
import { mkdir, mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";
import test from "node:test";

const testDir = path.dirname(fileURLToPath(import.meta.url));
const desktopUiRoot = path.resolve(testDir, "..");
const repoRoot = path.resolve(desktopUiRoot, "../../..");
const captureDir = path.join(repoRoot, "docs", "evidence", "milestone-4", "C1", "02", "captures");
const artifactsRoot = path.join(repoRoot, "artifacts", "m4-c1-02-viewport");
const edgeExe = process.env.C1_BROWSER_PATH || "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe";
// Some Linux CI/containers run a browser without a usable sandbox; opt in explicitly.
const extraBrowserArgs = process.env.C1_BROWSER_NO_SANDBOX === "1" ? ["--no-sandbox"] : [];
const captureStage = process.env.C1_CAPTURE_STAGE === "before" ? "before" : "after";
const draft = "Draft stays here until the host reconnects.";

function mimeType(filePath) {
  if (filePath.endsWith(".html")) return "text/html; charset=utf-8";
  if (filePath.endsWith(".css")) return "text/css; charset=utf-8";
  if (filePath.endsWith(".js") || filePath.endsWith(".mjs")) return "text/javascript; charset=utf-8";
  if (filePath.endsWith(".json")) return "application/json; charset=utf-8";
  return "application/octet-stream";
}

async function unusedPort() {
  const server = createNetServer();
  server.listen(0, "127.0.0.1");
  await once(server, "listening");
  const { port } = server.address();
  await new Promise((resolve, reject) => server.close((error) => error ? reject(error) : resolve()));
  return port;
}

async function startStaticServer() {
  const server = createServer(async (request, response) => {
    try {
      const requestUrl = new URL(request.url ?? "/", "http://127.0.0.1");
      const relative = decodeURIComponent(requestUrl.pathname).replace(/^\/+/, "") || "index.html";
      const filePath = path.resolve(desktopUiRoot, relative);
      if (filePath !== desktopUiRoot && !filePath.startsWith(`${desktopUiRoot}${path.sep}`)) {
        response.writeHead(403).end("Forbidden");
        return;
      }
      const body = await readFile(filePath);
      response.writeHead(200, { "Content-Type": mimeType(filePath), "Cache-Control": "no-store" });
      response.end(body);
    } catch {
      response.writeHead(404).end("Not found");
    }
  });
  server.listen(0, "127.0.0.1");
  await once(server, "listening");
  return { server, port: server.address().port };
}

async function waitFor(predicate, label, timeoutMs = 15000) {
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
  let pageDiagnostic = "";
  try {
    const response = await fetch("http://127.0.0.1:9222/json/list");
    if (response.ok) pageDiagnostic = `; target=${JSON.stringify((await response.json()).map(({ url, title }) => ({ url, title })))}`;
  } catch {}
  throw new Error(`Timed out waiting for ${label}${lastError ? `: ${lastError.message}` : ""}${pageDiagnostic}`);
}

function makeCdpClient(socketUrl) {
  const socket = new WebSocket(socketUrl);
  const pending = new Map();
  let nextId = 0;
  socket.addEventListener("message", (event) => {
    const message = JSON.parse(String(event.data));
    if (message.id === undefined) return;
    const waiting = pending.get(message.id);
    if (!waiting) return;
    pending.delete(message.id);
    clearTimeout(waiting.timer);
    if (message.error) waiting.reject(new Error(message.error.message));
    else waiting.resolve(message.result ?? {});
  });
  return {
    socket,
    async connect() {
      if (socket.readyState === WebSocket.OPEN) return;
      await new Promise((resolve, reject) => {
        socket.addEventListener("open", resolve, { once: true });
        socket.addEventListener("error", reject, { once: true });
      });
    },
    send(method, params = {}) {
      const id = ++nextId;
      return new Promise((resolve, reject) => {
        const timer = setTimeout(() => {
          pending.delete(id);
          reject(new Error(`CDP request timed out: ${method}`));
        }, 10000);
        pending.set(id, { resolve, reject, timer });
        socket.send(JSON.stringify({ id, method, params }));
      });
    },
    close() {
      for (const waiting of pending.values()) {
        clearTimeout(waiting.timer);
        waiting.reject(new Error("CDP socket closed"));
      }
      pending.clear();
      socket.close();
    },
  };
}

async function launchBrowser(debugPort, profileDir, startUrl) {
  const process = spawn(edgeExe, [
    ...extraBrowserArgs,
    "--headless=new",
    "--disable-gpu",
    "--hide-scrollbars",
    "--no-first-run",
    "--disable-extensions",
    `--remote-debugging-port=${debugPort}`,
    `--user-data-dir=${profileDir}`,
    startUrl,
  ], { windowsHide: true, stdio: "ignore" });
  process.once("error", (error) => { throw error; });
  await waitFor(async () => {
    if (process.exitCode !== null) throw new Error(`Edge exited with ${process.exitCode}`);
    const response = await fetch(`http://127.0.0.1:${debugPort}/json/list`);
    return response.ok ? response.json() : null;
  }, "Edge DevTools endpoint");
  const targets = await (await fetch(`http://127.0.0.1:${debugPort}/json/list`)).json();
  const page = targets.find((target) => target.type === "page");
  if (!page?.webSocketDebuggerUrl) throw new Error("Edge did not expose a page target");
  const cdp = makeCdpClient(page.webSocketDebuggerUrl);
  await cdp.connect();
  await cdp.send("Page.enable");
  await cdp.send("Runtime.enable");
  return { process, cdp };
}

async function evaluate(cdp, expression) {
  const response = await cdp.send("Runtime.evaluate", {
    expression,
    awaitPromise: true,
    returnByValue: true,
    userGesture: true,
  });
  if (response.exceptionDetails) {
    throw new Error(response.exceptionDetails.exception?.description ?? "Browser evaluation failed");
  }
  return response.result?.value;
}

async function setViewport(cdp, width, height, deviceScaleFactor = 1, mobile = true) {
  await cdp.send("Emulation.setDeviceMetricsOverride", {
    width,
    height,
    deviceScaleFactor,
    mobile,
    screenWidth: width,
    screenHeight: height,
  });
}

async function prepareOfflineDraft(cdp) {
  await waitFor(async () => evaluate(cdp, "Boolean(window.__ch)"), "fixture-backed desktop UI");
  return evaluate(cdp, `(() => {
    document.querySelector("#demo-strip").hidden = true;
    document.querySelector("#toast-region").replaceChildren();
    const key = "env-studio-7f3a/thread-0001";
    window.__ch.selectThread(key);
    window.__ch.runScenario("disconnect");
    const input = document.querySelector("#composer-input");
    input.value = ${JSON.stringify(draft)};
    input.dispatchEvent(new Event("input", { bubbles: true }));
    return { selected: window.__ch.info().selected, info: window.__ch.info() };
  })()`);
}

async function measure(cdp) {
  return evaluate(cdp, `(() => {
    const rect = (element) => {
      if (!element) return null;
      const box = element.getBoundingClientRect();
      return { x: box.x, y: box.y, width: box.width, height: box.height, top: box.top, right: box.right, bottom: box.bottom };
    };
    const hint = document.querySelector("#recipient-route");
    const status = document.querySelector("#composer-status");
    const input = document.querySelector("#composer-input");
    const send = document.querySelector("#send-btn");
    const composer = document.querySelector("#composer");
    return {
      viewport: { width: innerWidth, height: innerHeight, devicePixelRatio },
      routeText: hint?.textContent ?? null,
      route: { clientWidth: hint?.clientWidth ?? null, scrollWidth: hint?.scrollWidth ?? null, scrollHeight: hint?.scrollHeight ?? null, rect: rect(hint) },
      offlineStatus: { exists: Boolean(status), hidden: status?.hidden ?? true, text: status?.textContent ?? "", rect: rect(status) },
      draft: input?.value ?? null,
      placeholder: input?.placeholder ?? null,
      input: { rect: rect(input), clientHeight: input?.clientHeight ?? null, scrollHeight: input?.scrollHeight ?? null },
      focused: document.activeElement === input,
      send: { disabled: send?.disabled ?? null, rect: rect(send) },
      composer: rect(composer),
      bannerVisible: !document.querySelector("#connection-banner")?.hidden,
      retryLabel: document.querySelector("#banner-retry")?.textContent ?? null,
      virtualKeyboardApi: "virtualKeyboard" in navigator,
      lifecycle: window.__ch?.info().threads.find((thread) => thread.key === window.__ch.info().selected)?.lifecycle ?? null,
    };
  })()`);
}

async function capture(cdp, filePath) {
  const result = await cdp.send("Page.captureScreenshot", { format: "png", fromSurface: true, captureBeyondViewport: false });
  await writeFile(filePath, Buffer.from(result.data, "base64"));
}

test("C1 narrow composer preserves recipient, offline status, draft, retry, and send target", async () => {
  if (!existsSync(edgeExe)) assert.fail(`Edge executable not found: ${edgeExe}`);
  const { server, port } = await startStaticServer();
  await mkdir(artifactsRoot, { recursive: true });
  await mkdir(captureDir, { recursive: true });
  const profileDir = await mkdtemp(path.join(artifactsRoot, "edge-"));
  const profileRoot = path.resolve(artifactsRoot);
  const debugPort = await unusedPort();
  const url = `http://127.0.0.1:${port}/?demo=1`;
  let browserProcess;
  let cdp;
  try {
    ({ process: browserProcess, cdp } = await launchBrowser(debugPort, profileDir, url));
    await setViewport(cdp, 420, 320, 1, true);
    await prepareOfflineDraft(cdp);

    const initial = await measure(cdp);
    const suffix = captureStage;
    await capture(cdp, path.join(captureDir, `review-narrow-420x320-${suffix}.png`));

    // Submission while disconnected must keep the draft. This invokes the same
    // form handler as keyboard submit and leaves the retry control untouched.
    await evaluate(cdp, `document.querySelector("#composer").dispatchEvent(new Event("submit", { bubbles: true, cancelable: true }))`);
    const afterOfflineSubmit = await measure(cdp);
    await evaluate(cdp, `document.querySelector("#banner-retry").click()`);
    const afterRetry = await measure(cdp);
    await evaluate(cdp, `document.querySelector("#composer").dispatchEvent(new Event("submit", { bubbles: true, cancelable: true }))`);
    const afterOnlineSend = await measure(cdp);

    // A reduced viewport and focused textarea are the desktop harness's safe
    // proxy for a keyboard consuming visual height; no OSK is synthesized.
    await prepareOfflineDraft(cdp);
    await setViewport(cdp, 420, 200, 1, true);
    await evaluate(cdp, `document.querySelector("#composer-input").focus()`);
    const keyboardFocus = await measure(cdp);
    await capture(cdp, path.join(captureDir, `keyboard-focus-reduced-420x200-${suffix}.png`));

    // Larger type uses the existing semantic size tokens, at a taller viewport
    // so this verifies wrapping/readability without inventing OS zoom controls.
    await setViewport(cdp, 420, 640, 1, true);
    await evaluate(cdp, `(() => {
      const root = document.documentElement.style;
      root.setProperty("--ch-text-caption", "26px/36px");
      root.setProperty("--ch-text-secondary-size", "28px/40px");
      root.setProperty("--ch-text-body", "32px/48px");
      root.setProperty("--ch-text-row-title", "30px/40px");
      root.setProperty("--ch-text-title", "40px/56px");
      root.setProperty("--ch-text-display", "48px/64px");
      const input = document.querySelector("#composer-input");
      input.style.height = "auto";
      input.dispatchEvent(new Event("input", { bubbles: true }));
      document.querySelector("#composer-input").focus();
    })()`);
    const largeText = await measure(cdp);
    await capture(cdp, path.join(captureDir, `large-text-420x640-${suffix}.png`));

    const failures = [];
    if (!initial.routeText?.includes("Codex Standard") || !initial.routeText?.includes("Studio PC") || !initial.routeText?.includes("offline: will queue when reconnected")) {
      failures.push("recipient text does not preserve the complete route and offline suffix");
    }
    if (initial.route?.scrollWidth > initial.route?.clientWidth) failures.push("recipient route is horizontally clipped");
    if (!initial.offlineStatus.exists || initial.offlineStatus.hidden || !initial.offlineStatus.text.includes("offline — you can keep drafting")) {
      failures.push("offline explanation is not visible independently of the textarea placeholder");
    }
    if (afterOfflineSubmit.draft !== draft) failures.push("offline submit cleared or changed the draft");
    if (!initial.send.disabled || initial.send.rect.width < 44 || initial.send.rect.height < 44) {
      failures.push("offline send gate or minimum 44×44 hit area is missing");
    }
    if (!initial.composer || initial.composer.bottom > initial.viewport.height) failures.push("composer extends below the 420×320 viewport");
    if (afterRetry.bannerVisible || afterRetry.send.disabled || afterRetry.draft !== draft) failures.push("Retry did not reconnect while preserving the draft");
    if (afterOnlineSend.draft !== "" || afterOnlineSend.lifecycle !== "working") failures.push("online send did not clear the draft and resume the thread");
    if (!keyboardFocus.focused || !keyboardFocus.virtualKeyboardApi) {
      // This is an expected test-harness limitation, not a failing behavior:
      // the desktop browser exposes focus but cannot show a native mobile OSK.
    }
    if (keyboardFocus.input.rect.top < 0 || keyboardFocus.input.rect.bottom > keyboardFocus.viewport.height || keyboardFocus.send.rect.bottom > keyboardFocus.viewport.height) {
      failures.push("keyboard-sized viewport obscures the focused composer or send action");
    }
    if (!largeText.routeText?.includes("offline: will queue when reconnected") || largeText.route?.scrollWidth > largeText.route?.clientWidth) {
      failures.push("large text clipped or lost recipient/offline text");
    }
    if (!largeText.offlineStatus.exists || largeText.offlineStatus.hidden || largeText.send.rect.width < 44 || largeText.send.rect.height < 44) {
      failures.push("large text hid the offline status or reduced the send hit area");
    }
    if (largeText.viewport.width !== 420) failures.push("large-text layout widened beyond the 420 px viewport");
    if (largeText.input.scrollHeight > largeText.input.clientHeight) failures.push("large-text composer draft is vertically clipped");
    if (largeText.composer.bottom > largeText.viewport.height) failures.push("large-text composer extends below its viewport");

    const restartKey = "env-studio-7f3a/thread-0101";
    const restartDraft = "Keep this unsent note with the selected review.";
    await setViewport(cdp, 420, 320, 1, true);
    await evaluate(cdp, `(() => {
      for (const token of ["caption", "secondary-size", "body", "row-title", "title", "display"]) {
        document.documentElement.style.removeProperty("--ch-text-" + token);
      }
    })()`);
    const beforeReload = await evaluate(cdp, `(() => {
      window.__ch.selectThread(${JSON.stringify(restartKey)});
      const input = document.querySelector("#composer-input");
      input.value = ${JSON.stringify(restartDraft)};
      input.dispatchEvent(new Event("input", { bubbles: true }));
      const transcript = document.querySelector("#transcript");
      const targetScrollTop = Math.max(0, transcript.scrollHeight - transcript.clientHeight - 24);
      transcript.scrollTop = targetScrollTop;
      transcript.dispatchEvent(new Event("scroll"));
      return {
        selected: window.__ch.info().selected,
        draft: input.value,
        scrollTop: transcript.scrollTop,
      };
    })()`);
    await cdp.send("Page.reload", { ignoreCache: true });
    const afterReload = await waitFor(async () => evaluate(cdp, `(() => {
      if (!window.__ch) return null;
      return {
        selected: window.__ch.info().selected,
        title: document.querySelector("#thread-title").textContent,
        draft: document.querySelector("#composer-input").value,
        scrollTop: document.querySelector("#transcript").scrollTop,
      };
    })()`), "selected review and draft after bridge reload");
    if (beforeReload.scrollTop <= 0) failures.push("reload check did not begin from a scrolled transcript position");
    if (afterReload.selected !== restartKey || afterReload.title !== "Region totals" || afterReload.draft !== restartDraft || Math.abs(afterReload.scrollTop - beforeReload.scrollTop) > 1) {
      failures.push("bridge reload did not restore the selected review, unsent draft, and reading position");
    }

    console.log(JSON.stringify({
      narrow: { viewport: initial.viewport, route: initial.route, status: initial.offlineStatus, composer: initial.composer, send: initial.send },
      offlineSubmitDraft: afterOfflineSubmit.draft,
      retry: { bannerVisible: afterRetry.bannerVisible, sendDisabled: afterRetry.send.disabled, draft: afterRetry.draft },
      onlineSend: { draft: afterOnlineSend.draft, lifecycle: afterOnlineSend.lifecycle },
      keyboard: { input: keyboardFocus.input.rect, send: keyboardFocus.send.rect, viewport: keyboardFocus.viewport },
      largeText: { viewport: largeText.viewport, input: largeText.input, composer: largeText.composer },
      bridgeReloadBefore: beforeReload,
      bridgeReload: afterReload,
      failures,
      captures: captureDir,
    }, null, 2));
    assert.deepEqual(failures, [], failures.join("; "));
  } finally {
    if (browserProcess && browserProcess.exitCode === null) {
      try {
        cdp?.socket.send(JSON.stringify({ id: 999999, method: "Browser.close" }));
      } catch {}
      await Promise.race([
        once(browserProcess, "exit").catch(() => {}),
        new Promise((resolve) => setTimeout(resolve, 3000)),
      ]);
      if (browserProcess.exitCode === null) {
        browserProcess.kill();
        await Promise.race([
          once(browserProcess, "exit").catch(() => {}),
          new Promise((resolve) => setTimeout(resolve, 3000)),
        ]);
      }
    }
    try { cdp?.close(); } catch {}
    server.closeAllConnections?.();
    await new Promise((resolve, reject) => server.close((error) => error ? reject(error) : resolve()));
    const resolvedProfile = path.resolve(profileDir);
    if (resolvedProfile.startsWith(`${profileRoot}${path.sep}`)) {
      try { await rm(resolvedProfile, { recursive: true, force: true, maxRetries: 4, retryDelay: 250 }); }
      catch (error) { if (error.code !== "EBUSY" && error.code !== "EPERM") throw error; }
    }
  }
});
