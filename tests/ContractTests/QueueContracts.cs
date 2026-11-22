using Harness.Core;

internal static class QueueContracts
{
    internal static void Run(Action<bool, string> check)
    {
        PlannedTask TaskAt(string id, params string[] depends) => new(id, $"Implement {id}", depends, $"Check {id}");

        foreach (var limit in Enumerable.Range(1, 20))
        {
            var queue = new WorkQueue(Enumerable.Range(0, 21).Select(i => TaskAt(i.ToString())), limit);
            var claims = Enumerable.Range(0, 21).AsParallel().Select(_ => queue.ClaimTask()).OfType<WorkLease>().ToArray();
            check(claims.Length == limit && claims.Select(lease => lease.AssignmentId).Distinct().Count() == limit,
                $"atomic admission at {limit}");
        }

        var resizable = new WorkQueue(Enumerable.Range(0, 21).Select(i => TaskAt($"resize-{i}")), 1);
        var held = new List<WorkLease> { resizable.ClaimTask()! };
        resizable.SetLimit(20);
        while (held.Count < 20 && resizable.ClaimTask() is { } next) held.Add(next);
        var raisedCorrectly = held.Count == 20 && resizable.Occupancy == (20, 20) && resizable.ClaimTask() == null;
        check(raisedCorrectly,
            "raising the active queue from one to twenty admits exactly twenty of twenty-one jobs");
        resizable.SetLimit(1);
        var drainHeld = raisedCorrectly && resizable.Occupancy == (20, 1) && resizable.ClaimTask() == null &&
            resizable.ClaimReview("resize-review") == null;
        if (held.Count == 20)
        {
            for (var i = 0; i < 19; i++)
            {
                drainHeld &= resizable.Release(held[i], true);
                if (i < 18) drainHeld &= resizable.Occupancy.Active > 1 && resizable.ClaimTask() == null;
            }
            drainHeld &= resizable.Occupancy == (1, 1) && resizable.ClaimTask() == null &&
                resizable.Release(held[19], true);
        }
        var admittedAfterDrain = resizable.ClaimTask();
        check(drainHeld && admittedAfterDrain?.AssignmentId == "resize-20" && resizable.Occupancy == (1, 1),
            "lowering the active queue from twenty to one drains without exceeding the new limit");

        var flow = new WorkQueue([TaskAt("format"), TaskAt("export", "format"),
            TaskAt("import", "format"), TaskAt("roundtrip", "export", "import")], 2);
        var format = flow.ClaimTask()!;
        check(format.AssignmentId == "format" && flow.ClaimTask() == null, "prerequisite gating");
        check(flow.Release(format, true), "accepted format");
        var export = flow.ClaimTask()!;
        var import = flow.ClaimTask()!;
        flow.SetLimit(1);
        check(flow.ClaimReview("candidate") == null && flow.Release(export, true) &&
            flow.ClaimTask() == null && flow.ClaimReview("candidate") == null, "lowered limit drains");
        check(flow.Release(import, false), "failed task is released");
        var replacement = flow.ClaimTask()!;
        check(replacement.AssignmentId == import.AssignmentId && !flow.Release(import, true) &&
            flow.ClaimTask() == null, "old lease cannot record integration");
        check(flow.Release(replacement, true), "accepted import");
        var review = flow.ClaimReview("candidate")!;
        check(flow.ClaimTask() == null && flow.Release(review, false) &&
            flow.ClaimTask()?.AssignmentId == "roundtrip", "review shares slot and dependent can advance");
        var single = new WorkQueue([TaskAt("candidate"), TaskAt("dependent", "candidate")], 1);
        var builder = single.ClaimTask()!;
        var transferred = single.TransferToReview(builder, "revision");
        check(transferred.Review && single.ClaimTask() == null && !single.Release(builder, true) &&
            single.Release(transferred, true) && single.ClaimTask()?.AssignmentId == "dependent",
            "review transfers an occupied slot and fences the worker at limit one");
        var ownedFiles = new WorkQueue([
            new PlannedTask("first", "Write first", [], "Check first", Files: ["one.cs"]),
            new PlannedTask("second", "Write second", [], "Check second", Files: ["two.cs"]),
            new PlannedTask("same-file", "Revise first", [], "Check revision", Files: ["ONE.cs"])
        ], 3);
        var firstFile = ownedFiles.ClaimTask()!;
        var independentFile = ownedFiles.ClaimTask()!;
        check(firstFile.AssignmentId == "first" && independentFile.AssignmentId == "second" &&
            ownedFiles.ClaimTask() == null && ownedFiles.Release(firstFile, true) &&
            ownedFiles.ClaimTask()?.AssignmentId == "same-file",
            "declared file ownership allows disjoint overlap and serializes shared files across case differences");
        var parked = new WorkQueue([
            new PlannedTask("parked", "Await approval", [], "Check approval", Files: ["owned.cs"]),
            new PlannedTask("same", "Edit same file", [], "Check same file", Files: ["OWNED.cs"]),
            new PlannedTask("other", "Edit another file", [], "Check other file", Files: ["other.cs"])
        ], 1);
        var parkedLease = parked.ClaimTask()!;
        var independentLease = parked.Suspend(parkedLease) ? parked.ClaimTask() : null;
        check(independentLease?.AssignmentId == "other" && parked.Occupancy.Active == 1 && parked.ClaimTask() == null,
            "approval wait releases the worker slot while retaining its file lock");
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
        {
            var resume = parked.ResumeAsync(parkedLease, timeout.Token);
            check(!resume.IsCompleted && !parked.Release(parkedLease, true) &&
                parked.Release(independentLease!, false) && resume.Wait(TimeSpan.FromSeconds(2)) &&
                parked.Occupancy.Active == 1 && parked.Release(parkedLease, true) &&
                parked.ClaimTask()?.AssignmentId == "same",
                "suspended task waits for a slot before continuing");
        }
        var denied = new WorkQueue([TaskAt("denied"), TaskAt("independent")], 1);
        var deniedLease = denied.ClaimTask()!;
        check(denied.Suspend(deniedLease) && denied.CancelSuspended(deniedLease) &&
            denied.Occupancy.Active == 0 && denied.ClaimTask()?.AssignmentId == "independent",
            "denied suspended task releases its slot without being dispatched again");
        var suspendedReview = new WorkQueue([TaskAt("reviewed"), TaskAt("other")], 1);
        var reviewWorker = suspendedReview.ClaimTask()!;
        var reviewLease = suspendedReview.TransferToReview(reviewWorker, "candidate");
        var suspended = suspendedReview.Suspend(reviewLease);
        var otherLease = suspended ? suspendedReview.ClaimTask() : null;
        check(otherLease?.AssignmentId == "other" &&
            !suspendedReview.Release(reviewWorker, true),
            "waiting review releases its slot while fencing the worker lease");
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
        {
            var resume = suspendedReview.ResumeAsync(reviewLease, timeout.Token);
            check(!resume.IsCompleted && suspendedReview.Release(otherLease!, false) && resume.Wait(TimeSpan.FromSeconds(2)) &&
                suspendedReview.Release(reviewLease, true),
                "suspended review reacquires its slot before accepting integration");
        }
        foreach (var invalid in new[] { 0, 21 })
            Throws<ArgumentOutOfRangeException>(() => flow.SetLimit(invalid));
        Throws<ArgumentException>(() => _ = new WorkQueue([TaskAt("one", "two"), TaskAt("two", "one")]));
        Throws<ArgumentException>(() => _ = new WorkQueue([TaskAt("one", "missing")]));
        _ = new WorkQueue([new PlannedTask("capable", "Use JSON", [], "Check", RequiredCapabilities: [ModelCapabilities.StructuredOutput])]);
        Throws<ArgumentException>(() => _ = new WorkQueue([new PlannedTask("invalid-cap", "Use JSON", [], "Check", RequiredCapabilities: ["Structured_Output"])]));
        Throws<ArgumentException>(() => _ = new WorkQueue([new PlannedTask("duplicate-cap", "Use JSON", [], "Check", RequiredCapabilities: ["tool_calls", "tool_calls"])]));
        check(true, "invalid limits and graphs rejected");
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

}
