namespace Harness.Core;

public sealed class ModelRouter(ModelCatalog catalog, IEnumerable<IModelConnection> connections)
{
    private readonly Dictionary<string, IModelConnection> routes =
        connections.ToDictionary(connection => connection.Id, StringComparer.Ordinal);

    public Func<string, CancellationToken, Task<ModelTurn>> Bind(ModelRoute route, int? maxOutputTokens = null)
    {
        if (!routes.TryGetValue(route.ConnectionId, out var connection) ||
            catalog.Get(route.ConnectionId)?.Models.FirstOrDefault(model => model.Route == route) is not { } entry)
            throw new InvalidOperationException($"Model route unavailable: {route.ConnectionId}/{route.ModelId}.");
        if (maxOutputTokens is { } maximum)
        {
            if (connection is not IBoundedModelConnection bounded || entry.MaxOutputTokens < maximum)
                throw new InvalidOperationException("The selected model does not support the configured output limit.");
            return (input, cancellationToken) => bounded.TurnBoundedAsync(route.ModelId, input, maximum, cancellationToken);
        }
        return (input, cancellationToken) => connection.TurnAsync(route.ModelId, input, cancellationToken);
    }
}
