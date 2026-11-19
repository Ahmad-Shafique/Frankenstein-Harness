namespace Harness.Core;

public sealed class ModelRouter(ModelCatalog catalog, IEnumerable<IModelConnection> connections)
{
    private readonly Dictionary<string, IModelConnection> routes =
        connections.ToDictionary(connection => connection.Id, StringComparer.Ordinal);

    public Task<ModelTurn> TurnAsync(ModelRoute route, string input, CancellationToken cancellationToken = default)
    {
        if (!routes.TryGetValue(route.ConnectionId, out var connection) ||
            catalog.Get(route.ConnectionId)?.Models.Any(model => model.Route == route) != true)
            throw new InvalidOperationException($"Model route unavailable: {route.ConnectionId}/{route.ModelId}.");
        return connection.TurnAsync(route.ModelId, input, cancellationToken);
    }
}
