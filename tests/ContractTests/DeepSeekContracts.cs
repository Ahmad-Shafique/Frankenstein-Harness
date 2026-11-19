using System.Net;
using System.Text.Json;
using Harness.Core;
using Harness.Providers;

internal static class DeepSeekContracts
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        using var transport = new ContractTransport();
        using var http = new HttpClient(transport);
        var connection = new DeepSeekConnection("deepseek-fixture", http, () => "synthetic-key");
        var catalog = new ModelCatalog();
        var list = await catalog.RefreshAsync(connection);
        var model = list.Models.Single();
        check(model.Route == new ModelRoute(connection.Id, "example-model") &&
            model.DisplayName == "Example" && model.ContextWindow == 2048,
            "DeepSeek HTTP discovery preserves exact route and metadata");
        var turn = await new ModelRouter(catalog, [connection]).Bind(model.Route)("hello", default);
        check(turn is { Text: "ready", RequestId: "example-turn", ResolvedModel: "example-resolved", FinishReason: "stop" } &&
            turn.Usage is { Input: 100, Output: 40, ProviderTotal: 140, CacheHitsIncludedInInput: 30,
                CacheMissesIncludedInInput: 70, ReasoningIncludedInOutput: 10 },
            "DeepSeek HTTP turn maps model identity and token breakdown");
        foreach (var (status, expected) in new[]
        {
            (HttpStatusCode.Unauthorized, ProviderFailureKind.Authentication),
            (HttpStatusCode.TooManyRequests, ProviderFailureKind.RateLimited),
            (HttpStatusCode.ServiceUnavailable, ProviderFailureKind.Temporary)
        })
        {
            transport.Status = status;
            try
            {
                await catalog.RefreshAsync(connection);
                throw new InvalidOperationException("Expected classified provider failure.");
            }
            catch (ProviderFailure error)
            {
                check(error.Kind == expected && !error.Message.Contains("sensitive body") &&
                    ReferenceEquals(catalog.Get(connection.Id), list), $"DeepSeek {status} redaction and catalog retention");
            }
        }
    }

    private sealed class ContractTransport : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.RequestUri?.Host != "api.deepseek.com" || request.RequestUri.Scheme != "https" ||
                request.Headers.Authorization?.Scheme != "Bearer" || request.Headers.Authorization.Parameter != "synthetic-key")
                throw new InvalidOperationException("Wrong HTTPS endpoint or authentication scheme.");
            if (Status != HttpStatusCode.OK)
                return new(Status) { Content = new StringContent("sensitive body") };
            if (request.Method == HttpMethod.Get && request.RequestUri.AbsolutePath == "/models")
                return new(Status) { Content = new StringContent("""{"data":[{"id":"example-model","name":"Example","context_window":2048}]}""") };
            if (request.Method != HttpMethod.Post || request.RequestUri.AbsolutePath != "/chat/completions" ||
                request.Content == null)
                throw new InvalidOperationException("Wrong chat endpoint.");
            using var input = JsonDocument.Parse(await request.Content.ReadAsStringAsync(cancellationToken));
            if (input.RootElement.GetProperty("model").GetString() != "example-model" ||
                input.RootElement.GetProperty("messages")[0].GetProperty("content").GetString() != "hello")
                throw new InvalidOperationException("Wrong selected model or input.");
            return new(Status)
            {
                Content = new StringContent("""
                    {"id":"example-turn","model":"example-resolved","choices":[{"message":{"content":"ready"},"finish_reason":"stop"}],
                      "usage":{"prompt_tokens":100,"completion_tokens":40,"total_tokens":140,"prompt_cache_hit_tokens":30,
                        "prompt_cache_miss_tokens":70,"completion_tokens_details":{"reasoning_tokens":10}}}
                    """)
            };
        }
    }
}
