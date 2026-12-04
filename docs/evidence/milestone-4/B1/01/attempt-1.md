# B1 · Host-side concurrent thread state + review projection · attempt 01 · ready to integrate

## Assignment

| Field | Recorded value |
|---|---|
| Card / attempt | **B1 / 01** (MILESTONE-4-PARALLEL r5, resumed under r6/D11 two-executor dispatch). |
| Assignee / host | ZCode worker 1 (same agent as K0/01), Windows 10.0.26300 x64, .NET 9.0.300 (`F:\Tools`). |
| Claim base | `3e851f9` ("Ledger: K0 integrated at 1fe6448; issue wave-2 claims"). |
| Contract | **M4/1** = `ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581` (K0, integrated at `1fe6448`). |
| Branch / worktree | `m4/B1-01` at `F:\Harnesses\m4-B1-01`. |
| **Tested SHA** | **`00d42e57157494c92f7fbf6e8bb3b315795b2ecc`** (merge of main `77a1b46` into B1 work; all checks below ran at exactly this SHA, dirty: false before receipt commit). |
| Reserved paths | `src/Infrastructure/M4/Threads/`, `src/Coordinator/M4/Threads/`, card-local check `tests/ContractTests/M4ThreadStateContracts.cs` + `--m4-threads` registration in `tests/ContractTests/Program.cs`, this receipt. No other files touched (merge from main touched shared files as recorded by the integrator's commits). |

## What was implemented

### 1. Durable sidecar thread store — `src/Infrastructure/M4/Threads/`

- **`M4ThreadStore.cs`** — `m4-threads.json` sidecar store alongside legacy `fixture.json`. All writes serialize through a lock and persist via temp-file + `File.Move(overwrite)` swap (atomic on the same volume, no partial JSON on crash; orphaned `.tmp` cleaned on reopen). Thread lookups keyed strictly by K0's `(environmentId, localThreadId)` `M4ThreadKey`. **Never opens `fixture.json` for writing** — verified byte-for-byte by SHA-256 before/after migration in the check.
- **Checkpointed legacy migrator** — `MigrateFromLegacyFixture` converts legacy active + archived runs into M4 threads under stable synthetic keys `localThreadId = "legacy-<legacyRunId:D>"`:
  - **Archived sessions** migrate as `LegacyReadOnly: true`, group **Settled**, read position pinned at the end (`LastReadEventSequence = cursor`), and with **zero recorded completions** (`RecordedCompletions = []`, `LatestRootCompletionId = null`) — so **no retroactive review items are ever created** and a legacy archive can never flood Needs attention. This is the concrete flood-avoidance mechanism.
  - **Legacy active run** migrates preserving its real lifecycle: still-running → Working; terminal (completed/cancelled/rejected) → exactly **one** root completion (`legacy-active-<runId>`) producing one genuine review item; paused → recovery decision pending. Pending legacy approvals (`ToolAction` with `Approval == Pending`) carry over as `PendingApprovalIds` so an outstanding decision survives migration.
  - **Interrupted-migration retry**: before the first per-run commit the store persists `Migration.Status = "in_progress"` with `SourceFixtureSha256`; each committed legacy run is appended to `MigratedLegacyRunIds` **in the same atomic write** as its thread. A crash midway leaves a consistent checkpoint; rerunning skips already-migrated runs and converges to the identical end state. A completed migration is a byte-level no-op when `fixture.json` is unchanged (same digest + same run set).
  - Route resolution reuses `SessionRouteDisplay.Resolve`, so legacy unbound runs display "unknown" exactly as S12 defined.
- **`M4ThreadStoreModels.cs`** — document/thread/migration/characterization records serialized with K0's `M4ContractJson` (camelCase, snake_case enums), so the sidecar is readable by any M4/1 consumer.

### 2. Review projection + upstream hold — `src/Coordinator/M4/Threads/M4ReviewProjector.cs`

- `Project` derives the three groups strictly in the strategy's priority order: outstanding decisions (approval > question > recovery) → **Needs attention**; unreviewed root completion → **Needs attention / Ready for review**; running work → **Working**; otherwise **Settled**. Exactly one review item per latest root completion (`PendingReviewCount` is 1 or 0); child completions never create one; reviewed ID persists (`ReviewedCompletionId`) so reading/elapsed time/reconnect cannot clear a review.
- `GroupForSidebar` sorts Needs attention by decision priority (approval → question → recovery → review), then recency; Working and Settled by recency — matching the "Needs attention takes the available height / Working anchored above Settled" layout.
- **`EvaluateUpstreamAutoSettle`** implements A0's finding: upstream T3 `ThreadSettlementService` auto-settles on PR merge/inactivity, so the durable pending-review hold lives **here**. Auto-settle is refused with `pending_review_hold`, `pending_decision_hold`, or `active_work_running` until a human settle lands. Reading the transcript and 7 days of clock advance do not release the hold (proven across restart in the check).
- **U1 announcement string policy adopted** (C1 pattern): `M4AnnouncementStrings` mirrors `integrations/t3/accessibility/core/strings.ts` exactly — `{title} is ready for review.` / `… on {host} is ready for review.` (preferHostContext), `{title} needs your approval.`, `{title} asks a question.`, `{title} needs a decision.`, `{title} is working.`, `{title} was settled.`, priority decisions(3) > review(2) > status(1), `{kind}:{title}` dedupe keys, and the one-element row label (`renderThreadRowLabel`). C1/N1 should call these instead of composing strings; no K0 fixture bytes were touched (verified: `git diff main -- tests/fixtures/m4/contracts docs/contracts/m4` is empty).

### 3. Command surface — `src/Coordinator/M4/Threads/M4ThreadCoordinator.cs`

Host-authoritative, per-thread, `commandId`-idempotent commands: `SubmitTurn`, `RecordDecisionRequested`, `ResolveDecision` (approve/deny; a denial records a visible root completion so it stays in Needs attention for disposition), `RecordCompletion` (root/child, dedup by `(threadKey, completionId)` even across different commandIds), `MarkReviewedAndSettle` (fenced to `LatestRootCompletionId`, persists `reviewedCompletionId` + undoable `M4SettlementRecord`), `RequestChanges` (same thread back to Working, `RestartsNativeWork: true`), `UndoSettlement` (exact `settlementId` + `reviewedCompletionId` match; refused with `newer_decision_present` / `newer_work_running` / `stale_settlement_id`; never restarts native work), `UpdateReadPosition` (per-account monotonic; never clears review). Common gates in `TryGateCommand`: revoked viewer → `rejected_denied(viewer_revoked)`, foreign account → `account_mismatch`, legacy read-only → `legacy_read_only`, unknown thread → `rejected_unavailable`, then exact-`commandId` dedup replaying the **identical persisted receipt** with `EffectApplied: false`. `ReplayEvents` delegates to K0's pure cursor evaluator over the per-thread event log (gap → resync with `preserveLocalDraft`). `ExecuteCommand` dispatches raw K0 `M4CommandEnvelope`s. Every mutation is durable: the check reopens the store from disk between steps.

## Check outputs (all at tested SHA `00d42e5`, merged tree)

| # | Check | Command | Result |
|---|---|---|---|
| 1 | Full solution build | `dotnet build Harness.sln -v q` | **Build succeeded, 0 Warning(s), 0 Error(s)** |
| 2 | **Legacy Sessions regression (required)** | `powershell -NoProfile -ExecutionPolicy Bypass -File eng\verify.ps1 -Scope Focused -Check Sessions` | **16/16 PASS** (all sixteen S12 assertions green; evidence `artifacts/evidence/M0/5931c6d0…/manifest.json`) |
| 3 | **New B1 check** | `dotnet run --project tests/ContractTests --no-build -- --m4-threads` | **exit 0, 51/51 PASS** |
| 4 | **K0 contract regression (required)** | `dotnet run --project tests/ContractTests --no-build -- --m4-contracts` | **exit 0, 502/502 PASS** |
| 5 | H1 merged-card regression | `dotnet run --project tests/ContractTests --no-build -- --m4-environments` | exit 0, 74/74 PASS |

`--m4-threads` coverage (51 assertions in 9 scenarios, every scenario reopens the sidecar from disk to prove durability):

- **Legacy active/archive migration** (9): characterization is read-only; migration completes without touching `fixture.json`; archives land Settled/read/no-review; archived writes refused `legacy_read_only`; legacy `FixtureJournal.ListSessions` unchanged alongside the sidecar; a terminal active run keeps exactly one review across restart.
- **Interrupted-migration retry** (2): simulated crash after 1-of-3 commits leaves consistent `in_progress` checkpoint on disk; retry converges **byte-for-byte** (canonical JSON equality) to the clean single-pass migration — no duplicate threads or reviews; a third run is a no-op.
- **Concurrent threads** (5): three threads (two hosts sharing `localThreadId` "thread-alpha") keep independent cursors all starting at 1; child completion keeps parent Working; sidebar orders `approval_needed` before `ready_for_review` and isolates the same `localThreadId` across environments; per-thread replay never leaks the other thread's events; revoked viewer refused.
- **Upstream auto-settle hold** (3): blocked while working; **still blocked after reading + 7 days + restart** (`pending_review_hold` for both PR-merge and inactivity hints); released cleanly by an explicit human settle.
- **Approval survives settling a distinct result** (3): settle while approval open → group stays Needs attention/`ApprovalNeeded` with `reviewedCompletionId` persisted and `pending_decision_hold` up; resolving the approval → Settled; denying a decision → visible root completion in Needs attention.
- **K0 vectors on the persisted coordinator** (27): all 17 `review/*` step expectations, all 5 `idempotency/*` receipts (including duplicate-replay identical `receiptId`, stale fence, revoked denial), and all 5 `cursor/*` responses pass **unchanged from `tests/fixtures/m4/contracts/`** against the real store + coordinator.
- **Post-restart race** (2): duplicate settle command across a restart replays identical receipt id with no second effect; a stale settle of the older completion is rejected and the newer completion stays Ready for review.

## K0 open question — sidecar vs embedded: **DECIDED: sidecar file next to fixture.json**

**Decision**: M4 thread state lives in a dedicated `m4-threads.json` **sidecar next to `fixture.json`** in the coordinator directory, not as an embedded v2 section of the legacy journal.

**Rationale**:
1. **Legacy isolation by construction** — M3's `FixtureJournal.State` is a 30-field record at the heart of 16/16 Sessions assertions and dozens of receipts. An embedded section would touch its serializer for every scenario (M3 fixtures, handoff bundles, pipe protocol), risking regressions B1 is specifically required not to cause. The sidecar keeps `fixture.json` untouched — proven byte-identical by hash in the check.
2. **Interrupted-migration retry** — a checkpoint field (`Migration`) needs its own write cadence independent of legacy receipts; embedding it would force a legacy-file write per migration step. The sidecar's atomic temp-swap gives the per-run checkpoint semantics for free.
3. **Two-writer rule** — the runbook gives each durable state a single writer. `fixture.json` stays owned by `FixtureJournal` (legacy single-run model); `m4-threads.json` is owned by `M4ThreadStore` (multi-thread M4 model). No lock ordering between them is needed because the migrator only **reads** the legacy file.
4. **Consumer clarity** — C1/N1/R1 read thread state from one small document using the M4/1 JSON conventions they already parse, instead of a 30-field legacy record.

**Cost recorded**: the two models can in principle diverge (legacy run continues via old paths while M4 threads evolve). Mitigation adopted for B1 scope: the migrator keys migrated threads by `legacy-<runId>` and is idempotent per legacy-run digest; a future re-sync hook (integrator decision, see open questions) can re-run `MigrateFromLegacyFixture` after any legacy mutation — it converges without duplicating reviews.

## Deviations / notes

- Commit `55c5c26`'s message says "(52 PASS)"; the exact stable count is **51** (verified twice). The receipt and checks are authoritative.
- Merge with main (`77a1b46`) brought U1/H1/P1/C1; the single conflict was `tests/ContractTests/Program.cs` selector registration — resolved by keeping **both** `--m4-threads` and `--m4-environments` blocks; K0 fixture bytes unchanged (`git diff main` empty for `tests/fixtures/m4/contracts` + `docs/contracts/m4`).

## Open questions for consumers

1. **R1** (shared reading/undo): the sidecar already persists per-account `ReadPosition` and the settlement record with `UndoExpiresAt = settledAt + 15s`. Does R1 want the transient-expiry sweep enforced in the coordinator (`UndoSettlement` currently keys only on `settlementId` + fences, so a late-but-explicit undo still works), or should expiry become a hard rejection? Also: should `ReadPosition` for migrated legacy threads be duplicated for a second signed-in account, or lazily created on first read (current: lazily)?
2. **E1** (integrated routing/recovery): `M4ThreadCoordinator` is `FixtureJournal`-adjacent but not yet wired into `FixtureServer`'s dispatch path. For the E1 pilot, should the coordinator run **beside** the legacy journal (dual-write: commands to M4 coordinator, events mirrored) or should B1 own a switch? The sidecar write path is already crash-safe (temp-swap) but E1 should exercise process-kill mid-command before the pilot.
3. **C1/N1**: use `M4AnnouncementStrings` (exact U1 strings) off `M4ReviewProjector.Project`/`GroupForSidebar` output; `M4SidebarThreadEntry` exposes identity + projection + cursor + updatedAt. Confirm the section ordering key (decision priority then recency) matches the visual spec, and whether Settled needs the settlement's `UndoExpiresAt` surfaced for the transient Undo chip countdown.
4. **H1**: migrated legacy threads use synthetic `localThreadId = "legacy-<runId:D>"` under the host `environmentId`. If H1's environment registry assigns different environmentIds per enrollment, confirm the registry is stable across re-enrollment so these keys never relocate (K0 identifiers invariant).
5. **Integrator**: sidecar growth is unbounded per thread (full event log). Fine for B1 scope; R1/E1 volumes may want a compaction policy (e.g., fold events below `EarliestAvailableSequence`), which would interact with K0 cursor gap vectors — propose before implementing.

## Worker takeover record

| Record | What a replacement needs |
|---|---|
| Assignment | B1/01, base `3e851f9`, contract M4/1 `ab5716fd…`, branch `m4/B1-01`, reserved paths as above. |
| Recoverable work | All committed through `00d42e5` + receipt commit; no untracked product files. |
| Current result | All five verification rows green at the tested SHA (table above). Ready to integrate. |
| Runtime state | Pure file-based fixtures under temp dirs; no daemons, pipes, devices, or credentials. |
| Transfer | Integration owner: merge `m4/B1-01`, record tested SHA `00d42e5`, release B1 reservations; C1/N1 can bind the projection immediately off the merged tip. |
