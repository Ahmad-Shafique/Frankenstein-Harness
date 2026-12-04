/**
 * U1 native announcer — React Native adapter with the SAME dedupe policy.
 *
 * Replaces/extends T3's upstream `useThreadStatusAnnouncements` hook at the
 * N1 call site (integration-patches.md): strings come from core/strings.ts,
 * dedupe/queueing from core/announcer-policy.ts, delivery via
 * `AccessibilityInfo.announceForAccessibility` (one polite announcement per
 * actionable transition; references-u1.md section 2).
 *
 * IME rule (references-u1.md section 2 suppression): a completion for a
 * NON-selected thread does not interrupt composition — if `isImeComposing()`
 * returns true, the announcement is held and released by
 * `notifyCompositionEnded()`.
 *
 * RN modules are injected (not imported at runtime) so this module stays
 * testable in plain node and the RN dependency stays at N1's edge.
 */

import {
  initialAnnouncerState,
  offer,
  completeAnnounce,
  takeHead,
  type AnnouncerPolicyOptions,
  type AnnouncerState,
} from "../core/announcer-policy.ts";
import type { AnnouncementEvent, RenderOptions } from "../core/strings.ts";

/** Minimal structural surface of RN's AccessibilityInfo that we use. */
export interface NativeAccessibilityInfo {
  announceForAccessibility(announcement: string): void;
}

export interface NativeAnnouncerOptions extends AnnouncerPolicyOptions {
  /** RN's AccessibilityInfo (pass `AccessibilityInfo` from "react-native"). */
  accessibilityInfo: NativeAccessibilityInfo;
  /** Injectable clock/timer for tests. */
  now?: () => number;
  schedule?: (fn: () => void, waitMs: number) => () => void;
  /** True while the user is composing in the composer (IME open). */
  isImeComposing?: () => boolean;
}

export interface NativeAnnouncer {
  announce(event: AnnouncementEvent, render?: RenderOptions): void;
  /** Release announcements held during IME composition. */
  notifyCompositionEnded(): void;
  state(): AnnouncerState;
  dispose(): void;
}

export function createNativeAnnouncer(
  options: NativeAnnouncerOptions,
): NativeAnnouncer {
  const now = options.now ?? (() => Date.now());
  const schedule =
    options.schedule ??
    ((fn: () => void, waitMs: number) => {
      const t = setTimeout(fn, Math.max(0, waitMs));
      return () => clearTimeout(t);
    });
  const speaking = (text: string) =>
    options.accessibilityInfo.announceForAccessibility(text);

  let state = initialAnnouncerState();
  let cancelTimer: (() => void) | null = null;
  let heldByIme: { text: string; key: string } | null = null;

  const pump = () => {
    if (heldByIme !== null) return; // wait for composition to end
    if (cancelTimer) cancelTimer();
    const head = takeHead(state, now(), options);
    state = head.state;
    if (head.text !== null) {
      if (options.isImeComposing?.() === true) {
        // Composition started while this entry was queued: hold, don't drop.
        heldByIme = { text: head.text, key: head.key ?? "" };
        return;
      }
      speaking(head.text);
      pump();
      return;
    }
    if (head.waitMs !== null) {
      cancelTimer = schedule(pump, head.waitMs);
    } else {
      cancelTimer = null;
    }
  };

  const deliverOrHold = (text: string, key: string) => {
    if (options.isImeComposing?.() === true) {
      heldByIme = { text, key };
      return;
    }
    speaking(text);
    state = completeAnnounce(state, key, now());
    pump();
  };

  return {
    announce(event, render = {}) {
      const result = offer(state, event, now(), options, render);
      state = result.state;
      if (result.action.type === "speak") {
        deliverOrHold(result.action.text, result.action.key);
      } else if (result.action.type === "queued") {
        pump();
      }
    },
    notifyCompositionEnded() {
      if (heldByIme === null) return;
      const { text, key } = heldByIme;
      heldByIme = null;
      speaking(text);
      state = completeAnnounce(state, key, now());
      pump();
    },
    state() {
      return state;
    },
    dispose() {
      if (cancelTimer) cancelTimer();
      cancelTimer = null;
      heldByIme = null;
    },
  };
}
