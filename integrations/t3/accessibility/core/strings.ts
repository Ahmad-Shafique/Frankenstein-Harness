/**
 * U1 announcement + accessible-name string table.
 *
 * Owner: card U1 (integrations/t3/accessibility/). C1 (desktop web) and N1
 * (Android) MUST call these functions; they must never compose announcement
 * strings at call sites. Source of truth: docs/design/milestone-4/workflow/
 * references-u1.md section 2 (exact strings) and section 6 (accessible names).
 *
 * Pure module: no imports, no DOM, no React Native. Node-testable.
 */

/** Announcement kinds map 1:1 to the transition table T1-T7 in workflow/states.md. */
export type AnnouncementKind =
  | "ready_for_review" //   T2 completion -> Needs attention
  | "question" //           T4 question
  | "approval_needed" //    T4 approval
  | "recovery_decision" //  T4 recovery decision
  | "working" //            T1 send accepted -> Working
  | "settled" //            T3 mark reviewed & settle
  | "connection_lost" //    T7 connection dropped
  | "connected" //          T7 reconnect
  | "model_unavailable" //  model sheet row, unavailable with reason
  | "child_progress"; //    T5 child completion, parent still working: NEVER announced

/** One observable transition the UI wants to report. */
export interface AnnouncementEvent {
  kind: AnnouncementKind;
  /** Human thread title, e.g. "CSV export". Never a raw ID. */
  threadTitle: string;
  /** Execution device friendly name, e.g. "Studio PC". */
  hostName?: string;
  /** Model display name for kind "model_unavailable". */
  modelName?: string;
  /** Plain-language reason for kind "model_unavailable". */
  unavailableReason?: string;
}

/** Options for rendering. `preferHostContext` = the window/app is NOT focused
 * (desktop) or the user is away from this thread, so the host name is included:
 * "CSV export on Studio PC is ready for review." (U1 decision, see README). */
export interface RenderOptions {
  preferHostContext?: boolean;
}

const titleOf = (event: AnnouncementEvent): string =>
  event.threadTitle.trim().length > 0 ? event.threadTitle.trim() : "A thread";

/** Exact strings from references-u1.md section 2. */
export function renderAnnouncement(
  event: AnnouncementEvent,
  options: RenderOptions = {},
): string {
  const title = titleOf(event);
  const withHost = options.preferHostContext === true && !!event.hostName;
  switch (event.kind) {
    case "ready_for_review":
      return withHost
        ? `${title} on ${event.hostName} is ready for review.`
        : `${title} is ready for review.`;
    case "question":
      return `${title} asks a question.`;
    case "approval_needed":
      return `${title} needs your approval.`;
    case "recovery_decision":
      return `${title} needs a decision.`;
    case "working":
      return `${title} is working.`;
    case "settled":
      return `${title} was settled.`;
    case "connection_lost":
      return "Connection lost. Showing the last confirmed state.";
    case "connected":
      return event.hostName
        ? `Connected to ${event.hostName}.`
        : "Connected.";
    case "model_unavailable":
      return event.modelName
        ? `${event.modelName}${event.unavailableReason ? ` — ${event.unavailableReason}` : " is not available."}`
        : "This model is not available.";
    case "child_progress":
      return ""; // references-u1.md section 2: child completion announces nothing.
  }
}

/** Delivery priority used by the announcer queue when it must drop entries.
 * Decisions (question/approval/recovery) outrank review results. */
export function announcementPriority(event: AnnouncementEvent): number {
  switch (event.kind) {
    case "question":
    case "approval_needed":
    case "recovery_decision":
      return 3;
    case "ready_for_review":
      return 2;
    case "working":
    case "settled":
    case "connection_lost":
    case "connected":
    case "model_unavailable":
      return 1;
    case "child_progress":
      return 0;
  }
}

/** Dedupe key: same kind on the same thread never repeats inside the window. */
export function dedupeKeyFor(event: AnnouncementEvent): string {
  return `${event.kind}:${titleOf(event)}`;
}

/** True when the kind is one the user can act on (never suppressed as noise). */
export function isActionable(kind: AnnouncementKind): boolean {
  return kind !== "child_progress";
}

/* ------------------------------------------------------------------ */
/* Accessible names (references-u1.md section 6). Icon-only controls.  */
/* ------------------------------------------------------------------ */

export const accessibleNames = {
  send: "Send",
  stop: "Stop",
  copyResult: "Copy result",
  moreActions: "More actions",
  threadOptions: "Thread options",
  jumpToLatest: "Jump to latest",
  undoSettle: "Undo settle",
  reopenReview: "Reopen review",
  sheetClose: "Close",
  searchModels: "Search models",
  addAttachment: "Add attachment",
  appearance: (toDark: boolean): string =>
    toDark ? "Switch to dark theme" : "Switch to light theme",
  newThread: "New thread",
  sidebarSearch: "Search threads",
} as const;

export interface ThreadRowLabelInput {
  title: string;
  /** Reason line, e.g. "Ready for review", "Question", "Working 04:12". */
  reason: string;
  /** Execution device friendly name, e.g. "Studio PC". */
  host: string;
  /** Section display name: "Needs attention" | "Working" | "Settled". */
  section: string;
}

/** references-u1.md section 6: a row announces as ONE element. */
export function renderThreadRowLabel(input: ThreadRowLabelInput): string {
  return [input.title, input.reason, input.host, input.section]
    .map((part) => part.trim())
    .filter((part) => part.length > 0)
    .join(", ");
}

export interface SectionHeaderLabelInput {
  name: string;
  count: number;
  expanded: boolean;
}

/** Section headers announce their state and count. */
export function renderSectionHeaderLabel(
  input: SectionHeaderLabelInput,
): string {
  const state = input.expanded ? "expanded" : "collapsed";
  return `${input.name}, ${input.count} ${state}`;
}

/** Diff lines announce the sign first, never color alone. */
export function renderDiffLine(
  sign: "added" | "removed" | "context",
  content: string,
): string {
  if (sign === "added") return `Added: ${content}`;
  if (sign === "removed") return `Removed: ${content}`;
  return content;
}

/** Model sheet row content includes the plain-language reason as part of the row. */
export function renderModelRowLabel(input: {
  modelName: string;
  availability: "available" | "unavailable";
  unavailableReason?: string | null;
}): string {
  if (input.availability === "available") return input.modelName;
  return `${input.modelName} — ${input.unavailableReason ?? "not available"}`;
}
