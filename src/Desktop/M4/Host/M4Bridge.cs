using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Harness.Core;
using Harness.Core.M4.LocalGateway;
using Harness.Infrastructure;

namespace Harness.Desktop.M4Host;

/// <summary>WebView2 bridge for the existing C1 workspace and the A0 spike messages.</summary>
internal sealed class M4Bridge : IDisposable
{
    public const string VirtualHostName = "m4host.local";
    public const string OriginPrefix = "https://" + VirtualHostName + "/";

    private static readonly JsonSerializerOptions WebViewJson = CreateWebViewJson();
    private readonly string _pipeName;
    private readonly Action<string> _reportStatus;
    private readonly ConcurrentDictionary<string, M4BindingRecord> _bindings = new(StringComparer.Ordinal);
    private CoreWebView2? _webview;
    private CancellationTokenSource _sessionLifetime = new();
    private bool _attached;

    private sealed record M4BindingRecord(Guid CommandId, string Kind, string ThreadKey, string Payload,
        DateTimeOffset RecordedAt, string EchoMode, string? CoordinatorMessage, Guid? CoordinatorRunId);

    public M4Bridge(string pipeName, Action<string> reportStatus)
    {
        _pipeName = pipeName;
        _reportStatus = reportStatus;
    }

    public Guid SessionId { get; private set; } = Guid.NewGuid();
    public int RestartCount { get; private set; }
    public int BindingCount => _bindings.Count;
    public string LastEchoMode { get; private set; } = "not exercised";

    public void Attach(CoreWebView2 webview)
    {
        Detach();
        _sessionLifetime.Dispose();
        _sessionLifetime = new CancellationTokenSource();
        _webview = webview;
        webview.WebMessageReceived += OnWebMessageReceived;
        _attached = true;
    }

    public void Detach()
    {
        _sessionLifetime.Cancel();
        if (_webview is not null && _attached)
            _webview.WebMessageReceived -= OnWebMessageReceived;
        _webview = null;
        _attached = false;
    }

    public void Restart()
    {
        if (_webview is null) return;
        var webview = _webview;
        Detach();
        _bindings.Clear();
        SessionId = Guid.NewGuid();
        RestartCount++;
        LastEchoMode = "not exercised";
        Attach(webview);
        ReportStatus();
        webview.Reload();
    }

    public void Dispose()
    {
        Detach();
        _sessionLifetime.Dispose();
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (!IsLocalOrigin(args.Source)) return;
        var session = SessionId;
        var token = _sessionLifetime.Token;
        _ = HandleAsync(args.WebMessageAsJson, session, token);
    }

    private async Task HandleAsync(string json, Guid session, CancellationToken cancellationToken)
    {
        var sentAt = DateTimeOffset.UtcNow;
        JsonElement payload;
        string type;
        try
        {
            using var document = JsonDocument.Parse(json);
            payload = document.RootElement.Clone();
            if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("type", out var typeElement) ||
                typeElement.ValueKind != JsonValueKind.String)
            {
                Ack(new { type = "error-ack", detail = "Message must be an object with a string type." }, session);
                return;
            }
            type = typeElement.GetString() ?? "";
        }
        catch (JsonException error)
        {
            Ack(new { type = "error-ack", detail = "Unreadable message: " + error.Message }, session);
            return;
        }

        try
        {
            switch (type)
            {
                case "hello":
                    {
                        var probe = await EchoAsync(Guid.NewGuid(), cancellationToken);
                        if (!IsCurrent(session, cancellationToken)) return;
                        LastEchoMode = probe.EchoMode;
                        Ack(new
                        {
                            type = "hello-ack",
                            bridgeSession = SessionId,
                            restarts = RestartCount,
                            bindings = BindingCount,
                            echoMode = probe.EchoMode,
                            coordinatorMessage = probe.Message,
                            sentAt = ReadSentAt(payload, sentAt),
                        }, session);
                        ReportStatus();
                        break;
                    }
                case "send":
                    await HandleSendAsync(payload, sentAt, session, cancellationToken);
                    break;
                case "settle":
                    await HandleSettleAsync(payload, sentAt, session, cancellationToken);
                    break;
                case "theme":
                    if (IsCurrent(session, cancellationToken))
                        Ack(new
                        {
                            type = "theme-ack",
                            theme = TryGetString(payload, "theme") ?? "light",
                            bridgeSession = SessionId,
                            sentAt = ReadSentAt(payload, sentAt),
                        }, session);
                    break;
                default:
                    if (TryGetOperation(type) is { } operation)
                        await HandleM4Async(payload, operation, sentAt, session, cancellationToken);
                    else if (IsCurrent(session, cancellationToken))
                        Ack(new { type = "error-ack", detail = "Unknown message type '" + type + "'." }, session);
                    break;
            }
        }
        catch (OperationCanceledException) when (!IsCurrent(session, cancellationToken))
        {
            // Detach/restart deliberately discards all outstanding replies.
        }
        catch (Exception error)
        {
            if (IsCurrent(session, cancellationToken))
                Ack(new { type = "error-ack", detail = error.GetType().Name + ": " + error.Message }, session);
        }
    }

    private async Task HandleM4Async(JsonElement payload, string operation, DateTimeOffset sentAt,
        Guid session, CancellationToken cancellationToken)
    {
        var requestId = TryGetGuid(payload, "requestId");
        if (requestId == null)
        {
            Ack(new { type = "m4-ack", requestId = (Guid?)null, operation, bridgeSession = SessionId,
                success = false, status = "invalid_request", reasonCode = "invalid_request_id" }, session);
            return;
        }

        var claimedSession = TryGetGuid(payload, "bridgeSession");
        if (claimedSession != session || claimedSession != SessionId)
        {
            Ack(new { type = "m4-ack", requestId, operation, bridgeSession = SessionId,
                success = false, status = "stale_session", reasonCode = "bridge_session_mismatch" }, session);
            return;
        }
        if (TryGetString(payload, "operation") is { } declared && declared != operation)
        {
            Ack(new { type = "m4-ack", requestId, operation, bridgeSession = SessionId,
                success = false, status = "invalid_request", reasonCode = "operation_mismatch" }, session);
            return;
        }

        M4LocalRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<M4LocalRequest>(payload.GetRawText(), WebViewJson);
        }
        catch (JsonException)
        {
            request = null;
        }
        if (request == null)
        {
            Ack(new { type = "m4-ack", requestId, operation, bridgeSession = SessionId,
                success = false, status = "invalid_request", reasonCode = "invalid_message_shape" }, session);
            return;
        }
        request = request with { Operation = operation };
        if (!IsValidBridgeShape(request))
        {
            Ack(new { type = "m4-ack", requestId, operation, bridgeSession = SessionId,
                success = false, status = "invalid_request", reasonCode = "invalid_message_shape" }, session);
            return;
        }

        var reply = await FixtureClient.SendAsync(_pipeName,
            new Command(requestId.Value, "", M4: request), cancellationToken);
        if (!IsCurrent(session, cancellationToken)) return;
        var result = reply.M4 ?? new M4LocalReply(false, "unavailable", "empty_coordinator_reply",
            "The coordinator returned no M4 result.");
        var envelope = new
        {
            requestId,
            operation,
            bridgeSession = SessionId,
            threadKey = request.ThreadKey,
            nativeTurnId = request.NativeTurnId,
            result,
            sentAt = ReadSentAt(payload, sentAt)
        };
        if (operation == "turn.poll" && result.Success && result.Poll != null)
            Ack(new { type = "m4-event", envelope.requestId, envelope.operation, envelope.bridgeSession,
                envelope.threadKey, envelope.nativeTurnId, page = result.Poll, projection = result.Projection,
                sentAt = envelope.sentAt }, session);
        else
            Ack(new { type = "m4-ack", envelope.requestId, envelope.operation, envelope.bridgeSession,
                envelope.threadKey, envelope.nativeTurnId, result, sentAt = envelope.sentAt }, session);
    }

    private static bool IsValidBridgeShape(M4LocalRequest request)
    {
        var keyRequired = request.Operation is "thread.get" or "turn.send" or "turn.poll" or
            "review.settle" or "decision.resolve" or "review.undo";
        if (keyRequired && (request.ThreadKey == null || string.IsNullOrWhiteSpace(request.ThreadKey.EnvironmentId) ||
            string.IsNullOrWhiteSpace(request.ThreadKey.LocalThreadId))) return false;
        return request.Operation switch
        {
            "thread.list" or "thread.create" => request.ThreadKey == null,
            "thread.get" => request.ThreadKey != null,
            "turn.send" => request.ThreadKey != null && request.Prompt != null,
            "turn.poll" => request.ThreadKey != null && request.NativeTurnId != null && request.AfterSequence != null,
            "review.settle" => request.ThreadKey != null && request.CompletionId != null,
            "decision.resolve" => request.ThreadKey != null && request.DecisionId != null && request.Approved != null,
            "review.undo" => request.ThreadKey != null && request.SettlementId != null && request.CompletionId != null,
            _ => false
        };
    }

    private async Task HandleSendAsync(JsonElement payload, DateTimeOffset sentAt, Guid session, CancellationToken cancellationToken)
    {
        var commandId = TryGetGuid(payload, "commandId") ?? Guid.NewGuid();
        var threadKey = TryGetString(payload, "threadKey") ?? "unknown-thread";
        var text = TryGetString(payload, "text") ?? "";
        var echo = await EchoAsync(commandId, cancellationToken);
        if (!IsCurrent(session, cancellationToken)) return;
        _bindings[commandId.ToString("D")] = new M4BindingRecord(commandId, "send", threadKey, text,
            sentAt, echo.EchoMode, echo.Message, echo.RunId);
        LastEchoMode = echo.EchoMode;
        ReportStatus();
        Ack(new
        {
            type = "send-ack", accepted = true, threadKey, commandId, text,
            bindingId = commandId.ToString("N")[..8], echoMode = echo.EchoMode,
            coordinatorMessage = echo.Message, coordinatorRunId = echo.RunId,
            bridgeSession = SessionId, sentAt = ReadSentAt(payload, sentAt),
        }, session);
    }

    private async Task HandleSettleAsync(JsonElement payload, DateTimeOffset sentAt, Guid session, CancellationToken cancellationToken)
    {
        var threadKey = TryGetString(payload, "threadKey") ?? "unknown-thread";
        var completionId = TryGetString(payload, "completionId") ?? "";
        var commandId = Guid.NewGuid();
        var echo = await EchoAsync(commandId, cancellationToken);
        if (!IsCurrent(session, cancellationToken)) return;
        _bindings[commandId.ToString("D")] = new M4BindingRecord(commandId, "settle", threadKey, completionId,
            sentAt, echo.EchoMode, echo.Message, echo.RunId);
        LastEchoMode = echo.EchoMode;
        ReportStatus();
        Ack(new
        {
            type = "settle-ack", accepted = true, threadKey, completionId,
            bindingId = commandId.ToString("N")[..8], echoMode = echo.EchoMode,
            bridgeSession = SessionId, sentAt = ReadSentAt(payload, sentAt),
        }, session);
    }

    private async Task<(string EchoMode, string Message, Guid? RunId)> EchoAsync(Guid commandId, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            var reply = await FixtureClient.SendAsync(_pipeName, new Command(commandId, "/status"), timeout.Token);
            return ("coordinator", reply.Message, reply.Run?.Id);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ("local-binding", "no coordinator listener; binding recorded locally", null);
        }
    }

    private void Ack<T>(T body, Guid session) where T : notnull
    {
        if (_webview == null || SessionId != session || _sessionLifetime.IsCancellationRequested) return;
        _webview.PostWebMessageAsJson(JsonSerializer.Serialize(body, WebViewJson));
    }

    private static JsonSerializerOptions CreateWebViewJson()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower));
        return options;
    }

    private static string? TryGetOperation(string type) => type switch
    {
        "m4.list" => "thread.list",
        "m4.get" => "thread.get",
        "m4.create" => "thread.create",
        "m4.send" => "turn.send",
        "m4.poll" => "turn.poll",
        "m4.settle" => "review.settle",
        "m4.decision" => "decision.resolve",
        "m4.undo" => "review.undo",
        _ => null
    };

    private static bool IsLocalOrigin(string source)
    {
        return Uri.TryCreate(source, UriKind.Absolute, out var uri) &&
            uri.Scheme == Uri.UriSchemeHttps &&
            string.Equals(uri.Host, VirtualHostName, StringComparison.OrdinalIgnoreCase) &&
            uri.Port == 443;
    }

    private bool IsCurrent(Guid session, CancellationToken cancellationToken) =>
        SessionId == session && !cancellationToken.IsCancellationRequested;

    private static long ReadSentAt(JsonElement payload, DateTimeOffset fallback) =>
        payload.TryGetProperty("sentAt", out var element) && element.TryGetInt64(out var epochMilliseconds)
            ? epochMilliseconds : fallback.ToUnixTimeMilliseconds();

    private static string? TryGetString(JsonElement payload, string name) =>
        payload.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString() : null;

    private static Guid? TryGetGuid(JsonElement payload, string name) =>
        Guid.TryParse(TryGetString(payload, name), out var parsed) ? parsed : null;

    private void ReportStatus() => _reportStatus(
        $"bridge #{RestartCount + 1} · session {SessionId.ToString("N")[..8]} · bindings {BindingCount} · last echo: {LastEchoMode}");
}
