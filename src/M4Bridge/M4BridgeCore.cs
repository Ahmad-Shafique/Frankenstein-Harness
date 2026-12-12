using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Harness.Core;
using Harness.Core.M4.LocalGateway;
using Harness.Infrastructure;

namespace Harness.M4Bridge;

/// <summary>Transport boundary shared by native WebView and loopback browser hosts.</summary>
public interface IM4WebViewTransport
{
    event Action<string, string>? MessageReceived;
    void PostMessageAsJson(string json);
    void Reload();
}

/// <summary>
/// One binding recorded per bridge command, echoed through the coordinator when
/// it is reachable and kept as a local binding record otherwise.
/// </summary>
public sealed record M4BindingRecord(
    Guid CommandId,
    string Kind,
    string ThreadKey,
    string Payload,
    DateTimeOffset RecordedAt,
    string EchoMode,
    string? CoordinatorMessage,
    Guid? CoordinatorRunId);

public sealed record M4Appearance(
    string Appearance,
    string EffectiveTheme,
    string Canvas,
    string Surface,
    string Text,
    string SecondaryText,
    string Border,
    string Accent)
{
    public static M4Appearance Default { get; } = new(
        "system", "light", "#FAF8F4", "#FFFFFF", "#22211F", "#6E6B65", "#E5E1D8", "#C15F3C");
}

/// <summary>
/// Shared M4 bridge: routes typed messages from the WebView2 desktop content
/// to a binding register and an echo (coordinator <c>/status</c> when reachable,
/// a local binding record when it is not), then acknowledges the page.
/// <see cref="Restart"/> clears the register, mints a new session id, and
/// reloads the view to prove recovery.
/// </summary>
public sealed class M4BridgeCore : IDisposable
{
    private static readonly JsonSerializerOptions WebViewJson = CreateWebViewJson();
    private readonly string _pipeName;
    private readonly Action<string> _reportStatus;
    private readonly Action<M4Appearance>? _applyAppearance;
    private readonly HashSet<string> _allowedOrigins;
    private readonly ConcurrentDictionary<string, M4BindingRecord> _bindings = new(StringComparer.Ordinal);
    private IM4WebViewTransport? _transport;
    private CancellationTokenSource _sessionLifetime = new();
    private bool _attached;

    public M4BridgeCore(string pipeName, IEnumerable<string> allowedOrigins, Action<string> reportStatus,
        Action<M4Appearance>? applyAppearance = null)
    {
        _pipeName = pipeName;
        _reportStatus = reportStatus;
        _applyAppearance = applyAppearance;
        _allowedOrigins = new HashSet<string>((allowedOrigins ?? throw new ArgumentNullException(nameof(allowedOrigins)))
            .Select(NormalizeOrigin), StringComparer.OrdinalIgnoreCase);
        if (_allowedOrigins.Count == 0)
            throw new ArgumentException("At least one bridge origin must be allowed.", nameof(allowedOrigins));
    }

    public Guid SessionId { get; private set; } = Guid.NewGuid();
    public int RestartCount { get; private set; }
    public int BindingCount => _bindings.Count;
    public string LastEchoMode { get; private set; } = "not exercised";

    public Guid? LastCoordinatorRunId { get; private set; }

    public event EventHandler? HandshakeCompleted;

    public void Attach(IM4WebViewTransport transport)
    {
        ArgumentNullException.ThrowIfNull(transport);
        Detach();
        _sessionLifetime.Dispose();
        _sessionLifetime = new CancellationTokenSource();
        _transport = transport;
        transport.MessageReceived += OnMessageReceived;
        _attached = true;
    }

    public void Detach()
    {
        _sessionLifetime.Cancel();
        if (_transport is not null && _attached)
            _transport.MessageReceived -= OnMessageReceived;
        _transport = null;
        _attached = false;
    }

    public void Restart()
    {
        if (_transport is null) return;
        var transport = _transport;
        Detach();
        _bindings.Clear();
        SessionId = Guid.NewGuid();
        RestartCount++;
        LastEchoMode = "not exercised";
        LastCoordinatorRunId = null;
        Attach(transport);
        ReportStatus();
        transport.Reload();
    }

    public void Dispose()
    {
        Detach();
        _sessionLifetime.Dispose();
    }

    private void OnMessageReceived(string origin, string json)
    {
        if (!IsLocalOrigin(origin)) return;
        var session = SessionId;
        var token = _sessionLifetime.Token;
        _ = HandleAsync(json, session, token);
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
                        HandshakeCompleted?.Invoke(this, EventArgs.Empty);
                        break;
                    }
                case "send":
                    await HandleSendAsync(payload, sentAt, session, cancellationToken);
                    break;
                case "settle":
                    await HandleSettleAsync(payload, sentAt, session, cancellationToken);
                    break;
                case "theme":
                    {
                        var appearance = ReadAppearance(payload);
                        _applyAppearance?.Invoke(appearance);
                        Ack(new
                        {
                            type = "theme-ack",
                            appearance = appearance.Appearance,
                            effectiveTheme = appearance.EffectiveTheme,
                            bridgeSession = SessionId,
                            sentAt = ReadSentAt(payload, sentAt),
                        }, session);
                        break;
                    }

                default:
                    if (UtilityCommands.IsSupported(type))
                        await HandleUtilityAsync(payload, type, sentAt, session, cancellationToken);
                    else if (TryGetOperation(type) is { } operation)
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

    private async Task HandleUtilityAsync(JsonElement payload, string operation, DateTimeOffset sentAt,
        Guid session, CancellationToken cancellationToken)
    {
        var requestId = TryGetGuid(payload, "requestId");
        if (requestId == null)
        {
            Ack(new { type = "utility-ack", operation, requestId = (Guid?)null, bridgeSession = SessionId,
                success = false, status = "invalid_request", reasonCode = "invalid_request_id" }, session);
            return;
        }

        var claimedSession = TryGetGuid(payload, "bridgeSession");
        if (claimedSession != session || claimedSession != SessionId)
        {
            Ack(new { type = "utility-ack", operation, requestId, bridgeSession = SessionId,
                success = false, status = "stale_session", reasonCode = "bridge_session_mismatch" }, session);
            return;
        }

        var allowed = new HashSet<string>(["type", "requestId", "bridgeSession", "arguments", "sentAt"], StringComparer.Ordinal);
        if (payload.EnumerateObject().Any(property => !allowed.Contains(property.Name)))
        {
            Ack(new { type = "utility-ack", operation, requestId, bridgeSession = SessionId,
                success = false, status = "invalid_request", reasonCode = "unexpected_argument",
                reason = "Utility message contains an unknown top-level argument." }, session);
            return;
        }

        Command command;
        try
        {
            command = UtilityCommands.Build(operation, payload, requestId.Value);
        }
        catch (UtilityCommands.InvalidUtilityRequestException error)
        {
            Ack(new { type = "utility-ack", operation, requestId, bridgeSession = SessionId,
                success = false, status = "invalid_request", reasonCode = error.Code, reason = error.Message }, session);
            return;
        }

        Reply reply;
        try
        {
            reply = await FixtureClient.SendAsync(_pipeName, command, cancellationToken);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or TimeoutException)
        {
            if (!IsCurrent(session, cancellationToken)) return;
            Ack(new { type = "utility-ack", operation, requestId, bridgeSession = SessionId,
                success = false, status = "unavailable", reasonCode = "coordinator_unavailable",
                reason = "The Coordinator did not return this utility result." }, session);
            return;
        }

        if (!IsCurrent(session, cancellationToken)) return;
        Ack(new { type = "utility-ack", operation, requestId, bridgeSession = SessionId,
            success = true, status = "ok", reply, sentAt = ReadSentAt(payload, sentAt) }, session);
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

        Reply reply;
        try
        {
            reply = await FixtureClient.SendAsync(_pipeName,
                new Command(requestId.Value, "", M4: request), cancellationToken);
        }
        catch (FixturePostWriteUncertainException) when (!IsReadOperation(operation))
        {
            if (!IsCurrent(session, cancellationToken)) return;
            Ack(new
            {
                type = "m4-ack",
                requestId,
                operation,
                bridgeSession = SessionId,
                threadKey = request.ThreadKey,
                nativeTurnId = request.NativeTurnId,
                result = new
                {
                    success = false,
                    status = "uncertain",
                    reasonCode = "post_write_uncertain",
                    reason = "The coordinator connection closed after the request was written.",
                    uncertain = true,
                },
                sentAt = ReadSentAt(payload, sentAt),
            }, session);
            return;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or TimeoutException)
        {
            if (!IsCurrent(session, cancellationToken)) return;
            Ack(new
            {
                type = "m4-ack",
                requestId,
                operation,
                bridgeSession = SessionId,
                threadKey = request.ThreadKey,
                nativeTurnId = request.NativeTurnId,
                result = new M4LocalReply(false, "unavailable", "coordinator_unavailable",
                    "The Coordinator did not return this M4 result."),
                sentAt = ReadSentAt(payload, sentAt),
            }, session);
            return;
        }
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

    private static bool IsReadOperation(string operation) =>
        operation is "routes.list" or "thread.list" or "thread.get" or "turn.poll";

    private static bool IsValidBridgeShape(M4LocalRequest request)
    {
        var keyRequired = request.Operation is "thread.get" or "turn.send" or "turn.poll" or "turn.interrupt" or
            "review.settle" or "decision.resolve" or "review.undo";
        if (keyRequired && (request.ThreadKey == null || string.IsNullOrWhiteSpace(request.ThreadKey.EnvironmentId) ||
            string.IsNullOrWhiteSpace(request.ThreadKey.LocalThreadId))) return false;
        return request.Operation switch
        {
            "routes.list" or "thread.list" => request.ThreadKey == null,
            "thread.create" => request.ThreadKey == null,
            "workspace.select" => request.ThreadKey == null && !string.IsNullOrWhiteSpace(request.WorkspacePath),
            "thread.get" => request.ThreadKey != null,
            "turn.send" => request.ThreadKey != null && request.Prompt != null,
            "turn.poll" => request.ThreadKey != null && request.NativeTurnId != null && request.AfterSequence != null,
            "turn.interrupt" => request.ThreadKey != null && !string.IsNullOrWhiteSpace(request.NativeTurnId),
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
            var reply = await FixtureClient.SendAsync(
                _pipeName, new Command(commandId, "/status"), timeout.Token);
            LastCoordinatorRunId = reply.Run?.Id;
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
        if (_transport == null || SessionId != session || _sessionLifetime.IsCancellationRequested) return;
        _transport.PostMessageAsJson(JsonSerializer.Serialize(body, WebViewJson));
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
        "m4.routes" => "routes.list",
        "m4.workspace" => "workspace.select",
        "m4.list" => "thread.list",
        "m4.get" => "thread.get",
        "m4.create" => "thread.create",
        "m4.send" => "turn.send",
        "m4.poll" => "turn.poll",
        "m4.interrupt" => "turn.interrupt",
        "m4.settle" => "review.settle",
        "m4.decision" => "decision.resolve",
        "m4.undo" => "review.undo",
        _ => null
    };

    private bool IsLocalOrigin(string source)
    {
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme is not ("http" or "https") || string.IsNullOrWhiteSpace(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo)) return false;
        return _allowedOrigins.Contains(uri.GetLeftPart(UriPartial.Authority));
    }

    private static string NormalizeOrigin(string source)
    {
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri))
            throw new ArgumentException($"Bridge origin '{source}' must be an absolute URI.", nameof(source));
        return NormalizeOrigin(uri);
    }

    private static string NormalizeOrigin(Uri uri)
    {
        if (uri.Scheme is not ("http" or "https") || string.IsNullOrWhiteSpace(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo) || uri.AbsolutePath is not ("" or "/") ||
            !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            throw new ArgumentException("Bridge origins must be an HTTP(S) origin with no path, query, credentials, or fragment.", nameof(uri));
        return uri.GetLeftPart(UriPartial.Authority);
    }

    private bool IsCurrent(Guid session, CancellationToken cancellationToken) =>
        SessionId == session && !cancellationToken.IsCancellationRequested;

    private static long ReadSentAt(JsonElement payload, DateTimeOffset fallback) =>
        payload.TryGetProperty("sentAt", out var element) && element.TryGetInt64(out var epochMilliseconds)
            ? epochMilliseconds : fallback.ToUnixTimeMilliseconds();

    private static string? TryGetString(JsonElement payload, string name) =>
        payload.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString() : null;

    private static M4Appearance ReadAppearance(JsonElement payload)
    {
        var appearance = TryGetString(payload, "appearance");
        var effectiveTheme = TryGetString(payload, "effectiveTheme");
        if (appearance is not ("system" or "light" or "dark") || effectiveTheme is not ("light" or "dark"))
            throw new InvalidDataException("Appearance must be system/light/dark with an effective light/dark theme.");
        if (!payload.TryGetProperty("colors", out var colors) || colors.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Appearance roles are missing.");

        string Role(string key)
        {
            if (!colors.TryGetProperty(key, out var element) || element.ValueKind != JsonValueKind.String ||
                element.GetString() is not { } value || value.Length != 7 || value[0] != '#')
            {
                throw new InvalidDataException($"Appearance role '{key}' must be a six-digit hex color.");
            }
            foreach (var digit in value.AsSpan(1))
            {
                if (!Uri.IsHexDigit(digit))
                    throw new InvalidDataException($"Appearance role '{key}' must be a six-digit hex color.");
            }
            return value.ToUpperInvariant();
        }

        return new M4Appearance(appearance, effectiveTheme, Role("canvas"), Role("surface"),
            Role("text"), Role("secondaryText"), Role("border"), Role("accent"));
    }

    private static Guid? TryGetGuid(JsonElement payload, string name)
    {
        var value = TryGetString(payload, name);
        return Guid.TryParse(value, out var parsed) ? parsed : null;
    }

    private void ReportStatus() => _reportStatus(
        $"bridge #{RestartCount + 1} · session {SessionId.ToString("N")[..8]} · bindings {BindingCount} · last echo: {LastEchoMode}");
}
