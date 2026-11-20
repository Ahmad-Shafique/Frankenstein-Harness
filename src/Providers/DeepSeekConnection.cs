using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Harness.Core;

namespace Harness.Providers;

public sealed class DeepSeekConnection(string id, HttpClient http, Func<string> readCredential) : IBoundedModelConnection
{
    public string Id => id;

    public async Task<ModelPage> ListAsync(string? cursor, CancellationToken cancellationToken)
    {
        if (cursor != null) throw new ArgumentException("DeepSeek discovery returns one list.", nameof(cursor));
        using var request = Request(HttpMethod.Get, "models");
        using var json = await SendAsync(request, cancellationToken);
        try
        {
            var models = json.RootElement.GetProperty("data").EnumerateArray().Select(model =>
            {
                var modelId = RequiredString(model, "id");
                return new ModelEntry(new(Id, modelId), OptionalString(model, "name") ?? modelId,
                    OptionalCount(model, "context_window"), OptionalCount(model, "max_output_tokens"));
            }).ToArray();
            return new ModelPage(models, null);
        }
        catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException)
        {
            throw new ProviderFailure(ProviderFailureKind.InvalidResponse);
        }
    }

    public Task<ModelTurn> TurnAsync(string modelId, string input, CancellationToken cancellationToken) =>
        CompleteAsync(modelId, input, null, cancellationToken);

    public Task<ModelTurn> TurnBoundedAsync(string modelId, string input, int maxOutputTokens, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxOutputTokens);
        return CompleteAsync(modelId, input, maxOutputTokens, cancellationToken);
    }

    private async Task<ModelTurn> CompleteAsync(string modelId, string input, int? maxOutputTokens, CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Post, "chat/completions");
        var payload = new Dictionary<string, object>
        {
            ["model"] = modelId,
            ["messages"] = new[] { new { role = "user", content = input } },
            ["stream"] = false
        };
        if (maxOutputTokens is { } maximum) payload["max_tokens"] = maximum;
        request.Content = JsonContent.Create(payload);
        using var json = await SendAsync(request, cancellationToken);
        try
        {
            var body = json.RootElement;
            var choices = body.GetProperty("choices").EnumerateArray();
            if (!choices.MoveNext()) throw new ProviderFailure(ProviderFailureKind.InvalidResponse);
            var choice = choices.Current;
            var content = choice.GetProperty("message").GetProperty("content").GetString()
                ?? throw new ProviderFailure(ProviderFailureKind.InvalidResponse);
            TokenUsage? usage = null;
            if (body.TryGetProperty("usage", out var counts) && counts.ValueKind == JsonValueKind.Object)
            {
                var reasoning = counts.TryGetProperty("completion_tokens_details", out var details)
                    ? OptionalCount(details, "reasoning_tokens") : null;
                usage = new TokenUsage(OptionalCount(counts, "prompt_tokens"), OptionalCount(counts, "completion_tokens"),
                    "DeepSeek reported", OptionalCount(counts, "total_tokens"),
                    OptionalCount(counts, "prompt_cache_hit_tokens"), OptionalCount(counts, "prompt_cache_miss_tokens"),
                    reasoning);
            }

            return new ModelTurn(content, RequiredString(body, "id"), usage,
                RequiredString(body, "model"), OptionalString(choice, "finish_reason"));
        }
        catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException)
        {
            throw new ProviderFailure(ProviderFailureKind.InvalidResponse);
        }
    }

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        var credential = readCredential();
        if (string.IsNullOrWhiteSpace(credential) || credential.Any(char.IsWhiteSpace))
            throw new ProviderFailure(ProviderFailureKind.Authentication);
        var request = new HttpRequestMessage(method, new Uri($"https://api.deepseek.com/{path}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        return request;
    }

    private async Task<JsonDocument> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                var kind = status switch
                {
                    401 or 403 => ProviderFailureKind.Authentication,
                    402 => ProviderFailureKind.Balance,
                    429 => ProviderFailureKind.RateLimited,
                    408 or >= 500 => ProviderFailureKind.Temporary,
                    _ => ProviderFailureKind.InvalidRequest
                };
                throw new ProviderFailure(kind, status);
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

    private static string RequiredString(JsonElement parent, string name) =>
        OptionalString(parent, name) ?? throw new ProviderFailure(ProviderFailureKind.InvalidResponse);

    private static string? OptionalString(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString() : null;

    private static long? OptionalCount(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var count) && count >= 0 ? count : null;
}
