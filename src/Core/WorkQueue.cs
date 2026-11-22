namespace Harness.Core;

public sealed record PlannedTask(string Id, string Outcome, IReadOnlyList<string> Prerequisites, string Acceptance,
    int? EstimatedMinutes = null, IReadOnlyList<string>? ExclusiveResources = null, IReadOnlyList<string>? Files = null,
    IReadOnlyList<string>? RequiredCapabilities = null, int? ReviewEstimatedMinutes = null);
public sealed record WorkLease(string AssignmentId, long Generation, bool Review, string? IntegrationTask = null);

public sealed class WorkQueue
{
    private readonly object gate = new();
    private readonly Dictionary<string, PlannedTask> graph = new(StringComparer.Ordinal);
    private readonly HashSet<string> accepted = new(StringComparer.Ordinal);
    private readonly HashSet<string> abandoned = new(StringComparer.Ordinal);
    private readonly Dictionary<(bool Review, string Id), WorkLease> active = new();
    private readonly Dictionary<string, WorkLease> suspended = new(StringComparer.Ordinal);
    private TaskCompletionSource changed = NewSignal();
    private int limit;
    private long generation;

    public WorkQueue(IEnumerable<PlannedTask> plan, int limit = 2)
    {
        SetLimit(limit);
        foreach (var task in plan)
        {
            if (!StableId(task.Id) || string.IsNullOrWhiteSpace(task.Outcome) ||
                string.IsNullOrWhiteSpace(task.Acceptance) ||
                task.ExclusiveResources?.Any(string.IsNullOrWhiteSpace) == true ||
                task.ReviewEstimatedMinutes is < 0 or > StaffingForecast.MaximumTaskEstimateMinutes ||
                task.ReviewEstimatedMinutes is { } reviewMinutes &&
                    (task.EstimatedMinutes == null || reviewMinutes > task.EstimatedMinutes.Value) ||
                !ValidCapabilities(task.RequiredCapabilities) ||
                !graph.TryAdd(task.Id, task with
                {
                    Prerequisites = task.Prerequisites.ToArray(),
                    ExclusiveResources = ResourcesFor(task).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                    RequiredCapabilities = task.RequiredCapabilities?.ToArray()
                }))
                throw new ArgumentException("Every task needs a stable unique ID, outcome, and acceptance check.", nameof(plan));
        }

        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in graph.Keys) Visit(id);
        return;

        void Visit(string id)
        {
            if (visited.Contains(id)) return;
            if (!graph.TryGetValue(id, out var task))
                throw new ArgumentException($"Unknown prerequisite {id}.", nameof(plan));
            if (!visiting.Add(id))
                throw new ArgumentException($"Dependency cycle includes {id}.", nameof(plan));
            foreach (var prerequisite in task.Prerequisites) Visit(prerequisite);
            visiting.Remove(id);
            visited.Add(id);
        }
    }

    public (int Active, int Limit) Occupancy
    {
        get { lock (gate) return (active.Count, limit); }
    }

    public Task StateChanged
    {
        get { lock (gate) return changed.Task; }
    }

    public void SetLimit(int value)
    {
        if (value is < 1 or > 20) throw new ArgumentOutOfRangeException(nameof(value));
        lock (gate)
        {
            if (limit == value) return;
            limit = value;
            SignalChanged();
        }
    }

    public void NotifyChanged()
    {
        lock (gate) SignalChanged();
    }

    public WorkLease? ClaimTask(Func<PlannedTask, bool>? eligible = null)
    {
        lock (gate)
        {
            if (active.Count >= limit) return null;
            var task = graph.Values.FirstOrDefault(task => (eligible == null || eligible(task)) && !accepted.Contains(task.Id) &&
                !abandoned.Contains(task.Id) &&
                !active.ContainsKey((false, task.Id)) && !suspended.ContainsKey(task.Id) &&
                task.Prerequisites.All(accepted.Contains) && ResourcesAvailable(task));
            return task == null ? null : Claim(task.Id, review: false);
        }
    }

    public WorkLease? ClaimReview(string candidate)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(candidate);
        lock (gate)
        {
            return active.Count >= limit || active.ContainsKey((true, candidate))
                ? null : Claim(candidate, review: true);
        }
    }

    public WorkLease TransferToReview(WorkLease worker, string candidate)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(candidate);
        lock (gate)
        {
            var key = (false, worker.AssignmentId);
            if (worker.Review || !active.TryGetValue(key, out var current) || current != worker)
                throw new InvalidOperationException("Review requires the current worker lease.");
            var review = new WorkLease(candidate, checked(++generation), true, worker.AssignmentId);
            active[key] = review;
            return review;
        }
    }

    public bool Suspend(WorkLease lease)
    {
        lock (gate)
        {
            if (lease.Review && lease.IntegrationTask == null) return false;
            var assignmentId = lease.IntegrationTask ?? lease.AssignmentId;
            var key = (lease.Review && lease.IntegrationTask == null, assignmentId);
            if (!active.TryGetValue(key, out var current) || current != lease) return false;
            active.Remove(key);
            suspended.Add(assignmentId, lease);
            SignalChanged();
            return true;
        }
    }

    public async Task ResumeAsync(WorkLease lease, CancellationToken cancellationToken)
    {
        while (true)
        {
            Task changedTask;
            lock (gate)
            {
                var assignmentId = lease.IntegrationTask ?? lease.AssignmentId;
                if (!suspended.TryGetValue(assignmentId, out var current) || current != lease)
                    throw new InvalidOperationException("Only the suspended task lease can resume.");
                var task = graph[assignmentId];
                if (active.Count < limit && ResourcesAvailable(task, assignmentId))
                {
                    suspended.Remove(assignmentId);
                    active.Add((lease.Review && lease.IntegrationTask == null, assignmentId), lease);
                    SignalChanged();
                    return;
                }
                changedTask = changed.Task;
            }

            try { await changedTask.WaitAsync(cancellationToken); }
            catch
            {
                CancelSuspended(lease);
                throw;
            }
        }
    }

    public bool CancelSuspended(WorkLease lease)
    {
        lock (gate)
        {
            var assignmentId = lease.IntegrationTask ?? lease.AssignmentId;
            if (!suspended.TryGetValue(assignmentId, out var current) || current != lease) return false;
            suspended.Remove(assignmentId);
            abandoned.Add(assignmentId);
            SignalChanged();
            return true;
        }
    }

    public bool Release(WorkLease lease, bool integrated)
    {
        lock (gate)
        {
            var key = (lease.Review && lease.IntegrationTask == null, lease.IntegrationTask ?? lease.AssignmentId);
            if (!active.TryGetValue(key, out var current) || current != lease) return false;
            if (integrated && lease.Review && lease.IntegrationTask == null)
                throw new ArgumentException("Only a task lease can record integration.", nameof(integrated));
            active.Remove(key);
            if (integrated) accepted.Add(key.Item2);
            SignalChanged();
            return true;
        }
    }

    private WorkLease Claim(string id, bool review)
    {
        var lease = new WorkLease(id, checked(++generation), review);
        active.Add((review, id), lease);
        return lease;
    }

    private bool ResourcesAvailable(PlannedTask candidate, string? ignoreTask = null)
    {
        var requested = candidate.ExclusiveResources ?? [];
        if (requested.Count == 0) return true;
        foreach (var lease in active.Values.Concat(suspended.Values))
        {
            var activeId = lease.IntegrationTask ?? lease.AssignmentId;
            if (activeId == ignoreTask) continue;
            if (!graph.TryGetValue(activeId, out var activeTask)) continue;
            if ((activeTask.ExclusiveResources ?? []).Intersect(requested, StringComparer.OrdinalIgnoreCase).Any()) return false;
        }
        return true;
    }

    private void SignalChanged()
    {
        var previous = changed;
        changed = NewSignal();
        previous.TrySetResult();
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal static IEnumerable<string> ResourcesFor(PlannedTask task) =>
        (task.ExclusiveResources ?? []).Concat(task.Files?.Select(path => "file:" + path) ?? []);

    private static bool ValidCapabilities(IReadOnlyList<string>? capabilities)
    {
        if (capabilities == null) return true;
        try { ModelCapabilities.Validate(capabilities, nameof(capabilities)); return true; }
        catch (ArgumentException) { return false; }
    }

    private static bool StableId(string? id) => id is { Length: > 0 and <= 64 } && char.IsAsciiLetterOrDigit(id[0]) &&
        id.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.');
}
