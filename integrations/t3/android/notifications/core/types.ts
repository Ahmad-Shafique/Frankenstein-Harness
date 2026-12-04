/**
 * P1 shared types — the JavaScript-side mirror of the M4/1 notifications area.
 *
 * Owner: card P1 (integrations/t3/android/notifications/). Self-contained by
 * design: N1 (integrations/t3/android/ui/) adopts these exports; this module
 * NEVER imports from android/ui. The M4/1 C# contract lives in
 * src/Core/M4/Contracts/M4Contracts.cs (area 6); these type aliases mirror its
 * surface exactly (contract M4/1 =
 * ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581).
 *
 * Pure module: no imports, no DOM, no React Native. Node-testable.
 * Erasable-only TypeScript (no enums / namespaces) so Node >= 22.18 and every
 * bundler strips types natively.
 */

/** Composite durable thread key scoped to its owning execution host (M4/1). */
export interface ThreadKey {
  environmentId: string;
  localThreadId: string;
}

/** M4/1 notification categories — exactly three; there is no fourth channel. */
export type NotificationCategory = "question" | "approval" | "completed_work";

/**
 * M4/1 notification action vocabulary (common.schema.json NotificationAction).
 * P1 adds NO new action values: "signed out" reuses `suppress_revoked` with a
 * `signed_out` suppressReason, and the auth-gated tap reuses `require_reauth`.
 */
export type NotificationAction =
  | "deliver"
  | "suppress_disabled"
  | "suppress_duplicate"
  | "suppress_stale"
  | "suppress_revoked"
  | "open_thread_current_state"
  | "require_reauth"
  | "refuse_denied";

/** M4/1 thread groups. */
export type ThreadGroup = "needs_attention" | "working" | "settled";

/** M4/1 NotificationPreferences — three independent toggles + the privacy default. */
export interface NotificationPreferences {
  questionsEnabled: boolean;
  approvalsEnabled: boolean;
  completedWorkEnabled: boolean;
  genericLockScreenPreview: boolean;
}

/** Caller identity and revocation status (M4/1 ActorContext). */
export interface ActorContext {
  accountId: string;
  clientId: string;
  deviceLabel: string;
  viewerTokenId?: string | null;
  viewerRevoked?: boolean;
}

/** M4/1 NotificationPayload, relay → device. */
export interface NotificationPayload {
  notificationId: string;
  /** `<environmentId>/<localThreadId>/<decisionId|completionId>` (confirmed). */
  dedupeKey: string;
  category: NotificationCategory;
  threadKey: ThreadKey;
  accountId: string;
  eventSequence: number;
  lockScreenTitle: string;
  lockScreenBody: string;
  unlockedTitle: string;
  unlockedBody: string;
  containsProjectDetailsInLockScreen: boolean;
  deepLinkUri: string;
  issuedAt: string;
  targetCompletionId?: string | null;
  targetDecisionId?: string | null;
}

/**
 * M4/1 NotificationDispatchContext plus TWO documented P1 extensions (both
 * optional, so M4/1 fixture vectors run unchanged):
 * - `signedOut` — the device has no signed-in account (M4-19 signed-out case).
 * - `resolveCurrentState` — authoritative desktop-state lookup backed by the
 *   H1 environment registry; when present it wins over the static context
 *   fields for the staleness check.
 */
export interface DispatchContext {
  hostOwnerAccountId: string;
  recipientActor: ActorContext;
  preferences: NotificationPreferences;
  deliveredDedupeKeys: string[];
  currentThreadGroup: ThreadGroup;
  currentPendingDecisionIds: string[];
  currentThreadSequence: number;
  currentLatestCompletionId?: string | null;
  currentReviewedCompletionId?: string | null;
  isTapResolution?: boolean;
  signedOut?: boolean;
  resolveCurrentState?: (threadKey: ThreadKey) => CurrentThreadState | null;
}

/** Snapshot the H1 registry lookup returns for a thread (host-authoritative). */
export interface CurrentThreadState {
  group: ThreadGroup;
  pendingDecisionIds: string[];
  latestCompletionId: string | null;
  reviewedCompletionId: string | null;
  currentSequence: number;
}

/** M4/1 NotificationResolution — the decision function's output. */
export interface NotificationResolution {
  action: NotificationAction;
  resolvedThreadKey: ThreadKey | null;
  resolvedGroup: ThreadGroup | null;
  resolvedSequence: number | null;
  lockScreenPrivacyPreserved: boolean;
  preservesUnreadAnchor: boolean;
  /** Always false: P1 never produces a duplicate action. */
  createsDuplicateAction: false;
  requiresAuthCheck: boolean;
  suppressReason?: string | null;
}
