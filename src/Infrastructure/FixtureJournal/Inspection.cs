using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    internal Reply InspectModels(string text, FixtureRun? run)
    {
        var models = Routes();
        return new(string.Join("\n", models.Select(route => $"{route.ConnectionId}/{route.ModelId}")), run,
            Project: state.Project, Models: models, Profile: SelectedProfile(),
            ProfileHistory: ProfileRevisions("project", state.Project),
            Bindings: CopyBindings(state.Bindings));
    }

    internal Reply InspectProviders(FixtureRun? run)
    {
        var summaries = (state.Providers ?? []).Select(provider =>
        {
            var providerName = provider.Factory ?? (provider.Kind == ProviderKind.Zai ? "Z.ai" : "DeepSeek");
            var capacity = provider.MaxConcurrentTurns is { } maximum
                ? $" · max {maximum} concurrent turns" : " · concurrency unspecified";
            if (provider.ManualModelIds is { } manual)
                return $"{provider.Id} · {providerName} · manual · {manual.Length} models{capacity}";
            var catalog = (state.ProviderCatalogs ?? []).FirstOrDefault(item => item.Id == provider.Id);
            var freshness = catalog?.Failure ?? (catalog?.Snapshot == null ? "not refreshed" : "available");
            var lastSuccess = catalog?.Snapshot is { } snapshot ? $" · last refreshed {snapshot.RefreshedAt.UtcDateTime:u}" : "";
            return $"{provider.Id} · {providerName} · {freshness} · {catalog?.Snapshot?.Models.Count ?? 0} models{lastSuccess}{capacity}";
        }).ToArray();
        return new(summaries.Length == 0 ? "No provider connections configured." : string.Join("\n", summaries), run);
    }

    internal Reply InspectTasks(FixtureRun? run)
    {
        if (state.Plan is not { Length: > 0 }) return new("No saved task plan.", run);
        var plan = PlanWithRemainingEffort(state, DateTimeOffset.UtcNow);
        var lines = plan.Select(task =>
        {
            var status = TaskStatus(state, task);
            var dependencies = task.Prerequisites.Count == 0
                ? "none" : string.Join(", ", task.Prerequisites);
            var effort = FormatTaskEffort(task);
            return $"{task.Id} · {status} · depends on {dependencies} · remaining {effort}";
        });
        return new(string.Join(Environment.NewLine, lines), run, Plan: plan);
    }

    internal Reply InspectTask(string text, FixtureRun? run)
    {
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || parts[0] != "/task")
            return new("Use /task <id>.", run);
        if (state.Plan is not { Length: > 0 }) return new("No saved task plan.", run);
        var taskId = parts[1];
        var task = PlanWithRemainingEffort(state, DateTimeOffset.UtcNow)
            .SingleOrDefault(candidate => candidate.Id == taskId);
        if (task == null) return new($"Task {taskId} is not in the active plan.", run, Plan: state.Plan);

        var status = TaskStatus(state, task);
        var dependencies = task.Prerequisites.Count == 0
            ? "none" : string.Join(", ", task.Prerequisites);
        var effort = task.EstimatedMinutes is { } minutes ? $"{minutes} minutes" : "unknown";
        var reviewEffort = task.ReviewEstimatedMinutes is { } reviewMinutes
            ? $"{reviewMinutes} minutes" : run?.Models?.Reviewer == null ? "not required" : "unknown";
        var workerEffort = task.EstimatedMinutes is { } totalEffort && task.ReviewEstimatedMinutes is { } reviewShare
            ? $"{Math.Max(0, totalEffort - reviewShare)} minutes" : run?.Models?.Reviewer == null ? effort : "unknown";
        var binding = state.Bindings?.GetValueOrDefault($"task:{taskId}");
        var route = binding?.Pending is { } pending
            ? $"{FormatRoute(binding.Effective)} (pending {FormatRoute(pending)})"
            : FormatRoute(binding?.Effective);
        var candidate = (state.WorkerCandidates ?? []).LastOrDefault(item => item.Task == taskId);
        var publication = (state.TaskPublications ?? []).LastOrDefault(item => item.Task == taskId);
        var workspaceAction = (state.Actions ?? []).LastOrDefault(action => action.RunId == run?.Id &&
            action.Target == $"task:{taskId}" && action.WorkspacePath != null);
        var started = (run?.Events ?? []).LastOrDefault(item => item.Kind == "Coding" &&
            item.Text.StartsWith($"started {taskId} ", StringComparison.Ordinal));
        var evidence = new List<string>();
        if (candidate != null)
            evidence.Add($"Candidate commit {candidate.Commit} · worktree {candidate.Worktree}");
        else if (started != null) evidence.Add($"Start event: {started.Text}");
        if (publication != null)
            evidence.Add($"Publication {(publication.Published ? "published" : "pending")}: {publication.Intent.Candidate}");
        var blockers = new List<string>();
        var pendingApprovals = (state.Actions ?? []).Where(action => action.RunId == run?.Id &&
            (action.BindingTarget ?? action.Target) == $"task:{taskId}" && action.Approval == ApprovalDecision.Pending).ToArray();
        blockers.AddRange(pendingApprovals.Select(action => $"approval pending for {action.Operation}"));
        var incompleteDependencies = task.Prerequisites.Where(id => !CompletedPlanTasks(state).Contains(id)).ToArray();
        if (incompleteDependencies.Length > 0)
            blockers.Add($"waiting for prerequisites: {string.Join(", ", incompleteDependencies)}");
        if (run?.Lifecycle == RunLifecycle.Paused) blockers.Add("run is paused");
        else if (run?.Lifecycle == RunLifecycle.Cancelled) blockers.Add("run was cancelled");
        else if (run?.Steps == 20 && run.Lifecycle != RunLifecycle.Completed) blockers.Add("run ended before completion");
        if (candidate != null && publication is not { Published: true } && !CompletedPlanTasks(state).Contains(taskId))
            blockers.Add("candidate awaits integration publication");
        if (blockers.Count == 0) blockers.Add("none recorded");

        var details = new[]
        {
            $"Task {task.Id} · {status}",
            $"Outcome: {task.Outcome}",
            $"Acceptance: {task.Acceptance}",
            $"Dependencies: {dependencies}",
            $"Remaining estimate: {effort}",
            $"Worker effort: {workerEffort}",
            $"Reviewer effort: {reviewEffort}",
            $"Worker route: {route}",
            $"Worktree: {candidate?.Worktree ?? workspaceAction?.WorkspacePath ?? "not recorded"}",
            $"Evidence: {(evidence.Count == 0 ? "none recorded" : string.Join("; ", evidence))}",
            $"Blockers: {string.Join("; ", blockers)}"
        };
        return new(string.Join(Environment.NewLine, details), run, Plan: [task]);
    }

    private static string FormatTaskEffort(PlannedTask task)
    {
        if (task.EstimatedMinutes is not { } total) return "remaining unknown";
        if (task.ReviewEstimatedMinutes is not { } review) return $"remaining {total} min";
        return $"remaining {total} min ({Math.Max(0, total - review)} work + {review} review)";
    }

    private static string TaskStatus(State snapshot, PlannedTask task)
    {
        if (CompletedPlanTasks(snapshot).Contains(task.Id)) return "Integrated";
        if ((snapshot.Actions ?? []).Any(action => action.RunId == snapshot.Run?.Id &&
                (action.BindingTarget ?? action.Target) == $"task:{task.Id}" && action.Approval == ApprovalDecision.Pending))
            return "Approval pending";
        var incomplete = task.Prerequisites.Where(id => !CompletedPlanTasks(snapshot).Contains(id)).ToArray();
        if (incomplete.Length > 0) return $"Blocked by {string.Join(", ", incomplete)}";
        if ((snapshot.WorkerCandidates ?? []).Any(candidate => candidate.Task == task.Id)) return "Candidate ready";
        if ((snapshot.Run?.Events ?? []).Any(item => item.Kind == "Coding" &&
                item.Text.StartsWith($"started {task.Id} ", StringComparison.Ordinal)))
            return snapshot.Run?.Lifecycle == RunLifecycle.Paused ? "Paused" : "In progress";
        return "Waiting";
    }

    private static string FormatRoute(ModelRoute? route) => route == null
        ? "not assigned" : $"{route.ConnectionId}/{route.ModelId}";

    private void SaveWithStaffing(State next)
    {
        var run = next.Run!;
        var previous = ExistingStaffing(run);
        var staffing = ForecastStaffing(previous, next);
        if (staffing == previous)
        {
            Save(next);
            return;
        }
        staffing = staffing with { Version = checked(previous.Version + 1) };
        var limit = EffectiveWorkerLimit(staffing);
        run = RecordAutomaticLimit(run with { Staffing = staffing }, limit);
        var changedLimit = limit != state.WorkerLimit;
        Save(next with { Run = run, WorkerLimit = limit, WorkerLimitManual = staffing.Manual });
        if (changedLimit) ApplyWorkerLimit(limit);
    }

    private void RefreshProgressForecast()
    {
        if (state.Plan == null || state.Run is not { Steps: < 20 } run) return;
        var previous = ExistingStaffing(run);
        if (ForecastStaffing(previous, state) == previous) return;
        SaveWithStaffing(state);
    }

    private int EffectiveWorkerLimit(RunStaffing staffing) => staffing.Manual ? state.WorkerLimit : staffing.Recommendation?.Workers ?? 2;

    private FixtureRun RecordAutomaticLimit(FixtureRun run, int limit) =>
        run.Staffing is { Manual: false, Recommendation: { } forecast } && limit != state.WorkerLimit
            ? Append(run, "Automatic worker limit", $"{state.WorkerLimit} to {limit} · estimated {forecast.Duration} · {forecast.Reason}")
            : run;

    private void ApplyWorkerLimit(int limit)
    {
        workQueue?.SetLimit(limit);
        var signal = limitChanged;
        limitChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
        signal.TrySetResult();
    }

    private Reply InspectChanges(string text, FixtureRun? run)
    {
        if (text.Contains(' '))
            return new("Use /changes for the selected project worktree; task scopes are unsupported until the desktop integration binds them.", run);
        if (state.Project == null) return new("Select a Git project to inspect changes.", run);
        throw new InvalidOperationException("/changes must run through FixtureJournal.ExecuteAsync.");
    }

    private static string DescribeChanges(GitChangesReport report)
    {
        var lines = new List<string>
        {
            $"Changes — {report.Scope.Root} · branch {report.Scope.Branch} · HEAD {report.Scope.HeadCommit[..Math.Min(12, report.Scope.HeadCommit.Length)]} · comparison: {report.Scope.ComparisonLabel}",
            $"Paths: {report.Entries.Count(entry => entry.Staging == "staged")} staged, " +
                $"{report.Entries.Count(entry => entry.Staging == "unstaged")} unstaged, " +
                $"{report.Entries.Count(entry => entry.Staging == "untracked")} untracked" +
                (report.Entries.Length == 0 ? " — the tree is clean" : "") +
                (report.EntriesTruncated ? $" (entry list truncated at {GitChangesLimits.MaxEntries})" : ""),
        };
        foreach (var entry in report.Entries.Take(10))
            lines.Add($"  {entry.Staging,-9} {(entry.Binary ? "binary " : "       ")}{entry.Path}" +
                (entry.OldPath == null ? "" : $" (from {entry.OldPath})"));
        if (report.Entries.Length > 10) lines.Add($"  … {report.Entries.Length - 10} more paths");
        var bytes = System.Text.Encoding.UTF8.GetByteCount(report.UnifiedDiff);
        lines.Add($"Patch: {report.Scope.ComparisonLabel} — {bytes} bytes" +
            (report.DiffTruncated ? $" (abbreviated at {GitChangesLimits.MaxDiffBytes})" : (bytes == 0 ? " — empty" : "")));
        foreach (var note in report.Notes) lines.Add($"Note: {note}");
        return string.Join('\n', lines);
    }

}
