/**
 * U1 §2 exact announcement strings + dedupe; U1 §4 focus-return rules.
 */
import test from "node:test";
import assert from "node:assert/strict";

import {
  AnnouncementGate,
  connectionMessage,
  threadTransitionMessage,
} from "../src/accessibility/announcements.ts";
import {
  initialFocusReturnState,
  reduceFocusReturn,
} from "../src/accessibility/focusReturn.ts";

const KEY = { environmentId: "env-studio-7f3a", localThreadId: "thread-0001" };

test("exact U1 §2 strings", () => {
  assert.equal(threadTransitionMessage("ready_for_review", "CSV export"), "CSV export is ready for review.");
  assert.equal(threadTransitionMessage("question", "CSV export"), "CSV export asks a question.");
  assert.equal(threadTransitionMessage("approval", "CSV export"), "CSV export needs your approval.");
  assert.equal(threadTransitionMessage("recovery_decision", "CSV export"), "CSV export needs a decision.");
  assert.equal(threadTransitionMessage("working", "CSV export"), "CSV export is working.");
  assert.equal(connectionMessage("connection_lost", null), "Connection lost. Showing the last confirmed state.");
  assert.equal(connectionMessage("reconnected", "Studio PC"), "Connected to Studio PC.");
});

test("one announcement per transition; same kind on the same thread dedupes", () => {
  const gate = new AnnouncementGate();
  const first = gate.threadTransition({ threadKey: KEY, kind: "ready_for_review", threadTitle: "Billing CSV export" });
  assert.equal(first?.message, "Billing CSV export is ready for review.");
  const repeat = gate.threadTransition({ threadKey: KEY, kind: "ready_for_review", threadTitle: "Billing CSV export" });
  assert.equal(repeat, null);
  // A different thread announces its own completion.
  const other = gate.threadTransition({
    threadKey: { environmentId: "env-laptop-2c9d", localThreadId: "thread-0001" },
    kind: "ready_for_review",
    threadTitle: "Docs refresh",
  });
  assert.equal(other?.message, "Docs refresh is ready for review.");
});

test("non-actionable transitions (child completion, parent running) announce nothing", () => {
  const gate = new AnnouncementGate();
  const none = gate.threadTransition({
    threadKey: KEY,
    kind: "ready_for_review",
    threadTitle: "Billing CSV export",
    actionable: false,
  });
  assert.equal(none, null);
});

test("settle announces then focus moves to the Undo chip; undo returns to review actions", () => {
  let focus = reduceFocusReturn(initialFocusReturnState(), {
    type: "settle",
    settlementId: "stl-0010",
  });
  assert.deepEqual(focus.current, { kind: "undo_chip", settlementId: "stl-0010" });
  focus = reduceFocusReturn(focus, { type: "undo", completionId: "comp-root-010" });
  assert.deepEqual(focus.current, { kind: "review_actions", completionId: "comp-root-010" });
});

test("overlay close returns focus to the invoking control; never drops to root", () => {
  let focus = reduceFocusReturn(initialFocusReturnState(), {
    type: "overlay_open",
    overlayId: "model_sheet",
    invokingControlId: "model_chip",
  });
  focus = reduceFocusReturn(focus, { type: "overlay_close", overlayId: "model_sheet" });
  assert.deepEqual(focus.current, { kind: "control", id: "model_chip" });
  // Closing an unknown overlay keeps current focus (never resets to root).
  focus = reduceFocusReturn(focus, { type: "overlay_close", overlayId: "unknown" });
  assert.deepEqual(focus.current, { kind: "control", id: "model_chip" });
});

test("selecting a thread focuses the transcript at the last-read region, not the composer", () => {
  const focus = reduceFocusReturn(initialFocusReturnState(), {
    type: "select_thread",
    lastReadSequence: 5,
  });
  assert.deepEqual(focus.current, { kind: "transcript", anchorSequence: 5 });
});
