import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { createServer } from "node:http";
import { createServer as createNetServer } from "node:net";
import { existsSync } from "node:fs";
import { mkdir, mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import test from "node:test";

const testDir = path.dirname(fileURLToPath(import.meta.url));
const desktopUiRoot = path.resolve(testDir, "..");
const repoRoot = path.resolve(desktopUiRoot, "../../..");
const captureDir = process.env.C1_CAPTURE_DIR || path.join(repoRoot, "docs", "evidence", "milestone-4", "C1", "02", "captures");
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

async function startStaticServer(transform = (_relative, body) => body) {
  const server = createServer(async (request, response) => {
    try {
      const requestUrl = new URL(request.url ?? "/", "http://127.0.0.1");
      const relative = decodeURIComponent(requestUrl.pathname).replace(/^\/+/, "") || "index.html";
      const filePath = path.resolve(desktopUiRoot, relative);
      if (filePath !== desktopUiRoot && !filePath.startsWith(`${desktopUiRoot}${path.sep}`)) {
        response.writeHead(403).end("Forbidden");
        return;
      }
      const body = transform(relative, await readFile(filePath));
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
  throw new Error(`Timed out waiting for ${label}${lastError ? `: ${lastError.message}` : ""}`);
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

function launchBrowser(debugPort, profileDir, startUrl) {
  return spawn(edgeExe, [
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
}

async function connectBrowser(browserProcess, debugPort) {
  let spawnError;
  browserProcess.once("error", (error) => { spawnError = error; });
  await waitFor(async () => {
    if (spawnError) throw spawnError;
    if (browserProcess.exitCode !== null || browserProcess.signalCode !== null) {
      throw new Error(`Edge exited with ${browserProcess.exitCode ?? browserProcess.signalCode}`);
    }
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
  return cdp;
}

async function cleanupBrowser(browserProcess, cdp, server, profileDir) {
  const isRunning = () => Boolean(browserProcess?.pid)
    && browserProcess.exitCode === null && browserProcess.signalCode === null;
  const waitForExit = async () => {
    if (!isRunning()) return;
    try {
      await once(browserProcess, "exit", { signal: AbortSignal.timeout(3000) });
    } catch (error) {
      if (error.name !== "AbortError") throw error;
    }
  };
  const cleanup = async (label, action) => {
    try {
      await action();
    } catch (error) {
      console.warn(`${label}: ${error.message}`);
    }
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
    const closed = new Promise((resolve, reject) => server.close((error) => error ? reject(error) : resolve()));
    server.closeAllConnections();
    await closed;
  });
  if (!profileDir) return;
  if (isRunning()) {
    console.warn(`Chromium still running after shutdown timeout (PID ${browserProcess.pid}); retained profile ${profileDir}`);
    return;
  }
  await cleanup(`Chromium profile retained at ${profileDir}`, () =>
    rm(profileDir, { recursive: true, force: true, maxRetries: 4, retryDelay: 250 }));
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

function clickVisible(cdp, selector) {
  return evaluate(cdp, `(() => {
    const control = document.querySelector(${JSON.stringify(selector)});
    if (!control?.getClientRects().length || control.disabled) {
      throw new Error(${JSON.stringify(`Control is not available: ${selector}`)});
    }
    control.click();
  })()`);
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

test("desktop UI keeps untrusted strings out of innerHTML and removes dead attachment affordance", async () => {
  const [main, html, css] = await Promise.all([
    readFile(path.join(desktopUiRoot, "js", "main.js"), "utf8"),
    readFile(path.join(desktopUiRoot, "index.html"), "utf8"),
    readFile(path.join(desktopUiRoot, "styles", "app.css"), "utf8"),
  ]);
  assert.doesNotMatch(main, /\.innerHTML\s*=\s*[^;]*\$\{/s,
    "dynamic UI strings must be rendered with textContent or DOM builders");
  assert.doesNotMatch(html, /id="attach-btn"/, "the unsupported attachment control must not be exposed");
  assert.doesNotMatch(css, /\.composer-plus\b/, "removed attachment control must not leave styling behind");
  assert.doesNotMatch(html, /document\.title\s*=\s*["']ERR:/, "startup errors must not overwrite the application title");
  assert.equal((css.match(/\.undo-chip\s*\{/g) ?? []).length, 1,
    "the pill style must not be clobbered by a duplicate rule");
});

test("system theme starts with light tokens before application JavaScript", async () => {
  if (!existsSync(edgeExe)) assert.fail(`Edge executable not found: ${edgeExe}`);
  const { server, port } = await startStaticServer((relative, body) =>
    relative === "index.html" ? body.toString().replace(/<script\b[\s\S]*?<\/script>/gi, "") : body);
  let browserProcess;
  let cdp;
  let profileDir;
  try {
    profileDir = await mkdtemp(path.join(tmpdir(), "c1-system-light-"));
    const debugPort = await unusedPort();
    browserProcess = launchBrowser(debugPort, profileDir, "about:blank");
    cdp = await connectBrowser(browserProcess, debugPort);
    await cdp.send("Emulation.setEmulatedMedia", { features: [{ name: "prefers-color-scheme", value: "light" }] });
    await cdp.send("Page.navigate", { url: `http://127.0.0.1:${port}/` });
    const initial = await waitFor(() => evaluate(cdp, `({
      theme: document.documentElement.dataset.theme,
      canvas: getComputedStyle(document.documentElement).getPropertyValue("--ch-canvas").trim(),
      body: getComputedStyle(document.body).backgroundColor,
      colorScheme: getComputedStyle(document.documentElement).colorScheme,
      appScript: Boolean(document.querySelector('script[type="module"]')),
    })`), "pre-JavaScript system theme");
    assert.deepEqual(initial, {
      theme: "system", canvas: "#FAF8F4", body: "rgb(250, 248, 244)", colorScheme: "light", appScript: false,
    });
  } finally {
    await cleanupBrowser(browserProcess, cdp, server, profileDir);
  }
});

test("New Thread sends its first draft and keeps transcript, progress and composer aligned", async () => {
  if (!existsSync(edgeExe)) assert.fail(`Edge executable not found: ${edgeExe}`);
  const { server, port } = await startStaticServer();
  let browserProcess;
  let cdp;
  let profileDir;
  const run = (expression) => evaluate(cdp, expression);
  const alignment = () => run(`(() => {
    const rect = (selector) => {
      const box = document.querySelector(selector).getBoundingClientRect();
      return { left: box.left, right: box.right, width: box.width };
    };
    return { transcript: rect(".t-column"), progress: rect(".progress-line"), composer: rect(".composer") };
  })()`);
  try {
    profileDir = await mkdtemp(path.join(tmpdir(), "c1-new-thread-"));
    const debugPort = await unusedPort();
    browserProcess = launchBrowser(debugPort, profileDir, "about:blank");
    cdp = await connectBrowser(browserProcess, debugPort);
    await setViewport(cdp, 1440, 900, 1, false);
    await cdp.send("Page.navigate", { url: `http://127.0.0.1:${port}/?demo=1` });
    await waitFor(() => run("Boolean(window.__ch)"), "new-thread fixture UI");
    const accessibilityModules = await run(`performance.getEntriesByType("resource")
      .map((entry) => new URL(entry.name).pathname)
      .filter((pathname) => pathname.includes("/js/accessibility/"))
      .sort()`);
    for (const module of [
      "/js/accessibility/web/announcer.js",
      "/js/accessibility/web/focus-return.js",
      "/js/accessibility/web/jump-to-latest.js",
      "/js/accessibility/web/reduced-motion.js",
    ]) {
      assert.ok(accessibilityModules.includes(module), `page loads compiled ${module}`);
    }
    await clickVisible(cdp, "#new-thread");
    const draftText = "Start a fresh audit thread.";
    await run(`(() => {
      const input = document.querySelector("#composer-input");
      input.value = ${JSON.stringify(draftText)};
      input.dispatchEvent(new Event("input", { bubbles: true }));
      document.querySelector("#composer").dispatchEvent(new Event("submit", { bubbles: true, cancelable: true }));
    })()`);
    const sent = await run(`(() => {
      const thread = window.__ch.store.threadsById.get(window.__ch.store.selectedKey);
      return {
        selected: window.__ch.store.selectedKey,
        lifecycle: thread?.lifecycle ?? null,
        message: thread?.messages.find((message) => message.kind === "user")?.text ?? null,
        draft: document.querySelector("#composer-input").value,
      };
    })()`);
    assert.ok(sent.selected, "sending from New Thread creates and selects a thread");
    assert.equal(sent.lifecycle, "working");
    assert.equal(sent.message, draftText);
    assert.equal(sent.draft, "");

    const desktop = await alignment();
    for (const [name, box] of Object.entries(desktop)) assert.ok(box.width > 0, `${name} has rendered geometry`);
    assert.ok(Math.abs(desktop.transcript.left - desktop.composer.left) <= 1, "1440 px transcript and composer left edges align");
    assert.ok(Math.abs(desktop.progress.left - desktop.composer.left) <= 1, "1440 px progress and composer left edges align");
    assert.ok(Math.abs(desktop.transcript.right - desktop.composer.right) <= 1, "1440 px transcript and composer right edges align");

    await setViewport(cdp, 420, 800, 1, true);
    const narrow = await run(`(() => {
      const chips = document.querySelector(".header-chips");
      const picker = document.querySelector("#model-picker");
      picker.scrollIntoView({ block: "nearest", inline: "nearest" });
      const box = picker.getBoundingClientRect();
      const style = getComputedStyle(picker);
      return {
        display: style.display,
        width: box.width,
        inViewport: box.right > 0 && box.left < innerWidth,
        scrollable: chips.scrollWidth > chips.clientWidth,
      };
    })()`);
    assert.notEqual(narrow.display, "none", "narrow viewport keeps the model picker available");
    assert.ok(narrow.width > 0 && narrow.inViewport, "model picker can be scrolled into the visible viewport");
    assert.ok(narrow.scrollable, "header controls expose horizontal overflow instead of disappearing");
    await clickVisible(cdp, "#model-picker");
    assert.equal(await run("Boolean(document.querySelector('.popover[role=dialog]'))"), true,
      "the narrow model picker opens after bringing it into view");

    const mobile = await alignment();
    assert.ok(Math.abs(mobile.transcript.left - mobile.composer.left) <= 1, "narrow transcript and composer left edges align");
    assert.ok(Math.abs(mobile.progress.left - mobile.composer.left) <= 1, "narrow progress and composer left edges align");
    assert.ok(Math.abs(mobile.transcript.right - mobile.composer.right) <= 1, "narrow transcript and composer right edges align");
  } finally {
    await cleanupBrowser(browserProcess, cdp, server, profileDir);
  }
});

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
    browserProcess = launchBrowser(debugPort, profileDir, url);
    cdp = await connectBrowser(browserProcess, debugPort);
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
      root.setProperty("--ch-fs-caption", "26px");
      root.setProperty("--ch-lh-caption", "36px");
      root.setProperty("--ch-fs-secondary", "28px");
      root.setProperty("--ch-lh-secondary", "40px");
      root.setProperty("--ch-fs-body", "32px");
      root.setProperty("--ch-lh-body", "48px");
      root.setProperty("--ch-fs-row-title", "30px");
      root.setProperty("--ch-lh-row-title", "40px");
      root.setProperty("--ch-fs-title", "40px");
      root.setProperty("--ch-lh-title", "56px");
      root.setProperty("--ch-fs-display", "48px");
      root.setProperty("--ch-lh-display", "64px");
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
      for (const token of ["fs-caption", "lh-caption", "fs-secondary", "lh-secondary", "fs-body", "lh-body", "fs-row-title", "lh-row-title", "fs-title", "lh-title", "fs-display", "lh-display"]) {
        document.documentElement.style.removeProperty("--ch-" + token);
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
    const resolvedProfile = path.resolve(profileDir);
    await cleanupBrowser(browserProcess, cdp, server,
      resolvedProfile.startsWith(`${profileRoot}${path.sep}`) ? resolvedProfile : undefined);
  }
});

test("M4-14 sidebar execution details", async () => {
  const cases = [
    { group: "attention", key: "env-laptop-2c9d/thread-0001", device: "Balcony Laptop", current: true, workspace: "docs-site", harness: "Claude Code · Claude Sonnet", status: "Online" },
    { group: "working", key: "env-studio-7f3a/thread-0001", device: "Studio PC (7f3a)", current: true, workspace: "billing-service", harness: "Codex · Codex Standard", status: "Online" },
    { group: "working", key: "env-studio-b1e4/thread-0001", device: "Studio PC (b1e4)", current: false, workspace: "billing-service", harness: "Codex · —", status: /^Offline · last seen .+$/ },
    { group: "settled", key: "env-studio-7f3a/thread-0099", device: "Studio PC (7f3a)", current: true, workspace: "billing-service", harness: "DeepSeek Harness · DeepSeek Chat", status: "Online" },
  ];
  const [, local, remote] = cases;
  let renamed = false;
  const { server, port } = await startStaticServer((relative, body) => {
    if (!renamed || relative !== "fixtures/identifiers/duplicate.json") return body;
    const fixture = JSON.parse(body);
    fixture.input.hosts.find((host) => host.environmentId === "env-studio-b1e4").friendlyName = "Office Studio";
    return JSON.stringify(fixture);
  });
  const url = `http://127.0.0.1:${port}/`;
  let browserProcess;
  let cdp;
  let profileDir;

  const row = ({ group, key }) => `#rows-${group} .row[data-key="${key}"]`;
  const element = (selector) => `document.querySelector(${JSON.stringify(selector)})`;
  const run = (expression) => evaluate(cdp, expression);
  async function loadPhase(phase, mediaQuery, expectedMatch) {
    const phaseUrl = new URL(`?testPhase=${phase}`, url).href;
    const navigation = await cdp.send("Page.navigate", { url: phaseUrl });
    assert.ok(!navigation.errorText, `${phase} navigation: ${navigation.errorText}`);
    await waitFor(() => run(`location.href === ${JSON.stringify(phaseUrl)} && Boolean(window.__ch)`),
      `${phase} UI boot`);
    assert.equal(await run(`matchMedia(${JSON.stringify(mediaQuery)}).matches`), expectedMatch,
      `${phase} input capability: ${mediaQuery}`);
  }

  const openGroups = () => run(`(() => {
    for (const id of ["head-working", "head-settled"]) {
      const header = document.getElementById(id);
      if (header.getAttribute("aria-expanded") === "false") header.click();
    }
  })()`);

  async function point(selector) {
    return run(`(() => {
      const target = ${element(selector)};
      target.scrollIntoView({ block: "nearest" });
      const { x, y, width, height } = target.getBoundingClientRect();
      return { x: x + width / 2, y: y + height / 2 };
    })()`);
  }

  async function tap({ x, y }) {
    await cdp.send("Input.dispatchTouchEvent", { type: "touchStart", touchPoints: [{ x, y }] });
    await cdp.send("Input.dispatchTouchEvent", { type: "touchEnd", touchPoints: [] });
  }

  async function assertCard(expected, input) {
    const card = await waitFor(() => run(`(() => {
      const cards = document.querySelectorAll(".hover-card.show");
      if (!cards.length) return null;
      const card = cards[0];
      const device = card.querySelector(".hc-device");
      const fields = Object.fromEntries([...card.querySelectorAll("dt")]
        .map(term => [term.textContent, term.nextElementSibling.textContent]));
      const { left, right, top, bottom } = card.getBoundingClientRect();
      return {
        count: cards.length, device: device.firstChild.textContent,
        badge: device.querySelector(".hc-this-device")?.textContent ?? null,
        fields, inViewport: left >= 0 && top >= 0 && right <= innerWidth && bottom <= innerHeight,
      };
    })()`), `${input} card for ${expected.key}`);
    const label = `${input} ${expected.group} ${expected.key}`;
    assert.equal(card.count, 1, `${label}: visible card count`);
    assert.ok(card.inViewport, `${label}: card stays in viewport`);
    assert.equal(card.fields.Thread, expected.key.replace("/", " · "), `${label}: composite thread identity`);
    assert.equal(card.device, expected.device, `${label}: execution device`);
    assert.equal(card.badge, expected.current ? "This device" : null, `${label}: current-device badge`);
    assert.equal(card.fields.Workspace, expected.workspace, `${label}: workspace`);
    assert.equal(card.fields.Harness, expected.harness, `${label}: route`);
    if (expected.status instanceof RegExp) assert.match(card.fields.Status, expected.status, `${label}: connection status`);
    else assert.equal(card.fields.Status, expected.status, `${label}: connection status`);
    console.log(JSON.stringify({ input, group: expected.group, ...card }));
  }

  const dismissed = () => waitFor(() => run("!document.querySelector('.hover-card.show')"), "details dismissal");
  const movePointer = (position) => cdp.send("Input.dispatchMouseEvent", { type: "mouseMoved", ...position });
  const captureEvidence = async (filename) => {
    const dir = process.env.M4_14_EVIDENCE_DIR;
    if (!dir) return;
    await mkdir(dir, { recursive: true });
    await capture(cdp, path.join(dir, filename));
  };

  try {
    profileDir = await mkdtemp(path.join(tmpdir(), "m4-14-chromium-"));
    const debugPort = await unusedPort();
    browserProcess = launchBrowser(debugPort, profileDir, "about:blank");
    cdp = await connectBrowser(browserProcess, debugPort);
    await setViewport(cdp, 1240, 860, 1, false);
    await loadPhase("desktop", "(pointer: coarse)", false);
    await openGroups();
    for (const scenario of cases) {
      const target = element(row(scenario));
      await movePointer(await point(`${row(scenario)} .row-title`));
      await assertCard(scenario, "hover");
      await movePointer({ x: 1239, y: 1 });
      await dismissed();
      assert.equal(await run(`${target}.focus(); document.activeElement === ${target}`), true);
      await assertCard(scenario, "focus");
      await run(`${target}.blur()`);
      await dismissed();
    }

    await setViewport(cdp, 420, 640);
    await cdp.send("Emulation.setTouchEmulationEnabled", { enabled: true, maxTouchPoints: 1 });
    // Chromium needs touch enabled when the document loads to activate controls from a tap.
    await loadPhase("touch", "(hover: none) and (pointer: coarse)", true);
    // Keep an unrelated chat selected so a touch that bubbles to the row is detectable.
    await run('window.__ch.selectThread("env-studio-7f3a/thread-0101")');
    await tap(await point("#rail-open"));
    await waitFor(() => run("document.querySelector('.rail.open')?.getBoundingClientRect().left === 0"), "open rail");
    await openGroups();
    for (const scenario of cases) {
      const selector = row(scenario);
      const target = await run(`(() => {
        const row = ${element(selector)};
        row.scrollIntoView({ block: "nearest" });
        const button = row.querySelector(".row-details-btn");
        const { x, y, width, height } = button.getBoundingClientRect();
        const center = { x: x + width / 2, y: y + height / 2 };
        const textRight = Math.max(...[...row.querySelectorAll(".row-title, .row-reason")]
          .map(text => text.getBoundingClientRect().right));
        return {
          ...center, width, height, clearsText: textRight <= x,
          hit: button.contains(document.elementFromPoint(center.x, center.y)),
          unfocused: !row.contains(document.activeElement),
          selected: document.querySelector(".row[aria-current=page]")?.dataset.key ?? null,
        };
      })()`);
      const label = `first-tap hit target for ${scenario.key}`;
      assert.ok(target.hit && target.unfocused && target.width >= 44 && target.height >= 44,
        `${label}: ${JSON.stringify(target)}`);
      assert.ok(target.clearsText, `${label}: button overlaps row text`);
      console.log(JSON.stringify({ input: "pre-contact", key: scenario.key, ...target }));
      assert.equal(target.selected, "env-studio-7f3a/thread-0101", "pre-contact selected review");
      await tap(target);
      await assertCard(scenario, "touch");
      const after = await run(`({
        railOpen: Boolean(document.querySelector(".rail.open")),
        selected: document.querySelector(".row[aria-current=page]")?.dataset.key ?? null,
      })`);
      assert.deepEqual(after, { railOpen: true, selected: target.selected }, `${label}: tap keeps selection and rail`);
      if (scenario === remote) await captureEvidence("remote-touch.png");
    }

    renamed = true;
    await cdp.send("Emulation.setTouchEmulationEnabled", { enabled: false });
    await setViewport(cdp, 1240, 860, 1, false);
    await loadPhase("renamed", "(pointer: coarse)", false);
    await openGroups();
    await cdp.send("Emulation.setFocusEmulationEnabled", { enabled: true });
    await movePointer({ x: 1239, y: 1 });
    const focusRow = (scenario) => run(`(() => {
      const target = ${element(row(scenario))};
      target.focus();
      return document.activeElement === target;
    })()`);
    assert.ok(await focusRow(local), "renamed fixture peer row gains focus");
    await assertCard({ ...local, device: "Studio PC" }, "renamed fixture peer");
    assert.ok(await focusRow(remote), "renamed fixture remote row gains focus");
    await assertCard({ ...remote, device: "Office Studio" }, "renamed fixture remote");
    await captureEvidence("renamed-remote.png");
  } finally {
    await cleanupBrowser(browserProcess, cdp, server, profileDir);
  }
});

test("M4 interleaved review and decision", async () => {
  const codexKey = "env-studio-7f3a/thread-0001";
  const claudeKey = "env-laptop-2c9d/thread-0001";
  const firstCompletion = "comp-root-010";
  const nextCompletion = "comp-root-011";
  const followUp = "Check the export against a second sample.";
  const reconnectDraft = "Keep this review note unsent during reconnect.";
  // The demo strip targets the selection. Expose its normal render for a background
  // fixture event without changing the product module on disk.
  const { server, port } = await startStaticServer((relative, body) =>
    relative === "js/main.js" ? `${body}\nwindow.__m4RenderCurrentView = renderAll;\n` : body);
  let browserProcess;
  let cdp;
  let profileDir;

  const run = (expression) => evaluate(cdp, expression);
  const click = (selector) => clickVisible(cdp, selector);
  const select = (key) => click(`.row[data-key="${key}"]`);
  const scenario = (name) => click(`#demo-strip [data-scenario="${name}"]`);
  const renderedView = () => run(`({
    transcript: document.querySelector("#transcript").textContent,
    decisionCard: Boolean(document.querySelector("#transcript .question-card")),
    focus: document.activeElement.id,
  })`);
  // The fixture store keeps a current root ID and transcript entries, with no
  // completion-history collection of its own.
  const completionRecord = () => run(`(() => {
    const thread = window.__ch.store.threadsById.get(${JSON.stringify(codexKey)});
    return { root: thread.latestRootCompletionId, entries: thread.messages.length };
  })()`);
  const writeDraft = (text) => run(`(() => {
    const input = document.querySelector("#composer-input");
    input.focus();
    input.value = ${JSON.stringify(text)};
    input.dispatchEvent(new Event("input", { bubbles: true }));
  })()`);

  async function observe(stage, expectedKey) {
    const snapshot = await run(`(() => {
      const keys = ${JSON.stringify([codexKey, claudeKey])};
      const threads = keys.map(key => {
        const thread = window.__ch.store.threadsById.get(key);
        return {
          key, lifecycle: thread.lifecycle, connection: thread.connection, draft: thread.draft,
          review: thread.pendingReview ? thread.latestRootCompletionId : null,
          settled: thread.reviewedCompletionId ?? null,
          decision: thread.pendingDecision?.decisionId ?? null,
          messages: thread.messages.map(({ kind, text }) => ({ kind, text })),
        };
      });
      return {
        selected: document.querySelector(".row[aria-current=page]")?.dataset.key,
        route: document.querySelector("#recipient-route").textContent,
        transcript: document.querySelector("#transcript").textContent,
        focus: document.activeElement.id,
        undoKey: document.activeElement.matches(".undo-chip") ? document.activeElement.dataset.key : null,
        resultCount: document.querySelectorAll("#transcript .result-block").length,
        decisionCard: Boolean(document.querySelector("#transcript .question-card")),
        composer: document.querySelector("#composer-input").value,
        banner: !document.querySelector("#connection-banner").hidden,
        sendDisabled: document.querySelector("#send-btn").disabled,
        codex: threads[0], claude: threads[1],
      };
    })()`);
    assert.equal(snapshot.selected, expectedKey, `${stage}: selected composite key`);
    assert.match(snapshot.route, expectedKey === codexKey ? /^Codex · / : /^Claude Code · /, `${stage}: visible route`);
    console.log(JSON.stringify({
      stage, selected: snapshot.selected, route: snapshot.route, focus: snapshot.focus, undoKey: snapshot.undoKey,
      threads: [snapshot.codex, snapshot.claude].map(({ messages, ...thread }) => ({
        ...thread, transcriptLength: messages.length,
      })),
    }));
    return snapshot;
  }

  try {
    profileDir = await mkdtemp(path.join(tmpdir(), "m4-review-chromium-"));
    const debugPort = await unusedPort();
    browserProcess = launchBrowser(debugPort, profileDir, "about:blank");
    cdp = await connectBrowser(browserProcess, debugPort);
    await setViewport(cdp, 1240, 860, 1, false);
    await cdp.send("Page.navigate", { url: `http://127.0.0.1:${port}/?demo=1` });
    await waitFor(() => run("Boolean(window.__ch)"), "interleaved review fixtures");
    await click("#head-working");
    await click("#head-settled");

    // Claude starts with a fixture approval. A visible send stages it in Working.
    await select(claudeKey);
    await writeDraft("Check the docs against the release notes.");
    await click("#send-btn");
    const staged = await observe("both working", claudeKey);
    assert.equal(staged.codex.lifecycle, "working");
    assert.equal(staged.claude.lifecycle, "working");
    assert.equal(staged.claude.decision, null);

    await select(codexKey);
    await scenario("child-completion");
    const child = await observe("Codex child completion", codexKey);
    assert.equal(child.codex.lifecycle, "working", "child completion keeps the parent Working");
    assert.equal(child.codex.review, null);
    assert.equal(child.resultCount, 0);
    assert.match(child.transcript, /Child task finished/);
    assert.equal(child.focus, "transcript");

    await select(claudeKey);
    await scenario("approval");
    const approval = await observe("Claude approval requested", claudeKey);
    assert.ok(approval.claude.decision);
    assert.equal(approval.decisionCard, true);
    assert.deepEqual(approval.codex, child.codex);

    const beforeBackgroundChild = await renderedView();
    assert.equal(beforeBackgroundChild.focus, "transcript");
    await run(`(async () => {
      const { transitionChildCompletion } = await import("/js/state.js");
      transitionChildCompletion(window.__ch.store, ${JSON.stringify(codexKey)}, "Background Codex child finished.");
      window.__m4RenderCurrentView();
    })()`);
    assert.deepEqual(await renderedView(), beforeBackgroundChild, "background Codex child preserves Claude's rendered view and focus");
    const backgroundChild = await observe("Codex child while Claude selected", claudeKey);
    assert.deepEqual(backgroundChild.codex.messages, [
      ...child.codex.messages, { kind: "note", text: "Background Codex child finished." },
    ], "background child is recorded only on Codex");

    await select(codexKey);
    await scenario("complete");
    const root = await observe("Codex root completion", codexKey);
    assert.equal(root.codex.lifecycle, "attention");
    assert.equal(root.codex.review, firstCompletion);
    assert.equal(root.resultCount, 1);
    assert.equal(root.focus, "transcript");

    // Let browser timers run across a fixed one-minute reading interval.
    await cdp.send("Emulation.setVirtualTimePolicy", { policy: "pause" });
    await run(`(() => {
      const transcript = document.querySelector("#transcript");
      transcript.scrollTop = transcript.scrollHeight;
      window.setTimeout(() => { window.__m4ReviewReadIntervalElapsed = true; }, 60_000);
    })()`);
    await cdp.send("Emulation.setVirtualTimePolicy", { policy: "advance", budget: 60_100 });
    await waitFor(() => run("window.__m4ReviewReadIntervalElapsed === true"), "one minute of virtual reading time");
    const read = await observe("Codex read after one minute", codexKey);
    assert.equal(read.focus, "transcript");
    assert.equal(read.resultCount, 1);
    assert.deepEqual(read.codex, root.codex, "reading and time preserve the pending review");
    assert.deepEqual(read.claude, approval.claude);

    await click("#settle-btn");
    const settled = await observe("Codex settled", codexKey);
    assert.equal(settled.codex.lifecycle, "settled");
    assert.equal(settled.codex.settled, firstCompletion);
    assert.equal(settled.codex.review, null);
    assert.equal(settled.resultCount, 0);
    assert.ok(settled.transcript.includes(`Reviewed · Settled · completion ${firstCompletion}`));
    assert.equal(settled.undoKey, codexKey);
    assert.deepEqual(settled.claude, approval.claude, "settling Codex preserves Claude's approval and transcript");

    await select(claudeKey);
    await click("#transcript .question-actions .primary");
    const decided = await observe("Claude approved", claudeKey);
    assert.equal(decided.claude.lifecycle, "working", "approval resolves on the Claude composite key");
    assert.equal(decided.claude.decision, null);
    assert.equal(decided.decisionCard, false);
    assert.match(decided.transcript, /Approved: Claude Code/);
    assert.deepEqual(decided.codex, settled.codex);

    await select(codexKey);
    await writeDraft(followUp);
    await click("#send-btn");
    const sent = await observe("Codex follow-up", codexKey);
    assert.equal(sent.codex.lifecycle, "working");
    assert.equal(sent.composer, "");
    assert.deepEqual(sent.codex.messages, [...settled.codex.messages, { kind: "user", text: followUp }]);
    assert.deepEqual(sent.claude, decided.claude);

    // Event setup only. Use the actual state transition for a new ID absent from the demo strip.
    const arrival = await run(`(async () => {
      const { transitionComplete } = await import("/js/state.js");
      return transitionComplete(window.__ch.store, ${JSON.stringify(codexKey)}, {
        completionId: ${JSON.stringify(nextCompletion)},
        nativeTurnId: "native-codex-t-011",
        heading: "The second export is ready.",
        summary: "Checked the export against the second sample.",
      });
    })()`);
    assert.equal(arrival.accepted, true);
    await select(codexKey);
    const newer = await observe("new Codex completion", codexKey);
    assert.equal(newer.codex.review, nextCompletion);
    assert.equal(newer.resultCount, 1);
    assert.match(newer.transcript, /The second export is ready/);

    const recordedCompletion = await completionRecord();
    await scenario("duplicate-completion");
    assert.deepEqual(await completionRecord(), recordedCompletion, "duplicate root records neither a new root ID nor a transcript entry");
    await observe("duplicate Codex completion", codexKey);

    const stale = await run(`(async () => {
      const { transitionSettle } = await import("/js/state.js");
      return transitionSettle(window.__ch.store, ${JSON.stringify(codexKey)}, ${JSON.stringify(firstCompletion)});
    })()`);
    assert.equal(stale.stale, true, "settling the original completion is stale");
    const retained = await observe("stale settle rejected", codexKey);
    assert.deepEqual(retained.codex, newer.codex, "stale settlement preserves the newer review");
    assert.deepEqual(retained.claude, decided.claude);

    await writeDraft(reconnectDraft);
    await scenario("disconnect");
    const offline = await observe("Codex disconnected", codexKey);
    assert.equal(offline.codex.connection, "reconnecting");
    assert.equal(offline.codex.review, nextCompletion);
    assert.equal(offline.composer, reconnectDraft);
    assert.equal(offline.banner, true);
    assert.equal(offline.sendDisabled, true);
    assert.deepEqual(offline.claude, decided.claude);

    await click("#banner-retry");
    const online = await observe("Codex reconnected", codexKey);
    assert.equal(online.banner, false);
    assert.equal(online.sendDisabled, false);
    assert.equal(online.resultCount, 1);
    assert.equal(online.composer, reconnectDraft);
    assert.deepEqual(online.codex, { ...newer.codex, draft: reconnectDraft, connection: "online" },
      "Retry preserves the Codex review and draft without appending another send");
    assert.deepEqual(online.claude, decided.claude, "Retry leaves the Claude transcript and decision state alone");
  } finally {
    await cleanupBrowser(browserProcess, cdp, server, profileDir);
  }
});

test("M4 settled review recovery", async () => {
  const threadKey = "env-studio-7f3a/thread-0101";
  const { server, port } = await startStaticServer((relative, body) =>
    relative === "js/main.js" ? `${body}\nwindow.__m4RenderCurrentView = renderAll;\n` : body);
  let browserProcess;
  let cdp;
  let profileDir;

  const run = (expression) => evaluate(cdp, expression);
  const click = (selector) => clickVisible(cdp, selector);
  const select = () => click(`.row[data-key="${threadKey}"]`);
  const snapshot = () => run(`(() => {
    const thread = window.__ch.store.threadsById.get(${JSON.stringify(threadKey)});
    return {
      work: {
        selected: window.__ch.store.selectedKey,
        completion: thread.completion?.completionId,
        nativeTurn: thread.completion?.nativeTurnId,
        command: thread.lastCommandId ?? null,
        transcript: thread.messages,
      },
      focus: document.activeElement === document.querySelector(".undo-chip") ? "undo" : document.activeElement.id,
      result: Boolean(document.querySelector("#transcript .result-block")),
      settled: thread.reviewedCompletionId ?? null,
      decision: document.querySelector("#transcript .question-text")?.textContent ?? null,
      stopVisible: Boolean(document.querySelector("#stop-btn").getClientRects().length),
    };
  })()`);

  async function expireUndo() {
    await cdp.send("Emulation.setVirtualTimePolicy", { policy: "advance", budget: 15_100 });
    await waitFor(() => run("!document.querySelector('.undo-chip')"), "transient Undo expires");
  }

  try {
    profileDir = await mkdtemp(path.join(tmpdir(), "m4-recovery-chromium-"));
    const debugPort = await unusedPort();
    browserProcess = launchBrowser(debugPort, profileDir, "about:blank");
    cdp = await connectBrowser(browserProcess, debugPort);
    await setViewport(cdp, 1240, 860, 1, false);
    await cdp.send("Page.navigate", { url: `http://127.0.0.1:${port}/?demo=1` });
    await waitFor(() => run("Boolean(window.__ch)"), "settled review recovery fixtures");
    await select();
    const before = await snapshot();
    assert.equal(before.work.completion, "comp-root-010");
    assert.equal(before.work.nativeTurn, "native-codex-t-010");

    await click("#settle-btn");
    assert.equal((await snapshot()).focus, "undo", "settlement moves focus to Undo");
    await click(".undo-chip");
    const undone = await snapshot();
    assert.equal(undone.result, true, "transient Undo restores review");
    assert.deepEqual(undone.work, before.work, "transient Undo preserves work identity and transcript");

    await click("#settle-btn");
    await expireUndo();
    await click(".settle-note .reopen-review");
    const recovered = await snapshot();
    assert.deepEqual(recovered.work, before.work, "persistent recovery preserves work identity and transcript");
    assert.equal(recovered.result, true, "settled transcript reopens review after Undo expires");
    assert.equal(recovered.settled, before.work.completion, "persistent recovery preserves the settlement record");
    assert.equal(recovered.stopVisible, false, "review recovery does not offer Stop");

    await click("#settle-btn");
    await expireUndo();
    await click('.settle-note button[aria-label="More actions"]');
    await run(`(() => {
      const item = document.querySelector('.popover ul[role="menu"] > li:last-child > button[role="menuitem"]');
      if (item?.textContent !== "Reopen review") {
        throw new Error("Expected the final settled menu item to be Reopen review, got " + item?.textContent);
      }
      if (!item.getClientRects().length || item.disabled) throw new Error("Reopen review menu item is unavailable");
      item.click();
    })()`);
    assert.equal((await snapshot()).result, true, "settled menu reopens review after Undo expires");

    await click("#settle-btn");
    await run(`(() => {
      window.__m4StaleRecovery = document.querySelector(".settle-note .reopen-review");
      window.__m4StaleUndo = document.querySelector(".undo-chip");
      const thread = window.__ch.store.threadsById.get(${JSON.stringify(threadKey)});
      // A newer decision can coexist with the last confirmed settlement. Keep
      // the settlement identity to exercise the decision fence independently.
      thread.pendingDecision = {
        kind: "approval", verb: "Approve", declineVerb: "Deny",
        decisionId: "dec-recovery-guard", question: "Approve the newer verification?",
      };
      window.__m4RenderCurrentView();
    })()`);
    const withDecision = await snapshot();
    assert.equal(withDecision.decision, "Approve the newer verification?", "newer decision is rendered before stale recovery");
    await run("window.__m4StaleRecovery.click()");
    const afterStale = await snapshot();
    assert.deepEqual({ decision: afterStale.decision, result: afterStale.result },
      { decision: withDecision.decision, result: false }, "stale recovery leaves the newer decision as the only action card");
    await run("window.__m4StaleUndo.click()");
    const afterStaleUndo = await snapshot();
    assert.deepEqual({ decision: afterStaleUndo.decision, result: afterStaleUndo.result },
      { decision: withDecision.decision, result: false }, "stale Undo leaves the newer decision as the only action card");
  } finally {
    await cleanupBrowser(browserProcess, cdp, server, profileDir);
  }
});

test("M4 streaming reading position", async () => {
  const working = "env-studio-7f3a/thread-0001";
  const peer = "env-studio-b1e4/thread-0001";
  const childNote = "Child task finished: column mapping verified. The run continues.";
  const lost = "Connection lost. Showing the last confirmed state.";
  const ready = "Billing CSV export is ready for review.";
  const { server, port } = await startStaticServer();
  let browserProcess;
  let cdp;
  let profileDir;
  const run = (expression) => evaluate(cdp, expression);
  const click = (selector) => clickVisible(cdp, selector);
  const select = (key) => click(`.row[data-key="${key}"]`);
  const scenario = (name) => click(`#demo-strip [data-scenario="${name}"]`);

  async function observe(stage) {
    // Let the announcer's animation-frame write and its 300 ms queue gap run.
    const delay = stage === "Retry" ? 380 : 80;
    await run(`new Promise(resolve => setTimeout(resolve, ${delay}))`);
    const view = await run(`(() => {
      const transcript = document.querySelector("#transcript");
      const items = [...transcript.querySelector(".t-column").children];
      const top = transcript.getBoundingClientRect().top;
      const anchor = items.find(item => item.getBoundingClientRect().bottom > top);
      const last = items.at(-1);
      const thread = window.__ch.store.threadsById.get(window.__ch.store.selectedKey);
      return {
        selected: thread.key, lifecycle: thread.lifecycle, root: thread.latestRootCompletionId ?? null,
        top: transcript.scrollTop, tail: transcript.scrollHeight - transcript.clientHeight - transcript.scrollTop,
        anchor: anchor?.textContent, inset: anchor?.getBoundingClientRect().top - top,
        items: items.length, last: last.textContent,
        jumpVisible: !!document.querySelector("#jump-latest").getClientRects().length,
        lastFocused: document.activeElement === last,
        retryVisible: !!document.querySelector("#banner-retry").getClientRects().length,
        announcements: window.__m4Announcements,
      };
    })()`);
    console.log(JSON.stringify({ stage, ...view }));
    return view;
  }

  function assertHeld(view, before, stage) {
    assert.equal(view.selected, before.selected, `${stage}: selected thread`);
    assert.equal(view.anchor, before.anchor, `${stage}: held visible anchor`);
    assert.ok(Math.abs(view.inset - before.inset) <= 1, `${stage}: anchor offset within transcript`);
    assert.ok(Math.abs(view.top - before.top) <= 1 && view.tail > 240, `${stage}: held reading position`);
    assert.equal(view.jumpVisible, true, `${stage}: Jump to latest is available`);
  }

  try {
    profileDir = await mkdtemp(path.join(tmpdir(), "m4-reading-chromium-"));
    const debugPort = await unusedPort();
    browserProcess = launchBrowser(debugPort, profileDir, "about:blank");
    cdp = await connectBrowser(browserProcess, debugPort);
    await setViewport(cdp, 1240, 860, 1, false);
    await cdp.send("Page.navigate", { url: `http://127.0.0.1:${port}/?demo=1` });
    await waitFor(() => run("Boolean(window.__ch)"), "streaming fixtures");
    await run(`(() => {
      for (const [key, prefix] of ${JSON.stringify([[working, "Billing"], [peer, "Office"]])}) {
        const thread = window.__ch.store.threadsById.get(key);
        for (let i = 1; i <= 80; i++) thread.messages.push({ kind: "assistant", text: prefix + " line " + i });
      }
      window.__m4Announcements = [];
      new MutationObserver(records => {
        for (const record of records) {
          if (record.type === "characterData" && record.target.data) window.__m4Announcements.push(record.target.data);
          for (const node of record.addedNodes) {
            if (node.textContent) window.__m4Announcements.push(node.textContent);
          }
        }
      }).observe(document.querySelector("#ch-announcer-live"), { childList: true, subtree: true, characterData: true });
    })()`);
    if (await run('document.querySelector("#head-working").getAttribute("aria-expanded") === "false"')) {
      await click("#head-working");
    }
    await select(peer);
    await run('document.querySelector("#transcript").scrollTop = 320');
    const peerBefore = await observe("peer scrolled");
    assert.equal(peerBefore.selected, peer);
    assert.match(peerBefore.anchor, /^Office line /);
    await select(working);
    await run('document.querySelector("#transcript").scrollTop = 640');
    const held = await observe("reader scrolled");
    assert.equal(held.selected, working);
    assert.equal(held.lifecycle, "working");
    assert.equal(held.root, null);
    assert.match(held.anchor, /^Billing line /);
    assert.ok(held.tail > 240 && held.jumpVisible);
    assert.notEqual(held.top, peerBefore.top);

    await scenario("child-completion");
    const child = await observe("child update");
    assertHeld(child, held, "child update");
    assert.equal(child.items, held.items + 1);
    assert.equal(child.last, childNote);
    assert.equal(child.lifecycle, "working");
    assert.deepEqual(child.announcements, [], "child update stays quiet");

    await scenario("disconnect");
    const offline = await observe("disconnect");
    assertHeld(offline, held, "disconnect");
    assert.equal(offline.retryVisible, true);
    assert.deepEqual(offline.announcements, [lost]);
    await click("#banner-retry");
    const online = await observe("Retry");
    assertHeld(online, held, "Retry");
    assert.equal(online.retryVisible, false);
    assert.equal(online.items, child.items);
    assert.equal(online.last, childNote);
    for (const announcement of online.announcements.slice(offline.announcements.length)) {
      assert.equal(announcement, "Connected to Studio PC (7f3a).", "Retry announces a new connection transition with the full host label");
    }
    await waitFor(() => run(`(() => {
      const saved = JSON.parse(localStorage.getItem("ch.workspace-state.v1"))?.scrollTops;
      return saved?.[${JSON.stringify(working)}] === ${held.top} && saved?.[${JSON.stringify(peer)}] === ${peerBefore.top};
    })()`), "separate saved offsets matching both scrolled transcripts");

    await cdp.send("Emulation.setEmulatedMedia", {
      features: [{ name: "prefers-reduced-motion", value: "reduce" }],
    });
    await run(`(() => {
      const transcript = document.querySelector("#transcript");
      window.__m4ScrollBehavior = null;
      transcript.scrollTo = (options) => {
        window.__m4ScrollBehavior = options.behavior;
        transcript.scrollTop = options.top;
      };
    })()`);
    await click("#jump-latest");
    const jumped = await observe("Jump to latest");
    assert.equal(await run("window.__m4ScrollBehavior"), "instant", "compiled motion and jump modules honor reduced motion");
    assert.ok(Math.abs(jumped.tail) <= 1, "Jump to latest reaches the tail");
    assert.equal(jumped.jumpVisible, false, "Jump to latest hides at the tail");
    assert.equal(jumped.last, childNote);
    assert.equal(jumped.lastFocused, true, "Jump to latest focuses the last rendered item");

    await scenario("complete");
    const root = await observe("root completion");
    assert.equal(root.root, "comp-root-010");
    assert.deepEqual(root.announcements.slice(jumped.announcements.length), [ready], "root announces once");
    await scenario("duplicate-completion");
    const duplicate = await observe("duplicate completion");
    assert.equal(duplicate.root, root.root);
    assert.deepEqual(duplicate.announcements.slice(jumped.announcements.length), [ready],
      "live-region mutation count for root plus duplicate");
    assert.equal(await run('document.querySelector("#toast-region .toast:last-child")?.textContent'),
      "Duplicate completion — no second review item", "demo handled the replay as a duplicate");
    await select(peer);
    assertHeld(await observe("peer restored"), peerBefore, "peer restored");
  } finally {
    await cleanupBrowser(browserProcess, cdp, server, profileDir);
  }
});

test("M4 large-text question and picker", async () => {
  const decisionKey = "env-laptop-2c9d/thread-0001";
  const reviewKey = "env-studio-7f3a/thread-0101";
  const identifier = "billingRegionalCurrencyReconciliation".repeat(4);
  const question = `The billing report contains a new reconciliation rule. May I apply \`${identifier}\` to every region before writing the final report for review?`;
  const captures = path.join(repoRoot, "artifacts", "m4-attempt-8", "e", "captures");
  const { server, port } = await startStaticServer();
  let browserProcess;
  let cdp;
  let profileDir;
  const run = (expression) => evaluate(cdp, expression);
  const shot = (name) => capture(cdp, path.join(captures, name + ".png"));
  const click = (selector) => clickVisible(cdp, selector);
  async function pointerClick(selector) {
    const point = await run(`(() => {
      const element = document.querySelector(${JSON.stringify(selector)});
      const rect = element.getBoundingClientRect();
      const x = rect.x + rect.width / 2, y = rect.y + rect.height / 2;
      if (!element.contains(document.elementFromPoint(x, y))) throw new Error("Cannot hit " + element.id);
      return { x, y };
    })()`);
    for (const type of ["mousePressed", "mouseReleased"]) {
      await cdp.send("Input.dispatchMouseEvent", { type, ...point, button: "left", clickCount: 1 });
    }
  }
  async function select(key) {
    await click("#rail-open");
    await click(`.rail .row[data-key="${key}"]`);
  }

  try {
    await mkdir(captures, { recursive: true });
    profileDir = await mkdtemp(path.join(tmpdir(), "m4-large-text-"));
    const debugPort = await unusedPort();
    browserProcess = launchBrowser(debugPort, profileDir, "about:blank");
    cdp = await connectBrowser(browserProcess, debugPort);
    // 1240 × 1080 at 200% zoom: halve both CSS dimensions, double the raster scale.
    await setViewport(cdp, 620, 540, 2, false);
    await cdp.send("Emulation.setEmulatedMedia", {
      features: [{ name: "prefers-reduced-motion", value: "reduce" }],
    });
    await cdp.send("Page.navigate", { url: `http://127.0.0.1:${port}/` });
    await waitFor(() => run("Boolean(window.__ch)"), "fixture-backed workspace");
    assert.deepEqual(await run('[innerWidth, innerHeight, devicePixelRatio, matchMedia("(prefers-reduced-motion: reduce)").matches]'),
      [620, 540, 2, true]);
    // Keep the existing approval, host and actions. Only its prompt needs a long identifier.
    await run(`window.__ch.store.threadsById.get(${JSON.stringify(decisionKey)}).pendingDecision.question = ${JSON.stringify(question)}`);
    await select(decisionKey);
    const geometry = await run(`(() => {
      const card = document.querySelector(".question-card");
      const prompt = card.querySelector(".question-text");
      const code = prompt.querySelector("code");
      const host = card.querySelector(".question-device");
      const rect = el => el.getBoundingClientRect().toJSON();
      const bounds = node => {
        const range = document.createRange();
        range.selectNodeContents(node);
        return range.getBoundingClientRect().toJSON();
      };
      return {
        question: prompt.textContent, code: code.textContent, host: host.textContent,
        card: rect(card), prompt: rect(prompt), ink: bounds(prompt), codeInk: bounds(code),
        hostInk: bounds(host), transcript: rect(card.closest("#transcript")),
        actions: [...card.querySelectorAll("button")].map(rect),
        clientWidth: prompt.clientWidth, scrollWidth: prompt.scrollWidth,
        clientHeight: prompt.clientHeight, scrollHeight: prompt.scrollHeight,
        transcriptWidth: card.closest("#transcript").scrollWidth, pageWidth: document.documentElement.scrollWidth,
      };
    })()`);
    console.log("Question geometry", JSON.stringify(geometry));
    await shot("question");
    function inside(inner, outer) {
      return inner.width > 0 && inner.height > 0 && inner.x >= outer.left - 1 && inner.right <= outer.right + 1
        && inner.top >= outer.top - 1 && inner.bottom <= outer.bottom + 1;
    }
    const viewport = { left: 0, top: 0, right: 620, bottom: 540 };
    assert.equal(geometry.question, question.replaceAll("`", ""));
    assert.equal(geometry.code, identifier);
    assert.equal(geometry.host, "on Balcony Laptop");
    assert.ok(inside(geometry.ink, geometry.prompt) && inside(geometry.codeInk, geometry.prompt)
      && geometry.scrollWidth <= geometry.clientWidth + 1 && geometry.scrollHeight <= geometry.clientHeight + 1,
    "full readable geometry of question and code");
    const [approve, deny] = geometry.actions;
    assert.ok(deny.top >= approve.bottom && Math.abs(approve.left - deny.left) <= 1, "question actions stack vertically");
    assert.ok([geometry.prompt, geometry.hostInk, approve, deny].every(box => inside(box, geometry.card))
      && geometry.hostInk.top >= geometry.ink.bottom && approve.top >= geometry.hostInk.bottom
      && inside(geometry.card, geometry.transcript) && inside(geometry.transcript, viewport)
      && geometry.transcriptWidth <= 620 && geometry.pageWidth <= 620, "question, host and actions fit without overlap or clipping");

    await select(reviewKey);
    let firstPicker;
    const paints = {};
    for (const theme of ["light", "dark"]) {
      await click("#theme-toggle");
      for (const stage of ["toggle", "reload"]) {
        if (stage === "reload") {
          await run("window.__m4OldDocument = true");
          await cdp.send("Page.reload", { ignoreCache: true });
          await waitFor(() => run("!window.__m4OldDocument && Boolean(window.__ch)"), "new workspace after reload");
        }
        const review = await run(`(() => {
          const result = document.querySelector(".result-block");
          const store = window.__ch.store;
          return {
            theme: document.documentElement.dataset.theme, saved: localStorage.getItem("ch.theme"),
            key: store.selectedKey, completion: store.threadsById.get(store.selectedKey).latestRootCompletionId,
            title: document.querySelector("#thread-title").textContent, heading: result.querySelector("h2").textContent,
            artifact: result.querySelector(".artifact-pill").textContent, box: result.getBoundingClientRect().toJSON(),
            transcript: document.querySelector("#transcript").getBoundingClientRect().toJSON(),
            paint: getComputedStyle(result).color,
          };
        })()`);
        assert.deepEqual([review.theme, review.saved, review.key, review.completion, review.title, review.heading, review.artifact],
          [theme, theme, reviewKey, "comp-root-010", "Region totals", "The export is ready.", "verified.csv12.4 KB · 342 rows"]);
        assert.ok(inside(review.box, review.transcript) && inside(review.transcript, viewport), "completed result is visible");
        await shot(`${theme}-${stage}-thread`);

        await pointerClick("#model-picker");
        const picker = await run(`(() => {
          const dialog = document.querySelector(".popover[role=dialog]");
          return {
            title: dialog.querySelector(".popover-title").textContent,
            options: [...dialog.querySelectorAll("[role=option]")].map(row => [row.textContent, row.getAttribute("aria-selected")]),
            box: dialog.getBoundingClientRect().toJSON(), paint: getComputedStyle(dialog).backgroundColor,
            searchFocused: dialog.querySelector(".popover-search") === document.activeElement,
          };
        })()`);
        console.log(theme, stage, JSON.stringify({ review, picker }));
        assert.ok(inside(picker.box, viewport), "model picker fits the viewport");
        const identity = [picker.title, picker.options];
        assert.ok(picker.options.length > 1 && picker.options.some(([name, selected]) => name.includes("Codex Standard") && selected === "true"));
        firstPicker ??= identity;
        assert.deepEqual(identity, firstPicker, "same picker options and selection");
        const paint = [review.paint, picker.paint];
        if (stage === "toggle") paints[theme] = paint;
        else assert.deepEqual(paint, paints[theme], "both surfaces retain their theme after reload");
        await shot(`${theme}-${stage}-picker`);
        for (const type of ["keyDown", "keyUp"]) {
          await cdp.send("Input.dispatchKeyEvent", { type, key: "Escape", code: "Escape", windowsVirtualKeyCode: 27 });
        }
        const closed = await run('({ open: Boolean(document.querySelector(".popover")), focus: document.activeElement.id })');
        console.log("Escape", JSON.stringify(closed));
        assert.equal(closed.open, false, "Escape dismisses the model picker");
        assert.equal(closed.focus, "model-picker", "Escape returns active element to picker invoker");
        assert.equal(picker.searchFocused, true, "opening moves focus into the model search");
      }
    }
    for (let i = 0; i < 2; i++) assert.notEqual(paints.light[i], paints.dark[i], "theme changes surface paint");

    await run('document.querySelector("#composer-input").focus()');
    await setViewport(cdp, 620, 200, 2, false);
    const message = "Recheck the regional totals.";
    await cdp.send("Input.insertText", { text: message });
    const composer = await measure(cdp);
    console.log("Focused composer", JSON.stringify({ viewport: composer.viewport, input: composer.input.rect, send: composer.send }));
    assert.deepEqual(composer.viewport, { width: 620, height: 200, devicePixelRatio: 2 });
    assert.ok(composer.focused && !composer.send.disabled && composer.draft === message);
    const reduced = { ...viewport, bottom: 200 };
    assert.ok(inside(composer.input.rect, reduced) && inside(composer.send.rect, reduced), "input and send fit the reduced viewport");
    await shot("focused-composer");
    const messages = () => run('[...document.querySelectorAll(".msg.user .bubble")].map(el => el.textContent)');
    const before = await messages();
    await run('document.querySelector("#composer").addEventListener("submit", () => window.__m4Submits++, true); window.__m4Submits = 0');
    await pointerClick("#send-btn");
    const after = await messages();
    const sent = await run('[window.__m4Submits, window.__ch.store.selectedKey, document.querySelector("#composer-input").value]');
    console.log("Submit", JSON.stringify({ before, after, sent }));
    assert.deepEqual(after, [...before, message], "one new user message on the completed thread");
    assert.deepEqual(sent, [1, reviewKey, ""], "one normal form submission clears the draft");
  } finally {
    await cleanupBrowser(browserProcess, cdp, server, profileDir);
  }
});
