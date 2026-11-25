using System.Text.Json;
using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

internal static class GoalJudgeContracts
{
    public static async Task RunAsync(string directory, Action<bool, string> check)
    {
        directory = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        journal.ConfigureBudget(new(10_000, 100));
        const string exportCriterion = "Export preserves the quoted public CSV format.";
        const string importCriterion = "Import reads the exported file without changes.";
        journal.SavePlan(
        [
            new PlannedTask("export", "Write the export", [], exportCriterion),
            new PlannedTask("import", "Read the export", ["export"], importCriterion)
        ]);
        journal.ArmGoalReview();
        var candidate = new string('c', 40);
        journal.RecordIntegrationIntent(new("refs/heads/harness/integration", new string('b', 40), candidate, directory));

        var route = new ModelRoute("judge-model", "judge-v1");
        var responses = new List<string>
        {
            JsonSerializer.Serialize(new
            {
                verdict = "complete",
                reason = "looks done",
                nextAction = "publish",
                citations = new[] { new { criterion = exportCriterion, evidence = "round-trip check passed" } }
            }),
            JsonSerializer.Serialize(new
            {
                verdict = "complete",
                reason = "all criteria evidenced",
                nextAction = "publish",
                citations = new[]
                {
                    new { criterion = exportCriterion, evidence = "round-trip check passed" },
                    new { criterion = importCriterion, evidence = "import diff verified on the candidate" }
                }
            })
        };
        var connection = new ScriptedConnection(route.ConnectionId, route.ModelId, _ =>
        {
            lock (responses)
            {
                var response = responses[0];
                responses.RemoveAt(0);
                return response;
            }
        }, contextWindow: 2_000, maxOutputTokens: 100);
        var catalog = new ModelCatalog();
        await catalog.RefreshAsync(connection);
        journal.SetCatalog([route]);
        var judge = new GoalJudge(new ModelRouter(catalog, [connection]), journal, route,
            new ProviderRunBounds(10_000, 100));

        var first = await judge.ReviewAsync(candidate);
        check(!first.Accepted && first.Verdict == "continue" && first.UnmetCriteria.Contains(importCriterion) &&
            first.ReopenedTasks.Contains("import"),
            "the judge's incomplete complete verdict is refused and reopens its task");

        var publicationRefused = false;
        try { journal.MarkIntegrationPublished(candidate); }
        catch (InvalidOperationException error) when (error.Message.Contains("accepted goal review", StringComparison.Ordinal))
        { publicationRefused = true; }
        check(publicationRefused,
            "final publication is refused before an accepted judge verdict");

        var second = await judge.ReviewAsync(candidate);
        check(second.Accepted && second.Verdict == "complete" && second.ReviewedCommit == candidate,
            "the judge accepts once the evidence covers every criterion");

        journal.MarkIntegrationPublished(candidate);
        check(journal.IntegrationCheckpoint().Published &&
            journal.Snapshot()!.Events.Count(entry => entry.Kind == "Integration published") == 1,
            "the accepted verdict opens final publication exactly once");

        check(journal.Execute(new(Guid.NewGuid(), "/usage")).Usage?.Attempts == 2,
            "judge calls are tracked attempts against the run budget");

        // The judge is admitted through the same budget boundary as any worker attempt: a tight journal
        // refuses the judge turn before any attempt or provider dispatch.
        var tightDirectory = Path.Combine(directory, "tight-budget", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tightDirectory);
        var tight = new FixtureJournal(tightDirectory, coding: true);
        tight.StartCoding();
        tight.ArmGoalReview();
        tight.SavePlan([new PlannedTask("export", "Write the export", [], exportCriterion)]);
        tight.ConfigureBudget(new(10, 1));
        tight.SetCatalog([route]);
        var tightCandidate = new string('e', 40);
        tight.RecordIntegrationIntent(new("refs/heads/harness/integration", new string('d', 40), tightCandidate, tightDirectory));
        var tightJudge = new GoalJudge(new ModelRouter(catalog, [connection]), tight, route, new ProviderRunBounds(10_000, 100));
        var budgetRefused = false;
        try { _ = await tightJudge.ReviewAsync(tightCandidate); }
        catch (TokenBudgetExceededException)
        { budgetRefused = true; }
        check(budgetRefused && tight.Execute(new(Guid.NewGuid(), "/usage")).Usage?.Attempts == 0,
            "a judge call is refused like any attempt when the run budget is exhausted");
    }
}
