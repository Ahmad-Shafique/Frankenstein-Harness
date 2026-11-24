using Harness.Core;
using Harness.Infrastructure;

internal static class IsolationContracts
{
    public static void Run(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        var model = new ModelRoute("fixture", "model");
        journal.SetCatalog([model]);

        journal.SetTaskIsolation("task:guarded", IsolationRequirement.Required);
        var held = false;
        try { BeginSucceededAttempt(journal, model, "guarded"); }
        catch (InvalidOperationException error) when (error.Message.Contains("Task held", StringComparison.Ordinal))
        { held = true; }
        check(held && journal.Snapshot()!.Events.Any(item => item.Kind == "Task held" &&
                item.Text.Contains("none discovered", StringComparison.Ordinal) && item.Target == "task:guarded"),
            "a required-isolation task is held with a stated reason before any backend is discovered");

        journal.RecordSandboxBackend(new SandboxBackend("docker", false, ["docker engine not reachable"]));
        var stillHeld = false;
        try { BeginSucceededAttempt(journal, model, "guarded"); }
        catch (InvalidOperationException error) when (error.Message.Contains("docker engine not reachable", StringComparison.Ordinal))
        { stillHeld = true; }
        check(stillHeld,
            "a discovered backend with missing prerequisites keeps the task held and names them");

        journal.RecordSandboxBackend(new SandboxBackend("docker", true, []));
        var released = BeginSucceededAttempt(journal, model, "guarded");
        check(released.BindingTarget == "task:guarded" &&
            journal.Snapshot()!.Events.Last(item => item.Kind == "Task held").Text != null,
            "an available discovered backend releases the held task for dispatch");

        journal.RecordSandboxBackend(new SandboxBackend("docker", false, ["engine stopped"]));
        journal.SetTaskIsolation("task:optional", IsolationRequirement.Optional);
        var optional = BeginSucceededAttempt(journal, model, "optional");
        check(optional.BindingTarget == "task:optional",
            "an optional-isolation task proceeds without a backend");

        journal.SetTaskIsolation("task:guarded", IsolationRequirement.None);
        var unguarded = BeginSucceededAttempt(journal, model, "guarded");
        check(unguarded.BindingTarget == "task:guarded",
            "clearing the requirement releases a task even with no available backend");

        var reopened = new FixtureJournal(directory, coding: true);
        reopened.SetCatalog([model]);
        reopened.SetTaskIsolation("task:guarded", IsolationRequirement.Required);
        var reopenedHeld = false;
        try { BeginSucceededAttempt(reopened, model, "guarded"); }
        catch (InvalidOperationException error) when (error.Message.Contains("Task held", StringComparison.Ordinal))
        { reopenedHeld = true; }
        check(reopenedHeld && reopened.SandboxBackends().Single(backend => backend.Id == "docker").Id == "docker",
            "isolation requirements and discovered backends persist across reopen");
    }

    private static ModelAttempt BeginSucceededAttempt(FixtureJournal journal, ModelRoute model, string task)
    {
        var attempt = journal.BeginBoundAttempt(model, "worker", task);
        journal.MarkInvoked(attempt.Id);
        journal.FinishAttempt(attempt.Id, AttemptOutcome.Succeeded, new("fixture", $"request-{task}", null));
        return attempt;
    }
}
