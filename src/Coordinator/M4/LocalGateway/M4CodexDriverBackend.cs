using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Harness.Core.M4.LocalGateway;

namespace Harness.Coordinator.M4.LocalGateway;

public sealed record M4BackendSession(string NativeSessionId, string? EffectiveModelId, string? SegmentId);

public sealed record M4BackendTurn(string NativeSessionId, string? NativeTurnId, string Outcome, bool IsUncertain = false);

public sealed record M4BackendEvent(
    string LocalThreadId,
    string NativeSessionId,
    string? NativeTurnId,
    string EventKind,
    string Summary,
    string? DecisionId = null,
    string? ApprovalKind = null,
    string? CompletionId = null);

public interface IM4InteractiveTurnBackend : IM4TurnBackend, IDisposable
{
    IReadOnlyList<M4LocalRouteCapability> Routes { get; }
    Task<string> CreateWorktreeAsync(string repositoryPath, string localThreadId, CancellationToken cancellationToken);
    Task RemoveWorktreeAsync(string repositoryPath, string worktreePath, CancellationToken cancellationToken);
    Task<M4BackendSession> StartSessionAsync(string localThreadId, string modelId, string worktreePath, CancellationToken cancellationToken);
    Task<M4BackendSession> ResumeSessionAsync(string localThreadId, string nativeSessionId, CancellationToken cancellationToken);
    Task<M4BackendTurn> StartTurnAsync(string localThreadId, string nativeSessionId, string commandId,
        string prompt, string modelId, CancellationToken cancellationToken);
    Task ResolveDecisionAsync(string localThreadId, string nativeSessionId, string decisionId, bool approved,
        CancellationToken cancellationToken);
    Task InterruptAsync(string localThreadId, string nativeSessionId, string nativeTurnId, CancellationToken cancellationToken);
    IAsyncEnumerable<M4BackendEvent> ReadEventsAsync(CancellationToken cancellationToken);
    Task<M4LocalChangeSet> ReadChangesAsync(string worktreePath, CancellationToken cancellationToken);
}

/// <summary>Unavailable Codex route that preserves the runtime discovery reason.</summary>
public sealed class M4UnavailableCodexTurnBackend : IM4TurnBackend
{
    private readonly string reasonCode;
    private readonly string reason;

    public M4UnavailableCodexTurnBackend(string reasonCode, string reason)
    {
        this.reasonCode = reasonCode;
        this.reason = reason;
    }

    public string HarnessInstanceId => "m4-unavailable";
    public string HarnessKind => "unavailable";
    public Harness.Core.M4.Contracts.M4HarnessKind BindingHarnessKind => Harness.Core.M4.Contracts.M4HarnessKind.Unavailable;
    public string DisplayName => "Unavailable";
    public string AccountAlias => "This device";
    public string ModelId => "unavailable";
    public string ModelDisplayName => "No model available";
    public IReadOnlyList<string> Capabilities => Array.Empty<string>();
    public bool IsAvailable => false;
    public string? UnavailableReasonCode => reasonCode;
    public string? UnavailableReason => reason;
    public string[] CreateChunks(string prompt) => throw new InvalidOperationException(reason);
    public Task WaitBeforeChunkAsync(int chunkIndex, CancellationToken cancellationToken) =>
        Task.FromException(new InvalidOperationException(reason));
    public string CompletionSummary(string prompt) => throw new InvalidOperationException(reason);
}

/// <summary>Node sidecar transport for the pinned T3 CodexDriver and its app-server wire.</summary>
public sealed class M4CodexDriverBackend : IM4InteractiveTurnBackend
{
    private const int MaximumDiffCharacters = 512_000;
    private const int MaximumChangedFiles = 200;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly Process process;
    private readonly StreamWriter input;
    private readonly object writeGate = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> pending = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> localByNativeSession = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> resolvedDecisions = new(StringComparer.Ordinal);
    private readonly Channel<M4BackendEvent> events = Channel.CreateUnbounded<M4BackendEvent>(new UnboundedChannelOptions
    {
        SingleReader = true,
        SingleWriter = false,
        AllowSynchronousContinuations = false,
    });
    private readonly string coordinatorDirectory;
    private readonly bool offlineTestTransport;
    private readonly string[] capabilities =
    ["start_session", "submit_turn", "stream_events", "approval_decision", "interrupt", "resume_session"];
    private M4LocalRouteModel[] models;
    private string? nativeAppVersion;
    private readonly string nodeRuntime;
    private readonly bool electronAsNode;
    private string? processFailure;
    private int disposed;

    public string HarnessInstanceId => "m4-codex-native";
    public string HarnessKind => "codex";
    public Harness.Core.M4.Contracts.M4HarnessKind BindingHarnessKind => Harness.Core.M4.Contracts.M4HarnessKind.Codex;
    public string DisplayName => offlineTestTransport ? "Codex (offline test transport)" : "Codex";
    public string AccountAlias => "Codex app-server on this device";
    public string ModelId => models.FirstOrDefault(item => item.IsDefault)?.ModelId ?? models.FirstOrDefault()?.ModelId ?? "codex-default";
    public string ModelDisplayName => models.FirstOrDefault(item => item.ModelId == ModelId)?.DisplayName ?? "Codex default";
    public IReadOnlyList<string> Capabilities => capabilities;
    public bool IsAvailable => true;
    public string? UnavailableReasonCode => null;
    public string? UnavailableReason => null;
    public IReadOnlyList<M4LocalRouteCapability> Routes { get; private set; }

    private M4CodexDriverBackend(string coordinatorDirectory, bool offlineTestTransport,
        Process process, string nodeRuntime, bool electronAsNode, M4LocalRouteModel[] models, string? nativeAppVersion)
    {
        this.coordinatorDirectory = Path.GetFullPath(coordinatorDirectory);
        this.offlineTestTransport = offlineTestTransport;
        this.process = process;
        input = process.StandardInput;
        this.nodeRuntime = nodeRuntime;
        this.electronAsNode = electronAsNode;
        this.models = models;
        this.nativeAppVersion = nativeAppVersion;
        Routes =
        [
            new M4LocalRouteCapability("codex", DisplayName, true,
                offlineTestTransport ? "offline_test_transport" : null, models),
            new M4LocalRouteCapability("deepseek_harness", "DeepSeek Harness", false,
                "dsh_unavailable_on_linux_and_acp_resume_unqualified"),
        ];
        process.OutputDataReceived += OnOutput;
        process.ErrorDataReceived += OnError;
        process.Exited += OnExited;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }

    /// <summary>Starts a sidecar only for a real Codex installation or an explicitly authorized test transport.</summary>
    public static async Task<IM4TurnBackend> CreateAsync(string coordinatorDirectory, bool offlineTestTransport,
        CancellationToken cancellationToken = default)
    {
        if (offlineTestTransport && Environment.GetEnvironmentVariable("FH_CODEX_OFFLINE_STUB") != "1")
            return new M4UnavailableCodexTurnBackend("offline_stub_not_authorized",
                "The Codex offline test transport requires FH_CODEX_OFFLINE_STUB=1.");

        Process? child = null;
        try
        {
            var runtime = ResolveNodeRuntime();
            var host = ResolveSidecarPath();
            var start = new ProcessStartInfo(runtime.Path)
            {
                WorkingDirectory = Path.GetDirectoryName(host)!,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            start.ArgumentList.Add(host);
            if (offlineTestTransport) start.ArgumentList.Add("--offline-stub");
            if (runtime.ElectronAsNode) start.Environment["ELECTRON_RUN_AS_NODE"] = "1";
            child = new Process { StartInfo = start, EnableRaisingEvents = true };
            if (!child.Start()) throw new InvalidOperationException("Unable to start the Codex Node sidecar.");

            // Attach output handlers before the first request so no initialization event is lost.
            var backend = new M4CodexDriverBackend(coordinatorDirectory, offlineTestTransport, child,
                runtime.Path, runtime.ElectronAsNode, [], null);
            var initialized = await backend.RequestAsync(new
            {
                operation = "init",
                environmentId = "env-m4-local-host",
            }, TimeSpan.FromSeconds(45), cancellationToken);
            if (!ReadBool(initialized, "ok"))
            {
                var reasonCode = ReadString(initialized, "reasonCode") ?? "codex_runtime_unavailable";
                var reason = ReadString(initialized, "error") ?? "Codex app-server initialization failed.";
                backend.Dispose();
                return new M4UnavailableCodexTurnBackend(reasonCode, reason);
            }
            backend.models = ReadModels(initialized);
            backend.nativeAppVersion = ReadString(initialized, "nativeAppVersion");
            backend.Routes = backend.BuildRoutes();
            return backend;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TryKill(child);
            throw;
        }
        catch (Exception error)
        {
            TryKill(child);
            var code = error.Message.Contains("Codex executable not found", StringComparison.OrdinalIgnoreCase)
                ? "codex_binary_not_found"
                : error.Message.Contains("offline_stub_not_authorized", StringComparison.Ordinal)
                    ? "offline_stub_not_authorized"
                    : error.Message.Contains("Node runtime", StringComparison.OrdinalIgnoreCase)
                        ? "node_runtime_not_found"
                        : "codex_runtime_unavailable";
            return new M4UnavailableCodexTurnBackend(code, error.Message);
        }
    }

    public async Task<string> CreateWorktreeAsync(string repositoryPath, string localThreadId, CancellationToken cancellationToken)
    {
        var repository = Path.GetFullPath(repositoryPath);
        var rootResult = await RunProcessAsync("git", ["-C", repository, "rev-parse", "--show-toplevel"],
            repository, 16_384, cancellationToken);
        if (rootResult.ExitCode != 0)
            throw new M4BackendException("workspace_not_git", "Select a Git repository before creating a Codex thread.");
        var repositoryRoot = Path.GetFullPath(rootResult.StandardOutput.Trim());
        var safeId = new string(localThreadId.Select(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' ? character : '_').ToArray());
        var worktreePath = Path.Combine(coordinatorDirectory, "m4-local", "worktrees", safeId);
        Directory.CreateDirectory(Path.GetDirectoryName(worktreePath)!);
        if (Directory.Exists(worktreePath))
        {
            var currentRoot = await RunProcessAsync("git", ["-C", worktreePath, "rev-parse", "--show-toplevel"],
                worktreePath, 16_384, cancellationToken);
            if (currentRoot.ExitCode == 0 && Path.GetFullPath(currentRoot.StandardOutput.Trim()) == worktreePath)
                return worktreePath;
            throw new M4BackendException("worktree_path_in_use", "The per-thread worktree path already exists and is not the expected Git worktree.");
        }
        var add = await RunProcessAsync("git", ["-C", repositoryRoot, "worktree", "add", "--detach", worktreePath, "HEAD"],
            repositoryRoot, 64_000, cancellationToken);
        if (add.ExitCode != 0)
            throw new M4BackendException("worktree_create_failed", Tail(add.StandardError, add.StandardOutput));
        return worktreePath;
    }

    public async Task RemoveWorktreeAsync(string repositoryPath, string worktreePath, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(worktreePath)) return;
        var result = await RunProcessAsync("git", ["-C", Path.GetFullPath(repositoryPath), "worktree", "remove", "--force", Path.GetFullPath(worktreePath)],
            Path.GetFullPath(repositoryPath), 32_000, cancellationToken);
        if (result.ExitCode != 0)
            throw new M4BackendException("worktree_cleanup_failed", Tail(result.StandardError, result.StandardOutput));
    }

    public async Task<M4BackendSession> StartSessionAsync(string localThreadId, string modelId,
        string worktreePath, CancellationToken cancellationToken)
    {
        var response = await RequestAsync(new
        {
            operation = "thread_start", localThreadId, modelId, cwd = Path.GetFullPath(worktreePath),
        }, TimeSpan.FromSeconds(60), cancellationToken);
        EnsureSuccess(response);
        var nativeSessionId = RequiredString(response, "nativeSessionId");
        localByNativeSession[nativeSessionId] = localThreadId;
        return new M4BackendSession(nativeSessionId, ReadString(response, "effectiveModelId") ?? modelId,
            ReadString(response, "segmentId"));
    }

    public async Task<M4BackendSession> ResumeSessionAsync(string localThreadId, string nativeSessionId,
        CancellationToken cancellationToken)
    {
        var response = await RequestAsync(new { operation = "thread_resume", localThreadId, nativeSessionId },
            TimeSpan.FromSeconds(60), cancellationToken);
        EnsureSuccess(response);
        var resumedNativeId = RequiredString(response, "nativeSessionId");
        if (!string.Equals(nativeSessionId, resumedNativeId, StringComparison.Ordinal))
            throw new M4BackendException("native_session_mismatch", "Codex resumed a different native session id.");
        localByNativeSession[resumedNativeId] = localThreadId;
        return new M4BackendSession(resumedNativeId, ReadString(response, "effectiveModelId"), ReadString(response, "segmentId"));
    }

    public async Task<M4BackendTurn> StartTurnAsync(string localThreadId, string nativeSessionId, string commandId,
        string prompt, string modelId, CancellationToken cancellationToken)
    {
        localByNativeSession[nativeSessionId] = localThreadId;
        var response = await RequestAsync(new
        {
            operation = "turn_start", localThreadId, nativeSessionId, commandId, prompt, modelId,
        }, TimeSpan.FromMinutes(2), cancellationToken);
        EnsureSuccess(response);
        var receipt = response.TryGetProperty("receipt", out var receiptValue) ? receiptValue : default;
        var outcome = ReadString(receipt, "outcome") ?? "applied";
        return new M4BackendTurn(nativeSessionId, ReadString(response, "nativeTurnId"), outcome,
            string.Equals(outcome, "uncertain", StringComparison.Ordinal));
    }

    public async Task ResolveDecisionAsync(string localThreadId, string nativeSessionId, string decisionId,
        bool approved, CancellationToken cancellationToken)
    {
        var known = resolvedDecisions.TryGetValue(decisionId, out var previous);
        if (known)
        {
            if (previous != (approved ? "approved" : "denied"))
                throw new M4BackendException("decision_id_reused", "This native decision already has a different answer.");
            return;
        }
        var response = await RequestAsync(new
        {
            operation = "decision_resolve", localThreadId, nativeSessionId, decisionId, approved,
        }, TimeSpan.FromSeconds(30), cancellationToken);
        EnsureSuccess(response);
        resolvedDecisions[decisionId] = approved ? "approved" : "denied";
    }

    public async Task InterruptAsync(string localThreadId, string nativeSessionId, string nativeTurnId,
        CancellationToken cancellationToken)
    {
        var response = await RequestAsync(new
        {
            operation = "turn_interrupt", localThreadId, nativeSessionId, nativeTurnId,
        }, TimeSpan.FromSeconds(30), cancellationToken);
        EnsureSuccess(response);
    }

    public async IAsyncEnumerable<M4BackendEvent> ReadEventsAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var item in events.Reader.ReadAllAsync(cancellationToken)) yield return item;
    }

    public async Task<M4LocalChangeSet> ReadChangesAsync(string worktreePath, CancellationToken cancellationToken)
    {
        var root = Path.GetFullPath(worktreePath);
        var numstat = await RunProcessAsync("git", ["-C", root, "-c", "core.quotepath=false", "diff", "--numstat", "HEAD", "--"],
            root, 256_000, cancellationToken);
        if (numstat.ExitCode != 0)
            throw new M4BackendException("git_numstat_failed", Tail(numstat.StandardError, numstat.StandardOutput));
        var changed = new List<M4LocalChangedFile>();
        foreach (var line in numstat.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (changed.Count >= MaximumChangedFiles) break;
            var parts = line.Split('\t', 3);
            if (parts.Length != 3) continue;
            changed.Add(new M4LocalChangedFile(parts[2], ParseNumstat(parts[0]), ParseNumstat(parts[1])));
        }
        var diff = await RunProcessAsync("git", ["-C", root, "-c", "core.quotepath=false", "diff", "--no-ext-diff", "--no-color", "HEAD", "--"],
            root, MaximumDiffCharacters, cancellationToken);
        if (diff.ExitCode != 0)
            throw new M4BackendException("git_diff_failed", Tail(diff.StandardError, diff.StandardOutput));
        return new M4LocalChangeSet(changed.ToArray(), diff.StandardOutput, diff.OutputTruncated);
    }

    public string[] CreateChunks(string prompt) => throw new InvalidOperationException("CodexDriverBackend streams native events.");
    public Task WaitBeforeChunkAsync(int chunkIndex, CancellationToken cancellationToken) => Task.CompletedTask;
    public string CompletionSummary(string prompt) => prompt;

    private void OnOutput(object sender, DataReceivedEventArgs args)
    {
        if (args.Data == null) return;
        try
        {
            using var document = JsonDocument.Parse(args.Data);
            var root = document.RootElement;
            if (ReadString(root, "type") == "event")
            {
                var native = root.GetProperty("event");
                var nativeSessionId = ReadString(native, "nativeThreadId") ?? "";
                if (!localByNativeSession.TryGetValue(nativeSessionId, out var localThreadId)) return;
                var eventKind = ReadString(native, "eventKind") ?? "";
                if (eventKind is not ("approval_requested" or "agent_message_delta" or "turn_completed" or "turn_interrupted" or "turn_started"))
                    return;
                events.Writer.TryWrite(new M4BackendEvent(localThreadId, nativeSessionId,
                    ReadString(native, "nativeTurnId"), eventKind, ReadString(native, "summary") ?? "",
                    ReadString(native, "decisionId"), null, ReadString(native, "completionId")));
                return;
            }
            if (!root.TryGetProperty("id", out var idValue) || idValue.ValueKind != JsonValueKind.String) return;
            var id = idValue.GetString()!;
            if (!pending.TryRemove(id, out var completion)) return;
            completion.TrySetResult(root.Clone());
        }
        catch (JsonException error)
        {
            processFailure = $"Invalid Codex sidecar output: {error.Message}";
        }
    }

    private void OnError(object sender, DataReceivedEventArgs args)
    {
        if (!string.IsNullOrWhiteSpace(args.Data)) processFailure = Tail($"{processFailure}\n{args.Data}", "", 4000);
    }

    private void OnExited(object? sender, EventArgs args)
    {
        var reason = $"Codex Node sidecar exited (code {process.ExitCode}). {processFailure}";
        foreach (var item in pending.ToArray())
            if (pending.TryRemove(item.Key, out var completion))
                completion.TrySetException(new IOException(reason));
        events.Writer.TryComplete(new IOException(reason));
    }

    private async Task<JsonElement> RequestAsync(object payload, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        if (process.HasExited) throw new M4BackendException("codex_sidecar_exited", processFailure ?? "Codex sidecar is not running.");
        var requestId = Guid.NewGuid().ToString("N");
        var completion = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!pending.TryAdd(requestId, completion)) throw new InvalidOperationException("Duplicate sidecar request id.");
        var jsonObject = JsonSerializer.SerializeToNode(payload, Json)?.AsObject()
            ?? throw new InvalidOperationException("Unable to serialize Codex sidecar request.");
        jsonObject["id"] = requestId;
        var json = jsonObject.ToJsonString(Json);
        try
        {
            lock (writeGate) input.WriteLine(json);
        }
        catch
        {
            pending.TryRemove(requestId, out _);
            throw;
        }
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        try
        {
            return await completion.Task.WaitAsync(timeoutSource.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            pending.TryRemove(requestId, out _);
            throw new TimeoutException($"Codex sidecar operation '{ReadOperation(payload)}' timed out after {timeout}.");
        }
        finally
        {
            pending.TryRemove(requestId, out _);
        }
    }

    private void EnsureSuccess(JsonElement response)
    {
        if (ReadBool(response, "ok")) return;
        throw new M4BackendException(ReadString(response, "reasonCode") ?? "codex_driver_failed",
            ReadString(response, "error") ?? "CodexDriver operation failed.");
    }

    private static M4LocalRouteModel[] ReadModels(JsonElement response)
    {
        if (!response.TryGetProperty("models", out var list) || list.ValueKind != JsonValueKind.Array) return [];
        return list.EnumerateArray().Select(item => new M4LocalRouteModel(
            ReadString(item, "modelId") ?? "unknown-model",
            ReadString(item, "displayName") ?? ReadString(item, "modelId") ?? "Codex model",
            ReadString(item, "availability") ?? "available",
            ReadString(item, "unavailableReason"),
            ReadBool(item, "isDefault"),
            !item.TryGetProperty("supportsNextTurnSwitch", out var switchValue) || switchValue.ValueKind != JsonValueKind.False,
            ReadBool(item, "requiresFreshSession"))).ToArray();
    }

    private static string ResolveSidecarPath()
    {
        var relative = Path.Combine("integrations", "t3", "drivers", "codex", "codex-driver-host.mjs");
        var candidates = new List<string>
        {
            Path.Combine(Environment.CurrentDirectory, relative),
            Path.Combine(AppContext.BaseDirectory, relative),
        };
        var parent = new DirectoryInfo(AppContext.BaseDirectory);
        for (var depth = 0; parent != null && depth < 8; depth++, parent = parent.Parent)
            candidates.Add(Path.Combine(parent.FullName, relative));
        var match = candidates.FirstOrDefault(File.Exists);
        return match == null
            ? throw new FileNotFoundException("Codex driver sidecar was not found beside the application or in the source checkout.")
            : Path.GetFullPath(match);
    }

    private static (string Path, bool ElectronAsNode) ResolveNodeRuntime()
    {
        var configured = Environment.GetEnvironmentVariable("FH_NODE_BIN")?.Trim();
        if (!string.IsNullOrEmpty(configured))
        {
            if (Path.IsPathRooted(configured) && !File.Exists(configured))
                throw new FileNotFoundException($"FH_NODE_BIN does not exist: {configured}");
            return (configured, false);
        }
        var packaged = new[]
        {
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "desktop", "frankenstein-harness")),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "desktop", "frankenstein-harness")),
        }.FirstOrDefault(File.Exists);
        if (packaged != null) return (packaged, true);
        return ("node", false);
    }

    private static async Task<ProcessResult> RunProcessAsync(string executable, IReadOnlyList<string> arguments,
        string workingDirectory, int maximumOutputCharacters, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = start };
        if (!process.Start()) throw new IOException($"Unable to start {executable}.");
        var outputTask = ReadBoundedAsync(process.StandardOutput, maximumOutputCharacters, cancellationToken);
        var errorTask = ReadBoundedAsync(process.StandardError, 16_000, cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken);
            var output = await outputTask;
            var error = await errorTask;
            return new ProcessResult(process.ExitCode, output.Text, error.Text, output.Truncated);
        }
        catch
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw;
        }
    }

    private static async Task<(string Text, bool Truncated)> ReadBoundedAsync(StreamReader reader, int limit,
        CancellationToken cancellationToken)
    {
        var buffer = new char[8192];
        var output = new StringBuilder(Math.Min(limit, 16_384));
        var truncated = false;
        while (true)
        {
            var count = await reader.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (count == 0) break;
            var remaining = limit - output.Length;
            if (remaining > 0) output.Append(buffer, 0, Math.Min(remaining, count));
            if (count > remaining) truncated = true;
        }
        return (output.ToString(), truncated);
    }

    private static int ParseNumstat(string value) => int.TryParse(value, out var parsed) ? parsed : 0;
    private static string RequiredString(JsonElement value, string name) => ReadString(value, name)
        ?? throw new M4BackendException("codex_driver_missing_id", $"CodexDriver response did not contain {name}.");
    private static string? ReadString(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString() : null;
    private static bool ReadBool(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.True;
    private static string ReadOperation(object payload) => payload.GetType().GetProperty("operation")?.GetValue(payload)?.ToString() ?? "unknown";
    private static string Tail(string first, string second, int maximum = 4000)
    {
        var text = string.Join(" ", new[] { first, second }.Where(item => !string.IsNullOrWhiteSpace(item))).Trim();
        return text.Length <= maximum ? text : text[^maximum..];
    }

    private static void TryKill(Process? child)
    {
        if (child == null) return;
        try { if (!child.HasExited) child.Kill(entireProcessTree: true); } catch { }
        try { child.Dispose(); } catch { }
    }

    public void Dispose()
    {
        if (Volatile.Read(ref disposed) != 0) return;
        if (!process.HasExited)
        {
            try
            {
                var shutdown = RequestAsync(new { operation = "shutdown" }, TimeSpan.FromSeconds(3), CancellationToken.None);
                shutdown.GetAwaiter().GetResult();
                process.WaitForExit(3000);
            }
            catch { }
        }
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        TryKill(process);
        events.Writer.TryComplete();
    }

    private IReadOnlyList<M4LocalRouteCapability> BuildRoutes() =>
    [
        new M4LocalRouteCapability("codex", DisplayName, true,
            offlineTestTransport ? "offline_test_transport" : null, models),
        new M4LocalRouteCapability("deepseek_harness", "DeepSeek Harness", false,
            "dsh_unavailable_on_linux_and_acp_resume_unqualified"),
    ];

    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError, bool OutputTruncated);
}

public sealed class M4BackendException(string reasonCode, string message) : InvalidOperationException(message)
{
    public string ReasonCode { get; } = reasonCode;
}
