using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Harness.Core;

namespace Harness.Infrastructure;

/// <summary>A provider connection served by an extension process. It never holds a credential.</summary>
public sealed class ExtensionModelConnection(string id, ExtensionProcess process) : IBoundedModelConnection
{
    private const int DefaultMaxOutputTokens = 4096;
    private sealed record ListedModel(string Id, string DisplayName, long? ContextWindow, long? MaxOutputTokens);
    private readonly ConcurrentDictionary<string, int> advertisedOutputLimits = new(StringComparer.Ordinal);

    public string Id => id;

    public async Task<ModelPage> ListAsync(string? cursor, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (cursor != null) return new([], null);
        var models = (await process.CallAsync("provider.list", new { connectionId = id }, cancellationToken))["models"]
            ?.Deserialize<List<ListedModel>>(ExtensionWire.Json) ?? [];
        if (models.Count == 0) throw new InvalidDataException($"Extension provider '{id}' advertised no models.");
        foreach (var model in models)
        {
            if (model.MaxOutputTokens is > 0 and <= int.MaxValue)
                advertisedOutputLimits[model.Id] = (int)model.MaxOutputTokens.Value;
            else
                advertisedOutputLimits.TryRemove(model.Id, out _);
        }
        return new(models.Select(model => new ModelEntry(new ModelRoute(id, model.Id), model.DisplayName,
            model.ContextWindow, model.MaxOutputTokens)).ToArray(), null);
    }

    public Task<ModelTurn> TurnAsync(string modelId, string input, CancellationToken cancellationToken)
    {
        var maxOutputTokens = advertisedOutputLimits.TryGetValue(modelId, out var advertised)
            ? advertised
            : DefaultMaxOutputTokens;
        return TurnBoundedAsync(modelId, input, maxOutputTokens, cancellationToken);
    }

    public async Task<ModelTurn> TurnBoundedAsync(string modelId, string input, int maxOutputTokens, CancellationToken cancellationToken)
    {
        if (maxOutputTokens <= 0) throw new ArgumentOutOfRangeException(nameof(maxOutputTokens));
        var turn = await process.CallAsync("provider.turn", new { modelId, input, maxOutputTokens }, cancellationToken);
        return new(turn["text"]?.GetValue<string>() ?? "", turn["requestId"]?.GetValue<string>() ?? Guid.NewGuid().ToString("N"));
    }
}

internal sealed class ExtensionProviderFactory(string extensionId, Func<ExtensionProcess> connect) : IProviderFactory
{
    public string Id => extensionId;
    public IReadOnlyList<string> RequiredPrivileges => [];

    public IModelConnection Create(ProviderConnection configuration, ProviderFactoryContext context) =>
        new ExtensionModelConnection(configuration.Id, connect());
}

/// <summary>What an external manifest asks for before anything is registered.</summary>
public sealed record ExtensionImportPreview(ExtensionManifest Manifest, IReadOnlyList<string> UnsupportedFields,
    IReadOnlyList<string> RedactedKeys);

/// <summary>
/// Explicit adapter for MCP server configuration files. Each stdio server becomes one disabled tool contribution
/// with a privilege preview. It stays disabled until coordinator tool dispatch uses the action and approval boundary.
/// Fields the harness cannot honor are reported, and environment values are never copied into the preview or journal.
/// </summary>
public static class ExtensionImport
{
    private static readonly string[] Honored = ["command", "args", "env", "type"];

    public static IReadOnlyList<ExtensionImportPreview> FromMcpConfiguration(string json, string sourceName)
    {
        JsonObject servers;
        try
        {
            servers = JsonNode.Parse(json)?["mcpServers"] as JsonObject ??
                throw new JsonException("The file has no 'mcpServers' object.");
        }
        catch (JsonException error)
        {
            throw new InvalidDataException($"'{sourceName}' is not MCP server configuration: {error.Message}", error);
        }
        var previews = new List<ExtensionImportPreview>();
        foreach (var (name, value) in servers)
        {
            var server = value as JsonObject ?? throw new InvalidDataException($"MCP server '{name}' is not an object.");
            var command = server["command"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(command))
                throw new InvalidDataException($"MCP server '{name}' has no command. Remote and in-process servers are not supported.");
            var id = new StringBuilder();
            foreach (var character in name)
                id.Append(char.IsAsciiLetterOrDigit(character) || character is '-' or '_' ? character : '-');
            var environment = server["env"] as JsonObject;
            var privileges = new List<string> { ExtensionPrivileges.Process };
            if (environment is { Count: > 0 }) privileges.Add(ExtensionPrivileges.Credentials);
            var redacted = environment?.Select(item => item.Key).Order(StringComparer.Ordinal).ToArray() ?? [];
            List<string> unsupported = [.. server.Select(item => item.Key).Where(key => !Honored.Contains(key, StringComparer.Ordinal))
                .Order(StringComparer.Ordinal)];
            if (server["type"] is { } type && type.GetValue<string>() != "stdio")
                unsupported.Add("type=" + type.GetValue<string>());
            var manifest = new ExtensionManifest(id.ToString(), "1.0.0", ExtensionContract.HostApiVersion,
                [new(id + ".tools", ExtensionContributionKind.Tool, $"MCP server {name}")], privileges,
                command, server["args"]?.Deserialize<string[]>(ExtensionWire.Json) ?? [],
                new Dictionary<string, string> { ["source"] = "mcp", ["server"] = name });
            previews.Add(new(manifest, unsupported, redacted));
        }
        if (previews.Count == 0) throw new InvalidDataException($"'{sourceName}' declares no MCP servers.");
        return previews;
    }
}

/// <summary>
/// Coordinator-side extensions: loads manifests, registers their providers and commands, keeps registry state in
/// the journal, and exposes the /extension commands. Policy, receipts, event order and secrets stay with the coordinator.
/// </summary>
public sealed class ExtensionRuntime : IDisposable
{
    private static readonly HashSet<ExtensionContributionKind> SupportedKinds =
        [ExtensionContributionKind.Provider, ExtensionContributionKind.Tool, ExtensionContributionKind.Command,
            ExtensionContributionKind.Skill, ExtensionContributionKind.Hook];
    private readonly FixtureJournal journal;
    private readonly ProviderFactories factories;
    private readonly string extensionDirectory;
    private readonly TimeSpan timeout;
    private readonly Dictionary<string, ExtensionProcess> processes = new(StringComparer.Ordinal);
    private string loadStatus = "";
    private ExtensionRegistry registry;

    private bool disposed;

    public ExtensionRuntime(FixtureJournal journal, ProviderFactories factories, string extensionDirectory, TimeSpan? timeout = null)
    {
        this.journal = journal;
        this.factories = factories;
        this.extensionDirectory = extensionDirectory;
        this.timeout = timeout ?? TimeSpan.FromSeconds(15);
        registry = new ExtensionRegistry(journal.Extensions());
    }

    public static readonly JsonSerializerOptions ManifestJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true
    };

    public static IReadOnlyList<ExtensionContributionKind> UnsupportedContributions(ExtensionManifest manifest) =>
        manifest.Contributions.Where(item => !SupportedKinds.Contains(item.Kind) ||
                item.Kind == ExtensionContributionKind.Tool && !HasToolDescriptor(item))
            .Select(item => item.Kind).Distinct().Order().ToArray();

    private static bool HasToolDescriptor(ExtensionContribution contribution) =>
        ModelToolProtocol.IsValidName(contribution.ToolName) &&
        contribution.ToolSchema is { ValueKind: JsonValueKind.Object } &&
        !string.IsNullOrWhiteSpace(contribution.Description);

    public static ExtensionManifest ReadManifest(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var manifest = JsonSerializer.Deserialize<ExtensionManifest>(File.ReadAllText(path), ManifestJson) ??
            throw new InvalidDataException($"'{path}' is empty.");
        return manifest with
        {
            Contributions = [.. manifest.Contributions ?? []],
            RequiredPrivileges = manifest.RequiredPrivileges == null ? null : [.. manifest.RequiredPrivileges],
            Arguments = manifest.Arguments == null ? null : [.. manifest.Arguments],
            Executable = ResolveExecutable(manifest.Executable, directory)
        };
    }

    public static string? ResolveExecutable(string? executable, string directory) =>
        executable == null ? null : Path.IsPathFullyQualified(executable) || executable.Contains(Path.DirectorySeparatorChar)
            ? Path.GetFullPath(executable, directory) : executable;

    /// <summary>Installs every manifest found under the extension directory and reconciles it with saved registry state.</summary>
    public async Task LoadAsync(Action<string>? report = null)
    {
        var notes = new List<string>();
        foreach (var path in Directory.Exists(extensionDirectory)
                     ? Directory.EnumerateDirectories(extensionDirectory).Select(dir => Path.Combine(dir, "manifest.json"))
                         .Where(File.Exists).Order(StringComparer.Ordinal).ToArray() : [])
        {
            ExtensionManifest manifest;
            try { manifest = ReadManifest(path); }
            catch (Exception error) when (error is JsonException or InvalidDataException or IOException)
            {
                notes.Add($"{Path.GetFileName(Path.GetDirectoryName(path))} rejected: {error.Message}");
                continue;
            }
            manifest = manifest with { Arguments = manifest.Arguments?.Select(argument => argument.Replace("{extensionDirectory}",
                Path.GetDirectoryName(path)!, StringComparison.Ordinal)).ToArray() };
            var existing = registry.Manifest(manifest.Id);
            var unchanged = existing != null && existing.Version == manifest.Version;
            var result = unchanged ? new ExtensionRegistration(true, null) : existing == null
                ? registry.Register(manifest) : registry.Upgrade(manifest);
            if (result.Accepted) RegisterContributions(manifest);
            else if (existing != null) RegisterContributions(existing);
            notes.Add(result.Accepted ? $"{manifest.Id} {manifest.Version} installed" : $"{manifest.Id} rejected: {result.Message}");
        }
        foreach (var saved in registry.Snapshot())
        {
            var unsupported = UnsupportedContributions(saved.Manifest);
            if (saved.Enabled && unsupported.Count > 0)
            {
                registry.SetEnabled(saved.Manifest.Id, false);
                notes.Add($"{saved.Manifest.Id} disabled: coordinator does not dispatch {string.Join(", ", unsupported)} contributions yet");
            }
            RegisterContributions(registry.Manifest(saved.Manifest.Id)!);
        }
        AnnounceCommands();
        loadStatus = string.Join("; ", notes);
        if (loadStatus.Length > 0) report?.Invoke(loadStatus);
        Save(null, loadStatus);
        await Task.CompletedTask;
    }

    private void RegisterContributions(ExtensionManifest manifest)
    {
        if (manifest.Contributions.Any(item => item.Kind == ExtensionContributionKind.Provider) &&
            !factories.Contains(manifest.Id))
            factories.Register(new ExtensionProviderFactory(manifest.Id, () => ProcessFor(manifest.Id)));
    }

    private void AnnounceCommands() => journal.SetExtensionCommands(registry.Active(ExtensionContributionKind.Command));

    public ExtensionRegistry Registry => registry;

    /// <summary>Returns only callable tool schemas from extensions enabled and version-pinned for this run.</summary>
    public ModelToolDefinition[] ToolDefinitionsForRun(Guid runId)
    {
        var run = journal.Snapshot();
        if (run == null || run.Id != runId || run.Steps >= 20 ||
            run.Lifecycle is not (RunLifecycle.Running or RunLifecycle.Paused))
            throw new InvalidOperationException("Tool definitions require the selected active run.");
        var pins = journal.PinnedExtensions(runId);
        var definitions = registry.Snapshot().Where(record => record.Enabled &&
                pins.TryGetValue(record.Manifest.Id, out var pinned) && pinned == Version.Parse(record.Manifest.Version))
            .SelectMany(record => record.Manifest.Contributions.Where(item => item.Kind == ExtensionContributionKind.Tool &&
                    HasToolDescriptor(item))
                .Select(item => new ModelToolDefinition(item.ToolName!, item.Description!, item.ToolSchema!.Value.Clone())))
            .OrderBy(item => item.Name, StringComparer.Ordinal).ToArray();
        if (definitions.Length > 0) _ = ModelToolProtocol.DefinitionBytes(definitions);
        return definitions;
    }

    /// <summary>
    /// Binds a successful model response to the tool definitions and extension versions pinned for its run,
    /// then persists every intent as a pending approval in one journal update. This does not dispatch a tool.
    /// </summary>
    public ToolAction[] RecordModelToolCalls(Guid attemptId)
    {
        var attempt = journal.FindAttempt(attemptId) ?? throw new InvalidOperationException("Unknown model attempt.");
        var run = journal.Snapshot();
        if (run == null || run.Id != attempt.RunId || run.Steps >= 20 ||
            run.Lifecycle is not (RunLifecycle.Running or RunLifecycle.Paused) ||
            attempt.Outcome != AttemptOutcome.Succeeded)
            throw new InvalidOperationException("Tool intents require the successful current attempt of an active run.");
        var calls = attempt.ToolCalls ?? [];
        if (calls.Length == 0) return [];
        ModelToolProtocol.ValidateCalls(calls);
        var offered = attempt.ToolDefinitions ?? [];
        if (offered.Length == 0)
            throw new InvalidOperationException("The model returned tool calls when no tools were offered.");

        var pins = journal.PinnedExtensions(run.Id);
        var available = registry.Snapshot().Where(record => record.Enabled &&
                pins.TryGetValue(record.Manifest.Id, out var pinned) && pinned == Version.Parse(record.Manifest.Version))
            .SelectMany(record => record.Manifest.Contributions.Where(item => item.Kind == ExtensionContributionKind.Tool &&
                    HasToolDescriptor(item))
                .Select(item => (Record: record, Contribution: item)))
            .ToArray();
        var bindings = new List<ExtensionToolIntentBinding>(calls.Length);
        foreach (var call in calls)
        {
            var definition = offered.SingleOrDefault(item => item.Name == call.Name);
            if (definition == null)
                throw new InvalidOperationException($"Model returned unoffered tool '{call.Name}'.");
            var matches = available.Where(item => item.Contribution.ToolName == call.Name).ToArray();
            if (matches.Length != 1)
            {
                var registered = registry.Snapshot().SelectMany(record => record.Manifest.Contributions
                    .Where(item => item.Kind == ExtensionContributionKind.Tool && item.ToolName == call.Name)
                    .Select(item => (Record: record, Contribution: item))).ToArray();
                if (registered.Any(item => !item.Record.Enabled))
                    throw new InvalidOperationException($"Tool extension '{registered.First(item => !item.Record.Enabled).Record.Manifest.Id}' is disabled.");
                throw new InvalidOperationException($"Tool '{call.Name}' is not owned by one enabled, run-pinned registered extension contribution.");
            }
            var match = matches[0];
            var contribution = match.Contribution;
            if (definition.Description != contribution.Description ||
                definition.Parameters.GetRawText() != contribution.ToolSchema!.Value.GetRawText())
                throw new InvalidOperationException($"The registered schema for tool '{call.Name}' changed after the model request.");
            bindings.Add(new(match.Record.Manifest.Id, match.Record.Manifest.Version, contribution.Id, call.Name, call));
        }
        return journal.StageExtensionToolCalls(attemptId, bindings);
    }

    /// <summary>
    /// Dispatches one approved extension tool intent to its pinned extension exactly once over
    /// HarnessExtension/1 and records its durable result or error. An already-resolved action replays
    /// its recorded outcome without another call; a failed dispatch leaves the action retryable.
    /// </summary>
    public async Task<ToolAction> ResolveToolActionAsync(Guid actionId, CancellationToken cancellationToken = default)
    {
        var action = journal.FindAction(actionId) ?? throw new InvalidOperationException("Unknown tool action.");
        if (action.ToolCallId == null)
            throw new InvalidOperationException("Only extension tool intents dispatch to their extension.");
        if (action.Approval == ApprovalDecision.Pending)
            throw new InvalidOperationException("The tool action awaits an explicit approval.");
        if (action.Approval != ApprovalDecision.Allowed)
            throw new InvalidOperationException("The tool action was denied; its refusal is its resolution.");
        if (action.ToolResultJson != null || action.ToolError != null) return action;
        var arguments = System.Text.Json.JsonDocument.Parse(action.ArgumentsJson ?? "{}").RootElement.Clone();
        var response = await ProcessFor(action.ExtensionId!).CallAsync("tool.invoke",
            new { contributionId = action.ContributionId, callId = action.ToolCallId, name = action.ToolName, arguments },
            cancellationToken);
        string? resultJson = null;
        string? toolError = null;
        if (response["error"] is { } error) toolError = error.ToJsonString();
        else if (response["result"] is { } result) resultJson = result.ToJsonString();
        else resultJson = response.ToJsonString();
        return journal.RecordToolActionResult(actionId, resultJson, toolError);
    }

    /// <summary>Resolves the script's next step against the enabled, run-pinned registry and stages it
    /// through the same durable journal boundary as a model tool intent.</summary>
    public ToolAction StageNextToolScriptStep(Guid scriptId)
    {
        var script = journal.ToolScripts().SingleOrDefault(item => item.Id == scriptId) ??
            throw new InvalidOperationException("Unknown tool script.");
        var run = journal.Snapshot() ?? throw new InvalidOperationException("No coding run.");
        if (run.Id != script.RunId || script.Status != "running")
            throw new InvalidOperationException("Only a running script's next step can stage.");
        var stepIndex = script.CompletedSteps;
        var pins = journal.PinnedExtensions(run.Id);
        var matches = registry.Snapshot().Where(record => record.Enabled &&
                pins.TryGetValue(record.Manifest.Id, out var pinned) && pinned == Version.Parse(record.Manifest.Version))
            .SelectMany(record => record.Manifest.Contributions.Where(item => item.Kind == ExtensionContributionKind.Tool &&
                    HasToolDescriptor(item))
                .Select(item => (Record: record, Contribution: item)))
            .Where(item => item.Contribution.ToolName == script.Steps[stepIndex].ToolName).ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException(
                $"Tool '{script.Steps[stepIndex].ToolName}' is not owned by one enabled, run-pinned registered extension contribution.");
        var match = matches[0];
        var call = new ModelToolCall(FixtureJournal.ToolScriptCallId(scriptId, stepIndex),
            script.Steps[stepIndex].ToolName, script.Steps[stepIndex].ArgumentsJson);
        return journal.StageToolScriptStep(scriptId, new ExtensionToolIntentBinding(
            match.Record.Manifest.Id, match.Record.Manifest.Version, match.Contribution.Id, call.Name, call));
    }

    /// <summary>Advances a script one step: a pending step pauses for the same explicit approval an
    /// individual call needs, a denied step refuses the script without dispatching, and an approved
    /// step dispatches through the same exactly-once resolution before the script advances.</summary>
    public async Task<ToolAction> AdvanceToolScriptOnceAsync(Guid scriptId, CancellationToken cancellationToken = default)
    {
        var action = StageNextToolScriptStep(scriptId);
        if (action.Approval == ApprovalDecision.Pending) return action;
        if (action.Approval != ApprovalDecision.Allowed)
        {
            journal.FinishToolScript(scriptId, "refused",
                $"step {action.ToolCallId} was denied; its refusal is its resolution");
            return action;
        }
        var resolved = await ResolveToolActionAsync(action.Id, cancellationToken);
        journal.AdvanceToolScript(scriptId);
        return resolved;
    }

    /// <summary>Runs a bounded tool script to completion, pausing when a step awaits an explicit approval.
    /// Cancellation between steps marks the script cancelled with its completed steps durable.</summary>
    public async Task<ToolScriptRun> RunToolScriptAsync(Guid scriptId, CancellationToken cancellationToken = default)
    {
        try
        {
            while (true)
            {
                var script = journal.ToolScripts().SingleOrDefault(item => item.Id == scriptId) ??
                    throw new InvalidOperationException("Unknown tool script.");
                if (script.Status != "running") return script;
                cancellationToken.ThrowIfCancellationRequested();
                var action = await AdvanceToolScriptOnceAsync(scriptId, cancellationToken);
                script = journal.ToolScripts().SingleOrDefault(item => item.Id == scriptId) ??
                    throw new InvalidOperationException("Unknown tool script.");
                if (action.Approval == ApprovalDecision.Pending || script.Status != "running") return script;
            }
        }
        catch (OperationCanceledException)
        {
            journal.FinishToolScript(scriptId, "cancelled",
                "cancelled between steps; completed steps stay durable");
            throw;
        }
    }

    public ExtensionProcess ProcessFor(string id)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var status = registry.Status(id);
        var manifest = registry.Manifest(id);
        if (status == null || manifest == null) throw new IOException($"Extension '{id}' is not installed.");
        if (status.State != ExtensionState.Active)
            throw new IOException($"Extension '{id}' is disabled. Use /extension enable {id} to restore its contributions.");
        if (manifest.Executable == null) throw new IOException($"Extension '{id}' declares no executable.");
        if (journal.Snapshot() is { Lifecycle: RunLifecycle.Running or RunLifecycle.Paused } run)
        {
            var pinned = journal.PinExtensions(run.Id);
            if (!pinned.TryGetValue(id, out var version))
                throw new IOException($"Extension '{id}' was not enabled when run {run.Id:D} started; its calls are held until the next run.");
            var current = Version.Parse(manifest.Version);
            if (version != current)
                throw new IOException($"Run {run.Id:D} pinned extension '{id}' at {version}, but the installed version is {current}. " +
                    "Its provider, tool, command, skill and hook calls are held because the pinned extension version is not installed.");
        }
        lock (processes)
        {
            if (processes.TryGetValue(id, out var running))
            {
                if (running.IsRunning) return running;
                running.Dispose();
            }
            var directory = Path.Combine(extensionDirectory, id);
            return processes[id] = new ExtensionProcess(id, manifest.Executable, manifest.Arguments ?? [],
                Directory.Exists(directory) ? directory : null, timeout);
        }
    }

    public IReadOnlyList<ExtensionContribution> Commands => registry.Active(ExtensionContributionKind.Command);

    /// <summary>Runs a command contributed by an enabled extension. Returns null when no extension owns the text.</summary>
    public async Task<Reply?> TryExecuteCommandAsync(Command command, CancellationToken cancellationToken)
    {
        if (journal.FindReceipt(command.Id) is { } replay) return replay;
        var name = command.Text.TrimStart().Split(' ', 2)[0];
        var contribution = Commands.FirstOrDefault(item => "/" + item.Name == name);
        if (contribution == null) return null;
        var owner = registry.Snapshot().Single(record => record.Manifest.Contributions.Contains(contribution)).Manifest.Id;
        string message;
        try
        {
            var arguments = command.Text.Trim()[name.Length..].Trim();
            message = (await ProcessFor(owner).CallAsync("command.execute", new { contributionId = contribution.Id,
                text = arguments }, cancellationToken))["message"]?.GetValue<string>() ??
                throw new InvalidDataException("The extension returned no message.");
        }
        catch (Exception error) when (error is ExtensionProcessException or IOException or InvalidDataException or JsonException)
        {
            message = $"{error.Message} The run is unaffected. Use /extension disable {owner} to stop using it, or repair the extension.";
        }
        return journal.SaveExtensionReceipt(command.Id, new(message, journal.Snapshot()),
            $"{owner} {contribution.Name} · {(message.Contains("The run is unaffected.", StringComparison.Ordinal) ? "failed" : "completed")}");
    }

    /// <summary>Runs trusted hooks for an event. An untrusted hook is skipped; a failing hook is recorded and isolated.</summary>
    public async Task RunHooksAsync(string eventName, FixtureRun? run, CancellationToken cancellationToken)
    {
        foreach (var hook in registry.Active(ExtensionContributionKind.Hook))
        {
            var owner = registry.Snapshot().Single(record => record.Manifest.Contributions.Contains(hook)).Manifest.Id;
            if (run != null && !journal.TryClaimExtensionHook(run.Id, owner, hook.Id, eventName)) continue;
            try
            {
                await ProcessFor(owner).CallAsync("hook.run", new { contributionId = hook.Id, eventName, runId = run?.Id,
                    goal = run?.Goal, lifecycle = run?.Lifecycle.ToString() }, cancellationToken);
            }
            catch (Exception error) when (error is ExtensionProcessException or IOException or InvalidOperationException)
            {
                journal.NoteExtension($"Extension hook {hook.Name} failed for {eventName}: {error.Message}");
            }
        }
    }

    public async Task<Reply> ExecuteAsync(Command command, CancellationToken cancellationToken)
    {
        if (journal.FindReceipt(command.Id) is { } replay) return replay;
        var run = journal.Snapshot();
        if (TryParseImportPath(command.Text, out var importPath))
            return importPath == null
                ? journal.SaveExtensionReceipt(command.Id, new("Use /extension import <mcp-config.json>.", run), null)
                : await ImportAsync(command, run, importPath, cancellationToken);
        var parts = command.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string usage = "Use /extension list, /extension skills, /extension skill load <contribution-id>, " +
            "/extension enable|disable|trust|untrust <id>, /extension deny <id> <privilege>, " +
            "/extension import <mcp-config.json>, or /extension changes.";
        if (parts.Length is < 2 or > 4) return journal.SaveExtensionReceipt(command.Id, new(usage, run), null);
        var id = parts.Length >= 3 ? parts[2] : parts[1];
        var target = registry.Status(id);
        switch (parts[1])
        {
            case "list":
                return journal.SaveExtensionReceipt(command.Id, new(List(run), run), null);
            case "skills" when parts.Length == 2:
                return journal.SaveExtensionReceipt(command.Id, new(ListSkills(), run), null);
            case "skill" when parts.Length == 4 && parts[2] == "load":
                return await LoadSkillAsync(command, parts[3], run, cancellationToken);
            case "changes":
                return journal.SaveExtensionReceipt(command.Id, new(Changes(run), run), null);
            case "enable" or "disable" or "trust" or "untrust" when target != null && parts.Length == 3:
                if (parts[1] == "enable" && UnsupportedContributions(registry.Manifest(id)!) is { Count: > 0 } unsupported)
                    return journal.SaveExtensionReceipt(command.Id, new(
                        $"Extension {id} cannot be enabled: coordinator does not dispatch {string.Join(", ", unsupported)} contributions yet.", run), null);
                if (parts[1] is "enable" or "disable") registry.SetEnabled(id, parts[1] == "enable");
                else registry.SetTrust(id, parts[1] == "trust");
                AnnounceCommands();
                if (parts[1] == "disable") Stop(id);
                Save(command.Id, $"{id} {parts[1]}");
                return journal.SaveExtensionReceipt(command.Id, new(List(run), run), $"{id} {parts[1]}");
            case "deny" when parts.Length == 4 && target != null:
                var privilege = parts[3];
                var denied = registry.DenyPrivilege(id, privilege);
                Save(command.Id, denied.Accepted ? $"{id} denied {privilege}" : $"deny {id} {privilege} refused");
                return journal.SaveExtensionReceipt(command.Id, new((denied.Accepted
                    ? $"Extension {id} no longer holds the '{privilege}' privilege." : $"The privilege was not withdrawn: {denied.Message}") +
                    Environment.NewLine + List(run), run), denied.Accepted ? $"{id} denied {privilege}" : null);
        }
        return journal.SaveExtensionReceipt(command.Id, new(usage, run), null);
    }

    private string ListSkills()
    {
        var skills = registry.Snapshot().SelectMany(record => record.Manifest.Contributions
                .Where(contribution => contribution.Kind == ExtensionContributionKind.Skill)
                .Select(contribution => (Record: record, Contribution: contribution)))
            .OrderBy(item => item.Contribution.Id, StringComparer.Ordinal).ToArray();
        return skills.Length == 0 ? "No extension skills installed." : string.Join(Environment.NewLine, skills.Select(item =>
            $"{item.Contribution.Id} · {item.Contribution.Name} · {item.Contribution.Description ?? "No description"} · " +
            $"{item.Record.Manifest.Id} {item.Record.Manifest.Version} · {(item.Record.Enabled ? "enabled" : "disabled")}"));
    }

    private async Task<Reply> LoadSkillAsync(Command command, string contributionId, FixtureRun? run,
        CancellationToken cancellationToken)
    {
        if (run is not { Lifecycle: RunLifecycle.Running or RunLifecycle.Paused } || run.Steps == 20)
            return journal.SaveExtensionReceipt(command.Id,
                new("Start or select an active, nonterminal run before loading an extension skill.", run), null);
        if (command.ExpectedRunId is { } expectedRunId && expectedRunId != run.Id)
            return journal.SaveExtensionReceipt(command.Id,
                new("The selected run changed. Reopen planning for the current run.", run), null);

        var owners = registry.Snapshot().Where(record => record.Manifest.Contributions.Any(contribution =>
                contribution.Kind == ExtensionContributionKind.Skill && contribution.Id == contributionId))
            .ToArray();
        if (owners.Length != 1)
            return journal.SaveExtensionReceipt(command.Id,
                new($"No extension skill named '{contributionId}' is installed. Use /extension skills to list skills.", run), null);
        var owner = owners[0].Manifest.Id;
        var contribution = owners[0].Manifest.Contributions.Single(item => item.Id == contributionId &&
            item.Kind == ExtensionContributionKind.Skill);
        try
        {
            var response = await ProcessFor(owner).CallAsync("skill.read", new { contributionId }, cancellationToken);
            var markdown = response["markdown"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(markdown))
                throw new InvalidDataException("the selected contribution returned no Markdown skill body");
            var load = command with
            {
                Text = "",
                LoadPlanningSkill = new PlanningSkillSelection(run.Id, contribution.Name, markdown),
                ExpectedRunId = command.ExpectedRunId ?? run.Id
            };
            var reply = journal.Execute(load);
            return reply.Message.StartsWith("The selected run changed.", StringComparison.Ordinal)
                ? journal.SaveExtensionReceipt(command.Id, reply, $"{contributionId} load held because the selected run changed")
                : reply;
        }
        catch (Exception error) when (error is ExtensionProcessException or IOException or InvalidDataException or
            JsonException or InvalidOperationException)
        {
            return journal.SaveExtensionReceipt(command.Id,
                new($"Could not load skill '{contributionId}' from extension '{owner}': {error.Message}. The run is unaffected.",
                    journal.Snapshot()), $"{contributionId} skill load failed");
        }
    }

    private static bool TryParseImportPath(string commandText, out string? path)
    {
        const string prefix = "/extension import";
        var text = commandText.Trim();
        path = null;
        if (!text.StartsWith(prefix, StringComparison.Ordinal) ||
            text.Length > prefix.Length && !char.IsWhiteSpace(text[prefix.Length])) return false;
        var argument = text[prefix.Length..].Trim();
        if (argument.Length == 0) return true;
        if (argument[0] != '"') { path = argument; return true; }
        var closing = argument.IndexOf('"', 1);
        if (closing < 0 || argument[(closing + 1)..].Trim().Length != 0) return true;
        path = argument[1..closing];
        return true;
    }

    private async Task<Reply> ImportAsync(Command command, FixtureRun? run, string path, CancellationToken cancellationToken)
    {
        IReadOnlyList<ExtensionImportPreview> previews;
        try { previews = ExtensionImport.FromMcpConfiguration(await File.ReadAllTextAsync(path, cancellationToken), path); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        { return journal.SaveExtensionReceipt(command.Id, new(error.Message, run), null); }
        var lines = new List<string>();
        foreach (var preview in previews)
        {
            var manifest = preview.Manifest;
            var registered = registry.Register(manifest with { Arguments = [.. manifest.Arguments ?? []] });
            if (!registered.Accepted) { lines.Add(registered.Message ?? "The extension was rejected."); continue; }
            registry.SetEnabled(manifest.Id, false);
            RegisterContributions(manifest);
            lines.Add($"{manifest.Id} imported disabled · privileges requested: {string.Join(", ", manifest.RequiredPrivileges ?? [])}" +
                (preview.UnsupportedFields.Count == 0 ? "" : $" · unsupported fields ignored: {string.Join(", ", preview.UnsupportedFields)}") +
                (preview.RedactedKeys.Count == 0 ? "" : $" · environment keys kept out of records: {string.Join(", ", preview.RedactedKeys)}") +
                $" · executable {manifest.Executable}" + $" · review, then use /extension enable {manifest.Id}");
        }
        AnnounceCommands();
        Save(command.Id, string.Join("; ", lines));
        return journal.SaveExtensionReceipt(command.Id, new(string.Join(Environment.NewLine, lines), run), "imported");
    }

    private string List(FixtureRun? run)
    {
        var records = registry.Snapshot();
        var lines = records.Select(record =>
        {
            var status = registry.Status(record.Manifest.Id)!;
            var path = record.Manifest.Executable;
            return $"{record.Manifest.Id} · {record.Manifest.Version} · {status.State} · {(record.Trusted ? "trusted" : "untrusted")}" +
                $" · privileges {(record.Manifest.RequiredPrivileges is { Count: > 0 } privileges ? string.Join(",", privileges) : "none")}" +
                $" · offers {string.Join(", ", record.Manifest.Contributions.Select(item => $"{item.Kind} {item.Name}"))}" +
                (record.Manifest.Contributions.Any(item => item.Kind == ExtensionContributionKind.Tool && HasToolDescriptor(item))
                    ? " · tools can be staged for approval; invocation is unavailable" : "") +
                (UnsupportedContributions(record.Manifest) is { Count: > 0 } unsupported
                    ? $" · unavailable: {string.Join(", ", unsupported)} contributions are not dispatched yet" : "") +
                (path == null ? "" : " · executable " + (Path.IsPathFullyQualified(path)
                    ? File.Exists(path) ? "found" : "not found at " + path : "resolved on PATH"));
        }).ToList();
        if (loadStatus.Length > 0) lines.Add("Load: " + loadStatus);
        lines.Add("Operations: list, skills, skill load <contribution-id>, enable, disable, trust, untrust, deny, import, changes.");
        var changes = Changes(run);
        if (changes.Length > 0) lines.Add(changes);
        return records.Count == 0 ? "No extensions installed." +
            (loadStatus.Length == 0 ? " " : " Load: " + loadStatus + " ") + lines[^1] : string.Join(Environment.NewLine, lines);
    }

    private string Changes(FixtureRun? run)
    {
        if (run == null) return "";
        var pinned = journal.PinExtensions(run.Id);
        var current = registry.Snapshot();
        var changes = ExtensionRegistry.Compare(pinned, current);
        var added = current.Where(record => record.Enabled && !pinned.ContainsKey(record.Manifest.Id)).ToArray();
        if (changes.Count == 0 && added.Length == 0) return "";
        var messages = changes.Select(change => change.Kind switch
        {
            ExtensionChangeKind.Disabled => $"{change.Id} {change.PinnedVersion} is now disabled: its provider turns, tools, commands and skills are unavailable until /extension enable {change.Id}.",
            ExtensionChangeKind.Removed => $"{change.Id} {change.PinnedVersion} was removed: its provider turns, tools, commands and skills are unavailable.",
            _ => $"{change.Id} moved from {change.PinnedVersion} to {change.CurrentVersion}; this run's calls are held because the pinned version is not installed."
        }).Concat(added.Select(record =>
            $"{record.Manifest.Id} {record.Manifest.Version} was enabled after this run started and is unavailable to this run."));
        return $"Run {run.Id:D} keeps its recorded extension configuration. " + string.Join(" ", messages);
    }

    private void Stop(string id)
    {
        lock (processes)
        {
            if (processes.Remove(id, out var process)) process.Dispose();
        }
    }

    private void Save(Guid? commandId, string? note)
    {
        if (note != null) journal.NoteExtension(note);
        journal.SaveExtensions(registry.Snapshot());
    }

    public void Dispose()
    {
        lock (processes)
        {
            if (disposed) return;
            disposed = true;
            foreach (var process in processes.Values) process.Dispose();
            processes.Clear();
        }
    }
}
