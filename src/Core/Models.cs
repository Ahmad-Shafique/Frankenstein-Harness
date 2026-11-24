using System.Text.Json;

namespace Harness.Core;

public sealed record ModelRoute(string ConnectionId, string ModelId);
public sealed record ModelEntry(ModelRoute Route, string DisplayName, long? ContextWindow = null,
    long? MaxOutputTokens = null, string[]? Capabilities = null);
public sealed record ModelPage(IReadOnlyList<ModelEntry> Models, string? NextCursor);
public sealed record CatalogSnapshot(DateTimeOffset RefreshedAt, IReadOnlyList<ModelEntry> Models);
public sealed record ModelTurn(string Text, string RequestId, TokenUsage? Usage = null,
    string? ResolvedModel = null, string? FinishReason = null, ProviderCharge? ProviderReportedCost = null,
    TimeSpan? TimeToFirstToken = null, ModelToolCall[]? ToolCalls = null);
public sealed record ModelToolDefinition(string Name, string Description, JsonElement Parameters);
public sealed record ModelToolCall(string Id, string Name, string ArgumentsJson);
public sealed record ModelUsageEvent(string EventId, TokenUsage Usage, DateTimeOffset ObservedAt, bool IsFinal);

public static class ProviderModelIds
{
    public const string ZaiGlm53Flash = "glm-5.3-flash";
}

public static class ModelCapabilities
{
    public const string StructuredOutput = "structured_output";
    public const string ToolCalls = "tool_calls";
    public const string VisionInput = "vision_input";

    public static bool IsValid(string? capability) => capability is { Length: > 0 } &&
        capability.Length <= 64 && capability[0] is >= 'a' and <= 'z' &&
        capability.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-');

    public static void Validate(IEnumerable<string>? capabilities, string parameterName)
    {
        if (capabilities == null) return;
        var values = capabilities.ToArray();
        if (values.Any(value => !IsValid(value)) ||
            values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != values.Length)
            throw new ArgumentException("Capabilities must be unique lowercase identifiers.", parameterName);
    }
}

public interface IModelConnection
{
    string Id { get; }
    Task<ModelPage> ListAsync(string? cursor, CancellationToken cancellationToken);
    Task<ModelTurn> TurnAsync(string modelId, string input, CancellationToken cancellationToken);
}

public interface IBoundedModelConnection : IModelConnection
{
    Task<ModelTurn> TurnBoundedAsync(string modelId, string input, int maxOutputTokens, CancellationToken cancellationToken);
}

public interface IStreamingModelConnection : IModelConnection
{
    Task<ModelTurn> TurnStreamingAsync(string modelId, string input, int? maxOutputTokens,
        Func<ModelUsageEvent, ValueTask> onUsage, CancellationToken cancellationToken);
}

public interface IToolCallingModelConnection : IModelConnection
{
    Task<ModelTurn> TurnWithToolsAsync(string modelId, string input, IReadOnlyList<ModelToolDefinition> tools,
        int? maxOutputTokens, CancellationToken cancellationToken);
}

public interface IStreamingToolCallingModelConnection : IToolCallingModelConnection
{
    Task<ModelTurn> TurnWithToolsStreamingAsync(string modelId, string input, IReadOnlyList<ModelToolDefinition> tools,
        int? maxOutputTokens, Func<ModelUsageEvent, ValueTask> onUsage, CancellationToken cancellationToken);
}

public interface IManualModelMetadata
{
    ModelEntry DescribeManualModel(string modelId);
}

public sealed class ModelCatalog
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, CatalogSnapshot> snapshots =
        new(StringComparer.Ordinal);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> refreshLocks =
        new(StringComparer.Ordinal);

    public CatalogSnapshot? Get(string connectionId) => snapshots.GetValueOrDefault(connectionId);

    public Task<CatalogSnapshot> LoadAsync(IModelConnection connection, IReadOnlyList<string>? manualIds,
        CancellationToken cancellationToken)
    {
        if (manualIds == null) return RefreshAsync(connection, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var models = manualIds.Select(id => connection is IManualModelMetadata metadata
            ? metadata.DescribeManualModel(id)
            : new ModelEntry(new ModelRoute(connection.Id, id), id)).ToArray();
        var snapshot = new CatalogSnapshot(DateTimeOffset.UtcNow, Array.AsReadOnly(models));
        snapshots[connection.Id] = snapshot;
        return Task.FromResult(snapshot);
    }

    public async Task<CatalogSnapshot> RefreshAsync(
        IModelConnection connection, CancellationToken cancellationToken = default)
    {
        var gate = refreshLocks.GetOrAdd(connection.Id, _ => new SemaphoreSlim(1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            var entries = new Dictionary<ModelRoute, ModelEntry>();
            var cursors = new HashSet<string>(StringComparer.Ordinal);
            string? cursor = null;
            do
            {
                var page = await connection.ListAsync(cursor, cancellationToken);
                foreach (var entry in page.Models)
                {
                    if (entry.Route.ConnectionId != connection.Id ||
                        string.IsNullOrWhiteSpace(entry.Route.ModelId) ||
                        !entries.TryAdd(entry.Route, entry))
                        throw new InvalidDataException("Invalid or duplicate model route.");
                    try { ModelCapabilities.Validate(entry.Capabilities, nameof(page.Models)); }
                    catch (ArgumentException error) { throw new InvalidDataException("Invalid model capability metadata.", error); }
                }

                cursor = page.NextCursor;
                if (cursor != null && !cursors.Add(cursor))
                    throw new InvalidDataException("Model listing repeated a pagination cursor.");
            }
            while (cursor != null);

            cancellationToken.ThrowIfCancellationRequested();
            var snapshot = new CatalogSnapshot(DateTimeOffset.UtcNow, Array.AsReadOnly(entries.Values.ToArray()));
            snapshots[connection.Id] = snapshot;
            return snapshot;
        }
        finally
        {
            gate.Release();
        }
    }
}
