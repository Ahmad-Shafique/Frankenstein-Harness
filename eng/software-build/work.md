# Work on an assigned feature

Verify your [executor binding](references/roles.md) and live claim. Open the assigned feature's `AGENTS.md` directly. Apply the root and more specific instructions for your paths, the [engineering practices](references/engineering.md), and the named runbook section. Follow links to additional skills only when the task needs them. Request missing context from the launcher and continue independent, authorized checks.

## Executor goals

The launcher first sends a handshake asking the session to identify itself and wait. After binding, it fills in the assignment below with actual values and direct paths, omits inapplicable lines and sends it through the host's native mechanism. Use literal `/goal` where supported.

```text
Complete <task> for <build> under <token> as the software-build executor.
Confirm the live grant for <host/session> through <coordinator>.
Follow <runbook>, assigned revision <revision>, section <task>, base <SHA>.
Deliver <observable outcome> within <write boundary> in <isolated checkout>.
Open <feature guide> and <worker guide>. Apply <engineering reference>.
Resume from <predecessor checkpoint if any>.
Run <exact checks and expected results>. Record each result at <receipt>.
Continue until all executor criteria pass or checkpoint on interruption.
Return a candidate only. Never publish to the integration target.
```

Adopt a matching active goal. If the command arrived as plain text and goals are supported, create it in the worker and read it back. Preserve unrelated unfinished goals and report conflicts. On hosts without persistent goals, save the objective and progress in the attempt record and acknowledge activation. The launcher drives continuation from the last checkpoint. Verify the objective's host, session, task, token, revision, text and active or already completed status through readback or an activation receipt. A send receipt alone is insufficient. Record a blocker if activation cannot be confirmed.

## Worker handback

Work through the steps in the assigned tactical revision and apply the engineering conventions. Exercise the normal entry point and material failure cases. After a failed check, diagnose it, make an in-scope correction and rerun it. On interruption, checkpoint the diff, tests and next action, then resume the same claim and goal when eligible. At a plan amendment, pause work on affected steps until the launcher confirms the effective revision. Honor user pauses, claim ownership and the host's goal-blocking rules.
Use the [checkpoint and transfer procedure](references/supervision.md#resuming-a-build-or-slice) so another worker can recover the attempt if the current chat or host becomes unavailable.

Mark the goal complete only after every executor-owned criterion passes and its evidence is saved. Return the task ID, claim token, plan revision, commit or recoverable checkout, and one result and evidence pointer per criterion. Record unresolved criteria and their blockers in a partial receipt. The strategist owns amendments. The launcher independently checks the receipt against the effective runbook, verifies integration and settles the claim.

Check the live grant again before long operations and handback. If refused or unreachable, save local progress and report the blocker. Only the launcher assembles the final acceptance receipt and performs publication.
