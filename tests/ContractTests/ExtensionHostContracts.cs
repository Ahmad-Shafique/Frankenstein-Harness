using System.Text.Json;
using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

internal static class ExtensionHostContracts
{
    private const string ExtensionSkillMarkdown = "# CSV planning\nPrefer bounded, independently verifiable tasks.";
    private static string ProcessPath => Environment.ProcessPath ?? throw new IOException("No test process path.");
    private static string AssemblyPath => typeof(ExtensionHostContracts).Assembly.Location;
    private static bool HostedByDotnet => Path.GetFileNameWithoutExtension(ProcessPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase);

    private static string[] Endpoint(string mode, string log) =>
        HostedByDotnet ? [AssemblyPath, "--extension-endpoint", mode, log] : ["--extension-endpoint", mode, log];

    /// <summary>An extension implemented against the published wire format, run as a separate process.</summary>
    public static async Task ServeAsync(string mode, string log)
    {
        var stdin = Console.In;
        var stdout = Console.Out;
        await ExtensionWire.ServeAsync(stdin, stdout, async (request, cancellationToken) =>
        {
            File.AppendAllText(log, request.Method + Environment.NewLine);
            if (mode == "crash") Environment.Exit(7);
            var text = request.Arguments?["text"]?.GetValue<string>() ?? "";
            var contributionId = request.Arguments?["contributionId"]?.GetValue<string>() ?? "";
            var maxOutputTokens = request.Arguments?["maxOutputTokens"]?.GetValue<int>() ?? 0;
            if (request.Method == "initialize")
                return new { protocol = mode == "badprotocol" ? "HarnessExtension/2" : ExtensionWire.Protocol,
                    apiVersion = mode == "badversion" ? "2.0" : "1.0" };
            if (mode == "hang") { await Task.Delay(Timeout.Infinite, cancellationToken); return null; }
            if (mode == "slow" && request.Method == "provider.turn") await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            if (mode == "skills" && request.Method == "skill.read")
            {
                if (contributionId == "planning-tools.empty") return new { markdown = "  \n" };
                if (contributionId == "planning-tools.malformed") return new { markdown = new[] { "not a string" } };
                return new { markdown = ExtensionSkillMarkdown };
            }
            return request.Method switch
            {
                "command.execute" => new { message = $"echo: {text}" },
                "provider.list" => new { models = new[] { new { id = "echo-model", displayName = "Echo model",
                    contextWindow = 8192, maxOutputTokens = 23 } } },
                "provider.turn" => new { text = maxOutputTokens switch
                    {
                        1 => "x",
                        16 => "echo reply",
                        23 => "extension answer uses multiple tokens",
                        4096 => "fallback answer",
                        _ => $"unexpected output cap {maxOutputTokens}"
                    }, requestId = Guid.NewGuid().ToString("N") },
                "skill.list" => new[] { new { id = "planning-tools.plan", name = "CSV planning",
                    description = "Choose bounded, verifiable tasks." } },
                "skill.read" => new { markdown = contributionId == "planning-tools.plan" ? ExtensionSkillMarkdown : "" },
                "tool.invoke" => new { result = new { value = "alpha" } },
                "hook.run" => new { message = "hook ran" },
                _ => throw new InvalidOperationException("Unsupported method " + request.Method + ".")
            };
        }, default);
    }

    private static void Install(string directory, string id, string mode, string log, string? extra = null)
    {
        var folder = Path.Combine(directory, "extensions", id);
        Directory.CreateDirectory(folder);
        var manifest = new
        {
            id, version = "1.0.0", hostApiVersion = "1.0", requiredPrivileges = new[] { ExtensionPrivileges.Process },
            executable = ProcessPath, arguments = Endpoint(mode, log),
            contributions = new object[]
            {
                new { id = id + ".provider", kind = "provider", name = "Echo provider" },
                new { id = id + ".ping", kind = "command", name = id == "echo" ? "ping" : "boom", description = "Answer with its argument" },
                new { id = id + ".notify", kind = "hook", name = "Run finished" }
            }
        };
        File.WriteAllText(Path.Combine(folder, "manifest.json"), JsonSerializer.Serialize(manifest,
            new JsonSerializerOptions { WriteIndented = true }) + (extra ?? ""));
    }

    private static void InstallPlanningSkill(string directory, string log, bool includeInvalidFixtures = false)
    {
        const string id = "planning-tools";
        var folder = Path.Combine(directory, "extensions", id);
        Directory.CreateDirectory(folder);
        var contributions = new List<object>
        {
            new { id = "planning-tools.plan", kind = "skill", name = "CSV planning",
                description = "Choose bounded, verifiable tasks." }
        };
        if (includeInvalidFixtures)
        {
            contributions.Add(new { id = "planning-tools.empty", kind = "skill", name = "Empty skill",
                description = "Fixture with no body." });
            contributions.Add(new { id = "planning-tools.malformed", kind = "skill", name = "Malformed skill",
                description = "Fixture with an invalid body shape." });
        }
        var manifest = new
        {
            id, version = "1.0.0", hostApiVersion = "1.0", requiredPrivileges = new[] { ExtensionPrivileges.Process },
            executable = ProcessPath, arguments = Endpoint("skills", log),
            contributions
        };
        File.WriteAllText(Path.Combine(folder, "manifest.json"), JsonSerializer.Serialize(manifest,
            new JsonSerializerOptions { WriteIndented = true }));
    }

    private static async Task VerifyPlanningSkillsAsync(string directory, TimeSpan timeout, Action<bool, string> check)
    {
        var fixture = Path.Combine(directory, "planning-skill-case");
        Directory.CreateDirectory(fixture);
        var log = Path.Combine(fixture, "skill-requests.log");
        InstallPlanningSkill(fixture, log, includeInvalidFixtures: true);
        var journal = new FixtureJournal(fixture);
        var factories = BuiltInProviderFactories.Registry();
        using var runtime = new ExtensionRuntime(journal, factories, Path.Combine(fixture, "extensions"), timeout);
        await runtime.LoadAsync();

        var listed = await runtime.ExecuteAsync(new(Guid.NewGuid(), "/extension skills"), default);
        var listingIsLazy = !File.Exists(log) && listed.Message.Contains("planning-tools.plan", StringComparison.Ordinal) &&
            listed.Message.Contains("Choose bounded, verifiable tasks.", StringComparison.Ordinal) &&
            !listed.Message.Contains(ExtensionSkillMarkdown, StringComparison.Ordinal);

        using var http = new HttpClient();
        var providers = new ProviderCommands(journal,
            configuration => factories.Create(configuration, new ProviderFactoryContext(http, null)), factories.Contains);
        _ = await FixtureServer.DispatchCommandAsync(journal, runtime, providers,
            new(Guid.NewGuid(), "/goal use the CSV planning skill"), default);
        var run = journal.Snapshot()!;
        var command = new Command(Guid.NewGuid(), "/extension skill load planning-tools.plan", ExpectedRunId: run.Id);
        var loaded = await runtime.ExecuteAsync(command, default);
        var replayed = await runtime.ExecuteAsync(command, default);
        var requestCount = File.Exists(log) ? File.ReadAllLines(log).Count(line => line == "skill.read") : 0;
        var restored = new FixtureJournal(fixture).Snapshot()?.Policy?.Skill;
        check(listingIsLazy && runtime.Registry.Status("planning-tools") is { State: ExtensionState.Active } &&
            loaded.Run?.Id == run.Id && loaded.Run.Policy?.Skill is { Name: "CSV planning", Markdown: ExtensionSkillMarkdown,
                Sha256.Length: 64 } skill &&
            ReferenceEquals(loaded, replayed) && requestCount == 1 &&
            restored is { Name: "CSV planning", Markdown: ExtensionSkillMarkdown } && restored.Sha256 == skill.Sha256,
            "an extension skill is listed from its manifest, loaded on explicit selection, pinned to the run, persisted and replayed without a second process call");

        var savedSkill = journal.Snapshot()?.Policy?.Skill;
        var readsBeforeFailures = requestCount;
        var missing = await runtime.ExecuteAsync(new(Guid.NewGuid(), "/extension skill load no.such.skill",
            ExpectedRunId: run.Id), default);
        var emptyCommand = new Command(Guid.NewGuid(), "/extension skill load planning-tools.empty", ExpectedRunId: run.Id);
        var empty = await runtime.ExecuteAsync(emptyCommand, default);
        var emptyReplay = await runtime.ExecuteAsync(emptyCommand, default);
        var malformed = await runtime.ExecuteAsync(new(Guid.NewGuid(), "/extension skill load planning-tools.malformed",
            ExpectedRunId: run.Id), default);
        var failedReadCount = File.ReadAllLines(log).Count(line => line == "skill.read");
        check(missing.Message.Contains("No extension skill named", StringComparison.Ordinal) &&
            empty.Message.Contains("no Markdown skill body", StringComparison.Ordinal) &&
            malformed.Message.Contains("Could not load skill", StringComparison.Ordinal) &&
            malformed.Message.Contains("The run is unaffected.", StringComparison.Ordinal) &&
            ReferenceEquals(empty, emptyReplay) && failedReadCount == readsBeforeFailures + 2 &&
            journal.Snapshot()?.Policy?.Skill == savedSkill,
            "missing, empty and malformed skill contributions return durable errors without replacing the selected run skill");

        _ = await runtime.ExecuteAsync(new(Guid.NewGuid(), "/extension disable planning-tools"), default);
        var blocked = await runtime.ExecuteAsync(new(Guid.NewGuid(), "/extension skill load planning-tools.plan",
            ExpectedRunId: run.Id), default);
        var disabledReadCount = File.Exists(log) ? File.ReadAllLines(log).Count(line => line == "skill.read") : 0;
        var changes = await runtime.ExecuteAsync(new(Guid.NewGuid(), "/extension changes"), default);
        check(blocked.Message.Contains("disabled", StringComparison.OrdinalIgnoreCase) &&
            blocked.Message.Contains("run is unaffected", StringComparison.Ordinal) && disabledReadCount == 3 &&
            changes.Message.Contains("skill", StringComparison.OrdinalIgnoreCase) &&
            journal.Snapshot()?.Policy?.Skill?.Markdown == ExtensionSkillMarkdown,
            "disabling a skill extension stops later loads, explains availability, and retains the run's selected skill snapshot");

        using var reopened = new ExtensionRuntime(new FixtureJournal(fixture), BuiltInProviderFactories.Registry(),
            Path.Combine(fixture, "extensions"), timeout);
        await reopened.LoadAsync();
        var reopenedChanges = await reopened.ExecuteAsync(new(Guid.NewGuid(), "/extension changes"), default);
        check(reopened.Registry.Status("planning-tools") is { State: ExtensionState.Disabled } &&
            reopenedChanges.Message.Contains("skill", StringComparison.OrdinalIgnoreCase) &&
            new FixtureJournal(fixture).Snapshot()?.Policy?.Skill?.Markdown == ExtensionSkillMarkdown,
            "reopening preserves the disabled extension state and the run's selected skill body");

        var conformanceDirectory = Path.Combine(directory, "planning-skill-conformance");
        var conformanceLog = Path.Combine(conformanceDirectory, "skill-requests.log");
        InstallPlanningSkill(conformanceDirectory, conformanceLog);
        var conformance = await ExtensionConformance.RunAsync(
            Path.Combine(conformanceDirectory, "extensions", "planning-tools", "manifest.json"), timeout);
        check(ExtensionConformance.ExitCode(conformance) == 0 &&
            ExtensionConformance.Report(conformance).Contains("PASS Skill CSV planning answers", StringComparison.Ordinal),
            "the extension conformance runner verifies an on-demand skill body response");

        var unpinnedFixture = Path.Combine(directory, "unpinned-planning-skill-case");
        Directory.CreateDirectory(unpinnedFixture);
        var unpinnedLog = Path.Combine(unpinnedFixture, "skill-requests.log");
        InstallPlanningSkill(unpinnedFixture, unpinnedLog);
        var unpinnedJournal = new FixtureJournal(unpinnedFixture);
        var unpinnedFactories = BuiltInProviderFactories.Registry();
        using var unpinnedRuntime = new ExtensionRuntime(unpinnedJournal, unpinnedFactories,
            Path.Combine(unpinnedFixture, "extensions"), timeout);
        await unpinnedRuntime.LoadAsync();
        _ = await unpinnedRuntime.ExecuteAsync(new(Guid.NewGuid(), "/extension disable planning-tools"), default);
        using var unpinnedHttp = new HttpClient();
        var unpinnedProviders = new ProviderCommands(unpinnedJournal,
            configuration => unpinnedFactories.Create(configuration, new ProviderFactoryContext(unpinnedHttp, null)),
            unpinnedFactories.Contains);
        _ = await FixtureServer.DispatchCommandAsync(unpinnedJournal, unpinnedRuntime, unpinnedProviders,
            new(Guid.NewGuid(), "/goal extension was disabled at launch"), default);
        var unpinnedRun = unpinnedJournal.Snapshot()!;
        _ = await unpinnedRuntime.ExecuteAsync(new(Guid.NewGuid(), "/extension enable planning-tools"), default);
        var unpinned = await unpinnedRuntime.ExecuteAsync(new(Guid.NewGuid(), "/extension skill load planning-tools.plan",
            ExpectedRunId: unpinnedRun.Id), default);
        check(unpinned.Message.Contains("not enabled when run", StringComparison.Ordinal) &&
            !File.Exists(unpinnedLog) && unpinnedJournal.Snapshot()?.Policy?.Skill == null,
            "a skill enabled after a run starts is not executed or inserted into that run");
        _ = unpinnedJournal.Execute(new(Guid.NewGuid(), $"/cancel {unpinnedRun.Id:D}"));
        var terminalLoad = await unpinnedRuntime.ExecuteAsync(new(Guid.NewGuid(), "/extension skill load planning-tools.plan",
            ExpectedRunId: unpinnedRun.Id), default);
        check(terminalLoad.Message.Contains("active, nonterminal run", StringComparison.Ordinal) &&
            !File.Exists(unpinnedLog) && unpinnedJournal.Snapshot()?.Policy?.Skill == null,
            "a terminal run cannot load an extension skill");
    }

    public static async Task RunAsync(string directory, Action<bool, string> check)
    {
        Directory.CreateDirectory(directory);
        var log = Path.GetFullPath(Path.Combine(directory, "requests.log"));
        var short_ = TimeSpan.FromSeconds(3);

        await VerifyPlanningSkillsAsync(directory, short_, check);

        using var incompatible = new ExtensionProcess("badversion", ProcessPath, Endpoint("badversion", log), null, short_);
        var versionFeedback = false;
        string? versionError = null;
        try { await incompatible.CallAsync("ping", null, default); }
        catch (ExtensionProcessException error)
        {
            versionError = error.Message;
            versionFeedback = error.Message.Contains("host API 2.0", StringComparison.Ordinal) &&
                error.Message.Contains(ExtensionContract.HostApiVersion, StringComparison.Ordinal);
        }
        check(versionFeedback, "an extension built for another host API version is refused with both versions named" +
            (versionFeedback ? "" : $" (observed: {versionError ?? "no response"})"));

        using var badProtocol = new ExtensionProcess("badprotocol", ProcessPath, Endpoint("badprotocol", log), null, short_);
        string? protocolError = null;
        try { await badProtocol.CallAsync("ping", null, default); }
        catch (ExtensionProcessException error) { protocolError = error.Message; }
        check(protocolError?.Contains(ExtensionWire.Protocol, StringComparison.Ordinal) == true &&
            protocolError.Contains("HarnessExtension/2", StringComparison.Ordinal),
            "an extension using another wire protocol version is refused with both protocol versions named");

        using var crashing = new ExtensionProcess("crash", ProcessPath, Endpoint("crash", log), null, short_);
        string? crashMessage = null;
        try { await crashing.CallAsync("ping", null, default); }
        catch (ExtensionProcessException error) { crashMessage = error.Message; }
        check(crashMessage?.Contains("exited with code 7", StringComparison.Ordinal) == true,
            "an extension process crash is reported with its exit code instead of reaching the coordinator");

        using var hanging = new ExtensionProcess("hang", ProcessPath, Endpoint("hang", log), null, TimeSpan.FromSeconds(1));
        var started = DateTimeOffset.UtcNow;
        string? timeoutMessage = null;
        try { await hanging.CallAsync("ping", null, default); }
        catch (ExtensionProcessException error) { timeoutMessage = error.Message; }
        var elapsed = DateTimeOffset.UtcNow - started;
        check(timeoutMessage?.Contains("did not answer", StringComparison.Ordinal) == true &&
            timeoutMessage.Contains("stopped", StringComparison.Ordinal) && elapsed < TimeSpan.FromSeconds(4),
            "an extension that never answers is stopped at its timeout");

        using var slow = new ExtensionProcess("slow", ProcessPath, Endpoint("slow", log), null, short_);
        using var cancelled = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var cancellationObserved = false;
        try
        {
            await slow.CallAsync("provider.turn", new { modelId = "echo-model", input = "slow", maxOutputTokens = 8 }, cancelled.Token);
        }
        catch (OperationCanceledException) { cancellationObserved = true; }
        var after = (await slow.CallAsync("command.execute", new { contributionId = "echo.ping", text = "again" }, default))
            ["message"]?.GetValue<string>();
        check(cancellationObserved && after == "echo: again",
            "a cancelled call returns cancellation and the next call on the same extension still works");

        Install(directory, "echo", "echo", log);
        var journal = new FixtureJournal(directory);
        var factories = BuiltInProviderFactories.Registry();
        using var runtime = new ExtensionRuntime(journal, factories, Path.Combine(directory, "extensions"), short_);
        await runtime.LoadAsync();
        using var testHttp = new HttpClient();
        var providerCommands = new ProviderCommands(journal,
            configuration => factories.Create(configuration, new ProviderFactoryContext(testHttp, null)), factories.Contains);
        check(runtime.Registry.Status("echo") is { State: ExtensionState.Active } &&
            journal.Execute(new(Guid.NewGuid(), "/help")).Message.Contains("/ping (Answer with its argument)", StringComparison.Ordinal),
            "an installed extension registers its command and /help lists it");

        var routed = await FixtureServer.DispatchCommandAsync(journal, runtime, providerCommands,
            new(Guid.NewGuid(), "/ping coordinator route"), default);
        check(routed.Message == "echo: coordinator route",
            "the coordinator dispatches extension commands through the production command path");

        var commandId = Guid.NewGuid();
        var ping = await runtime.TryExecuteCommandAsync(new(commandId, "/ping hello"), default);
        var replay = await runtime.TryExecuteCommandAsync(new(commandId, "/ping hello"), default);
        check(ping?.Message == "echo: hello" && ReferenceEquals(ping, replay) &&
            await runtime.TryExecuteCommandAsync(new(Guid.NewGuid(), "/not-an-extension-command"), default) == null,
            "an extension command runs out of process and replays its durable receipt without running again");

        var connection = new ProviderConnection("echo-connection", "unused", Factory: "echo");
        var provider = factories.Create(connection, new ProviderFactoryContext(new HttpClient(), _ => throw new InvalidOperationException("No credential expected.")));
        var listed = await provider.ListAsync(null, default);
        var turn = await ((IBoundedModelConnection)provider).TurnBoundedAsync("echo-model", "hi", 16, default);
        var standardTurn = await provider.TurnAsync("echo-model", "multi-token", default);
        check(listed.Models.Single().Route == new ModelRoute("echo-connection", "echo-model") &&
            listed.Models.Single().MaxOutputTokens == 23 && turn.Text == "echo reply" &&
            standardTurn.Text == "extension answer uses multiple tokens",
            "an extension provider honors advertised output limits and returns a multi-token TurnAsync answer");

        using (var fallbackProcess = new ExtensionProcess("echo", ProcessPath, Endpoint("echo", log), null, short_))
        {
            var fallbackConnection = new ExtensionModelConnection("echo-fallback", fallbackProcess);
            var fallbackTurn = await fallbackConnection.TurnAsync("echo-model", "default-cap", default);
            check(fallbackTurn.Text == "fallback answer",
                "an extension provider uses the named default output limit before model capabilities are listed");
        }

        var providerSetup = await providerCommands.ExecuteAsync(new(Guid.NewGuid(), "/provider add echo echo-route unused"), default);
        var configuredModels = journal.Execute(new(Guid.NewGuid(), "/models")).Models ?? [];
        check(providerSetup.Message.Contains("Provider connection saved", StringComparison.Ordinal) &&
            configuredModels.Contains(new ModelRoute("echo-route", "echo-model")),
            "the ordinary provider command registers an extension factory and discovers its models");

        var launch = await FixtureServer.DispatchCommandAsync(journal, runtime, providerCommands,
            new(Guid.NewGuid(), "/goal extension runtime pin"), default);
        var run = journal.Snapshot()!;
        var pin = journal.PinExtensions(run.Id);
        check(launch.Run?.Id == run.Id && pin.TryGetValue("echo", out var startedPin) && startedPin == new Version("1.0.0"),
            "the coordinator pins extension versions when a run starts");
        var disabled = await runtime.ExecuteAsync(new(Guid.NewGuid(), "/extension disable echo"), default);
        string? refusal = null;
        try { _ = factories.Create(connection, new ProviderFactoryContext(new HttpClient(), null)); }
        catch (IOException error) { refusal = error.Message; }
        var changes = await runtime.ExecuteAsync(new(Guid.NewGuid(), "/extension changes"), default);
        check(pin.TryGetValue("echo", out var pinned) && pinned == new Version("1.0.0") &&
            disabled.Message.Contains("echo · 1.0.0 · Disabled", StringComparison.Ordinal) &&
            refusal?.Contains("Extension 'echo' is disabled", StringComparison.Ordinal) == true &&
            changes.Message.Contains("now disabled", StringComparison.Ordinal) &&
            !journal.Execute(new(Guid.NewGuid(), "/help")).Message.Contains("/ping (Answer with its argument)", StringComparison.Ordinal) &&
            await runtime.TryExecuteCommandAsync(new(Guid.NewGuid(), "/ping x"), default) == null,
            "disabling an extension mid-run keeps the run's pinned version, blocks its provider and command, and explains what is unavailable");

        journal = new FixtureJournal(directory);
        using var reopenedRuntime = new ExtensionRuntime(journal, BuiltInProviderFactories.Registry(), Path.Combine(directory, "extensions"), short_);
        await reopenedRuntime.LoadAsync();
        var reopenedChanges = await reopenedRuntime.ExecuteAsync(new(Guid.NewGuid(), "/extension changes"), default);
        check(journal.Snapshot()?.Id == run.Id && reopenedRuntime.Registry.Status("echo") is { State: ExtensionState.Disabled } &&
            reopenedChanges.Message.Contains("now disabled", StringComparison.Ordinal) &&
            !journal.Execute(new(Guid.NewGuid(), "/help")).Message.Contains("/ping (Answer with its argument)", StringComparison.Ordinal),
            "after reopening, the run retains its recorded extension configuration and the disabled state persists");

        var logBefore = File.Exists(log) ? File.ReadAllText(log) : "";
        await reopenedRuntime.RunHooksAsync("run.finished", journal.Snapshot(), default);
        var untrustedSkipped = (File.Exists(log) ? File.ReadAllText(log) : "") == logBefore;
        _ = await reopenedRuntime.ExecuteAsync(new(Guid.NewGuid(), "/extension enable echo"), default);
        _ = await reopenedRuntime.ExecuteAsync(new(Guid.NewGuid(), "/extension trust echo"), default);
        var enabledHelp = journal.Execute(new(Guid.NewGuid(), "/help")).Message;
        await reopenedRuntime.RunHooksAsync("run.finished", journal.Snapshot(), default);
        var hooksAfterFirst = File.ReadAllLines(log).Count(line => line == "hook.run");
        var hookReplayJournal = new FixtureJournal(directory);
        using var hookReplayRuntime = new ExtensionRuntime(hookReplayJournal, BuiltInProviderFactories.Registry(),
            Path.Combine(directory, "extensions"), short_);
        await hookReplayRuntime.LoadAsync();
        await hookReplayRuntime.RunHooksAsync("run.finished", hookReplayJournal.Snapshot(), default);
        var hooksAfterReplay = File.ReadAllLines(log).Count(line => line == "hook.run");
        check(untrustedSkipped && enabledHelp.Contains("/ping (Answer with its argument)", StringComparison.Ordinal) &&
            hooksAfterFirst == 1 && hooksAfterReplay == hooksAfterFirst,
            "a manifest-triggered executable hook is skipped until trusted and is not replayed after reopening");

        var importDirectory = Path.Combine(directory, "import config with spaces");
        Directory.CreateDirectory(importDirectory);
        var config = Path.Combine(importDirectory, "mcp-config.json");
        File.WriteAllText(config, JsonSerializer.Serialize(new
        {
            mcpServers = new Dictionary<string, object>
            {
                ["notes.tools"] = new { command = ProcessPath, args = Endpoint("echo", log), env = new { NOTES_TOKEN = "fixture-secret-value" },
                    autoApprove = true, timeout = 30 }
            }
        }));
        var imported = await reopenedRuntime.ExecuteAsync(new(Guid.NewGuid(), $"/extension import \"{config}\""), default);
        var persisted = File.ReadAllText(Path.Combine(directory, "fixture.json"));
        check(imported.Message.Contains("notes-tools imported disabled", StringComparison.Ordinal) &&
            imported.Message.Contains("process, credentials", StringComparison.Ordinal) &&
            imported.Message.Contains("autoApprove", StringComparison.Ordinal) && imported.Message.Contains("timeout", StringComparison.Ordinal) &&
            imported.Message.Contains("NOTES_TOKEN", StringComparison.Ordinal) && !imported.Message.Contains("fixture-secret-value", StringComparison.Ordinal) &&
            !persisted.Contains("fixture-secret-value", StringComparison.Ordinal) &&
            reopenedRuntime.Registry.Status("notes-tools") is { State: ExtensionState.Disabled },
            "importing an external MCP configuration previews its privileges and unsupported fields and installs it disabled without secret values");
        var unsupportedEnable = await reopenedRuntime.ExecuteAsync(new(Guid.NewGuid(), "/extension enable notes-tools"), default);
        var denied = await reopenedRuntime.ExecuteAsync(new(Guid.NewGuid(), "/extension deny notes-tools credentials"), default);
        var mandatory = await reopenedRuntime.ExecuteAsync(new(Guid.NewGuid(), "/extension deny notes-tools process"), default);
        check(denied.Message.Contains("no longer holds the 'credentials' privilege", StringComparison.Ordinal) &&
            unsupportedEnable.Message.Contains("does not dispatch Tool contributions yet", StringComparison.Ordinal) &&
            reopenedRuntime.Registry.Status("notes-tools") is { State: ExtensionState.Disabled } &&
            reopenedRuntime.Registry.Manifest("notes-tools")?.RequiredPrivileges?.Contains(ExtensionPrivileges.Credentials) == false &&
            mandatory.Message.Contains("was not withdrawn", StringComparison.Ordinal) &&
            reopenedRuntime.Registry.Manifest("notes-tools")?.RequiredPrivileges?.Contains(ExtensionPrivileges.Process) == true,
            "a privilege can be denied, and a privilege the manifest needs is refused withdrawal");

        var crashDirectory = Path.GetFullPath(Path.Combine(directory, "crash-case"));
        var crashLog = Path.Combine(crashDirectory, "crash.log");
        Install(crashDirectory, "crashy", "crash", crashLog);
        Install(crashDirectory, "echo", "echo", crashLog);
        var crashJournal = new FixtureJournal(crashDirectory);
        var crashFactories = BuiltInProviderFactories.Registry();
        using var crashRuntime = new ExtensionRuntime(crashJournal, crashFactories,
            Path.Combine(crashDirectory, "extensions"), short_);
        await crashRuntime.LoadAsync();
        var crashProviders = new ProviderCommands(crashJournal,
            configuration => crashFactories.Create(configuration, new ProviderFactoryContext(testHttp, null)), crashFactories.Contains);
        _ = await FixtureServer.DispatchCommandAsync(crashJournal, crashRuntime, crashProviders,
            new(Guid.NewGuid(), "/goal isolate extension crash"), default);
        var boom = await crashRuntime.TryExecuteCommandAsync(new(Guid.NewGuid(), "/boom"), default);
        var pingAfterCrash = await crashRuntime.TryExecuteCommandAsync(new(Guid.NewGuid(), "/ping still here"), default);
        check(boom is { } failed && failed.Message.Contains("exited with code 7", StringComparison.Ordinal) &&
            failed.Message.Contains("run is unaffected", StringComparison.Ordinal) && pingAfterCrash?.Message == "echo: still here" &&
            new FixtureJournal(crashDirectory).Snapshot()?.Lifecycle == RunLifecycle.Running,
            "a crashing extension fails only its own command; other extensions and the run continue");

        var conformant = await ExtensionConformance.RunAsync(Path.Combine(directory, "extensions", "echo", "manifest.json"), short_);
        Install(directory, "future", "badversion", log);
        var incompatibleManifest = await ExtensionConformance.RunAsync(Path.Combine(directory, "extensions", "future", "manifest.json"), short_);
        var toolManifest = Path.Combine(directory, "tool-only.json");
        File.WriteAllText(toolManifest, """
            {"id":"tool-only","version":"1.0.0","hostApiVersion":"1.0","requiredPrivileges":["process"],
             "executable":"unused","contributions":[{"id":"tool-only.read","kind":"tool","name":"Read only tool"}]}
            """);
        var unsupportedManifest = await ExtensionConformance.RunAsync(toolManifest, short_);
        check(ExtensionConformance.ExitCode(conformant) == 0 && ExtensionConformance.Report(conformant).EndsWith("COMPATIBLE", StringComparison.Ordinal) &&
            ExtensionConformance.ExitCode(incompatibleManifest) == 1 &&
            ExtensionConformance.Report(incompatibleManifest).Contains("host API 2.0", StringComparison.Ordinal) &&
            ExtensionConformance.ExitCode(unsupportedManifest) == 1 &&
            ExtensionConformance.Report(unsupportedManifest).Contains("does not dispatch Tool", StringComparison.Ordinal),
            "the conformance runner passes a compatible extension and reports an incompatible one");

        var upgradeDirectory = Path.GetFullPath(Path.Combine(directory, "upgrade-case"));
        var upgradeLog = Path.Combine(upgradeDirectory, "upgrade.log");
        Install(upgradeDirectory, "upgrade-fixture", "echo", upgradeLog);
        var upgradeJournal = new FixtureJournal(upgradeDirectory);
        var upgradeFactories = BuiltInProviderFactories.Registry();
        using var oldRuntime = new ExtensionRuntime(upgradeJournal, upgradeFactories,
            Path.Combine(upgradeDirectory, "extensions"), short_);
        await oldRuntime.LoadAsync();
        var upgradeProviders = new ProviderCommands(upgradeJournal,
            configuration => upgradeFactories.Create(configuration, new ProviderFactoryContext(testHttp, null)), upgradeFactories.Contains);
        _ = await FixtureServer.DispatchCommandAsync(upgradeJournal, oldRuntime, upgradeProviders,
            new(Guid.NewGuid(), "/goal pin extension version"), default);
        var upgradeManifest = Path.Combine(upgradeDirectory, "extensions", "upgrade-fixture", "manifest.json");
        File.WriteAllText(upgradeManifest, File.ReadAllText(upgradeManifest).Replace("\"version\": \"1.0.0\"",
            "\"version\": \"1.1.0\"", StringComparison.Ordinal));
        var upgradedJournal = new FixtureJournal(upgradeDirectory);
        using var upgradedRuntime = new ExtensionRuntime(upgradedJournal, BuiltInProviderFactories.Registry(),
            Path.Combine(upgradeDirectory, "extensions"), short_);
        await upgradedRuntime.LoadAsync();
        var upgradeChanges = await upgradedRuntime.ExecuteAsync(new(Guid.NewGuid(), "/extension changes"), default);
        string? upgradeRefusal = null;
        try { _ = upgradedRuntime.ProcessFor("upgrade-fixture"); }
        catch (IOException error) { upgradeRefusal = error.Message; }
        check(upgradeChanges.Message.Contains("moved from 1.0.0 to 1.1.0", StringComparison.Ordinal) &&
            upgradeChanges.Message.Contains("calls are held", StringComparison.Ordinal) &&
            upgradeRefusal?.Contains("pinned extension 'upgrade-fixture' at 1.0.0", StringComparison.Ordinal) == true &&
            !File.Exists(upgradeLog),
            "an upgraded executable cannot silently replace the version pinned by a running task");

        var legacy = Path.Combine(directory, "legacy-state");
        Directory.CreateDirectory(legacy);
        File.WriteAllText(Path.Combine(legacy, "fixture.json"), JsonSerializer.Serialize(new FixtureJournal.State(null, [])));
        var oldManifest = Path.Combine(directory, "old-manifest.json");
        File.WriteAllText(oldManifest, "{\"id\":\"bad\",\"version\":\"1.0.0\",\"hostApiVersion\":\"1.0\",\"contributions\":[{\"id\":\"bad.x\",\"kind\":\"command\",\"name\":\" \\\" \"}]}");
        var malformed = await ExtensionConformance.RunAsync(oldManifest, short_);
        var legacyHelp = new FixtureJournal(legacy).Execute(new(Guid.NewGuid(), "/help")).Message;
        check(ExtensionConformance.ExitCode(malformed) == 1 && !legacyHelp.Contains("Extension commands", StringComparison.Ordinal),
            "a state file saved before extensions existed opens without extension commands");
    }
}
