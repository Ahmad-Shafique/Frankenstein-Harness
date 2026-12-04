/**
 * InboxDrawer — the phone inbox as a dismissible drawer over the transcript
 * (references-n1.md §4). Adapted from the pinned T3 mobile sidebar structure
 * (`apps/mobile/src/features/layout/workspace/WorkspaceThreadSidebar.tsx` →
 * `ThreadNavigationSidebar`): retained section list with expandable headers and a selected
 * row fill — restyled with `--ch-*` tokens, drawer (not rail) presentation, and Android row
 * semantics per U1 §6.
 *
 * Lifecycle rule: tapping a row never clears review (rows carry the pending review count;
 * opening a thread is a navigation act only).
 */
import { memo } from "react";
import { Pressable, Text, View } from "react-native";

import { sectionAccessibilityLabel, type InboxSection, type InboxThreadRow } from "../model/inboxModel.ts";
import type { ChTheme } from "../tokens.ts";

export interface InboxDrawerProps {
  readonly theme: ChTheme;
  readonly sections: readonly InboxSection[];
  readonly selectedThreadKey: string | null;
  readonly expandedGroups: ReadonlySet<InboxSection["group"]>;
  readonly onToggleSection: (group: InboxSection["group"]) => void;
  readonly onSelectThread: (row: InboxThreadRow) => void;
  readonly onLongPressRow: (row: InboxThreadRow) => void;
  readonly onRequestDismiss: () => void;
}

export const InboxDrawer = memo(function InboxDrawer(props: InboxDrawerProps) {
  const { theme, sections, selectedThreadKey } = props;
  return (
    <View style={{ backgroundColor: theme.color.surfaceMuted, flex: 1 }}>
      {sections.map((section) => {
        const expanded = props.expandedGroups.has(section.group);
        return (
          <View key={section.group}>
            <Pressable
              accessibilityRole="button"
              accessibilityLabel={sectionAccessibilityLabel({
                title: section.title,
                count: section.count,
                defaultExpanded: expanded,
              })}
              accessibilityState={{ expanded }}
              onPress={() => props.onToggleSection(section.group)}
              style={{
                minHeight: theme.layout.touchTarget,
                flexDirection: "row",
                alignItems: "center",
                paddingHorizontal: theme.layout.margin,
              }}
            >
              <Text
                style={{
                  ...theme.type.rowTitle,
                  fontWeight: "600",
                  color: theme.color.text,
                  flex: 1,
                }}
              >
                {section.title}
              </Text>
              <Text
                style={{
                  ...theme.type.caption,
                  color: theme.color.textSecondary,
                  backgroundColor: theme.color.canvas,
                  borderRadius: theme.radius.control,
                  paddingHorizontal: theme.layout.space2,
                  overflow: "hidden",
                }}
              >
                {section.count}
              </Text>
            </Pressable>
            {expanded
              ? section.rows.map((row) => {
                  const key = `${row.threadKey.environmentId}/${row.threadKey.localThreadId}`;
                  const selected = key === selectedThreadKey;
                  return (
                    <Pressable
                      key={key}
                      accessibilityRole="button"
                      // One element announces "«Title», «reason», «host», «section»" (U1 §6).
                      accessibilityLabel={row.accessibilityLabel}
                      accessibilityState={{ selected }}
                      onPress={() => props.onSelectThread(row)}
                      onLongPress={() => props.onLongPressRow(row)}
                      style={{
                        minHeight: theme.layout.touchTarget,
                        borderRadius: theme.radius.row,
                        backgroundColor: selected
                          ? theme.color.surfaceSelected
                          : "transparent",
                        paddingHorizontal: theme.layout.margin,
                        paddingVertical: theme.layout.space2,
                      }}
                    >
                      <View style={{ flexDirection: "row", alignItems: "center", gap: theme.layout.space2 }}>
                        {row.group === "needs_attention" ? (
                          <View
                            accessibilityElementsHidden
                            style={{
                              width: 8,
                              height: 8,
                              borderRadius: 4,
                              backgroundColor: theme.color.accent,
                            }}
                          />
                        ) : null}
                        <Text
                          numberOfLines={2}
                          style={{
                            ...theme.type.rowTitle,
                            fontWeight: selected ? "700" : "600",
                            color: theme.color.text,
                            flexShrink: 1,
                          }}
                        >
                          {row.title}
                        </Text>
                      </View>
                      <Text style={{ ...theme.type.caption, color: theme.color.textSecondary }}>
                        {row.reasonLine} · {row.hostDisplayLabel}
                      </Text>
                    </Pressable>
                  );
                })
              : null}
          </View>
        );
      })}
    </View>
  );
});
