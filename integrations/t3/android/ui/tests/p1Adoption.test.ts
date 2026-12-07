/**
 * P1 adoption checks: three independent preferences (fail-closed store, opt-in defaults,
 * re-register hook) and deep-link tap routing (auth gate, refusal, inbox fallback, anchor
 * preserved).
 */
import test from "node:test";
import assert from "node:assert/strict";

import { createInMemoryPersistence } from "../../notifications/core/preferences.ts";
import type { RegistryLookupResult } from "../../notifications/core/deep-link.ts";
import {
  createNotificationPreferencesModel,
} from "../src/model/notificationPreferences.ts";
import { resolveTapNavigation } from "../src/model/notificationTap.ts";
import type { ReadPosition } from "../src/contract/types.ts";
import type { TranscriptItem } from "../src/model/readPosition.ts";

const ACCOUNT = "acct-owner-001";
const DEVICE = "device-pixel-9";

test("preferences: opt-in defaults (all OFF, preview ON) and independent toggles", () => {
  const model = createNotificationPreferencesModel({
    persistence: createInMemoryPersistence(),
    accountId: ACCOUNT,
    deviceId: DEVICE,
  });
  const initial = model.get();
  assert.deepEqual(initial, {
    questionsEnabled: false,
    approvalsEnabled: false,
    completedWorkEnabled: false,
    genericLockScreenPreview: true,
  });
  model.toggle("approval", true);
  assert.equal(model.isEnabled("approval"), true);
  assert.equal(model.isEnabled("question"), false);
  assert.equal(model.isEnabled("completed_work"), false);
  model.toggle("completed_work", true);
  assert.equal(model.isEnabled("completed_work"), true);
  assert.equal(model.isEnabled("approval"), true, "approval toggle unaffected");
  // Recovery decisions ride the approval preference (P1 decision).
  model.toggle("approval", false);
  assert.equal(model.isEnabled("approval"), false);
});

test("preferences: changes persist and fire the re-register hook", () => {
  const persistence = createInMemoryPersistence();
  const registered: string[] = [];
  const model = createNotificationPreferencesModel({
    persistence,
    accountId: ACCOUNT,
    deviceId: DEVICE,
    onPreferenceChanged: (prefs) => registered.push(JSON.stringify(prefs)),
  });
  model.toggle("question", true);
  assert.equal(registered.length, 1);
  // A NEW model over the SAME persistence restores the stored state (durability).
  const reopened = createNotificationPreferencesModel({
    persistence,
    accountId: ACCOUNT,
    deviceId: DEVICE,
  });
  assert.equal(reopened.isEnabled("question"), true);
});

test("preferences: corrupt store falls back to safe defaults (fail-closed)", () => {
  const model = createNotificationPreferencesModel({
    persistence: createInMemoryPersistence({
      [`${ACCOUNT}/${DEVICE}`]: "{not json",
    }),
    accountId: ACCOUNT,
    deviceId: DEVICE,
  });
  assert.equal(model.isEnabled("question"), false);
  assert.equal(model.get().genericLockScreenPreview, true);
});

// ---- tap routing ----

const READ_POSITION: ReadPosition = {
  accountId: ACCOUNT,
  threadKey: { environmentId: "env-studio-7f3a", localThreadId: "thread-0001" },
  lastReadEventSequence: 5,
  unseenAnchorSequence: 6,
  updatedAt: "2026-12-04T14:00:00.000Z",
};

const URI = "customharness://thread/env-studio-7f3a/thread-0001?decision=dec-0101";

const SPARSE_TRANSCRIPT: readonly TranscriptItem[] = [
  { sequence: 4, kind: "event", summary: "read", completionId: null, isRootCompletion: false },
  { sequence: 9, kind: "decision", summary: "first unseen", completionId: null, isRootCompletion: false },
  { sequence: 15, kind: "event", summary: "later unseen", completionId: null, isRootCompletion: false },
];

function lookup(overrides: Partial<RegistryLookupResult>): RegistryLookupResult {
  return {
    found: true,
    denialReasonCode: null,
    listing: {
      connectionStatus: "online",
      lastConfirmedAt: "2026-12-04T14:00:00.000Z",
      lastStateConfirmed: true,
    },
    threadState: {
      group: "needs_attention",
      pendingDecisionIds: ["dec-0101"],
      latestCompletionId: null,
      reviewedCompletionId: null,
      currentSequence: 30,
    },
    viewerStatus: "active",
    ...overrides,
  };
}

test("tap: signed-in + active viewer opens the thread at the unseen anchor (anchor preserved)", () => {
  const intent = resolveTapNavigation({
    uri: URI,
    session: { signedInAccountId: ACCOUNT, viewerTokenId: "vtok-400d" },
    lookup: () => lookup({}),
    readPosition: READ_POSITION,
    screenThreadKey: READ_POSITION.threadKey,
    transcriptItems: SPARSE_TRANSCRIPT,
  });
  assert.equal(intent.kind, "open_thread");
  if (intent.kind === "open_thread") {
    assert.equal(intent.anchorSequence, 6, "unseen anchor is the landing point");
    assert.equal(intent.staleTarget, false);
    assert.equal(intent.lastStateConfirmed, true);
  }
});

test("tap: derives first unseen from current transcript", () => {
  const readPosition: ReadPosition = {
    ...READ_POSITION,
    lastReadEventSequence: 4,
    unseenAnchorSequence: null,
  };
  const intent = resolveTapNavigation({
    uri: "customharness://thread/env-studio-7f3a/thread-0001?decision=dec-old",
    session: { signedInAccountId: ACCOUNT, viewerTokenId: "vtok-400d" },
    lookup: () => lookup({}),
    readPosition,
    screenThreadKey: readPosition.threadKey,
    transcriptItems: SPARSE_TRANSCRIPT,
  });

  assert.equal(intent.kind, "open_thread");
  if (intent.kind === "open_thread") {
    assert.equal(intent.anchorSequence, 9, "land on sequence 9, the first unseen transcript item");
    assert.equal(intent.staleTarget, true);
  }
});

test("tap: uses the resolved target tail when local transcript items are unavailable", () => {
  const readPosition: ReadPosition = {
    ...READ_POSITION,
    lastReadEventSequence: 4,
    unseenAnchorSequence: null,
  };
  const intent = resolveTapNavigation({
    uri: URI,
    session: { signedInAccountId: ACCOUNT, viewerTokenId: "vtok-400d" },
    lookup: () => lookup({}),
    readPosition,
    screenThreadKey: readPosition.threadKey,
    transcriptItems: null,
  });

  assert.equal(intent.kind, "open_thread");
  if (intent.kind === "open_thread") {
    assert.equal(intent.anchorSequence, 30, "registry currentSequence is the resolved thread tail");
  }
});

test("tap: preserves an explicit unseen anchor without local transcript items", () => {
  const intent = resolveTapNavigation({
    uri: URI,
    session: { signedInAccountId: ACCOUNT, viewerTokenId: "vtok-400d" },
    lookup: () => lookup({}),
    readPosition: READ_POSITION,
    screenThreadKey: READ_POSITION.threadKey,
    transcriptItems: null,
  });

  assert.equal(intent.kind, "open_thread");
  if (intent.kind === "open_thread") {
    assert.equal(intent.anchorSequence, 6, "an explicit R1 unseen anchor takes precedence over the target tail");
  }
});

test("tap: ignores selected screen state when another host shares the local thread ID", () => {
  const selectedThreadKey = { environmentId: "env-other-host", localThreadId: "thread-0001" };
  const selectedReadPosition: ReadPosition = {
    ...READ_POSITION,
    threadKey: selectedThreadKey,
    lastReadEventSequence: 4,
    unseenAnchorSequence: 6,
  };
  const intent = resolveTapNavigation({
    uri: URI,
    session: { signedInAccountId: ACCOUNT, viewerTokenId: "vtok-400d" },
    lookup: () => lookup({}),
    readPosition: selectedReadPosition,
    screenThreadKey: selectedThreadKey,
    transcriptItems: SPARSE_TRANSCRIPT,
  });

  assert.equal(intent.kind, "open_thread");
  if (intent.kind === "open_thread") {
    assert.equal(intent.anchorSequence, 30, "neither the selected anchor nor its transcript belongs to the target host");
  }
});

test("tap: keeps the original read position while resolving current state", () => {
  const readPosition: ReadPosition = {
    ...READ_POSITION,
    lastReadEventSequence: 4,
    unseenAnchorSequence: null,
  };
  const intent = resolveTapNavigation({
    uri: "customharness://thread/env-studio-7f3a/thread-0001?decision=dec-old",
    session: { signedInAccountId: ACCOUNT, viewerTokenId: "vtok-400d" },
    lookup: () => {
      // Model current-state re-resolution updating a shared screen record while this tap
      // is being resolved. The tap must keep the read position captured at entry.
      (readPosition as { lastReadEventSequence: number }).lastReadEventSequence = 15;
      return lookup({});
    },
    readPosition,
    screenThreadKey: readPosition.threadKey,
    transcriptItems: SPARSE_TRANSCRIPT,
  });

  assert.equal(intent.kind, "open_thread");
  if (intent.kind === "open_thread") {
    assert.equal(intent.anchorSequence, 9, "the original cursor 4 still resolves to first unseen sequence 9");
  }
});

test("tap: signed-out requires reauth", () => {
  const intent = resolveTapNavigation({
    uri: URI,
    session: { signedInAccountId: null, viewerTokenId: null },
    lookup: () => lookup({}),
    readPosition: READ_POSITION,
  });
  assert.deepEqual(intent, { kind: "reauth", reason: "signed_out" });
});

test("tap: revoked viewer is refused", () => {
  const intent = resolveTapNavigation({
    uri: URI,
    session: { signedInAccountId: ACCOUNT, viewerTokenId: "vtok-dead" },
    lookup: () => lookup({ viewerStatus: "revoked" }),
    readPosition: READ_POSITION,
  });
  assert.deepEqual(intent, { kind: "refused", reason: "viewer_revoked" });
});

test("tap: unknown environment degrades to the inbox", () => {
  const intent = resolveTapNavigation({
    uri: "customharness://thread/env-ghost/thread-x",
    session: { signedInAccountId: ACCOUNT, viewerTokenId: "vtok-400d" },
    lookup: () => lookup({ found: false, denialReasonCode: "environment_not_found", listing: null, threadState: null, viewerStatus: null }),
    readPosition: READ_POSITION,
  });
  assert.equal(intent.kind, "inbox");
});

test("tap: answered decision target resolves CURRENT state (staleTarget flagged)", () => {
  const intent = resolveTapNavigation({
    uri: "customharness://thread/env-studio-7f3a/thread-0001?decision=dec-old",
    session: { signedInAccountId: ACCOUNT, viewerTokenId: "vtok-400d" },
    lookup: () => lookup({ threadState: {
      group: "working",
      pendingDecisionIds: [],
      latestCompletionId: null,
      reviewedCompletionId: null,
      currentSequence: 31,
    } }),
    readPosition: READ_POSITION,
  });
  assert.equal(intent.kind, "open_thread");
  if (intent.kind === "open_thread") {
    assert.equal(intent.staleTarget, true);
  }
});
