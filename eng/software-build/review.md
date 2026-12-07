# Review a build

Verify that the actual strategist session reads back as `gpt-6.2-sol` / native effort `high`, as described in [role selection](references/roles.md), and verify the current build state. If the session does not match, stop review and plan changes until the binding is corrected and read back. Start with the changed tasks, their local guides and the acceptance evidence. Use the [engineering practices](references/engineering.md) and [publication procedure](references/supervision.md#strategy-and-tactical-planning).

## Each strategy review

- Compare the current integrated build with requirements, pending decisions, worker and launcher receipts, commits and checks. Apply all four sets of engineering practices. Turn defects into executable corrective slices.
- Update steps, dependencies, coverage, approach, architecture or milestones only when evidence warrants it. Align both plans and log the prediction, how to verify or reverse it and the affected task IDs. Compare the next result with that prediction. When the plans still fit, leave their revisions intact and write a review receipt.
- Draft outside the lease. Reacquire it, check the current tip, decisions and prior revision, and update the machine-readable contracts of **every affected task**, including downstream consumers. `plan` fences changed or removed active tasks in the publication transaction. An unchanged contract may finish at its assigned revision. Use a new task ID for corrections to completed work.
- For an affected worker, have the launcher checkpoint, confirm stop and reconcile the old claim. Acknowledge revised criteria and issue a fresh claim and objective before continuation. Hold only decision-dependent work. The strategist owns amendments and never dispatches or edits product code.
- Check that each feature has a single home and the local guide still matches its entry point, contracts and tests. Turn repeat failures into a type constraint, executable check or focused verification skill beside the feature. Verify the safeguard against the original failure.
