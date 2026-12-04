/**
 * Announcement adapter — N1 call site for U1's accessibility stack.
 *
 * Adopted per U1 integration-patches.md N1.1 (import paths diverge from the planned
 * `src/features/threads/` layout — the call-site contract is the function signature;
 * recorded in the N1 receipt):
 * - Strings come ONLY from U1 `core/strings.ts` (`renderAnnouncement`) — this module never
 *   composes announcement sentences.
 * - Delivery/dedupe/IME-hold comes from U1 `native/announcer.ts`
 *   (`createNativeAnnouncer`): one polite announcement per actionable transition,
 *   deduplicated, held while the composer IME is composing and released by
 *   `notifyCompositionEnded()`.
 * - `AnnouncementGate` below remains as the pure per-thread dedupe helper used by
 *   fixture-driven tests and non-RN callers; the RN screen uses `createThreadAnnouncer`.
 */

import {
  renderAnnouncement,
  renderModelRowLabel,
  type AnnouncementEvent,
  type AnnouncementKind,
} from "../../../../accessibility/core/strings.ts";
import {
  createNativeAnnouncer,
  type NativeAnnouncer,
} from "../../../../accessibility/native/announcer.ts";
import type { NativeAccessibilityInfo } from "../../../../accessibility/native/announcer.ts";

/** UI-side transition kinds (mapped to U1 kinds — "approval" → "approval_needed"). */
export type ThreadTransitionKind =
  | "ready_for_review" // T2 completion → Needs attention
  | "question" // T4
  | "approval" // T4
  | "recovery_decision" // T4
  | "working"; // T1 send accepted → Working

export type ConnectionTransitionKind = "connection_lost" | "reconnected";

export interface Announcement {
  readonly message: string;
  readonly actionable: true;
}

/** K0 reason/group → U1 AnnouncementEvent (N1.1 mapping, mirrors C1's toAnnouncementKind). */
export function toAnnouncementEvent(input: {
  readonly threadTitle: string;
  readonly kind: ThreadTransitionKind;
  readonly hostName?: string;
}): AnnouncementEvent {
  const kind: AnnouncementKind =
    input.kind === "approval" ? "approval_needed" : input.kind;
  return {
    kind,
    threadTitle: input.threadTitle,
    ...(input.hostName ? { hostName: input.hostName } : {}),
  };
}

/** Pure string rendering (routes through U1's exact-string table). */
export function threadTransitionMessage(
  kind: ThreadTransitionKind,
  threadTitle: string,
): string {
  return renderAnnouncement(toAnnouncementEvent({ threadTitle, kind }));
}

export function connectionMessage(
  kind: ConnectionTransitionKind,
  hostName: string | null,
): string {
  return renderAnnouncement({
    kind: kind === "reconnected" ? "connected" : "connection_lost",
    threadTitle: "",
    ...(hostName ? { hostName } : {}),
  });
}

/** Dedupe key: same transition kind on the same thread never repeats. */
function dedupeKey(
  threadKey: string | null,
  kind: ThreadTransitionKind | ConnectionTransitionKind,
): string {
  return `${threadKey ?? "app"}#${kind}`;
}

/**
 * Pure dedupe gate (fixture-driven tests / non-RN callers). The RN screen uses
 * `createThreadAnnouncer` (U1's queue + IME hold) instead.
 */
export class AnnouncementGate {
  private readonly announced: Set<string> = new Set();

  threadTransition(input: {
    readonly threadKey: { readonly environmentId: string; readonly localThreadId: string } | null;
    readonly kind: ThreadTransitionKind;
    readonly threadTitle: string;
    readonly actionable?: boolean;
  }): Announcement | null {
    if (input.actionable === false) {
      return null;
    }
    const key = dedupeKey(
      input.threadKey
        ? `${input.threadKey.environmentId}/${input.threadKey.localThreadId}`
        : null,
      input.kind,
    );
    if (this.announced.has(key)) {
      return null;
    }
    this.announced.add(key);
    return {
      message: threadTransitionMessage(input.kind, input.threadTitle),
      actionable: true,
    };
  }

  connection(input: {
    readonly kind: ConnectionTransitionKind;
    readonly hostName: string | null;
  }): Announcement | null {
    const hostKey = `${dedupeKey(null, input.kind === "reconnected" ? "working" : "connection_lost")}#${input.kind === "reconnected" ? input.hostName ?? "" : ""}`;
    if (this.announced.has(hostKey)) {
      return null;
    }
    this.announced.add(hostKey);
    return { message: connectionMessage(input.kind, input.hostName), actionable: true };
  }

  reset(): void {
    this.announced.clear();
  }
}

/**
 * N1.1 typed call site: the RN screen creates ONE announcer and calls
 * `announceTransition` from the thread-state handler and `notifyCompositionEnded()`
 * from the composer's `onEndEditing`/blur (U1 IME hold rule).
 */
export interface ThreadAnnouncer {
  announceTransition(input: {
    readonly threadKey: { readonly environmentId: string; readonly localThreadId: string };
    readonly kind: ThreadTransitionKind;
    readonly threadTitle: string;
    readonly hostName?: string;
    /** True when the user is away from this thread → host context in the string. */
    readonly preferHostContext?: boolean;
  }): void;
  announceSettled(threadTitle: string): void;
  notifyConnection(kind: ConnectionTransitionKind, hostName: string | null): void;
  notifyCompositionEnded(): void;
  dispose(): void;
}

export function createThreadAnnouncer(options: {
  readonly accessibilityInfo: NativeAccessibilityInfo;
  readonly isImeComposing?: () => boolean;
  readonly selectedThreadId?: () => string | null;
}): ThreadAnnouncer {
  const announcer: NativeAnnouncer = createNativeAnnouncer({
    accessibilityInfo: options.accessibilityInfo,
    ...(options.isImeComposing ? { isImeComposing: options.isImeComposing } : {}),
  });
  const isSelected = (threadKey: {
    readonly environmentId: string;
    readonly localThreadId: string;
  }): boolean =>
    options.selectedThreadId?.() === `${threadKey.environmentId}/${threadKey.localThreadId}`;
  return {
    announceTransition(input) {
      announcer.announce(
        toAnnouncementEvent(input),
        { preferHostContext: input.preferHostContext ?? !isSelected(input.threadKey) },
      );
    },
    announceSettled(threadTitle) {
      announcer.announce({ kind: "settled", threadTitle });
    },
    notifyConnection(kind, hostName) {
      announcer.announce({
        kind: kind === "reconnected" ? "connected" : "connection_lost",
        threadTitle: "",
        ...(hostName ? { hostName } : {}),
      });
    },
    notifyCompositionEnded() {
      announcer.notifyCompositionEnded();
    },
    dispose() {
      announcer.dispose();
    },
  };
}

/**
 * Model sheet row label — routes the unavailable-reason case through U1's
 * `renderModelRowLabel` (never compose the "— reason" string here); the selected state is
 * carried by accessibilityState in the component, plus a spoken suffix for plain Text rows.
 */
export function modelRowAccessibilityLabel(
  modelDisplayName: string,
  unavailableReason: string | null,
  selected: boolean,
): string {
  if (unavailableReason) {
    return renderModelRowLabel({
      modelName: modelDisplayName,
      availability: "unavailable",
      unavailableReason,
    });
  }
  return selected ? `${modelDisplayName}, selected` : modelDisplayName;
}

/**
 * Machine reason codes → plain language (rows never show raw codes; references-n1.md §3.5).
 * Output feeds U1's renderModelRowLabel / renderAnnouncement inputs.
 */
export function plainLanguageUnavailableReason(reason: string): string {
  switch (reason) {
    case "model_not_on_plan":
    case "plan_does_not_include_model":
      return "Not available on this device's plan";
    case "handoff_requires_target_bridge_ready":
      return "Needs the other bridge to be ready";
    case "requires_fresh_session":
      return "Starts a fresh session";
    case "acp_adapter_does_not_expose_interrupt":
      return "Interrupt is not available through the adapter";
    default:
      return "Not available on this device";
  }
}
