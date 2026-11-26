using Harness.Core;
using Harness.Infrastructure;

internal sealed class TrackedModelTurns(ModelRouter router, FixtureJournal? journal, ProviderRunBounds? bounds = null, string? providerInstruction = null)
{
    public async Task<(ModelRoute Route, ModelTurn Turn)> TurnAsync(ModelRoute route, string input, string role, string? taskId = null,
        CancellationToken cancellationToken = default, Func<string, string>? compactInput = null,
        IReadOnlyCollection<string>? requiredCapabilities = null, string? operation = null,
        Func<Func<Task>, Task>? waitWithoutSlot = null, ModelRoute? configuredFallback = null,
        IReadOnlyList<ModelToolDefinition>? tools = null)
    {
        var handoffInput = input;
        var toolTarget = taskId == null ? role : $"task:{taskId}";
        ToolAction[] pendingResults = journal?.PendingToolResults(toolTarget) ?? [];
        if (pendingResults.Length > 0)
            input = BuildToolResultTranscript(pendingResults) + "\n\n" + input;
        string? instruction = null;
        if (bounds != null)
        {
            instruction = providerInstruction ?? role switch
            {
                "planner" => """
                    Return only a JSON array of four objects. Each object must have string Id, Outcome, Acceptance
                    and an array of string Prerequisites. IDs are format, export, import, roundtrip. Format has no
                    prerequisites, export and import each require format, and roundtrip requires export and import.
                    Include EstimatedMinutes from 1 through 1000000 for each task and list any shared write resources
                    in ExclusiveResources. Apply the user's instructions first, then the selected Markdown
                    planning skill, then favor independently verifiable parallel work by default. Use the
                    delivery target when estimating. Preserve the required fixture graph and acceptance checks.
                    """,
                "reviewer" => "Verify the three schema headers agree with id,name. Return only approve or reject.",
                _ => "Return only the CSV header id,name as plain text for the selected fixture task."
            };
            input = instruction + "\n\n" + input;
        }
        cancellationToken.ThrowIfCancellationRequested();
        var preparedInput = input;
        operation ??= taskId == null ? role : $"{role} task {taskId}";
        Func<string, CancellationToken, Func<ModelUsageEvent, ValueTask>?, Task<ModelTurn>>? dispatch = null;
        long? Prepare(ModelRoute selected)
        {
            preparedInput = input;
            var required = Estimate(preparedInput);
            try
            {
                dispatch = router.BindTracked(selected, bounds?.MaxOutputTokens, required, requiredCapabilities,
                    operation, waitWithoutSlot, tools);
            }
            catch (ModelContextWindowException) when (compactInput != null)
            {
                var compactBody = compactInput(handoffInput);
                if (journal != null)
                {
                    var artifact = journal.SaveArtifact("compacted-input", handoffInput, "full input preserved when the handoff exceeded the model context window");
                    compactBody = $"[full input preserved as artifact {artifact.Id:D}]{Environment.NewLine}{compactBody}";
                }
                preparedInput = instruction == null ? compactBody : instruction + "\n\n" + compactBody;
                required = Estimate(preparedInput);
                dispatch = router.BindTracked(selected, bounds?.MaxOutputTokens, required, requiredCapabilities,
                    operation, waitWithoutSlot, tools);
            }
            return bounds == null ? null : required;
        }

        if (journal == null)
        {
            var selected = route;
            try { Prepare(selected); }
            catch (ModelCapabilityException) when (configuredFallback is { } fallback && fallback != route)
            {
                selected = fallback;
                Prepare(selected);
            }
            return (selected, await dispatch!(preparedInput, cancellationToken, null));
        }
        await journal.WaitUntilRunningAsync(cancellationToken);
        ModelAttempt attempt;
        while (true)
        {
            try
            {
                attempt = journal.BeginBoundAttempt(route, role, taskId, prepare: Prepare,
                    fallbackRoute: configuredFallback, purpose: operation, tools: tools);
                break;
            }
            catch (ModelCapabilityException error) when (error.Route != null && error.Capability != "context_window")
            {
                var target = taskId == null ? role : $"task:{taskId}";
                journal.RecordCodingEvent(
                    $"Capability blocked: {error.Message} Choose a different route with /model {target} <connection>/<model>.",
                    target: target);
                async Task WaitForChangeAndResumeAsync()
                {
                    await journal.WaitForModelBindingChangeAsync(target, error.Route!, cancellationToken);
                    await journal.WaitUntilRunningAsync(cancellationToken);
                }
                var waitForChange = (Func<Task>)WaitForChangeAndResumeAsync;
                if (waitWithoutSlot == null) await waitForChange();
                else await waitWithoutSlot(waitForChange);
            }
        }
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch
        {
            journal.MarkNotSent(attempt.Id);
            throw;
        }
        var id = attempt.Id;
        journal.MarkInvoked(id);
        ModelTurn result;
        try
        {
            ValueTask RecordUsage(ModelUsageEvent usageEvent)
            {
                journal.RecordStreamUsage(id, usageEvent);
                return ValueTask.CompletedTask;
            }
            result = await dispatch!(preparedInput, cancellationToken, RecordUsage);
        }
        catch (OperationCanceledException)
        {
            journal.FinishAttempt(id, AttemptOutcome.Cancelled);
            throw;
        }
        catch (ProviderFailure failure) when (failure.Kind == ProviderFailureKind.RateLimited)
        {
            journal.FinishAttempt(id, AttemptOutcome.RateLimited);
            throw;
        }
        catch (ProviderFailure failure) when (failure.Kind == ProviderFailureKind.Temporary)
        {
            journal.FinishAttempt(id, AttemptOutcome.Disconnected);
            journal.RecordProviderDisconnection(toolTarget, attempt.Route, failure.Kind);
            throw;
        }
        catch
        {
            journal.FinishAttempt(id, AttemptOutcome.Unknown);
            throw;
        }
        journal.FinishAttempt(id, AttemptOutcome.Succeeded, result);
        if (pendingResults.Length > 0) journal.MarkToolResultsDelivered(toolTarget, id);
        return (attempt.Route, result);

        long Estimate(string value) => checked((long)System.Text.Encoding.UTF8.GetByteCount(value) + 256 +
            (bounds?.MaxOutputTokens ?? 0) + ModelToolProtocol.DefinitionBytes(tools));
    }

    private static string BuildToolResultTranscript(IReadOnlyList<ToolAction> results) =>
        "[resolved tool results]\n" + string.Join("\n", results.Select(result =>
            result.ToolError != null
                ? $"call {result.ToolCallId} ({result.ToolName}) failed: {result.ToolError}"
                : $"call {result.ToolCallId} ({result.ToolName}): {result.ToolResultJson}"));
}
