using Harness.Core;

namespace Harness.Providers;

public sealed class FixtureConnection(string id) : IModelConnection
{
    public string Id => id;
    public bool FailSecondPage { get; set; }

    public Task<ModelPage> ListAsync(string? cursor, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return cursor switch
        {
            null => Task.FromResult(new ModelPage([new(new(id, "standard"), "Shared")], "second")),
            "second" when FailSecondPage => Task.FromException<ModelPage>(new IOException("Fixture outage.")),
            "second" => Task.FromResult(new ModelPage([new(new(id, "extended"), "Extended")], null)),
            _ => throw new ArgumentException("Unknown fixture cursor.", nameof(cursor))
        };
    }

    public Task<ModelTurn> TurnAsync(string modelId, string input, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (modelId is not ("standard" or "extended"))
            throw new ArgumentException("Unknown fixture model.", nameof(modelId));
        return Task.FromResult(new ModelTurn($"{id}/{modelId}: {input}", $"fixture-{Guid.NewGuid():N}"));
    }
}
