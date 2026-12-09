using System.Text.Json;
using Harness.Core;

namespace Harness.Providers;

public sealed class DeepSeekConnection(string id, HttpClient http, Func<string> readCredential) :
    OpenAiCompatibleConnection(id, http, readCredential)
{
    private static readonly Uri ModelsEndpoint = new("https://api.deepseek.com/models");
    protected override Uri CompletionEndpoint { get; } = new("https://api.deepseek.com/chat/completions");

    public override async Task<ModelPage> ListAsync(string? cursor, CancellationToken cancellationToken)
    {
        if (cursor != null) throw new ArgumentException("DeepSeek discovery returns one list.", nameof(cursor));
        using var request = CreateRequest(HttpMethod.Get, ModelsEndpoint);
        using var json = await SendJsonAsync(request, cancellationToken);
        try
        {
            var models = json.RootElement.GetProperty("data").EnumerateArray().Select(model =>
            {
                var modelId = RequiredString(model, "id");
                return new ModelEntry(new(Id, modelId), OptionalString(model, "name") ?? modelId,
                    OptionalCount(model, "context_window"), OptionalCount(model, "max_output_tokens"),
                    OptionalCapabilities(model, "capabilities"));
            }).ToArray();
            return new ModelPage(models, null);
        }
        catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException)
        {
            throw new ProviderFailure(ProviderFailureKind.InvalidResponse);
        }
    }

    protected override void AddProviderPayload(Dictionary<string, object> payload, bool streaming,
        IReadOnlyList<ModelToolDefinition>? tools)
    {
        if (streaming) payload["stream_options"] = new { include_usage = true };
    }

    protected override TokenUsage? ReadUsage(JsonElement body)
    {
        if (!body.TryGetProperty("usage", out var counts) || counts.ValueKind != JsonValueKind.Object) return null;
        var reasoning = counts.TryGetProperty("completion_tokens_details", out var details)
            ? OptionalCount(details, "reasoning_tokens") : null;
        return new TokenUsage(OptionalCount(counts, "prompt_tokens"), OptionalCount(counts, "completion_tokens"),
            "DeepSeek reported", OptionalCount(counts, "total_tokens"),
            OptionalCount(counts, "prompt_cache_hit_tokens"), OptionalCount(counts, "prompt_cache_miss_tokens"),
            reasoning);
    }

    private static string[]? OptionalCapabilities(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.Array) throw new ProviderFailure(ProviderFailureKind.InvalidResponse);
        var capabilities = value.EnumerateArray().Select(item =>
            item.ValueKind == JsonValueKind.String ? item.GetString()?.Trim().ToLowerInvariant() : null).ToArray();
        if (capabilities.Any(capability => capability == null))
            throw new ProviderFailure(ProviderFailureKind.InvalidResponse);
        var normalized = capabilities.Select(capability => capability!).ToArray();
        try { ModelCapabilities.Validate(normalized, name); }
        catch (ArgumentException) { throw new ProviderFailure(ProviderFailureKind.InvalidResponse); }
        return normalized;
    }
}
