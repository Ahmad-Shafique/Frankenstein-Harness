using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Harness.Core;
using Harness.Infrastructure;

internal sealed class AssistanceRuntime : IDisposable
{
    private readonly FixtureJournal journal;
    private readonly string directory;
    private readonly string eventLog;
    private readonly string? debuggerEndpoint;
    private readonly SemaphoreSlim controlGate = new(1, 1);
    private ExtensionProcess? process;
    private Artifact? latestArtifact;

    public AssistanceRuntime(FixtureJournal journal, string directory, string? debuggerEndpoint)
    {
        this.journal = journal;
        this.directory = Path.GetFullPath(directory);
        this.debuggerEndpoint = ValidateDebuggerEndpoint(debuggerEndpoint);
        eventLog = Path.Combine(this.directory, "assistance", "adapter-events.jsonl");
    }

    public async Task<Reply?> TryExecuteAsync(Command command, CancellationToken cancellationToken)
    {
        var text = command.Text.Trim();
        if (text != "/assist" && !text.StartsWith("/assist ", StringComparison.Ordinal)) return null;
        if (journal.FindReceipt(command.Id) is { } replay) return replay;
        await controlGate.WaitAsync(cancellationToken);
        try
        {
            if (journal.FindReceipt(command.Id) is { } racedReplay) return racedReplay;
            latestArtifact = null;
            var run = journal.Snapshot();
            if (run == null) return Save(command, "Start an active run before opening browser assistance.", "start held");
            if (command.ExpectedRunId is { } expected && expected != run.Id)
                return Save(command, "The selected run changed. Reopen browser assistance for the current run.", "stale run rejected");
            var parts = SplitArguments(text);
            if (parts.Count < 2) return Save(command, Usage, "usage shown");
            try
            {
                var message = parts[1] switch
                {
                    "start" => await StartAsync(parts, cancellationToken),
                    "status" => Status(),
                    "observe" => await ObserveAsync(cancellationToken),
                    "navigate" => await NavigateAsync(parts, cancellationToken),
                    "click" => await ActAsync(parts, "click", cancellationToken),
                    "send" => await ActAsync(parts, "send", cancellationToken),
                    "upload" => await ActAsync(parts, "upload", cancellationToken),
                    "download" => await ActAsync(parts, "download", cancellationToken),
                    "capture" => await CaptureAsync(cancellationToken),
                    "takeover" => ChangeOwner("user"),
                    "release" => ChangeOwner(run.Id.ToString()),
                    "lock" => ChangeOwner("screen-lock"),
                    "reconnect" => await ReconnectAsync(cancellationToken),
                    "stop" => Stop(),
                    _ => Usage
                };
                if (parts[1] == "status")
                    return new Reply(message, journal.Snapshot(), Assistance: journal.AssistanceSessions());
                return Save(command, message, parts[1]);
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or JsonException or
                UnauthorizedAccessException or ArgumentException or HttpRequestException or TimeoutException)
            {
                return Save(command, error.Message, parts[1] + " refused");
            }
        }
        finally { controlGate.Release(); }
    }

    private async Task<string> StartAsync(IReadOnlyList<string> parts, CancellationToken cancellationToken)
    {
        if (parts.Count < 3) throw new InvalidOperationException("Use /assist start <local-url> [--transfer-root <local-folder>] [--send-origin <loopback-origin>].");
        if (debuggerEndpoint == null)
            throw new InvalidOperationException("The optional browser adapter is not configured. Start the coordinator with --assistance-cdp <loopback-debugger-url>.");
        if (journal.ActiveAssistanceSession() != null)
            throw new InvalidOperationException("An assistance session is already active for this run.");
        var url = RequireLoopbackUrl(parts[2]);
        var urlScope = UrlScope(url);
        string? transferRoot = null;
        var sendOrigins = new List<string>();
        for (var index = 3; index < parts.Count; index++)
        {
            if (parts[index] == "--transfer-root" && index + 1 < parts.Count)
            {
                transferRoot = EnsureLocalScopePath(parts[++index]);
                Directory.CreateDirectory(transferRoot);
            }
            else if (parts[index] == "--send-origin" && index + 1 < parts.Count)
                sendOrigins.Add(RequireLoopbackUrl(parts[++index]).GetLeftPart(UriPartial.Authority));
            else throw new InvalidOperationException($"Unknown browser scope option '{parts[index]}'.");
        }
        var run = journal.Snapshot() ?? throw new InvalidOperationException("No active run.");
        var artifactDirectory = Path.Combine(directory, "assistance", "runs", run.Id.ToString("N"));
        Directory.CreateDirectory(artifactDirectory);
        var observation = await CallAsync("assistance.start", new
        {
            url = url.AbsoluteUri,
            urlScope,
            transferRoot,
            allowedSendOrigins = sendOrigins.Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
        }, cancellationToken);
        var page = ReadObservation(observation);
        var session = journal.StartAssistanceSession("browser-assist/1", urlScope, page.References,
            page.TargetId, page.Url, page.Title, transferRoot, [.. sendOrigins.Distinct(StringComparer.OrdinalIgnoreCase)],
            artifactDirectory, page.ReferenceLabels, page.ActionCount);
        return Describe(session, "Browser assistance started");
    }

    private string Status()
    {
        var sessions = journal.AssistanceSessions();
        var active = journal.ActiveAssistanceSession();
        return active == null
            ? sessions.Length == 0 ? "No browser assistance session is recorded." :
                $"No active browser session. Last interaction {sessions[^1].Id:D} closed at {sessions[^1].ClosedAt:O}."
            : Describe(active, "Browser assistance");
    }

    private async Task<string> ObserveAsync(CancellationToken cancellationToken)
    {
        var session = RequireSession();
        var observation = await CallAsync("assistance.observe", ScopeArguments(session), cancellationToken);
        var page = ReadObservation(observation);
        var updated = journal.UpdateAssistanceObservation(session.Id, page.References, page.TargetId, page.Url, page.Title,
            page.ReferenceLabels, page.ActionCount);
        return Describe(updated, "Observed current browser page");
    }

    private async Task<string> NavigateAsync(IReadOnlyList<string> parts, CancellationToken cancellationToken)
    {
        var session = RequireSession();
        journal.EnsureAssistanceControl(session.Id);
        if (parts.Count != 3) throw new InvalidOperationException("Use /assist navigate <local-url>.");
        var url = RequireLoopbackUrl(parts[2]);
        EnsureWithinUrlScope(url, session.Scope);
        var observation = await CallAsync("assistance.navigate", ScopeArguments(session, new { url = url.AbsoluteUri }), cancellationToken);
        var page = ReadObservation(observation);
        var updated = journal.NavigateAssistanceSession(session.Id, page.Url, page.References, page.TargetId, page.Url, page.Title,
            page.ReferenceLabels, page.ActionCount);
        return Describe(updated, "Navigated local browser target");
    }

    private async Task<string> ActAsync(IReadOnlyList<string> parts, string operation, CancellationToken cancellationToken)
    {
        var required = operation is "upload" or "download" ? 4 : 3;
        if (parts.Count != required)
            throw new InvalidOperationException(operation is "upload" or "download"
                ? $"Use /assist {operation} <accessibility-reference> <local-path>."
                : $"Use /assist {operation} <accessibility-reference>.");
        var session = RequireSession();
        var reference = parts[2];
        _ = journal.ValidateAssistanceInput(session.Id, reference);
        var arguments = ScopeArguments(session, operation is "upload" or "download"
            ? new { reference, path = Path.GetFullPath(parts[3]) }
            : new { reference });
        _ = await CallAsync("assistance." + operation, arguments, cancellationToken);
        journal.ActOnReference(session.Id, reference, operation);
        var observation = await CallAsync("assistance.observe", ScopeArguments(session), cancellationToken);
        var page = ReadObservation(observation);
        var oldUrl = session.Url;
        if (oldUrl != null && !string.Equals(StripQuery(oldUrl), StripQuery(page.Url), StringComparison.Ordinal))
        {
            var navigated = journal.NavigateAssistanceSession(session.Id, page.Url, page.References,
                page.TargetId, page.Url, page.Title, page.ReferenceLabels, page.ActionCount);
            return Describe(navigated, $"Completed {operation} and observed navigation");
        }
        var updated = journal.UpdateAssistanceObservation(session.Id, page.References,
            page.TargetId, page.Url, page.Title, page.ReferenceLabels, page.ActionCount);
        return Describe(updated, $"Completed {operation}");
    }

    private async Task<string> CaptureAsync(CancellationToken cancellationToken)
    {
        var session = RequireSession();
        var captured = await CallAsync("assistance.capture", ScopeArguments(session), cancellationToken);
        var image = captured["base64"]?.GetValue<string>() ?? throw new InvalidDataException("The browser adapter returned no image data.");
        var artifact = journal.SaveArtifact("f10-redacted-screen.png.base64", image,
            "PNG encoded as base64; sensitive page regions were masked before capture.");
        latestArtifact = artifact;
        return $"Saved redacted browser evidence artifact {artifact.Id:D} · {artifact.Bytes} bytes · SHA-256 {artifact.Sha256}.";
    }

    private async Task<string> ReconnectAsync(CancellationToken cancellationToken)
    {
        var session = RequireSession();
        if (session.TargetId == null) throw new InvalidOperationException("This assistance session has no resumable browser target.");
        var observation = await CallAsync("assistance.reconnect", ScopeArguments(session, new { targetId = session.TargetId }), cancellationToken);
        var page = ReadObservation(observation);
        if (page.TargetId != session.TargetId)
            throw new InvalidDataException("The browser adapter returned a different target; the paused interaction was not replaced.");
        var updated = journal.UpdateAssistanceObservation(session.Id, page.References, page.TargetId, page.Url, page.Title,
            page.ReferenceLabels, page.ActionCount);
        return Describe(updated, "Reconnected to the same browser interaction");
    }

    private string ChangeOwner(string owner)
    {
        var session = RequireSession();
        var updated = journal.SetAssistanceOwner(session.Id, owner);
        return Describe(updated, owner switch
        {
            "user" => "User takeover active; browser input paused",
            "screen-lock" => "Screen lock observed; browser input paused",
            _ => "Browser control returned to the run"
        });
    }

    private string Stop()
    {
        var session = RequireSession();
        _ = journal.CloseAssistanceSession(session.Id);
        DisposeProcess();
        return $"Stopped browser assistance for interaction {session.Id:D}. The browser target remains open for the user.";
    }

    private AssistanceSession RequireSession() => journal.ActiveAssistanceSession() ??
        throw new InvalidOperationException("No active browser assistance session. Use /assist start <local-url>.");

    private object ScopeArguments(AssistanceSession session, object? extra = null)
    {
        var values = new JsonObject
        {
            ["urlScope"] = session.Scope,
            ["transferRoot"] = session.TransferRoot,
            ["targetId"] = session.TargetId,
            ["allowedSendOrigins"] = JsonSerializer.SerializeToNode(session.AllowedSendOrigins ?? [])
        };
        if (extra != null)
        {
            var extraJson = JsonSerializer.SerializeToNode(extra) as JsonObject;
            if (extraJson != null)
                foreach (var (name, value) in extraJson) values[name] = value?.DeepClone();
        }
        return values;
    }

    private async Task<JsonObject> CallAsync(string method, object arguments, CancellationToken cancellationToken)
    {
        if (debuggerEndpoint == null) throw new InvalidOperationException("The local browser adapter is not configured.");
        process ??= CreateProcess();
        JsonObject response;
        try
        {
            response = await process.CallAsync(method, arguments, cancellationToken) as JsonObject ??
                throw new InvalidDataException("The browser adapter returned an invalid result object.");
        }
        catch
        {
            DisposeProcess();
            throw;
        }
        if (response["denied"]?.GetValue<bool>() == true)
            throw new InvalidOperationException(response["message"]?.GetValue<string>() ?? "The browser action was refused.");
        return response;
    }

    private ExtensionProcess CreateProcess()
    {
        var executable = Environment.ProcessPath ?? throw new IOException("The coordinator executable path is unavailable.");
        var arguments = new List<string>();
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            arguments.Add(Assembly.GetEntryAssembly()?.Location ?? throw new IOException("The coordinator assembly path is unavailable."));
        arguments.Add("f10-browser-host");
        arguments.Add(debuggerEndpoint!);
        arguments.Add(eventLog);
        return new ExtensionProcess("f10-browser-assist", executable, arguments, directory, TimeSpan.FromSeconds(20));
    }

    private Reply Save(Command command, string message, string activity)
    {
        var reply = new Reply(message, journal.Snapshot(), Artifacts: latestArtifact == null ? null : [latestArtifact],
            Assistance: journal.AssistanceSessions());
        return journal.SaveExtensionReceipt(command.Id, reply, "browser assistance · " + activity);
    }

    private static string Describe(AssistanceSession session, string heading) =>
        $"{heading}: interaction {session.Id:D} · {(session.Paused ? "paused" : "active")} · owner {OwnerName(session)} · generation {session.Generation}" +
        (session.Title == null ? "" : $" · {session.Title}") +
        (session.Url == null ? "" : $" · {SafeUrl(session.Url)}") +
        (session.UiActionCount is { } actionCount ? $" · UI inputs {actionCount}" : "") +
        (session.KnownReferences.Length == 0 ? " · no accessibility targets" : " · " + string.Join("; ", session.KnownReferences.Take(8)
            .Select((reference, index) => $"{reference} ({session.ReferenceLabels?.ElementAtOrDefault(index) ?? "accessible target"})")));

    private static string OwnerName(AssistanceSession session) => session.Owner switch
    {
        "user" => "user",
        "screen-lock" => "screen lock",
        _ => "run"
    };

    private static Observation ReadObservation(JsonObject node)
    {
        var targets = node["references"]?.Deserialize<AssistanceTargetReference[]>(JsonOptions) ?? [];
        return new(
            node["targetId"]?.GetValue<string>() ?? throw new InvalidDataException("The browser did not return a target ID."),
            node["url"]?.GetValue<string>() ?? throw new InvalidDataException("The browser did not return a page URL."),
            node["title"]?.GetValue<string>() ?? "",
            targets.Select(item => item.Reference).ToArray(),
            targets.Select(item => $"{item.Role}: {item.Name}").ToArray(),
            node["actionCount"]?.GetValue<int>() ?? 0);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
        { PropertyNameCaseInsensitive = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private static Uri RequireLoopbackUrl(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp || !uri.IsLoopback)
            throw new InvalidOperationException("Browser assistance is scoped to local loopback HTTP targets.");
        return uri;
    }

    private static string UrlScope(Uri url)
    {
        var path = url.AbsolutePath;
        if (!path.EndsWith("/", StringComparison.Ordinal))
            path = path[..(path.LastIndexOf('/') + 1)];
        return new UriBuilder(url) { Path = path, Query = "", Fragment = "" }.Uri.AbsoluteUri + "*";
    }

    private static void EnsureWithinUrlScope(Uri url, string scopeText)
    {
        var scope = new Uri(scopeText.Replace("*", "", StringComparison.Ordinal));
        if (!string.Equals(url.GetLeftPart(UriPartial.Authority), scope.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase) ||
            !url.AbsolutePath.StartsWith(scope.AbsolutePath, StringComparison.Ordinal))
            throw new InvalidOperationException("Navigation refused: the destination is outside the session's explicit browser scope.");
    }

    private string EnsureLocalScopePath(string path)
    {
        if (!Path.IsPathFullyQualified(path)) throw new InvalidOperationException("Transfer scope must be an absolute local folder.");
        var root = Path.GetFullPath(Path.Combine(directory, "assistance"));
        var full = Path.GetFullPath(path);
        if (!full.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Transfer folders must stay under this disposable run's assistance directory.");
        return full;
    }

    private static string? ValidateDebuggerEndpoint(string? endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint)) return null;
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp || !uri.IsLoopback)
            throw new ArgumentException("The DevTools endpoint must be an HTTP loopback URL.", nameof(endpoint));
        return uri.AbsoluteUri.TrimEnd('/');
    }

    private static string StripQuery(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)) return value;
        return new UriBuilder(uri) { Query = "", Fragment = "" }.Uri.AbsoluteUri;
    }

    private static string SafeUrl(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)) return "local target";
        return new UriBuilder(uri) { Query = "", Fragment = "" }.Uri.AbsoluteUri;
    }

    private void DisposeProcess()
    {
        process?.Dispose();
        process = null;
    }

    public void Dispose()
    {
        DisposeProcess();
        controlGate.Dispose();
    }

    private sealed record AssistanceTargetReference(string Reference, string Role, string Name);
    private sealed record Observation(string TargetId, string Url, string Title, string[] References, string[] ReferenceLabels,
        int ActionCount);

    private static readonly string Usage = "Use /assist start <local-url> [--transfer-root <local-folder>] [--send-origin <loopback-origin>], /assist observe|navigate|click|upload|download|send|capture|takeover|release|reconnect|status|stop.";

    private static List<string> SplitArguments(string text)
    {
        var values = new List<string>();
        var current = new StringBuilder();
        var quote = '\0';
        foreach (var character in text)
        {
            if (quote != '\0')
            {
                if (character == quote) quote = '\0';
                else current.Append(character);
                continue;
            }
            if (character is '\'' or '"') { quote = character; continue; }
            if (char.IsWhiteSpace(character))
            {
                if (current.Length > 0) { values.Add(current.ToString()); current.Clear(); }
                continue;
            }
            current.Append(character);
        }
        if (quote != '\0') throw new InvalidOperationException("The browser command has an unclosed quote.");
        if (current.Length > 0) values.Add(current.ToString());
        return values;
    }
}
