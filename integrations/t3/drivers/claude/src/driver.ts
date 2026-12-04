/**
 * Claude driver adapter — M4/1 capability surface over a `ClaudeTransport`.
 *
 * Capability surface (M4/1 HarnessCapability for claude_code):
 * - start_session        available — T3 spawns a fresh native session (managed lifecycle)
 * - attach_desktop_session available — resume by native session UUID in the same
 *   CLAUDE_CONFIG_DIR (desktop continuity); ownership becomes attached_desktop
 * - submit_turn          available
 * - stream_events        available
 * - approval_decision    available — permission prompts map to approval_requested /
 *   approval_granted / approval_denied events keyed by decisionId
 * - interrupt            available
 * - resume_session       available
 * - model_switch_next_turn available — Claude Code model changes take effect on the
 *   next turn; in-flight turns keep their model (no silent substitution)
 * - cross_harness_handoff UNAVAILABLE — reason: no cross-harness session handoff protocol
 *
 * sessionOwnership decision (K0 capabilities schema):
 * - Sessions this driver starts are **managed** (T3 owns the lifecycle; the native
 *   session UUID is recorded at start).
 * - Resume of a session created by the desktop Claude CLI is **attached_desktop**
 *   (the session exists under the desktop's own identity; we attach by native id,
 *   config-dir scoped via `claudeContinuationKey`).
 * The instance descriptor below advertises `managed` (the default lifecycle) with the
 * attach capability available — the ownership of a given *segment* follows its origin.
 *
 * Erasable-only TypeScript; runs under Node >= 22.18 type stripping.
 */

import {
  applyCommandEnvelope,
  applyCursorReplay,
  groupForDriverEvent,
  mapDriverEventToThreadEvents,
  resolveIdentity,
  evaluateRouteSelection,
  type CommandApplyInput,
  type CursorReplayInput,
  type DriverEvent,
  type IdentifiersInput,
} from "./mapping.ts";
import { claudeContinuationKey, resolveNativeBinding, scopedNativeId } from "./native-ids.ts";
import {
  ScriptedClaudeTransport,
  type ClaudeSessionHandle,
  type ClaudeTransport,
} from "./transport.ts";
import type {
  CapabilityEntry,
  ExecutionSegmentBinding,
  HarnessInstanceDescriptor,
  ThreadEvent,
  ThreadKey,
} from "./contract.ts";

export interface ClaudeInstanceOptions {
  readonly harnessInstanceId: string;
  readonly environmentId: string;
  readonly accountAlias?: string;
  readonly configDir: string;
  readonly bridgeStatus?: HarnessInstanceDescriptor["bridgeStatus"];
}

const CAPABILITIES: CapabilityEntry[] = [
  { capability: "start_session", status: "available", reason: null },
  { capability: "attach_desktop_session", status: "available", reason: null },
  { capability: "submit_turn", status: "available", reason: null },
  { capability: "stream_events", status: "available", reason: null },
  { capability: "approval_decision", status: "available", reason: null },
  { capability: "interrupt", status: "available", reason: null },
  { capability: "resume_session", status: "available", reason: null },
  { capability: "model_switch_next_turn", status: "available", reason: null },
  {
    capability: "cross_harness_handoff",
    status: "unavailable",
    reason: "no_cross_harness_handoff_protocol",
  },
];

export class ClaudeDriverAdapter {
  readonly transport: ClaudeTransport;
  private readonly instanceOptions: ClaudeInstanceOptions;

  constructor(options: ClaudeInstanceOptions, transport: ClaudeTransport = new ScriptedClaudeTransport()) {
    this.instanceOptions = options;
    this.transport = transport;
  }

  /** The M4/1 instance descriptor (capabilities area) for this Claude instance. */
  describeInstance(): HarnessInstanceDescriptor {
    const catalog = this.transport.modelCatalog();
    return {
      harnessInstanceId: this.instanceOptions.harnessInstanceId,
      environmentId: this.instanceOptions.environmentId,
      harnessKind: "claude_code",
      displayName: `Claude Code (${this.instanceOptions.harnessInstanceId})`,
      accountAlias: this.instanceOptions.accountAlias ?? "acct-provider-claude",
      sessionOwnership: "managed",
      bridgeStatus: this.instanceOptions.bridgeStatus ?? "ready",
      capabilities: CAPABILITIES.slice(),
      models: catalog.models.slice(),
      refreshedAt: new Date().toISOString(),
    };
  }

  /** Continuation scope key: which native sessions are resumable together. */
  continuationKey(): string {
    return claudeContinuationKey(this.instanceOptions.configDir);
  }

  /** start_session: T3-managed native session. */
  startSession(segmentId: string): { handle: ClaudeSessionHandle; binding: ExecutionSegmentBinding } {
    const handle = this.transport.startSession({ configDir: this.instanceOptions.configDir });
    return { handle, binding: this.bindingFor(handle, segmentId, 0) };
  }

  /** resume_session / attach_desktop_session: attach by native session UUID. */
  resumeSession(
    nativeSessionId: string,
    segmentId: string,
    segmentStartSequence: number,
  ): { handle: ClaudeSessionHandle; binding: ExecutionSegmentBinding } {
    const handle = this.transport.resumeSession(nativeSessionId, {
      configDir: this.instanceOptions.configDir,
    });
    return { handle, binding: this.bindingFor(handle, segmentId, segmentStartSequence) };
  }

  /** Resolve the native binding of an instance from recorded segments. */
  resolveBinding(segments: {
    active: ExecutionSegmentBinding;
    prior?: ExecutionSegmentBinding[] | null;
  }): ReturnType<typeof resolveNativeBinding> {
    return resolveNativeBinding(segments, this.instanceOptions.harnessInstanceId);
  }

  /** submit_turn: run one native turn and return its M4/1 envelopes with a
   * per-thread monotonic cursor continuing from `currentCursor`. */
  async submitTurn(input: {
    readonly handle: ClaudeSessionHandle;
    readonly segmentId: string;
    readonly threadKey: ThreadKey;
    readonly prompt: string;
    readonly currentCursor: number;
  }): Promise<{ events: ThreadEvent[]; nextCursor: number; groups: Array<{ group: string; attentionReason: string | null }> }> {
    const driverEvents: DriverEvent[] = await this.transport.submitTurn({
      session: input.handle,
      prompt: input.prompt,
    });
    const events = mapDriverEventToThreadEvents(
      input.threadKey,
      input.segmentId,
      input.currentCursor + 1,
      driverEvents,
    );
    return {
      events,
      nextCursor: input.currentCursor + driverEvents.length,
      groups: driverEvents.map((event) => groupForDriverEvent(event)),
    };
  }

  /** Permission-response decision: routes the approve/deny through the M4/1
   * command envelope (fences on expectedDecisionId) and returns the receipt
   * plus the follow-up driver events (approval_granted/denied). */
  applyPermissionDecision(input: {
    readonly threadKey: ThreadKey;
    readonly segmentId: string;
    readonly handle: ClaudeSessionHandle;
    readonly decisionId: string;
    readonly approve: boolean;
    readonly idempotency: Omit<CommandApplyInput, "incomingCommand">;
    readonly commandId: string;
    readonly actor: CommandApplyInput["incomingCommand"]["actor"];
    readonly issuedAt: string;
    readonly currentCursor: number;
  }): {
    receipt: ReturnType<typeof applyCommandEnvelope>;
    events: ThreadEvent[];
    nextCursor: number;
  } {
    const receipt = applyCommandEnvelope({
      ...input.idempotency,
      incomingCommand: {
        contractVersion: "M4/1",
        commandId: input.commandId,
        threadKey: input.threadKey,
        actor: input.actor,
        kind: input.approve ? "approve_decision" : "deny_decision",
        issuedAt: input.issuedAt,
        expectedDecisionId: input.decisionId,
        payload: null,
      },
    });
    const followUp: DriverEvent = receipt.outcome === "applied"
      ? {
          eventKind: input.approve ? "approval_granted" : "approval_denied",
          summary: input.approve
            ? "Owner approved the requested tool use."
            : "Owner denied the requested tool use.",
          decisionId: input.decisionId,
        }
      : {
          eventKind: "approval_requested",
          summary: `Decision not applied (${receipt.outcome}).`,
          decisionId: input.decisionId,
        };
    const events = mapDriverEventToThreadEvents(
      input.threadKey,
      input.segmentId,
      input.currentCursor + 1,
      [followUp],
    );
    return {
      receipt,
      events,
      nextCursor: receipt.effectApplied ? input.currentCursor + 1 : input.currentCursor,
    };
  }

  /** Cursor replay passthrough (same mapping the live bridge uses). */
  replay(input: CursorReplayInput): ReturnType<typeof applyCursorReplay> {
    return applyCursorReplay(input);
  }

  /** Identifier resolution passthrough (native session binding checks). */
  resolveIdentity(input: IdentifiersInput): ReturnType<typeof resolveIdentity> {
    return resolveIdentity(input);
  }

  /** Model/route selection passthrough (capabilities area). */
  selectRoute(
    instances: HarnessInstanceDescriptor[],
    request: Parameters<typeof evaluateRouteSelection>[1],
  ): ReturnType<typeof evaluateRouteSelection> {
    return evaluateRouteSelection(instances, request);
  }

  private bindingFor(
    handle: ClaudeSessionHandle,
    segmentId: string,
    segmentStartSequence: number,
  ): ExecutionSegmentBinding {
    return {
      segmentId,
      harnessInstanceId: this.instanceOptions.harnessInstanceId,
      harnessKind: "claude_code",
      accountRef: this.instanceOptions.accountAlias ?? "acct-provider-claude",
      sessionOwnership: handle.ownership,
      nativeSessionId: handle.nativeSessionId,
      nativeTurnId: handle.lastNativeTurnId ?? null,
      effectiveModelId: null,
      segmentStartSequence,
      segmentCursor: segmentStartSequence,
    };
  }

  /** Storage scope key for a handle (diagnostics + bridge persistence). */
  scopeKey(handle: ClaudeSessionHandle): string {
    return scopedNativeId(this.instanceOptions.harnessInstanceId, handle.nativeSessionId);
  }
}
