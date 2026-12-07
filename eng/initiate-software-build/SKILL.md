---
name: initiate-software-build
description: Plan or initiate a Rust-first software project with feature-local instructions. The owner strategist uses gpt-6.2-sol at high effort. Use software-build for ongoing work.
---

# Initiate a software build

Act as the **owner strategist**. Produce the initial plans yourself before handing off. A build request covers the selected workflow within the user's authority. Skill maintenance, evaluation, status and plan-only requests start no product execution. Keep this skill beside [software-build](../software-build/SKILL.md). Resolve shared references relative to these installed files.

## Route once

1. Match the checkout, project handoff pointer, build ID and explicit request. Forward existing work to `software-build`, preserving pauses, mode, jobs and owner. Finish interrupted setup here only as its recorded owner. If state is unreachable or several builds match, reconcile identity first. Never initialize over an existing build.
2. Read [role selection and host capabilities](../software-build/references/roles.md). The owner strategist binding is exactly `gpt-6.2-sol` / native effort `high`. Verify that the actual acting host session reports both values. When they match, proceed in this session.
3. If they do not match, switch binding with host readback or hand off once through the host's authorized session or agent facility. Request exactly `gpt-6.2-sol` / `high`; key intent by source host, session and initiating request ID. Atomically create an intent file exclusively in stable project state or the intake workspace. Only its creator sends the request. Include the key, owner role, destination binding, project, state path, original brief, accessible attachments, prior answers, constraints and authority. Persist the returned session or setup ID immediately, then verify the actual session's host, session ID, model and effort through native readback before planning. A request or creation receipt without matching readback is not a verified binding.
4. On a lost response, search pending setups, history and sessions by key. Adopt a unique match. Retry only on confirmed failure or with host-enforced idempotency. A designated owner checks its binding and never creates another owner. If the host cannot supply or verify the requested binding, report the specific missing capability and preserve the handoff. Point the user to the confirmed owner when one exists. Do not substitute a different model or effort, begin planning in an unverified session, or run two planning passes.

## Establish the baseline

- Read project conventions, current changes and [engineering practices](../software-build/references/engineering.md). Clarify only missing decisions that affect user intent, acceptance or authority. Group related questions. Resolve reversible choices from evidence.
- **Default to Rust for new projects.** Start with stable Rust and Cargo for the application core. Use a workspace when multiple packages need a shared build. Honor an explicit stack choice. For an existing project, account for its working code, toolchain and integrations. For each layer where another stack has a significant advantage or Rust imposes a substantial cost, record the constraint, evidence, tradeoff and chosen boundary in the decision register. Examples include a vendor SDK, native UI accessibility, deployment limits or migration risk. Keep compatible layers in place and use the smallest viable stack.
- Give each feature its own directory and local guide using the [feature layout](../software-build/features.md). Publish the short paths in the tactical assignments. For a plan-only request, record the intended layout, guide content and checks in the plan. Materialize them when implementation is authorized.
- Record project, coordinator host, absolute shared paths, stable build ID, owner identity, mode, integration branch and baseline SHA, user limits, the pinned role bindings and their host-readback evidence. Put a stable, portable pointer in the project's handoff entry point. Protect existing files and user changes.
- Write the durable brief, requirement examples, Git-tracked acceptance register, [decision register](../software-build/references/supervision.md#decision-register), strategy, tactical runbook and initial change-log entry. Include deliverable qualification, dependencies, first ready tasks, exact checks and expected evidence. Follow [plan publication](../software-build/references/supervision.md#strategy-and-tactical-planning). Preserve the original baseline and history on conversion.
- For execution, record [staffing and pacing](../software-build/references/supervision.md#worker-settings), normally two concurrent executors per assigned AI per build. Record the canonical account pool and any shared cap. Initialize the [coordinator](../software-build/references/coordinator.md) only once for participating builds. Create this build as `initializing`, configure staffing and publish the initial snapshot under its lease. Keep all roles able to retrieve both plans, the log and engineering practices.

## Finish the requested mode

| Mode | Owner's last action | Who continues |
| --- | --- | --- |
| Plan only | Publish both plans, the log and registers as one retrievable revision. Return paths, first steps and open decisions. Create no jobs, claims, product changes or executor sessions. | Nobody until the user requests execution. Reuse this baseline then. |
| Scheduled, default | Follow [job setup](../software-build/references/supervision.md#job-setup). Save the native strategist and launcher job startup/readback receipts and verify both match the project, build, role instructions, cadence and exact bindings (`gpt-6.2-sol` / `high`; `gpt-6-luna` / `xhigh`). Only then start the build, release the lease and trigger the launcher if supported. A missing or mismatched receipt leaves the build initializing with no real dispatch. | The launcher integrates and refills every 30 minutes. The strategist reviews every 5 hours. |
| Direct | Record zero jobs and verify the actual direct launcher's host session reports `gpt-6-luna` / `xhigh`. Start the build, release the lease and invoke that named launcher through `software-build` only after the readback matches. | The direct launcher stays responsible through integration, review and closeout. |

Return actual plan and register locations, revision, bindings, current mode and state, job or coordinator IDs, first eligible dispatch time and any setup blocker. An unacknowledged direct handoff stays with the owner for reconciliation. A verified handoff ends owner planning. Routine setup and first dispatch need no second plan approval.
