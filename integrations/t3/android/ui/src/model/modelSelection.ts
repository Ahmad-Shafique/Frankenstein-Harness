/**
 * Model catalog + selection rules (pure) — M4/1 area 2 (capabilities) as the model sheet
 * consumes it.
 *
 * Binding rules (references-n1.md §3 + capabilities fixtures):
 * - Rows list every model; ONE clay checkmark marks the active model — nothing else marks it.
 * - A model the account cannot use shows a plain-language reason on its row
 *   (allUnavailableEntriesHaveReason: every `unavailable` entry carries a non-empty reason)
 *   and is NOT selectable.
 * - Selection never silently substitutes; a single-model instance still displays its model.
 * - An in-flight turn keeps its recipient + model (switch applies to the NEXT turn only;
 *   footnote "Applies to your next turn.").
 * - A cancelled switch keeps the in-flight recipient/model and the unsent draft
 *   (capabilities.stale: rejectionReasonCode switch_cancelled, draftPreserved).
 * - Header identifies harness AND execution device: "«Harness» · «Device»".
 */

import type {
  CapabilitiesFixture,
  CapabilitiesExpectation,
  HarnessInstance,
  ModelEntry,
} from "../contract/types.ts";
import { plainLanguageUnavailableReason } from "../accessibility/announcements.ts";

export interface ModelRowVM {
  readonly modelId: string;
  readonly displayName: string;
  readonly available: boolean;
  /** Plain-language reason shown on the row when unavailable (never the raw code). */
  readonly reasonOnRow: string | null;
  readonly isDefault: boolean;
  readonly supportsNextTurnSwitch: boolean;
  readonly requiresFreshSession: boolean;
  readonly selected: boolean;
  readonly selectable: boolean;
  /** U1 §2 row string: «Model» — «reason» (or plain name; ", selected" when active). */
  readonly accessibilityLabel: string;
}

export interface ModelSheetVM {
  readonly harnessName: string;
  readonly deviceName: string;
  /** Subtitle row: "«Harness» · «Device»" (references-n1.md §3.3). */
  readonly subtitle: string;
  readonly rows: readonly ModelRowVM[];
  readonly footnote: "Applies to your next turn.";
  readonly activeModelId: string | null;
}

const HARNESS_TITLES: Record<string, string> = {
  codex: "Codex",
  claude_code: "Claude Code",
  deepseek_harness: "DeepSeek Harness",
  kimi_desktop: "Kimi Desktop",
  zcode: "ZCode",
};

export function buildModelSheetVM(input: {
  readonly instance: HarnessInstance;
  readonly effectiveModelId: string | null;
  readonly executionDeviceLabel: string;
  /** Apply the fixture's selection result when replaying a selection request. */
  readonly selectedModelId?: string | null;
}): ModelSheetVM {
  const harness = HARNESS_TITLES[input.instance.harnessKind] ?? input.instance.harnessKind;
  const active = input.selectedModelId ?? input.effectiveModelId ?? null;
  const rows: ModelRowVM[] = input.instance.models.map((model) => buildModelRowVM(model, active));
  return {
    harnessName: harness,
    deviceName: input.executionDeviceLabel,
    subtitle: `${harness} · ${input.executionDeviceLabel}`,
    rows,
    footnote: "Applies to your next turn.",
    activeModelId: active,
  };
}

export function buildModelRowVM(model: ModelEntry, activeModelId: string | null): ModelRowVM {
  const available = model.availability === "available";
  const selected = activeModelId === model.modelId;
  const reasonOnRow = available ? null : plainLanguageUnavailableReason(
    model.unavailableReason ?? "unavailable",
  );
  const label = reasonOnRow
    ? `${model.displayName} — ${reasonOnRow}`
    : selected
      ? `${model.displayName}, selected`
      : model.displayName;
  return {
    modelId: model.modelId,
    displayName: model.displayName,
    available,
    reasonOnRow,
    isDefault: model.isDefault,
    supportsNextTurnSwitch: model.supportsNextTurnSwitch,
    requiresFreshSession: model.requiresFreshSession,
    selected,
    // An unavailable model is never selectable; an available one is.
    selectable: available,
    accessibilityLabel: label,
  };
}

export type ModelSelectionOutcome =
  | {
      readonly accepted: true;
      /** The model applied for the NEXT turn; the in-flight turn keeps its model. */
      readonly nextTurnModelId: string;
      readonly inFlightModelIdUnchanged: string | null;
      readonly draftPreserved: true;
    }
  | {
      readonly accepted: false;
      readonly rejectionReasonCode: string;
      readonly draftPreserved: true;
      readonly inFlightModelIdUnchanged: string | null;
    };

/**
 * Evaluates a selection request against the instance's capability list — the UI-side mirror
 * of the capabilities fixtures' expectations (selectionAccepted / rejectionReasonCode /
 * draftPreserved / inFlightRecipientUnchanged).
 */
export function evaluateModelSelection(
  instance: HarnessInstance,
  request: CapabilitiesFixture["input"]["selectionRequest"],
): ModelSelectionOutcome {
  const cancelled = request.userCancelledSwitch;
  if (cancelled) {
    return {
      accepted: false,
      rejectionReasonCode: "switch_cancelled",
      draftPreserved: true,
      inFlightModelIdUnchanged: request.inFlightModelId,
    };
  }
  const capability = instance.capabilities.find(
    (entry) => entry.capability === request.requiredCapability,
  );
  if (!capability || capability.status !== "available") {
    return {
      accepted: false,
      rejectionReasonCode: capability?.reason ?? `capability_${request.requiredCapability}_unavailable`,
      draftPreserved: true,
      inFlightModelIdUnchanged: request.inFlightModelId,
    };
  }
  const model = instance.models.find((entry) => entry.modelId === request.targetModelId);
  if (!model || model.availability !== "available") {
    return {
      accepted: false,
      rejectionReasonCode: model?.unavailableReason ?? "model_not_available",
      draftPreserved: true,
      inFlightModelIdUnchanged: request.inFlightModelId,
    };
  }
  return {
    accepted: true,
    // Applies to the NEXT turn — never the in-flight one.
    nextTurnModelId: request.targetModelId,
    inFlightModelIdUnchanged: request.inFlightModelId,
    draftPreserved: true,
  };
}

/** Always show the model even for a single-model instance (singleModelStillDisplayed). */
export function assertSingleModelDisplayed(instance: HarnessInstance): boolean {
  return instance.models.length >= 1;
}

/** Contract invariant: every unavailable entry (capability or model) carries a reason. */
export function allUnavailableEntriesHaveReason(
  instance: HarnessInstance,
  expectation: Pick<CapabilitiesExpectation, "allUnavailableEntriesHaveReason">,
): boolean {
  const capsOk = instance.capabilities
    .filter((entry) => entry.status === "unavailable")
    .every((entry) => typeof entry.reason === "string" && entry.reason.length > 0);
  const modelsOk = instance.models
    .filter((model) => model.availability === "unavailable")
    .every((model) => typeof model.unavailableReason === "string" && model.unavailableReason.length > 0);
  return expectation.allUnavailableEntriesHaveReason ? capsOk && modelsOk : true;
}
