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
import { initialFocusStack, push, restoreTop, retargetWhere, remove, } from "../core/focus-return-stack.js";
export function createFocusReturnManager(options = {}) {
    const doc = options.doc ?? document;
    let stack = initialFocusStack();
    const fallback = () => {
        const selector = options.fallbackSelector ?? '[data-ch-focus-fallback], [role="log"]';
        return doc.querySelector(selector);
    };
    const focusWithFallback = (el) => {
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
            const invoker = (doc.activeElement instanceof HTMLElement ? doc.activeElement : null) ??
                doc.body;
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
