using Harness.Core;
using Harness.Infrastructure;

internal sealed class TrackedModelTurns(ModelRouter router, FixtureJournal? journal)
{
    public async Task<(ModelRoute Route, ModelTurn Turn)> TurnAsync(ModelRoute route, string input, string role, string? taskId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (journal == null) return (route, await router.Bind(route)(input, cancellationToken));
        await journal.WaitUntilRunningAsync(cancellationToken);
        var attempt = journal.BeginBoundAttempt(route, role, taskId);
        var dispatch = router.Bind(attempt.Route);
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
