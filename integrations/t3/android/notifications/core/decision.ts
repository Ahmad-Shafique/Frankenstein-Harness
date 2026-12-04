/**
 * P1 notification decision function â€” the JavaScript port of the M4/1
 * reference evaluator `M4ContractRules.EvaluateNotification`
 * (src/Core/M4/Contracts/M4Contracts.cs, area 6) plus two documented P1
 * extensions (both optional fields on DispatchContext, so the M4/1 fixture
 * vectors run byte-identically through this port):
 *
 * 1. `signedOut` â€” M4-19's signed-out case. Delivery is suppressed with the
 *    M4/1 action `suppress_revoked` and suppressReason `signed_out` (no new
 *    action value: the contract enum stays fixed); a tap on a still-installed
 *    notification resolves to `require_reauth` â€” the auth gate â€” instead of
 *    opening the thread.
 * 2. `resolveCurrentState` â€” the authoritative desktop-state lookup backed by
 *    the H1 environment registry (src/Coordinator/M4/Environments/). When
 *    present it REPLACES the static context fields for staleness: an already
 *    settled completion or an already answered decision on the desktop
 *    suppresses the push (`suppress_stale`) and an unknown thread is treated
 *    as stale (`thread_not_found`). This is the "already settled on desktop"
 *    resolution path M4-19 requires.
 *
 * Ordering (must match the C# evaluator exactly): privacy flag â†’ deep-link
 * parse â†’ revoked â†’ account mismatch â†’ tap resolution â†’ preference â†’
 * duplicate â†’ stale â†’ deliver. The signed-out check precedes revoked
 * (no identity is a strictly earlier gate).
 *
 * Pure module: no imports, no DOM, no React Native. Node-testable.
 */

import type {
  CurrentThreadState,
  DispatchContext,
  NotificationPayload,
  NotificationResolution,
  ThreadKey,
} from "./types.ts";

/** Parse `customharness://thread/<environmentId>/<localThreadId>` (deep-link.ts
 * owns the full grammar; the evaluator only needs the resolved key). */
function tryParseDeepLinkThreadKey(
  deepLinkUri: string,
): { environmentId: string; localThreadId: string } | null {
  if (!/^[a-z][a-z0-9+.-]*:/i.test(deepLinkUri)) {
    return null;
  }
  const match = /^customharness:\/\/thread\/([^/?#]+)\/([^/?#]+)(?:\?.*)?$/.exec(deepLinkUri);
  if (match === null) {
    return null;
  }
  try {
    return {
      environmentId: decodeURIComponent(match[1]),
      localThreadId: decodeURIComponent(match[2]),
    };
  } catch {
    return null;
  }
}

/** True when the payload's target already settled/answered on the desktop. */
function isTargetStale(
  payload: NotificationPayload,
  state: CurrentThreadState,
): boolean {
  if (
    payload.category === "completed_work" &&
    payload.targetCompletionId != null
  ) {
    if (
      state.reviewedCompletionId != null &&
      state.reviewedCompletionId === payload.targetCompletionId
    ) {
      return true;
    }
    if (state.latestCompletionId != null && state.latestCompletionId !== payload.targetCompletionId) {
      return true;
    }
  }
  if (
    (payload.category === "approval" || payload.category === "question") &&
    payload.targetDecisionId != null &&
    !state.pendingDecisionIds.includes(payload.targetDecisionId)
  ) {
    return true;
  }
  return false;
}

/** The decision: deliver, suppress (with a usable reason), or resolve a tap. */
export function evaluateNotification(
  item: { context: DispatchContext; payload: NotificationPayload },
): NotificationResolution {
  const ctx = item.context;
  const payload = item.payload;

  // Authoritative desktop state first: the H1 registry lookup wins when bound.
  const lookedUp = ctx.resolveCurrentState?.(payload.threadKey);
  const unknownThread = lookedUp === null;
  const state: CurrentThreadState =
    lookedUp ??
    {
      group: ctx.currentThreadGroup,
      pendingDecisionIds: ctx.currentPendingDecisionIds,
      latestCompletionId: ctx.currentLatestCompletionId ?? null,
      reviewedCompletionId: ctx.currentReviewedCompletionId ?? null,
      currentSequence: ctx.currentThreadSequence,
    };

  // M4/1 lock-screen privacy rule (fail-visible; presentation additionally
  // hard-guarantees the generic public version â€” defense in depth).
  const lockScreenPrivacyPreserved =
    !ctx.preferences.genericLockScreenPreview || !payload.containsProjectDetailsInLockScreen;

  const parsedDeepLinkKey = tryParseDeepLinkThreadKey(payload.deepLinkUri);

  // 0. P1 extension: signed-out device â€” no account, no delivery, and a tap
  //    resolves through the sign-in gate instead of the thread.
  if (ctx.signedOut === true) {
    return ctx.isTapResolution === true
      ? {
          action: "require_reauth",
          resolvedThreadKey: null,
          resolvedGroup: null,
          resolvedSequence: null,
          lockScreenPrivacyPreserved,
          preservesUnreadAnchor: true,
          createsDuplicateAction: false,
          requiresAuthCheck: true,
          suppressReason: "signed_out",
        }
      : {
          action: "suppress_revoked",
          resolvedThreadKey: null,
          resolvedGroup: null,
          resolvedSequence: null,
          lockScreenPrivacyPreserved,
          preservesUnreadAnchor: true,
          createsDuplicateAction: false,
          requiresAuthCheck: true,
          suppressReason: "signed_out",
        };
  }

  // 1. Authorization & revocation (M4/1 order).
  if (ctx.recipientActor.viewerRevoked === true) {
    return ctx.isTapResolution === true
      ? {
          action: "refuse_denied",
          resolvedThreadKey: null,
          resolvedGroup: null,
          resolvedSequence: null,
          lockScreenPrivacyPreserved,
          preservesUnreadAnchor: true,
          createsDuplicateAction: false,
          requiresAuthCheck: true,
          suppressReason: "viewer_revoked",
        }
      : {
          action: "suppress_revoked",
          resolvedThreadKey: null,
          resolvedGroup: null,
          resolvedSequence: null,
          lockScreenPrivacyPreserved,
          preservesUnreadAnchor: true,
          createsDuplicateAction: false,
          requiresAuthCheck: true,
          suppressReason: "viewer_revoked",
        };
  }

  if (
    ctx.recipientActor.accountId !== ctx.hostOwnerAccountId ||
    ctx.recipientActor.accountId !== payload.accountId
  ) {
    return {
      action: ctx.isTapResolution === true ? "refuse_denied" : "suppress_revoked",
      resolvedThreadKey: null,
      resolvedGroup: null,
      resolvedSequence: null,
      lockScreenPrivacyPreserved,
      preservesUnreadAnchor: true,
      createsDuplicateAction: false,
      requiresAuthCheck: true,
      suppressReason: "account_mismatch",
    };
  }

  // 2. Tap resolution navigates to the CURRENT authorized state (never a
  //    stale replay, never a duplicate action, never past the read anchor).
  if (ctx.isTapResolution === true) {
    const targetKey = parsedDeepLinkKey ?? payload.threadKey;
    const staleTarget = !unknownThread && isTargetStale(payload, state);
    return {
      action: "open_thread_current_state",
      resolvedThreadKey: targetKey,
      resolvedGroup: state.group,
      resolvedSequence: state.currentSequence,
      lockScreenPrivacyPreserved,
      preservesUnreadAnchor: true,
      createsDuplicateAction: false,
      requiresAuthCheck: true,
      suppressReason: staleTarget ? "target_already_settled" : null,
    };
  }

  // 3. Independent preference gate (the three toggles).
  const categoryEnabled =
    payload.category === "question"
      ? ctx.preferences.questionsEnabled
      : payload.category === "approval"
        ? ctx.preferences.approvalsEnabled
        : ctx.preferences.completedWorkEnabled;
  if (!categoryEnabled) {
    return {
      action: "suppress_disabled",
      resolvedThreadKey: payload.threadKey,
      resolvedGroup: state.group,
      resolvedSequence: state.currentSequence,
      lockScreenPrivacyPreserved,
      preservesUnreadAnchor: true,
      createsDuplicateAction: false,
      requiresAuthCheck: false,
      suppressReason: "preference_disabled",
    };
  }

  // 4. Duplicate suppression by dedupeKey.
  if (ctx.deliveredDedupeKeys.includes(payload.dedupeKey)) {
    return {
      action: "suppress_duplicate",
      resolvedThreadKey: payload.threadKey,
      resolvedGroup: state.group,
      resolvedSequence: state.currentSequence,
      lockScreenPrivacyPreserved,
      preservesUnreadAnchor: true,
      createsDuplicateAction: false,
      requiresAuthCheck: false,
      suppressReason: "duplicate_dedupe_key",
    };
  }

  // 5. Stale target: settled on desktop / decision answered / thread unknown,
  //    resolved through the H1 registry lookup when bound.
  if (unknownThread) {
    return {
      action: "suppress_stale",
      resolvedThreadKey: payload.threadKey,
      resolvedGroup: null,
      resolvedSequence: null,
      lockScreenPrivacyPreserved,
      preservesUnreadAnchor: true,
      createsDuplicateAction: false,
      requiresAuthCheck: false,
      suppressReason: "thread_not_found",
    };
  }
  if (isTargetStale(payload, state)) {
    return {
      action: "suppress_stale",
      resolvedThreadKey: payload.threadKey,
      resolvedGroup: state.group,
      resolvedSequence: state.currentSequence,
      lockScreenPrivacyPreserved,
      preservesUnreadAnchor: true,
      createsDuplicateAction: false,
      requiresAuthCheck: false,
      suppressReason: "target_already_settled",
    };
  }

  // 6. Deliver with the resolved deep-link target.
  return {
    action: "deliver",
    resolvedThreadKey: parsedDeepLinkKey ?? payload.threadKey,
    resolvedGroup: state.group,
    resolvedSequence: payload.eventSequence,
    lockScreenPrivacyPreserved,
    preservesUnreadAnchor: true,
    createsDuplicateAction: false,
    requiresAuthCheck: true,
    suppressReason: null,
  };
}
