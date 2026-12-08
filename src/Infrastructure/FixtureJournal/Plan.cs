using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    public FixtureRun? Snapshot()
    {
        lock (gate) return state.Run;
    }

    public PlannedTask[]? SavedPlan()
    {
        lock (gate) return state.Plan;
    }

    public int CurrentPlanRevision()
    {
        lock (gate) return AcceptedPlanRevision(state);
    }

    public long CurrentPlanPolicyRevision()
    {
        lock (gate) return AcceptedPolicyRevision(state);
    }

    public PlanRevisionSnapshot[] PlanHistory()
    {
        lock (gate) return (state.PlanHistory ?? []).ToArray();
    }

    public bool PlanRevisionNeeded()
    {
        lock (gate) return PlanRevisionNeeded(state);
    }

    public bool PlanRevisionRequestedAtBoundary()
    {
        lock (gate) return PlanRevisionNeeded(state);
    }

    public bool CanAcceptPlanRevisionAtBoundary()
    {
        lock (gate)
        {
            if (!PlanRevisionNeeded(state) || state.Plan == null) return false;
            var completed = CompletedPlanTasks(state);
            var unfinished = state.Plan.Where(task => !completed.Contains(task.Id)).Select(task => task.Id).ToHashSet(StringComparer.Ordinal);
            return !(state.TaskPublications ?? []).Any(entry => !entry.Published) &&
                !(state.WorkerCandidates ?? []).Any(candidate => unfinished.Contains(candidate.Task)) &&
                !(state.Actions ?? []).Any(action => action.RunId == state.Run?.Id &&
                    (action.BindingTarget ?? action.Target).StartsWith("task:", StringComparison.Ordinal) &&
                    unfinished.Contains((action.BindingTarget ?? action.Target)[5..]) &&
                    (UnresolvedToolAction(action)));
        }
    }

    public string[] TasksToResumeBeforePlanRevision()
    {
        lock (gate)
        {
            if (!PlanRevisionNeeded(state) || state.Plan == null) return [];
            var completed = CompletedPlanTasks(state);
            var recoverable = (state.WorkerCandidates ?? []).Where(candidate => !completed.Contains(candidate.Task))
                .Select(candidate => candidate.Task)
                .Concat((state.Actions ?? []).Where(action => action.RunId == state.Run?.Id &&
                        (action.BindingTarget ?? action.Target).StartsWith("task:", StringComparison.Ordinal) &&
                        (UnresolvedToolAction(action)))
                    .Select(action => (action.BindingTarget ?? action.Target)[5..]));
            return recoverable.Distinct(StringComparer.Ordinal).ToArray();
        }
    }

    private static bool PlanRevisionNeeded(State snapshot)
    {
        if (snapshot.Plan is not { Length: > 0 } || snapshot.Run is not { Steps: < 20 } run) return false;
        var completed = CompletedPlanTasks(snapshot);
        if (snapshot.Plan.All(task => completed.Contains(task.Id))) return false;
        return AcceptedPolicyRevision(snapshot) != (run.Policy?.Revision ?? 0) ||
            PendingFor(run.Events, "planner").Length > 0;
    }

    private static int AcceptedPlanRevision(State snapshot) => snapshot.Plan == null ? 0 :
        snapshot.PlanRevision > 0 ? snapshot.PlanRevision : Math.Max(1, snapshot.PlanHistory?.Length ?? 0);

    private static long AcceptedPolicyRevision(State snapshot)
    {
        if (snapshot.PlanPolicyRevision is { } revision) return revision;
        var accepted = snapshot.Run?.Events.LastOrDefault(item => item.Kind == "Plan accepted");
        const string marker = "policy revision ";
        if (accepted != null)
        {
            var index = accepted.Text.LastIndexOf(marker, StringComparison.Ordinal);
            if (index >= 0 && long.TryParse(accepted.Text[(index + marker.Length)..], out revision)) return revision;
        }
        return 0;
    }

    public void SavePlan(PlannedTask[] plan)
    {
        lock (gate)
        {
            if (state.Run == null) throw new InvalidOperationException("No active run.");
            SaveWithStaffing(state with { Plan = plan });
        }
    }

    public bool TryAcceptPlan(FixtureRun basis, PlannedTask[] plan, RunEvent[] messages, string requestId)
    {
        lock (gate)
        {
            var run = state.Run;
            if (run == null || run.Id != basis.Id || run.Steps == 20 || state.Plan != null ||
                run.Goal != basis.Goal || run.Policy?.Revision != basis.Policy?.Revision ||
                run.Staffing?.Version != basis.Staffing?.Version ||
                !PendingFor(run.Events, "planner").SequenceEqual(messages))
                return false;
            run = AppendDeliveries(run, messages, requestId);
            var planDecision = NewDecision(state, run.Id, "skill-plan",
                $"Accepted plan r1 ({plan.Length} tasks)",
                $"plan r1 accepted with {plan.Length} tasks under policy r{run.Policy?.Revision ?? 0}",
                "user instructions > planning skill > built-in decomposition",
                recordedDeadline: run.Staffing?.Deadline,
                policyRevision: run.Policy?.Revision ?? 0,
                skillName: run.Policy?.Skill?.Name,
                skillSha256: run.Policy?.Skill?.Sha256,
                planRevision: 1,
                policyInstructions: run.Policy?.Instructions);
            SaveWithStaffing(state with
            {
                Plan = plan,
                PlanRevision = 1,
                PlanPolicyRevision = run.Policy?.Revision ?? 0,
                PlanHistory = [new(1, run.Policy?.Revision ?? 0, requestId, plan, [], [], DateTimeOffset.UtcNow)],
                Decisions = [.. state.Decisions ?? [], planDecision],
                Run = Append(run, "Plan accepted", $"{plan.Length} tasks · policy revision {run.Policy?.Revision ?? 0}",
                    requestId: requestId)
            });
            return true;
        }
    }

    public bool TryAcceptPlanRevision(FixtureRun basis, PlannedTask[] previousPlan, int previousRevision,
        PlannedTask[] revisedTasks, RunEvent[] messages, string requestId)
    {
        lock (gate)
        {
            var run = state.Run;
            if (run == null || run.Id != basis.Id || run.Steps == 20 || state.Plan == null ||
                AcceptedPlanRevision(state) != previousRevision ||
                !JsonSerializer.Serialize(state.Plan).Equals(JsonSerializer.Serialize(previousPlan), StringComparison.Ordinal) ||
                run.Goal != basis.Goal || run.Policy?.Revision != basis.Policy?.Revision ||
                run.Staffing?.Version != basis.Staffing?.Version || !PlanRevisionNeeded(state) ||
                !CanAcceptPlanRevisionAtBoundary() || !PendingFor(run.Events, "planner").SequenceEqual(messages))
                return false;

            var completed = CompletedPlanTasks(state);
            if (completed.Any(id => !previousPlan.Any(task => task.Id == id)) || revisedTasks.Length == 0 ||
                revisedTasks.Any(task => previousPlan.Any(old => old.Id == task.Id) ||
                    task.Prerequisites.Any(id => previousPlan.Any(old => old.Id == id) && !completed.Contains(id))))
                return false;

            var merged = previousPlan.Where(task => completed.Contains(task.Id)).Concat(revisedTasks).ToArray();
            try { _ = new WorkQueue(merged); }
            catch (ArgumentException) { return false; }

            var revision = checked(previousRevision + 1);
            var policyRevision = run.Policy?.Revision ?? 0;
            var history = (state.PlanHistory ?? []).ToList();
            if (history.Count == 0)
                history.Add(new(previousRevision, AcceptedPolicyRevision(state), "legacy", previousPlan,
                    completed.Where(id => previousPlan.Any(task => task.Id == id)).ToArray(), [], DateTimeOffset.UtcNow));
            var preservedActions = (state.Actions ?? []).Where(action => action.RunId == run.Id &&
                    action.Target.StartsWith("task:", StringComparison.Ordinal))
                .Select(action => action.Id.ToString("D")).Distinct(StringComparer.Ordinal).ToArray();
            var snapshot = new PlanRevisionSnapshot(revision, policyRevision, requestId, merged,
                completed.Where(id => previousPlan.Any(task => task.Id == id)).Order(StringComparer.Ordinal).ToArray(),
                preservedActions, DateTimeOffset.UtcNow);
            history.Add(snapshot);

            var oldRemaining = previousPlan.Where(task => !completed.Contains(task.Id)).Select(task => task.Id).ToHashSet(StringComparer.Ordinal);
            var newIds = revisedTasks.Select(task => task.Id).ToHashSet(StringComparer.Ordinal);
            var added = newIds.Except(oldRemaining, StringComparer.Ordinal).Order(StringComparer.Ordinal);
            var removed = oldRemaining.Except(newIds, StringComparer.Ordinal).Order(StringComparer.Ordinal);
            var detail = $"revision {revision} · policy revision {policyRevision} · kept {snapshot.CompletedTasks.Length} completed · " +
                $"added [{string.Join(",", added)}] · replaced [{string.Join(",", removed)}]";
            run = AppendDeliveries(run, messages, requestId);
            SaveWithStaffing(state with
            {
                Plan = merged,
                PlanRevision = revision,
                PlanPolicyRevision = policyRevision,
                PlanHistory = history.ToArray(),
                Run = Append(run, "Plan revised", detail, requestId: requestId)
            });
            return true;
        }
    }

    public void StartCoding()
    {
        lock (gate)
        {
            if (state.Run != null) throw new InvalidOperationException("CSV fixture requires a new journal.");
            var run = new FixtureRun(Guid.NewGuid(), "Verify a CSV round trip", 0, [], Staffing: NewRunStaffing());
            Save(state with { Run = Append(run, "Goal", run.Goal) });
        }
    }

    public void RecordCodingEvent(string text, bool terminal = false, string? target = null,
        DateTimeOffset? recordedAt = null)
    {
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            if (terminal && run.Lifecycle == RunLifecycle.Cancelled) return;
            if (terminal) run = run with { Steps = 20, Lifecycle = text == "completed" ? RunLifecycle.Completed : RunLifecycle.Rejected };
            var next = state with { Run = Append(run, "Coding", text, target, recordedAt: recordedAt) };
            if (terminal || state.Plan == null) Save(next);
            else SaveWithStaffing(next);
        }
    }

    public RunEvent[] Pending(string target)
    {
        lock (gate) return PendingFor(state.Run?.Events ?? [], target);
    }

    private static RunEvent[] PendingFor(RunEvent[] events, string target)
    {
        var delivered = events.Where(e => e.Kind == "Direction delivered").Select(e => e.MessageId).ToHashSet();
        return events.Where(e => e.Kind == "Direction recorded" && e.Target == target &&
            !delivered.Contains(e.MessageId)).ToArray();
    }

    private static FixtureRun AppendDeliveries(FixtureRun run, RunEvent[] messages, string requestId)
    {
        foreach (var message in messages)
            run = Append(run, "Direction delivered", message.Text, message.Target, message.MessageId, requestId);
        return run;
    }

    public void MarkDelivered(RunEvent[] messages, string requestId)
    {
        if (messages.Length == 0) return;
        lock (gate)
        {
            var run = state.Run ?? throw new InvalidOperationException("No coding run.");
            Save(state with { Run = AppendDeliveries(run, messages, requestId) });
        }
    }

    private readonly List<(string Name, string Description)> announcedCommands = [];

}
