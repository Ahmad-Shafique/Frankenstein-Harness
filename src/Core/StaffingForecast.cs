namespace Harness.Core;

public sealed record StaffingForecast(int Workers, TimeSpan? Duration, bool? MeetsDeadline,
    TimeSpan? NextLowerDuration, string Reason)
{
    public const int MaximumTaskEstimateMinutes = 1_000_000;

    public static StaffingForecast Recommend(IReadOnlyList<PlannedTask> remaining, TimeSpan? timeRemaining,
        int maximumWorkers = 20, string? capacityReason = null, bool reviewsEnabled = false,
        int maximumWorkerTurns = 20, int maximumReviewerTurns = 20, int maximumProviderTurns = 20)
    {
        if (maximumWorkers is < 1 or > 20 || maximumWorkerTurns is < 1 or > 20 ||
            maximumReviewerTurns is < 1 or > 20 || maximumProviderTurns is < 1 or > 20)
            throw new ArgumentOutOfRangeException(nameof(maximumWorkers));
        var availableSlots = Math.Min(maximumWorkers, maximumProviderTurns);
        _ = new WorkQueue(remaining, availableSlots);
        if (remaining.Any(task => task.EstimatedMinutes is null or <= 0 or > MaximumTaskEstimateMinutes))
            return new(Math.Min(2, availableSlots), null, null, null,
                $"Remaining tasks need estimates from 1 through {MaximumTaskEstimateMinutes} minutes." + Suffix(capacityReason));
        if (reviewsEnabled && remaining.Any(task => task.ReviewEstimatedMinutes == null))
            return new(Math.Min(2, availableSlots), null, null, null,
                "Remaining tasks need reviewer-effort estimates because a reviewer is configured." + Suffix(capacityReason));
        if (remaining.Count == 0)
            return new(1, TimeSpan.Zero, timeRemaining == null ? null : true, null, "No remaining tasks.");

        var dependents = remaining.SelectMany(task => task.Prerequisites.Select(id => (Id: id, Task: task)))
            .ToLookup(edge => edge.Id, edge => edge.Task, StringComparer.Ordinal);
        var downstreamMinutes = new Dictionary<string, long>(StringComparer.Ordinal);
        long CriticalPath(PlannedTask task)
        {
            if (downstreamMinutes.TryGetValue(task.Id, out var length)) return length;
            return downstreamMinutes[task.Id] = task.EstimatedMinutes!.Value +
                dependents[task.Id].Select(CriticalPath).DefaultIfEmpty(0).Max();
        }

        var ordered = remaining.OrderByDescending(CriticalPath).ThenBy(task => task.Id, StringComparer.Ordinal)
            .Select(task => task with { ExclusiveResources = WorkQueue.ResourcesFor(task).ToArray() }).ToArray();
        var durations = Enumerable.Range(1, Math.Min(availableSlots, remaining.Count))
            .Select(workers => Simulate(ordered, workers, maximumWorkerTurns, maximumReviewerTurns,
                maximumProviderTurns, reviewsEnabled)).ToArray();
        var fastest = Array.IndexOf(durations, durations.Min());
        if (timeRemaining == null)
        {
            var preferred = durations.Length > 1 && durations[1] < durations[0] ? 1 : 0;
            return new(preferred + 1, durations[preferred], null, preferred == 0 ? null : durations[preferred - 1],
                "No deadline. Use up to two workers where the schedule benefits." + Suffix(capacityReason));
        }

        var qualifies = Array.FindIndex(durations, duration => duration <= timeRemaining.Value);
        var recommendation = qualifies < 0 ? fastest : qualifies;
        var reason = qualifies switch
        {
            < 0 when durations[fastest].TotalMinutes == downstreamMinutes.Values.Max() =>
                "The deadline is shorter than the longest dependency chain.",
            < 0 => "No simulated schedule meets the deadline under the current task and worker constraints.",
            0 => "One worker meets the deadline.",
            _ => "The next lower worker count misses the deadline."
        };
        return new(recommendation + 1, durations[recommendation], qualifies >= 0,
            recommendation == 0 ? null : durations[recommendation - 1], reason + Suffix(capacityReason));
    }

    private static string Suffix(string? capacityReason) => capacityReason == null ? "" : $" {capacityReason}";

    private static TimeSpan Simulate(PlannedTask[] tasks, int workers, int maximumWorkerTurns,
        int maximumReviewerTurns, int maximumProviderTurns, bool reviewsEnabled)
    {
        var phases = tasks.ToDictionary(task => task.Id, _ => Phase.WaitingForWork, StringComparer.Ordinal);
        var completed = new HashSet<string>(StringComparer.Ordinal);
        var active = new List<(PlannedTask Task, Phase Phase, long Finish)>();
        long now = 0;
        while (completed.Count < tasks.Length)
        {
            var scheduled = true;
            while (scheduled)
            {
                scheduled = false;
                var activeWorkers = active.Count(item => item.Phase == Phase.Working);
                var activeReviews = active.Count(item => item.Phase == Phase.Reviewing);
                var activeTurns = active.Count;

                foreach (var task in tasks.Where(task => phases[task.Id] == Phase.WaitingForReview))
                {
                    if (activeTurns >= workers || activeTurns >= maximumProviderTurns ||
                        activeReviews >= maximumReviewerTurns) break;
                    phases[task.Id] = Phase.Reviewing;
                    active.Add((task, Phase.Reviewing, now + task.ReviewEstimatedMinutes!.Value));
                    activeReviews++;
                    activeTurns++;
                    scheduled = true;
                }

                activeWorkers = active.Count(item => item.Phase == Phase.Working);
                activeTurns = active.Count;
                foreach (var task in tasks.Where(task => phases[task.Id] == Phase.WaitingForWork))
                {
                    if (!task.Prerequisites.All(completed.Contains) || !ResourcesAvailable(task)) continue;
                    var reviewMinutes = reviewsEnabled ? task.ReviewEstimatedMinutes!.Value : 0;
                    var workMinutes = task.EstimatedMinutes!.Value - reviewMinutes;
                    if (workMinutes == 0)
                    {
                        phases[task.Id] = reviewsEnabled ? Phase.WaitingForReview : Phase.Completed;
                        if (!reviewsEnabled) completed.Add(task.Id);
                        scheduled = true;
                        continue;
                    }
                    if (activeTurns >= workers || activeTurns >= maximumProviderTurns ||
                        activeWorkers >= maximumWorkerTurns) break;
                    phases[task.Id] = Phase.Working;
                    active.Add((task, Phase.Working, now + workMinutes));
                    activeWorkers++;
                    activeTurns++;
                    scheduled = true;
                }
            }

            if (active.Count == 0)
            {
                if (completed.Count == tasks.Length) break;
                throw new InvalidOperationException("No schedulable worker or reviewer phase remains.");
            }

            now = active.Min(item => item.Finish);
            var finished = active.Where(item => item.Finish == now).ToArray();
            active.RemoveAll(item => item.Finish == now);
            foreach (var item in finished)
            {
                if (item.Phase == Phase.Working && reviewsEnabled && item.Task.ReviewEstimatedMinutes > 0)
                    phases[item.Task.Id] = Phase.WaitingForReview;
                else
                {
                    phases[item.Task.Id] = Phase.Completed;
                    completed.Add(item.Task.Id);
                }
            }
        }
        return TimeSpan.FromMinutes(now);

        bool ResourcesAvailable(PlannedTask candidate)
        {
            var requested = candidate.ExclusiveResources ?? [];
            if (requested.Count == 0) return true;
            foreach (var task in tasks.Where(task => task.Id != candidate.Id && phases[task.Id] is
                         Phase.Working or Phase.WaitingForReview or Phase.Reviewing))
                if ((task.ExclusiveResources ?? []).Intersect(requested, StringComparer.OrdinalIgnoreCase).Any())
                    return false;
            return true;
        }
    }

    private enum Phase { WaitingForWork, Working, WaitingForReview, Reviewing, Completed }
}
