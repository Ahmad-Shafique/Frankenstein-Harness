/**
 * Review projection against the M4/1 review fixtures: the UI mirrors the fixture-pinned
 * lifecycle (child completion → working, root → ready_for_review, reading preserves
 * review, settle → undo → request-changes, stale settle refused, denied viewer refused).
 */
import test from "node:test";
import assert from "node:assert/strict";

import { loadFixtures } from "../src/contract/fixtures.ts";
import { matchesExpectations, projectReviewFixture } from "../src/model/reviewProjection.ts";

const fixtures = loadFixtures();

test("review.active: child completion, root completion, reading preserves review", () => {
  const projection = projectReviewFixture(fixtures.review.active);
  const verdict = matchesExpectations(projection, fixtures.review.active.expectation.stepExpectations);
  assert.deepEqual(verdict.failures, [], verdict.failures.join("; "));
  assert.ok(verdict.ok);
});

test("review.completion: settle → undo → request-changes full lifecycle", () => {
  const projection = projectReviewFixture(fixtures.review.completion);
  const verdict = matchesExpectations(
    projection,
    fixtures.review.completion.expectation.stepExpectations,
  );
  assert.deepEqual(verdict.failures, [], verdict.failures.join("; "));
  assert.ok(verdict.ok);
  // After request_changes the projection reports working and native work restarts.
  const last = projection.steps[projection.steps.length - 1];
  assert.equal(last.group, "working");
  assert.equal(last.restartsNativeWork, true);
});

test("review.stale: settling an older completion is rejected_stale and cannot clear the newer one", () => {
  const projection = projectReviewFixture(fixtures.review.stale);
  const verdict = matchesExpectations(projection, fixtures.review.stale.expectation.stepExpectations);
  assert.deepEqual(verdict.failures, [], verdict.failures.join("; "));
  assert.ok(verdict.ok);
});

test("review.duplicate: duplicate completion replay dedupes without a second review", () => {
  const projection = projectReviewFixture(fixtures.review.duplicate);
  const verdict = matchesExpectations(
    projection,
    fixtures.review.duplicate.expectation.stepExpectations,
  );
  assert.deepEqual(verdict.failures, [], verdict.failures.join("; "));
  assert.ok(verdict.ok);
});

test("review.denied: revoked viewer is refused with review intact", () => {
  const projection = projectReviewFixture(fixtures.review.denied);
  const verdict = matchesExpectations(projection, fixtures.review.denied.expectation.stepExpectations);
  assert.deepEqual(verdict.failures, [], verdict.failures.join("; "));
  assert.ok(verdict.ok);
});
