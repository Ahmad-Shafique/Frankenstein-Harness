using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

internal static class ModelCapabilityContracts
{
    internal static async Task RunAsync(string directory, Action<bool, string> check)
    {
        Directory.CreateDirectory(directory);
        var limitedRoute = new ModelRoute("limited", "model");
        var capableRoute = new ModelRoute("capable", "model");
        var capableAltRoute = new ModelRoute("capable-alt", "model");
        var unknownRoute = new ModelRoute("unknown", "model");
        var limitedCalls = 0;
        var capableCalls = 0;
        var unknownCalls = 0;
        var limited = new ScriptedConnection("limited", "model", _ =>
        {
            Interlocked.Increment(ref limitedCalls);
            return "limited";
        }, contextWindow: 4096, maxOutputTokens: 128, capabilities: []);
        var capable = new ScriptedConnection("capable", "model", _ =>
        {
            Interlocked.Increment(ref capableCalls);
            return "accepted";
        }, contextWindow: 4096, maxOutputTokens: 128, capabilities: [ModelCapabilities.StructuredOutput]);
        var capableAlt = new ScriptedConnection("capable-alt", "model", _ => "accepted",
            contextWindow: 4096, maxOutputTokens: 128, capabilities: [ModelCapabilities.StructuredOutput]);
        var unknown = new ScriptedConnection("unknown", "model", _ =>
        {
            Interlocked.Increment(ref unknownCalls);
            return "trial";
        }, contextWindow: 4096, maxOutputTokens: 128);
        var catalog = new ModelCatalog();
        await Task.WhenAll(catalog.RefreshAsync(limited), catalog.RefreshAsync(capable),
            catalog.RefreshAsync(capableAlt), catalog.RefreshAsync(unknown));
        var router = new ModelRouter(catalog, [limited, capable, capableAlt, unknown]);

        check(router.SelectPoolRoute([limitedRoute, capableRoute, unknownRoute], 0,
                [ModelCapabilities.StructuredOutput]) == capableRoute,
            "worker pool prefers a confirmed capable route over a route with unknown metadata");
        check(router.SelectPoolRoute([limitedRoute, unknownRoute], 0,
                [ModelCapabilities.StructuredOutput]) == unknownRoute,
            "worker pool keeps unknown capability metadata trialable after excluding known misses");
        check(router.SelectPoolRoute([capableRoute, capableAltRoute], 1,
                [ModelCapabilities.StructuredOutput]) == capableAltRoute,
            "capable worker pool selection follows its round-robin starting position");
        check(router.SelectPoolRoute([limitedRoute], 0,
                [ModelCapabilities.StructuredOutput]) == limitedRoute,
            "worker pool preserves the current route when every advertised route is known to miss");

        _ = router.Bind(capableRoute, 128, requiredCapabilities: [ModelCapabilities.StructuredOutput],
            operation: "project JSON proposal");
        try
        {
            _ = router.Bind(limitedRoute, 128, requiredCapabilities: [ModelCapabilities.StructuredOutput],
                operation: "project JSON proposal");
            check(false, "known missing capability is rejected at bind");
        }
        catch (ModelCapabilityException error)
        {
            check(error.Route == limitedRoute && error.Capability == ModelCapabilities.StructuredOutput &&
                error.Message.Contains("project JSON proposal", StringComparison.Ordinal),
                "known missing capability identifies route, capability, and operation");
        }
        var unknownTurn = await router.Bind(unknownRoute, 128,
            requiredCapabilities: [ModelCapabilities.StructuredOutput])("input", default);
        check(unknownTurn.Text == "trial" && unknownCalls == 1,
            "unknown capability metadata remains trialable");

        var fallbackJournal = new FixtureJournal(Path.Combine(directory, "fallback"), coding: true);
        fallbackJournal.StartCoding();
        fallbackJournal.SetCatalog([limitedRoute, capableRoute, unknownRoute]);
        var fallbackTurns = new TrackedModelTurns(router, fallbackJournal, new ProviderRunBounds(4096, 128));
        var fallbackTurn = await fallbackTurns.TurnAsync(limitedRoute, "fallback request", "worker", "format",
            requiredCapabilities: [ModelCapabilities.StructuredOutput],
            operation: "worker task format JSON proposal", configuredFallback: capableRoute);
        var fallbackState = System.Text.Json.JsonSerializer.Deserialize<FixtureJournal.State>(
            await File.ReadAllBytesAsync(Path.Combine(directory, "fallback", "fixture.json")))!;
        var fallbackAttempt = fallbackState.Attempts!.Single();
        check(fallbackTurn.Route == capableRoute && fallbackTurn.Turn.Text == "accepted" &&
            limitedCalls == 0 && capableCalls == 1 && fallbackAttempt.Route == capableRoute &&
            fallbackAttempt.RequestedRoute == limitedRoute && fallbackAttempt.Outcome == AttemptOutcome.Succeeded,
            "configured fallback dispatches before reserving the incapable route and records requested and actual routes");
        check(fallbackJournal.Snapshot()!.Events.Any(item => item.Kind == "Model fallback applied" &&
                item.Target == "task:format" && item.Text.Contains("limited/model -> capable/model", StringComparison.Ordinal)),
            "automatic fallback is visible in the task timeline");

        var unknownFallbackTurn = await fallbackTurns.TurnAsync(unknownRoute, "unknown request", "worker", "import",
            requiredCapabilities: [ModelCapabilities.StructuredOutput],
            operation: "worker task import JSON proposal", configuredFallback: capableRoute);
        check(unknownFallbackTurn.Route == unknownRoute && unknownCalls == 2 && capableCalls == 1,
            "unknown capability metadata tries the selected route before any configured fallback");

        var unavailableRoute = new ModelRoute("withdrawn", "old-model");
        var unavailableFallbackTurn = await fallbackTurns.TurnAsync(unavailableRoute, "recovery request", "reviewer",
            requiredCapabilities: [ModelCapabilities.StructuredOutput], operation: "review project change",
            configuredFallback: capableRoute);
        var unavailableState = System.Text.Json.JsonSerializer.Deserialize<FixtureJournal.State>(
            await File.ReadAllBytesAsync(Path.Combine(directory, "fallback", "fixture.json")))!;
        var unavailableAttempt = unavailableState.Attempts!.Single(attempt => attempt.Role == "reviewer");
        check(unavailableFallbackTurn.Route == capableRoute && unavailableAttempt.RequestedRoute == unavailableRoute &&
            unavailableAttempt.Route == capableRoute && capableCalls == 2,
            "configured fallback recovers an unavailable selected route and records both routes");

        var waitingForFallback = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var fallbackTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        async Task WaitForFallbackChange(Func<Task> wait)
        {
            waitingForFallback.TrySetResult(true);
            await wait();
        }
        var missingFallbackRoute = new ModelRoute("fallback-offline", "model");
        var heldTurn = fallbackTurns.TurnAsync(limitedRoute, "held request", "worker", "export",
            fallbackTimeout.Token, requiredCapabilities: [ModelCapabilities.StructuredOutput],
            operation: "worker task export JSON proposal", waitWithoutSlot: WaitForFallbackChange,
            configuredFallback: missingFallbackRoute);
        try
        {
            await waitingForFallback.Task.WaitAsync(fallbackTimeout.Token);
            var fallbackBlocked = fallbackJournal.Snapshot()!.Events.LastOrDefault(item =>
                item.Text.StartsWith("Capability blocked:", StringComparison.Ordinal));
            var heldState = System.Text.Json.JsonSerializer.Deserialize<FixtureJournal.State>(
                await File.ReadAllBytesAsync(Path.Combine(directory, "fallback", "fixture.json")))!;
            check(fallbackBlocked?.Target == "task:export" && fallbackBlocked.Text.Contains("fallback-offline/model is unavailable", StringComparison.Ordinal) &&
                heldState.Attempts!.Length == 3 && limitedCalls == 0 && capableCalls == 2,
                "an unavailable configured fallback holds the task without an attempt or provider call");
        }
        finally
        {
            fallbackTimeout.Cancel();
            try { await heldTurn; }
            catch (OperationCanceledException) { }
        }

        Interlocked.Exchange(ref limitedCalls, 0);
        Interlocked.Exchange(ref capableCalls, 0);
        Interlocked.Exchange(ref unknownCalls, 0);

        var journal = new FixtureJournal(Path.Combine(directory, "journal"));
        journal.SetCatalog([limitedRoute, capableRoute, unknownRoute]);
        var root = Path.Combine(directory, "project");
        var project = new ProjectContext(root, new string('a', 40), false);
        _ = journal.Execute(new(Guid.NewGuid(), "", new(root, project.BaseCommit)), project);
        var launch = journal.Execute(new(Guid.NewGuid(), "/run-csv"));
        check(launch.Run?.ProjectCsv == true, "offline run starts for capability switch fixture");

        var turns = new TrackedModelTurns(router, journal, new ProviderRunBounds(4096, 128));
        var blocked = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waitCount = 0;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        async Task WaitWithoutSlot(Func<Task> wait)
        {
            Interlocked.Increment(ref waitCount);
            blocked.TrySetResult(true);
            await wait();
        }

        var pendingTurn = turns.TurnAsync(limitedRoute, "request", "worker", "format",
            timeout.Token, requiredCapabilities: [ModelCapabilities.StructuredOutput],
            operation: "worker task format JSON fixture output", waitWithoutSlot: WaitWithoutSlot);
        try
        {
            await blocked.Task.WaitAsync(timeout.Token);
            var status = journal.Snapshot()!.Events.LastOrDefault(item => item.Text.StartsWith("Capability blocked:", StringComparison.Ordinal));
            var before = journal.Execute(new(Guid.NewGuid(), "/usage")).Usage;
            check(status?.Target == "task:format" && status.Text.Contains("limited/model", StringComparison.Ordinal) &&
                status.Text.Contains("worker task format JSON fixture output", StringComparison.Ordinal) &&
                status.Text.Contains("/model task:format", StringComparison.Ordinal),
                "missing capability status reports model, task, operation, and recovery command");
            check(limitedCalls == 0 && before?.Attempts == 0,
                "known missing capability holds before provider dispatch or attempt reservation");

            var paused = journal.Execute(new(Guid.NewGuid(), "/pause"));
            var switched = journal.Execute(new(Guid.NewGuid(), "/model task:format capable/model"));
            await Task.Delay(100, timeout.Token);
            check(paused.Run?.Lifecycle == RunLifecycle.Paused &&
                switched.Message.Contains("queued", StringComparison.OrdinalIgnoreCase) &&
                !pendingTurn.IsCompleted && capableCalls == 0,
                "task switch wakes the blocked turn but respects a paused run");
            _ = journal.Execute(new(Guid.NewGuid(), "/resume"));
            var result = await pendingTurn.WaitAsync(timeout.Token);
            var after = journal.Execute(new(Guid.NewGuid(), "/usage")).Usage;
            check(result.Route == capableRoute && result.Turn.Text == "accepted" &&
                capableCalls == 1 && limitedCalls == 0 && waitCount == 1 && after?.Attempts == 1,
                "task resumes once on the selected capable route");
        }
        finally
        {
            if (!pendingTurn.IsCompleted) timeout.Cancel();
            try { await pendingTurn; }
            catch (OperationCanceledException) { }
        }
    }
}
