namespace Harness.Core;

public class ModelCapabilityException(string message, ModelRoute? route = null, string? capability = null)
    : InvalidOperationException(message)
{
    public ModelRoute? Route { get; } = route;
    public string? Capability { get; } = capability;
}

public sealed class ModelContextWindowException(ModelRoute route, long contextWindow, long estimatedRequirement,
    string operation = "model turn")
    : ModelCapabilityException(
        $"Model {route.ConnectionId}/{route.ModelId} cannot perform {operation}: it advertises a context window of {contextWindow}, " +
        $"but this request is estimated at {estimatedRequirement} bytes-equivalent, including framing and reserved output.",
        route, "context_window")
{
    public new ModelRoute Route { get; } = route;
    public long ContextWindow { get; } = contextWindow;
    public long EstimatedRequirement { get; } = estimatedRequirement;
}

public sealed class ModelRouter
{
    private readonly ModelCatalog catalog;
    private readonly Dictionary<string, IModelConnection> routes;
    private readonly Dictionary<string, SemaphoreSlim> providerCapacity = new(StringComparer.Ordinal);

    public ModelRouter(ModelCatalog catalog, IEnumerable<IModelConnection> connections,
        IEnumerable<ProviderConnection>? providerConfigurations = null)
    {
        this.catalog = catalog;
        routes = connections.ToDictionary(connection => connection.Id, StringComparer.Ordinal);
        foreach (var provider in providerConfigurations ?? [])
        {
            if (provider.MaxConcurrentTurns is not { } limit) continue;
            if (limit is < 1 or > 20)
                throw new ArgumentOutOfRangeException(nameof(providerConfigurations), "Provider concurrency must be from 1 through 20.");
            providerCapacity.Add(provider.Id, new SemaphoreSlim(limit, limit));
        }
    }

    public ModelRoute SelectPoolRoute(IReadOnlyList<ModelRoute> pool, int startIndex,
        IReadOnlyCollection<string>? requiredCapabilities = null)
    {
        ArgumentNullException.ThrowIfNull(pool);
        if (pool.Count == 0) throw new ArgumentException("The model pool cannot be empty.", nameof(pool));
        ModelCapabilities.Validate(requiredCapabilities, nameof(requiredCapabilities));
        var required = (requiredCapabilities ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var start = ((startIndex % pool.Count) + pool.Count) % pool.Count;

        // Prefer a route whose catalog explicitly confirms every required capability.
        // If no route confirms them, unknown metadata stays trialable in pool order.
        for (var pass = 0; pass < 2; pass++)
        {
            for (var offset = 0; offset < pool.Count; offset++)
            {
                var route = pool[(start + offset) % pool.Count];
                if (!routes.ContainsKey(route.ConnectionId)) continue;
                var entry = catalog.Get(route.ConnectionId)?.Models.FirstOrDefault(model => model.Route == route);
                if (entry == null) continue;
                if (entry.Capabilities is null)
                {
                    if (pass == 1) return route;
                    continue;
                }
                var confirmed = required.All(capability => entry.Capabilities.Contains(capability, StringComparer.OrdinalIgnoreCase));
                var knownMissing = required.Any(capability => !entry.Capabilities.Contains(capability, StringComparer.OrdinalIgnoreCase));
                if (pass == 0 && confirmed || pass == 1 && !knownMissing)
                    return route;
            }
        }

        // Preserve the caller's actionable wait or explicitly configured fallback path
        // when every available route advertises a missing capability.
        return pool[start];
    }

    public Func<string, CancellationToken, Task<ModelTurn>> Bind(ModelRoute route, int? maxOutputTokens = null,
        long? estimatedTotalTokens = null, IReadOnlyCollection<string>? requiredCapabilities = null,
        string operation = "model turn", IReadOnlyList<ModelToolDefinition>? tools = null)
    {
        var dispatch = BindTracked(route, maxOutputTokens, estimatedTotalTokens, requiredCapabilities, operation,
            tools: tools);
        return (input, cancellationToken) => dispatch(input, cancellationToken, null);
    }

    public Func<string, CancellationToken, Func<ModelUsageEvent, ValueTask>?, Task<ModelTurn>> BindTracked(
        ModelRoute route, int? maxOutputTokens = null, long? estimatedTotalTokens = null,
        IReadOnlyCollection<string>? requiredCapabilities = null, string operation = "model turn",
        Func<Func<Task>, Task>? waitWithoutSlot = null, IReadOnlyList<ModelToolDefinition>? tools = null)
    {
        if (!routes.TryGetValue(route.ConnectionId, out var connection) ||
            catalog.Get(route.ConnectionId)?.Models.FirstOrDefault(model => model.Route == route) is not { } entry)
            throw new ModelCapabilityException(
                $"Model {route.ConnectionId}/{route.ModelId} cannot perform {operation}: the route is unavailable.",
                route, "route_unavailable");
        ModelCapabilities.Validate(requiredCapabilities, nameof(requiredCapabilities));
        _ = ModelToolProtocol.DefinitionBytes(tools);
        if (tools != null && connection is not IToolCallingModelConnection)
            throw new ModelCapabilityException(
                $"Model {route.ConnectionId}/{route.ModelId} cannot perform {operation}: the connection does not support function calls.",
                route, ModelCapabilities.ToolCalls);
        var required = (requiredCapabilities ?? Array.Empty<string>()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (tools != null) required.Add(ModelCapabilities.ToolCalls);
        if (required.Count > 0 && entry.Capabilities is { } advertised)
        {
            var missing = required.Where(capability => !advertised.Contains(capability, StringComparer.OrdinalIgnoreCase)).ToArray();
            if (missing.Length > 0)
                throw new ModelCapabilityException(
                    $"Model {route.ConnectionId}/{route.ModelId} cannot perform {operation}: missing advertised capability " +
                    $"{string.Join(", ", missing)}.", route, missing[0]);
        }
        if (maxOutputTokens is { } maximum)
        {
            if (connection is not IBoundedModelConnection bounded || entry.MaxOutputTokens < maximum)
                throw new ModelCapabilityException(
                    $"Model {route.ConnectionId}/{route.ModelId} cannot perform {operation}: it does not advertise the configured output limit of {maximum}.",
                    route, "maximum_output_tokens");
            if (estimatedTotalTokens is { } boundedEstimate && entry.ContextWindow is { } boundedWindow &&
                boundedEstimate > boundedWindow)
                throw new ModelContextWindowException(route, boundedWindow, boundedEstimate, operation);
            return (input, cancellationToken, onUsage) => WithProviderCapacityAsync(
                () => Dispatch(input, cancellationToken, onUsage, maximum),
                providerCapacity.GetValueOrDefault(route.ConnectionId), cancellationToken, waitWithoutSlot);
        }
        if (estimatedTotalTokens is { } estimate && entry.ContextWindow is { } window && estimate > window)
            throw new ModelContextWindowException(route, window, estimate, operation);
        return (input, cancellationToken, onUsage) => WithProviderCapacityAsync(
            () => Dispatch(input, cancellationToken, onUsage, null),
            providerCapacity.GetValueOrDefault(route.ConnectionId), cancellationToken, waitWithoutSlot);

        Task<ModelTurn> Dispatch(string input, CancellationToken cancellationToken,
            Func<ModelUsageEvent, ValueTask>? onUsage, int? maximum)
        {
            if (tools != null)
            {
                if (onUsage != null && connection is IStreamingToolCallingModelConnection streamingTools)
                    return streamingTools.TurnWithToolsStreamingAsync(route.ModelId, input, tools, maximum, onUsage,
                        cancellationToken);
                return ((IToolCallingModelConnection)connection).TurnWithToolsAsync(route.ModelId, input, tools,
                    maximum, cancellationToken);
            }
            if (maximum is { } max)
                return ((IBoundedModelConnection)connection).TurnBoundedAsync(route.ModelId, input, max, cancellationToken);
            return onUsage != null && connection is IStreamingModelConnection streaming
                ? streaming.TurnStreamingAsync(route.ModelId, input, null, onUsage, cancellationToken)
                : connection.TurnAsync(route.ModelId, input, cancellationToken);
        }
    }

    private static async Task<ModelTurn> WithProviderCapacityAsync(Func<Task<ModelTurn>> dispatch,
        SemaphoreSlim? capacity, CancellationToken cancellationToken, Func<Func<Task>, Task>? waitWithoutSlot)
    {
        if (capacity == null) return await dispatch();
        var acquired = false;
        try
        {
            async Task AcquireAsync()
            {
                await capacity.WaitAsync(cancellationToken);
                acquired = true;
            }

            if (waitWithoutSlot == null) await AcquireAsync();
            else await waitWithoutSlot(AcquireAsync);
            return await dispatch();
        }
        finally
        {
            if (acquired) capacity.Release();
        }
    }
}
