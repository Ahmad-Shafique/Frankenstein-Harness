# Custom Windows agent harness — implementation handover

**24 November 2026 expansion.** The approved cross-harness plan adds artifact steering, independent goal review, workflow replay, tool permissions, context and memory handling, scoped undo, optional execution backends and extensible clients. Implement its twelve feature groups with their acceptance examples and the packaged Windows visual review. [Cross-harness features, extension contracts and UI acceptance](CROSS-HARNESS-FEATURES.md)

**Original implementation owner: GLM 5.3.** Sections 1–9 record the original product brief. Sections 10–13 record its build and qualification procedure. For the current milestone, use the [Software Build role bindings and desktop design](MILESTONE-3.md), [tactical runbook](BUILD-RUNBOOK.md) and [decision register](BUILD-DECISIONS.md). The shipped harness offers the full configured model catalog for every model-backed role.

**Goal.** A user opens a Git project, describes an outcome, chooses a planner and a pool of workers, and can close the desktop window while work continues. From the Windows system tray they can reopen the same run, see what each agent has done, change its model, answer a question, or stop it. A completed run yields a reviewed change set where requested, test evidence, and a local integration branch.

**Starting point, 19 November 2026.** The supplied Windows workspace contains five installers and no application source. This is a build specification. Astra, Opus, Fable, GLM, DeepSeek, Luna, and Haiku are examples the user named. A configured provider’s full available catalog determines the choices for every model-backed role. Provider credentials, API entitlements, exact endpoint IDs, and compatibility with the local installer versions still need verification.

## 1. Product decisions

| Area | First release |
|---|---|
| Model selection | Use one catalog across all configured provider connections. Every available model is selectable for every model-backed role, including future roles. Any role may reuse a model assigned elsewhere. |
| Planner and reviewer | Choose one active planner per run and, when review is enabled, choose the reviewer independently from the same catalog. |
| Workers | Build a pool from any catalog entries, including several workers on the same model. Support individual task overrides. |
| Model changes | Support changes before launch, during planning, while work is queued, and during execution. Preserve the original task, worktree, evidence, and attempt history. |
| Parallelism | Set a per-run integer limit from 1 to 20 inclusive. Default to 2. Count concurrent worker agents, with the single planner coordinating separately. A reviewer occupies a worker slot while reviewing. |
| Completion | Each task has a verifiable acceptance condition. The completed run identifies the exact integrated commit and the checks performed against it. |
| Usage visibility | Show live and historical token counts, API requests, failures, retries, rate limits, latency, and cost by project, run, task, role, provider connection, and model. Label the source and completeness of each total. |
| Slash commands | Expose goal, status, usage, and common run controls through the desktop command input. The dashboard, tray, and commands share coordinator state and receipts. |
| Mid-run direction | Keep the composer available during planning, execution, tool calls, review, and pauses. Plain text in a selected run is a follow-up in that run. Show its target and delivery state. |
| Background operation | Target one signed-in Windows user. While the computer is awake, active runs continue with the window closed or the desktop client terminated. Preserve work across sleep, sign-out, and restart. Resume eligible work when the coordinator next starts. |
| User control | Support steering, pause, resume, cancel, approvals, explicit model fallback, and run limits. Keep changes local unless the user requests publication. |

**Example run.** The user selects DeepSeek, a pool containing GLM and Opus, and two slots. DeepSeek defines a shared CSV format, then assigns the exporter to GLM and the importer to Opus. The user closes the window. From the tray they later reopen the run and switch the importer to Haiku. It continues from the recorded diff and check results. The integrator runs a round-trip test that exercises both workers' changes. The final report names the workers, the switch, the combined commit, and the test result.

## 2. Features to borrow

These documents describe design references. The implementation agent should test the installed or pinned version before adding any runtime dependency.

| Reference | Specific feature to adopt | Owning source |
|---|---|---|
| OpenCode | Evaluate its headless server as an optional execution adapter. Session, model, permission, and event surfaces make a useful compatibility probe. The documented HTTP API is experimental, so record the tested version. | [OpenCode API](https://opencode.ai/docs/api) |
| Kimi Code Tower | Give each coding task a Git worktree, allow the user to redirect a running worker, and support a read-only reviewer. Tower is an experimental Kimi Code feature. | [Kimi Tower](https://moonshotai.github.io/kimi-code/en/guides/tower.html) |
| DeepSeek Harness | Expose a per-task timeline with model turns, tool calls, elapsed time, and outcomes. Use it to explain what a background worker actually did. | [DeepSeek Harness](https://www.deepseek.com/en/harness/) |
| ZCode | Keep a persistent goal, record completion evidence, and recover unfinished work after interruption. | [ZCode Agent](https://zcode.z.ai/en/docs/agents) |
| Grok Bot | Give the tray distinct working, finished, and needs-attention states. Notify when a user decision is required or when the run finishes. | [Grok Bot notifications](https://docs.x.ai/grok-bot/settings-and-notifications) |

## 3. Architecture and ownership

**Suggested stack.** Use C#/.NET, a WPF dashboard with a Windows notification-area icon, a separate per-user coordinator executable, SQLite for durable state, and Git CLI for worktrees. The first target is Windows. These are implementation defaults the receiving agent may revise with a documented reason. Keep provider and desktop dependencies outside the scheduler.

| Component | Owns |
|---|---|
| Desktop and tray client | Project picker, run setup, model settings, task board, timeline, review of changes, and commands sent to the coordinator. The tray can reopen the dashboard. |
| Coordinator | The single writer for run state. Owns scheduling, checkpoints, pending decisions, model bindings, worker slots, budgets, and integration. Launch independently of the window process. |
| Model adapters | Enumerate account-visible models or deployments and expose pagination, discovery errors, and capability metadata. Translate a normalized turn into a provider request. Return text, structured output or tool requests, finish reason, usage, and provider request ID when available. Classify authentication, rate-limit, capability, and temporary network errors. |
| Tool host | Executes approved filesystem, Git, and command operations in the task workspace. Tracks child processes, command status, output artifacts, and cancellation. Keep provider credentials in the coordinator. |
| Verification and integration | Applies a task's recorded changes to a candidate integration commit, runs checks, and records results. A configured reviewer can inspect a diff and return findings. |
| Local storage | SQLite for indexed state and event order. Per-run files for logs, patches, and test output. Git refs identify exact source and result revisions. |

**Connection and launch.** Use a Windows named pipe restricted to the current user for commands, snapshots, and event subscriptions. Use one coordinator instance per user. Starting the desktop connects to the existing instance or starts one through an independent launcher. Offer start-at-sign-in for unattended recovery after reboot. A supervisor or per-user scheduled task can restart a failed coordinator. Prove process lifetime with a packaged Windows build. A child process bound to a desktop process tree can otherwise die when the UI exits.

**Repository layout to create.** Put domain records, scheduling, and adapter interfaces in `src/Core`; SQLite, Windows process management, and Git operations in `src/Infrastructure`; the long-lived executable in `src/Coordinator`; model integrations in `src/Providers`; and the tray and dashboard in `src/Desktop`. Keep deterministic adapter fixtures and disposable Git projects in `tests`. Use one solution and a single build entry point.

## 4. Model configuration and live switching

### Catalog and selection

On connection, at startup, and on manual refresh, enumerate models from every configured provider using its authenticated account, region, or deployment scope. Follow all pages. Key each entry by connection ID and exact provider model or deployment ID. The same name on two connections represents two selectable routes. For providers without a discovery API, accept an import or manually maintained list of exact IDs and label that source in Settings. Surface incomplete discovery explicitly.

Publish each connection’s refreshed list atomically after a complete fetch. If a refresh fails, retain the last successful list with its timestamp and refresh other connections independently. A successful refresh makes newly advertised models available in every role picker immediately. Preserve historical bindings for withdrawn entries and flag affected assignments before dispatch.

Each role picker reads the same catalog, including defaults, fallback choices, worker pools, task overrides, and live switches. Show the provider and exact ID beside ambiguous names. Store capabilities, context limit, pricing when known, credential reference, and profile revision. Store credentials in the Windows credential store. Role-specific capability checks run at dispatch or switch preflight. Users can select and save any available model even when a particular operation cannot run on it.

Allow users to configure provider connections, refresh discovery, and manage aliases and profiles in Settings. Probe on demand or on first use for authentication and the operations a specific task requires. An unknown capability can be tested. A confirmed missing capability produces an actionable task status. Record the requested model and the actual model used on every attempt. Use a fallback only when the user has explicitly configured one.

The first applicable selection in the list takes precedence.

1. Explicit binding for the task, planning turn, or review assignment.
2. The run's planner, worker pool, or reviewer selection for that role.
3. Project defaults.
4. Application defaults.

At launch, snapshot effective defaults into the run. Subsequent project or application edits affect new runs. Inside an active run, the user can change its binding explicitly. For unassigned tasks, choose a ready, capable profile from the configured pool in round-robin order, subject to available per-provider capacity. Show the selected profile and allow a manual override. When the chosen profile is unavailable, use only an explicitly configured fallback or wait for input.

### Switch behavior

| User action | Coordinator behavior |
|---|---|
| Change the active run's planner | Finish or reconcile the current model/tool turn, persist a checkpoint, and start the next planning turn under the chosen profile. Carry forward the user goal, constraints, accepted plan revision, task states, decisions, and new user instructions. Existing work proceeds under its recorded assignments. |
| Change the worker pool | Apply the updated pool to future unassigned tasks. Show queued tasks with explicit overrides and running attempts separately. |
| Change a queued task's worker | Save the override and display its effective model before dispatch. |
| Switch a running worker | Mark a switch pending. Stop admitting new actions for that attempt. At the next safe boundary, save the worktree state, fence the old attempt, and start a successor attempt for the same task in the same worktree. Show both attempts in the timeline. |
| Switch while a tool or write is in flight | Show the active action. Wait for its outcome or offer cancellation if the action supports it. Reconcile any uncertain side effect before allowing a successor to act. |
| Change reviewer | Use the shared catalog. Apply the new binding to the next review attempt and carry forward the candidate commit, review criteria, and prior findings. |
| Select a model with a missing capability | Save the desired binding and explain which operation needs a different capability. At the next safe boundary, hold the affected assignment for another selection or an explicitly configured fallback. For a smaller context window, rebuild the handoff from essential records and artifact references and recheck its size. |

**Portable handoff.** Preserve the goal, current task and dependencies, acceptance checks, relevant decisions, exact base revision, current diff including untracked task files, completed and pending action IDs, test evidence, unresolved issues, and the last user instruction. The next model receives a concise summary with pointers to the canonical artifacts. Exclude credentials, private reasoning, and provider-specific tool-call tokens. Record who requested the switch, old and new profile revisions, and the boundary where it took effect.

## 5. Planning, execution, and integration

1. **Intake.** Capture the goal, repository root, explicit base revision, constraints, check commands, model bindings, worker limit, and budget. Show whether the user's checkout has uncommitted work. Default to the selected committed base. Offer explicit snapshot inclusion when the task depends on local edits. Preserve the user's checkout throughout.
2. **Plan.** The planner reads project instructions and produces a versioned task graph. Each task includes an ID, outcome, dependencies, likely files or interfaces, acceptance check, and required capabilities. Validate stable IDs, acyclic dependencies, available capabilities, and meaningful completion checks. Return invalid output to the planner with concrete validation errors and a bounded repair count.
3. **Dispatch.** Claim eligible tasks transactionally. Independent tasks can start together. Start dependent tasks from a revision containing their accepted prerequisites. If two tasks must change the same interface, define the contract first or serialize them. Record a worker lease and attempt generation before issuing tools. Enforce the latest run limit through atomic slot acquisition shared by execution and review. One slot covers one active worker or review attempt, including its tool actions. A waiting task releases its slot after its active actions settle and reacquires one before resuming. On restart, reconcile surviving attempts before granting more slots.
4. **Work and steer.** A worker uses its own branch and worktree. It returns a candidate commit, summary, tests run, and unresolved issues. User messages addressed to a task arrive at the next turn. A planner revision can change queued work. For a changed running task, record whether it finishes, switches scope after a checkpoint, or is superseded. Preserve completed evidence.
5. **Verify and integrate.** Serialize candidate updates per run. Apply the candidate to the latest integration head in a disposable integration worktree. Run configured checks on the combined tree. If review is enabled, associate findings with that candidate revision. Advance the integration ref only if checks pass and the expected head still matches. Route conflicts and failing checks back to a worker with the exact base, diff, and failure evidence.
6. **Finish.** Evaluate the original run acceptance checks on the final integration commit. Show the branch, diff, test evidence, outstanding limitations, model history, and cost or usage. A failed or skipped required check leaves the run open or blocked. Keep the user's original checkout available for normal review and adoption.

**Example dependency graph.** Task A defines a shared format and acceptance fixture. Tasks B and C implement export and import from A's integrated revision. Task D verifies B and C together using the fixture. B and C may complete in either order. D becomes eligible only after both have integrated. This is also the primary happy-path test fixture.

**Changing concurrency.** Accept integers 1 through 20 in the project defaults, new-run UI, live dashboard, and coordinator protocol. Persist the effective run limit. Increasing it immediately admits additional ready work. Decreasing it lets current attempts finish or yield and holds new dispatch until active occupancy falls below the new limit. Show running count, selected limit, and why ready tasks are waiting. Dependencies, provider rate limits, and budgets can reduce actual concurrency. With a limit of 1, planning, execution dependencies, and queued reviews must still make progress without a slot deadlock.

## 6. Durable state and failure recovery

| Record | Minimum durable fields |
|---|---|
| Run and plan revision | Goal, repository, base and integration refs, current revision, selection snapshot, limits, status, timestamps |
| Task and dependency | Stable ID, plan revision, outcome, prerequisite IDs, check definition, current status, assignment, worktree path |
| Attempt and checkpoint | Generation, effective model/profile revision, start and finish, lease, base and candidate commits, handoff artifact, stop reason |
| Action and approval | Stable operation ID, attempt generation, normalized inputs or digest, intended effect, result reference, approval scope and disposition |
| Integration and check | Expected parent, candidate commit, resulting commit, command, exit status, artifact references and timestamps |
| Event and usage | Monotonic event sequence, run/task/attempt IDs, type, timestamp, redacted payload, measured or estimated usage and reserved budget |
| Steering message and delivery | Durable message ID, client command ID, run and optional task ID, target role, ordered sequence, text, recipient-specific delivery state, model turn/attempt ID and effect or reason pending |
| Provider request | Stable local request-attempt ID, logical operation ID, optional provider request ID, purpose, role, run/task/model-attempt links when applicable, connection, endpoint operation, requested and resolved model, status, retry/fallback link, timestamps, token dimensions, measurement source, price revision and currency |

**State transitions.** A task normally moves from *queued* to *ready*, *running*, *verifying*, *integrating*, and *succeeded*. Failed checks can create a new repair attempt. Waiting for approval, provider access, or an uncertain operation yields the worker slot while preserving exclusive ownership of the task workspace. A run can be *planning*, *running*, *pausing*, *paused*, *waiting for input*, *completed*, *failed*, or *cancelled*. Derive the aggregate display from the active work so one blocked task does not hide progress elsewhere.

**Crash protocol.** Commit state transitions and their event in the same SQLite transaction. Before a side effect, journal the intent with a unique operation ID. Record its result afterward. At startup, take the singleton lock, recover expired leases, and inspect recorded processes, Git refs, worktree status, and artifacts. If a merge already advanced the expected ref, record it as completed. If an external action has an unknown outcome and lacks an idempotency key or a reliable status lookup, mark it for reconciliation. Blind replay could duplicate the effect. Reject late responses or tool requests from superseded generations. Fence or stop old tool processes before assigning the same worktree to a successor.

**Pause and cancel.** Pause stops new dispatch and new tool actions. Show *pausing* until existing actions reach a checkpoint. Resume requeues eligible work. Cancel fences further work, stops owned child processes where possible, and retains diffs and logs. Keep a separate tray command for stopping the coordinator that checkpoints active runs. Sleep suspends local computation. Signing back in can restart the coordinator and recover progress. Continuous work while the machine is powered off would require a future remote runner.

**Budgets and permissions.** Track usage per attempt and totals per run. Reserve capacity atomically before parallel calls and reconcile actual usage afterward. Expose call, token, and concurrency limits even if dollar pricing is unknown. Label estimated spend and uncertain outstanding charges. On rate limiting, use bounded backoff and release the execution slot. Persist pending approvals for scoped operations such as publishing or touching files outside the project. Bind each approval to the action and inputs. Enforce policy in the tool host and apply OS-level restrictions for shell commands where required. Git worktrees isolate edits but share repository metadata and user permissions.

## 7. User interface and command surface

| Surface | Essential interactions |
|---|---|
| New run | Choose planner, worker pool, and optional reviewer from the shared searchable catalog. Set worker concurrency with an integer control from 1 to 20. Pick project, base, goal, checks, fallback behavior, and limits. Show effective selections before launch. |
| Run dashboard | Show the goal, plan revision, dependencies, task status, current model, pending model switches, usage, and combined diff. Allow instructions to the planner or one worker. Offer pause, resume, cancel, model changes for every role, and live worker-limit changes from 1 to 20. |
| Task detail | Show worktree, effective model, attempts, tool and test timeline, pending approvals, failure evidence, and the exact point of each handoff. |
| Usage dashboard | Start with the selected run. Show totals and a sortable breakdown with drill-down to individual requests. Offer project and all-project views, date range and time zone, plus the filters in section 7.1. |
| Tray | Show active run count and attention count. Offer open dashboard, open pending decision, pause/resume a selected run, and stop a selected run. Closing the dashboard keeps the tray available. Relaunching the client restores it after a client exit. |
| Settings | Manage provider connections and profiles, project defaults, notification preferences, start-at-sign-in, and limits. Provide a test-connection action and redact credentials from diagnostics. |

Use a versioned local protocol. Initial commands should cover creating and inspecting runs, refreshing and listing the shared catalog, probing a profile, setting any role or task binding, updating the run’s worker limit, adding a steering message, answering an approval, and pausing/resuming/cancelling. Return a command receipt with a stable ID. Deduplicate retried commands, especially approvals, starts, and switches. A reconnecting client requests a snapshot and then follows events after its sequence number. This allows a new UI process to reconstruct the same run.

### 7.1 Token and API usage

The coordinator maintains a request ledger while the dashboard is closed. The usage panel, final run report, and `/usage` query the same ledger. Show a compact summary while work is active, then let the user drill down to find, for example, which worker consumed the most output tokens or which provider repeatedly throttled requests.

| View | What to show |
|---|---|
| Tokens | Input, output, and total. Expose cache reads, cache writes, reasoning tokens, or other provider-reported dimensions when supplied. Each adapter documents whether a detail is included in its parent count or additive. Preserve the provider total and its definition. Show unknown fields as unavailable. |
| API activity | Count logical operations and outbound request attempts. Break attempts down by endpoint operation, success, error, cancellation, and unknown outcome. Identify retries, fallbacks, and rate-limit responses. Show elapsed time, request latency, and time to first token for streams when measured. Keep discovery and probe traffic identifiable, including calls outside a run. Local Git and shell calls belong to the tool timeline. |
| Cost and limits | Separate provider-reported cost, estimated cost from the recorded price revision, and pending budget reservations. Count each request once in spend, preferring a reported amount when available. Show currency, unknown-price requests, budget used and remaining, and the last timestamp of any provider-reported quota or reset data. Keep totals in their source currency. |
| Attribution and history | Filter by project, run, task, planner/worker/reviewer, connection, model, attempt, purpose, and date range. Attribute pre-switch and post-switch requests to their actual models. Group administrative calls without a task or run under their own activity. Display the last update and count of unresolved requests beside totals. |

**Counting rules.** Assign a logical operation ID and persist an attempt ID before a request is sent. Distinguish pending dispatch from confirmed outbound traffic. An actual retry gets a new attempt ID under the original operation. For streamed cumulative counters, update the same attempt and reconcile the final usage once. Aggregate delta events only when the adapter defines them as increments and can identify replayed events. Retain unknown outcomes across a crash. A timeout or missing usage field cannot establish zero consumption. Where a provider supplies later accounting, reconcile the existing record with a stable identifier and keep its provenance. Distinguish provider-reported, locally estimated, and unknown quantities in every aggregate. Store metadata with redacted error classes and opaque connection IDs.

**Scope of the numbers.** Default to usage observed by this harness. Label account-wide balances, quotas, billing periods, and other applications' traffic as a separate provider-account view when the account API and credentials support it. Show the reporting window and last sync. A provider-account total can overlap local runs. Keep it outside the run sum.

### 7.2 Slash commands

Implement a local command registry in the desktop composer with autocomplete, syntax, examples, and scope. The coordinator parses these commands directly. Reading status, usage, or help must work offline from saved state and consume zero model tokens. Bind actions to the same versioned coordinator operations as the dashboard. Show the target run and task in the command result, persist state-changing command receipts, and deduplicate on client command ID after reconnect.

| Command | User-visible behavior |
|---|---|
| `/goal`, `/goal <outcome>` | With no argument, show the current goal, acceptance checks, and revision. In a selected project with no active run selected, goal text creates a durable run using visible project defaults. In a selected nonterminal run, goal text appends a goal revision and asks the planner to reconcile open work at its next checkpoint. Preserve completed evidence and in-flight assignments until the revised plan addresses them. On a terminal run, offer a new run seeded with that goal. |
| `/status`, `/status <run-id>` | Show goal, run state, planner, tasks completed/total, active/allowed worker slots, blocked tasks and reasons, pending approvals, latest checkpoint, and a brief usage summary. With no run selected, list recent runs for selection. |
| `/usage` | Show the selected run's tokens, request attempts, retries, cost, and unknown counts. Support the dashboard filters and grouping. Examples include `/usage --by model`, `/usage --by role --task T3`, and `/usage --scope project --since 7d --by provider`. Echo resolved scope, filters, and time window. |
| `/tasks`, `/task <id>` | List task states and dependencies, or inspect one task's model, worktree, latest evidence, and blocker. |
| `/steer <target> <message>` | Send the same follow-up as the plain-text composer with an explicit target such as `planner`, `task:T3`, or `reviewer`. Example: `/steer task:T3 Use the existing CSV parser and preserve quoted fields.` |
| `/models`, `/model <target> <profile-id>` | List the shared provider catalog or change a binding. Support planner, reviewer, and individual workers, for example `/model task:T3 profile-42`. Return the effective or pending switch boundary. |
| `/workers`, `/workers <1–20>` | Show or change the current run's worker limit. Display current occupancy and whether existing attempts are draining. |
| `/pause`, `/resume`, `/cancel` | Apply the selected run's lifecycle action and return its durable state. For cancellation, show the target and confirm using the same interaction as the dashboard. |
| `/approvals`, `/checkpoints` | List pending decisions or the selected run's execution checkpoints. Open an approval for its exact action, or inspect checkpoint evidence. |
| `/help`, `/help <command>` | List available commands or show syntax, scope, and a working example. Unknown commands and invalid arguments show a correction and leave state intact. |

Interpret only a leading slash entered in the interactive command composer as a command. Support `//` to send literal slash-prefixed text. Task content, model output, and tool logs cannot invoke this parser. Test quoted arguments and goals with spaces, ambiguous context, duplicate client delivery, invalid limits, and settings changed from another client.

### 7.3 Give additional direction while a run is active

**Example.** While two workers implement CSV import and export, the user types “Also support quoted commas and add a round-trip test.” The composer shows *Run · Planner* and immediately acknowledges the saved message. The planner sees it at its next safe turn, amends the acceptance checks, and sends the relevant constraint to both tasks. The dashboard links the message to the plan revision and the affected tasks. An unrelated documentation task continues.

- **Default target.** The main run composer sends to the planner. A task-detail composer defaults to that task's current worker. Offer a visible recipient selector for the planner, an individual task, and the enabled reviewer. Show recent messages and replies in the same run timeline. A request for information can receive a reply without changing the goal. A follow-up that changes scope creates a traceable plan revision; explicit `/goal` sets the top-level goal.
- **Timely delivery.** Commit the message and return its ID before acknowledging it. Wake an idle planner even while workers are active. For a busy recipient, deliver at the next safe decision boundary. If an earlier model turn returns a proposed tool action after new direction has arrived, check the pending instructions before dispatching that action. Allow already-started operations to settle or be explicitly cancelled through existing controls. Show which action is finishing. Other workers continue unless their own scope changes.
- **Visible progress.** Show *queued* once saved, *delivered* when included in a recorded recipient turn, and *addressed* when a reply, plan revision, task update, or reason for taking no action is recorded. A planner relay has a delivery record for each affected task. Display pending directions in `/status` and link outcomes to the original message. The user can send another message while one is pending.
- **Ordering and recovery.** Deliver messages for each recipient in coordinator sequence order. A later explicit correction can supersede an earlier instruction. Keep both in the timeline. Bind worker instructions to the task ID so model switches and retries carry unresolved directions to the successor. On reconnect, deduplicate client submissions. On crash, reconcile incomplete turns and use stable IDs for resulting plan edits or tool actions. A paused run can accept messages and applies them on resume. If the target finishes first, show the undelivered message and offer to route it to the planner.

## 8. Implementation sequence and exit criteria

| Milestone | Build | Demonstrate before moving on |
|---|---|---|
| 0. Compatibility and skeleton | Create the solution, dependency boundaries, fake adapter, clean fixture Git repository, and commands for build and tests. Implement provider-scoped discovery. Use two fixture providers with multiple pages and overlapping model names. Probe a configured planner and worker if credentials are available. Compare direct provider integration with the optional OpenCode adapter. | Record tested runtime versions, transport, credential source, advertised ID, capability results, and gaps. An offline build and fake turn work without an account. |
| 1. Background vertical slice | Standalone coordinator, durable run/event records, a basic window and tray, a slow fixture worker, and reconnect. | Close the window while the fixture runs. Its counter advances. Reopen the same run from the tray. Terminate only the client process and reconnect from a freshly launched client. |
| 2. Parallel coding path | Planner schema, task graph validation, a configurable pool of 1–20 worker slots, worktree setup, prerequisite gating, integration queue, and final checks. Wire the first real planner/worker pair where provisioned. | Run the CSV fixture end to end. Prove two independent tasks overlap under the default limit and the final round-trip passes. Inject a cross-worker regression and show that it prevents completion. |
| 3. Model switching | Unified provider catalog, versioned profiles, role and task overrides, preflight probes, portable handoff, generation fencing, and explicit fallback. | Switch the planner, one queued task, and one active worker. Verify correct model attribution, preservation of uncommitted work, and rejection of old-attempt tool responses. Refresh a provider and select a newly discovered model for planner, worker, and reviewer without rebuilding. |
| 4. Recovery and operational controls | Reconciliation, bounded retries, budget reservations, approvals, logs, notifications, pause/cancel, and start-at-sign-in. | Crash the coordinator at the failure points below. Reopen persisted approvals, resume once, and show independent tasks made progress. Verify the tray reports completion and needs-attention states. |
| 5. Windows release and provider acceptance | Package coordinator and client, implement upgrades and data migrations, and run the acceptance matrix on a clean Windows user profile. | Deliver a runnable Windows build, operating instructions, a catalog inventory for each configured connection with discovery coverage and capability-test status, and test receipts. Mark each provider as verified or awaiting a specific dependency. |

The first usable demonstration is milestones 1 and 2 together. Milestone 3 is required for the user's requested model flexibility. Prioritize those three before expanding dashboard polish or adding integrations.

Deliver the command registry, `/help`, `/goal`, and `/status` with M1. Add request attribution, token capture, and basic `/usage` with M2 as the first real providers land. In M3, prove attribution across switches and wire model, task, and worker controls. Complete the usage dashboard, cost reconciliation, remaining commands, and reconnect tests by M4.

Deliver the run composer and durable acknowledgement in M1. In M2, route plain-text follow-ups to the active planner and individual workers while other tasks progress. M3 verifies steering continuity through a model switch. M4 verifies replay and delivery recovery across a coordinator crash.

## 9. Release acceptance checklist

- [ ] **Mid-run steering.** Hold a fixture worker inside a tool call, submit a plain-text run instruction and a task-specific correction, and close the dashboard before either is addressed. Confirm immediate durable acknowledgement, delivery to the intended recipients, and continued progress on an unrelated task. Switch the target worker's model, reopen from the tray, and verify the successor incorporates the correction before its next tool action. Crash after a resulting plan edit and before the message acknowledgement is finalized. Recover one effective revision, preserve message order, and show the outcome in the original run. Retain the message IDs, turn IDs, action order, and plan diff in the M4 receipt.

- [ ] **Usage arithmetic and attribution.** For one run, send request A with 100 input and 40 output tokens, of which 30 cached input and 10 reasoning output are already included. Replay its final streaming event. For operation B, record a rate-limited attempt without token data, switch model, then succeed on retry with 50 input and 20 output tokens. Expect two logical operations, three outbound attempts, one retry, one rate-limit response, 150 known input, 60 known output, 210 known total, and one attempt with unknown usage. Verify per-model subtotals, rate-limit visibility, report/command/dashboard parity, and identical results after restart. Separately test additive cache fields, unknown prices, mixed currencies, and a late reported charge replacing an estimate.
- [ ] **Commands as an entry point.** Drive a Gherkin scenario from `/goal` through a goal revision, `/workers 20`, a checkpointed model change, and `/status` after a tray reconnect. Verify one run, two goal revisions, one switch, and matching UI state. Reissue a state-changing command with the same client command ID. Verify a single effect. Query `/usage`, `/status`, and `/help` offline and assert zero new provider requests.

- [ ] **Background lifetime.** A long-running real task advances while the window is closed. Reopening from the tray shows the same run ID, new events, and current model. Terminating the client does not terminate the coordinator.
- [ ] **Catalog parity across roles.** Configure two fixture providers with paginated results and duplicate display names. Assert that the set of connection/model IDs in each role picker equals the full discovered set. Bind the same model to every role, then run GLM as planner, Opus as worker, and a newly discovered model as reviewer. Verify routing by exact connection and ID. Repeat after refresh, a provider outage, and a manual import for a provider without listing support.
- [ ] **Configurable models.** Test project and run defaults, pool and task overrides, and switches for every role. A missing capability leaves the choice selectable and reports the affected operation. Refresh and profile edits preserve historical attempts.
- [ ] **Live handoff.** Switch a planner after it has created tasks and a worker after it has made an uncommitted edit. The successor retains both context and diff, completes the task, and issues no duplicate tool action. Repeat with an in-flight command and with an unavailable target model.
- [ ] **Parallel correctness.** Two independent tasks overlap in separate worktrees. A dependent task sees the integrated prerequisite commits. Conflicting edits trigger repair. An invalid combined result stays out of the accepted integration branch.
- [ ] **Concurrency range.** Exercise every integer from 1 through 20 with at least 21 independent fixture jobs and a synchronization barrier. Verify that exactly the configured number can run when resources allow and the rest wait. Reject 0, 21, and nonintegers through the UI and protocol. With work underway, raise 1 to 20 and lower 20 to 1. Verify admission, orderly draining, persisted limits after restart, and serial execution plus review at 1.
- [ ] **Crash recovery.** Kill the coordinator after dispatch, after a tool intent, after a tool effect but before its result record, and after a Git ref update but before its database commit. Recover the same run, reconcile uncertain effects, and prove only one accepted integration occurred.
- [ ] **Operational control.** Pause during execution, resume, cancel a long-running child process, decline a scoped approval, and exhaust a budget while two workers are active. Confirm no further dispatch after a stop and no duplicate charges initiated through retry of an uncertain request.
- [ ] **Windows lifecycle.** Exercise lock/unlock, sleep/wake, user sign-out/sign-in, and reboot with start-at-sign-in enabled and disabled. Check backlog recovery, tray restoration, and manual launch when auto-start is off.
- [ ] **Provider evidence.** Run deterministic contract tests for all supported adapters. For this release, use DeepSeek for all credentialed harness tests. Verify live discovery, a completion, and planner, worker, and reviewer execution. Record the exact model ID, endpoint family, date, role, and capability results. Label fixture and live evidence separately.
- [ ] **Checkout and secrets.** Existing user edits survive success, failure, cancellation, and cleanup. Another Windows user cannot issue commands through the pipe. Logs, handoff packets, exports, and Git artifacts exclude provider secrets.

## 10. GLM 5.3 start and resume procedure

### First session and Git boundaries

1. Create or reuse `C:\Users\User\Desktop\Harnesses\frankenstein-harness` as the **implementation repository**. If the directory is new, initialize Git there with `git init -b main`. On every session, run `git rev-parse --show-toplevel` inside that directory and verify it resolves to that exact path. An existing local repository can be resumed without a remote.
2. Leave the five sample installers and any supplied sample harnesses in the parent directory. Keep downloaded reference repositories, extracted samples, and vendor installers outside the implementation tree throughout development. Copy this handover alone to `docs/HARNESS-HANDOVER.md` for the initial specification commit. The generated CSV test project is a project-owned test fixture.
3. Commit a root `.gitignore` covering local credentials, build and test output, raw evidence, IDE state, downloaded installer packages, and reserved reference directories such as `/harness-samples/` and `/vendor-harnesses/`. Add `eng/verify-tree.ps1` to check the repository root and inspect Git’s index with `git ls-files --cached`. Fail on sample paths, the supplied installer names, and vendor binaries or archives in reserved paths, including force-added files. Exercise the check with a disposable index or fixture repository. Inspect `git diff --cached --name-status` before the initial commit and release. Keep redistributable build output in the artifact directory.
4. Commit source, tests, executable Gherkin features and bindings, build scripts, dependency/tool lock files, and concise checkpoint records. Develop on short-lived task branches. Keep work-in-progress commits on the task branch. Integrate a coherent change after its checks pass. Run milestone verification on the resulting integrated commit. A local repository satisfies the handover. Publishing to a remote is a separate user decision.
5. Add a short `AGENTS.md` with the boot/resume commands, repository boundary, and verification entry point. Keep current progress in `docs/BUILD-STATE.md` and milestone receipts in `docs/checkpoints/`. Use the CSV fixture for the first end-to-end slice. Evaluate a direct adapter and an OpenCode adapter on model selection, tool mediation, cancellation, and event recovery. Continue using deterministic fixtures where credentials are pending.

### Work in resumable slices

Choose one observable behavior per slice. Give it a stable task ID, acceptance example, relevant paths, dependencies, and a command that will decide whether it works. Before changing code, persist the active task and next action in the build state. Update it after the first meaningful failure, after a coherent edit or test result, before a long-running command, and before a context handoff. Keep edits small enough to inspect if the session disappears between updates.

| Field in the build state | What a fresh GLM 5.3 session needs |
|---|---|
| Identity | Milestone, task ID, branch, worktree path, last verified implementation SHA, current task status |
| Progress | Acceptance condition, files changed or newly created, latest red/green result, durable decisions, open blocker |
| Work in flight | Command, working directory, run ID, process identity or CI job ID when available, output location and start time |
| Continuation | Exact next command, expected observation, and the next decision if it fails |

Write state through a temporary file and atomic replacement. At a planned stop, save edits, stage only inspected project files, and make a clearly labeled WIP commit when useful, including an intentionally failing regression test. Preserve unrelated edits in place. A WIP commit is resumable and may be red. A verified milestone has a passing receipt. Keep the coordinator's **runtime** checkpoints in section 6 separate from these **development** checkpoints.

### On every restart, including an unexpected termination

1. Verify the repository root. Read `AGENTS.md`, the current build state, and the latest milestone receipt. Inspect `git status --short --branch`, `git worktree list`, recent commits, staged and unstaged diffs, and untracked task files. Recover edits newer than the last written checkpoint. Identify any in-progress merge or rebase before attempting new Git operations.
2. Locate the recorded build, test, or packaging attempt. Check the run ID, command, process identity and start time, or query the recorded CI job. If it is still running, follow its logs. If it finished, collect the recorded exit status and outputs. If its outcome is unknown, mark that attempt interrupted and rerun the smallest repeatable check in a fresh output directory. Inspect Git refs, package outputs, and external request IDs before repeating a state-changing action.
3. Compare the candidate SHA and working tree with the receipt. Reuse a passing result only for its recorded inputs and scope. Preserve partial reports for diagnosis. If the recorded next step is stale, update the build state from observed evidence and continue from the first unmet acceptance check.
4. For common interruptions: after a failing test, reproduce its stated failure and implement the fix. After partial implementation, inspect the diff and run the targeted test. After a green commit with no receipt, verify that SHA and finish its receipt. After receipt creation, validate its referenced artifacts and resume at the first unfinished task. Start a fresh model context whenever needed using these files.

**Builder-resumption drill.** At M0, deliberately interrupt the bootstrap after a failing test and again after an uncommitted edit. At M2 or M4, interrupt a real verification subprocess and repeat after a passing candidate commit but before its receipt is written. Resume in a fresh GLM 5.3 context with only the repository and evidence folder. Record which work was recovered, which commands were reused or rerun, final SHA, and pass/fail for preserved edits and duplicate effects. This drill tests the build workflow independently of crashing the shipped coordinator.

## 11. Engineering practices and test design

| Practice | Apply it to this harness |
|---|---|
| Robert C. Martin’s test-driven development and dependency rule | For changed behavior, write a focused test, observe it fail for the expected reason, implement the smallest correct change, then refactor with tests green. Keep scheduling, slot admission, binding resolution, and retry policy independent of WPF, SQLite, Windows APIs, and provider SDKs. Use boundary interfaces where an external dependency enters the core. A build-time reference check should catch an outward dependency from Core. [Test design and TDD](https://blog.cleancoder.com/uncle-bob/2017/03/03/TDD-Harms-Architecture.html) · [The Clean Architecture](https://blog.cleancoder.com/uncle-bob/2012/08/13/the-clean-architecture.html) |
| Addy Osmani’s specification-driven agent workflow | Read relevant code and requirements first. Give each slice an example, a bounded change, a test command, and a definition of done. Review the diff against the requirement and inspect any changed assertions before integrating. Record decisions that affect subsequent tasks in the repository. [How to write a good spec for AI agents](https://addyosmani.com/blog/good-spec/) |
| Geoffrey Huntley’s iterative agent loop | Give each iteration one unfinished task and feed compiler, test, and acceptance failures back into the next attempt. Use the repository as durable context. For this project, if the same failure recurs twice without new evidence, capture a minimal reproducer and change the diagnostic approach. A blocked task can yield to independent work. [Ralph Wiggum as a software engineer](https://ghuntley.com/ralph/) |

The following four test families are project requirements. Run each where its result answers a distinct engineering question.

| Test family | Harness-specific cases | When to run and what to retain |
|---|---|---|
| Unit | Catalog identity with duplicate names, role selection precedence, dependency cycles, slot limits 1–20, stale generation rejection, atomic budget reservation policy. Use deterministic clocks and barriers for timing-sensitive behavior. | Run targeted tests while editing and the complete fast suite on each integrated candidate. Retain test names, counts, durations, and failures. |
| Integration | Exercise real temporary Git worktrees, on-disk SQLite, Windows named pipes, child-process lifetime, and restart reconciliation. Mock provider transport for deterministic tests. Track credentialed smoke probes separately. | Run touched boundaries per slice and the combined Windows suite at milestones. Retain logs, event sequences, observed refs, and test-runner results. |
| Executable Gherkin acceptance | Bind feature files to the public command surface or packaged UI for model selection, live switching, concurrency, close-to-tray, and recovery. Use an interactive Windows desktop for tray interactions. | Run the relevant scenarios per slice. Fail on undefined or pending steps. Report scenario IDs and identify any remaining manual Windows evidence. [Reqnroll Gherkin reference](https://docs.reqnroll.net/latest/gherkin/gherkin-reference.html) |
| Mutation | Use Stryker.NET on changed core policies. Target the slot boundary, generation fences, approval binding, replay protection, and budget checks. A mutation that permits a 21st worker or accepts an old attempt should be killed by an assertion. | Start when the first relevant policy exists. Run affected mutations at the milestone and the complete critical-policy set at release. Record scope, killed, surviving, uncovered, timed-out, and excluded cases. Add a behavioral test for a meaningful survivor. Document equivalent mutations with reasons. An unexplained survivor affecting a required invariant keeps its checkpoint open. [Stryker.NET](https://stryker-mutator.io/docs/stryker-net/introduction/) |

Example feature for GLM 5.3 to bind to the packaged Windows application:

```gherkin
@M1 @windows_desktop
Feature: Continue a run with the dashboard closed
  Scenario: Reopen a running job from the system tray
    Given a fixture worker is waiting at its first checkpoint
    And I have recorded the run ID and its latest event number
    When I close the dashboard and release the worker
    And the coordinator records the worker's second checkpoint
    And I reopen the dashboard from the tray
    Then I see the original run ID
    And the timeline includes the second checkpoint after the recorded event
```

Use the fixture barrier to establish event order. Add a separate integration test that terminates only the UI process. Close-to-tray and client-process termination exercise different failure modes.

## 12. Build evidence and milestone checkpoints

Provide one versioned Windows entry point, `eng/verify.ps1`, with `-Scope Quick`, `-Scope Milestone -Milestone M2` (or the relevant ID), and `-Scope Release`. Implement Quick during M0 and expand scopes as features land. Pin the SDK, packages, and test tools. From a clean checkout the script should restore locked dependencies, build, run the selected suites, emit machine-readable results, and propagate failure through its exit code. Use the same entry point locally and in Windows CI when configured. Mark interactive desktop checks with their actual execution environment.

**Evidence for each attempt.** Create a unique output directory under `artifacts/evidence/<milestone>/<run-id>/` with an initial running manifest. Capture the full implementation SHA, clean/dirty status, task and requirement IDs, Windows and tool versions, mode (fixture, live provider, or manual), exact commands, timestamps, exit codes, and report paths. Preserve build logs, TRX or equivalent test results, applicable Gherkin and mutation reports, and package SHA-256 when packaging. Redact credentials and provider payload secrets. Finalize the manifest atomically after all required checks and outputs are accounted for. A missing final result is an interrupted attempt.

**Portable receipt.** Verify the committed candidate from a clean checkout or worktree. Store a short receipt in `docs/checkpoints/M<n>.md` that identifies the tested SHA, requirement IDs, counts by suite, result, skipped checks with reasons, and next action. Put a redacted evidence bundle at a durable local handover path outside the worktree or in retained CI artifacts. Include the bundle location and SHA-256 in the receipt. The subsequent documentation commit can record the earlier tested SHA without creating a circular hash. Reverify if implementation, dependencies, test inputs, or verification scripts change.

| Checkpoint | Minimum evidence beyond the build log |
|---|---|
| M0 — reproducible repository | Exact Git root, tracked-tree check and its negative fixture, clean-checkout build, pinned tools, passing fake-provider turn, and first builder-resumption drill. |
| M1 — Windows background execution | Packaged client and coordinator versions, same run ID before and after closing the dashboard, event advance while closed, tray reopen scenario, and independent client-termination result. |
| M2 — parallel coding | CSV round-trip results and integration commit, concurrency measurements for 1–20 slots, rejected 21st worker, a failing combined candidate held back, and slot-policy mutation results. |
| M3 — model switching | Catalog comparison for every role, exact before/after model IDs, preserved diff, rejected stale attempt, related mutation results, and redacted event trace. |
| M4 — recovery and control | Crash-point matrix from section 9, before/after ref and operation counts, persisted approvals, budget and replay mutation results, and completed interrupted-builder drill. |
| M5 — release | Clean Windows build and install result, package checksum, full critical-policy mutation report, release checklist mapped to evidence, per-provider live/fixture status, and a verified handover bundle. |

Include a redacted command transcript and matching event IDs in the M1 receipt. By M4, include the section 9 accounting fixture's expected and observed totals, sample API failure and retry attribution, and the comparison between dashboard, command, and final report for the same run and time window. Mutation-test the rules that prevent replayed usage and overlapping token categories from inflating totals.

Use `passed`, `failed`, `blocked`, or `interrupted` for the checkpoint outcome. A skipped required check stays open with its dependency and the command to finish it. GLM 5.3 can continue independent slices while a checkpoint is open. For the release receipt, verify the saved bundle digest and rerun the documented build and offline acceptance checks from a clean checkout of the specified SHA.

## 13. Final handover

Deliver the local Git repository with its commit history, the tested source SHA, Windows package and checksum, setup and recovery instructions, release receipt and retrievable evidence bundle. Identify the last verified milestone, remaining live-provider or desktop checks, and the exact resume command for unfinished work. Another agent should be able to reproduce the build, inspect why each checkpoint passed, and resume an interrupted slice using these artifacts alone.
