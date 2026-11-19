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
        foreach (var invalid in new[] { 0, 21 })
            Throws<ArgumentOutOfRangeException>(() => flow.SetLimit(invalid));
        Throws<ArgumentException>(() => _ = new WorkQueue([TaskAt("one", "two"), TaskAt("two", "one")]));
        Throws<ArgumentException>(() => _ = new WorkQueue([TaskAt("one", "missing")]));
        check(true, "invalid limits and graphs rejected");
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
