using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    public WorkflowDefinition SaveWorkflow(string name, PlannedTask[] tasks, TokenBudget budget,
        ModelRoute? planner = null, ModelRoute? worker = null, ModelRoute? reviewer = null)
    {
        lock (gate)
        {
            if (budget.Limit <= 0 || budget.ReservePerAttempt <= 0 || budget.ReservePerAttempt > budget.Limit)
                throw new ArgumentOutOfRangeException(nameof(budget));
            var ids = tasks.Select(task => task.Id).ToHashSet(StringComparer.Ordinal);
            if (tasks.Length == 0 || ids.Count != tasks.Length ||
                tasks.Any(task => task.Prerequisites.Any(prerequisite => !ids.Contains(prerequisite))))
                throw new InvalidOperationException("A workflow needs unique task IDs with resolvable prerequisites.");
            var content = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { name, tasks, planner, worker, reviewer, budget }))));
            var existing = (state.Workflows ?? []).Where(definition => definition.Name == name).ToArray();
            var prior = existing.Length > 0 ? existing.MaxBy(definition => definition.Version) : null;
            if (prior?.ContentHash == content) return prior;
            var definition = new WorkflowDefinition(name, (prior?.Version ?? 0) + 1, tasks, budget, content,
                planner, worker, reviewer);
            Save(state with
            {
                Workflows = [.. (state.Workflows ?? []), definition],
                Run = state.Run == null ? null : Append(state.Run, "Workflow saved", $"{name} v{definition.Version}")
            });
            return definition;
        }
    }

    /// <summary>
    /// Starts a fresh run from the newest version of a saved workflow: its own plan, its own budget, and
    /// scoped role bindings, replacing any finished run in this journal.
    /// </summary>
    public FixtureRun StartWorkflow(string name)
    {
        lock (gate)
        {
            var definition = (state.Workflows ?? []).Where(item => item.Name == name)
                .MaxBy(item => item.Version)
                ?? throw new InvalidOperationException($"No saved workflow named {name}.");
            if (state.Run is { Lifecycle: RunLifecycle.Running or RunLifecycle.Paused } && state.Run.Steps < 20)
                throw new InvalidOperationException("Finish or cancel the active run before starting a workflow.");
            var run = new FixtureRun(Guid.NewGuid(), $"{definition.Name} v{definition.Version}", 0, [],
                Project: state.Project, Staffing: NewRunStaffing());
            var bindings = new Dictionary<string, ModelBinding>(StringComparer.Ordinal);
            if (definition.Planner != null) bindings["planner"] = new(definition.Planner, null, 0);
            if (definition.Worker != null) bindings["worker"] = new(definition.Worker, null, 0);
            if (definition.Reviewer != null) bindings["reviewer"] = new(definition.Reviewer, null, 0);
            Save(state with
            {
                Run = Append(run, "Goal", run.Goal),
                ArchivedSessions = ArchiveCurrent(state),
                Plan = definition.Tasks,
                PlanRevision = 0,
                PlanPolicyRevision = null,
                PlanHistory = null,
                TokenBudget = definition.Budget,
                Bindings = bindings.Count > 0 ? bindings : state.Bindings,
                Attempts = null,
                Actions = null,
                TaskPublications = null,
                WorkerCandidates = null,
                FinalIntegration = null,
                FinalPublished = false
            });
            workQueue?.NotifyChanged();
            return run;
        }
    }

    /// <summary>Schedules one future occurrence of a saved workflow with an explicit missed-run policy
    /// ("hold" keeps a blocked occurrence visible for retry; "skip" records it as missed).</summary>
    public WorkflowSchedule ScheduleWorkflow(string name, DateTimeOffset dueAt, string missedRunPolicy)
    {
        lock (gate)
        {
            if (missedRunPolicy is not ("hold" or "skip"))
                throw new InvalidOperationException("Choose a missed-run policy: hold or skip.");
            if ((state.Workflows ?? []).All(item => item.Name != name))
                throw new InvalidOperationException($"No saved workflow named {name}.");
            var schedule = new WorkflowSchedule(Guid.NewGuid(), name, dueAt, missedRunPolicy, "scheduled");
            Save(state with { Schedules = [.. (state.Schedules ?? []), schedule] });
            return schedule;
        }
    }

    /// <summary>Cancels a scheduled occurrence before it fires; fired, blocked and missed records are history.</summary>
    public void CancelSchedule(Guid id)
    {
        lock (gate)
        {
            var schedules = (state.Schedules ?? []).ToArray();
            var index = Array.FindIndex(schedules, item => item.Id == id);
            if (index < 0) throw new InvalidOperationException("No matching schedule.");
            if (schedules[index].Status != "scheduled")
                throw new InvalidOperationException("Only a scheduled occurrence can be cancelled.");
            schedules[index] = schedules[index] with { Status = "cancelled" };
            Save(state with { Schedules = schedules });
        }
    }

    /// <summary>
    /// Fires every due scheduled occurrence exactly once: one occurrence starts one fresh run with the
    /// definition's own budget and authority. A workflow whose worker provider has no saved credential is
    /// held visible as blocked (or marked missed under a skip policy) instead of silently starting.
    /// Restart replays the durable schedule records, so firing again after a restart duplicates nothing.
    /// </summary>
    public void FireDueSchedules(DateTimeOffset now)
    {
        lock (gate)
        {
            var schedules = (state.Schedules ?? []).ToArray();
            var changed = false;
            for (var index = 0; index < schedules.Length; index++)
            {
                var schedule = schedules[index];
                if (schedule.Status != "scheduled" || schedule.DueAt > now) continue;
                var definition = (state.Workflows ?? []).Where(item => item.Name == schedule.WorkflowName)
                    .MaxBy(item => item.Version);
                var connectionId = definition?.Worker?.ConnectionId;
                // Fixture-routed workers are always available; an external worker provider needs its
                // configured connection (credential) before the occurrence can start.
                if (connectionId != null && !fixtureRoutes.Any(route => route.ConnectionId == connectionId) &&
                    (state.Providers ?? []).All(provider => provider.Id != connectionId))
                {
                    schedules[index] = schedule with
                    {
                        Status = schedule.MissedRunPolicy == "skip" ? "missed" : "blocked",
                        Detail = $"credential unavailable for {connectionId}; add the provider to fire the occurrence."
                    };
                    changed = true;
                    continue;
                }
                var run = default(FixtureRun);
                if (state.Run is { Steps: < 20, Lifecycle: RunLifecycle.Running or RunLifecycle.Paused })
                    continue; // one occurrence at a time: a due occurrence waits while a run is active
                run = StartWorkflow(schedule.WorkflowName);
                schedules[index] = schedule with { Status = "fired", RunId = run.Id, FiredAt = DateTimeOffset.UtcNow };
                changed = true;
            }

            if (changed) Save(state with { Schedules = schedules });
        }
    }

}
