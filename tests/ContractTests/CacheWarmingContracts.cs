using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

internal static class CacheWarmingContracts
{
    public static async Task RunAsync(string directory, Action<bool, string> check)
    {
        directory = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        journal.ConfigureBudget(new(10_000, 100));
        var route = new ModelRoute("warm-provider", "warm-v1");
        var connection = new ScriptedConnection(route.ConnectionId, route.ModelId, _ => "warm",
            usage: new TokenUsage(30, 10, "scripted"), contextWindow: 2_000, maxOutputTokens: 100);
        var catalog = new ModelCatalog();
        await catalog.RefreshAsync(connection);
        journal.SetCatalog([route]);

        // Provider-aware: an undiscovered provider cannot be opted in.
        var unknownRefused = false;
        try { journal.SetCacheWarming("absent-provider", true); }
        catch (InvalidOperationException error) when (error.Message.Contains("not configured", StringComparison.Ordinal))
        { unknownRefused = true; }
        check(unknownRefused && !journal.CacheWarmingEnabled("absent-provider"),
            "cache warming is provider-aware and refuses an undiscovered provider");

        // Opt-in: the gate stays closed until a provider is opted in.
        check(!journal.CacheWarmingEnabled(route.ConnectionId),
            "cache warming stays off until a provider is opted in");
        journal.SetCacheWarming(route.ConnectionId, true);
        check(journal.CacheWarmingEnabled(route.ConnectionId),
            "an opted-in provider enables cache warming");

        // Metered: the warm request runs as a tracked attempt whose usage lands in the ledger.
        var router = new ModelRouter(catalog, [connection]);
        var (_, warmTurn) = await new TrackedModelTurns(router, journal, new ProviderRunBounds(10_000, 100))
            .TurnAsync(route, "warm the prompt cache", "warmer", null, operation: $"cache warm {route.ConnectionId}");
        var usage = journal.Execute(new(Guid.NewGuid(), "/usage")).Usage;
        check(warmTurn.Text == "warm" && usage is { Attempts: 1 } && usage.KnownTotal == 40,
            "an opted-in provider warms once through a metered tracked turn");

        // Opt-out closes the gate; the opt-in state survives journal reopen.
        journal.SetCacheWarming(route.ConnectionId, false);
        check(!journal.CacheWarmingEnabled(route.ConnectionId),
            "opting out closes the warming gate");
        var reopened = new FixtureJournal(directory, coding: true);
        check(!reopened.CacheWarmingEnabled(route.ConnectionId),
            "the warming opt-in state survives reopen");

        var otherRoute = new ModelRoute("warm-two", "warm-v2");
        var otherConnection = new ScriptedConnection(otherRoute.ConnectionId, otherRoute.ModelId, _ => "warm",
            contextWindow: 2_000, maxOutputTokens: 100);
        await catalog.RefreshAsync(otherConnection);
        journal.SetCatalog([route, otherRoute]);
        journal.SetCacheWarming(otherRoute.ConnectionId, true);
        var reopenedAgain = new FixtureJournal(directory, coding: true);
        check(reopenedAgain.CacheWarmingEnabled(otherRoute.ConnectionId) &&
            !reopenedAgain.CacheWarmingEnabled(route.ConnectionId),
            "a per-provider opt-in survives journal reopen");
    }
}
