namespace Harness.Core;

public sealed record StaffingForecast(int Workers, TimeSpan? Duration, bool? MeetsDeadline,
    TimeSpan? NextLowerDuration, string Reason)
{
    public static StaffingForecast Recommend(IReadOnlyList<PlannedTask> remaining, TimeSpan? timeRemaining,
        int maximumWorkers = 20)
    {
        _ = new WorkQueue(remaining, maximumWorkers);
        if (remaining.Any(task => task.EstimatedMinutes is null or <= 0))
            return new(Math.Min(2, maximumWorkers), null, null, null, "Remaining tasks need positive estimates.");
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

        var ordered = remaining.OrderByDescending(CriticalPath).ThenBy(task => task.Id, StringComparer.Ordinal).ToArray();
        var durations = Enumerable.Range(1, Math.Min(maximumWorkers, remaining.Count))
            .Select(workers => Simulate(ordered, workers)).ToArray();
        var fastest = Array.IndexOf(durations, durations.Min());
        if (timeRemaining == null)
        {
            var preferred = durations.Length > 1 && durations[1] < durations[0] ? 1 : 0;
            return new(preferred + 1, durations[preferred], null, preferred == 0 ? null : durations[preferred - 1],
                "No deadline. Use up to two workers where the schedule benefits.");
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
            recommendation == 0 ? null : durations[recommendation - 1], reason);
    }

    private static TimeSpan Simulate(PlannedTask[] tasks, int workers)
    {
        var waiting = tasks.ToList();
        var completed = new HashSet<string>(StringComparer.Ordinal);
        var active = new List<(PlannedTask Task, long Finish)>();
        long now = 0;
        while (waiting.Count > 0 || active.Count > 0)
        {
            var heldResources = active.SelectMany(item => item.Task.ExclusiveResources ?? [])
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < waiting.Count && active.Count < workers;)
            {
                var task = waiting[index];
                if (!task.Prerequisites.All(completed.Contains) ||
                    (task.ExclusiveResources ?? []).Any(heldResources.Contains))
                {
                    index++;
                    continue;
                }
                waiting.RemoveAt(index);
                active.Add((task, now + task.EstimatedMinutes!.Value));
                heldResources.UnionWith(task.ExclusiveResources ?? []);
            }

            now = active.Min(item => item.Finish);
            foreach (var item in active.Where(item => item.Finish == now))
                completed.Add(item.Task.Id);
            active.RemoveAll(item => item.Finish == now);
        }
        return TimeSpan.FromMinutes(now);
    }
}
