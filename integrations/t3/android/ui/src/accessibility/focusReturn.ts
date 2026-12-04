/**
 * Focus-return registry — typed call site for references-u1.md §4 (U1 owns the shared
 * helper; until it lands, N1 carries this adapter with the same contract).
 *
 * Rules implemented (pure + unit-tested):
 * - Overlay closes (model sheet, drawer, host details — via X, scrim, back) return focus to
 *   the control that invoked the overlay.
 * - Settle deliberately moves focus to the Undo chip (the one caused-by-user move).
 * - Undo returns focus to the result block's review actions.
 * - Selecting a thread focuses the transcript at the last-read region, NOT the composer.
 * - Keyboard open/dismiss never resets focus (draft machine keeps the target).
 * - Focus is never dropped to the root.
 */

export type FocusTarget =
  | { readonly kind: "control"; readonly id: string }
  | { readonly kind: "transcript"; readonly anchorSequence: number | null }
  | { readonly kind: "undo_chip"; readonly settlementId: string }
  | { readonly kind: "review_actions"; readonly completionId: string };

export interface FocusReturnState {
  /** overlayId → invoking control id. */
  readonly overlayInvokers: Readonly<Record<string, string>>;
  readonly current: FocusTarget | null;
}

export function initialFocusReturnState(): FocusReturnState {
  return { overlayInvokers: {}, current: null };
}

export type FocusEvent =
  | { readonly type: "overlay_open"; readonly overlayId: string; readonly invokingControlId: string }
  | { readonly type: "overlay_close"; readonly overlayId: string }
  | { readonly type: "settle"; readonly settlementId: string }
  | { readonly type: "undo"; readonly completionId: string }
  | { readonly type: "select_thread"; readonly lastReadSequence: number | null }
  | { readonly type: "explicit"; readonly target: FocusTarget };

export function reduceFocusReturn(
  state: FocusReturnState,
  event: FocusEvent,
): FocusReturnState {
  switch (event.type) {
    case "overlay_open": {
      return {
        ...state,
        overlayInvokers: {
          ...state.overlayInvokers,
          [event.overlayId]: event.invokingControlId,
        },
      };
    }
    case "overlay_close": {
      const invoker = state.overlayInvokers[event.overlayId];
      const rest = { ...state.overlayInvokers };
      delete rest[event.overlayId];
      // Focus returns to the invoking control; if none was recorded, keep current focus
      // (never drop to root).
      return {
        overlayInvokers: rest,
        current: invoker
          ? { kind: "control", id: invoker }
          : state.current,
      };
    }
    case "settle": {
      return { ...state, current: { kind: "undo_chip", settlementId: event.settlementId } };
    }
    case "undo": {
      return { ...state, current: { kind: "review_actions", completionId: event.completionId } };
    }
    case "select_thread": {
      return {
        ...state,
        current: { kind: "transcript", anchorSequence: event.lastReadSequence },
      };
    }
    case "explicit": {
      return { ...state, current: event.target };
    }
  }
}
