/**
 * Motion — N1 call site for U1's reduced-motion source (N1.4).
 *
 * The OS/preference SOURCE OF TRUTH is U1 `native/reduced-motion.ts`
 * (`createNativeReducedMotion`: AccessibilityInfo.isReduceMotionEnabled +
 * reduceMotionChanged, explicit in-app setting precedence). The screen creates one via
 * `createUiReducedMotion` on mount (`load()`), and resolves durations with
 * `resolveMotion` — tokens.md §4: under reduced motion every duration is 0 ms except
 * opacity, which may keep --ch-motion-fast (120 ms); lists never move or pulse rows;
 * sheets are a plain cut; Jump to latest scrolls instantly.
 */
import {
  createNativeReducedMotion,
  type NativeMotionAccessibilityInfo,
  type NativeReducedMotion,
} from "../../../../accessibility/native/reduced-motion.ts";

export interface MotionSpec {
  readonly fast: number; // --ch-motion-fast 120 ms
  readonly base: number; // --ch-motion-base 200 ms
  readonly sheet: number; // --ch-motion-sheet 280 ms
  readonly instantScroll: boolean;
}

const standardMotion: MotionSpec = {
  fast: 120,
  base: 200,
  sheet: 280,
  instantScroll: false,
};

const reducedMotion: MotionSpec = {
  fast: 120, // opacity fades ≤120 ms are the only permitted animation
  base: 0,
  sheet: 0,
  instantScroll: true,
};

export function resolveMotion(reducedMotionEnabled: boolean): MotionSpec {
  return reducedMotionEnabled ? reducedMotion : standardMotion;
}

/** Working dot pulses only when motion is allowed; static under reduced motion (U1 §8). */
export const workingDotPulse = (reducedMotionEnabled: boolean): boolean =>
  !reducedMotionEnabled;

/**
 * N1.4 typed call site: `createUiReducedMotion({ accessibilityInfo })` on app/screen
 * mount, then `subscribe` feeds `setReduced` state; `isReduced()` gates list animations,
 * sheet slide and auto-scroll.
 */
export function createUiReducedMotion(options: {
  readonly accessibilityInfo: NativeMotionAccessibilityInfo;
}): NativeReducedMotion {
  return createNativeReducedMotion({ accessibilityInfo: options.accessibilityInfo });
}
