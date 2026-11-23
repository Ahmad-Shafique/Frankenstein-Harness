using System.Net;
using System.Text;
using System.Text.Json;
using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

internal static class ZaiContracts
{
    public static async Task RunAsync(string directory, Action<bool, string> check)
    {
        using var transport = new ZaiTransport();
        using var http = new HttpClient(transport);
        var connection = new ZaiConnection("glm", http, () => "synthetic-zai-key");
        var catalog = new ModelCatalog();
        await catalog.LoadAsync(connection, [ZaiConnection.FlashModel], default);
        var dispatch = new ModelRouter(catalog, [connection]).Bind(
            new(connection.Id, ZaiConnection.FlashModel), maxOutputTokens: 77);
        var turn = await dispatch("Say ready", default);
        var request = transport.Requests.Single();
        using var payload = JsonDocument.Parse(request.Body);
        var body = payload.RootElement;
        check(request.Uri == "https://api.z.ai/api/paas/v4/chat/completions" &&
            request.Authorization == "Bearer synthetic-zai-key" &&
            !request.Body.Contains("synthetic-zai-key", StringComparison.Ordinal) &&
            body.GetProperty("model").GetString() == "glm-5.3-flash" &&
            body.GetProperty("max_tokens").GetInt32() == 77 &&
            turn is { Text: "ready", RequestId: "zai-turn", ResolvedModel: "glm-5.3-flash", FinishReason: "stop" } &&
            turn.Usage is { Input: 9, Output: 2, ProviderTotal: 11, CacheHitsIncludedInInput: 3,
                CacheMissesIncludedInInput: 6, Source: "Z.ai reported" },
            "Z.ai bounded completion uses the official route, exact model, bearer credential, and provider usage");

        transport.Stream = true;
        var observed = new List<ModelUsageEvent>();
        var streamed = await connection.TurnStreamingAsync("glm-5.3-flash", "Say ready", 64, item =>
        {
            observed.Add(item);
            return ValueTask.CompletedTask;
        }, default);
        using var streamPayload = JsonDocument.Parse(transport.Requests.Last().Body);
        var streamBody = streamPayload.RootElement;
        check(streamBody.GetProperty("stream").GetBoolean() &&
            !streamBody.TryGetProperty("stream_options", out _) &&
            streamBody.GetProperty("max_tokens").GetInt32() == 64 &&
            streamed is { Text: "ready", RequestId: "zai-stream", ResolvedModel: "glm-5.3-flash", FinishReason: "stop" } &&
            streamed.Usage is { Input: 9, Output: 2, ProviderTotal: 11, CacheHitsIncludedInInput: 3 } &&
            observed is [{ EventId: "zai-stream:1", IsFinal: true, Usage: { Input: 9, Output: 2 } }],
            "Z.ai streaming reads final-chunk usage without unsupported DeepSeek stream options");

        transport.Status = HttpStatusCode.Unauthorized;
        try
        {
            await connection.TurnAsync("glm-5.3-flash", "Say ready", default);
            throw new InvalidOperationException("Expected Z.ai authentication failure.");
        }
        catch (ProviderFailure error)
        {
            check(error.Kind == ProviderFailureKind.Authentication &&
                !error.Message.Contains("synthetic-zai-key", StringComparison.Ordinal) &&
                !error.Message.Contains("sensitive provider response", StringComparison.Ordinal),
                "Z.ai authentication failure classification does not expose the key or provider response body");
        }

        var journal = new FixtureJournal(directory);
        var commands = new ProviderCommands(journal, _ => throw new InvalidOperationException("Manual GLM setup must not discover models."));
        var configured = await commands.ExecuteAsync(new(Guid.NewGuid(), "/provider add-zai glm Harness-ZAI-Standard-GLM"), default);
        var provider = new FixtureJournal(directory).Provider("glm");
        var models = new FixtureJournal(directory).Execute(new(Guid.NewGuid(), "/models"));
        var providers = new FixtureJournal(directory).Execute(new(Guid.NewGuid(), "/providers"));
        check(configured.Message.StartsWith("Provider connection saved", StringComparison.Ordinal) &&
            provider is { Kind: ProviderKind.Zai, CredentialTarget: "Harness-ZAI-Standard-GLM", ManualModelIds: ["glm-5.3-flash"] } &&
            models.Message == "glm/glm-5.3-flash" && providers.Message.Contains("Z.ai · manual · 1 models", StringComparison.Ordinal) &&
            catalog.Get(connection.Id)?.Models.Single() is { ContextWindow: 1_000_000, MaxOutputTokens: 131_072 },
            "Z.ai setup persists a manual GLM-5.3-Flash route with official context and output limits");
        var persistedState = File.ReadAllText(Path.Combine(directory, "fixture.json"));
        check(!persistedState.Contains("synthetic-zai-key", StringComparison.Ordinal) &&
            persistedState.Contains("Harness-ZAI-Standard-GLM", StringComparison.Ordinal),
            "provider state stores the Credential Manager target but never the API key");
    }

    private sealed class ZaiTransport : HttpMessageHandler
    {
        public sealed record CapturedRequest(string Uri, string? Authorization, string Body);

        public List<CapturedRequest> Requests { get; } = [];
        public bool Stream { get; set; }
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var raw = await request.Content!.ReadAsStringAsync(cancellationToken);
            Requests.Add(new(request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(), raw));
            var content = Stream
                ? "data: {\"id\":\"zai-stream\",\"model\":\"glm-5.3-flash\",\"choices\":[{\"delta\":{\"content\":\"ready\"},\"finish_reason\":null}]}\n\n" +
                  "data: {\"id\":\"zai-stream\",\"model\":\"glm-5.3-flash\",\"choices\":[{\"delta\":{\"content\":\"\"},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":9,\"completion_tokens\":2,\"total_tokens\":11,\"prompt_tokens_details\":{\"cached_tokens\":3}}}\n\n" +
                  "data: [DONE]\n\n"
                : "{\"id\":\"zai-turn\",\"model\":\"glm-5.3-flash\",\"choices\":[{\"message\":{\"content\":\"ready\"},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":9,\"completion_tokens\":2,\"total_tokens\":11,\"prompt_tokens_details\":{\"cached_tokens\":3}}}";
            var response = new HttpResponseMessage(Status)
            {
                Content = new StringContent(Status == HttpStatusCode.OK ? content : "sensitive provider response synthetic-zai-key", Encoding.UTF8,
                    Stream ? "text/event-stream" : "application/json")
            };
            return response;
        }
    }
}
