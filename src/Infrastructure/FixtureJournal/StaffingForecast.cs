using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    private static PlannedTask[] PlanWithRemainingEffort(State snapshot, DateTimeOffset now)
    {
        var run = snapshot.Run;
        if (snapshot.Plan == null || run == null) return snapshot.Plan ?? [];
        var events = run.Events;
        var completed = CompletedPlanTasks(snapshot);
        return snapshot.Plan.Select(task =>
        {
            if (completed.Contains(task.Id) || task.EstimatedMinutes is not { } estimate) return task;
            var target = $"task:{task.Id}";
            var started = events.FirstOrDefault(item => item.Kind == "Coding" &&
                item.Text.StartsWith($"started {task.Id} ", StringComparison.Ordinal));
            if (started == null) return task;
            var latestEstimate = events.LastOrDefault(item =>
                (item.Kind is "Task effort estimate" or "Task review effort estimate") && item.Target == task.Id &&
                item.Number > started.Number);
            if (latestEstimate is { RecordedAt: null }) return task;
            var baseline = latestEstimate?.RecordedAt ?? started.RecordedAt;
            if (baseline == null) return task;

            var elapsed = TimeSpan.Zero;
            var workerElapsed = TimeSpan.Zero;
            var reviewElapsed = TimeSpan.Zero;
            var reviewBudget = run.Models?.Reviewer != null ? task.ReviewEstimatedMinutes : null;
            var workerComplete = false;
            var reviewComplete = false;
            DateTimeOffset? activeSince = null;
            var paused = false;
            var phase = EffortPhase.Work;
            var approvalActions = (snapshot.Actions ?? []).Where(action => action.RunId == run.Id &&
                (action.BindingTarget ?? action.Target) == target && action.Approval != ApprovalDecision.NotRequired)
                .ToDictionary(action => action.Id);
            var pendingApprovalActions = new HashSet<Guid>();
            foreach (var item in events.Where(item => item.Number >= started.Number))
            {
                if (item.Kind == "Lifecycle" && item.Text == RunLifecycle.Paused.ToString())
                {
                    AddInterval(activeSince, item.RecordedAt);
                    activeSince = null;
                    paused = true;
                    continue;
                }
                if (item.Kind == "Lifecycle" && item.Text == RunLifecycle.Cancelled.ToString())
                {
                    AddInterval(activeSince, item.RecordedAt);
                    activeSince = null;
                    paused = true;
                    break;
                }
                if (item.Kind == "Lifecycle" && item.Text == RunLifecycle.Running.ToString())
                {
                    var pendingApproval = pendingApprovalActions.Count > 0;
                    if (paused && !pendingApproval && phase != EffortPhase.Waiting) activeSince = item.RecordedAt;
                    paused = false;
                    continue;
                }

                if (item.Kind == "Coding" && item.Text.StartsWith($"started {task.Id} ", StringComparison.Ordinal))
                {
                    AddInterval(activeSince, item.RecordedAt);
                    phase = EffortPhase.Work;
                    workerComplete = false;
                    reviewComplete = false;
                    activeSince = item.RecordedAt;
                    continue;
                }

                if (item.Kind == "Coding" && item.Target == task.Id &&
                    item.Text.StartsWith($"review started {task.Id} ", StringComparison.Ordinal))
                {
                    AddInterval(activeSince, item.RecordedAt);
                    phase = EffortPhase.Review;
                    reviewComplete = false;
                    activeSince = item.RecordedAt;
                    continue;
                }

                if (item.Kind == "Coding" && item.Target == task.Id &&
                    item.Text.StartsWith($"review ended {task.Id} ", StringComparison.Ordinal))
                {
                    AddInterval(activeSince, item.RecordedAt);
                    activeSince = null;
                    phase = EffortPhase.Waiting;
                    reviewComplete = item.Text.EndsWith(" approved", StringComparison.Ordinal);
                    if (item.Text.EndsWith(" rejected", StringComparison.Ordinal)) workerComplete = false;
                    continue;
                }

                var approvalTarget = item.Target == target;
                if (item.Kind == "Tool intent" && approvalTarget && item.ActionId is { } actionId &&
                    approvalActions.ContainsKey(actionId))
                {
                    pendingApprovalActions.Add(actionId);
                    AddInterval(activeSince, item.RecordedAt);
                    activeSince = null;
                    continue;
                }
                var candidateReady = item.Kind == "Worker candidate ready" && item.Target == task.Id;
                var integrated = item.Kind == "Task integration published" && item.Target == task.Id ||
                    item.Kind == "Coding" && item.Text.StartsWith($"integrated {task.Id} ", StringComparison.Ordinal);
                if (candidateReady || integrated)
                {
                    AddInterval(activeSince, item.RecordedAt);
                    activeSince = null;
                    phase = EffortPhase.Waiting;
                    if (candidateReady) workerComplete = true;
                    continue;
                }

                if ((item.Kind is "Approval Allowed" or "Approval Denied") && approvalTarget &&
                    item.ActionId is { } resolvedActionId && pendingApprovalActions.Remove(resolvedActionId) &&
                    !paused && phase != EffortPhase.Waiting)
                    activeSince = item.RecordedAt;
            }
            var effectiveNow = run.Steps >= 20 && events.LastOrDefault()?.RecordedAt is { } terminalAt
                ? terminalAt : now;
            if (!paused) AddInterval(activeSince, effectiveNow);
            if (reviewBudget is { } reviewMinutes)
            {
                var workerMinutes = Math.Max(0, estimate - reviewMinutes - (int)Math.Floor(workerElapsed.TotalMinutes));
                var reviewRemaining = reviewComplete ? 0 :
                    Math.Max(0, reviewMinutes - (int)Math.Floor(reviewElapsed.TotalMinutes));
                var remainingMinutes = Math.Max(1, workerComplete ? reviewRemaining : workerMinutes + reviewRemaining);
                var remainingReviewMinutes = Math.Min(reviewRemaining, remainingMinutes);
                return remainingMinutes == estimate && remainingReviewMinutes == reviewMinutes ? task : task with
                {
                    EstimatedMinutes = remainingMinutes,
                    ReviewEstimatedMinutes = remainingReviewMinutes
                };
            }
            var consumed = (int)Math.Min(estimate - 1L, Math.Floor(elapsed.TotalMinutes));
            return consumed <= 0 ? task : task with { EstimatedMinutes = estimate - consumed };

            void AddInterval(DateTimeOffset? from, DateTimeOffset? to)
            {
                if (from == null || to == null || to <= from || to <= baseline) return;
                var effectiveStart = from < baseline ? baseline.Value : from.Value;
                if (to <= effectiveStart) return;
                var interval = to.Value - effectiveStart;
                elapsed += interval;
                if (phase == EffortPhase.Work) workerElapsed += interval;
                else if (phase == EffortPhase.Review) reviewElapsed += interval;
            }
        }).ToArray();
    }

    private enum EffortPhase { Work, Review, Waiting }

    private sealed record ForecastCapacity(int MaximumTotalTurns, int MaximumWorkerTurns,
        int MaximumReviewerTurns, string? Reason);

    private static ForecastCapacity ForecastProviderCapacity(FixtureRun? run)
    {
        if (run?.Models?.Workers is not { Length: > 0 } workers || run.RunProviders is not { Length: > 0 } providers)
            return new(20, 20, 20, null);
        var workerProviders = workers.Select(route => route.ConnectionId).Distinct(StringComparer.Ordinal).ToArray();
        var configured = workerProviders.Select(id => providers.FirstOrDefault(provider => provider.Id == id)).ToArray();
        // Missing or unspecified metadata cannot safely reduce the forecast's available capacity.
        var workerCapacityKnown = configured.All(provider => provider?.MaxConcurrentTurns != null);
        var maximumWorkerTurns = workerCapacityKnown
            ? (int)Math.Min(20, configured.Sum(provider => provider!.MaxConcurrentTurns!.Value)) : 20;

        var reviewerId = run.Models.Reviewer?.ConnectionId;
        var reviewerProvider = reviewerId == null ? null : providers.FirstOrDefault(provider => provider.Id == reviewerId);
        var reviewerCapacityKnown = reviewerId == null || reviewerProvider?.MaxConcurrentTurns != null;
        var maximumReviewerTurns = reviewerId == null || !reviewerCapacityKnown
            ? 20 : Math.Min(20, reviewerProvider!.MaxConcurrentTurns!.Value);

        var allProviderIds = reviewerId == null
            ? workerProviders
            : workerProviders.Append(reviewerId).Distinct(StringComparer.Ordinal).ToArray();
        var allProviders = allProviderIds.Select(id => providers.FirstOrDefault(provider => provider.Id == id)).ToArray();
        var totalCapacityKnown = allProviders.All(provider => provider?.MaxConcurrentTurns != null);
        var maximumTotalTurns = totalCapacityKnown
            ? (int)Math.Min(20, allProviders.Sum(provider => provider!.MaxConcurrentTurns!.Value)) : 20;

        var constraints = new List<string>();
        if (maximumWorkerTurns < 20)
            constraints.Add($"worker provider capacity allows at most {maximumWorkerTurns} worker turns");
        if (reviewerId != null && maximumReviewerTurns < 20)
            constraints.Add($"reviewer provider capacity allows at most {maximumReviewerTurns} review turns");
        if (maximumTotalTurns < 20)
            constraints.Add($"Provider capacity limits this forecast to at most {maximumTotalTurns} concurrent turns");
        return new(maximumTotalTurns, maximumWorkerTurns, maximumReviewerTurns,
            constraints.Count == 0 ? null : string.Join("; ", constraints) + ".");
    }

    private static HashSet<string> CompletedPlanTasks(State snapshot)
    {
        var completed = (snapshot.TaskPublications ?? []).Where(item => item.Published).Select(item => item.Task)
            .ToHashSet(StringComparer.Ordinal);
        if (snapshot.FormatPublished) completed.Add("format");
        if (snapshot.Run != null)
        {
            foreach (var item in snapshot.Run.Events.Where(item => item.Text.StartsWith("integrated ", StringComparison.Ordinal)))
            {
                var parts = item.Text.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 3) completed.Add(parts[1]);
            }
        }
        if (snapshot.FinalPublished && snapshot.Plan != null)
            completed.UnionWith(snapshot.Plan.Select(task => task.Id));
        return completed;
    }

}
