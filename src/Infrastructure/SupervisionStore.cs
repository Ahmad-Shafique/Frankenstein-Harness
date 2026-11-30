using System.Text.Json;
using Harness.Core;

namespace Harness.Infrastructure;

/// <summary>
/// Atomic durable store for <see cref="BuildSupervisionState"/> plus a disposable in-memory
/// two-job <see cref="ISchedulerHost"/> fixture used to qualify S01–S04 activation, readback,
/// interrupted closure, and unrelated-job preservation.
/// </summary>
public sealed class SupervisionStore
{
    private readonly string path;

    public SupervisionStore(string directory)
    {
        Directory.CreateDirectory(directory);
        path = Path.Combine(directory, "supervisor.json");
    }

    public BuildSupervisionState? Load()
    {
        if (!File.Exists(path)) return null;
        return JsonSerializer.Deserialize<BuildSupervisionState>(File.ReadAllBytes(path));
    }

    public void Save(BuildSupervisionState state)
    {
        var temp = path + ".next";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, state);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }
}

public sealed class MockSchedulerHost(Func<DateTimeOffset> clock) : ISchedulerHost
{
    private readonly Dictionary<string, ScheduledJobRecord> jobs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> pauseCounts = new(StringComparer.Ordinal);
    private readonly List<string> pauseOrder = [];
    private int nextSequence;

    public bool SimulateLostReadback { get; set; }
    public string? CorruptReadbackRole { get; set; }
    public int RegistrationCount { get; private set; }
    public IReadOnlyList<string> PauseOrder => pauseOrder;

    public int PauseCountFor(string jobId) => pauseCounts.TryGetValue(jobId, out var count) ? count : 0;

    public ScheduledJobRecord RegisterJob(ScheduledJobSpec spec)
    {
        RegistrationCount++;
        var id = $"job-{++nextSequence:D3}-{spec.Role}";
        var now = clock();
        var record = new ScheduledJobRecord(
            id, spec.Role, spec.Project, spec.BuildId, spec.RolePrompt,
            spec.CadenceMinutes, spec.Model, spec.Effort, Status: "active",
            UpdatedAt: now, NextWakeAt: now.AddMinutes(spec.CadenceMinutes));
        jobs[id] = record;
        return record;
    }

    public ScheduledJobRecord? ReadJob(string jobId)
    {
        if (SimulateLostReadback) return null;
        if (!jobs.TryGetValue(jobId, out var record)) return null;
        if (CorruptReadbackRole != null && record.Role == CorruptReadbackRole)
            return record with { Model = "wrong-model" };
        return record;
    }

    public ScheduledJobRecord PauseJob(string jobId)
    {
        if (!jobs.TryGetValue(jobId, out var record))
            throw new InvalidOperationException($"Unknown scheduler job {jobId}.");
        pauseCounts[jobId] = PauseCountFor(jobId) + 1;
        pauseOrder.Add(record.Role);
        var paused = record with { Status = "paused", UpdatedAt = clock(), NextWakeAt = null };
        jobs[jobId] = paused;
        return paused;
    }

    public ScheduledJobRecord[] ListJobs() => jobs.Values.ToArray();
}
