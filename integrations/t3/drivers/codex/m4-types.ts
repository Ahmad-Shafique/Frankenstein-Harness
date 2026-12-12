/**
 * M4/1 wire types for the Codex driver binding (contract M4/1 =
 * ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581).
 *
 * Event envelopes mirror the K0 cursor schema (`tests/fixtures/m4/contracts/cursor/*.json`,
 * `docs/contracts/m4/schemas/cursor.schema.json`): per-thread monotonic `sequence`,
 * `eventKind`, `summary`, `recordedAt`, and native correlation ids.
 */

/** JSON-RPC 2.0 message shapes (newline-delimited on stdio, per T3 `effect-codex-app-server`). */
export interface JsonRpcRequest {
  jsonrpc: "2.0";
  id: number | string;
  method: string;
  params?: unknown;
}

export interface JsonRpcNotification {
  jsonrpc: "2.0";
  method: string;
  params?: unknown;
}

export interface JsonRpcResponse {
  jsonrpc: "2.0";
  id: number | string;
  result?: unknown;
  error?: { code: number; message: string; data?: unknown };
}

export type JsonRpcMessage = JsonRpcRequest | JsonRpcNotification | JsonRpcResponse;

/** `sessionOwnership` per K0 capabilities schema: managed start vs attached existing desktop session. */
export type SessionOwnership = "managed" | "attached_desktop";

/** K0 harness kinds (subset relevant to the Codex driver). */
export type HarnessKind = "codex";

/** One driver event mapped onto the M4/1 ThreadEvent shape. */
export interface M4DriverEvent {
  /** Native codex thread id (the `thread/resume` continuation identity). */
  nativeThreadId: string;
  /** Native turn id when the event belongs to a turn. */
  nativeTurnId: string | null;
  /** Monotonic per-thread driver sequence starting at 1 (M4/1 cursor semantics). */
  sequence: number;
  /** Which binding segment produced the event (changes on resume, key stays stable). */
  segmentId: string;
  /** M4/1 event kind, e.g. `turn_submitted`, `agent_message_delta`, `turn_completed`, `approval_requested`. */
  eventKind: string;
  /** Human-readable summary (redaction happens upstream; driver keeps short text). */
  summary: string;
  /** ISO-8601 recorded-at from the host clock or the native payload when present. */
  recordedAt: string;
  /** Root completion id for turn_completed events. */
  completionId: string | null;
  /** Approval/decision id for approval events. */
  decisionId: string | null;
}

/** Model catalog entry per K0 capabilities schema (`docs/contracts/m4/schemas/capabilities.schema.json`). */
export interface M4ModelDescriptor {
  modelId: string;
  displayName: string;
  availability: "available" | "unavailable";
  unavailableReason: string | null;
  isDefault: boolean;
  supportsNextTurnSwitch: boolean;
  requiresFreshSession: boolean;
}

export interface M4ThreadBinding {
  /** Durable M4/1 thread key halves. */
  environmentId: string;
  localThreadId: string;
  /** Native codex thread id — the resume key. */
  nativeThreadId: string;
  harnessInstanceId: string;
  harnessKind: HarnessKind;
  sessionOwnership: SessionOwnership;
  segmentId: string;
  effectiveModelId: string | null;
  createdAt: string;
}

export interface M4TurnReceipt {
  commandId: string;
  receiptId: string;
  nativeThreadId: string;
  nativeTurnId: string | null;
  outcome: "applied" | "replayed" | "rejected_stale" | "rejected_unavailable" | "uncertain";
  deduplicated: boolean;
  effectApplied: boolean | null;
}

export interface M4CapabilityEntry {
  capability:
    | "start_session"
    | "attach_desktop_session"
    | "submit_turn"
    | "stream_events"
    | "approval_decision"
    | "interrupt"
    | "resume_session"
    | "model_switch_next_turn"
    | "cross_harness_handoff";
  status: "available" | "unavailable";
  reason: string | null;
}

export interface M4InstanceDescriptor {
  harnessInstanceId: string;
  environmentId: string;
  harnessKind: HarnessKind;
  displayName: string;
  accountAlias: string;
  sessionOwnership: SessionOwnership;
  bridgeStatus: "ready" | "starting" | "stopped" | "degraded";
  capabilities: M4CapabilityEntry[];
  models: M4ModelDescriptor[];
}
