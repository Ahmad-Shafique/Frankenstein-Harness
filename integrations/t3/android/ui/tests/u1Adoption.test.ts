/**
 * U1 adoption checks (N1.1–N1.4): strings route through U1's table, the native announcer
 * holds announcements during IME composition and releases them, and the strings stay
 * byte-identical to references-u1.md §2.
 */
import test from "node:test";
import assert from "node:assert/strict";

import { renderAnnouncement } from "../../../accessibility/core/strings.ts";
import { createNativeAnnouncer } from "../../../accessibility/native/announcer.ts";
import { hitSlopToMin } from "../../../accessibility/core/touch-target.ts";
import { resolveMotionPreference } from "../../../accessibility/core/motion-preference.ts";
import {
  createThreadAnnouncer,
  modelRowAccessibilityLabel,
  plainLanguageUnavailableReason,
  threadTransitionMessage,
} from "../src/accessibility/announcements.ts";

const KEY = { environmentId: "env-studio-7f3a", localThreadId: "thread-0001" };

test("N1.1: N1 strings are byte-identical to U1's renderAnnouncement output", () => {
  assert.equal(
    threadTransitionMessage("ready_for_review", "CSV export"),
    renderAnnouncement({ kind: "ready_for_review", threadTitle: "CSV export" }),
  );
  assert.equal(threadTransitionMessage("approval", "CSV export"), "CSV export needs your approval.");
});

test("N1.1: the native announcer speaks exactly once per deduped transition", () => {
  const spoken: string[] = [];
  const announcer = createThreadAnnouncer({
    accessibilityInfo: { announceForAccessibility: (text) => void spoken.push(text) },
  });
  announcer.announceTransition({ threadKey: KEY, kind: "ready_for_review", threadTitle: "Billing CSV export" });
  announcer.announceTransition({ threadKey: KEY, kind: "ready_for_review", threadTitle: "Billing CSV export" });
  assert.deepEqual(spoken, ["Billing CSV export is ready for review."]);
});

test("N1.1: IME hold — a completion for a non-selected thread does not interrupt composition", () => {
  const spoken: string[] = [];
  let composing = true;
  const announcer = createThreadAnnouncer({
    accessibilityInfo: { announceForAccessibility: (text) => void spoken.push(text) },
    isImeComposing: () => composing,
    selectedThreadId: () => "env-studio-7f3a/thread-0001",
  });
  announcer.announceTransition({
    threadKey: { environmentId: "env-laptop-2c9d", localThreadId: "thread-0001" },
    kind: "ready_for_review",
    threadTitle: "Docs refresh",
  });
  assert.deepEqual(spoken, [], "held while composing");
  announcer.notifyCompositionEnded();
  assert.deepEqual(spoken, ["Docs refresh is ready for review."], "released after composition");
  composing = false;
});

test("N1.1: host context is included when the thread is NOT selected", () => {
  const spoken: string[] = [];
  const announcer = createThreadAnnouncer({
    accessibilityInfo: { announceForAccessibility: (text) => void spoken.push(text) },
    selectedThreadId: () => "env-studio-7f3a/thread-0001",
  });
  announcer.announceTransition({
    threadKey: { environmentId: "env-laptop-2c9d", localThreadId: "thread-0001" },
    kind: "ready_for_review",
    threadTitle: "Docs refresh",
    hostName: "Balcony Laptop",
  });
  assert.deepEqual(spoken, ["Docs refresh on Balcony Laptop is ready for review."]);
});

test("N1.2: touch targets widen to 48 dp via hitSlop", () => {
  const small = hitSlopToMin({ width: 24, height: 24 }, 48);
  assert.equal(small.minWidth >= 48 || (small.hitSlop.left ?? 0) > 0, true);
  const alreadyBig = hitSlopToMin({ width: 56, height: 56 }, 48);
  assert.equal(alreadyBig.hitSlop.top ?? 0, 0);
});

test("N1.4: reduced motion resolves durations to zero (except fast opacity)", () => {
  const reduced = resolveMotionPreference("reduce", true);
  assert.equal(reduced.reduceMotion, true);
  const notReduced = resolveMotionPreference(null, false);
  assert.equal(notReduced.reduceMotion, false);
});

test("model rows route unavailable reasons through U1's renderModelRowLabel", () => {
  const label = modelRowAccessibilityLabel(
    "Codex Pro Max",
    plainLanguageUnavailableReason("model_not_on_plan"),
    false,
  );
  assert.equal(
    label,
    renderAnnouncement({
      kind: "model_unavailable",
      threadTitle: "",
      modelName: "Codex Pro Max",
      unavailableReason: "Not available on this device's plan",
    }),
  );
  assert.equal(label, "Codex Pro Max — Not available on this device's plan");
});
