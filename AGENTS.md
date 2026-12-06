# Implementation workspace

Verify the root with `git rev-parse --show-toplevel`. Inspect Git status and worktrees. Keep vendor files outside the repository.

## Build skills

For a new build or initial plan use [initiate-software-build](eng/initiate-software-build/SKILL.md). For an existing build use [software-build](eng/software-build/SKILL.md). Assigned agents can go straight to [review](eng/software-build/review.md), [launch](eng/software-build/launch.md) or [work](eng/software-build/work.md) and the feature guide named in their assignment.

Give each new feature its own directory with a short [local guide](eng/software-build/features.md). Follow the instruction chain for the files you own. The two skills under `eng/` travel together and can be used directly from this checkout. To check changes to them, run `python -B -m unittest discover -s eng/software-build/tests` from the root.

## Handoff to another AI

Give the next AI this repository at the intended revision, including any checkpoint commit or saved patch with unfinished work. The following handoff works in Codex or another coding assistant.

> Read AGENTS.md and the current handoff at the top of docs/BUILD-STATE.md in this checkout. Use the published strategy, tactical runbook and decisions. For a planning request, edit the plan. When I explicitly ask you to build or resume, reconcile outstanding claims, choose one ready slice within that request, run its checks and leave a tested revision, evidence and next step. Use the build's recorded role bindings and execution mode.

Discover the project from the checkout. All current plan and receipt paths are relative to its Git root. The [runbook's execution modes](docs/BUILD-RUNBOOK.md#choose-the-execution-mode) explain how a single assistant can carry a slice or several can coordinate ownership. Plans, acceptance and evidence are readable from Git. Private chat history, an installed skill and another machine's worktree paths are optional context for a new contributor.

For **Milestone 4**, read the [strategy and acceptance register](docs/MILESTONE-4.md) and [tactical handoff](docs/MILESTONE-4-RUNBOOK.md). They pin the main T3 source and define review of finished work, five native harnesses, account-based cross-device access, the signed Android companion, selective phone alerts and the desktop/Android design gates. Before resuming, reconcile the [shared ledger](docs/checkpoints/M4-ASSIGNMENTS.md). Follow the [worker settings](docs/MILESTONE-4-PARALLEL.md#worker-settings) for every assignment, including direct-mode hosts.

## Files to read at handover

For every feature and refactor, follow the [original engineering guidelines](docs/HARNESS-HANDOVER.md#11-engineering-practices-and-test-design). For cross-harness work, apply the [same standard and architectural improvement check](docs/CROSS-HARNESS-FEATURES.md#engineering-standard-for-every-feature) to each implementation slice.

1. [Milestone 1 completion evidence](docs/evidence/milestone-1/README.md) records the final 14/14 original and 2/2 supporting sign-offs. The [workspace release closeout](../handover/RELEASE-CLOSEOUT.md) also records local build history.
2. [Build state](docs/BUILD-STATE.md) records the current checkpoint, available test credentials by target name, and the next checks. For provider setup and probe syntax, follow the linked sections of [README.md](README.md#shared-provider-catalog).
3. [Release status](docs/RELEASE-STATUS.md) maps outstanding checks to the [original acceptance criteria](docs/HARNESS-HANDOVER.md). Follow the checkpoint or receipt linked for the item you pick.

For Milestone 3 start with the [strategy and acceptance register](docs/MILESTONE-3.md), then the [tactical runbook](docs/BUILD-RUNBOOK.md) for the slice and its checks. Read the [published revision and resume point](docs/BUILD-STATE.md), [shared plan change log](docs/BUILD-PLAN-CHANGES.md) and [decision register](docs/BUILD-DECISIONS.md) before changing a plan or accepting a claim. The [Milestone 2 register](docs/EXPANSION-STATUS.md) records all twelve accepted expansions.

For the expansion work, choose an open assertion from the feature plan and its checkpoint. When qualifying a new original-release candidate, choose one open assertion from `docs/RELEASE-STATUS.md` and run the smallest check that exercises it. From the root, use `eng/verify.ps1 -Scope Focused -Check ProjectPlanning`, `Policy`, or `ContextWindow` for changes covered by those contracts. For other changes run the affected contract or fixture directly. Group related fixes before running the cumulative milestone or broad Quick suite.

At a checkpoint record the assertion exercised, tested commit and dirty state, receipt path, and next open assertion or blocker. On resumption inspect the receipt and working diff. Reuse completed Release automation for the same candidate and package through `eng/release-acceptance.ps1`; the commands are in the README under Verification scopes.

For original-target closeout, read the shared `../handover/RELEASE-CLOSEOUT.md` when available. Start with its designated candidate, next assertion, and latest receipt. Use one clean candidate for the planner launch, broad Release suite, and packaged observations. Run focused checks during fixes. Release includes the broad checks, so a separate Quick pass on the same inputs is unnecessary. Report the change in signed original rows out of 14, supporting artifacts out of 2, and the first failed or pending check. Identify the exact prerequisite and continue independent checks whenever one observation is blocked.

## Taking over the qualified package

For the original package at edf6341, the [final acceptance receipt](docs/evidence/milestone-1/acceptance-31e22045771e404d9aac76201bfffb11.json) closes all 14 requirements. Use the checks below when qualifying a later package or investigating a regression.

Use Git for the current branch and HEAD, the Release manifest for the tested source and ZIP digest, and its sibling `acceptance-index.json` for sign-offs. Compare the tested source to HEAD before reusing evidence. Documentation-only checkpoints keep the package qualification. Check the existing receipt against the matching criterion in section 9 of `docs/HARNESS-HANDOVER.md` and identify the first missing observation.

- **With usable Windows tray input**, start with Background lifetime. On a disposable checkout, confirm the running project's root and base commit from the run record. Save the run ID, current model, coordinator identity and event position. During active work close the dashboard, allow progress without input, then reopen from the notification-area icon. Capture the same run ID, later events and model. Check that the coordinator survives terminating the dashboard client. Record which interactions were visible and which used the pipe.
- **If tray input is still unavailable**, record the access failure once per changed environment and move to Checkout and secrets. Check the existing project-launch and cancellation receipts first. For the first uncovered case, use the qualified package on a disposable Git checkout with a known local edit. Record its base, Git status and file hash before launch and after cancellation and cleanup. Capture the terminal run state and the comparison. Repeat for an uncovered failure path as needed. Cross-user pipe isolation can be checked separately when a second Windows user is available.
- **At interruption or transfer**, leave the run ID, evidence path, last observed event, first missing assertion and exact resume action in the existing checkpoint. Mark a criterion passed only when its full section 9 requirement has evidence. Report a newly verified part even if the count stays flat. Revisit an access blocker when its prerequisite changes. Keep the separate OpenCode evaluation in the M0 checkpoint and the Coding Plan credential in its supported client.
