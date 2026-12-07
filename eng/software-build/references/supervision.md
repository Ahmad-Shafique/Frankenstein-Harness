# Operating the build

Read the section for the active role. Shared sections cover planning, staffing, resume, decisions and shutdown. Refer to [role bindings](roles.md), [engineering practices](engineering.md) and the [coordinator commands](coordinator.md) throughout. The owner performs only the initial setup and planning.

## Job setup

1. For scheduled builds, register two separate project jobs using the host scheduler. Preserve the original phase on retries. The review interval is 5 elapsed hours and dispatch is every 30 minutes by default. Check actual next occurrences where visible. A daily clock expression that resets a five-hour interval at midnight can produce an unintended short interval.
2. Reconcile by saved ID or project, build ID and role under the lease. Persist each ID immediately. Search pending and existing jobs before retrying uncertain creation. Update matches in place. For a legacy combined job, remove dispatch before enabling a separate launcher. Leave unrelated jobs alone. Keep the build initializing or paused during setup. Early wakes leave worker state untouched.
3. Read back both IDs, build, project, host, role prompt, active state, interval, model and effort. Only then run `start` with the verified IDs. If a setting fails, record the exact error, repair in scope and pause half-configured jobs if setup remains incomplete. Report pending setup accurately. Release the lease before the first dispatch. Trigger the saved launcher if supported, otherwise report the next eligible wake.

Put the build ID, coordinator address, role binding, shared paths, effective settings, objective adapter and direct [review](../review.md) or [launch](../launch.md) path in each job. If the installed files are inaccessible, supply the relevant versioned instructions alongside the brief.

**Strategy job**

> Use software-build as the review strategist. Read the latest published plans and decisions. Review new evidence and actual diffs against the acceptance register and engineering practices. Revise plans together when warranted, log changes and identify affected assignments. Honor pause and closure. Leave dispatch and integration to the launcher.

**Launcher job**

> Use software-build as the launcher. Reconcile pending and active objectives. Route each handback through the coordinator-owned flow: verify the uncommitted lane and evidence, create and gate a coordinator commit, merge with `--no-ff`, gate the merged tree, run `finish done`, `sync` and push the accepted SHA. Claim independent ready slices under current limits only after delivery is reconciled. Verify each activation. Record progress, capacity, blockers and recovery steps. Publish one outcome sentence per completion. Honor pause and closure.

The launcher is the integration coordinator. Accept handbacks only through the [coordinator-owned procedure](coordinator.md#acceptance-and-git-publication): workers leave uncommitted changes on isolated lanes; the coordinator checks scope and evidence, commits, gates, merges with `--no-ff`, gates the merged tree, accepts through `finish done`, syncs and then pushes the accepted SHA.

## Direct loop

[Direct loop](../launch.md#direct-loop)

## Strategy and tactical planning

The owner strategist initially publishes and the review strategist maintains two documents from the same requirements and acceptance baseline. Reuse the project's established paths and record them in shared state.

- **Strategy document** (`docs/BUILD-STRATEGY.md`). Describe the outcome, constraints, architecture and shared contracts, milestone dependencies, integration approach and final deliverable checks. Link milestones to requirement and acceptance IDs.
- **Tactical runbook** (`docs/BUILD-RUNBOOK.md`). Translate the strategy into ordered, claimable slices. Give each a stable task ID, parent milestone and requirement IDs, prerequisites, owned files or interfaces, implementation steps, and observable criteria the executor can satisfy within its claim. Specify the exact checks and expected results, receipt location, integration order and launcher-owned integration checks. List each [feature directory and local guide](../features.md), the first blocking checks, independent work, shared writes and the first ready slices.

Publish the plans with one append-only change log (default `docs/BUILD-PLAN-CHANGES.md`). For the baseline and every edit to either document, record the publication time, author, document and old/new revision, what changed, why, supporting evidence or user decision, and affected milestones, slices or active goals. Link each entry to recoverable plan versions. Commit the changed documents and entry together using a unique revision label, or save immutable, labeled snapshots together in shared state. For execution, publish the full set and task contracts through `plan` under the lease. Its transaction advances the authoritative revision. For plan only, publish a labeled bundle or commit and update the handoff pointer last. A reader with a historical revision must be able to retrieve both plans as they stood then. Record a reversal as a new entry.

For a build with a single existing runbook, preserve its last published version and history. On conversion, derive both documents from it, preserve task IDs and claim history, recheck accepted evidence and link the old revision in the initial log entry. Existing workers checkpoint against their assigned criteria. Follow [legacy migration](coordinator.md#existing-builds) before issuing new claims.

## Each strategy review

[Each strategy review](../review.md#each-strategy-review)

## Worker settings

Record the mode and target for each AI the user assigned at the shared dispatch ledger. Use one stable executor group across launcher chats, devices and model aliases for the same AI. Use two concurrent executors per assigned AI per build by default. One canonical account pool enforces any aggregate cap across builds. Only its recorded quota coordinator changes that cap. A user may select another count (including zero) or request weekly-quota pacing for particular subscriptions. Carry the decision, its scope and effective targets forward on resume. The number of ready cards and the subscription price cannot establish an authorized target.

**Fixed target.** Claim up to the recorded count when independent work is ready. Count a direct-mode coordinator doing a card as one executor. Route starts and reassignments through the integration owner. Count reserved, pending and running work once, including delegated executors. When a target falls, hold new starts and finish or checkpoint work at safe boundaries. Preserve branch ownership and receipts. A parked checkout releases execution capacity once its worker is confirmed stopped and its execution reservation is reconciled.

**Weekly pacing, on user request.** Use the provider's usage readout or a timestamped user-supplied reading. Identify the actual account or shared quota pool, units, remaining allowance, reset time and any shorter usage windows. On every launcher wake and before a new batch:

1. Subtract expected spend by planners, reviews, nonparticipating builds and interactive chats from the remaining allowance. Use recent measured consumption per executor-hour for the actual model and effort. Estimate the working hours until reset, accounting for availability. Percentage meters can be used directly in percentage points.
2. Divide the spendable allowance by the remaining working hours, then by the observed cost of one executor-hour. Round down to a sustainable count and limit it to ready work, explicit user constraints and shorter usage windows. For example, 48 spendable points over 12 working hours at one point per executor-hour supports four workers. With 12 spendable points it supports one. For mixed-cost AIs sharing an allowance, allocate one hourly budget across all participating builds and groups so the sum of each target times its measured rate fits. Independent allowances may support different counts.
3. Compare observed spend with the trajectory to reset and adjust at dispatch boundaries. Record the mode, source and time, targets, active/pending counts and next check. When readings, reset or rates are unavailable, retain the last supported target (two initially), defer increases and indicate the missing input. Known exhaustion pauses new paid starts until the relevant allowance returns.

## Each launcher wake

[Each launcher wake](../launch.md#each-launcher-wake)

## Launch recovery

[Launch recovery](../launch.md#launch-recovery)

## Resuming a build or slice

**Build continuity.** The project handoff entry point identifies the build ID and where to read its authoritative state. Keep the integration target, published plans and decisions, execution mode, role/host/chat bindings, owned job IDs, ledger location, run state and latest checkpoint links there or in the state it references. Use repo-relative document paths and identify the owner of host-local resources. Keep the live dispatch ledger at its recorded location.

**Worker checkpoints.** At meaningful progress, before a long or externally visible operation, and before a planned interruption, update the attempt's existing receipt with the following details.

- Build, task, attempt/claim, assigned plan revision, base and write boundary.
- The retrievable isolated checkout or a content-complete patch/archive against the named base, including new files. Leave it uncommitted. Identify the assigned base SHA and exact tested diff snapshot separately from later edits, and include status plus a complete changed-path inventory. Use an exchange location the coordinator or next worker can access within existing permissions.
- The last relevant command, working directory, result and evidence link, followed by the first unfinished check and exact next action. For outstanding operations record their non-secret IDs, known disposition and how to check it.

**Resume in a new session.** Start from that pointer and the current request. For a status check, report from evidence. For continuation, reconcile the recorded mode, run state, jobs, ledger and actual goals before dispatch. Preserve explicit pauses and route closing builds to their existing final receipt. A fresh chat does not itself grant role ownership. Forward work to the recorded owner or launcher as applicable. Read the current slice, checkpoint and changes since its revision first. Retrieve older logs only to resolve a specific gap.
On an authorized build resume, compare any saved launcher prompt with the current worker settings. Replace superseded staffing instructions in the existing job and verify its prompt, binding and cadence before dispatch. In direct mode, give the coordinator the current settings with the assignment ledger.

**Continue or transfer.** A verified returning executor can continue its matching live claim and goal. For a replacement, the launcher uses the dispatch lock and the reconciliation rules above. After a confirmed interruption, inspect the old checkout, dirty and new files, running operations and latest receipt. Preserve the uncommitted lane, fence any late handback, then release the old claim with its recovery receipt. Record the predecessor receipt on the new attempt. If the old host is inaccessible, record the last retrievable checkpoint and what may need repeating. Keep ambiguous live ownership reserved. Apply the bounded startup recovery rule only to unbound attempts.

Before transfer, restore the proposed checkpoint in an independent checkout or equivalent clean environment. Compare the expected files, including new files, with the recoverable revision. Record the smallest reproducible check, its result and the first unfinished action. If the transfer artifact omits work, repair it or identify the last verified recoverable revision before assigning the successor.

Give the replacement a fresh claim, its own checkout and the slice objective with the checkpoint link. Verify activation as usual. The replacement retrieves the checkpoint, checks it against the current integration and plan revisions, reproduces the smallest relevant check and continues at the recorded next action. Look up an uncertain operation by its original ID or authoritative receipt. While its outcome remains unknown, hold dependent work and continue independent checks. Retry only when the recorded disposition or the service's idempotency guarantee makes it safe. When a worker completes a slice and its goal and claim are settled, the launcher may assign it any eligible unclaimed slice within the authorized scope.

## Executor goals

[Executor goals](../work.md#executor-goals)

## Worker handback

[Worker handback](../work.md#worker-handback)

## Decision register

The owner creates a durable, human-readable register, by default `docs/BUILD-DECISIONS.md`, alongside the runbook. Link it from build state, the owner's handoff and scheduled prompts. Keep one shared authoritative copy across worker checkouts. Workers submit emerging questions in receipts. The launcher or strategist records them promptly. Serialize register updates or append uniquely identified entries so a concurrent review cannot overwrite a user's answer.

For each question record a stable ID, date, decision needed, options and recommendation, affected requirements/tasks, consequence of waiting, and status (open, answered or applied). Seek a user decision for changes to product intent, acceptance, granted authority, model, cadence, or user-set limits. Make routine engineering decisions within the existing remit. While the user is away, hold only actions that depend on an answer. Carry open entries forward without repeated notifications. When the user returns, present open entries and what each would unblock. Record their actual answer and source, update dependencies, and mark it applied once incorporated. Silence never resolves an entry.

Use the build lease for shared changes. On a material answer, fence affected active tasks and hold their redispatch until the strategist publishes an updated or blocked contract. If paused, fence before resuming. Apply the amendment atomically with `resume --manifest` on authorized continuation. Record the decision ID in the change log. A status request may show pending answers without modifying the build.

## Completion and pause

On a user pause or stop, run `pause` immediately, even if another pass holds the lease. It prevents acceptance, dispatch and new activations and invalidates that lease. A transaction that committed first remains accepted. Checkpoint active work and pause the jobs owned by this build as requested. An empty queue with outstanding acceptance gets a recorded blocker and resume condition.

1. Under the shared dispatch lock, verify the agreed deliverable against the acceptance register on the integration branch. Reconcile every worker claim against its actual chat, uncommitted lane/handback, coordinator content commit, no-ff merge, evidence and push readback. Inspect `status BUILD --history`, including released and abandoned claims. Verify hashes, sync the accepted tip and confirm the agreed remote/ref contains that SHA or a descendant. If a worker can still hand back, required evidence is missing, or delivery is pending, resolve it before closure; do not mark the build complete while a push is unresolved.
2. Create or resume one durable final run receipt keyed by build ID. Record direct or scheduled mode, accepted integration commit, agreed delivery remote/ref and observed pushed SHA, final strategy and tactical revisions and their change log, acceptance register revision and link, acceptance counts, requested deliverable and its qualification receipt, worker IDs and final dispositions, and any deferred scope. Use `close` to atomically persist the closing state and receipt before changing a schedule. Every launcher, strategist and recovery pass reads this state before claiming, dispatching or publishing. Closing permits only reconciliation.
3. In scheduled mode, read both saved schedule IDs from setup. Check their project and build ownership through the host. Pause the strategist first and the launcher last. Read each job back after a change and atomically record its ID, observed status and observation time. On a retry or an uncertain response, read current host state first. Adopt an already paused job and finish the outstanding one. A missing or mismatched ID, an unreadable job or a failed update leaves shutdown unverified in the receipt with an exact recovery action. In direct mode record both schedules as inapplicable when the launch record establishes that none were created for this build.
4. Use `complete` to mark the receipt complete only when the ledger is settled, the deliverable checks passed, and both owned jobs have verified paused readbacks or verified direct-mode inapplicability. Point the handoff to this receipt. After a crash, a late wake or explicit continuation reconciles the same receipt, including the case where the last pause succeeded before it could be recorded.

For the interrupted-shutdown acceptance drill, use a disposable mock host. Start with accepted work and two active owned jobs, interrupt after the first pause but before saving its readback, then resume with the original receipt. Verify one pause per job, two final readbacks, settled workers and zero new dispatches. Repeat with direct mode, an unrelated active job, and an unavailable readback. The unrelated job must survive and the unavailable readback must keep closeout pending.

## Slot helper

The [coordinator reference](coordinator.md) replaces the per-build slot commands. Read its migration section before resuming older builds.
