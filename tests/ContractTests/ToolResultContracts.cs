using System.Text.Json;
using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

internal static class ToolResultContracts
{
    public static async Task RunAsync(string directory, Action<bool, string> check)
    {
        directory = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        journal.ConfigureBudget(new(10_000, 100));
        using var schemaDocument = JsonDocument.Parse(
            """{"type":"object","properties":{"key":{"type":"string"}},"required":["key"],"additionalProperties":false}""");
        var route = new ModelRoute("worker-model", "worker-v1");
        var prompts = new List<string>();
        var connection = new ScriptedConnection(route.ConnectionId, route.ModelId, input =>
        {
            lock (prompts) prompts.Add(input);
            return "ready";
        }, contextWindow: 8_000, maxOutputTokens: 100);
        var catalog = new ModelCatalog();
        await catalog.RefreshAsync(connection);
        journal.SetCatalog([route]);

        var manifest = new ExtensionManifest("fixture-tools", "1.0.0", "1.0",
            [new ExtensionContribution("fixture-tools.lookup", ExtensionContributionKind.Tool, "Lookup selected value",
                "Look up one fixture value", "lookup_value", schemaDocument.RootElement.Clone())]);
        journal.SaveExtensions([new ExtensionRecord(manifest, Enabled: true, Trusted: true)]);

        var run = journal.Snapshot() ?? throw new InvalidOperationException("No coding run.");
        var pins = journal.PinExtensions(run.Id);
        var tools = new ModelToolDefinition("lookup_value", "Look up one fixture value",
            schemaDocument.RootElement.Clone());
        var attempt = journal.BeginBoundAttempt(route, "worker", "lookup", tools: [tools]);
        journal.MarkInvoked(attempt.Id);
        var call = new ModelToolCall("call-1", "lookup_value", "{\"key\":\"alpha\"}");
        journal.FinishAttempt(attempt.Id, AttemptOutcome.Succeeded,
            new ModelTurn("", "request-1", ToolCalls: [call]));
        var staged = journal.StageExtensionToolCalls(attempt.Id,
            [new ExtensionToolIntentBinding("fixture-tools", "1.0.0", "fixture-tools.lookup", "lookup_value", call)]);
        journal.Execute(new(Guid.NewGuid(), $"/approve {staged[0].Id:D}"));
        journal.RecordToolActionResult(staged[0].Id, "{\"value\":\"alpha\"}", null);

        var turns = new TrackedModelTurns(new ModelRouter(catalog, [connection]), journal);
        var first = await turns.TurnAsync(route, "Continue with the looked-up value.", "worker", "lookup");
        var firstPrompt = prompts[0];
        check(first.Turn.Text == "ready" &&
            firstPrompt.Contains("[resolved tool results]", StringComparison.Ordinal) &&
            firstPrompt.Contains("call-1", StringComparison.Ordinal) &&
            firstPrompt.Contains("lookup_value", StringComparison.Ordinal) &&
            firstPrompt.Contains("{\"value\":\"alpha\"}", StringComparison.Ordinal) &&
            firstPrompt.Contains("Continue with the looked-up value", StringComparison.Ordinal),
            "the next turn for the binding target carries the resolved tool results to the model");

        await turns.TurnAsync(route, "Anything else?", "worker", "lookup");
        check(prompts.Count == 2 && !prompts[1].Contains("[resolved tool results]", StringComparison.Ordinal),
            "tool results are delivered once and not repeated on later turns");

        var reopened = new FixtureJournal(directory, coding: true);
        reopened.SetCatalog([route]);
        var reopenedTurns = new TrackedModelTurns(new ModelRouter(catalog, [connection]), reopened);
        await reopenedTurns.TurnAsync(route, "Final check.", "worker", "lookup");
        check(prompts.Count == 3 && !prompts[2].Contains("[resolved tool results]", StringComparison.Ordinal),
            "delivered results are not re-delivered after a journal reopen");
    }
}
