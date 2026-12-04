/**
 * Shared RN view helpers: touch targets (48 dp), focus ring, hit slop.
 * tokens.md §3/§5; references-u1.md §5/§6.
 */
import type { AccessibilityRole, StyleProp, ViewStyle } from "react-native";

import type { ChTheme } from "../tokens.ts";

/** 48 dp minimum target: visible content may be smaller; the touch area never is. */
export function touchTargetStyle(theme: ChTheme, extra?: StyleProp<ViewStyle>): ViewStyle {
  return {
    minHeight: theme.layout.touchTarget,
    minWidth: theme.layout.touchTarget,
    justifyContent: "center",
    ...(extra as ViewStyle | undefined),
  };
}

/**
 * Focus ring: 2 px --ch-focus border with 2 px offset gap (implemented as an outer border +
 * padding so the canvas shows through the gap — never an inner glow only).
 */
export function focusRingStyle(theme: ChTheme): ViewStyle {
  return {
    borderWidth: 2,
    borderColor: theme.color.focus,
    padding: 2,
  };
}

/** Pressable hitSlop enlarging small visible controls to ≥48 dp around. */
export const hitSlop48 = (theme: ChTheme) => ({
  top: Math.max(0, (theme.layout.touchTarget - 20) / 2),
  bottom: Math.max(0, (theme.layout.touchTarget - 20) / 2),
  left: Math.max(0, (theme.layout.touchTarget - 20) / 2),
  right: Math.max(0, (theme.layout.touchTarget - 20) / 2),
});

export const accessibilityRoles = {
  button: "button" as AccessibilityRole,
  header: "header" as AccessibilityRole,
  search: "search" as AccessibilityRole,
  menubar: "menubar" as AccessibilityRole,
};
