/**
 * REQUIRED DEMONSTRATION: recovery after background / keyboard dismissal.
 * The draft + reading position state machine restores both after:
 * keyboard dismissal → typing → background → resume, model sheet open/close,
 * process-death snapshot reload, and a transport replay that must NOT advance reading.
 */
import test from "node:test";
import assert from "node:assert/strict";

import {
  draftFor,
  initialDraftStoreState,
  readPositionFor,
  reduceDraftStore,
} from "../src/model/draftStore.ts";
import {
  advanceReadPosition,
  readPositionAfterReplay,
  sinceYouLastLooked,
} from "../src/model/readPosition.ts";
import type { ReadPosition } from "../src/contract/types.ts";

const THREAD = { environmentId: "env-studio-7f3a", localThreadId: "thread-0001" };
const NOW = "2026-12-04T14:00:00.000Z";

const readPosition: ReadPosition = {
  accountId: "acct-owner-001",
  threadKey: THREAD,
  lastReadEventSequence: 5,
  unseenAnchorSequence: 6,
  updatedAt: NOW,
};

test("keyboard dismissal preserves the draft and reading position", () => {
  let state = reduceDraftStore(initialDraftStoreState(), {
    type: "edit",
    threadKey: THREAD,
    text: "Looks good, but add the currency column",
    now: NOW,
  });
  state = reduceDraftStore(state, { type: "keyboard_dismiss", now: NOW });
  assert.equal(state.lifecycle, "keyboard_dismissed");
  assert.equal(draftFor(state, THREAD)?.text, "Looks good, but add the currency column");
  assert.equal(state.focusReturnTarget, "composer");
  // Reading position stored separately is untouched.
  state = reduceDraftStore(state, { type: "save_read_position", threadKey: THREAD, readPosition });
  assert.equal(readPositionFor(state, THREAD)?.lastReadEventSequence, 5);
});

test("background → foreground restores draft + reading position (no loss)", () => {
  let state = reduceDraftStore(initialDraftStoreState(), {
    type: "edit",
    threadKey: THREAD,
    text: "Approve with a note about row 42",
    now: NOW,
    selectedModelId: "codex-standard",
  });
  state = reduceDraftStore(state, { type: "save_read_position", threadKey: THREAD, readPosition });
  state = reduceDraftStore(state, { type: "background", now: NOW });
  assert.equal(state.lifecycle, "backgrounded");
  // Simulate process death: persistence rehydrates the snapshot on relaunch.
  state = reduceDraftStore(state, {
    type: "persist_snapshot_loaded",
    drafts: state.drafts,
    readPositions: state.readPositions,
    now: NOW,
  });
  state = reduceDraftStore(state, { type: "foreground", now: NOW });
  const draft = draftFor(state, THREAD);
  assert.equal(draft?.text, "Approve with a note about row 42");
  assert.equal(draft?.selectedModelId, "codex-standard");
  assert.equal(readPositionFor(state, THREAD)?.unseenAnchorSequence, 6);
  assert.equal(state.lifecycle, "editing");
});

test("model sheet open/close never clears the draft (selection keeps draft per capabilities.active)", () => {
  let state = reduceDraftStore(initialDraftStoreState(), {
    type: "edit",
    threadKey: THREAD,
    text: "Please re-run for region EMEA",
    now: NOW,
  });
  state = reduceDraftStore(state, {
    type: "overlay_open",
    overlay: "model_sheet",
    invokingTarget: "model_chip",
    now: NOW,
  });
  assert.equal(state.lifecycle, "overlay_open");
  state = reduceDraftStore(state, { type: "overlay_close", now: NOW });
  assert.equal(draftFor(state, THREAD)?.text, "Please re-run for region EMEA");
  assert.equal(state.lifecycle, "editing");
});

test("only an accepted send clears the draft", () => {
  let state = reduceDraftStore(initialDraftStoreState(), {
    type: "edit",
    threadKey: THREAD,
    text: "Ship it",
    now: NOW,
  });
  state = reduceDraftStore(state, { type: "send_accepted", threadKey: THREAD, now: NOW });
  assert.equal(draftFor(state, THREAD), null);
  // Another thread's draft is untouched by this thread's send.
  const other = { environmentId: "env-laptop-2c9d", localThreadId: "thread-0001" };
  state = reduceDraftStore(state, { type: "edit", threadKey: other, text: "different thread", now: NOW });
  state = reduceDraftStore(state, { type: "send_accepted", threadKey: THREAD, now: NOW });
  assert.equal(draftFor(state, other)?.text, "different thread");
});

test("transport replay never advances the read position (cursor.active invariant)", () => {
  const freshEvents = [{ sequence: 6 }, { sequence: 7 }, { sequence: 8 }, { sequence: 9 }];
  const after = readPositionAfterReplay(readPosition, freshEvents);
  assert.equal(after.lastReadEventSequence, 5);
  assert.equal(after.unseenAnchorSequence, 6);
});

test("since-you-last-looked divider sits before the first unseen event and clears at the anchor", () => {
  const items = [
    { sequence: 4, kind: "event" as const, summary: "Aggregating", completionId: null, isRootCompletion: false },
    { sequence: 6, kind: "completion" as const, summary: "Export finished", completionId: "comp-0001", isRootCompletion: true },
    { sequence: 9, kind: "event" as const, summary: "Tail", completionId: null, isRootCompletion: false },
  ];
  assert.equal(sinceYouLastLooked(readPosition, items).beforeSequence, 6);
  // Reading to the anchor clears the anchor; reading before it does not.
  const atAnchor = advanceReadPosition(readPosition, 6, NOW);
  assert.equal(atAnchor.unseenAnchorSequence, null);
  const beforeAnchor = advanceReadPosition(readPosition, 5, NOW);
  assert.equal(beforeAnchor.unseenAnchorSequence, 6);
  // Reading past the divider preserves pending review implicitly: read position is
  // independent state from review (see reviewProjection tests).
});
