using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Harness.Infrastructure;

internal static class F10BrowserHost
{
    public static async Task<int> RunAsync(string debuggerEndpoint, string eventLog)
    {
        var host = new Host(debuggerEndpoint, eventLog);
        await ExtensionWire.ServeAsync(Console.In, Console.Out, host.HandleAsync, CancellationToken.None);
        await host.DisposeAsync();
        return 0;
    }

    private sealed class Host(string debuggerEndpoint, string eventLog) : IAsyncDisposable
    {
        private static readonly JsonSerializerOptions WireJson = new()
            { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };
        private readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false })
            { Timeout = TimeSpan.FromSeconds(8) };
        private Browser? browser;
        private string? urlScope;
        private string? transferRoot;
        private string[] sendOrigins = [];

        public async Task<object?> HandleAsync(ExtensionWire.Request request, CancellationToken cancellationToken)
        {
            try
            {
                if (request.Method.StartsWith("assistance.", StringComparison.Ordinal) &&
                    request.Method is not ("assistance.start" or "assistance.reconnect"))
                {
                    ConfigureScope(request.Arguments);
                    if (browser == null)
                        _ = await ReconnectAsync(request.Arguments, cancellationToken);
                }
                var result = request.Method switch
                {
                    "initialize" => Initialize(request.Arguments),
                    "assistance.start" => await StartAsync(request.Arguments, cancellationToken),
                    "assistance.reconnect" => await ReconnectAsync(request.Arguments, cancellationToken),
                    "assistance.observe" => await ObserveAsync(cancellationToken),
                    "assistance.navigate" => await NavigateAsync(request.Arguments, cancellationToken),
                    "assistance.click" => await ActAsync(request.Arguments, "click", cancellationToken),
                    "assistance.send" => await SendAsync(request.Arguments, cancellationToken),
                    "assistance.upload" => await UploadAsync(request.Arguments, cancellationToken),
                    "assistance.download" => await DownloadAsync(request.Arguments, cancellationToken),
                    "assistance.capture" => await CaptureAsync(cancellationToken),
                    _ => throw new InvalidOperationException($"Unsupported assistance operation '{request.Method}'.")
                };
                await RecordAsync(request.Method, true, null);
                return result;
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or HttpRequestException or
                WebSocketException or JsonException or UnauthorizedAccessException or ArgumentException or
                TimeoutException or OperationCanceledException)
            {
                await RecordAsync(request.Method, false, error.GetType().Name + ": " + error.Message);
                return new { denied = true, message = error.Message };
            }
        }

        private object Initialize(JsonNode? arguments)
        {
            if (arguments?["protocol"]?.GetValue<string>() != ExtensionWire.Protocol ||
                arguments["apiVersion"]?.GetValue<string>() != Harness.Core.ExtensionContract.HostApiVersion)
                throw new InvalidOperationException("Incompatible HarnessExtension handshake.");
            return new { protocol = ExtensionWire.Protocol, apiVersion = Harness.Core.ExtensionContract.HostApiVersion };
        }

        private async Task<object> StartAsync(JsonNode? arguments, CancellationToken cancellationToken)
        {
            ConfigureScope(arguments);
            var requestedUrl = Required(arguments, "url");
            RequireAllowedUrl(requestedUrl);
            var target = await FindOrCreateTargetAsync(requestedUrl, null, cancellationToken);
            browser = await Browser.ConnectAsync(target, cancellationToken);
            await EnableDomainsAsync(cancellationToken);
            await NavigateToAsync(requestedUrl, cancellationToken);
            return await ObserveAsync(cancellationToken);
        }

        private async Task<object> ReconnectAsync(JsonNode? arguments, CancellationToken cancellationToken)
        {
            ConfigureScope(arguments);
            var targetId = Required(arguments, "targetId");
            var target = await FindOrCreateTargetAsync(null, targetId, cancellationToken);
            browser = await Browser.ConnectAsync(target, cancellationToken);
            await EnableDomainsAsync(cancellationToken);
            var observation = await ObserveAsync(cancellationToken);
            RequireAllowedUrl(browser.Url);
            return observation;
        }

        private async Task<object> ObserveAsync(CancellationToken cancellationToken)
        {
            var current = RequireBrowser();
            var page = await current.CallAsync("Runtime.evaluate", new
            {
                expression = "JSON.stringify({url:location.href,title:document.title,ready:document.readyState,actionCount:window.actionCount||0})",
                returnByValue = true
            }, cancellationToken);
            var value = page["result"]?["value"]?.GetValue<string>();
            var info = JsonSerializer.Deserialize<PageInfo>(value ?? "{}", WireJson) ?? new PageInfo("", "", "", 0);
            RequireAllowedUrl(info.Url);
            current.Url = info.Url;
            current.Title = info.Title;

            var tree = await current.CallAsync("Accessibility.getFullAXTree", new { }, cancellationToken);
            var nodes = tree["nodes"]?.AsArray() ?? [];
            var references = new List<AssistanceReference>();
            var backend = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var node in nodes)
            {
                if (node?["ignored"]?.GetValue<bool>() == true) continue;
                var role = node?["role"]?["value"]?.GetValue<string>();
                var name = node?["name"]?["value"]?.GetValue<string>();
                var nodeId = node?["nodeId"]?.GetValue<string>();
                var backendId = node?["backendDOMNodeId"]?.GetValue<long>();
                if (role is not ("button" or "link" or "textField" or "fileUpload" or "checkBox" or "radioButton" or "comboBox" or "menuItem") ||
                    string.IsNullOrWhiteSpace(nodeId) || backendId is null) continue;
                var reference = "ax-" + nodeId;
                if (!backend.TryAdd(reference, backendId.Value)) continue;
                references.Add(new(reference, role, name ?? ""));
            }
            current.References = backend;
            return new
            {
                targetId = current.Id,
                url = SafeUrl(info.Url),
                title = info.Title,
                readyState = info.Ready,
                actionCount = info.ActionCount,
                references = references.ToArray(),
                targetCount = references.Count
            };
        }

        private async Task<object> NavigateAsync(JsonNode? arguments, CancellationToken cancellationToken)
        {
            var requestedUrl = Required(arguments, "url");
            RequireAllowedUrl(requestedUrl);
            await NavigateToAsync(requestedUrl, cancellationToken);
            return await ObserveAsync(cancellationToken);
        }

        private async Task<object> ActAsync(JsonNode? arguments, string operation, CancellationToken cancellationToken)
        {
            var reference = Required(arguments, "reference");
            var backendId = BackendNode(reference);
            var resolved = await RequireBrowser().CallAsync("DOM.resolveNode", new { backendNodeId = backendId }, cancellationToken);
            var objectId = resolved["object"]?["objectId"]?.GetValue<string>() ??
                throw new InvalidDataException("The selected accessibility target no longer resolves; observe the page again.");
            await RequireBrowser().CallAsync("Runtime.callFunctionOn", new
            {
                objectId,
                functionDeclaration = "function(){ this.click(); return true; }",
                returnByValue = true,
                awaitPromise = true
            }, cancellationToken);
            await WaitForPageAsync(cancellationToken);
            return await ObserveAsync(cancellationToken);
        }

        private async Task<object> SendAsync(JsonNode? arguments, CancellationToken cancellationToken)
        {
            var reference = Required(arguments, "reference");
            var backendId = BackendNode(reference);
            var details = await ElementInfoAsync(backendId,
                "function(){const f=this.form;return JSON.stringify({href:this.href||null,action:f?f.action:null,method:f?f.method:null})}",
                cancellationToken);
            var destination = details["action"]?.GetValue<string>() ?? details["href"]?.GetValue<string>();
            if (destination == null) throw new InvalidOperationException("The selected target has no form or link destination.");
            var uri = RequireAllowedUrl(destination);
            _ = AssistanceScopePolicy.RequireSendDestination(destination, sendOrigins);
            await ActAsync(arguments, "send", cancellationToken);
            return new { sentTo = uri.GetLeftPart(UriPartial.Authority), destination = SafeUrl(destination) };
        }

        private async Task<object> UploadAsync(JsonNode? arguments, CancellationToken cancellationToken)
        {
            var file = Required(arguments, "path");
            RequireTransferPath(file);
            if (!File.Exists(file)) throw new FileNotFoundException("The scoped local upload file was not found.");
            var backendId = BackendNode(Required(arguments, "reference"));
            var node = await RequireBrowser().CallAsync("DOM.describeNode", new { backendNodeId = backendId }, cancellationToken);
            if (node["node"]?["nodeName"]?.GetValue<string>() != "INPUT" ||
                node["node"]?["attributes"]?.AsArray().Chunk(2).Any(pair =>
                    pair.ElementAtOrDefault(0)?.GetValue<string>() == "type" && pair.ElementAtOrDefault(1)?.GetValue<string>() == "file") != true)
                throw new InvalidOperationException("Upload requires a current accessibility reference to a file input.");
            await RequireBrowser().CallAsync("DOM.setFileInputFiles", new { files = new[] { Path.GetFullPath(file) }, backendNodeId = backendId }, cancellationToken);
            var details = await ElementInfoAsync(backendId,
                "function(){return JSON.stringify({action:this.form?this.form.action:null})}", cancellationToken);
            var action = details["action"]?.GetValue<string>() ??
                throw new InvalidOperationException("The scoped file input has no local upload form.");
            _ = RequireAllowedUrl(action);
            var resolved = await RequireBrowser().CallAsync("DOM.resolveNode", new { backendNodeId = backendId }, cancellationToken);
            var objectId = resolved["object"]?["objectId"]?.GetValue<string>() ??
                throw new InvalidDataException("The scoped file input became stale before upload.");
            await RequireBrowser().CallAsync("Runtime.callFunctionOn", new
            {
                objectId,
                functionDeclaration = "function(){this.form.requestSubmit();return true}",
                returnByValue = true,
                awaitPromise = true
            }, cancellationToken);
            await WaitForPageAsync(cancellationToken);
            return new { uploadedFile = Path.GetFileName(file), bytes = new FileInfo(file).Length, destination = SafeUrl(action) };
        }

        private async Task<object> DownloadAsync(JsonNode? arguments, CancellationToken cancellationToken)
        {
            var file = Required(arguments, "path");
            RequireTransferPath(file);
            var reference = Required(arguments, "reference");
            var backendId = BackendNode(reference);
            var details = await ElementInfoAsync(backendId, "function(){return JSON.stringify({href:this.href||null})}", cancellationToken);
            var address = details["href"]?.GetValue<string>() ?? throw new InvalidOperationException("Download requires a link target.");
            var uri = RequireAllowedUrl(address);
            using var response = await http.GetAsync(uri, cancellationToken);
            response.EnsureSuccessStatusCode();
            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
            await File.WriteAllBytesAsync(Path.GetFullPath(file), bytes, cancellationToken);
            return new { downloadedFile = Path.GetFileName(file), bytes = bytes.Length, sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)) };
        }

        private async Task<object> CaptureAsync(CancellationToken cancellationToken)
        {
            var current = RequireBrowser();
            var injected = await current.CallAsync("Runtime.evaluate", new
            {
                expression = "(()=>{const s=document.createElement('style');s.dataset.harnessRedaction='true';s.textContent='[data-sensitive],input[type=password],textarea[data-sensitive]{color:transparent!important;text-shadow:none!important;background:#333!important;caret-color:transparent!important;}';document.head.appendChild(s);return true})()",
                returnByValue = true
            }, cancellationToken);
            _ = injected;
            try
            {
                var captured = await current.CallAsync("Page.captureScreenshot", new { format = "png", fromSurface = true }, cancellationToken);
                var image = captured["data"]?.GetValue<string>() ?? throw new InvalidDataException("The browser returned no screenshot.");
                return new { format = "png", redacted = true, base64 = image, url = SafeUrl(current.Url), title = current.Title };
            }
            finally
            {
                try
                {
                    await current.CallAsync("Runtime.evaluate", new
                    {
                        expression = "document.querySelector('[data-harness-redaction]')?.remove()",
                        returnByValue = true
                    }, cancellationToken);
                }
                catch (Exception error) when (error is IOException or WebSocketException or InvalidOperationException) { }
            }
        }

        private async Task<JsonObject> ElementInfoAsync(long backendId, string function, CancellationToken cancellationToken)
        {
            var resolved = await RequireBrowser().CallAsync("DOM.resolveNode", new { backendNodeId = backendId }, cancellationToken);
            var objectId = resolved["object"]?["objectId"]?.GetValue<string>() ??
                throw new InvalidDataException("The selected accessibility target is stale; observe the page again.");
            var call = await RequireBrowser().CallAsync("Runtime.callFunctionOn", new
            {
                objectId,
                functionDeclaration = function,
                returnByValue = true
            }, cancellationToken);
            var value = call["result"]?["value"]?.GetValue<string>() ?? "{}";
            return JsonNode.Parse(value) as JsonObject ?? new JsonObject();
        }

        private long BackendNode(string reference)
        {
            if (RequireBrowser().References.TryGetValue(reference, out var node)) return node;
            throw new InvalidOperationException($"The browser host no longer recognizes '{reference}'; re-observe before acting.");
        }

        private void ConfigureScope(JsonNode? arguments)
        {
            urlScope = Required(arguments, "urlScope");
            var uri = RequireLoopback(urlScope.TrimEnd('*'));
            if (!urlScope.StartsWith(uri.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Browser scope must use the local UI target's origin.");
            transferRoot = arguments?["transferRoot"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(transferRoot)) transferRoot = Path.GetFullPath(transferRoot);
            sendOrigins = arguments?["allowedSendOrigins"]?.AsArray().Select(node => node?.GetValue<string>() ?? "")
                .Where(value => value.Length > 0).Select(value => RequireLoopback(value).GetLeftPart(UriPartial.Authority))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? [];
        }

        private Uri RequireAllowedUrl(string value)
            => AssistanceScopePolicy.RequireAllowedUrl(value, urlScope);

        private static Uri RequireLoopback(string value)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp ||
                !uri.IsLoopback)
                throw new InvalidOperationException("F10 accepts only local loopback HTTP targets and destinations.");
            return uri;
        }

        private void RequireTransferPath(string path) =>
            _ = AssistanceScopePolicy.RequireTransferPath(transferRoot, path);

        private async Task<DevToolsTarget> FindOrCreateTargetAsync(string? url, string? targetId, CancellationToken cancellationToken)
        {
            var targets = await http.GetFromJsonAsync<DevToolsTarget[]>(new Uri(new Uri(debuggerEndpoint), "/json/list"), cancellationToken) ?? [];
            var page = targetId == null
                ? targets.FirstOrDefault(item => item.Type == "page" && (item.Url == "about:blank" ||
                    url != null && Uri.TryCreate(item.Url, UriKind.Absolute, out var existing) &&
                    Uri.TryCreate(url, UriKind.Absolute, out var requested) && existing.GetLeftPart(UriPartial.Authority) == requested.GetLeftPart(UriPartial.Authority)))
                  ?? targets.FirstOrDefault(item => item.Type == "page")
                : targets.SingleOrDefault(item => item.Id == targetId && item.Type == "page");
            if (page != null) return page;
            if (targetId != null) throw new IOException($"The paused browser target {targetId} is no longer available.");
            var create = new Uri(new Uri(debuggerEndpoint), "/json/new?about%3Ablank");
            using var response = await http.PutAsync(create, null, cancellationToken);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<DevToolsTarget>(cancellationToken: cancellationToken) ??
                throw new InvalidDataException("The browser did not create a page target.");
        }

        private async Task EnableDomainsAsync(CancellationToken cancellationToken)
        {
            await RequireBrowser().CallAsync("Page.enable", new { }, cancellationToken);
            await RequireBrowser().CallAsync("DOM.enable", new { }, cancellationToken);
            await RequireBrowser().CallAsync("Runtime.enable", new { }, cancellationToken);
        }

        private async Task NavigateToAsync(string url, CancellationToken cancellationToken)
        {
            _ = await RequireBrowser().CallAsync("Page.navigate", new { url }, cancellationToken);
            await WaitForPageAsync(cancellationToken);
        }

        private async Task WaitForPageAsync(CancellationToken cancellationToken)
        {
            for (var attempt = 0; attempt < 30; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var page = await RequireBrowser().CallAsync("Runtime.evaluate", new
                    {
                        expression = "document.readyState",
                        returnByValue = true
                    }, cancellationToken);
                    if (page["result"]?["value"]?.GetValue<string>() == "complete") return;
                }
                catch (Exception error) when (error is IOException or WebSocketException or InvalidOperationException) { }
                await Task.Delay(100, cancellationToken);
            }
        }

        private Browser RequireBrowser() => browser ?? throw new InvalidOperationException("No browser target is connected.");

        private async Task RecordAsync(string method, bool succeeded, string? error)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(eventLog))!);
            var row = JsonSerializer.Serialize(new { at = DateTimeOffset.UtcNow, method, succeeded, error }, WireJson);
            await File.AppendAllTextAsync(eventLog, row + Environment.NewLine);
        }

        private static string Required(JsonNode? node, string name) => node?[name]?.GetValue<string>() is { Length: > 0 } value
            ? value : throw new InvalidOperationException($"Missing required assistance argument '{name}'.");

        private static string SafeUrl(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return "unavailable";
            var builder = new UriBuilder(uri) { Query = "", Fragment = "" };
            return builder.Uri.AbsoluteUri;
        }

        public async ValueTask DisposeAsync()
        {
            if (browser != null) await browser.DisposeAsync();
            http.Dispose();
        }

        private sealed record PageInfo(string Url, string Title, string Ready, int ActionCount);
        private sealed record AssistanceReference(string Reference, string Role, string Name);

        private sealed record DevToolsTarget(string Id, string Type, string Title, string Url, string WebSocketDebuggerUrl);

        private sealed class Browser(string id) : IAsyncDisposable
        {
            private readonly ClientWebSocket socket = new();
            private readonly SemaphoreSlim gate = new(1, 1);
            private int nextId;
            public string Id { get; } = id;
            public string Url { get; set; } = "";
            public string Title { get; set; } = "";
            public Dictionary<string, long> References { get; set; } = new(StringComparer.Ordinal);

            public static async Task<Browser> ConnectAsync(DevToolsTarget target, CancellationToken cancellationToken)
            {
                var browser = new Browser(target.Id);
                await browser.socket.ConnectAsync(new Uri(target.WebSocketDebuggerUrl), cancellationToken);
                return browser;
            }

            public async Task<JsonNode> CallAsync(string method, object arguments, CancellationToken cancellationToken)
            {
                await gate.WaitAsync(cancellationToken);
                try
                {
                    var id = Interlocked.Increment(ref nextId);
                    var message = JsonSerializer.SerializeToUtf8Bytes(new { id, method, @params = arguments }, WireJson);
                    await socket.SendAsync(message, WebSocketMessageType.Text, true, cancellationToken);
                    var buffer = new byte[65536];
                    while (true)
                    {
                        using var reply = new MemoryStream();
                        WebSocketReceiveResult received;
                        do
                        {
                            received = await socket.ReceiveAsync(buffer, cancellationToken);
                            if (received.MessageType == WebSocketMessageType.Close)
                                throw new IOException("The browser debugging connection closed.");
                            reply.Write(buffer, 0, received.Count);
                        } while (!received.EndOfMessage);
                        var node = JsonNode.Parse(reply.ToArray());
                        if (node?["id"]?.GetValue<int>() != id) continue;
                        if (node["error"] is { } error)
                            throw new InvalidOperationException(error["message"]?.GetValue<string>() ?? "The browser rejected the command.");
                        return node["result"]?.DeepClone() as JsonObject ?? new JsonObject();
                    }
                }
                finally { gate.Release(); }
            }

            public async ValueTask DisposeAsync()
            {
                if (socket.State == WebSocketState.Open)
                {
                    try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "assistance session ended", CancellationToken.None); }
                    catch (WebSocketException) { }
                }
                socket.Dispose();
                gate.Dispose();
            }
        }
    }
}
