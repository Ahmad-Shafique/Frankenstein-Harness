using Harness.Core;
using Harness.Infrastructure;

internal sealed class TrackedModelTurns(ModelRouter router, FixtureJournal? journal)
{
    public async Task<ModelTurn> TurnAsync(ModelRoute route, string input, string role, string? taskId = null,
        CancellationToken cancellationToken = default)
    {
        var dispatch = router.Bind(route);
        cancellationToken.ThrowIfCancellationRequested();
        if (journal == null) return await dispatch(input, cancellationToken);
        var id = journal.BeginAttempt(Guid.NewGuid(), route, role, taskId);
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
        return result;
    }
}
