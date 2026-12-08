/**
 * P1 qualification harness — plain node, no framework, no install.
 *
 * Run (from the repo root; Node >= 22.18 with native TS stripping; this host
 * has F:\Tools\node v26.13.1):
 *   set PATH=F:\Tools\node;%PATH%
 *   node integrations\t3\android\notifications\tests\run-tests.mjs
 *
 * Exits 0 when every check passes; 1 with the failure summary otherwise.
 * Covers M4-19's observable cases: per-preference allowed/denied, generic
 * lock-screen content, stale target (settled on desktop, resolved through the
 * H1 registry lookup), duplicate dedupeKey, revoked/signed-out suppression,
 * and cold-launch routing against H1 registry fixtures.
 */

import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { dirname, join } from "node:path";

import { evaluateNotification } from "../core/decision.ts";
import {
  defaultPreferences,
  preferenceEnabledFor,
  preferenceEnabledForKind,
  withPreference,
  createPreferenceStore,
  createInMemoryPersistence,
  preferenceStoreKey,
  PREFERENCES_SCHEMA_VERSION,
} from "../core/preferences.ts";
import {
  CHANNELS,
  GENERIC_LOCK_SCREEN_BODY,
  GENERIC_LOCK_SCREEN_TITLE,
  buildAndroidNotification,
  dedupeKeyFor,
  groupKeyFor,
  composeUnlockedStrings,
  lockScreenPrivacyScan,
  channelForCategory,
} from "../core/presentation.ts";
import {
  parseDeepLink,
  buildDeepLink,
  resolveTap,
} from "../core/deep-link.ts";
import { createRegistryLookup } from "../core/registry-fixture-adapter.ts";

const here = dirname(fileURLToPath(import.meta.url));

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

/* ------------------------------------------------------- M4/1 fixture parity */

const fixtureRoot = join(here, "..", "..", "..", "..", "..", "tests", "fixtures", "m4", "contracts", "notifications");
for (const caseName of ["active", "completion", "stale", "duplicate", "denied"]) {
  test(`m4/1 fixture parity: notifications/${caseName}.json`, () => {
    const fixture = JSON.parse(readFileSync(join(fixtureRoot, `${caseName}.json`), "utf8"));
    assert.ok(fixture.expectation.caseExpectations.length >= 1, "fixture has cases");
    for (const expected of fixture.expectation.caseExpectations) {
      const input = fixture.input.cases.find((c) => c.caseId === expected.caseId);
      assert.ok(input != null, `input exists for ${expected.caseId}`);
      const actual = evaluateNotification(input);
      assert.deepEqual(
        JSON.parse(JSON.stringify(actual)),
        expected.resolution,
        `${caseName}/${expected.caseId} must reproduce the M4/1 expectation exactly`,
      );
    }
  });
}

/* ------------------------------------------------------------------- helpers */

const owner = "acct-owner-001";
const phone = {
  accountId: owner,
  clientId: "client-phone-companion",
  deviceLabel: "Pixel 9",
  viewerTokenId: "vtok-400d",
  viewerRevoked: false,
};
const threadKey = { environmentId: "env-studio-7f3a", localThreadId: "thread-0001" };
const allOn = {
  questionsEnabled: true,
  approvalsEnabled: true,
  completedWorkEnabled: true,
  genericLockScreenPreview: true,
};

function approvalPayload(overrides = {}) {
  return {
    notificationId: "notif-t1",
    dedupeKey: dedupeKeyFor(threadKey, "dec-0101"),
    category: "approval",
    threadKey,
    accountId: owner,
    eventSequence: 30,
    lockScreenTitle: "Frankenstein Harness",
    lockScreenBody: "A thread needs your approval.",
    unlockedTitle: "Approval needed on Billing CSV export",
    unlockedBody: "Approve writing invoices-2026-11.csv in billing-service?",
    containsProjectDetailsInLockScreen: false,
    deepLinkUri: buildDeepLink(threadKey, { decisionId: "dec-0101" }),
    issuedAt: "2026-12-04T14:00:00.000Z",
    targetCompletionId: null,
    targetDecisionId: "dec-0101",
    ...overrides,
  };
}

function deliveryContext(overrides = {}) {
  return {
    hostOwnerAccountId: owner,
    recipientActor: phone,
    preferences: allOn,
    deliveredDedupeKeys: [],
    currentThreadGroup: "needs_attention",
    currentPendingDecisionIds: ["dec-0101"],
    currentThreadSequence: 30,
    currentLatestCompletionId: null,
    currentReviewedCompletionId: null,
    isTapResolution: false,
    ...overrides,
  };
}

const registryFixture = JSON.parse(
  readFileSync(join(here, "..", "fixtures", "registry-fixture.json"), "utf8"),
);
const registryLookup = createRegistryLookup(registryFixture);
function lookupCurrentState(threadKeyArg) {
  const result = registryLookup(threadKeyArg, owner, phone.viewerTokenId);
  return result.found && result.threadState != null
    ? {
        group: result.threadState.group,
        pendingDecisionIds: result.threadState.pendingDecisionIds,
        latestCompletionId: result.threadState.latestCompletionId,
        reviewedCompletionId: result.threadState.reviewedCompletionId,
        currentSequence: result.threadState.currentSequence,
      }
    : null;
}

/* ------------------------------------------------- 1. preference model (M4-19) */

test("preferences: defaults are opt-in with generic lock-screen preview ON", () => {
  const prefs = defaultPreferences();
  assert.deepEqual(prefs, {
    questionsEnabled: false,
    approvalsEnabled: false,
    completedWorkEnabled: false,
    genericLockScreenPreview: true,
  });
});

test("preferences: the three toggles are independent", () => {
  let prefs = defaultPreferences();
  prefs = withPreference(prefs, "question", true);
  assert.equal(prefs.questionsEnabled, true);
  assert.equal(prefs.approvalsEnabled, false, "approval untouched");
  assert.equal(prefs.completedWorkEnabled, false, "completed untouched");
  prefs = withPreference(prefs, "approval", true);
  assert.equal(preferenceEnabledFor("question", prefs), true);
  assert.equal(preferenceEnabledFor("approval", prefs), true);
  assert.equal(preferenceEnabledFor("completed_work", prefs), false);
  assert.equal(preferenceEnabledForKind("recovery_decision", prefs), true, "recovery rides approval");
});

test("preferences: stored per account+device, isolated across keys", () => {
  const store = createPreferenceStore(createInMemoryPersistence());
  store.set(owner, "Pixel-9", withPreference(defaultPreferences(), "question", true));
  assert.equal(store.get(owner, "Pixel-9").questionsEnabled, true);
  assert.equal(store.get(owner, "Pixel-Tablet").questionsEnabled, false, "other device unaffected");
  assert.equal(store.get("acct-someone-else", "Pixel-9").questionsEnabled, false, "other account unaffected");
  assert.equal(preferenceStoreKey(owner, "Pixel-9"), `${owner}/Pixel-9`);
});

test("preferences: persistence round-trips and corrupt records fail closed", () => {
  const store = createPreferenceStore(createInMemoryPersistence());
  store.set(owner, "Pixel-9", withPreference(defaultPreferences(), "completed_work", true));
  const persisted = createInMemoryPersistence();
  const raw = JSON.stringify({
    schemaVersion: PREFERENCES_SCHEMA_VERSION,
    accountId: owner,
    deviceId: "Pixel-9",
    preferences: store.get(owner, "Pixel-9"),
  });
  persisted.write(preferenceStoreKey(owner, "Pixel-9"), raw);
  assert.equal(
    createPreferenceStore(persisted).get(owner, "Pixel-9").completedWorkEnabled,
    true,
    "round-trips",
  );
  for (const bad of [null, "{not json", JSON.stringify({ schemaVersion: 99, preferences: allOn })]) {
    const broken = createInMemoryPersistence();
    if (bad != null) broken.write(preferenceStoreKey(owner, "Pixel-9"), bad);
    const fallback = createPreferenceStore(broken).get(owner, "Pixel-9");
    assert.deepEqual(fallback, defaultPreferences(), `corrupt record ${String(bad).slice(0, 20)} falls back to safe defaults`);
  }
});

/* ------------------------------------------ 2. allowed / denied per preference */

test("delivery: question alert rides questionsEnabled only", () => {
  const payload = approvalPayload({ category: "question", targetDecisionId: "dec-0101", targetCompletionId: null });
  assert.equal(evaluateNotification({ context: deliveryContext(), payload }).action, "deliver");
  const denied = evaluateNotification({
    context: deliveryContext({ preferences: { ...allOn, questionsEnabled: false } })
      // question payload with approvals disabled and questions disabled:
      , payload,
  });
  assert.equal(denied.action, "suppress_disabled");
  assert.equal(denied.suppressReason, "preference_disabled");
});

test("delivery: approval alert (and recovery decisions) ride approvalsEnabled", () => {
  const delivered = evaluateNotification({ context: deliveryContext(), payload: approvalPayload() });
  assert.equal(delivered.action, "deliver");
  const recoveryPayload = approvalPayload({
    notificationId: "notif-t2",
    category: "approval",
    unlockedBody: "Billing CSV export needs a decision.",
    dedupeKey: dedupeKeyFor(threadKey, "dec-recovery-1"),
    targetDecisionId: "dec-recovery-1",
  });
  const recoveryContext = deliveryContext({ currentPendingDecisionIds: ["dec-recovery-1"] });
  assert.equal(evaluateNotification({ context: recoveryContext, payload: recoveryPayload }).action, "deliver");
  const approvalOff = evaluateNotification({
    context: deliveryContext({ preferences: { ...allOn, approvalsEnabled: false } }),
    payload: approvalPayload(),
  });
  assert.equal(approvalOff.action, "suppress_disabled");
});

test("delivery: completed-work alert rides completedWorkEnabled independently", () => {
  const completionPayload = approvalPayload({
    notificationId: "notif-t3",
    dedupeKey: dedupeKeyFor(threadKey, "comp-0101"),
    category: "completed_work",
    lockScreenBody: "A thread finished its work.",
    unlockedTitle: "Ready for review on Billing CSV export",
    unlockedBody: "The regional billing export finished and is ready for review.",
    deepLinkUri: buildDeepLink(threadKey, { completionId: "comp-0101" }),
    targetCompletionId: "comp-0101",
    targetDecisionId: null,
  });
  const completionContext = deliveryContext({
    currentThreadGroup: "needs_attention",
    currentPendingDecisionIds: ["dec-0101"],
    currentLatestCompletionId: "comp-0101",
    currentThreadSequence: 31,
  });
  assert.equal(evaluateNotification({ context: completionContext, payload: completionPayload }).action, "deliver");
  const disabled = evaluateNotification({
    context: { ...completionContext, preferences: { ...allOn, completedWorkEnabled: false } },
    payload: completionPayload,
  });
  assert.equal(disabled.action, "suppress_disabled");
});

/* ------------------------------------- 3. generic lock-screen content (M4-19) */

test("lock screen: public version is exactly the constant generic string", () => {
  const spec = buildAndroidNotification(approvalPayload());
  assert.equal(spec.publicVersion.title, GENERIC_LOCK_SCREEN_TITLE);
  assert.equal(spec.publicVersion.title, "Frankenstein Harness");
  assert.equal(spec.publicVersion.body, GENERIC_LOCK_SCREEN_BODY);
  assert.equal(spec.publicVersion.body, "A thread needs your attention.");
  assert.equal(spec.visibility, "private");
  assert.equal(spec.publicVersion.visibility, "public");
});

test("lock screen: no project, host, workspace, or id detail can leak", () => {
  const leaky = approvalPayload({
    unlockedTitle: "Approval needed on invoices-2026-11.csv",
    unlockedBody: "Approve writing invoices-2026-11.csv in billing-service on Studio PC?",
    containsProjectDetailsInLockScreen: true, // hostile payload claims details
  });
  const scan = lockScreenPrivacyScan(leaky);
  assert.equal(scan.preserved, true, `no leaks in public version: ${JSON.stringify(scan.leaks)}`);
  const spec = buildAndroidNotification(leaky);
  for (const needle of ["invoices-2026-11.csv", "billing-service", "Studio PC", "env-studio-7f3a", "thread-0001", "dec-0101"]) {
    assert.ok(
      !spec.publicVersion.body.includes(needle) && !spec.publicVersion.title.includes(needle),
      `public version must not contain ${needle}`,
    );
  }
  // The decision function still REPORTS the payload-level privacy failure.
  const resolution = evaluateNotification({ context: deliveryContext(), payload: leaky });
  assert.equal(resolution.lockScreenPrivacyPreserved, false);
});

test("lock screen: per-category generic fixture strings stay project-detail-free", () => {
  for (const body of ["A thread needs your approval.", "A thread asks a question.", "A thread finished its work."]) {
    const payload = approvalPayload({ lockScreenBody: body });
    const spec = buildAndroidNotification(payload);
    assert.ok(!spec.publicVersion.body.includes("Billing"), "no project word in public body");
    assert.equal(lockScreenPrivacyScan(payload).preserved, true);
  }
});

/* --------------------------------- 4. stale targets via the H1 registry lookup */

test("stale: completion already reviewed on desktop is suppressed via lookup", () => {
  const settledThread = { environmentId: "env-studio-7f3a", localThreadId: "thread-0002" };
  const payload = approvalPayload({
    notificationId: "notif-t4",
    threadKey: settledThread,
    dedupeKey: dedupeKeyFor(settledThread, "comp-0200"),
    category: "completed_work",
    lockScreenBody: "A thread finished its work.",
    deepLinkUri: buildDeepLink(settledThread, { completionId: "comp-0200" }),
    targetCompletionId: "comp-0200",
    targetDecisionId: null,
  });
  const context = deliveryContext({ resolveCurrentState: lookupCurrentState });
  const resolution = evaluateNotification({ context, payload });
  assert.equal(resolution.action, "suppress_stale");
  assert.equal(resolution.suppressReason, "target_already_settled");
});

test("stale: decision already answered on desktop is suppressed via lookup", () => {
  const context = deliveryContext({ resolveCurrentState: lookupCurrentState });
  const stillPending = approvalPayload();
  assert.equal(evaluateNotification({ context, payload: stillPending }).action, "deliver",
    "dec-0101 is still pending on the desktop: the approval for it is NOT stale");
  const answered = approvalPayload({
    notificationId: "notif-t6",
    dedupeKey: dedupeKeyFor(threadKey, "dec-gone"),
    targetDecisionId: "dec-gone",
  });
  const resolution = evaluateNotification({ context, payload: answered });
  assert.equal(resolution.action, "suppress_stale");
  assert.equal(resolution.suppressReason, "target_already_settled");
});

test("stale: unknown thread (thread deleted on desktop) is suppressed, not delivered", () => {
  const gone = { environmentId: "env-studio-7f3a", localThreadId: "thread-9999" };
  const payload = approvalPayload({
    notificationId: "notif-t7",
    threadKey: gone,
    dedupeKey: dedupeKeyFor(gone, "comp-x"),
    targetCompletionId: "comp-x",
    targetDecisionId: null,
    category: "completed_work",
  });
  const resolution = evaluateNotification({ context: deliveryContext({ resolveCurrentState: lookupCurrentState }), payload });
  assert.equal(resolution.action, "suppress_stale");
  assert.equal(resolution.suppressReason, "thread_not_found");
});

test("stale: static-context path still works when no lookup is bound (M4/1 parity)", () => {
  const payload = approvalPayload({ category: "completed_work", targetCompletionId: "comp-0101", targetDecisionId: null });
  const settled = deliveryContext({
    currentThreadGroup: "settled",
    currentPendingDecisionIds: [],
    currentLatestCompletionId: "comp-0101",
    currentReviewedCompletionId: "comp-0101",
  });
  assert.equal(evaluateNotification({ context: settled, payload }).action, "suppress_stale");
});

/* --------------------------------------------------- 5. duplicate suppression */

test("duplicate: the same dedupeKey never notifies twice", () => {
  const key = dedupeKeyFor(threadKey, "dec-0101");
  assert.equal(key, "env-studio-7f3a/thread-0001/dec-0101", "dedupeKey grammar confirmed");
  const resolution = evaluateNotification({
    context: deliveryContext({ deliveredDedupeKeys: [key] }),
    payload: approvalPayload(),
  });
  assert.equal(resolution.action, "suppress_duplicate");
  assert.equal(resolution.createsDuplicateAction, false);
});

test("duplicate: a distinct decision id on the same thread still notifies", () => {
  const resolution = evaluateNotification({
    context: deliveryContext({ deliveredDedupeKeys: ["env-studio-7f3a/thread-0001/dec-other"] }),
    payload: approvalPayload(),
  });
  assert.equal(resolution.action, "deliver");
});

/* ------------------------------------- 6. revoked viewer + signed-out device */

test("revoked: push suppressed entirely; existing tap refused", () => {
  const revokedActor = { ...phone, viewerTokenId: "vtok-999z", viewerRevoked: true };
  const push = evaluateNotification({
    context: deliveryContext({ recipientActor: revokedActor }),
    payload: approvalPayload(),
  });
  assert.equal(push.action, "suppress_revoked");
  assert.equal(push.suppressReason, "viewer_revoked");
  assert.equal(push.resolvedThreadKey, null);
  const tap = evaluateNotification({
    context: deliveryContext({ recipientActor: revokedActor, isTapResolution: true }),
    payload: approvalPayload(),
  });
  assert.equal(tap.action, "refuse_denied");
});

test("signed-out: push suppressed with reason signed_out; tap demands re-auth", () => {
  const push = evaluateNotification({ context: deliveryContext({ signedOut: true }), payload: approvalPayload() });
  assert.equal(push.action, "suppress_revoked");
  assert.equal(push.suppressReason, "signed_out");
  assert.equal(push.resolvedThreadKey, null, "no thread data is revealed while signed out");
  const tap = evaluateNotification({
    context: deliveryContext({ signedOut: true, isTapResolution: true }),
    payload: approvalPayload(),
  });
  assert.equal(tap.action, "require_reauth");
  assert.equal(tap.suppressReason, "signed_out");
});

test("account isolation: a foreign account's device is suppressed and its tap refused", () => {
  const foreign = { ...phone, accountId: "acct-someone-else" };
  const push = evaluateNotification({
    context: deliveryContext({ recipientActor: foreign }),
    payload: approvalPayload(),
  });
  assert.equal(push.action, "suppress_revoked");
  assert.equal(push.suppressReason, "account_mismatch");
});

/* --------------------------------------- 7. cold-launch routing (H1 registry) */

test("routing: authorized tap opens the CURRENT authorized thread state", () => {
  const resolution = resolveTap(
    buildDeepLink(threadKey, { decisionId: "dec-0101" }),
    { signedInAccountId: owner, viewerTokenId: "vtok-400d" },
    registryLookup,
  );
  assert.equal(resolution.action, "open_thread_current_state");
  assert.deepEqual(resolution.target.threadKey, threadKey);
  assert.equal(resolution.target.decisionId, "dec-0101");
  assert.equal(resolution.target.group, "needs_attention");
  assert.equal(resolution.target.lastStateConfirmed, true);
  assert.equal(resolution.target.staleTarget, false);
});

test("routing: tap resolves the offline host's last-confirmed cached state", () => {
  const offlineThread = { environmentId: "env-studio-b1e4", localThreadId: "thread-0003" };
  const resolution = resolveTap(
    buildDeepLink(offlineThread),
    { signedInAccountId: owner, viewerTokenId: "vtok-400d" },
    registryLookup,
  );
  assert.equal(resolution.action, "open_thread_current_state");
  assert.equal(resolution.target.lastStateConfirmed, false, "never implies a live connection");
  assert.equal(resolution.target.lastConfirmedAt, "2026-12-04T09:40:00.000Z");
  assert.equal(resolution.target.group, "working");
});

test("routing: revoked viewer tap refused; pending viewer tap requires approval; signed-out tap requires sign-in", () => {
  const refused = resolveTap(buildDeepLink(threadKey), { signedInAccountId: owner, viewerTokenId: "vtok-999z" }, registryLookup);
  assert.equal(refused.action, "refuse_denied");
  assert.equal(refused.reason, "viewer_revoked");
  const pending = resolveTap(buildDeepLink(threadKey), { signedInAccountId: owner, viewerTokenId: "vtok-pending-1" }, registryLookup);
  assert.equal(pending.action, "require_reauth");
  assert.equal(pending.reason, "viewer_pending_approval");
  const signedOut = resolveTap(buildDeepLink(threadKey), { signedInAccountId: null, viewerTokenId: null }, registryLookup);
  assert.equal(signedOut.action, "require_reauth");
  assert.equal(signedOut.reason, "signed_out");
});

test("routing: foreign account tap refused without revealing the thread; unknown env degrades to inbox", () => {
  const foreign = resolveTap(
    buildDeepLink({ environmentId: "env-office-99c2", localThreadId: "thread-0001" }),
    { signedInAccountId: owner, viewerTokenId: "vtok-400d" },
    registryLookup,
  );
  assert.equal(foreign.action, "refuse_denied");
  assert.equal(foreign.reason, "account_mismatch");
  assert.equal(foreign.target, undefined);
  const unknown = resolveTap(
    buildDeepLink({ environmentId: "env-ghost-0000", localThreadId: "thread-0001" }),
    { signedInAccountId: owner, viewerTokenId: "vtok-400d" },
    registryLookup,
  );
  assert.equal(unknown.action, "open_thread_current_state");
  assert.equal(unknown.opensInbox, true);
  assert.equal(unknown.reason, "thread_not_found");
});

/* --------------------------------------------------- 8. deep-link grammar */

test("deep link: strict grammar per the M4/1 pattern", () => {
  assert.deepEqual(parseDeepLink("customharness://thread/env-studio-7f3a/thread-0001?decision=dec-0101"), {
    threadKey,
    decisionId: "dec-0101",
    completionId: null,
  });
  assert.equal(parseDeepLink("customharness://other/env/t"), null, "wrong host");
  assert.equal(parseDeepLink("myapp://thread/env/t"), null, "wrong scheme");
  assert.equal(parseDeepLink("customharness://thread/env"), null, "missing thread id");
  assert.equal(parseDeepLink("customharness://thread/env/t/extra"), null, "extra segment");
  assert.equal(parseDeepLink("https://thread/env/t"), null, "https is not the app scheme");
  const encoded = parseDeepLink(buildDeepLink({ environmentId: "env/ slash", localThreadId: "thread ?id" }));
  assert.equal(encoded.threadKey.environmentId, "env/ slash", "encoded ids round-trip");
  assert.equal(encoded.threadKey.localThreadId, "thread ?id");
});

test("deep link: builder output matches the M4/1 deepLinkUri pattern", () => {
  const pattern = /^customharness:\/\/thread\/[^/]+\/[^/?#]+(\?.*)?$/;
  for (const target of [undefined, { decisionId: "dec-1" }, { completionId: "comp-1" }]) {
    assert.match(buildDeepLink(threadKey, target), pattern);
  }
  assert.equal(buildDeepLink(threadKey, { decisionId: "d" }), "customharness://thread/env-studio-7f3a/thread-0001?decision=d");
});

/* -------------------------------------------------- 9. channels and U1 strings */

test("channels: exact N0 channel ids and importance", () => {
  assert.deepEqual(CHANNELS["agent-alerts"], {
    id: "agent-alerts",
    label: "Agent alerts",
    importance: "high",
    use: "Questions, approvals (incl. recovery decisions), completed-work alerts",
  });
  assert.equal(CHANNELS["agent-activity"].importance, "low");
  for (const category of ["question", "approval", "completed_work"]) {
    assert.equal(channelForCategory(category), "agent-alerts");
  }
  const spec = buildAndroidNotification(approvalPayload());
  assert.equal(spec.channelId, "agent-alerts");
  assert.equal(spec.groupKey, groupKeyFor(threadKey));
  assert.equal(spec.dedupeKey, "env-studio-7f3a/thread-0001/dec-0101");
});

test("strings: unlocked notification text equals U1's exact announcement strings", () => {
  assert.deepEqual(composeUnlockedStrings("approval_needed", "CSV export"), {
    title: "Approval needed",
    body: "CSV export needs your approval.",
  });
  assert.deepEqual(composeUnlockedStrings("question", "Import rules"), {
    title: "Question",
    body: "Import rules asks a question.",
  });
  assert.deepEqual(composeUnlockedStrings("recovery_decision", "Import rules"), {
    title: "Decision needed",
    body: "Import rules needs a decision.",
  });
  assert.deepEqual(composeUnlockedStrings("ready_for_review", "CSV export", "Studio PC"), {
    title: "Ready for review on CSV export",
    body: "CSV export on Studio PC is ready for review.",
  });
  assert.deepEqual(composeUnlockedStrings("ready_for_review", "  "), {
    title: "Ready for review",
    body: "A thread is ready for review.",
  });
});

/* ------------------------------------------------------------------- end */

console.log("----------------------------------------------------------------");
console.log(`${passed} passed, ${failures.length} failed`);
if (failures.length > 0) {
  process.exitCode = 1;
}
