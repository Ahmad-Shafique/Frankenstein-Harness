/**
 * ReviewStack — the thumb-zone review stack (references-n1.md §1): route line
 * ("«Harness» · «Device»") above the primary button; "Mark reviewed & settle" clay filled;
 * "Request changes" outlined; full width − 32 dp, 52–56 dp tall, 12 dp gaps; all ≥48 dp.
 *
 * Stop is NOT here (M4-16: lives with active-run controls). After settle the Undo chip
 * replaces the primary slot transiently and takes focus (references-u1.md §4; V0 open
 * question 3 — placement confirmed with the review.completion fixture lifecycle).
 */
import { memo } from "react";
import { Pressable, Text, View } from "react-native";

import type { ChTheme } from "../tokens.ts";
import { touchTargetStyle } from "./uiProps.ts";

export interface ReviewStackProps {
  readonly theme: ChTheme;
  readonly routeLine: string; // "Codex · Studio PC"
  readonly pendingReview: boolean;
  readonly undoAvailable: boolean;
  readonly undoWindowMs?: number; // transient window; persistent Settled-level undo is R1's
  readonly onSettle: () => void;
  readonly onRequestChanges: () => void;
  readonly onUndo: () => void;
}

export const ReviewStack = memo(function ReviewStack(props: ReviewStackProps) {
  const { theme } = props;
  const buttonStyle = {
    minHeight: theme.layout.reviewButtonHeight,
    borderRadius: theme.radius.control,
    alignItems: "center",
    justifyContent: "center",
    marginHorizontal: theme.layout.margin,
  } as const;

  if (!props.pendingReview) {
    return null;
  }

  return (
    <View style={{ paddingVertical: theme.layout.space2 }}>
      <Text
        style={{
          ...theme.type.caption,
          color: theme.color.textSecondary,
          marginHorizontal: theme.layout.margin,
          marginBottom: theme.layout.space2,
        }}
      >
        {props.routeLine}
      </Text>

      {props.undoAvailable ? (
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Undo settle"
          onPress={props.onUndo}
          style={{
            ...touchTargetStyle(theme, {
              ...buttonStyle,
              backgroundColor: theme.color.accentSoft,
              marginBottom: theme.layout.space3,
            }),
          }}
        >
          <Text style={{ ...theme.type.rowTitle, fontWeight: "600", color: theme.color.accent }}>
            Undo settle
          </Text>
        </Pressable>
      ) : (
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Mark reviewed and settle"
          onPress={props.onSettle}
          style={{
            ...touchTargetStyle(theme, {
              ...buttonStyle,
              backgroundColor: theme.color.accent,
              marginBottom: theme.layout.space3,
            }),
          }}
        >
          <Text style={{ ...theme.type.rowTitle, fontWeight: "600", color: theme.color.textOnAccent }}>
            Mark reviewed &amp; settle
          </Text>
        </Pressable>
      )}

      <Pressable
        accessibilityRole="button"
        accessibilityLabel="Request changes"
        onPress={props.onRequestChanges}
        style={touchTargetStyle(theme, {
          ...buttonStyle,
          borderWidth: 1,
          borderColor: theme.color.hairlineStrong,
          backgroundColor: theme.color.surface,
        })}
      >
        <Text style={{ ...theme.type.rowTitle, fontWeight: "600", color: theme.color.text }}>
          Request changes
        </Text>
      </Pressable>
    </View>
  );
});
