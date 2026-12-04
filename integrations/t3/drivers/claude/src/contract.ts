/**
 * M4/1 contract surface mirrored for the Claude driver adapter.
 *
 * Source of truth: docs/contracts/m4/ (version M4/1, manifest SHA
 * ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581).
 * These are LOCAL structural mirrors (schemas live in docs/contracts/m4/schemas;
 * no runtime import between product areas). K0 fixtures under
 * tests/fixtures/m4/contracts/ are the executable bytes this adapter is
 * validated against.
 *
 * Erasable-only TypeScript: runs directly under Node >= 22.18 type stripping.
 */

export const CONTRACT_VERSION = "M4/1" as const;

export type HarnessKind = "codex" | "claude_code" | "deepseek_harness" | "kimi_desktop" | "zcode";

/** K0 common.schema: managed = T3 owns the session lifecycle; attached_desktop =
 * the session already exists under the desktop's own identity. */
export type SessionOwnership = "managed" | "attached_desktop";

export type BridgeStatus = "ready" | "starting" | "stopped" | "degraded";

export type HostConnectionStatus = "online" | "offline" | "reconnecting" | "unauthorized";

export type HarnessCapability =
  | "start_session"
  | "attach_desktop_session"
  | "submit_turn"
  | "stream_events"
  | "approval_decision"
  | "interrupt"
  | "resume_session"
  | "model_switch_next_turn"
  | "cross_harness_handoff";

export interface ThreadKey {
  environmentId: string;
  localThreadId: string;
}

export interface ActorContext {
  accountId: string;
  clientId: string;
  deviceLabel: string;
  viewerTokenId?: string | null;
  viewerRevoked?: boolean;
}

export interface ThreadEvent {
  threadKey: ThreadKey;
  sequence: number;
  segmentId: string;
  eventKind: string;
  summary: string;
  recordedAt: string;
  nativeTurnId?: string | null;
  completionId?: string | null;
  decisionId?: string | null;
}

export interface CommandEnvelope {
  contractVersion: typeof CONTRACT_VERSION;
  commandId: string;
  threadKey: ThreadKey;
  actor: ActorContext;
  kind: CommandKind;
  issuedAt: string;
  expectedCompletionId?: string | null;
  expectedDecisionId?: string | null;
  expectedSequence?: number | null;
  payload?: Record<string, unknown> | null;
}

export type CommandKind =
  | "submit_turn"
  | "approve_decision"
  | "deny_decision"
  | "interrupt"
  | "switch_model"
  | "mark_reviewed_and_settle"
  | "request_changes"
  | "undo_settlement"
  | "update_read_position"
  | "resync_thread";

export type CommandOutcome =
  | "applied"
  | "replayed"
  | "rejected_stale"
  | "rejected_denied"
  | "rejected_unavailable"
  | "reconciliation_pending";

export interface CommandReceipt {
  commandId: string;
  receiptId: string;
  threadKey: ThreadKey;
  outcome: CommandOutcome;
  deduplicated: boolean;
  effectApplied: boolean;
  originalCommandId: string;
  appliedAt: string;
  resultingGroup?: ThreadGroup | null;
  resultingCursor?: number | null;
  reasonCode?: string | null;
  reasonDetail?: string | null;
}

export type ThreadGroup = "needs_attention" | "working" | "settled";

export type ReplayStatus = "ok" | "up_to_date" | "gap_detected" | "resync_required" | "denied";

export interface CursorReplayRequest {
  threadKey: ThreadKey;
  actor: ActorContext;
  clientLastSequence: number;
  clientAppliedSequences?: number[] | null;
  maxEvents?: number;
  hasUnsentLocalDraft?: boolean;
}

export interface CursorReplayResponse {
  threadKey: ThreadKey;
  status: ReplayStatus;
  earliestAvailableSequence: number;
  latestSequence: number;
  nextCursor: number;
  gapDetected: boolean;
  hasMore: boolean;
  reconcileStatus: "none" | "reconciliation_required" | "resync_required" | "reconciled";
  events: ThreadEvent[];
  resyncRequest?: {
    threadKey: ThreadKey;
    reason: string;
    clientLastSequence: number;
    requestedSnapshotFromSequence: number;
    preserveLocalDraft: boolean;
  } | null;
  denialReasonCode?: string | null;
}

export interface CapabilityEntry {
  capability: HarnessCapability;
  status: "available" | "unavailable";
  reason?: string | null;
}

export interface ModelDescriptor {
  modelId: string;
  displayName: string;
  availability: "available" | "unavailable";
  unavailableReason?: string | null;
  isDefault?: boolean;
  supportsNextTurnSwitch?: boolean;
  requiresFreshSession?: boolean;
}

export interface HarnessInstanceDescriptor {
  harnessInstanceId: string;
  environmentId: string;
  harnessKind: HarnessKind;
  displayName: string;
  accountAlias: string;
  sessionOwnership: SessionOwnership;
  bridgeStatus: BridgeStatus;
  capabilities: CapabilityEntry[];
  models: ModelDescriptor[];
  refreshedAt: string;
}

export interface RouteSelectionRequest {
  threadKey: ThreadKey;
  actor: ActorContext;
  targetHarnessInstanceId: string;
  targetModelId: string;
  requiredCapability: HarnessCapability;
  hasInFlightTurn?: boolean;
  inFlightHarnessInstanceId?: string | null;
  inFlightModelId?: string | null;
  userCancelledSwitch?: boolean;
}

export interface HandoffPreview {
  required: boolean;
  targetHarnessInstanceId: string;
  targetModelId: string;
  contextSummary: string;
  preservesLocalThreadHistory: boolean;
}

export interface RouteSelectionDecision {
  selectionAccepted: boolean;
  rejectionReasonCode: string | null;
  /** Always false per M4/1 (silentSubstitutionAllowed const false). */
  silentSubstitutionAllowed: false;
  draftPreserved: boolean;
  inFlightRecipientUnchanged: boolean;
  singleModelStillDisplayed: boolean;
  allUnavailableEntriesHaveReason: boolean;
  handoffPreview: HandoffPreview | null;
}

/** Execution segment binding (identifiers.schema). Claude fills
 * nativeSessionId with the SDK session UUID and nativeTurnId per turn. */
export interface ExecutionSegmentBinding {
  segmentId: string;
  harnessInstanceId: string;
  harnessKind: HarnessKind;
  accountRef: string;
  sessionOwnership: SessionOwnership;
  nativeSessionId: string;
  nativeTurnId?: string | null;
  effectiveModelId?: string | null;
  segmentStartSequence: number;
  segmentCursor: number;
}
