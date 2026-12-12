/* C1 desktop workspace — application module.
   Consumes K0 M4/1 fixtures (see fixtures.js) and drives the five V0 states.
   U1 call sites are marked "U1:" comments; they are typed replacement points
   for U1's shared helpers once that card lands. */

import { loadFixtures, CONTRACT_VERSION, CONTRACT_MANIFEST_SHA, reasonToText, harnessName } from "./fixtures.js";
import { announceTransition, modelRowAccessibleName } from "./announce.js";
import { createFocusReturnManager } from "./accessibility/web/focus-return.js";
import { createJumpController } from "./accessibility/web/jump-to-latest.js";
import { createReducedMotionSwitch } from "./accessibility/web/reduced-motion.js";
import { M4LocalGatewayClient } from "./local-gateway/client.js";
import { UtilityBridgeClient } from "./utilities/client.js";
import { createUtilityDrawerHost } from "./utilities/drawer-host.js";
import * as planningUtility from "./utilities/planning.js";
import * as usageUtility from "./utilities/usage.js";
import * as sessionsUtility from "./utilities/sessions.js";
import * as changesUtility from "./utilities/changes.js";
import * as readinessUtility from "./utilities/readiness.js";
import * as modelsUtility from "./utilities/models.js";
import * as switchModelUtility from "./utilities/switch-model.js";
import * as assistanceUtility from "./utilities/assistance.js";
import {
  createWorld,
  createLocalWorld,
  localThreadKey,
  applyLocalList,
  applyLocalSnapshot,
  applyLocalPollPage,
  applyLocalProjection,
  transitionSendTurn,
  transitionComplete,
  transitionDecision,
  transitionChildCompletion,
  transitionSettle,
  transitionUndoSettle,
  transitionRecoverReview,
  transitionRequestChanges,
  transitionResolveDecision,
  transitionDisconnect,
  transitionReconnect,
  sectionOf,
  reasonLineOf,
  shortTime,
  newCommandId,
} from "./state.js";

// The world exists only after fixtures load inside boot(); keep this a
// module-level binding so event closures read the current value.
let store = null;
const threadScroll = new Map();
let renderedThreadKey = null;
let workspaceStateSaveTimer = null;
const $ = (id) => document.getElementById(id);

const els = {
  rail: $("rail"), railScrim: $("rail-scrim"), railSearch: $("rail-search"),
  rows: {
    attention: $("rows-attention"),
    working: $("rows-working"),
    settled: $("rows-settled"),
  },
  counts: {
    attention: $("count-attention"),
    working: $("count-working"),
    settled: $("count-settled"),
  },
  emptyAttention: $("empty-attention"),
  sectionButtons: { working: $("head-working"), settled: $("head-settled") },
  title: $("thread-title"),
  workspaceSwitcher: $("workspace-switcher"), workspaceName: document.querySelector(".workspace-name"),
  harnessPicker: $("harness-picker"), harnessLabel: $("harness-label"),
  modelPicker: $("model-picker"), modelLabel: $("model-label"),
  themeToggle: $("theme-toggle"),
  banner: $("connection-banner"), bannerText: $("banner-text"), bannerMeta: $("banner-meta"),
  bannerRetry: $("banner-retry"),
  transcript: $("transcript"),
  progressLine: $("progress-line"), progressText: $("progress-text"), stopBtn: $("stop-btn"),
  composerZone: document.querySelector(".composer-zone"),
  jumpLatest: $("jump-latest"),
  composer: $("composer"), composerInput: $("composer-input"), sendBtn: $("send-btn"),
  composerStatus: $("composer-status"),
  recipientTarget: $("recipient-target"), recipientRoute: $("recipient-route"),
  drawer: $("drawer"), drawerClose: $("drawer-close"),
  popoverLayer: $("popover-layer"),
  railOpen: $("rail-open"), railMenuToggle: $("rail-menu-toggle"),
  demoStrip: $("demo-strip"),
  toastRegion: $("toast-region"),
};

const motionPreference = createReducedMotionSwitch();
const focusReturn = createFocusReturnManager({
  doc: document,
  fallbackSelector: "[data-ch-focus-fallback], #transcript",
});
const utilityBridgeClient = window.chrome?.webview
  ? new UtilityBridgeClient(window.chrome.webview)
  : { request: async () => { throw new Error("Utility drawers require a local M4Bridge host."); }, dispose() {} };
const utilityDrawerHost = createUtilityDrawerHost({
  root: $("utility-drawer-root"),
  app: $("app"),
  content: $("utility-content"),
  title: $("utility-title"),
  kicker: $("utility-kicker"),
  closeButton: $("utility-close"),
  focusReturn,
  client: utilityBridgeClient,
  views: {
    planning: planningUtility,
    usage: usageUtility,
    sessions: sessionsUtility,
    changes: changesUtility,
    readiness: readinessUtility,
    models: modelsUtility,
    "switch-model": switchModelUtility,
    assistance: assistanceUtility,
  },
});
const jumpController = createJumpController({
  scroller: els.transcript,
  lastMessageSelector: ".t-column > *:last-child",
  motion: motionPreference,
  onOfferChange(visible) {
    els.jumpLatest.hidden = !visible;
  },
  onJump: scheduleWorkspaceStateSave,
});

/* ============================ theme ============================ */

const THEME_KEY = "ch.theme";
const WORKSPACE_STATE_KEY = "ch.workspace-state.v1";
const THEME_CYCLE = { system: "light", light: "dark", dark: "system" };
const THEME_LABEL = { system: "system", light: "light", dark: "dark" };

function readWorkspaceState() {
  try {
    const saved = JSON.parse(localStorage.getItem(WORKSPACE_STATE_KEY) ?? "{}");
    return saved && typeof saved === "object" && !Array.isArray(saved) ? saved : {};
  } catch { /* private mode or invalid saved state */ }
  return {};
}

function saveWorkspaceState() {
  if (!store) return;
  const drafts = Object.fromEntries(
    [...store.threadsById.values()]
      .filter((thread) => typeof thread.draft === "string" && thread.draft.length > 0)
      .map((thread) => [thread.key, thread.draft]),
  );
  try {
    localStorage.setItem(WORKSPACE_STATE_KEY, JSON.stringify({
      selectedKey: store.selectedKey,
      drafts,
      scrollTops: Object.fromEntries(threadScroll),
    }));
  } catch { /* private mode or full storage: keep the in-memory state */ }
}

function scheduleWorkspaceStateSave() {
  clearTimeout(workspaceStateSaveTimer);
  workspaceStateSaveTimer = setTimeout(saveWorkspaceState, 150);
}

function saveCurrentWorkspaceState() {
  if (store?.selectedKey) threadScroll.set(store.selectedKey, els.transcript.scrollTop);
  saveWorkspaceState();
}

function restoreWorkspaceState() {
  const saved = readWorkspaceState();
  if (typeof saved.selectedKey === "string" && store.threadsById.has(saved.selectedKey)) {
    store.selectedKey = saved.selectedKey;
  }
  if (saved.drafts && typeof saved.drafts === "object" && !Array.isArray(saved.drafts)) {
    for (const [key, draft] of Object.entries(saved.drafts)) {
      const thread = store.threadsById.get(key);
      if (thread && typeof draft === "string") thread.draft = draft;
    }
  }
  if (saved.scrollTops && typeof saved.scrollTops === "object" && !Array.isArray(saved.scrollTops)) {
    for (const [key, scrollTop] of Object.entries(saved.scrollTops)) {
      if (store.threadsById.has(key) && Number.isFinite(scrollTop) && scrollTop >= 0) {
        threadScroll.set(key, scrollTop);
      }
    }
  }
}

export function applyTheme(next, { notify = true } = {}) {
  document.documentElement.dataset.theme = next;
  try { localStorage.setItem(THEME_KEY, next); } catch { /* private mode */ }
  const label = `Appearance: ${THEME_LABEL[next]} theme, activate to switch to ${THEME_LABEL[THEME_CYCLE[next]]}`;
  els.themeToggle.setAttribute("aria-label", label);
  els.themeToggle.setAttribute("title", label);
  if (notify) notifyHostTheme();
}

function initTheme() {
  let saved = "system";
  try { saved = localStorage.getItem(THEME_KEY) ?? "system"; } catch { /* private mode */ }
  if (!["light", "dark", "system"].includes(saved)) saved = "system";
  applyTheme(saved, { notify: false });
  if (window.matchMedia) {
    window.matchMedia("(prefers-color-scheme: dark)").addEventListener?.("change", () => {
      if (document.documentElement.dataset.theme === "system") applyTheme("system");
    });
  }
}

els.themeToggle.addEventListener("click", () => {
  applyTheme(THEME_CYCLE[document.documentElement.dataset.theme] ?? "light");
  // U1 §4 focus return: theme toggle keeps focus on the appearance control.
  els.themeToggle.focus();
});

/* ============================ bridge ============================ */

const vscode = window.chrome?.webview;
let bridgeSession = null;
const demoMode = new URLSearchParams(window.location.search).get("demo") === "1";
const liveMode = Boolean(vscode) && !demoMode;
const gatewayClient = vscode ? new M4LocalGatewayClient(vscode, {
  onSession(session) {
    bridgeSession = session;
    notifyHostTheme();
  },
}) : null;
let pendingCreate = null;
const pendingLocalMutations = new Map();
const activePolls = new Map();

function post(message) {
  if (!vscode) return;
  vscode.postMessage(message);
}

function notifyHostTheme() {
  const root = document.documentElement;
  const appearance = root.dataset.theme;
  if (!["system", "light", "dark"].includes(appearance)) return;
  const effectiveTheme = appearance === "system"
    ? (window.matchMedia && window.matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light")
    : appearance;
  const style = getComputedStyle(root);
  const token = (name) => style.getPropertyValue(name).trim();
  const colors = {
    canvas: token("--ch-canvas"),
    surface: token("--ch-surface"),
    text: token("--ch-text"),
    secondaryText: token("--ch-text-secondary"),
    border: token("--ch-hairline"),
    accent: token("--ch-accent"),
  };
  if (Object.values(colors).some((value) => !/^#[0-9a-f]{6}$/i.test(value))) return;
  post({ type: "theme", appearance, effectiveTheme, colors, ...(bridgeSession ? { bridgeSession } : {}), sentAt: Date.now() });
}

if (vscode) {
  vscode.addEventListener("message", (event) => {
    const msg = event.data ?? {};
    if (msg.type === "scenario-ack") {
      toast(`Host drove scenario ${msg.id}`);
    }
  });
}

/* ============================ toasts ============================ */

function toast(text) {
  const node = document.createElement("div");
  node.className = "toast";
  node.textContent = text;
  els.toastRegion.appendChild(node);
  window.setTimeout(() => node.remove(), 3600);
}

function localRequestId() {
  return globalThis.crypto?.randomUUID?.() ?? `m4-${Date.now()}-${Math.random().toString(16).slice(2)}`;
}

function setGatewayUnavailable(unavailable) {
  if (!store?.localMode) return;
  store.gatewayUnavailable = unavailable;
  renderAll();
}

async function requestLocalRead(operation, payload = {}) {
  if (!gatewayClient) throw new Error("The local bridge is unavailable.");
  try {
    await gatewayClient.ready;
    const result = await gatewayClient.request(operation, payload);
    setGatewayUnavailable(false);
    return result;
  } catch (error) {
    setGatewayUnavailable(true);
    throw error;
  }
}

async function applyLiveMutation(operation, payload, result) {
  if (!store?.localMode) return;
  if (operation === "workspace.select") {
    store.workspacePath = result.workspacePath;
    if (store.host) store.host.workspaceName = result.workspacePath?.split(/[\\/]/).filter(Boolean).at(-1) ?? null;
    renderAll();
    toast(`Workspace selected: ${result.workspacePath}`);
    return;
  }
  if (operation === "thread.create") {
    const thread = applyLocalSnapshot(store, result.snapshot, result);
    if (thread) {
      if (store.localDraft) thread.draft = store.localDraft;
      store.localDraft = "";
      store.selectedKey = thread.key;
      store.gatewayUnavailable = false;
      renderAll();
      els.composerInput.value = thread.draft ?? "";
      els.composerInput.focus({ preventScroll: true });
      saveWorkspaceState();
    }
    return;
  }

  const key = localThreadKey(payload.threadKey);
  const thread = store.threadsById.get(key);
  if (!thread) return;
  store.gatewayUnavailable = false;
  if (operation === "turn.send") {
    applyLocalProjection(thread, result.submission?.projection ?? result.projection);
    const currentText = store.selectedKey === key ? els.composerInput.value.trim() : thread.draft;
    if (currentText === payload.prompt) {
      thread.draft = "";
      if (store.selectedKey === key) {
        els.composerInput.value = "";
        autoresize();
      }
      saveWorkspaceState();
    }
    renderAll();
    announceProjectionTransition(thread.title, result.submission?.projection ?? result.projection);
    const submission = result.submission;
    if (submission) {
      if (submission.nativeTurnId) thread.activeNativeTurnId = submission.nativeTurnId;
      void loadLocalThread(key, { announceCompletion: true }).then(() =>
        startLocalPolling(key, submission.nativeTurnId, submission.startCursor));
    }
    return;
  }

  applyLocalProjection(thread, result.projection);
  renderAll();
  if (operation === "review.settle") {
    if (result.receipt?.outcome === "applied" || result.receipt?.outcome === "replayed") {
      if (thread.instance?.capabilities?.some((item) => item.capability === "undo_settlement")) showUndoChip(thread);
      announceProjectionTransition(thread.title, result.projection);
      document.querySelector(".undo-chip")?.focus();
    }
  } else if (operation === "decision.resolve") {
    void loadLocalThread(key);
    announceProjectionTransition(thread.title, result.projection);
  } else if (operation === "review.undo") {
    toast("Settlement undone — the result is back in Needs attention");
    announceProjectionTransition(thread.title, result.projection);
  } else if (operation === "turn.interrupt") {
    if (thread.activeNativeTurnId === payload.nativeTurnId) thread.activeNativeTurnId = null;
    thread.activeWorkRunning = false;
    thread.reason = "Stopped";
    if (!thread.messages.some((message) => message.kind === "note" && message.text === "Stopped"))
      thread.messages.push({ kind: "note", text: "Stopped" });
    if (!result.projection) {
      thread.lifecycle = "attention";
      thread.attentionReason = "decision";
      thread.pendingDecision = null;
    }
    renderAll();
    toast(result.reason ?? result.receipt?.reasonDetail ?? "Stop acknowledged by the local host.");
  }
}

function announceProjectionTransition(title, projection) {
  if (projection?.group === "working") announceTransition(title, "t1-working");
  else if (projection?.group === "settled") announceTransition(title, "t3-settled");
  else if (projection?.group === "needs_attention" && projection.attentionReason === "ready_for_review")
    announceTransition(title, "t2-ready");
}

async function runLocalMutation(operation, payload, requestId = localRequestId()) {
  if (!gatewayClient) throw new Error("The local bridge is unavailable.");
  const entry = { id: requestId, operation, payload: { ...payload } };
  pendingLocalMutations.set(requestId, entry);
  try {
    await gatewayClient.ready;
    const result = await gatewayClient.request(operation, payload, { requestId });
    pendingLocalMutations.delete(requestId);
    await applyLiveMutation(operation, payload, result);
    return result;
  } catch (error) {
    if (!error.uncertain) pendingLocalMutations.delete(requestId);
    const unavailable = Boolean(error.uncertain) || !error.result || error.result.status === "unavailable";
    setGatewayUnavailable(unavailable);
    if (error.result?.status === "stale_target") {
      toast("The thread changed — its current review state was kept.");
      void loadLocalThread(localThreadKey(payload.threadKey));
    } else if (!error.uncertain) {
      toast(error.result?.reason ?? error.message ?? "The local operation was refused.");
    }
    throw error;
  }
}

async function retryLocalMutation(requestId) {
  const entry = pendingLocalMutations.get(requestId);
  if (!entry || !gatewayClient) return null;
  try {
    const result = await gatewayClient.retry(requestId);
    pendingLocalMutations.delete(requestId);
    await applyLiveMutation(entry.operation, entry.payload, result);
    if (pendingCreate?.id === requestId) pendingCreate = null;
    return result;
  } catch (error) {
    if (!error.uncertain) pendingLocalMutations.delete(requestId);
    setGatewayUnavailable(true);
    throw error;
  }
}

async function createLocalThread() {
  if (pendingCreate) {
    if (gatewayClient?.uncertain.has(pendingCreate.id)) return retryLocalMutation(pendingCreate.id);
    return pendingCreate.promise;
  }
  const pending = { id: localRequestId(), promise: null };
  pendingCreate = pending;
  pending.promise = runLocalMutation("thread.create", {
    routeId: store.selectedRouteId ?? undefined,
    modelId: store.selectedModelId ?? undefined,
  }, pending.id)
    .then((result) => {
      if (pendingCreate === pending) pendingCreate = null;
      return result;
    })
    .catch((error) => {
      if (!error.uncertain && pendingCreate === pending) pendingCreate = null;
      throw error;
    });
  return pending.promise;
}

async function loadLocalThread(key, { announceCompletion = false } = {}) {
  const before = store?.threadsById.get(key);
  const hadPendingReview = before?.pendingReview === true;
  const [environmentId, ...localIdParts] = key.split("/");
  const threadKey = before?.threadKey ?? (localIdParts.length > 0
    ? { environmentId, localThreadId: localIdParts.join("/") } : null);
  const result = await requestLocalRead("thread.get", { threadKey });
  const thread = applyLocalSnapshot(store, result.snapshot, result);
  if (!thread) return null;
  if (store.selectedKey === key) {
    renderAll();
    const scrollTop = threadScroll.get(key);
    if (Number.isFinite(scrollTop)) els.transcript.scrollTop = scrollTop;
  }
  if (announceCompletion && !hadPendingReview && thread.pendingReview &&
      thread.announcedCompletionId !== thread.latestRootCompletionId) {
    thread.announcedCompletionId = thread.latestRootCompletionId;
    announceTransition(thread.title, "t2-ready");
  }
  return thread;
}

async function startLocalPolling(key, nativeTurnId, afterSequence) {
  const pollKey = `${key}:${nativeTurnId}`;
  if (activePolls.has(pollKey)) return activePolls.get(pollKey);
  const loop = (async () => {
    let cursor = afterSequence;
    while (store?.localMode && !gatewayClient?.disposed) {
      const activeThread = store.threadsById.get(key);
      if (activeThread && activeThread.activeNativeTurnId !== nativeTurnId) break;
      try {
        const result = await requestLocalRead("turn.poll", {
          threadKey: store.threadsById.get(key)?.threadKey ?? {
            environmentId: key.split("/")[0], localThreadId: key.split("/")[1],
          }, nativeTurnId, afterSequence: cursor, pageSize: 8,
        });
        const page = result.poll;
        if (!page) break;
        const thread = store.threadsById.get(key);
        const hadPendingReview = thread?.pendingReview === true;
        const updated = applyLocalPollPage(store, page);
        if (!updated) break;
        cursor = page.nextCursor;
        if (store.selectedKey === key) renderAll();
        if (updated.pendingReview && !hadPendingReview &&
            updated.announcedCompletionId !== updated.latestRootCompletionId) {
          updated.announcedCompletionId = updated.latestRootCompletionId;
          announceTransition(updated.title, "t2-ready");
        }
        if (page.done) break;
        if (!page.events?.length && !page.hasMore) await new Promise((resolve) => setTimeout(resolve, 100));
      } catch (error) {
        if (error.result?.status === "resync_required" || error.result?.status === "out_of_range") {
          const snapshot = await loadLocalThread(key, { announceCompletion: true });
          if (!snapshot) break;
          cursor = snapshot.cursor;
          continue;
        }
        break;
      }
    }
  })().finally(() => activePolls.delete(pollKey));
  activePolls.set(pollKey, loop);
  return loop;
}

async function refreshLocalWorld({ restore = false } = {}) {
  // Routes are a first-class live capability response, not inferred from a fixture.
  void gatewayClient.request("routes.list").then((routes) => {
    if (!store?.localMode) return;
    applyLocalList(store, routes);
    renderAll();
  }).catch(() => {});
  const result = await requestLocalRead("thread.list");
  const selectedKey = store.selectedKey;
  applyLocalList(store, result);
  if (selectedKey && store.threadsById.has(selectedKey)) store.selectedKey = selectedKey;
  else if (restore) restoreWorkspaceState();
  if (!store.selectedKey) {
    const first = result.sidebar?.needsAttention?.[0] ?? result.sidebar?.working?.[0] ?? result.sidebar?.settled?.[0];
    if (first) store.selectedKey = localThreadKey(first.threadKey);
  }
  if (store.selectedKey) {
    const thread = await loadLocalThread(store.selectedKey, { announceCompletion: false });
    if (thread?.activeNativeTurnId) {
      const submitted = thread.events.find((event) => event.eventKind === "turn_submitted" && event.nativeTurnId === thread.activeNativeTurnId);
      void startLocalPolling(thread.key, thread.activeNativeTurnId, Math.max(0, (submitted?.sequence ?? 1) - 1));
    }
  } else {
    renderAll();
  }
  store.gatewayUnavailable = false;
  renderAll();
  return result;
}

async function retryLocalConnection() {
  if (!store?.localMode || !gatewayClient) return;
  try {
    for (const id of [...pendingLocalMutations.keys()]) {
      if (gatewayClient.uncertain.has(id)) await retryLocalMutation(id);
    }
    await refreshLocalWorld();
  } catch {
    setGatewayUnavailable(true);
    toast("Still reconnecting to the local host.");
  }
}

/* ============================ hover card ============================ */

let hoverCardEl = null;
let hoverHideTimer = null;

function hideHoverCard(immediate = false) {
  if (hoverHideTimer) { window.clearTimeout(hoverHideTimer); hoverHideTimer = null; }
  if (!hoverCardEl) return;
  if (immediate) { hoverCardEl.remove(); hoverCardEl = null; return; }
  hoverHideTimer = window.setTimeout(() => { hoverCardEl?.remove(); hoverCardEl = null; }, 150);
}

function showHoverCard(thread, anchor) {
  hideHoverCard(true);
  const card = document.createElement("div");
  card.className = "hover-card show";
  card.setAttribute("role", "presentation");
  const device = document.createElement("div");
  device.className = "hc-device";
  device.textContent = thread.hostLabel;
  if (thread.isCurrentDevice) {
    const badge = document.createElement("span");
    badge.className = "hc-this-device";
    badge.textContent = "This device";
    device.appendChild(badge);
  }
  card.appendChild(device);

  const grid = document.createElement("dl");
  grid.className = "hc-grid";
  const addRow = (term, value, mono = false) => {
    const dt = document.createElement("dt");
    dt.textContent = term;
    const dd = document.createElement("dd");
    if (mono) dd.className = "mono";
    dd.textContent = value;
    dd.title = value;
    grid.append(dt, dd);
  };
  addRow("Workspace", workspaceDisplayName(thread));
  const modelDisplay = thread.instance?.models?.find((m) => m.modelId === thread.modelId)?.displayName ?? thread.modelId ?? "—";
  addRow("Harness", `${store.localMode ? (thread.instance?.displayName ?? store.route?.displayName ?? "Unavailable") : harnessName(thread.harnessKind)} · ${modelDisplay}`);
  const status = thread.connection === "offline"
    ? `Offline · last seen ${shortTime(thread.lastSeenAt)}`
    : thread.connection === "reconnecting" ? "Reconnecting…" : "Online";
  addRow("Status", status);
  // Technical identifiers live in details only (references-c1 §3).
  addRow("Thread", `${thread.threadKey.environmentId} · ${thread.threadKey.localThreadId}`, true);
  if (thread.segment?.nativeSessionId) addRow("Native", `${thread.segment.nativeSessionId}`, true);
  card.appendChild(grid);

  document.body.appendChild(card);
  const rect = anchor.getBoundingClientRect();
  const cardRect = card.getBoundingClientRect();
  let top = rect.top;
  let left = rect.right + 8;
  if (left + cardRect.width > window.innerWidth - 8) left = rect.left - cardRect.width - 8;
  if (left < 8) left = 8;
  if (top + cardRect.height > window.innerHeight - 8) top = window.innerHeight - cardRect.height - 8;
  if (top < 8) top = 8;
  card.style.top = `${top}px`;
  card.style.left = `${left}px`;
  hoverCardEl = card;
}

function workspaceDisplayName(thread) {
  if (store?.localMode)
    return thread?.host?.workspaceName ?? store.host?.workspaceName ?? "No workspace selected";
  return thread?.workspacePath?.replaceAll("\\", "/").split("/").filter(Boolean).pop() ?? "—";
}

/* ============================ rail rendering ============================ */

function threadMatchesSearch(thread, query) {
  if (!query) return true;
  const haystack = `${thread.title} ${reasonLineOf(thread)} ${thread.hostLabel}`.toLowerCase();
  return haystack.includes(query);
}

function renderRail() {
  const query = els.railSearch.value.trim().toLowerCase();
  const grouped = { attention: [], working: [], settled: [] };
  for (const thread of store.threadsById.values()) {
    if (threadMatchesSearch(thread, query)) grouped[sectionOf(thread)].push(thread);
  }
  // Settled: most recent first (cursor as the stable stand-in for recency).
  grouped.settled.sort((a, b) => (b.cursor ?? 0) - (a.cursor ?? 0));
  grouped.attention.sort((a, b) => (b.cursor ?? 0) - (a.cursor ?? 0));

  const preserveFocus = document.activeElement;
  const hadFocusRow = preserveFocus?.closest?.(".row")?.dataset?.key ?? null;

  for (const section of ["attention", "working", "settled"]) {
    const list = els.rows[section];
    list.textContent = "";
    for (const thread of grouped[section]) {
      list.appendChild(renderRow(thread));
    }
    els.counts[section].textContent = String(grouped[section].length);
    els.counts[section].setAttribute("aria-label", `${grouped[section].length} threads`);
  }
  els.emptyAttention.hidden = grouped.attention.length !== 0;

  if (hadFocusRow) {
    const again = document.querySelector(`.row[data-key="${CSS.escape(hadFocusRow)}"]`);
    if (again) again.focus();
    else if (preserveFocus instanceof HTMLElement && preserveFocus.id) preserveFocus.focus();
  }
}

function renderRow(thread) {
  const selected = thread.key === store.selectedKey;
  const li = document.createElement("li");
  li.className = "row";
  li.dataset.key = thread.key;
  li.tabIndex = selected ? 0 : -1;
  if (selected) li.setAttribute("aria-current", "page");

  const working = thread.lifecycle === "working";
  const attention = thread.lifecycle === "attention";
  const dotClass = attention ? "dot-accent" : working ? (thread.connection === "offline" ? "dot-muted" : "dot-pulse") : "dot-muted";
  const sectionName = sectionOf(thread) === "attention" ? "Needs attention" : sectionOf(thread) === "working" ? "Working" : "Settled";
  // U1 §6 row semantics: one element announces title, reason, host, section.
  li.setAttribute("aria-label", `${thread.title}, ${reasonLineOf(thread)}, ${thread.hostLabel}, ${sectionName}`);

  const main = document.createElement("div");
  main.className = "row-main";
  const dot = document.createElement("span");
  dot.className = `status-dot ${dotClass}`;
  dot.setAttribute("aria-hidden", "true");
  const title = document.createElement("span");
  title.className = "row-title";
  title.textContent = thread.title;
  main.append(dot, title);
  li.appendChild(main);

  const reason = document.createElement("div");
  reason.className = "row-reason";
  const reasonText = document.createElement("span");
  reasonText.textContent = reasonLineOf(thread);
  reason.appendChild(reasonText);
  li.appendChild(reason);

  // Touch/keyboard thread-details affordance (narrow mode: the hover-card route).
  const details = document.createElement("button");
  details.type = "button";
  details.className = "row-details-btn";
  details.setAttribute("aria-label", `Thread details for ${thread.title}`);
  details.innerHTML = '<svg viewBox="0 0 16 16" width="14" height="14" aria-hidden="true"><circle cx="8" cy="3.5" r="1.2" fill="currentColor"/><circle cx="8" cy="8" r="1.2" fill="currentColor"/><circle cx="8" cy="12.5" r="1.2" fill="currentColor"/></svg>';
  details.addEventListener("click", (event) => {
    event.stopPropagation();
    showHoverCard(thread, details);
    window.setTimeout(() => hideHoverCard(), 2600);
  });
  li.appendChild(details);

  li.addEventListener("click", () => selectThread(thread.key));
  li.addEventListener("keydown", (event) => railRowKeyDown(event, thread));

  // Hover card on hover (same content and position logic as focus, §3).
  li.addEventListener("pointerenter", () => showHoverCard(thread, li));
  li.addEventListener("pointerleave", () => hideHoverCard());
  li.addEventListener("focusin", () => showHoverCard(thread, li));
  li.addEventListener("focusout", () => hideHoverCard());

  return li;
}

function selectThread(key) {
  store.selectedKey = key;
  const thread = store.threadsById.get(key);
  // Closing the rail drawer in narrow mode when a row is chosen.
  closeRailDrawer();
  renderAll();
  saveWorkspaceState();
  // U1 §4: selecting a thread puts focus at the transcript (last-read region), not the composer.
  els.transcript.focus({ preventScroll: true });
  els.transcript.scrollTop = threadScroll.get(key) ?? els.transcript.scrollHeight;
  if (thread?.pendingDecision && els.transcript.scrollHeight > els.transcript.clientHeight) {
    els.transcript.scrollTop = els.transcript.scrollHeight;
  }
  if (store.localMode) {
    void loadLocalThread(key).then((snapshot) => {
      if (snapshot?.activeNativeTurnId) {
        const submitted = snapshot.events.find((event) => event.eventKind === "turn_submitted" && event.nativeTurnId === snapshot.activeNativeTurnId);
        void startLocalPolling(key, snapshot.activeNativeTurnId, Math.max(0, (submitted?.sequence ?? 1) - 1));
      }
    }).catch(() => setGatewayUnavailable(true));
  }
}

/* ============================ transcript ============================ */

function iconFile() {
  return '<svg viewBox="0 0 16 16" width="16" height="16" aria-hidden="true"><path d="M4 1.5h5.5L13 5v9.5H4z" stroke="currentColor" stroke-width="1.3" fill="none" stroke-linejoin="round"/><path d="M9.5 1.5V5H13" stroke="currentColor" stroke-width="1.3" fill="none" stroke-linejoin="round"/></svg>';
}

function iconCopy() {
  return '<svg viewBox="0 0 16 16" width="15" height="15" aria-hidden="true"><rect x="5.5" y="5.5" width="8" height="8" rx="1.5" stroke="currentColor" stroke-width="1.3" fill="none"/><path d="M10.5 5.5V3.5a1.5 1.5 0 00-1.5-1.5H4A1.5 1.5 0 002.5 3.5v5A1.5 1.5 0 004 10h1.5" stroke="currentColor" stroke-width="1.3" fill="none"/></svg>';
}

function iconDots() {
  return '<svg viewBox="0 0 16 16" width="15" height="15" aria-hidden="true"><circle cx="3" cy="8" r="1.3" fill="currentColor"/><circle cx="8" cy="8" r="1.3" fill="currentColor"/><circle cx="13" cy="8" r="1.3" fill="currentColor"/></svg>';
}

function renderTranscript() {
  if (renderedThreadKey) threadScroll.set(renderedThreadKey, els.transcript.scrollTop);
  const thread = store.threadsById.get(store.selectedKey);
  renderedThreadKey = thread?.key ?? null;

  els.title.textContent = thread ? thread.title : "Frankenstein Harness";
  els.title.title = thread?.title ?? "";

  if (!thread) {
    renderEmptyState();
    jumpController.onScroll();
    return;
  }

  const column = document.createElement("div");
  column.className = "t-column";
  els.transcript.textContent = "";
  els.transcript.appendChild(column);

  for (const message of thread.messages) {
    column.appendChild(renderMessage(message));
  }
  if (thread.lifecycle === "working") column.lastElementChild?.setAttribute("data-ch-live-tail", "");

  // Question / approval card (states.md §4).
  if (thread.pendingDecision) {
    column.appendChild(renderDecisionCard(thread));
  }

  // Review result block (states.md §5).
  if (thread.lifecycle === "attention" && thread.attentionReason === "ready_for_review" && thread.completion) {
    column.appendChild(renderResultBlock(thread));
  }

  // Settled note (T3 sub-state).
  if (thread.lifecycle === "settled" && thread.reviewedCompletionId) {
    const note = document.createElement("div");
    note.className = "settle-note";
    const label = document.createElement("span");
    label.className = "settled-label";
    label.textContent = `Reviewed · Settled · completion ${thread.reviewedCompletionId}`;
    note.appendChild(label);
    const completionId = thread.reviewedCompletionId;
    if (!store.localMode && thread.completion?.completionId === completionId) {
      const reopen = document.createElement("button");
      reopen.type = "button";
      reopen.className = "btn outline small reopen-review";
      reopen.textContent = "Reopen review";
      reopen.addEventListener("click", () => doRecoverReview(thread.key, completionId));
      note.append(reopen, renderOverflowButton(thread, completionId));
    }
    column.appendChild(note);
  }

  renderProgressLine(thread);
  renderComposerState(thread);
  updateRecipientLine(thread);
  updateBanner(thread);
  updateHeaderChips(thread);
  jumpController.onContentInserted({ pxAboveAnchor: 0 });
}

function renderMessage(message) {
  if (message.kind === "divider") {
    const div = document.createElement("div");
    div.className = "divider";
    div.textContent = message.text;
    return div;
  }
  if (message.kind === "note") {
    const p = document.createElement("p");
    p.className = "msg assistant";
    p.style.color = "var(--ch-text-secondary)";
    p.style.fontSize = "var(--ch-fs-caption)";
    p.style.lineHeight = "var(--ch-lh-caption)";
    p.textContent = message.text;
    return p;
  }
  if (message.kind === "user") {
    const wrap = document.createElement("div");
    wrap.className = "msg user";
    const bubble = document.createElement("div");
    bubble.className = "bubble";
    bubble.textContent = message.text;
    wrap.appendChild(bubble);
    return wrap;
  }
  if (message.kind === "stream") {
    const wrap = document.createElement("div");
    wrap.className = "msg assistant";
    const p = document.createElement("p");
    p.textContent = message.text;
    const caret = document.createElement("span");
    caret.className = "stream-caret";
    caret.textContent = " ▍";
    caret.setAttribute("aria-hidden", "true");
    p.appendChild(caret);
    wrap.appendChild(p);
    return wrap;
  }
  const wrap = document.createElement("div");
  wrap.className = "msg assistant";
  const p = document.createElement("p");
  p.textContent = message.text;
  wrap.appendChild(p);
  return wrap;
}

function renderDecisionCard(thread) {
  const decision = thread.pendingDecision;
  const card = document.createElement("div");
  card.className = "question-card";
  card.setAttribute("role", "group");
  card.setAttribute("aria-label", decision.kind === "approval" ? "Approval needed" : "Question");

  const label = document.createElement("div");
  label.className = "question-label";
  label.textContent = decision.kind === "approval" ? "Approval needed" : decision.kind === "question" ? "Question" : "Decision needed";
  card.appendChild(label);

  const text = document.createElement("p");
  text.className = "question-text";
  text.innerHTML = "";
  // Render the question with inline code formatting for backticked spans.
  const parts = String(decision.question).split("`");
  for (let i = 0; i < parts.length; i++) {
    if (i % 2 === 1) {
      const code = document.createElement("code");
      code.textContent = parts[i];
      text.appendChild(code);
    } else if (parts[i]) {
      text.appendChild(document.createTextNode(parts[i]));
    }
  }
  card.appendChild(text);

  const device = document.createElement("p");
  device.className = "question-device";
  device.textContent = `on ${thread.hostLabel}`;
  card.appendChild(device);

  if (decision.kind !== "question") {
    const actions = document.createElement("div");
    actions.className = "question-actions";
    const approve = document.createElement("button");
    approve.type = "button";
    approve.className = "btn primary";
    approve.textContent = decision.verb ?? "Approve";
    approve.addEventListener("click", () => resolveDecision(thread, true));
    const decline = document.createElement("button");
    decline.type = "button";
    decline.className = "btn outline";
    decline.textContent = decision.declineVerb ?? "Deny";
    decline.addEventListener("click", () => resolveDecision(thread, false));
    actions.append(approve, decline);
    card.appendChild(actions);
  } else {
    const hint = document.createElement("p");
    hint.className = "question-device";
    hint.textContent = "Answer below — the reply goes to the asking harness.";
    card.appendChild(hint);
  }
  return card;
}

function renderResultBlock(thread) {
  const block = document.createElement("div");
  block.className = "result-block";

  const heading = document.createElement("h2");
  heading.className = "completion-heading";
  heading.textContent = thread.completion.heading ?? "The result is ready.";
  block.appendChild(heading);

  const body = document.createElement("p");
  body.textContent = thread.completion.summary ?? "";
  body.style.margin = "0";
  block.appendChild(body);

  if (thread.completion.artifact) {
    const artifact = thread.completion.artifact;
    const row = document.createElement("div");
    row.className = "artifact-row";
    const pill = document.createElement("button");
    pill.type = "button";
    pill.className = "artifact-pill";
    pill.setAttribute("aria-label", `Open artifact ${artifact.name}`);
    const icon = document.createElement("span");
    icon.setAttribute("aria-hidden", "true");
    icon.innerHTML = iconFile();
    const name = document.createElement("span");
    name.textContent = artifact.name;
    const meta = document.createElement("span");
    meta.className = "artifact-meta";
    meta.textContent = artifact.meta ?? "";
    pill.append(icon, name, meta);
    row.appendChild(pill);
    block.appendChild(row);
  }

  const actions = document.createElement("div");
  actions.className = "action-row";

  const settle = document.createElement("button");
  settle.type = "button";
  settle.className = "btn primary";
  settle.id = "settle-btn";
  settle.textContent = "Mark reviewed & settle";
  settle.setAttribute("aria-keyshortcuts", "Control+Shift+S");
  settle.addEventListener("click", () => doSettle(thread));
  actions.appendChild(settle);

  const request = document.createElement("button");
  request.type = "button";
  request.className = "btn outline";
  request.textContent = "Request changes";
  request.addEventListener("click", () => {
    const input = els.composerInput;
    input.focus();
    toast("Describe the change, then send — it resumes the thread");
  });
  actions.appendChild(request);

  const quiet = document.createElement("div");
  quiet.className = "quiet-cluster";
  const copy = document.createElement("button");
  copy.type = "button";
  copy.className = "icon-btn";
  copy.setAttribute("aria-label", "Copy result");
  copy.setAttribute("aria-keyshortcuts", "Control+Shift+C");
  copy.innerHTML = iconCopy();
  copy.addEventListener("click", () => {
    navigator.clipboard?.writeText(thread.completion.summary ?? "").then(() => toast("Result copied"), () => toast("Copy blocked by the system"));
  });
  quiet.append(copy, renderOverflowButton(thread));
  actions.appendChild(quiet);

  block.appendChild(actions);
  return block;
}

function renderOverflowButton(thread, recoveryCompletionId) {
  const overflow = document.createElement("button");
  overflow.type = "button";
  overflow.className = "icon-btn";
  overflow.setAttribute("aria-label", "More actions");
  overflow.setAttribute("aria-haspopup", "menu");
  overflow.innerHTML = iconDots();
  overflow.addEventListener("click", (event) => openOverflowMenu(thread, event.currentTarget, recoveryCompletionId));
  return overflow;
}

function openOverflowMenu(thread, anchor, recoveryCompletionId) {
  const items = [
    { label: "Copy transcript", action: () => navigator.clipboard?.writeText(thread.messages.map((m) => m.text ?? "").join("\n")).then(() => toast("Transcript copied"), () => {}) },
    { label: "Copy thread key", action: () => navigator.clipboard?.writeText(thread.key).then(() => toast("Thread key copied"), () => {}) },
  ];
  if (!store.localMode) {
    items.push(recoveryCompletionId
      ? { label: "Reopen review", action: () => doRecoverReview(thread.key, recoveryCompletionId) }
      : { label: "Open file location", action: () => toast("Demo: file location is not wired in the fixture client") });
  }
  openMenu(anchor, "Thread options", items);
}

function renderEmptyState() {
  els.transcript.textContent = "";
  const column = document.createElement("div");
  column.className = "t-column empty-state";
  const glyph = document.createElement("div");
  glyph.className = "empty-glyph";
  glyph.setAttribute("aria-hidden", "true");
  glyph.innerHTML = '<svg viewBox="0 0 48 48" width="48" height="48" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round"><rect x="8" y="10" width="32" height="24" rx="3"/><path d="M8 18h32M14 40h20M24 34v6"/><path d="M16 25h8M16 29h14"/></svg>';
  const heading = document.createElement("h1");
  heading.className = "empty-heading";
  heading.textContent = "What should we work on?";
  const sub = document.createElement("p");
  sub.className = "empty-sub";
  sub.textContent = "Start a task — it will appear here when it needs you.";
  column.append(glyph, heading, sub);
  els.transcript.appendChild(column);

  els.progressLine.hidden = true;
  els.banner.hidden = true;
  els.jumpLatest.hidden = true;
  renderComposerState(null);
  updateRecipientLine(null);
  updateHeaderChips(null);
  updateBanner(null);
  // states.md §2: focus lands on the composer on first paint; empty-state copy is above it.
}

function renderProgressLine(thread) {
  const active = thread ? (thread.activeWorkRunning ?? thread.lifecycle === "working") : false;
  const running = active && thread.connection !== "offline" && thread.connection !== "reconnecting";
  els.progressLine.hidden = !running;
  els.stopBtn.hidden = !running;
  if (running) {
    els.progressText.textContent = thread.streamProgress ?? thread.reason ?? "Working…";
    const interruptUnavailable = thread.instance?.capabilities?.some(
      (c) => c.capability === "interrupt" && c.status === "unavailable") ?? false;
    const missingTurnId = store.localMode && !(thread.activeNativeTurnId || thread.segment?.nativeTurnId);
    els.stopBtn.disabled = interruptUnavailable || missingTurnId;
    els.stopBtn.title = interruptUnavailable
      ? reasonToText(thread.instance?.capabilities?.find((c) => c.capability === "interrupt")?.reason ?? "")
      : missingTurnId
        ? "Waiting for turn identifier…"
        : "Stop the current run";
  }
}

function renderComposerState(thread) {
  const offline = thread?.connection === "offline" || thread?.connection === "reconnecting";
  const unavailable = store?.localMode && store.route?.harnessKind === "unavailable";
  els.sendBtn.disabled = offline || unavailable;
  els.composerStatus.hidden = !(offline || unavailable);
  els.composerStatus.textContent = offline
    ? `${thread?.hostLabel ?? "Host"} is offline — you can keep drafting`
    : unavailable ? "No harness is available. Sending is disabled." : "";
  els.composerInput.placeholder = "Reply to this thread…";
  els.composerInput.disabled = false; // draft stays editable (states.md §6)
  // No aria-disabled on the form: it inherits to every descendant in the
  // accessibility tree. Send carries the offline gate; the draft stays usable.
  els.composerInput.value = thread?.draft ?? "";
  if (!thread && store.localMode) els.composerInput.value = store.localDraft ?? "";
  autoresize();
}

function updateRecipientLine(thread) {
  // Recipient is visible before sending (references-c1 §5). Default target is
  // the planner route; answering a question pre-targets the asking harness.
  let target = store.localMode ? (store.route?.displayName ?? "Unavailable") : "planner";
  let routeTail = store.localMode
    ? `${store.route?.displayName ?? "Unavailable"} · ${store.route?.modelDisplayName ?? "No model available"} · ${store.host?.displayLabel ?? "This device"}`
    : "Codex · Codex Standard · Studio PC";
  if (thread) {
    const modelDisplay = thread.instance?.models?.find((m) => m.modelId === thread.modelId)?.displayName ??
      (store.localMode ? store.route?.modelDisplayName : thread.modelId) ?? "No model available";
    const harnessDisplay = store.localMode
      ? (thread.instance?.displayName ?? store.route?.displayName ?? "Unavailable")
      : harnessName(thread.harnessKind);
    target = store.localMode
      ? harnessDisplay
      : thread.pendingDecision?.kind === "question" ? harnessDisplay : "planner";
    routeTail = `${harnessDisplay} · ${modelDisplay} · ${thread.hostLabel}`;
  }
  els.recipientTarget.textContent = target;
  // The adjacent @ chip names the recipient; keep the route details concise
  // enough to wrap cleanly at phone width.
  els.recipientRoute.textContent = `${routeTail}${offlineSuffix(thread)}`;
}

function offlineSuffix(thread) {
  return thread && (thread.connection === "offline" || thread.connection === "reconnecting")
    ? " · offline: will queue when reconnected"
    : "";
}

function updateBanner(thread) {
  const gatewayUnavailable = store?.localMode && store.gatewayUnavailable;
  const disconnected = gatewayUnavailable || (thread && (thread.connection === "offline" || thread.connection === "reconnecting"));
  els.banner.hidden = !disconnected;
  if (disconnected) {
    els.bannerText.textContent = gatewayUnavailable ? "Reconnecting to this device…" : `Reconnecting to ${thread.hostLabel}…`;
    els.bannerMeta.textContent = `· Last confirmed ${shortTime(thread?.lastSeenAt) || "just now"}`;
  }
}

function updateHeaderChips(thread) {
  const instance = thread?.instance ?? (store.localMode
    ? [...store.instances.values()][0]
    : store.instances.get("inst-codex-studio"));
  const selectedCapability = store.localMode ? store.routes?.find((route) => route.id === store.selectedRouteId) : null;
  const selectedModel = selectedCapability?.models?.find((item) => item.modelId === (store.selectedModelId ?? thread?.modelId))
    ?? selectedCapability?.models?.find((item) => item.isDefault) ?? selectedCapability?.models?.[0];
  const model = store.localMode ? selectedModel
    : instance?.models?.find((m) => m.modelId === (thread?.modelId ?? instance?.models?.find((m) => m.isDefault)?.modelId));
  const displayName = store.localMode
    ? (selectedCapability?.label ?? store.route?.displayName ?? instance?.displayName ?? "Unavailable")
    : harnessName(instance?.harnessKind ?? "codex");
  els.harnessLabel.textContent = displayName;
  els.modelLabel.textContent = model?.displayName ?? "—";
  els.harnessPicker.setAttribute("aria-label", `Harness: ${displayName}${store.localMode ? "" : ", change harness"}`);
  els.modelPicker.setAttribute(
    "aria-label",
    `Model: ${model?.displayName ?? "unknown"}${model?.availability === "unavailable" ? ", unavailable" : ""}, change model`);
  els.harnessPicker.disabled = store.localMode ? !store.routes?.length : false;
  els.modelPicker.disabled = store.localMode ? !selectedCapability?.available || !selectedCapability?.models?.length : false;
}

function updateWorkspaceSwitcher(thread) {
  const workspaceName = store.localMode
    ? (store.workspacePath?.split(/[\\/]/).filter(Boolean).at(-1) ?? thread?.host?.workspaceName ?? store.host?.workspaceName ?? "No workspace selected")
    : "Acme Studio";
  els.workspaceName.textContent = workspaceName;
  els.workspaceSwitcher.setAttribute("aria-label", `Workspace: ${workspaceName}${store.localMode ? "" : ", switch workspace"}`);
}

/* ============================ review actions ============================ */

function doRecoverReview(key, completionId) {
  const recovery = transitionRecoverReview(store, key, completionId);
  if (!recovery.accepted) {
    toast(recovery.reason === "newer_decision" ? "Resolve the newer decision before reopening review" : "This result can no longer be reopened");
    return;
  }
  if (document.querySelector(".undo-chip")?.dataset.key === key) clearUndoChip();
  renderAll();
  if (store.selectedKey === key) els.transcript.focus({ preventScroll: true });
  announceTransition(store.threadsById.get(key).title, "t2-ready");
}

function doSettle(thread) {
  if (store.localMode) {
    if (!thread.completion?.completionId) return;
    void runLocalMutation("review.settle", {
      threadKey: thread.threadKey,
      completionId: thread.completion.completionId,
    }).catch(() => {});
    return;
  }
  const result = transitionSettle(store, thread.key, thread.completion.completionId);
  if (result.stale) {
    toast("Older result — the newer review stays pending");
    return;
  }
  if (!result.accepted) {
    toast("Nothing pending to settle");
    return;
  }
  renderAll();
  showUndoChip(thread);
  // U1 §4: settle is the one deliberate focus move — focus lands on Undo.
  const undo = document.querySelector(".undo-chip");
  undo?.focus();
  // U1: announce (T3).
  announceTransition(thread.title, "t3-settled");
}

/* Transient Undo affordance (references-n1/U1, M4-16): the primary slot offers
   Undo for a short window; the Settled section keeps the persistent recovery. */
let undoChipTimer = null;
function showUndoChip(thread) {
  clearUndoChip();
  const chip = document.createElement("button");
  chip.className = "undo-chip";
  chip.type = "button";
  chip.dataset.key = thread.key;
  chip.setAttribute("aria-label", `Undo settle of ${thread.title}`);
  chip.textContent = "Undo";
  chip.addEventListener("click", () => {
    const key = chip.dataset.key;
    const target = store.threadsById.get(key);
    clearUndoChip();
    if (!target) return;
    if (store.localMode) {
      const settlementId = target.activeSettlementId;
      const completionId = target.reviewedCompletionId ?? target.latestRootCompletionId;
      if (!settlementId || !completionId) return;
      void runLocalMutation("review.undo", {
        threadKey: target.threadKey, settlementId, completionId,
      }).catch(() => {});
      return;
    }
    const undo = transitionUndoSettle(store, key);
    if (undo.accepted === false) {
      const message = undo.reason === "newer_decision"
        ? "Resolve the newer decision before undoing settlement"
        : undo.stale ? "A newer completion exists — the settlement stays" : "This settlement can no longer be undone";
      toast(message);
      return;
    }
    renderAll();
    toast("Settlement undone — the result is back in Needs attention");
    announceTransition(target.title, "t2-ready");
  });
  els.composerZone.prepend(chip);
  undoChipTimer = setTimeout(clearUndoChip, 15000);
}

function clearUndoChip() {
  if (undoChipTimer) { clearTimeout(undoChipTimer); undoChipTimer = null; }
  document.querySelector(".undo-chip")?.remove();
}

function resolveDecision(thread, approve) {
  if (store.localMode) {
    const decisionId = thread.pendingDecision?.decisionId;
    if (!decisionId) return;
    void runLocalMutation("decision.resolve", {
      threadKey: thread.threadKey, decisionId, approved: approve,
    }).catch(() => {});
    return;
  }
  transitionResolveDecision(store, thread.key, approve);
  renderAll();
  // U1: announce the resulting working state briefly.
  if (approve) announceTransition(thread.title, "t1-working");
}

/* ============================ composer ============================ */

function autoresize() {
  const input = els.composerInput;
  input.style.height = "auto";
  const maxHeight = Number.parseFloat(getComputedStyle(input).maxHeight) || 140;
  input.style.height = `${Math.min(maxHeight, input.scrollHeight)}px`;
}

els.composerInput.addEventListener("input", () => {
  autoresize();
  const thread = store.threadsById.get(store.selectedKey);
  if (thread) thread.draft = els.composerInput.value;
  else if (store.localMode) store.localDraft = els.composerInput.value;
  saveWorkspaceState();
});

els.composer.addEventListener("submit", (event) => {
  event.preventDefault();
  sendDraft();
});

function sendDraft() {
  const text = els.composerInput.value.trim();
  if (!text) return;
  if (store.localMode) {
    void sendLocalDraft(text).catch(() => {});
    return;
  }
  let thread = store.threadsById.get(store.selectedKey);
  if (!thread && store.selectedKey === null) thread = createThreadFromDraft(text);
  if (!thread) return;
  const result = transitionSendTurn(store, thread.key, text);
  if (!result.accepted) {
    if (result.reason === "host_offline") {
      toast(`${thread.hostLabel} is offline — draft kept`);
      els.composerInput.focus();
    }
    return;
  }
  thread.draft = "";
  els.composerInput.value = "";
  autoresize();
  saveWorkspaceState();
  renderAll();
  // U1: announce (T1).
  announceTransition(thread.title, "t1-working");
}

async function sendLocalDraft(text) {
  let thread = store.threadsById.get(store.selectedKey);
  if (!thread) {
    store.localDraft = text;
    await createLocalThread();
    thread = store.threadsById.get(store.selectedKey);
  }
  if (!thread) return;
  if (thread.lifecycle === "working") {
    toast("This thread already has an active turn — your draft was kept.");
    return;
  }
  thread.draft = text;
  await runLocalMutation("turn.send", {
    threadKey: thread.threadKey, prompt: text,
    routeId: store.selectedRouteId ?? undefined,
    modelId: store.selectedModelId ?? thread.modelId ?? undefined,
  });
}

els.stopBtn.addEventListener("click", () => {
  const thread = store.threadsById.get(store.selectedKey);
  if (!thread || thread.lifecycle !== "working") return;
  if (store.localMode) {
    const nativeTurnId = thread.activeNativeTurnId ?? thread.segment?.nativeTurnId ?? null;
    if (!nativeTurnId) {
      toast("Cannot stop yet — the active turn ID is not confirmed.");
      return;
    }
    void runLocalMutation("turn.interrupt", {
      threadKey: thread.threadKey,
      nativeTurnId,
    }).catch(() => {});
    return;
  }
  // A stop or failure needing disposition stays visible for review (states.md).
  thread.lifecycle = "attention";
  thread.attentionReason = "decision";
  thread.pendingDecision = null;
  thread.reason = "Stopped";
  thread.messages.push({ kind: "note", text: "Run stopped. A stop needs disposition — it stays visible." });
  renderAll();
});

/* ============================ jump to latest ============================ */

els.transcript.addEventListener("scroll", () => {
  if (store.selectedKey) {
    threadScroll.set(store.selectedKey, els.transcript.scrollTop);
    scheduleWorkspaceStateSave();
  }
  jumpController.onScroll();
});

els.jumpLatest.addEventListener("click", () => {
  const last = els.transcript.querySelector(".t-column > *:last-child");
  last?.setAttribute("tabindex", "-1");
  jumpController.jump();
});

/* ============================ banner / retry ============================ */

els.bannerRetry.addEventListener("click", () => {
  if (store.localMode) {
    void retryLocalConnection();
    return;
  }
  const thread = store.threadsById.get(store.selectedKey);
  if (!thread) return;
  transitionReconnect(store, thread.key);
  renderAll();
  announceTransition(thread.title, "t7-connected", thread.hostLabel);
  toast("Reconnected — replayed from your cursor, no duplicates");
});

/* ============================ rail drawer (narrow) ============================ */

function openRailDrawer() {
  els.rail.classList.add("open");
  els.railScrim.hidden = false;
  els.railMenuToggle.setAttribute("aria-expanded", "true");
  els.railSearch.focus();
}

function closeRailDrawer() {
  els.rail.classList.remove("open");
  els.railScrim.hidden = true;
  els.railMenuToggle.setAttribute("aria-expanded", "false");
}

els.railOpen.addEventListener("click", openRailDrawer);
els.railMenuToggle.addEventListener("click", closeRailDrawer);
els.railScrim.addEventListener("click", closeRailDrawer);

/* ============================ popovers ============================ */

let popoverFocusReturnId = null;

function closePopover() {
  els.popoverLayer.textContent = "";
  if (popoverFocusReturnId !== null) {
    focusReturn.closeOverlay(popoverFocusReturnId);
    popoverFocusReturnId = null;
  }
}

function openPopover(anchor, buildContent, { onClose } = {}) {
  popoverFocusReturnId = focusReturn.openOverlay();
  const backdrop = document.createElement("div");
  backdrop.className = "popover-backdrop";
  backdrop.addEventListener("click", () => { closePopover(); onClose?.(); });
  const popover = document.createElement("div");
  popover.className = "popover";
  popover.setAttribute("role", "dialog");
  popover.setAttribute("aria-modal", "false");
  popover.addEventListener("keydown", (event) => {
    if (event.key === "Escape") {
      event.stopPropagation();
      closePopover();
      onClose?.();
    }
  });
  buildContent(popover);
  els.popoverLayer.append(backdrop, popover);
  const rect = anchor.getBoundingClientRect();
  popover.style.top = `${Math.min(rect.bottom + 6, window.innerHeight - 80)}px`;
  const left = Math.min(rect.left, window.innerWidth - popover.offsetWidth - 12);
  popover.style.left = `${Math.max(12, left)}px`;
  return popover;
}

function openMenu(anchor, title, items) {
  const popover = openPopover(anchor, (pop) => {
    const head = document.createElement("div");
    head.className = "popover-head";
    const heading = document.createElement("div");
    heading.className = "popover-title";
    heading.textContent = title;
    head.appendChild(heading);
    pop.appendChild(head);
    const list = document.createElement("ul");
    list.className = "model-list";
    list.setAttribute("role", "menu");
    for (const item of items) {
      const li = document.createElement("li");
      const button = document.createElement("button");
      button.type = "button";
      button.className = "model-row";
      button.setAttribute("role", "menuitem");
      button.textContent = item.label;
      button.addEventListener("click", () => { closePopover(); item.action(); });
      li.appendChild(button);
      list.appendChild(li);
    }
    pop.appendChild(list);
  });
  popover.querySelector(".model-row")?.focus();
}

/* ---- model picker: search, one checkmark, plain-language reasons (§4) ---- */

els.modelPicker.addEventListener("click", () => {
  if (store.localMode) {
    openLiveModelPicker();
    return;
  }
  const thread = store.threadsById.get(store.selectedKey);
  const instance = thread?.instance ?? store.instances.get("inst-codex-studio");
  openModelPicker(instance, thread);
});

function openLiveModelPicker() {
  const route = store.routes?.find((item) => item.id === store.selectedRouteId);
  if (!route?.available) { toast(route?.reason ?? "No available harness route."); return; }
  const popover = openPopover(els.modelPicker, (pop) => {
    const head = document.createElement("div"); head.className = "popover-head";
    const title = document.createElement("div"); title.className = "popover-title"; title.textContent = `Models · ${route.label}`;
    head.appendChild(title); pop.appendChild(head);
    const list = document.createElement("ul"); list.className = "model-list"; list.setAttribute("role", "listbox");
    for (const model of route.models ?? []) {
      const row = document.createElement("button"); row.type = "button"; row.className = "model-row";
      row.dataset.modelId = model.modelId;
      const active = model.modelId === (store.selectedModelId ?? route.models.find((item) => item.isDefault)?.modelId);
      if (active) row.classList.add("selected");
      const name = document.createElement("span"); name.className = "model-name"; name.textContent = model.displayName;
      const id = document.createElement("span"); id.className = "model-id"; id.textContent = model.modelId; name.appendChild(id);
      row.appendChild(name);
      if (model.availability === "unavailable") {
        const reason = document.createElement("span"); reason.className = "model-reason"; reason.textContent = model.unavailableReason ?? "unavailable"; row.appendChild(reason);
      }
      row.addEventListener("click", () => {
        if (model.availability === "unavailable") { toast(model.unavailableReason ?? `${model.displayName} is unavailable.`); return; }
        store.selectedModelId = model.modelId; closePopover(); renderAll();
      });
      const li = document.createElement("li"); li.appendChild(row); list.appendChild(li);
    }
    pop.appendChild(list);
  });
  popover.querySelector(".model-row")?.focus();
}

function openModelPicker(instance, thread) {
  let query = "";
  const popover = openPopover(els.modelPicker, (pop) => {
    const head = document.createElement("div");
    head.className = "popover-head";
    const title = document.createElement("div");
    title.className = "popover-title";
    title.textContent = `Models · ${instance.displayName}`;
    const search = document.createElement("input");
    search.className = "popover-search";
    search.type = "search";
    search.placeholder = "Search models";
    search.setAttribute("aria-label", "Search models");
    head.append(title, search);
    pop.appendChild(head);
    const list = document.createElement("ul");
    list.className = "model-list";
    list.setAttribute("role", "listbox");
    list.setAttribute("aria-label", `Models for ${instance.displayName}`);
    pop.appendChild(list);

    const renderList = () => {
      list.textContent = "";
      const models = instance.models ?? [];
      const filtered = models.filter((m) => !query || m.displayName.toLowerCase().includes(query.toLowerCase()));
      for (const model of filtered) {
        list.appendChild(renderModelRow(instance, model, thread, renderList));
      }
      if (filtered.length === 0) {
        const empty = document.createElement("li");
        empty.className = "model-reason";
        empty.style.padding = "8px 12px";
        empty.textContent = "No models match.";
        list.appendChild(empty);
      }
    };
    head.querySelector(".popover-search").addEventListener("input", (event) => {
      query = event.target.value.trim();
      renderList();
    });
    renderList();
  });
  // Escape is handled inside the dialog. Focus search once it is in the document.
  popover.querySelector(".popover-search").focus();
  return popover;
}

function renderModelRow(instance, model, thread, refresh) {
  const li = document.createElement("li");
  const row = document.createElement("button");
  row.type = "button";
  row.className = "model-row";
  const active = thread ? thread.modelId === model.modelId : model.isDefault;
  if (active) row.classList.add("selected");
  const unavailable = model.availability === "unavailable";
  if (unavailable) row.disabled = true;
  const reason = unavailable ? reasonToText(model.unavailableReason) : "";

  const name = document.createElement("span");
  name.className = "model-name";
  name.textContent = model.displayName;
  const id = document.createElement("span");
  id.className = "model-id";
  id.textContent = model.modelId;
  name.appendChild(id);
  row.appendChild(name);

  if (reason) {
    const reasonEl = document.createElement("span");
    reasonEl.className = "model-reason";
    reasonEl.textContent = reason;
    row.appendChild(reasonEl);
  }
  if (model.requiresFreshSession && !unavailable) {
    const badge = document.createElement("span");
    badge.className = "fresh-session-badge";
    badge.textContent = "fresh session";
    row.appendChild(badge);
  }
  if (active) {
    const check = document.createElement("span");
    check.className = "model-check";
    check.innerHTML = '<svg viewBox="0 0 16 16" width="16" height="16" aria-hidden="true"><path d="M3 8.5l3.5 3.5L13 5" stroke="currentColor" stroke-width="1.8" fill="none" stroke-linecap="round" stroke-linejoin="round"/></svg>';
    row.appendChild(check);
  }

  // U1 §2: unavailable rows announce the reason as part of the row.
  row.setAttribute("aria-label", modelRowAccessibleName(model.displayName, reason));
  row.setAttribute("role", "option");
  row.setAttribute("aria-selected", active ? "true" : "false");

  row.addEventListener("click", () => {
    if (unavailable || active) return;
    const targetThread = thread ?? null;
    const selection = {
      instance,
      model,
      inFlight: targetThread?.lifecycle === "working",
      isCrossHarness: targetThread ? targetThread.harnessInstanceId !== instance.harnessInstanceId : false,
    };
    closePopover();
    openSwitchPreview(selection, targetThread);
  });

  li.appendChild(row);
  return li;
}

/* ---- named continuation preview before committing a switch (M4-04) ---- */

function openSwitchPreview(selection, thread) {
  const anchor = els.modelPicker;
  const popover = openPopover(anchor, (pop) => {
    const panel = document.createElement("div");
    panel.className = "preview-panel";

    const route = document.createElement("div");
    route.className = "preview-route";
    const routeDot = document.createElement("span");
    routeDot.className = "chip-dot";
    routeDot.setAttribute("aria-hidden", "true");
    route.append(routeDot, document.createTextNode(`Switch to ${selection.instance.displayName} · ${selection.model.displayName}`));
    panel.appendChild(route);

    const fresh = selection.model.requiresFreshSession || selection.isCrossHarness;
    const context = document.createElement("div");
    context.className = "preview-context";
    const contextHeading = document.createElement("b");
    if (fresh) {
      contextHeading.textContent = "Named continuation";
      context.append(contextHeading, document.createTextNode(" — this model starts a fresh native session."));
      context.append(document.createElement("br"), document.createTextNode("Transfers: thread history summary, your draft and read position."));
      context.append(document.createElement("br"), document.createTextNode("Stays behind: the current native session on the original harness"));
      if (thread) context.append(document.createTextNode(` (${thread.segment?.nativeSessionId ?? "session"})`));
      context.append(document.createTextNode("."));
    } else {
      contextHeading.textContent = "Applies on the next eligible turn.";
      context.appendChild(contextHeading);
      if (selection.inFlight) {
        context.append(document.createElement("br"), document.createTextNode("A turn is in flight — it keeps its current recipient and model; this switch waits for the next turn."));
      }
      context.append(document.createElement("br"), document.createTextNode("Your draft is preserved either way."));
    }
    panel.appendChild(context);

    const actions = document.createElement("div");
    actions.className = "preview-actions";
    const cancel = document.createElement("button");
    cancel.type = "button";
    cancel.className = "btn outline small";
    cancel.textContent = "Cancel";
    cancel.addEventListener("click", () => {
      // Cancelled switch (capabilities.stale): selection not applied, draft kept,
      // in-flight recipient and model unchanged.
      closePopover();
      toast("Switch cancelled — draft preserved, in-flight turn unchanged");
    });
    const commit = document.createElement("button");
    commit.type = "button";
    commit.className = "btn primary small";
    commit.textContent = fresh ? "Start named continuation" : "Switch model";
    commit.addEventListener("click", () => {
      if (thread) {
        thread.harnessInstanceId = selection.instance.harnessInstanceId;
        thread.instance = selection.instance;
        thread.harnessKind = selection.instance.harnessKind;
        thread.modelId = selection.model.modelId;
      }
      closePopover();
      renderAll();
      toast(`Next turn goes to ${selection.instance.displayName} · ${selection.model.displayName}`);
    });
    actions.append(cancel, commit);
    panel.appendChild(actions);
    pop.appendChild(panel);
    commit.focus();
  });
}

/* ---- harness picker: same preview semantics, instance list ---- */

els.harnessPicker.addEventListener("click", () => {
  if (store.localMode) {
    openLiveHarnessPicker();
    return;
  }
  const thread = store.threadsById.get(store.selectedKey);
  openPopover(els.harnessPicker, (pop) => {
    const head = document.createElement("div");
    head.className = "popover-head";
    head.innerHTML = '<div class="popover-title">Harness instances</div>';
    pop.appendChild(head);
    const list = document.createElement("ul");
    list.className = "model-list";
    for (const instance of store.instances.values()) {
      const li = document.createElement("li");
      const row = document.createElement("button");
      row.type = "button";
      row.className = "model-row";
      const selected = thread ? thread.harnessInstanceId === instance.harnessInstanceId : instance.harnessKind === "codex";
      if (selected) row.classList.add("selected");
      const name = document.createElement("span");
      name.className = "model-name";
      name.textContent = instance.displayName;
      const id = document.createElement("span");
      id.className = "model-id";
      id.textContent = `${harnessName(instance.harnessKind)} · ${instance.sessionOwnership === "managed" ? "managed session" : "attaches to desktop session"}`;
      name.appendChild(id);
      row.appendChild(name);
      if (selected) {
        const check = document.createElement("span");
        check.className = "model-check";
        check.innerHTML = '<svg viewBox="0 0 16 16" width="16" height="16" aria-hidden="true"><path d="M3 8.5l3.5 3.5L13 5" stroke="currentColor" stroke-width="1.8" fill="none" stroke-linecap="round" stroke-linejoin="round"/></svg>';
        row.appendChild(check);
      }
      row.setAttribute("aria-label", `${instance.displayName}${selected ? ", active" : ""}`);
      row.addEventListener("click", () => {
        closePopover();
        if (selected) return;
        if (!thread) { toast("Select a thread first"); return; }
        const model = instance.models?.find((m) => m.isDefault) ?? instance.models?.[0];
        openSwitchPreview({ instance, model, inFlight: thread.lifecycle === "working", isCrossHarness: true }, thread);
      });
      li.appendChild(row);
      list.appendChild(li);
    }
    pop.appendChild(list);
    list.querySelector(".model-row")?.focus();
  });
});

function openLiveHarnessPicker() {
  openPopover(els.harnessPicker, (pop) => {
    const head = document.createElement("div"); head.className = "popover-head";
    const title = document.createElement("div"); title.className = "popover-title"; title.textContent = "Harness routes";
    head.appendChild(title); pop.appendChild(head);
    const list = document.createElement("ul"); list.className = "model-list"; list.setAttribute("role", "listbox");
    for (const route of store.routes ?? []) {
      const row = document.createElement("button"); row.type = "button"; row.className = "model-row";
      row.dataset.routeId = route.id;
      const selected = route.id === store.selectedRouteId;
      if (selected) row.classList.add("selected");
      const name = document.createElement("span"); name.className = "model-name"; name.textContent = route.label;
      const id = document.createElement("span"); id.className = "model-id"; id.textContent = route.id; name.appendChild(id);
      row.appendChild(name);
      if (!route.available) {
        const reason = document.createElement("span"); reason.className = "model-reason"; reason.textContent = route.reason ?? "unavailable"; row.appendChild(reason);
        row.setAttribute("aria-disabled", "true");
      }
      row.setAttribute("aria-label", `${route.label}${route.available ? "" : `, unavailable: ${route.reason}`}`);
      row.addEventListener("click", () => {
        if (!route.available) { closePopover(); toast(route.reason ?? `${route.label} is unavailable.`); return; }
        store.selectedRouteId = route.id;
        store.selectedModelId = route.models?.find((model) => model.isDefault)?.modelId ?? route.models?.[0]?.modelId ?? null;
        closePopover(); renderAll();
      });
      const li = document.createElement("li"); li.appendChild(row); list.appendChild(li);
    }
    pop.appendChild(list);
    list.querySelector(".model-row.selected")?.focus();
  });
}

/* ============================ drawer ============================ */

const DRAWER_TABS = ["changes", "activity", "plan", "readiness"];

function openDrawer(tab = "changes") {
  drawerFocusReturnId = focusReturn.openOverlay();
  store.drawerOpen = true;
  els.drawer.hidden = false;
  store.drawerTab = tab;
  renderDrawer();
  els.drawer.querySelector(`#tab-${tab}`)?.focus();
}

function closeDrawer() {
  store.drawerOpen = false;
  els.drawer.hidden = true;
  if (drawerFocusReturnId !== null) {
    focusReturn.closeOverlay(drawerFocusReturnId);
    drawerFocusReturnId = null;
  }
}

let drawerFocusReturnId = null;

document.querySelectorAll(".drawer-tab").forEach((tab) => {
  tab.addEventListener("click", () => {
    store.drawerTab = tab.id.replace("tab-", "");
    renderDrawer();
    tab.focus();
  });
});

els.drawerClose.addEventListener("click", closeDrawer);

function renderDrawer() {
  const thread = store.threadsById.get(store.selectedKey);
  document.querySelectorAll(".drawer-tab").forEach((tab) => {
    const name = tab.id.replace("tab-", "");
    const selected = name === store.drawerTab;
    tab.setAttribute("aria-selected", selected ? "true" : "false");
    tab.tabIndex = selected ? 0 : -1;
  });
  for (const name of DRAWER_TABS) {
    const panel = $(`panel-${name}`);
    panel.hidden = name !== store.drawerTab;
    if (name === store.drawerTab) {
      panel.textContent = "";
      panel.appendChild(drawerContent(name, thread));
    }
  }
}

/* Deterministic demo diff built from the review fixture's changedFiles. */
function diffFor(thread, file) {
  const base = [
    { sign: " ", text: `// ${file.path}` },
    { sign: " ", text: "export function summarize(rows: Row[]): RegionTotals {" },
    { sign: "-", text: "  return rows.length;" },
    { sign: "+", text: "  const totals = new Map<string, number>();" },
    { sign: "+", text: "  for (const row of rows) {" },
    { sign: "+", text: "    totals.merge(row.region, row.amountCents, (a, b) => a + b);" },
    { sign: "+", text: "  }" },
    { sign: "+", text: "  return Object.fromEntries(totals);" },
    { sign: " ", text: "}" },
  ];
  return base;
}

function drawerContent(name, thread) {
  const frag = document.createDocumentFragment();

  if (name === "changes") {
    const files = liveMode
      ? (thread?.completion?.changedFiles ?? [])
      : (thread?.completion?.changedFiles ?? [
        { path: "src/session/protocol.cs", added: 12, deleted: 3 },
      ]);
    if (liveMode && files.length === 0) {
      const empty = document.createElement("p");
      empty.textContent = "No changed files in this turn";
      frag.appendChild(empty);
      return frag;
    }
    for (const file of files) {
      const head = document.createElement("div");
      head.className = "file-head";
      const filePath = document.createElement("span");
      filePath.textContent = file.path;
      const stats = document.createElement("span");
      stats.className = "diff-stats";
      if (Number.isFinite(file.added)) {
        const additions = document.createElement("span");
        additions.className = "diff-add-count";
        additions.textContent = `+${file.added}`;
        stats.appendChild(additions);
      }
      if (Number.isFinite(file.deleted)) {
        const deletions = document.createElement("span");
        deletions.className = "diff-del-count";
        deletions.textContent = `−${file.deleted}`;
        if (stats.childNodes.length) stats.appendChild(document.createTextNode(" "));
        stats.appendChild(deletions);
      }
      head.append(filePath);
      if (stats.childNodes.length) head.appendChild(stats);
      frag.appendChild(head);

      if (liveMode) continue;
      const diff = document.createElement("div");
      diff.className = "diff";
      diff.setAttribute("role", "group");
      diff.setAttribute("aria-label", `Diff for ${file.path}`);
      let lineNo = 0;
      for (const line of diffFor(thread, file)) {
        lineNo += line.sign === "-" ? 0 : 1;
        const row = document.createElement("div");
        row.className = `diff-line ${line.sign === "+" ? "add" : line.sign === "-" ? "del" : "ctx"}`;
        const ln = document.createElement("span");
        ln.className = "ln";
        ln.textContent = line.sign === "-" ? "" : String(lineNo);
        const sign = document.createElement("span");
        sign.className = "sign";
        sign.textContent = line.sign === " " ? " " : line.sign;
        // U1 §6: diff lines announce sign first.
        row.setAttribute("aria-label", `${line.sign === "+" ? "Added" : line.sign === "-" ? "Removed" : "Context"}: ${line.text.trim() || "blank"}`);
        const code = document.createElement("span");
        code.className = "code";
        code.textContent = line.text;
        row.append(ln, sign, code);
        diff.appendChild(row);
      }
      frag.appendChild(diff);
    }
    if (liveMode && thread?.completion?.unifiedDiff) {
      const diff = document.createElement("div");
      diff.className = "diff";
      diff.setAttribute("role", "group");
      diff.setAttribute("aria-label", "Unified diff from Git worktree");
      for (const line of thread.completion.unifiedDiff.split(/\r?\n/)) {
        if (line === "") continue;
        const row = document.createElement("div");
        const added = line.startsWith("+") && !line.startsWith("+++");
        const deleted = line.startsWith("-") && !line.startsWith("---");
        row.className = `diff-line ${added ? "add" : deleted ? "del" : "ctx"}`;
        const number = document.createElement("span"); number.className = "ln"; number.textContent = "";
        const sign = document.createElement("span"); sign.className = "sign"; sign.textContent = line.slice(0, 1);
        const code = document.createElement("span"); code.className = "code"; code.textContent = line.slice(1);
        row.append(number, sign, code);
        diff.appendChild(row);
      }
      frag.appendChild(diff);
    }
    return frag;
  }

  if (name === "activity") {
    const items = liveMode
      ? (thread?.events ?? []).map((event) => ({
        time: event.recordedAt ? new Date(event.recordedAt).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" }) : "",
        what: event.eventKind?.replaceAll("_", " ") ?? "Thread event",
        summary: event.summary ?? "",
        id: `seq ${event.sequence}`,
      }))
      : [
        { time: "13:09", what: "Turn submitted", id: thread?.lastCommandId ?? "cmd-lc-0" },
        { time: "13:10", what: "Native turn started", id: thread?.segment?.nativeTurnId ?? "native-codex-t-010" },
        { time: "13:10", what: "Tool: read ledger rows", id: "seq 33" },
        { time: "13:10", what: "Root completion recorded", id: thread?.completion?.completionId ?? "comp-root-010" },
      ];
    if (liveMode && items.length === 0) {
      const empty = document.createElement("p");
      empty.textContent = "No activity recorded for this thread";
      frag.appendChild(empty);
      return frag;
    }
    for (const item of items) {
      const row = document.createElement("div");
      row.className = "activity-item";
      const time = document.createElement("span");
      time.className = "activity-time";
      time.textContent = item.time;
      const what = document.createElement("span");
      what.className = "activity-what";
      what.textContent = liveMode && item.summary ? `${item.what}: ${item.summary}` : item.what;
      const id = document.createElement("div");
      id.className = "activity-id";
      id.textContent = item.id;
      what.appendChild(id);
      row.append(time, what);
      frag.appendChild(row);
    }
    return frag;
  }

  if (name === "plan") {
    if (liveMode) {
      const empty = document.createElement("p");
      empty.textContent = "No structured plan reported for this thread";
      frag.appendChild(empty);
      return frag;
    }
    const steps = [
      { state: "done", what: "Read ledger sheet and columns" },
      { state: "done", what: "Group totals by region" },
      { state: thread?.lifecycle === "working" ? "running" : "done", what: "Verify sums against source" },
      { state: "done", what: "Write verified.csv" },
    ];
    for (const step of steps) {
      const row = document.createElement("div");
      row.className = "plan-step";
      const state = document.createElement("span");
      state.className = "plan-state";
      state.textContent = step.state === "done" ? "Done" : step.state === "running" ? "In progress" : "Todo";
      state.style.color = step.state === "running" ? "var(--ch-accent-ink)" : "var(--ch-text-secondary)";
      const what = document.createElement("span");
      what.className = "what";
      what.textContent = step.what;
      row.append(state, what);
      frag.appendChild(row);
    }
    return frag;
  }

  // readiness
  const grid = document.createElement("dl");
  grid.className = "readiness-grid";
  const add = (term, value, mono = false) => {
    const dt = document.createElement("dt");
    dt.textContent = term;
    const dd = document.createElement("dd");
    if (mono) dd.className = "mono";
    dd.textContent = value;
    grid.append(dt, dd);
  };
  if (thread) {
    add("Host", `${thread.hostLabel}${thread.isCurrentDevice ? " (this device)" : ""}`);
    add("Connection", thread.connection === "offline" ? `Offline · last seen ${shortTime(thread.lastSeenAt)}` : thread.connection === "reconnecting" ? "Reconnecting…" : "Online");
    add("Workspace", workspaceDisplayName(thread));
    add("Harness", thread.harnessDisplay);
    add("Session", thread.segment?.sessionOwnership ?? "managed");
    add("Native session", thread.segment?.nativeSessionId ?? "—", true);
    add("Cursor", String(thread.cursor ?? 0), true);
    const caps = thread.instance?.capabilities ?? [];
    for (const cap of caps) {
      if (cap.status === "unavailable") {
        add(`Capability: ${cap.capability.replaceAll("_", " ")}`, reasonToText(cap.reason));
      }
    }
  } else {
    add("Host", "Select a thread");
  }
  frag.appendChild(grid);
  return frag;
}

/* ============================ keyboard map (references-u1 §7) ============================ */

function railRowsInOrder() {
  return [
    ...[...els.rows.attention.children],
    ...[...els.rows.working.classList.contains("collapsed") ? [] : els.rows.working.children],
    ...[...els.rows.settled.classList.contains("collapsed") ? [] : els.rows.settled.children],
  ];
}

function railRowKeyDown(event, thread) {
  const rows = railRowsInOrder();
  const index = rows.indexOf(document.activeElement);
  if (event.key === "Enter" || event.key === " ") {
    event.preventDefault();
    selectThread(thread.key);
  } else if (event.key === "ArrowDown") {
    event.preventDefault();
    const next = rows[Math.min(rows.length - 1, index + 1)];
    next?.focus();
  } else if (event.key === "ArrowUp") {
    event.preventDefault();
    const prev = rows[Math.max(0, index - 1)];
    prev?.focus();
  } else if (event.key === "Home") {
    event.preventDefault();
    rows[0]?.focus();
  } else if (event.key === "End") {
    event.preventDefault();
    rows[rows.length - 1]?.focus();
  }
}

els.railSearch.addEventListener("input", () => renderRail());
els.railSearch.addEventListener("keydown", (event) => {
  if (event.key === "ArrowDown") {
    event.preventDefault();
    els.rows.attention.querySelector(".row")?.focus();
  }
});

for (const [name, button] of Object.entries(els.sectionButtons)) {
  button.addEventListener("click", () => {
    const list = els.rows[name];
    const collapsed = list.classList.toggle("collapsed");
    button.setAttribute("aria-expanded", collapsed ? "false" : "true");
    // Expanding never changes lifecycle: no announcements, no re-render of states.
  });
}

els.drawer.addEventListener("keydown", (event) => {
  if (event.key !== "ArrowLeft" && event.key !== "ArrowRight") return;
  const index = DRAWER_TABS.indexOf(store.drawerTab);
  const next = DRAWER_TABS[(index + (event.key === "ArrowRight" ? 1 : DRAWER_TABS.length - 1)) % DRAWER_TABS.length];
  store.drawerTab = next;
  renderDrawer();
  els.drawer.querySelector(`#tab-${next}`)?.focus();
  event.preventDefault();
});

let cheatsheetOpen = false;

document.addEventListener("keydown", (event) => {
  const typing = event.target instanceof HTMLElement &&
    (event.target.tagName === "TEXTAREA" || event.target.tagName === "INPUT");

  if (event.key === "Escape" && !els.popoverLayer.childElementCount && !cheatsheetOpen) {
    if (store.drawerOpen) { closeDrawer(); return; }
    if (els.rail.classList.contains("open")) { closeRailDrawer(); return; }
    // Esc does not clear a draft (§7): nothing else to do here.
    return;
  }

  if (event.ctrlKey && event.key === "Enter") {
    event.preventDefault();
    sendDraft();
    return;
  }
  if (event.ctrlKey && event.altKey && (event.key === "n" || event.key === "N")) {
    event.preventDefault();
    newThread();
    return;
  }
  if (event.ctrlKey && (event.key === "f" || event.key === "F")) {
    event.preventDefault();
    els.railSearch.focus();
    els.railSearch.select();
    return;
  }
  if (event.ctrlKey && event.shiftKey && (event.key === "C" || event.key === "c")) {
    event.preventDefault();
    const thread = store.threadsById.get(store.selectedKey);
    if (thread?.completion) {
      navigator.clipboard?.writeText(thread.completion.summary ?? "").then(() => toast("Result copied"), () => {});
    }
    return;
  }
  if (event.key === "?" && !typing) {
    event.preventDefault();
    toggleCheatSheet();
    return;
  }
});

function toggleCheatSheet() {
  if (cheatsheetOpen) { closePopover(); cheatsheetOpen = false; return; }
  popoverFocusReturnId = focusReturn.openOverlay();
  const popover = document.createElement("div");
  popover.className = "popover";
  popover.setAttribute("role", "dialog");
  popover.setAttribute("aria-label", "Keyboard shortcuts");
  popover.style.top = "72px";
  popover.style.right = "24px";
  popover.style.left = "auto";
  const head = document.createElement("div");
  head.className = "popover-head";
  head.innerHTML = '<div class="popover-title">Keyboard shortcuts</div>';
  const list = document.createElement("ul");
  list.className = "model-list";
  const shortcuts = [
    ["↑ / ↓", "Move thread selection"],
    ["Enter / Space", "Open thread or activate"],
    ["Home / End", "First / last row"],
    ["Ctrl+Enter", "Send from composer"],
    ["Ctrl+Alt+N", "New thread"],
    ["Ctrl+F", "Search threads"],
    ["Ctrl+Shift+C", "Copy result"],
    ["Esc", "Close drawer/sheet (draft kept)"],
    ["Left / Right", "Drawer tabs, code blocks"],
  ];
  for (const [keys, what] of shortcuts) {
    const li = document.createElement("li");
    li.className = "model-row";
    li.style.cursor = "default";
    const keyLabel = document.createElement("span");
    keyLabel.className = "model-name mono";
    keyLabel.textContent = keys;
    const description = document.createElement("span");
    description.className = "model-reason";
    description.textContent = what;
    li.append(keyLabel, description);
    list.appendChild(li);
  }
  popover.append(head, list);
  const backdrop = document.createElement("div");
  backdrop.className = "popover-backdrop";
  backdrop.addEventListener("click", () => { closePopover(); cheatsheetOpen = false; });
  popover.addEventListener("keydown", (e) => {
    if (e.key === "Escape") { closePopover(); cheatsheetOpen = false; }
  });
  els.popoverLayer.append(backdrop, popover);
  cheatsheetOpen = true;
}

function createThreadFromDraft(text) {
  const template = [...store.threadsById.values()].find((candidate) =>
    candidate.connection === "online" && candidate.instance);
  if (!template) return null;

  const environmentId = template.threadKey.environmentId;
  let localThreadId;
  let key;
  do {
    localThreadId = newCommandId("thread");
    key = `${environmentId}/${localThreadId}`;
  } while (store.threadsById.has(key));

  const title = text.split(/\r?\n/, 1)[0].trim().slice(0, 72) || "New Thread";
  const thread = {
    key,
    threadKey: { environmentId, localThreadId },
    title,
    workspacePath: template.workspacePath,
    harnessInstanceId: template.harnessInstanceId,
    lifecycle: "working",
    reason: "Starting work…",
    cursor: 0,
    events: [],
    messages: [],
    draft: text,
    segment: null,
    host: template.host,
    hostLabel: template.hostLabel,
    isCurrentDevice: template.isCurrentDevice,
    instance: template.instance,
    harnessKind: template.harnessKind,
    harnessDisplay: template.harnessDisplay,
    modelId: template.modelId,
    connection: template.connection,
    lastSeenAt: template.lastSeenAt,
  };
  store.threadsById.set(key, thread);
  store.selectedKey = key;
  return thread;
}

function newThread() {
  if (store.localMode) {
    const hadThread = Boolean(store.selectedKey);
    saveCurrentWorkspaceState();
    if (hadThread) {
      store.localDraft = "";
      els.composerInput.value = "";
    } else {
      store.localDraft = els.composerInput.value;
    }
    store.selectedKey = null;
    renderAll();
    void createLocalThread().catch(() => {});
    return;
  }
  store.selectedKey = null;
  renderAll();
  saveWorkspaceState();
  els.composerInput.value = "";
  els.composerInput.focus();
}

$("new-thread").addEventListener("click", newThread);
$("workspace-switcher").addEventListener("click", async () => {
  if (!store?.localMode) { toast("Single workspace in the fixture client"); return; }
  if (typeof window.fhDesktop?.pickWorkspaceDir !== "function") {
    toast("Workspace picker is unavailable in this desktop host.");
    return;
  }
  try {
    const workspacePath = await window.fhDesktop.pickWorkspaceDir();
    if (!workspacePath) return;
    await runLocalMutation("workspace.select", { workspacePath });
  } catch (error) {
    toast(error.result?.reason ?? error.message ?? "Workspace selection failed.");
  }
});

/* ============================ render all ============================ */

function renderAll() {
  renderRail();
  renderTranscript();
  updateWorkspaceSwitcher(store.threadsById.get(store.selectedKey));
  if (store.drawerOpen) renderDrawer();
}

/* ============================ demo scenarios (?demo=1) ============================ */

function wireDemoStrip() {
  const params = new URLSearchParams(window.location.search);
  if (params.get("demo") !== "1") return;
  els.demoStrip.hidden = false;

  els.demoStrip.addEventListener("click", (event) => {
    const id = event.target?.dataset?.scenario;
    if (id) runScenario(id);
  });
}

/** Fixture-backed transition driver for captures, smoke and review. */
function runScenario(id) {
  const key = store.selectedKey ?? "env-studio-7f3a/thread-0001";
  const thread = store.threadsById.get(key);
  switch (id) {
    case "send-turn": {
      const result = transitionSendTurn(store, thread.key, els.composerInput.value.trim() || "Continue with the export and flag any anomalies.");
      if (result.accepted) {
        thread.draft = "";
        els.composerInput.value = "";
        saveWorkspaceState();
        announceTransition(thread.title, "t1-working");
      } else {
        toast(result.reason === "host_offline" ? `${thread.hostLabel} is offline — draft kept` : "Send refused");
      }
      break;
    }
    case "complete": {
      // review.completion fixture: comp-root-010 lands ready_for_review.
      const result = transitionComplete(store, thread.key, {
        completionId: "comp-root-010",
        nativeTurnId: "native-codex-t-010",
        heading: "The export is ready.",
        summary: "Implemented region-grouped billing totals.",
        artifact: { name: "verified.csv", meta: "12.4 KB · 342 rows" },
        changedFiles: [
          { path: "src/billing/regions.ts", added: 18, deleted: 4 },
          { path: "src/billing/export.ts", added: 26, deleted: 11 },
        ],
      });
      if (result.duplicate) toast("Duplicate completion — no second review item");
      else announceTransition(thread.title, "t2-ready");
      break;
    }
    case "approval":
      transitionDecision(store, thread.key, {
        kind: "approval", verb: "Approve", declineVerb: "Deny",
        question: "Claude Code wants to run `git push origin main` after committing the docs refresh.",
        decisionId: `dec-${newCommandId("d")}`,
      });
      announceTransition(thread.title, "t4-approval");
      break;
    case "question":
      transitionDecision(store, thread.key, {
        kind: "question",
        question: "Two regions share the same currency code — group them as EMEA or keep separate rows?",
        decisionId: `dec-${newCommandId("q")}`,
      });
      announceTransition(thread.title, "t4-question");
      break;
    case "child-completion":
      transitionChildCompletion(store, thread.key, "Child task finished: column mapping verified. The run continues.");
      toast("Child completion — parent stays working, no review item");
      break;
    case "disconnect":
      transitionDisconnect(store, thread.key);
      announceTransition(thread.title, "t7-lost");
      break;
    case "stale-settle": {
      const result = transitionSettle(store, thread.key, "comp-root-OLD");
      toast(result.stale ? "Rejected stale — the newer review stays pending" : "Nothing to settle");
      break;
    }
    case "duplicate-completion": {
      const result = transitionComplete(store, thread.key, {
        completionId: thread.latestRootCompletionId ?? "comp-root-010",
        heading: "duplicate",
        summary: "duplicate completion event",
      });
      toast(result.duplicate ? "Duplicate completion — no second review item" : "Recorded");
      break;
    }
  }
  renderAll();
}

/* ============================ boot ============================ */

function wireStatic() {
  // Details chip: one entry point for the contextual drawer (references-c1 §6).
  $("details-opener")?.addEventListener("click", () => {
    openDrawer(store.drawerTab ?? "changes");
  });
}

async function boot() {
  initTheme();
  wireDemoStrip();
  if (!liveMode) {
    try {
      await loadFixtures();
    } catch (error) {
      els.title.textContent = "Fixture load failed";
      toast(String(error));
      return;
    }
  }
  try {
    store = liveMode ? createLocalWorld() : createWorld();
    if (!liveMode) restoreWorkspaceState();
    renderAll();
    if (store.selectedKey) {
      els.transcript.scrollTop = threadScroll.get(store.selectedKey) ?? els.transcript.scrollHeight;
    }
  } catch (error) {
    els.title.textContent = "Startup failed";
    toast(String((error && error.stack) || error));
    console.error(error);
    return;
  }
  // states.md §2: focus lands on the composer on first paint of the empty state.
  els.composerInput.focus({ preventScroll: true });

  post({ type: "hello", contract: CONTRACT_VERSION, manifestSha: CONTRACT_MANIFEST_SHA, sentAt: Date.now() });
  if (liveMode) {
    try {
      await gatewayClient.ready;
      await refreshLocalWorld({ restore: true });
      if (store.selectedKey) els.composerInput.focus({ preventScroll: true });
    } catch (error) {
      store.gatewayUnavailable = true;
      renderAll();
      toast(`Local host unavailable: ${error.message}`);
    }
  }

  // Smoke/automation surface.
  window.__ch = {
    store,
    selectThread,
    runScenario,
    applyTheme,
    openDrawer: (tab) => openDrawer(tab ?? "changes"),
    closeDrawer,
    openUtility: (key, scope = null) => {
      const trigger = [...document.querySelectorAll("[data-utility]")].find((item) =>
        item.dataset.utility === key && (scope == null || item.dataset.scope === scope));
      return trigger ? utilityDrawerHost.open(trigger, key, scope) : null;
    },
    closeUtility: () => utilityDrawerHost.close(),
    info: () => ({
      contract: CONTRACT_VERSION,
      manifestSha: CONTRACT_MANIFEST_SHA,
      threads: [...store.threadsById.values()].map((t) => ({
        key: t.key, title: t.title, lifecycle: t.lifecycle,
        reason: reasonLineOf(t), hostLabel: t.hostLabel, connection: t.connection,
      })),
      selected: store.selectedKey,
      liveMode,
    }),
  };
}

wireStatic();
window.addEventListener("pagehide", saveCurrentWorkspaceState);
window.addEventListener("pagehide", () => gatewayClient?.dispose());
window.addEventListener("pagehide", () => utilityDrawerHost.dispose());
boot();
