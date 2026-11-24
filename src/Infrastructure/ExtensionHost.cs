using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Harness.Core;

namespace Harness.Infrastructure;

/// <summary>A failed extension call. The coordinator stays up; the message names the extension and the cause.</summary>
public sealed class ExtensionProcessException(string message) : IOException(message);

/// <summary>
/// Wire format "HarnessExtension/1": one JSON object per line. The host sends {"id","method","arguments"};
/// the extension answers {"id","result"} or {"id","error"}. Any language or script can implement it.
/// </summary>
public static class ExtensionWire
{
    public const string Protocol = "HarnessExtension/1";

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true
    };

    public sealed record Request(long Id, string Method, JsonNode? Arguments);

    /// <summary>Serves requests until the input closes. The shipped examples and the conformance fixture use it.</summary>
    public static async Task ServeAsync(TextReader input, TextWriter output,
        Func<Request, CancellationToken, Task<object?>> handle, CancellationToken cancellationToken)
    {
        while (await input.ReadLineAsync(cancellationToken) is { } line)
        {
            Request? request;
            try { request = JsonSerializer.Deserialize<Request>(line, Json); }
            catch (JsonException) { continue; }
            if (request == null) continue;
            try
            {
                var result = await handle(request, cancellationToken);
                await output.WriteLineAsync(JsonSerializer.Serialize(new { id = request.Id, result }, Json));
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                await output.WriteLineAsync(JsonSerializer.Serialize(new { id = request.Id, error = error.Message }, Json));
            }
            await output.FlushAsync(cancellationToken);
        }
    }
}

/// <summary>
/// One extension process. Calls are serialized, bounded by a timeout and cancellable. A crash, timeout or
/// protocol error fails the pending call and later ones for this extension; it never reaches the coordinator.
/// </summary>
public sealed class ExtensionProcess : IDisposable
{
    private sealed class ReplyException(string message) : IOException(message);

    private readonly string extensionId;
    private readonly TimeSpan timeout;
    private readonly SemaphoreSlim gate = new(1);
    private readonly object pendingGate = new();
    private readonly Dictionary<long, TaskCompletionSource<JsonNode>> pending = [];
    private Process? process;
    private Task? readerTask;
    private StreamWriter? input;
    private long nextId;
    private bool initialized;
    private string? brokenReason;

    public ExtensionProcess(string extensionId, string executable, IReadOnlyList<string>? arguments,
        string? workingDirectory, TimeSpan timeout)
    {
        this.extensionId = extensionId;
        this.timeout = timeout;
        Executable = executable;
        Arguments = arguments ?? [];
        WorkingDirectory = workingDirectory;
    }

    public string Executable { get; }
    public IReadOnlyList<string> Arguments { get; }
    public string? WorkingDirectory { get; }
    public bool IsRunning
    {
        get
        {
            try { return process is { HasExited: false }; }
            catch (InvalidOperationException) { return false; }
        }
    }

    public async Task<JsonNode> CallAsync(string method, object? arguments, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (brokenReason != null) throw new ExtensionProcessException(brokenReason);
            var id = ++nextId;
            var completion = Register(id);
            try
            {
                if (process == null) StartAsync();
                if (initialized) await SendAsync(id, method, arguments, cancellationToken);
                else
                {
                    await SendAsync(id, "initialize", new { protocol = ExtensionWire.Protocol,
                        apiVersion = ExtensionContract.HostApiVersion, extensionId }, cancellationToken);
                    var handshake = await completion.Task.WaitAsync(timeout, cancellationToken);
                    var protocol = handshake["protocol"]?.GetValue<string>();
                    if (protocol != ExtensionWire.Protocol)
                        throw new ReplyException($"answered its initialize handshake with protocol {protocol ?? "unspecified"}, " +
                            $"which is incompatible with {ExtensionWire.Protocol}");
                    var version = handshake["apiVersion"]?.GetValue<string>();
                    if (version != ExtensionContract.HostApiVersion)
                        throw new ReplyException($"answered its initialize handshake with host API {version ?? "unspecified"}, " +
                            $"which is incompatible with host API {ExtensionContract.HostApiVersion}");
                    initialized = true;
                    if (method != "initialize")
                    {
                        id = ++nextId;
                        completion = Register(id);
                        await SendAsync(id, method, arguments, cancellationToken);
                    }
                }
                return await completion.Task.WaitAsync(timeout, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                Forget(id, completion);
                await StopAsync(restartable: true);
                throw;
            }
            catch (Exception error) when (error is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                await StopAsync();
                brokenReason = error switch
                {
                    ExtensionProcessException failure => failure.Message,
                    TimeoutException => $"Extension '{extensionId}' did not answer {Describe(method)} within " +
                        $"{timeout.TotalSeconds:0.#} seconds and was stopped.",
                    ReplyException reply => $"Extension '{extensionId} {reply.Message}.",
                    _ => $"Extension '{extensionId}' could not be reached for {Describe(method)} " +
                        $"({error.GetType().Name}: {error.Message})."
                };
                throw new ExtensionProcessException(brokenReason);
            }
        }
        finally { gate.Release(); }
    }

    private TaskCompletionSource<JsonNode> Register(long id)
    {
        var completion = new TaskCompletionSource<JsonNode>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (pendingGate) pending[id] = completion;
        return completion;
    }

    private void Forget(long id, TaskCompletionSource<JsonNode> completion)
    {
        lock (pendingGate)
            if (pending.TryGetValue(id, out var current) && ReferenceEquals(current, completion)) pending.Remove(id);
    }

    private async Task SendAsync(long id, string method, object? arguments, CancellationToken cancellationToken)
    {
        await input!.WriteLineAsync(JsonSerializer.Serialize(new { id, method, arguments }, ExtensionWire.Json));
        await input.FlushAsync(cancellationToken);
    }

    // A request cancellation stops this process tree before a later request starts a fresh process.
    private void StartAsync()
    {
        var start = SupervisedProcess.StartInfo(Executable, WorkingDirectory ?? Environment.CurrentDirectory, Arguments);
        start.RedirectStandardInput = true;
        var current = Process.Start(start) ??
            throw new IOException("Could not start the extension process.");
        process = current;
        input = new StreamWriter(current.StandardInput.BaseStream, new System.Text.UTF8Encoding(false)) { AutoFlush = true };
        readerTask = ReadAsync(current);
        _ = DrainAsync(current.StandardError);
    }

    private async Task ReadAsync(Process reader)
    {
        var exitCode = -1;
        try
        {
            while (await reader.StandardOutput.ReadLineAsync(CancellationToken.None) is { } line)
            {
                JsonNode? node;
                try { node = JsonNode.Parse(line); }
                catch (JsonException) { continue; }
                var idNode = node?["id"];
                if (idNode == null) continue;
                TaskCompletionSource<JsonNode>? completion;
                lock (pendingGate) completion = pending.Remove(idNode.GetValue<long>(), out var found) ? found : null;
                if (completion == null) continue;
                if (node?["error"] is { } failure) completion.TrySetException(new ReplyException(failure.GetValue<string>() ?? "unknown error"));
                else completion.TrySetResult(node?["result"]?.DeepClone() ?? (JsonNode)new JsonObject());
            }
            try { await reader.WaitForExitAsync(CancellationToken.None); exitCode = reader.ExitCode; }
            catch (Exception error) when (error is OperationCanceledException or System.ComponentModel.Win32Exception) { }
        }
        catch (Exception error) when (error is OperationCanceledException or IOException or ObjectDisposedException
            or InvalidOperationException) { }
        FailPending($"the extension process exited with code {exitCode}");
        reader.Dispose();
    }

    private static async Task DrainAsync(StreamReader reader)
    {
        try
        {
            var buffer = new char[4096];
            while (await reader.ReadAsync(buffer.AsMemory()) != 0) { }
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException) { }
    }

    private void FailPending(string reason)
    {
        TaskCompletionSource<JsonNode>[] waiting;
        lock (pendingGate)
        {
            waiting = [.. pending.Values];
            pending.Clear();
        }
        foreach (var completion in waiting)
            completion.TrySetException(new ExtensionProcessException($"Extension '{extensionId}' {reason}."));
    }

    private async Task StopAsync(bool restartable = false)
    {
        FailPending("was stopped");
        var current = process;
        if (current == null) return;
        try
        {
            if (!current.HasExited) current.Kill(entireProcessTree: true);
            await current.WaitForExitAsync();
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        if (readerTask != null) await readerTask;
        if (restartable && ReferenceEquals(process, current))
        {
            process = null;
            input = null;
            readerTask = null;
            initialized = false;
        }
    }

    public void Dispose()
    {
        try { StopAsync().GetAwaiter().GetResult(); }
        catch (Exception error) when (error is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        process?.Dispose();
    }

    private string Describe(string method) => method == "initialize" ? "its initialize handshake" : $"the {method} request";
}
