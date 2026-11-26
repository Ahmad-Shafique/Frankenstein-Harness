using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

internal static class ProviderReconnectionContracts
{
    public static async Task RunAsync(string directory, Action<bool, string> check)
    {
        directory = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        journal.ConfigureBudget(new(10_000, 100));
        journal.SavePlan([new PlannedTask("export", "Write the export", [], "Export preserves the quoted public CSV format.")]);
        var route = new ModelRoute("flaky-provider", "flaky-v1");
        journal.SetCatalog([route]);
        var failNextTurn = true;
        var connection = new ScriptedConnection(route.ConnectionId, route.ModelId, _ =>
        {
            if (Volatile.Read(ref failNextTurn)) throw new ProviderFailure(ProviderFailureKind.Temporary);
            return "id,name";
        }, contextWindow: 2_000, maxOutputTokens: 100);
        var catalog = new ModelCatalog();
        await catalog.RefreshAsync(connection);
        var router = new ModelRouter(catalog, [connection]);
        var turns = new TrackedModelTurns(router, journal, new ProviderRunBounds(10_000, 100));

        var failed = false;
        try { _ = await turns.TurnAsync(route, "produce the export", "worker", "export"); }
        catch (ProviderFailure failure) when (failure.Kind == ProviderFailureKind.Temporary)
        { failed = true; }
        check(failed && journal.Execute(new(Guid.NewGuid(), "/usage")).Usage is { Unresolved: 1 },
            "a disconnected provider leaves its dispatch unresolved");
        check(journal.Snapshot()!.Events.Count(item => item.Kind == "Provider disconnected") == 1 &&
            journal.Snapshot()!.Events.Any(item => item.Text.Contains("/provider refresh flaky-provider", StringComparison.Ordinal)),
            "a disconnected provider prompts for reconnection");

        var heldRefused = false;
        try { journal.BeginBoundAttempt(route, "worker", "export"); }
        catch (InvalidOperationException error) when (error.Message.Contains("Provider disconnected", StringComparison.Ordinal))
        { heldRefused = true; }
        check(heldRefused,
            "the disconnected provider's target waits for reconnection");

        journal.MarkProviderReconnected(route.ConnectionId);
        journal.MarkProviderReconnected(route.ConnectionId);
        check(journal.Snapshot()!.Events.Count(item => item.Kind == "Provider reconnected") == 1,
            "reconnection releases the hold exactly once");

        Volatile.Write(ref failNextTurn, false);
        var (_, resumedTurn) = await turns.TurnAsync(route, "produce the export", "worker", "export");
        check(resumedTurn.Text == "id,name" && journal.Execute(new(Guid.NewGuid(), "/usage")).Usage is { Attempts: 2, Unresolved: 1 },
            "the eligible task resumes once after reconnection");

        var reopened = new FixtureJournal(directory, coding: true);
        check(reopened.Snapshot()!.Events.Count(item => item.Kind is "Provider disconnected" or "Provider reconnected") == 2,
            "the reconnection history survives reopen");
    }
}
