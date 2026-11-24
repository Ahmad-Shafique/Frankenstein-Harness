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
    }
}
