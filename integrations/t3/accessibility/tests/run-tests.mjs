/**
 * U1 helper test suite — plain node, no framework, no install.
 *
 * Run from the repo root with Node >= 22.18 on PATH. Set NODE to the executable
 * path when the shell does not expose it under the `node` command:
 *   node integrations/t3/accessibility/tests/run-tests.mjs
 *   node integrations\t3\accessibility\tests\run-tests.mjs
 *
 * Node >= 22.18 / 23.6+ strips the (erasable-only) TypeScript annotations in
 * core/*.ts natively, so this .mjs suite imports the .ts modules directly.
 * Exits 0 when every check passes; 1 on the first failure summary.
 */

import assert from "node:assert/strict";

import {
  renderAnnouncement,
  renderThreadRowLabel,
  renderSectionHeaderLabel,
  renderDiffLine,
  renderModelRowLabel,
  accessibleNames,
  dedupeKeyFor,
} from "../core/strings.ts";
import {
  initialAnnouncerState,
  offer,
  completeAnnounce,
  takeHead,
} from "../core/announcer-policy.ts";
import {
  initialFocusStack,
  push,
  restoreTop,
  retargetWhere,
  remove,
  peekTop,
} from "../core/focus-return-stack.ts";
import {
  distanceFromTail,
  keepReaderAnchored,
  offerJump,
  consumeJump,
  markAtTail,
  notifyReconnect,
  initialJumpOfferState,
  JUMP_OFFER_THRESHOLD_PX,
  RECONNECT_QUIET_MS,
} from "../core/jump-anchoring.ts";
import {
  resolveMotionPreference,
  stateChangeDurationMs,
  opacityFadeMs,
} from "../core/motion-preference.ts";
import {
  effectiveFontScale,
  shouldStackActions,
  STACK_AT_SCALE,
} from "../core/large-type.ts";
import { hitSlopToMin } from "../core/touch-target.ts";

/* --------------------------------------------------------------- tiny runner */

let passed = 0;
const failures = [];

function test(name, fn) {
  try {
    fn();
    passed += 1;
    console.log(`PASS  ${name}`);
  } catch (error) {
    failures.push({ name, error });
    console.log(`FAIL  ${name}`);
    console.log(String(error && error.stack ? error.stack : error));
  }
}

/* ------------------------------------------------------------- 1. strings */

test("strings: ready_for_review exact string (brief example)", () => {
  assert.equal(
    renderAnnouncement({ kind: "ready_for_review", threadTitle: "CSV export" }),
    "CSV export is ready for review.",
  );
});

test("strings: unfocused window includes the host name (V0 open question decision)", () => {
  assert.equal(
    renderAnnouncement(
      {
        kind: "ready_for_review",
        threadTitle: "CSV export",
        hostName: "Studio PC",
      },
      { preferHostContext: true },
    ),
    "CSV export on Studio PC is ready for review.",
  );
  // Focused, or no host name: short form.
  assert.equal(
    renderAnnouncement({ kind: "ready_for_review", threadTitle: "CSV export", hostName: "Studio PC" }),
    "CSV export is ready for review.",
  );
});

test("strings: question / approval / recovery / settled / connection / reconnect", () => {
  assert.equal(renderAnnouncement({ kind: "question", threadTitle: "Import rules" }), "Import rules asks a question.");
  assert.equal(renderAnnouncement({ kind: "approval_needed", threadTitle: "Import rules" }), "Import rules needs your approval.");
  assert.equal(renderAnnouncement({ kind: "recovery_decision", threadTitle: "Import rules" }), "Import rules needs a decision.");
  assert.equal(renderAnnouncement({ kind: "settled", threadTitle: "CSV export" }), "CSV export was settled.");
  assert.equal(
    renderAnnouncement({ kind: "connection_lost", threadTitle: "CSV export" }),
    "Connection lost. Showing the last confirmed state.",
  );
  assert.equal(
    renderAnnouncement({ kind: "connected", threadTitle: "CSV export", hostName: "Studio PC" }),
    "Connected to Studio PC.",
  );
  assert.equal(renderAnnouncement({ kind: "working", threadTitle: "Import rules" }), "Import rules is working.");
});

test("strings: child progress renders empty and is flagged non-actionable", () => {
  assert.equal(renderAnnouncement({ kind: "child_progress", threadTitle: "CSV export" }), "");
});

test("strings: model row with plain-language reason", () => {
  assert.equal(
    renderModelRowLabel({ modelName: "Luna", availability: "unavailable", unavailableReason: "Not available on Studio PC's plan" }),
    "Luna — Not available on Studio PC's plan",
  );
  assert.equal(renderModelRowLabel({ modelName: "Astra", availability: "available" }), "Astra");
});

test("strings: thread row announces as one element", () => {
  assert.equal(
    renderThreadRowLabel({ title: "CSV export", reason: "Ready for review", host: "Studio PC", section: "Needs attention" }),
    "CSV export, Ready for review, Studio PC, Needs attention",
  );
});

test("strings: section header announces count and state", () => {
  assert.equal(
    renderSectionHeaderLabel({ name: "Working", count: 3, expanded: false }),
    "Working, 3 collapsed",
  );
});

test("strings: diff lines announce sign first", () => {
  assert.equal(renderDiffLine("added", "total += tax"), "Added: total += tax");
  assert.equal(renderDiffLine("removed", "legacy import"), "Removed: legacy import");
  assert.equal(renderDiffLine("context", "function main()"), "function main()");
});

test("strings: accessible name table has the icon-only controls", () => {
  assert.equal(accessibleNames.send, "Send");
  assert.equal(accessibleNames.stop, "Stop");
  assert.equal(accessibleNames.jumpToLatest, "Jump to latest");
  assert.equal(accessibleNames.appearance(true), "Switch to dark theme");
});

/* --------------------------------------------- 2. announcer dedupe + queue */

const ev = (kind, title, extra = {}) => ({ kind, threadTitle: title, ...extra });

test("announcer: same kind+thread twice inside the window announces once", () => {
  let state = initialAnnouncerState();
  const first = offer(state, ev("ready_for_review", "CSV export"), 0);
  assert.equal(first.action.type, "speak");
  state = completeAnnounce(first.state, first.action.key, 0);
  const second = offer(state, ev("ready_for_review", "CSV export"), 100);
  assert.equal(second.action.type, "ignore");
  assert.equal(second.action.reason, "deduped");
});

test("announcer: same kind+thread after the window expires announces again", () => {
  let state = initialAnnouncerState();
  const first = offer(state, ev("ready_for_review", "CSV export"), 0);
  assert.equal(first.action.type, "speak");
  state = completeAnnounce(first.state, first.action.key, 0);
  const second = offer(state, ev("ready_for_review", "CSV export"), 5001);
  assert.equal(second.action.type, "speak", "new completion after window speaks again");
});

test("announcer: different threads both announce (sequential, 300 ms apart)", () => {
  const policy = {};
  let state = initialAnnouncerState();
  const a = offer(state, ev("ready_for_review", "Thread A"), 0, policy);
  assert.equal(a.action.type, "speak");
  state = completeAnnounce(a.state, a.action.key, 0);
  const b = offer(state, ev("ready_for_review", "Thread B"), 0, policy);
  assert.equal(b.action.type, "queued", "second event inside the gap is queued, never merged");
  state = b.state;
  const early = takeHead(state, 299, policy);
  assert.equal(early.text, null);
  assert.equal(early.waitMs, 1);
  const due = takeHead(early.state, 300, policy);
  assert.equal(due.text, "Thread B is ready for review.");
  assert.equal(due.key, dedupeKeyFor(ev("ready_for_review", "Thread B")));
});

test("announcer: child progress never announces", () => {
  const result = offer(initialAnnouncerState(), ev("child_progress", "CSV export"), 0);
  assert.equal(result.action.type, "ignore");
  assert.equal(result.action.reason, "non_actionable");
});

test("announcer: overflow drops the lowest priority, keeps decisions", () => {
  let state = initialAnnouncerState();
  const a = offer(state, ev("ready_for_review", "Thread A"), 0);
  assert.equal(a.action.type, "speak");
  state = completeAnnounce(a.state, a.action.key, 0);
  // Three rapid events at t=0 -> queued (gap not satisfied).
  state = offer(state, ev("settled", "Thread S1"), 0).state;
  state = offer(state, ev("settled", "Thread S2"), 0).state;
  const q3 = offer(state, ev("settled", "Thread S3"), 0);
  assert.equal(q3.action.type, "queued");
  state = q3.state;
  assert.equal(state.queue.length, 3);
  // A decision (priority 3) arrives with the queue full: drops a priority-1 entry.
  const decision = offer(state, ev("approval_needed", "Thread D"), 0);
  assert.equal(decision.action.type, "queued");
  assert.equal(decision.state.queue.length, 3);
  assert.ok(!decision.state.queue.some((entry) => entry.text === "Thread S1 was settled."),
    "lowest priority (oldest settled) dropped");
  assert.ok(decision.state.queue.some((entry) => entry.text === "Thread D needs your approval."));
  // A priority-1 event when full of priority>=1: dropped as overflow.
  const dropped = offer(decision.state, ev("working", "Thread W"), 0);
  assert.equal(dropped.action.type, "ignore");
  assert.equal(dropped.action.reason, "dropped_overflow");
});

test("announcer: queued key also suppresses duplicates while pending", () => {
  let state = initialAnnouncerState();
  const a = offer(state, ev("ready_for_review", "Thread A"), 0);
  state = completeAnnounce(a.state, a.action.key, 0);
  state = offer(state, ev("ready_for_review", "Thread B"), 0).state;
  const dup = offer(state, ev("ready_for_review", "Thread B"), 10);
  assert.equal(dup.action.type, "ignore");
  assert.equal(dup.action.reason, "deduped");
});

/* ----------------------------------------------------- 3. focus-return stack */

test("focus-return: LIFO restore order", () => {
  let stack = initialFocusStack();
  const a = push(stack, "invoker-A");
  stack = a.state;
  const b = push(stack, "invoker-B");
  stack = b.state;
  const r1 = restoreTop(stack, () => true);
  assert.equal(r1.restored, "invoker-B");
  const r2 = restoreTop(r1.state, () => true);
  assert.equal(r2.restored, "invoker-A");
  const r3 = restoreTop(r2.state, () => true);
  assert.equal(r3.restored, null);
  assert.equal(r3.restoredId, null);
});

test("focus-return: disconnected invoker is skipped, restore falls through", () => {
  let stack = initialFocusStack();
  stack = push(stack, "connected-a").state;
  stack = push(stack, "disconnected-row").state;
  const result = restoreTop(stack, (invoker) => invoker !== "disconnected-row");
  assert.equal(result.restored, "connected-a");
  assert.equal(result.skippedDisconnected, 1);
});

test("focus-return: retargetWhere relocates entries when a row moves", () => {
  let stack = initialFocusStack();
  stack = push(stack, { id: "row-7", section: "working" }).state;
  stack = push(stack, "chip").state;
  stack = retargetWhere(stack, (invoker) => typeof invoker === "object" && invoker.id === "row-7", {
    id: "row-7",
    section: "needs_attention",
  });
  const first = restoreTop(stack, () => true);
  assert.equal(first.restored, "chip", "top entry consumed first");
  assert.equal(first.restoredId, 2);
  const second = restoreTop(first.state, () => true);
  assert.equal(second.restored.section, "needs_attention", "retargeted row restored second");
  assert.equal(second.restoredId, 1);
});

test("focus-return: remove forgets an entry without restoring", () => {
  let stack = initialFocusStack();
  stack = push(stack, "A").state;
  stack = push(stack, "B").state;
  stack = remove(stack, 2);
  const result = restoreTop(stack, () => true);
  assert.equal(result.restored, "A");
  assert.equal(peekTop(result.state, () => true), null, "stack empty after the last restore");
});

/* ------------------------------------------------ 4. jump-to-latest anchor */

test("jump: distanceFromTail math", () => {
  assert.equal(distanceFromTail({ scrollTop: 0, viewportHeight: 600, contentHeight: 3000 }), 2400);
  assert.equal(distanceFromTail({ scrollTop: 2400, viewportHeight: 600, contentHeight: 3000 }), 0);
  assert.equal(distanceFromTail({ scrollTop: 5000, viewportHeight: 600, contentHeight: 3000 }), 0, "clamped at 0");
});

test("jump: offer only beyond 240 px with unseen output", () => {
  const state = initialJumpOfferState();
  const below = offerJump(state, { now: 0, distanceFromTailPx: 100, unseenOutput: true });
  assert.equal(below.offered, false);
  assert.equal(below.suppressedReason, "below_threshold");
  const above = offerJump(state, { now: 0, distanceFromTailPx: 241, unseenOutput: true });
  assert.equal(above.offerBecameVisible, true);
  assert.equal(above.offered, true);
  assert.equal(JUMP_OFFER_THRESHOLD_PX, 240);
});

test("jump: repeated offers within one burst do not re-fire", () => {
  let state = initialJumpOfferState();
  const first = offerJump(state, { now: 0, distanceFromTailPx: 800, unseenOutput: true });
  assert.equal(first.offerBecameVisible, true);
  const again = offerJump(first.state, { now: 100, distanceFromTailPx: 900, unseenOutput: true });
  assert.equal(again.offered, true);
  assert.equal(again.offerBecameVisible, false, "same burst: no re-offer");
  assert.equal(again.suppressedReason, "burst_open");
});

test("jump: burst ends after quiet period and offers again", () => {
  let state = initialJumpOfferState();
  state = offerJump(state, { now: 0, distanceFromTailPx: 800, unseenOutput: true }).state;
  const later = offerJump(state, { now: 4001, distanceFromTailPx: 850, unseenOutput: true });
  assert.equal(later.offerBecameVisible, true, "quiet > 4000 ms ends the burst");
});

test("jump: consuming the jump or returning to tail resets the offer", () => {
  let state = initialJumpOfferState();
  state = offerJump(state, { now: 0, distanceFromTailPx: 800, unseenOutput: true }).state;
  state = consumeJump(state, 10);
  assert.equal(state.offered, false);
  const after = offerJump(state, { now: 20, distanceFromTailPx: 400, unseenOutput: true });
  assert.equal(after.offerBecameVisible, true);
  state = after.state;
  state = markAtTail(state, 30);
  assert.equal(state.offered, false);
});

test("jump: reconnect suppresses re-offers inside the quiet window", () => {
  let state = initialJumpOfferState();
  state = offerJump(state, { now: 0, distanceFromTailPx: 800, unseenOutput: true }).state;
  state = consumeJump(state, 10);
  state = notifyReconnect(state, 20);
  const during = offerJump(state, { now: 20 + RECONNECT_QUIET_MS - 1, distanceFromTailPx: 700, unseenOutput: true });
  assert.equal(during.offerBecameVisible, false);
  assert.equal(during.suppressedReason, "reconnect_quiet");
  const after = offerJump(during.state, { now: 20 + RECONNECT_QUIET_MS + 1, distanceFromTailPx: 700, unseenOutput: true });
  assert.equal(after.offerBecameVisible, true);
});

test("jump: reader anchoring shifts the viewport by content inserted above", () => {
  const reading = keepReaderAnchored({ viewportTop: 1200, insertedAbovePx: 240, pinnedToTail: false });
  assert.equal(reading.newViewportTop, 1440, "paragraph stays visually still");
  assert.equal(reading.adjusted, true);
  const pinned = keepReaderAnchored({ viewportTop: 1200, insertedAbovePx: 240, pinnedToTail: true });
  assert.equal(pinned.adjusted, false, "tail-stick mode is not anchor-corrected");
  const below = keepReaderAnchored({ viewportTop: 1200, insertedAbovePx: 0, pinnedToTail: false });
  assert.equal(below.newViewportTop, 1200, "content inserted below moves nothing");
});

/* --------------------------------------------------- 5. reduced motion */

test("motion: explicit user setting wins over the system", () => {
  assert.deepEqual(resolveMotionPreference("reduce", false), { reduceMotion: true, source: "user" });
  assert.deepEqual(resolveMotionPreference("no_preference", true), { reduceMotion: false, source: "user" });
});

test("motion: no explicit setting follows the system", () => {
  assert.deepEqual(resolveMotionPreference(null, true), { reduceMotion: true, source: "system" });
  assert.deepEqual(resolveMotionPreference(undefined, false), { reduceMotion: false, source: "system" });
});

test("motion: unknown values fall back to system", () => {
  assert.deepEqual(resolveMotionPreference("yes", true), { reduceMotion: true, source: "system" });
});

test("motion: durations collapse to 0 under reduced motion; fade capped at 120 ms", () => {
  assert.equal(stateChangeDurationMs(280, true), 0);
  assert.equal(stateChangeDurationMs(280, false), 280);
  assert.equal(opacityFadeMs(true), 0);
  assert.equal(opacityFadeMs(false, 400), 120, "fade is capped at 120 ms even without reduce");
});

/* ------------------------------------------------------ 6. large type */

test("large-type: effective scale from root font size", () => {
  assert.equal(effectiveFontScale(32), 2);
  assert.equal(effectiveFontScale(20), 1.25);
  assert.equal(effectiveFontScale(0), 1, "invalid input falls back to 1");
});

test("large-type: 200% always stacks the action buttons", () => {
  const decision = shouldStackActions({ fontScale: 2.0, rowWidthPx: 300, containerWidthPx: 1000 });
  assert.equal(decision.stacked, true);
  assert.equal(decision.reason, "scale_200");
  assert.equal(STACK_AT_SCALE, 2.0);
});

test("large-type: below 200% stacks only on measured overflow", () => {
  const fits = shouldStackActions({ fontScale: 1.25, rowWidthPx: 300, containerWidthPx: 500 });
  assert.equal(fits.stacked, false);
  assert.equal(fits.reason, "fits");
  const overflow = shouldStackActions({ fontScale: 1.25, rowWidthPx: 300, containerWidthPx: 340 });
  assert.equal(overflow.stacked, true);
  assert.equal(overflow.reason, "overflow");
  const padded = shouldStackActions({ fontScale: 1.25, rowWidthPx: 300, containerWidthPx: 380, horizontalPaddingPx: 20 });
  assert.equal(padded.stacked, true, "padding is subtracted before the fit check");
});

/* ------------------------------------------------------ 7. touch targets */

test("touch-target: 40 dp control gets 4 dp per-side slop", () => {
  const result = hitSlopToMin({ width: 40, height: 40 }, 48);
  assert.equal(result.hitSlop.left, 4);
  assert.equal(result.hitSlop.top, 4);
  assert.equal(result.alreadyCompliant, false);
});

test("touch-target: compliant control gets no slop", () => {
  const result = hitSlopToMin({ width: 48, height: 48 }, 48);
  assert.equal(result.hitSlop.left, 0);
  assert.equal(result.alreadyCompliant, true);
});

test("touch-target: wide short control only gets vertical slop", () => {
  const result = hitSlopToMin({ width: 100, height: 32 }, 48);
  assert.equal(result.hitSlop.left, 0);
  assert.equal(result.hitSlop.top, 8);
});

test("touch-target: unmeasured dimensions yield zero slop until remeasured", () => {
  const result = hitSlopToMin({}, 48);
  assert.equal(result.hitSlop.top, 0);
  assert.equal(result.hitSlop.left, 0);
});

/* ------------------------------------------------------------------- end */

console.log("----------------------------------------------------------------");
console.log(`${passed} passed, ${failures.length} failed`);
if (failures.length > 0) {
  process.exitCode = 1;
}
