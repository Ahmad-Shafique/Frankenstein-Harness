/**
 * ThreadHeader — phone header: back (48 dp) · title 20/28 sp · execution device line
 * beneath the title (13 sp caption, --ch-text-secondary) · overflow ("More actions", 48 dp).
 * references-n1.md §1; states.md §3 phone header. Stop lives here (overflow / run strip),
 * never in the review stack (M4-16).
 */
import { memo, useState } from "react";
import { Pressable, Text, View } from "react-native";

import { stopButtonProps } from "../../../../accessibility/native/touch-target.ts";
import type { ChTheme } from "../tokens.ts";
import { hitSlop48, touchTargetStyle } from "./uiProps.ts";

export interface ThreadHeaderProps {
  readonly theme: ChTheme;
  readonly title: string;
  readonly executionDeviceLabel: string;
  readonly onBack: () => void;
  readonly onOpenOverflow: () => void;
  readonly onOpenDrawer: () => void;
  readonly connectionBannerText: string | null;
  /** Stop lives HERE (run strip / overflow), never in the review stack (M4-16). */
  readonly inFlight?: boolean;
  readonly onStop?: () => void;
}

export const ThreadHeader = memo(function ThreadHeader(props: ThreadHeaderProps) {
  const { theme } = props;
  const [stopSize, setStopSize] = useState<{ width: number | null; height: number | null }>({
    width: null,
    height: null,
  });
  return (
    <View style={{ backgroundColor: theme.color.canvas }}>
      <View
        style={{
          height: theme.layout.headerHeight,
          flexDirection: "row",
          alignItems: "center",
          paddingHorizontal: theme.layout.space3,
        }}
      >
        {/* Hamburger opens the inbox drawer */}
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Open inbox"
          onPress={props.onOpenDrawer}
          hitSlop={hitSlop48(theme)}
          style={touchTargetStyle(theme)}
        >
          <Text style={{ ...theme.type.title, color: theme.color.text }}>☰</Text>
        </Pressable>
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Back"
          onPress={props.onBack}
          hitSlop={hitSlop48(theme)}
          style={touchTargetStyle(theme)}
        >
          <Text style={{ ...theme.type.title, color: theme.color.text }}>‹</Text>
        </Pressable>
        <View style={{ flex: 1, paddingHorizontal: theme.layout.space2 }}>
          {/* Title and device line wrap at 200% (M4-18): numberOfLines is intentionally unset. */}
          <Text style={{ ...theme.type.title, fontWeight: "600", color: theme.color.text }}>
            {props.title}
          </Text>
          <Text style={{ ...theme.type.caption, color: theme.color.textSecondary }}>
            {props.executionDeviceLabel}
          </Text>
        </View>
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="More actions"
          onPress={props.onOpenOverflow}
          hitSlop={hitSlop48(theme)}
          style={touchTargetStyle(theme)}
        >
          <Text style={{ ...theme.type.title, color: theme.color.text }}>⋯</Text>
        </Pressable>
        {/* Stop: distinct name, header/run-strip placement, U1 stopButtonProps (N1.2). */}
        {props.inFlight && props.onStop ? (
          <Pressable
            accessibilityRole="button"
            onPress={props.onStop}
            {...stopButtonProps(stopSize)}
            onLayout={(event) =>
              setStopSize({
                width: event.nativeEvent.layout.width,
                height: event.nativeEvent.layout.height,
              })
            }
            hitSlop={hitSlop48(theme)}
            style={touchTargetStyle(theme, {
              borderRadius: theme.radius.control,
              borderWidth: 1,
              borderColor: theme.color.hairlineStrong,
              paddingHorizontal: theme.layout.space3,
            })}
          >
            <Text style={{ ...theme.type.rowTitle, color: theme.color.text }}>Stop</Text>
          </Pressable>
        ) : null}
      </View>
      {props.connectionBannerText ? (
        <View
          accessibilityRole="alert"
          style={{
            backgroundColor: theme.color.surfaceMuted,
            paddingHorizontal: theme.layout.margin,
            paddingVertical: theme.layout.space2,
          }}
        >
          <Text style={{ ...theme.type.secondary, color: theme.color.textSecondary }}>
            {props.connectionBannerText}
          </Text>
        </View>
      ) : null}
    </View>
  );
});
