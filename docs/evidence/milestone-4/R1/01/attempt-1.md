# R1 · Shared reading position + review undo + persistent recovery · attempt 01 · ready to integrate

## Assignment

| Field | Recorded value |
|---|---|
| Card / attempt | **R1 / 01** (runbook slice R; targets **M4-16** undo semantics, **M4-17** read position / Since-you-last-looked). |
| Assignee / host | ZCode worker 1 (same agent as K0/01 + B1/01), Windows 10.0.26300 x64, .NET 9.0.300 (`F:\Tools`). |
| Base SHA | `28a5629` ("Ledger: B1 integrated at 012a4ad; issue R1 attempt 01"). |
| Contract | **M4/1** = `ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581` (K0). Foundation: B1 integrated at `012a4ad` (`src/Coordinator/M4/Threads/`, `src/Infrastructure/M4/Threads/`, `--m4-threads` 51/51). |
| Branch / worktree | `m4/R1-01` at `F:\Harnesses\m4-R1-01`. |
| **Tested SHA** | **`784b62219aa661549550d000d01522ec30edacc0`** (clean tree at verification; receipt commit follows). |
| Reserved paths | `src/Coordinator/M4/Reading/` (created), `src/Infrastructure/M4/Reading/` (created), card-local check `tests/ContractTests/M4ReadingContracts.cs` + `--m4-reading` registration in `tests/ContractTests/Program.cs`, this receipt. **B1's files untouched** (`git log --stat` confirms; all composition done from R1's side). |

## What was implemented

### 1. Read position store — `src/Infrastructure/M4/Reading/` (`M4ReadingStore.cs`, `M4ReadingStoreModels.cs`)

Durable sidecar **`m4-reading.json`** next to B1's `m4-threads.json` (never mutates either sibling; atomic temp-file swap on every write, orphan `.tmp` cleaned on reopen). Holds, all keyed `(accountId, environmentId, localThreadId)`:
- **Entry anchors** — captured pre-link position + provisional read position for active deep-link sessions;
- **First-class undo records** — `settlementId` + `reviewedCompletionId` + settled-by account/client + `SettledAt` + **hard `ExpiresAt` = SettledAt + 15 s** + `UndoneAt`/`UndoneByCommandId`;
- **Announcement ledger** — per account/thread/`{kind}:{title}` last-announced instant (U1 5 s dedupe mirror);
- **R1 command receipts** — every adjudication (including rejections) persisted, so retries replay the identical receipt id across restarts;
- **Reopened-review markers** — persistent Settled recovery state;
- **Since-you-last-looked divider records** — frozen anchor sequence + last reconnect instant.

### 2. Reading + undo authority — `src/Coordinator/M4/Reading/M4ReadingCoordinator.cs`

Composes over B1's `M4ThreadCoordinator` (thread state stays single-writer in B1; R1 owns reading session semantics). Public surface:
- `OpenReadingView` — restores durable position, freezes the **Since-you-last-looked divider** at `lastRead+1` (lazily created per account on first open; **never moved by new events** — a live reader stays anchored above the tail and the window grows instead), reports active deep-link session, reopen marker, U1 reconnect-quiet window (1500 ms) for jump offers, and jump suppression reason (`reconnect_quiet` / `no_unseen`).
- `RecordRead` — explicit forward commit, monotonic, delegates the durable write to B1's `UpdateReadPosition` (single writer preserved); clears the divider when the reader passes it.
- `JumpToLatest` — user-initiated advance to the live tail; closes the divider.
- **Deep-link journey** — `BeginDeepLinkEntry` captures the pre-link position; reads inside the linked view are **provisional only** (durable position untouched, so entry can never advance past skipped content); `RestoreDeepLinkAnchor` (Back) discards provisionals — the durable position never moved, so restore is exact without any backward write; `CommitDeepLinkProgress` is the explicit "continue from here" that commits forward through B1's monotonic write.
- `SettleReview` — wraps B1 `MarkReviewedAndSettle`; on Applied creates the first-class undo record with hard expiry.
- `UndoSettlement` — adjudication in documented order: duplicate-receipt replay → revocation/account gates → unknown settlement → **already undone** (racer convergence) → **newer completion** (permanent bar; **completion beats undo**) → **newer pending decision** → running work → **HARD expiry** (`undo_expired`) → delegate to B1's fences. Rejection receipts carry the live projection so both clients converge.
- `RecoverReview` — persistent Settled action: re-opens a settled item **as review** (marker + `ReviewReopened` in the view) WITHOUT unsetting and WITHOUT restarting native work (`RestartsNativeWork` always false, `ReviewedCompletionId`/settlement intact). Survives the transient undo window indefinitely; idempotent by commandId.
- `ObserveAnnouncement` — host-side mirror of U1's announcer dedupe: same `{kind}:{title}` never re-announces within **5000 ms**, shared across clients so a second device and a reconnect converge (no repeat announcements of seen transitions).
- **Cross-device scope**: every record keyed `(accountId, environmentId, localThreadId)`; positions and dividers created **lazily on first read from that account** — nothing duplicated at migration time (verified: seeded/migrated threads start with zero per-account positions).

### 3. Contract check — `tests/ContractTests/M4ReadingContracts.cs` (`--m4-reading`, 34/34 PASS)

Eleven scenarios, each composing fresh coordinators over real sidecars on disk and re-opening from disk to prove durability: lazy positions + live-anchor growth (4), deep-link capture/restore/commit (4), jump-to-latest (1), reconnect suppression + two-client announcement dedupe (3), undo happy path with native work untouched (2), **hard expiry + rejected-receipt replay + exact-boundary admission** (3), **newer-completion / newer-decision / pure-expiry bars** (3), **two-client races** — concurrent undo (one winner, both views converge), same-commandId replay, completion-beats-undo (3), persistent recover-review + idempotency + unknown refusal (3), **restart durability** — settlement/divider/deep-link/undo across reopen + revoked refusal (4), **K0 vector reuse** — `review/active#step-read-transcript`, `review/completion#step-2-settle`, `review/completion#step-3-undo`, and `cursor/active` divider alignment pass unchanged through the R1 wrappers (4).

## Check outputs (all at tested SHA `784b622`, `--no-build`)

| # | Check | Command | Result |
|---|---|---|---|
| 1 | Full solution build | `dotnet build Harness.sln -v q` | **Build succeeded, 0 Warning(s), 0 Error(s)** |
| 2 | **New R1 check** | `dotnet run --project tests/ContractTests --no-build -- --m4-reading` | **exit 0, 34/34 PASS** |
| 3 | B1 regression (required) | `… --m4-threads` | exit 0, **51/51 PASS** |
| 4 | K0 regression (required) | `… --m4-contracts` | exit 0, **502/502 PASS** |
| 5 | H1 regression | `… --m4-environments` | exit 0, **74/74 PASS** |
| 6 | **Legacy Sessions regression (required)** | `powershell -NoProfile -ExecutionPolicy Bypass -File eng\verify.ps1 -Scope Focused -Check Sessions` | **16/16 PASS** (evidence `artifacts/evidence/M0/ada358f5…/manifest.json`) |

## The two B1-question decisions

1. **`UndoExpiresAt` is a HARD host-side rejection** (B1 asked: fence-only vs hard). `UndoSettlement` returns `rejected_stale` with reason `undo_expired` once `now > SettledAt + 15 s` — the fence alone would let a late client undo after the UI chip disappeared. Expiry is strictly-after (`== ExpiresAt` still admitted, asserted). Expiry never resurrects work or masks newer state: the newer-completion and newer-decision bars are checked **before** expiry, so a settlement superseded by any newer root completion or pending decision is permanently barred (`newer_completion_present` / `newer_decision_present`) even inside the window. Undo never restarts native work and never un-completes a run — it only restores the pending-review state.
2. **Lazy per-account read positions** (B1 asked: duplicate at migration vs lazy). Migrated/seeded threads start with **no per-account positions**; each account's durable position and Since-you-last-looked divider are created on that account's first open/read, keyed `(accountId, environmentId, localThreadId)`. Two accounts never see each other's positions; two clients of one account share them (the race tests use desktop + phone clients of the owner account).

**Race order rule (documented and tested): completion beats undo.** Adjudication checks the newer-completion bar before expiry, so when a completion lands before an undo adjudicates, the undo loses with `newer_completion_present` and both clients converge on the new pending review; when the undo lands first, a racing second undo gets `already_undone` and both clients converge on the restored review. Settling a distinct result while an approval is open continues to hold the thread in Needs attention (B1 semantics, re-verified via `--m4-threads`).

## Model choice recorded: recover-review, not un-settle

A settled item whose native turn already settled cannot be "unsettled" (that would imply un-sending native work). The persistent Settled action is therefore **re-open-as-review**: `RecoverReview` marks the settlement re-opened (`ReviewReopened` in `OpenReadingView`), leaving B1's `ReviewedCompletionId` and settlement record fully intact and native work untouched. C1/N1 render it as the persistent review affordance after the transient undo chip disappears.

## Seam notes / requests for B1 (non-blocking, composed around)

1. **Viewer-account read writes**: B1's `UpdateReadPosition` (and all its commands) gate writes to `Identity.OwnerAccountId`. R1's registry keys positions per account and can store them for any non-revoked actor, but forward-commit delegation to B1 only works for the owner account. Request: admit enrolled viewer accounts in B1's write gate (or bless R1's registry as the viewer-position authority — current state).
2. **`M4ThreadCommandResult` could expose the created `M4SettlementRecord` directly** (R1 currently reads it via `Projection.ActiveSettlement`) — a convenience field would drop one indirection.
3. B1 rejection receipts are not persisted in the thread store (applied ones are), which is exactly why R1 persists adjudication receipts registry-side — confirming this split as intentional keeps single-writer boundaries clean.

## Notes for C1 / N1 — host commands exposed (M4/1 names)

| Host capability | M4/1 command kind | R1 API | Notes |
|---|---|---|---|
| Record read position | `update_read_position` (existing M4/1) | `RecordRead` | Monotonic forward; on entry also call `OpenReadingView` to get the divider. |
| Jump to latest | `update_read_position` at tail | `JumpToLatest` | Closes the divider; host reports `JumpOfferSuppressedReason` (`reconnect_quiet` mirrors U1's 1500 ms). |
| Undo settlement | `undo_settlement` (existing M4/1) | `UndoSettlement(settlementId, expectedCompletionId?)` | Hard 15 s expiry; reason codes `undo_expired`, `newer_completion_present`, `newer_decision_present`, `newer_work_running`, `already_undone`, `unknown_settlement`. |
| Recover review (persistent, in Settled) | **proposed `recover_review` for M4/2** (not yet in the M4/1 `CommandKind` enum — contract change travels as a proposal per runbook; implemented host-side now via `RecoverReview`) | `RecoverReview(settlementId, targetCompletionId)` | Never restarts native work; surfaces as `ReviewReopened` in `OpenReadingView`. |
| Deep-link entry / back / continue | session flow | `BeginDeepLinkEntry` / `RecordProvisionalRead` / `RestoreDeepLinkAnchor` / `CommitDeepLinkProgress` | Entry never advances past skipped content; Back restores exactly. |
| Announcements | client-side delivery, host-side dedupe | `ObserveAnnouncement` + B1's `M4AnnouncementStrings` | One announcement per `{kind}:{title}` per 5 s window host-side; U1 strings only, never composed at call sites. |

## Open questions

1. **E1**: the reading coordinator composes over B1 per host directory; for the two-device pilot, confirm the pilot wires one `M4ReadingCoordinator` per coordinator state directory and drives it through the pipe path (the check exercises the in-process API the pipe layer will call).
2. **C1/N1**: `ReviewReopened` is per-account state; confirm the Settled row should render recovery per signed-in account (current) rather than host-global.
3. **U1**: host mirror uses exactly 5000 ms announcement + 1500 ms reconnect-quiet constants; if U1 tunes them, keep the C# constants in sync (`M4ReadingCoordinator.AnnouncementDedupeWindowMs` / `ReconnectQuietMs`) — or U1 can pass deltas and R1 reads them from a shared config in a later attempt.
4. **P1**: notification tap resolution should call `BeginDeepLinkEntry` (not `RecordRead`) so tap views never advance positions past skipped content — please consume that flow rather than raw read commands.

## Deviations / notes

- Intermediate commit `ca94105` compiled red (named-argument casing on `M4CommandReceipt`); fixed and amended into `cc03d31` before the check landed — branch tip history is green throughout.
- `SettleReview` gained an optional `settlementIdOverride` so K0's deterministic `review/completion` vectors pass unchanged through the R1 wrapper (step-2 asserts `stl-0010`).
- Rejected command receipts persist in R1's registry (not B1's thread store) — retries of a rejected undo replay the identical receipt, which the expiry test asserts explicitly.

## Worker takeover record

| Record | What a replacement needs |
|---|---|
| Assignment | R1/01, base `28a5629`, contract M4/1 `ab5716fd…`, branch `m4/R1-01`, reserved paths as above. |
| Recoverable work | All committed through `784b622` + receipt commit; no untracked product files. |
| Current result | Full battery green at the tested SHA (table above). Ready to integrate. |
| Runtime state | File-based fixtures under temp dirs; no daemons, pipes, devices, or credentials. |
| Transfer | Integration owner: merge `m4/R1-01`, record tested SHA `784b622`; C1/N1 can bind the reading/undo/recover commands immediately off the merged tip. |
