/**
 * Motion resolver — tokens.md §4 (normative reduced-motion behavior) mapped to RN.
 *
 * Under Android "Remove animations", every duration resolves to 0 ms except opacity,
 * which may keep --ch-motion-fast (120 ms). Lists never move or pulse rows; sheets
 * appear/disappear with a plain cut; Jump to latest scrolls instantly.
 *
 * RN wiring: `AccessibilityInfo.isReduceMotionEnabled` listener feeds `reducedMotion`;
 * see `components/PhoneReviewScreen.tsx` for the call site (U1 §8 probe list).
 */

export interface MotionSpec {
  readonly fast: number; // --ch-motion-fast 120 ms
  readonly base: number; // --ch-motion-base 200 ms
  readonly sheet: number; // --ch-motion-sheet 280 ms
  /** tokens.md §4: standard curve ≈ Easing.out(Easing.cubic). */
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

/** Working dot pulses only when motion is allowed; static under reduced motion. */
export const workingDotPulse = (reducedMotionEnabled: boolean): boolean => !reducedMotionEnabled;
