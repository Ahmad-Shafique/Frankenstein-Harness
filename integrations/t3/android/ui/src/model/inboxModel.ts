/**
 * Inbox model — sections, counts, rows and their semantics.
 *
 * Binding rules:
 * - references-n1.md §4: three sections with counts (Needs attention expanded; Working and
 *   Settled collapsed above/below); rows carry title + reason; clicking a row never clears
 *   review; host details open per touch (long-press / trailing affordance) with field order
 *   device name → workspace → harness/model → status.
 * - references-u1.md §6: a row announces as one element "«Title», «reason», «host», «section»";
 *   section headers announce collapsed/expanded state and count.
 * - identifiers contract (M4/1 area 1): display label `"<friendlyName> (<suffix>)"` when a
 *   disambiguator exists; host rename changes only friendlyName/displayLabel, never IDs.
 */

import { threadKeyId, type HarnessKind, type HostRecord, type ThreadKey } from "../contract/types.ts";

export type ThreadGroup = "needs_attention" | "working" | "settled";

export type AttentionReason =
  | "approval_needed"
  | "question"
  | "recovery_decision"
  | "ready_for_review";

export interface InboxThreadRow {
  readonly threadKey: ThreadKey;
  readonly title: string;
  readonly group: ThreadGroup;
  readonly attentionReason: AttentionReason | null;
  /** Human reason line under the title (names the actual activity while working). */
  readonly reasonLine: string;
  readonly hostDisplayLabel: string;
  readonly workspacePath: string;
  readonly harnessKind: HarnessKind | null;
  readonly effectiveModelId: string | null;
  readonly pendingReviewCount: number;
  readonly legacyReadOnly: boolean;
  /** U1 §6 row semantics: "«Title», «reason», «host», «section»". */
  readonly accessibilityLabel: string;
}

export interface InboxSection {
  readonly group: ThreadGroup;
  readonly title: string;
  readonly count: number;
  /** Needs attention expands; Working and Settled are collapsed by default. */
  readonly defaultExpanded: boolean;
  readonly rows: readonly InboxThreadRow[];
}

const REASON_LABELS: Record<AttentionReason, string> = {
  approval_needed: "Approval needed",
  question: "Question",
  recovery_decision: "Needs a decision",
  ready_for_review: "Ready for review",
};

export const SECTION_TITLES: Record<ThreadGroup, string> = {
  needs_attention: "Needs attention",
  working: "Working",
  settled: "Settled",
};

/** Display label per the identifiers contract: `"<friendlyName> (<suffix>)"` when disambiguated. */
export function displayLabelForHost(host: {
  readonly friendlyName: string;
  readonly disambiguator: string | null;
}): string {
  return host.disambiguator ? `${host.friendlyName} (${host.disambiguator})` : host.friendlyName;
}

export interface HostForLabels {
  readonly environmentId: string;
  readonly friendlyName: string;
  readonly disambiguator: string | null;
}

/**
 * Display labels for a host list (M4/1 identifiers contract): duplicate friendly names get
 * a non-secret suffix — the stored disambiguator when present, otherwise the last 4
 * characters of the environmentId (identifiers.duplicate expectation: "Studio PC (7f3a)" /
 * "Studio PC (b1e4)"). Distinct names keep their plain label.
 */
export function resolveDisplayLabels(hosts: readonly HostForLabels[]): string[] {
  const nameCounts = new Map<string, number>();
  for (const host of hosts) {
    nameCounts.set(host.friendlyName, (nameCounts.get(host.friendlyName) ?? 0) + 1);
  }
  return hosts.map((host) =>
    (nameCounts.get(host.friendlyName) ?? 0) > 1
      ? `${host.friendlyName} (${host.disambiguator ?? host.environmentId.slice(-4)})`
      : displayLabelForHost(host),
  );
}

/** Working reason line names the actual activity when the harness provides one. */
export function reasonLineFor(
  group: ThreadGroup,
  attentionReason: AttentionReason | null,
  workingActivity: string | null,
  pendingReviewCount: number,
): string {
  if (group === "needs_attention") {
    if (attentionReason === "ready_for_review" && pendingReviewCount > 1) {
      return `${REASON_LABELS.ready_for_review} (${pendingReviewCount})`;
    }
    return attentionReason ? REASON_LABELS[attentionReason] : "Needs attention";
  }
  if (group === "working") {
    return workingActivity ?? "Working";
  }
  return "Settled";
}

export interface InboxThreadInput {
  readonly threadKey: ThreadKey;
  readonly title: string;
  readonly group: ThreadGroup;
  readonly attentionReason: AttentionReason | null;
  readonly workingActivity: string | null;
  readonly pendingReviewCount: number;
  readonly workspacePath: string;
  readonly harnessKind: HarnessKind | null;
  readonly effectiveModelId: string | null;
  readonly legacyReadOnly: boolean;
  readonly host: Pick<HostRecord, "friendlyName" | "disambiguator" | "displayLabel"> & {
    readonly connectionStatus?: HostRecord["connectionStatus"];
  };
}

export function buildInboxRow(input: InboxThreadInput): InboxThreadRow {
  const hostLabel = input.host.disambiguator
    ? displayLabelForHost(input.host)
    : input.host.displayLabel || input.host.friendlyName;
  const reasonLine = input.legacyReadOnly
    ? "Archived · read-only"
    : reasonLineFor(input.group, input.attentionReason, input.workingActivity, input.pendingReviewCount);
  const sectionTitle = SECTION_TITLES[input.group];
  return {
    threadKey: input.threadKey,
    title: input.title,
    group: input.group,
    attentionReason: input.attentionReason,
    reasonLine,
    hostDisplayLabel: hostLabel,
    workspacePath: input.workspacePath,
    harnessKind: input.harnessKind,
    effectiveModelId: input.effectiveModelId,
    pendingReviewCount: input.pendingReviewCount,
    legacyReadOnly: input.legacyReadOnly,
    accessibilityLabel: `${input.title}, ${reasonLine}, ${hostLabel}, ${sectionTitle}`,
  };
}

export interface InboxOrdering {
  readonly expandedGroups: ReadonlySet<ThreadGroup>;
}

/**
 * Builds the three sections. Needs attention sorts decision reasons first
 * (approval/question/recovery before ready_for_review — decisions take precedence per
 * states.md §4/§5 rail rules), then by most recent activity (caller supplies rows already
 * ordered by activity; we keep that order stable within a class).
 */
export function buildInboxSections(
  rows: readonly InboxThreadRow[],
  ordering: InboxOrdering,
): readonly InboxSection[] {
  const groups: ThreadGroup[] = ["needs_attention", "working", "settled"];
  const decisionRank: Record<AttentionReason, number> = {
    approval_needed: 0,
    question: 1,
    recovery_decision: 2,
    ready_for_review: 3,
  };
  const sections: InboxSection[] = groups.map((group) => {
    const groupRows = rows
      .filter((row) => row.group === group)
      .slice()
      .sort((a, b) => {
        const ra = a.attentionReason ? decisionRank[a.attentionReason] : 9;
        const rb = b.attentionReason ? decisionRank[b.attentionReason] : 9;
        return ra - rb;
      });
    return {
      group,
      title: SECTION_TITLES[group],
      count: groupRows.length,
      defaultExpanded: ordering.expandedGroups.has(group),
      rows: groupRows,
    };
  });
  return sections;
}

/** Section header semantics: announce collapsed/expanded state and count (U1 §6). */
export function sectionAccessibilityLabel(
  section: Pick<InboxSection, "title" | "count" | "defaultExpanded">,
): string {
  return `${section.title}, ${section.count} ${section.count === 1 ? "thread" : "threads"}, ${section.defaultExpanded ? "expanded" : "collapsed"}`;
}

/** Host details bottom-sheet field order (references-n1.md §4): device name first → workspace → harness/model → status. */
export interface HostDetailsFields {
  readonly deviceName: string;
  readonly workspace: string;
  readonly harnessAndModel: string;
  readonly status: string;
}

const HARNESS_NAMES: Record<HarnessKind, string> = {
  codex: "Codex",
  claude_code: "Claude Code",
  deepseek_harness: "DeepSeek Harness",
  kimi_desktop: "Kimi Desktop",
  zcode: "ZCode",
};

export function harnessDisplayName(kind: HarnessKind): string {
  return HARNESS_NAMES[kind];
}

export function buildHostDetails(input: {
  readonly host: Pick<HostRecord, "friendlyName" | "disambiguator" | "displayLabel"> & {
    readonly connectionStatus: HostRecord["connectionStatus"];
    readonly lastSeenAt: string;
  };
  readonly workspacePath: string;
  readonly harnessKind: HarnessKind | null;
  readonly effectiveModelId: string | null;
  readonly lastSeenLabel?: string;
}): HostDetailsFields {
  const status =
    input.host.connectionStatus === "online"
      ? "Online"
      : input.host.connectionStatus === "reconnecting"
        ? "Reconnecting"
        : input.host.connectionStatus === "unauthorized"
          ? "Signed out"
          : `Offline · last seen ${input.lastSeenLabel ?? input.host.lastSeenAt}`;
  const harness = input.harnessKind
    ? harnessDisplayName(input.harnessKind)
    : "No harness segment";
  const model = input.effectiveModelId ? ` · ${input.effectiveModelId}` : "";
  return {
    deviceName: displayLabelForHost(input.host),
    workspace: input.workspacePath,
    harnessAndModel: `${harness}${model}`,
    status,
  };
}

export { threadKeyId };
