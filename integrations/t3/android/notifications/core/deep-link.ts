/**
 * P1 deep links and cold-launch tap routing.
 *
 * Owner: card P1. URI grammar per the M4/1 schema pattern
 * `^customharness://thread/[^/]+/[^/?#]+(\?.*)?$` and the M4/1 evaluator's
 * TryParseDeepLinkThreadKey. Tap routing binds to the H1 environment registry
 * (src/Coordinator/M4/Environments/, integrated): the lookup resolves the
 * CURRENT authorized state — enrollment, account isolation, viewer status,
 * offline last-confirmed state — so a notification tap opens the exact thread
 * only after authentication, and never advances the unread anchor (M4-19).
 *
 * Pure module: no imports, no DOM, no React Native. Node-testable.
 */

import type { ThreadGroup, ThreadKey } from "./types.ts";

/* --------------------------------------------------------------- parse/build */

export interface ParsedDeepLink {
  threadKey: ThreadKey;
  decisionId: string | null;
  completionId: string | null;
}

/** Strict parser; returns null for anything off-grammar. */
export function parseDeepLink(uri: string): ParsedDeepLink | null {
  const match = /^customharness:\/\/thread\/([^/?#]+)\/([^/?#]+)(?:\?.*)?$/.exec(uri);
  if (match === null) {
    return null;
  }
  let environmentId: string;
  let localThreadId: string;
  try {
    environmentId = decodeURIComponent(match[1]);
    localThreadId = decodeURIComponent(match[2]);
  } catch {
    return null;
  }
  if (environmentId.length === 0 || localThreadId.length === 0) {
    return null;
  }
  let decisionId: string | null = null;
  let completionId: string | null = null;
  const queryIndex = uri.indexOf("?");
  if (queryIndex >= 0) {
    const params = new URLSearchParams(uri.slice(queryIndex + 1));
    const decision = params.get("decision");
    const completion = params.get("completion");
    decisionId = decision != null && decision.length > 0 ? decision : null;
    completionId = completion != null && completion.length > 0 ? completion : null;
  }
  return { threadKey: { environmentId, localThreadId }, decisionId, completionId };
}

/** Builder; output satisfies the M4/1 deepLinkUri pattern. */
export function buildDeepLink(
  threadKey: ThreadKey,
  target?: { decisionId?: string; completionId?: string },
): string {
  let uri =
    `customharness://thread/${encodeURIComponent(threadKey.environmentId)}/` +
    `${encodeURIComponent(threadKey.localThreadId)}`;
  const params = new URLSearchParams();
  if (target?.decisionId != null) params.set("decision", target.decisionId);
  if (target?.completionId != null) params.set("completion", target.completionId);
  const query = params.toString();
  return query.length > 0 ? `${uri}?${query}` : uri;
}

/* ------------------------------------------------------------- tap routing */

/** Minimal signed-in state of the device at tap time (the auth gate). */
export interface DeviceSession {
  /** null = signed out (M4-19 signed-out case). */
  signedInAccountId: string | null;
  /** The viewer token this device holds, if any. */
  viewerTokenId: string | null;
}

/**
 * H1-shaped registry lookup result (mirrors
 * src/Coordinator/M4/Environments/ authorization + listings). N1 binds this to
 * the real bridge; tests bind it to fixtures/registry-fixture.json via
 * createRegistryLookup (registry-fixture-adapter.ts).
 */
export interface RegistryLookupResult {
  found: boolean;
  /** environment_not_found | account_mismatch — set only when found=false. */
  denialReasonCode: "environment_not_found" | "account_mismatch" | null;
  listing: {
    connectionStatus: "online" | "offline" | "reconnecting" | "unauthorized";
    lastConfirmedAt: string;
    lastStateConfirmed: boolean;
  } | null;
  threadState: {
    group: ThreadGroup;
    pendingDecisionIds: string[];
    latestCompletionId: string | null;
    reviewedCompletionId: string | null;
    currentSequence: number;
  } | null;
  /** The presenting device's viewer grant status on this host. */
  viewerStatus: "active" | "pending_approval" | "revoked" | null;
}

export type RegistryLookup = (
  threadKey: ThreadKey,
  signedInAccountId: string | null,
  viewerTokenId: string | null,
) => RegistryLookupResult;

export interface TapResolution {
  action: "open_thread_current_state" | "require_reauth" | "refuse_denied";
  /** Present only for open_thread_current_state. */
  target?: {
    threadKey: ThreadKey;
    decisionId: string | null;
    completionId: string | null;
    group: ThreadGroup;
    sequence: number;
    /** False when the host is offline: this is the last-confirmed state. */
    lastStateConfirmed: boolean;
    lastConfirmedAt: string | null;
    /** True when the tapped target already settled — open CURRENT state only. */
    staleTarget: boolean;
  };
  /** True when the app should land on the inbox instead of a thread. */
  opensInbox?: boolean;
  requiresAuthCheck: boolean;
  reason?: string | null;
}

/**
 * Cold-launch tap resolution (M4-19: "Opening a notification resolves the
 * current authorized host/thread"). Authentication gate first; revocation and
 * account isolation refuse; unknown environments degrade to the inbox; an
 * offline host resolves its last-confirmed cached state (never implies live);
 * the unread anchor is never advanced by a tap (R1 owns read mutations).
 */
export function resolveTap(
  uri: string,
  session: DeviceSession,
  lookup: RegistryLookup,
): TapResolution {
  const parsed = parseDeepLink(uri);
  if (parsed === null) {
    return { action: "open_thread_current_state", opensInbox: true, requiresAuthCheck: true, reason: "unparseable_link" };
  }
  if (session.signedInAccountId == null) {
    return { action: "require_reauth", requiresAuthCheck: true, reason: "signed_out" };
  }
  const registry = lookup(parsed.threadKey, session.signedInAccountId, session.viewerTokenId);
  if (!registry.found) {
    if (registry.denialReasonCode === "account_mismatch") {
      // Account isolation: refuse without revealing the thread.
      return { action: "refuse_denied", requiresAuthCheck: true, reason: "account_mismatch" };
    }
    return { action: "open_thread_current_state", opensInbox: true, requiresAuthCheck: true, reason: "thread_not_found" };
  }
  if (registry.viewerStatus === "revoked") {
    return { action: "refuse_denied", requiresAuthCheck: true, reason: "viewer_revoked" };
  }
  if (registry.viewerStatus !== "active") {
    return { action: "require_reauth", requiresAuthCheck: true, reason: "viewer_pending_approval" };
  }
  if (registry.threadState == null || registry.listing == null) {
    return { action: "open_thread_current_state", opensInbox: true, requiresAuthCheck: true, reason: "thread_not_found" };
  }
  const decisionId = parsed.decisionId;
  const completionId = parsed.completionId;
  const staleTarget =
    (completionId != null &&
      ((registry.threadState.reviewedCompletionId != null &&
        registry.threadState.reviewedCompletionId === completionId) ||
        (registry.threadState.latestCompletionId != null &&
          registry.threadState.latestCompletionId !== completionId))) ||
    (decisionId != null && !registry.threadState.pendingDecisionIds.includes(decisionId));
  return {
    action: "open_thread_current_state",
    target: {
      threadKey: parsed.threadKey,
      decisionId,
      completionId,
      group: registry.threadState.group,
      sequence: registry.threadState.currentSequence,
      lastStateConfirmed: registry.listing.lastStateConfirmed,
      lastConfirmedAt: registry.listing.lastConfirmedAt,
      staleTarget,
    },
    requiresAuthCheck: true,
    reason: null,
  };
}
