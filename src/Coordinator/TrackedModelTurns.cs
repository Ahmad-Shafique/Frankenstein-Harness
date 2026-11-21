using Harness.Core;
using Harness.Infrastructure;

internal sealed class TrackedModelTurns(ModelRouter router, FixtureJournal? journal, ProviderRunBounds? bounds = null, string? providerInstruction = null)
{
    public async Task<(ModelRoute Route, ModelTurn Turn)> TurnAsync(ModelRoute route, string input, string role, string? taskId = null,
        CancellationToken cancellationToken = default)
    {
        if (bounds != null)
        {
            var instruction = providerInstruction ?? role switch
            {
                "planner" => """
                    Return only a JSON array of four objects. Each object must have string Id, Outcome, Acceptance
                    and an array of string Prerequisites. IDs are format, export, import, roundtrip. Format has no
                    prerequisites, export and import each require format, and roundtrip requires export and import.
                    Include positive integer EstimatedMinutes for each task and list any shared write resources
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
        if (journal == null) return (route, await router.Bind(route)(input, cancellationToken));
        await journal.WaitUntilRunningAsync(cancellationToken);
        // UTF-8 byte length plus framing allowance is a conservative estimate, not a provider token count.
        long? reservation = bounds == null ? null : (long)System.Text.Encoding.UTF8.GetByteCount(input) + 256 + bounds.MaxOutputTokens;
        var attempt = journal.BeginBoundAttempt(route, role, taskId, reservation);
        Func<string, CancellationToken, Task<ModelTurn>> dispatch;
        try
        {
            dispatch = router.Bind(attempt.Route, bounds?.MaxOutputTokens);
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
            result = await dispatch(input, cancellationToken);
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
        catch
        {
            journal.FinishAttempt(id, AttemptOutcome.Unknown);
            throw;
        }
        journal.FinishAttempt(id, AttemptOutcome.Succeeded, result);
        return (attempt.Route, result);
    }
}
