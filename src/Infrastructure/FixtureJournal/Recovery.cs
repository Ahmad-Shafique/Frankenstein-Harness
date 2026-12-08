using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    private sealed record DoctorObservation(SandboxBackend Backend, ReadinessReport Report,
        (string Target, string Reason)[] Holds, bool BackendChanged);

    private Reply RunDoctor(Guid id, string text, FixtureRun? run) => text.Trim() != "/doctor"
        ? new("Use /doctor without arguments.", run)
        : throw new InvalidOperationException("/doctor must run through FixtureJournal.ExecuteAsync.");

    private async Task<DoctorObservation> ProbeDoctorAsync(State snapshot, CancellationToken cancellationToken)
    {
        var identity = ReadinessDoctor.Identity();
        var docker = new DockerSandboxBackend(DoctorDockerRunner);
        var (dockerBackend, dockerRow) = await ReadinessDoctor.ProbeDockerAsync("docker", docker, identity, cancellationToken);
        var pipeRow = await ReadinessDoctor.ProbeLocalPipeAsync("project", identity, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var requirements = new Dictionary<string, IsolationRequirement>(
            snapshot.IsolationRequirements ?? [], StringComparer.Ordinal);
        var probes = new List<ReadinessProbeResult>();
        var holds = new List<string>();
        var runnable = new List<string>();
        foreach (var task in snapshot.Plan ?? [])
        {
            if (requirements.GetValueOrDefault(task.Id, IsolationRequirement.None) == IsolationRequirement.Required)
            {
                var row = dockerRow with { Target = task.Id };
                probes.Add(row);
                if (row.Ready) runnable.Add(task.Id);
                else holds.Add(task.Id);
            }
            else
            {
                probes.Add(pipeRow with { Target = task.Id });
                runnable.Add(task.Id);
            }
        }
        if ((snapshot.Plan ?? []).Length == 0)
        {
            probes.Add(dockerRow);
            probes.Add(pipeRow);
        }
        var existing = (snapshot.SandboxBackends ?? []).FirstOrDefault(item => item.Id == dockerBackend.Id);
        var backendChanged = !ReadinessDoctor.SameBackend(existing, dockerBackend);
        var holdReasons = holds.Select(target => (target,
            $"isolation is required for {target} but the doctor probe failed: " +
            $"{string.Join("; ", dockerBackend.MissingPrerequisites)}; retry when the engine answers and rerun /doctor")).ToArray();
        var blocked = dockerRow.Ready ? null :
            "restoring the engine and repeating its probe stays blocked until observed; rerun /doctor after starting the Docker engine";
        return new(dockerBackend,
            new ReadinessReport(identity, probes.ToArray(), holds.ToArray(), runnable.ToArray(), blocked),
            holdReasons, backendChanged);
    }

    private static string DescribeDoctor(ReadinessReport report)
    {
        var lines = new List<string> { $"Doctor — identity {report.Identity} · {report.Probes.Length} probes" };
        foreach (var probe in report.Probes)
            lines.Add($"  task {probe.Target} · {probe.Prerequisite} · {probe.Probe} · " +
                (probe.Ready ? "ready" : $"failed: {probe.Detail}") +
                (probe.Remediation == null ? "" : $" · retry condition: {probe.Remediation}"));
        if (report.Holds.Length > 0) lines.Add("Held: " + string.Join(", ", report.Holds));
        if (report.Runnable.Length > 0) lines.Add("Runnable: " + string.Join(", ", report.Runnable));
        if (report.BlockedQualification != null) lines.Add("Blocked: " + report.BlockedQualification);
        return string.Join('\n', lines);
    }

    /// <summary>
    /// Read-only Git change inspection (S13) for the selected project worktree. Inspection never
    /// writes: the query runs under --no-optional-locks and this handler saves no receipt. Task
    /// scopes are named as unsupported until the desktop integration slice binds them.
    /// </summary>
}
