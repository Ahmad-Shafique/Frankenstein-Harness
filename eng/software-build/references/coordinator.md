# Build coordinator

Use [worker_slots.py](../scripts/worker_slots.py) with Python 3.11+ and modern Git. Sections cover setup, leases, plan revisions, worker startup, publication, closeout and legacy migration. Commands below use `H` for the absolute script path, `B` for build ID, `L` for the current dispatch lease, and `T` for an attempt token. Substitute actual values. Output is JSON. A nonzero exit, `busy`, `existing` or `full` never authorizes a launch.

## One authority

All participating projects use `~/.software-build/coordinator.sqlite3` on **one coordinator OS account and host**. Record its absolute path and host in every handoff. Pass `--db ABSOLUTE_PATH` before the command as an assertion. Another path permits only `status`. Route other hosts through this coordinator. Never copy or network-mount a live ledger, change home directories to get more slots, or initialize a missing ledger on an established build. Take consistent SQLite backups with the backup API.

Use the same non-secret pool ID for a shared allowance across providers, aliases and builds. `pool` takes the expected current version, initially 0. Only the designated account coordinator may set it. Reuse an existing setting. Use `unlimited` for no aggregate concurrency limit, or an explicit nonnegative count. `staff` fixes a per-build group, model, native effort ID, pool and target, default 2. Claims cannot override limits. Lowering a target blocks starts without deleting work. A version conflict requires a fresh account-wide assessment. This bounds concurrent registered assignments. Token spending and unregistered sessions remain outside that limit.

Prepare a dedicated, existing local branch at the agreed baseline, with the acceptance register tracked. Keep that branch unoccupied by worktrees. Record the exact agreed delivery remote and ref. Give each worker an isolated lane in a separate clone or equivalent host-protected checkout cut from its assigned target SHA; a writable linked worktree sharing coordinator refs is not isolation. Workers leave changes uncommitted. Only the coordinator writes the protected repository or advances the target. Stage and test candidate trees in detached coordinator checkouts. Preserve the user's checkout. For an empty repo, establish an initial baseline commit first.

```text
python H init
python H status
python H pool account-key 3 0
python H create B ABSOLUTE_REPO refs/heads/build-integration direct
python H lock B owner-session
python H --lease L staff B group account-key MODEL EFFORT --target 2
python H --lease L plan B manifest.json
python H --lease L start B
python H --lease L unlock B
```

The example cap of 3 is illustrative. Substitute the authorized cap or `unlimited`. For scheduled work use `scheduled` on create and append `--strategist JOB_ID --launcher JOB_ID` on start and resume after verifying both jobs. A plan-only request needs no coordinator. The owner can publish an immutable file set instead.

## Dispatch lease

`lock B HOLDER` returns a random lease or `busy`. It expires after 300 seconds by default. Use `--seconds` up to 1800, renew with `--lease L renew B`, and always unlock on exit. Keep the lease private. Reacquire and reread state after expiry. Hold it across a short dispatch or amendment pass. Release during lengthy tests, drafting, polling and human waits. Concurrent passes for different builds share only short SQLite write transactions. Pool configuration uses an independent version check.

`pause B` preempts the lease. A stop retains the pause until explicitly resumed. Pause owned jobs as requested. On authorized continuation, verify saved jobs and state, acquire a fresh lease and use `resume B` with the original IDs if scheduled. Inspect and reconcile grants before restarting work. `status B` is read-only. `status B --history` includes settled rows, evidence snapshots and events. `show B REV` retrieves the exact published documents and contracts. A receipt column is JSON with the original path, SHA-256 and parsed body.

If an answer or change arrived during a pause, fence affected claims while still paused. Have the strategist prepare revised or blocked task contracts. Use `resume B --manifest updated.json` with the original job arguments if applicable. It publishes the revision and fences affected claims before restoring grants in one transaction. A rejected amendment leaves the build paused.

The SQLite transaction orders competing mutations. A paused or closed build, expired lease, revoked claim, altered contract or stale acceptance base cannot authorize new publication. Host calls can outlast a lease. The startup gate and isolated candidates protect the interval between a host request and its readback. Keep intent and human-readable register edits versioned or append-only. Reconcile uncertain calls before retrying.

## Plan manifest

Create a unique staging directory for the revision. Reference UTF-8 files relative to the manifest. The transaction stores their contents, including the full appended log, together with the task map. `previous` is null initially. `tip` is the exact ledger tip used to prepare the plan. The manifest is the executable part of the runbook.

```json
{
  "revision":"r1", "previous":null, "tip":"<full SHA>",
  "strategy":"strategy.md", "runbook":"runbook.md", "changes":"changes.md",
  "tasks":{
    "T1":{
      "contract":"R1. Export a UTF-8 CSV with a header even when empty. Own src/export and its tests. Preserve the v1 column order.",
      "feature_dir":"src/export",
      "guides":{"src/export/AGENTS.md":"<git blob ID>"},
      "requires":[], "blocked":false,
      "worker":{"W1":"dotnet run --project tests/ContractTests -- --m4-contracts"},
      "integration":{"I1":"bash eng/verify-all.sh"}
    }
  }
}
```

Include the actual scope, effective rules, examples and expected results in the contract or additional task fields. Include versions or hashes for shared interfaces and instructions that affect a slice. For a manual check, use the exact named reproduction procedure as the command and attach observations. Any changed field or removal permanently fences an affected active attempt, even if a later amendment reverts it. Semantic changes made only in prose cannot be detected. Review the manifest diff against the documents. Use `blocked` for decisions and unmet capabilities. Dependencies must be acyclic and refer to IDs in the map. Retain completed tasks unchanged.

For new feature tasks, `feature_dir` and `guides` are additional contract fields. Include the applicable parent rules and role or skill versions when they affect the task. If the guide is a planned deliverable, record its path and agreed instructions in the contract until it exists. Existing manifests remain valid. The launcher [checks the files in the assigned checkout](../features.md#dispatch-and-resume). The coordinator compares declared fields between revisions.

## Start and recover an attempt

```text
python H --lease L claim B T1 r1 group HOST
python H --lease L pending T SETUP_ID
python H --lease L bind T HOST SESSION MODEL EFFORT
python H check T HOST SESSION
python H --lease L fence T "scope changed"
```

Use `--thread SESSION` on claim to reserve a returning worker. `--timeout SECONDS` controls the unbound startup window, default 3600, maximum 86400. `pending` is optional. `bind` verifies the saved identity and capacity, then records a live grant. Workers receive read-only `check` results from the coordinator. Never give workers the lease or ledger write access. `fence` is for revocation, never routine activation. Fenced attempts still consume capacity until settled. Late binds and handbacks fail.

For [launch recovery](supervision.md#launch-recovery), store a durable JSON record with `build`, `task`, `token`, assigned `revision`, `reason`, `reconciliation` and checkpoint or cleanup details. Include `"stopped":true` for confirmed failure/stop, or `"isolated_start_gate":true` for a timed-out **unbound** handshake with no ability to work before binding. Only attest what the host and startup protocol establish.

```text
python H --lease L finish T released recovery.json
python H --lease L finish T abandoned expired-start.json
```

## Acceptance and Git publication

This is the sole route for accepting a new handback. A worker goal marked complete or a receipt written by a worker is only a handback; neither a worker commit nor a push can advance the ledger. Keep workers out of the protected repository, coordinator lease, ledger and delivery credentials. The coordinator owns every commit, acceptance, sync and push.

1. Reconcile the live claim and handback. Verify build, task, token, host/session, activation, assigned revision, base SHA and effective write boundary. Inspect the actual isolated lane, including tracked, untracked, renamed and deleted paths; compare its complete diff with the stated inventory and task scope. Verify the worker's exact commands, results and evidence files/hashes. Preserve the original lane and receipt. A dirty worker checkout is expected; account for every change rather than requiring it to be clean.
2. Prepare a clean detached coordinator checkout at the current accepted ledger tip (`previous`). If the assigned base is stale, apply the complete handback to the current tip, resolve conflicts only within the contract, and rerun all affected checks. Do not omit new files or import worker-owned refs. Reacquire the lease and verify the revision, tip and protected branch before accepting; if they changed during preparation, rebuild and retest against the new tip.
3. After the scope review, create a content commit from the imported worker changes using coordinator identity. Run every contract `worker` check on this clean committed tree and save its actual output. The accepted receipt retains the existing `worker_commit` key for compatibility; it names this coordinator-created content commit, not a commit authored by the worker. Keep the worker's original handback logs and status/diff inventory as supporting evidence in the receipt directory.
4. From a clean detached checkout at `previous`, merge the content commit with `git merge --no-ff` to create the final candidate. Run every contract `integration` check against that exact merged tree and save its actual output. Review the merged diff, acceptance register and tree cleanliness. The receipt's `candidate` is this coordinator-created merge commit; `previous` remains the current accepted ledger tip. Keep the register on the candidate and link rows to the tested source commit and stable receipt key to avoid self-referential hashes.
5. Write the acceptance receipt only after verifying identity, objective activation, scope, complete dirty-lane inventory, worker evidence, coordinator-run `worker` checks, the `--no-ff` merge and merged-tree `integration` checks. Store evidence as regular nonempty files under the receipt directory, with relative paths and lowercase SHA-256 digests over actual bytes. Set `clean:true` for the clean coordinator candidate and tested revisions; it does not claim that the worker's handback lane was clean. Keep the existing required receipt fields and exact criterion IDs/commands so existing ledger validation remains compatible. The helper validates the claims below without executing commands supplied by a worker.

```json
{
  "build":"B", "task":"T1", "token":"<T>", "revision":"r1",
  "host":"<HOST>", "thread":"<SESSION>", "model":"<MODEL>", "effort":"<EFFORT>",
  "activated":true, "clean":true, "base":"<assigned base SHA>",
  "worker_commit":"<coordinator content commit SHA>", "previous":"<current tip SHA>", "candidate":"<tested no-ff merge SHA>",
  "worker":{"W1":{"command":"dotnet run --project tests/ContractTests -- --m4-contracts","exit":0,"file":"unit.log","sha256":"<digest>"}},
  "integration":{"I1":{"command":"bash eng/verify-all.sh","exit":0,"file":"suite.log","sha256":"<digest>"}}
}
```

```text
python H --lease L finish T done accepted.json
python H --lease L sync B
python H status B --history
```

1. `finish done` is the acceptance point. It checks the live binding, assigned revision, current branch tip, base/content/candidate ancestry, criterion IDs, commands, exit codes and evidence hashes. It pins the verified merge commit under `refs/software-build/objects/` and **atomically accepts the new ledger tip and settles the claim**. A pin or worker goal alone confers no acceptance. Repeating an identical settlement reports the historical result without republishing.
2. `sync` moves the dedicated local branch from the recorded former tip to the accepted tip with Git compare-and-swap, then verifies it. No new claim, acceptance or closure can pass while synchronization is outstanding. If interrupted, read the two tips, reacquire the lease and rerun `sync`. It adopts an already updated branch. If paused, defer any remaining update until authorized resume. An unexpected branch value requires investigation. Preserve external changes and recover the dedicated ref under project authority. Never force a reset.
3. Only after `finish done` succeeds and `sync` verifies the accepted SHA, push that exact SHA to the setup's agreed remote/ref using a normal fast-forward push. Never force-push.

```text
git push --porcelain <remote> <accepted-SHA>:<delivery-ref>
git ls-remote --refs <remote> <delivery-ref>
```

If the response is lost, inspect the remote ref before retrying. If it still names the former delivered tip, retry the same accepted SHA; if it names the accepted SHA or a descendant verified to contain it, record the observed delivery; if it diverged, preserve both sides and block delivery for coordinator reconciliation. Do not undo ledger acceptance or discard the local candidate on push failure. Keep later acceptance/push operations in order until the pending accepted SHA is delivered. Record remote, ref, accepted SHA, command result and remote readback in the run receipt before closeout. The helper does not perform or validate remote pushes; the launcher verifies the push and readback.
4. A stale candidate needs rebuilding and fresh check evidence. An inaccessible or altered log needs recovery or reverification. Preserve the original worker lane, handback receipt, coordinator content commit, merge candidate and outputs so a failed gate, lease loss or delivery interruption remains recoverable. Recheck the chain at sign-off.

## Final receipt

Follow [shutdown](supervision.md#completion-and-pause). `--lease L close B final.json` requires a synchronized branch, no active attempts, all published tasks done and an accepted deliverable. Include `build`, `tip`, `revision`, `mode`, `accepted:true` and `jobs` plus the human-readable accounting described there. Direct mode uses `"jobs":{}`. Scheduled mode supplies `strategist` and `launcher` objects with the original `id` values.

Set `register` to the repo-relative path of the tracked acceptance register at the accepted tip. Set `qualification` to a check object with `command`, `exit`, `file` and `sha256`, as in the integration example. Its evidence records the agreed final deliverable check on that tip. Both shutdown steps check the register exists in Git and rehash the qualification output.

Include a `delivery` receipt object with the agreed remote/ref, accepted SHA, observed remote SHA and readback evidence path/hash. This is an additive human-verified field; preserve the required closeout fields. The helper validates the local accepted tip and qualification but does not validate this remote-delivery observation.

Update only `jobs` in the same file atomically after each verified pause. Each owned job needs `"status":"paused"` and an `observed` timestamp before `--lease L complete B final.json`. Preserve the previous receipt until the update succeeds. Old or unrelated job IDs cannot close the build. Inspect the closing snapshot and actual jobs after a crash.

## Existing builds

1. Read the old ledger with `python H --db ABSOLUTE_OLD_DB status --history`. Versions 0–2 are read-only. Preserve their original files, exports, secrets-free receipts, plan versions, branch state and job IDs. A legacy `done` row alone proves nothing.
2. Quiesce the affected legacy dispatchers. Checkpoint or finish old workers, confirm they cannot publish, and resolve pending setup IDs and goals. Hold capacity for any unresolved old starts by reducing the shared allowance conservatively. Do not enable a second dispatcher over the same work.
3. Recheck old acceptance from commits and evidence. Link the reconciled legacy history in the baseline and decision register. Carry verified work forward as baseline requirements. Map unfinished tasks, predecessors and dependency IDs into the new plan. Reissue unfinished work with fresh tokens. Never reinterpret a legacy token as a new grant.
4. Reuse the build identity, original jobs and phase. Apply current role policy within the user's authority, replace obsolete prompts, verify readbacks and preserve any pause. Point the handoff at the new coordinator once reconciliation is complete. Only then enable dispatch. An older closing build finishes its existing shutdown receipt without new dispatch.

## Trust boundary

This local tool relies on the host for authentication. The launcher must verify host identities, actual execution, stop confirmations, objective readbacks, test meaning, release checks and scheduler observations. Hashes detect changed files. They cannot prove a command ran. Keep workers out of the protected repository, ledger, final evidence and scheduler credentials. A writable linked worktree shares Git refs and alone provides no isolation. Use separate clones, sandbox permissions or an equivalent host-enforced boundary. Never run untrusted tests with coordinator credentials.

An equivalent host service may replace the helper if it provides the same durable locks, fencing, receipts, bounds and atomic account accounting. Multiple disconnected ledgers have no shared cap. If the authority or protections are unavailable, keep planning and independent read-only work moving. Hold conflicting execution until the coordinator or equivalent service is restored.
