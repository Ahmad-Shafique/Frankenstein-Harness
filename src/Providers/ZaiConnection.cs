using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Harness.Core;

namespace Harness.Providers;

public sealed class ZaiConnection(string id, HttpClient http, Func<string> readCredential, TimeProvider? clock = null) :
    IBoundedModelConnection, IStreamingModelConnection, IStreamingToolCallingModelConnection, IManualModelMetadata
{
    public const string FlashModel = ProviderModelIds.ZaiGlm53Flash;
    private static readonly Uri CompletionEndpoint = new("https://api.z.ai/api/paas/v4/chat/completions");

    public string Id => id;

    public ModelEntry DescribeManualModel(string modelId) => modelId == FlashModel
        ? new(new ModelRoute(Id, modelId), "GLM-5.3-Flash", 1_000_000, 131_072)
        : new(new ModelRoute(Id, modelId), modelId);

    public Task<ModelPage> ListAsync(string? cursor, CancellationToken cancellationToken)
    {
        if (cursor != null) throw new ArgumentException("Z.ai model IDs are configured manually.", nameof(cursor));
        return Task.FromException<ModelPage>(new ProviderFailure(ProviderFailureKind.InvalidRequest));
    }

    public Task<ModelTurn> TurnAsync(string modelId, string input, CancellationToken cancellationToken) =>
        CompleteAsync(modelId, input, null, cancellationToken);

    public Task<ModelTurn> TurnBoundedAsync(string modelId, string input, int maxOutputTokens, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxOutputTokens);
        return CompleteAsync(modelId, input, maxOutputTokens, cancellationToken);
    }

    public Task<ModelTurn> TurnStreamingAsync(string modelId, string input, int? maxOutputTokens,
        Func<ModelUsageEvent, ValueTask> onUsage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(onUsage);
        if (maxOutputTokens is { } maximum) ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        return StreamAsync(modelId, input, maxOutputTokens, onUsage, cancellationToken);
    }

    public Task<ModelTurn> TurnWithToolsAsync(string modelId, string input, IReadOnlyList<ModelToolDefinition> tools,
        int? maxOutputTokens, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tools);
        if (maxOutputTokens is { } maximum) ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        return CompleteAsync(modelId, input, maxOutputTokens, cancellationToken, tools);
    }

    public Task<ModelTurn> TurnWithToolsStreamingAsync(string modelId, string input,
        IReadOnlyList<ModelToolDefinition> tools, int? maxOutputTokens,
        Func<ModelUsageEvent, ValueTask> onUsage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(onUsage);
        if (maxOutputTokens is { } maximum) ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        return StreamAsync(modelId, input, maxOutputTokens, onUsage, cancellationToken, tools);
    }

    private async Task<ModelTurn> CompleteAsync(string modelId, string input, int? maxOutputTokens,
        CancellationToken cancellationToken, IReadOnlyList<ModelToolDefinition>? tools = null)
    {
        using var request = Request(streaming: false);
        var payload = new Dictionary<string, object>
        {
            ["model"] = modelId,
            ["messages"] = new[] { new { role = "user", content = input } },
            ["stream"] = false
        };
        if (maxOutputTokens is { } maximum) payload["max_tokens"] = maximum;
        if (tools != null)
        {
            payload["tools"] = ModelToolProtocol.ToOpenAiDefinitions(tools);
            payload["tool_choice"] = "auto";
        }
        request.Content = JsonContent.Create(payload);
        using var json = await SendAsync(request, cancellationToken);
        try
        {
            var body = json.RootElement;
            var choices = body.GetProperty("choices").EnumerateArray();
            if (!choices.MoveNext()) throw new ProviderFailure(ProviderFailureKind.InvalidResponse);
            var choice = choices.Current;
            var message = choice.GetProperty("message");
            var toolCalls = ModelToolProtocol.ReadCalls(message);
            if (toolCalls != null && tools == null) throw new ProviderFailure(ProviderFailureKind.InvalidResponse);
            var content = message.TryGetProperty("content", out var contentValue) && contentValue.ValueKind == JsonValueKind.String
                ? contentValue.GetString()!
                : toolCalls != null && (!message.TryGetProperty("content", out contentValue) || contentValue.ValueKind == JsonValueKind.Null)
                    ? ""
                    : throw new ProviderFailure(ProviderFailureKind.InvalidResponse);
            return new ModelTurn(content, RequiredString(body, "id"), ReadUsage(body),
                RequiredString(body, "model"), OptionalString(choice, "finish_reason"), ToolCalls: toolCalls);
        }
        catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException or InvalidDataException or JsonException)
        {
            throw new ProviderFailure(ProviderFailureKind.InvalidResponse);
        }
    }

    private async Task<ModelTurn> StreamAsync(string modelId, string input, int? maxOutputTokens,
        Func<ModelUsageEvent, ValueTask> onUsage, CancellationToken cancellationToken,
        IReadOnlyList<ModelToolDefinition>? tools = null)
    {
        var timeProvider = clock ?? TimeProvider.System;
        var dispatchedAt = timeProvider.GetUtcNow();
        using var turnTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (http.Timeout != Timeout.InfiniteTimeSpan) turnTimeout.CancelAfter(http.Timeout);
        var streamToken = turnTimeout.Token;
        using var request = Request(streaming: true);
        var payload = new Dictionary<string, object>
        {
            ["model"] = modelId,
            ["messages"] = new[] { new { role = "user", content = input } },
            ["stream"] = true
        };
        if (maxOutputTokens is { } maximum) payload["max_tokens"] = maximum;
        if (tools != null)
        {
            payload["tools"] = ModelToolProtocol.ToOpenAiDefinitions(tools);
            payload["tool_choice"] = "auto";
            payload["tool_stream"] = true;
        }
        request.Content = JsonContent.Create(payload);
        using var response = await SendStreamingAsync(request, streamToken);
        await using var body = await response.Content.ReadAsStreamAsync(streamToken);
        using var reader = new StreamReader(body);
        var text = new StringBuilder();
        var toolCalls = new ModelToolProtocol.StreamAccumulator();
        var dataLines = new List<string>();
        string? requestId = null;
        string? resolvedModel = null;
        string? finishReason = null;
        TokenUsage? usage = null;
        DateTimeOffset? firstTokenAt = null;
        var usageSequence = 0;
        var sawDone = false;

        async Task ProcessEventAsync()
        {
            var data = string.Join("\n", dataLines);
            dataLines.Clear();
            if (data == "[DONE]")
            {
                sawDone = true;
                return;
            }

            using var json = JsonDocument.Parse(data);
            var frame = json.RootElement;
            requestId ??= OptionalString(frame, "id") ?? OptionalString(frame, "request_id");
            resolvedModel ??= OptionalString(frame, "model");
            var finalUsage = false;
            if (frame.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array)
            {
                finalUsage = choices.GetArrayLength() == 0;
                foreach (var choice in choices.EnumerateArray())
                {
                    if (choice.TryGetProperty("delta", out var delta) && delta.ValueKind == JsonValueKind.Object &&
                        delta.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String)
                    {
                        var deltaText = content.GetString();
                        if (!string.IsNullOrEmpty(deltaText))
                        {
                            text.Append(deltaText);
                            firstTokenAt ??= timeProvider.GetUtcNow();
                        }
                    }
                    if (choice.TryGetProperty("delta", out delta) && delta.ValueKind == JsonValueKind.Object)
                        toolCalls.Append(delta);
                    if (choice.TryGetProperty("delta", out delta) && delta.ValueKind == JsonValueKind.Object &&
                        delta.TryGetProperty("reasoning_content", out var reasoning) &&
                        reasoning.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(reasoning.GetString()))
                        firstTokenAt ??= timeProvider.GetUtcNow();
                    var currentFinish = OptionalString(choice, "finish_reason");
                    if (currentFinish != null)
                    {
                        finishReason = currentFinish;
                        finalUsage = true;
                    }
                }
            }

            if (ReadUsage(frame) is { } observedUsage)
            {
                usage = observedUsage;
                if (requestId == null) throw new ProviderFailure(ProviderFailureKind.InvalidResponse);
                await onUsage(new ModelUsageEvent($"{requestId}:{++usageSequence}", observedUsage,
                    timeProvider.GetUtcNow(), finalUsage));
            }
        }

        try
        {
            string? line;
            while ((line = await reader.ReadLineAsync(streamToken)) != null)
            {
                if (line.Length == 0)
                {
                    if (dataLines.Count > 0) await ProcessEventAsync();
                }
                else if (line.StartsWith("data:", StringComparison.Ordinal))
                    dataLines.Add(line.Length > 5 && line[5] == ' ' ? line[6..] : line[5..]);
            }
            if (dataLines.Count > 0) await ProcessEventAsync();
            if (!sawDone) throw new ProviderFailure(ProviderFailureKind.Temporary);
            if (requestId == null) throw new ProviderFailure(ProviderFailureKind.InvalidResponse);
            var parsedCalls = toolCalls.Complete();
            if (parsedCalls != null && tools == null) throw new ProviderFailure(ProviderFailureKind.InvalidResponse);
            return new ModelTurn(text.ToString(), requestId, usage, resolvedModel, finishReason,
                TimeToFirstToken: firstTokenAt - dispatchedAt, ToolCalls: parsedCalls);
        }
        catch (ProviderFailure) { throw; }
        catch (InvalidDataException) { throw new ProviderFailure(ProviderFailureKind.InvalidResponse); }
        catch (IOException)
        {
            throw new ProviderFailure(ProviderFailureKind.Temporary);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ProviderFailure(ProviderFailureKind.Temporary);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            throw new ProviderFailure(ProviderFailureKind.InvalidResponse);
        }
    }

    private HttpRequestMessage Request(bool streaming) =>
        OpenAiHttpRequests.CreateRequest(HttpMethod.Post, CompletionEndpoint, readCredential(),
            streaming ? "text/event-stream" : "application/json");

    private Task<JsonDocument> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        OpenAiHttpRequests.SendJsonAsync(http, request, cancellationToken);

    private Task<HttpResponseMessage> SendStreamingAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        OpenAiHttpRequests.SendEventStreamAsync(http, request, cancellationToken);

    private static TokenUsage? ReadUsage(JsonElement body)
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

    private static string RequiredString(JsonElement parent, string name) =>
        OptionalString(parent, name) ?? throw new ProviderFailure(ProviderFailureKind.InvalidResponse);

    private static string? OptionalString(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString() : null;

    private static long? OptionalCount(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var count) && count >= 0 ? count : null;
}
