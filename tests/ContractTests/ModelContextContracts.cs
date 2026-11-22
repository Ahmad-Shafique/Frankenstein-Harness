using System.Text.Json;
using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

internal static class ModelContextContracts
{
    public static async Task RunAsync(string directory, Action<bool, string> check)
    {
        directory = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        dispatches = 0;
        prompt = null;
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        journal.ConfigureBudget(new(10_000, 100));

        const string goal = "Preserve the Unicode goal: 修复导出";
        const string acceptance = "Keep quoted fields intact and pass the round-trip check.";
        const string baseRevision = "c5f07a54e6ee2c4ab1a9c8f703e186d77f61a250";
        const string path = "src/Export.cs";
        const string fileText = "public static class Export { public const string Name = \"input.csv\"; }";
        const string steering = "Retain the current CSV column order.";
        var route = new ModelRoute("small-context", "planner-v1");
        var connection = new ScriptedConnection(route.ConnectionId, route.ModelId, input =>
        {
            Interlocked.Increment(ref dispatches);
            prompt = input;
            return "ready";
        }, contextWindow: 900, maxOutputTokens: 100);
        var catalog = new ModelCatalog();
        await catalog.RefreshAsync(connection);
        journal.SetCatalog([route]);
        var turns = new TrackedModelTurns(new ModelRouter(catalog, [connection]), journal,
            new ProviderRunBounds(10_000, 100), "Return one JSON array.");
        var original = JsonSerializer.Serialize(new
        {
            goal,
            task = new
            {
                id = "export",
                outcome = "Write the export",
                prerequisites = new[] { "format" },
                acceptance,
                verbosePlannerNotes = new string('x', 2_000)
            },
            baseRevision,
            files = new[] { new { path, content = fileText } },
            direction = new[] { steering },
            redundantInventory = new string('y', 2_000)
        });
        var compact = CompactJson.Serialize(new
        {
            goal,
            task = new { id = "export", outcome = "Write the export", prerequisites = new[] { "format" }, acceptance },
            baseRevision,
            files = new[] { new { path, content = fileText } },
            direction = new[] { steering }
        });

        var response = await turns.TurnAsync(route, original, "worker", "export", compactInput: _ => compact);
        var sentPrompt = prompt ?? throw new InvalidOperationException("The scripted model did not receive a prompt.");
        using var handoffDocument = JsonDocument.Parse(sentPrompt[sentPrompt.IndexOf('{')..]);
        var handoff = handoffDocument.RootElement;
        var reservedAfterDispatch = journal.Execute(new(Guid.NewGuid(), "/budget")).Budget;
        check(response.Turn.Text == "ready" && dispatches == 1 &&
            handoff.GetProperty("goal").GetString() == goal &&
            handoff.GetProperty("task").GetProperty("id").GetString() == "export" &&
            handoff.GetProperty("task").GetProperty("prerequisites")[0].GetString() == "format" &&
            handoff.GetProperty("task").GetProperty("acceptance").GetString() == acceptance &&
            handoff.GetProperty("baseRevision").GetString() == baseRevision &&
            handoff.GetProperty("files")[0].GetProperty("path").GetString() == path &&
            handoff.GetProperty("files")[0].GetProperty("content").GetString() == fileText &&
            handoff.GetProperty("direction")[0].GetString() == steering &&
            !sentPrompt.Contains("verbosePlannerNotes", StringComparison.Ordinal) &&
            !sentPrompt.Contains("redundantInventory", StringComparison.Ordinal),
            "smaller-context handoff rebuild retains goal, task, acceptance, base, file content, and steering");

        try
        {
            var tooLarge = CompactJson.Serialize(new { goal, task = new string('z', 1_100), baseRevision, path, fileText, acceptance, steering });
            await turns.TurnAsync(route, original, "worker", "export", compactInput: _ => tooLarge);
            throw new InvalidOperationException("Expected the compact handoff to exceed the advertised window.");
        }
        catch (ModelContextWindowException error)
        {
            var afterFailure = journal.Execute(new(Guid.NewGuid(), "/budget")).Budget;
            check(error.ContextWindow == 900 && error.EstimatedRequirement > error.ContextWindow &&
                dispatches == 1 && journal.Execute(new(Guid.NewGuid(), "/usage")).Usage?.Attempts == 1 &&
                reservedAfterDispatch?.Reserved == afterFailure?.Reserved,
                "oversized compact handoff stops before attempt, reservation, or provider dispatch");
        }
    }

    private static int dispatches;
    private static string? prompt;
}
