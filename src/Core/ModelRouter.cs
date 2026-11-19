namespace Harness.Core;

public sealed class ModelRouter(ModelCatalog catalog, IEnumerable<IModelConnection> connections)
{
    private readonly Dictionary<string, IModelConnection> routes =
        connections.ToDictionary(connection => connection.Id, StringComparer.Ordinal);

    public Func<string, CancellationToken, Task<ModelTurn>> Bind(ModelRoute route)
    {
        if (!routes.TryGetValue(route.ConnectionId, out var connection) ||
            catalog.Get(route.ConnectionId)?.Models.Any(model => model.Route == route) != true)
            throw new InvalidOperationException($"Model route unavailable: {route.ConnectionId}/{route.ModelId}.");
        return (input, cancellationToken) => connection.TurnAsync(route.ModelId, input, cancellationToken);
    }
}
