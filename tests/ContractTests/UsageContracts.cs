using Harness.Core;
using Harness.Infrastructure;

internal static class UsageContracts
{
    public static void Run(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        var initial = new ModelRoute("one", "model");
        var fallback = new ModelRoute("two", "model");
        var first = journal.BeginAttempt(Guid.NewGuid(), initial, "planner", null);
        journal.MarkInvoked(first);
        var success = new ModelTurn("fixture", "request-a", new(100, 40, "synthetic fixture"));
        journal.FinishAttempt(first, AttemptOutcome.Succeeded, success);
        journal.FinishAttempt(first, AttemptOutcome.Succeeded, success);

        var operation = Guid.NewGuid();
        var throttled = journal.BeginAttempt(operation, initial, "worker", "import");
        journal.MarkInvoked(throttled);
        journal.FinishAttempt(throttled, AttemptOutcome.RateLimited);
        var retry = journal.BeginAttempt(operation, fallback, "worker", "import");
        journal.MarkInvoked(retry);
        journal.FinishAttempt(retry, AttemptOutcome.Succeeded,
            new ModelTurn("fixture", "request-b", new(50, 20, "synthetic fixture")));
        _ = journal.BeginAttempt(Guid.NewGuid(), initial, "worker", "export");

        var reopened = new FixtureJournal(directory, coding: true);
        var usage = reopened.Execute(new(Guid.NewGuid(), "/usage")).Usage!;
        check(usage.Operations == 2 && usage.Attempts == 3 && usage.Retries == 1 &&
            usage.Input == 150 && usage.Output == 60 && usage.RateLimited == 1 &&
            usage.UnknownUsage == 1 && usage.Unresolved == 0,
            "durable usage deduplicates completion and groups retries");

        var unresolved = reopened.BeginAttempt(Guid.NewGuid(), initial, "worker", "export");
        reopened.MarkInvoked(unresolved);
        var recovered = new FixtureJournal(directory, coding: true).Execute(new(Guid.NewGuid(), "/usage")).Usage!;
        check(recovered.Unresolved == 1 && recovered.UnknownUsage == 2 && recovered.Input == 150,
            "recovery preserves uncertainty without inventing tokens");

        var switching = new FixtureJournal(directory, coding: true);
        switching.SetCatalog([initial, fallback]);
        var previous = switching.BeginBoundAttempt(initial, "worker", "import");
        switching.MarkInvoked(previous.Id);
        var queued = switching.Execute(new(Guid.NewGuid(), "/model task:import two/model"));
        check(queued.Run!.Events[^1].Kind == "Model switch queued", "persist a pending binding during an active turn");
        Throws(() => switching.BeginBoundAttempt(initial, "worker", "import"), "previous model turn is unresolved");
        switching.FinishAttempt(previous.Id, AttemptOutcome.Succeeded, success);

        var action = switching.BeginAction("task:import", success.RequestId, "write schema", new string('A', 64));
        Throws(() => switching.BeginAction("task:import", success.RequestId, "write schema", action.ExpectedSha256),
            "already recorded");

        var resumed = new FixtureJournal(directory, coding: true);
        resumed.SetCatalog([initial, fallback]);
        Throws(() => resumed.BeginBoundAttempt(initial, "worker", "import"), "previous tool action is unresolved");
        try
        {
            resumed.SettleAction(action.Id, new string('B', 64));
            throw new InvalidOperationException("Expected a hash mismatch.");
        }
        catch (InvalidDataException) { }
        resumed.SettleAction(action.Id, action.ExpectedSha256);
        check(resumed.ActionsFor("task:import").Single() is { VerifiedSha256: not null },
            "tool intent survives reopen and requires a matching verified effect");
        var successor = resumed.BeginBoundAttempt(initial, "worker", "import");
        check(successor.Route == fallback && successor.BindingGeneration == previous.BindingGeneration + 1,
            "reopened journal applies the pending binding at the next turn");
        Throws(() => resumed.FinishAttempt(previous.Id, AttemptOutcome.Succeeded, success), "Stale model turn");
        Throws(() => resumed.SettleAction(action.Id, action.ExpectedSha256), "Stale tool action");
        check(true, "stale response is rejected after the successor claims the binding");
    }

    private static void Throws(Action action, string message)
    {
        try { action(); }
        catch (InvalidOperationException error) when (error.Message.Contains(message, StringComparison.Ordinal))
        {
            return;
        }
        throw new InvalidOperationException($"Expected {message}.");
    }
}
