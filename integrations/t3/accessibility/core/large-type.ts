/**
 * U1 large type — 200% stacking helper (pure core).
 *
 * Implements references-u1.md section 6 / M4-18:
 *  - at 200% text (font scale 2.0) action buttons STACK vertically and the
 *    title, host and question wrap;
 *  - below 200% the action row stays on one line while it still fits;
 *    it stacks as soon as the measured row would overflow the container.
 *
 * The core takes a font scale and a measured "natural" row width (measured
 * at 100% scale) and decides. The web/native adapters measure and observe.
 *
 * Pure module: no imports.
 */

/** Base body size from tokens.md (--ch-text-body 16 px / 16 sp). */
export const BASE_BODY_PX = 16;

/** Effective font scale from a root font size (web zoom / OS text scaling). */
export function effectiveFontScale(
  rootFontPx: number,
  basePx: number = BASE_BODY_PX,
): number {
  if (!Number.isFinite(rootFontPx) || rootFontPx <= 0 || basePx <= 0) return 1;
  return rootFontPx / basePx;
}

/** M4-18 threshold: at 200% (2.0) the action buttons stack. */
export const STACK_AT_SCALE = 2.0;

export interface StackDecisionInput {
  fontScale: number;
  /** Measured single-line width of the action row at 100% scale, px/dp. */
  rowWidthPx: number;
  /** Available horizontal space for the action row, px/dp. */
  containerWidthPx: number;
  /** Extra breathing room subtracted before declaring overflow. Default 0. */
  horizontalPaddingPx?: number;
}

export interface StackDecision {
  stacked: boolean;
  reason: "scale_200" | "overflow" | "fits";
  /** Required width at the current scale (informative). */
  requiredWidthPx: number;
}

export function shouldStackActions(input: StackDecisionInput): StackDecision {
  const padding = input.horizontalPaddingPx ?? 0;
  const scale = Number.isFinite(input.fontScale) && input.fontScale > 0 ? input.fontScale : 1;
  const required = input.rowWidthPx * scale;
  const available = Math.max(0, input.containerWidthPx - padding);
  if (scale >= STACK_AT_SCALE) {
    return { stacked: true, reason: "scale_200", requiredWidthPx: required };
  }
  if (required > available) {
    return { stacked: true, reason: "overflow", requiredWidthPx: required };
  }
  return { stacked: false, reason: "fits", requiredWidthPx: required };
}

/**
 * Minimum target size for touch: web 44 CSS px, Android 48 dp
 * (references-u1.md section 6). Icons may stay 16-20 px inside the target.
 */
export const TOUCH_MIN_WEB_PX = 44;
export const TOUCH_MIN_ANDROID_DP = 48;
