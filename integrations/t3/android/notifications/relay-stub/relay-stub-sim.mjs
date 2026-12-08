/**
 * P1 relay-stub simulator — end-to-end fake push, no network.
 *
 * Run from the repo root with Node on PATH (or set NODE to its executable):
 *   node integrations\t3\android\notifications\relay-stub\relay-stub-sim.mjs
 *
 * Simulates the four FCM data messages the relay would send for one thread:
 * an approval question, a duplicate retry of it, a completion push for an
 * already-settled result, and a push for a revoked device. Each message is
 * parsed into the M4/1 payload shape, run through the P1 decision function
 * (bound to the H1 registry fixture), and projected into the Android
 * notification spec. Exits 0; demonstrates the exact data-payload shape the
 * real relay must send (see ../DELIVERY.md).
 */

import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { dirname, join } from "node:path";

import { evaluateNotification } from "../core/decision.ts";
import { buildAndroidNotification, GENERIC_LOCK_SCREEN_BODY, GENERIC_LOCK_SCREEN_TITLE } from "../core/presentation.ts";
import { createRegistryLookup } from "../core/registry-fixture-adapter.ts";

const here = dirname(fileURLToPath(import.meta.url));
const fixture = JSON.parse(readFileSync(join(here, "..", "fixtures", "registry-fixture.json"), "utf8"));
const lookup = createRegistryLookup(fixture);

const owner = "acct-owner-001";
const threadKey = { environmentId: "env-studio-7f3a", localThreadId: "thread-0001" };

/** The FCM data-message shape P1 expects from the relay (data-only, no notification block). */
function fcmMessage(deviceTokenId, payloadFields) {
  return {
    message: {
      token: `fcm-token-for-vtok-${deviceTokenId}`,
      data: payloadFields, // everything travels as strings in FCM data messages
    },
  };
}

/** Relay → M4/1 payload (all FCM data values are strings). */
function toPayload(data) {
  return {
    notificationId: data.notificationId,
    dedupeKey: data.dedupeKey,
    category: data.category,
    threadKey: { environmentId: data.environmentId, localThreadId: data.localThreadId },
    accountId: data.accountId,
    eventSequence: Number(data.eventSequence),
    lockScreenTitle: data.lockScreenTitle,
    lockScreenBody: data.lockScreenBody,
    unlockedTitle: data.unlockedTitle,
    unlockedBody: data.unlockedBody,
    containsProjectDetailsInLockScreen: data.containsProjectDetailsInLockScreen === "true",
    deepLinkUri: data.deepLinkUri,
    issuedAt: data.issuedAt,
    targetCompletionId: data.targetCompletionId ?? null,
    targetDecisionId: data.targetDecisionId ?? null,
  };
}

// The device's own local state (preferences store + delivered keys + session).
const device = {
  accountId: owner,
  preferences: { questionsEnabled: true, approvalsEnabled: true, completedWorkEnabled: true, genericLockScreenPreview: true },
  deliveredDedupeKeys: [],
};

const messages = [
  fcmMessage("400d", {
    notificationId: "sim-1",
    dedupeKey: `${threadKey.environmentId}/${threadKey.localThreadId}/dec-0101`,
    category: "approval",
    environmentId: threadKey.environmentId,
    localThreadId: threadKey.localThreadId,
    accountId: owner,
    eventSequence: "30",
    lockScreenTitle: "Frankenstein Harness",
    lockScreenBody: "A thread needs your approval.",
    unlockedTitle: "Approval needed on Billing CSV export",
    unlockedBody: "Approve writing invoices-2026-11.csv in billing-service?",
    containsProjectDetailsInLockScreen: "false",
    deepLinkUri: `customharness://thread/${threadKey.environmentId}/${threadKey.localThreadId}?decision=dec-0101`,
    issuedAt: "2026-12-04T14:00:00.000Z",
    targetDecisionId: "dec-0101",
  }),
  // Relay retries the same logical push (flaky network): same dedupeKey.
  fcmMessage("400d", {
    notificationId: "sim-2",
    dedupeKey: `${threadKey.environmentId}/${threadKey.localThreadId}/dec-0101`,
    category: "approval",
    environmentId: threadKey.environmentId,
    localThreadId: threadKey.localThreadId,
    accountId: owner,
    eventSequence: "30",
    lockScreenTitle: "Frankenstein Harness",
    lockScreenBody: "A thread needs your approval.",
    unlockedTitle: "Approval needed on Billing CSV export",
    unlockedBody: "Approve writing invoices-2026-11.csv in billing-service?",
    containsProjectDetailsInLockScreen: "false",
    deepLinkUri: `customharness://thread/${threadKey.environmentId}/${threadKey.localThreadId}?decision=dec-0101`,
    issuedAt: "2026-12-04T14:00:30.000Z",
    targetDecisionId: "dec-0101",
  }),
  // Completed-work push for a result already reviewed on the desktop.
  fcmMessage("400d", {
    notificationId: "sim-3",
    dedupeKey: `env-studio-7f3a/thread-0002/comp-0200`,
    category: "completed_work",
    environmentId: "env-studio-7f3a",
    localThreadId: "thread-0002",
    accountId: owner,
    eventSequence: "39",
    lockScreenTitle: "Frankenstein Harness",
    lockScreenBody: "A thread finished its work.",
    unlockedTitle: "Ready for review on Billing CSV export",
    unlockedBody: "The billing export finished and is ready for review.",
    containsProjectDetailsInLockScreen: "false",
    deepLinkUri: "customharness://thread/env-studio-7f3a/thread-0002?completion=comp-0200",
    issuedAt: "2026-12-04T14:02:00.000Z",
    targetCompletionId: "comp-0200",
  }),
  // Same logical push to the revoked tablet: the relay still sends it (it does
  // not know yet); the device-side decision suppresses it.
  fcmMessage("999z", {
    notificationId: "sim-4",
    dedupeKey: `${threadKey.environmentId}/${threadKey.localThreadId}/dec-0101`,
    category: "approval",
    environmentId: threadKey.environmentId,
    localThreadId: threadKey.localThreadId,
    accountId: owner,
    eventSequence: "30",
    lockScreenTitle: "Frankenstein Harness",
    lockScreenBody: "A thread needs your approval.",
    unlockedTitle: "Approval needed on Billing CSV export",
    unlockedBody: "Approve writing invoices-2026-11.csv in billing-service?",
    containsProjectDetailsInLockScreen: "false",
    deepLinkUri: `customharness://thread/${threadKey.environmentId}/${threadKey.localThreadId}?decision=dec-0101`,
    issuedAt: "2026-12-04T14:03:00.000Z",
    targetDecisionId: "dec-0101",
  }),
];

console.log("P1 relay-stub simulation (no network) — device preferences:", JSON.stringify(device.preferences));
console.log("=".repeat(78));

let delivered = 0;
for (const message of messages) {
  const data = message.message.data;
  const payload = toPayload(data);
  const viewerRevoked = message.message.token.endsWith("999z");
  const resolution = evaluateNotification({
    context: {
      hostOwnerAccountId: owner,
      recipientActor: {
        accountId: owner,
        clientId: viewerRevoked ? "client-tablet-companion" : "client-phone-companion",
        deviceLabel: viewerRevoked ? "Old iPad" : "Pixel 9",
        viewerTokenId: viewerRevoked ? "vtok-999z" : "vtok-400d",
        viewerRevoked,
      },
      preferences: device.preferences,
      deliveredDedupeKeys: [...device.deliveredDedupeKeys],
      currentThreadGroup: "needs_attention",
      currentPendingDecisionIds: ["dec-0101"],
      currentThreadSequence: 30,
      currentLatestCompletionId: "comp-0101",
      currentReviewedCompletionId: null,
      isTapResolution: false,
      resolveCurrentState: (threadKeyArg) => {
        const result = lookup(threadKeyArg, owner, viewerRevoked ? "vtok-999z" : "vtok-400d");
        return result.found && result.threadState != null
          ? {
              group: result.threadState.group,
              pendingDecisionIds: result.threadState.pendingDecisionIds,
              latestCompletionId: result.threadState.latestCompletionId,
              reviewedCompletionId: result.threadState.reviewedCompletionId,
              currentSequence: result.threadState.currentSequence,
            }
          : null;
      },
    },
    payload,
  });

  console.log(`${data.notificationId} [${data.category}] → ${resolution.action}${resolution.suppressReason ? ` (${resolution.suppressReason})` : ""}`);
  if (resolution.action === "deliver") {
    delivered += 1;
    device.deliveredDedupeKeys.push(payload.dedupeKey);
    const spec = buildAndroidNotification(payload);
    console.log("   posts notification:");
    console.log(`   channel=${spec.channelId} visibility=${spec.visibility} dedupeKey=${spec.dedupeKey}`);
    console.log(`   lock screen (public): "${spec.publicVersion.title} — ${spec.publicVersion.body}"`);
    console.log(`   unlocked:             "${spec.title} — ${spec.body}"`);
    console.log(`   tap → ${spec.deepLinkUri}`);
  }
  console.log("-".repeat(78));
}

console.log(`delivered ${delivered} of ${messages.length} simulated pushes; dedupe keys now: ${JSON.stringify(device.deliveredDedupeKeys)}`);
console.log(`lock-screen guarantee: public version is ALWAYS "${GENERIC_LOCK_SCREEN_TITLE} — ${GENERIC_LOCK_SCREEN_BODY}"`);
if (delivered !== 1 || device.deliveredDedupeKeys.length !== 1) {
  console.error("UNEXPECTED simulation outcome");
  process.exitCode = 1;
}
