/**
 * U1 web focus-return manager — DOM adapter over the pure stack.
 *
 * Implements references-u1.md section 4: opening a sheet/drawer/popover
 * stores the invoker; closing restores focus to it (most recent first),
 * skipping invokers removed by a transition, and applying the documented
 * fallback (never document.body) when nothing connected remains.
 *
 * C1/N1 call sites (see integration-patches.md):
 *   const id = focusReturn.openOverlay();   // on open, invoker = activeElement
 *   focusReturn.closeOverlay(id);           // on close/Esc/scrim/back
 *   focusReturn.retargetWhere(match, el);   // when the invoking row moves
 */

import {
  initialFocusStack,
  push,
  restoreTop,
  retargetWhere,
  remove,
  type FocusStack,
} from "../core/focus-return-stack.ts";

export interface WebFocusReturnOptions {
  doc?: Document;
  /** Fallback when every stored invoker is disconnected. Default: the
   * `[data-ch-focus-fallback]` element, else the main transcript region
   * (`[role="log"]`), else null (caller keeps current focus). */
  fallbackSelector?: string;
}

export interface WebFocusReturn {
  /** Store the current focused element as an overlay invoker. Returns the id. */
  openOverlay(): number;
  /** Close overlay `id`: restore its invoker (with disconnected-skip). */
  closeOverlay(id: number): HTMLElement | null;
  /** When the invoking row relocates (same item, new section), move its entries. */
  retargetWhere(match: (el: HTMLElement) => boolean, newInvoker: HTMLElement): void;
  /** Deliberate focus move (settle -> Undo chip): forget the pending entry. */
  forget(id: number): void;
  /** Inspection hook. */
  state(): FocusStack<HTMLElement>;
  dispose(): void;
}

export function createFocusReturnManager(
  options: WebFocusReturnOptions = {},
): WebFocusReturn {
  const doc = options.doc ?? document;
  let stack: FocusStack<HTMLElement> = initialFocusStack();

  const fallback = (): HTMLElement | null => {
    const selector =
      options.fallbackSelector ?? '[data-ch-focus-fallback], [role="log"]';
    return doc.querySelector<HTMLElement>(selector);
  };

  const focusWithFallback = (el: HTMLElement | null): HTMLElement | null => {
    if (el && el.isConnected) {
      el.focus({ preventScroll: false });
      return el;
    }
    const fb = fallback();
    if (fb && fb.isConnected) {
      fb.focus({ preventScroll: false });
      return fb;
    }
    return null;
  };

  return {
    openOverlay() {
      const invoker =
        (doc.activeElement instanceof HTMLElement ? doc.activeElement : null) ??
        (doc.body as HTMLElement);
      const pushed = push(stack, invoker);
      stack = pushed.state;
      return pushed.id;
    },
    closeOverlay(id) {
      const result = restoreTop(stack, (el) => el.isConnected);
      // If the closed overlay was not the top entry, drop it explicitly and
      // still return the most recent connected invoker.
      stack = remove(result.state, id);
      return focusWithFallback(result.restored);
    },
    retargetWhere(match, newInvoker) {
      stack = retargetWhere(stack, match, newInvoker);
    },
    forget(id) {
      stack = remove(stack, id);
    },
    state() {
      return stack;
    },
    dispose() {
      stack = initialFocusStack();
    },
  };
}
