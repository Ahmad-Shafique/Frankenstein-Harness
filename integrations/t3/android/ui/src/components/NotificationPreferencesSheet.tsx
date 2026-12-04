/**
 * NotificationPreferencesSheet — the three independent toggles (M4-19) wired to P1's
 * preference model (questions / approvals / completed work, opt-in defaults, generic
 * lock-screen preview note). Rendered from the thread overflow menu; changes persist via
 * the injected model, which triggers relay re-registration (ANDROID-CONFIG §5).
 */
import { memo } from "react";
import { Modal, Pressable, Switch, Text, View } from "react-native";

import type { NotificationPreferencesModel } from "../model/notificationPreferences.ts";
import type { NotificationCategory } from "../../../notifications/core/types.ts";
import type { ChTheme } from "../tokens.ts";
import { hitSlop48, touchTargetStyle } from "./uiProps.ts";

export interface NotificationPreferencesSheetProps {
  readonly theme: ChTheme;
  readonly visible: boolean;
  readonly model: NotificationPreferencesModel | null;
  readonly onToggle: (category: NotificationCategory, enabled: boolean) => void;
  readonly onClose: () => void;
}

const ROWS: readonly { readonly category: NotificationCategory; readonly label: string; readonly hint: string }[] = [
  {
    category: "question",
    label: "Questions",
    hint: "When an agent asks you something",
  },
  {
    category: "approval",
    label: "Approvals",
    hint: "When an agent needs your approval (includes recovery decisions)",
  },
  {
    category: "completed_work",
    label: "Completed work",
    hint: "When finished results are ready for review",
  },
];

export const NotificationPreferencesSheet = memo(function NotificationPreferencesSheet(
  props: NotificationPreferencesSheetProps,
) {
  const { theme } = props;
  return (
    <Modal
      visible={props.visible}
      transparent
      animationType="none"
      onRequestClose={props.onClose}
      accessibilityViewIsModal
    >
      <Pressable
        accessibilityLabel="Close notification preferences"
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
          <View style={{ flexDirection: "row", alignItems: "center", marginBottom: theme.layout.space3 }}>
            <Text style={{ ...theme.type.title, fontWeight: "600", color: theme.color.text, flex: 1 }}>
              Notifications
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
          {ROWS.map((row) => (
            <View
              key={row.category}
              style={{
                minHeight: theme.layout.touchTarget,
                flexDirection: "row",
                alignItems: "center",
                paddingVertical: theme.layout.space2,
              }}
            >
              <View style={{ flex: 1, paddingRight: theme.layout.space3 }}>
                <Text style={{ ...theme.type.rowTitle, color: theme.color.text }}>{row.label}</Text>
                <Text style={{ ...theme.type.caption, color: theme.color.textSecondary }}>{row.hint}</Text>
              </View>
              {/* 48 dp Switch row; the Switch itself is the control and announces its state. */}
              <Switch
                accessibilityLabel={`${row.label} alerts`}
                value={props.model?.isEnabled(row.category) ?? false}
                onValueChange={(enabled) => props.onToggle(row.category, enabled)}
                trackColor={{ false: theme.color.hairlineStrong, true: theme.color.accent }}
              />
            </View>
          ))}
          <Text style={{ ...theme.type.caption, color: theme.color.textSecondary, marginTop: theme.layout.space2 }}>
            The lock screen never shows thread details — only "A thread needs your attention."
          </Text>
        </Pressable>
      </Pressable>
    </Modal>
  );
});
