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

        VerifyModelComparison(Path.Combine(directory, "comparison"), check);
    }

    private static void VerifyModelComparison(string directory, Action<bool, string> check)
    {
        Directory.CreateDirectory(directory);
        var repo = Path.Combine(directory, "repo");
        Directory.CreateDirectory(repo);
        RunGit(repo, "init", "-b", "main");
        RunGit(repo, "config", "user.name", "Harness Test");
        RunGit(repo, "config", "user.email", "test@example.invalid");
        File.WriteAllText(Path.Combine(repo, "people.csv"), "id,name\n1,Ada\n");
        RunGit(repo, "add", "people.csv");
        RunGit(repo, "commit", "-m", "Seed comparison baseline");
        var baseCommit = RunGit(repo, "rev-parse", "HEAD").Trim();

        var routeA = new ModelRoute("route-a", "fast-v1");
        var routeB = new ModelRoute("route-b", "priced-v2");
        var observedWorktrees = new List<string>();
        var spec = new ComparisonSpec(
            Name: "csv-worker-eval",
            VariableUnderTest: "worker",
            BaselineCommit: baseCommit,
            FixturePath: repo,
            AcceptanceCheck: "people.csv valid",
            CandidateRoutes: [routeA, routeB],
            TrialsPerRoute: 3,
            TotalTokenBudgetCap: 2500);

        // Route A: 1 accepted (priced), 1 failed (fast failure), 1 stopped by budget cap -> denominator MUST be 2 (50%), not 100%!
        // Route B: 1 accepted with unknown price, 1 failed -> cost/accepted MUST report unknown!
        var report = ModelComparisonRunner.Run(spec, Path.Combine(directory, "scratch"), reserveTokensPerTrial: 600,
            (route, trialIndex, worktree) =>
            {
                observedWorktrees.Add(worktree);
                var head = RunGit(worktree, "rev-parse", "HEAD").Trim();
                if (head != baseCommit) throw new InvalidOperationException("Worktree did not start at pinned baseline.");
                if (route == routeA)
                {
                    var ok = trialIndex == 1;
                    return new ModelComparisonRunner.TrialOutcome(ok, ok ? 200 : 40, ok ? 0 : 2, ok ? 0 : 1, 600,
                        0.012m, "USD", "configured-price", ok ? null : "fast failure");
                }
                else
                {
                    var ok = trialIndex == 1;
                    return new ModelComparisonRunner.TrialOutcome(ok, 180, 1, 0, 600,
                        null, null, "unknown", ok ? null : "unpriced failure");
                }
            });

        var sumA = report.Summaries.Single(s => s.Route == routeA);
        var sumB = report.Summaries.Single(s => s.Route == routeB);
        check(observedWorktrees.Distinct(StringComparer.OrdinalIgnoreCase).Count() == observedWorktrees.Count &&
              report.StoppedByBudgetCap && report.BudgetCapRespected && report.TotalTokensSpent == 2400 &&
              sumA.SampleSize == 2 && sumA.AcceptedCount == 1 && sumA.FailedCount == 1 && Math.Abs(sumA.AcceptanceRate - 0.5) < 0.001 &&
              sumA.TotalRetries == 2 && sumA.TotalHumanInterventions == 1 && sumA.CostPerAcceptedDisplay.Contains("0.0240 USD", StringComparison.Ordinal) &&
              sumB.HasUnknownPrices && sumB.CostPerAcceptedDisplay.Contains("unknown", StringComparison.Ordinal),
            "controlled comparison isolates worktrees, caps total spend, includes failures in denominator, and marks unknown prices");

        // Zero accepted trials: neither route can win, no divide-by-zero, fast failure cannot win!
        var zeroSpec = spec with { Name = "all-failed", TrialsPerRoute = 1, TotalTokenBudgetCap = 2000 };
        var zeroReport = ModelComparisonRunner.Run(zeroSpec, Path.Combine(directory, "scratch-zero"), reserveTokensPerTrial: 400,
            (_, _, _) => new ModelComparisonRunner.TrialOutcome(false, 25, 1, 0, 400, 0.005m, "USD", "configured-price", "failed check"));
        check(zeroReport.Leader.Contains("zero accepted", StringComparison.Ordinal) &&
              zeroReport.Summaries.All(s => s.AcceptedCount == 0 && s.CostPerAcceptedDisplay.Contains("N/A (0 accepted)", StringComparison.Ordinal)),
            "zero accepted trials report N/A cost per accepted and prevent a fast failed run from winning");

        // The fabricated fixture path must be opt-in and visibly labelled as a simulation.
        var journalDir = Path.Combine(directory, "journal");
        var journal = new FixtureJournal(journalDir, coding: true);
        journal.SetCatalog([routeA, routeB]);
        journal.Execute(new(Guid.NewGuid(), "", SelectProject: new(repo, "HEAD")), new ProjectContext(repo, baseCommit, false));
        var priorFixtureCompareFlag = Environment.GetEnvironmentVariable("HARNESS_FIXTURE_COMPARE");
        try
        {
            Environment.SetEnvironmentVariable("HARNESS_FIXTURE_COMPARE", null);
            var productionCompare = journal.Execute(new(Guid.NewGuid(),
                $"/compare {routeA.ConnectionId}/{routeA.ModelId} {routeB.ConnectionId}/{routeB.ModelId} 2 2500"));
            check(productionCompare.Comparison == null &&
                  productionCompare.Message.Contains("live comparison is unavailable", StringComparison.OrdinalIgnoreCase),
                "production /compare does not run or expose fabricated fixture metrics");

            Environment.SetEnvironmentVariable("HARNESS_FIXTURE_COMPARE", "1");
            var compareReply = journal.Execute(new(Guid.NewGuid(),
                $"/compare-fixture {routeA.ConnectionId}/{routeA.ModelId} {routeB.ConnectionId}/{routeB.ModelId} 2 2500"));
            var reopened = new FixtureJournal(journalDir, coding: true);
            var inspectReply = reopened.Execute(new(Guid.NewGuid(), "/compare"));
            check(compareReply.Comparison != null && inspectReply.Comparison != null &&
                  inspectReply.Comparison.Id == compareReply.Comparison.Id &&
                  compareReply.Message.StartsWith("SIMULATED", StringComparison.Ordinal) &&
                  inspectReply.Message.StartsWith("SIMULATED", StringComparison.Ordinal) &&
                  inspectReply.Message.Contains("cost/accepted", StringComparison.Ordinal),
                "/compare-fixture runs only with its test flag and persists an explicitly SIMULATED report across reopen");
        }
        finally
        {
            Environment.SetEnvironmentVariable("HARNESS_FIXTURE_COMPARE", priorFixtureCompareFlag);
        }
    }

    private static string RunGit(string directory, params string[] args)
    {
        var info = new System.Diagnostics.ProcessStartInfo("git")
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = System.Diagnostics.Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new IOException($"git failed: {process.StandardError.ReadToEnd()}");
        return output;
    }
}
