using System.Text.Json;
using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

internal static class ArtifactContracts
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

        const string failure = "Export failed: row 412 malformed after the 2026-11-24 schema change.";
        const string pendingCorrection = "Keep the public CSV format compatible.";
        var original = JsonSerializer.Serialize(new
        {
            failure,
            pendingCorrection,
            buildLog = new string('L', 2_000)
        });
        var compact = JsonSerializer.Serialize(new { failure, pendingCorrection });
        var response = await turns.TurnAsync(route, original, "worker", "export", compactInput: _ => compact);
        var sentPrompt = prompt ?? throw new InvalidOperationException("The scripted model did not receive a prompt.");

        var expectedBytes = System.Text.Encoding.UTF8.GetByteCount(original);
        var expectedSha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(original)));
        var listed = journal.Execute(new(Guid.NewGuid(), "/artifacts"));
        var artifact = listed.Artifacts?.SingleOrDefault();
        check(response.Turn.Text == "ready" && artifact != null &&
            artifact.Name == "compacted-input" && artifact.Bytes == expectedBytes && artifact.Sha256 == expectedSha &&
            sentPrompt.Contains("full input preserved as artifact", StringComparison.Ordinal) &&
            !sentPrompt.Contains("buildLog", StringComparison.Ordinal) &&
            sentPrompt.Contains(failure, StringComparison.Ordinal) &&
            sentPrompt.Contains(pendingCorrection, StringComparison.Ordinal),
            "a compacted handoff keeps the complete input as one referenced artifact and sends only the excerpt plus its reference");

        var loaded = journal.LoadArtifact(artifact!.Id);
        check(loaded == original, "the referenced artifact retrieves the complete original input byte for byte");

        var fitting = JsonSerializer.Serialize(new { failure });
        var before = listed.Artifacts!.Length;
        await turns.TurnAsync(route, fitting, "worker", "export");
        check(dispatches == 2 && journal.Execute(new(Guid.NewGuid(), "/artifacts")).Artifacts!.Length == before,
            "a handoff that fits its window saves no artifact");

        var reopened = new FixtureJournal(directory, coding: true);
        reopened.SetCatalog([route]);
        var reopenedListed = reopened.Execute(new(Guid.NewGuid(), "/artifacts"));
        var reopenedArtifact = reopenedListed.Artifacts?.SingleOrDefault();
        check(reopenedArtifact != null && reopenedArtifact.Id == artifact.Id &&
            reopened.LoadArtifact(reopenedArtifact.Id) == original,
            "the artifact reference and its complete content survive a journal reopen");

        // A provider that does not report cache metadata displays unknown rather than unavailable.
        var unknownCache = new UsageSummary(1, 1, 0, 0, 0, 0, 120, 40, ["scripted"]);
        check(UsageText.Detailed(unknownCache).Contains("cache hits in input unknown", StringComparison.Ordinal) &&
            UsageText.Detailed(unknownCache).Contains("cache misses in input unknown", StringComparison.Ordinal),
            "a provider with unknown cache metadata displays unknown");

        // Switch a task with a very large build log to a smaller model mid-task: the next turn compacts
        // against the new target's window, keeps the failure and the pending user correction, and the
        // original log stays retrievable as the referenced artifact.
        var switchDirectory = Path.Combine(directory, "switch", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(switchDirectory);
        var switchJournal = new FixtureJournal(switchDirectory, coding: true);
        switchJournal.StartCoding();
        switchJournal.ConfigureBudget(new(10_000, 100));
        switchJournal.SavePlan([new PlannedTask("export", "Write the export", [], "Export preserves the quoted public CSV format.")]);
        var largeRoute = new ModelRoute("large-context", "worker-v1");
        var largeConnection = new ScriptedConnection(largeRoute.ConnectionId, largeRoute.ModelId, input =>
        {
            Interlocked.Increment(ref dispatches);
            prompt = input;
            return "ready";
        }, contextWindow: 8_000, maxOutputTokens: 100);
        await catalog.RefreshAsync(largeConnection);
        switchJournal.SetCatalog([route, largeRoute]);
        var switchRouter = new ModelRouter(catalog, [largeConnection, connection]);
        var switchTurns = new TrackedModelTurns(switchRouter, switchJournal,
            new ProviderRunBounds(10_000, 100), "Return one JSON array.");
        var (largeActual, _) = await switchTurns.TurnAsync(largeRoute, original, "worker", "export");
        check(largeActual == largeRoute && prompt!.Contains("buildLog", StringComparison.Ordinal) &&
            (switchJournal.Execute(new(Guid.NewGuid(), "/artifacts")).Artifacts ?? []).Length == 0,
            "the large-window turn carries the full build log without compaction");
        check(switchJournal.Execute(new(Guid.NewGuid(), "/model task:export small-context/planner-v1")).Message.Contains("queued", StringComparison.Ordinal),
            "the task switches to the smaller model for its next turn");
        var (_, smallTurn) = await switchTurns.TurnAsync(largeRoute, original, "worker", "export", compactInput: _ => compact);
        var switchedArtifact = (switchJournal.Execute(new(Guid.NewGuid(), "/artifacts")).Artifacts ?? []).SingleOrDefault();
        check(smallTurn.Text == "ready" && switchedArtifact != null &&
            switchedArtifact.Sha256 == expectedSha && prompt!.Contains("full input preserved as artifact", StringComparison.Ordinal) &&
            !prompt.Contains("buildLog", StringComparison.Ordinal) &&
            prompt.Contains(failure, StringComparison.Ordinal) &&
            prompt.Contains(pendingCorrection, StringComparison.Ordinal),
            "the next turn on the smaller model fits, retains the failure and correction, and drops the raw log");
        check(switchJournal.LoadArtifact(switchedArtifact!.Id) == original,
            "the original log stays retrievable after the model switch");
    }

    private static int dispatches;
    private static string? prompt;
}
