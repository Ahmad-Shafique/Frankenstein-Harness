/**
 * Transcript — phone conversation: user bubble (right-aligned, max 80% width), open-canvas
 * assistant content, result block (serif heading + body + artifact pill), question/approval
 * card (accent-soft wash), Since-you-last-looked divider, Jump-to-latest pill.
 *
 * Adapted from the pinned T3 mobile conversation structure (thread rows/composer family);
 * restyled with `--ch-*` tokens per references-n1.md §1/§2 and states.md §3–§5.
 * Reduced motion: divider renders statically; Jump-to-latest scrolls instantly (tokens.md §4).
 */
import { memo } from "react";
import { Pressable, ScrollView, Text, View } from "react-native";

import { sinceYouLastLooked, type TranscriptItem } from "../model/readPosition.ts";
import type { ReadPosition } from "../contract/types.ts";
import type { ChTheme } from "../tokens.ts";
import { touchTargetStyle } from "./uiProps.ts";

export interface TranscriptProps {
  readonly theme: ChTheme;
  readonly items: readonly TranscriptItem[];
  readonly readPosition: ReadPosition;
  readonly questionCard: {
    readonly label: string; // "Approval needed" | "Question" | "Needs a decision"
    readonly questionText: string; // body type, never truncated
    readonly deviceLabel: string;
    readonly onPrimary: () => void;
    readonly onSecondary: (() => void) | null;
    readonly primaryLabel: string;
    readonly secondaryLabel: string | null;
  } | null;
  readonly streaming: { readonly activityLine: string } | null;
  readonly showJumpToLatest: boolean;
  readonly onJumpToLatest: () => void;
  readonly reducedMotion: boolean;
  readonly scrollViewRef?: (view: ScrollView | null) => void;
}

const JumpToLatest = memo(function JumpToLatest(props: {
  readonly theme: ChTheme;
  readonly onPress: () => void;
}) {
  return (
    <Pressable
      accessibilityRole="button"
      // U1 §3: reachable by TalkBack as "Jump to latest, button".
      accessibilityLabel="Jump to latest"
      onPress={props.onPress}
      style={{
        minHeight: props.theme.layout.touchTarget,
        borderRadius: props.theme.radius.composer,
        backgroundColor: props.theme.color.surface,
        borderColor: props.theme.color.hairlineStrong,
        borderWidth: 1,
        paddingHorizontal: props.theme.layout.space4,
        marginHorizontal: props.theme.layout.margin,
        alignItems: "center",
        justifyContent: "center",
      }}
    >
      <Text style={{ ...theme.type.secondary, color: theme.color.text }}>Jump to latest</Text>
    </Pressable>
  );
});

export const Transcript = memo(function Transcript(props: TranscriptProps) {
  const { theme } = props;
  const divider = sinceYouLastLooked(props.readPosition, props.items);
  return (
    <View style={{ flex: 1, backgroundColor: theme.color.canvas }}>
      <ScrollView ref={props.scrollViewRef} contentContainerStyle={{ paddingBottom: theme.layout.space6 }}>
        {props.items.map((item) => (
          <View key={item.sequence}>
            {divider.beforeSequence === item.sequence ? (
              // Since you last looked: quiet hairlines + 13 sp caption (reading marker only).
              <View
                accessibilityRole="text"
                accessibilityLabel="Since you last looked"
                style={{
                  flexDirection: "row",
                  alignItems: "center",
                  marginVertical: theme.layout.space3,
                  paddingHorizontal: theme.layout.margin,
                }}
              >
                <View style={{ flex: 1, height: 1, backgroundColor: theme.color.hairline }} />
                <Text style={{ ...theme.type.caption, color: theme.color.textSecondary, paddingHorizontal: theme.layout.space2 }}>
                  Since you last looked
                </Text>
                <View style={{ flex: 1, height: 1, backgroundColor: theme.color.hairline }} />
              </View>
            ) : null}
            {item.kind === "user_turn" ? (
              <View style={{ alignItems: "flex-end", paddingHorizontal: theme.layout.margin, paddingVertical: theme.layout.space1 }}>
                <View
                  style={{
                    maxWidth: "80%",
                    backgroundColor: theme.color.bubbleUser,
                    borderRadius: theme.radius.bubble,
                    paddingHorizontal: theme.layout.space4,
                    paddingVertical: theme.layout.space2,
                  }}
                >
                  <Text style={{ ...theme.type.body, color: theme.color.text }}>{item.summary}</Text>
                </View>
              </View>
            ) : item.kind === "completion" && item.isRootCompletion ? (
              // Result block: short serif heading (display), body, artifact handled upstream.
              <View style={{ paddingHorizontal: theme.layout.margin, paddingVertical: theme.layout.space2 }}>
                <Text style={{ ...theme.type.display, fontFamily: theme.font.serif, color: theme.color.text }}>
                  {item.summary}
                </Text>
              </View>
            ) : (
              <View style={{ paddingHorizontal: theme.layout.margin, paddingVertical: theme.layout.space1 }}>
                <Text style={{ ...theme.type.body, color: theme.color.text }}>{item.summary}</Text>
              </View>
            )}
          </View>
        ))}

        {props.questionCard ? (
          // Question/approval card: accent-soft wash, clay label, body-type question.
          <View
            accessibilityRole="alert"
            style={{
              marginHorizontal: theme.layout.margin,
              marginVertical: theme.layout.space3,
              backgroundColor: theme.color.accentSoft,
              borderColor: theme.color.hairline,
              borderWidth: 1,
              borderLeftColor: theme.color.accent,
              borderLeftWidth: 3,
              borderRadius: theme.radius.control,
              padding: theme.layout.space4,
            }}
          >
            <Text style={{ ...theme.type.caption, fontWeight: "600", color: theme.color.accent }}>
              {props.questionCard.label}
            </Text>
            <Text style={{ ...theme.type.body, color: theme.color.text, marginTop: theme.layout.space2 }}>
              {props.questionCard.questionText}
            </Text>
            <Text style={{ ...theme.type.caption, color: theme.color.textSecondary, marginTop: theme.layout.space1 }}>
              · {props.questionCard.deviceLabel}
            </Text>
          </View>
        ) : null}

        {props.streaming ? (
          <View style={{ paddingHorizontal: theme.layout.margin, paddingVertical: theme.layout.space2 }}>
            <Text style={{ ...theme.type.secondary, color: theme.color.textSecondary }}>
              {props.streaming.activityLine}
            </Text>
          </View>
        ) : null}
      </ScrollView>

      {props.showJumpToLatest ? (
        <View style={{ position: "absolute", left: 0, right: 0, bottom: theme.layout.space3 }}>
          <JumpToLatest theme={theme} onPress={props.onJumpToLatest} />
        </View>
      ) : null}
    </View>
  );
});

/** Artifact pill: outlined, ≥48 dp (references-n1.md §1 "Artifact pill ≥48dp"). */
export const ArtifactPill = memo(function ArtifactPill(props: {
  readonly theme: ChTheme;
  readonly filename: string;
  readonly onOpen: () => void;
}) {
  const { theme } = props;
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={`Open ${props.filename}`}
      onPress={props.onOpen}
      style={{
        ...touchTargetStyle(theme, {
          flexDirection: "row",
          alignSelf: "flex-start",
          gap: theme.layout.space2,
          borderRadius: theme.radius.control,
          borderWidth: 1,
          borderColor: theme.color.hairlineStrong,
          backgroundColor: theme.color.surface,
          paddingHorizontal: theme.layout.space4,
          marginHorizontal: theme.layout.margin,
          marginVertical: theme.layout.space2,
        }),
      }}
    >
      <Text style={{ ...theme.type.secondary, color: theme.color.text }}>▣</Text>
      <Text style={{ ...theme.type.secondary, color: theme.color.text }}>{props.filename}</Text>
    </Pressable>
  );
});
