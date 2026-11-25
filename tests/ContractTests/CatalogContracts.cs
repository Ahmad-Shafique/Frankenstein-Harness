using System.Text.Json;
using Harness.Core;
using Harness.Infrastructure;

internal sealed class ToolCallingScriptedConnection(string id, string modelId, Action<string, string[]> record,
    long? contextWindow = null, long? maxOutputTokens = null) : IToolCallingModelConnection, IBoundedModelConnection
{
    public string Id => id;

    public Task<ModelPage> ListAsync(string? cursor, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new ModelPage(
            [new(new(id, modelId), modelId, contextWindow, maxOutputTokens, [ModelCapabilities.ToolCalls])], null));
    }

    public Task<ModelTurn> TurnAsync(string selectedModel, string input, CancellationToken cancellationToken) =>
        Task.FromResult(Turn(input, []));

    public Task<ModelTurn> TurnBoundedAsync(string selectedModel, string input, int maxOutputTokens,
        CancellationToken cancellationToken) => Task.FromResult(Turn(input, []));

    public Task<ModelTurn> TurnWithToolsAsync(string selectedModel, string input,
        IReadOnlyList<ModelToolDefinition> tools, int? maxOutputTokens, CancellationToken cancellationToken) =>
        Task.FromResult(Turn(input, tools.Select(tool => tool.Name).ToArray()));

    private ModelTurn Turn(string input, string[] offeredNames)
    {
        record(input, offeredNames);
        return new ModelTurn("ready", Guid.NewGuid().ToString("N"), new(2, 4, "synthetic fixture"));
    }
}

internal static class CatalogContracts
{
    private const string SchemaJson =
        """{"type":"object","properties":{"path":{"type":"string"}},"required":["path"],"additionalProperties":false}""";

    public static async Task RunAsync(string directory, Action<bool, string> check)
    {
        await VerifyCatalogDiscoveryAsync(directory, check);
        VerifyBackgroundJobs(directory, check);
        VerifyTelemetry(directory, check);
    }

    /// <summary>Discovery selects from the persisted catalog; a turn offers only what it selected, under a bounded token.</summary>
    public static async Task VerifyCatalogDiscoveryAsync(string directory, Action<bool, string> check)
    {
        directory = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();
        journal.ConfigureBudget(new(10_000, 100));

        var catalog = Enumerable.Range(0, 200).Select(index => new ToolCatalogEntry(
            $"catalog-tool-{index}", $"Catalog tool {index}", index % 2 == 0 ? "file" : "search", SchemaJson)).ToArray();
        journal.SetToolCatalog(catalog);
        check(journal.ToolCatalog().Length == 200,
            "a large tool catalog persists in the registry");

        var refused = false;
        try { _ = journal.SelectCatalogTools(["catalog-tool-0", "catalog-tool-999"]); }
        catch (InvalidOperationException error) when (error.Message.Contains("catalog-tool-999", StringComparison.Ordinal))
        { refused = true; }
        check(refused, "discovery refuses a name that is not in the catalog");

        var selected = journal.SelectCatalogTools(["catalog-tool-0", "catalog-tool-1"]);
        check(selected.Length == 2 &&
            selected.Select(tool => tool.Name).SequenceEqual(["catalog-tool-0", "catalog-tool-1"]) &&
            selected[0].Description == "Catalog tool 0" && selected[1].Description == "Catalog tool 1" &&
            selected.All(tool => tool.Parameters.ValueKind == JsonValueKind.Object),
            "on-demand discovery resolves selected catalog entries into tool definitions");

        var route = new ModelRoute("worker-model", "worker-v1");
        var requests = new List<(string Input, string[] Offered)>();
        var connection = new ToolCallingScriptedConnection(route.ConnectionId, route.ModelId,
            (input, offeredNames) => { lock (requests) { requests.Add((input, offeredNames)); } },
            contextWindow: 8_000, maxOutputTokens: 100);
        var modelCatalog = new ModelCatalog();
        await modelCatalog.RefreshAsync(connection);
        journal.SetCatalog([route]);
        var turns = new TrackedModelTurns(new ModelRouter(modelCatalog, [connection]), journal);
        using var bounded = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        (string Input, string[] Offered) request;
        try
        {
            var turn = await turns.TurnAsync(route, "Use the offered tools.", "worker", "scan",
                tools: selected, cancellationToken: bounded.Token);
            check(turn.Turn.Text == "ready", "the tracked catalog turn completes within the bounded token");
        }
        catch (OperationCanceledException)
        {
            check(false, "the catalog turn exceeded the bounded cancellation token");
            return;
        }
        request = requests.Single();
        var state = JsonSerializer.Deserialize<FixtureJournal.State>(
            await File.ReadAllBytesAsync(Path.Combine(directory, "fixture.json")))!;
        var attempt = state.Attempts!.Single();
        check(request.Offered.SequenceEqual(["catalog-tool-0", "catalog-tool-1"]) &&
            attempt.ToolDefinitions!.Select(tool => tool.Name).SequenceEqual(request.Offered),
            "the adapter receives exactly the discovered tools through its tool argument");
        check(!request.Input.Contains("catalog-tool", StringComparison.Ordinal),
            "no catalog tool, selected or idle, is serialized into the prompt");
        // An 8,000-token window fits the two selected definitions but not all 200 catalog entries,
        // so this completed turn proves idle catalog entries never entered the request.
        check(attempt.ToolDefinitions!.Length == 2 && journal.ToolCatalog().Length == 200,
            "idle catalog tools do not consume the turn's context");
    }

    /// <summary>Background jobs run independently of the catalog turn and emit their completion once.</summary>
    public static void VerifyBackgroundJobs(string directory, Action<bool, string> check)
    {
        directory = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();

        var job = journal.StartBackgroundJob("dependency check");
        check(job.Status == "running",
            "a background check starts in the running state");

        var output = "checks passed: 12/12";
        var completed = journal.CompleteBackgroundJob(job.Id, output);
        check(completed.Status == "completed" && completed.OutputBytes == System.Text.Encoding.UTF8.GetByteCount(output) &&
            File.Exists(completed.OutputPath) && File.ReadAllText(completed.OutputPath) == output &&
            completed.OutputSha256 == Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(output))),
            "a background job completion links its output");

        var replayed = journal.CompleteBackgroundJob(job.Id, output);
        check(replayed == completed &&
            journal.Snapshot()!.Events.Count(item => item.Kind == "Background job completed") == 1,
            "a background job emits its completion once");

        var mismatch = false;
        try { _ = journal.CompleteBackgroundJob(job.Id, "different output"); }
        catch (InvalidOperationException error) when (error.Message.Contains("already completed", StringComparison.Ordinal))
        { mismatch = true; }
        check(mismatch,
            "a completed background job refuses different output");

        var reopened = new FixtureJournal(directory, coding: true);
        var reopenedJob = reopened.BackgroundJobs().Single();
        check(reopenedJob.Status == "completed" && reopenedJob.OutputSha256 == completed.OutputSha256,
            "a background job and its linked output survive reopen");
    }

    /// <summary>Telemetry export is opt-in and carries redacted counts only.</summary>
    public static void VerifyTelemetry(string directory, Action<bool, string> check)
    {
        directory = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var journal = new FixtureJournal(directory, coding: true);
        journal.StartCoding();

        var refused = false;
        try { _ = journal.ExportTelemetry(directory); }
        catch (InvalidOperationException error) when (error.Message.Contains("opt-in", StringComparison.Ordinal))
        { refused = true; }
        check(refused, "telemetry export without opt-in is refused");

        journal.RecordCodingEvent("scanning event text secret-sauce-event");
        var job = journal.StartBackgroundJob("dependency check");
        _ = journal.CompleteBackgroundJob(job.Id, "checks passed: 12/12");
        journal.SetTelemetryOptIn(true);
        var export = journal.ExportTelemetry(directory);
        var exportText = File.ReadAllText(export.Path);
        check(export.Events == journal.Snapshot()!.Events.Length && export.CompletedJobs == 1 &&
            exportText.Contains("secret-sauce-event", StringComparison.Ordinal) == false &&
            exportText.Contains("\"events\"", StringComparison.Ordinal),
            "opt-in telemetry exports redacted counts only");

        var reopened = new FixtureJournal(directory, coding: true);
        var persisted = reopened.ExportTelemetry(directory);
        check(persisted.CompletedJobs == 1 && !File.ReadAllText(persisted.Path).Contains("secret-sauce-event", StringComparison.Ordinal),
            "telemetry opt-in and redaction survive reopen");
    }
}
