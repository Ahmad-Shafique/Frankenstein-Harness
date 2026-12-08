using System.Net;
using System.Text.Json;
using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

internal static class DeepSeekContracts
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        using var transport = new ContractTransport();
        using var http = new HttpClient(transport);
        var connection = new DeepSeekConnection("deepseek-fixture", http, () => "synthetic-key");
        var catalog = new ModelCatalog();
        var list = await catalog.RefreshAsync(connection);
        var model = list.Models.Single();
        check(model.Route == new ModelRoute(connection.Id, "example-model") &&
            model.DisplayName == "Example" && model.ContextWindow == 2048 && model.Capabilities == null,
            "DeepSeek HTTP discovery preserves exact route and metadata");
        transport.ListedCapabilities = [ModelCapabilities.StructuredOutput, ModelCapabilities.ToolCalls];
        var capabilitySnapshot = await catalog.RefreshAsync(connection);
        check(capabilitySnapshot.Models.Single().Capabilities?.SequenceEqual(
                [ModelCapabilities.StructuredOutput, ModelCapabilities.ToolCalls]) == true,
            "DeepSeek HTTP discovery retains advertised role capabilities");
        transport.ListedCapabilities = null;
        list = await catalog.RefreshAsync(connection);
        var turn = await new ModelRouter(catalog, [connection]).Bind(model.Route)("hello", default);
        check(turn is { Text: "ready", RequestId: "example-turn", ResolvedModel: "example-resolved", FinishReason: "stop" } &&
            turn.Usage is { Input: 100, Output: 40, ProviderTotal: 140, CacheHitsIncludedInInput: 30,
                CacheMissesIncludedInInput: 70, ReasoningIncludedInOutput: 10 },
            "DeepSeek HTTP turn maps model identity and token breakdown");
        transport.ReturnStreaming = true;
        var streamUsage = new List<ModelUsageEvent>();
        var streamed = await new ModelRouter(catalog, [connection]).BindTracked(model.Route)("hello", default, usage =>
        {
            streamUsage.Add(usage);
            return ValueTask.CompletedTask;
        });
        check(streamed is { Text: "ready", RequestId: "stream-turn", ResolvedModel: "example-resolved", FinishReason: "stop",
                TimeToFirstToken: { Ticks: >= 0 } } &&
            streamed.Usage is { Input: 100, Output: 40, ProviderTotal: 140 } &&
            streamUsage is [{ EventId: "stream-turn:1", IsFinal: true, Usage: { Input: 100, Output: 40 } }],
            "DeepSeek streaming concatenates deltas and emits the final usage event");
        transport.ReturnStreaming = false;
        foreach (var (status, expected) in new[]
        {
            (HttpStatusCode.Unauthorized, ProviderFailureKind.Authentication),
            (HttpStatusCode.TooManyRequests, ProviderFailureKind.RateLimited),
            (HttpStatusCode.ServiceUnavailable, ProviderFailureKind.Temporary)
        })
        {
            transport.Status = status;
            try
            {
                await catalog.RefreshAsync(connection);
                throw new InvalidOperationException("Expected classified provider failure.");
            }
            catch (ProviderFailure error)
            {
                check(error.Kind == expected && !error.Message.Contains("sensitive body") &&
                    ReferenceEquals(catalog.Get(connection.Id), list), $"DeepSeek {status} redaction and catalog retention");
            }
        }
    }

    public static async Task VerifyConfigurationAsync(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory);
        var project = new ProjectContext(directory, new string('a', 40), false);
        journal.Execute(new(Guid.NewGuid(), "", new(directory, "HEAD")), project);
        using var transport = new ContractTransport();
        using var http = new HttpClient(transport);
        var lookups = 0;
        IModelConnection Connect(ProviderConnection configuration)
        {
            if (configuration.CredentialTarget != "Fixture Credential") throw new IOException("secret detail");
            lookups++;
            return new DeepSeekConnection(configuration.Id, http, () => "synthetic-key");
        }

        var coordinator = new ProviderCommands(journal, Connect);
        var add = new Command(Guid.NewGuid(), "/provider add-deepseek work-deepseek Fixture Credential");
        var configured = await coordinator.ExecuteAsync(add, default);
        await coordinator.ExecuteAsync(add, default);
        check(lookups == 1 && journal.Execute(new(Guid.NewGuid(), "/models")).Message == "work-deepseek/example-model",
            "connection setup discovers routes and replay skips the request");
        var refresh = new Command(Guid.NewGuid(), "/provider refresh work-deepseek");
        var discovered = await coordinator.ExecuteAsync(refresh, default);
        var replay = await coordinator.ExecuteAsync(refresh, default);
        check(configured.Message.StartsWith("Provider connection saved", StringComparison.Ordinal) &&
            discovered.Message == "Discovered 1 models for work-deepseek." && replay.Message == discovered.Message &&
            lookups == 2 && journal.Execute(new(Guid.NewGuid(), "/models")).Message == "work-deepseek/example-model",
            "configured provider refresh publishes discovered routes and replays without new HTTP traffic");

        var profile = journal.Execute(new(Guid.NewGuid(), "/profile planner work-deepseek/example-model"));
        transport.Status = HttpStatusCode.ServiceUnavailable;
        var failed = await coordinator.ExecuteAsync(refresh with { Id = Guid.NewGuid() }, default);
        var reopened = new FixtureJournal(directory);
        var models = reopened.Execute(new(Guid.NewGuid(), "/models"));
        var providers = reopened.Execute(new(Guid.NewGuid(), "/providers"));
        var savedProfile = reopened.Execute(new(Guid.NewGuid(), "/profile"));
        var state = File.ReadAllText(Path.Combine(directory, "fixture.json"));
        var persistedFiles = Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Select(File.ReadAllText).ToArray();
        var visibleMessages = string.Join("\n", failed.Message, providers.Message, models.Message, savedProfile.Message);
        check(profile.Message == "Project model profile saved." &&
            failed.Message.Contains("Temporary") && !failed.Message.Contains("sensitive body") &&
            reopened.Provider("work-deepseek")?.CredentialTarget == "Fixture Credential" &&
            models.Message == "work-deepseek/example-model" && providers.Message.Contains("Temporary") &&
            savedProfile.Message.Contains("example-model") &&
            !state.Contains("synthetic-key") && !state.Contains("sensitive body"),
            "failed provider refresh preserves catalog and profile with redacted diagnostics across restart");
        check(!visibleMessages.Contains("synthetic-key") && !persistedFiles.Any(content => content.Contains("synthetic-key")) &&
            !persistedFiles.Any(content => content.Contains("sensitive body")),
            "provider credential and response body stay out of coordinator messages and persisted artifacts");
    }

    public static async Task VerifyStartupDiscoveryAsync(string directory, Action<bool, string> check)
    {
        var journal = new FixtureJournal(directory);
        var healthy = new ProviderConnection("startup-healthy", "fixture");
        var unavailable = new ProviderConnection("startup-unavailable", "fixture");
        var manual = new ProviderConnection("startup-manual", "fixture", ["manual-model"]);
        var lastSuccess = DateTimeOffset.UnixEpoch;
        foreach (var configuration in new[] { healthy, unavailable, manual })
            journal.SaveProvider(Guid.NewGuid(), configuration);
        journal.SaveProviderRefresh(null, unavailable,
            new(lastSuccess, [new(new(unavailable.Id, "cached-model"), "Cached")]), null);
        journal.SaveProviderRefresh(null, healthy,
            new(lastSuccess, [new(new(healthy.Id, "old-model"), "Old")]), null);

        var contacted = new System.Collections.Concurrent.ConcurrentBag<string>();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var pipe = "HarnessStartupDiscovery." + Guid.NewGuid().ToString("N");
        var server = FixtureServer.RunAsync(directory, pipe, providerFactory: configuration =>
        {
            contacted.Add(configuration.Id);
            return configuration.Id == healthy.Id
                ? new ScriptedConnection(healthy.Id, "new-model", _ => throw new InvalidOperationException("Unexpected completion."))
                : throw new IOException("private credential lookup detail");
        }, serverToken: stop.Token);
        try
        {
            var catalog = (await FixtureClient.SendAsync(pipe, new(Guid.NewGuid(), "/models"), stop.Token)).Models!;
            var status = (await FixtureClient.SendAsync(pipe, new(Guid.NewGuid(), "/providers"), stop.Token)).Message;
            check(contacted.Count == 2 && contacted.Contains(healthy.Id) && contacted.Contains(unavailable.Id) &&
                catalog.Contains(new(healthy.Id, "new-model")) && !catalog.Contains(new(healthy.Id, "old-model")) &&
                catalog.Contains(new(unavailable.Id, "cached-model")) && catalog.Contains(new(manual.Id, "manual-model")) &&
                status.Contains("credential or transport unavailable · 1 models · last refreshed 1970-01-01") &&
                !status.Contains("private credential lookup detail"),
                "coordinator startup independently refreshes configured catalogs and preserves failed and manual lists");
        }
        finally
        {
            await stop.CancelAsync();
            try { await server; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        }
    }

    public static async Task VerifyRunAsync(string repository, Action<bool, string> check, bool manual = false)
    {
        var directory = Path.Combine(Path.GetDirectoryName(repository)!, manual ? "manual-provider-run" : "provider-run");
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        var journal = new FixtureJournal(directory);
        journal.SetCatalog(CsvCodingFixture.AvailableRoutes(projectLaunch: true));
        var basis = await CodingRun.Git(repository, "rev-parse", "HEAD");
        journal.Execute(new(Guid.NewGuid(), "", new(repository, basis)), new(repository, basis, false));
        var denied = journal.Execute(new(Guid.NewGuid(), "/run-csv-live"));
        check(denied.Run == null, "provider launch requires explicit routes for all roles");
        var roles = new System.Collections.Concurrent.ConcurrentBag<string>();
        PlanningPolicy? expectedPolicy = null;
        DateTimeOffset? expectedDeadline = null;
        using var transport = new ContractTransport
        {
            ExpectedMaximum = 128,
            RejectDiscovery = manual,
            Complete = input =>
            {
                var separator = input.IndexOf("\n\n", StringComparison.Ordinal);
                using var request = JsonDocument.Parse(input[(separator + 2)..]);
                if (request.RootElement.TryGetProperty("validationError", out _))
                {
                    roles.Add("planner");
                    var context = request.RootElement.GetProperty("planning");
                    if (context.GetProperty("policyRevision").GetInt64() != expectedPolicy?.Revision ||
                        context.GetProperty("userInstructions").GetString() != expectedPolicy?.Instructions ||
                        context.GetProperty("skill").Deserialize<PlanningSkillSnapshot>() != expectedPolicy?.Skill ||
                        context.GetProperty("deadline").GetDateTimeOffset() != expectedDeadline)
                        throw new InvalidOperationException("Planner did not receive the persisted deadline, skill, and user policy.");
                    return JsonSerializer.Serialize(new PlannedTask[]
                    {
                        new("format", "Shared schema", [], "Validate header", EstimatedMinutes: 5, ReviewEstimatedMinutes: 1),
                        new("export", "Exporter schema", ["format"], "Verify exporter", EstimatedMinutes: 10, ReviewEstimatedMinutes: 2),
                        new("import", "Importer schema", ["format"], "Verify importer", EstimatedMinutes: 10, ReviewEstimatedMinutes: 2),
                        new("roundtrip", "Round trip", ["export", "import"], "Round trip", EstimatedMinutes: 5, ReviewEstimatedMinutes: 1)
                    });
                }
                if (request.RootElement.TryGetProperty("revision", out _))
                {
                    roles.Add("reviewer");
                    return "approve";
                }
                roles.Add("worker");
                return "id,name";
            }
        };
        using var http = new HttpClient(transport);
        IModelConnection Connect(ProviderConnection route)
        {
            if (route.CredentialTarget != "Test Credential") throw new InvalidOperationException("Wrong credential target.");
            return new DeepSeekConnection(route.Id, http, () => "synthetic-key");
        }
        var commands = new ProviderCommands(journal, Connect);
        var configure = manual ? "add-deepseek-manual" : "add-deepseek";
        await commands.ExecuteAsync(new(Guid.NewGuid(), $"/provider {configure} coding Test Credential"), default);
        var capacityCommand = new Command(Guid.NewGuid(), "/provider capacity coding 2");
        var capacitySaved = await commands.ExecuteAsync(capacityCommand, default);
        var capacityReplay = await commands.ExecuteAsync(capacityCommand with { Text = "/provider capacity coding 1" }, default);
        var invalidCapacity = await commands.ExecuteAsync(new(Guid.NewGuid(), "/provider capacity coding 21"), default);
        var missingProvider = await commands.ExecuteAsync(new(Guid.NewGuid(), "/provider capacity missing 1"), default);
        check(capacitySaved.Message.Contains("2 concurrent turns", StringComparison.Ordinal) &&
            capacityReplay == capacitySaved && invalidCapacity.Message.Contains("1 through 20", StringComparison.Ordinal) &&
            missingProvider.Message == "Provider connection not configured." &&
            journal.Execute(new(Guid.NewGuid(), "/providers")).Message.Contains("max 2 concurrent turns", StringComparison.Ordinal),
            "provider concurrency can be configured, validated, listed, and replayed idempotently");
        if (manual)
        {
            var import = new Command(Guid.NewGuid(), "/provider set-models coding example-model Vendor/Other");
            var imported = await commands.ExecuteAsync(import, default);
            var replay = await commands.ExecuteAsync(import with { Text = "/provider set-models coding wrong" }, default);
            var invalid = await commands.ExecuteAsync(new(Guid.NewGuid(), "/provider set-models coding duplicate duplicate"), default);
            var reopened = new FixtureJournal(directory);
            check(imported.Message == "Saved 2 manual models for coding." && replay.Message == imported.Message &&
                invalid.Message.Contains("distinct") &&
                reopened.Execute(new(Guid.NewGuid(), "/providers")).Message.Contains("manual · 2 models") &&
                reopened.Execute(new(Guid.NewGuid(), "/models")).Models!.SequenceEqual(
                    [new("coding", "example-model"), new("coding", "Vendor/Other")]),
                "manual catalog labels its source, survives restart, and retains exact IDs after replay or invalid import");
        }
        else
        {
            await commands.ExecuteAsync(new(Guid.NewGuid(), "/provider refresh coding"), default);
            var discoveriesBeforeReconfigure = transport.DiscoveryRequests;
            await commands.ExecuteAsync(new(Guid.NewGuid(), "/provider add-deepseek coding Test Credential"), default);
            check(transport.DiscoveryRequests == discoveriesBeforeReconfigure + 1 &&
                journal.Provider("coding")?.MaxConcurrentTurns == 2,
                "reconfiguring a provider retains its capacity setting and still refreshes its catalog");
        }
        foreach (var role in new[] { "planner", "workers", "reviewer" })
            journal.Execute(new(Guid.NewGuid(), $"/profile {role} coding/example-model"));
        var tooSmall = journal.Execute(new(Guid.NewGuid(), "/run-csv-live 150 128")).Run!;
        try
        {
            await CsvCodingFixture.RunAsync(repository, Path.Combine(directory, "rejected-trees"), false, journal,
                project: tooSmall.Project, runId: tooSmall.Id, connect: Connect);
            throw new InvalidOperationException("Expected budget rejection before dispatch.");
        }
        catch (TokenBudgetExceededException)
        {
            check(transport.CompletionRequests == 0, "insufficient provider budget blocks HTTP completion before dispatch");
        }
        journal.RecordCodingEvent("budget exhausted", terminal: true);
        var launch = journal.Execute(new(Guid.NewGuid(), "/run-csv-live 4096 128"));
        var run = launch.Run ?? throw new InvalidOperationException(launch.Message);
        await commands.ExecuteAsync(new(Guid.NewGuid(), "/provider capacity coding none"), default);
        var afterCapacityEdit = new FixtureJournal(directory);
        check(run.RunProviders?.Single().MaxConcurrentTurns == 2 &&
            afterCapacityEdit.Snapshot()?.RunProviders?.Single().MaxConcurrentTurns == 2 &&
            afterCapacityEdit.Provider("coding")?.MaxConcurrentTurns == null,
            "a run keeps its provider capacity snapshot after settings change and journal reopen");
        journal.Execute(new(Guid.NewGuid(), "/deadline 7d"));
        journal.Execute(new(Guid.NewGuid(), "", LoadPlanningSkill: new(run.Id, "Parallel.md", "# Method\nPrefer parallel work.")));
        journal.Execute(new(Guid.NewGuid(), "/planning instructions Keep shared interfaces stable."));
        if (manual)
        {
            await commands.ExecuteAsync(new(Guid.NewGuid(), "/provider set-models coding replacement"), default);
            journal = new FixtureJournal(directory);
            check(journal.Snapshot()?.RunProviders?.Single().ManualModelIds?.Contains("example-model") == true &&
                journal.Execute(new(Guid.NewGuid(), "/models")).Models!.SequenceEqual([new("coding", "replacement")]),
                "manual catalog replacement preserves the active run's saved routes");
        }
        var policySnapshot = journal.Snapshot()!;
        expectedPolicy = policySnapshot.Policy;
        expectedDeadline = policySnapshot.Staffing!.Deadline;
        var result = await CsvCodingFixture.RunAsync(repository, Path.Combine(directory, "trees"), false, journal,
            project: run.Project, runId: run.Id, connect: Connect);
        var usageReply = journal.Execute(new(Guid.NewGuid(), "/usage"));
        var usage = usageReply.Usage;
        var usageAttempts = usageReply.Breakdown!.Attempts!;
        var settled = journal.Execute(new(Guid.NewGuid(), "/budget")).Budget;
        var revision = await CodingRun.Git(repository, "rev-parse", $"refs/heads/harness/run-{run.Id:N}");
        check(journal.Snapshot()?.Events.Any(item => item.Kind == "Automatic worker limit" &&
            item.Text.StartsWith("2 to 1 · estimated 00:30:00", StringComparison.Ordinal)) == true &&
            journal.Snapshot()?.Staffing?.Recommendation?.Duration == TimeSpan.Zero,
            "planner estimates drive staffing for the persisted deadline and final publication removes remaining work");
        check(result == 0 && run.RunProviders?.Single().Id == "coding" &&
            roles.Count(role => role == "planner") == 1 && roles.Count(role => role == "worker") == 3 &&
            roles.Count(role => role == "reviewer") == 1 &&
            settled is { Limit: 4096, Settled: 700, Reserved: 0, Remaining: 3396 } && usage is { Attempts: 5, Input: 500, Output: 200 } &&
            usageAttempts.Length == 5 && usageAttempts.All(item => !string.IsNullOrWhiteSpace(item.Purpose)) &&
            usageAttempts.Any(item => item.Role == "planner" && item.Purpose == "planner JSON plan") &&
            usageAttempts.Count(item => item.Role == "worker" && item.Purpose!.StartsWith("worker task", StringComparison.Ordinal)) == 3 &&
            usageAttempts.Any(item => item.Role == "reviewer") &&
            journal.Snapshot()!.Events.Any(entry => entry.Text.StartsWith($"review {revision} approved coding example-model",
                StringComparison.Ordinal)) && await CodingRun.Git(repository, "rev-parse", "HEAD") == basis,
            manual ? "manual catalog routes all roles and publishes the verified commit without discovery" :
                "provider-backed project routes each role through HTTP and publishes the verified commit");
    }

    public static async Task VerifyContextWindowRejectionAsync(string repository, Action<bool, string> check)
    {
        repository = Path.GetFullPath(repository);
        var directory = Path.Combine(Path.GetDirectoryName(repository)!, "provider-context-rejection");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var transport = new ContractTransport { ListedContext = 300, ListedMaximum = 16 };
        using var http = new HttpClient(transport);
        var pipe = "HarnessContext." + Guid.NewGuid().ToString("N");
        var server = FixtureServer.RunAsync(directory, pipe,
            providerFactory: provider => new DeepSeekConnection(provider.Id, http, () => "synthetic-key"),
            serverToken: timeout.Token);
        Task<Reply> Send(string text) => FixtureClient.SendAsync(pipe, new(Guid.NewGuid(), text), timeout.Token);
        try
        {
            var basis = await CodingRun.Git(repository, "rev-parse", "HEAD");
            await FixtureClient.SendAsync(pipe, new(Guid.NewGuid(), "", new(repository, basis)), timeout.Token);
            await Send("/provider add-deepseek limited TestCredential");
            await Send("/provider refresh limited");
            foreach (var role in new[] { "planner", "workers", "reviewer" })
                await Send($"/profile {role} limited/example-model");
            var launch = await Send("/run-csv-live 4096 16");
            var run = launch.Run
                ?? throw new InvalidOperationException($"Context-window test did not start a run: {launch.Message}");
            Reply status;
            do
            {
                await Task.Delay(50, timeout.Token);
                status = await Send("/status");
            }
            while (status.Run?.Lifecycle == RunLifecycle.Running);

            var finalText = status.Run?.Events.LastOrDefault()?.Text ?? "";
            check(status.Run is { Lifecycle: RunLifecycle.Rejected } rejected && rejected.Id == run.Id &&
                finalText.Contains("limited/example-model", StringComparison.Ordinal) &&
                finalText.Contains("context window of 300", StringComparison.Ordinal) &&
                finalText.Contains("estimated at", StringComparison.Ordinal) &&
                status.Usage?.Attempts == 0 && transport.CompletionRequests == 0,
                "coordinator reports compact handoff still exceeds context before reserving or dispatching");
        }
        finally
        {
            await timeout.CancelAsync();
            try { await server; }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
        }
    }

    public static async Task VerifyCancellationAsync(string repository, Action<bool, string> check)
    {
        var directory = Path.Combine(Path.GetDirectoryName(repository)!, "provider-cancel");
        var pipe = "HarnessProviderCancel." + Guid.NewGuid().ToString("N");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var transport = new ContractTransport { HoldCompletion = true, ExpectedMaximum = 256 };
        using var http = new HttpClient(transport);
        var server = FixtureServer.RunAsync(directory, pipe,
            providerFactory: provider => new DeepSeekConnection(provider.Id, http, () => "synthetic-key"),
            serverToken: timeout.Token);

        Task<Reply> Send(string text, Guid? id = null) =>
            FixtureClient.SendAsync(pipe, new Command(id ?? Guid.NewGuid(), text), timeout.Token);
        try
        {
            var basis = await CodingRun.Git(repository, "rev-parse", "HEAD");
            await FixtureClient.SendAsync(pipe, new(Guid.NewGuid(), "", new(repository, basis)), timeout.Token);
            await Send("/provider add-deepseek cancel-test TestCredential");
            await Send("/provider refresh cancel-test");
            foreach (var role in new[] { "planner", "workers", "reviewer" })
                await Send($"/profile {role} cancel-test/example-model");
            var run = (await Send("/run-csv-live 4096 256")).Run!;
            await transport.CompletionStarted.Task.WaitAsync(timeout.Token);
            var prompt = await Send("/cancel");
            check(prompt.Message.Contains(run.Id.ToString()) && !transport.CompletionCancelled.Task.IsCompleted,
                "provider cancellation waits for run ID confirmation");
            var id = Guid.NewGuid();
            var cancelled = await Send($"/cancel {run.Id}", id);
            await transport.CompletionCancelled.Task.WaitAsync(timeout.Token);
            UsageSummary? usage;
            do
            {
                var status = await Send("/status");
                usage = (await Send("/usage")).Usage;
                if (status.Run?.Events.Any(entry => entry.Text == "cancel settled") == true) break;
                await Task.Delay(50, timeout.Token);
            } while (true);
            var replay = await Send($"/cancel {run.Id}", id);
            var reopenedJournal = new FixtureJournal(directory);
            var reopened = reopenedJournal.Execute(new(Guid.NewGuid(), "/usage")).Usage;
            var reserved = reopenedJournal.Execute(new(Guid.NewGuid(), "/budget")).Budget;
            var integration = await GitIntegration.RunAsync(repository, "show-ref", "--verify", $"refs/heads/harness/run-{run.Id:N}");
            check(cancelled.Run?.Lifecycle == RunLifecycle.Cancelled && replay.Message == cancelled.Message &&
                replay.Run?.Events.Length == cancelled.Run.Events.Length &&
                usage is { Attempts: 1, Unresolved: 1, UnknownUsage: 1, KnownTotal: null } &&
                reopened is { Attempts: 1, Unresolved: 1, UnknownUsage: 1, KnownTotal: null } &&
                reserved is { Limit: 4096, Settled: 0, Reserved: > 256 } &&
                transport.CompletionRequests == 1 && integration.ExitCode != 0 && !server.IsCompleted,
                "confirmed pipe cancellation aborts one HTTP request and preserves unknown usage without publishing");
        }
        finally
        {
            await timeout.CancelAsync();
            try { await server; }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
        }
    }

    public static async Task RunCrashServerAsync(string directory, string pipe)
    {
        using var transport = new ContractTransport
        {
            HoldCompletion = true,
            ExpectedMaximum = 256,
            OnCompletionDispatch = () => File.AppendAllLines(Path.Combine(directory, "completion-dispatches.log"), ["POST"])
        };
        using var http = new HttpClient(transport);
        await FixtureServer.RunAsync(directory, pipe,
            providerFactory: provider => new DeepSeekConnection(provider.Id, http, () => "synthetic-key"));
    }

    public static async Task VerifyDispatchCrashAsync(string repository, Action<bool, string> check)
    {
        var directory = Path.Combine(Path.GetDirectoryName(repository)!, "provider-dispatch-crash");
        var pipe = "HarnessProviderCrash." + Guid.NewGuid().ToString("N");
        var executable = Environment.ProcessPath ?? throw new IOException("Missing crash fixture executable.");
        string[] arguments = ["--provider-crash-server", directory, pipe];
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            arguments = [typeof(DeepSeekContracts).Assembly.Location, .. arguments];
        var start = SupervisedProcess.StartInfo(executable, directory, arguments);
        Directory.CreateDirectory(directory);
        var dispatches = Path.Combine(directory, "completion-dispatches.log");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        var journalPath = Path.Combine(directory, "fixture.json");
        FixtureJournal.State ReadState() =>
            JsonSerializer.Deserialize<FixtureJournal.State>(File.ReadAllBytes(journalPath))!;
        Task<Reply> Send(string text) => FixtureClient.SendAsync(pipe, new(Guid.NewGuid(), text), token);
        System.Diagnostics.Process Start() =>
            System.Diagnostics.Process.Start(start) ?? throw new IOException("Could not start crash fixture.");
        async Task Stop(System.Diagnostics.Process process)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(token);
        }

        var basis = await CodingRun.Git(repository, "rev-parse", "HEAD");
        using var original = Start();
        FixtureRun run;
        ModelAttempt invoked;
        try
        {
            await FixtureClient.SendAsync(pipe, new(Guid.NewGuid(), "", new(repository, basis)), token);
            await Send("/provider add-deepseek crash-test TestCredential");
            await Send("/provider refresh crash-test");
            foreach (var role in new[] { "planner", "workers", "reviewer" })
                await Send($"/profile {role} crash-test/example-model");
            run = (await Send("/run-csv-live 4096 256")).Run!;
            while (!File.Exists(dispatches) || new FileInfo(dispatches).Length == 0)
                await Task.Delay(50, token);
            invoked = ReadState().Attempts!.Single();
            check(invoked.Outcome == AttemptOutcome.Invoked && invoked.RunId == run.Id,
                "provider request was dispatched with durable invocation before coordinator termination");
        }
        finally { await Stop(original); }

        var integrationRef = $"refs/heads/harness/run-{run.Id:N}";
        var before = await GitIntegration.RunAsync(repository, "show-ref", "--verify", integrationRef);
        for (var restart = 0; restart < 2; restart++)
        {
            using var replacement = Start();
            try
            {
                var status = await Send("/status");
                var observed = ReadState().Attempts!.Single();
                var usage = (await Send("/usage")).Usage;
                var budget = (await Send("/budget")).Budget;
                var report = (await Send("/report")).Report;
                var after = await GitIntegration.RunAsync(repository, "show-ref", "--verify", integrationRef);
                check(status.Run is { Lifecycle: RunLifecycle.Rejected } && status.Run.Id == run.Id &&
                    status.Run.Events.Count(entry => entry.Kind == "Provider reconciliation required" &&
                        entry.Text.Contains(invoked.Id.ToString("D"), StringComparison.Ordinal)) == 1 &&
                    observed == (invoked with { Outcome = AttemptOutcome.Unknown }) &&
                    usage is { Attempts: 1, Unresolved: 1, UnknownUsage: 1, KnownTotal: null } &&
                    budget is { Settled: 0 } && budget.Reserved == invoked.ReservedTokens &&
                    report is { AcceptedCommit: null } && before.ExitCode != 0 && before.ExitCode == after.ExitCode &&
                    await CodingRun.Git(repository, "rev-parse", "HEAD") == basis &&
                    File.ReadAllLines(dispatches).SequenceEqual(["POST"]),
                    $"restart {restart + 1} preserves one uncertain provider attempt without another dispatch");
            }
            finally { await Stop(replacement); }
        }
    }

    public static async Task VerifyProposalAsync(string directory, Action<bool, string> check)
    {
        var repository = Path.Combine(directory, "proposal-source");
        Directory.CreateDirectory(repository);
        const string file = "greeting.cs";
        const string original = "public static class Greeting { public const string Text = \"hello\"; }";
        await File.WriteAllTextAsync(Path.Combine(repository, file), original);
        await CodingRun.Git(repository, "init", "-b", "main");
        await CodingRun.Git(repository, "add", file);
        await CodingRun.Git(repository, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid", "commit", "-m", "Seed");
        var basis = await CodingRun.Git(repository, "rev-parse", "HEAD");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var transport = new ContractTransport
        {
            ExpectedMaximum = 1024,
            Complete = input =>
            {
                using var request = JsonDocument.Parse(input[(input.IndexOf("\n\n", StringComparison.Ordinal) + 2)..]);
                var body = request.RootElement;
                if (body.GetProperty("fragment").GetString() != "hello" ||
                    body.GetProperty("requiredText").GetString() != "welcome" || input.Contains("public static class"))
                    throw new InvalidOperationException("Proposal sent unexpected source context.");
                return "welcome";
            }
        };
        using var http = new HttpClient(transport);
        var pipe = "HarnessProposal." + Guid.NewGuid().ToString("N");
        using var originalStop = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var state = Path.Combine(directory, "proposal-state");
        var server = FixtureServer.RunAsync(state, pipe,
            providerFactory: provider => new DeepSeekConnection(provider.Id, http, () => "synthetic-key"),
            serverToken: originalStop.Token);
        Task<Reply> Send(string text) => FixtureClient.SendAsync(pipe, new(Guid.NewGuid(), text), timeout.Token);
        try
        {
            await FixtureClient.SendAsync(pipe, new(Guid.NewGuid(), "", new(repository, basis)), timeout.Token);
            await Send("/provider add-deepseek editing TestCredential");
            await Send("/provider refresh editing");
            await Send("/profile workers editing/example-model");

            var launch = await FixtureClient.SendAsync(pipe, new(Guid.NewGuid(), "",
                EditProject: new(file, "hello", "", "Use a friendlier greeting.", "welcome")), timeout.Token);
            var run = launch.Run ?? throw new InvalidOperationException(launch.Message);
            ToolAction? pending;
            while ((pending = (await Send("/approvals")).Approvals?.SingleOrDefault()) == null)
                await Task.Delay(50, timeout.Token);
            check(pending.ProposedText == "welcome" && pending.Target == "task:edit" &&
                await File.ReadAllTextAsync(pending.WorkspacePath!, timeout.Token) == original,
                "provider proposal is visible while the exact worktree file remains unwritten");
            await originalStop.CancelAsync();
            try { await server; }
            catch (OperationCanceledException) when (originalStop.IsCancellationRequested) { }
            var discoveriesBeforeRestart = transport.DiscoveryRequests;
            server = FixtureServer.RunAsync(state, pipe,
                providerFactory: provider => new DeepSeekConnection(provider.Id, http, () => "synthetic-key"),
                serverToken: timeout.Token);
            var recovered = (await Send("/approvals")).Approvals?.SingleOrDefault();
            check(recovered?.Id == pending.Id && recovered.ExpectedSha256 == pending.ExpectedSha256 &&
                recovered.ProposedText == pending.ProposedText && transport.CompletionRequests == 1 &&
                transport.DiscoveryRequests == discoveriesBeforeRestart + 1,
                "restart preserves the proposal and approval without repeating provider dispatch");
            await Send($"/approve {pending.Id}");
            Reply report;
            while ((report = await Send("/report")).Report == null)
                await Task.Delay(50, timeout.Token);
            var revision = report.Report.AcceptedCommit;
            check(revision != null && report.Report.RunId == run.Id &&
                report.Report.Usage is { Attempts: 1, KnownTotal: 140 } && transport.CompletionRequests == 1 &&
                report.Run!.Events.Any(item => item.Text == $"recovered proposal {pending.Id} written") &&
                (await CodingRun.Git(repository, "show", $"{revision}:{file}")).Contains("\"welcome\"") &&
                await File.ReadAllTextAsync(Path.Combine(repository, file), timeout.Token) == original &&
                await CodingRun.Git(repository, "rev-parse", "HEAD") == basis,
                "approved provider proposal publishes the verified non-CSV edit without changing the checkout");
        }
        finally
        {
            await timeout.CancelAsync();
            try { await server; }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
        }
    }

    private sealed class ContractTransport : HttpMessageHandler
    {
        public int? ExpectedMaximum { get; init; }
        public int ListedContext { get; init; } = 2048;
        public int? ListedMaximum { get; init; }
        public string[]? ListedCapabilities { get; set; }
        public bool RejectDiscovery { get; init; }
        public bool HoldCompletion { get; init; }
        public bool ReturnStreaming { get; set; } = true;
        public Action? OnCompletionDispatch { get; init; }
        public TaskCompletionSource CompletionStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CompletionCancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int completionRequests;
        private int discoveryRequests;
        public int CompletionRequests => Volatile.Read(ref completionRequests);
        public int DiscoveryRequests => Volatile.Read(ref discoveryRequests);
        public Func<string, string>? Complete { get; init; }
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.RequestUri?.Host != "api.deepseek.com" || request.RequestUri.Scheme != "https" ||
                request.Headers.Authorization?.Scheme != "Bearer" || request.Headers.Authorization.Parameter != "synthetic-key")
                throw new InvalidOperationException("Wrong HTTPS endpoint or authentication scheme.");
            if (request.Content != null &&
                (await request.Content.ReadAsStringAsync(cancellationToken)).Contains("synthetic-key", StringComparison.Ordinal))
                throw new InvalidOperationException("Provider credential was included in the request body.");
            if (Status != HttpStatusCode.OK)
                return new(Status) { Content = new StringContent("sensitive body synthetic-key") };
            if (request.Method == HttpMethod.Get && request.RequestUri.AbsolutePath == "/models")
            {
                Interlocked.Increment(ref discoveryRequests);
                if (RejectDiscovery) throw new InvalidOperationException("Manual catalog issued a discovery request.");
                return new(Status) { Content = new StringContent(JsonSerializer.Serialize(new
                {
                    data = new[] { new { id = "example-model", name = "Example", context_window = ListedContext,
                        max_output_tokens = ListedMaximum, capabilities = ListedCapabilities } }
                })) };
            }
            if (request.Method != HttpMethod.Post || request.RequestUri.AbsolutePath != "/chat/completions" ||
                request.Content == null)
                throw new InvalidOperationException("Wrong chat endpoint.");
            using var input = JsonDocument.Parse(await request.Content.ReadAsStringAsync(cancellationToken));
            if (ExpectedMaximum is { } maximum && input.RootElement.GetProperty("max_tokens").GetInt32() != maximum)
                throw new InvalidOperationException("Completion maximum missing or incorrect.");
            Interlocked.Increment(ref completionRequests);
            OnCompletionDispatch?.Invoke();
            if (HoldCompletion)
            {
                CompletionStarted.TrySetResult();
                try { await Task.Delay(Timeout.Infinite, cancellationToken); }
                finally { CompletionCancelled.TrySetResult(); }
            }
            if (input.RootElement.GetProperty("stream").GetBoolean())
            {
                if (!ReturnStreaming || input.RootElement.GetProperty("stream_options").GetProperty("include_usage").GetBoolean() != true)
                    throw new InvalidOperationException("Streaming usage was not requested.");
                var streamPrompt = input.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()!;
                var model = input.RootElement.GetProperty("model").GetString();
                string requestId;
                string responseText;
                if (Complete != null && model == "example-model")
                {
                    requestId = Guid.NewGuid().ToString("N");
                    responseText = Complete(streamPrompt);
                }
                else if (model == "example-model" && streamPrompt == "hello")
                {
                    requestId = "stream-turn";
                    responseText = "ready";
                }
                else throw new InvalidOperationException("Wrong selected model or input.");
                var first = JsonSerializer.Serialize(new { id = requestId, model = "example-resolved",
                    choices = new[] { new { delta = new { content = responseText }, finish_reason = (string?)null } } });
                var last = JsonSerializer.Serialize(new { id = requestId, model = "example-resolved",
                    choices = new[] { new { delta = new { }, finish_reason = "stop" } } });
                var usage = JsonSerializer.Serialize(new { id = requestId, model = "example-resolved", choices = Array.Empty<object>(),
                    usage = new { prompt_tokens = 100, completion_tokens = 40, total_tokens = 140,
                        prompt_cache_hit_tokens = 30, prompt_cache_miss_tokens = 70,
                        completion_tokens_details = new { reasoning_tokens = 10 } } });
                var stream = $"data: {first}\n\ndata: {last}\n\ndata: {usage}\n\ndata: [DONE]\n\n";
                return new(Status) { Content = new StringContent(stream, System.Text.Encoding.UTF8, "text/event-stream") };
            }
            var prompt = input.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()!;
            if (Complete != null && input.RootElement.GetProperty("model").GetString() == "example-model")
                return new(Status) { Content = new StringContent(JsonSerializer.Serialize(new
                {
                    id = Guid.NewGuid().ToString("N"), model = "example-model",
                    choices = new[] { new { message = new { content = Complete(prompt) }, finish_reason = "stop" } },
                    usage = new { prompt_tokens = 100, completion_tokens = 40, total_tokens = 140 }
                })) };
            if (input.RootElement.GetProperty("model").GetString() != "example-model" ||
                input.RootElement.GetProperty("messages")[0].GetProperty("content").GetString() != "hello")
                throw new InvalidOperationException("Wrong selected model or input.");
            return new(Status)
            {
                Content = new StringContent("""
                    {"id":"example-turn","model":"example-resolved","choices":[{"message":{"content":"ready"},"finish_reason":"stop"}],
                      "usage":{"prompt_tokens":100,"completion_tokens":40,"total_tokens":140,"prompt_cache_hit_tokens":30,
                        "prompt_cache_miss_tokens":70,"completion_tokens_details":{"reasoning_tokens":10}}}
                    """)
            };
        }
    }
}
