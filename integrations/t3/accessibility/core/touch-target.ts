/**
 * U1 touch-target math — hit-slop to reach the minimum target (pure core).
 *
 * Implements references-u1.md section 6 / M4-16: every interactive control
 * measures at least 44 CSS px (web) / 48 dp (Android). A visible icon may
 * stay 16-20 px inside that target; the missing size becomes per-side
 * hit slop on Android or extra min-width/height on web.
 *
 * Pure module: no imports.
 */

import { TOUCH_MIN_ANDROID_DP, TOUCH_MIN_WEB_PX } from "./large-type.ts";

export interface HitSlop {
  /** Extra px per side (>= 0, halves rounded toward zero). */
  top: number;
  right: number;
  bottom: number;
  left: number;
}

export interface HitSlopResult {
  /** Per-side hit slop to apply on the touchable. */
  hitSlop: HitSlop;
  /** Suggested style minimums (web min-width/min-height or RN style). */
  minWidth: number;
  minHeight: number;
  /** True when the measured control already met the minimum (no slop). */
  alreadyCompliant: boolean;
}

/**
 * Compute hit slop from a MEASURED size (from onLayout or getBoundingClientRect).
 * Missing size in a dimension yields 0 slop in that dimension (measurement
 * pending) — the adapter should re-apply on remeasure.
 */
export function hitSlopToMin(
  measured: { width?: number | null; height?: number | null },
  minPx: number = TOUCH_MIN_ANDROID_DP,
): HitSlopResult {
  const solve = (size: number | null | undefined, min: number): number => {
    if (typeof size !== "number" || !Number.isFinite(size) || size <= 0) return 0;
    const missing = Math.max(0, min - size);
    return Math.floor((missing / 2) * 100) / 100;
  };
  const width = typeof measured.width === "number" ? measured.width : null;
  const height = typeof measured.height === "number" ? measured.height : null;
  const slopX = solve(width, minPx);
  const slopY = solve(height, minPx);
  const compliant =
    (width === null || width >= minPx) && (height === null || height >= minPx);
  return {
    hitSlop: { top: slopY, right: slopX, bottom: slopY, left: slopX },
    minWidth: Math.max(width ?? 0, minPx),
    minHeight: Math.max(height ?? 0, minPx),
    alreadyCompliant: compliant,
  };
}

/** Web convenience: the minimum for a touch-web target. */
export function touchMinWeb(): number {
  return TOUCH_MIN_WEB_PX;
}

/** Android convenience: the minimum for a native target (M4-16). */
export function touchMinAndroid(): number {
  return TOUCH_MIN_ANDROID_DP;
}
