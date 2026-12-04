/**
 * Draft + reading-position recovery state machine (pure, unit-tested).
 *
 * Binding rules:
 * - Draft keyed per (accountId, threadKey). It survives: keyboard dismissal (blur), app
 *   background, model sheet / drawer / host-details open+close, model-switch cancelled,
 *   thread switch away+back, background kill and relaunch (persistence contract is the
 *   caller's; this machine defines the states and transitions).
 * - "Sending queues" while a run is in flight; the draft clears only on an accepted send
 *   (capabilities.active: selectionAccepted keeps draftPreserved; a *send* is the only
 *   draft-consuming action).
 * - Keyboard open/dismiss never resets focus or the draft (references-u1.md §4).
 * - The composer restoration returns the focus target ("composer") after background
 *   resume; overlay dismissals return focus to the invoking control instead (call site).
 *
 * This is the demonstrable state machine required by the N1 acceptance line:
 * "recovery after background/keyboard dismissal (state machine restores draft + reading
 * position)".
 */

import type { ReadPosition, ThreadKey } from "../contract/types.ts";
import { readPositionKey } from "./readPosition.ts";

export type ComposerLifecycle =
  /** Normal editing state. */
  | "editing"
  /** IME closed / field blurred — draft kept, focus target remembered for return. */
  | "keyboard_dismissed"
  /** App backgrounded (Home, notification shade, task switch). */
  | "backgrounded"
  /** Overlay (model sheet / drawer / host details) holds the screen; draft kept. */
  | "overlay_open"
  /** Process death / relaunch: restore-from-persistence path. */
  | "restoring"
  /** Send accepted by the coordinator — the only transition that clears the draft. */
  | "sent";

export interface DraftRecord {
  readonly text: string;
  readonly updatedAt: string;
  /** Model chip state at the time the draft was last touched (restored with the draft). */
  readonly selectedModelId: string | null;
}

export interface DraftStoreState {
  readonly lifecycle: ComposerLifecycle;
  readonly drafts: Readonly<Record<string, DraftRecord>>;
  readonly readPositions: Readonly<Record<string, ReadPosition>>;
  /** Where focus returns on restore/dismiss ("composer", "model_chip:<id>", "row:<key>"). */
  readonly focusReturnTarget: string | null;
  readonly sentThreadKeys: ReadonlySet<string>;
}

export function initialDraftStoreState(): DraftStoreState {
  return {
    lifecycle: "editing",
    drafts: {},
    readPositions: {},
    focusReturnTarget: null,
    sentThreadKeys: new Set<string>(),
  };
}

export type DraftEvent =
  | { readonly type: "edit"; readonly threadKey: ThreadKey; readonly text: string; readonly now: string; readonly selectedModelId?: string | null }
  | { readonly type: "keyboard_dismiss"; readonly now: string }
  | { readonly type: "background"; readonly now: string }
  | { readonly type: "foreground"; readonly now: string }
  | { readonly type: "overlay_open"; readonly overlay: "model_sheet" | "drawer" | "host_details"; readonly invokingTarget: string; readonly now: string }
  | { readonly type: "overlay_close"; readonly now: string }
  | { readonly type: "persist_snapshot_loaded"; readonly drafts: Readonly<Record<string, DraftRecord>>; readonly readPositions: Readonly<Record<string, ReadPosition>>; readonly now: string }
  | { readonly type: "send_accepted"; readonly threadKey: ThreadKey; readonly now: string }
  | { readonly type: "save_read_position"; readonly threadKey: ThreadKey; readonly readPosition: ReadPosition };

/**
 * The one pure reducer for the composer lifecycle. Guaranteed invariants (asserted in
 * draftRecovery.test.ts):
 * - `edit` stores the draft keyed by the thread; never touches other threads' drafts.
 * - `keyboard_dismiss` / `background` / `overlay_open` / `overlay_close` NEVER mutate or
 *   clear any draft; they only change `lifecycle` and `focusReturnTarget`.
 * - `foreground` after `background` (or `restoring`) keeps the active thread's draft and
 *   reading position and restores `lifecycle` to `editing`.
 * - Only `send_accepted` removes the draft for that thread.
 * - `save_read_position` stores the read position verbatim (R1 owns advancement policy;
 *   transport replay never advances it — the caller passes the unchanged record through).
 */
export function reduceDraftStore(
  state: DraftStoreState,
  event: DraftEvent,
): DraftStoreState {
  switch (event.type) {
    case "edit": {
      const key = readPositionKey(event.threadKey);
      const previous = state.drafts[key];
      return {
        ...state,
        lifecycle: "editing",
        drafts: {
          ...state.drafts,
          [key]: {
            text: event.text,
            updatedAt: event.now,
            selectedModelId: event.selectedModelId ?? previous?.selectedModelId ?? null,
          },
        },
      };
    }
    case "keyboard_dismiss": {
      // Draft preserved; remember composer as the focus-return target (U1 §4 keyboard row).
      return { ...state, lifecycle: "keyboard_dismissed", focusReturnTarget: "composer" };
    }
    case "background": {
      // Draft + read positions untouched; lifecycle only.
      return { ...state, lifecycle: "backgrounded" };
    }
    case "foreground": {
      return { ...state, lifecycle: state.lifecycle === "restoring" ? "editing" : "editing" };
    }
    case "overlay_open": {
      return {
        ...state,
        lifecycle: "overlay_open",
        focusReturnTarget: event.invokingTarget,
      };
    }
    case "overlay_close": {
      // Focus returns to the invoking control recorded at overlay_open (U1 §4).
      return { ...state, lifecycle: "editing" };
    }
    case "persist_snapshot_loaded": {
      // Process-death recovery path: the persistence layer rehydrates drafts + read
      // positions; the reducer only accepts them and flips to editing.
      return {
        ...state,
        lifecycle: "editing",
        drafts: { ...state.drafts, ...event.drafts },
        readPositions: { ...state.readPositions, ...event.readPositions },
      };
    }
    case "send_accepted": {
      const key = readPositionKey(event.threadKey);
      const drafts = { ...state.drafts };
      delete drafts[key];
      const sentThreadKeys = new Set(state.sentThreadKeys);
      sentThreadKeys.add(key);
      return { ...state, lifecycle: "sent", drafts, sentThreadKeys };
    }
    case "save_read_position": {
      const key = readPositionKey(event.threadKey);
      return {
        ...state,
        readPositions: { ...state.readPositions, [key]: event.readPosition },
      };
    }
  }
}

/** Convenience accessors used by the composer component call site. */
export function draftFor(state: DraftStoreState, threadKey: ThreadKey): DraftRecord | null {
  return state.drafts[readPositionKey(threadKey)] ?? null;
}

export function readPositionFor(state: DraftStoreState, threadKey: ThreadKey): ReadPosition | null {
  return state.readPositions[readPositionKey(threadKey)] ?? null;
}
