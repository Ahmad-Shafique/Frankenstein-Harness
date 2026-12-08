# Milestone 4 shared contracts · version M4/1

**Version: `M4/1`** · Published 4 December 2026 by K0 attempt 01 (`ZCode worker 1`, base `25b8100`, branch `m4/K0-01`) under M4-plan-r5. This is the versioned, byte-stable contract suite that cards **B1, H1, C1, N1, D1–D5, P1, R1** (and later E1/U1/F1 verification) consume instead of guessing at field names or semantics. Consumers develop against the same bytes documented here.

## Version identity and integrity

| Item | Value |
|---|---|
| Contract version | `M4/1` |
| Manifest file | `docs/contracts/m4/manifest.sha256` (39 entries, LF, UTF-8 no BOM) |
| **Manifest SHA-256 (the contract version SHA)** | `37970e5ba4b6aff0948dfb769f5e693d53a3baf9c6de99effc933cfcf191ba07` |
| Hash recipe | SHA-256 over file bytes after BOM strip and CRLF→LF normalization (see `M4ContractHashing`) |
| Published in | This README and the K0/01 receipt |
| Verified by | `dotnet run --project tests/ContractTests -- --m4-contracts` |

The **manifest SHA-256 is the version commitment**: it pins every schema, the C# contract source, and all 30 fixtures simultaneously. Any byte change to any listed artifact changes the manifest SHA and therefore the version. Quote this SHA in your card receipt to record exactly which contract revision you built against.

`manifest.sha256` lines are `<64-char lowercase sha256>␣␣<repo-relative path>` sorted strictly by path — byte-identical to `sha256sum` output format.

## Layout

```
docs/contracts/m4/
  README.md                 ← this file (version, manifest SHA, policy)
  manifest.sha256           ← hashes of every artifact below
  generate-manifest.ps1     ← regenerates manifest.sha256 (K0-owned)
  schemas/                  ← 8 JSON Schema Draft 2020-12 definitions
    common.schema.json        shared enums, ThreadKey, ActorContext, ReadPosition
    fixture-envelope.schema.json
    identifiers.schema.json   area 1
    capabilities.schema.json  area 2
    cursor.schema.json        area 3
    idempotency.schema.json   area 4
    review.schema.json        area 5
    notifications.schema.json area 6
src/Core/M4/Contracts/M4Contracts.cs  ← C# records/enums + canonical JSON + reference evaluators
tests/fixtures/m4/contracts/<area>/<case>.json  ← 30 fixtures (6 areas × 5 case classes)
```

## The six contract areas

| # | Area | File / schema | Core rules |
|---|---|---|---|
| 1 | **Thread/host/native identifiers** | `identifiers.schema.json` · fixtures `identifiers/` | Thread key = `(environmentId, localThreadId)`; never omit either half. Native session/turn IDs bind per execution segment. Host rename changes only `friendlyName`/`displayLabel`, never IDs. Duplicate friendly names get a non-secret suffix (e.g. `Studio PC (7f3a)`). Legacy M3 archives stay read-only under their own durable key. |
| 2 | **Route capabilities + per-instance model catalog** | `capabilities.schema.json` · fixtures `capabilities/` | Each harness instance carries a capability list; every `unavailable` entry must carry a non-empty `reason`. Models carry per-instance `availability`. Selection never silently substitutes; a single-model instance still displays its model. In-flight turns keep their recipient+model; cancellation preserves the draft. Fresh-session models produce a named handoff preview. |
| 3 | **Cursor and gap recovery** | `cursor.schema.json` · fixtures `cursor/` | Per-thread monotonic event cursors. Replay-from-cursor returns only missing sequences (reconnect replays cause zero duplicates). A client behind the earliest retained event gets `gap_detected` + a resync request with `preserveLocalDraft: true`. Read position (account × thread × sequence) is independent and never advanced by transport replay. |
| 4 | **Command idempotency** | `idempotency.schema.json` · fixtures `idempotency/` | Every command has a `commandId`; settled receipts dedupe by it. Retrying a settled command returns the **same receiptId** with `outcome: replayed`, `effectApplied: false` — no second effect, cursor unchanged. Fence fields (`expectedDecisionId`, `expectedCompletionId`) reject late conflicting commands as `rejected_stale`. Revoked viewers get `rejected_denied`. |
| 5 | **Review / read / undo** | `review.schema.json` · fixtures `review/` | Root completion creates one review item; child completion keeps parent `working` with no review. Reading never clears pending review. Settle stores `reviewedCompletionId`; a delayed settle of an older completion is `rejected_stale` and cannot clear a newer one. Undo keys to its exact `settlementId` and cannot mask a newer completion or outstanding decision; it never restarts native work. Revoked/denied viewers are refused with review intact. |
| 6 | **Notification actions** | `notifications.schema.json` · fixtures `notifications/` | Three independent preferences (`questions` / `approvals` / `completedWork`). Lock-screen preview stays generic (no project details). Deep link `customharness://thread/<envId>/<threadId>` resolves the current authorized state on tap (auth required; never advances the unread anchor). Suppression: `suppress_disabled`, `suppress_duplicate` (dedupeKey), `suppress_stale` (already settled/answered), `suppress_revoked`, and `refuse_denied` on tap after revocation. |

## The five case classes

Every area publishes the same five named fixtures — `active`, `completion`, `stale`, `duplicate`, `denied` — under `tests/fixtures/m4/contracts/<area>/<case>.json`, so consumers can exercise both the happy path and the failure invariants identically:

- **active** — normal operation (replay, selection, delivery, lifecycle transitions).
- **completion** — a completion/turn boundary settles state (native ID binding, single-model display, tap resolution, settle→undo→request-changes).
- **stale** — the world moved while the command/event was in flight (rename, cancelled switch, cursor gap, fenced command, old completion settle, old settlement undo, answered decision push).
- **duplicate** — the same logical action arrives twice (duplicate friendly names, replayed pages, duplicate completion, settled-receipt replay, duplicate push).
- **denied** — authorization refuses (revoked viewer, foreign account, stopped bridge, read-only archive).

Each fixture is a `M4/1` envelope: `contractVersion`, `area`, `caseClass`, `fixtureId`, `description`, deterministic `input`, and an `expectation` block asserting the exact expected outcome. `notifications` fixtures additionally carry multiple `cases` per file with per-case expectations.

## C# types

`src/Core/M4/Contracts/M4Contracts.cs` (pure, dependency-free, no I/O) mirrors the schemas:

- Records/enums for every fixture type (`M4IdentifiersScenarioInput`, `M4CommandReceipt`, `M4ThreadReviewState`, …) with snake_case JSON via `M4ContractJson.Options`.
- `M4CanonicalJson` — key-sorted compact canonical JSON; `M4CanonicalJson.Canonicalize` is idempotent.
- `M4ContractHashing` — the manifest hash recipe (BOM strip + CRLF→LF + SHA-256), so hashes match across CRLF/LF checkouts.
- `M4ContractRules` — pure reference evaluators (`EvaluateIdentifiers`, `EvaluateCapabilities`, `EvaluateCursorReplay`, `EvaluateCommandIdempotency`, `ProjectReviewState`, `EvaluateReviewSteps`, `EvaluateNotification`) implementing the invariants above. Consumers may compare runtime behavior against these or reimplement them; the fixtures decide correctness either way.

## How to consume

1. **Commit to the version**: record `M4/1` + manifest SHA `37970e5ba4b6aff0948dfb769f5e693d53a3baf9c6de99effc933cfcf191ba07` in your card's receipt.
2. Parse fixtures into the C# types (or your own from the schemas) and assert your implementation's behavior against each fixture's `expectation`.
3. Run the check: `dotnet run --project tests/ContractTests -- --m4-contracts` (optionally pass an explicit repo root: `--m4-contracts <repoRoot>`).
4. UI cards (C1/N1/U1) can render fixture-driven states before the live bridge exists; driver cards (D1–D5) map native IDs into `M4ExecutionSegmentBinding` and emit cursor/keyed events; B1/R1 implement receipt and review semantics per the reference evaluators; H1 binds enrollment to `environmentId` stability; P1 implements dispatch per `EvaluateNotification`.

## Change policy

- **Compatible extension (no version bump)**: adding an optional schema field, a new fixture case file, or a narrower error-code value. Existing consumers keep passing. The manifest SHA changes; the integrator republishes the new SHA and consumers re-commit in their next receipt. `M4/1` remains the version name.
- **Breaking change (version bump to `M4/2`)**: removing/renaming a required field, changing an enum value set, altering evaluator semantics an expectation pins, or changing the hash recipe. Publishing `M4/2` pauses only the consumers the change breaks until they adopt the tested revision; `M4/1` fixtures stay valid for the transition.
- **Process**: contract changes travel as proposals to the K0 owner with a failing example (runbook "Contract changes travel as proposals"). The owner extends schemas + fixtures + evaluators, regenerates `manifest.sha256` via `docs/contracts/m4/generate-manifest.ps1`, updates this README's manifest SHA, and republishes. Never hand-edit `manifest.sha256`.

## Open questions for consumers

Recorded for the integrator; defaults chosen here are the simplest consistent with the M4 docs and consumers should object via a failing example, not silently.

- **B1**: journal storage of the `(environmentId, localThreadId)` index alongside the legacy `fixture.json` model — is a sidecar index acceptable for v1?
- **H1**: exact authority format of `environmentId` (opaque string here) and the non-secret suffix source for duplicate friendly names (last 4 chars assumed).
- **C1 / N1**: display label format `"<friendlyName> (<suffix>)"` and whether the suffix should also appear in notifications.
- **D1–D5**: native `sessionOwnership` classification (`managed` vs `attached_desktop`) per driver and the mapping of native turn IDs into `M4ExecutionSegmentBinding.NativeTurnId` where a driver lacks turn granularity.
- **P1**: dedupe key grammar (here `<envId>/<threadId>/<decisionId|completionId>`) and whether Android channels need a fourth category for recovery decisions.
- **R1**: undo expiry window (fixed 15 s in evaluators; persistent Settled-level undo unaffected) and whether `update_read_position` needs server-side batching hints.
