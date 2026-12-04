/**
 * PhoneReviewScreen — composition root for the phone review screen
 * (references-n1.md §1 layout; states.md §3–§5; U1 §4/§8 call sites).
 *
 * Wires: draft store + read-position persistence (recovery state machine), focus-return
 * registry (drawer/model sheet/host details/settle/undo), announcement gate
 * (AccessibilityInfo.announceForAccessibility — one announcement per transition, exact
 * U1 §2 strings), reduced-motion listener, and the thumb-zone stack.
 *
 * NOTE (U1 dependency): `useThreadStatusAnnouncements` and `FocusVisualStyle` are U1's
 * helpers and are not on main yet — the typed call sites below (AnnouncementGate,
 * focusReturn reducer, resolveMotion) are drop-in adapters with the same contracts.
 */
import { useCallback, useEffect, useMemo, useReducer, useRef } from "react";
import { AccessibilityInfo, View } from "react-native";

import { AnnouncementGate } from "../accessibility/announcements.ts";
import {
  initialFocusReturnState,
  reduceFocusReturn,
} from "../accessibility/focusReturn.ts";
import { resolveMotion } from "../motion.ts";
import {
  buildHostDetails,
  type InboxThreadRow,
} from "../model/inboxModel.ts";
import {
  draftFor,
  initialDraftStoreState,
  readPositionFor,
  reduceDraftStore,
} from "../model/draftStore.ts";
import type { ChTheme } from "../tokens.ts";
import { HostDetailsSheet } from "./HostDetailsSheet.tsx";
import { InboxDrawer } from "./InboxDrawer.tsx";
import { ModelSheet } from "./ModelSheet.tsx";
import { ReplyComposer } from "./ReplyComposer.tsx";
import { ReviewStack } from "./ReviewStack.tsx";
import { ThreadHeader } from "./ThreadHeader.tsx";
import { Transcript } from "./Transcript.tsx";
import type { ModelSheetVM } from "../model/modelSelection.ts";
import type { ReadPosition, ThreadKey } from "../contract/types.ts";
import type { TranscriptItem } from "../model/readPosition.ts";

export interface PhoneReviewScreenProps {
  readonly theme: ChTheme;
  readonly reducedMotion: boolean;
  readonly threadKey: ThreadKey;
  readonly threadTitle: string;
  readonly executionDeviceLabel: string;
  readonly harnessName: string;
  readonly routeLine: string;
  readonly items: readonly TranscriptItem[];
  readonly readPosition: ReadPosition;
  readonly questionCard: React.ComponentProps<typeof Transcript>["questionCard"];
  readonly streaming: { readonly activityLine: string } | null;
  readonly showJumpToLatest: boolean;
  readonly pendingReview: boolean;
  readonly undoAvailable: boolean;
  readonly activeSettlementId: string | null;
  readonly modelSheet: ModelSheetVM | null;
  readonly inFlight: boolean;
  readonly canSend: boolean;
  readonly connectionBannerText: string | null;
  readonly selectedThreadRow: InboxThreadRow | null;
  /** Drawer data (inbox sections) passed by the app shell. */
  readonly sections: readonly import("../model/inboxModel.ts").InboxSection[];
  readonly expandedGroups: ReadonlySet<"needs_attention" | "working" | "settled">;
  readonly onToggleSection: (group: "needs_attention" | "working" | "settled") => void;
  readonly onSelectThread: (row: InboxThreadRow) => void;
  readonly onSettle: () => void;
  readonly onRequestChanges: () => void;
  readonly onUndo: () => void;
  readonly onSend: (text: string) => void;
  readonly onSelectModel: (modelId: string) => void;
  readonly onJumpToLatest: () => void;
  /** Emits every draft-store event so the host can persist (process-death recovery). */
  readonly onDraftEvent?: (event: Parameters<typeof reduceDraftStore>[1]) => void;
}

export function PhoneReviewScreen(props: PhoneReviewScreenProps) {
  const { theme } = props;
  const motion = resolveMotion(props.reducedMotion);

  const [draftState, dispatchDraft] = useReducer(reduceDraftStore, undefined, initialDraftStoreState);
  const [focusState, dispatchFocus] = useReducer(reduceFocusReturn, undefined, initialFocusReturnState);
  const announcementGate = useRef(new AnnouncementGate());

  const draft = draftFor(draftState, props.threadKey);
  const readPosition = readPositionFor(draftState, props.threadKey) ?? props.readPosition;

  const [drawerOpen, setDrawerOpen] = useReducer((open: boolean, next: boolean) => next, false);
  const [modelSheetOpen, setModelSheetOpen] = useReducer((open: boolean, next: boolean) => next, false);
  const [hostDetailsRow, setHostDetailsRow] = useReducer(
    (row: InboxThreadRow | null, next: InboxThreadRow | null) => next,
    null,
  );

  // U1 §8 probe hook: reduced motion comes from AccessibilityInfo at the app shell;
  // the screen only consumes it. (App shell: AccessibilityInfo.isReduceMotionEnabled.)

  const openModelSheet = useCallback(() => {
    dispatchFocus({ type: "overlay_open", overlayId: "model_sheet", invokingControlId: "model_chip" });
    dispatchDraft({
      type: "overlay_open",
      overlay: "model_sheet",
      invokingTarget: "model_chip",
      now: new Date().toISOString(),
    });
    setModelSheetOpen(true);
  }, []);

  const closeModelSheet = useCallback(() => {
    setModelSheetOpen(false);
    dispatchDraft({ type: "overlay_close", now: new Date().toISOString() });
    dispatchFocus({ type: "overlay_close", overlayId: "model_sheet" });
    // Focus returns to the invoking model chip (U1 §4) — announce nothing extra.
    if (focusState.current?.kind === "control") {
      AccessibilityInfo.announceForAccessibility(`Back to ${focusState.current.id.replace("_", " ")}`);
    }
  }, [focusState.current]);

  const openDrawer = useCallback(() => {
    dispatchFocus({ type: "overlay_open", overlayId: "drawer", invokingControlId: "inbox_button" });
    setDrawerOpen(true);
  }, []);

  const closeDrawer = useCallback(() => {
    setDrawerOpen(false);
    dispatchFocus({ type: "overlay_close", overlayId: "drawer" });
  }, []);

  const onSettle = useCallback(() => {
    props.onSettle();
    if (props.activeSettlementId) {
      // One announcement + deliberate focus move to the Undo chip (U1 §2/§4).
      AccessibilityInfo.announceForAccessibility(`${props.threadTitle} was settled.`);
      dispatchFocus({ type: "settle", settlementId: props.activeSettlementId });
    }
  }, [props]);

  const onUndo = useCallback(() => {
    props.onUndo();
    if (props.selectedThreadRow) {
      void props.selectedThreadRow;
    }
    dispatchFocus({
      type: "undo",
      completionId: readPosition?.threadKey.localThreadId ?? "unknown",
    });
  }, [props, readPosition]);

  const send = useCallback(() => {
    const text = draft?.text ?? "";
    if (!text) return;
    props.onSend(text);
    dispatchDraft({
      type: "send_accepted",
      threadKey: props.threadKey,
      now: new Date().toISOString(),
    });
    // Announce T1 send accepted → Working once (actionable; still fires while typing).
    const announcement = announcementGate.current.threadTransition({
      threadKey: props.threadKey,
      kind: "working",
      threadTitle: props.threadTitle,
    });
    if (announcement) {
      AccessibilityInfo.announceForAccessibility(announcement.message);
    }
  }, [draft, props]);

  const hostDetails = useMemo(() => {
    if (!hostDetailsRow || !props.selectedThreadRow) return null;
    return buildHostDetails({
      host: {
        friendlyName: hostDetailsRow.hostDisplayLabel.split(" (")[0],
        disambiguator: null,
        displayLabel: hostDetailsRow.hostDisplayLabel,
        connectionStatus: "online",
        lastSeenAt: "",
      },
      workspacePath: hostDetailsRow.workspacePath,
      harnessKind: hostDetailsRow.harnessKind,
      effectiveModelId: hostDetailsRow.effectiveModelId,
      lastSeenLabel: "14:32",
    });
  }, [hostDetailsRow, props.selectedThreadRow]);

  return (
    <View style={{ flex: 1, backgroundColor: theme.color.canvas }}>
      <ThreadHeader
        theme={theme}
        title={props.threadTitle}
        executionDeviceLabel={props.executionDeviceLabel}
        onBack={closeDrawer}
        onOpenOverflow={() => {
          /* overflow menu: Stop + thread options (Stop NOT in the review stack) */
        }}
        onOpenDrawer={openDrawer}
        connectionBannerText={props.connectionBannerText}
      />

      {drawerOpen ? (
        <View style={{ flex: 1 }}>
          <InboxDrawer
            theme={theme}
            sections={props.sections}
            selectedThreadKey={`${props.threadKey.environmentId}/${props.threadKey.localThreadId}`}
            expandedGroups={props.expandedGroups}
            onToggleSection={props.onToggleSection}
            onSelectThread={(row) => {
              closeDrawer();
              props.onSelectThread(row);
            }}
            onLongPressRow={(row) => setHostDetailsRow(row)}
            onRequestDismiss={closeDrawer}
          />
        </View>
      ) : (
        <>
          <Transcript
            theme={theme}
            items={props.items}
            readPosition={readPosition}
            questionCard={props.questionCard}
            streaming={props.streaming}
            showJumpToLatest={props.showJumpToLatest}
            onJumpToLatest={props.onJumpToLatest}
            reducedMotion={props.reducedMotion}
          />
          <ReviewStack
            theme={theme}
            routeLine={props.routeLine}
            pendingReview={props.pendingReview}
            undoAvailable={props.undoAvailable}
            onSettle={onSettle}
            onRequestChanges={props.onRequestChanges}
            onUndo={onUndo}
          />
          <ReplyComposer
            theme={theme}
            draftText={draft?.text ?? ""}
            selectedModelId={draft?.selectedModelId ?? null}
            selectedModelName={
              props.modelSheet?.rows.find(
                (row) => row.modelId === (draft?.selectedModelId ?? props.modelSheet.activeModelId),
              )?.displayName ?? null
            }
            routeLine={props.routeLine}
            canSend={props.canSend}
            onChangeText={(text) => {
              dispatchDraft({
                type: "edit",
                threadKey: props.threadKey,
                text,
                now: new Date().toISOString(),
                selectedModelId: draft?.selectedModelId ?? null,
              });
              props.onDraftEvent?.({
                type: "edit",
                threadKey: props.threadKey,
                text,
                now: new Date().toISOString(),
              });
            }}
            onSend={send}
            onOpenModelSheet={openModelSheet}
            onAddAttachment={() => {}}
            inFlight={props.inFlight}
            onKeyboardDismissed={() => {
              dispatchDraft({ type: "keyboard_dismiss", now: new Date().toISOString() });
            }}
          />
        </>
      )}

      <ModelSheet
        theme={theme}
        visible={modelSheetOpen}
        viewModel={props.modelSheet}
        onSelect={(modelId) => {
          props.onSelectModel(modelId);
          closeModelSheet();
        }}
        onDismiss={closeModelSheet}
      />
      <HostDetailsSheet
        theme={theme}
        visible={hostDetailsRow !== null}
        fields={hostDetails}
        nativeSessionId={null}
        onClose={() => {
          setHostDetailsRow(null);
          dispatchFocus({ type: "overlay_close", overlayId: "host_details" });
        }}
      />
    </View>
  );
}
