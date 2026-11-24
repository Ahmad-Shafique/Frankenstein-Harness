using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

internal static class ProviderFactoryContracts
{
    /// <summary>A second provider that exists only as a factory plus a registration.</summary>
    private sealed class EchoFactory(string id = "echo") : IProviderFactory
    {
        public string Id => id;
        public IReadOnlyList<string> RequiredPrivileges => [];

        public IModelConnection Create(ProviderConnection configuration, ProviderFactoryContext context) =>
            new ScriptedConnection(configuration.Id, "echo-model", _ => "echo:hello",
                contextWindow: 8192, maxOutputTokens: 1024);
    }

    public static async Task RunAsync(string directory, Action<bool, string> check)
    {
        var factories = new ProviderFactories();
        factories.Register(new DeepSeekFactory());
        factories.Register(new ZaiFactory());
        factories.Register(new EchoFactory());
        using var http = new HttpClient();
        var secrets = 0;
        var context = new ProviderFactoryContext(http, target => { secrets++; return "synthetic-key"; });

        var deepSeek = factories.Create(new ProviderConnection("ds", "Target"), context);
        var zai = factories.Create(new ProviderConnection("zai", "Target", Kind: ProviderKind.Zai), context);
        check(deepSeek is DeepSeekConnection && zai is ZaiConnection && secrets == 2,
            "saved provider connections resolve to their built-in factories, which read the credential once through the coordinator");

        var echo = factories.Create(new ProviderConnection("second", "Target", Factory: "echo"), context);
        check(echo.ListAsync(null, default).Result.Models.Single() is
            { Route: var echoRoute, ContextWindow: 8192 } && echoRoute == new ModelRoute("second", "echo-model") && secrets == 2,
            "a provider registered by factory ID constructs through registration alone and receives no credential reader");

        var unknown = false;
        try { factories.Create(new ProviderConnection("x", "Target", Factory: "absent"), context); }
        catch (IOException error) { unknown = error.Message.Contains("absent", StringComparison.Ordinal); }
        check(unknown, "an unregistered provider factory is reported by ID");

        var duplicated = false;
        try { factories.Register(new EchoFactory()); }
        catch (InvalidOperationException) { duplicated = true; }
        check(duplicated, "a duplicate provider factory ID is refused");

        var runtime = new FixtureJournal(directory);
        runtime.SetCatalog(CsvCodingFixture.AvailableRoutes(projectLaunch: false));
        var configured = runtime.SaveProvider(Guid.NewGuid(), new ProviderConnection("second", "Target", Factory: "echo"));
        var reopened = new FixtureJournal(directory);
        var restarted = factories.Create(reopened.Provider("second")!, context);
        check(configured.Message.StartsWith("Provider connection saved", StringComparison.Ordinal) &&
            restarted.Id == "second" && reopened.Provider("second")?.Factory == "echo",
            "a factory-based connection survives a journal reopen and still resolves");

        var commandDirectory = Path.Combine(directory, "provider-command-parser");
        var commandJournal = new FixtureJournal(commandDirectory);
        var providerCommands = new ProviderCommands(commandJournal,
            configuration => factories.Create(configuration, context), factoryExists: id => id == "echo");
        var commandAdded = await providerCommands.ExecuteAsync(new(Guid.NewGuid(),
            "/provider add echo command-provider Generic Credential Target"), default);
        check(commandAdded.Message.StartsWith("Provider connection saved", StringComparison.Ordinal) &&
            commandJournal.Provider("command-provider")?.CredentialTarget == "Generic Credential Target",
            "factory provider commands preserve a multiword credential target");

        var pipe = "HarnessProviderFactory." + Guid.NewGuid().ToString("N");
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var server = FixtureServer.RunAsync(directory, pipe, providerFactory: configuration =>
            factories.Create(configuration, new ProviderFactoryContext(http, _ => "synthetic-key")), serverToken: stop.Token);
        try
        {
            Reply Send(string text) => FixtureClient.SendAsync(pipe, new(Guid.NewGuid(), text), stop.Token).Result;
            var providers = Send("/providers");
            var route = new ModelRoute("second", "echo-model");
            check(providers.Message.Contains("second · echo", StringComparison.Ordinal) && Send("/models").Models!.Contains(route),
                "a factory-registered provider is discovered by the coordinator and reaches the shared catalog");
            var bound = new[] { "/app-profile planner second/echo-model", "/app-profile workers second/echo-model",
                "/app-profile reviewer second/echo-model" }.Select(Send).ToArray();
            var profile = new FixtureJournal(directory).Execute(new(Guid.NewGuid(), "/app-profile")).Profile!;
            check(bound.All(reply => reply.Message == "Application model profile saved.") &&
                profile.Planner == route && profile.Reviewer == route && profile.Workers!.SequenceEqual([route]),
                "planner, worker and reviewer roles all bind the factory-registered provider and persist it");
        }
        finally
        {
            await stop.CancelAsync();
            try { await server; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        }
    }
}
