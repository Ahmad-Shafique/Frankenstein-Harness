# K0 · Shared Milestone 4 contracts v1 (`M4/1`) · attempt 01 · ready to integrate

## Assignment and version commitment

| Field | Recorded value |
|---|---|
| Card / attempt | **K0 / 01** (Milestone 4 shared contracts v1). Plan revision **M4-plan-r5**. |
| Assignee / host | `ZCode worker 1`, Windows 10.0.26300 x64, portable Git + .NET 9.0.300 SDK (`F:\Tools`). |
| Branch / worktree | `m4/K0-01` at `F:\Harnesses\m4-K0-01` (integration target: local `main`). |
| Base SHA | `25b8100` (`M4-plan-r5` `6d5e513` + wave-1 ledger commit). |
| Tested product SHA | `d8d6370ba6207cba4d3a3a11e43bb9c0b1ecf208` (clean tree at verification; this receipt commit follows). |
| **Contract version** | **`M4/1`** |
| **Contract manifest SHA-256** | **`ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581`** (`docs/contracts/m4/manifest.sha256`, 39 entries, LF-normalized UTF-8 without BOM) |
| Reserved write areas | `docs/contracts/m4/`, `src/Core/M4/Contracts/`, `tests/fixtures/m4/contracts/`, card-local test `tests/ContractTests/M4ContractsCheck.cs` + minimal selector registration in `tests/ContractTests/Program.cs`, and `docs/evidence/milestone-4/K0/01/`. |
| State | **Ready to integrate** (all checks passed, dirty: false). |

## What was produced

1. **Contract index, policy, and canonical manifest (`docs/contracts/m4/`)**:
   - `docs/contracts/m4/README.md` — publishes version `M4/1`, exact manifest SHA-256 `ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581`, hash normalization recipe, compatible-extension vs breaking-change (`M4/2`) policy, consumer adoption guide, and open questions.
   - `docs/contracts/m4/manifest.sha256` — 39 strictly sorted `sha256sum`-format entries pinning all 8 schemas, `src/Core/M4/Contracts/M4Contracts.cs`, and all 30 fixtures.
   - `docs/contracts/m4/generate-manifest.ps1` — deterministic manifest generator script (BOM strip + CRLF→LF normalization, UTF-8 no BOM, trailing LF).
   - `docs/contracts/m4/schemas/` — 8 JSON Schema Draft 2020-12 files:
     - `common.schema.json` (shared enums, `ThreadKey`, `ActorContext`, `ReadPosition`)
     - `fixture-envelope.schema.json`
     - `identifiers.schema.json` (Area 1: thread/host/native IDs, rename stability, duplicate-host disambiguation, legacy archive read-only)
     - `capabilities.schema.json` (Area 2: harness instance descriptors, `available | unavailable` capabilities with mandatory reasons, per-instance model availability, handoff preview)
     - `cursor.schema.json` (Area 3: per-thread event cursor replay, gap detection + resync request, independent read position)
     - `idempotency.schema.json` (Area 4: command envelope with `commandId`, settled receipt replay with identical `receiptId`, concurrency fences)
     - `review.schema.json` (Area 5: root vs child completion, Ready for review projection, `mark_reviewed_and_settle` with `reviewedCompletionId`, `request_changes`, `undo_settlement`, stale/duplicate/denied guards)
     - `notifications.schema.json` (Area 6: three independent opt-in preferences, generic lock-screen preview, deep-link resolution, duplicate/stale/revoked suppression)
2. **Dependency-free C# contract types and reference evaluators (`src/Core/M4/Contracts/M4Contracts.cs`)**:
   - Pure records and `snake_case`-serialized enums mirroring all 8 schemas under namespace `Harness.Core.M4.Contracts` (zero I/O, zero third-party packages).
   - `M4ContractJson` (strict `System.Text.Json` options rejecting integer enums and case drift), `M4CanonicalJson` (key-sorted compact deterministic canonicalizer), `M4ContractHashing` (BOM-stripped LF-normalized SHA-256), and `M4ContractRules` (pure deterministic evaluators for all 6 areas).
3. **30 byte-stable JSON fixtures (`tests/fixtures/m4/contracts/<area>/<case>.json`)**:
   - Complete **6 areas × 5 case classes (`active`, `completion`, `stale`, `duplicate`, `denied`) = 30 fixtures**, each wrapped in a versioned `M4/1` envelope with explicit `input` and `expectation` blocks.
4. **Card-local contract check (`tests/ContractTests/M4ContractsCheck.cs` + `tests/ContractTests/Program.cs`)**:
   - Registered under `--m4-contracts` (and `--m4-contracts <repoRoot>`), fast (< 1 s with `--no-build`), zero network, zero journal.
   - Verifies manifest formatting/sorting/completeness (39 files), re-verifies every canonical file SHA-256 and the README's recorded manifest SHA-256, validates Draft 2020-12 schema headers, strictly parses all 30 fixtures into C# types, verifies 6×5 coverage, checks canonical JSON idempotency and CRLF/LF hash invariance, executes all behavioral expectations across all 6 areas, and runs 3 in-memory mutation guards (host-inclusive `M4ThreadKey` equality, approval-over-settlement precedence, lock-screen privacy fail-closed detection).

## Verification commands and results

All verification ran against clean tested product commit `d8d6370ba6207cba4d3a3a11e43bb9c0b1ecf208` (`dirty: false`):

1. **Full solution build**:
   - Command: `call F:\Tools\harness-env.cmd && dotnet build Harness.sln`
   - Result: **Build succeeded — 0 Warning(s), 0 Error(s)** across all 6 projects (`Core`, `Providers`, `Infrastructure`, `Coordinator`, `Desktop`, `ContractTests`) in `10.03 s`.
2. **M4 contracts check (standard entry point)**:
   - Command: `call F:\Tools\harness-env.cmd && dotnet run --project tests/ContractTests -- --m4-contracts`
   - Result: **ExitCode 0 — 502/502 PASS, 0 FAIL, 0 non-PASS lines** (`14.51 s` including MSBuild check).
3. **M4 contracts check (pure runtime, `--no-build`)**:
   - Command: `call F:\Tools\harness-env.cmd && dotnet run --project tests/ContractTests --no-build -- --m4-contracts`
   - Result: **ExitCode 0 — 502/502 PASS, Elapsed 0.739 s** (well under the 10 s target; no network, no journal).
4. **Negative mutation self-checks (against `tests/fixtures/m4/contracts/idempotency/stale.json`, restored afterward)**:
   - Mutation 1 (LF → CRLF conversion only): **ExitCode 0** — confirms canonical hash recipe is invariant across Windows `core.autocrlf=true` and POSIX LF checkouts.
   - Mutation 2 (tamper `rcpt-2100-a` → `rcpt-tampered`): **ExitCode 1** — caught immediately by `System.Exception: m4-contracts canonical hash re-verifies: tests/fixtures/m4/contracts/idempotency/stale.json`.
   - Post-restore clean re-run: **ExitCode 0 — 502/502 PASS**.

Representative excerpt from `--m4-contracts` output:
```text
PASS m4-contracts manifest exists
PASS m4-contracts README exists
...
PASS m4-contracts README records exact manifest SHA-256 (ab5716fd76db...)
...
PASS m4-contracts full 6 areas x 5 case classes matrix complete
PASS m4-contracts canonical JSON is idempotent, single-line, and key-sorted
PASS m4-contracts canonical SHA-256 is invariant across LF and CRLF checkouts
...
PASS m4-contracts duplicate command retry replays identical receiptId with no second effect
PASS m4-contracts stale review and stale undo cannot clear or mask a newer completion
PASS m4-contracts duplicate completion avoids second review and duplicate settle replays receipt
PASS m4-contracts denied viewer and cross-account review attempts refused with review preserved
PASS m4-contracts child completion keeps parent working and reading never clears pending review
PASS m4-contracts undo restores ready_for_review without restarting work and request_changes resumes working
...
PASS m4-contracts notification deep-link URI resolves exact (environmentId, localThreadId)
PASS m4-contracts guard: thread key equality includes environmentId
PASS m4-contracts guard: outstanding approval survives settling a distinct root completion
PASS m4-contracts guard: lock-screen privacy check catches leaked project details
```

## Fixture inventory (30 fixtures · 6 areas × 5 case classes)

| Area | `active` | `completion` | `stale` | `duplicate` | `denied` |
|---|---|---|---|---|---|
| `identifiers` | `identifiers.active.stable-thread-key-resolution` | `identifiers.completion.native-ids-bound-to-completion` | `identifiers.stale.host-rename-preserves-thread-identity` | `identifiers.duplicate.friendly-names-get-non-secret-suffix` | `identifiers.denied.legacy-archive-read-only-and-revoked-viewer` |
| `capabilities` | `capabilities.active.model-selected-from-live-catalog` | `capabilities.completion.single-model-instance-still-displayed` | `capabilities.stale.in-flight-turn-retains-recipient-on-cancelled-switch` | `capabilities.duplicate.unavailable-model-reason-shown-once` | `capabilities.denied.offline-bridge-and-revoked-viewer-refused` |
| `cursor` | `cursor.active.replay-from-cursor-applies-only-missing-events` | `cursor.completion.completion-event-carries-completion-id` | `cursor.stale.gap-detected-triggers-resync-request` | `cursor.duplicate.replayed-pages-produce-no-duplicates` | `cursor.denied.revoked-viewer-cannot-replay` |
| `idempotency` | `idempotency.active.first-submission-applies-once` | `idempotency.completion.approve-decision-applies-and-settles-receipt` | `idempotency.stale.fenced-command-after-decision-changed-rejected` | `idempotency.duplicate.retry-returns-settled-receipt-without-second-effect` | `idempotency.denied.revoked-viewer-command-refused` |
| `review` | `review.active.child-completion-and-reading-preserve-lifecycle` | `review.completion.settle-undo-and-request-changes-lifecycle` | `review.stale.older-review-and-stale-undo-cannot-clear-newer-completion` | `review.duplicate.duplicate-completion-and-settle-retry` | `review.denied.revoked-and-cross-account-review-refused` |
| `notifications` | `notifications.active.deliver-enabled-questions-and-approvals` | `notifications.completion.tap-resolves-current-state-after-auth` | `notifications.stale.result-settled-on-desktop-and-answered-decision` | `notifications.duplicate.foreground-duplicate-suppressed-by-dedupe-key` | `notifications.denied.revoked-viewer-suppressed-and-tap-refused` |

All 30 paths are `tests/fixtures/m4/contracts/<area>/<case>.json` and their individual SHA-256 digests are recorded in `docs/contracts/m4/manifest.sha256`.

## Open questions for consumers and integrator

1. **B1 (concurrent threads & review store)**: `M4ThreadKey` keys threads by `(environmentId, localThreadId)` while keeping `legacyReadOnly` / `legacyRunId` for M3 archives. Confirm whether the M4 thread index will live as a sidecar file next to `fixture.json` or an embedded v2 section during migration retry.
2. **H1 (enrollment & host continuity)**: `environmentId` is modeled as an opaque non-empty string and duplicate friendly names fall back to the last 4 characters of `environmentId` when `disambiguator` is null. Confirm whether T3 Connect supplies an explicit short fingerprint/disambiguator that H1 should populate directly.
3. **C1 / N1 (desktop & Android UI)**: `DisplayLabel` uses `"<friendlyName> (<suffix>)"` on duplicate names and `isCurrentDevice` indicates `"This device"` presentation. Confirm whether lock-screen generic notifications ever need the host disambiguator (current M4/1 keeps lock-screen text strictly generic without host or project names).
4. **D1–D5 (native harness drivers)**: Confirm `sessionOwnership` (`managed` vs `attached_desktop`) per driver after QK/QZ probes, and confirm whether drivers lacking native per-turn IDs (e.g., certain ACP or attached desktop paths) should leave `nativeTurnId: null` or synthesize a host-scoped turn correlation ID.
5. **P1 (Android notifications)**: Confirm whether `recovery_decision` alerts should map to the existing `approval` preference channel (simplest, 3 channels per M4-19) or require a separate routing hint, and confirm `dedupeKey` format `<environmentId>/<localThreadId>/<decisionId|completionId>`.
6. **R1 (reading & review undo)**: Reference evaluator sets transient `undoExpiresAt` to `settledAt + 15s` while leaving persistent Settled-section recovery unrestricted unless a newer completion, running work, or pending decision exists. Confirm whether `undo_settlement` requires an explicit `source: transient_toast | settled_recovery` field or if the uniform `settlementId` + `reviewedCompletionId` fence suffices.
7. **Integrator shared-file note (non-blocking)**: Because Git on this host runs with `core.autocrlf=true` and the repo has no `.gitattributes`, `M4ContractHashing` normalizes CRLF→LF before hashing so `--m4-contracts` passes identically across OSes. Optionally adding `docs/contracts/m4/** text eol=lf` and `tests/fixtures/m4/contracts/** text eol=lf` to `.gitattributes` (integrator-owned) will make raw OS `Get-FileHash` match `manifest.sha256` byte-for-byte after checkout as well.

## Deviations and notes

- **Expanded fixture matrix**: Delivered a complete 6 areas × 5 case classes = **30** fixtures (exceeding the minimum of one fixture per case class globally) so every consumer gets all five classes in their own area. (Note: commit message on `f14f950` says "Add 24..." from an earlier draft count; the commit actually added all 30 fixtures, verified by `manifest.sha256` and `--m4-contracts`.)
- **Manifest helper placement**: Placed `generate-manifest.ps1` inside `docs/contracts/m4/` (within K0's exclusive write area) rather than `eng/` to respect strict ownership boundaries.
- **Zero modifications outside reserved paths**: `git diff --stat 25b8100..HEAD` touches only `docs/contracts/m4/`, `src/Core/M4/Contracts/`, `tests/fixtures/m4/contracts/`, `tests/ContractTests/M4ContractsCheck.cs`, `tests/ContractTests/Program.cs` (+12 lines), and this receipt.

## Worker takeover record

| Record | Details |
|---|---|
| Assignment | Card **K0**, attempt **01**, `ZCode worker 1`, base `25b8100`, contract version `M4/1`, manifest SHA `ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581`. Reserved paths strictly honored. |
| Recoverable work | Branch `m4/K0-01` at `F:\Harnesses\m4-K0-01`; tested product commit `d8d6370ba6207cba4d3a3a11e43bb9c0b1ecf208` + receipt commit on top. No external patches or untracked files. |
| Current result | Complete and verified: `dotnet build Harness.sln` (0 warnings, 0 errors), `dotnet run --project tests/ContractTests -- --m4-contracts` (**502/502 PASS**, 0.739 s with `--no-build`), negative tamper mutation caught (exit 1) and CRLF invariance verified (exit 0). Ready for integration into local `main` to unblock B1, H1, D1, D2, D3, C1, N1, R1, U1, P1. |
| Runtime state | Pure static files and in-memory .NET checks; no background daemons, no pipes, no native sessions, no devices reserved. |
| Transfer | Handback to integration owner for merge of `m4/K0-01` and publication of contract SHA `ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581` in `docs/checkpoints/M4-ASSIGNMENTS.md`. |
