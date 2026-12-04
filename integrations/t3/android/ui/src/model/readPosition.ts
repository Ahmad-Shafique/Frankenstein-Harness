/**
 * Read position + since-you-last-looked divider (pure).
 *
 * Binding rules (K0 M4/1 area 3 + references-n1.md §2 + references-u1.md §3):
 * - Read position is per (accountId, threadKey); it is independent of the transport cursor
 *   and is NEVER advanced by transport replay (cursor.active expectation
 *   `expectedUnchangedReadPosition`).
 * - The divider renders before the first unseen completion (first event sequence >
 *   lastReadEventSequence). It is a reading marker only — reading past it preserves pending
 *   review (review.active step-read-transcript keeps resultingPendingReview true).
 * - Notification deep links open at the first unseen item, never past skipped content
 *   (notifications expectation `preservesUnreadAnchor`).
 * - Reading position is preserved across background/relaunch (draftRecovery.test.ts).
 */

import type { ReadPosition, ThreadKey } from "../contract/types.ts";

export interface TranscriptItem {
  readonly sequence: number;
  readonly kind: "user_turn" | "event" | "completion" | "decision";
  readonly summary: string;
  readonly completionId: string | null;
  readonly isRootCompletion: boolean;
}

export interface DividerPosition {
  /** Insert the divider immediately before this sequence, or null when everything is read. */
  readonly beforeSequence: number | null;
  /** The unseen anchor from the read-position record (null when caught up). */
  readonly unseenAnchorSequence: number | null;
}

export function sinceYouLastLooked(
  readPosition: Pick<ReadPosition, "lastReadEventSequence" | "unseenAnchorSequence">,
  items: readonly TranscriptItem[],
): DividerPosition {
  const firstUnseen = items.find((item) => item.sequence > readPosition.lastReadEventSequence);
  return {
    beforeSequence: firstUnseen ? firstUnseen.sequence : null,
    unseenAnchorSequence: readPosition.unseenAnchorSequence,
  };
}

/**
 * Deep-link open position (U1 §4): focus/scroll lands at the first unseen item — never past
 * skipped content. Returns the sequence to anchor on, or the tail when fully read.
 */
export function deepLinkOpenSequence(
  readPosition: Pick<ReadPosition, "lastReadEventSequence" | "unseenAnchorSequence">,
  items: readonly TranscriptItem[],
): number {
  if (readPosition.unseenAnchorSequence !== null) {
    return readPosition.unseenAnchorSequence;
  }
  const divider = sinceYouLastLooked(readPosition, items);
  return divider.beforeSequence ?? readPosition.lastReadEventSequence;
}

/**
 * Transport replay applies fresh events but must not move the read position. Returns the
 * read position to persist after a replay: unchanged from the input record.
 */
export function readPositionAfterReplay(
  readPosition: ReadPosition,
  _freshEvents: readonly { readonly sequence: number }[],
): ReadPosition {
  // Contract: cursor.active expectation expectedUnchangedReadPosition.
  return readPosition;
}

/** Visible reading progress: advance only on genuine user reading. */
export function advanceReadPosition(
  readPosition: ReadPosition,
  newLastReadSequence: number,
  now: string,
): ReadPosition {
  if (newLastReadSequence <= readPosition.lastReadEventSequence) {
    return readPosition;
  }
  // The unseen anchor clears only once the reader has reached the anchor itself —
  // advancing past other content must not silently clear skipped material.
  const anchor = readPosition.unseenAnchorSequence;
  const clearedAnchor = anchor !== null && newLastReadSequence >= anchor ? null : anchor;
  return {
    ...readPosition,
    lastReadEventSequence: newLastReadSequence,
    unseenAnchorSequence: clearedAnchor,
    updatedAt: now,
  };
}

export function readPositionKey(threadKey: ThreadKey): string {
  return `${threadKey.environmentId}/${threadKey.localThreadId}`;
}
