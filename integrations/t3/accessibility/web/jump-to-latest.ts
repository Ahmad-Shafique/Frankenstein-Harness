/**
 * U1 web Jump-to-latest controller — DOM adapter over core/jump-anchoring.ts.
 *
 * Responsibilities (references-u1.md section 3):
 *  - measure the reader's distance from the live tail and decide when the
 *    "Jump to latest" affordance shows (onOfferChange),
 *  - keep the reader's paragraph in place when content is inserted above the
 *    anchor (keepReaderAnchored), without fighting tail-stick mode,
 *  - scroll to the tail on jump — INSTANTLY under reduced motion — and move
 *    focus to the last message (so screen readers continue from there),
 *  - suppress repeated offers within a burst and after reconnects.
 *
 * C1 owns the DOM measurement call sites (see integration-patches.md):
 *   onStreamTick()  — after appending stream chunks,
 *   onContentInserted({ pxAboveAnchor }) — after a completion/result lands,
 *   onScroll()      — on scroller scroll events,
 *   notifyReconnect() — after a transport reconnect,
 *   jump()          — from the Jump affordance.
 */

import {
  distanceFromTail,
  keepReaderAnchored,
  offerJump,
  consumeJump,
  markAtTail,
  notifyReconnect,
  initialJumpOfferState,
  type JumpOfferState,
  JUMP_OFFER_THRESHOLD_PX,
} from "../core/jump-anchoring.ts";
import type { WebReducedMotionSwitch } from "./reduced-motion.ts";

export interface JumpControllerOptions {
  /** The scrolling transcript container. */
  scroller: HTMLElement;
  /** Selector for the last message element (focus target on jump).
   * Default `[data-ch-message]:last-of-type` within the scroller. */
  lastMessageSelector?: string;
  /** Focus fallback when no message element matches. Default the scroller. */
  thresholdPx?: number;
  onOfferChange?: (visible: boolean) => void;
  /** Reduced-motion switch (web/reduced-motion.ts). Instant jump when reduced. */
  motion?: Pick<WebReducedMotionSwitch, "isReduced">;
  /** Called after an actual jump so the host can persist R1 read position. */
  onJump?: () => void;
  now?: () => number;
}

export interface WebJumpController {
  /** Call after appending stream chunks (append-only content at the tail). */
  onStreamTick(): void;
  /** Call when new content landed; `pxAboveAnchor` is the measured height of
   * content inserted ABOVE the reader's anchor element (0 when below it). */
  onContentInserted(input: { pxAboveAnchor: number }): void;
  /** Call on scroller scroll events. */
  onScroll(): void;
  /** Call after a transport reconnect. */
  notifyReconnect(): void;
  /** Activate the affordance: scroll to tail + focus the last message. */
  jump(): void;
  /** Current state (inspection/tests). */
  state(): JumpOfferState;
  destroy(): void;
}

export function createJumpController(
  options: JumpControllerOptions,
): WebJumpController {
  const now = options.now ?? (() => performance.now());
  let state = initialJumpOfferState(now());
  let lastOffered = false;
  let destroyed = false;

  const scroller = options.scroller;
  const lastMessageSelector =
    options.lastMessageSelector ?? "[data-ch-message]:last-of-type";

  const emit = (visible: boolean) => {
    if (visible !== lastOffered) {
      lastOffered = visible;
      options.onOfferChange?.(visible);
    }
  };

  const evaluate = () => {
    if (destroyed) return;
    const rect = scroller.getBoundingClientRect();
    // contentHeight via scrollHeight is the standard measure.
    const d = distanceFromTail({
      scrollTop: scroller.scrollTop,
      viewportHeight: rect.height,
      contentHeight: scroller.scrollHeight,
    });
    // Streaming tail or a pending result count as unseen output; the host
    // passes that signal through options.onStreamTick/onContentInserted flags
    // by keeping the transcript's tail marked [data-ch-live-tail] when hot.
    const tail = scroller.querySelector("[data-ch-live-tail]");
    const unseen = tail !== null || d > 0;
    const result = offerJump(state, {
      now: now(),
      distanceFromTailPx: d,
      unseenOutput: unseen && tail !== null,
      thresholdPx: options.thresholdPx ?? JUMP_OFFER_THRESHOLD_PX,
    });
    state = result.state;
    emit(result.offered);
  };

  return {
    onStreamTick() {
      const rect = scroller.getBoundingClientRect();
      const d = distanceFromTail({
        scrollTop: scroller.scrollTop,
        viewportHeight: rect.height,
        contentHeight: scroller.scrollHeight,
      });
      const atTail = d <= 1;
      if (!atTail) {
        evaluate();
      }
      // At tail: append-only growth sticks (no adjustment needed).
    },
    onContentInserted({ pxAboveAnchor }) {
      const rect = scroller.getBoundingClientRect();
      const d = distanceFromTail({
        scrollTop: scroller.scrollTop,
        viewportHeight: rect.height,
        contentHeight: scroller.scrollHeight,
      });
      const pinnedToTail = d <= 1;
      if (!pinnedToTail) {
        const adjusted = keepReaderAnchored({
          viewportTop: scroller.scrollTop,
          insertedAbovePx: pxAboveAnchor,
          pinnedToTail: false,
        });
        if (adjusted.adjusted) {
          scroller.scrollTop = adjusted.newViewportTop;
        }
      }
      evaluate();
    },
    onScroll() {
      const rect = scroller.getBoundingClientRect();
      const d = distanceFromTail({
        scrollTop: scroller.scrollTop,
        viewportHeight: rect.height,
        contentHeight: scroller.scrollHeight,
      });
      if (d <= 1) {
        state = markAtTail(state, now());
        emit(false);
        return;
      }
      evaluate();
    },
    notifyReconnect() {
      state = notifyReconnect(state, now());
    },
    jump() {
      state = consumeJump(state, now());
      emit(false);
      const reduced = options.motion?.isReduced() ?? false;
      scroller.scrollTo({
        top: scroller.scrollHeight,
        behavior: reduced ? "instant" : "smooth",
      });
      const last =
        scroller.querySelector<HTMLElement>(lastMessageSelector) ?? scroller;
      last.focus({ preventScroll: true });
      options.onJump?.();
    },
    state() {
      return state;
    },
    destroy() {
      destroyed = true;
      emit(false);
    },
  };
}
