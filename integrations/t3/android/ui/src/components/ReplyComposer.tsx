/**
 * ReplyComposer — pill reply field in the thumb zone (references-n1.md §1): ≥48 dp pill,
 * send inside the right end, model chip reachable while the keyboard is open, attachment
 * plus ("Add attachment"), recipient/route line pre-targeted when answering a question.
 *
 * Draft persistence: the composer is a *view* over the draft store
 * (`model/draftStore.ts`). Keyboard dismiss (onBlur / Android back), app background and
 * overlay open/close never clear the draft — the reducer owns that guarantee and
 * tests/draftRecovery.test.ts demonstrates it. Sending clears the draft ONLY on
 * send_accepted.
 *
 * Adapted from the pinned T3 mobile composer structure
 * (`apps/mobile/src/features/threads/ThreadComposer.tsx`): pill input + trailing send +
 * leading attachments/model chip, restyled with `--ch-*` tokens.
 */
import { memo, useEffect, useState } from "react";
import { Keyboard, Pressable, Text, TextInput, View } from "react-native";

import { touchTargetProps } from "../../../../accessibility/native/touch-target.ts";
import type { ChTheme } from "../tokens.ts";
import { hitSlop48, touchTargetStyle } from "./uiProps.ts";

export interface ReplyComposerProps {
  readonly theme: ChTheme;
  /** Draft text from the draft store for the open thread (survives dismissal/background). */
  readonly draftText: string;
  readonly selectedModelId: string | null;
  readonly selectedModelName: string | null;
  readonly routeLine: string; // recipient line, pre-targeted when answering
  readonly canSend: boolean;
  readonly onChangeText: (text: string) => void;
  readonly onSend: () => void;
  readonly onOpenModelSheet: () => void;
  readonly onAddAttachment: () => void;
  /** True while a turn is in flight — sending queues per harness capability. */
  readonly inFlight: boolean;
  readonly onKeyboardDismissed?: () => void;
  /** IME composition start — holds U1 announcements until composition ends (N1.1). */
  readonly onCompositionStart?: () => void;
}

export const ReplyComposer = memo(function ReplyComposer(props: ReplyComposerProps) {
  const { theme } = props;
  const [focused, setFocused] = useState(false);
  // N1.2: measured send size feeds U1's touchTargetProps (hitSlop to a 48 dp target).
  const [sendSize, setSendSize] = useState<{ width: number | null; height: number | null }>({
    width: null,
    height: null,
  });

  useEffect(() => {
    const dismissSubscription = Keyboard.addListener(
      "keyboardDidHide",
      () => props.onKeyboardDismissed?.(),
    );
    return () => dismissSubscription.remove();
  }, [props]);

  return (
    <View
      style={{
        backgroundColor: theme.color.canvas,
        paddingHorizontal: theme.layout.margin,
        paddingTop: theme.layout.space2,
        // 16 dp + system inset clearance above the gesture area (inset added by the screen).
        paddingBottom: theme.layout.gestureClearance,
      }}
    >
      <Text
        style={{
          ...theme.type.caption,
          color: theme.color.textSecondary,
          marginBottom: theme.layout.space1,
        }}
      >
        {props.routeLine}
      </Text>
      <View
        style={{
          flexDirection: "row",
          alignItems: "center",
          minHeight: theme.layout.touchTarget,
          borderRadius: theme.radius.composer,
          borderWidth: props.focused ? 2 : 1,
          borderColor: props.focused ? theme.color.focus : theme.color.hairlineStrong,
          backgroundColor: theme.color.surface,
          paddingHorizontal: theme.layout.space3,
          paddingVertical: theme.layout.space1,
        }}
      >
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Add attachment"
          onPress={props.onAddAttachment}
          hitSlop={hitSlop48(theme)}
          style={touchTargetStyle(theme)}
        >
          <Text style={{ ...theme.type.body, color: theme.color.textSecondary }}>+</Text>
        </Pressable>
        <TextInput
          accessibilityLabel={`Reply to this thread. ${props.routeLine}`}
          multiline
          value={props.draftText}
          onChangeText={props.onChangeText}
          onFocus={() => {
            setFocused(true);
            props.onCompositionStart?.();
          }}
          onBlur={() => {
            setFocused(false);
            props.onKeyboardDismissed?.();
          }}
          placeholder="Reply to this thread…"
          placeholderTextColor={theme.color.textSecondary}
          style={{
            ...theme.type.body,
            color: theme.color.text,
            flex: 1,
            paddingHorizontal: theme.layout.space2,
            paddingVertical: 0,
          }}
        />
        {/* Model chip reachable while the keyboard is open (references-n1.md §1/§3). */}
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={
            props.selectedModelName
              ? `Model ${props.selectedModelName}`
              : "Select model"
          }
          onPress={props.onOpenModelSheet}
          hitSlop={hitSlop48(theme)}
          style={touchTargetStyle(theme, {
            borderRadius: theme.radius.control,
            backgroundColor: theme.color.surfaceMuted,
            paddingHorizontal: theme.layout.space2,
          })}
        >
          <Text style={{ ...theme.type.caption, color: theme.color.textSecondary }}>
            {props.selectedModelName ?? "Model"}
          </Text>
        </Pressable>
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Send"
          disabled={!props.canSend}
          onPress={() => props.onSend()}
          // N1.2: U1 touchTargetProps (hitSlop to ≥48 dp; re-measured on layout).
          {...touchTargetProps(sendSize, { label: "send" })}
          onLayout={(event) =>
            setSendSize({
              width: event.nativeEvent.layout.width,
              height: event.nativeEvent.layout.height,
            })
          }
          hitSlop={hitSlop48(theme)}
          style={touchTargetStyle(theme, {
            borderRadius: theme.radius.control,
            backgroundColor: props.canSend ? theme.color.accent : theme.color.surfaceMuted,
            marginLeft: theme.layout.space1,
          })}
        >
          <Text
            style={{
              ...theme.type.body,
              color: props.canSend ? theme.color.textOnAccent : theme.color.textMuted,
            }}
          >
            ➤
          </Text>
        </Pressable>
      </View>
      {props.inFlight ? (
        <Text
          style={{
            ...theme.type.caption,
            color: theme.color.textSecondary,
            marginTop: theme.layout.space1,
          }}
        >
          Sending queues until the current turn finishes.
        </Text>
      ) : null}
    </View>
  );
});
