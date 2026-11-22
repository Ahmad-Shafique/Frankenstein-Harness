using Harness.Core;
using Harness.Infrastructure;

internal sealed record CodingTask(
    PlannedTask Plan, Func<string, Func<Func<Task>, Task>, Task> Work, Func<string, Task<bool>> Check,
    Func<string, string, Func<Func<Task>, Task>, Task<bool>>? Review = null,
    Func<string, CandidateRepairContext, Func<Func<Task>, Task>, Task>? Repair = null);
internal sealed record CandidateRepairContext(string FailedCandidate, string Reason);

internal sealed class CodingRun(string repository, string scratch, string integrationRef, int limit)
{
    public async Task<bool> ExecuteAsync(IReadOnlyList<CodingTask> plan, Action<string> report, string? resumedTask = null,
        string? resumedTree = null, Func<VerifiedIntegration, Task>? beforeFinalPublish = null,
        Func<VerifiedIntegration, Task>? afterFinalPublish = null, Func<Task>? checkpoint = null, FixtureJournal? journal = null,
        Func<bool>? retainInterruptedWorktree = null, Func<string, VerifiedIntegration, bool, Task>? intermediatePublication = null,
        IReadOnlyDictionary<string, string>? resumedCandidates = null,
        Func<FixtureJournal.WorkerCandidate, Task>? candidateReady = null,
        IReadOnlyDictionary<string, string>? resumedTrees = null,
        Func<string, VerifiedIntegration, Task>? beforeTaskPublication = null,
        Func<string, VerifiedIntegration, Task>? afterTaskPublication = null,
        Func<bool>? pauseDispatch = null,
        CancellationToken cancellationToken = default)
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
                var queueChange = queue.StateChanged;
                var dispatchPaused = pauseDispatch?.Invoke() == true;
                while (true)
                {
                    dispatchPaused = pauseDispatch?.Invoke() == true;
                    if (checkpoint != null) await checkpoint();
                    var resumableTasks = dispatchPaused
                        ? (journal?.TasksToResumeBeforePlanRevision() ?? []).ToHashSet(StringComparer.Ordinal)
                        : null;
                    var lease = dispatchPaused
                        ? queue.ClaimTask(task => resumableTasks!.Contains(task.Id))
                        : queue.ClaimTask();
                    if (lease == null) break;
                    if (resumedCandidates?.TryGetValue(lease.AssignmentId, out var commit) == true)
                    {
                        workers.Add(Task.FromResult(commit), lease);
                        continue;
                    }
                    var head = await Git(repository, "rev-parse", "--verify", integrationRef);
                    var savedTree = resumedTrees?.GetValueOrDefault(lease.AssignmentId);
                    var resumed = savedTree != null || lease.AssignmentId == resumedTask;
                    var tree = savedTree ?? (resumed ? resumedTree! : Path.Combine(scratch, Guid.NewGuid().ToString("N")));
                    workers.Add(WorkAsync(tasks[lease.AssignmentId], tree, head, resumed, lease), lease);
                }

                if (workers.Count == 0)
                {
                    if (dispatchPaused) return false;
                    throw new InvalidOperationException("No eligible tasks remain.");
                }
                var completion = Task.WhenAny(workers.Keys);
                var signal = limitChange == null
                    ? await Task.WhenAny(completion, queueChange)
                    : await Task.WhenAny(completion, queueChange, limitChange);
                if (signal != completion && !completion.IsCompleted)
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
                    var verification = await VerifyCandidateAsync(candidate);
                    if (task.Repair != null && verification.Result.Integrated == null &&
                        (verification.Result.Rejection == CandidateRejectionReason.MergeFailed || verification.AcceptanceRejected))
                    {
                        var reason = verification.Result.Rejection == CandidateRejectionReason.MergeFailed
                            ? "merge conflict" : "task acceptance check failed";
                        report($"repairing {completed.AssignmentId} after {reason}");
                        var head = await Git(repository, "rev-parse", "--verify", integrationRef);
                        candidate = await WorkAsync(task, Path.Combine(scratch, Guid.NewGuid().ToString("N")), head,
                            resumed: false, lease: completed, repairContext: new CandidateRepairContext(candidate, reason));
                        verification = await VerifyCandidateAsync(candidate);
                    }
                    integrated = verification.Result.Integrated;

                    async Task<(CandidateVerification Result, bool AcceptanceRejected)> VerifyCandidateAsync(string revision)
                    {
                        var acceptanceRejected = false;
                        var result = await integration.VerifyDetailedAsync(integrationRef, revision, async tree =>
                        {
                            if (checkpoint != null) await checkpoint();
                            if (!await task.Check(tree))
                            {
                                acceptanceRejected = true;
                                return false;
                            }
                            if (task.Review == null) return true;
                            var candidateRevision = await Git(tree, "rev-parse", "HEAD");
                            held = queue.TransferToReview(completed, candidateRevision);
                            return await task.Review(tree, candidateRevision,
                                wait => WaitLeaseWithoutSlotAsync(held, wait));
                        }, async verified =>
                        {
                            if (checkpoint != null) await checkpoint();
                            if (beforeTaskPublication != null)
                                await beforeTaskPublication(completed.AssignmentId, verified);
                            else if (remaining == 1 && beforeFinalPublish != null) await beforeFinalPublish(verified);
                            else if (remaining > 1 && intermediatePublication != null)
                                await intermediatePublication(completed.AssignmentId, verified, false);
                        }, afterTaskPublication != null ?
                            verified => afterTaskPublication(completed.AssignmentId, verified) :
                            remaining == 1 ? afterFinalPublish : intermediatePublication == null ? null :
                                verified => intermediatePublication(completed.AssignmentId, verified, true));
                        return (result, acceptanceRejected);
                    }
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

        async Task<string> WorkAsync(CodingTask task, string tree, string head, bool resumed, WorkLease lease,
            CandidateRepairContext? repairContext = null)
        {
            if (!resumed) await Git(repository, "worktree", "add", "--detach", "--", tree, head);
            var committed = false;
            try
            {
                if (!resumed) report($"started {task.Plan.Id} {head} {tree}");
                if (checkpoint != null) await checkpoint();
                Task WaitWithoutSlotAsync(Func<Task> wait) => WaitLeaseWithoutSlotAsync(lease, wait);
                if (repairContext != null && task.Repair != null)
                    await task.Repair(tree, repairContext, WaitWithoutSlotAsync);
                else
                    await task.Work(tree, WaitWithoutSlotAsync);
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

        async Task WaitLeaseWithoutSlotAsync(WorkLease lease, Func<Task> wait)
        {
            if (!queue.Suspend(lease)) throw new InvalidOperationException("The work lease could not be suspended.");
            try
            {
                await wait();
                await queue.ResumeAsync(lease, cancellationToken);
            }
            catch
            {
                queue.CancelSuspended(lease);
                throw;
            }
        }
    }

    public static async Task<string> Git(string directory, params string[] args) =>
        (await GitIntegration.RunAsync(directory, args)).RequireSuccess();
}
