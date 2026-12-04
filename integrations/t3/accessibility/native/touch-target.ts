/**
 * U1 native touch-target helper — 48 dp wrapper props (M4-16).
 *
 * Wraps any Touchable/Pressable: pass the measured size (onLayout), get the
 * hitSlop + accessibility props to spread. The visible icon stays 16-20 px
 * inside the target (references-u1.md section 6).
 *
 * N1 call sites: composer send, review buttons, model sheet rows, Stop
 * (integration-patches.md).
 */

import { hitSlopToMin, type HitSlop } from "../core/touch-target.ts";
import { accessibleNames } from "../core/strings.ts";

/** Structural surface of RN's PressableProps we emit (kept literal to avoid
 * importing react-native at runtime; N1 spreads these onto Pressable). */
export interface TouchTargetProps {
  hitSlop: HitSlop;
  accessible: true;
  /** Optional explicit accessible name for icon-only controls. */
  accessibilityLabel?: string;
  style?: { minWidth?: number; minHeight?: number };
}

export interface TouchTargetOptions {
  /** Accessible name for icon-only controls (send/stop/copy/...). */
  label?: keyof typeof accessibleNames | string;
  /** Minimum in dp; default 48 (M4-16). */
  minDp?: number;
}

export function touchTargetProps(
  measured: { width?: number | null; height?: number | null },
  options: TouchTargetOptions = {},
): TouchTargetProps {
  const minDp = options.minDp ?? 48;
  const result = hitSlopToMin(measured, minDp);
  const props: TouchTargetProps = {
    hitSlop: result.hitSlop,
    accessible: true,
    style: { minWidth: result.minWidth, minHeight: result.minHeight },
  };
  if (options.label !== undefined) {
    const named =
      (accessibleNames as Record<string, unknown>)[options.label as string] ??
      options.label;
    props.accessibilityLabel =
      typeof named === "function" ? options.label : (named as string);
  }
  return props;
}

/** Convenience for the Stop control: distinct name, never near review verbs. */
export function stopButtonProps(measured: {
  width?: number | null;
  height?: number | null;
}): TouchTargetProps {
  return touchTargetProps(measured, { label: "stop", minDp: 48 });
}
