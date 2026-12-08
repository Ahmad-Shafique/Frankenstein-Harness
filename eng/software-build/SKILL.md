---
name: software-build
description: Continue, review, dispatch, pause, resume or close an existing software build. Run scheduled strategy reviews, coordinate direct or scheduled execution, or complete an assigned worker task from a published plan.
---

# Operate a software build

For a new build or an initial plan, route once to [initiate-software-build](../initiate-software-build/SKILL.md). Editing or testing these skills starts no project. An existing assignment, status request, user answer or resume goes straight to the recorded build. Never start a second owner or replace an unreachable ledger.

For this repository, default to .NET 9 and TypeScript/JavaScript. Build with `dotnet build Harness.sln`, run focused contracts with `dotnet run --project tests/ContractTests -- <selector>`, and use `bash eng/verify-all.sh` for the integrated gate or `bash eng/verify-linux.sh` for the fast Linux gate. Do not use Rust/Cargo defaults here.

1. Read the project's handoff pointer and [resume record](references/supervision.md#resuming-a-build-or-slice). Match the build ID, mode, current state, roles and integration target. For a status request, report evidence and open decisions without changing state. For a pause, revoke dispatch authority immediately. Preserve a paused or closing state across sessions.
2. Verify the acting [model, effort and host capabilities](references/roles.md) against the pinned binding using the actual host session readback. Use each host's own session, scheduling, objective and readback tools. Apply the [engineering practices](references/engineering.md) and open the role guide below. Each feature has its own directory and local `AGENTS.md`. Use the [feature layout](features.md) to create or amend an assignment.
3. The launcher uses the [coordinator](references/coordinator.md) for dispatch, revisions, recovery and acceptance. All builds sharing an allowance use a single authority. Workers submit isolated candidates. Only the integration coordinator may advance the target. Legacy ledgers require [reconciliation](references/coordinator.md#existing-builds).

For scheduled startup, preserve native readback receipts for both the strategist and launcher jobs. Verify each receipt against its actual host, build, project, role, prompt, cadence, model and effort. Do not start the build or make the first real dispatch until both receipts match the pinned bindings. Before an executor implements its task, match its actual session readback to its claim and binding, confirm objective activation for that same session, and obtain the matching coordinator `check`. A prompt, default, title, send acknowledgement or worker self-report cannot replace host or coordinator readback. If any gate is unavailable or mismatched, keep the build initializing; do not activate the claim, or fence it if already bound, and report the missing evidence.

| Acting role | Binding | Work |
| --- | --- | --- |
| [Strategist](review.md) | `gpt-6.2-sol` / `high` | Review every 5 hours, amend both plans together and record decisions. |
| [Launcher](launch.md) | `gpt-6-luna` / `xhigh` | Reconcile, dispatch, test and integrate every 30 minutes, or operate the [direct loop](launch.md#direct-loop). |
| [Executor](work.md) | `gpt-6-luna` / `xhigh` | Confirm authorization, implement one bounded outcome, test and checkpoint it. |

The initial owner and every scheduled or direct review strategist use `gpt-6.2-sol` / `high`. Assigned jobs enter their saved role only after the actual session is verified against that binding. To execute a previously plan-only build, reuse the plans and return only the unfinished setup to the recorded owner. Route user answers through the [decision register](references/supervision.md#decision-register). Park dependent work and continue independent tasks. Use [completion and pause](references/supervision.md#completion-and-pause) for a single verified final receipt.
