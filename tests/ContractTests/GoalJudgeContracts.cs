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
        // refuses the judge turn before any attempt or provider dispatch. The connection has its own
        // endless reply so a mutation that skips the reservation resolves the turn instead of crashing
        // the fixture; the check below then fails through its own assertion.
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
        var tightConnection = new ScriptedConnection(route.ConnectionId, route.ModelId, _ => JsonSerializer.Serialize(new
        {
            verdict = "complete",
            reason = "all criteria evidenced",
            nextAction = "publish",
            citations = new[] { new { criterion = exportCriterion, evidence = "round-trip check passed" } }
        }), contextWindow: 2_000, maxOutputTokens: 100);
        var tightJudge = new GoalJudge(new ModelRouter(catalog, [tightConnection]), tight, route, new ProviderRunBounds(10_000, 100));
        var budgetRefused = false;
        try { _ = await tightJudge.ReviewAsync(tightCandidate); }
        catch (TokenBudgetExceededException)
        { budgetRefused = true; }
        check(budgetRefused && tight.Execute(new(Guid.NewGuid(), "/usage")).Usage?.Attempts == 0,
            "a judge call is refused like any attempt when the run budget is exhausted");

        // The judge is admitted through the same provider capacity slot as worker turns: with the single
        // slot occupied by an in-flight worker turn, the judge waits instead of bypassing the slot limit.
        var slotDirectory = Path.Combine(directory, "slot-limit", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(slotDirectory);
        var slot = new FixtureJournal(slotDirectory, coding: true);
        slot.StartCoding();
        slot.ConfigureBudget(new(10_000, 100));
        slot.SavePlan([new PlannedTask("export", "Write the export", [], exportCriterion)]);
        slot.ArmGoalReview();
        var slotCandidate = new string('f', 40);
        slot.RecordIntegrationIntent(new("refs/heads/harness/integration", new string('3', 40), slotCandidate, slotDirectory));
        var holderStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseHolder = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holderReplyFinished = false;
        var judgeReplyStarted = false;
        var slotCalls = 0;
        var slotConnection = new ScriptedConnection(route.ConnectionId, route.ModelId, _ =>
        {
            if (Interlocked.Increment(ref slotCalls) == 1)
            {
                holderStarted.TrySetResult();
                releaseHolder.Task.Wait(TimeSpan.FromSeconds(15));
                Volatile.Write(ref holderReplyFinished, true);
                return "id,name";
            }
            Volatile.Write(ref judgeReplyStarted, true);
            return JsonSerializer.Serialize(new
            {
                verdict = "complete",
                reason = "all criteria evidenced",
                nextAction = "publish",
                citations = new[] { new { criterion = exportCriterion, evidence = "round-trip check passed" } }
            });
        }, contextWindow: 2_000, maxOutputTokens: 100);
        var slotCatalog = new ModelCatalog();
        await slotCatalog.RefreshAsync(slotConnection);
        var slotRouter = new ModelRouter(slotCatalog, [slotConnection],
            [new ProviderConnection(route.ConnectionId, "slot-credential", MaxConcurrentTurns: 1)]);
        slot.SetCatalog([route]);
        var slotJudge = new GoalJudge(slotRouter, slot, route, new ProviderRunBounds(10_000, 100));
        // The scripted connection's reply is synchronous, so the holder's whole dispatch prefix would run
        // on the caller's thread; start it on the thread pool so the slot stays occupied in the background.
        var holderTask = Task.Run(() => new TrackedModelTurns(slotRouter, slot, new ProviderRunBounds(10_000, 100))
            .TurnAsync(route, "produce the export", "worker", "export"));
        await holderStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var judgeTask = slotJudge.ReviewAsync(slotCandidate);
        var slotDeadline = TimeSpan.FromSeconds(15);
        while ((slot.Execute(new(Guid.NewGuid(), "/usage")).Usage?.Attempts ?? 0) < 2 && slotDeadline > TimeSpan.Zero)
        {
            await Task.Delay(50);
            slotDeadline -= TimeSpan.FromMilliseconds(50);
        }
        check((slot.Execute(new(Guid.NewGuid(), "/usage")).Usage?.Attempts ?? 0) == 2 && !judgeTask.IsCompleted &&
            !Volatile.Read(ref judgeReplyStarted),
            "the judge waits behind an occupied worker slot without dispatching");
        releaseHolder.TrySetResult();
        _ = await holderTask.WaitAsync(TimeSpan.FromSeconds(15));
        var slotVerdict = await judgeTask.WaitAsync(TimeSpan.FromSeconds(15));
        check(Volatile.Read(ref holderReplyFinished) && Volatile.Read(ref judgeReplyStarted) &&
            slotVerdict.Accepted && slotVerdict.ReviewedCommit == slotCandidate,
            "the judge completes on the freed slot after the worker turn settles");

        // Recovery: an interrupted judge dispatch reconciles without retry, the last verdict survives
        // the reopen, and the publication gate stays closed.
        var recoveryDirectory = Path.Combine(directory, "recovery", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(recoveryDirectory);
        var recoveryConnection = new ScriptedConnection(route.ConnectionId, route.ModelId, _ => JsonSerializer.Serialize(new
        {
            verdict = "complete",
            reason = "only the import check",
            nextAction = "continue",
            citations = new[] { new { criterion = importCriterion, evidence = "unrelated" } }
        }), contextWindow: 2_000, maxOutputTokens: 100);
        var recovery = new FixtureJournal(recoveryDirectory, coding: true);
        recovery.StartCoding();
        recovery.ConfigureBudget(new(10_000, 100));
        recovery.SavePlan([new PlannedTask("export", "Write the export", [], exportCriterion)]);
        recovery.SetCatalog([route]);
        recovery.ArmGoalReview();
        var recoveryCandidate = new string('7', 40);
        recovery.RecordIntegrationIntent(new("refs/heads/harness/integration", new string('6', 40), recoveryCandidate, recoveryDirectory));
        var recoveryJudge = new GoalJudge(new ModelRouter(catalog, [recoveryConnection]), recovery, route,
            new ProviderRunBounds(10_000, 100));
        var lastVerdict = await recoveryJudge.ReviewAsync(recoveryCandidate);
        check(!lastVerdict.Accepted && lastVerdict.Verdict == "continue",
            "the last recorded verdict before the crash is the refused review");
        var interrupted = recovery.BeginBoundAttempt(route, "judge", null, purpose: "judge review");
        recovery.MarkInvoked(interrupted.Id);
        var reopened = new FixtureJournal(recoveryDirectory, coding: true);
        var preserved = reopened.Execute(new(Guid.NewGuid(), "/verdicts")).Verdicts ?? [];
        check(preserved.Length == 1 && preserved[0].Id == lastVerdict.Id,
            "reopening preserves the last verdict");
        reopened.RecoverInterruptedProviderDispatch();
        var recovered = reopened.Snapshot();
        var recoveredUsage = reopened.Execute(new(Guid.NewGuid(), "/usage")).Usage;
        check(recovered is { Lifecycle: RunLifecycle.Rejected } &&
            recovered.Events.Count(entry => entry.Kind == "Provider reconciliation required") == 1 &&
            recovered.Events.Any(entry => entry.Text.Contains(interrupted.Id.ToString("D"), StringComparison.Ordinal)) &&
            recoveredUsage is { Unresolved: 1 },
            "recovery reconciles the uncertain judge dispatch without retry");
        var gateHeld = false;
        try { reopened.MarkIntegrationPublished(recoveryCandidate); }
        catch (InvalidOperationException error) when (error.Message.Contains("accepted goal review", StringComparison.Ordinal))
        { gateHeld = true; }
        check(gateHeld, "reconciliation keeps the publication gate closed");
    }
}
