import assert from "node:assert/strict";
import { createHash, randomUUID } from "node:crypto";
import { createConnection } from "node:net";
import { once } from "node:events";
import { mkdir, mkdtemp, readdir, rm, stat, unlink, writeFile } from "node:fs/promises";
import { writeFileSync } from "node:fs";
import os from "node:os";
import path from "node:path";
import { spawn, spawnSync } from "node:child_process";
import { fileURLToPath } from "node:url";
import test from "node:test";
import {
  cleanupBrowser,
  connectBrowser,
  createCdpClient,
  startBrowser,
  startStaticServer,
  unusedPort,
  waitFor,
} from "./harness/cdp-harness.mjs";

const repo = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../../../../");
const uiDirectory = path.join(repo, "integrations/t3/desktop-ui");
const coordinatorProject = path.join(repo, "src/Coordinator/Coordinator.csproj");
const linuxHostProject = path.join(repo, "src/LinuxHost/LinuxHost.csproj");
const dotnet = process.env.DOTNET || "dotnet";
const toolbarEntries = [
  { selector: 'button[data-utility="planning"]', operation: "utility.planning.get", view: "planning" },
  { selector: 'button[data-utility="usage"]', operation: "utility.usage.get", view: "usage" },
  { selector: 'button[data-utility="sessions"]', operation: "utility.sessions.list", view: "sessions" },
  { selector: 'button[data-utility="changes"]', operation: "utility.changes.get", view: "changes" },
  { selector: 'button[data-utility="readiness"]', operation: "utility.readiness.doctor", view: "readiness" },
  { selector: 'button[data-utility="models"][data-scope="project"]', operation: "utility.models.get", view: "models", scope: "project" },
  { selector: 'button[data-utility="models"][data-scope="application"]', operation: "utility.models.get", view: "models", scope: "application" },
  { selector: 'button[data-utility="switch-model"]', operation: "utility.sessions.get", view: "switch-model" },
  { selector: 'button[data-utility="assistance"]', operation: "utility.assistance.status", view: "assistance" },
];
let assertionCount = 0;

test("utility drawers use the real Coordinator through LinuxHost", async (t) => {
  const browserPath = process.env.C1_BROWSER_PATH;
  assert.ok(browserPath, "C1_BROWSER_PATH must name the installed Chromium executable");
  assertionCount++;

  // Keep the coordinator's disposable doctor pipe path below Linux sun_path's
  // 108-byte limit even when the runner's default TMPDIR is deeply nested.
  const tempRoot = await mkdtemp(path.join("/tmp", "m4-ud-"));
  const buildOptions = dotnetBuildOptions(tempRoot);
  const stateDirectory = path.join(tempRoot, "coordinator-state");
  const profileRoot = path.join(tempRoot, "browser-profiles");
  const profileDirectory = path.join(profileRoot, "utilities");
  const projectDirectory = path.join(tempRoot, "project");
  const pipeName = `fh-${createHash("sha256").update(path.resolve(stateDirectory)).digest("hex").slice(0, 16)}`;
  const pipePath = path.join(tempRoot, `CoreFxPipe_${pipeName}`);
  const debugPort = await unusedPort();
  const debugEndpoint = `http://127.0.0.1:${debugPort}`;
  const oldPipePaths = new Set(await pipePaths([tempRoot, os.tmpdir(), "/tmp"]));
  await Promise.all([mkdir(stateDirectory, { recursive: true }), mkdir(profileRoot, { recursive: true }), mkdir(projectDirectory, { recursive: true })]);

  await writeFile(path.join(tempRoot, "assist.html"), `<!doctype html><html><head><title>Local assistance fixture</title></head><body>
    <h1>Local assistance fixture</h1><button type="button">Fixture action</button>
    <label>Fixture input <input type="text" aria-label="Fixture input"></label>
    <a href="/assist.html">Local link</a>
  </body></html>`);
  const fixture = await startStaticServer(tempRoot);
  const assistanceUrl = `http://127.0.0.1:${fixture.port}/assist.html`;
  const projectBase = createGitProject(projectDirectory, "id,name\n1,Ada\n2,\"Grace, Jr.\"\n3,\"Quoted \"\"name\"\"\"\n");
  await writeFile(path.join(projectDirectory, "README.md"), "after base commit\n");
  await writeFile(path.join(projectDirectory, "new.txt"), "untracked utility fixture\n");

  const browser = startBrowser(browserPath, debugPort, profileDirectory, assistanceUrl,
    [...(process.env.C1_BROWSER_NO_SANDBOX === "1" ? ["--no-sandbox"] : []), "--disable-dev-shm-usage"]);
  let assistanceCdp;
  let uiCdp;
  let coordinator;
  let linuxHost;
  let hostUrl = null;

  t.after(async () => {
    await cleanupBrowser(browser, uiCdp ?? assistanceCdp, fixture.server, profileDirectory, { profileRoot });
    assistanceCdp?.close();
    await stopChild(linuxHost);
    await stopChild(coordinator);
    if (hostUrl) await waitFor(async () => {
      try { await fetch(hostUrl, { cache: "no-store", signal: AbortSignal.timeout(300) }); return false; }
      catch { return true; }
    }, "LinuxHost listener shutdown", 3000);
    await waitFor(async () => {
      try { await queryStatus(pipePath); return false; }
      catch (error) { return error.code === "ECONNREFUSED" || error.code === "ENOENT"; }
    }, "Coordinator socket shutdown", 5000);
    if (await exists(pipePath)) {
      const info = await stat(pipePath);
      assert.equal(info.isSocket(), true, `refusing to remove non-socket Coordinator path: ${pipePath}`);
      await unlink(pipePath);
    }
    assert.equal(await exists(pipePath), false, "Coordinator socket remained after utility test");
    const newPipePaths = (await pipePaths([tempRoot, os.tmpdir(), "/tmp"])).filter((name) => !oldPipePaths.has(name));
    assert.deepEqual(newPipePaths, [], `utility suite left Unix sockets behind: ${newPipePaths.join(", ")}`);
    await rm(tempRoot, { recursive: true, force: true, maxRetries: 4, retryDelay: 200 });
    assert.equal(await exists(tempRoot), false, "utility suite temporary directory was not removed");
  });

  assistanceCdp = await connectBrowser(browser, debugPort, { timeoutMs: 20000, requestTimeoutMs: 15000 });
  coordinator = startChild(dotnet, [
    "run", "--project", coordinatorProject, "--configuration", "Debug", "--no-launch-profile",
    ...buildOptions, "--",
    "serve", stateDirectory, pipeName, "--assistance-cdp", debugEndpoint,
  ], "Coordinator", { TMPDIR: tempRoot });
  const ready = await waitFor(async () => {
    if (hasExited(coordinator)) throw childFailure(coordinator, "Coordinator exited before /status was ready");
    try { return await queryStatus(pipePath); } catch { return null; }
  }, "real Coordinator /status over its Unix socket", 25000);
  verify(typeof ready.Message === "string", "real Coordinator answered /status");
  verify(Buffer.byteLength(pipePath) <= 107, "Coordinator Unix socket path fits sun_path");

  const selected = await sendCoordinatorCommand(pipePath, {
    Id: randomUUID(), Text: "", SelectProject: { Directory: projectDirectory, Revision: projectBase },
  });
  verify(selected.Project?.Root === projectDirectory, "temporary Git project is selected in the real Coordinator");
  const launched = await sendCoordinatorCommand(pipePath, { Id: randomUUID(), Text: "/run-csv" });
  const runId = launched.Run?.Id;
  verify(Boolean(runId) && launched.Run.ProjectCsv === true, "real Coordinator starts an active project run for utility operations");
  const paused = await sendCoordinatorCommand(pipePath, { Id: randomUUID(), Text: "/pause" });
  verify(paused.Run?.Id === runId && paused.Message === "Paused",
    `project run is paused while utility operations are exercised: ${JSON.stringify({ launched: launched.Run, paused })}`);
  verify(projectBase.length >= 40, "project fixture has a committed Git base revision");

  linuxHost = startChild(dotnet, [
    "run", "--project", linuxHostProject, "--configuration", "Debug", "--no-launch-profile",
    ...buildOptions, "--",
    "--pipe", pipeName, "--ui-dir", uiDirectory,
  ], "LinuxHost", { TMPDIR: tempRoot });
  const host = await waitFor(() => {
    if (hasExited(linuxHost)) throw childFailure(linuxHost, "LinuxHost exited before READY");
    const match = linuxHost.stdout.match(/(?:^|\n)READY url=(http:\/\/127\.0\.0\.1:\d+\/\S*) token=([0-9a-f]{64})(?:\r?\n|$)/);
    return match ? { url: match[1], token: match[2] } : null;
  }, "LinuxHost READY line", 20000);
  hostUrl = host.url;
  verify(/^http:\/\/127\.0\.0\.1:\d+\/$/.test(hostUrl), "LinuxHost serves the unmodified UI on loopback");
  verify(await exists(pipePath), "Coordinator is bound to the pipe used by LinuxHost");

  const newTargetResponse = await fetch(`http://127.0.0.1:${debugPort}/json/new?about%3Ablank`, { method: "PUT" });
  assert.equal(newTargetResponse.ok, true, "Chromium exposes a second page target for the T3 UI");
  assertionCount++;
  const newTarget = await newTargetResponse.json();
  uiCdp = createCdpClient(newTarget.webSocketDebuggerUrl, { requestTimeoutMs: 15000 });
  await uiCdp.connect();
  await uiCdp.send("Page.enable");
  await uiCdp.send("Runtime.enable");
  await uiCdp.send("Emulation.setDeviceMetricsOverride", { width: 420, height: 640, deviceScaleFactor: 1, mobile: false });
  await uiCdp.send("Page.addScriptToEvaluateOnNewDocument", { source: `(() => {
    window.__m4BrowserErrors = [];
    window.__utilityConsoleErrors = [];
    addEventListener("error", event => window.__m4BrowserErrors.push(String(event.message || event.error || "page error")));
    addEventListener("unhandledrejection", event => window.__m4BrowserErrors.push(String(event.reason || "unhandled rejection")));
    const original = console.error.bind(console);
    console.error = (...args) => { window.__utilityConsoleErrors.push(args.map(String).join(" ")); original(...args); };
  })();` });
  const authOrigin = new URL(hostUrl).origin;
  const authResponse = await fetch(`${authOrigin}/__m4_auth`, {
    method: "POST",
    headers: { Authorization: `Bearer ${host.token}`, Origin: authOrigin },
  });
  assert.equal(authResponse.status, 200, "POST /__m4_auth must mint a session cookie");
  const cookieMatch = /^__m4_session=([^;]+)/.exec(authResponse.headers.get("set-cookie") ?? "");
  assert.ok(cookieMatch, "POST /__m4_auth must return __m4_session cookie");
  await uiCdp.send("Network.enable");
  await uiCdp.send("Network.setCookie", {
    name: "__m4_session",
    value: cookieMatch[1],
    url: hostUrl,
    httpOnly: true,
    sameSite: "Strict",
  });
  await uiCdp.send("Page.navigate", { url: hostUrl });

  const evaluate = async (expression) => {
    const result = await uiCdp.send("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true, userGesture: true });
    if (result.exceptionDetails) throw new Error(result.exceptionDetails.text || "page evaluation failed");
    return result.result?.value;
  };
  const click = async (selector) => {
    const point = await evaluate(`(() => { const node = document.querySelector(${JSON.stringify(selector)}); if (!node || node.disabled) return null; node.scrollIntoView({block:"nearest",inline:"center"}); const rect = node.getBoundingClientRect(); return rect.width && rect.height ? {x:rect.left+rect.width/2,y:rect.top+rect.height/2} : null; })()`);
    verify(point !== null, `visible enabled utility control was found: ${selector}`);
    await mouseClick(point);
  };
  const clickText = async (label) => {
    const point = await evaluate(`(() => { const node = [...document.querySelectorAll("#utility-drawer button")].find(item => item.textContent.trim() === ${JSON.stringify(label)}); if (!node || node.disabled) return null; node.scrollIntoView({block:"nearest",inline:"center"}); const rect = node.getBoundingClientRect(); return rect.width && rect.height ? {x:rect.left+rect.width/2,y:rect.top+rect.height/2} : null; })()`);
    verify(point !== null, `utility button was found: ${label}`);
    await mouseClick(point);
  };
  const mouseClick = async ({ x, y }) => {
    await uiCdp.send("Input.dispatchMouseEvent", { type: "mouseMoved", x, y });
    await uiCdp.send("Input.dispatchMouseEvent", { type: "mousePressed", x, y, button: "left", clickCount: 1 });
    await uiCdp.send("Input.dispatchMouseEvent", { type: "mouseReleased", x, y, button: "left", clickCount: 1 });
  };
  const fill = async (selector, value) => {
    await evaluate(`(() => { const node = document.querySelector(${JSON.stringify(selector)}); if (!node) return false; node.value = ${JSON.stringify(value)}; node.dispatchEvent(new Event("input", {bubbles:true})); node.dispatchEvent(new Event("change", {bubbles:true})); return true; })()`)
      .then((result) => verify(result === true, `form control was filled: ${selector}`));
  };
  const waitHello = () => waitFor(() => evaluate(`window.__m4Shim?.inbound?.find(message => message.type === "hello-ack") ?? null`),
    "hello-ack from the Coordinator-backed M4Bridge", 15000);
  const waitUtility = (operation, beforeCount = 0) => waitFor(() => evaluate(`(() => {
    const matches = (window.__m4Shim?.inbound ?? []).filter(message => message.type === "utility-ack" && message.operation === ${JSON.stringify(operation)});
    return matches.length > ${beforeCount} ? matches.at(-1) : null;
  })()`), `successful ${operation} Coordinator response`, 10000);
  const utilityCount = (operation) => evaluate(`(window.__m4Shim?.inbound ?? []).filter(message => message.type === "utility-ack" && message.operation === ${JSON.stringify(operation)}).length`);
  const openEntry = async (entry) => {
    const before = await utilityCount(entry.operation);
    await click(entry.selector);
    const visible = await waitFor(() => evaluate("!document.getElementById('utility-drawer-root').hidden"), `${entry.selector} utility dialog to open`);
    verify(visible === true, `${entry.view} drawer is visible`);
    let ack;
    try { ack = await waitUtility(entry.operation, before); }
    catch (error) {
      const debug = await evaluate(`({ outbound: window.__m4Shim.outbound.slice(-8), inbound: window.__m4Shim.inbound.filter(item => item.type.includes('utility') || item.type === 'error-ack').slice(-8), run: window.__ch.info().threads })`);
      throw new Error(`${error.message}; entry=${entry.selector}; bridge=${JSON.stringify(debug)}`);
    }
    verify(ack.success === true, `${entry.operation} succeeded through M4Bridge: ${ack.reason ?? ack.reasonCode ?? "ok"}; ` +
      `coordinator=${coordinator?.stderr.slice(0, 5000) ?? ""}; linuxHost=${linuxHost?.stderr.slice(-1800) ?? ""}`);
    return ack;
  };
  const inspectDialog = async (entry) => {
    const details = await evaluate(`(() => {
      const root = document.getElementById("utility-drawer-root");
      const dialog = document.getElementById("utility-drawer");
      const labelId = dialog.getAttribute("aria-labelledby");
      const label = labelId ? document.getElementById(labelId) : null;
      return { role: dialog.getAttribute("role"), modal: dialog.getAttribute("aria-modal"), labelled: Boolean(label?.textContent.trim()),
        activeInside: dialog.contains(document.activeElement), width: Math.round(dialog.getBoundingClientRect().width),
        viewport: innerWidth, expanded: document.querySelector(${JSON.stringify(entry.selector)}).getAttribute("aria-expanded") };
    })()`);
    equal(details.role, "dialog", `${entry.view} has role=dialog`);
    equal(details.modal, "true", `${entry.view} sets aria-modal=true`);
    verify(details.labelled, `${entry.view} has a live aria-labelledby target`);
    verify(details.activeInside, `${entry.view} moves keyboard focus into the dialog`);
    equal(details.expanded, "true", `${entry.view} marks its exact invoker expanded`);
    verify(details.width <= details.viewport, `${entry.view} fits the ${details.viewport}px viewport`);
    const focusOrder = await evaluate(`(() => [...document.querySelector('#utility-drawer').querySelectorAll('a[href],button:not(:disabled),input:not(:disabled),select:not(:disabled),textarea:not(:disabled),[tabindex]:not([tabindex="-1"])')]
      .filter(node => !node.hidden && node.getAttribute('aria-hidden') !== 'true' && node.getClientRects().length > 0).map(node => node.id))()`);
    verify(focusOrder.length > 1, `${entry.view} dialog has a keyboard path through its available controls`);
    await pressTab(true);
    equal(await evaluate("document.activeElement.id"), focusOrder.at(-1), `${entry.view} Shift+Tab wraps within its modal dialog`);
    await pressTab(false);
    equal(await evaluate("document.activeElement.id"), focusOrder[0], `${entry.view} Tab wraps within its modal dialog`);
  };
  const inspectContrast = async (label) => {
    const result = await evaluate(`(() => {
      const dialog = document.getElementById("utility-drawer");
      const parse = value => { const match = value.match(/[\\d.]+/g) || []; return match.slice(0, 3).map(Number); };
      const luminance = value => { const channels = parse(value).map(v => { v /= 255; return v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; }); return .2126 * channels[0] + .7152 * channels[1] + .0722 * channels[2]; };
      const background = node => { for (let current = node; current && current !== document.documentElement; current = current.parentElement) {
        const color = getComputedStyle(current).backgroundColor; if (!color.includes("rgba(0, 0, 0, 0)")) return color;
      } return getComputedStyle(document.documentElement).backgroundColor; };
      const ratio = (a,b) => { const values = [luminance(a),luminance(b)].sort((x,y)=>y-x); return (values[0]+.05)/(values[1]+.05); };
      const nodes = [...dialog.querySelectorAll("h2,h3,p,label,button,input,textarea,select,td,th,strong")].filter(node => getComputedStyle(node).visibility !== "hidden");
      const samples = nodes.map(node => ({ text: (node.innerText || node.value || node.getAttribute("aria-label") || node.placeholder || "control").trim(),
        color: getComputedStyle(node).color, bg: background(node), contrast: ratio(getComputedStyle(node).color, background(node)) }));
      return { count: samples.length, worst: Math.min(...samples.map(item=>item.contrast)), invalid: samples.filter(item => !Number.isFinite(item.contrast) || item.contrast < 4.5).slice(0,4) };
    })()`);
    verify(result.count > 0, `${label} exposes visible readable dialog content`);
    verify(result.worst >= 4.5, `${label} minimum text contrast is WCAG AA (${result.worst.toFixed(2)}:1; ${JSON.stringify(result.invalid)})`);
  };
  const escapeClose = async (entry) => {
    await uiCdp.send("Input.dispatchKeyEvent", { type: "keyDown", key: "Escape", code: "Escape", windowsVirtualKeyCode: 27 });
    await uiCdp.send("Input.dispatchKeyEvent", { type: "keyUp", key: "Escape", code: "Escape", windowsVirtualKeyCode: 27 });
    await waitFor(() => evaluate("document.getElementById('utility-drawer-root').hidden"), "Escape to close utility drawer");
    const focusReturned = await evaluate(`document.activeElement === document.querySelector(${JSON.stringify(entry.selector)})`);
    verify(focusReturned, `${entry.view} Escape restores focus to the exact toolbar control that opened it`);
    const expanded = await evaluate(`document.querySelector(${JSON.stringify(entry.selector)}).getAttribute("aria-expanded")`);
    equal(expanded, "false", `${entry.view} clears aria-expanded after Escape`);
  };
  const pressTab = async (shift) => {
    const modifiers = shift ? 8 : 0;
    await uiCdp.send("Input.dispatchKeyEvent", { type: "keyDown", key: "Tab", code: "Tab", windowsVirtualKeyCode: 9, modifiers });
    await uiCdp.send("Input.dispatchKeyEvent", { type: "keyUp", key: "Tab", code: "Tab", windowsVirtualKeyCode: 9, modifiers });
  };

  const hello = await waitHello();
  equal(hello.echoMode, "coordinator", "hello-ack is echoed by the real Coordinator");
  await waitFor(() => evaluate("window.__ch?.info().liveMode === true"), "live T3 UI boot");
  verify(await evaluate("new URL(location.href).search === ''"), "test drives the live static UI without demo mode");
  verify(await evaluate("window.__m4Shim.outbound.some(message => message.type === 'hello')"), "LinuxHost WebView shim receives the live page handshake");
  equal(await evaluate("innerWidth === 420 && innerHeight === 640"), true, "suite exercises the 420×640 narrow viewport");

  const uniqueViews = new Set(toolbarEntries.map((entry) => entry.view));
  equal(toolbarEntries.length, 9, "all nine WPF toolbar entries are present");
  equal(uniqueViews.size, 8, "the nine toolbar entries map to eight shared drawers (Project and Application models share one editor)");

  for (const theme of ["light", "dark"]) {
    await evaluate(`window.__ch.applyTheme(${JSON.stringify(theme)})`);
    await waitFor(() => evaluate(`document.documentElement.dataset.theme === ${JSON.stringify(theme)}`), `${theme} theme`);
    for (const entry of toolbarEntries) {
      await openEntry(entry);
      await inspectDialog(entry);
      await inspectContrast(`${theme} ${entry.view}`);
      await escapeClose(entry);
    }
  }

  await uiCdp.send("Emulation.setEmulatedMedia", { features: [{ name: "forced-colors", value: "active" }] });
  verify(await evaluate("matchMedia('(forced-colors: active)').matches"), "Chromium forced-colors emulation is active");
  for (const entry of toolbarEntries) {
    await openEntry(entry);
    await inspectDialog(entry);
    await inspectContrast(`forced-colors ${entry.view}`);
    await escapeClose(entry);
  }
  await uiCdp.send("Emulation.setEmulatedMedia", { features: [{ name: "forced-colors", value: "none" }] });

  // Planning update proves a typed write reaches the selected run.
  const planning = await openEntry(toolbarEntries[0]);
  const planningRun = planning.reply.run.id;
  await fill('#utility-content textarea[aria-label="Direct planning instructions"]', "Keep the utility drawer contract visible.");
  const planningUpdates = await utilityCount("utility.planning.update");
  await clickText("Save instructions");
  const planningUpdate = await waitUtility("utility.planning.update", planningUpdates);
  verify(planningUpdate.success, "utility.planning.update is accepted by M4Bridge");
  equal(planningUpdate.reply.run.id, planningRun, "planning update remains bound to its selected run");
  equal(planningUpdate.reply.run.policy.instructions, "Keep the utility drawer contract visible.", "direct planning instructions persist in the real Coordinator");
  await click("#utility-close");
  verify(await evaluate("document.activeElement === document.querySelector('button[data-utility=planning]')"), "Close button returns focus to Planning trigger");

  // Sessions list and timeline snapshot are separate typed reads.
  const sessions = await openEntry(toolbarEntries[2]);
  verify((sessions.reply.sessions.sessions ?? []).some((item) => item.runId === runId), "sessions drawer lists the live selected run");
  const sessionGets = await utilityCount("utility.sessions.get");
  await click(`#session-open-${runId}`);
  const session = await waitUtility("utility.sessions.get", sessionGets);
  equal(session.reply.session.runId, runId, "session timeline opens the run selected from its list");
  verify((session.reply.session.events ?? []).some((event) => event.kind === "Goal"), "timeline contains real Coordinator run events");
  await click("#utility-close");

  // Changes and readiness render real project/run reports.
  const changes = await openEntry(toolbarEntries[3]);
  verify(changes.reply.changes.entries.some((item) => item.staging === "untracked"), "Changes lists the real untracked project file");
  verify(changes.reply.changes.entries.some((item) => item.staging === "unstaged"), "Changes lists the modified tracked project file");
  await click("#utility-close");
  const readiness = await openEntry(toolbarEntries[4]);
  verify(Boolean(readiness.reply.readiness), "Doctor returned a Coordinator readiness report");
  const handoffs = await utilityCount("utility.readiness.handoffPreview");
  await click("#readiness-handoff-preview");
  const handoff = await waitUtility("utility.readiness.handoffPreview", handoffs);
  verify(handoff.reply.message.startsWith("Handoff preview for run "), "handoff preview returns the Coordinator's native run summary");
  equal(await evaluate("document.getElementById('readiness-handoff').textContent.trim()"), handoff.reply.message,
    "Readiness drawer renders the handoff preview without inventing fields the Coordinator does not return");
  await click("#utility-close");

  // Both model profile scopes read and save typed profiles; switch-model applies a run-bound route.
  const projectModels = await openEntry(toolbarEntries[5]);
  verify((projectModels.reply.models ?? []).length > 0, "project model editor loads available Coordinator routes");
  const projectSaves = await utilityCount("utility.models.save");
  await click("#model-profile-save");
  const projectSave = await waitUtility("utility.models.save", projectSaves);
  verify(Boolean(projectSave.reply.profile?.planner), "project model profile saved through typed ProjectProfileUpdate");
  await click("#utility-close");
  const appModels = await openEntry(toolbarEntries[6]);
  verify((appModels.reply.models ?? []).length > 0, "application model editor loads available Coordinator routes");
  const appSaves = await utilityCount("utility.models.save");
  await click("#model-profile-save");
  const appSave = await waitUtility("utility.models.save", appSaves);
  verify(appSave.reply.message.includes("Application model profile saved"), "application profile uses its application-scoped Coordinator save");
  await click("#utility-close");

  const switched = await openEntry(toolbarEntries[7]);
  verify(Boolean(switched.reply.session?.runId), "switch-model loads an active session snapshot and route catalog");
  const switches = await utilityCount("utility.switchModel.apply");
  await click("#switch-model-apply");
  const switchReply = await waitUtility("utility.switchModel.apply", switches);
  verify(switchReply.reply.message.includes("queued"), "typed switch-model operation queues a route for the selected run");
  await click("#utility-close");

  // Browser assistance has a loopback CDP target so all seven ownership controls can complete.
  const assist = await openEntry(toolbarEntries[8]);
  verify(Array.isArray(assist.reply.assistance), "browser assistance status returns Coordinator session state");
  await fill("#assistance-url", assistanceUrl);
  const assistanceActions = await utilityCount("utility.assistance.action");
  await click("#assistance-start");
  const started = await waitUtility("utility.assistance.action", assistanceActions);
  verify(started.reply.message.includes("Browser assistance started"), "typed browser-assistance start attaches to the local Chromium CDP target");
  verify(started.reply.assistance.some((item) => item.runId === runId && !item.closedAt && item.knownReferences.length > 0), "started assistance records an active run-scoped interaction and accessibility targets");
  await waitFor(() => evaluate("Number(document.querySelector('#assistance-form').dataset.pollCount) >= 2"), "one-second browser assistance polling", 4000);
  for (const action of ["observe", "capture", "takeover", "release", "reconnect", "stop"]) {
    const before = await utilityCount("utility.assistance.action");
    await click(`#assistance-${action}`);
    const result = await waitUtility("utility.assistance.action", before);
    verify(result.success, `typed browser assistance ${action} operation reaches the Coordinator`);
    verify(Array.isArray(result.reply.assistance), `browser assistance ${action} returns updated session state`);
  }
  await click("#utility-close");

  // The bridge rejects a command-string-shaped argument before Coordinator dispatch.
  const badId = randomUUID();
  const badAck = await evaluate(`new Promise(resolve => {
    const webview = window.chrome.webview;
    const handler = event => { if (event.data?.type === "utility-ack" && event.data?.requestId === ${JSON.stringify(badId)}) { webview.removeEventListener("message", handler); resolve(event.data); } };
    webview.addEventListener("message", handler);
    webview.postMessage({ type: "utility.changes.get", requestId: ${JSON.stringify(badId)}, bridgeSession: window.__m4Shim.inbound.find(item => item.type === "hello-ack").bridgeSession,
      arguments: { command: "/help" } });
  })`);
  equal(badAck.success, false, "utility command-shaped argument is rejected");
  equal(badAck.reasonCode, "unexpected_argument", "raw command payload is refused with a specific validation code");

  const diagnostics = await evaluate(`({ page: window.__errs ?? [], browser: window.__m4BrowserErrors ?? [], console: window.__utilityConsoleErrors ?? [] })`);
  deepEqual(diagnostics.page, [], "no captured page errors");
  deepEqual(diagnostics.browser, [], "no uncaught exceptions or unhandled rejections");
  deepEqual(diagnostics.console, [], "no console errors from any drawer");
  t.diagnostic(`Coordinator /status ready; pipe=${pipeName}; 9 toolbar entries cover 8 drawers; 420×640; light, dark and forced-colors checks passed.`);
  t.diagnostic(`Browser assistance completed start, observe, capture, takeover, release, reconnect and stop through utility.* operations.`);
  t.diagnostic(`utility-drawers assertions: ${assertionCount}`);
});

function dotnetBuildOptions(tempRoot) {
  const suppliedBuildRoot = process.env.FH_BUILD_ROOT?.trim();
  const buildRoot = suppliedBuildRoot
    ? path.resolve(repo, suppliedBuildRoot)
    : path.join(tempRoot, "build");
  return [
    ...(suppliedBuildRoot ? ["--no-build"] : []),
    `-p:FH_BUILD_ROOT=${buildRoot}`,
  ];
}

function verify(condition, message) { assertionCount++; assert.ok(condition, message); }
function equal(actual, expected, message) { assertionCount++; assert.equal(actual, expected, message); }
function deepEqual(actual, expected, message) { assertionCount++; assert.deepEqual(actual, expected, message); }

function createGitProject(directory, peopleCsv = null) {
  const run = (args) => {
    const result = spawnSync("git", args, { cwd: directory, encoding: "utf8", env: { ...process.env, GIT_CONFIG_NOSYSTEM: "1" } });
    if (result.status !== 0) throw new Error(`git ${args.join(" ")} failed: ${result.stderr}`);
    return result.stdout.trim();
  };
  run(["init", "--initial-branch=main"]);
  run(["config", "user.name", "Utility Drawer Tests"]);
  run(["config", "user.email", "utility-tests@example.invalid"]);
  const initial = path.join(directory, "README.md");
  writeFileSync(initial, "base commit\n");
  const tracked = ["README.md"];
  if (peopleCsv !== null) {
    writeFileSync(path.join(directory, "people.csv"), peopleCsv);
    tracked.push("people.csv");
  }
  run(["add", ...tracked]);
  run(["commit", "-m", "base"]);
  return run(["rev-parse", "HEAD"]);
}

async function pipePaths(directories) {
  return (await Promise.all(directories.flatMap((directory) => readdir(directory)
    .then((names) => names.filter((name) => name.startsWith("CoreFxPipe_")).map((name) => path.join(directory, name)))
    .catch(() => [])))).flat();
}

async function sendCoordinatorCommand(socketPath, command) {
  return new Promise((resolve, reject) => {
    const client = createConnection(socketPath);
    let received = "";
    const timer = setTimeout(() => { client.destroy(); reject(new Error("Coordinator command timed out")); }, 30000);
    client.once("connect", () => client.write(`${JSON.stringify(command)}\n`));
    client.on("data", (chunk) => {
      received += chunk.toString("utf8");
      const newline = received.indexOf("\n");
      if (newline < 0) return;
      clearTimeout(timer);
      client.end();
      try { resolve(JSON.parse(received.slice(0, newline))); } catch (error) { reject(error); }
    });
    client.once("error", (error) => { clearTimeout(timer); reject(error); });
  });
}

async function queryStatus(socketPath) { return sendCoordinatorCommand(socketPath, { Id: randomUUID(), Text: "/status" }); }

function startChild(command, args, label, extraEnv = {}) {
  const child = spawn(command, args, {
    cwd: repo,
    detached: true,
    windowsHide: true,
    stdio: ["ignore", "pipe", "pipe"],
    env: { ...process.env, ...extraEnv, DOTNET_CLI_TELEMETRY_OPTOUT: "1", DOTNET_NOLOGO: "1" },
  });
  const record = { child, label, command, args, pid: child.pid, stdout: "", stderr: "" };
  child.stdout.setEncoding("utf8"); child.stderr.setEncoding("utf8");
  child.stdout.on("data", (chunk) => { record.stdout += chunk; });
  child.stderr.on("data", (chunk) => { record.stderr += chunk; });
  child.once("error", (error) => { record.spawnError = error; });
  return record;
}

function hasExited(record) { return !record || Boolean(record.spawnError) || record.child.exitCode !== null || record.child.signalCode !== null; }
function childFailure(record, message) {
  return new Error(`${message}; ${record.label} pid=${record.pid} exit=${record.child.exitCode ?? record.child.signalCode ?? "unknown"}; ${record.stderr.slice(-3000)}${record.spawnError ? `; ${record.spawnError.message}` : ""}`);
}

async function stopChild(record) {
  if (!record) return;
  signalOwnedGroup(record, "SIGTERM");
  await waitForChildExit(record, 4000);
  await waitForProcessGroupExit(record, 4000);
  if (processGroupAlive(record)) {
    signalOwnedGroup(record, "SIGKILL");
    await waitForChildExit(record, 3000);
    await waitForProcessGroupExit(record, 3000);
  }
  if (processGroupAlive(record)) throw childFailure(record, `unable to stop ${record.label} process group`);
}

async function waitForChildExit(record, timeoutMs) {
  if (hasExited(record)) return;
  await Promise.race([once(record.child, "exit"), new Promise((resolve) => setTimeout(resolve, timeoutMs))]);
}

function signalOwnedGroup(record, signal) {
  if (!record?.pid) return;
  try { process.kill(-record.pid, signal); }
  catch (error) { if (error.code !== "ESRCH" && !hasExited(record)) record.child.kill(signal); }
}

function processGroupAlive(record) {
  if (!record?.pid) return false;
  try { process.kill(-record.pid, 0); return true; } catch (error) { return error.code !== "ESRCH"; }
}

async function waitForProcessGroupExit(record, timeoutMs) {
  const deadline = Date.now() + timeoutMs;
  while (processGroupAlive(record) && Date.now() < deadline) await new Promise((resolve) => setTimeout(resolve, 50));
}

async function exists(filePath) { try { await stat(filePath); return true; } catch { return false; } }
