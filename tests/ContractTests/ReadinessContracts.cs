using Harness.Core;
using Harness.Infrastructure;

internal sealed class FakeDockerRunner(params GitResult[] results) : IDockerCommandRunner
{
    private readonly Queue<GitResult> script = new(results);
    public Task<GitResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        Task.FromResult(script.Count > 0 ? script.Dequeue() : new GitResult(1, "", "script exhausted"));
}

internal static class ReadinessContracts
{
    public static void Run(string directory, Action<bool, string> check)
    {
        directory = Path.GetFullPath(Path.Combine(directory, Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(directory);
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        journal.SavePlan(
        [
            new PlannedTask("isolate", "Run isolated", [], "the check runs inside the sandbox."),
            new PlannedTask("ui", "Drive the fixture", [], "the local fixture answers."),
        ]);
        // The /isolation command is gated to planning runs (IsolationContracts' boundary); the doctor
        // consumes whatever requirement is recorded, so the fixture sets it through the journal API.
        journal.SetTaskIsolation("isolate", IsolationRequirement.Required);
        check(journal.IsolationRequirements().GetValueOrDefault("isolate") == IsolationRequirement.Required,
            "the fixture marks one task as requiring isolation");

        // A failing engine probe holds just its own task and never leaks raw output or paths.
        journal.DoctorDockerRunner = new FakeDockerRunner(
            new GitResult(1, "", "docker: error during connect; credentials at C:\\Users\\secret\\config"));
        var failed = journal.Execute(new(Guid.NewGuid(), "/doctor"));
        var report = failed.Readiness!;
        check(report.Identity.Contains('@', StringComparison.Ordinal) &&
            report.Probes.All(row => row.ProbedAt != default) &&
            report.Probes.All(row => !row.Detail.Contains("C:\\", StringComparison.Ordinal) &&
                !row.Detail.Contains("secret", StringComparison.Ordinal) &&
                !failed.Message.Contains("C:\\", StringComparison.Ordinal)),
            "the receipt is redacted: identity and probe times appear, raw output and paths do not");
        var pipeProbe = report.Probes.Single(row => row.Target == "ui" && row.Probe == ReadinessDoctor.PipeProbe);
        if (!pipeProbe.Ready && pipeProbe.Detail.Contains("permission denied", StringComparison.OrdinalIgnoreCase))
            Console.WriteLine("SKIP doctor pipe-ready assertion: this environment denies local socket binding.");
        else
            check(report.Probes.Any(row => row.Target == "isolate" && !row.Ready &&
                    row.Probe == ReadinessDoctor.DockerProbe && row.Remediation!.Contains("rerun /doctor", StringComparison.Ordinal)) &&
                pipeProbe.Ready,
                "the isolation task reports the failed probe and retry condition while the pipe-backed task stays ready");
        check(report.Holds.Contains("isolate") && !report.Runnable.Contains("isolate") &&
            report.Runnable.Contains("ui"),
            "admission stays independent: only the failed prerequisite holds its own task");
        check(report.BlockedQualification != null && report.BlockedQualification.Contains("blocked", StringComparison.Ordinal),
            "the un-repaired probe records the blocked qualification");
        check(journal.TaskIsolationHoldReason("isolate", "sandbox-image") != null &&
            journal.TaskIsolationHoldReason("ui", null) == null,
            "the journal admission gate holds only the failed task");

        // Repeated doctors stay idempotent: no duplicate hold or discovery events.
        var eventsAfterFirst = journal.Snapshot()!.Events.Length;
        var replayed = journal.Execute(new(Guid.NewGuid(), "/doctor"));
        check(replayed.Readiness!.Holds.Contains("isolate") &&
            journal.Snapshot()!.Events.Length == eventsAfterFirst,
            "a repeated doctor does not duplicate holds or discovery events");

        // Repeating just the failed probe after capability returns releases its hold.
        journal.DoctorDockerRunner = new FakeDockerRunner(
            new GitResult(0, "24.0.7", ""),
            new GitResult(0, "linux", ""));
        var healed = journal.Execute(new(Guid.NewGuid(), "/doctor"));
        check(healed.Readiness!.Holds.Length == 0 && healed.Readiness.Runnable.Contains("isolate") &&
            healed.Readiness.BlockedQualification == null &&
            healed.Readiness.Probes.Where(row => row.Probe == ReadinessDoctor.DockerProbe)
                .All(row => row.Ready),
            "repeating the failed probe after capability returns releases its hold");
        check(journal.TaskIsolationHoldReason("isolate", "sandbox-image") == null,
            "the admission gate clears the hold through the journal");

        // Without arguments or with stray arguments the command explains itself.
        var usage = journal.Execute(new(Guid.NewGuid(), "/doctor extra"));
        check(usage.Message.Contains("Use /doctor", StringComparison.Ordinal),
            "doctor arguments are refused with the usage");
    }
}
