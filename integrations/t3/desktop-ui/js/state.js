/* C1 fixture-backed state store.
   Lifecycle semantics follow the K0 review contract (M4/1): root completion
   creates one review item; child completion keeps the parent working; reading
   never clears a pending review; settle stores reviewedCompletionId; a settle
   of an older completion is rejected stale; duplicate completions do not
   duplicate review items; undo keys to its settlement and never restarts
   native work. Derived from tests/fixtures/m4/contracts/review/*.json via
   fixtures.js. */

import { deriveHostsAndThreads, deriveInstanceCatalogs, computeDisplayLabels, harnessName } from "./fixtures.js";

export const ATTENTION_REASONS = {
  ready_for_review: "Ready for review",
  approval_needed: "Approval needed",
  question: "Question",
  decision: "Decision needed",
};

let nextCommandOrdinal = 1;
export function newCommandId(prefix = "cmd-ui") {
  const n = String(nextCommandOrdinal++).padStart(3, "0");
  return `${prefix}-${n}`;
}

/** Build the demo world from the loaded fixtures (identifiers + capabilities + review). */
export function createWorld() {
  const { hosts, threads } = deriveHostsAndThreads();
  const instances = deriveInstanceCatalogs();
  const displayLabels = computeDisplayLabels(hosts);

  const store = {
    hosts,
    instances,
    displayLabels,
    selectedKey: null,
    drawerOpen: false,
    drawerTab: "changes",
    connectionLostAt: null,
    threadsById: new Map(),
  };

  // --- Demo thread registry ---
  // Threads and their durable keys come from the identifiers fixtures; the
  // narrative transcript content around them is demo material.
  function register(thread) {
    const key = `${thread.threadKey.environmentId}/${thread.threadKey.localThreadId}`;
    thread.key = key;
    thread.messages = thread.messages ?? [];
    thread.draft = "";
    store.threadsById.set(key, thread);
    return thread;
  }

  const host = (envId) => hosts.get(envId);
  const inst = (id) => instances.get(id);

  // A: running thread (Billing CSV export, Codex on Studio PC).
  const a = register({
    threadKey: { environmentId: "env-studio-7f3a", localThreadId: "thread-0001" },
    title: "Billing CSV export",
    workspacePath: "C:/work/billing-service",
    harnessInstanceId: "inst-codex-studio",
    lifecycle: "working",
    reason: "Exporting rows…",
    cursor: 42,
    events: [],
    messages: [
      { kind: "user", text: "Export the ledger sheet to CSV. Keep the column order and quote every text field." },
      { kind: "stream", text: "Reading ledger-2026-11.xlsx — matched 4 columns to the requested order" },
    ],
    streamProgress: "Exporting rows… 342 of 342",
  });

  // B: ready for review (from review/completion fixture step-1: comp-root-010).
  const b = register({
    threadKey: { environmentId: "env-studio-7f3a", localThreadId: "thread-0101" },
    title: "Region totals",
    workspacePath: "C:/work/billing-service",
    harnessInstanceId: "inst-codex-studio",
    lifecycle: "attention",
    attentionReason: "ready_for_review",
    pendingReview: true,
    reviewedCompletionId: null,
    latestRootCompletionId: "comp-root-010",
    cursor: 35,
    completion: {
      completionId: "comp-root-010",
      nativeTurnId: "native-codex-t-010",
      heading: "The export is ready.",
      summary: "Implemented region-grouped billing totals.",
      artifact: { name: "verified.csv", meta: "12.4 KB · 342 rows" },
      changedFiles: [
        { path: "src/billing/regions.ts", added: 18, deleted: 4 },
        { path: "src/billing/export.ts", added: 26, deleted: 11 },
      ],
    },
    messages: [
      { kind: "user", text: "Group the billing totals by region and verify the sums before writing the file." },
      { kind: "stream", text: "Grouping 3,412 line items into 6 regions and cross-checking totals" },
    ],
  });

  // C: approval needed (T4; Claude Code asking approval on Studio PC).
  const c = register({
    threadKey: { environmentId: "env-laptop-2c9d", localThreadId: "thread-0001" },
    title: "Docs refresh",
    workspacePath: "D:/repos/docs-site",
    harnessInstanceId: "inst-claude-laptop",
    lifecycle: "attention",
    attentionReason: "approval_needed",
    pendingDecision: {
      kind: "approval",
      verb: "Approve",
      declineVerb: "Deny",
      question: "Claude Code wants to run `git push origin main` after committing the docs refresh.",
      deviceLabelFrom: "Balcony Laptop",
      decisionId: "dec-0001",
    },
    cursor: 7,
    messages: [
      { kind: "user", text: "Refresh the deployment docs for the new billing endpoints and push when green." },
      { kind: "stream", text: "Edited 3 pages; pipeline green; requesting push permission" },
    ],
  });

  // D: the duplicate-host twin on an offline host (identifiers/duplicate case).
  const d = register({
    threadKey: { environmentId: "env-studio-b1e4", localThreadId: "thread-0001" },
    title: "Billing CSV export (office studio)",
    workspacePath: "C:/work/billing-service",
    harnessInstanceId: "inst-codex-studio-office",
    lifecycle: "working",
    reason: "Waiting for host",
    cursor: 3,
    offline: true,
    messages: [
      { kind: "user", text: "Pull the office ledger export and reconcile it against home." },
      { kind: "note", text: "Last confirmed 22:15 yesterday" },
    ],
  });

  // E/F: settled history (review/completion fixture's settled end-state + reuse).
  const e = register({
    threadKey: { environmentId: "env-studio-7f3a", localThreadId: "thread-0100" },
    title: "Ledger import",
    workspacePath: "C:/work/billing-service",
    harnessInstanceId: "inst-codex-studio",
    lifecycle: "settled",
    reviewedCompletionId: "comp-root-009",
    cursor: 28,
    messages: [
      { kind: "user", text: "Import the September ledger archive." },
      { kind: "assistant", text: "Imported 4,109 rows; 3 duplicates skipped." },
    ],
  });
  const f = register({
    threadKey: { environmentId: "env-studio-7f3a", localThreadId: "thread-0099" },
    title: "Schema migration dry run",
    workspacePath: "C:/work/billing-service",
    harnessInstanceId: "inst-deepseek-acp",
    lifecycle: "settled",
    reviewedCompletionId: "comp-root-008",
    cursor: 19,
    messages: [
      { kind: "user", text: "Dry-run the M4 thread index migration." },
      { kind: "assistant", text: "Dry run clean: 0 conflicts, 12 indexes proposed." },
    ],
  });

  // Enrich segments for hover cards (device, workspace, harness/model, status).
  for (const thread of store.threadsById.values()) {
    thread.segment = threads.get(thread.key)?.activeSegment ?? null;
    const envId = thread.threadKey.environmentId;
    thread.host = host(envId);
    thread.hostLabel = store.displayLabels.get(envId) ?? envId;
    thread.isCurrentDevice = thread.host?.isCurrentDevice === true;
    const instance = inst(thread.harnessInstanceId) ?? null;
    thread.instance = instance;
    thread.harnessKind = instance?.harnessKind ?? thread.segment?.harnessKind ?? "codex";
    thread.harnessDisplay = instance?.displayName ?? harnessName(thread.harnessKind);
    thread.modelId =
      instance?.models?.find((m) => m.isDefault)?.modelId ??
      thread.segment?.effectiveModelId ??
      instance?.models?.[0]?.modelId ??
      null;
    thread.connection = thread.offline ? "offline" : (thread.host?.connectionStatus ?? "online");
    thread.lastSeenAt = thread.host?.lastSeenAt ?? null;
  }

  return store;
}

/* ---------------- transitions (states.md T1–T7) ---------------- */

export function transitionSendTurn(store, threadKey, text) {
  const thread = store.threadsById.get(threadKey);
  if (!thread) return { accepted: false, reason: "unknown_thread" };
  if (thread.connection === "offline" || thread.connection === "reconnecting") {
    // T7: commands that require a live host are disabled; draft is kept.
    return { accepted: false, reason: "host_offline", draftPreserved: true };
  }
  thread.lifecycle = "working";
  thread.attentionReason = null;
  thread.pendingDecision = null;
  thread.reason = "Resuming work…";
  thread.messages.push({ kind: "user", text });
  thread.lastCommandId = newCommandId();
  thread.draft = "";
  return { accepted: true, commandId: thread.lastCommandId };
}

/** T2: top-level completion → Needs attention / Ready for review. */
export function transitionComplete(store, threadKey, completion) {
  const thread = store.threadsById.get(threadKey);
  if (!thread) return { accepted: false };
  // K0 review/duplicate: a duplicate completion does not create a second review.
  if (thread.latestRootCompletionId && completion.completionId === thread.latestRootCompletionId) {
    return { accepted: false, duplicate: true };
  }
  thread.lifecycle = "attention";
  thread.attentionReason = "ready_for_review";
  thread.pendingReview = true;
  thread.pendingDecision = null;
  thread.latestRootCompletionId = completion.completionId;
  thread.completion = completion;
  const streaming = thread.messages.find((m) => m.kind === "stream");
  if (streaming) {
    streaming.kind = "assistant";
    streaming.text = completion.summary;
  } else {
    thread.messages.push({ kind: "assistant", text: completion.summary });
  }
  return { accepted: true };
}

/** T4: approval or question → Needs attention (takes precedence over a run). */
export function transitionDecision(store, threadKey, decision) {
  const thread = store.threadsById.get(threadKey);
  if (!thread) return { accepted: false };
  thread.lifecycle = "attention";
  thread.attentionReason = decision.kind === "approval" ? "approval_needed" : decision.kind === "question" ? "question" : "decision";
  thread.pendingDecision = decision;
  return { accepted: true };
}

/** T5: child completion — no row move, no review, no announcement. */
export function transitionChildCompletion(store, threadKey, note) {
  const thread = store.threadsById.get(threadKey);
  if (!thread) return { accepted: false };
  thread.messages.push({ kind: "note", text: note ?? "Subtask finished; the run continues." });
  return { accepted: true, actionable: false };
}

/**
 * T3: mark reviewed & settle. K0 review semantics: a settle referencing an
 * older completion than the pending one is rejected stale and cannot clear
 * the newer review.
 */
export function transitionSettle(store, threadKey, targetCompletionId) {
  const thread = store.threadsById.get(threadKey);
  if (!thread || !thread.pendingReview) return { accepted: false, reason: "no_pending_review" };
  if (thread.latestRootCompletionId && targetCompletionId !== thread.latestRootCompletionId) {
    return { accepted: false, stale: true, reason: "rejected_stale" };
  }
  thread.lifecycle = "settled";
  thread.attentionReason = null;
  thread.pendingReview = false;
  thread.reviewedCompletionId = targetCompletionId;
  thread.activeSettlementId = `stl-${targetCompletionId.slice(-4)}`;
  return { accepted: true, settlementId: thread.activeSettlementId };
}

/** Undo: keyed to its exact settlement; cannot mask a newer completion. */
export function transitionUndoSettle(store, threadKey) {
  const thread = store.threadsById.get(threadKey);
  if (!thread || thread.lifecycle !== "settled" || !thread.activeSettlementId) {
    return { accepted: false, reason: "no_settlement" };
  }
  if (thread.pendingDecision) return { accepted: false, stale: true, reason: "newer_decision" };
  if (thread.latestRootCompletionId && thread.reviewedCompletionId !== thread.latestRootCompletionId) {
    return { accepted: false, stale: true };
  }
  thread.lifecycle = "attention";
  thread.attentionReason = "ready_for_review";
  thread.pendingReview = true;
  thread.reviewedCompletionId = null;
  return { accepted: true };
}

/** Reopen the exact settled result for review while retaining the settlement record. */
export function transitionRecoverReview(store, threadKey, completionId) {
  const thread = store.threadsById.get(threadKey);
  if (thread?.lifecycle !== "settled" || !completionId ||
      thread.reviewedCompletionId !== completionId ||
      thread.latestRootCompletionId !== completionId ||
      thread.completion?.completionId !== completionId) {
    return { accepted: false, reason: "stale_settlement" };
  }
  if (thread.pendingDecision) return { accepted: false, reason: "newer_decision" };
  thread.lifecycle = "attention";
  thread.attentionReason = "ready_for_review";
  thread.pendingReview = true;
  return { accepted: true };
}

/** T3 follow-up: request changes → Working (restarts work). */
export function transitionRequestChanges(store, threadKey, followUp) {
  const thread = store.threadsById.get(threadKey);
  if (!thread) return { accepted: false };
  if (thread.pendingReview === false && thread.lifecycle !== "attention") {
    // A settled thread gets new work instead (T6) — same row reused.
  }
  thread.lifecycle = "working";
  thread.attentionReason = null;
  thread.pendingReview = false;
  thread.pendingDecision = null;
  thread.reason = "Applying requested changes…";
  thread.messages.push({ kind: "user", text: followUp });
  return { accepted: true, commandId: newCommandId() };
}

/** Resolve a decision: approval yes → work continues (T4→T1); deny stays visible. */
export function transitionResolveDecision(store, threadKey, approve, note) {
  const thread = store.threadsById.get(threadKey);
  if (!thread || !thread.pendingDecision) return { accepted: false };
  const decision = thread.pendingDecision;
  thread.pendingDecision = null;
  if (approve) {
    thread.lifecycle = "working";
    thread.attentionReason = null;
    thread.reason = "Continuing after approval…";
    thread.messages.push({ kind: "note", text: note ?? `Approved: ${decision.question}` });
    return { accepted: true, next: "working" };
  }
  // A denial needing disposition stays visible for review.
  thread.lifecycle = "attention";
  thread.attentionReason = "decision";
  thread.pendingDecision = null;
  thread.messages.push({ kind: "note", text: note ?? `Denied: ${decision.question}` });
  return { accepted: true, next: "attention" };
}

/** T7: connection drops; rows keep last confirmed group; nothing re-sorts. */
export function transitionDisconnect(store, threadKey) {
  const thread = store.threadsById.get(threadKey);
  if (!thread) return { accepted: false };
  thread.connection = "reconnecting";
  store.connectionLostAt = new Date();
  return { accepted: true };
}

export function transitionReconnect(store, threadKey) {
  const thread = store.threadsById.get(threadKey);
  if (!thread) return { accepted: false };
  thread.connection = thread.host?.connectionStatus ?? "online";
  thread.offline = false;
  store.connectionLostAt = null;
  return { accepted: true };
}

/* ---------------- projection ---------------- */

export function sectionOf(thread) {
  switch (thread.lifecycle) {
    case "attention": return "attention";
    case "working": return "working";
    case "settled": return "settled";
    default: return "working";
  }
}

export function reasonLineOf(thread) {
  if (thread.lifecycle === "attention") {
    if (thread.pendingDecision) {
      return thread.pendingDecision.kind === "approval" ? ATTENTION_REASONS.approval_needed : ATTENTION_REASONS.question;
    }
    return ATTENTION_REASONS[thread.attentionReason] ?? ATTENTION_REASONS.ready_for_review;
  }
  if (thread.lifecycle === "working") {
    return thread.connection === "offline"
      ? `Offline · last seen ${shortTime(thread.lastSeenAt)}`
      : (thread.reason ?? "Working");
  }
  if (thread.lifecycle === "settled") return "Settled";
  return "";
}

export function shortTime(isoLike) {
  if (!isoLike) return "";
  const date = new Date(isoLike);
  if (Number.isNaN(date.getTime())) return "";
  const hh = String(date.getHours()).padStart(2, "0");
  const mm = String(date.getMinutes()).padStart(2, "0");
  return `${hh}:${mm}`;
}
