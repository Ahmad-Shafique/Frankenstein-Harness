using Harness.Core;
using Harness.Infrastructure;

internal static class WorkflowContracts
{
    public static void Run(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory);
        var routes = new ModelRoute("fixture-a", "model-a");
        var reviewer = new ModelRoute("fixture-b", "model-b");
        journal.SetCatalog([routes, reviewer]);
        var tasks = new PlannedTask[]
        {
            new("export", "Write the export", [], "Export preserves the quoted public CSV format."),
            new("import", "Read the export", ["export"], "Import reads the exported file without changes.")
        };
        var budget = new TokenBudget(1_000, 250);

        var saved = journal.SaveWorkflow("csv-roundtrip", tasks, budget, planner: routes, worker: routes, reviewer: reviewer);
        var again = journal.SaveWorkflow("csv-roundtrip", tasks, budget, planner: routes, worker: routes, reviewer: reviewer);
        check(saved.Version == 1 && again.Version == 1 && again.ContentHash == saved.ContentHash,
            "saving identical workflow content is idempotent at its version");

        var revised = journal.SaveWorkflow("csv-roundtrip",
            [.. tasks, new PlannedTask("roundtrip", "Round-trip the file", ["export", "import"], "The round trip is byte-identical.")],
            new TokenBudget(2_000, 400), planner: routes, worker: routes, reviewer: reviewer);
        check(revised.Version == 2 && revised.ContentHash != saved.ContentHash && revised.Budget.Limit == 2_000,
            "changed workflow content saves a new version");

        var preview = journal.Execute(new(Guid.NewGuid(), "/workflows"));
        check(preview.Message.Contains("csv-roundtrip v1", StringComparison.Ordinal) &&
            preview.Message.Contains("csv-roundtrip v2", StringComparison.Ordinal) &&
            preview.Message.Contains("budget 2000/400", StringComparison.Ordinal) &&
            preview.Message.Contains("reviewer fixture-b/model-b", StringComparison.Ordinal),
            "the workflow listing previews tasks, budget, and role bindings before replay");

        var started = journal.StartWorkflow("csv-roundtrip");
        var budgetShown = journal.Execute(new(Guid.NewGuid(), "/budget")).Budget;
        check(started.Goal.Contains("csv-roundtrip v2", StringComparison.Ordinal) &&
            journal.SavedPlan() is { Length: 3 } && budgetShown?.Limit == 2_000,
            "starting a workflow begins a fresh run with its plan and its own budget");

        var activeRefused = false;
        try { journal.StartWorkflow("csv-roundtrip"); }
        catch (InvalidOperationException error) when (error.Message.Contains("active run", StringComparison.Ordinal))
        { activeRefused = true; }
        check(activeRefused, "a workflow cannot replace an active run");

        journal.RecordCodingEvent("completed", terminal: true);
        var firstRunId = started.Id;
        var replayed = journal.StartWorkflow("csv-roundtrip");
        var replayBudget = journal.Execute(new(Guid.NewGuid(), "/budget")).Budget;
        check(replayed.Id != firstRunId && replayBudget?.Limit == 2_000 &&
            journal.Execute(new(Guid.NewGuid(), "/usage")).Usage?.Attempts == 0,
            "a workflow replay starts a fresh run with its own updated budget and scoped attempts");

        var unknown = false;
        try { journal.StartWorkflow("no-such-workflow"); }
        catch (InvalidOperationException error) when (error.Message.Contains("No saved workflow", StringComparison.Ordinal))
        { unknown = true; }
        check(unknown, "an unknown workflow name is refused");

        var reopened = new FixtureJournal(directory);
        var reopenedListed = reopened.Execute(new(Guid.NewGuid(), "/workflows"));
        check(reopenedListed.Message.Contains("csv-roundtrip v2", StringComparison.Ordinal),
            "workflow definitions and their versions survive a journal reopen");

        // Replay the same workflow definition on another repository with another worker model; the
        // original run's artifacts stay attributable to that original run.
        var crossDirectory = Path.Combine(directory, "cross", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(crossDirectory);
        var repoOne = Path.Combine(crossDirectory, "repo-one");
        var repoTwo = Path.Combine(crossDirectory, "repo-two");
        Directory.CreateDirectory(repoOne);
        Directory.CreateDirectory(repoTwo);
        var firstProject = new ProjectContext(repoOne, new string('1', 40), false);
        var secondProject = new ProjectContext(repoTwo, new string('2', 40), false);
        var cross = new FixtureJournal(crossDirectory);
        cross.SetCatalog([routes, reviewer]);
        cross.Execute(new(Guid.NewGuid(), "", new ProjectSelection(firstProject.Root, firstProject.BaseCommit)), firstProject);
        _ = cross.SaveWorkflow("csv-roundtrip", tasks, budget, worker: routes);
        var original = cross.StartWorkflow("csv-roundtrip");
        var originalAttempt = cross.BeginBoundAttempt(routes, "worker", null);
        cross.MarkInvoked(originalAttempt.Id);
        cross.FinishAttempt(originalAttempt.Id, AttemptOutcome.Succeeded, new("done", "request-original", null));
        var originalArtifact = cross.SaveArtifact("build-log", "original run build log", "owned by the original run");
        cross.RecordCodingEvent("completed", terminal: true);
        check(original.Project?.Root == repoOne && originalAttempt.Route == routes &&
            originalArtifact.RunId == original.Id,
            "the original run executes on its repository with the saved worker model and owns its artifacts");

        _ = cross.SaveWorkflow("csv-roundtrip", tasks, new TokenBudget(2_000, 400), worker: reviewer);
        cross.Execute(new(Guid.NewGuid(), "", new ProjectSelection(secondProject.Root, secondProject.BaseCommit)), secondProject);
        var crossReplay = cross.StartWorkflow("csv-roundtrip");
        var replayAttempt = cross.BeginBoundAttempt(routes, "worker", null);
        cross.MarkInvoked(replayAttempt.Id);
        cross.FinishAttempt(replayAttempt.Id, AttemptOutcome.Succeeded, new("done", "request-replay", null));
        check(crossReplay.Id != original.Id && crossReplay.Project?.Root == repoTwo &&
            replayAttempt.Route == reviewer,
            "a workflow replay runs on the selected repository with the definition's other worker model");

        check((cross.Execute(new(Guid.NewGuid(), "/artifacts")).Artifacts ?? []).Length == 0 &&
            cross.LoadArtifact(originalArtifact.Id) == "original run build log" &&
            originalArtifact.RunId == original.Id,
            "earlier artifacts stay attributable to the original run after the replay");

        // Scheduled occurrences: one firing starts one fresh run; a restart across the firing duplicates
        // nothing; a missing worker credential shows a visible blocked state under the missed-run policy.
        cross.RecordCodingEvent("completed", terminal: true);
        var due = DateTimeOffset.UtcNow;
        var scheduleOk = cross.ScheduleWorkflow("csv-roundtrip", due, "hold");
        cross.FireDueSchedules(due.AddSeconds(1));
        var fired = cross.SchedulesSnapshot().Single(item => item.Id == scheduleOk.Id);
        var firedRunId = cross.Snapshot()!.Id;
        check(fired.Status == "fired" && fired.RunId == firedRunId && fired.FiredAt != null,
            "a scheduled occurrence starts one fresh run with its own authority");

        var credRoute = new ModelRoute("cred-provider", "model-x");
        _ = cross.SaveWorkflow("csv-roundtrip-cred", tasks, budget, worker: credRoute);
        cross.SaveProvider(Guid.NewGuid(), new ProviderConnection(credRoute.ConnectionId, "cross-credential"));
        var credSchedule = cross.ScheduleWorkflow("csv-roundtrip-cred", due, "hold");
        // A due occurrence waits while a run is active, then fires once the coordinator finishes it.
        cross.FireDueSchedules(due.AddSeconds(2));
        check(cross.SchedulesSnapshot().Single(item => item.Id == credSchedule.Id).Status == "scheduled",
            "a due occurrence waits while a run is active");
        cross.RecordCodingEvent("completed", terminal: true);
        cross.FireDueSchedules(due.AddSeconds(2));
        var credFired = cross.SchedulesSnapshot().Single(item => item.Id == credSchedule.Id);
        check(credFired.Status == "fired",
            "a workflow on a credentialed provider fires once the previous run finishes");

        cross.FireDueSchedules(due.AddSeconds(3));
        var refired = cross.SchedulesSnapshot().Single(item => item.Id == scheduleOk.Id);
        check(refired.Status == "fired" && refired.RunId == firedRunId &&
            cross.Snapshot()!.Id == credFired.RunId,
            "restarting across scheduled firings still shows one occurrence and one run per schedule");

        _ = cross.SaveWorkflow("csv-roundtrip-no-cred", tasks, budget, worker: new ModelRoute("missing-provider", "model-z"));
        var held = cross.ScheduleWorkflow("csv-roundtrip-no-cred", due, "hold");
        var skipped = cross.ScheduleWorkflow("csv-roundtrip-no-cred", due, "skip");
        cross.FireDueSchedules(due.AddSeconds(4));
        var heldState = cross.SchedulesSnapshot().Single(item => item.Id == held.Id);
        var skippedState = cross.SchedulesSnapshot().Single(item => item.Id == skipped.Id);
        check(heldState.Status == "blocked" &&
            heldState.Detail!.Contains("credential unavailable for missing-provider", StringComparison.Ordinal) &&
            skippedState.Status == "missed" && cross.Snapshot()!.Id == credFired.RunId,
            "a missing worker credential is visibly blocked under hold and missed under skip");

        var future = cross.ScheduleWorkflow("csv-roundtrip", due.AddMinutes(5), "hold");
        cross.CancelSchedule(future.Id);
        cross.FireDueSchedules(due.AddSeconds(5));
        check(cross.SchedulesSnapshot().Single(item => item.Id == future.Id).Status == "cancelled" &&
            cross.Snapshot()!.Id == credFired.RunId,
            "a cancelled occurrence does not fire");

        var badPolicy = false;
        try { cross.ScheduleWorkflow("csv-roundtrip", due, "whenever"); }
        catch (InvalidOperationException error) when (error.Message.Contains("missed-run policy", StringComparison.Ordinal))
        { badPolicy = true; }
        check(badPolicy, "a schedule needs an explicit missed-run policy");
    }
}
