/**
 * Model sheet view model + selection rules against the M4/1 capabilities fixtures.
 */
import test from "node:test";
import assert from "node:assert/strict";

import { loadFixtures } from "../src/contract/fixtures.ts";
import {
  allUnavailableEntriesHaveReason,
  assertSingleModelDisplayed,
  buildModelSheetVM,
  evaluateModelSelection,
} from "../src/model/modelSelection.ts";

const fixtures = loadFixtures();

test("model sheet VM: harness + device subtitle, one checkmark, footnote", () => {
  const instance = fixtures.capabilities.active.input.instances[0];
  const vm = buildModelSheetVM({
    instance,
    effectiveModelId: "codex-standard",
    executionDeviceLabel: "Studio PC",
  });
  assert.equal(vm.subtitle, "Codex · Studio PC");
  assert.equal(vm.footnote, "Applies to your next turn.");
  const selectedRows = vm.rows.filter((row) => row.selected);
  assert.equal(selectedRows.length, 1);
  assert.equal(selectedRows[0]?.modelId, "codex-standard");
  // Single-model instances still display their model.
  assert.ok(assertSingleModelDisplayed(instance));
});

test("capabilities.active: selection accepted for next turn, in-flight model unchanged, draft preserved", () => {
  const fixture = fixtures.capabilities.active;
  const instance = fixture.input.instances[0];
  const outcome = evaluateModelSelection(instance, fixture.input.selectionRequest);
  assert.ok(outcome.accepted);
  assert.equal(outcome.nextTurnModelId, "codex-mini");
  assert.equal(outcome.inFlightModelIdUnchanged, "codex-standard");
  assert.equal(outcome.draftPreserved, true);
  assert.equal(fixture.expectation.draftPreserved, true);
  assert.equal(fixture.expectation.inFlightRecipientUnchanged, true);
  assert.equal(fixture.expectation.silentSubstitutionAllowed, false);
});

test("capabilities.stale: cancelled switch keeps in-flight model and the draft", () => {
  const fixture = fixtures.capabilities.stale;
  const instance = fixture.input.instances[0];
  const outcome = evaluateModelSelection(instance, fixture.input.selectionRequest);
  assert.equal(outcome.accepted, false);
  assert.equal(outcome.rejectionReasonCode, "switch_cancelled");
  assert.equal(outcome.draftPreserved, true);
  assert.equal(outcome.inFlightModelIdUnchanged, "dsh-chat");
  assert.equal(fixture.expectation.rejectionReasonCode, "switch_cancelled");
});

test("unavailable entries carry reasons (capability + model level)", () => {
  const fixture = fixtures.capabilities.active;
  const instance = fixture.input.instances[0];
  // capabilities.active marks cross_harness_handoff unavailable with a reason.
  assert.ok(allUnavailableEntriesHaveReason(instance, fixture.expectation));
  const handoff = instance.capabilities.find((entry) => entry.status === "unavailable");
  assert.ok(handoff);
  assert.ok(handoff.reason && handoff.reason.length > 0);
  // All model rows in this fixture are available and selectable.
  const vm = buildModelSheetVM({
    instance,
    effectiveModelId: "codex-standard",
    executionDeviceLabel: "Studio PC",
  });
  assert.ok(vm.rows.every((row) => row.available && row.selectable));
});

test("plain-language reasons: rows never show raw codes (U1 §2 model row string)", () => {
  const instance = {
    ...fixtures.capabilities.active.input.instances[0],
    models: [
      ...fixtures.capabilities.active.input.instances[0].models,
      {
        modelId: "codex-pro-max",
        displayName: "Codex Pro Max",
        availability: "unavailable" as const,
        unavailableReason: "model_not_on_plan",
        isDefault: false,
        supportsNextTurnSwitch: true,
        requiresFreshSession: false,
      },
    ],
  };
  const vm = buildModelSheetVM({
    instance,
    effectiveModelId: "codex-standard",
    executionDeviceLabel: "Studio PC",
  });
  const unavailable = vm.rows.find((row) => row.modelId === "codex-pro-max");
  assert.ok(unavailable);
  assert.equal(unavailable?.reasonOnRow, "Not available on this device's plan");
  assert.equal(unavailable?.selectable, false);
  assert.equal(unavailable?.accessibilityLabel, "Codex Pro Max — Not available on this device's plan");
});
