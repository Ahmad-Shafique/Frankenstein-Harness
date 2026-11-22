# Build state

## Active slice · unattended packaged CSV run

- **Task ID:** M5-CSV-AUTONOMOUS; keep normal package `/run-csv` self-completing while preserving deliberate steering checkpoints in explicit steering tests.
- **Baseline candidate:** clean `build/release-closeout-integrated` at `f1c7fa92ffdec16196fa0899a2e205b1c100da73`; qualified package SHA-256 `5541E0998401BD7949E465266FA8F8FF3375D47AF7BC33EACF787ECDF74CE9F4`.
- **Assisted package evidence:** On the exact qualified package (`f1c7fa9`, SHA-256 `5541E0998401BD7949E465266FA8F8FF3375D47AF7BC33EACF787ECDF74CE9F4`), run `89017b6e-0673-4fe8-a610-1ea516adfa48` completed after `Preserve quoted fields.` and `/steer task:import Keep the column order.`. `/report` returned accepted commit `26b434669020f1b9599e5dcdb3685bc1b1767509`, matching the run ref. The selected dirty checkout remained unchanged and an unsupported fixture was rejected. Dashboard/tray behavior was not exercised; this is assisted progress only. Receipt: `artifacts/evidence/M5/befa9e9493144d73aaca61f600b371a8/packaged-coordinator-flow.json` and `.log`, also listed in `offline-acceptance-evidence.json`.
- **Diagnostic:** The first deep evidence-path coordinator run stopped with `Project run stopped (IOException)`; the same flow passed with short Git and coordinator paths under `C:\Users\User\Desktop\Harnesses\pco2`.
- **Implementation:** Normal `serve` now skips the planner-repair, draft-write and importer-direction waits; `--steering-test` preserves them for deliberate steering runs. `Start-Harness.ps1` remains on the default path. The three steering scripts opt in, and `test-package.ps1` now launches a fresh CSV fixture without steering, checks completion, and compares `/report` with the accepted ref. Source and test edits are pending a clean checkpoint.
- **Focused checks:** Solution build passed with 0 warnings/errors. Project launch and Gherkin acceptance passed with `--steering-test`; steering tests passed for normal and post-draft-recovery scenarios. Windows pipe tests required current-user pipe access outside the sandbox. The new packaged default-mode path still needs the post-commit package/Release run.
- **Latest sibling state:** `rc` is clean at `42c1cca918b5561f3a0cf58a36675d6e334b4ea1`; Sol's changes are committed separately and remain outside this release candidate.
- **Next verification:** Inspect and commit this task-owned slice, then run one full `eng/verify.ps1 -Scope Release` on the clean candidate. That package run exercises default CSV completion without prompts. Recreate the acceptance index for the resulting package only after automation finishes.
## Active release closeout · reconciled candidate

- **Goal status:** Active; following `handover/RELEASE-CLOSEOUT.md`.
- **Candidate:** `C:\Users\User\Desktop\Harnesses\release-integrated`, branch `build/release-closeout-integrated`; reconciled implementation is based on `bcb6d0dba197011795e832fcca62e7c89b973572`. Candidate SHA and qualification are recorded by each Release manifest and in the shared closeout.
- **Reconciliation:** Used the primary checkout's latest implementation and approved planner workspace as the integrated source because they contain the later policy-driven plan revisions, reviewer-capacity forecasting, and usage work. Kept the original primary checkout and `release-check` intact. Ported the reproduced short final-check worktree fix and a dedicated regression contract. The sibling `rc` compact-prompt changes remain unverified and were not ported.
- **Requirement comparison:** The original 14 rows are mapped in `docs/RELEASE-STATUS.md`. This candidate includes the source and contract changes for steering, usage, commands, background coordination, model catalog and switching, parallel repair, 1–20 staffing, crash recovery, operational controls, provider adapters, and checkout handling. The approved deadline, Auto/Manual, reviewer-capacity, skill snapshot, live-revision, and planner-workspace changes are included. The suggestions document was not used.
- **Recovery focused check:** Passed on clean candidate `684d70e9de934926a9dbb027bca024040273b609` with 0 build warnings/errors; verified the prior 216-character path shape, intentional exit 1, cleanup, accepted-ref stability, and unchanged checkout. Receipt: `artifacts/evidence/M0/874af6fe5d6440948bcff3b7828674d6/manifest.json`.
- **Planner focused check:** Passed on clean candidate `684d70e9de934926a9dbb027bca024040273b609` with 0 build warnings/errors; exercised discovery, plan repair, capacity, steering, safe revision, restart, parallel DAG execution, and one final check. Receipt: `artifacts/evidence/M0/7b82ddf69d0c4384a7ab0655e55d7bcb/manifest.json`.
- **Release diagnostic:** The first broad Release failed at command 36/36, `eng/test-policy-mutations.ps1`; all 35 preceding commands passed. The `stale-lease` mutation anchor matched multiple identical guard expressions after the reconciled `WorkQueue` added suspension checks. The selector is being scoped to `WorkQueue.Release`; the package step was not reached. Receipt: `artifacts/evidence/M5/5749f2a29bdd407aae29d46293699e63/manifest.json`; first failing log: `artifacts/evidence/M5/5749f2a29bdd407aae29d46293699e63/policy-mutations.log`.
- **Remaining:** Commit the mutation-anchor fix and this checkpoint; repeat focused recovery and planner checks on the clean SHA, then rerun broad Release because its inputs changed. Continue independent packaged evidence afterward. Tray reopen, credentialed providers, a separate Windows profile, and power/sign-in transitions need the named external sessions described in the closeout.

All 36 automated Release commands passed on clean candidate `2c728a20ff08d9fbf5bc70abb56f78e582bf791f`. Release exited with a blocked receipt because the full runbook checklist is still open. No verification process is in flight. See docs/checkpoints/M5.md.

The package and Release receipt are under `artifacts/evidence/M5/1e2b126662de46dc8548d87a02b2646f`. On Windows with current-user named-pipe access, run `powershell -NoProfile -File eng/verify.ps1 -Scope Release` from a stable checkout to repeat the automated checks.

The earlier Release attempts under `artifacts/evidence/M5/7481922394ad46fa80fb110f939ee042` and `artifacts/evidence/M5/4028da92d3274d5b86568f59f0b4ff41` are diagnostic only. The first exposed a null process exit code under Windows PowerShell. The second stopped when the verifier detected the commit change for that fix.

Tray reopening and a real sign-in transition require an interactive Windows surface with taskbar access. The remaining release requirements are in `docs/RELEASE-STATUS.md`.

## M3 · desktop project model pickers

The desktop project model pickers passed interactive fixture verification. The M3 suite passed all 15 commands on clean commit `668a4e913ff73962d5f04c246dffd313967ae416`. See `docs/checkpoints/M3.md`.

## M3 · application model defaults

All 15 M3 commands passed on clean commit `25efab0ce24800e84b7e6318a864c77086da3b94`. The Windows project-launch test verified persistence, per-role overrides, and snapshot isolation. To reproduce, run `powershell -NoProfile -File eng/verify.ps1 -Scope Milestone -Milestone M3`. The next model configuration slice is updating open pickers when the catalog changes.

## M3 · refresh open model pickers

All 15 automated M3 commands passed on clean commit `2c6e5db6a27ba463b4a77c1bb53d149c8f11ed91`. Interactive fixture verification confirmed that withdrawing a route updates the open dialog while preserving unsaved selections and duplicate workers. See `docs/checkpoints/M3.md`. Manual catalog import remains open.

## M3 · manual provider catalog

All 15 M3 commands passed on clean commit `f5b57bf0bdcc5a86078cd313cd00a89a248f9a4d`. The offline provider test verified persisted manual imports, replay, launch snapshot isolation, and five bounded completions with no discovery traffic. See `docs/checkpoints/M3.md`. Automatic discovery on coordinator startup remains open.

## M3 · automatic provider discovery

All 15 M3 commands passed on clean commit `a30f459852e9ea896af1583d7b4eef102f1d3585`. The Windows pipe startup fixture verified a refreshed connection, an unavailable connection with a retained cache and timestamp, and an untouched manual connection. See `docs/checkpoints/M3.md`.

The first M3 attempt stopped in the approval recovery fixture because its restart prohibited provider discovery as well as completion. The updated assertion expects one discovery and still requires exactly one completion across both coordinator sessions.

## M5 · run usage drill-down

All 15 M3 commands passed on clean commit `5c7aa85c0a635bc3e83a59735f0caf7d824bbe4e`. The interactive Windows fixture verified the usage dialog and model-to-task grouping. See `docs/checkpoints/M5.md`. Streaming replay, latency and outcome detail, and currency accounting remain open.

## Planner workspace · deadline forecast

Implemented core staffing forecasts on `fe745ab11f1f646488bbf0084e0912fb2ef297a8`. The clean policy suite passed its baseline and killed all ten targeted mutations, including the exact-deadline boundary. M3 passed all 15 commands in the primary checkout with the user’s pending handover documents present. The nested worktree M3 attempt hit an IOException in the provider approval fixture and timed out. See `docs/checkpoints/M3.md`.

Next, persist per-run deadlines and Auto or Manual ownership, expose the recommendation in status, and connect eligible staffing decisions to the worker queue.

## Planner workspace · run staffing controls

On `3baebba982e31c0e4d8ec40da3dbe74a714fcbe4`, M3 passed all 15 commands with the pending user handover documents in the primary checkout. The clean Policy scope passed all 11 targeted mutations, including the manual override mutation. See `docs/checkpoints/M3.md`. Next, feed skill and policy inputs to planner turns and build out the planning panel.

## Planner workspace · planner policy snapshots

All 15 M3 commands passed on `bff8d2283c8f323e60e20b7801bac0b5e70cc7b9` with pending user handover documents in the checkout. Simulated providers received the deadline, skill snapshot, and explicit instructions. Their estimated CSV plan set the staffing recommendation. See `docs/checkpoints/M3.md`. The next desktop slice exposes these settings and adds Markdown preview and activation.

## Planner workspace · planning panel

All 15 M3 commands passed on `0fe3c3388d2993dad298497ad6699f8d78f662b3` with pending handover documents. The planning dialog and native file picker opened in the Windows fixture. The automation surface could not reliably confirm focus in the picker, so interactive preview and activation remain open. See `docs/checkpoints/M3.md`. The next desktop slice is the pinned planner header and conversation layout.

## Planner workspace · dashboard layout

All 15 M3 commands passed on `f538e2dc57d7bfbb012a8d3989bfc90cfd6323c3` with pending handover documents. Interactive Windows verified the pinned planner and switch from conversation to the accepted plan. Minimum-size and tray reopening evidence remain open. See `docs/checkpoints/M3.md`.

## Planner workspace · staffing on integration

All 34 M4 commands passed on `33e42aaa815ab4793be184a39e9444fcf35c9a8a` with pending handover documents in the primary checkout. Integration publications now update the recommendation atomically with completion and adjust the attached queue in Auto. See `docs/checkpoints/M4.md`. Active task effort updates, provider capacity inputs, and policy-driven replanning remain open.

## Planner workspace · in-flight policy changes

All 15 M3 commands passed on `4dab75c7e7350f30a74de920198356da9ac19712` with pending user handover documents. The journal rejects stale initial plans at acceptance and the planner retries against the latest inputs. See `docs/checkpoints/M3.md`. Plan revisions after execution begins and variable project graphs remain open.

## Integrated Release diagnostic · usage replay

The second Release started on clean candidate `3f7e5a8ae72fe2833cfa37f5e1e7be729a7c61e0`. It passed the first 35 commands, then the policy mutation command failed on `usage-replay`; the preceding eight policy mutants were killed as expected. The mutation duplicated a streamed usage attempt, and `VerifyStreamingReplay` called `Single()` before its intended assertion, so the runner reported an unexpected exception. Packaging was not reached. Evidence: `artifacts/evidence/M5/551693c9304c4b0893f4c54fcd24ef37`, especially `usage-replay/stderr.log` and `policy-mutations.json`.

The replay contract now gathers matching details and asserts the single expected attempt through its named check. The mutation runner accepts optional `-MutationId usage-replay` to resume this failing case with its baseline; its default still runs the complete set. The affected critical-policy contract passed locally. Requalification on a new clean candidate is pending.

## Sibling build thread check

The `rc` branch is at `7d3f494`. Its Quick receipt passed 34 commands on dirty source SHA `9a83e918d297ad302f2f4295480ab0e70e66a0dd`; the branch now has eight modified files for smaller-context handoff rebuilding and configured route fallback. The designated candidate already has context-window preflight and compact task-context recovery. The newer `rc` changes remain unverified, so they are preserved separately and are not a release blocker.

## Integrated Release diagnostic · token mutation expectation

Broad Release on clean candidate `64d41026184baa4dc3bcd806bba221fe6b2aff2a` passed the automated contracts and the mutation baseline. The first nine mutants were killed as expected, including `usage-replay` and the corrected `stale-lease` case. The run stopped at `included-cache-tokens` before packaging. The mutant correctly failed the streamed-usage assertion because included cache tokens were added twice; the runner still expected a later general usage assertion, so it labeled this expected contract failure as unexpected. The `included-cache-tokens` and `included-reasoning-tokens` expected markers now point to that streamed-usage assertion. Evidence: `artifacts/evidence/M5/a99b8176b9784ae18484b5eb3bd821b0/manifest.json`, `policy-mutations.json`, and `included-cache-tokens/stderr.log`. Release requalification on the next clean SHA is pending.
