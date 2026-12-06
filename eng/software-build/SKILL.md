---
name: software-build
description: Continue, review, dispatch, pause, resume or close an existing software build. Run scheduled strategy reviews, coordinate direct or scheduled execution, or complete an assigned worker task from a published plan.
---

# Operate a software build

For a new build or an initial plan, route once to [initiate-software-build](../initiate-software-build/SKILL.md). Editing or testing these skills starts no project. An existing assignment, status request, user answer or resume goes straight to the recorded build. Never start a second owner or replace an unreachable ledger.

1. Read the project's handoff pointer and [resume record](references/supervision.md#resuming-a-build-or-slice). Match the build ID, mode, current state, roles and integration target. For a status request, report evidence and open decisions without changing state. For a pause, revoke dispatch authority immediately. Preserve a paused or closing state across sessions.
2. Verify the acting [model, effort and host capabilities](references/roles.md) against the saved binding. Use each host's own session, scheduling, objective and readback tools. Apply the [engineering practices](references/engineering.md) and open the role guide below. Each feature has its own directory and local `AGENTS.md`. Use the [feature layout](features.md) to create or amend an assignment.
3. The launcher uses the [coordinator](references/coordinator.md) for dispatch, revisions, recovery and acceptance. All builds sharing an allowance use a single authority. Workers submit isolated candidates. Only the integration coordinator may advance the target. Legacy ledgers require [reconciliation](references/coordinator.md#existing-builds).

| Acting role | Binding | Work |
| --- | --- | --- |
| [Strategist](review.md) | Strongest authorized planning model, medium effort | Review every 5 hours, amend both plans together and record decisions. |
| [Launcher](launch.md) | Lowest capable workhorse, medium by default | Reconcile, dispatch, test and integrate every 30 minutes, or operate the [direct loop](launch.md#direct-loop). |
| [Executor](work.md) | Lowest capable workhorse, medium or high | Confirm authorization, implement one bounded outcome, test and checkpoint it. |

The initial owner strategist has already published both plans at maximum effort. Assigned jobs enter their saved role directly. To execute a previously plan-only build, reuse the plans and return only the unfinished setup to the recorded owner. Route user answers through the [decision register](references/supervision.md#decision-register). Park dependent work and continue independent tasks. Use [completion and pause](references/supervision.md#completion-and-pause) for a single verified final receipt.
