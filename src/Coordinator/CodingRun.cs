using Harness.Core;
using Harness.Infrastructure;

internal sealed record CodingTask(
    PlannedTask Plan, Func<string, Task> Work, Func<string, Task<bool>> Check, Func<string, string, Task<bool>>? Review = null);

internal sealed class CodingRun(string repository, string scratch, string integrationRef, int limit)
{
    public async Task<bool> ExecuteAsync(IReadOnlyList<CodingTask> plan, Action<string> report, string? resumedTask = null,
        string? resumedTree = null, Func<VerifiedIntegration, Task>? beforeFinalPublish = null,
        Func<VerifiedIntegration, Task>? afterFinalPublish = null, Func<Task>? checkpoint = null, FixtureJournal? journal = null,
        Func<bool>? retainInterruptedWorktree = null, Func<string, VerifiedIntegration, bool, Task>? intermediatePublication = null,
        IReadOnlyDictionary<string, string>? resumedCandidates = null,
        Func<FixtureJournal.WorkerCandidate, Task>? candidateReady = null)
    {
        var queue = new WorkQueue(plan.Select(task => task.Plan), limit);
        var tasks = plan.ToDictionary(task => task.Plan.Id);
        var workers = new Dictionary<Task<string>, WorkLease>();
        var integration = new GitIntegration(repository, scratch);
        var remaining = tasks.Count;
        journal?.AttachQueue(queue);
        try
        {
            while (remaining > 0)
            {
                var limitChange = journal?.WorkerLimitChanged();
                while (true)
                {
                    if (checkpoint != null) await checkpoint();
                    if (queue.ClaimTask() is not { } lease) break;
                    if (resumedCandidates?.TryGetValue(lease.AssignmentId, out var commit) == true)
                    {
                        workers.Add(Task.FromResult(commit), lease);
                        continue;
                    }
                    var head = await Git(repository, "rev-parse", "--verify", integrationRef);
                    var resumed = lease.AssignmentId == resumedTask;
                    var tree = resumed ? resumedTree! : Path.Combine(scratch, Guid.NewGuid().ToString("N"));
                    workers.Add(WorkAsync(tasks[lease.AssignmentId], tree, head, resumed), lease);
                }

                if (workers.Count == 0) throw new InvalidOperationException("No eligible tasks remain.");
                var completion = Task.WhenAny(workers.Keys);
                if (limitChange != null && await Task.WhenAny(completion, limitChange) == limitChange && !completion.IsCompleted)
                    continue;
                var finished = await completion;
                var completed = workers[finished];
                workers.Remove(finished);
                var candidate = await finished;
                var task = tasks[completed.AssignmentId];
                var held = completed;
                string? integrated = null;
                try
                {
                    integrated = await integration.VerifyAsync(integrationRef, candidate, async tree =>
                    {
                        if (checkpoint != null) await checkpoint();
                        if (!await task.Check(tree)) return false;
                        if (task.Review == null) return true;
                        var revision = await Git(tree, "rev-parse", "HEAD");
                        held = queue.TransferToReview(completed, revision);
                        return await task.Review(tree, revision);
                    }, async verified =>
                    {
                        if (checkpoint != null) await checkpoint();
                        if (remaining == 1 && beforeFinalPublish != null) await beforeFinalPublish(verified);
                        if (remaining > 1 && intermediatePublication != null)
                            await intermediatePublication(completed.AssignmentId, verified, false);
                    }, remaining == 1 ? afterFinalPublish : intermediatePublication == null ? null :
                        verified => intermediatePublication(completed.AssignmentId, verified, true));
                }
                finally
                {
                    queue.Release(held, integrated != null);
                }
                if (integrated == null)
                {
                    report($"rejected {completed.AssignmentId} {candidate}");
                    return false;
                }

                remaining--;
                report($"integrated {completed.AssignmentId} {integrated}");
            }
            return true;
        }
        finally
        {
            try { await Task.WhenAll(workers.Keys); }
            finally { journal?.AttachQueue(null); }
        }

        async Task<string> WorkAsync(CodingTask task, string tree, string head, bool resumed)
        {
            if (!resumed) await Git(repository, "worktree", "add", "--detach", "--", tree, head);
            var committed = false;
            try
            {
                if (!resumed) report($"started {task.Plan.Id} {head} {tree}");
                if (checkpoint != null) await checkpoint();
                await task.Work(tree);
                if (checkpoint != null) await checkpoint();
                await Git(tree, "add", "--all");
                await Git(tree, "-c", "user.name=Harness", "-c", "user.email=harness@example.invalid",
                    "commit", "--allow-empty", "-m", task.Plan.Outcome);
                var revision = await Git(tree, "rev-parse", "HEAD");
                if (candidateReady != null)
                {
                    var basis = await Git(tree, "rev-parse", "HEAD^");
                    await candidateReady(new(task.Plan.Id, basis, revision, tree));
                }
                committed = true;
                return revision;
            }
            finally
            {
                if (committed || (retainInterruptedWorktree == null ? !resumed : !retainInterruptedWorktree())) await Git(repository, "worktree", "remove", "--force", "--", tree);
            }
        }
    }

    public static async Task<string> Git(string directory, params string[] args) =>
        (await GitIntegration.RunAsync(directory, args)).RequireSuccess();
}
