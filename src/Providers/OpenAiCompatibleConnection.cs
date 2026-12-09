using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Harness.Core;

namespace Harness.Providers;

/// <summary>Shared completion transport and OpenAI-compatible JSON/SSE handling.</summary>
public abstract class OpenAiCompatibleConnection :
    IBoundedModelConnection, IStreamingModelConnection, IStreamingToolCallingModelConnection
{
    private readonly Func<string> readCredential;

    protected OpenAiCompatibleConnection(string id, HttpClient http, Func<string> readCredential)
    {
        Id = id;
        Http = http;
        this.readCredential = readCredential;
    }

    public string Id { get; }

    protected HttpClient Http { get; }
    protected abstract Uri CompletionEndpoint { get; }
    protected abstract TokenUsage? ReadUsage(JsonElement body);
    protected virtual string? AcceptHeader(bool streaming) => null;
    protected virtual void AddProviderPayload(Dictionary<string, object> payload, bool streaming,
        IReadOnlyList<ModelToolDefinition>? tools) { }
    protected virtual TimeProvider StreamClock => TimeProvider.System;
    protected virtual bool ReasoningContentStartsFirstToken => false;
    protected virtual string? StreamRequestId(JsonElement frame) => OptionalString(frame, "id");
    protected virtual CancellationTokenSource? CreateStreamTimeout(CancellationToken callerToken) => null;

    public abstract Task<ModelPage> ListAsync(string? cursor, CancellationToken cancellationToken);

    public Task<ModelTurn> TurnAsync(string modelId, string input, CancellationToken cancellationToken) =>
        CompleteAsync(modelId, input, null, cancellationToken);

    public Task<ModelTurn> TurnBoundedAsync(string modelId, string input, int maxOutputTokens,
        CancellationToken cancellationToken)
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

    public Task<ModelTurn> TurnWithToolsAsync(string modelId, string input,
        IReadOnlyList<ModelToolDefinition> tools, int? maxOutputTokens, CancellationToken cancellationToken)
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

    protected HttpRequestMessage CreateRequest(HttpMethod method, Uri uri, string? accept = null)
    {
        var credential = readCredential();
        if (string.IsNullOrWhiteSpace(credential) || credential.Any(char.IsWhiteSpace))
            throw new ProviderFailure(ProviderFailureKind.Authentication);
        var request = new HttpRequestMessage(method, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        if (accept != null) request.Headers.Accept.ParseAdd(accept);
        return request;
    }

    protected async Task<JsonDocument> SendJsonAsync(HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                throw new ProviderFailure(FailureKind(status), status);
            }
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        }
        catch (HttpRequestException)
        {
            throw new ProviderFailure(ProviderFailureKind.Temporary);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ProviderFailure(ProviderFailureKind.Temporary);
        }
        catch (JsonException)
        {
            throw new ProviderFailure(ProviderFailureKind.InvalidResponse);
        }
    }

    protected async Task<HttpResponseMessage> SendEventStreamAsync(HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        try
        {
            var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                response.Dispose();
                throw new ProviderFailure(FailureKind(status), status);
            }
            if (response.Content.Headers.ContentType?.MediaType != "text/event-stream")
            {
                response.Dispose();
                throw new ProviderFailure(ProviderFailureKind.InvalidResponse);
            }
            return response;
        }
        catch (HttpRequestException)
        {
            throw new ProviderFailure(ProviderFailureKind.Temporary);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ProviderFailure(ProviderFailureKind.Temporary);
        }
    }

    protected static string RequiredString(JsonElement parent, string name) =>
        OptionalString(parent, name) ?? throw new ProviderFailure(ProviderFailureKind.InvalidResponse);

    protected static string? OptionalString(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString() : null;

    protected static long? OptionalCount(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var count) && count >= 0 ? count : null;

    private async Task<ModelTurn> CompleteAsync(string modelId, string input, int? maxOutputTokens,
        CancellationToken cancellationToken, IReadOnlyList<ModelToolDefinition>? tools = null)
    {
        using var request = CreateCompletionRequest(modelId, input, maxOutputTokens, streaming: false, tools);
        using var json = await SendJsonAsync(request, cancellationToken);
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
        var timeProvider = StreamClock;
        var dispatchedAt = timeProvider.GetUtcNow();
        using var turnTimeout = CreateStreamTimeout(cancellationToken);
        var streamToken = turnTimeout?.Token ?? cancellationToken;
        using var request = CreateCompletionRequest(modelId, input, maxOutputTokens, streaming: true, tools);
        using var response = await SendEventStreamAsync(request, streamToken);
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
            requestId ??= StreamRequestId(frame);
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
                    {
                        toolCalls.Append(delta);
                        if (ReasoningContentStartsFirstToken &&
                            delta.TryGetProperty("reasoning_content", out var reasoning) &&
                            reasoning.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(reasoning.GetString()))
                            firstTokenAt ??= timeProvider.GetUtcNow();
                    }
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

    private HttpRequestMessage CreateCompletionRequest(string modelId, string input, int? maxOutputTokens,
        bool streaming, IReadOnlyList<ModelToolDefinition>? tools)
    {
        var request = CreateRequest(HttpMethod.Post, CompletionEndpoint, AcceptHeader(streaming));
        try
        {
            var payload = new Dictionary<string, object>
            {
                ["model"] = modelId,
                ["messages"] = new[] { new { role = "user", content = input } },
                ["stream"] = streaming
            };
            if (maxOutputTokens is { } maximum) payload["max_tokens"] = maximum;
            if (tools != null)
            {
                payload["tools"] = ModelToolProtocol.ToOpenAiDefinitions(tools);
                payload["tool_choice"] = "auto";
            }
            AddProviderPayload(payload, streaming, tools);
            request.Content = JsonContent.Create(payload);
            return request;
        }
        catch
        {
            request.Dispose();
            throw;
        }
    }

    private static ProviderFailureKind FailureKind(int status) => status switch
    {
        401 or 403 => ProviderFailureKind.Authentication,
        402 => ProviderFailureKind.Balance,
        429 => ProviderFailureKind.RateLimited,
        408 or >= 500 => ProviderFailureKind.Temporary,
        _ => ProviderFailureKind.InvalidRequest
    };
}
