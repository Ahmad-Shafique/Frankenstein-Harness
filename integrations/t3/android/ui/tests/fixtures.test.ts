/**
 * Fixture loader tests: all 30 M4/1 fixtures load read-only, versions validate, and the
 * committed manifest SHA is the one N1's receipt records (contract M4/1).
 */
import test from "node:test";
import assert from "node:assert/strict";

import { AREAS, CASE_CLASSES, loadFixtures } from "../src/contract/fixtures.ts";
import { CONTRACT_MANIFEST_SHA256, CONTRACT_VERSION } from "../src/contract/types.ts";

test("loads all 30 fixtures (6 areas x 5 case classes) with M4/1 envelopes", () => {
  const fixtures = loadFixtures();
  for (const area of AREAS) {
    for (const caseClass of CASE_CLASSES) {
      const envelope = (fixtures as unknown as Record<string, Record<string, { contractVersion: string; area: string; caseClass: string; fixtureId: string }>>)[area][caseClass];
      assert.equal(envelope.contractVersion, CONTRACT_VERSION);
      assert.equal(envelope.area, area);
      assert.equal(envelope.caseClass, caseClass);
      assert.ok(envelope.fixtureId.startsWith(`${area}.${caseClass}`));
    }
  }
});

test("contract commitment: N1 builds against M4/1 manifest ab5716fd…581", () => {
  assert.equal(CONTRACT_VERSION, "M4/1");
  assert.equal(CONTRACT_MANIFEST_SHA256, "ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581");
});

test("review fixtures carry step expectations the projection verifies against", () => {
  const fixtures = loadFixtures();
  for (const caseClass of CASE_CLASSES) {
    const fixture = fixtures.review[caseClass];
    assert.ok(Array.isArray(fixture.input.steps));
    assert.ok(Array.isArray(fixture.expectation.stepExpectations));
    assert.equal(fixture.input.steps.length, fixture.expectation.stepExpectations.length);
  }
});

test("notifications fixtures are multi-case with per-case resolutions", () => {
  const fixtures = loadFixtures();
  const active = fixtures.notifications.active;
  assert.ok(active.input.cases.length >= 1);
  assert.equal(active.input.cases.length, active.expectation.caseExpectations.length);
  // Deep links use the project scheme per the notifications contract.
  for (const c of active.input.cases) {
    assert.ok(c.payload.deepLinkUri.startsWith("customharness://thread/"));
  }
});
