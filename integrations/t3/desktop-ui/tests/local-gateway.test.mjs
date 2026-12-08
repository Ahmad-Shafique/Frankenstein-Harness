import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { createServer } from "node:http";
import { createServer as createNetServer } from "node:net";
import { mkdtemp, readFile, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import test from "node:test";

const testDir = path.dirname(fileURLToPath(import.meta.url));
const desktopUiRoot = path.resolve(testDir, "..");
const browserExe = process.env.C1_BROWSER_PATH || "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe";
const browserArgs = process.env.C1_BROWSER_NO_SANDBOX === "1" ? ["--no-sandbox"] : [];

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
  const port = server.address().port;
  await new Promise((resolve, reject) => server.close((error) => error ? reject(error) : resolve()));
  return port;
}

async function serveUi() {
  const server = createServer(async (request, response) => {
    try {
      const url = new URL(request.url ?? "/", "http://127.0.0.1");
      const relative = decodeURIComponent(url.pathname).replace(/^\/+/, "") || "index.html";
      const file = path.resolve(desktopUiRoot, relative);
      if (file !== desktopUiRoot && !file.startsWith(`${desktopUiRoot}${path.sep}`)) {
        response.writeHead(403).end("Forbidden");
        return;
      }
      const body = await readFile(file);
      response.writeHead(200, { "Content-Type": mimeType(file), "Cache-Control": "no-store" });
      response.end(body);
    } catch {
      if (!response.headersSent) response.writeHead(404);
      response.end("Not found");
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
    } catch (error) { lastError = error; }
    await new Promise((resolve) => setTimeout(resolve, 50));
  }
  throw new Error(`Timed out waiting for ${label}${lastError ? `: ${lastError.message}` : ""}`);
}

function makeCdp(url) {
  const socket = new WebSocket(url);
  const pending = new Map();
  let serial = 0;
  socket.addEventListener("message", (event) => {
    const message = JSON.parse(String(event.data));
    if (message.id === undefined) return;
    const call = pending.get(message.id);
    if (!call) return;
    pending.delete(message.id);
    clearTimeout(call.timer);
    if (message.error) call.reject(new Error(message.error.message));
    else call.resolve(message.result ?? {});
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
      const id = ++serial;
      return new Promise((resolve, reject) => {
        const timer = setTimeout(() => { pending.delete(id); reject(new Error(`CDP timeout: ${method}`)); }, 10000);
        pending.set(id, { resolve, reject, timer });
        socket.send(JSON.stringify({ id, method, params }));
      });
    },
    close() { socket.close(); },
  };
}

async function attachBrowser(process, port) {
  let spawnError;
  process.once("error", (error) => { spawnError = error; });
  await waitFor(async () => {
    if (spawnError) throw spawnError;
    if (process.exitCode !== null || process.signalCode !== null) throw new Error("Browser exited before DevTools started.");
    const response = await fetch(`http://127.0.0.1:${port}/json/list`);
    return response.ok ? response.json() : false;
  }, "browser DevTools target");
  const targets = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
  const target = targets.find((item) => item.type === "page");
  assert.ok(target?.webSocketDebuggerUrl, "browser exposes a page target");
  const cdp = makeCdp(target.webSocketDebuggerUrl);
  await cdp.connect();
  await cdp.send("Page.enable");
  await cdp.send("Runtime.enable");
  return cdp;
}

async function evaluate(cdp, expression) {
  const response = await cdp.send("Runtime.evaluate", {
    expression, awaitPromise: true, returnByValue: true, userGesture: true,
  });
  if (response.exceptionDetails) throw new Error(response.exceptionDetails.exception?.description ?? "Browser evaluation failed");
  return response.result?.value;
}

async function cleanup(browser, cdp, server, profile) {
  if (browser && browser.exitCode === null && browser.signalCode === null) {
    if (cdp?.socket.readyState === WebSocket.OPEN) {
      cdp.socket.send(JSON.stringify({ id: 999999, method: "Browser.close" }));
      try { await once(browser, "exit", { signal: AbortSignal.timeout(3000) }); } catch { /* terminate below */ }
    }
    if (browser.exitCode === null && browser.signalCode === null) browser.kill("SIGKILL");
  }
  cdp?.close();
  await new Promise((resolve) => { server.closeAllConnections(); server.close(() => resolve()); });
  await rm(profile, { recursive: true, force: true, maxRetries: 4, retryDelay: 250 });
}

const host = {
  environmentId: "env-local-test", friendlyName: "This device", displayLabel: "This device",
  ownerAccountId: "local-host-owner", connectionStatus: "online", isCurrentDevice: true,
  lastConfirmedAt: "2026-12-08T10:00:00Z",
};
const route = {
  harnessInstanceId: "m4-local-deterministic", harnessKind: "codex", displayName: "Local deterministic",
  accountAlias: "This device", modelId: "m4-local-deterministic-v1", modelDisplayName: "Local deterministic",
  capabilities: ["start_session", "submit_turn", "stream_events", "mark_reviewed_and_settle"],
};
const threadKey = { environmentId: host.environmentId, localThreadId: "thread-browser-local" };
const listedThreadKey = { environmentId: host.environmentId, localThreadId: "thread-browser-listed" };
const nativeTurnId = "turn-browser-local";
const completionId = "completion-browser-local";
const prompt = "Check one local browser turn.";
const chunk1 = "First persisted chunk.";
const chunk2 = " Second persisted chunk.";
const finalText = `${chunk1}${chunk2}`;

function projection(group, {
  pendingReview = false, reviewed = null, settlement = null, thread = threadKey,
  attentionReason = pendingReview ? "ready_for_review" : null,
} = {}) {
  return {
    threadKey: thread, group, attentionReason,
    activeWorkRunning: group === "working", pendingReview, pendingReviewCount: pendingReview ? 1 : 0,
    latestRootCompletionId: group === "settled" || pendingReview ? completionId : null,
    reviewedCompletionId: reviewed, activeSettlement: settlement, readPosition: null,
  };
}

function segment(cursor, turnId = null) {
  return {
    segmentId: "segment-browser-local", harnessInstanceId: route.harnessInstanceId, harnessKind: "codex",
    accountRef: "local-host-owner", sessionOwnership: "managed", nativeSessionId: "local-session-browser",
    nativeTurnId: turnId, effectiveModelId: route.modelId, segmentStartSequence: 0, segmentCursor: cursor,
  };
}

const events = {
  submitted: { threadKey, sequence: 1, segmentId: segment(1).segmentId, eventKind: "turn_submitted", summary: prompt, recordedAt: "2026-12-08T10:00:01Z", nativeTurnId },
  first: { threadKey, sequence: 2, segmentId: segment(2).segmentId, eventKind: "turn_delta", summary: chunk1, recordedAt: "2026-12-08T10:00:02Z", nativeTurnId },
  second: { threadKey, sequence: 3, segmentId: segment(3).segmentId, eventKind: "turn_delta", summary: chunk2, recordedAt: "2026-12-08T10:00:03Z", nativeTurnId },
  completed: { threadKey, sequence: 4, segmentId: segment(4).segmentId, eventKind: "root_completed", summary: finalText, recordedAt: "2026-12-08T10:00:04Z", nativeTurnId, completionId },
  settled: { threadKey, sequence: 5, segmentId: segment(5).segmentId, eventKind: "review_settled", summary: finalText, recordedAt: "2026-12-08T10:00:05Z", nativeTurnId, completionId },
};

function snapshot({ submitted = false, all = false, settled = false } = {}) {
  const selectedEvents = all ? [events.submitted, events.first, events.second, events.completed, ...(settled ? [events.settled] : [])]
    : submitted ? [events.submitted] : [];
  const cursor = selectedEvents.at(-1)?.sequence ?? 0;
  return {
    threadKey, title: "Local review", workspacePath: "/local/m4", activeSegment: segment(cursor, submitted && !all ? nativeTurnId : null),
    projection: settled ? projection("settled", { reviewed: completionId, settlement: {
      settlementId: "settlement-browser-local", reviewedCompletionId: completionId,
      settledByAccountId: "local-host-owner", settledByClientId: "local-desktop-client",
      settledAt: "2026-12-08T10:00:05Z", undoable: false,
    } }) : all ? projection("needs_attention", { pendingReview: true }) : projection(submitted ? "working" : "settled"),
    events: selectedEvents,
    latestCompletion: all ? {
      completionId, threadKey, segmentId: segment(4).segmentId, nativeTurnId, isRootCompletion: true,
      terminalStatus: "completed", completedAt: "2026-12-08T10:00:04Z", summary: finalText,
      changedFilesCount: 0, artifactsCount: 0, eventSequence: 4,
    } : null,
    pendingDecision: null, activeNativeTurnId: submitted && !all ? nativeTurnId : null,
    activePrompt: submitted && !all ? prompt : null, throughCursor: cursor,
    reading: { durableReadPosition: null, anchorSequence: cursor + 1, reviewReopened: false, reconnectQuietUntil: "0001-01-01T00:00:00Z" },
  };
}

const listedProjection = projection("needs_attention", {
  thread: listedThreadKey,
  attentionReason: "question",
});
const listedSegment = {
  segmentId: "segment-browser-listed", harnessInstanceId: route.harnessInstanceId, harnessKind: "codex",
  accountRef: "local-host-owner", sessionOwnership: "managed", nativeSessionId: "local-session-listed",
  nativeTurnId: null, effectiveModelId: route.modelId, segmentStartSequence: 0, segmentCursor: 0,
};
const listedRow = {
  threadKey: listedThreadKey, title: "Existing local question", workspacePath: "/local/m4",
  activeSegment: listedSegment, projection: listedProjection, currentCursor: 0,
  updatedAt: "2026-12-08T10:00:00Z",
};

function listedSnapshot() {
  return {
    threadKey: listedThreadKey, title: "Existing local question", workspacePath: "/local/m4",
    activeSegment: listedSegment,
    projection: listedProjection, events: [], latestCompletion: null,
    pendingDecision: { decisionId: "decision-browser-listed", kind: "question", summary: "Existing local question" },
    activeNativeTurnId: null, activePrompt: null, throughCursor: 0,
    reading: { durableReadPosition: null, anchorSequence: 1, reviewReopened: false, reconnectQuietUntil: "0001-01-01T00:00:00Z" },
  };
}

function initialListResult() {
  return {
    success: true, status: "ok", host, route,
    sidebar: {
      needsAttention: [listedRow],
      working: [], settled: [],
    },
  };
}

function listResult(settled) {
  const row = {
    threadKey, title: "Local review", workspacePath: "/local/m4", activeSegment: segment(5),
    projection: projection("settled", { reviewed: completionId, settlement: {
      settlementId: "settlement-browser-local", reviewedCompletionId: completionId,
      settledByAccountId: "local-host-owner", settledByClientId: "local-desktop-client",
      settledAt: "2026-12-08T10:00:05Z", undoable: false,
    } }), currentCursor: 5, updatedAt: "2026-12-08T10:00:05Z",
  };
  return {
    success: true, status: "ok", host, route,
    sidebar: { needsAttention: [], working: [], settled: settled ? [row] : [] },
  };
}

test("local gateway drives create, streamed review, settle acknowledgement, and reload recovery", async (t) => {
  if (process.platform !== "win32" && !process.env.C1_BROWSER_PATH) assert.fail("Set C1_BROWSER_PATH to the installed headless browser.");
  const { server, port } = await serveUi();
  const profile = await mkdtemp(path.join(tmpdir(), "m4-local-browser-"));
  const debugPort = await unusedPort();
  const browser = spawn(browserExe, [
    ...browserArgs, "--headless=new", "--disable-gpu", "--no-first-run", "--disable-extensions",
    `--remote-debugging-port=${debugPort}`, `--user-data-dir=${profile}`, "about:blank",
  ], { stdio: "ignore", windowsHide: true });
  let cdp;
  t.after(() => cleanup(browser, cdp, server, profile));

  cdp = await attachBrowser(browser, debugPort);
  const stub = `(() => {
    const listeners = new Set();
    const dispatch = (data) => { for (const listener of listeners) listener({ data }); };
    const session = localStorage.getItem("m4-test-session") || "session-one";
    window.__m4Outbox = [];
    window.__m4Dispatch = dispatch;
    const webview = {
      postMessage(message) {
        window.__m4Outbox.push(message);
        if (message.type === "hello") setTimeout(() => dispatch({ type: "hello-ack", bridgeSession: session }), 0);
      },
      addEventListener(type, listener) { if (type === "message") listeners.add(listener); },
      removeEventListener(type, listener) { if (type === "message") listeners.delete(listener); },
    };
    try { window.chrome = { ...(window.chrome || {}), webview }; } catch { }
    if (!window.chrome?.webview) Object.defineProperty(window.chrome, "webview", { value: webview, configurable: true });
  })()`;
  await cdp.send("Page.addScriptToEvaluateOnNewDocument", { source: stub });
  await cdp.send("Page.navigate", { url: `http://127.0.0.1:${port}/` });
  const run = (expression) => evaluate(cdp, expression);
  const outbox = () => run("window.__m4Outbox");
  const waitOperation = async (operation, occurrence = 0) => waitFor(async () => {
    const found = (await outbox()).filter((message) => message.operation === operation);
    return found[occurrence] ?? false;
  }, `${operation} request ${occurrence + 1}`);
  const ack = async (request, result) => run(`window.__m4Dispatch(${JSON.stringify({
    type: request.operation === "turn.poll" ? "m4-event" : "m4-ack",
    requestId: request.requestId, operation: request.operation, bridgeSession: request.bridgeSession,
    ...(request.operation === "turn.poll" ? { threadKey, nativeTurnId, page: result.poll, projection: result.projection } : { result }),
  })})`);
  const click = async (selector) => run(`document.querySelector(${JSON.stringify(selector)}).click()`);

  const initialList = await waitOperation("thread.list");
  assert.equal(initialList.type, "m4.list");
  await ack(initialList, initialListResult());
  const initialGet = await waitOperation("thread.get");
  assert.deepEqual(initialGet.threadKey, listedThreadKey);
  await ack(initialGet, {
    success: true, status: "ok", host, route, snapshot: listedSnapshot(), projection: listedProjection,
  });
  await waitFor(() => run("window.__ch?.info().liveMode === true"), "live M4 UI boot");
  const listedKey = `${listedThreadKey.environmentId}/${listedThreadKey.localThreadId}`;
  await waitFor(() => run(`document.querySelector('#rows-attention .row')?.dataset.key === ${JSON.stringify(listedKey)}`), "initial local list render");
  const listedHost = await run(`(() => {
    const thread = window.__ch.store.threadsById.get(${JSON.stringify(listedKey)});
    return { hostLabel: thread?.hostLabel, isCurrentDevice: thread?.isCurrentDevice };
  })()`);
  assert.deepEqual(listedHost, { hostLabel: host.displayLabel, isCurrentDevice: true },
    "m4.list host metadata is applied to each sidebar row");
  await run("document.querySelector('#rows-attention .row').focus()");
  await waitFor(() => run("document.body.innerText.includes('This device')"), "host details on thread focus");

  await click("#new-thread");
  const create = await waitOperation("thread.create");
  assert.equal(create.type, "m4.create");
  assert.ok(create.requestId && create.bridgeSession === "session-one", "create is correlated to the live bridge session");
  await run(`(() => {
    const input = document.querySelector('#composer-input');
    input.value = ${JSON.stringify(prompt)};
    input.dispatchEvent(new Event('input', { bubbles: true }));
    document.querySelector('#composer').dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
  })()`);
  await new Promise((resolve) => setTimeout(resolve, 100));
  assert.equal((await outbox()).some((message) => message.operation === "turn.send"), false,
    "send waits for the pending thread creation instead of targeting the previous selection");
  assert.equal(await run("document.querySelector('#composer-input').value"), prompt,
    "pending create keeps the unbound composer draft");
  await ack(create, { success: true, status: "ok", host, route, snapshot: snapshot(), projection: projection("settled") });
  const createdKey = `${threadKey.environmentId}/${threadKey.localThreadId}`;
  await waitFor(() => run(`window.__ch.store.selectedKey === ${JSON.stringify(createdKey)}`), "created thread selection");
  const send = await waitOperation("turn.send");
  assert.equal(send.type, "m4.send");
  assert.equal(send.prompt, prompt);
  assert.deepEqual(send.threadKey, threadKey);
  assert.ok(send.requestId && send.requestId !== create.requestId, "send has its own stable operation ID");
  assert.equal(await run("document.querySelector('#composer-input').value"), prompt, "draft remains until send acknowledgement");
  await ack(send, { success: true, status: "ok", submission: {
    threadKey, nativeTurnId, startCursor: 0,
    receipt: { commandId: send.requestId, outcome: "applied", deduplicated: false, effectApplied: true },
    projection: projection("working"),
  }, projection: projection("working") });

  const afterSendGet = await waitOperation("thread.get", 1);
  assert.equal(afterSendGet.threadKey.environmentId, threadKey.environmentId);
  await ack(afterSendGet, { success: true, status: "ok", host, route, snapshot: snapshot({ submitted: true }) });
  const firstPoll = await waitOperation("turn.poll");
  assert.equal(firstPoll.type, "m4.poll");
  assert.equal(firstPoll.afterSequence, 0);
  assert.equal(firstPoll.pageSize, 8);
  const page1 = {
    threadKey, nativeTurnId, afterSequence: 0, nextCursor: 2, earliestCursor: 1, latestCursor: 2,
    hasMore: true, done: false, status: "ok", events: [events.submitted, events.first], projection: projection("working"),
  };
  await ack(firstPoll, { success: true, status: "ok", poll: page1, projection: page1.projection });
  await waitFor(() => run("document.querySelector('.msg.assistant')?.textContent?.includes('First persisted chunk.')"), "first incremental chunk");

  const secondPoll = await waitOperation("turn.poll", 1);
  assert.equal(secondPoll.afterSequence, 2);
  const page2 = {
    threadKey, nativeTurnId, afterSequence: 2, nextCursor: 3, earliestCursor: 1, latestCursor: 3,
    hasMore: true, done: false, status: "ok", events: [events.first, events.second], projection: projection("working"),
  };
  await ack(secondPoll, { success: true, status: "ok", poll: page2, projection: page2.projection });
  const streamed = await waitFor(() => run("document.querySelector('.msg.assistant')?.textContent?.replace(' ▍', '')"), "second incremental chunk");
  assert.equal(streamed.trim(), finalText, "duplicate sequence is ignored while the next literal delta is appended");

  const thirdPoll = await waitOperation("turn.poll", 2);
  assert.equal(thirdPoll.afterSequence, 3);
  const page3 = {
    threadKey, nativeTurnId, afterSequence: 3, nextCursor: 4, earliestCursor: 1, latestCursor: 4,
    hasMore: false, done: true, status: "ok", events: [events.completed], projection: projection("needs_attention", { pendingReview: true }),
  };
  await ack(thirdPoll, { success: true, status: "ok", poll: page3, projection: page3.projection });
  await waitFor(() => run("Boolean(document.querySelector('#settle-btn'))"), "review completion");
  assert.equal(await run("document.querySelector('.msg.assistant')?.textContent?.trim()"), finalText);

  await click("#settle-btn");
  const settle = await waitOperation("review.settle");
  assert.equal(settle.type, "m4.settle");
  assert.equal(settle.completionId, completionId, "settle command carries the displayed completion fence");
  assert.equal(await run("window.__ch.store.threadsById.get(window.__ch.store.selectedKey).lifecycle"), "attention",
    "thread remains in review until the host acknowledges settlement");
  const settledProjection = projection("settled", { reviewed: completionId, settlement: {
    settlementId: "settlement-browser-local", reviewedCompletionId: completionId,
    settledByAccountId: "local-host-owner", settledByClientId: "local-desktop-client",
    settledAt: "2026-12-08T10:00:05Z", undoable: false,
  } });
  await ack(settle, { success: true, status: "ok", receipt: {
    commandId: settle.requestId, outcome: "applied", deduplicated: false, effectApplied: true,
  }, projection: settledProjection });
  await waitFor(() => run("window.__ch.store.threadsById.get(window.__ch.store.selectedKey).lifecycle === 'settled'"), "settlement acknowledgement");
  assert.equal(await run("document.querySelector('#count-settled').textContent"), "1");
  assert.ok((await outbox()).some((message) => message.type === "theme" && message.theme), "theme is posted to the bridge");

  // Deliver an old-page poll callback after reload under a new bridge session.
  await run("localStorage.setItem('m4-test-session', 'session-two')");
  await cdp.send("Page.reload", { ignoreCache: true });
  const newList = await waitOperation("thread.list");
  assert.equal(newList.bridgeSession, "session-two");
  await run(`window.__m4Dispatch(${JSON.stringify({
    type: "m4-event", requestId: firstPoll.requestId, operation: "turn.poll", bridgeSession: "session-one",
    threadKey, nativeTurnId, page: page1, projection: projection("working"),
  })})`);
  await ack(newList, listResult(true));
  const afterReloadGet = await waitOperation("thread.get");
  assert.equal(afterReloadGet.bridgeSession, "session-two");
  await ack(afterReloadGet, { success: true, status: "ok", host, route, snapshot: snapshot({ all: true, settled: true }) });
  await waitFor(() => run("window.__ch?.info().liveMode === true"), "reloaded live UI");
  const recovered = await waitFor(() => run(`(() => ({
    selected: window.__ch.store.selectedKey,
    lifecycle: window.__ch.store.threadsById.get(window.__ch.store.selectedKey)?.lifecycle,
    text: document.querySelector('.msg.assistant')?.textContent?.trim() ?? null,
    settledLabel: document.querySelector('.settle-note .settled-label')?.textContent ?? null,
    settledRow: document.querySelector('#rows-settled .row')?.dataset.key ?? null,
    staleCreated: document.querySelector('#rows-working .row, #rows-attention .row')?.dataset.key ?? null,
  }))()`), "settled state after page reload");
  assert.equal(recovered.lifecycle, "settled");
  assert.equal(recovered.text, finalText);
  assert.ok(recovered.settledLabel?.includes(completionId));
  assert.equal(recovered.settledRow, `${threadKey.environmentId}/${threadKey.localThreadId}`);
  assert.equal(recovered.staleCreated, null, "late response from the detached bridge session cannot create a row");
  assert.equal(await run("window.__ch.store.threadsById.get(window.__ch.store.selectedKey).appliedSequences.size"), 5,
    "snapshot reload applies each persisted event sequence once");
});
