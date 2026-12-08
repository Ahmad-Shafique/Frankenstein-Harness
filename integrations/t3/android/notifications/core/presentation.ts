/**
 * P1 presentation layer — Android channel mapping, lock-screen privacy, and
 * the exact notification-visible strings.
 *
 * Owner: card P1. Channel ids and importance follow N0's
 * integrations/t3/android/build/NOTIFICATIONS.md (agent-alerts HIGH,
 * agent-activity LOW). The generic lock-screen public version is a CONSTANT —
 * the umbrella string "A thread needs your attention." (P1 decision, receipt
 * §decisions) — so no payload field can ever reach the lock screen. Unlocked
 * strings reuse U1's exact announcement strings
 * (integrations/t3/accessibility/core/strings.ts) so a notification says
 * precisely what TalkBack would announce.
 *
 * Pure module: no imports, no DOM, no React Native. Node-testable.
 */

import type { NotificationCategory, NotificationPayload, ThreadKey } from "./types.ts";

/* ------------------------------------------------------------------ channels */

/** Exact N0 channel ids. All P1 alert categories ride the HIGH channel. */
export type ChannelId = "agent-alerts" | "agent-activity";

export interface ChannelSpec {
  id: ChannelId;
  label: string;
  importance: "high" | "low";
  use: string;
}

export const CHANNELS: Record<ChannelId, ChannelSpec> = {
  "agent-alerts": {
    id: "agent-alerts",
    label: "Agent alerts",
    importance: "high",
    use: "Questions, approvals (incl. recovery decisions), completed-work alerts",
  },
  "agent-activity": {
    id: "agent-activity",
    label: "Ongoing agent activity",
    importance: "low",
    use: "Ongoing/finished work card — never a P1 alert",
  },
};

export function channelForCategory(_category: NotificationCategory): ChannelId {
  // Every alert category rides agent-alerts (N0 §1); recovery decisions are
  // approvals (P1 decision) and therefore also land here.
  return "agent-alerts";
}

/* ------------------------------------------------------- lock-screen privacy */

/** The ONLY strings the lock screen may ever show (P1 decision, exact). */
export const GENERIC_LOCK_SCREEN_TITLE = "Frankenstein Harness";
export const GENERIC_LOCK_SCREEN_BODY = "A thread needs your attention.";

export interface AndroidNotificationSpec {
  channelId: ChannelId;
  /** Main notification: PRIVATE so the lock screen shows the public version. */
  visibility: "private";
  /** The lock-screen-visible version: PUBLIC, constant generic strings only. */
  publicVersion: { visibility: "public"; title: string; body: string };
  /** Unlocked (on-device) content from the contract payload. */
  title: string;
  body: string;
  /** N1 uses this as the alert_id/tag so duplicates replace instead of stack. */
  dedupeKey: string;
  category: NotificationCategory;
  deepLinkUri: string;
  /** Group key so multiple alerts of one thread stack under one summary. */
  groupKey: string;
}

/** Build the Android notification spec from a contract payload. */
export function buildAndroidNotification(payload: NotificationPayload): AndroidNotificationSpec {
  return {
    channelId: channelForCategory(payload.category),
    visibility: "private",
    publicVersion: {
      visibility: "public",
      title: GENERIC_LOCK_SCREEN_TITLE,
      body: GENERIC_LOCK_SCREEN_BODY,
    },
    title: payload.unlockedTitle,
    body: payload.unlockedBody,
    dedupeKey: payload.dedupeKey,
    category: payload.category,
    deepLinkUri: payload.deepLinkUri,
    groupKey: groupKeyFor(payload.threadKey),
  };
}

/** `<environmentId>/<localThreadId>` group key for stacked alerts. */
export function groupKeyFor(threadKey: ThreadKey): string {
  return `${threadKey.environmentId}/${threadKey.localThreadId}`;
}

/* ------------------------------------------------------------- dedupe grammar */

/**
 * K0's proposed dedupeKey grammar, CONFIRMED by the M4/1 fixtures
 * (notifications/*.json all use `<environmentId>/<localThreadId>/<decisionId|completionId>`).
 */
export function dedupeKeyFor(threadKey: ThreadKey, targetId: string): string {
  return `${threadKey.environmentId}/${threadKey.localThreadId}/${targetId}`;
}

/* --------------------------------------------------------- U1 string parity */

/** The U1 announcement kinds that map onto notifications (core/strings.ts). */
export type U1NotificationKind =
  | "ready_for_review"
  | "question"
  | "approval_needed"
  | "recovery_decision";

/**
 * EXACT U1 strings (integrations/t3/accessibility/core/strings.ts
 * renderAnnouncement): when the app composes a notification from a synced
 * event instead of a relay payload, the notification text MUST equal what
 * TalkBack announces. Host context is included when the alert arrives while
 * the user is away from the thread (U1 decision §9.3).
 */
export function composeUnlockedStrings(
  kind: U1NotificationKind,
  threadTitle: string,
  hostName?: string,
): { title: string; body: string } {
  const title = threadTitle.trim().length > 0 ? threadTitle.trim() : "A thread";
  const withHost = hostName != null && hostName.trim().length > 0;
  switch (kind) {
    case "ready_for_review":
      return {
        title: withHost ? `Ready for review on ${threadTitle.trim()}` : "Ready for review",
        body: withHost
          ? `${title} on ${hostName!.trim()} is ready for review.`
          : `${title} is ready for review.`,
      };
    case "question":
      return { title: "Question", body: `${title} asks a question.` };
    case "approval_needed":
      return { title: "Approval needed", body: `${title} needs your approval.` };
    case "recovery_decision":
      return { title: "Decision needed", body: `${title} needs a decision.` };
  }
}

/* ---------------------------------------------------------- privacy scanner */

/**
 * Defense in depth: the public version is a constant, and this scan proves it.
 * Returns the leaking needles (must be empty) for the generic public strings
 * and, when the payload claims `containsProjectDetailsInLockScreen`, for the
 * contract lock-screen strings too.
 */
export function lockScreenPrivacyScan(payload: NotificationPayload): {
  preserved: boolean;
  leaks: string[];
} {
  const needles = [
    payload.unlockedTitle,
    payload.unlockedBody,
    payload.threadKey.environmentId,
    payload.threadKey.localThreadId,
    payload.targetCompletionId,
    payload.targetDecisionId,
    payload.dedupeKey,
  ].filter((value): value is string => typeof value === "string" && value.trim().length >= 4);

  const publicText = `${GENERIC_LOCK_SCREEN_TITLE}\n${GENERIC_LOCK_SCREEN_BODY}`;
  const leaks: string[] = [];
  for (const needle of needles) {
    if (publicText.includes(needle)) {
      leaks.push(needle);
    }
  }
  const payloadPrivacyPreserved =
    !payload.containsProjectDetailsInLockScreen ||
    (!payload.lockScreenBody.includes(payload.unlockedTitle) &&
      !payload.lockScreenBody.includes(payload.unlockedBody));
  return { preserved: leaks.length === 0 && payloadPrivacyPreserved, leaks };
}
