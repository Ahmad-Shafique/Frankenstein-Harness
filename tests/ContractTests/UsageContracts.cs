using Harness.Core;
using Harness.Infrastructure;

internal static class UsageContracts
{
    public static void Run(string directory, Action<bool, string> check)
    {
        VerifyApproval(Path.Combine(directory, "approvals"), check);
        VerifyStaleRead(Path.Combine(directory, "stale-read"), check);
        VerifyUndo(Path.Combine(directory, "undo"), check);
        VerifyCosts(Path.Combine(directory, "costs"), check);
        VerifyStreamingReplay(Path.Combine(directory, "streaming"), check);
        VerifyHistoryFilters(Path.Combine(directory, "history"), check);
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        var initial = new ModelRoute("one", "model");
        var fallback = new ModelRoute("two", "model");
        var first = journal.BeginAttempt(Guid.NewGuid(), initial, "planner", null, "planner JSON plan");
        var firstInvokedAt = DateTimeOffset.UtcNow;
        journal.MarkInvoked(first, firstInvokedAt);
        var success = new ModelTurn("fixture", "request-a", new(100, 40, "synthetic fixture",
            ProviderTotal: 140, CacheHitsIncludedInInput: 30, ReasoningIncludedInOutput: 10));
        journal.FinishAttempt(first, AttemptOutcome.Succeeded, success, firstInvokedAt.AddMilliseconds(137));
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
        var attemptDetails = reopened.Execute(new(Guid.NewGuid(), "/usage")).Breakdown!.Attempts!;
        var firstDetail = attemptDetails.Single(attempt => attempt.RequestId == "request-a");
        check(firstDetail is { Role: "planner", TaskId: null, Outcome: AttemptOutcome.Succeeded,
                Purpose: "planner JSON plan", Route.ConnectionId: "one", ResolvedModel: null,
                Elapsed: { TotalMilliseconds: 137 } } &&
            reopened.Execute(new(Guid.NewGuid(), "/usage")).Message.Contains("elapsed 137 ms", StringComparison.Ordinal),
            "usage preserves provider invocation time and reports per-attempt outcome and elapsed time");
        var singleAttempt = reopened.Execute(new(Guid.NewGuid(), $"/usage --attempt {first}"));
        check(singleAttempt.Usage is { Attempts: 1, Input: 100, Output: 40 } &&
            singleAttempt.Breakdown!.Attempts is [{ AttemptId: var selectedAttempt }] && selectedAttempt == first &&
            singleAttempt.Message.Contains($"attempt {first}", StringComparison.Ordinal),
            "usage filters and displays an exact attempt ID");
        var purposeQuery = reopened.Execute(new(Guid.NewGuid(), "/usage --purpose \"planner JSON plan\""));
        check(purposeQuery.Usage is { Attempts: 1, Input: 100, Output: 40 } &&
            purposeQuery.Breakdown is { Purpose: "planner JSON plan", Attempts: [{ Purpose: "planner JSON plan" }] },
            "usage filters by the recorded operation purpose");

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

    private static void VerifyHistoryFilters(string directory, Action<bool, string> check)
    {
        Directory.CreateDirectory(directory);
        var journal = new FixtureJournal(directory);
        var route = new ModelRoute("history", "model");
        var firstProject = new ProjectContext(Path.Combine(directory, "first project"), new string('a', 40), false);
        var secondProject = new ProjectContext(Path.Combine(directory, "second project"), new string('b', 40), false);
        _ = journal.Execute(new(Guid.NewGuid(), "", new ProjectSelection(firstProject.Root, firstProject.BaseCommit)), firstProject);
        var firstRun = journal.Execute(new(Guid.NewGuid(), "/goal First historical run")).Run!;
        var firstAttempt = journal.BeginAttempt(Guid.NewGuid(), route, "planner", null, "first project plan");
        journal.MarkInvoked(firstAttempt);
        journal.FinishAttempt(firstAttempt, AttemptOutcome.Succeeded,
            new ModelTurn("fixture", "history-first", new(10, 2, "history fixture")));
        journal.Advance();
        for (var index = 1; index < 20; index++) journal.Advance();

        _ = journal.Execute(new(Guid.NewGuid(), "", new ProjectSelection(secondProject.Root, secondProject.BaseCommit)), secondProject);
        var secondRun = journal.Execute(new(Guid.NewGuid(), "/goal Second historical run")).Run!;
        var secondAttempt = journal.BeginAttempt(Guid.NewGuid(), route, "worker", "task-b", "second project work");
        journal.MarkInvoked(secondAttempt);
        journal.FinishAttempt(secondAttempt, AttemptOutcome.Succeeded,
            new ModelTurn("fixture", "history-second", new(20, 3, "history fixture")));

        var allRuns = journal.Execute(new(Guid.NewGuid(), "/usage --all --by run"));
        check(firstRun.Id != secondRun.Id && allRuns.Breakdown is { AllRuns: true, Groups.Length: 2, Attempts.Length: 2 } &&
            allRuns.Breakdown.Groups.Select(group => group.Key).ToHashSet().SetEquals([firstRun.Id.ToString("D"), secondRun.Id.ToString("D")]),
            "usage --all retains completed history and groups attempts by run");

        var runHistory = journal.Execute(new(Guid.NewGuid(), $"/usage --run {firstRun.Id:D}"));
        var projectHistory = journal.Execute(new(Guid.NewGuid(), $"/usage --project \"{firstProject.Root}\""));
        check(runHistory.Usage is { Attempts: 1, Input: 10, Output: 2 } &&
            runHistory.Breakdown is { Run: var runId, Attempts: [{ AttemptId: var runAttempt, ProjectRoot: var runProject }] } &&
            runId == firstRun.Id && runAttempt == firstAttempt && runProject == firstProject.Root &&
            projectHistory.Usage is { Attempts: 1, Input: 10, Output: 2 } &&
            projectHistory.Breakdown is { Project: var canonicalProject, Attempts: [{ AttemptId: var projectAttempt }] } &&
            canonicalProject == Path.TrimEndingDirectorySeparator(Path.GetFullPath(firstProject.Root)) && projectAttempt == firstAttempt,
            "usage filters historical attempts by run ID and a quoted canonical project path");

        var details = allRuns.Breakdown!.Attempts!;
        var firstCreated = details.Single(attempt => attempt.AttemptId == firstAttempt).CreatedAt;
        var wallTime = firstCreated.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff", System.Globalization.CultureInfo.InvariantCulture);
        var dateWindow = journal.Execute(new(Guid.NewGuid(), $"/usage --all --since {wallTime} --until {wallTime} --timezone UTC"));
        var badZone = journal.Execute(new(Guid.NewGuid(), "/usage --all --since 2026-01-01T00:00:00 --timezone Not/AZone"));
        var reversed = journal.Execute(new(Guid.NewGuid(), "/usage --all --since 2026-01-02T00:00:00Z --until 2026-01-01T00:00:00Z"));
        check(dateWindow.Usage is { Attempts: 1, Input: 10, Output: 2 } &&
            dateWindow.Breakdown is { Since: var since, Until: var until, TimeZone: "UTC" } &&
            since == firstCreated && until == firstCreated && badZone.Breakdown == null && reversed.Breakdown == null,
            "usage date windows interpret local wall time in the stated zone and reject invalid zones or reversed ranges");
    }

    private static void VerifyCosts(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        var usd = new ModelRoute("one", "model");
        var eur = new ModelRoute("two", "model");
        var unpriced = new ModelRoute("three", "model");
        journal.SetCatalog([usd, eur, unpriced]);

        journal.Execute(new(Guid.NewGuid(), "/price set one model USD 2 4 1"));
        var first = journal.BeginAttempt(Guid.NewGuid(), usd, "worker", "priced");
        var firstStart = DateTimeOffset.UtcNow;
        journal.MarkInvoked(first, firstStart);
        journal.Execute(new(Guid.NewGuid(), "/price set one model USD 10 20 5"));
        journal.FinishAttempt(first, AttemptOutcome.Succeeded,
            new ModelTurn("fixture", "request-cost-a", new(100, 40, "synthetic cost fixture",
                CacheHitsIncludedInInput: 30)), firstStart.AddMilliseconds(137));

        journal.Execute(new(Guid.NewGuid(), "/price set two model EUR 10 20"));
        var estimate = journal.BeginAttempt(Guid.NewGuid(), eur, "worker", "estimate");
        journal.MarkInvoked(estimate);
        journal.FinishAttempt(estimate, AttemptOutcome.Succeeded,
            new ModelTurn("fixture", "request-cost-b", new(50, 20, "synthetic cost fixture")));

        var reported = journal.BeginAttempt(Guid.NewGuid(), eur, "reviewer", null);
        journal.MarkInvoked(reported);
        journal.FinishAttempt(reported, AttemptOutcome.Succeeded,
            new ModelTurn("fixture", "request-cost-c", new(1, 1, "synthetic cost fixture"),
                ProviderReportedCost: new(new(0.0002m, "EUR"), "provider response", DateTimeOffset.UtcNow)));

        var unknown = journal.BeginAttempt(Guid.NewGuid(), unpriced, "worker", "unknown-price");
        journal.MarkInvoked(unknown);
        journal.FinishAttempt(unknown, AttemptOutcome.Succeeded,
            new ModelTurn("fixture", "request-cost-d", new(1, 1, "synthetic cost fixture")));

        var chargeCommand = new Command(Guid.NewGuid(), $"/charge {first:D} 0.0004 USD");
        var chargeReply = journal.Execute(chargeCommand);
        check(chargeReply.Message.Contains("replaces the estimate", StringComparison.Ordinal) &&
            journal.Execute(chargeCommand) == chargeReply,
            "late provider charge is idempotent and replaces only the selected attempt's spend estimate");

        var reopened = new FixtureJournal(directory, coding: true);
        var usage = reopened.Execute(new(Guid.NewGuid(), "/usage")).Usage!;
        var costs = usage.Cost!;
        var dollars = costs.Currencies.Single(item => item.Currency == "USD");
        var euros = costs.Currencies.Single(item => item.Currency == "EUR");
        var detail = reopened.Execute(new(Guid.NewGuid(), "/usage")).Breakdown!.Attempts!
            .Single(item => item.AttemptId == first);
        check(detail.PriceRevision is { Revision: 1, Currency: "USD", InputPerMillion: 2, OutputPerMillion: 4,
                CachedInputPerMillion: 1 } && detail.EstimatedCost is { PriceRevision: 1, Amount.Amount: 0.00033m } &&
            detail.ProviderCharges is [{ Source: "manual provider reconciliation", Amount: { Amount: 0.0004m, Currency: "USD" } }],
            "attempt freezes its price revision and retains both the original estimate and late reported amount after reopen");
        check(dollars is { ProviderReported: 0.0004m, Estimated: 0m, Spend: 0.0004m } &&
            euros is { ProviderReported: 0.0002m, Estimated: 0.0009m, Spend: 0.0011m } &&
            costs.UnknownPriceRequests == 1 && costs.Currencies.Length == 2,
            "usage separates reported and estimated spend by currency and counts unknown-price attempts");
        var summary = reopened.Execute(new(Guid.NewGuid(), "/usage")).Message;
        check(summary.Contains("USD reported 0.0004, estimated 0, spend 0.0004", StringComparison.Ordinal) &&
            summary.Contains("EUR reported 0.0002, estimated 0.0009, spend 0.0011", StringComparison.Ordinal) &&
            !summary.Contains("spend 0.0015", StringComparison.Ordinal),
            "usage renders mixed-currency totals separately without adding unlike amounts");

        var history = reopened.Execute(new(Guid.NewGuid(), "/price history one model")).Message;
        check(history.Contains("rev 1", StringComparison.Ordinal) && history.Contains("rev 2", StringComparison.Ordinal),
            "price revisions remain queryable after restart");
    }

    private static void VerifyStreamingReplay(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        var route = new ModelRoute("stream", "model");
        journal.SetCatalog([route]);
        var attempt = journal.BeginAttempt(Guid.NewGuid(), route, "worker", "streamed");
        journal.MarkInvoked(attempt);
        var usage = new TokenUsage(100, 40, "synthetic stream", 140,
            CacheHitsIncludedInInput: 30, CacheMissesIncludedInInput: 70, ReasoningIncludedInOutput: 10);
        var firstEvent = new ModelUsageEvent("stream-request:1", usage, DateTimeOffset.UtcNow, true);
        journal.RecordStreamUsage(attempt, firstEvent);
        journal.RecordStreamUsage(attempt, firstEvent with { ObservedAt = firstEvent.ObservedAt.AddSeconds(1) });
        journal.FinishAttempt(attempt, AttemptOutcome.Succeeded,
            new ModelTurn("ready", "stream-request", usage,
                TimeToFirstToken: TimeSpan.FromMilliseconds(13)));

        var reopened = new FixtureJournal(directory, coding: true);
        reopened.RecordStreamUsage(attempt, firstEvent with { ObservedAt = firstEvent.ObservedAt.AddMinutes(1) });
        var reply = reopened.Execute(new(Guid.NewGuid(), "/usage"));
        var details = reply.Breakdown!.Attempts!.Where(item => item.AttemptId == attempt).ToArray();
        check(reply.Usage is { Attempts: 1, Input: 100, Output: 40, KnownTotal: 140 } &&
            details is [{ StreamUsageEvents: [{ EventId: "stream-request:1", IsFinal: true, Usage.Input: 100, Usage.Output: 40 }],
                TimeToFirstToken: { TotalMilliseconds: 13 } }] &&
            reply.Message.Contains("stream usage events 1", StringComparison.Ordinal) &&
            reply.Message.Contains("first token 13 ms", StringComparison.Ordinal),
            "streamed final usage event replay survives reopen without increasing token totals");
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

    private static void VerifyStaleRead(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        var model = new ModelRoute("fixture", "model");
        journal.SetCatalog([model]);
        var target = Path.Combine(directory, "proposal.schema");
        const string original = "id,name\n";
        File.WriteAllText(target, original);
        var readHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(original)));

        BeginSucceededAttempt(journal, model, "one");
        var recorded = journal.BeginAction("task:one", "request-one", "write proposal", new string('B', 64),
            target, requireApproval: true, readSha256: readHash);
        check(recorded.ReadSha256 == readHash,
            "a write action records the hash of the content the model read");

        File.WriteAllText(target, "id,name,extra\n");
        BeginSucceededAttempt(journal, model, "two");
        var staleRejected = false;
        try
        {
            journal.BeginAction("task:two", "request-two", "write proposal", new string('B', 64),
                target, requireApproval: true, readSha256: readHash);
        }
        catch (InvalidOperationException error) when (error.Message.Contains("read it again", StringComparison.Ordinal))
        { staleRejected = true; }
        check(staleRejected && journal.ActionsFor("task:two").Length == 0,
            "an external edit between the model read and the write is refused until the file is read again");

        var currentHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(File.ReadAllText(target))));
        BeginSucceededAttempt(journal, model, "three");
        journal.BeginAction("task:three", "request-three", "write proposal", new string('B', 64),
            target, requireApproval: true, readSha256: currentHash);
        check(journal.ActionsFor("task:three").Length == 1,
            "a fresh read of the changed file admits the write action");
    }

    private static void BeginSucceededAttempt(FixtureJournal journal, ModelRoute model, string task)
    {
        var attempt = journal.BeginBoundAttempt(model, "worker", task);
        journal.MarkInvoked(attempt.Id);
        journal.FinishAttempt(attempt.Id, AttemptOutcome.Succeeded, new("fixture", $"request-{task}", null));
    }

    private static void VerifyUndo(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        var model = new ModelRoute("fixture", "model");
        journal.SetCatalog([model]);
        journal.SavePlan(
        [
            new PlannedTask("edit", "Write the proposal", [], "The proposal records the columns."),
            new PlannedTask("conflict", "Write the conflicting proposal", [], "The conflicting file is written."),
            new PlannedTask("third", "Write the later proposal", [], "The later file is written.")
        ]);
        const string original = "id,name\n";
        const string written = "id,name,note\n";

        var target = Path.Combine(directory, "proposal.schema");
        File.WriteAllText(target, original);
        BeginSucceededAttempt(journal, model, "edit");
        var action = journal.BeginAction("task:edit", "request-edit", "write proposal", Hash(written),
            target, requireApproval: false, proposedText: written,
            originalSha256: Hash(original), originalText: original);
        File.WriteAllText(target, written);
        journal.SettleAction(action.Id, Hash(written));

        var unknown = journal.Execute(new(Guid.NewGuid(), $"/undo {Guid.NewGuid()}"));
        var preview = journal.Execute(new(Guid.NewGuid(), $"/undo {action.Id:D}"));
        check(unknown.Message.Contains("No matching action", StringComparison.Ordinal) &&
            preview.Message.Contains("restores", StringComparison.Ordinal) &&
            preview.Message.Contains("SHA-256", StringComparison.Ordinal) &&
            File.ReadAllText(target) == written,
            "an undo preview describes the scoped restore without changing the file");

        var applyId = Guid.NewGuid();
        var apply = journal.Execute(new(applyId, $"/undo apply {action.Id:D}"));
        var replay = journal.Execute(new(applyId, $"/undo apply {action.Id:D}"));
        var reversal = journal.ActionsFor("task:edit").Single(item => item.Operation == $"undo {action.Id:D}");
        var resumed = false;
        try { journal.BeginBoundAttempt(model, "worker", "edit"); resumed = true; }
        catch (InvalidOperationException) { }
        check(ReferenceEquals(apply, replay) && File.ReadAllText(target) == original &&
            reversal.VerifiedSha256 == Hash(original) && reversal.OriginalSha256 == Hash(written) &&
            resumed && apply.Message.Contains("Restored", StringComparison.Ordinal),
            "a settled worker edit is restored as one auditable settled reversal and replays its receipt");

        var already = journal.Execute(new(Guid.NewGuid(), $"/undo {action.Id:D}"));
        var alreadyApply = journal.Execute(new(Guid.NewGuid(), $"/undo apply {action.Id:D}"));
        check(already.Message.Contains("already matches", StringComparison.Ordinal) &&
            alreadyApply.Message.Contains("already matches", StringComparison.Ordinal) &&
            File.ReadAllText(target) == original,
            "an already-restored file is refused without another reversal");

        var conflictPath = Path.Combine(directory, "conflict.schema");
        const string baseText = "a,b\n";
        const string workerText = "a,b,c\n";
        const string userText = "a,b,c,d\n";
        File.WriteAllText(conflictPath, baseText);
        BeginSucceededAttempt(journal, model, "conflict");
        var second = journal.BeginAction("task:conflict", "request-conflict", "write proposal", Hash(workerText),
            conflictPath, requireApproval: false, proposedText: workerText,
            originalSha256: Hash(baseText), originalText: baseText);
        File.WriteAllText(conflictPath, workerText);
        journal.SettleAction(second.Id, Hash(workerText));
        File.WriteAllText(conflictPath, userText);

        var conflictPreview = journal.Execute(new(Guid.NewGuid(), $"/undo {second.Id:D}"));
        var conflictApply = journal.Execute(new(Guid.NewGuid(), $"/undo apply {second.Id:D}"));
        check(conflictPreview.Message.Contains("changed after the write", StringComparison.Ordinal) &&
            conflictApply.Message.Contains("resolve the external edit", StringComparison.Ordinal) &&
            File.ReadAllText(conflictPath) == userText &&
            journal.ActionsFor("task:conflict").Length == 1,
            "an external edit after the worker write is shown as a conflict and the user's edit survives a refused undo");

        // A later same-file write plus a task direction after the original write are identified as outside the restore.
        const string thirdText = "a,b,c,d,e\n";
        const string latestText = "a,b,c,d,e,f\n";
        BeginSucceededAttempt(journal, model, "third");
        var third = journal.BeginAction("task:third", "request-third", "write proposal", Hash(thirdText),
            conflictPath, requireApproval: false, proposedText: thirdText,
            originalSha256: Hash(userText), originalText: userText);
        File.WriteAllText(conflictPath, thirdText);
        journal.SettleAction(third.Id, Hash(thirdText));
        _ = journal.Execute(new(Guid.NewGuid(), "/steer task:conflict Keep the column order."));
        File.WriteAllText(conflictPath, latestText);

        var outside = journal.PreviewUndo(second.Id);
        var outsideApply = journal.Execute(new(Guid.NewGuid(), $"/undo apply {second.Id:D}"));
        check(outside.Status == "Conflict" &&
            outside.OutsideEffects!.Any(item => item.Kind == "Action" &&
                item.Detail.Contains("write proposal", StringComparison.Ordinal) && item.EventNumber > 0) &&
            outside.OutsideEffects!.Any(item => item.Kind == "Direction" &&
                item.Detail.Contains("Keep the column order.", StringComparison.Ordinal)) &&
            outside.Message.Contains("Outside the restore", StringComparison.Ordinal) &&
            outsideApply.Message.Contains("resolve the external edit", StringComparison.Ordinal) &&
            File.ReadAllText(conflictPath) == latestText,
            "the undo preview identifies the later same-file write and the task direction as outside the restore");
    }

    private static string Hash(string value) => Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));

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
