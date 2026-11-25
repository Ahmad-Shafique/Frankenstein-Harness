using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

/// <summary>Bounded tool scripts: every scripted call stages, gets approved or denied, dispatches and
/// accounts through the same extension-tool boundaries as an individual call.</summary>
internal static class ToolScriptContracts
{
    public static async Task RunAsync(string directory, Action<bool, string> check)
    {
        directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(directory);
        var extensionDirectory = Path.Combine(directory, "extensions");
        var log = Path.Combine(directory, "extension-requests.log");
        ExtensionToolContracts.InstallTool(extensionDirectory, log);

        var journal = new FixtureJournal(directory, coding: true);
        using var runtime = new ExtensionRuntime(journal, BuiltInProviderFactories.Registry(), extensionDirectory);
        await runtime.LoadAsync();
        journal.StartCoding();
        _ = journal.PinExtensions(journal.Snapshot()!.Id);

        var invokes = () => File.Exists(log) ? File.ReadAllLines(log).Count(line => line == "tool.invoke") : 0;

        // Script A: three steps; each follows the individual-call boundaries.
        var script = journal.StartToolScript("fixture sequence", [
            new("lookup_value", "{\"key\":\"alpha\"}"),
            new("lookup_value", "{\"key\":\"beta\"}"),
            new("lookup_value", "{\"key\":\"gamma\"}")]);
        check(script.Status == "running" && script.Steps.Length == 3,
            "a tool script starts running with its bounded step list");

        var staged = await runtime.AdvanceToolScriptOnceAsync(script.Id);
        check(staged.Approval == ApprovalDecision.Pending && staged.ToolCallId == FixtureJournal.ToolScriptCallId(script.Id, 0) &&
            journal.ToolScripts().Single(item => item.Id == script.Id).Status == "running" && invokes() == 0,
            "a pending script step pauses the script for the same explicit approval without dispatching");

        journal.Execute(new(Guid.NewGuid(), $"/approve {staged.Id:D}"));
        var dispatched = await runtime.AdvanceToolScriptOnceAsync(script.Id);
        check(dispatched.Approval == ApprovalDecision.Allowed && dispatched.ToolResultJson == "{\"value\":\"alpha\"}" &&
            journal.ToolScripts().Single(item => item.Id == script.Id).CompletedSteps == 1 && invokes() == 1,
            "an approved script step dispatches once through the same durable resolution");

        for (var step = 1; step < 3; step++)
        {
            var pendingStep = await runtime.AdvanceToolScriptOnceAsync(script.Id);
            journal.Execute(new(Guid.NewGuid(), $"/approve {pendingStep.Id:D}"));
            _ = await runtime.AdvanceToolScriptOnceAsync(script.Id);
        }
        var completed = journal.ToolScripts().Single(item => item.Id == script.Id);
        var results = journal.ToolResultsFor($"script:{script.Id:D}");
        check(completed.Status == "completed" && completed.CompletedSteps == 3 &&
            results.Length == 3 && results.All(item => item.ToolResultJson == "{\"value\":\"alpha\"}") &&
            results.Select(item => item.ToolCallId).SequenceEqual([
                FixtureJournal.ToolScriptCallId(script.Id, 0),
                FixtureJournal.ToolScriptCallId(script.Id, 1),
                FixtureJournal.ToolScriptCallId(script.Id, 2)]) && invokes() == 3 &&
            journal.Snapshot()!.Events.Count(item => item.Kind == "Tool script completed") == 1,
            "a script completes once with every step's durable result and dispatch count");

        var replay = await runtime.RunToolScriptAsync(script.Id);
        var replayAdvance = journal.AdvanceToolScript(script.Id);
        check(replay == completed && replayAdvance == completed && invokes() == 3,
            "a completed script and its advance replay without re-dispatching");

        // Script B: one step denied — the script refuses without dispatching, and records that once.
        var deniedScript = journal.StartToolScript("denied sequence", [new("lookup_value", "{\"key\":\"delta\"}")]);
        var deniedStep = await runtime.AdvanceToolScriptOnceAsync(deniedScript.Id);
        journal.Execute(new(Guid.NewGuid(), $"/deny {deniedStep.Id:D}"));
        var refused = await runtime.AdvanceToolScriptOnceAsync(deniedScript.Id);
        var replayedRefusal = journal.FinishToolScript(deniedScript.Id, "refused", "replayed refusal");
        check(refused.ToolName == "lookup_value" && refused.ToolError == null &&
            journal.ToolScripts().Single(item => item.Id == deniedScript.Id).Status == "refused" &&
            replayedRefusal == journal.ToolScripts().Single(item => item.Id == deniedScript.Id) &&
            journal.Snapshot()!.Events.Count(item => item.Kind == "Tool script refused") == 1 && invokes() == 3,
            "a denied script step stops the script without dispatching and its refusal records once");

        // Script C: two approved steps, cancelled between steps.
        using var cancellation = new CancellationTokenSource();
        var cancelScript = journal.StartToolScript("cancelled sequence", [
            new("lookup_value", "{\"key\":\"epsilon\"}"), new("lookup_value", "{\"key\":\"zeta\"}")]);
        var firstCancelled = await runtime.AdvanceToolScriptOnceAsync(cancelScript.Id);
        journal.Execute(new(Guid.NewGuid(), $"/approve {firstCancelled.Id:D}"));
        _ = await runtime.AdvanceToolScriptOnceAsync(cancelScript.Id);
        cancellation.Cancel();
        var cancelledThrown = false;
        try { _ = await runtime.RunToolScriptAsync(cancelScript.Id, cancellation.Token); }
        catch (OperationCanceledException) { cancelledThrown = true; }
        var cancelled = journal.ToolScripts().Single(item => item.Id == cancelScript.Id);
        check(cancelledThrown && cancelled.Status == "cancelled" && cancelled.CompletedSteps == 1 && invokes() == 4 &&
            journal.Snapshot()!.Events.Count(item => item.Kind == "Tool script cancelled") == 1,
            "cancellation between steps keeps completed steps durable and marks the script cancelled once");

        // Script D: a step naming an unregistered tool stages nothing.
        var unknownScript = journal.StartToolScript("unknown sequence", [new("unregistered_tool", "{}")]);
        var unknownRefused = false;
        try { _ = runtime.StageNextToolScriptStep(unknownScript.Id); }
        catch (InvalidOperationException error) when (error.Message.Contains("not owned by one enabled", StringComparison.Ordinal))
        { unknownRefused = true; }
        check(unknownRefused && journal.ActionsFor($"script:{unknownScript.Id:D}").Length == 0 && invokes() == 4,
            "a script step naming an unregistered tool stages nothing");

        // Journal reopen: terminal states, completed steps and results all survive.
        var reopened = new FixtureJournal(directory, coding: true);
        var reopenedScripts = reopened.ToolScripts();
        check(reopenedScripts.Single(item => item.Id == script.Id).Status == "completed" &&
            reopenedScripts.Single(item => item.Id == cancelScript.Id) is { Status: "cancelled", CompletedSteps: 1 } &&
            reopened.ToolResultsFor($"script:{script.Id:D}").Length == 3,
            "script terminal states, completed steps and results survive journal reopen");
    }
}
