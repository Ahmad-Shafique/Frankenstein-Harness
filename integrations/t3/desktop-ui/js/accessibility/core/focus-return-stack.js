/**
 * U1 focus-return stack — pure core.
 *
 * Implements references-u1.md section 4: an overlay (model sheet, drawer,
 * popover) that is dismissed returns focus to the control that invoked it.
 * Stacks nest (drawer -> popover -> menu), so this is a LIFO of invokers.
 *
 * The core is written over an opaque `Invoker` token so it is testable
 * without a DOM. The web adapter stores real Elements and supplies
 * `isConnected` as the liveness predicate; the native adapter stores refs
 * and supplies `isMounted`.
 *
 * Rules covered:
 *  - close top overlay -> restore its invoker (most recent first),
 *  - an invoker removed by a transition (row moved) is skipped; restore
 *    falls through to the nearest still-connected entry,
 *  - `retarget` moves queued entries to an element's new location
 *    ("component under focus removed by a transition -> focus the row's
 *    new location"),
 *  - focus is never silently dropped: if every entry is disconnected the
 *    adapter receives `restored: null` and applies the documented fallback
 *    (transcript region), never document body.
 *
 * Pure module: no imports, no DOM.
 */
export function initialFocusStack() {
    return { entries: [], nextId: 1 };
}
/** An overlay opened; remember its invoker. */
export function push(state, invoker) {
    const id = state.nextId;
    return {
        state: { entries: [...state.entries, { id, invoker }], nextId: id + 1 },
        id,
    };
}
/** Replace the invoker of an existing entry (e.g. the invoking chip moved). */
export function retarget(state, id, invoker) {
    return {
        ...state,
        entries: state.entries.map((entry) => entry.id === id ? { ...entry, invoker } : entry),
    };
}
/** Replace every entry whose invoker matches `match` with `newInvoker`.
 * Used when the invoking row re-locates (same item, new section). */
export function retargetWhere(state, match, newInvoker) {
    return {
        ...state,
        entries: state.entries.map((entry) => match(entry.invoker) ? { ...entry, invoker: newInvoker } : entry),
    };
}
/** Forget one entry without restoring (overlay dismissed programmatically
 * while focus was moved deliberately, e.g. settle -> Undo chip). */
export function remove(state, id) {
    return {
        ...state,
        entries: state.entries.filter((entry) => entry.id !== id),
    };
}
/**
 * Pop the most recent entry whose invoker is still connected.
 * Entries with disconnected invokers are dropped as they are encountered.
 */
export function restoreTop(state, isConnected) {
    const entries = state.entries.slice();
    let skipped = 0;
    while (entries.length > 0) {
        const top = entries[entries.length - 1];
        entries.pop();
        if (isConnected(top.invoker)) {
            return {
                state: { entries, nextId: state.nextId },
                restored: top.invoker,
                restoredId: top.id,
                skippedDisconnected: skipped,
            };
        }
        skipped += 1;
    }
    return {
        state: { entries, nextId: state.nextId },
        restored: null,
        restoredId: null,
        skippedDisconnected: skipped,
    };
}
/** Peek without consuming (adapter wants to know where focus would go). */
export function peekTop(state, isConnected) {
    for (let i = state.entries.length - 1; i >= 0; i--) {
        const entry = state.entries[i];
        if (isConnected(entry.invoker))
            return entry.invoker;
    }
    return null;
}
