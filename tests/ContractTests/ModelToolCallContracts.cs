using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

internal static class ModelToolCallContracts
{
    public static async Task RunAsync(string directory, Action<bool, string> check)
    {
        Directory.CreateDirectory(directory);
        using var schema = JsonDocument.Parse("""{"type":"object","properties":{"value":{"type":"string"}},"required":["value"],"additionalProperties":false}""");
        var definition = new ModelToolDefinition("lookup_value", "Look up one value", schema.RootElement.Clone());
        using var transport = new ToolCallTransport();
        using var http = new HttpClient(transport);

        var deepSeek = new DeepSeekConnection("tool-deepseek", http, () => "synthetic-key");
        var deepSeekCatalog = new ModelCatalog();
        var deepSeekRoute = (await deepSeekCatalog.RefreshAsync(deepSeek)).Models.Single().Route;
        var deepSeekRouter = new ModelRouter(deepSeekCatalog, [deepSeek]);
        var nonStream = deepSeekRouter.BindTracked(deepSeekRoute, tools: [definition]);
        var returned = await nonStream("find value", default, null);
        check(returned.Text == "" && returned.ToolCalls is [{ Id: "call-a", Name: "lookup_value", ArgumentsJson: "{\"value\":\"alpha\"}" }] &&
            transport.SawToolSchema && transport.SawAutomaticToolChoice,
            "DeepSeek non-streaming sends a function schema and returns typed tool intent");

        transport.Mode = ToolResponseMode.NoToolCalls;
        var plainResponse = await nonStream("answer without a tool", default, null);
        check(plainResponse.Text == "plain answer" && plainResponse.ToolCalls == null,
            "tool-capable request can return ordinary assistant text without a call");

        transport.Mode = ToolResponseMode.StreamFragments;
        var usageEvents = new List<ModelUsageEvent>();
        var stream = deepSeekRouter.BindTracked(deepSeekRoute, tools: [definition]);
        var streamed = await stream("find two values", default, item =>
        {
            usageEvents.Add(item);
            return ValueTask.CompletedTask;
        });
        check(streamed.ToolCalls is [
                { Id: "call-a", Name: "lookup_value", ArgumentsJson: "{\"value\":\"alpha\"}" },
                { Id: "call-b", Name: "lookup_value", ArgumentsJson: "{\"value\":\"beta\"}" }] &&
            usageEvents is [{ IsFinal: true, Usage: { Input: 4, Output: 2 } }],
            "DeepSeek streaming joins argument fragments by call index and retains usage");

        transport.Mode = ToolResponseMode.NonObjectArguments;
        try
        {
            await nonStream("bad arguments", default, null);
            throw new InvalidOperationException("Expected a non-object tool argument payload to fail.");
        }
        catch (ProviderFailure failure)
        {
            check(failure.Kind == ProviderFailureKind.InvalidResponse,
                "provider rejects valid JSON that is not an argument object");
        }

        transport.Mode = ToolResponseMode.InvalidJsonArguments;
        try
        {
            await nonStream("malformed arguments", default, null);
            throw new InvalidOperationException("Expected malformed JSON arguments to fail.");
        }
        catch (ProviderFailure failure)
        {
            check(failure.Kind == ProviderFailureKind.InvalidResponse,
                "provider rejects malformed function argument JSON");
        }

        foreach (var (mode, description) in new[]
        {
            (ToolResponseMode.EmptyCallId, "empty call ID"),
            (ToolResponseMode.DuplicateCallIds, "duplicate call IDs"),
            (ToolResponseMode.InvalidFunctionName, "invalid function name"),
            (ToolResponseMode.OversizedArguments, "oversized argument payload")
        })
        {
            transport.Mode = mode;
            try
            {
                await nonStream($"reject {description}", default, null);
                throw new InvalidOperationException($"Expected {description} to fail.");
            }
            catch (ProviderFailure failure)
            {
                check(failure.Kind == ProviderFailureKind.InvalidResponse,
                    $"provider rejects {description}");
            }
        }

        transport.Mode = ToolResponseMode.StreamFragments;
        var zai = new ZaiConnection("tool-zai", http, () => "synthetic-key");
        var zaiCatalog = new ModelCatalog();
        var zaiRoute = (await zaiCatalog.LoadAsync(zai, [ZaiConnection.FlashModel], default)).Models.Single().Route;
        var zaiStream = new ModelRouter(zaiCatalog, [zai]).BindTracked(zaiRoute, tools: [definition]);
        var zaiTurn = await zaiStream("find two values", default, _ => ValueTask.CompletedTask);
        check(zaiTurn.ToolCalls?.Length == 2 && transport.SawZaiToolStreaming &&
            transport.SawZaiToolSchema && transport.SawZaiAutomaticToolChoice,
            "Z.ai streaming sends tool_stream and assembles indexed function arguments");

        transport.Mode = ToolResponseMode.NonStream;
        var zaiNonStream = new ModelRouter(zaiCatalog, [zai]).BindTracked(zaiRoute, tools: [definition]);
        var zaiPlain = await zaiNonStream("find one value", default, null);
        check(zaiPlain.ToolCalls is [{ Id: "call-a", Name: "lookup_value", ArgumentsJson: "{\"value\":\"alpha\"}" }],
            "Z.ai non-streaming returns normalized function arguments");

        transport.Mode = ToolResponseMode.NonStream;
        var journalPath = Path.Combine(directory, $"durable-attempt-{Guid.NewGuid():N}");
        var journal = new FixtureJournal(journalPath, coding: true);
        journal.StartCoding();
        journal.SetCatalog([zaiRoute]);
        var tracked = new TrackedModelTurns(new ModelRouter(zaiCatalog, [zai]), journal);
        var captured = await tracked.TurnAsync(zaiRoute, "persist intent", "worker", tools: [definition]);
        var reopened = new FixtureJournal(journalPath, coding: true);
        var state = JsonSerializer.Deserialize<FixtureJournal.State>(File.ReadAllBytes(Path.Combine(journalPath, "fixture.json")))!;
        check(captured.Turn.ToolCalls is { Length: 2 } capturedCalls &&
            state.Attempts?.Single().ToolCalls?.SequenceEqual(capturedCalls) == true &&
            reopened.Execute(new(Guid.NewGuid(), "/usage")).Usage?.Attempts == 1,
            "tracked model attempt persists normalized tool intent across journal reopen");

        var plain = new FixtureConnection("plain-tool-test");
        var plainCatalog = new ModelCatalog();
        var plainRoute = (await plainCatalog.RefreshAsync(plain)).Models[0].Route;
        try
        {
            _ = new ModelRouter(plainCatalog, [plain]).BindTracked(plainRoute, tools: [definition]);
            throw new InvalidOperationException("Expected an unsupported tool route to be rejected.");
        }
        catch (ModelCapabilityException failure)
        {
            check(failure.Capability == ModelCapabilities.ToolCalls,
                "tool definitions cannot be routed through a text-only connection");
        }

        transport.ListedCapabilities = [ModelCapabilities.StructuredOutput];
        var knownLimitedCatalog = new ModelCatalog();
        var knownLimited = new DeepSeekConnection("known-limited-tool", http, () => "synthetic-key");
        var knownLimitedRoute = (await knownLimitedCatalog.RefreshAsync(knownLimited)).Models.Single().Route;
        try
        {
            _ = new ModelRouter(knownLimitedCatalog, [knownLimited]).BindTracked(knownLimitedRoute, tools: [definition]);
            throw new InvalidOperationException("Expected an advertised missing tool capability to be rejected.");
        }
        catch (ModelCapabilityException failure)
        {
            check(failure.Capability == ModelCapabilities.ToolCalls,
                "explicitly missing catalog tool capability blocks a route before dispatch");
        }
        transport.ListedCapabilities = null;

        using var oversizedSchema = JsonDocument.Parse("{\"type\":\"object\",\"description\":\"" + new string('x', 900) + "\"}");
        var oversizedDefinition = new ModelToolDefinition("large_schema", "Large schema", oversizedSchema.RootElement.Clone());
        transport.Mode = ToolResponseMode.NonStream;
        var smallWindow = new ModelCatalog();
        transport.ContextWindow = 512;
        var smallConnection = new DeepSeekConnection("small-window-tool", http, () => "synthetic-key");
        var smallRoute = (await smallWindow.RefreshAsync(smallConnection)).Models.Single().Route;
        var dispatchesBefore = transport.CompletionRequests;
        try
        {
            await new TrackedModelTurns(new ModelRouter(smallWindow, [smallConnection]), null)
                .TurnAsync(smallRoute, "short", "worker", tools: [oversizedDefinition]);
            throw new InvalidOperationException("Expected schema-aware context rejection.");
        }
        catch (ModelContextWindowException failure)
        {
            check(failure.EstimatedRequirement > failure.ContextWindow && transport.CompletionRequests == dispatchesBefore,
                "serialized tool definitions count toward context estimate before provider dispatch");
        }
    }

    private enum ToolResponseMode
    {
        NonStream, NoToolCalls, StreamFragments, NonObjectArguments, InvalidJsonArguments,
        EmptyCallId, DuplicateCallIds, InvalidFunctionName, OversizedArguments
    }

    private sealed class ToolCallTransport : HttpMessageHandler
    {
        public ToolResponseMode Mode { get; set; } = ToolResponseMode.NonStream;
        public int ContextWindow { get; set; } = 2048;
        public int CompletionRequests { get; private set; }
        public bool SawToolSchema { get; private set; }
        public bool SawAutomaticToolChoice { get; private set; }
        public bool SawZaiToolStreaming { get; private set; }
        public bool SawZaiToolSchema { get; private set; }
        public bool SawZaiAutomaticToolChoice { get; private set; }
        public string[]? ListedCapabilities { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Headers.Authorization is not { Scheme: "Bearer", Parameter: "synthetic-key" })
                throw new InvalidOperationException("Unexpected provider credential handling.");
            if (request.RequestUri?.AbsolutePath == "/models")
                return Json(new { data = new[] { new { id = "tool-model", name = "Tool model", context_window = ContextWindow,
                    capabilities = ListedCapabilities } } });
            var endpoint = request.RequestUri?.AbsoluteUri;
            if (endpoint is not ("https://api.deepseek.com/chat/completions" or "https://api.z.ai/api/paas/v4/chat/completions"))
                throw new InvalidOperationException("Unexpected provider endpoint.");

            CompletionRequests++;
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var root = body.RootElement;
            SawToolSchema |= root.TryGetProperty("tools", out var tools) && tools.GetArrayLength() == 1 &&
                tools[0].GetProperty("function").GetProperty("parameters").GetProperty("type").GetString() == "object";
            SawAutomaticToolChoice |= root.TryGetProperty("tool_choice", out var choice) && choice.GetString() == "auto";
            SawZaiToolSchema |= request.RequestUri?.Host == "api.z.ai" && root.TryGetProperty("tools", out tools) &&
                tools.GetArrayLength() == 1 && tools[0].GetProperty("function").GetProperty("name").GetString() == "lookup_value";
            SawZaiAutomaticToolChoice |= request.RequestUri?.Host == "api.z.ai" &&
                root.TryGetProperty("tool_choice", out choice) && choice.GetString() == "auto";
            SawZaiToolStreaming |= request.RequestUri?.Host == "api.z.ai" && root.TryGetProperty("tool_stream", out var toolStream) && toolStream.GetBoolean();
            if (!root.GetProperty("stream").GetBoolean())
            {
                if (Mode == ToolResponseMode.NoToolCalls)
                    return Json(new
                    {
                        id = "text-response", model = root.GetProperty("model").GetString(),
                        choices = new[] { new { message = new { content = "plain answer", tool_calls = Array.Empty<object>() }, finish_reason = "stop" } },
                        usage = new { prompt_tokens = 4, completion_tokens = 2, total_tokens = 6 }
                    });
                var arguments = Mode switch
                {
                    ToolResponseMode.NonObjectArguments => "[]",
                    ToolResponseMode.InvalidJsonArguments => "{malformed",
                    ToolResponseMode.OversizedArguments => "{\"value\":\"" + new string('x', ModelToolProtocol.MaximumArgumentBytes) + "\"}",
                    _ => "{\"value\":\"alpha\"}"
                };
                var id = Mode == ToolResponseMode.EmptyCallId ? "" : "call-a";
                var name = Mode == ToolResponseMode.InvalidFunctionName ? "lookup value" : "lookup_value";
                object[] calls = Mode == ToolResponseMode.DuplicateCallIds
                    ? [ToolCall("duplicate", name, arguments), ToolCall("duplicate", name, arguments)]
                    : [ToolCall(id, name, arguments)];
                return Json(new
                {
                    id = "tool-response", model = root.GetProperty("model").GetString(),
                    choices = new[] { new { message = new { content = (string?)null,
                        tool_calls = calls }, finish_reason = "tool_calls" } },
                    usage = new { prompt_tokens = 4, completion_tokens = 2, total_tokens = 6 }
                });
            }

            var first = JsonSerializer.Serialize(new { id = "streamed-tools", model = "tool-model", choices = new[] { new { delta = new
                { tool_calls = new object[] {
                    new { index = 0, id = "call-a", type = "function", function = new { name = "lookup_value", arguments = "{\"value\":" } },
                    new { index = 1, id = "call-b", type = "function", function = new { name = "lookup_value", arguments = "{\"value\":" } }
                } }, finish_reason = (string?)null } } });
            var second = JsonSerializer.Serialize(new { id = "streamed-tools", model = "tool-model", choices = new[] { new { delta = new
                { tool_calls = new object[] {
                    new { index = 0, function = new { arguments = "\"alpha\"}" } },
                    new { index = 1, function = new { arguments = "\"beta\"}" } }
                } }, finish_reason = (string?)null } } });
            var finished = JsonSerializer.Serialize(new { id = "streamed-tools", model = "tool-model", choices = new[] { new { delta = new { }, finish_reason = "tool_calls" } } });
            var usage = JsonSerializer.Serialize(new { id = "streamed-tools", model = "tool-model", choices = Array.Empty<object>(),
                usage = new { prompt_tokens = 4, completion_tokens = 2, total_tokens = 6 } });
            var events = $"data: {first}\n\ndata: {second}\n\ndata: {finished}\n\ndata: {usage}\n\ndata: [DONE]\n\n";
            return new(HttpStatusCode.OK) { Content = new StringContent(events, Encoding.UTF8, "text/event-stream") };
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json")
        };

        private static object ToolCall(string id, string name, string arguments) => new
        {
            id,
            type = "function",
            function = new { name, arguments }
        };
    }
}
