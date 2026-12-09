using System.Text.Json;
using Harness.Core;

namespace Harness.Providers;

public sealed class ZaiConnection(string id, HttpClient http, Func<string> readCredential, TimeProvider? clock = null) :
    OpenAiCompatibleConnection(id, http, readCredential), IManualModelMetadata
{
    public const string FlashModel = ProviderModelIds.ZaiGlm53Flash;
    protected override Uri CompletionEndpoint { get; } = new("https://api.z.ai/api/paas/v4/chat/completions");

    public ModelEntry DescribeManualModel(string modelId) => modelId == FlashModel
        ? new(new ModelRoute(Id, modelId), "GLM-5.3-Flash", 1_000_000, 131_072)
        : new(new ModelRoute(Id, modelId), modelId);

    public override Task<ModelPage> ListAsync(string? cursor, CancellationToken cancellationToken)
    {
        if (cursor != null) throw new ArgumentException("Z.ai model IDs are configured manually.", nameof(cursor));
        return Task.FromException<ModelPage>(new ProviderFailure(ProviderFailureKind.InvalidRequest));
    }

    protected override string? AcceptHeader(bool streaming) => streaming ? "text/event-stream" : "application/json";
    protected override TimeProvider StreamClock => clock ?? TimeProvider.System;
    protected override bool ReasoningContentStartsFirstToken => true;
    protected override string? StreamRequestId(JsonElement frame) =>
        OptionalString(frame, "id") ?? OptionalString(frame, "request_id");

    protected override CancellationTokenSource? CreateStreamTimeout(CancellationToken callerToken)
    {
        var turnTimeout = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
        if (Http.Timeout != Timeout.InfiniteTimeSpan) turnTimeout.CancelAfter(Http.Timeout);
        return turnTimeout;
    }

    protected override void AddProviderPayload(Dictionary<string, object> payload, bool streaming,
        IReadOnlyList<ModelToolDefinition>? tools)
    {
        if (streaming && tools != null) payload["tool_stream"] = true;
    }

    protected override TokenUsage? ReadUsage(JsonElement body)
    {
        if (!body.TryGetProperty("usage", out var counts) || counts.ValueKind != JsonValueKind.Object) return null;
        var input = OptionalCount(counts, "prompt_tokens");
        var cached = counts.TryGetProperty("prompt_tokens_details", out var promptDetails)
            ? OptionalCount(promptDetails, "cached_tokens") : OptionalCount(counts, "prompt_cache_hit_tokens");
        long? cacheMisses = input is { } prompt && cached is { } hits && hits <= prompt ? prompt - hits : null;
        var reasoning = counts.TryGetProperty("completion_tokens_details", out var completionDetails)
            ? OptionalCount(completionDetails, "reasoning_tokens") : null;
        return new TokenUsage(input, OptionalCount(counts, "completion_tokens"), "Z.ai reported",
            OptionalCount(counts, "total_tokens"), cached, cacheMisses, reasoning);
    }
}
