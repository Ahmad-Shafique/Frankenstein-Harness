/**
 * HostDetailsSheet — host details reached by touch (long-press on a row / trailing details
 * affordance), presented as a bottom sheet with the same field order as the desktop hover
 * card (references-n1.md §4): device name FIRST → workspace → harness/model → status.
 * Rename suffix travels in the display label ("Studio PC (7f3a)"); IDs are shown in mono.
 */
import { memo } from "react";
import { Modal, Pressable, Text, View } from "react-native";

import type { HostDetailsFields } from "../model/inboxModel.ts";
import type { ChTheme } from "../tokens.ts";
import { hitSlop48, touchTargetStyle } from "./uiProps.ts";

export interface HostDetailsSheetProps {
  readonly theme: ChTheme;
  readonly visible: boolean;
  readonly fields: HostDetailsFields | null;
  readonly nativeSessionId: string | null;
  readonly onClose: () => void;
}

export const HostDetailsSheet = memo(function HostDetailsSheet(props: HostDetailsSheetProps) {
  const { theme, fields } = props;
  return (
    <Modal
      visible={props.visible}
      transparent
      animationType="none"
      onRequestClose={props.onClose}
      accessibilityViewIsModal
    >
      <Pressable
        accessibilityLabel="Close host details"
        accessibilityRole="button"
        onPress={props.onClose}
        style={{ flex: 1, backgroundColor: "rgba(0,0,0,0.4)", justifyContent: "flex-end" }}
      >
        <Pressable
          accessibilityRole="none"
          style={{
            backgroundColor: theme.color.surface,
            borderTopLeftRadius: theme.radius.sheet,
            borderTopRightRadius: theme.radius.sheet,
            padding: theme.layout.margin,
            paddingBottom: theme.layout.gestureClearance,
          }}
        >
          <View
            style={{
              flexDirection: "row",
              alignItems: "center",
              marginBottom: theme.layout.space3,
            }}
          >
            <Text style={{ ...theme.type.title, fontWeight: "600", color: theme.color.text, flex: 1 }}>
              {fields?.deviceName ?? ""}
            </Text>
            <Pressable
              accessibilityRole="button"
              accessibilityLabel="Close"
              onPress={props.onClose}
              hitSlop={hitSlop48(theme)}
              style={touchTargetStyle(theme)}
            >
              <Text style={{ ...theme.type.rowTitle, color: theme.color.text }}>✕</Text>
            </Pressable>
          </View>
          {/* Field order: workspace → harness/model → status (device name is the title). */}
          <Text style={{ ...theme.type.body, color: theme.color.text }}>
            {fields?.workspace ?? ""}
          </Text>
          <Text style={{ ...theme.type.secondary, color: theme.color.textSecondary, marginTop: theme.layout.space1 }}>
            {fields?.harnessAndModel ?? ""}
          </Text>
          <Text style={{ ...theme.type.secondary, color: theme.color.textSecondary, marginTop: theme.layout.space1 }}>
            {fields?.status ?? ""}
          </Text>
          {props.nativeSessionId ? (
            <Text
              style={{
                ...theme.type.caption,
                fontFamily: theme.font.mono,
                color: theme.color.textMuted,
                marginTop: theme.layout.space2,
              }}
            >
              {props.nativeSessionId}
            </Text>
          ) : null}
        </Pressable>
      </Pressable>
    </Modal>
  );
});
