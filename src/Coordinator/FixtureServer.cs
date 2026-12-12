using System.Collections.Concurrent;
using Harness.Providers;
using System.IO.Pipes;
using System.Text.Json;
using Harness.Core;
using Harness.Core.M4.LocalGateway;
using Harness.Infrastructure;
using Harness.Infrastructure.Credentials;
using Harness.Coordinator.M4.LocalGateway;

internal static class FixtureServer
{
    internal const int MaxPipeServerInstances = 4;
    public static async Task<int> RunAsync(string directory, string pipeName, string? csvRepository = null, string? scratch = null, string? hold = null,
        Func<ProviderConnection, IModelConnection>? providerFactory = null, CancellationToken serverToken = default,
        bool steeringTest = false, string? assistanceCdp = null, ISandboxExecutionBackend? sandboxBackend = null,
        bool enableM4LocalGateway = false, IM4TurnBackend? localTurnBackend = null)
    {
        Directory.CreateDirectory(directory);
        using var singleton = new FileStream(
            Path.Combine(directory, "coordinator.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var journal = new FixtureJournal(directory, csvRepository != null);
        using var assistance = new AssistanceRuntime(journal, directory, assistanceCdp);
        journal.Register(JournalTextCommands.Tasks(journal));
        var informationalVersion = (System.Reflection.CustomAttributeExtensions.GetCustomAttribute(
                typeof(FixtureServer).Assembly, typeof(System.Reflection.AssemblyInformationalVersionAttribute))
                as System.Reflection.AssemblyInformationalVersionAttribute)?.InformationalVersion
            ?? typeof(FixtureServer).Assembly.GetName().Version?.ToString() ?? "unknown";
        journal.Register(JournalTextCommands.Version(informationalVersion));
        journal.Register(JournalTextCommands.Task(journal));
        journal.Register(JournalTextCommands.Models(journal));
        journal.Register(JournalTextCommands.Providers(journal));
        journal.RecoverInterruptedProviderDispatch();
        journal.SetCatalog(CsvCodingFixture.AvailableRoutes(projectLaunch: csvRepository == null));
        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(45) };
        // Providers are constructed through registered factories; the switch on provider kind is gone.
        var providerFactories = BuiltInProviderFactories.Registry();
        using var extensions = new ExtensionRuntime(journal, providerFactories, Path.Combine(directory, "extensions"));
        await extensions.LoadAsync(Console.Error.WriteLine);
        if (journal.Snapshot() is { Lifecycle: RunLifecycle.Running } recoveredRun)
        {
            journal.PinExtensions(recoveredRun.Id);
            await extensions.RunHooksAsync("run.started", recoveredRun, CancellationToken.None);
        }
        else if (journal.Snapshot() is { Lifecycle: RunLifecycle.Completed or RunLifecycle.Rejected or RunLifecycle.Cancelled } recoveredFinished)
            await extensions.RunHooksAsync("run.finished", recoveredFinished, CancellationToken.None);
        IModelConnection Connect(ProviderConnection configuration)
        {
            if (providerFactory != null) return providerFactory(configuration);
            var credentials = HostCredentialStore.CreateDefault();
            return providerFactories.Create(configuration, new ProviderFactoryContext(http, credentials.ReadGenericPassword));
        }
        var sandbox = sandboxBackend ?? new DockerSandboxBackend();
        var providers = new ProviderCommands(journal, Connect, providerFactories.Contains);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(serverToken);
        using var localGateway = enableM4LocalGateway ? new M4LocalGateway(directory, localTurnBackend) : null;
        if (localGateway != null) await localGateway.StartAsync(stop.Token);
        await providers.RefreshConfiguredAsync(stop.Token);
        using var runStop = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        var progress = csvRepository == null
            ? TickAsync(journal, directory, Connect, extensions, sandbox, hold, steeringTest, stop.Token)
            : RunCodingAsync(journal, csvRepository, scratch!, hold, steeringTest, extensions, runStop.Token, stop.Token);
        var localProducer = localGateway?.RunProducerAsync(stop.Token);
        using var controlPlaneGate = new SemaphoreSlim(1, 1);
        var commandFlight = new CommandFlightGate();
        var listeners = Enumerable.Range(0, MaxPipeServerInstances)
            .Select(_ => RunPipeListenerAsync(pipeName, journal, extensions, providers, assistance, sandbox,
                localGateway, csvRepository != null, runStop, controlPlaneGate, commandFlight, stop.Token))
            .ToArray();
        try
        {
            var supervised = new List<Task>(listeners.Length + 2) { progress };
            if (localProducer != null) supervised.Add(localProducer);
            supervised.AddRange(listeners);
            var completed = await Task.WhenAny(supervised);
            await stop.CancelAsync();
            if (completed == progress)
                await progress;
            else if (localProducer != null && completed == localProducer)
            {
                await localProducer;
                throw new InvalidOperationException("The M4 local producer stopped before coordinator shutdown.");
            }
            else
                await completed;
            return 0;
        }
        finally
        {
            await stop.CancelAsync();
            foreach (var listener in listeners)
            {
                try { await listener; }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            }
            try { await progress; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            if (localProducer != null)
            {
                try { await localProducer; }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            }
        }
    }

    private static async Task RunPipeListenerAsync(string pipeName, FixtureJournal journal, ExtensionRuntime extensions,
        ProviderCommands providers, AssistanceRuntime assistance, ISandboxExecutionBackend sandbox,
        M4LocalGateway? localGateway, bool hasCsvRepository, CancellationTokenSource runStop,
        SemaphoreSlim controlPlaneGate, CommandFlightGate commandFlight, CancellationToken stopToken)
    {
        while (!stopToken.IsCancellationRequested)
        {
            await using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, MaxPipeServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.WaitForConnectionAsync(stopToken);

            using var connectionCts = CancellationTokenSource.CreateLinkedTokenSource(stopToken);
            connectionCts.CancelAfter(TimeSpan.FromSeconds(5));
            using var reader = new StreamReader(pipe, leaveOpen: true);
            await using var writer = new StreamWriter(pipe, leaveOpen: true);
            try
            {
                var line = await reader.ReadLineAsync(connectionCts.Token);
                if (line != null)
                {
                    Reply? reply = null;
                    if (HasUnexpectedInterruptArgument(line))
                    {
                        reply = new Reply("M4 local operation refused.", journal.Snapshot(),
                            M4: new M4LocalReply(false, "invalid_request", "unexpected_argument",
                                "The operation contains an unsupported argument."));
                    }
                    else if (JsonSerializer.Deserialize<Command>(line) is { } command)
                    {
                        connectionCts.CancelAfter(TimeSpan.FromSeconds(30));
                        using (await commandFlight.AcquireAsync(command.Id, connectionCts.Token))
                        {
                            reply = await DispatchCommandAsync(journal, extensions, providers, command,
                                connectionCts.Token, assistance, sandbox, localGateway, controlPlaneGate);
                        }
                        if (reply.Run is { Lifecycle: RunLifecycle.Cancelled } cancelled)
                        {
                            if (hasCsvRepository) await runStop.CancelAsync();
                            else await journal.NotifyProjectCancellation(cancelled.Id);
                        }
                    }
                    if (reply != null)
                    {
                        await writer.WriteLineAsync(JsonSerializer.Serialize(reply).AsMemory(), connectionCts.Token);
                        await writer.FlushAsync(connectionCts.Token);
                    }
                }
            }
            catch (Exception error) when ((error is OperationCanceledException && !stopToken.IsCancellationRequested) ||
                error is JsonException or IOException)
            {
                Console.Error.WriteLine(error.GetType().Name);
            }
        }
    }

    private static bool HasUnexpectedInterruptArgument(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("M4", out var request) ||
            request.ValueKind != JsonValueKind.Object ||
            !request.TryGetProperty("Operation", out var operation) ||
            operation.ValueKind != JsonValueKind.String || operation.GetString() != "turn.interrupt")
            return false;

        var knownFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Operation", "ThreadKey", "NativeTurnId", "Prompt", "AfterSequence", "PageSize",
            "CompletionId", "DecisionId", "Approved", "SettlementId", "ModelId", "WorkspacePath", "RouteId"
        };
        return request.EnumerateObject().Any(property => !knownFields.Contains(property.Name));
    }

    internal static async Task<Reply> DispatchCommandAsync(FixtureJournal journal, ExtensionRuntime extensions,
        ProviderCommands providers, Command command, CancellationToken cancellationToken, AssistanceRuntime? assistance = null,
        ISandboxExecutionBackend? sandboxBackend = null, M4LocalGateway? localGateway = null,
        SemaphoreSlim? controlPlaneGate = null)
    {
        if (command.Text is null)
            return new Reply("Command Text cannot be null.", journal.Snapshot(),
                M4: command.M4 == null
                    ? null
                    : new M4LocalReply(false, "invalid_request", "invalid_text", "Command Text cannot be null."));

        if (command.M4 != null)
        {
            if (command.Text.Length != 0 || command.SelectProject != null || command.EditProject != null ||
                command.SaveProfile != null || command.LoadPlanningSkill != null || command.ExpectedRunId != null)
                return new Reply("M4 operation cannot be mixed with legacy command inputs.", journal.Snapshot(),
                    M4: new M4LocalReply(false, "invalid_request", "mixed_command", "Typed M4 operations must not include legacy inputs."));
            if (localGateway == null)
                return new Reply("M4 local gateway is unavailable.", journal.Snapshot(),
                    M4: new M4LocalReply(false, "unavailable", "gateway_disabled", "The local M4 gateway is not enabled for this coordinator."));
            var m4 = await localGateway.ExecuteAsync(command.Id, command.M4, cancellationToken);
            return new Reply(m4.Success ? "M4 local operation completed." : "M4 local operation refused.",
                journal.Snapshot(), M4: m4);
        }

        var text = command.Text.TrimStart();
        if (command.SelectProject == null && (text == "/sandbox" || text.StartsWith("/sandbox ", StringComparison.Ordinal)))
        {
            var values = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (values.Length != 3 || values[1] != "discover")
                return new("Use /sandbox discover <image>.", journal.Snapshot());
            if (journal.FindReceipt(command.Id) is { } receipt) return receipt;
            var backend = await (sandboxBackend ?? new DockerSandboxBackend()).DiscoverAsync(values[2], cancellationToken);
            return journal.RecordSandboxDiscovery(command.Id, backend);
        }
        if (journal.FindReceipt(command.Id) is { } replay) return replay;

        if (assistance != null)
        {
            var assistanceReply = await RunControlPlaneAsync(controlPlaneGate,
                () => assistance.TryExecuteAsync(command, cancellationToken), cancellationToken);
            if (assistanceReply != null) return assistanceReply;
        }
        if (command.SelectProject == null && text.StartsWith("/provider ", StringComparison.Ordinal))
            return await RunControlPlaneAsync(controlPlaneGate,
                () => providers.ExecuteAsync(command, cancellationToken), cancellationToken);
        if (command.SelectProject == null && (text == "/extension" || text.StartsWith("/extension ", StringComparison.Ordinal)))
            return await RunControlPlaneAsync(controlPlaneGate,
                () => extensions.ExecuteAsync(command, cancellationToken), cancellationToken);

        var priorRunId = journal.Snapshot()?.Id;
        var extensionCommand = command.SelectProject == null
            ? await RunControlPlaneAsync(controlPlaneGate,
                () => extensions.TryExecuteCommandAsync(command, cancellationToken), cancellationToken)
            : null;
        var reply = extensionCommand ?? await ProjectIntake.ExecuteAsync(journal, command, cancellationToken);
        if (journal.Snapshot() is { } run)
        {
            await RunControlPlaneAsync(controlPlaneGate, async () =>
            {
                journal.PinExtensions(run.Id);
                if (run.Id != priorRunId) await extensions.RunHooksAsync("run.started", run, cancellationToken);
                return 0;
            }, cancellationToken);
        }
        return command.Text.Trim() == "/status"
            ? reply with { Assistance = journal.AssistanceSessions() }
            : reply;
    }

    private static async Task<T> RunControlPlaneAsync<T>(SemaphoreSlim? gate, Func<Task<T>> action,
        CancellationToken cancellationToken)
    {
        if (gate == null) return await action();
        await gate.WaitAsync(cancellationToken);
        try { return await action(); }
        finally { gate.Release(); }
    }

    private sealed class CommandFlightGate
    {
        private readonly object gate = new();
        private readonly Dictionary<Guid, (SemaphoreSlim Semaphore, int Waiters)> entries = [];

        public async Task<IDisposable> AcquireAsync(Guid commandId, CancellationToken cancellationToken)
        {
            SemaphoreSlim semaphore;
            lock (gate)
            {
                if (!entries.TryGetValue(commandId, out var entry))
                    entry = (new SemaphoreSlim(1, 1), 0);
                entry.Waiters++;
                entries[commandId] = entry;
                semaphore = entry.Semaphore;
            }
            try
            {
                await semaphore.WaitAsync(cancellationToken);
                return new Releaser(this, commandId);
            }
            catch
            {
                ReleaseEntry(commandId, releaseSemaphore: false);
                throw;
            }
        }

        private void ReleaseEntry(Guid commandId, bool releaseSemaphore)
        {
            SemaphoreSlim? toDispose = null;
            lock (gate)
            {
                if (entries.TryGetValue(commandId, out var entry))
                {
                    if (releaseSemaphore) entry.Semaphore.Release();
                    var remaining = entry.Waiters - 1;
                    if (remaining <= 0)
                    {
                        entries.Remove(commandId);
                        toDispose = entry.Semaphore;
                    }
                    else
                        entries[commandId] = (entry.Semaphore, remaining);
                }
            }
            toDispose?.Dispose();
        }

        private sealed class Releaser(CommandFlightGate owner, Guid commandId) : IDisposable
        {
            private int disposed;
            public void Dispose()
            {
                if (Interlocked.Exchange(ref disposed, 1) == 0)
                    owner.ReleaseEntry(commandId, releaseSemaphore: true);
            }
        }
    }

    private static async Task RunCodingAsync(FixtureJournal journal, string repository, string scratch, string? hold, bool steeringTest,
        ExtensionRuntime extensions, CancellationToken cancellationToken, CancellationToken serverToken)
    {
        var existing = journal.Snapshot();
        if (existing is null)
        {
            journal.StartCoding();
            if (hold == "--budget-fixture") journal.ConfigureBudget(new TokenBudget(37, 10));
        }
        if (journal.Snapshot() is { Lifecycle: RunLifecycle.Running } activeRun)
        {
            journal.PinExtensions(activeRun.Id);
            await extensions.RunHooksAsync("run.started", activeRun, CancellationToken.None);
        }
        if (existing?.Steps != 20)
        {
            try
            {
                var result = await CsvCodingFixture.RunAsync(repository, scratch, false, journal, cancellationToken,
                    resume: existing != null, hold: hold, steeringTest: steeringTest);
                if (result != 4) journal.RecordCodingEvent(result == 0 ? "completed" : "rejected", terminal: true);
            }
            catch (TokenBudgetExceededException)
            {
                journal.RecordCodingEvent("budget exhausted", terminal: true);
            }
            catch (ToolApprovalDeniedException)
            {
                journal.RecordCodingEvent("approval denied", terminal: true);
            }
            catch (OperationCanceledException) when (journal.Snapshot()?.Lifecycle == RunLifecycle.Cancelled)
            {
                journal.RecordCodingEvent("cancel settled");
            }
            await NotifyFinishedAsync(journal, extensions);
        }
        await Task.Delay(Timeout.Infinite, serverToken);
    }

    private static async Task TickAsync(FixtureJournal journal, string directory,
        Func<ProviderConnection, IModelConnection> connect, ExtensionRuntime extensions,
        ISandboxExecutionBackend sandbox,
        string? hold, bool steeringTest, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            if (journal.Snapshot() is { Steps: < 20, Project: { } project } run &&
                (run.ProjectCsv || run.TextEdit != null || run.ProjectPlanning &&
                    (journal.SavedPlan() == null || run.ProjectExecution)))
            {
                if (run.ProjectPlanning && run.ProjectExecution && run.ExecutionCheck is { } check &&
                    journal.SavedPlan() is { } planned)
                {
                    var holdReason = planned.Select(task => (Target: $"task:{task.Id}",
                            Reason: journal.TaskIsolationHoldReason($"task:{task.Id}", check.SandboxImage)))
                        .FirstOrDefault(item => item.Reason != null);
                    if (holdReason.Reason != null)
                    {
                        journal.RecordSandboxHold(holdReason.Target, holdReason.Reason);
                        continue;
                    }
                }
                journal.PinExtensions(run.Id);
                await extensions.RunHooksAsync("run.started", run, CancellationToken.None);
                using var execution = journal.StartProjectExecution(run.Id, cancellationToken);
                if (execution == null) continue;
                try
                {
                    if (run.ProjectPlanning)
                    {
                        if (journal.SavedPlan() == null)
                            _ = await ProjectPlanningWorkflow.RunAsync(run, journal, connect, execution.Token);
                        else
                        {
                            var projectScratch = Path.Combine(directory, "runs", run.Id.ToString("N"));
                            var outcome = await ProjectExecutionWorkflow.RunAsync(run, journal, connect, projectScratch,
                                execution.Token, hold, sandbox);
                            if (outcome == ProjectExecutionOutcome.Held) continue;
                            journal.RecordCodingEvent(outcome == ProjectExecutionOutcome.Completed ? "completed" : "Project task rejected", terminal: true);
                        }
                        continue;
                    }
                    if (run.TextEdit is { } edit)
                    {
                        var editScratch = Path.Combine(directory, "runs", run.Id.ToString("N"));
                        var edited = await ProjectTextWorkflow.RunAsync(project, run.Id, edit, editScratch, journal, execution.Token, connect, hold);
                        journal.RecordCodingEvent(edited ? "completed" : "Project edit rejected", terminal: true);
                        continue;
                    }
                    var seed = await CodingRun.Git(project.Root, "show", $"{project.BaseCommit}:people.csv");
                    if (!seed.StartsWith("id,name", StringComparison.Ordinal))
                        throw new InvalidDataException("The chosen base does not contain the expected CSV fixture.");
                    var scratch = Path.Combine(directory, "runs", run.Id.ToString("N"));
                    var result = await CsvCodingFixture.RunAsync(project.Root, scratch, false, journal, execution.Token,
                        resume: journal.SavedPlan() != null, project: project, runId: run.Id, connect: connect,
                        steeringTest: steeringTest);
                    journal.RecordCodingEvent(result == 0 ? "completed" : "CSV run stopped", terminal: true);
                }
                catch (OperationCanceledException) when (journal.Snapshot()?.Lifecycle == RunLifecycle.Cancelled)
                {
                    journal.RecordCodingEvent("cancel settled");
                }
                catch (SandboxBackendUnavailableException error)
                {
                    journal.RecordSandboxExecutionUnavailable(error.Target ?? "task:project-check", error.Backend);
                }
                catch (ModelCapabilityException error)
                {
                    journal.RecordCodingEvent(error.Message, terminal: true);
                }
                catch (Exception error) when (error is IOException or InvalidOperationException or InvalidDataException)
                {
                    journal.RecordCodingEvent($"Project run stopped ({error.GetType().Name})", terminal: true);
                }
                finally
                {
                    journal.FinishProjectExecution(execution);
                    await NotifyFinishedAsync(journal, extensions);
                }
            }
            else
            {
                journal.Advance();
                await NotifyFinishedAsync(journal, extensions);
            }
        }
    }

    private static async Task NotifyFinishedAsync(FixtureJournal journal, ExtensionRuntime extensions)
    {
        if (journal.Snapshot() is { Lifecycle: RunLifecycle.Completed or RunLifecycle.Rejected or RunLifecycle.Cancelled } finished)
            await extensions.RunHooksAsync("run.finished", finished, CancellationToken.None);
    }
}
