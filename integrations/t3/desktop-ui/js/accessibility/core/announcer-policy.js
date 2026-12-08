/**
 * U1 announcer policy — pure, injectable-clock state machine.
 *
 * Implements references-u1.md section 2:
 *  - one announcement per actionable transition (dedupe window per kind+thread),
 *  - child progress never announces,
 *  - near-simultaneous events are delivered SEQUENTIALLY, never merged
 *    (U1 decision on V0 open question #2), spaced by `queueGapMs`,
 *  - when the queue overflows, the LOWEST priority entry is dropped;
 *    a higher-priority new event replaces lower-priority queued ones,
 *  - the spoken entry is recorded so a duplicate arriving later inside the
 *    dedupe window is still suppressed.
 *
 * Adapters (web/announcer.ts, native/announcer.ts) own the actual delivery
 * (live region / AccessibilityInfo) and the timers; every decision is made
 * here so tests can drive virtual time.
 *
 * Pure module: no imports, no DOM, no React Native, no timers of its own.
 */
import { announcementPriority, dedupeKeyFor, isActionable, renderAnnouncement, } from "./strings.js";
export function resolveAnnouncerOptions(options = {}) {
    return {
        dedupeWindowMs: options.dedupeWindowMs ?? 5000,
        queueGapMs: options.queueGapMs ?? 300,
        maxQueue: options.maxQueue ?? 3,
    };
}
export function initialAnnouncerState() {
    return { queue: [], spoken: [], lastSpokenAt: Number.NEGATIVE_INFINITY };
}
function pruneSpoken(state, now, windowMs) {
    if (state.spoken.length > 0) {
        state.spoken = state.spoken.filter((s) => now - s.at < windowMs);
    }
}
function isQueued(state, key) {
    return state.queue.some((entry) => entry.key === key);
}
function hasSpokenRecently(state, key, now, windowMs) {
    return state.spoken.some((s) => s.key === key && now - s.at < windowMs);
}
/**
 * Offer one event at virtual time `now`.
 * Never mutates the input state; returns the next state.
 */
export function offer(state, event, now, options = {}, render = {}) {
    const opts = resolveAnnouncerOptions(options);
    if (!isActionable(event.kind)) {
        return { state, action: { type: "ignore", reason: "non_actionable" } };
    }
    const next = {
        queue: state.queue.slice(),
        spoken: state.spoken.slice(),
        lastSpokenAt: state.lastSpokenAt,
    };
    pruneSpoken(next, now, opts.dedupeWindowMs);
    const key = dedupeKeyFor(event);
    if (hasSpokenRecently(next, key, now, opts.dedupeWindowMs) || isQueued(next, key)) {
        return { state: next, action: { type: "ignore", reason: "deduped" } };
    }
    const text = renderAnnouncement(event, render);
    const priority = announcementPriority(event);
    // Speak immediately when idle (nothing queued and the gap is satisfied).
    const gapSatisfied = next.queue.length === 0 && now - next.lastSpokenAt >= opts.queueGapMs;
    if (gapSatisfied) {
        return { state: next, action: { type: "speak", text, key } };
    }
    // Queue (with priority-based overflow policy).
    if (next.queue.length >= opts.maxQueue) {
        let lowestIndex = 0;
        for (let i = 1; i < next.queue.length; i++) {
            if (next.queue[i].priority < next.queue[lowestIndex].priority) {
                lowestIndex = i;
            }
        }
        const lowest = next.queue[lowestIndex];
        if (priority > lowest.priority) {
            next.queue.splice(lowestIndex, 1); // drop lowest priority, take new
            next.queue.push({ key, text, priority, enqueuedAt: now });
            return { state: next, action: { type: "queued" } };
        }
        return { state: next, action: { type: "ignore", reason: "dropped_overflow" } };
    }
    next.queue.push({ key, text, priority, enqueuedAt: now });
    return { state: next, action: { type: "queued" } };
}
/**
 * Record that the entry with `key` was just spoken at time `now`.
 * Called by the adapter immediately after delivering text (speak-now path).
 */
export function completeAnnounce(state, key, now) {
    return {
        queue: state.queue.slice(),
        spoken: [...state.spoken, { key, at: now }],
        lastSpokenAt: now,
    };
}
/**
 * Ask for the next queued entry. Due when `now - lastSpokenAt >= queueGapMs`.
 * The adapter polls/loops on `waitMs` with its timer of choice.
 */
export function takeHead(state, now, options = {}) {
    const opts = resolveAnnouncerOptions(options);
    if (state.queue.length === 0) {
        return { state, text: null, key: null, waitMs: null };
    }
    const waitMs = Math.max(0, opts.queueGapMs - (now - state.lastSpokenAt));
    if (waitMs > 0) {
        return { state, text: null, key: null, waitMs };
    }
    const next = {
        queue: state.queue.slice(),
        spoken: state.spoken.slice(),
        lastSpokenAt: state.lastSpokenAt,
    };
    const head = next.queue.shift();
    if (!head) {
        return { state: next, text: null, key: null, waitMs: null };
    }
    // Record spoken immediately here so adapters with no separate callback stay
    // correct; the speak-now path uses completeAnnounce after delivery.
    next.spoken = [...next.spoken, { key: head.key, at: now }];
    next.lastSpokenAt = now;
    return { state: next, text: head.text, key: head.key, waitMs: 0 };
}
