/**
 * Inbox model: sections + counts, row semantics strings, host details field order,
 * display-label suffix per the identifiers fixture.
 */
import test from "node:test";
import assert from "node:assert/strict";

import { loadFixtures } from "../src/contract/fixtures.ts";
import {
  buildHostDetails,
  buildInboxRow,
  buildInboxSections,
  displayLabelForHost,
  harnessDisplayName,
  resolveDisplayLabels,
  sectionAccessibilityLabel,
} from "../src/model/inboxModel.ts";

const fixtures = loadFixtures();

test("identifiers.active fixture: display labels resolve, distinct thread keys", () => {
  const fixture = fixtures.identifiers.active;
  const labels = resolveDisplayLabels(fixture.input.hosts);
  assert.deepEqual(labels, fixture.expectation.expectedDisplayLabels);
  assert.equal(fixture.expectation.threadKeysDistinct, true);
});

test("duplicate friendly names get a non-secret suffix in the display label", () => {
  const fixture = fixtures.identifiers.duplicate;
  const labels = resolveDisplayLabels(fixture.input.hosts);
  assert.deepEqual(labels, fixture.expectation.expectedDisplayLabels);
  assert.deepEqual(labels, ["Studio PC (7f3a)", "Studio PC (b1e4)"]);
  // A single host with an explicit disambiguator renders the same way.
  assert.equal(
    displayLabelForHost({ friendlyName: "Studio PC", disambiguator: "7f3a" }),
    "Studio PC (7f3a)",
  );
});

test("inbox sections: three sections with counts; decision rows sort before ready_for_review", () => {
  const row = (input: Partial<Parameters<typeof buildInboxRow>[0]>) =>
    buildInboxRow({
      threadKey: { environmentId: "env-a", localThreadId: "t" },
      title: "T",
      group: "needs_attention",
      attentionReason: "ready_for_review",
      workingActivity: null,
      pendingReviewCount: 1,
      workspacePath: "w",
      harnessKind: "codex",
      effectiveModelId: null,
      legacyReadOnly: false,
      host: { friendlyName: "Studio PC", disambiguator: null, displayLabel: "Studio PC" },
      ...input,
    });
  const rows = [
    row({ threadKey: { environmentId: "env-a", localThreadId: "t1" }, title: "Review me", attentionReason: "ready_for_review" }),
    row({ threadKey: { environmentId: "env-a", localThreadId: "t2" }, title: "Approve me", attentionReason: "approval_needed" }),
    row({ threadKey: { environmentId: "env-a", localThreadId: "t3" }, title: "Working", group: "working", attentionReason: null, workingActivity: "Exporting rows…" }),
    row({ threadKey: { environmentId: "env-a", localThreadId: "t4" }, title: "Done", group: "settled", attentionReason: null }),
  ];
  const sections = buildInboxSections(rows, {
    expandedGroups: new Set(["needs_attention", "working", "settled"]),
  });
  assert.equal(sections.length, 3);
  assert.deepEqual(
    sections.map((s) => [s.title, s.count]),
    [
      ["Needs attention", 2],
      ["Working", 1],
      ["Settled", 1],
    ],
  );
  const needsAttention = sections[0]!;
  assert.equal(needsAttention.rows[0]?.title, "Approve me"); // decisions take precedence
  assert.equal(needsAttention.rows[1]?.title, "Review me");
});

test("row semantics announce «Title», «reason», «host», «section» (U1 §6)", () => {
  const row = buildInboxRow({
    threadKey: { environmentId: "env-studio-7f3a", localThreadId: "thread-0100" },
    title: "Billing CSV export",
    group: "needs_attention",
    attentionReason: "ready_for_review",
    workingActivity: null,
    pendingReviewCount: 1,
    workspacePath: "C:/work/billing-service",
    harnessKind: "codex",
    effectiveModelId: "codex-standard",
    legacyReadOnly: false,
    host: { friendlyName: "Studio PC", disambiguator: null, displayLabel: "Studio PC" },
  });
  assert.equal(row.accessibilityLabel, "Billing CSV export, Ready for review, Studio PC, Needs attention");
});

test("section headers announce expanded state and count", () => {
  assert.equal(
    sectionAccessibilityLabel({ title: "Working", count: 2, defaultExpanded: false }),
    "Working, 2 threads, collapsed",
  );
  assert.equal(
    sectionAccessibilityLabel({ title: "Needs attention", count: 1, defaultExpanded: true }),
    "Needs attention, 1 thread, expanded",
  );
});

test("host details field order: device name first → workspace → harness/model → status", () => {
  const fields = buildHostDetails({
    host: {
      friendlyName: "Studio PC",
      disambiguator: null,
      displayLabel: "Studio PC",
      connectionStatus: "offline",
      lastSeenAt: "14:32",
    },
    workspacePath: "C:/work/billing-service",
    harnessKind: "codex",
    effectiveModelId: "codex-standard",
  });
  assert.equal(fields.deviceName, "Studio PC");
  assert.equal(fields.workspace, "C:/work/billing-service");
  assert.equal(fields.harnessAndModel, "Codex · codex-standard");
  assert.equal(fields.status, "Offline · last seen 14:32");
  assert.equal(harnessDisplayName("zcode"), "ZCode");
});
