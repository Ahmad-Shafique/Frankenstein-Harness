namespace Harness.Core;

public sealed record PlannedTask(string Id, string Outcome, IReadOnlyList<string> Prerequisites, string Acceptance);
public sealed record WorkLease(string AssignmentId, long Generation, bool Review);

public sealed class WorkQueue
{
    private readonly object gate = new();
    private readonly Dictionary<string, PlannedTask> graph = new(StringComparer.Ordinal);
    private readonly HashSet<string> accepted = new(StringComparer.Ordinal);
    private readonly Dictionary<(bool Review, string Id), WorkLease> active = new();
    private int limit;
    private long generation;

    public WorkQueue(IEnumerable<PlannedTask> plan, int limit = 2)
    {
        SetLimit(limit);
        foreach (var task in plan)
        {
            if (string.IsNullOrWhiteSpace(task.Id) || string.IsNullOrWhiteSpace(task.Outcome) ||
                string.IsNullOrWhiteSpace(task.Acceptance) ||
                !graph.TryAdd(task.Id, task with { Prerequisites = task.Prerequisites.ToArray() }))
                throw new ArgumentException("Every task needs a unique ID, outcome, and acceptance check.", nameof(plan));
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

    public void SetLimit(int value)
    {
        if (value is < 1 or > 20) throw new ArgumentOutOfRangeException(nameof(value));
        lock (gate) limit = value;
    }

    public WorkLease? ClaimTask()
    {
        lock (gate)
        {
            if (active.Count >= limit) return null;
            var task = graph.Values.FirstOrDefault(task => !accepted.Contains(task.Id) &&
                !active.ContainsKey((false, task.Id)) && task.Prerequisites.All(accepted.Contains));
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

    public bool Release(WorkLease lease, bool integrated)
    {
        lock (gate)
        {
            var key = (lease.Review, lease.AssignmentId);
            if (!active.TryGetValue(key, out var current) || current != lease) return false;
            if (integrated && lease.Review)
                throw new ArgumentException("Only a task lease can record integration.", nameof(integrated));
            active.Remove(key);
            if (integrated) accepted.Add(lease.AssignmentId);
            return true;
        }
    }

    private WorkLease Claim(string id, bool review)
    {
        var lease = new WorkLease(id, checked(++generation), review);
        active.Add((review, id), lease);
        return lease;
    }
}
