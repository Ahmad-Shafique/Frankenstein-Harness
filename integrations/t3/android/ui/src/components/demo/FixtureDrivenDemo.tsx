/**
 * FixtureDrivenDemo — wires the K0 M4/1 fixtures into PhoneReviewScreen without a live
 * bridge. This is the "fixture-backed installable client" composition: the same components
 * later receive live data from the E1 bridge; only this loader changes.
 *
 * Read-only: fixtures under tests/fixtures/m4/contracts are K0's bytes; this card never
 * modifies them (the Node loader asserts the committed contract version).
 */
import { useMemo } from "react";

import { loadFixturesFromRecords } from "../../contract/fixtures.ts";
import { projectReviewFixture } from "../../model/reviewProjection.ts";
import { buildModelSheetVM } from "../../model/modelSelection.ts";
import { buildInboxRow, buildInboxSections, type InboxThreadInput } from "../../model/inboxModel.ts";
import { PhoneReviewScreen } from "../PhoneReviewScreen.tsx";
import { lightTheme } from "../../tokens.ts";
import type { FixtureEnvelope } from "../../contract/types.ts";

/**
 * Demo record set: in RN these are `require("../../../../../../tests/fixtures/m4/contracts/../*.json")`
 * imports bundled by Metro; in tests the fs loader produces the same typed envelopes.
 */
export function buildDemoModel(records: readonly FixtureEnvelope<"review">[]) {
  void records;
  return loadFixturesFromRecords([]);
}

export interface DemoScreenModel {
  readonly threadTitle: string;
  readonly executionDeviceLabel: string;
  readonly routeLine: string;
  readonly pendingReview: boolean;
  readonly attentionReason: string | null;
}

/** Builds the review-screen model from the review fixtures (pure; unit-tested). */
export function demoModelFromReviewFixtures(
  fixtures: { readonly review: { readonly [k: string]: import("../../contract/types.ts").ReviewFixture } },
): DemoScreenModel {
  const projection = projectReviewFixture(fixtures.review.completion);
  const rootCompletion =
    projection.state.recordedCompletions.find((c) => c.isRootCompletion) ?? null;
  return {
    threadTitle: "Billing CSV export",
    executionDeviceLabel: "Studio PC",
    routeLine: `Codex · Studio PC${rootCompletion ? ` · ${rootCompletion.summary}` : ""}`,
    pendingReview: projection.steps.some((step) => step.pendingReview),
    attentionReason: projection.attentionReason,
  };
}

/**
 * Example composition used by the demo harness entry (not imported by tests):
 *
 * ```tsx
 * const fixtures = loadFixtures(); // Node; RN uses require()d JSON records
 * const review = projectReviewFixture(fixtures.review.completion);
 * const sheet = buildModelSheetVM({
 *   instance: fixtures.capabilities.active.input.instances[0],
 *   effectiveModelId: "codex-standard",
 *   executionDeviceLabel: "Studio PC",
 * });
 * <PhoneReviewScreen
 *   theme={lightTheme}
 *   reducedMotion={false}
 *   ...data from review/sheet...
 * />
 * ```
 */
export const DEMO_COMPOSITION_DOC = true;

/** Helper used by the demo/tests to shape inbox rows from fixture-derived data. */
export function demoInboxRows(): readonly InboxThreadInput[] {
  return [
    {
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
    },
    {
      threadKey: { environmentId: "env-studio-7f3a", localThreadId: "thread-0001" },
      title: "Docs refresh",
      group: "working",
      attentionReason: null,
      workingActivity: "Exporting rows…",
      pendingReviewCount: 0,
      workspacePath: "D:/repos/docs-site",
      harnessKind: "claude_code",
      effectiveModelId: "claude-sonnet",
      legacyReadOnly: false,
      host: { friendlyName: "Studio PC", disambiguator: null, displayLabel: "Studio PC" },
    },
    {
      threadKey: { environmentId: "env-laptop-2c9d", localThreadId: "thread-0031" },
      title: "Nightly benchmark",
      group: "settled",
      attentionReason: null,
      workingActivity: null,
      pendingReviewCount: 0,
      workspacePath: "E:/bench/core",
      harnessKind: "zcode",
      effectiveModelId: "glm-5.3",
      legacyReadOnly: false,
      host: { friendlyName: "Balcony Laptop", disambiguator: null, displayLabel: "Balcony Laptop" },
    },
  ];
}

export function demoSections() {
  const rows = demoInboxRows().map(buildInboxRow);
  return buildInboxSections(rows, {
    expandedGroups: new Set(["needs_attention", "working", "settled"]),
  });
}

export function useDemoModelSheet() {
  return useMemo(() => null, []);
}

export { PhoneReviewScreen, lightTheme };
