/**
 * ModelSheet — bottom sheet (references-n1.md §3, `svg/phone-model-sheet.svg`):
 * dimmed scrim (~40% black) over a recognizable thread; sheet surface with top radius 28;
 * grab handle (48×4 rounded bar); circular X left (48 dp); centered title "Select model";
 * subtitle "«Harness» · «Device»"; pill search field; rows ≥56 dp with hairline separators
 * and ONE clay checkmark on the active model; plain-language unavailable reason on-row and
 * unselectable; footnote "Applies to your next turn." as the last element.
 *
 * Dismissal (X, scrim tap, back, row select) keeps the draft and returns focus to the
 * invoking model chip (U1 §4) — the screen wires this via the focus-return registry;
 * opening records the invoker ("model_chip"), closing consumes it.
 *
 * Sheet provenance (V0 open question 1): the pinned T3 mobile app's bottom-sheet/menu
 * family (`@expo/ui` Compose sheets + `withAndroidModernAlertDialog` config plugin) is the
 * intended host surface; this component is the token-styled markup contract for it.
 */
import { memo, useMemo, useState } from "react";
import { Modal, Pressable, Text, TextInput, View } from "react-native";

import type { ModelSheetVM } from "../model/modelSelection.ts";
import type { ChTheme } from "../tokens.ts";
import { hitSlop48, touchTargetStyle } from "./uiProps.ts";

export interface ModelSheetProps {
  readonly theme: ChTheme;
  readonly visible: boolean;
  readonly viewModel: ModelSheetVM | null;
  readonly onSelect: (modelId: string) => void;
  readonly onDismiss: () => void;
}

export const ModelSheet = memo(function ModelSheet(props: ModelSheetProps) {
  const { theme, viewModel } = props;
  const [query, setQuery] = useState("");
  const rows = useMemo(() => {
    if (!viewModel) return [];
    const q = query.trim().toLowerCase();
    return q
      ? viewModel.rows.filter((row) => row.displayName.toLowerCase().includes(q))
      : viewModel.rows;
  }, [viewModel, query]);

  return (
    <Modal
      visible={props.visible}
      transparent
      animationType="none"
      onRequestClose={props.onDismiss}
      accessibilityViewIsModal
    >
      {/* Scrim: ~40% black over the canvas; tap dismisses with focus return. */}
      <Pressable
        accessibilityLabel="Close model selection"
        accessibilityRole="button"
        onPress={props.onDismiss}
        style={{ flex: 1, backgroundColor: "rgba(0,0,0,0.4)", justifyContent: "flex-end" }}
      >
        <Pressable
          accessibilityRole="none"
          style={{
            backgroundColor: theme.color.surface,
            borderTopLeftRadius: theme.radius.sheet,
            borderTopRightRadius: theme.radius.sheet,
            paddingBottom: theme.layout.gestureClearance,
            maxHeight: "85%",
          }}
        >
          {/* Grab handle 48×4 centered */}
          <View
            accessibilityElementsHidden
            style={{
              alignSelf: "center",
              width: 48,
              height: 4,
              borderRadius: 2,
              backgroundColor: theme.color.hairlineStrong,
              marginTop: theme.layout.space2,
            }}
          />
          <View
            style={{
              flexDirection: "row",
              alignItems: "center",
              paddingHorizontal: theme.layout.space3,
              paddingTop: theme.layout.space2,
            }}
          >
            <Pressable
              accessibilityRole="button"
              accessibilityLabel="Close"
              onPress={props.onDismiss}
              hitSlop={hitSlop48(theme)}
              style={touchTargetStyle(theme, {
                borderRadius: theme.layout.touchTarget / 2,
                borderWidth: 1,
                borderColor: theme.color.hairlineStrong,
              })}
            >
              <Text style={{ ...theme.type.rowTitle, color: theme.color.text }}>✕</Text>
            </Pressable>
            <View style={{ flex: 1, alignItems: "center", paddingHorizontal: theme.layout.space2 }}>
              <Text style={{ ...theme.type.title, fontWeight: "600", color: theme.color.text }}>
                Select model
              </Text>
              {viewModel ? (
                <Text style={{ ...theme.type.caption, color: theme.color.textSecondary }}>
                  {viewModel.subtitle}
                </Text>
              ) : null}
            </View>
            <View style={{ width: theme.layout.touchTarget }} />
          </View>

          <View
            style={{
              flexDirection: "row",
              alignItems: "center",
              marginHorizontal: theme.layout.margin,
              marginTop: theme.layout.space3,
              minHeight: theme.layout.touchTarget,
              borderRadius: theme.radius.composer,
              backgroundColor: theme.color.surfaceMuted,
              paddingHorizontal: theme.layout.space3,
            }}
          >
            <Text accessibilityElementsHidden style={{ ...theme.type.body, color: theme.color.textSecondary }}>
              ⌕
            </Text>
            <TextInput
              accessibilityLabel="Search models"
              value={query}
              onChangeText={setQuery}
              placeholder="Search models"
              placeholderTextColor={theme.color.textSecondary}
              style={{
                ...theme.type.body,
                color: theme.color.text,
                flex: 1,
                paddingHorizontal: theme.layout.space2,
              }}
            />
          </View>

          <View style={{ marginTop: theme.layout.space2 }}>
            {rows.map((row) => (
              <Pressable
                key={row.modelId}
                accessibilityRole="button"
                // «Model» — «plain-language reason» (U1 §2 model row string).
                accessibilityLabel={row.accessibilityLabel}
                accessibilityState={{ selected: row.selected, disabled: !row.selectable }}
                onPress={() => {
                  if (row.selectable) props.onSelect(row.modelId);
                }}
                style={{
                  ...touchTargetStyle(theme, {
                    minHeight: theme.layout.modelRowMinHeight,
                    flexDirection: "row",
                    alignItems: "center",
                    borderRadius: theme.radius.row,
                    paddingHorizontal: theme.layout.margin,
                    opacity: row.selectable ? 1 : 0.6,
                  }),
                }}
              >
                <Text
                  style={{
                    ...theme.type.rowTitle,
                    color: row.selected ? theme.color.text : theme.color.text,
                    flex: 1,
                  }}
                >
                  {row.displayName}
                </Text>
                {row.reasonOnRow ? (
                  <Text
                    style={{
                      ...theme.type.caption,
                      color: theme.color.textSecondary,
                      flexShrink: 1,
                      maxWidth: "50%",
                      textAlign: "right",
                    }}
                  >
                    {row.reasonOnRow}
                  </Text>
                ) : null}
                {/* ONE clay checkmark marks the active model — nothing else marks it. */}
                {row.selected ? (
                  <Text style={{ ...theme.type.rowTitle, color: theme.color.accent, marginLeft: theme.layout.space2 }}>
                    ✓
                  </Text>
                ) : null}
              </Pressable>
            ))}
            {viewModel ? (
              <Text
                style={{
                  ...theme.type.caption,
                  color: theme.color.textSecondary,
                  paddingHorizontal: theme.layout.margin,
                  paddingVertical: theme.layout.space3,
                }}
              >
                {viewModel.footnote}
              </Text>
            ) : null}
          </View>
        </Pressable>
      </Pressable>
    </Modal>
  );
});
