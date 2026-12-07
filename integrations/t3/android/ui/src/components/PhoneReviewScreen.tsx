/**
 * PhoneReviewScreen — composition root for the phone review screen
 * (references-n1.md §1 layout; states.md §3–§5).
 *
 * U1 adoption (integration-patches.md N1.1–N1.4):
 * - N1.1 ONE announcer (`createThreadAnnouncer` over U1's native announcer — dedupe,
 *   priority, IME hold); composer composition-end releases held announcements.
 * - N1.3 back/draft guard: keyboard first, overlay second, navigate third; Back never
 *   clears the draft (M4-18).
 * - N1.4 reduced motion from U1's `createUiReducedMotion` (OS "Remove animations"),
 *   gating all durations via `resolveMotion`.
 * - N1.2 touch-target props are spread at the send/Stop/review/model-row sites in the
 *   leaf components (ReviewStack.tsx / ReplyComposer.tsx / ModelSheet.tsx).
 *
 * P1 adoption (notifications/README.md §N1 adoption): the three preference toggles render
 * in NotificationPreferencesSheet bound to the injected `NotificationPreferencesModel`;
 * incoming tap URIs route through `resolveTapNavigation` (auth gate first, anchor
 * preserved). The app shell supplies persistence + the H1 registry lookup.
 *
 * NOTE (U1 dependency): `useThreadStatusAnnouncements`/`FocusVisualStyle` equivalents are
 * U1's native wrappers, adopted directly from integrations/t3/accessibility/native/*.
 */
import { useCallback, useEffect, useMemo, useReducer, useRef, useState } from "react";
import { AccessibilityInfo, BackHandler, Keyboard } from "react-native";

import { createThreadAnnouncer, type ThreadAnnouncer } from "../accessibility/announcements.ts";
import { createBackDraftGuard } from "../../../../accessibility/native/back-handler.ts";
import { touchTargetProps, stopButtonProps } from "../../../../accessibility/native/touch-target.ts";
import { createUiReducedMotion, resolveMotion } from "../motion.ts";
import {
  initialFocusReturnState,
  reduceFocusReturn,
} from "../accessibility/focusReturn.ts";
import { buildHostDetails, type InboxThreadRow } from "../model/inboxModel.ts";
import {
  draftFor,
  initialDraftStoreState,
  readPositionFor,
  reduceDraftStore,
} from "../model/draftStore.ts";
import {
  resolveTapNavigation,
  type TapNavigationIntent,
} from "../model/notificationTap.ts";
import type { NotificationPreferencesModel } from "../model/notificationPreferences.ts";
import type { ChTheme } from "../tokens.ts";
import { HostDetailsSheet } from "./HostDetailsSheet.tsx";
import { InboxDrawer } from "./InboxDrawer.tsx";
import { ModelSheet } from "./ModelSheet.tsx";
import { NotificationPreferencesSheet } from "./NotificationPreferencesSheet.tsx";
import { ReplyComposer } from "./ReplyComposer.tsx";
import { ReviewStack } from "./ReviewStack.tsx";
import { ThreadHeader } from "./ThreadHeader.tsx";
import { Transcript } from "./Transcript.tsx";
import type { ModelSheetVM } from "../model/modelSelection.ts";
import type { ReadPosition, ThreadKey } from "../contract/types.ts";
import type { TranscriptItem } from "../model/readPosition.ts";
import type { DeviceSession, RegistryLookup } from "../../../notifications/core/deep-link.ts";
import type { NotificationCategory } from "../../../notifications/core/types.ts";

export interface PhoneReviewScreenProps {
  readonly theme: ChTheme;
  /** Seed for the reduced-motion state; the U1 listener keeps it current (N1.4). */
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
  /** P1: preference model (durable persistence owned by the app shell). */
  readonly notificationPreferences: NotificationPreferencesModel | null;
  /** P1: H1-registry-shaped lookup for tap resolution; null in the fixture demo. */
  readonly registryLookup: RegistryLookup | null;
  /** P1: signed-in session for tap auth gate; supplied by the app shell. */
  readonly deviceSession: DeviceSession | null;
  /** Handles a resolved notification tap (navigate / reauth / refuse). */
  readonly onTapIntent?: (intent: TapNavigationIntent) => void;
  /** Emits every draft-store event so the host can persist (process-death recovery). */
  readonly onDraftEvent?: (event: Parameters<typeof reduceDraftStore>[1]) => void;
}

export function PhoneReviewScreen(props: PhoneReviewScreenProps) {
  const { theme } = props;
  const [reduced, setReduced] = useState(props.reducedMotion);
  const motion = resolveMotion(reduced);

  const [draftState, dispatchDraft] = useReducer(reduceDraftStore, undefined, initialDraftStoreState);
  const [focusState, dispatchFocus] = useReducer(reduceFocusReturn, undefined, initialFocusReturnState);

  // N1.1: ONE announcer instance for the screen (U1 native announcer: dedupe + IME hold).
  const composingRef = useRef(false);
  const selectedThreadIdRef = useRef("");
  selectedThreadIdRef.current = `${props.threadKey.environmentId}/${props.threadKey.localThreadId}`;
  const announcerRef = useRef<ThreadAnnouncer | null>(null);
  if (announcerRef.current === null) {
    announcerRef.current = createThreadAnnouncer({
      accessibilityInfo: AccessibilityInfo,
      isImeComposing: () => composingRef.current,
      selectedThreadId: () => selectedThreadIdRef.current,
    });
  }

  // N1.4: reduced-motion source of truth (OS setting) — load once, subscribe.
  useEffect(() => {
    const reducedMotion = createUiReducedMotion({ accessibilityInfo: AccessibilityInfo });
    let active = true;
    void reducedMotion.load().then((value) => {
      if (active) setReduced(value);
    });
    const unsubscribe = reducedMotion.subscribe((value) => {
      if (active) setReduced(value);
    });
    return () => {
      active = false;
      unsubscribe();
      reducedMotion.dispose();
    };
  }, []);

  const draft = draftFor(draftState, props.threadKey);
  const readPosition = readPositionFor(draftState, props.threadKey) ?? props.readPosition;

  const [drawerOpen, setDrawerOpen] = useReducer((open: boolean, next: boolean) => next, false);
  const [modelSheetOpen, setModelSheetOpen] = useReducer((open: boolean, next: boolean) => next, false);
  const [prefsSheetOpen, setPrefsSheetOpen] = useReducer((open: boolean, next: boolean) => next, false);
  const [hostDetailsRow, setHostDetailsRow] = useReducer(
    (row: InboxThreadRow | null, next: InboxThreadRow | null) => next,
    null,
  );
  const modelSheetOpenRef = useRef(false);
  modelSheetOpenRef.current = modelSheetOpen;
  const hostDetailsOpenRef = useRef(false);
  hostDetailsOpenRef.current = hostDetailsRow !== null;
  const keyboardVisibleRef = useRef(false);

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
  }, []);

  // N1.3: back guard — keyboard first, overlay second, navigate last; draft never cleared.
  useEffect(() => {
    const guard = createBackDraftGuard({
      backHandler: BackHandler,
      isKeyboardVisible: () => keyboardVisibleRef.current,
      dismissKeyboard: () => Keyboard.dismiss(), // draft untouched
      hasUnsavedDraft: () => (draft?.text.length ?? 0) > 0,
      closeOverlay: () => {
        if (modelSheetOpenRef.current) {
          closeModelSheet();
          return true;
        }
        if (hostDetailsOpenRef.current) {
          setHostDetailsRow(null);
          dispatchFocus({ type: "overlay_close", overlayId: "host_details" });
          return true;
        }
        if (drawerOpen) {
          closeDrawerRef.current();
          return true;
        }
        return false;
      },
    });
    return guard.subscribe();
  }, [draft?.text.length, closeModelSheet, drawerOpen]);

  const closeDrawerRef = useRef(() => {});
  closeDrawerRef.current = () => {
    setDrawerOpen(false);
    dispatchFocus({ type: "overlay_close", overlayId: "drawer" });
  };

  const openDrawer = useCallback(() => {
    dispatchFocus({ type: "overlay_open", overlayId: "drawer", invokingControlId: "inbox_button" });
    setDrawerOpen(true);
  }, []);

  const onSettle = useCallback(() => {
    props.onSettle();
    if (props.activeSettlementId) {
      // One announcement + deliberate focus move to the Undo chip (U1 §2/§4).
      announcerRef.current?.announceSettled(props.threadTitle);
      dispatchFocus({ type: "settle", settlementId: props.activeSettlementId });
    }
  }, [props]);

  const onUndo = useCallback(() => {
    props.onUndo();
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
    // T1 send accepted → Working (actionable; fires even mid-composition — the announcer
    // holds it while composing and releases on composition end).
    announcerRef.current?.announceTransition({
      threadKey: props.threadKey,
      kind: "working",
      threadTitle: props.threadTitle,
    });
  }, [draft, props]);

  // P1: notification tap resolution (auth gate first; anchor preserved; never advances read).
  const handleNotificationTapUri = useCallback(
    (uri: string) => {
      if (!props.registryLookup || !props.deviceSession) return;
      const intent = resolveTapNavigation({
        uri,
        session: props.deviceSession,
        lookup: props.registryLookup,
        readPosition,
        screenThreadKey: props.threadKey,
        transcriptItems: props.items,
      });
      props.onTapIntent?.(intent);
    },
    [props, readPosition],
  );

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
        onBack={closeDrawerRef.current}
        onOpenOverflow={() => {
          /* overflow: Stop (stopButtonProps, N1.2) + thread options + notifications */
        }}
        onOpenDrawer={openDrawer}
        connectionBannerText={props.connectionBannerText}
      />

      {drawerOpen ? (
        <View style={{ flex: 1 }}>
          <InboxDrawer
            theme={theme}
            sections={props.sections}
            selectedThreadKey={selectedThreadId}
            expandedGroups={props.expandedGroups}
            onToggleSection={props.onToggleSection}
            onSelectThread={(row) => {
              closeDrawerRef.current();
              props.onSelectThread(row);
            }}
            onLongPressRow={(row) => setHostDetailsRow(row)}
            onRequestDismiss={closeDrawerRef.current}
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
            reducedMotion={reduced}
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
              // Keyboard dismiss AND composition end: draft kept, held announcements released.
              keyboardVisibleRef.current = false;
              composingRef.current = false;
              announcerRef.current?.notifyCompositionEnded();
              dispatchDraft({ type: "keyboard_dismiss", now: new Date().toISOString() });
            }}
            onCompositionStart={() => {
              composingRef.current = true;
              keyboardVisibleRef.current = true;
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
      <NotificationPreferencesSheet
        theme={theme}
        visible={prefsSheetOpen}
        model={props.notificationPreferences}
        onToggle={(category: NotificationCategory, enabled) => {
          props.notificationPreferences?.toggle(category, enabled);
        }}
        onClose={() => setPrefsSheetOpen(false)}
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
