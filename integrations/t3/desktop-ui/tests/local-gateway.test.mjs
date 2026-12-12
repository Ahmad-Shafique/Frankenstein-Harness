import assert from "node:assert/strict";
import { mkdtemp } from "node:fs/promises";
import { tmpdir } from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import test from "node:test";
import {
  cleanupBrowser,
  connectBrowser,
  startBrowser,
  startStaticServer,
  unusedPort,
  waitFor,
} from "./harness/cdp-harness.mjs";
import { resolveBrowserExecutable } from "./browser-test-support.mjs";
import { M4GatewayError, M4LocalGatewayClient } from "../js/local-gateway/client.js";

const testDir = path.dirname(fileURLToPath(import.meta.url));
const desktopUiRoot = path.resolve(testDir, "..");
const browserExe = await resolveBrowserExecutable();
const extraBrowserArgs = process.env.C1_BROWSER_NO_SANDBOX === "1" ? ["--no-sandbox"] : [];

async function evaluate(cdp, expression) {
  const response = await cdp.send("Runtime.evaluate", {
    expression, awaitPromise: true, returnByValue: true, userGesture: true,
  });
  if (response.exceptionDetails) throw new Error(response.exceptionDetails.exception?.description ?? "Browser evaluation failed");
  return response.result?.value;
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
  const { server, port } = await startStaticServer(desktopUiRoot, { cacheControl: "no-store" });
  const profile = await mkdtemp(path.join(tmpdir(), "m4-local-browser-"));
  const debugPort = await unusedPort();
  const browser = startBrowser(browserExe, debugPort, profile, "about:blank", extraBrowserArgs);
  let cdp;
  t.after(() => cleanupBrowser(browser, cdp, server, profile));

  cdp = await connectBrowser(browser, debugPort);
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
  const assertValidThemePayload = (message, expectedSession) => {
    assert.equal(message.theme, undefined, "legacy malformed theme property must not be sent");
    assert.ok(["system", "light", "dark"].includes(message.appearance), `unexpected appearance: ${message.appearance}`);
    assert.ok(["light", "dark"].includes(message.effectiveTheme), `unexpected effectiveTheme: ${message.effectiveTheme}`);
    assert.equal(message.bridgeSession, expectedSession);
    assert.deepEqual(
      Object.keys(message.colors ?? {}).sort(),
      ["accent", "border", "canvas", "secondaryText", "surface", "text"],
    );
    for (const [key, value] of Object.entries(message.colors)) {
      assert.match(value, /^#[0-9a-f]{6}$/i, `color ${key} must be #RRGGBB`);
    }
  };
  const initialThemeMessages = (await outbox()).filter((message) => message.type === "theme");
  assert.equal(initialThemeMessages.length, 1, "exactly one valid theme message is sent on initial connect");
  assertValidThemePayload(initialThemeMessages[0], "session-one");
  await run("window.__ch.applyTheme('dark')");
  const afterToggleThemeMessages = (await outbox()).filter((message) => message.type === "theme");
  assert.equal(afterToggleThemeMessages.length, 2, "toggling theme emits one additional theme message");
  assertValidThemePayload(afterToggleThemeMessages[1], "session-one");
  assert.equal(afterToggleThemeMessages[1].appearance, "dark");
  assert.equal(afterToggleThemeMessages[1].effectiveTheme, "dark");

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
  const reloadedThemeMessages = (await outbox()).filter((message) => message.type === "theme");
  assert.equal(reloadedThemeMessages.length, 1, "exactly one valid theme message is sent after reload");
  assertValidThemePayload(reloadedThemeMessages[0], "session-two");
});

test("M4LocalGatewayClient dispatches turn.interrupt as m4.interrupt and surfaces accepted or refused replies", async () => {
  const listeners = new Set();
  const sent = [];
  const webview = {
    postMessage(message) { sent.push(message); },
    addEventListener(type, listener) { if (type === "message") listeners.add(listener); },
    removeEventListener(type, listener) { if (type === "message") listeners.delete(listener); },
  };
  const dispatch = (data) => { for (const listener of listeners) listener({ data }); };

  const client = new M4LocalGatewayClient(webview);
  dispatch({ type: "hello-ack", bridgeSession: "session-unit" });
  await client.ready;

  const acceptedPromise = client.request("turn.interrupt", { threadKey, nativeTurnId });
  assert.equal(sent.length, 1);
  const firstMsg = sent[0];
  assert.equal(firstMsg.type, "m4.interrupt");
  assert.equal(firstMsg.operation, "turn.interrupt");
  assert.equal(firstMsg.bridgeSession, "session-unit");
  assert.deepEqual(firstMsg.threadKey, threadKey);
  assert.equal(firstMsg.nativeTurnId, nativeTurnId);
  assert.ok(firstMsg.requestId);
  assert.equal(typeof firstMsg.sentAt, "number");

  dispatch({
    type: "m4-ack",
    requestId: firstMsg.requestId,
    operation: "turn.interrupt",
    bridgeSession: "session-unit",
    result: { success: true, status: "ok", reason: "Stop acknowledged." },
  });
  const accepted = await acceptedPromise;
  assert.equal(accepted.success, true);
  assert.equal(accepted.status, "ok");

  const refusedPromise = client.request("turn.interrupt", { threadKey, nativeTurnId });
  assert.equal(sent.length, 2);
  const secondMsg = sent[1];
  dispatch({
    type: "m4-ack",
    requestId: secondMsg.requestId,
    operation: "turn.interrupt",
    bridgeSession: "session-unit",
    result: {
      success: false,
      status: "unknown_operation",
      reason: "The requested M4 operation is not supported.",
    },
  });
  await assert.rejects(
    refusedPromise,
    (error) => error instanceof M4GatewayError && error.uncertain === false && error.result?.status === "unknown_operation",
  );
  client.dispose();
});

test("live-mode Stop button dispatches m4.interrupt and handles refusal and acceptance cleanly", async (t) => {
  const { server, port } = await startStaticServer(desktopUiRoot, { cacheControl: "no-store" });
  const profile = await mkdtemp(path.join(tmpdir(), "m4-local-stop-"));
  const debugPort = await unusedPort();
  const browser = startBrowser(browserExe, debugPort, profile, "about:blank", extraBrowserArgs);
  let cdp;
  t.after(() => cleanupBrowser(browser, cdp, server, profile));

  cdp = await connectBrowser(browser, debugPort);
  const stub = `(() => {
    const listeners = new Set();
    const dispatch = (data) => { for (const listener of listeners) listener({ data }); };
    window.__m4Outbox = [];
    window.__m4Dispatch = dispatch;
    const webview = {
      postMessage(message) {
        window.__m4Outbox.push(message);
        if (message.type === "hello") setTimeout(() => dispatch({ type: "hello-ack", bridgeSession: "session-stop" }), 0);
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
    const matches = (await outbox()).filter((message) => message.operation === operation);
    return matches[occurrence] ?? null;
  }, `operation ${operation} #${occurrence}`);
  const ack = (request, result) => run(`window.__m4Dispatch(${JSON.stringify({
    type: "m4-ack",
    requestId: request.requestId,
    operation: request.operation,
    bridgeSession: request.bridgeSession,
    result,
  })})`);

  const list = await waitOperation("thread.list");
  const workingRow = {
    threadKey,
    title: "Working stop thread",
    hostLabel: "This device",
    route,
    projection: projection("working"),
    currentCursor: 1,
    updatedAt: "2026-12-08T10:00:01Z",
  };
  await ack(list, {
    success: true,
    status: "ok",
    host,
    route,
    sidebar: { needsAttention: [], working: [workingRow], settled: [] },
  });
  const get = await waitOperation("thread.get");
  await ack(get, {
    success: true,
    status: "ok",
    host,
    route,
    snapshot: {
      threadKey,
      title: "Working stop thread",
      hostLabel: "This device",
      route,
      projection: projection("working"),
      activeNativeTurnId: nativeTurnId,
      latestRootCompletionId: null,
      latestCompletionId: null,
      pendingDecision: null,
      pendingSettlement: null,
      events: [],
      nextCursor: 1,
    },
  });

  await waitFor(() => run(`(() => {
    const progress = document.querySelector('#progress-line');
    const stop = document.querySelector('#stop-btn');
    const key = window.__ch?.store?.selectedKey;
    const thread = key ? window.__ch.store.threadsById.get(key) : null;
    if (thread && !thread.activeNativeTurnId) thread.activeNativeTurnId = ${JSON.stringify(nativeTurnId)};
    return Boolean(progress && !progress.hidden && stop && !stop.hidden && !stop.disabled);
  })()`), "visible enabled Stop button in live mode");

  await run("document.querySelector('#stop-btn').click()");
  const interrupt1 = await waitOperation("turn.interrupt", 0);
  assert.equal(interrupt1.type, "m4.interrupt");
  assert.equal(interrupt1.operation, "turn.interrupt");
  assert.equal(interrupt1.bridgeSession, "session-stop");
  assert.deepEqual(interrupt1.threadKey, threadKey);
  assert.equal(interrupt1.nativeTurnId, nativeTurnId);
  assert.ok(interrupt1.requestId);

  const refusalReason = "The requested M4 operation is not supported.";
  await ack(interrupt1, {
    success: false,
    status: "unknown_operation",
    reason: refusalReason,
  });
  await waitFor(() => run(`Array.from(document.querySelectorAll('.toast')).some((node) => node.textContent.includes(${JSON.stringify(refusalReason)}))`),
    "coordinator refusal toast");
  assert.equal(await run("window.__ch.store.gatewayUnavailable"), false, "protocol refusal does not mark gateway unavailable");
  assert.equal(await run("document.querySelector('#connection-banner').hidden"), true, "protocol refusal does not show reconnect banner");

  await run("document.querySelector('#stop-btn').click()");
  const interrupt2 = await waitOperation("turn.interrupt", 1);
  await ack(interrupt2, {
    success: true,
    status: "ok",
    projection: projection("needs_attention", { attentionReason: "decision" }),
  });
  await waitFor(() => run("window.__ch.store.threadsById.get(window.__ch.store.selectedKey)?.lifecycle === 'attention'"),
    "attention lifecycle after accepted stop");
  assert.equal(await run("document.querySelector('#progress-line').hidden"), true, "progress line hides once stopped");
  assert.equal(
    await run("Array.from(document.querySelectorAll('.toast')).some((node) => node.textContent.includes('Stop acknowledged by the local host.'))"),
    true,
    "accepted stop surfaces acknowledgement toast",
  );
});

test("M4LocalGatewayClient keeps requestId on uncertain mutation and retry reuses the same requestId", async () => {
  const listeners = new Set();
  const outbox = [];
  const webview = {
    postMessage(message) { outbox.push(message); },
    addEventListener(type, listener) { if (type === "message") listeners.add(listener); },
    removeEventListener(type, listener) { if (type === "message") listeners.delete(listener); },
  };
  const emit = (data) => { for (const listener of listeners) listener({ data }); };

  const client = new M4LocalGatewayClient(webview, { timeoutMs: 250 });
  emit({ type: "hello-ack", bridgeSession: "session-uncertain" });
  await client.ready;

  const sendPromise = client.request("turn.send", { threadKey, prompt: "Once only" });
  const first = outbox.find((message) => message.operation === "turn.send");
  assert.ok(first?.requestId, "initial turn.send carries a requestId");

  emit({
    type: "m4-ack",
    requestId: first.requestId,
    operation: "turn.send",
    bridgeSession: "session-uncertain",
    result: {
      success: false,
      status: "uncertain",
      reasonCode: "post_write_uncertain",
      reason: "The coordinator connection closed after the request was written.",
      uncertain: true,
    },
  });

  await assert.rejects(
    sendPromise,
    (error) => error instanceof M4GatewayError && error.requestId === first.requestId && error.uncertain === true,
  );
  assert.equal(client.uncertain.has(first.requestId), true, "uncertain requestId is retained for retry");

  const retryPromise = client.retry(first.requestId);
  const sends = outbox.filter((message) => message.operation === "turn.send");
  assert.equal(sends.length, 2, "retry dispatches a second wire message");
  assert.equal(sends[1].requestId, first.requestId, "retry reuses the exact same requestId");

  emit({
    type: "m4-ack",
    requestId: first.requestId,
    operation: "turn.send",
    bridgeSession: "session-uncertain",
    result: { success: true, status: "ok" },
  });
  const retried = await retryPromise;
  assert.equal(retried.status, "ok");
  assert.equal(client.uncertain.has(first.requestId), false, "resolved retry clears uncertain entry");
  client.dispose();
});
