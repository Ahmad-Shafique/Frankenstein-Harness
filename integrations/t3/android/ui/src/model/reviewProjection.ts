/**
 * Review lifecycle projection for the UI (pure).
 *
 * SCOPE NOTE: the authoritative review semantics belong to B1/R1
 * (`src/Core/M4/Contracts/M4Contracts.cs` `M4ContractRules.ProjectReviewState`). This is a
 * UI-local projection over the M4/1 review fixtures used ONLY to drive fixture-backed
 * rendering and N1's unit tests; it implements exactly the invariants the review fixtures
 * pin that the UI must mirror:
 * - child completion keeps parent `working`, creates no review item;
 * - root completion moves to `needs_attention` / `ready_for_review` with one pending review;
 * - `update_read_position` NEVER clears pending review (reading preserves review);
 * - `mark_reviewed_and_settle` moves to `settled` and records `reviewedCompletionId`;
 * - `undo_settlement` restores `ready_for_review` without restarting native work;
 * - `request_changes` resumes `working` (restartsNativeWork true) keeping the reviewed ID;
 * - fenced settle of an older completion is `rejected_stale` and cannot clear a newer one;
 * - revoked viewers are `rejected_denied` with review intact.
 *
 * Components render from the projected state only — never from raw fixture bytes.
 */

import type {
  ReviewFixture,
  ReviewStep,
  StepExpectation,
  ThreadReviewState,
  ThreadGroup,
  AttentionReason,
} from "../contract/types.ts";

export interface ReviewProjectionStepResult {
  readonly stepId: string;
  readonly outcome: StepExpectation["outcome"];
  readonly group: ThreadGroup;
  readonly attentionReason: AttentionReason | null;
  readonly pendingReview: boolean;
  readonly pendingReviewCount: number;
  readonly reviewedCompletionId: string | null;
  readonly restartsNativeWork: boolean;
  readonly receiptId: string;
  /** UI hint: the Undo chip replaces the primary button transiently after settle. */
  readonly undoAvailable: boolean;
  /** UI hint: active settlement to undo (settlementId), null after undo/request_changes. */
  readonly activeSettlementId: string | null;
}

export interface ReviewProjection {
  readonly state: ThreadReviewState;
  readonly steps: readonly ReviewProjectionStepResult[];
  readonly group: ThreadGroup;
  readonly attentionReason: AttentionReason | null;
  readonly undoAvailable: boolean;
}

function groupFor(state: ThreadReviewState): {
  group: ThreadGroup;
  attentionReason: AttentionReason | null;
} {
  if (state.pendingApprovalIds.length > 0) {
    return { group: "needs_attention", attentionReason: "approval_needed" };
  }
  if (state.pendingQuestionIds.length > 0) {
    return { group: "needs_attention", attentionReason: "question" };
  }
  if (state.pendingRecoveryDecisionIds.length > 0) {
    return { group: "needs_attention", attentionReason: "recovery_decision" };
  }
  // A root completion re-opens review whenever the latest root is not the reviewed one
  // (review.stale step-3: newer completion re-opens review even after an older settle).
  if (state.latestRootCompletionId !== state.reviewedCompletionId && state.latestRootCompletionId !== null) {
    return { group: "needs_attention", attentionReason: "ready_for_review" };
  }
  if (state.activeWorkRunning) {
    return { group: "working", attentionReason: null };
  }
  return { group: "settled", attentionReason: null };
}

function pendingReviewOf(state: ThreadReviewState): boolean {
  return state.latestRootCompletionId !== null && state.latestRootCompletionId !== state.reviewedCompletionId;
}

/** Revoked viewers AND foreign accounts are denied (review.denied). */
function denied(state: ThreadReviewState, actor: ReviewStep["actor"]): boolean {
  return actor.viewerRevoked || actor.accountId !== state.hostOwnerAccountId;
}

function applyStep(
  state: ThreadReviewState,
  step: ReviewStep,
): { nextState: ThreadReviewState; result: ReviewProjectionStepResult } {
  if (denied(state, step.actor)) {
    const g = groupFor(state);
    const pending = pendingReviewOf(state);
    return {
      nextState: state,
      result: {
        stepId: step.stepId,
        outcome: "rejected_denied",
        group: g.group,
        attentionReason: g.attentionReason,
        pendingReview: pending,
        pendingReviewCount: pending ? 1 : 0,
        reviewedCompletionId: state.reviewedCompletionId,
        restartsNativeWork: false,
        receiptId: step.generatedReceiptId,
        undoAvailable: state.activeSettlement !== null,
        activeSettlementId: state.activeSettlement?.settlementId ?? null,
      },
    };
  }

  switch (step.actionType) {
    case "record_completion": {
      const completion = step.completion;
      if (!completion) {
        throw new Error(`record_completion step ${step.stepId} without completion`);
      }
      const alreadyRecorded = state.recordedCompletions.some(
        (c) => c.completionId === completion.completionId,
      );
      if (alreadyRecorded) {
        const g = groupFor(state);
        const pending = pendingReviewOf(state);
        return {
          nextState: state,
          result: {
            stepId: step.stepId,
            outcome: "replayed",
            group: g.group,
            attentionReason: g.attentionReason,
            pendingReview: pending,
            pendingReviewCount: pending ? 1 : 0,
            reviewedCompletionId: state.reviewedCompletionId,
            restartsNativeWork: false,
            receiptId: step.generatedReceiptId,
            undoAvailable: state.activeSettlement !== null,
            activeSettlementId: state.activeSettlement?.settlementId ?? null,
          },
        };
      }
      const nextState: ThreadReviewState = {
        ...state,
        recordedCompletions: [...state.recordedCompletions, completion],
        currentCursor: Math.max(state.currentCursor, completion.eventSequence),
        latestRootCompletionId: completion.isRootCompletion
          ? completion.completionId
          : state.latestRootCompletionId,
      };
      const g = groupFor(nextState);
      const pendingReview = pendingReviewOf(nextState);
      return {
        nextState,
        result: {
          stepId: step.stepId,
          outcome: "applied",
          group: g.group,
          attentionReason: g.attentionReason,
          pendingReview,
          pendingReviewCount: pendingReview ? 1 : 0,
          reviewedCompletionId: nextState.reviewedCompletionId,
          restartsNativeWork: false,
          receiptId: step.generatedReceiptId,
          undoAvailable: nextState.activeSettlement !== null,
          activeSettlementId: nextState.activeSettlement?.settlementId ?? null,
        },
      };
    }

    case "update_read_position": {
      // Reading NEVER clears pending review (review.active step-read-transcript).
      const nextState: ThreadReviewState = {
        ...state,
        currentCursor: Math.max(
          state.currentCursor,
          step.newReadSequence ?? state.currentCursor,
        ),
      };
      const g = groupFor(nextState);
      const pendingReview = pendingReviewOf(nextState);
      return {
        nextState,
        result: {
          stepId: step.stepId,
          outcome: "applied",
          group: g.group,
          attentionReason: g.attentionReason,
          pendingReview,
          pendingReviewCount: pendingReview ? 1 : 0,
          reviewedCompletionId: nextState.reviewedCompletionId,
          restartsNativeWork: false,
          receiptId: step.generatedReceiptId,
          undoAvailable: nextState.activeSettlement !== null,
          activeSettlementId: nextState.activeSettlement?.settlementId ?? null,
        },
      };
    }

    case "mark_reviewed_and_settle": {
      const target = step.targetCompletionId!;
      // Settled-receipt replay: the same commandId re-returns the ORIGINAL receiptId with no
      // second effect (review.duplicate step-4).
      const replayed = state.settledReceipts.find(
        (receipt) => receipt.commandId === step.commandId && receipt.actionType === "mark_reviewed_and_settle",
      );
      if (replayed) {
        const g = groupFor(state);
        const pending = pendingReviewOf(state);
        return {
          nextState: state,
          result: {
            stepId: step.stepId,
            outcome: "replayed",
            group: g.group,
            attentionReason: g.attentionReason,
            pendingReview: pending,
            pendingReviewCount: pending ? 1 : 0,
            reviewedCompletionId: state.reviewedCompletionId,
            restartsNativeWork: false,
            receiptId: replayed.receiptId,
            undoAvailable: state.activeSettlement !== null,
            activeSettlementId: state.activeSettlement?.settlementId ?? null,
          },
        };
      }
      const stale =
        state.latestRootCompletionId !== null && target !== state.latestRootCompletionId;
      if (stale) {
        // An older completion cannot be settled after a newer one arrived.
        const g = groupFor(state);
        const pending = pendingReviewOf(state);
        return {
          nextState: state,
          result: {
            stepId: step.stepId,
            outcome: "rejected_stale",
            group: g.group,
            attentionReason: g.attentionReason,
            pendingReview: pending,
            pendingReviewCount: pending ? 1 : 0,
            reviewedCompletionId: state.reviewedCompletionId,
            restartsNativeWork: false,
            receiptId: step.generatedReceiptId,
            undoAvailable: state.activeSettlement !== null,
            activeSettlementId: state.activeSettlement?.settlementId ?? null,
          },
        };
      }
      const settlementId = step.generatedSettlementId ?? `stl-${step.commandId}`;
      const nextState: ThreadReviewState = {
        ...state,
        reviewedCompletionId: target,
        activeSettlement: {
          settlementId,
          reviewedCompletionId: target,
          settledAt: step.timestamp,
        },
        activeWorkRunning: false,
        settledReceipts: [
          ...state.settledReceipts,
          {
            receiptId: step.generatedReceiptId,
            commandId: step.commandId,
            actionType: "mark_reviewed_and_settle",
            targetCompletionId: target,
            settlementId,
          },
        ],
      };
      const g = groupFor(nextState);
      return {
        nextState,
        result: {
          stepId: step.stepId,
          outcome: "applied",
          group: g.group, // settled
          attentionReason: g.attentionReason,
          pendingReview: false,
          pendingReviewCount: 0,
          reviewedCompletionId: nextState.reviewedCompletionId,
          restartsNativeWork: false,
          receiptId: step.generatedReceiptId,
          undoAvailable: true,
          activeSettlementId: settlementId,
        },
      };
    }

    case "undo_settlement": {
      const target = step.targetSettlementId;
      // Undo keys to its exact settlement AND cannot mask a newer completion
      // (review.stale step-4: a settlement older than the latest root is stale).
      const canUndo =
        state.activeSettlement !== null &&
        (target === undefined || target === state.activeSettlement.settlementId) &&
        state.latestRootCompletionId === state.activeSettlement.reviewedCompletionId;
      if (!canUndo) {
        const g = groupFor(state);
        const pending = pendingReviewOf(state);
        return {
          nextState: state,
          result: {
            stepId: step.stepId,
            outcome: "rejected_stale",
            group: g.group,
            attentionReason: g.attentionReason,
            pendingReview: pending,
            pendingReviewCount: pending ? 1 : 0,
            reviewedCompletionId: state.reviewedCompletionId,
            restartsNativeWork: false,
            receiptId: step.generatedReceiptId,
            undoAvailable: false,
            activeSettlementId: state.activeSettlement?.settlementId ?? null,
          },
        };
      }
      const nextState: ThreadReviewState = {
        ...state,
        reviewedCompletionId: null,
        activeSettlement: null,
        activeWorkRunning: state.activeWorkRunning,
      };
      const g = groupFor(nextState);
      const pending = pendingReviewOf(nextState);
      return {
        nextState,
        result: {
          stepId: step.stepId,
          outcome: "applied",
          group: g.group, // back to needs_attention / ready_for_review
          attentionReason: g.attentionReason,
          pendingReview: pending,
          pendingReviewCount: pending ? 1 : 0,
          reviewedCompletionId: null,
          restartsNativeWork: false, // undo never restarts native work
          receiptId: step.generatedReceiptId,
          undoAvailable: false,
          activeSettlementId: null,
        },
      };
    }

    case "request_changes": {
      // Requesting changes acknowledges the current root completion (the rework decision
      // consumes the review item) and resumes work: group working, reviewedCompletionId
      // kept, native work restarts (review.completion step-4).
      const nextState: ThreadReviewState = {
        ...state,
        activeWorkRunning: true,
        reviewedCompletionId: state.reviewedCompletionId ?? state.latestRootCompletionId,
        activeSettlement: null,
      };
      const g = groupFor(nextState);
      return {
        nextState,
        result: {
          stepId: step.stepId,
          outcome: "applied",
          group: g.group, // working
          attentionReason: g.attentionReason,
          pendingReview: false,
          pendingReviewCount: 0,
          reviewedCompletionId: nextState.reviewedCompletionId,
          restartsNativeWork: true,
          receiptId: step.generatedReceiptId,
          undoAvailable: false,
          activeSettlementId: null,
        },
      };
    }
  }
}

export function projectReviewFixture(fixture: ReviewFixture): ReviewProjection {
  let state = fixture.input.initialState;
  const results: ReviewProjectionStepResult[] = [];
  for (const step of fixture.input.steps) {
    const applied = applyStep(state, step);
    state = applied.nextState;
    results.push(applied.result);
  }
  const g = groupFor(state);
  return {
    state,
    steps: results,
    group: g.group,
    attentionReason: g.attentionReason,
    undoAvailable: state.activeSettlement !== null,
  };
}

/** Verifies a projection against the fixture's own step expectations (test + dev harness). */
export function matchesExpectations(
  projection: ReviewProjection,
  expectations: readonly StepExpectation[],
): { readonly ok: boolean; readonly failures: readonly string[] } {
  const failures: string[] = [];
  if (projection.steps.length !== expectations.length) {
    failures.push(
      `step count ${projection.steps.length} != expectations ${expectations.length}`,
    );
  }
  const fieldOfWant: Record<string, keyof StepExpectation> = {
    stepId: "stepId",
    outcome: "outcome",
    group: "resultingGroup",
    attentionReason: "resultingAttentionReason",
    pendingReview: "resultingPendingReview",
    pendingReviewCount: "resultingPendingReviewCount",
    reviewedCompletionId: "resultingReviewedCompletionId",
    restartsNativeWork: "restartsNativeWork",
    receiptId: "expectedReceiptId",
  };
  for (let i = 0; i < Math.min(projection.steps.length, expectations.length); i += 1) {
    const got = projection.steps[i] as unknown as Record<string, unknown>;
    const want = expectations[i];
    for (const [gotName, wantName] of Object.entries(fieldOfWant)) {
      if (got[gotName] !== (want as unknown as Record<string, unknown>)[wantName]) {
        failures.push(
          `${want.stepId}: ${gotName} got ${JSON.stringify(got[gotName])} want ${JSON.stringify((want as unknown as Record<string, unknown>)[wantName])}`,
        );
      }
    }
  }
  return { ok: failures.length === 0, failures };
}
