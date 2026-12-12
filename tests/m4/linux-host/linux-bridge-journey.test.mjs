import assert from "node:assert/strict";
import { createHash, randomUUID } from "node:crypto";
import { createConnection } from "node:net";
import { once } from "node:events";
import { lstat, mkdtemp, readFile, readdir, rm, stat, unlink } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { spawn } from "node:child_process";
import { fileURLToPath } from "node:url";
import test from "node:test";
import {
  cleanupBrowser,
  connectBrowser,
  startBrowser,
  unusedPort,
  waitFor,
} from "../../../integrations/t3/desktop-ui/tests/harness/cdp-harness.mjs";

const repo = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../../..");
const uiDirectory = path.join(repo, "integrations/t3/desktop-ui");
const coordinatorProject = path.join(repo, "src/Coordinator/Coordinator.csproj");
const linuxHostProject = path.join(repo, "src/LinuxHost/LinuxHost.csproj");
const dotnet = process.env.DOTNET || "dotnet";
const browserPath = process.env.C1_BROWSER_PATH;
const noSandbox = process.env.C1_BROWSER_NO_SANDBOX === "1";
const negativeControl = process.env.LX01_NEGATIVE_CONTROL === "dead-pipe";

test("default Coordinator serve advertises unavailable and refuses turns without a harness", async (t) => {
  const tempRoot = await mkdtemp(path.join(os.tmpdir(), "m4-linux-unavailable-"));
  const buildOptions = dotnetBuildOptions(tempRoot);
  const stateDirectory = path.join(tempRoot, "coordinator-state");
  await mkdir(stateDirectory);
  const pipeName = `fh-${createHash("sha256").update(path.resolve(stateDirectory)).digest("hex").slice(0, 16)}`;
  const pipePath = path.join(tempRoot, `CoreFxPipe_${pipeName}`);
  const coordinator = startChild(dotnet, [
    "run", "--project", coordinatorProject, "--configuration", "Debug", "--no-launch-profile",
    ...buildOptions, "--",
    "serve", stateDirectory, pipeName,
  ], "Coordinator default serve", { TMPDIR: tempRoot });
  t.after(async () => {
    await stopChild(coordinator);
    if (await exists(pipePath)) {
      const socketInfo = await lstat(pipePath);
      assert.equal(socketInfo.isSocket(), true, `refusing to remove non-socket Coordinator path: ${pipePath}`);
      await unlink(pipePath);
    }
    await rm(tempRoot, { recursive: true, force: true, maxRetries: 4, retryDelay: 200 });
    assert.equal(await exists(tempRoot), false, `temporary test directory was not removed: ${tempRoot}`);
  });

  await waitFor(async () => {
    if (hasExited(coordinator)) throw childFailure(coordinator, "default Coordinator exited before /status was ready");
    try { return await queryStatus(pipePath); }
    catch { return null; }
  }, "default Coordinator /status", 20000);
  const listed = await queryCommand(pipePath, { Id: randomUUID(), Text: "", M4: { Operation: "thread.list" } });
  const route = listed.M4?.Route ?? listed.M4?.route;
  const routeKind = route?.HarnessKind ?? route?.harnessKind;
  const routeName = route?.DisplayName ?? route?.displayName;
  assert.equal(routeKind, "unavailable", `default route kind was ${routeKind}`);
  assert.equal(routeName, "Unavailable", `default route name was ${routeName}`);
  const created = await queryCommand(pipePath, { Id: randomUUID(), Text: "", M4: { Operation: "thread.create" } });
  const createResult = created.M4 ?? created.m4;
  const snapshot = createResult?.Snapshot ?? createResult?.snapshot;
  const key = snapshot?.ThreadKey ?? snapshot?.threadKey;
  assert.ok(key, `default thread creation did not return a key: ${JSON.stringify(created)}`);
  const turn = await queryCommand(pipePath, { Id: randomUUID(), Text: "", M4: {
    Operation: "turn.send", ThreadKey: key, Prompt: "Must not be answered by a stub.",
  } });
  const response = turn.M4 ?? turn.m4;
  assert.equal(response?.Status ?? response?.status, "unavailable");
  assert.equal(response?.ReasonCode ?? response?.reasonCode, "no_harness_available");
  const readBack = await queryCommand(pipePath, { Id: randomUUID(), Text: "", M4: { Operation: "thread.get", ThreadKey: key } });
  const after = readBack.M4?.Snapshot ?? readBack.M4?.snapshot;
  const events = after?.Events ?? after?.events ?? [];
  assert.equal(events.some((event) => (event.EventKind ?? event.eventKind) === "turn_submitted"), false,
    "unavailable route must not accept a turn or create a synthetic answer");
  t.diagnostic(`default serve transcript: route=${JSON.stringify(route)} turn.send=${JSON.stringify(response)}`);
});

test("headless Linux bridge completes the live M4 review journey", async (t) => {
  assert.ok(browserPath, "C1_BROWSER_PATH must name the installed Chromium executable");
  const tempRoot = await mkdtemp(path.join(os.tmpdir(), "m4-linux-host-"));
  const buildOptions = dotnetBuildOptions(tempRoot);
  const stateDirectory = path.join(tempRoot, "coordinator-state");
  const profileRoot = path.join(tempRoot, "browser-profiles");
  const profileDirectory = path.join(profileRoot, "journey");
  const pipeDirectories = [...new Set([tempRoot, os.tmpdir(), "/tmp"])];
  await Promise.all([mkdir(stateDirectory), mkdir(profileRoot)]);
  const pipeName = `fh-${createHash("sha256").update(path.resolve(stateDirectory)).digest("hex").slice(0, 16)}`;
  const pipePath = path.join(tempRoot, `CoreFxPipe_${pipeName}`);
  const deadPipeName = `${pipeName}-dead-control`;
  const hostPipeName = negativeControl ? deadPipeName : pipeName;
  const oldPipePaths = new Set((await Promise.all(pipeDirectories.flatMap((directory) =>
    readdir(directory).then((names) => names.filter((name) => name.startsWith("CoreFxPipe_")).map((name) => path.join(directory, name)))))).flat());
  const coordinator = startChild(dotnet, [
    "run", "--project", coordinatorProject, "--configuration", "Debug", "--no-launch-profile",
    ...buildOptions, "--",
    "serve", stateDirectory, pipeName,
    "--enable-local-stub",
  ], "Coordinator", { TMPDIR: tempRoot });
  let linuxHost;
  let browser;
  let cdp;
  let hostUrl = null;
  let pageErrors = [];
  let pageExceptions = [];

  t.after(async () => {
    await cleanupBrowser(browser, cdp, null, profileDirectory, { profileRoot });
    await stopChild(linuxHost);
    await stopChild(coordinator);
    if (hostUrl) await waitFor(async () => {
      try {
        await fetch(hostUrl, { cache: "no-store", signal: AbortSignal.timeout(300) });
        return false;
      } catch { return true; }
    }, "LinuxHost loopback listener shutdown", 3000);
    await waitFor(async () => {
      try { await queryStatus(pipePath); return false; }
      catch (error) { return error.code === "ECONNREFUSED" || error.code === "ENOENT"; }
    }, "Coordinator Unix socket listener shutdown", 5000);
    if (await exists(pipePath)) {
      const socketInfo = await lstat(pipePath);
      assert.equal(socketInfo.isSocket(), true, `refusing to remove non-socket Coordinator path: ${pipePath}`);
      await unlink(pipePath);
    }
    assert.equal(await exists(pipePath), false, `Coordinator Unix socket remained at ${pipePath}`);
    assert.equal(await exists(path.join(tempRoot, `CoreFxPipe_${deadPipeName}`)), false, "dead-pipe control left a socket behind");
    const newPipePaths = (await Promise.all(pipeDirectories.flatMap((directory) =>
      readdir(directory).then((names) => names.filter((name) => name.startsWith("CoreFxPipe_")).map((name) => path.join(directory, name)))))).flat()
      .filter((name) => !oldPipePaths.has(name));
    assert.deepEqual(newPipePaths, [], `new CoreFxPipe sockets remained: ${newPipePaths.join(", ")}`);
    await rm(tempRoot, { recursive: true, force: true, maxRetries: 4, retryDelay: 200 });
    assert.equal(await exists(tempRoot), false, `temporary test directory was not removed: ${tempRoot}`);
    assert.equal(await exists(pipePath), false, `Coordinator Unix socket remained at ${pipePath}`);
  });

  const status = await waitFor(async () => {
    if (hasExited(coordinator)) throw childFailure(coordinator, "Coordinator exited before /status was ready");
    try { return await queryStatus(pipePath); }
    catch { return null; }
  }, "real Coordinator /status over its Unix socket", 20000);
  assert.equal(typeof status.Message, "string", "Coordinator /status did not return a message");

  linuxHost = startChild(dotnet, [
    "run", "--project", linuxHostProject, "--configuration", "Debug", "--no-launch-profile",
    ...buildOptions, "--",
    "--pipe", hostPipeName, "--ui-dir", uiDirectory,
  ], "LinuxHost", { TMPDIR: tempRoot });
  const ready = await waitFor(() => {
    if (hasExited(linuxHost)) throw childFailure(linuxHost, "LinuxHost exited before READY");
    const match = linuxHost.stdout.match(/(?:^|\n)READY url=(http:\/\/127\.0\.0\.1:\d+\/\S*) token=([0-9a-f]{64})(?:\r?\n|$)/);
    return match ? { url: match[1], token: match[2] } : null;
  }, "LinuxHost READY line", 20000);
  hostUrl = ready.url;
  assert.match(ready.url, /^http:\/\/127\.0\.0\.1:\d+\/$/, "test must use the live page without ?demo=1");
  assert.ok(Buffer.byteLength(pipePath) <= 107, `Linux pipe path exceeds sun_path limit: ${Buffer.byteLength(pipePath)} bytes`);
  assert.equal(await exists(pipePath), true, "real Coordinator did not bind the expected Unix socket");

  const servedIndex = await fetch(ready.url).then((response) => response.text());
  const diskIndex = await readFile(path.join(uiDirectory, "index.html"), "utf8");
  assert.equal(diskIndex.includes("/__m4_shim.js"), false, "shim must not be written into the UI bundle");
  assert.equal((servedIndex.match(/<script src=\"\/__m4_shim\.js\"><\/script>/g) ?? []).length, 1);
  assert.ok(servedIndex.indexOf("/__m4_shim.js") < servedIndex.indexOf("js/main.js"),
    "shim must load before the unmodified main.js module");
  for (const relative of ["js/main.js", "js/local-gateway/client.js"]) {
    const served = await fetch(new URL(relative, ready.url)).then((response) => response.text());
    const disk = await readFile(path.join(uiDirectory, relative), "utf8");
    assert.equal(served, disk, `${relative} must be served byte-for-byte unchanged`);
  }

  const debugPort = await unusedPort();
  await mkdir(profileDirectory, { recursive: true });
  browser = startBrowser(browserPath, debugPort, profileDirectory, "about:blank",
    [...(noSandbox ? ["--no-sandbox"] : []), "--disable-dev-shm-usage"]);
  cdp = await connectBrowser(browser, debugPort, { timeoutMs: 20000, requestTimeoutMs: 15000 });
  await cdp.send("Log.enable");
  cdp.socket.addEventListener("message", (event) => {
    let message;
    try { message = JSON.parse(String(event.data)); } catch { return; }
    if (message.method === "Runtime.consoleAPICalled" && message.params?.type === "error") {
      const detail = (message.params.args ?? []).map((arg) => arg.value ?? arg.description ?? "").join(" ");
      pageErrors.push(detail || "console.error");
    }
    if (message.method === "Runtime.exceptionThrown") {
      pageExceptions.push(message.params?.exceptionDetails?.text ?? "uncaught page exception");
    }
    if (message.method === "Log.entryAdded" && message.params?.entry?.level === "error") {
      pageErrors.push(message.params.entry.text ?? "browser log error");
    }
  });
  await cdp.send("Page.addScriptToEvaluateOnNewDocument", {
    source: `(() => {
      window.__m4BrowserErrors = [];
      addEventListener("error", event => window.__m4BrowserErrors.push(String(event.message || event.error || "page error")));
      addEventListener("unhandledrejection", event => window.__m4BrowserErrors.push(String(event.reason || "unhandled rejection")));
    })();`,
  });
  const authOrigin = new URL(ready.url).origin;
  const authResponse = await fetch(`${authOrigin}/__m4_auth`, {
    method: "POST",
    headers: { Authorization: `Bearer ${ready.token}`, Origin: authOrigin },
  });
  assert.equal(authResponse.status, 200, "POST /__m4_auth must mint a session cookie");
  const cookieMatch = /^__m4_session=([^;]+)/.exec(authResponse.headers.get("set-cookie") ?? "");
  assert.ok(cookieMatch, "POST /__m4_auth must return __m4_session cookie");
  await cdp.send("Network.enable");
  await cdp.send("Network.setCookie", {
    name: "__m4_session",
    value: cookieMatch[1],
    url: ready.url,
    httpOnly: true,
    sameSite: "Strict",
  });
  await cdp.send("Page.navigate", { url: ready.url });

  const evaluate = async (expression) => {
    const result = await cdp.send("Runtime.evaluate", {
      expression,
      awaitPromise: true,
      returnByValue: true,
      userGesture: true,
    });
    if (result.exceptionDetails) throw new Error(result.exceptionDetails.text || "page evaluation failed");
    return result.result?.value;
  };
  const click = async (selector) => {
    const clicked = await evaluate(`(() => {
      const element = document.querySelector(${JSON.stringify(selector)});
      if (!element?.getClientRects().length || element.disabled) return false;
      element.click();
      return true;
    })()`);
    assert.equal(clicked, true, `visible clickable element not found: ${selector}`);
  };
  const submitPrompt = async (prompt) => {
    await click("#composer-input");
    await cdp.send("Input.insertText", { text: prompt });
    await click("#send-btn");
  };
  const waitForHello = () => waitFor(
    () => evaluate(`window.__m4Shim?.inbound?.find(message => message.type === "hello-ack") ?? null`),
    "hello-ack from the Coordinator-backed bridge", 15000);
  const captureStreaming = async (prompt) => evaluate(`(() => {
    window.__m4JourneyStream = [];
    const capture = () => {
      const text = [...document.querySelectorAll("#transcript .msg.assistant")].map(node => node.innerText).join("\\n");
      if (text) window.__m4JourneyStream.push({ text, time: performance.now() });
    };
    new MutationObserver(capture).observe(document.getElementById("transcript"), { childList: true, subtree: true, characterData: true });
    capture();
    return true;
  })()`);
  const threadInfo = (key = null) => evaluate(`(() => {
    const all = window.__ch.info().threads;
    return ${key ? `all.find(thread => thread.key === ${JSON.stringify(key)})` : "all[0]"} ?? null;
  })()`);
  const localThreadState = (key) => evaluate(`(() => {
    const thread = window.__ch.store.threadsById.get(${JSON.stringify(key)});
    return thread ? { lifecycle: thread.lifecycle, reason: thread.reason, latestRootCompletionId: thread.latestRootCompletionId,
      reviewedCompletionId: thread.reviewedCompletionId, activeSettlementId: thread.activeSettlementId } : null;
  })()`);
  const rowFor = (id, section) => evaluate(
    `Boolean(document.querySelector(${JSON.stringify(`#rows-${section} .row[data-key="${id}"]`)}))`);

  const hello = await waitForHello();
  assert.equal(hello.echoMode, "coordinator",
    `hello-ack must be echoed by the real Coordinator (observed ${hello.echoMode ?? "no echoMode"})`);
  await waitFor(() => evaluate(`window.__ch?.info().liveMode === true`), "live UI boot after initial Coordinator reads");
  assert.equal(await evaluate(`new URL(location.href).search`), "", "browser must not navigate with ?demo=1");
  const stubRoute = await waitFor(() => evaluate(`window.__ch?.store?.route?.harnessKind === "local_stub"
    ? { kind: window.__ch.store.route.harnessKind, name: window.__ch.store.route.displayName }
    : null`), "explicit local-stub route metadata");
  assert.deepEqual(stubRoute, { kind: "local_stub", name: "Local stub (test only)" });
  await waitFor(() => evaluate(`window.__m4Shim.inbound.some(message => message.type === "m4-ack" && message.operation === "thread.list")`),
    "initial thread.list response before UI interaction");

  // Thread A proves persistence of the settled projection across a full reload.
  await click("#new-thread");
  try {
    await waitFor(() => evaluate(`window.__ch?.info().threads?.length === 1`), "first remote thread creation");
  } catch (error) {
    const info = await evaluate("window.__ch?.info() ?? null").catch(() => null);
    const outbound = await evaluate("window.__m4Shim?.outbound ?? []").catch(() => []);
    throw new Error(`${error.message}; page=${JSON.stringify(info)}; bridgeMessages=${JSON.stringify(outbound)}; ` +
      `hostStderr=${linuxHost.stderr.slice(-3000)}; coordinatorStderr=${coordinator.stderr.slice(-3000)}`);
  }
  const first = await threadInfo();
  assert.ok(first?.key, "Coordinator-created thread was not projected into the UI");
  const firstKey = first.key;
  const firstPrompt = "Summarize the local bridge response.";
  await captureStreaming(firstPrompt);
  await submitPrompt(firstPrompt);
  await waitFor(() => evaluate(`window.__m4Shim.outbound.some(message => message.operation === "turn.send")`),
    "turn.send request from the visible composer");
  await waitFor(() => evaluate(`window.__ch.info().threads.find(thread => thread.key === ${JSON.stringify(firstKey)})?.lifecycle === "working"`),
    "thread to enter Working");
  await waitFor(() => evaluate(`window.__m4Shim.inbound.some(message => message.type === "m4-event" && message.operation === "turn.poll" &&
    message.page?.events?.some(event => event.eventKind === "turn_delta"))`), "streamed turn.poll delta", 15000);
  await waitFor(() => evaluate(`window.__ch.info().threads.find(thread => thread.key === ${JSON.stringify(firstKey)})?.lifecycle === "attention"`),
    "first thread to reach Needs attention", 15000);

  const firstPollStats = await evaluate(`(() => {
    const polls = window.__m4Shim.inbound.filter(message => message.type === "m4-event" && message.operation === "turn.poll");
    return {
      requests: window.__m4Shim.outbound.filter(message => message.operation === "turn.poll").length,
      deltas: polls.flatMap(message => message.page?.events ?? []).filter(event => event.eventKind === "turn_delta").length,
      streamingPage: polls.some(message => message.page?.done === false && message.page?.events?.some(event => event.eventKind === "turn_delta")),
      visiblePartial: (window.__m4JourneyStream ?? []).some(item => item.text.includes("I received your request:") && !item.text.includes("This response is complete")),
    };
  })()`);
  assert.ok(firstPollStats.requests > 0, "UI did not poll turn.poll");
  assert.equal(firstPollStats.deltas, 3, "real Coordinator should stream all three deterministic turn_delta events");
  assert.equal(firstPollStats.streamingPage, true, "at least one turn.poll page must deliver deltas before completion");
  assert.equal(firstPollStats.visiblePartial, true, "UI did not render an intermediate partial response");
  assert.equal(await rowFor(firstKey, "attention"), true, "first thread must appear under Needs attention");
  const firstCompletionId = (await localThreadState(firstKey)).latestRootCompletionId;
  assert.ok(firstCompletionId, "first thread has no root completion ID");

  await click("#settle-btn");
  await waitFor(() => evaluate(`window.__ch.info().threads.find(thread => thread.key === ${JSON.stringify(firstKey)})?.lifecycle === "settled"`),
    "review.settle to move the first thread to Settled");
  assert.equal(await rowFor(firstKey, "settled"), true, "settled first thread must appear in the Settled section");
  const firstSettled = await localThreadState(firstKey);
  assert.equal(firstSettled.reviewedCompletionId, firstCompletionId);

  await cdp.send("Page.reload");
  const reloadedHello = await waitForHello();
  assert.equal(reloadedHello.echoMode, "coordinator");
  await waitFor(() => evaluate(`window.__ch?.info().threads?.some(thread => thread.key === ${JSON.stringify(firstKey)} && thread.lifecycle === "settled")`),
    "settled projection to persist after a full page reload", 15000);
  const afterReload = await localThreadState(firstKey);
  assert.equal(afterReload.latestRootCompletionId, firstCompletionId, "completion ID changed across reload");
  assert.equal(afterReload.reviewedCompletionId, firstCompletionId, "reviewed completion did not persist across reload");
  assert.equal(await evaluate(`document.querySelector(".undo-chip") === null`), true,
    "unmodified UI does not restore the transient Undo chip after reload");

  // Thread B proves the visible Undo action and exact completion-ID preservation.
  await click("#new-thread");
  await waitFor(() => evaluate(`window.__ch?.info().threads?.length === 2`), "second remote thread creation");
  const secondKey = await evaluate(`window.__ch.info().threads.find(thread => thread.key !== ${JSON.stringify(firstKey)})?.key ?? null`);
  assert.ok(secondKey && secondKey !== firstKey, "second thread key was not created");
  const secondPrompt = "Check the review undo path.";
  await submitPrompt(secondPrompt);
  await waitFor(() => evaluate(`window.__m4Shim.outbound.some(message => message.operation === "turn.send")`),
    "second turn.send request");
  await waitFor(() => evaluate(`window.__ch.info().threads.find(thread => thread.key === ${JSON.stringify(secondKey)})?.lifecycle === "attention"`),
    "second thread to reach Needs attention", 15000);
  const secondCompletionId = (await localThreadState(secondKey)).latestRootCompletionId;
  assert.ok(secondCompletionId, "second thread has no root completion ID");
  await click("#settle-btn");
  await waitFor(() => evaluate(`window.__ch.info().threads.find(thread => thread.key === ${JSON.stringify(secondKey)})?.lifecycle === "settled"`),
    "second review.settle");
  await waitFor(() => evaluate(`Boolean(document.querySelector(".undo-chip"))`), "visible Undo control");
  await click(".undo-chip");
  await waitFor(() => evaluate(`window.__m4Shim.outbound.some(message => message.operation === "review.undo")`),
    "review.undo request from the visible Undo control");
  await waitFor(() => evaluate(`window.__ch.info().threads.find(thread => thread.key === ${JSON.stringify(secondKey)})?.lifecycle === "attention"`),
    "undo to return the second thread to Needs attention");
  const secondUndone = await localThreadState(secondKey);
  assert.equal(secondUndone.latestRootCompletionId, secondCompletionId,
    "review.undo must preserve the same root completion ID");
  assert.equal(secondUndone.reviewedCompletionId, null, "review.undo must clear the reviewed marker");
  assert.equal(await rowFor(secondKey, "attention"), true, "undone thread must return to Needs attention");

  const pageDiagnosticErrors = await evaluate("window.__m4BrowserErrors ?? []");
  assert.deepEqual(pageDiagnosticErrors, [], "page recorded console, uncaught, or unhandled errors");
  assert.deepEqual(pageErrors, [], "headless Chromium reported console errors");
  assert.deepEqual(pageExceptions, [], "headless Chromium reported uncaught page exceptions");
  t.diagnostic(`Coordinator /status ready; pipe=${pipeName} (${Buffer.byteLength(pipePath)} bytes); hello echoMode=${hello.echoMode}`);
  t.diagnostic(`Thread A: ${firstPollStats.requests} poll requests, ${firstPollStats.deltas} deltas, partial UI render; settle persisted across reload.`);
  t.diagnostic(`Thread B: review.settle -> visible Undo -> review.undo; completion ${secondCompletionId} preserved; zero browser errors.`);
  t.diagnostic("Plan note: the unmodified UI does not restore the transient Undo chip after reload, so the visible Undo proof uses Thread B.");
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

function mkdir(directory) {
  return import("node:fs/promises").then(({ mkdir: makeDirectory }) => makeDirectory(directory, { recursive: true }));
}

function startChild(command, args, label, extraEnv = {}) {
  const child = spawn(command, args, {
    cwd: repo,
    detached: true,
    windowsHide: true,
    stdio: ["ignore", "pipe", "pipe"],
    env: { ...process.env, ...extraEnv, DOTNET_CLI_TELEMETRY_OPTOUT: "1", DOTNET_NOLOGO: "1" },
  });
  const record = { child, label, command, args, pid: child.pid, startedAt: Date.now(), stdout: "", stderr: "" };
  child.stdout.setEncoding("utf8");
  child.stderr.setEncoding("utf8");
  child.stdout.on("data", (text) => { record.stdout += text; });
  child.stderr.on("data", (text) => { record.stderr += text; });
  child.once("error", (error) => { record.spawnError = error; });
  return record;
}

function hasExited(record) {
  return !record || Boolean(record.spawnError) || record.child.exitCode !== null || record.child.signalCode !== null;
}

function childFailure(record, message) {
  return new Error(`${message}; ${record.label} pid=${record.pid} exit=${record.child.exitCode ?? record.child.signalCode ?? "unknown"}; ` +
    `${record.stderr.slice(-3000)}${record.spawnError ? `; ${record.spawnError.message}` : ""}`);
}

async function queryStatus(socketPath) {
  return queryCommand(socketPath, { Id: randomUUID(), Text: "/status" });
}

async function queryCommand(socketPath, command) {
  return new Promise((resolve, reject) => {
    const client = createConnection(socketPath);
    let received = "";
    const timer = setTimeout(() => {
      client.destroy();
      reject(new Error("Coordinator /status probe timed out"));
    }, 2500);
    client.once("connect", () => {
      client.write(`${JSON.stringify(command)}\n`);
    });
    client.on("data", (chunk) => {
      received += chunk.toString("utf8");
      const newline = received.indexOf("\n");
      if (newline < 0) return;
      clearTimeout(timer);
      client.end();
      try { resolve(JSON.parse(received.slice(0, newline))); }
      catch (error) { reject(error); }
    });
    client.once("error", (error) => { clearTimeout(timer); reject(error); });
  });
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
  if (processGroupAlive(record)) throw childFailure(record, `unable to stop owned ${record.label} process group`);
}

async function waitForChildExit(record, timeoutMs) {
  if (hasExited(record)) return;
  await Promise.race([
    once(record.child, "exit"),
    new Promise((resolve) => setTimeout(resolve, timeoutMs)),
  ]);
}

function signalOwnedGroup(record, signal) {
  if (!record?.pid) return;
  try { process.kill(-record.pid, signal); }
  catch (error) {
    if (error.code === "ESRCH") return;
    if (!hasExited(record)) record.child.kill(signal);
  }
}

function processGroupAlive(record) {
  if (!record?.pid) return false;
  try { process.kill(-record.pid, 0); return true; }
  catch (error) { return error.code !== "ESRCH"; }
}

async function waitForProcessGroupExit(record, timeoutMs) {
  const deadline = Date.now() + timeoutMs;
  while (processGroupAlive(record) && Date.now() < deadline)
    await new Promise((resolve) => setTimeout(resolve, 50));
}

async function exists(filePath) {
  try { await stat(filePath); return true; }
  catch { return false; }
}
