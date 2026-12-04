# Milestone 4 parallel assignments

**M4-plan-r5 · 4 December 2026 · planning only.** Use this dispatch sheet when the user asks to build. A card can go to Luna, GLM, Claude, DeepSeek, Codex or another assistant. The model doing the engineering is independent of the five harnesses the product must connect. One integration owner coordinates branches, shared files and acceptance. The [runbook](MILESTONE-4-RUNBOOK.md) defines the full demonstrations and the [register](MILESTONE-4.md#acceptance-register) owns release sign-off.

## First assignments

**Six workers can begin together on the published plan commit.** Give one **K0** for contracts, one **A0** for Windows/T3 reuse, one **N0** for the Android build, one **V0** for design, and separate workers **QK** and **QZ** for Kimi Desktop and ZCode capability discovery. Each returns a small independently reviewable commit or probe receipt. If only three people are available, begin with K0, A0 and V0, and assign the other ready cards as people become free. An early credential or phone blocker need only park the affected live check.

After K0 merges, **B1, H1, D1, D2 and D3** can start independently. **D4/D5** additionally use their own desktop discovery results. UI owners can use the versioned K0 fixtures while the live host and drivers are being integrated. A client showing fixture events can complete its local development check; its product acceptance row requires the live result in the register.

## Work cards and dependency graph

**Requires** lists direct predecessors whose handbacks have been integrated on local `main`. **Start** means ready on the plan revision. The write areas below are proposed repository-relative reservations for the future build. They identify one owner per path. The integrator can map a reservation onto an existing equivalent directory before dispatch and record it in the [assignment ledger](checkpoints/M4-ASSIGNMENTS.md). Every card also owns `docs/evidence/milestone-4/<card>/<attempt>/` and card-local tests. A dependency means use the merged output, not edit its producer's files.

| Card | Requires | Exclusive write area | Assignable outcome and proof |
|---|---|---|---|
| K0 | Start | `docs/contracts/m4/`, `src/Core/M4/Contracts/`, `tests/fixtures/m4/contracts/` | Publish v1 examples for thread/host/native IDs, route capabilities, cursor and gap recovery, command idempotency, review/read/undo and notification actions. Include active, completion, stale, duplicate and denied cases with expected outputs. Supply one small contract check and its exact command. Consumers can now develop against the same bytes. |
| A0 | Start | `integrations/t3/host/`, `src/Desktop/M4/Host/` | Own upstream pin, license manifest, workspace acquisition and local bridge spike. Show the real upstream row/composer in the Windows host and a native-driver round trip. Document runtime/lockfile and entry-point wiring for the integrator. Return separate bridge and driver observations if live credentials are pending. Runbook A. |
| N0 | Start | `integrations/t3/android/build/` | Inventory T3 mobile/native dependencies at the same pin. Specify the build inputs, app identity, URI scheme, signing and notification configuration. Show a phone/emulator cold launch of the baseline native client and record the reproducible invocation. Own Android package configuration across later work. Runbook N. |
| V0 | Start | `docs/design/milestone-4/workflow/` | Turn the three design proofs into a walkthrough of empty, running, question, review and disconnected states. Specify desktop and phone light/dark, large text, reach, focus, undo and return-to-thread transitions. Provide annotated references C1, N1 and U1 can each consume. Runbook V. |
| QK | Start | QK attempt receipt only | Probe the installed Kimi Desktop product against a disposable desktop task. Identify the supported round-trip surface and ownership/limitations. Provide the test steps, native identity and evidence or exact unanswered operation for D4. |
| QZ | Start | QZ attempt receipt only | Probe ZCode with a separate disposable desktop task. Identify task selection, follow-up, reconnect and controller contention. Supply steps, observed task identity or precise missing dependency for D5. |
| B1 | K0 | `src/Infrastructure/M4/Threads/`, `src/Coordinator/M4/Threads/` | Implement host-side concurrent thread state and review projection. Test legacy active/archive migration, two runs, child completion and duplicate completion. Run Focused Sessions and K0 vectors before handback. Runbook B. |
| H1 | K0 | `integrations/t3/connect/`, `src/Coordinator/M4/Environments/` | Bind account enrollment, host discovery and authorized reconnect to K0. Prove remote/offline/revoked cases, including two hosts with the same friendly name. Record any service configuration needed for the live account route. Runbook H. |
| D1 | K0 | `integrations/t3/drivers/codex/` | Bind the native T3 Codex driver. Exercise K0 vectors, then send, approve, interrupt and resume one real native thread. Record native IDs and effective model. Runbook D1. |
| D2 | K0 | `integrations/t3/drivers/claude/` | Bind T3's Claude driver. Exercise the same contract against a real Claude Code session, permission response and resumed follow-up. Runbook D2. |
| D3 | K0 | `integrations/t3/drivers/deepseek/` | Connect DeepSeek Harness using the pinned ACP adapter first. Record profile, occupied-session case, model selection and native resume. Runbook D3. |
| D4 | K0, QK | `integrations/t3/drivers/kimi-desktop/` | Bind the QK-proven desktop route. Round-trip a follow-up to the same existing desktop task after reconnect. A supported transport is required for this card's live pass. Runbook D4. |
| D5 | K0, QZ | `integrations/t3/drivers/zcode/` | Bind the QZ-proven route. Round-trip to an existing ZCode desktop task, then reconnect after controller contention. Runbook D5. |
| C1 | K0, A0, V0 | `integrations/t3/desktop-ui/` | Own the desktop T3 conversation, sections, theme, hover details, model picker and application of U1's accessibility helpers. Demonstrate the review and cancelled handoff through the Windows UI with K0 events. E1 repeats it with the live bridge. Runbook C. |
| N1 | K0, N0, V0 | `integrations/t3/android/ui/` | Own the Android inbox, reply/composer, model sheet, host details and thumb-zone review. Demonstrate a fixture-backed installable client and recovery after background/keyboard dismissal. Return typed integration points. E1 connects H1, R1 and U1 for the live pilot. P1 and F1 add the notification journey when its service is available. Runbook N/C. |
| R1 | K0, B1 | `src/Coordinator/M4/Reading/`, `src/Infrastructure/M4/Reading/` | Implement shared read position, review Undo and persistent recovery. Use exact completion ID plus account/host/thread scope. Replay duplicates and stale undo across two clients and prove older actions cannot clear newer work. Runbook R. |
| U1 | K0, V0 | `integrations/t3/accessibility/` | Own shared behavior specs, presentation helpers and screen-reader probes for large type, calm streaming, Jump to latest, announcer deduplication and focus return. Test the K0 cases locally. Give C1/N1 exact integration patches or call sites for their owned views. Runbook U. |
| P1 | K0, N0, H1 | `integrations/t3/android/notifications/` | Reuse T3 Android alert channels and deep-link routing for three independent preferences. Exercise allowed/denied, generic previews, stale target, cold launch and duplicates. Record a real background push when the service/device is available. Runbook P. |
| E1 | A0, B1, H1, C1, N1, R1, U1, D1, D2 | `tests/m4/cross-device/` | Integrate a Windows → Android cellular → Windows pilot using two real drivers. Check account/host routing, stable read position, one effective command, two active threads and visible review. D1/D2 are the default pair. The integrator may substitute two other live, integrated drivers and record their card IDs before claiming E1. Runbook E/H. |
| V1 | E1 | `docs/design/milestone-4/observations/` | Observe the uncoached desktop and phone tasks, compare real screens against the references in both themes, and verify 200% type, touch and TalkBack on hardware. Give each defect to the owner of the affected path and capture the retest. Runbook V/U. |
| F1 | E1, V1, P1, D1, D2, D3, D4, D5 | `eng/m4/release/`, F1 attempt receipt | Exercise Android send/resume on all five harnesses. On the same clean source revision qualify the Windows package and signed APK, foreground/background push, review Undo, browser compatibility and M3 regressions. Link all 20 acceptance rows to their tested SHAs/receipts and name both package hashes. Runbook F; the integrator publishes sign-offs. |

## Shared files, runtime resources and integration

| Register rows | Source of the evidence |
|---|---|
| M4-01, M4-02, M4-03 | A0 supplies upstream execution, B1 supplies migration/review behavior, and C1/E1 show it through the packaged UI. K0 supplies the common contract data. |
| M4-04, M4-05 | C1 and N1 supply the model-control UI. E1 checks actual routing. V0/V1 provide visual comparison and U1 provides accessibility observations. |
| M4-06, M4-07, M4-08, M4-09, M4-10 | D1, D2, D3, D4, D5 respectively. QK/QZ qualify the desktop routes for D4/D5. |
| M4-11, M4-12 | E1 owns the two-harness race/recovery pilot. F1 owns the complete Windows/Android qualification. |
| M4-13, M4-14, M4-15 | H1 supplies enrollment and reconnect. C1 and N1 supply host details. N0/N1 supply the Android app. E1 and F1 supply real-device and five-route receipts. |
| M4-16, M4-17, M4-18 | R1 owns read/undo state. U1 owns the ergonomic and accessible behavior. C1/N1 apply it, E1/V1 observe it on the integrated clients. |
| M4-19, M4-20 | P1 and F1 qualify alert delivery. V1 owns the usability observations and confirms fixes with the relevant UI owner. |

- **One integration owner** assigns each card and attempt and records its base SHA, assignee and reserved paths in the ledger. That owner alone writes the central register, ledger, solution/project registration, dependency manifests and lockfiles, shared app entry points, legacy journal/fixture server, overall packaging and test discovery. Feature owners return exact registration or migration requests. The integration owner can grant a specific shared file to one active claim and record the grant before work starts.
- **Each worker gets a separate branch and worktree or clone** with a unique attempt. Separate output/profile directories, coordinator pipes/ports and disposable test threads per attempt. Reserve an emulator serial, physical phone, native desktop session, provider account or signing environment only while a check needs exclusive use. Two desktop probes on a single interactive screen must take turns for the foreground step. Device-independent work continues in parallel.
- **Upstream pin and build roots have one owner.** A0 records how to acquire the read-only pinned T3 checkout and license notices. N0 can independently inspect that same SHA in a separate checkout and submit Android-specific dependency requests. Each implementation area supplies its own tracked source or versioned overlay. The integration owner assembles those overlays and reconciles root lockfiles. A0 or N0 may prepare a proposed lockfile delta in their worktree; only its assigned owner lands the shared file.
- **Contract changes travel as proposals.** K0 publishes a tested schema plus fixtures and a version SHA. Consumers commit to that version in their receipts. A newly discovered field or behavior goes to the contract owner with a failing example. A compatible extension leaves other workers moving. An incompatible change pauses only the consumers it breaks until a tested revision and impact list are published.
- **Integrate one tested handback at a time.** Verify the claimed base, diff, ownership exceptions, focused checks and receipt. Merge on the integration branch, run the affected combined check and publish the integration SHA before dependent cards start. If a worktree is stale, its owner takes the new base on its own branch and retests. Physical sign-off uses the combined candidate even when an isolated fixture already passed.
- **Across separate machines**, the integration owner is the single assignment authority. Distribute a reachable revision or complete Git bundle and an explicit assignment. Workers return a reachable branch or Git bundle plus tested SHA and receipt. A row in an isolated clone cannot reserve a task for the team. Release or reassign a stalled card with a new attempt after preserving its branch, partial diff and next test. A late handback belongs to its original attempt and does not replace the active owner's work.

## Move to the next ready card

A worker can carry any number of cards in sequence within the user's authorized build scope. At handback, publish the tested revision, receipt and shared-file requests. The integration owner records **ready to integrate**, takes custody of that revision and releases the worker's write and device reservations. The same worker can take an independent ready card while the first handback is being integrated. A dependent card becomes ready when its prerequisites have integrated SHAs.

The integration owner picks the next unclaimed card with satisfied dependencies and available resources, records the worker's new attempt, and gives it a fresh branch based on the recorded integration SHA. Prioritize work that unblocks the desktop/Android design and review flow when several cards are equally ready. During an authorized multi-card build, keep assigning ready cards without asking the user between cards. Honor an explicitly single-card assignment. If the first handback later needs a fix, issue a fresh claim to an available worker. Only the current attempt for that card can submit the fix.

Example: Luna can hand back **QK**, then take **U1** if K0 and V0 are integrated and U1 is free. **D4** becomes eligible once **both K0 and QK** are integrated. Claude, GLM, DeepSeek or Luna can take it.

## Resume after interruption

1. **Checkpoint while working.** At each meaningful change or check, before a long live probe, and before a planned stop, update the [takeover record](checkpoints/M4-ASSIGNMENTS.md#worker-takeover-record). Put source, test inputs and new files in a reachable interim commit or a saved patch with its new files. Make the revision or bundle and the matching receipt available to the integration owner. Label incomplete work and record failed or pending tests.
2. **Recover the latest available work.** If a worker stops abruptly, the integration owner inspects the recorded branch/worktree, reachable commits, working diff, untracked files and last receipt. Preserve recoverable edits before changing claims. If the host disappeared, use the latest artifact another worker can actually retrieve. Record any later work that must be repeated.
3. **Transfer ownership once.** Mark the old attempt retired when replacing it, name the successor attempt and reassign its reserved paths/device. Retain the old branch and receipt. A returning worker hands any later discoveries to the integrator and checks the current ledger before editing or running native actions.
4. **Resume from the checkpoint.** The replacement opens a fresh worktree from the recorded work-in-progress commit, or applies the saved patch to its recorded base with its new files. Compare it with current main and the contract revision. Reproduce the last relevant check, inspect any unfinished native session or command, then run the recorded next step. If a send, approval or notification registration has an uncertain outcome, reconcile the native ID or receipt before retrying. Link the successor's receipt to the predecessor's.

Example: if GLM stops during **N1** after the Android model sheet works, Claude can take a new N1 attempt from that checkpoint, reproduce the picker check and continue with keyboard dismissal and draft recovery. The existing Windows, driver and design claims carry on independently.

## Prompt for any worker

> Implement **<card>**, attempt **<attempt>**, at **<integration SHA>** under M4-plan-r5. Read AGENTS.md, your row in docs/MILESTONE-4-PARALLEL.md, its runbook slice and the linked acceptance rows. Use your assigned checkout and write areas. Reuse pinned T3 source. Run the smallest check that demonstrates the card through its normal entry point. Keep a retrievable interim commit or patch and a takeover record under docs/evidence/milestone-4/<card>/<attempt>/. Return the tested revision and receipt to the integration owner. On a multi-card assignment, take the next ready claim. If one live check is blocked, record its missing prerequisite and finish the independent proof.

On a future authorized build, the integration owner can provision a local worktree with the following PowerShell example. Use the same naming pattern for any card. The base must be the exact commit recorded in its issued claim.

```powershell
$card = 'K0'
$attempt = '01'
$base = git rev-parse HEAD
$worktree = Join-Path (Split-Path (Get-Location) -Parent) "m4-$card-$attempt"
git worktree add -b "m4/$card-$attempt" $worktree $base
```

For session and diff regressions use the existing `eng/verify.ps1 -Scope Focused -Check Sessions` and `eng/verify.ps1 -Scope Focused -Check GitChanges` in the assigned worktree. New Android and adapter test commands are published by their owners against the pinned build, with working directory, toolchain and expected output. **Ready to integrate**, **integrated**, and **accepted on the package** are distinct states. No live claims, branches, accounts or devices were allocated by this plan.
