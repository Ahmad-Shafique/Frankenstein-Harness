# Running the Frankenstein Harness

Operational reference for the Windows prototype. Kept out of `README.md` on
purpose: the README describes the product, this page describes how to drive it.

## Fixture and dashboard

The background fixture runs 20 checkpoints and is deterministic. The dashboard
closes to the notification area and reconnects to the same coordinator. Tray
**Exit dashboard** exits the client; the separately started coordinator keeps
working. Stop Coordinator from Task Manager when finished. Fixture state lives
under `artifacts/fixture-state` by default.

The Windows named pipe requires a regular process running as the same user.

Commands: `/goal <text>` starts or revises a run, plain text records direction,
`/status` shows progress, `/help` lists everything else.

## Verification scopes

`eng/verify.ps1 -Scope Quick` runs the automated suite. `-Scope Milestone
-Milestone M0..M5` runs cumulative milestone coverage (M5 adds the unpacked
package check). `-Scope Package` builds and smoke-tests only the preview package.
`-Scope Release` runs automation and packaging and reports open runbook
requirements in its manifest; a blocked release exits nonzero.

Focused contracts: `-Scope Focused -Check ProjectPlanning|ProjectRecovery|Policy|ContextWindow|ProviderSecrets|Zai`.
Add `-Worktree ../rc` to test a sibling checkout. `-Scope Policy -Milestone M4`
runs targeted mutation checks from a clean committed checkout.

On Linux hosts use `eng/verify-linux.sh`, which fails on exit status and on a
suite falling below its reference count.

## Providers and models

Open **Application models** to set the planner, reviewer and ordered worker pool
for new launches; **Project models** overrides per project. An empty project
worker pool inherits the application pool. Use `/models` for exact connection and
model IDs, `/app-profile` and `/profile` for role bindings, where the worker pool
accepts up to 20 ordered routes. Active runs keep the profile captured at launch;
`/model` changes an active target explicitly.

`/provider add-deepseek <id> <credential-target>` reads the key from Windows
Credential Manager. `/provider refresh <id>` re-discovers models, `/providers`
shows refresh status, `/provider set-models <id> <model-ids>` replaces a manual
list, and `/provider capacity <id> <1..20|none>` declares a concurrency limit.
`/budget` is local admission control, not a provider billing cap.

Probes, each of which may incur provider charges:

```powershell
dotnet run --project src/Coordinator --no-build -- probe-deepseek <credential-target>
dotnet run --project src/Coordinator --no-build -- probe-zai Harness-ZAI-Standard-GLM
```

Z.ai requires a **Standard API key** under the target `Harness-ZAI-Standard-GLM`
with user name `glm`. Do not use a Coding Plan key with the Standard endpoint:
Z.ai restricts Coding Plan use to supported tools, and this harness is not on that
list. Live Standard API requests can charge the account balance rather than the
plan quota.

## Planning, estimates and dispatch

`/deadline <15d|1mo|YYYY-MM-DD|none>` revises the delivery target. `/workers N`
pins the worker limit and `/workers auto` returns to forecast sizing.
`/estimate task:<id> <minutes>` and `/estimate-review task:<id> <minutes>` revise
remaining effort; each establishes a new baseline, and integrated tasks are
immutable. `/tasks` summarises every task and `/task <id>` shows its outcome,
criteria, worktree, candidate evidence and blockers.

`/planning` inspects the active policy; `/planning instructions <text>` saves
planner instructions. `/plan-project <goal>` produces a dependency plan from the
selected commit's file list plus root `AGENTS.md` and `README.md`.
`/execute-plan "<abs .exe>" [args...]` dispatches an accepted plan into disposable
candidate worktrees. Review proposals with `/approvals`, then
`/approve <id>` or `/deny <id>`. Only a passing replacement integrates; a worker
gets one bounded repair after a conflict or failed check.

Changing instructions or sending new direction pauses admission at the next safe
boundary; started tasks settle under the previous plan.

## Extension authors

Out-of-process provider and command contributions, trusted lifecycle hooks and
local manifest conformance checks are supported. See the
[extension author guide](extensions.md) for the manifest format and the example
server. MCP configuration import records a disabled server and previews requested
privileges; tool execution and OS sandbox enforcement remain open.

## Verified text edits

`edit-project` accepts a pipe name, command ID, project-relative path, original
text and replacement text, and requires the original to occur exactly once in the
committed regular tracked UTF-8 file. `propose-edit` sends a selected fragment to
the first configured provider worker and returns a replacement for
`/approve` or `/deny`. Either may take `--check <exe> [args...]` to run a project
check on the approved candidate before publication.

Project checks run with the coordinator's Windows user permissions. Choose
executables and checks you trust.
