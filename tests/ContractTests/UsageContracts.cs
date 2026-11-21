using Harness.Core;
using Harness.Infrastructure;

internal static class UsageContracts
{
    public static void Run(string directory, Action<bool, string> check)
    {
        VerifyApproval(Path.Combine(directory, "approvals"), check);
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        var initial = new ModelRoute("one", "model");
        var fallback = new ModelRoute("two", "model");
        var first = journal.BeginAttempt(Guid.NewGuid(), initial, "planner", null);
        journal.MarkInvoked(first);
        var success = new ModelTurn("fixture", "request-a", new(100, 40, "synthetic fixture",
            ProviderTotal: 140, CacheHitsIncludedInInput: 30, ReasoningIncludedInOutput: 10));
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
        reopened.FinishAttempt(first, AttemptOutcome.Succeeded, success);
        var usage = reopened.Execute(new(Guid.NewGuid(), "/usage")).Usage!;
        check(usage.Operations == 2 && usage.Attempts == 3 && usage.Retries == 1 &&
            usage.Input == 150 && usage.Output == 60 && usage.KnownTotal == 210 && usage.RateLimited == 1 &&
            usage.UnknownUsage == 1 && usage.Unresolved == 0,
            "durable usage deduplicates completion and groups retries");
        check(usage.TokenDetails is { ProviderTotal: 140, CacheHitsIncludedInInput: 30,
            CacheMissesIncludedInInput: null, ReasoningIncludedInOutput: 10 },
            "usage exposes reported token details without double-counting included tokens");

        var connections = reopened.Execute(new(Guid.NewGuid(), "/usage --by connection")).Breakdown!.Groups;
        var tasks = reopened.Execute(new(Guid.NewGuid(), "/usage --by task")).Breakdown!.Groups;
        check(connections.Length == 2 && connections[0] is { Key: "one", Usage.TokenDetails.CacheHitsIncludedInInput: 30 } &&
            connections[1] is { Key: "two", Usage.TokenDetails.ProviderTotal: null } &&
            tasks.Length == 2 && tasks[0] is { Key: "(no task)", Usage.KnownTotal: 140 } &&
            tasks[1] is { Key: "import", Usage.KnownTotal: 70, Usage.RateLimited: 1 },
            "usage groups by connection and task with independent token details");

        var grouped = reopened.Execute(new(Guid.NewGuid(), "/usage --by model --role worker --task import"));
        var groups = grouped.Breakdown!.Groups;
        check(groups.Length == 2 && groups[0] is { Key: "one/model", Usage: { RateLimited: 1, KnownTotal: null } } &&
            groups[1] is { Key: "two/model", Usage: { Retries: 1, KnownTotal: 70 } } &&
            grouped.Usage is { Attempts: 2, Retries: 1 } &&
            reopened.Execute(new(Guid.NewGuid(), "/usage --role worker --model two/model")).Usage is { Retries: 1 },
            "model-filtered usage retains physical retry attribution across routes");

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

        var budgeted = new FixtureJournal(Path.Combine(directory, "budget"), coding: true);
        budgeted.StartCoding();
        budgeted.ConfigureBudget(new(12, 10));
        budgeted.SetCatalog([initial]);
        var claims = new System.Collections.Concurrent.ConcurrentBag<ModelAttempt>();
        Parallel.ForEach(new[] { "export", "import" }, task =>
        {
            try { claims.Add(budgeted.BeginBoundAttempt(initial, "worker", task)); }
            catch (TokenBudgetExceededException) { }
        });
        check(claims.Count == 1, "concurrent workers cannot double-reserve budget");
        var claimed = claims.Single();
        var pending = budgeted.Execute(new(Guid.NewGuid(), "/budget")).Budget;
        check(pending is { Limit: 12, Reserved: 10, Settled: 0, Remaining: 2 },
            "concurrent workers cannot double-reserve budget");
        budgeted.MarkInvoked(claimed.Id);
        budgeted.FinishAttempt(claimed.Id, AttemptOutcome.Succeeded,
            new ModelTurn("fixture", "measured", new(1, 1, "synthetic fixture")));
        var next = budgeted.BeginBoundAttempt(initial, "worker", "format");
        budgeted.MarkInvoked(next.Id);
        budgeted.FinishAttempt(next.Id, AttemptOutcome.Unknown);
        var afterCrash = new FixtureJournal(Path.Combine(directory, "budget"), coding: true)
            .Execute(new(Guid.NewGuid(), "/budget")).Budget;
        check(afterCrash is { Settled: 2, Reserved: 10, Remaining: 0 },
            "settlement releases unused capacity while unknown usage survives restart");
    }

    private static void VerifyApproval(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        var model = new ModelRoute("fixture", "model");
        journal.SetCatalog([model]);
        var attempt = journal.BeginBoundAttempt(model, "worker", "edit");
        journal.MarkInvoked(attempt.Id);
        journal.FinishAttempt(attempt.Id, AttemptOutcome.Succeeded, new("fixture", "proposal", null));
        var hash = new string('A', 64);
        var first = journal.BeginAction("task:edit", "proposal", "write first file", hash, requireApproval: true);
        var second = journal.BeginAction("task:edit", "proposal", "write second file", hash, requireApproval: true);

        journal.Execute(new(Guid.NewGuid(), $"/approve {Guid.NewGuid()}"));
        check(journal.ActionsFor("task:edit").All(action => action.Approval == ApprovalDecision.Pending),
            "unmatched approval leaves every action pending");
        Throws(() => journal.SettleAction(first.Id, hash), "Tool action was not approved.");

        journal.Execute(new(Guid.NewGuid(), $"/approve {second.Id}"));
        journal.Execute(new(Guid.NewGuid(), $"/deny {first.Id}"));
        var reopened = new FixtureJournal(directory, coding: true);
        Throws(() => reopened.SettleAction(first.Id, hash), "Tool action was not approved.");
        reopened.SettleAction(second.Id, hash);
        var actions = reopened.ActionsFor("task:edit");
        check(actions.Single(action => action.Id == first.Id) is { Approval: ApprovalDecision.Denied, VerifiedSha256: null } &&
            actions.Single(action => action.Id == second.Id) is { Approval: ApprovalDecision.Allowed, VerifiedSha256: not null },
            "only the approved action can settle after restart");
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
