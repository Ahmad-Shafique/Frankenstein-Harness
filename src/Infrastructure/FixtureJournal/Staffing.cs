using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    private Reply Workers(Guid id, string text, FixtureRun? run)
    {
        if (text == "/workers")
        {
            RefreshProgressForecast();
            run = state.Run;
            return WorkerReply(run, CurrentWorkers(run));
        }
        if (run == null || run.Steps == 20) return SaveNextRunWorkerLimit(id, text, run);
        var staffing = ExistingStaffing(run);
        if (text == "/workers auto")
            return ChangeStaffing(id, run, staffing with { Manual = false }, "Worker ownership", "Auto");
        if (!int.TryParse(text.AsSpan(9), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var limit) || limit is < 1 or > 20)
            return new("Use /workers with an integer from 1 through 20 or auto.", run);

        return ChangeStaffing(id, run, staffing with { Manual = true }, "Worker limit",
            limit.ToString(System.Globalization.CultureInfo.InvariantCulture), limit);
    }

    private Reply RemainingEffort(Guid id, string text, FixtureRun? run)
    {
        const string usage = "Use /estimate task:<id> <remaining-minutes> with an integer between 1 and 1000000 minutes.";
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || !parts[1].StartsWith("task:", StringComparison.Ordinal) || parts[1].Length == 5 ||
            !int.TryParse(parts[2], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var minutes) ||
            minutes is < 1 or > StaffingForecast.MaximumTaskEstimateMinutes)
            return new(usage, run);
        if (run == null || run.Steps == 20) return new("No active run.", run);
        if (state.Plan is not { Length: > 0 } plan)
            return new("There is no saved task plan to update.", run);

        var taskId = parts[1][5..];
        var taskIndex = Array.FindIndex(plan, task => task.Id == taskId);
        if (taskIndex < 0) return new($"Task {taskId} is not in the active plan.", run, Plan: plan);
        if (CompletedPlanTasks(state).Contains(taskId))
            return new($"Task {taskId} is already integrated.", run, Plan: plan);
        if (plan[taskIndex].ReviewEstimatedMinutes is { } reviewMinutes && minutes < reviewMinutes)
            return new($"Total remaining effort for {taskId} cannot be lower than its {reviewMinutes}-minute review estimate.",
                run, Plan: plan);

        var priorMinutes = plan[taskIndex].EstimatedMinutes;
        if (priorMinutes == minutes)
        {
            var current = CurrentWorkers(run);
            var unchangedReply = new Reply($"Task {taskId} already has {minutes} remaining minutes.", run,
                Workers: current, Plan: plan);
            Save(state with { Receipts = new(state.Receipts) { [id] = unchangedReply } });
            return unchangedReply;
        }

        var updatedPlan = plan.ToArray();
        updatedPlan[taskIndex] = updatedPlan[taskIndex] with { EstimatedMinutes = minutes };
        var oldValue = priorMinutes?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown";
        return UpdatePlanEffort(id, run, updatedPlan, taskId, "Task effort estimate",
            $"{oldValue} to {minutes} remaining minutes", $"Updated {taskId} remaining effort to {minutes} minutes.");
    }

    private Reply RemainingReviewEffort(Guid id, string text, FixtureRun? run)
    {
        const string usage = "Use /estimate-review task:<id> <remaining-minutes> with an integer between 1 and 1000000 minutes.";
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || !parts[1].StartsWith("task:", StringComparison.Ordinal) || parts[1].Length == 5 ||
            !int.TryParse(parts[2], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var minutes) ||
            minutes is < 1 or > StaffingForecast.MaximumTaskEstimateMinutes)
            return new(usage, run);
        if (run == null || run.Steps == 20) return new("No active run.", run);
        if (run.Models?.Reviewer == null) return new("A reviewer is not configured for this run.", run);
        if (state.Plan is not { Length: > 0 } plan)
            return new("There is no saved task plan to update.", run);

        var taskId = parts[1][5..];
        var taskIndex = Array.FindIndex(plan, task => task.Id == taskId);
        if (taskIndex < 0) return new($"Task {taskId} is not in the active plan.", run, Plan: plan);
        if (CompletedPlanTasks(state).Contains(taskId))
            return new($"Task {taskId} is already integrated.", run, Plan: plan);
        if (plan[taskIndex].EstimatedMinutes is not { } totalMinutes)
            return new($"Task {taskId} needs a total remaining estimate before its review estimate can be set.", run, Plan: plan);
        if (minutes > totalMinutes)
            return new($"Review effort for {taskId} cannot exceed its {totalMinutes}-minute total estimate.", run, Plan: plan);

        var priorMinutes = plan[taskIndex].ReviewEstimatedMinutes;
        if (priorMinutes == minutes)
        {
            var current = CurrentWorkers(run);
            var unchanged = new Reply($"Task {taskId} already has {minutes} remaining review minutes.", run,
                Workers: current, Plan: PlanWithRemainingEffort(state, DateTimeOffset.UtcNow));
            Save(state with { Receipts = new(state.Receipts) { [id] = unchanged } });
            return unchanged;
        }

        var updatedPlan = plan.ToArray();
        updatedPlan[taskIndex] = updatedPlan[taskIndex] with { ReviewEstimatedMinutes = minutes };
        var oldValue = priorMinutes?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown";
        return UpdatePlanEffort(id, run, updatedPlan, taskId, "Task review effort estimate",
            $"{oldValue} to {minutes} remaining review minutes", $"Updated {taskId} remaining review effort to {minutes} minutes.");
    }

    private Reply UpdatePlanEffort(Guid id, FixtureRun run, PlannedTask[] updatedPlan, string taskId,
        string eventKind, string eventText, string confirmation)
    {
        var previousStaffing = ExistingStaffing(run);
        var estimateRun = Append(run, eventKind, eventText, taskId);
        var forecastState = state with { Run = estimateRun, Plan = updatedPlan };
        var staffing = ForecastStaffing(previousStaffing, forecastState) with
        {
            Version = checked(previousStaffing.Version + 1)
        };
        var limit = EffectiveWorkerLimit(staffing);
        run = estimateRun with { Staffing = staffing };
        run = RecordAutomaticLimit(run, limit);
        var workerStatus = new WorkerStatus(workQueue?.Occupancy.Active ?? 0, limit, staffing);
        var replyWithWorkers = WorkerReply(run, workerStatus);
        var reply = new Reply($"{confirmation} {replyWithWorkers.Message}", run,
            Workers: workerStatus, Plan: PlanWithRemainingEffort(forecastState with { Run = run }, DateTimeOffset.UtcNow));
        var changedLimit = limit != state.WorkerLimit;
        Save(state with
        {
            Run = run,
            Plan = updatedPlan,
            WorkerLimit = limit,
            WorkerLimitManual = staffing.Manual,
            Receipts = new(state.Receipts) { [id] = reply }
        });
        if (changedLimit) ApplyWorkerLimit(limit);
        return reply;
    }

    private Reply SaveNextRunWorkerLimit(Guid id, string text, FixtureRun? run)
    {
        if (text == "/workers auto")
        {
            var staffing = new RunStaffing(DateTimeOffset.UtcNow);
            var reply = new Reply("Worker limit set to Auto for the next run.", run,
                Workers: new(0, 2, staffing));
            Save(state with
            {
                WorkerLimit = 2,
                WorkerLimitManual = false,
                Receipts = new(state.Receipts) { [id] = reply }
            });
            return reply;
        }
        if (!int.TryParse(text.AsSpan(9), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var limit) || limit is < 1 or > 20)
            return new("Use /workers with an integer from 1 through 20 or auto.", run,
                Workers: CurrentWorkers(run));

        var manual = new RunStaffing(DateTimeOffset.UtcNow, Manual: true);
        var saved = new Reply("Worker limit saved for the next run.", run, Workers: new(0, limit, manual));
        Save(state with
        {
            WorkerLimit = limit,
            WorkerLimitManual = true,
            Receipts = new(state.Receipts) { [id] = saved }
        });
        return saved;
    }

    private Reply Deadline(Guid id, string text, FixtureRun? run)
    {
        if (text == "/deadline")
            return new(CurrentWorkers(run).Staffing?.Deadline is { } deadline
                ? $"Delivery target {deadline.ToLocalTime():yyyy-MM-dd HH:mm zzz}." : "No delivery target.", run,
                Workers: CurrentWorkers(run));
        if (run == null || run.Steps == 20) return new("No active run.", run);
        var staffing = ExistingStaffing(run);
        if (!DeliveryDeadline.TryResolve(text[10..], staffing.StartedAt, TimeZoneInfo.Local, out var target))
            return new("Use /deadline with YYYY-MM-DD, a duration such as 15d or 1mo, or none.", run);
        return ChangeStaffing(id, run, staffing with { Deadline = target }, "Delivery target",
            target?.ToString("O") ?? "None");
    }

    private Reply Planning(Guid id, string text, FixtureRun? run)
    {
        var policy = run?.Policy ?? new PlanningPolicy();
        if (text == "/planning")
            return new(run == null ? "No active run." : DescribePolicy(policy), run);
        if (run == null || run.Steps == 20) return new("No active run.", run);
        if (text == "/planning unload") return SavePlanningPolicy(id, run, policy with { Skill = null });
        if (text == "/planning reset") return SavePlanningPolicy(id, run, policy with { Instructions = null });
        const string instructions = "/planning instructions ";
        if (text.StartsWith(instructions, StringComparison.Ordinal))
            return SavePlanningPolicy(id, run, policy with { Instructions = text[instructions.Length..].Trim() });
        return new("Use /planning, /planning instructions <text>, /planning reset, or /planning unload.", run);
    }

    private Reply SavePlanningPolicy(Guid id, FixtureRun run, PlanningPolicy policy)
    {
        policy = policy with { Revision = checked(policy.Revision + 1) };
        var summary = DescribePolicy(policy);
        run = Append(run with { Policy = policy }, "Planning policy", summary);
        var reply = new Reply(summary, run);
        var decision = NewDecision(state, run.Id, "skill-plan",
            policy.Skill != null ? $"Loaded planning skill {policy.Skill.Name} (policy r{policy.Revision})" : $"Updated planning policy r{policy.Revision}",
            summary,
            "user instructions > planning skill > built-in decomposition",
            recordedDeadline: run.Staffing?.Deadline,
            policyRevision: policy.Revision,
            skillName: policy.Skill?.Name,
            skillSha256: policy.Skill?.Sha256,
            planRevision: state.PlanRevision > 0 ? state.PlanRevision : null,
            policyInstructions: policy.Instructions);
        Save(state with { Run = run, Decisions = [.. state.Decisions ?? [], decision], Receipts = new(state.Receipts) { [id] = reply } });
        workQueue?.NotifyChanged();
        return reply;
    }

    private static string DescribePolicy(PlanningPolicy policy) =>
        $"Planning policy {policy.Revision} · " +
        (policy.Skill is { } skill ? $"{skill.Name} · SHA-256 {skill.Sha256}" : "Built-in decomposition") +
        (policy.Instructions == null ? "" : $"\nUser instructions: {policy.Instructions}");

    private RunStaffing NewRunStaffing() => new(DateTimeOffset.UtcNow, Manual: state.WorkerLimitManual);

    private RunStaffing ExistingStaffing(FixtureRun run) => run.Staffing ??
        new(DateTimeOffset.UtcNow, Manual: state.WorkerLimitManual || state.WorkerLimit != 2 ||
            run.Events.Any(item => item.Kind == "Worker limit"));

    private WorkerStatus CurrentWorkers(FixtureRun? run) =>
        new(workQueue?.Occupancy.Active ?? 0, state.WorkerLimit,
            run == null || run.Steps == 20 ? new(DateTimeOffset.UtcNow, Manual: state.WorkerLimitManual) : ExistingStaffing(run));

    private static Reply WorkerReply(FixtureRun? run, WorkerStatus status)
    {
        var ownership = status.Staffing?.Manual == true ? "Manual" : "Auto";
        var forecast = status.Staffing?.Recommendation;
        var guidance = forecast == null ? "" : $" Recommended {forecast.Workers}. {forecast.Reason}";
        return new($"Workers {status.Active}/{status.Limit}{(status.Draining ? " draining" : "")} · {ownership}.{guidance}",
            run, Workers: status);
    }

    private Reply ChangeStaffing(Guid id, FixtureRun run, RunStaffing staffing, string kind, string detail,
        int? pinned = null)
    {
        staffing = ForecastStaffing(staffing, state) with { Version = checked(staffing.Version + 1) };
        var limit = pinned ?? EffectiveWorkerLimit(staffing);
        run = Append(run with { Staffing = staffing }, kind, detail);
        run = RecordAutomaticLimit(run, limit);
        var reply = WorkerReply(run, new(workQueue?.Occupancy.Active ?? 0, limit, staffing));
        var decision = NewDecision(state, run.Id, "staffing",
            $"{kind}: {detail}",
            $"worker limit {limit} ({(staffing.Manual ? "Manual" : "Auto")})",
            staffing.Manual ? "user manual override > deadline forecast" : "deadline forecast > default limit",
            recordedDeadline: staffing.Deadline,
            manualOverride: staffing.Manual,
            workerLimit: limit,
            recommendedWorkers: staffing.Recommendation?.Workers);
        Save(state with { Run = run, WorkerLimit = limit, WorkerLimitManual = staffing.Manual,
            Decisions = [.. state.Decisions ?? [], decision],
            Receipts = new(state.Receipts) { [id] = reply } });
        ApplyWorkerLimit(limit);
        return reply;
    }

    private static RunStaffing ForecastStaffing(RunStaffing staffing, State next)
    {
        if (next.Plan == null) return staffing with { Recommendation = null };
        var completed = CompletedPlanTasks(next);
        var remaining = next.FinalPublished ? [] : PlanWithRemainingEffort(next, DateTimeOffset.UtcNow)
            .Where(task => !completed.Contains(task.Id))
            .Select(task => task with { Prerequisites = task.Prerequisites.Where(id => !completed.Contains(id)).ToArray() })
            .ToArray();
        var capacity = ForecastProviderCapacity(next.Run);
        return staffing with { Recommendation = StaffingForecast.Recommend(remaining,
            staffing.Deadline - DateTimeOffset.UtcNow, capacity.MaximumTotalTurns, capacity.Reason,
            reviewsEnabled: next.Run?.Models?.Reviewer != null,
            maximumWorkerTurns: capacity.MaximumWorkerTurns,
            maximumReviewerTurns: capacity.MaximumReviewerTurns,
            maximumProviderTurns: capacity.MaximumTotalTurns) };
    }

}
