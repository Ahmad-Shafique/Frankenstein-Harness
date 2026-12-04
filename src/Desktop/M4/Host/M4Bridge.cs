using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Harness.Core;
using Harness.Infrastructure;

namespace Harness.Desktop.M4Host;

/// <summary>
/// One binding recorded per bridge command, echoed through the coordinator when
/// it is reachable and kept as a local binding record otherwise.
/// </summary>
internal sealed record M4BindingRecord(
    Guid CommandId,
    string Kind,
    string ThreadKey,
    string Payload,
    DateTimeOffset RecordedAt,
    string EchoMode,
    string? CoordinatorMessage,
    Guid? CoordinatorRunId);

/// <summary>
/// A0 bridge spike: routes typed messages from the WebView2 content
/// (<c>integrations/t3/host/spike/</c>) to a binding register and an echo
/// (coordinator <c>/status</c> when reachable, a local binding record when it
/// is not), then acks back into the page. <see cref="Restart"/> clears the
/// register, mints a new session id, and reloads the view to prove recovery.
/// </summary>
internal sealed class M4Bridge : IDisposable
{
    /// <summary>Local-only virtual host the spike content is served from.</summary>
    public const string VirtualHostName = "m4host.local";

    public const string OriginPrefix = "https://" + VirtualHostName + "/";

    private readonly string _pipeName;
    private readonly Action<string> _reportStatus;
    private readonly ConcurrentDictionary<string, M4BindingRecord> _bindings = new(StringComparer.Ordinal);
    private CoreWebView2? _webview;
    private bool _attached;

    public M4Bridge(string pipeName, Action<string> reportStatus)
    {
        _pipeName = pipeName;
        _reportStatus = reportStatus;
    }

    /// <summary>Identity of the current bridge session; changes on every restart.</summary>
    public Guid SessionId { get; private set; } = Guid.NewGuid();

    /// <summary>How many times the bridge was torn down and re-bound.</summary>
    public int RestartCount { get; private set; }

    public int BindingCount => _bindings.Count;

    /// <summary>Last coordinator or local echo verdict, for the chrome status line.</summary>
    public string LastEchoMode { get; private set; } = "not exercised";

    public void Attach(CoreWebView2 webview)
    {
        Detach();
        _webview = webview;
        webview.WebMessageReceived += OnWebMessageReceived;
        _attached = true;
    }

    public void Detach()
    {
        if (_webview is not null && _attached)
        {
            _webview.WebMessageReceived -= OnWebMessageReceived;
        }
        _webview = null;
        _attached = false;
    }

    /// <summary>
    /// Tear the bridge down and re-bind: unhook the message channel, empty the
    /// register, mint a new session id, re-hook the channel, then reload the
    /// page so its handshake lands on the fresh session. Recovery after a
    /// bridge restart is proven by the new session id reaching the page.
    /// </summary>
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

    public void Dispose() => Detach();

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        string json = args.WebMessageAsJson;
        _ = HandleAsync(json);
    }

    private async Task HandleAsync(string json)
    {
        var sentAt = DateTimeOffset.UtcNow;
        string type;
        JsonElement payload;
        try
        {
            using var document = JsonDocument.Parse(json);
            payload = document.RootElement.Clone();
            type = payload.TryGetProperty("type", out var typeElement) ? typeElement.GetString() ?? "" : "";
        }
        catch (JsonException error)
        {
            Ack(new { type = "error-ack", detail = "Unreadable message: " + error.Message });
            return;
        }

        try
        {
            switch (type)
            {
                case "hello":
                    {
                        // Probe the echo path once at handshake so the page shows the
                        // real mode (coordinator receipt vs local binding record).
                        var probe = await EchoAsync(Guid.NewGuid());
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
                        });
                        ReportStatus();
                        break;
                    }

                case "send":
                    await HandleSendAsync(payload, sentAt);
                    break;

                case "settle":
                    await HandleSettleAsync(payload, sentAt);
                    break;

                case "theme":
                    Ack(new
                    {
                        type = "theme-ack",
                        theme = TryGetString(payload, "theme") ?? "light",
                        bridgeSession = SessionId,
                        sentAt = ReadSentAt(payload, sentAt),
                    });
                    break;

                default:
                    Ack(new { type = "error-ack", detail = "Unknown message type '" + type + "'." });
                    break;
            }
        }
        catch (Exception error)
        {
            Ack(new { type = "error-ack", detail = error.GetType().Name + ": " + error.Message });
        }
    }

    private async Task HandleSendAsync(JsonElement payload, DateTimeOffset sentAt)
    {
        var commandId = TryGetGuid(payload, "commandId") ?? Guid.NewGuid();
        var threadKey = TryGetString(payload, "threadKey") ?? "unknown-thread";
        var text = TryGetString(payload, "text") ?? "";
        var echo = await EchoAsync(commandId);

        var binding = new M4BindingRecord(
            commandId, "send", threadKey, text, sentAt, echo.EchoMode, echo.Message, echo.RunId);
        _bindings[commandId.ToString("D")] = binding;
        LastEchoMode = echo.EchoMode;
        ReportStatus();

        Ack(new
        {
            type = "send-ack",
            accepted = true,
            threadKey,
            commandId,
            text,
            bindingId = commandId.ToString("N")[..8],
            echoMode = echo.EchoMode,
            coordinatorMessage = echo.Message,
            coordinatorRunId = echo.RunId,
            bridgeSession = SessionId,
            sentAt = ReadSentAt(payload, sentAt),
        });
    }

    private async Task HandleSettleAsync(JsonElement payload, DateTimeOffset sentAt)
    {
        var threadKey = TryGetString(payload, "threadKey") ?? "unknown-thread";
        var completionId = TryGetString(payload, "completionId") ?? "";
        var commandId = Guid.NewGuid();
        var echo = await EchoAsync(commandId);

        var binding = new M4BindingRecord(
            commandId, "settle", threadKey, completionId, sentAt, echo.EchoMode, echo.Message, echo.RunId);
        _bindings[commandId.ToString("D")] = binding;
        LastEchoMode = echo.EchoMode;
        ReportStatus();

        Ack(new
        {
            type = "settle-ack",
            accepted = true,
            threadKey,
            completionId,
            bindingId = commandId.ToString("N")[..8],
            echoMode = echo.EchoMode,
            bridgeSession = SessionId,
            sentAt = ReadSentAt(payload, sentAt),
        });
    }

    /// <summary>
    /// Echo the command through the coordinator (idempotent <c>/status</c>, so the
    /// coordinator keeps a receipt for the command id). Falls back to a local
    /// binding record when no coordinator is listening.
    /// </summary>
    private async Task<(string EchoMode, string Message, Guid? RunId)> EchoAsync(Guid commandId)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken.None);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            var reply = await FixtureClient.SendAsync(
                _pipeName, new Command(commandId, "/status"), timeout.Token);
            return ("coordinator", reply.Message, reply.Run?.Id);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            return ("local-binding", "no coordinator listener; binding recorded locally", null);
        }
    }

    private void Ack<T>(T body) where T : notnull
    {
        if (_webview is null) return;
        _webview.PostWebMessageAsJson(JsonSerializer.Serialize(body));
    }

    /// <summary>Echo the page's epoch-milliseconds timestamp back as a number.</summary>
    private static long ReadSentAt(JsonElement payload, DateTimeOffset fallback) =>
        payload.TryGetProperty("sentAt", out var element)
        && element.TryGetInt64(out var epochMilliseconds)
            ? epochMilliseconds
            : fallback.ToUnixTimeMilliseconds();

    private static string? TryGetString(JsonElement payload, string name) =>
        payload.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;

    private static Guid? TryGetGuid(JsonElement payload, string name)
    {
        var value = TryGetString(payload, name);
        return Guid.TryParse(value, out var parsed) ? parsed : null;
    }

    private void ReportStatus() =>
        _reportStatus($"bridge #{RestartCount + 1} · session {SessionId.ToString("N")[..8]} · bindings {BindingCount} · last echo: {LastEchoMode}");
}
