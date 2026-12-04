/**
 * Typed views of the K0 contract suite `M4/1`
 * (manifest SHA-256 ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581).
 *
 * This is the subset card N1 consumes. Authoritative sources:
 * docs/contracts/m4/schemas/*.schema.json and src/Core/M4/Contracts/M4Contracts.cs.
 * Field names are snake_case exactly as serialized in the fixtures. Fixtures are read-only.
 */

export const CONTRACT_VERSION = "M4/1" as const;
/** The manifest SHA-256 committed to in this card's receipt (K0 README §Version identity). */
export const CONTRACT_MANIFEST_SHA256 =
  "ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581";

export type CaseClass = "active" | "completion" | "stale" | "duplicate" | "denied";
export type ContractArea =
  | "identifiers"
  | "capabilities"
  | "cursor"
  | "idempotency"
  | "review"
  | "notifications";

export interface ThreadKey {
  readonly environmentId: string;
  readonly localThreadId: string;
}

export function threadKeyId(key: ThreadKey): string {
  return `${key.environmentId}/${key.localThreadId}`;
}

export interface ActorContext {
  readonly accountId: string;
  readonly clientId: string;
  readonly deviceLabel: string;
  readonly viewerTokenId: string | null;
  readonly viewerRevoked: boolean;
}

// ---------------------------------------------------------------------------
// Area 1 — identifiers
// ---------------------------------------------------------------------------

export type HarnessKind =
  | "codex"
  | "claude_code"
  | "deepseek_harness"
  | "kimi_desktop"
  | "zcode";

export type HostConnectionStatus = "online" | "offline" | "reconnecting" | "unauthorized";

export interface HostRecord {
  readonly environmentId: string;
  readonly friendlyName: string;
  readonly disambiguator: string | null;
  readonly displayLabel: string;
  readonly isCurrentDevice: boolean;
  readonly ownerAccountId: string;
  readonly connectionStatus: HostConnectionStatus;
  readonly lastSeenAt: string;
}

export type SessionOwnership = "managed" | "attached_desktop";

export interface ActiveSegment {
  readonly segmentId: string;
  readonly harnessInstanceId: string;
  readonly harnessKind: HarnessKind;
  readonly accountRef: string;
  readonly sessionOwnership: SessionOwnership;
  readonly nativeSessionId: string;
  readonly nativeTurnId: string | null;
  readonly effectiveModelId: string;
  readonly segmentStartSequence: number;
  readonly segmentCursor: number;
}

export interface ThreadRecord {
  readonly threadKey: ThreadKey;
  readonly workspacePath: string;
  readonly title: string;
  readonly ownerAccountId: string;
  readonly activeSegment: ActiveSegment | null;
  readonly priorSegments: readonly ActiveSegment[] | null;
  readonly legacyReadOnly: boolean;
  readonly legacyRunId: string | null;
}

export interface IdentifiersInput {
  readonly hosts: readonly HostRecord[];
  readonly threads: readonly ThreadRecord[];
  readonly requestingActor: ActorContext;
  readonly targetThreadKey: ThreadKey | null;
  readonly renameEvent: {
    readonly threadKey: ThreadKey;
    readonly environmentId: string;
    readonly oldFriendlyName: string;
    readonly newFriendlyName: string;
    readonly newDisplayLabel: string;
  } | null;
}

// ---------------------------------------------------------------------------
// Area 2 — capabilities
// ---------------------------------------------------------------------------

export type BridgeStatus = "ready" | "starting" | "stopped" | "degraded";

export interface CapabilityEntry {
  readonly capability: string;
  readonly status: "available" | "unavailable";
  readonly reason: string | null;
}

export interface ModelEntry {
  readonly modelId: string;
  readonly displayName: string;
  readonly availability: "available" | "unavailable";
  readonly unavailableReason: string | null;
  readonly isDefault: boolean;
  readonly supportsNextTurnSwitch: boolean;
  readonly requiresFreshSession: boolean;
}

export interface HarnessInstance {
  readonly harnessInstanceId: string;
  readonly environmentId: string;
  readonly harnessKind: HarnessKind;
  readonly displayName: string;
  readonly accountAlias: string;
  readonly sessionOwnership: SessionOwnership;
  readonly bridgeStatus: BridgeStatus;
  readonly capabilities: readonly CapabilityEntry[];
  readonly models: readonly ModelEntry[];
  readonly refreshedAt: string;
}

export interface ModelSelectionRequest {
  readonly threadKey: ThreadKey;
  readonly actor: ActorContext;
  readonly targetHarnessInstanceId: string;
  readonly targetModelId: string;
  readonly requiredCapability: string;
  readonly hasInFlightTurn: boolean;
  readonly inFlightHarnessInstanceId: string | null;
  readonly inFlightModelId: string | null;
  readonly userCancelledSwitch: boolean;
}

export interface CapabilitiesInput {
  readonly hostOwnerAccountId: string;
  readonly instances: readonly HarnessInstance[];
  readonly selectionRequest: ModelSelectionRequest;
}

export interface CapabilitiesExpectation {
  readonly selectionAccepted: boolean;
  readonly rejectionReasonCode: string | null;
  readonly silentSubstitutionAllowed: boolean;
  readonly draftPreserved: boolean;
  readonly inFlightRecipientUnchanged: boolean;
  readonly singleModelStillDisplayed: boolean;
  readonly allUnavailableEntriesHaveReason: boolean;
  readonly handoffPreview: {
    readonly fromModelId: string;
    readonly previewText: string;
  } | null;
}

// ---------------------------------------------------------------------------
// Area 3 — cursor / read position
// ---------------------------------------------------------------------------

export interface ReadPosition {
  readonly accountId: string;
  readonly threadKey: ThreadKey;
  readonly lastReadEventSequence: number;
  readonly unseenAnchorSequence: number | null;
  readonly updatedAt: string;
}

export interface HostEvent {
  readonly threadKey: ThreadKey;
  readonly sequence: number;
  readonly segmentId: string;
  readonly eventKind: string;
  readonly summary: string;
  readonly recordedAt: string;
  readonly nativeTurnId: string | null;
  readonly completionId: string | null;
  readonly decisionId: string | null;
}

export interface CursorInput {
  readonly hostOwnerAccountId: string;
  readonly earliestAvailableSequence: number;
  readonly latestSequence: number;
  readonly hostEvents: readonly HostEvent[];
  readonly request: {
    readonly threadKey: ThreadKey;
    readonly actor: ActorContext;
    readonly clientLastSequence: number;
    readonly clientAppliedSequences: readonly number[] | null;
    readonly maxEvents: number;
    readonly hasUnsentLocalDraft: boolean;
  };
  readonly readPosition: ReadPosition | null;
}

// ---------------------------------------------------------------------------
// Area 5 — review
// ---------------------------------------------------------------------------

export interface ReviewCompletion {
  readonly completionId: string;
  readonly threadKey: ThreadKey;
  readonly segmentId: string;
  readonly nativeTurnId: string | null;
  readonly isRootCompletion: boolean;
  readonly terminalStatus: "completed" | "stopped" | "denied" | "failed";
  readonly completedAt: string;
  readonly summary: string;
  readonly changedFilesCount: number;
  readonly artifactsCount: number;
  readonly eventSequence: number;
}

export interface SettlementRecord {
  readonly settlementId: string;
  readonly reviewedCompletionId: string;
  readonly settledAt: string;
}

export interface ThreadReviewState {
  readonly threadKey: ThreadKey;
  readonly hostOwnerAccountId: string;
  readonly activeWorkRunning: boolean;
  readonly pendingApprovalIds: readonly string[];
  readonly pendingQuestionIds: readonly string[];
  readonly pendingRecoveryDecisionIds: readonly string[];
  readonly recordedCompletions: readonly ReviewCompletion[];
  readonly currentCursor: number;
  readonly settledReceipts: readonly {
    readonly receiptId: string;
    readonly commandId: string;
    readonly actionType: string;
    readonly targetCompletionId: string | null;
    readonly settlementId: string | null;
  }[];
  readonly latestRootCompletionId: string | null;
  readonly reviewedCompletionId: string | null;
  readonly activeSettlement: SettlementRecord | null;
  readonly readPosition: ReadPosition | null;
}

export type ReviewActionType =
  | "record_completion"
  | "update_read_position"
  | "mark_reviewed_and_settle"
  | "request_changes"
  | "undo_settlement";

export interface ReviewStep {
  readonly stepId: string;
  readonly actionType: ReviewActionType;
  readonly actor: ActorContext;
  readonly commandId: string;
  readonly timestamp: string;
  readonly completion?: ReviewCompletion;
  readonly newReadSequence?: number;
  readonly targetCompletionId?: string;
  readonly targetSettlementId?: string;
  readonly followUpPrompt?: string;
  readonly generatedReceiptId: string;
  readonly generatedSettlementId?: string;
}

export interface ReviewInput {
  readonly initialState: ThreadReviewState;
  readonly steps: readonly ReviewStep[];
}

export interface StepExpectation {
  readonly stepId: string;
  readonly outcome: "applied" | "replayed" | "rejected_stale" | "rejected_denied";
  readonly deduplicated: boolean;
  readonly effectApplied: boolean;
  readonly resultingGroup: "needs_attention" | "working" | "settled";
  readonly resultingAttentionReason:
    | "approval_needed"
    | "question"
    | "recovery_decision"
    | "ready_for_review"
    | null;
  readonly resultingPendingReview: boolean;
  readonly resultingPendingReviewCount: number;
  readonly resultingReviewedCompletionId: string | null;
  readonly restartsNativeWork: boolean;
  readonly expectedReceiptId: string;
  readonly reasonCode: string | null;
}

// ---------------------------------------------------------------------------
// Area 6 — notifications (P1 surface; N1 resolves deep links)
// ---------------------------------------------------------------------------

export interface NotificationPreferences {
  readonly questionsEnabled: boolean;
  readonly approvalsEnabled: boolean;
  readonly completedWorkEnabled: boolean;
  readonly genericLockScreenPreview: boolean;
}

export interface NotificationPayload {
  readonly notificationId: string;
  readonly dedupeKey: string;
  readonly category: "question" | "approval" | "completed_work";
  readonly threadKey: ThreadKey;
  readonly accountId: string;
  readonly eventSequence: number;
  readonly lockScreenTitle: string;
  readonly lockScreenBody: string;
  readonly unlockedTitle: string;
  readonly unlockedBody: string;
  readonly containsProjectDetailsInLockScreen: boolean;
  readonly deepLinkUri: string;
  readonly issuedAt: string;
  readonly targetCompletionId: string | null;
  readonly targetDecisionId: string | null;
}

export interface NotificationResolution {
  readonly action:
    | "deliver"
    | "suppress_disabled"
    | "suppress_duplicate"
    | "suppress_stale"
    | "suppress_revoked"
    | "open_thread_current_state"
    | "require_reauth"
    | "refuse_denied";
  readonly resolvedThreadKey: ThreadKey;
  readonly resolvedGroup: "needs_attention" | "working" | "settled";
  readonly resolvedSequence: number;
  readonly lockScreenPrivacyPreserved: boolean;
  readonly preservesUnreadAnchor: boolean;
  readonly createsDuplicateAction: boolean;
  readonly requiresAuthCheck: boolean;
  readonly suppressReason: string | null;
}

// ---------------------------------------------------------------------------
// Envelope
// ---------------------------------------------------------------------------

export interface FixtureEnvelope<A extends ContractArea = ContractArea> {
  readonly contractVersion: typeof CONTRACT_VERSION;
  readonly area: A;
  readonly caseClass: CaseClass;
  readonly fixtureId: string;
  readonly description: string;
  readonly input: unknown;
  readonly expectation: unknown;
  /** notifications fixtures only: multiple cases per file. */
  readonly cases?: unknown;
}

export type IdentifiersFixture = FixtureEnvelope<"identifiers"> & {
  readonly input: IdentifiersInput;
};
export type CapabilitiesFixture = FixtureEnvelope<"capabilities"> & {
  readonly input: CapabilitiesInput;
  readonly expectation: CapabilitiesExpectation;
};
export type CursorFixture = FixtureEnvelope<"cursor"> & {
  readonly input: CursorInput;
  readonly expectation: {
    readonly status: string;
    readonly gapDetected: boolean;
    readonly resyncRequested: boolean;
    readonly preserveLocalDraft: boolean;
    readonly freshEventsAppliedCount: number;
    readonly expectedFreshSequences: readonly number[];
    readonly expectedNextCursor: number;
    readonly expectedUnchangedReadPosition: number;
    readonly denialReasonCode: string | null;
  };
};
export type ReviewFixture = FixtureEnvelope<"review"> & {
  readonly input: ReviewInput;
  readonly expectation: { readonly stepExpectations: readonly StepExpectation[] };
};
export interface NotificationCase {
  readonly caseId: string;
  readonly context: {
    readonly hostOwnerAccountId: string;
    readonly recipientActor: ActorContext;
    readonly preferences: NotificationPreferences;
    readonly deliveredDedupeKeys: readonly string[];
    readonly currentThreadGroup: "needs_attention" | "working" | "settled";
    readonly currentPendingDecisionIds: readonly string[];
    readonly currentThreadSequence: number;
    readonly currentLatestCompletionId: string | null;
    readonly currentReviewedCompletionId: string | null;
    readonly isTapResolution: boolean;
  };
  readonly payload: NotificationPayload;
}
export type NotificationsFixture = FixtureEnvelope<"notifications"> & {
  readonly input: { readonly cases: readonly NotificationCase[] };
  readonly expectation: { readonly caseExpectations: readonly { readonly caseId: string; readonly resolution: NotificationResolution }[] };
}
