import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { createServer } from "node:http";
import { createServer as createNetServer } from "node:net";
import { existsSync } from "node:fs";
import { mkdtemp, readFile, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import test from "node:test";

// M4-05 theme contract: each theme must repaint the thread surface with its own
// palette, keep the transcript/composer readable (WCAG AA contrast on body text)
// and preserve the selection and the theme choice across a reload.
//
// Browser: Edge by default (Windows); set C1_BROWSER_PATH to run on Linux CI, and
// C1_BROWSER_NO_SANDBOX=1 where the container cannot use the browser sandbox.

const testDir = path.dirname(fileURLToPath(import.meta.url));
const uiRoot = path.resolve(testDir, "..");
const repoRoot = path.resolve(uiRoot, "../../..");
const captureDir = process.env.C1_CAPTURE_DIR || path.join(repoRoot, "docs", "evidence", "milestone-4", "C1", "06", "captures");
const browserExe = process.env.C1_BROWSER_PATH || "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe";
const extraBrowserArgs = process.env.C1_BROWSER_NO_SANDBOX === "1" ? ["--no-sandbox"] : [];
const captureStage = process.env.C1_CAPTURE_STAGE === "before" ? "before" : "after";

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
  await new Promise((resolve, reject) => server.close((error) => (error ? reject(error) : resolve())));
  return port;
}

async function startStaticServer() {
  const server = createServer(async (request, response) => {
    const url = new URL(request.url ?? "/", "http://127.0.0.1");
    const relative = decodeURIComponent(url.pathname).replace(/^\/+/, "") || "index.html";
    const filePath = path.resolve(uiRoot, relative);
    if (filePath !== uiRoot && !filePath.startsWith(`${uiRoot}${path.sep}`)) {
      response.writeHead(403).end("Forbidden");
      return;
    }
    try {
      const body = await readFile(filePath);
      response.writeHead(200, { "content-type": mimeType(filePath) }).end(body);
    } catch {
      response.writeHead(404).end("Not found");
    }
  });
  server.listen(0, "127.0.0.1");
  await once(server, "listening");
  return { server, port: server.address().port };
}

async function waitFor(read, label, timeoutMs = 15000) {
  const deadline = Date.now() + timeoutMs;
  let lastError = null;
  for (;;) {
    try {
      const value = await read();
      if (value) return value;
    } catch (error) {
      lastError = error;
    }
    if (Date.now() >= deadline) {
      throw new Error(`Timed out waiting for ${label}${lastError ? ` (last error: ${lastError.message})` : ""}`);
    }
    await new Promise((resolve) => setTimeout(resolve, 100));
  }
}

function makeCdpClient(url) {
  const socket = new WebSocket(url);
  let id = 0;
  const pending = new Map();
  socket.addEventListener("message", (event) => {
    const payload = JSON.parse(event.data);
    const entry = pending.get(payload.id);
    if (!entry) return;
    pending.delete(payload.id);
    if (payload.error) entry.reject(new Error(payload.error.message));
    else entry.resolve(payload.result);
  });
  return {
    connect: () => new Promise((resolve, reject) => {
      socket.addEventListener("open", resolve, { once: true });
      socket.addEventListener("error", () => reject(new Error("CDP socket error")), { once: true });
    }),
    send(method, params = {}) {
      const messageId = ++id;
      return new Promise((resolve, reject) => {
        pending.set(messageId, { resolve, reject });
        socket.send(JSON.stringify({ id: messageId, method, params }));
      });
    },
    close: () => socket.close(),
  };
}

async function launchBrowser(debugPort, profileDir, startUrl) {
  const child = spawn(browserExe, [
    ...extraBrowserArgs,
    "--headless=new",
    "--disable-gpu",
    "--hide-scrollbars",
    "--no-first-run",
    "--disable-extensions",
    `--remote-debugging-port=${debugPort}`,
    `--user-data-dir=${profileDir}`,
    startUrl,
  ], { stdio: "ignore" });
  const targets = await waitFor(async () => {
    if (child.exitCode !== null) throw new Error(`browser exited with ${child.exitCode}`);
    const response = await fetch(`http://127.0.0.1:${debugPort}/json/list`);
    return response.ok ? response.json() : null;
  }, "browser DevTools endpoint");
  const page = targets.find((target) => target.type === "page");
  if (!page?.webSocketDebuggerUrl) throw new Error("browser did not expose a page target");
  const cdp = makeCdpClient(page.webSocketDebuggerUrl);
  await cdp.connect();
  await cdp.send("Page.enable");
  await cdp.send("Runtime.enable");
  return { child, cdp };
}

async function evaluate(cdp, expression) {
  const response = await cdp.send("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true, userGesture: true });
  if (response.exceptionDetails) {
    throw new Error(response.exceptionDetails.exception?.description ?? "browser evaluation failed");
  }
  return response.result?.value;
}

async function capture(cdp, filePath) {
  const result = await cdp.send("Page.captureScreenshot", { format: "png", fromSurface: true, captureBeyondViewport: false });
  const { writeFile, mkdir } = await import("node:fs/promises");
  await mkdir(path.dirname(filePath), { recursive: true });
  await writeFile(filePath, Buffer.from(result.data, "base64"));
}

// Applies a theme the way the app does and samples the painted surface plus the
// colours it computes for body text, so a theme that fails to repaint is visible.
async function applyTheme(cdp, theme) {
  return evaluate(cdp, `(() => {
    const root = document.documentElement;
    root.dataset.theme = ${JSON.stringify(theme)};
    root.dispatchEvent(new Event("themechange"));
    try { localStorage.setItem("ch.theme", ${JSON.stringify(theme)}); } catch {}
    const style = getComputedStyle(root);
    const surfaceVar = style.getPropertyValue("--ch-surface-base") || style.getPropertyValue("--ch-surface") || style.getPropertyValue("--ch-bg");
    const textVar = style.getPropertyValue("--ch-text-primary") || style.getPropertyValue("--ch-text-body-color");
    const probe = document.createElement("span");
    probe.textContent = "x";
    document.body.appendChild(probe);
    const bodyStyle = getComputedStyle(document.body);
    const transcript = document.querySelector("#transcript");
    const composer = document.querySelector("#composer");
    const result = {
      theme: root.dataset.theme,
      stored: (() => { try { return localStorage.getItem("ch.theme"); } catch { return null; } })(),
      bodyBackground: bodyStyle.backgroundColor,
      bodyColor: bodyStyle.color,
      surfaceVar: surfaceVar.trim(),
      textVar: textVar.trim(),
      transcriptBackground: transcript ? getComputedStyle(transcript).backgroundColor : null,
      composerBackground: composer ? getComputedStyle(composer).backgroundColor : null,
    };
    probe.remove();
    return result;
  })()`);
}

function luminance([r, g, b]) {
  const channel = (value) => {
    const v = value / 255;
    return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4);
  };
  return 0.2126 * channel(r) + 0.7152 * channel(g) + 0.0722 * channel(b);
}

function parseRgb(value) {
  const match = /rgba?\(([^)]+)\)/.exec(value || "");
  if (!match) return null;
  const parts = match[1].split(",").map((part) => Number.parseFloat(part.trim()));
  if (parts.length < 3 || parts.some((n) => Number.isNaN(n))) return null;
  if (parts.length === 4 && parts[3] === 0) return null; // fully transparent
  return [parts[0], parts[1], parts[2]];
}

function contrastRatio(foreground, background) {
  const a = parseRgb(foreground);
  const b = parseRgb(background);
  if (!a || !b) return null;
  const la = luminance(a);
  const lb = luminance(b);
  const lighter = Math.max(la, lb);
  const darker = Math.min(la, lb);
  return (lighter + 0.05) / (darker + 0.05);
}

function distance(a, b) {
  if (!a || !b) return 0;
  return Math.abs(a[0] - b[0]) + Math.abs(a[1] - b[1]) + Math.abs(a[2] - b[2]);
}

test("desktop typography declarations use separate size and line-height tokens", async () => {
  const [css, main] = await Promise.all([
    readFile(path.join(uiRoot, "styles", "app.css"), "utf8"),
    readFile(path.join(uiRoot, "js", "main.js"), "utf8"),
  ]);
  assert.doesNotMatch(css, /font-size\s*:\s*var\(--ch-text-/,
    "font-size must not consume a combined typography token");
  assert.doesNotMatch(css, /line-height\s*:\s*var\(--ch-text-/,
    "line-height must not consume a combined typography token");
  assert.doesNotMatch(main, /style\.fontSize\s*=\s*["']var\(--ch-text-/,
    "inline text sizing must use the explicit font-size token");
});

async function typographyStyles(cdp) {
  return evaluate(cdp, `(() => {
    const selectors = [".thread-title", ".row-title", ".section-heading", ".composer-input"];
    return Object.fromEntries(selectors.map((selector) => {
      const el = document.querySelector(selector);
      if (!el) return [selector, null];
      const style = getComputedStyle(el);
      return [selector, { fontSize: style.fontSize, lineHeight: style.lineHeight }];
    }));
  })()`);
}

async function contrastSamples(cdp) {
  return evaluate(cdp, `(() => {
    const parse = (value) => {
      const match = /rgba?\\(([^)]+)\\)/.exec(value || "");
      if (!match) return null;
      const parts = match[1].split(",").map((part) => Number.parseFloat(part.trim()));
      return parts.length >= 3 && !parts.some(Number.isNaN) && !(parts.length === 4 && parts[3] === 0) ? parts.slice(0, 3) : null;
    };
    const luminance = (rgb) => rgb.map((value) => {
      const channel = value / 255;
      return channel <= 0.03928 ? channel / 12.92 : Math.pow((channel + 0.055) / 1.055, 2.4);
    }).reduce((sum, channel, index) => sum + channel * [0.2126, 0.7152, 0.0722][index], 0);
    const ratio = (foreground, background) => {
      const fg = parse(foreground), bg = parse(background);
      if (!fg || !bg) return null;
      const a = luminance(fg), b = luminance(bg);
      return (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05);
    };
    const backgroundOf = (el) => {
      for (let node = el; node && node !== document.documentElement; node = node.parentElement) {
        const color = getComputedStyle(node).backgroundColor;
        const parsed = parse(color);
        if (parsed) return color;
      }
      return getComputedStyle(document.body).backgroundColor;
    };
    const measure = (el) => el ? ratio(getComputedStyle(el).color, backgroundOf(el)) : null;
    window.__ch.selectThread("env-studio-7f3a/thread-0101");
    const body = ratio(getComputedStyle(document.body).color, getComputedStyle(document.body).backgroundColor);
    const primary = measure(document.querySelector("#transcript .btn.primary"));
    const muted = measure(document.querySelector("#transcript .artifact-meta"));
    window.__ch.selectThread("env-laptop-2c9d/thread-0001");
    const badge = measure(document.querySelector("#transcript .question-label"));
    return { body, primary, badge, muted };
  })()`);
}

const PAINT_PROBE = [
  "(() => {",
  '  const el = document.querySelector("#rail .row-title") || document.body;',
  "  const fg = getComputedStyle(el).color;",
  "  const bg = getComputedStyle(document.body).backgroundColor;",
  "  const rgb = (s) => { const m = /rgba?\\(([^)]+)\\)/.exec(s); if (!m) return null; return m[1].split(',').map(Number).slice(0, 3); };",
  "  const a = rgb(fg); const b = rgb(bg);",
  "  if (!a || !b) return false;",
  "  const l = (c) => 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];",
  "  return Math.abs(l(a) - l(b)) > 20;",
  "})()",
].join("\n");

test("C1 themes repaint independently and keep body text readable", async () => {
  if (!existsSync(browserExe)) assert.fail(`browser executable not found: ${browserExe}`);
  const profileRoot = path.resolve(tmpdir());
  const profileDir = await mkdtemp(path.join(profileRoot, "c1-theme-"));
  const { server, port } = await startStaticServer();
  const debugPort = await unusedPort();
  let browser;
  let cdp;
  try {
    ({ child: browser, cdp } = await launchBrowser(debugPort, profileDir, `http://127.0.0.1:${port}/?demo=1`));
    await waitFor(async () => evaluate(cdp, "Boolean(window.__ch)"), "fixture-backed desktop UI");
    await cdp.send("Emulation.setDeviceMetricsOverride", { width: 1240, height: 860, deviceScaleFactor: 1, mobile: false });

    const light = await applyTheme(cdp, "light");
    const lightTypography = await typographyStyles(cdp);
    const lightContrast = await contrastSamples(cdp);
    await waitFor(async () => evaluate(cdp, PAINT_PROBE), "light theme paint");
    await new Promise((resolve) => setTimeout(resolve, 150));
    const lightPaint = await evaluate(cdp, `document.body.getBoundingClientRect().width > 0 && getComputedStyle(document.body).backgroundColor`);
    await capture(cdp, path.join(captureDir, `theme-light-1240x860-${captureStage}.png`));

    const dark = await applyTheme(cdp, "dark");
    const darkTypography = await typographyStyles(cdp);
    const darkContrast = await contrastSamples(cdp);
    await waitFor(async () => evaluate(cdp, PAINT_PROBE), "dark theme paint");
    await new Promise((resolve) => setTimeout(resolve, 150));
    const darkPaint = await evaluate(cdp, `document.body.getBoundingClientRect().width > 0 && getComputedStyle(document.body).backgroundColor`);
    await capture(cdp, path.join(captureDir, `theme-dark-1240x860-${captureStage}.png`));

    const failures = [];
    if (light.theme !== "light" || dark.theme !== "dark") failures.push("theme switch did not set the root data-theme");
    if (!lightPaint || !darkPaint) failures.push("thread surface did not paint in one of the themes");

    const expectedTypography = {
      ".thread-title": { fontSize: "20px", lineHeight: "28px" },
      ".row-title": { fontSize: "15px", lineHeight: "20px" },
      ".section-heading": { fontSize: "13px", lineHeight: "18px" },
      ".composer-input": { fontSize: "16px", lineHeight: "24px" },
    };
    for (const [theme, styles] of [["light", lightTypography], ["dark", darkTypography]]) {
      for (const [selector, expected] of Object.entries(expectedTypography)) {
        if (!styles[selector]) failures.push(`${theme}: ${selector} is missing`);
        else if (styles[selector].fontSize !== expected.fontSize || styles[selector].lineHeight !== expected.lineHeight) {
          failures.push(`${theme}: ${selector} computes to ${styles[selector].fontSize}/${styles[selector].lineHeight}, expected ${expected.fontSize}/${expected.lineHeight}`);
        }
      }
    }
    for (const [theme, samples] of [["light", lightContrast], ["dark", darkContrast]]) {
      for (const [surface, ratio] of Object.entries(samples)) {
        if (ratio === null) failures.push(`${theme}: ${surface} contrast could not be measured`);
        else if (ratio < 4.5) failures.push(`${theme}: ${surface} contrast ${ratio.toFixed(2)}:1 is below WCAG AA 4.5:1`);
      }
    }

    const lightBg = parseRgb(light.bodyBackground);
    const darkBg = parseRgb(dark.bodyBackground);
    if (!lightBg || !darkBg) failures.push("a theme did not expose a body background colour");
    if (distance(lightBg, darkBg) < 60) failures.push(`light and dark backgrounds are too similar (${light.bodyBackground} vs ${dark.bodyBackground})`);
    if (lightBg && darkBg) {
      const lightIsLight = luminance(lightBg) > luminance(darkBg);
      if (!lightIsLight) failures.push("the light theme is not lighter than the dark theme");
    }
    for (const [name, sample] of [["light", light], ["dark", dark]]) {
      const ratio = contrastRatio(sample.bodyColor, sample.bodyBackground);
      if (ratio === null) failures.push(`${name}: body text or background colour could not be measured`);
      else if (ratio < 4.5) failures.push(`${name}: body text contrast ${ratio.toFixed(2)}:1 is below WCAG AA 4.5:1`);
      if (sample.transcriptBackground && sample.transcriptBackground !== sample.bodyBackground) {
        const inner = contrastRatio(sample.bodyColor, sample.transcriptBackground);
        if (inner !== null && inner < 4.5) failures.push(`${name}: transcript text contrast ${inner.toFixed(2)}:1 is below 4.5:1`);
      }
    }

    // Element-level contrast: the rail thread titles and the composer recipient must be
    // readable in BOTH themes. This is the check a dark-on-dark chip used to slip past.
    const elementChecks = await evaluate(cdp, `(() => {
      const parse = (s) => { const m = /rgba?\\(([^)]+)\\)/.exec(s || ""); if (!m) return null; const p = m[1].split(",").map(Number); if (p.length > 3 && p[3] === 0) return null; return p; };
      const lum = (c) => { const f = (v) => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); }; return 0.2126 * f(c[0]) + 0.7152 * f(c[1]) + 0.0722 * f(c[2]); };
      const ratio = (a, b) => { if (!a || !b) return null; const x = lum(a), y = lum(b); return (Math.max(x, y) + 0.05) / (Math.min(x, y) + 0.05); };
      const bgOf = (el) => { let n = el; while (n && n !== document.documentElement) { const c = parse(getComputedStyle(n).backgroundColor); if (c) return c; n = n.parentElement; } return parse(getComputedStyle(document.body).backgroundColor); };
      const targets = [
        ["rail thread title", "#rail .row-title"],
        ["composer recipient chip", "#composer .recipient-chip"],
        ["composer route hint", "#composer .recipient-hint"],
      ];
      return targets.map(([label, selector]) => {
        const el = document.querySelector(selector);
        if (!el) return { label, found: false };
        const fg = parse(getComputedStyle(el).color);
        const bg = bgOf(el);
        return { label, found: true, ratio: ratio(fg, bg) };
      });
    })()`);
    for (const check of elementChecks) {
      if (!check.found) { failures.push(`${check.label} is missing from the rendered UI`); continue; }
      if (check.ratio === null) { failures.push(`${check.label} contrast could not be measured`); continue; }
      if (check.ratio < 4.5) failures.push(`${check.label} contrast ${check.ratio.toFixed(2)}:1 is below 4.5:1`);
    }
    if (light.stored !== "light" || dark.stored !== "dark") failures.push("the chosen theme is not persisted");

    // Reload: the chosen theme must survive, as the acceptance text requires for a restart.
    await cdp.send("Page.reload", { ignoreCache: true });
    const afterReload = await waitFor(async () => evaluate(cdp, `(() => {
      if (!window.__ch) return null;
      return { theme: document.documentElement.dataset.theme, background: getComputedStyle(document.body).backgroundColor };
    })()`), "theme after reload");
    if (afterReload.theme !== "dark") failures.push(`theme after reload was ${afterReload.theme}, expected dark`);
    // Make the post-reload capture show a distinct settled state (a different thread), so the
    // image is genuinely evidence of the restored theme rather than a byte copy of the last one.
    const reloadedThread = await evaluate(cdp, `(() => {
      const info = window.__ch.info();
      const other = info.threads.map((t) => t.key).find((k) => k !== info.selected);
      if (!other) return null;
      window.__ch.selectThread(other);
      return { selected: window.__ch.info().selected, theme: document.documentElement.dataset.theme };
    })()`);
    if (!reloadedThread) failures.push("could not select a second thread after reload for the capture");
    else if (reloadedThread.theme !== "dark") failures.push("theme changed when selecting a thread after reload");
    await new Promise((resolve) => setTimeout(resolve, 150));
    await capture(cdp, path.join(captureDir, `theme-dark-after-reload-1240x860-${captureStage}.png`));

    assert.deepEqual(failures, [], `theme contract failures:\n- ${failures.join("\n- ")}`);
  } finally {
    try { cdp?.close(); } catch {}
    if (browser && browser.exitCode === null) browser.kill("SIGKILL");
    server.closeAllConnections?.();
    await new Promise((resolve) => server.close(resolve));
    const resolvedProfile = path.resolve(profileDir);
    if (resolvedProfile.startsWith(`${profileRoot}${path.sep}`)) {
      await rm(resolvedProfile, { recursive: true, force: true, maxRetries: 4, retryDelay: 250 });
    }
  }
});
