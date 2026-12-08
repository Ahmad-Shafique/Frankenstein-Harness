using System.Text.Json;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    private enum SlowCommandKind { Doctor, Changes, Handoff, FixtureComparison }
    private sealed record SlowCommand(SlowCommandKind Kind, State Snapshot, DoctorBasis? DoctorBasis,
        long StateRevision, ProjectContext? Project, string Text, FixtureComparisonInput? ComparisonInput = null);
    private sealed record DoctorBasis(Guid? RunId, RunLifecycle? Lifecycle, int PlanRevision,
        long? PlanPolicyRevision, ProjectContext? Project, string Plan, string Isolation, string Backend);

    private sealed class ActiveIoCommand(SlowCommand operation)
    {
        public SlowCommand Operation { get; } = operation;
        public CancellationTokenSource Cancellation { get; } = new();
        public TaskCompletionSource<Reply> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int WaiterCount { get; set; }
        public bool WorkFinished { get; set; }
    }

    /// <summary>Executes journal commands without retaining the journal gate across slow built-in I/O.</summary>
    public Reply Execute(Command command, ProjectContext? resolvedProject = null) =>
        ExecuteAsync(command, resolvedProject).GetAwaiter().GetResult();

    public Task<Reply> ExecuteAsync(Command command, ProjectContext? resolvedProject = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAsyncCore(command, resolvedProject, null, cancellationToken);

    /// <summary>Client authorization is checked before preparation and again before a slow result is returned or committed.</summary>
    public Reply ExecuteForClient(string token, Command command) =>
        ExecuteForClientAsync(token, command).GetAwaiter().GetResult();

    public Task<Reply> ExecuteForClientAsync(string token, Command command,
        CancellationToken cancellationToken = default) =>
        ExecuteAsyncCore(command, null, token, cancellationToken);

    private async Task<Reply> ExecuteAsyncCore(Command command, ProjectContext? resolvedProject,
        string? clientToken, CancellationToken cancellationToken)
    {
        ActiveIoCommand? activeCommand = null;
        var startWork = false;

        void JoinSlowCommand(SlowCommand operation)
        {
            if (!activeIoCommands.TryGetValue(command.Id, out activeCommand))
            {
                activeCommand = new ActiveIoCommand(operation);
                activeIoCommands.Add(command.Id, activeCommand);
                startWork = true;
            }
            activeCommand.WaiterCount++;
        }

        lock (gate)
        {
            if (clientToken != null) ClientForToken(clientToken);
            if (state.Receipts.TryGetValue(command.Id, out var saved)) return saved;
            if (ExpectedRunChanged(command, state.Run))
                return ExecuteLocked(command, resolvedProject);

            var text = command.Text.Trim();
            if (!HasTypedCommand(command) && IsSlowBuiltIn(text))
            {
                // Match registered commands at their existing precedence point before entering a built-in path.
                if (registeredCommands.FirstOrDefault(registered => registered.Matches(text)) is { } registered)
                    return registered.Handle(text, state.Run);
                if (text == "/changes" && state.Project == null)
                    return new("Select a Git project to inspect changes.", state.Run);
                if (text.StartsWith("/changes ", StringComparison.Ordinal))
                    return new("Use /changes for the selected project worktree; task scopes are unsupported until the desktop integration binds them.", state.Run);

                var kind = text == "/doctor" ? SlowCommandKind.Doctor : SlowCommandKind.Changes;
                var snapshot = CloneState(state);
                var operation = new SlowCommand(kind, snapshot, kind == SlowCommandKind.Doctor ? CaptureDoctorBasis(snapshot) : null,
                    stateRevision, snapshot.Project, text);
                JoinSlowCommand(operation);
            }
            else
            {
                if (!HasTypedCommand(command) && IsSlowExternalCommand(text))
                {
                    if (registeredCommands.FirstOrDefault(registered => registered.Matches(text)) is { } registered)
                        return registered.Handle(text, state.Run);
                    if (text.StartsWith("/compare-fixture", StringComparison.Ordinal) &&
                        !string.Equals(Environment.GetEnvironmentVariable("HARNESS_FIXTURE_COMPARE"), "1", StringComparison.Ordinal))
                        return CompareFixtureCommand(command.Id, text, state.Run);
                    var kind = text.StartsWith("/handoff", StringComparison.Ordinal)
                        ? SlowCommandKind.Handoff : SlowCommandKind.FixtureComparison;
                    var snapshot = CloneState(state);
                    FixtureComparisonInput? comparisonInput = null;
                    if (kind == SlowCommandKind.FixtureComparison)
                    {
                        comparisonInput = PrepareFixtureComparison(snapshot, text, out var validationReply);
                        if (comparisonInput == null) return validationReply!;
                    }
                    var operation = new SlowCommand(kind, snapshot, null, stateRevision, snapshot.Project, text, comparisonInput);
                    JoinSlowCommand(operation);
                }
                else return ExecuteLocked(command, resolvedProject);
            }
        }

        if (activeCommand == null)
            throw new InvalidOperationException("Slow command reservation was not created.");

        if (startWork)
            _ = RunSlowCommandAsync(activeCommand, command, resolvedProject, clientToken);

        try
        {
            var shared = await activeCommand.Completion.Task.WaitAsync(cancellationToken);
            lock (gate)
            {
                if (clientToken != null) ClientForToken(clientToken);
                if (state.Receipts.TryGetValue(command.Id, out var saved)) return saved;
                if (ExpectedRunChanged(command, state.Run)) return ExecuteLocked(command, resolvedProject);
                if (activeCommand.Operation.Kind == SlowCommandKind.Changes &&
                    !Equals(state.Project, activeCommand.Operation.Project))
                    return new("The selected project changed while /changes was running; retry the inspection.", state.Run);
                if (activeCommand.Operation.Kind == SlowCommandKind.Handoff &&
                    activeCommand.Operation.Text.StartsWith("/handoff preview", StringComparison.Ordinal) &&
                    state.Run?.Id != activeCommand.Operation.Snapshot.Run?.Id)
                    return new("The selected run changed while the handoff preview was running; retry the preview.", state.Run);
                return shared;
            }
        }
        finally
        {
            ReleaseSlowCommandWaiter(activeCommand);
        }
    }

    private async Task RunSlowCommandAsync(ActiveIoCommand activeCommand, Command command,
        ProjectContext? resolvedProject, string? clientToken)
    {
        var operation = activeCommand.Operation;
        var cancellationToken = activeCommand.Cancellation.Token;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            Reply reply;
            if (operation!.Kind == SlowCommandKind.Doctor)
            {
                var observation = await ProbeDoctorAsync(operation.Snapshot, cancellationToken);
                lock (gate)
                {
                    if (clientToken != null) ClientForToken(clientToken);
                    if (state.Receipts.TryGetValue(command.Id, out var saved)) reply = saved;
                    else if (!SameDoctorBasis(operation.DoctorBasis!, state))
                        reply = new("Readiness inputs changed while /doctor was running; retry /doctor against the current run.", state.Run);
                    else
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        reply = ApplyDoctor(command.Id, observation);
                    }
                }
            }
            else if (operation.Kind == SlowCommandKind.Changes)
            {
                reply = await InspectChangesAsync(operation, command, cancellationToken);
                lock (gate)
                {
                    if (clientToken != null) ClientForToken(clientToken);
                    if (!Equals(state.Project, operation.Project))
                        reply = new("The selected project changed while /changes was running; retry the inspection.", state.Run);
                    else if (ExpectedRunChanged(command, state.Run))
                        reply = ExecuteLocked(command, resolvedProject);
                }
            }
            else if (operation.Kind == SlowCommandKind.Handoff)
            {
                reply = await ExecuteHandoffAsync(operation, command, clientToken, cancellationToken);
            }
            else
            {
                reply = await ExecuteFixtureComparisonAsync(operation, command, clientToken, cancellationToken);
            }
            activeCommand.Completion.TrySetResult(reply);
        }
        catch (Exception error)
        {
            activeCommand.Completion.TrySetException(error);
            _ = activeCommand.Completion.Task.Exception;
        }
        finally
        {
            lock (gate)
            {
                if (activeIoCommands.TryGetValue(command.Id, out var current) && ReferenceEquals(current, activeCommand))
                    activeIoCommands.Remove(command.Id);
                activeCommand.WorkFinished = true;
            }
        }
    }

    private void ReleaseSlowCommandWaiter(ActiveIoCommand activeCommand)
    {
        CancellationTokenSource? cancel = null;
        lock (gate)
        {
            activeCommand.WaiterCount--;
            if (activeCommand.WaiterCount == 0 && !activeCommand.WorkFinished)
                cancel = activeCommand.Cancellation;
        }
        cancel?.Cancel();
    }

    private static bool HasTypedCommand(Command command) => command.SelectProject != null || command.EditProject != null ||
        command.SaveProfile != null || command.LoadPlanningSkill != null;

    private static bool IsSlowBuiltIn(string text) => text is "/doctor" or "/changes" ||
        text.StartsWith("/changes ", StringComparison.Ordinal);

    private static bool IsSlowExternalCommand(string text) => text is "/handoff" or "/compare-fixture" ||
        text.StartsWith("/handoff ", StringComparison.Ordinal) || text.StartsWith("/compare-fixture ", StringComparison.Ordinal);

    private static bool ExpectedRunChanged(Command command, FixtureRun? run) =>
        command.ExpectedRunId is { } expected && expected != run?.Id;

    private static State CloneState(State source) =>
        JsonSerializer.Deserialize<State>(JsonSerializer.SerializeToUtf8Bytes(source))
        ?? throw new InvalidDataException("Unable to snapshot the fixture journal state.");

    private static DoctorBasis CaptureDoctorBasis(State snapshot)
    {
        var backend = (snapshot.SandboxBackends ?? []).FirstOrDefault(item => item.Id == "docker");
        return new(snapshot.Run?.Id, snapshot.Run?.Lifecycle, snapshot.PlanRevision, snapshot.PlanPolicyRevision,
            snapshot.Project, JsonSerializer.Serialize(snapshot.Plan), JsonSerializer.Serialize(snapshot.IsolationRequirements),
            JsonSerializer.Serialize(backend));
    }

    private static bool SameDoctorBasis(DoctorBasis basis, State current)
    {
        var latest = CaptureDoctorBasis(current);
        return basis.RunId == latest.RunId && basis.Lifecycle == latest.Lifecycle &&
            basis.PlanRevision == latest.PlanRevision && basis.PlanPolicyRevision == latest.PlanPolicyRevision &&
            Equals(basis.Project, latest.Project) && basis.Plan == latest.Plan && basis.Isolation == latest.Isolation &&
            basis.Backend == latest.Backend;
    }

    private Reply ApplyDoctor(Guid commandId, DoctorObservation observation)
    {
        var backends = (state.SandboxBackends ?? []).ToList();
        var previousBackend = backends.FirstOrDefault(item => item.Id == observation.Backend.Id);
        var run = state.Run;
        if (observation.BackendChanged)
        {
            backends.RemoveAll(item => item.Id == observation.Backend.Id);
            backends.Add(observation.Backend);
            if (previousBackend is { Available: true } && !observation.Backend.Available && run != null)
                run = Append(run, "Sandbox backend unavailable",
                    $"{observation.Backend.Id} is no longer available (missing: {string.Join(", ", observation.Backend.MissingPrerequisites)}); required-isolation targets are held.", null);
            if (run != null)
                run = Append(run, "Sandbox backend discovered", observation.Backend.Available
                    ? $"{observation.Backend.Id} available for {observation.Backend.Configuration ?? "the selected image"}."
                    : $"{observation.Backend.Id} unavailable (missing: {string.Join(", ", observation.Backend.MissingPrerequisites)}).", null);
        }
        foreach (var (target, reason) in observation.Holds)
        {
            if (run == null) break;
            var previous = run.Events.LastOrDefault(item => item.Kind == "Task held" && item.Target == target);
            if (previous?.Text != reason) run = Append(run, "Task held", reason, target);
        }
        var reply = new Reply(DescribeDoctor(observation.Report), run, Readiness: observation.Report);
        Save(state with
        {
            SandboxBackends = backends.ToArray(),
            Run = run,
            Receipts = new(state.Receipts) { [commandId] = reply }
        });
        return reply;
    }

    private async Task<Reply> InspectChangesAsync(SlowCommand operation, Command command,
        CancellationToken cancellationToken)
    {
        if (operation.Project == null) return new("Select a Git project to inspect changes.", operation.Snapshot.Run);
        try
        {
            var report = await WorktreeChanges.QueryAsync(operation.Project.Root, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return new(DescribeChanges(report), operation.Snapshot.Run, Changes: report);
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            return new($"Changes inspection failed: {error.Message}", operation.Snapshot.Run);
        }
    }
}
