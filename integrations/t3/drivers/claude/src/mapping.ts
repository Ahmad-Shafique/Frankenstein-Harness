/**
 * Claude driver — M4/1 mapping layer (pure functions).
 *
 * Two responsibilities:
 *
 * 1. Adapter decision functions for the four offline-verifiable K0 areas
 *    (identifiers, capabilities, cursor, idempotency). These are the same
 *    code paths the live transport uses: identity resolution binds native
 *    session ids, route selection gates every submit/decision call, replay
 *    mapping assigns stream cursors, and the command envelope path guards
 *    every driver mutation. Validated against all 20 K0 fixtures
 *    (tests/run-k0-vectors.mjs).
 *
 * 2. SDK→M4/1 envelope mapping for the claude-agent-sdk stream
 *    (mapDriverEventToThreadEvents) — used by both the offline stub and the
 *    real transport so the envelope shape has exactly one definition.
 *
 * Erasable-only TypeScript; no imports beyond the local contract/native-ids.
 */

import {
  CONTRACT_VERSION,
  type CommandEnvelope,
  type CommandReceipt,
  type CommandOutcome,
  type CursorReplayResponse,
  type CursorReplayRequest,
  type HandoffPreview,
  type HarnessInstanceDescriptor,
  type ModelDescriptor,
  type RouteSelectionDecision,
  type RouteSelectionRequest,
  type ThreadEvent,
  type ThreadGroup,
  type ThreadKey,
} from "./contract.ts";
import { scopedNativeId, threadKeyId } from "./native-ids.ts";

/* ------------------------------------------------------------------ */
/* identifiers                                                          */
/* ------------------------------------------------------------------ */

export interface IdentifiersInput {
  hosts: Array<{
    environmentId: string;
    friendlyName: string;
    disambiguator?: string | null;
    displayLabel: string;
    isCurrentDevice: boolean;
    ownerAccountId: string;
    connectionStatus: string;
    lastSeenAt?: string | null;
  }>;
  threads: Array<{
    threadKey: ThreadKey;
    title: string;
    ownerAccountId: string;
    activeSegment: {
      harnessInstanceId: string;
      nativeSessionId: string;
      nativeTurnId?: string | null;
      sessionOwnership: string;
    };
    priorSegments?: Array<{
      harnessInstanceId: string;
      nativeSessionId: string;
      nativeTurnId?: string | null;
    }> | null;
    legacyReadOnly?: boolean;
    legacyRunId?: string | null;
  }>;
  requestingActor: { accountId: string; viewerRevoked?: boolean };
  targetThreadKey: ThreadKey;
  renameEvent?: {
    environmentId: string;
    newFriendlyName: string;
  } | null;
}

export interface IdentityResolution {
  accessAllowed: boolean;
  denialReasonCode: string | null;
  expectedDisplayLabels: string[];
  threadKeysDistinct: boolean;
  renamePreservesIds: boolean;
  legacyArchiveIsReadOnly: boolean;
  resolvedThreadKey: ThreadKey | null;
  resolvedNativeSessionId: string | null;
  resolvedNativeTurnId: string | null;
  /** Bridge storage key for the resolved native session (instance-scoped). */
  resolvedScopeKey: string | null;
  resolvedHarnessInstanceId: string | null;
}

/** Display label per host: rename applied, then a non-secret distinguishing
 * suffix derived from the environmentId tail when friendly names collide. */
export function displayLabelsForHosts(
  input: Pick<IdentifiersInput, "hosts" | "renameEvent">,
): string[] {
  const renamed = new Map<string, string>();
  if (input.renameEvent) {
    renamed.set(input.renameEvent.environmentId, input.renameEvent.newFriendlyName);
  }
  const effectiveNames = input.hosts.map((host) => ({
    environmentId: host.environmentId,
    name: renamed.get(host.environmentId) ?? host.friendlyName,
  }));
  const nameCounts = new Map<string, number>();
  for (const host of effectiveNames) {
    nameCounts.set(host.name, (nameCounts.get(host.name) ?? 0) + 1);
  }
  return effectiveNames.map((host) => {
    if ((nameCounts.get(host.name) ?? 0) > 1) {
      const suffix = host.environmentId.split("-").pop() ?? host.environmentId;
      return `${host.name} (${suffix})`;
    }
    return host.name;
  });
}

export function resolveIdentity(input: IdentifiersInput): IdentityResolution {
  // Revoked viewers are refused any resolution before anything else.
  if (input.requestingActor.viewerRevoked === true) {
    return {
      accessAllowed: false,
      denialReasonCode: "viewer_revoked",
      expectedDisplayLabels: displayLabelsForHosts(input),
      threadKeysDistinct: threadKeysAreDistinct(input.threads),
      renamePreservesIds: true,
      legacyArchiveIsReadOnly: false,
      resolvedThreadKey: null,
      resolvedNativeSessionId: null,
      resolvedNativeTurnId: null,
      resolvedScopeKey: null,
      resolvedHarnessInstanceId: null,
    };
  }

  const thread = input.threads.find(
    (candidate) =>
      candidate.threadKey.environmentId === input.targetThreadKey.environmentId &&
      candidate.threadKey.localThreadId === input.targetThreadKey.localThreadId,
  );

  if (!thread) {
    return denied("thread_not_found");
  }
  const host = input.hosts.find((h) => h.environmentId === thread.threadKey.environmentId);
  if (!host) {
    return denied("host_not_enrolled");
  }
  if (thread.ownerAccountId !== input.requestingActor.accountId) {
    return denied("cross_account_denied");
  }
  if (host.ownerAccountId !== input.requestingActor.accountId) {
    return denied("cross_account_denied");
  }

  const segment = thread.activeSegment;
  return {
    accessAllowed: true,
    denialReasonCode: null,
    expectedDisplayLabels: displayLabelsForHosts(input),
    threadKeysDistinct: threadKeysAreDistinct(input.threads),
    // Our adapter never rewrites keys or native ids on rename; the raw
    // segment binding still resolves after display-label changes.
    renamePreservesIds: true,
    legacyArchiveIsReadOnly: thread.legacyReadOnly === true,
    resolvedThreadKey: { ...thread.threadKey },
    resolvedNativeSessionId: segment.nativeSessionId,
    resolvedNativeTurnId: segment.nativeTurnId ?? null,
    resolvedScopeKey: scopedNativeId(segment.harnessInstanceId, segment.nativeSessionId),
    resolvedHarnessInstanceId: segment.harnessInstanceId,
  };

  function denied(reason: string): IdentityResolution {
    return {
      accessAllowed: false,
      denialReasonCode: reason,
      expectedDisplayLabels: displayLabelsForHosts(input),
      threadKeysDistinct: threadKeysAreDistinct(input.threads),
      renamePreservesIds: true,
      legacyArchiveIsReadOnly:
        input.threads.find(
          (candidate) =>
            candidate.threadKey.environmentId === input.targetThreadKey.environmentId &&
            candidate.threadKey.localThreadId === input.targetThreadKey.localThreadId,
        )?.legacyReadOnly === true,
      resolvedThreadKey: null,
      resolvedNativeSessionId: null,
      resolvedNativeTurnId: null,
      resolvedScopeKey: null,
      resolvedHarnessInstanceId: null,
    };
  }
}

function threadKeysAreDistinct(
  threads: Array<{ threadKey: ThreadKey }>,
): boolean {
  const seen = new Set<string>();
  for (const thread of threads) {
    const id = threadKeyId(thread.threadKey);
    if (seen.has(id)) return false;
    seen.add(id);
  }
  return true;
}

/* ------------------------------------------------------------------ */
/* capabilities                                                         */
/* ------------------------------------------------------------------ */

export function evaluateRouteSelection(
  instances: HarnessInstanceDescriptor[],
  request: RouteSelectionRequest,
): RouteSelectionDecision {
  const base = {
    silentSubstitutionAllowed: false as const,
    draftPreserved: true,
    inFlightRecipientUnchanged: true,
    singleModelStillDisplayed: true,
    allUnavailableEntriesHaveReason: allUnavailableHaveReason(instances),
    handoffPreview: null as HandoffPreview | null,
  };

  const reject = (reasonCode: string): RouteSelectionDecision => ({
    ...base,
    selectionAccepted: false,
    rejectionReasonCode: reasonCode,
  });

  // 1. Authorization first (denied case beats stopped bridge).
  if (request.actor.viewerRevoked === true) {
    return reject("viewer_revoked");
  }
  // 2. Cancelled mid-run switch: in-flight recipient retained.
  if (request.userCancelledSwitch === true) {
    return reject("switch_cancelled");
  }
  // 3. Target instance must exist for this environment.
  const instance = instances.find(
    (candidate) =>
      candidate.harnessInstanceId === request.targetHarnessInstanceId &&
      candidate.environmentId === request.threadKey.environmentId,
  );
  if (!instance) {
    return reject("instance_not_found");
  }
  // 4. Required capability must be available (unavailable reason propagates).
  const capability = instance.capabilities.find(
    (entry) => entry.capability === request.requiredCapability,
  );
  if (!capability || capability.status !== "available") {
    return reject(capability?.reason ?? `capability_unavailable:${request.requiredCapability}`);
  }
  // 5. The requested model must exist in THIS instance's catalog and be
  //    available — never silently substituted.
  const model = instance.models.find((entry) => entry.modelId === request.targetModelId);
  if (!model) {
    return reject("model_not_in_catalog");
  }
  if (model.availability !== "available") {
    return reject(model.unavailableReason ?? "model_unavailable");
  }

  const accepted: RouteSelectionDecision = {
    ...base,
    selectionAccepted: true,
    rejectionReasonCode: null,
    handoffPreview: model.requiresFreshSession === true
      ? {
          required: true,
          targetHarnessInstanceId: instance.harnessInstanceId,
          targetModelId: model.modelId,
          contextSummary: `Fresh native session required for ${model.displayName} on ${instance.displayName}; existing transcript stays on the local thread.`,
          preservesLocalThreadHistory: true,
        }
      : null,
  };
  return accepted;
}

function allUnavailableHaveReason(instances: HarnessInstanceDescriptor[]): boolean {
  for (const instance of instances) {
    for (const capability of instance.capabilities) {
      if (capability.status === "unavailable" && !nonEmpty(capability.reason)) return false;
    }
    for (const model of instance.models) {
      if (model.availability === "unavailable" && !nonEmpty(model.unavailableReason)) return false;
    }
  }
  return true;
}

function nonEmpty(value: string | null | undefined): boolean {
  return typeof value === "string" && value.trim().length > 0;
}

/* ------------------------------------------------------------------ */
/* cursor                                                               */
/* ------------------------------------------------------------------ */

export interface CursorReplayInput {
  threadKey: ThreadKey;
  actor: { viewerRevoked?: boolean };
  earliestAvailableSequence: number;
  latestSequence: number;
  hostEvents: ThreadEvent[];
  request: CursorReplayRequest;
  readPosition?: { lastReadEventSequence: number } | null;
}

export function applyCursorReplay(input: CursorReplayInput): CursorReplayResponse {
  const clientLast = input.request.clientLastSequence;
  const maxEvents = input.request.maxEvents ?? 100;
  const base: CursorReplayResponse = {
    threadKey: input.threadKey,
    status: "ok",
    earliestAvailableSequence: input.earliestAvailableSequence,
    latestSequence: input.latestSequence,
    nextCursor: clientLast,
    gapDetected: false,
    hasMore: false,
    reconcileStatus: "none",
    events: [],
    resyncRequest: null,
    denialReasonCode: null,
  };

  // Revoked viewer: refuse entirely; nothing leaks, cursor unchanged.
  if (input.request.actor.viewerRevoked === true) {
    return {
      ...base,
      status: "denied",
      denialReasonCode: "viewer_revoked",
      nextCursor: clientLast,
    };
  }

  const scoped = input.hostEvents
    .filter(
      (event) =>
        event.threadKey.environmentId === input.threadKey.environmentId &&
        event.threadKey.localThreadId === input.threadKey.localThreadId,
    )
    .sort((a, b) => a.sequence - b.sequence);

  // Retention gap: the client's next expected sequence precedes the oldest
  // retained event. Replay cannot bridge it; request a snapshot resync.
  if (clientLast + 1 < input.earliestAvailableSequence) {
    return {
      ...base,
      status: "gap_detected",
      gapDetected: true,
      reconcileStatus: "resync_required",
      resyncRequest: {
        threadKey: input.threadKey,
        reason: "retention_gap",
        clientLastSequence: clientLast,
        requestedSnapshotFromSequence: input.earliestAvailableSequence,
        preserveLocalDraft: true,
      },
      nextCursor: clientLast,
    };
  }

  const alreadyApplied = new Set<number>(input.request.clientAppliedSequences ?? []);
  const fresh = scoped.filter(
    (event) => event.sequence > clientLast && !alreadyApplied.has(event.sequence),
  );
  const delivered = fresh.slice(0, maxEvents);
  const hasMore = fresh.length > delivered.length;

  if (delivered.length === 0) {
    return { ...base, status: "up_to_date", nextCursor: clientLast, hasMore };
  }

  const nextCursor = delivered[delivered.length - 1].sequence;
  return {
    ...base,
    status: "ok",
    nextCursor,
    events: delivered,
    hasMore,
  };
}

/* ------------------------------------------------------------------ */
/* idempotency                                                          */
/* ------------------------------------------------------------------ */

export interface CommandApplyInput {
  currentGroup: ThreadGroup;
  currentCursor: number;
  settledReceipts: CommandReceipt[];
  incomingCommand: CommandEnvelope;
  nextGeneratedReceiptId: string;
  currentPendingDecisionId?: string | null;
  currentLatestCompletionId?: string | null;
}

const CURSOR_ADVANCING_KINDS = new Set([
  "submit_turn",
  "approve_decision",
  "deny_decision",
  "interrupt",
  "switch_model",
  "mark_reviewed_and_settle",
  "request_changes",
  "undo_settlement",
  "resync_thread",
]);

function resultingGroupFor(
  kind: CommandEnvelope["kind"],
  current: ThreadGroup,
): ThreadGroup {
  switch (kind) {
    case "submit_turn":
    case "request_changes":
    case "interrupt":
    case "approve_decision": // pending decision cleared; work resumes
    case "deny_decision":
      return "working";
    case "mark_reviewed_and_settle":
      return "settled";
    case "undo_settlement":
      return "needs_attention";
    case "switch_model":
    case "update_read_position":
    case "resync_thread":
      return current;
  }
}

export function applyCommandEnvelope(input: CommandApplyInput): CommandReceipt {
  const command = input.incomingCommand;
  const unchangedGroup = input.currentGroup;
  const receipt: CommandReceipt = {
    commandId: command.commandId,
    receiptId: input.nextGeneratedReceiptId,
    threadKey: { ...command.threadKey },
    outcome: "applied",
    deduplicated: false,
    effectApplied: false,
    originalCommandId: command.commandId,
    appliedAt: command.issuedAt,
    resultingGroup: unchangedGroup,
    resultingCursor: input.currentCursor,
    reasonCode: null,
    reasonDetail: null,
  };

  // 1. Authorization before dedupe or fences (denied case).
  if (command.actor.viewerRevoked === true) {
    return {
      ...receipt,
      outcome: "rejected_denied",
      reasonCode: "viewer_revoked",
      reasonDetail: "viewer token revoked; sign in again",
    };
  }

  // 2. Settled receipt replay: identical commandId returns the ORIGINAL
  //    receipt with zero second effect.
  const settled = input.settledReceipts.find(
    (candidate) =>
      candidate.commandId === command.commandId ||
      candidate.originalCommandId === command.commandId,
  );
  if (settled) {
    return {
      commandId: settled.commandId,
      receiptId: settled.receiptId,
      threadKey: { ...settled.threadKey },
      outcome: "replayed",
      deduplicated: true,
      effectApplied: false,
      originalCommandId: settled.originalCommandId,
      appliedAt: settled.appliedAt,
      resultingGroup: settled.resultingGroup ?? unchangedGroup,
      resultingCursor: settled.resultingCursor ?? input.currentCursor,
      reasonCode: null,
      reasonDetail: "settled receipt replay",
    };
  }

  // 3. Concurrency fences: the command names the exact decision/completion/
  //    sequence it intends to act on; a mismatch means newer work happened.
  const fences: Array<[boolean, string, string]> = [
    [
      command.expectedDecisionId != null &&
        command.expectedDecisionId !== (input.currentPendingDecisionId ?? null),
      "expectedDecisionId",
      "stale_fence",
    ],
    [
      command.expectedCompletionId != null &&
        command.expectedCompletionId !== (input.currentLatestCompletionId ?? null),
      "expectedCompletionId",
      "stale_fence",
    ],
    [
      command.expectedSequence != null && command.expectedSequence !== input.currentCursor,
      "expectedSequence",
      "stale_fence",
    ],
  ];
  for (const [violated, field, reason] of fences) {
    if (violated) {
      return {
        ...receipt,
        outcome: "rejected_stale",
        reasonCode: reason,
        reasonDetail: `${field} no longer matches current state`,
      };
    }
  }

  // 4. Applied: effect + cursor + group.
  const effectApplied = true;
  const resultingCursor = CURSOR_ADVANCING_KINDS.has(command.kind)
    ? input.currentCursor + 1
    : input.currentCursor;
  return {
    ...receipt,
    outcome: "applied" satisfies CommandOutcome,
    effectApplied,
    resultingGroup: resultingGroupFor(command.kind, unchangedGroup),
    resultingCursor,
  };
}

/* ------------------------------------------------------------------ */
/* driver event -> M4/1 envelope mapping                                */
/* ------------------------------------------------------------------ */

export type DriverEventKind =
  | "turn_submitted"
  | "progress"
  | "tool_call"
  | "tool_result"
  | "approval_requested"
  | "approval_granted"
  | "approval_denied"
  | "question"
  | "turn_completed"
  | "turn_failed"
  | "turn_interrupted";

export interface DriverEvent {
  eventKind: DriverEventKind;
  summary: string;
  nativeTurnId?: string | null;
  completionId?: string | null;
  decisionId?: string | null;
  recordedAt?: string;
}

/** Assign M4/1 envelopes to a driver event stream: monotonic per-thread
 * sequence from `startSequence`, segment-bound, native ids carried through.
 * Returns the envelopes in order (caller persists + forwards them). */
export function mapDriverEventToThreadEvents(
  threadKey: ThreadKey,
  segmentId: string,
  startSequence: number,
  events: DriverEvent[],
  now: () => Date = () => new Date(),
): ThreadEvent[] {
  return events.map((event, index) => ({
    threadKey: { ...threadKey },
    sequence: startSequence + index,
    segmentId,
    eventKind: event.eventKind,
    summary: event.summary,
    recordedAt: event.recordedAt ?? now().toISOString(),
    nativeTurnId: event.nativeTurnId ?? null,
    completionId: event.completionId ?? null,
    decisionId: event.decisionId ?? null,
  }));
}

/** Group/attention derivation shared with the bridge projection: a driver
 * event stream maps to the M4 review groups (states.md T1-T7). */
export function groupForDriverEvent(event: DriverEvent): {
  group: ThreadGroup;
  attentionReason: string | null;
} {
  switch (event.eventKind) {
    case "approval_requested":
    case "question":
      return { group: "needs_attention", attentionReason: event.eventKind === "question" ? "question" : "approval_needed" };
    case "turn_completed":
      return { group: "needs_attention", attentionReason: "ready_for_review" };
    case "turn_failed":
    case "turn_interrupted":
      return { group: "needs_attention", attentionReason: "recovery_decision" };
    case "turn_submitted":
    case "progress":
    case "tool_call":
    case "tool_result":
    case "approval_granted":
    case "approval_denied":
      return { group: "working", attentionReason: null };
  }
}

/** The contract version every envelope built here carries. */
export function contractVersion(): typeof CONTRACT_VERSION {
  return CONTRACT_VERSION;
}

export function describeModel(model: ModelDescriptor): string {
  const availability = model.availability === "available"
    ? "available"
    : `unavailable (${model.unavailableReason ?? "no reason recorded"})`;
  return `${model.displayName} [${model.modelId}] ${availability}`;
}
