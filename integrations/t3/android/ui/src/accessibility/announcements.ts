/**
 * Announcement string table + dedupe — U1 §2 (binding strings, exact).
 *
 * U1 owns the shared helper; until U1's helpers land on main, N1 carries this typed call
 * site: components call `announceThreadTransition(...)` / `announceConnection(...)` and the
 * strings below must not be re-composed at call sites. When U1 lands
 * `useThreadStatusAnnouncements`, this module becomes an adapter over it (same strings,
 * same dedupe contract) — see README "Typed integration points".
 *
 * Rules implemented here (references-u1.md §2):
 * - One concise announcement per actionable transition, deduplicated per
 *   (threadKey, transition kind): repeated events of the same kind do not repeat.
 * - Non-actionable transitions (child completion while the parent still runs) announce nothing.
 * - Strings carry the thread title and the verb, never raw IDs.
 * - Model sheet rows announce «Model» — «reason» as part of the row.
 */

export type ThreadTransitionKind =
  | "ready_for_review" // T2 completion → Needs attention
  | "question" // T4
  | "approval" // T4
  | "recovery_decision" // T4
  | "working"; // T1 send accepted → Working

export type ConnectionTransitionKind = "connection_lost" | "reconnected";

export interface Announcement {
  readonly message: string;
  /** True when the transition is actionable (always fires, even mid-composition). */
  readonly actionable: true;
}

/**
 * U1 §2 exact strings. `«Thread title»` is interpolated; never an ID.
 */
export function threadTransitionMessage(
  kind: ThreadTransitionKind,
  threadTitle: string,
): string {
  switch (kind) {
    case "ready_for_review":
      return `${threadTitle} is ready for review.`;
    case "question":
      return `${threadTitle} asks a question.`;
    case "approval":
      return `${threadTitle} needs your approval.`;
    case "recovery_decision":
      return `${threadTitle} needs a decision.`;
    case "working":
      return `${threadTitle} is working.`;
  }
}

export function connectionMessage(
  kind: ConnectionTransitionKind,
  hostName: string | null,
): string {
  if (kind === "connection_lost") {
    return "Connection lost. Showing the last confirmed state.";
  }
  return `Connected to ${hostName ?? "the host"}.`;
}

/** Dedupe key: same transition kind on the same thread never repeats. */
function dedupeKey(
  threadKey: string | null,
  kind: ThreadTransitionKind | ConnectionTransitionKind,
): string {
  return `${threadKey ?? "app"}#${kind}`;
}

/**
 * Ring buffer of already-announced keys. The screen reader side effect is performed by the
 * caller (AccessibilityInfo.announceForAccessibility) — this helper only decides *whether*
 * an announcement should be produced, keeping it unit-testable without React Native.
 */
export class AnnouncementGate {
  private readonly announced: Set<string> = new Set();

  /** Returns the announcement to speak, or null when deduplicated/not actionable. */
  threadTransition(input: {
    readonly threadKey: { readonly environmentId: string; readonly localThreadId: string } | null;
    readonly kind: ThreadTransitionKind;
    readonly threadTitle: string;
    /**
     * False for child completions while the parent still runs — non-actionable,
     * announces nothing (U1 §2 rules).
     */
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
    return { message: threadTransitionMessage(input.kind, input.threadTitle), actionable: true };
  }

  connection(input: {
    readonly kind: ConnectionTransitionKind;
    readonly hostName: string | null;
  }): Announcement | null {
    const key = dedupeKey(null, input.kind === "reconnected" ? "working" : "connection_lost");
    // Connection transitions are app-level; dedupe only exact repeats of the same host.
    const hostKey = `${key}#${input.kind === "reconnected" ? input.hostName ?? "" : ""}`;
    if (this.announced.has(hostKey)) {
      return null;
    }
    this.announced.add(hostKey);
    return { message: connectionMessage(input.kind, input.hostName), actionable: true };
  }

  /** Reset on sign-out / account switch. */
  reset(): void {
    this.announced.clear();
  }
}

/** Model sheet row accessible text: «Model» — «plain-language reason» when unavailable. */
export function modelRowAccessibilityLabel(
  modelDisplayName: string,
  unavailableReason: string | null,
  selected: boolean,
): string {
  if (unavailableReason) {
    return `${modelDisplayName} — ${plainLanguageUnavailableReason(unavailableReason)}`;
  }
  return selected
    ? `${modelDisplayName}, selected`
    : modelDisplayName;
}

/**
 * Machine reasons from the capabilities contract are mapped to plain language here (one
 * table; rows must never show raw reason codes per references-n1.md §3.5).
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

/** Sequential queue: two near-simultaneous announcements speak one string each, 300 ms apart (U1 §9.2 proposal). */
export const ANNOUNCEMENT_QUEUE_GAP_MS = 300;
