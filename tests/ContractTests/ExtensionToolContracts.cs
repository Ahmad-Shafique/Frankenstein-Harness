using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

internal static class ExtensionToolContracts
{
    public static async Task RunAsync(string directory, Action<bool, string> check)
    {
        Directory.CreateDirectory(directory);
        var extensionDirectory = Path.Combine(directory, "extensions");
        var log = Path.Combine(directory, "extension-requests.log");
        InstallTool(extensionDirectory, log);

        var journal = new FixtureJournal(directory, coding: true);
        using var runtime = new ExtensionRuntime(journal, BuiltInProviderFactories.Registry(), extensionDirectory);
        await runtime.LoadAsync();

        journal.StartCoding();
        var run = journal.Snapshot()!;
        var pins = journal.PinExtensions(run.Id);
        var route = new ModelRoute("tool-fixture", "model-fixture");
        journal.SetCatalog([route]);
        var definitions = runtime.ToolDefinitionsForRun(run.Id);
        check(definitions is [{ Name: "lookup_value", Description: "Look up one fixture value" }] &&
            definitions[0].Parameters.ValueKind == System.Text.Json.JsonValueKind.Object &&
            pins.TryGetValue("fixture-tools", out var version) && version == new Version("1.0.0"),
            "only a pinned extension's declared tool schema is offered to its run");

        var attempt = journal.BeginBoundAttempt(route, "worker", null, tools: definitions);
        journal.MarkInvoked(attempt.Id);
        var call = new ModelToolCall("call-fixture-1", "lookup_value", "{\"key\":\"alpha\"}");
        journal.FinishAttempt(attempt.Id, AttemptOutcome.Succeeded,
            new ModelTurn("", "request-fixture-1", ToolCalls: [call]));

        var staged = runtime.RecordModelToolCalls(attempt.Id);
        var replayed = runtime.RecordModelToolCalls(attempt.Id);
        var queued = journal.Execute(new(Guid.NewGuid(), "/approvals"));
        check(staged is [{ ToolCallId: "call-fixture-1", ToolName: "lookup_value",
                ExtensionId: "fixture-tools", ExtensionVersion: "1.0.0", ContributionId: "fixture-tools.lookup",
                BindingTarget: "worker", ArgumentsJson: "{\"key\":\"alpha\"}", Approval: ApprovalDecision.Pending }] &&
            replayed.Single().Id == staged[0].Id && journal.ActionsFor("worker").Length == 0 &&
            queued.Approvals is [{ Id: var queuedId }] && queuedId == staged[0].Id &&
            queued.Message.Contains("lookup_value", StringComparison.Ordinal) &&
            queued.Message.Contains("{\"key\":\"alpha\"}", StringComparison.Ordinal) && !File.Exists(log),
            "a model tool call is bound to its registered contribution, durably queued for approval, replay-safe, and not dispatched");

        var reopenedJournal = new FixtureJournal(directory, coding: true);
        using var reopenedRuntime = new ExtensionRuntime(reopenedJournal, BuiltInProviderFactories.Registry(), extensionDirectory);
        await reopenedRuntime.LoadAsync();
        reopenedJournal.SetCatalog([route]);
        var restored = reopenedJournal.ActionsFor("extension:fixture-tools.lookup");
        var stagedAfterReopen = reopenedRuntime.RecordModelToolCalls(attempt.Id);
        var restoredAttempt = reopenedJournal.FindAttempt(attempt.Id);
        var approvalCommand = new Command(Guid.NewGuid(), $"/approve {staged[0].Id:D}");
        var approved = reopenedJournal.Execute(approvalCommand);
        var approvalReplay = reopenedJournal.Execute(approvalCommand);
        var approvedActionBlocksAnotherTurn = false;
        try { _ = reopenedJournal.BeginBoundAttempt(route, "worker", null, tools: definitions); }
        catch (InvalidOperationException error) when (error.Message.Contains("tool action is unresolved", StringComparison.OrdinalIgnoreCase))
        { approvedActionBlocksAnotherTurn = true; }
        check(restored is [{ ToolCallId: "call-fixture-1", Approval: ApprovalDecision.Pending }] &&
            stagedAfterReopen.Single().Id == staged[0].Id && ReferenceEquals(approved, approvalReplay) &&
            restoredAttempt?.ToolDefinitions?.Single().Name == "lookup_value" &&
            approved.Message.Contains("allowed", StringComparison.Ordinal) &&
            reopenedJournal.ActionsFor("extension:fixture-tools.lookup").Single().Approval == ApprovalDecision.Allowed &&
            approvedActionBlocksAnotherTurn && !File.Exists(log),
            "pending tool intent and explicit approval survive restart, block another turn until resolved, and do not execute the extension");

        var forgedAttempt = reopenedJournal.BeginBoundAttempt(route, "reviewer", null, tools: definitions);
        reopenedJournal.MarkInvoked(forgedAttempt.Id);
        reopenedJournal.FinishAttempt(forgedAttempt.Id, AttemptOutcome.Succeeded,
            new ModelTurn("", "request-forged", ToolCalls:
                [new("call-forged-valid", "lookup_value", "{\"key\":\"would-be-partial\"}"),
                    new("call-forged-unknown", "unregistered_tool", "{}") ]));
        var rejected = false;
        try { _ = reopenedRuntime.RecordModelToolCalls(forgedAttempt.Id); }
        catch (InvalidOperationException error) when (error.Message.Contains("registered", StringComparison.OrdinalIgnoreCase))
        { rejected = true; }
        check(rejected && reopenedJournal.ActionsFor("extension:fixture-tools.lookup").Length == 1 && !File.Exists(log),
            "unregistered tool names are rejected without creating an action or starting an extension");

        var disabledAttempt = reopenedJournal.BeginBoundAttempt(route, "planner", null, tools: definitions);
        reopenedJournal.MarkInvoked(disabledAttempt.Id);
        reopenedJournal.FinishAttempt(disabledAttempt.Id, AttemptOutcome.Succeeded,
            new ModelTurn("", "request-disabled", ToolCalls: [new("call-disabled", "lookup_value", "{}") ]));
        _ = await reopenedRuntime.ExecuteAsync(new(Guid.NewGuid(), "/extension disable fixture-tools"), default);
        var disabledRejected = false;
        try { _ = reopenedRuntime.RecordModelToolCalls(disabledAttempt.Id); }
        catch (InvalidOperationException error) when (error.Message.Contains("disabled", StringComparison.OrdinalIgnoreCase))
        { disabledRejected = true; }
        var journalDisabledRejected = false;
        try
        {
            _ = reopenedJournal.StageExtensionToolCalls(disabledAttempt.Id,
                [new("fixture-tools", "1.0.0", "fixture-tools.lookup", "lookup_value",
                    new ModelToolCall("call-disabled", "lookup_value", "{}"))]);
        }
        catch (InvalidOperationException error) when (error.Message.Contains("disabled", StringComparison.OrdinalIgnoreCase))
        { journalDisabledRejected = true; }
        check(disabledRejected && journalDisabledRejected &&
            reopenedJournal.ActionsFor("extension:fixture-tools.lookup").Length == 1 && !File.Exists(log),
            "a disabled extension is rejected by both runtime resolution and the durable journal boundary");

        var manifestPath = Path.Combine(extensionDirectory, "fixture-tools", "manifest.json");
        var conformance = await ExtensionConformance.RunAsync(manifestPath);
        var conformanceCalls = File.ReadAllLines(log);
        check(ExtensionConformance.ExitCode(conformance) == 0 && conformanceCalls.SequenceEqual(["initialize"]),
            "tool conformance validates the declared schema without listing or executing the extension tool");

        _ = await reopenedRuntime.ExecuteAsync(new(Guid.NewGuid(), "/extension enable fixture-tools"), default);
        var deniedAttempt = reopenedJournal.BeginBoundAttempt(route, "reviewer", null, tools: definitions);
        reopenedJournal.MarkInvoked(deniedAttempt.Id);
        reopenedJournal.FinishAttempt(deniedAttempt.Id, AttemptOutcome.Succeeded,
            new ModelTurn("", "request-denied", ToolCalls: [new("call-denied", "lookup_value", "{}")]));
        var stagedDenied = reopenedRuntime.RecordModelToolCalls(deniedAttempt.Id);
        reopenedJournal.Execute(new(Guid.NewGuid(), $"/deny {stagedDenied[0].Id:D}"));
        var reviewerUnblocked = reopenedJournal.BeginBoundAttempt(route, "reviewer", null, tools: definitions);
        check(reviewerUnblocked.BindingGeneration >= 0 && !File.ReadAllLines(log).Contains("tool.invoke"),
            "a denied tool intent unblocks its target without dispatching the extension");

        var resolutionUnblocked = false;
        ToolAction resolved, replayedResolution;
        try
        {
            resolved = await reopenedRuntime.ResolveToolActionAsync(staged[0].Id);
            replayedResolution = await reopenedRuntime.ResolveToolActionAsync(staged[0].Id);
            resolutionUnblocked = reopenedJournal.BeginBoundAttempt(route, "worker", null, tools: definitions).BindingGeneration >= 0;
        }
        catch (InvalidOperationException)
        {
            resolved = replayedResolution = reopenedJournal.FindAction(staged[0].Id)!;
        }
        var results = reopenedJournal.ToolResultsFor("worker");
        check(resolved == replayedResolution && resolved.ToolResultJson == "{\"value\":\"alpha\"}" &&
            resolutionUnblocked && results.Length == 1 && results[0].ToolResultJson == resolved.ToolResultJson &&
            File.ReadAllLines(log).Count(line => line == "tool.invoke") == 1,
            "an approved tool intent dispatches once, records its result durably, and unblocks the binding target");
    }

    internal static void InstallTool(string extensionDirectory, string log)
    {
        using var schema = System.Text.Json.JsonDocument.Parse("""{"type":"object","properties":{"key":{"type":"string"}},"required":["key"],"additionalProperties":false}""");
        var folder = Path.Combine(extensionDirectory, "fixture-tools");
        Directory.CreateDirectory(folder);
        var manifest = new
        {
            id = "fixture-tools", version = "1.0.0", hostApiVersion = "1.0",
            requiredPrivileges = new[] { ExtensionPrivileges.Process },
            executable = Environment.ProcessPath,
            arguments = Endpoint("tools", log),
            contributions = new[]
            {
                new { id = "fixture-tools.lookup", kind = "tool", name = "Lookup selected value",
                    description = "Look up one fixture value", toolName = "lookup_value", toolSchema = schema.RootElement }
            }
        };
        File.WriteAllText(Path.Combine(folder, "manifest.json"), System.Text.Json.JsonSerializer.Serialize(manifest));
    }

    private static string[] Endpoint(string mode, string log) =>
        Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? throw new IOException("No test process path."))
            .Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? [typeof(ExtensionToolContracts).Assembly.Location, "--extension-endpoint", mode, log]
            : ["--extension-endpoint", mode, log];
}
