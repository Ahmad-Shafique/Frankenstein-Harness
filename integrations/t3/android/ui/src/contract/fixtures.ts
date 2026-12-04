/**
 * Read-only fixture loader for the M4/1 contract suite.
 *
 * Fixtures live in `tests/fixtures/m4/contracts/<area>/<case>.json` and are NEVER modified
 * by this card (K0 owns them). The loader only reads. In React Native the same typed
 * envelopes are bundled (Metro resolves JSON) — the fs-based loader is for Node-adjacent
 * tests and tooling; `loadFixturesFromRecords` is the RN-side entry point.
 *
 * Default root is resolved relative to this file:
 *   src/contract/ → 6 levels up = repo root → tests/fixtures/m4/contracts
 */
import * as NodeFS from "node:fs";
import * as NodePath from "node:path";
import * as NodeURL from "node:url";

import {
  CONTRACT_VERSION,
  type CapabilitiesFixture,
  type CaseClass,
  type ContractArea,
  type CursorFixture,
  type FixtureEnvelope,
  type IdentifiersFixture,
  type NotificationsFixture,
  type ReviewFixture,
} from "./types.ts";

export const AREAS: readonly ContractArea[] = [
  "identifiers",
  "capabilities",
  "cursor",
  "idempotency",
  "review",
  "notifications",
];

export const CASE_CLASSES: readonly CaseClass[] = [
  "active",
  "completion",
  "stale",
  "duplicate",
  "denied",
];

export interface LoadedFixtures {
  readonly identifiers: Record<CaseClass, IdentifiersFixture>;
  readonly capabilities: Record<CaseClass, CapabilitiesFixture>;
  readonly cursor: Record<CaseClass, CursorFixture>;
  readonly review: Record<CaseClass, ReviewFixture>;
  readonly notifications: Record<CaseClass, NotificationsFixture>;
  /** idempotency envelopes kept opaque (B1/R1 own receipts); still loaded + version-checked. */
  readonly idempotency: Record<CaseClass, FixtureEnvelope<"idempotency">>;
}

function defaultFixturesRoot(): string {
  const here = NodePath.dirname(NodeURL.fileURLToPath(import.meta.url));
  return NodePath.resolve(here, "..", "..", "..", "..", "..", "..", "tests", "fixtures", "m4", "contracts");
}

function readEnvelope(
  root: string,
  area: ContractArea,
  caseClass: CaseClass,
): FixtureEnvelope {
  const file = NodePath.join(root, area, `${caseClass}.json`);
  const parsed = JSON.parse(NodeFS.readFileSync(file, "utf8")) as FixtureEnvelope;
  if (parsed.contractVersion !== CONTRACT_VERSION) {
    throw new Error(
      `${area}/${caseClass}: expected contractVersion ${CONTRACT_VERSION}, got ${parsed.contractVersion}`,
    );
  }
  if (parsed.area !== area || parsed.caseClass !== caseClass) {
    throw new Error(`${area}/${caseClass}: envelope area/caseClass mismatch`);
  }
  return parsed;
}

type MutableFixtures = Record<ContractArea, Partial<Record<CaseClass, FixtureEnvelope>>>;

function emptyMutable(): MutableFixtures {
  return {
    identifiers: {},
    capabilities: {},
    cursor: {},
    idempotency: {},
    review: {},
    notifications: {},
  };
}

function finish(mut: MutableFixtures): LoadedFixtures {
  if (Object.values(mut).some((cases) => Object.keys(cases).length !== CASE_CLASSES.length)) {
    throw new Error("fixture set incomplete: expected 6 areas x 5 case classes");
  }
  return mut as unknown as LoadedFixtures;
}

/** Loads all 30 fixtures (6 areas x 5 case classes), validating version + envelope shape. */
export function loadFixtures(fixturesRoot: string = defaultFixturesRoot()): LoadedFixtures {
  const mut = emptyMutable();
  for (const area of AREAS) {
    for (const caseClass of CASE_CLASSES) {
      mut[area][caseClass] = readEnvelope(fixturesRoot, area, caseClass);
    }
  }
  return finish(mut);
}

/** RN-side entry point: typed records already in memory (Metro JSON imports). */
export function loadFixturesFromRecords(
  records: readonly FixtureEnvelope[],
): LoadedFixtures {
  const mut = emptyMutable();
  for (const parsed of records) {
    if (parsed.contractVersion !== CONTRACT_VERSION) {
      throw new Error(
        `fixture ${parsed.fixtureId}: expected contractVersion ${CONTRACT_VERSION}, got ${parsed.contractVersion}`,
      );
    }
    mut[parsed.area][parsed.caseClass] = parsed;
  }
  return finish(mut);
}
