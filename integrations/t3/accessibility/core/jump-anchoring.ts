/**
 * U1 Jump-to-latest anchoring — pure math + offer state machine.
 *
 * Implements references-u1.md section 3 (calm streaming):
 *  - a result arriving while reading keeps the reader's paragraph in place:
 *    content inserted ABOVE the anchor scrolls the viewport by the same
 *    amount; content inserted BELOW the anchor moves nothing;
 *  - "Jump to latest" is offered when the reader is more than
 *    `offerThresholdPx` (240) above the live tail and there is unseen output,
 *  - repeated offers are suppressed within one burst; a burst ends when the
 *    user jumps, returns to the tail, or falls silent for `burstQuietMs`,
 *  - a reconnect does not re-offer inside the reconnect quiet window (the
 *    Since-you-last-looked divider covers new content per states.md section 6).
 *
 * Pure module: no imports, no DOM, no timers of its own.
 */

/** Threshold from references-u1.md section 3: offer above 240 px. */
export const JUMP_OFFER_THRESHOLD_PX = 240;
/** A burst of activity quieter than this ends the current burst. */
export const BURST_QUIET_MS = 4000;
/** After a reconnect, no re-offer inside this window. */
export const RECONNECT_QUIET_MS = 1500;

/** Distance from the scroller's bottom edge (the live tail) in px. */
export function distanceFromTail(input: {
  scrollTop: number;
  viewportHeight: number;
  contentHeight: number;
}): number {
  return Math.max(
    0,
    input.contentHeight - (input.scrollTop + input.viewportHeight),
  );
}

/**
 * The reader-anchor adjustment (references-u1.md section 3 first bullet).
 * `viewportTop` is the scroller scrollTop, `anchorOffset` is the anchor
 * element's offset from the content top. When `insertedAbovePx` of new
 * content lands above the anchor, scroll down by the same amount so the
 * paragraph the reader is on stays visually still.
 */
export function keepReaderAnchored(input: {
  viewportTop: number;
  insertedAbovePx: number;
  /** True when the reader is pinned to the tail (auto-stick mode). */
  pinnedToTail: boolean;
}): { newViewportTop: number; adjusted: boolean } {
  if (input.pinnedToTail || input.insertedAbovePx <= 0) {
    return { newViewportTop: input.viewportTop, adjusted: false };
  }
  return {
    newViewportTop: input.viewportTop + input.insertedAbovePx,
    adjusted: true,
  };
}

export interface JumpOfferState {
  /** Offer currently visible? */
  offered: boolean;
  /** Ms (virtual clock) of the last activity attributed to the open burst. */
  burstLastActivityAt: number;
  /** True while a burst is open (offers allowed). */
  burstOpen: boolean;
  /** Reconnect quiet until this time: no offers. */
  reconnectQuietUntil: number;
}

export function initialJumpOfferState(now: number = 0): JumpOfferState {
  return {
    offered: false,
    burstLastActivityAt: now,
    burstOpen: false,
    reconnectQuietUntil: 0,
  };
}

function isBurstOpen(state: JumpOfferState, now: number): boolean {
  if (!state.burstOpen) return false;
  return now - state.burstLastActivityAt < BURST_QUIET_MS;
}

export interface OfferJumpInput {
  now: number;
  distanceFromTailPx: number;
  /** Unseen output exists (streaming or a result the reader has not read). */
  unseenOutput: boolean;
  thresholdPx?: number;
}

export interface OfferJumpResult {
  state: JumpOfferState;
  /** True only on the transition into "offered". */
  offerBecameVisible: boolean;
  offered: boolean;
  suppressedReason: "reconnect_quiet" | "burst_open" | "below_threshold" | "no_unseen" | null;
}

/** Decide whether the Jump affordance should be visible. */
export function offerJump(
  state: JumpOfferState,
  input: OfferJumpInput,
): OfferJumpResult {
  const threshold = input.thresholdPx ?? JUMP_OFFER_THRESHOLD_PX;
  const burstOpen = isBurstOpen(state, input.now);

  if (input.distanceFromTailPx <= threshold) {
    // Reader is (near) the tail: no offer, and the burst is over.
    return {
      state: { ...state, offered: false, burstOpen: false, burstLastActivityAt: input.now },
      offerBecameVisible: false,
      offered: false,
      suppressedReason: "below_threshold",
    };
  }
  if (!input.unseenOutput) {
    return {
      state: { ...state, offered: false },
      offerBecameVisible: false,
      offered: false,
      suppressedReason: "no_unseen",
    };
  }
  if (input.now < state.reconnectQuietUntil) {
    return {
      state,
      offerBecameVisible: false,
      offered: state.offered,
      suppressedReason: "reconnect_quiet",
    };
  }
  if (burstOpen && state.offered) {
    // Same burst: keep the current offer, never re-announce it.
    return {
      state: { ...state, burstLastActivityAt: input.now, burstOpen: true },
      offerBecameVisible: false,
      offered: true,
      suppressedReason: "burst_open",
    };
  }

  return {
    state: {
      ...state,
      offered: true,
      burstOpen: true,
      burstLastActivityAt: input.now,
    },
    offerBecameVisible: true,
    offered: true,
    suppressedReason: null,
  };
}

/** User tapped Jump: end the offer and the burst. */
export function consumeJump(state: JumpOfferState, now: number): JumpOfferState {
  return { ...state, offered: false, burstOpen: false, burstLastActivityAt: now };
}

/** Reader scrolled back to the tail on their own: end offer + burst. */
export function markAtTail(state: JumpOfferState, now: number): JumpOfferState {
  return { ...state, offered: false, burstOpen: false, burstLastActivityAt: now };
}

/** A reconnect happened: suppress re-offers for RECONNECT_QUIET_MS. */
export function notifyReconnect(
  state: JumpOfferState,
  now: number,
  quietMs: number = RECONNECT_QUIET_MS,
): JumpOfferState {
  return { ...state, reconnectQuietUntil: now + quietMs };
}
