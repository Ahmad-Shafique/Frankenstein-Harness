# Build state

## DeepSeek API testing in the custom harness

The user supplied the Windows Generic Credential target `DeepSeek` (username `ds`) for testing the qualified package. The coordinator reads the password by target name. **Live discovery, completion, and role checks are complete** (23 November 2026) on the exact `edf6341` package (`1A9BB820…`):

- The probe listed `deepseek-flash` (DeepSeek-V4.1-Flash) and `deepseek-v4-pro` (DeepSeek-V4-Pro) from `https://api.deepseek.com`, and one bounded completion returned finish reason `stop` with DeepSeek-reported usage (54 tokens, request `b2df7dea-1191-4516-a648-626f46e8ea38`).
- `/provider add-deepseek ds1 DeepSeek` discovered both models on connection setup and listed them in `/models` alongside fixture routes.
- A provider-backed CSV run (`87c1a2d7-bc5a-46de-b9dd-52a8689ac253`, bounds 131072/8192) exercised planner, worker, and reviewer roles live: the plan was accepted on the first attempt, format plus parallel export/import workers integrated, the reviewer approved, and `/report` matched accepted commit `e7387f292a77bfaa3798dc777d2fca5ef1787fbf` on `refs/heads/harness/run-87c1a2d7bc5a46deb9dd52a8689ac253` while the disposable checkout stayed clean at its base. All 5 attempts succeeded with DeepSeek-reported streamed usage (3484 tokens settled of the 131072 budget); cost amounts are unavailable because no DeepSeek price list is configured.
- A first run with bounds 65536/1024 was rejected cleanly after both planner attempts truncated at the 1024 output cap (all reasoning tokens); the run bounded its repairs, recorded usage, and left the checkout untouched. Treat 1024 max-output as too small for reasoning-style planner models.
- The receipt, including all raw pipe transcripts, is `artifacts/evidence/M5/efb300ad5c1f4a82a7f393d0c2dc6291/deepseek-provider-observation-edf6341.json` with `deepseek-probe-receipts/`. No credential material appears in any receipt (checked against the live key).
- The user designated DeepSeek as the live test provider for this release on 23 November 2026. Route future credentialed harness checks through DeepSeek. Z.ai adapter coverage uses offline contracts.

Use the [shared provider catalog instructions](../README.md#shared-provider-catalog) to check for an existing DeepSeek connection, register the target if needed, and discover its model IDs. For one short live completion, follow the [DeepSeek connection probe](../README.md#deepseek-connection-probe) using the qualified package's `coordinator/Coordinator.exe` and an exact discovered model ID. Save the date, package digest, endpoint family, requested and resolved model, request ID, finish reason and reported token usage. Record planner and worker capability results separately when each role is exercised, following the Provider evidence row in [RELEASE-STATUS.md](RELEASE-STATUS.md). Keep the key in Credential Manager.

## Active feature slice · Z.ai GLM-5.3-Flash

- **Task:** M3-ZAI-GLM-FLASH; add an explicitly typed Z.ai connection, register the exact `glm-5.3-flash` model without claiming undocumented account discovery, keep the API key in Windows Credential Manager, and support bounded and streaming text completions.
- **Branch:** `build/release-closeout-integrated`; documentation-only checkpoint commits follow the tested clean source `edf63418d3fb8a601fd336c875f5ed96604e28c3` (`Fix Z.ai streaming metrics and bound reads`). The Release package was built and tested on that source SHA. The adapter integration remains in parent commit `dba721d744e5350bf6c7f71bfabc440751699e9d`.
- **Acceptance:** offline adapter contracts verify the official endpoint, bearer-key handling, model ID, bounded output, response usage, streaming, and that provider setup persists a manual route. Requalify the clean package because source changed. Do not probe the user's Coding Plan key from this custom harness: Z.ai restricts plan use to listed tools, and the Standard endpoint can use account balance instead.
- **Focused checks:** Zai passed clean on `edf6341`, including the Standard API endpoint, manual model route, usage, streaming, credential redaction, reasoning-first TTFT, and bounded reads after headers. Receipt: `artifacts/evidence/M0/68e20358828940be95b186c566b1dedf/manifest.json`. ProjectRecovery passed clean outside the sandbox, including the isolated `before-ref` interruption and restart: `artifacts/evidence/M0/baba70a8653d462d817940e730e2d2c7/manifest.json`. ProjectPlanning also passed on `edf6341` outside the sandbox: `artifacts/evidence/M0/1435959b334c4083b89cbb4e1820d10c/manifest.json`.
- **Coding Plan use:** Use the user-saved `Harness-ZAI-GLM` credential only in a Z.AI-listed client. The official tool guide lists OpenCode and documents the Coding Plan OpenAI endpoint `https://api.z.ai/api/coding/paas/v4`; the exact model is `glm-5.3-flash`. An OpenCode 2.4.0 isolated comparison was launched on 23 Nov 2026 with the saved key read transiently from Credential Manager and passed through its process environment. The user paused the goal while it was still running. No response or usage receipt was captured, the OpenCode process is stopped, and provider-side request/quota status is unknown. Do not count this as provider smoke evidence. See `docs/checkpoints/M0.md` and `../../handover/opencode-eval-incomplete/` for the resumable session/config and next action. Existing offline Z.ai contracts cover the Standard API adapter and do not exercise Coding Plan eligibility.
- **Clean Release:** Run `efb300ad5c1f4a82a7f393d0c2dc6291` on source `edf6341` passed all 37 commands, built with zero warnings/errors, passed the mutation baseline, and killed all 11 critical-policy mutants. Package SHA-256: `1A9BB820477999E2B073172400704A0E17088F6995BAD30F50DC54515EF8271F`. Release exit is blocked only by outstanding product evidence. Exact-package smoke `21ed41f2-ac35-4e37-97c6-54edd91ef3c9` completed 20 steps without steering and accepted `ce4eca3b6794cf8fc4b159cfd7e7f623ee5dd2ad`, matching the run ref and preserving the seed checkout.
- **Acceptance:** The package-specific index is at `artifacts/evidence/M5/efb300ad5c1f4a82a7f393d0c2dc6291/acceptance-index.json`; 5/14 original rows and 2/2 supporting items are signed under the revised provider criterion. The refreshed 87-payload bundle is `../../handover/CustomHarness-Handover-edf6341-evidence-r3.zip`, SHA-256 `761bad45f5f72125f2c0971b4604890e735206a66c3dbf8e9611bbfa80ce60a8`. Exact-package partial evidence is in `interactive-steering-launch-edf6341.json` and `interactive-steering-observation-edf6341.json`. UI checks visibly rejected `/workers 0`, `21`, and `abc`, accepted `20` in Manual mode, delivered the first direction, and observed the hidden dashboard run advance from plan acceptance through `write draft schema` without further input. Direct tray reopen was not observed. The second direction was sent through the coordinator pipe after UI input failed; the same run recovered through `Start-Harness.ps1` and reached 20/20, but `/report` had no accepted commit because the run had no `ProjectContext`; the checkout remained clean at its base. A separate project-bound run `c4ba9aba-cd89-4dcf-9aa7-74a784b2612d` completed 20/20 through the exact packaged coordinator; `/report` matched accepted commit `c1c4dd83b2924dec91d731fcbfb4914e891e856d` and left the checkout clean at base `6dd6e96136a7a9165045fe03c2dc45f567842cd7`. Its receipt is `interactive-project-smoke-edf6341.json`. Computer-use retry failed with cursor access denied and monitor capture `0x80070057`. Those checkout observations used offline fixtures. Nine original acceptance rows remain open. See the evidence index for partial observations and the next interactive requirement.
- **ProjectRecovery environment finding:** The first Release attempt and focused retry received `UnauthorizedAccessException` from child-process named-pipe access inside the managed sandbox. The identical fixture passed outside the sandbox; `CurrentUserOnly` security is unchanged. Receipts: failed focused `artifacts/evidence/M0/84731c7600d94a3ba762fcefedefab05/manifest.json`; clean outside-sandbox pass `artifacts/evidence/M0/baba70a8653d462d817940e730e2d2c7/manifest.json`.
- **Next action:** Two rows remain, both narrowed to user-gated steps. Windows lifecycle: a real overnight sleep/wake transition was already exercised with the coordinator surviving and its run completing 20/20 (Power-Troubleshooter event in `lifecycle-receipts/04-power-transition.json`); the Startup shortcut (`Custom Harness Coordinator.lnk`, lifecycle-state, run `383667db` persisted) is armed so a reboot+sign-in completes the sign-in leg — after signing, disable it with `Start-Harness.ps1 -SignIn Disable -StateDirectory <lifecycle-state>`. Account transitions and a separate Windows profile still need a disposable environment or user assistance. Checkout and secrets: the pipe DACL (single ALLOWED ACE for the creating user) is captured in `lifecycle-receipts/01-pipe-security-descriptor.json`; the runas /user:Ftm negative connect attempt still needs its credential prompt completed (or a disposable environment). Everything else on the original 14-row checklist is signed on the exact package (see `steering-ui-tray-observation-edf6341.json` and `picker-parity-observation-edf6341.json`).

## Historical M5 checkpoint · provider secrets and packaged execution · source 7a93a69

The [shared release closeout](../../handover/RELEASE-CLOSEOUT.md) is authoritative for the current branch head, tested SHA, release manifest, package digest, acceptance count, and next action. Check it before resuming; do not copy those changing identifiers into this source file.

- **Task:** M5-CSV-AUTONOMOUS; ordinary packaged `/run-csv` completes without manual input while deliberate steering checkpoints remain available in explicit steering tests. The latest focused assertion strengthens offline provider-secret handling.
- **Runbook checkpoint:** The M0 builder-resumption mechanics were exercised from tested source `7a93a691be428204ef16ae0666d3bd47b6221967`. The red/recovery, preserved-edit interruption, green-commit/no-receipt recovery, and post-commit M2 interruption/resume records are under `artifacts/evidence/M0/resumption-drill-6002d175616c467d86ffd108af0524ab/`. The temporary worktree was removed after its diff was captured. The fresh GLM 5.3 context and OpenCode comparison remain open; see `docs/checkpoints/M0.md`.
- **Implementation:** Normal `serve` skips planner-repair, draft-write, and importer-direction waits. `--steering-test` preserves them. `Start-Harness.ps1` stays on the normal path. Steering scripts opt in. `test-package.ps1` launches a fresh CSV fixture without steering, checks completion, and matches `/report` to the accepted ref.
- **Concurrency contract:** `CodingRunContracts` runs 21 independent Git fixture tasks behind a synchronization barrier at each limit from 1 through 20. `QueueContracts` also holds active leases while raising the limit from 1 to 20, then lowers it to 1 and verifies orderly drain before the waiting task is admitted. The current Release's contract log covers invalid and out-of-range limits, active lease transitions, and persistence. Its workers fixture checks queued-worker changes across restart. Packaged UI validation and live resize interaction remain open.
- **Provider secrets contract:** `eng/verify.ps1 -Scope Focused -Check ProviderSecrets` builds only the contract project and exercises the configuration refresh fixture. It rejects a synthetic credential in request bodies and checks coordinator messages and persisted files for credentials or sensitive response bodies. Clean tested source `7a93a691be428204ef16ae0666d3bd47b6221967` passed this focused check and the complete Release suite; receipt: `artifacts/evidence/M0/420da45258fa41c6b6a64ae7e3f215cd/manifest.json`.
- **Assisted continuity observation:** Restored run `4c70a542-200e-4c2b-83f4-6d899def7282` completed 20/20 after `Preserve quoted fields.` and `/steer task:import Keep the column order.`. `/report` accepted `67f29043aba71726da7e2dc5f4260b4c689b0827`, matching the run ref. The displayed packaged `Desktop.exe` matches the Release ZIP entry, but the fixture belongs to the prior M5 evidence tree and the coordinator executable was not independently identified. This observation does not sign off unattended UI progress or tray reopening.
- **Qualification snapshot:** Clean Release run `1b7a462b27ca49fa93fcd581022bcc31` tested source `7a93a691be428204ef16ae0666d3bd47b6221967`: 37/37 commands passed, baseline passed, 11/11 critical-policy mutants killed, package SHA-256 `A04746849D2D43917129B89D0C5C3B71EAA5177AAE799A527DA3686DDFC19C72`. Its exit is blocked only by open product sign-offs. Requalify if implementation, dependencies, test inputs, or verification scripts change.
- **Acceptance snapshot:** The exact new package has 0/14 original requirements and 1/2 supporting items signed. The new package-specific index records partial provider, secrets, and background-lifetime observations. The prior package's 4/14 count is historical because its package SHA differs. A partial observation does not close a row.
- **External sessions still needed:** tray access in an interactive Windows session; an already authorized provider route, named model, and spend cap; and a disposable Windows profile or VM for account, power, and cross-user checks.
- **Sibling:** `rc` remains clean at `42c1cca918b5561f3a0cf58a36675d6e334b4ea1`; Sol's seven source/test files are separately checkpointed at `ddd5d07`. Review found their smaller-context and fallback behaviors already present in the current candidate with typed preflight, reservation-before-attempt ordering, and broader contracts. The current Release passed compact handoff preservation, oversized-input rejection before dispatch, and configured fallback assertions. No sibling code needed porting; `rc` remains separate and unqualified.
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

The separate `rc` worktree is clean at `42c1cca918b5561f3a0cf58a36675d6e334b4ea1` on `build/project-execution-candidate`. Sol's seven implementation and test files are checkpointed at `ddd5d07`; the builder guidance is committed separately at `42c1cca`. The source and test trees match diagnostic commit `eba4157`.

The earlier Quick receipt passed 34 commands on working-tree source SHA `9a83e918d297ad302f2f4295480ab0e70e66a0dd` before the smaller-context changes were committed. It is not a qualification receipt for `ddd5d07` or `42c1cca`; no build or test was run after those commits. Keep this work separate from the nominated release candidate until it has been reviewed and requalified. Resume by comparing the seven files with the current release candidate, then run the focused Quick checks for the context-window handoff and configured route fallback before considering integration. The exact package and acceptance records for this candidate remain in the shared release closeout.

## Integrated Release diagnostic · token mutation expectation

Broad Release on clean candidate `64d41026184baa4dc3bcd806bba221fe6b2aff2a` passed the automated contracts and the mutation baseline. The first nine mutants were killed as expected, including `usage-replay` and the corrected `stale-lease` case. The run stopped at `included-cache-tokens` before packaging. The mutant correctly failed the streamed-usage assertion because included cache tokens were added twice; the runner still expected a later general usage assertion, so it labeled this expected contract failure as unexpected. The `included-cache-tokens` and `included-reasoning-tokens` expected markers now point to that streamed-usage assertion. Evidence: `artifacts/evidence/M5/a99b8176b9784ae18484b5eb3bd821b0/manifest.json`, `policy-mutations.json`, and `included-cache-tokens/stderr.log`. Release requalification on the next clean SHA is pending.
