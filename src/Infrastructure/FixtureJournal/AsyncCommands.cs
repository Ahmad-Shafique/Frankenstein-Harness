using System.Text.Json;
using Harness.Core;

namespace Harness.Infrastructure;

public sealed partial class FixtureJournal
{
    private sealed record SlowCommand(
        SlowCommandKind Kind,
        byte[] SnapshotBytes,
        DoctorBasis? DoctorBasis,
        long StateRevision,
        ProjectContext? Project,
        FixtureRun? CapturedRun,
        string Text,
        FixtureComparisonInput? ComparisonInput = null);

    private sealed record DoctorBasis(
        Guid? RunId,
        RunLifecycle? Lifecycle,
        int PlanRevision,
        long? PlanPolicyRevision,
        ProjectContext? Project,
        PlannedTask[]? Plan,
        Dictionary<string, IsolationRequirement>? IsolationRequirements,
        SandboxBackend[]? SandboxBackends);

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
            if (HasTypedCommand(command))
                return ExecuteLocked(command, resolvedProject);

            var text = command.Text.Trim();
            if (registeredCommands.FirstOrDefault(registered => registered.Matches(text)) is { } registered)
                return registered.Handle(text, state.Run);

            if (builtInCommands.TryMatch(this, text, out var builtIn))
            {
                if (!builtIn!.IsSlow)
                    return builtIn.FastHandler!(this, command.Id, text, state.Run);

                var kind = builtIn.SlowKind!.Value;
                if (kind == SlowCommandKind.Changes)
                {
                    if (text == "/changes" && state.Project == null)
                        return new("Select a Git project to inspect changes.", state.Run);
                    if (text.StartsWith("/changes ", StringComparison.Ordinal))
                        return new("Use /changes for the selected project worktree; task scopes are unsupported until the desktop integration binds them.", state.Run);
                }

                FixtureComparisonInput? comparisonInput = null;
                if (kind == SlowCommandKind.FixtureComparison)
                {
                    if (!string.Equals(Environment.GetEnvironmentVariable("HARNESS_FIXTURE_COMPARE"), "1", StringComparison.Ordinal))
                        return CompareFixtureCommand(command.Id, text, state.Run);
                    comparisonInput = PrepareFixtureComparison(state, text, out var validationReply);
                    if (comparisonInput == null) return validationReply!;
                }

                var operation = new SlowCommand(
                    kind,
                    serializedState,
                    kind == SlowCommandKind.Doctor ? CaptureDoctorBasis(state) : null,
                    stateRevision,
                    state.Project,
                    state.Run,
                    text,
                    comparisonInput);
                JoinSlowCommand(operation);
            }
            else
            {
                return PlainTextDirectionCommand(command.Id, text, state.Run);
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
                    state.Run?.Id != activeCommand.Operation.CapturedRun?.Id)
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
            if (operation.Kind == SlowCommandKind.Doctor)
            {
                var snapshot = DeserializeSnapshot(operation.SnapshotBytes);
                var observation = await ProbeDoctorAsync(snapshot, cancellationToken);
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
                reply = await InspectChangesAsync(operation, cancellationToken);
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

    private static bool ExpectedRunChanged(Command command, FixtureRun? run) =>
        command.ExpectedRunId is { } expected && expected != run?.Id;

    private static State DeserializeSnapshot(byte[] snapshotBytes) =>
        JsonSerializer.Deserialize<State>(snapshotBytes)
        ?? throw new InvalidDataException("Unable to snapshot the fixture journal state.");

    private static DoctorBasis CaptureDoctorBasis(State snapshot) => new(
        snapshot.Run?.Id,
        snapshot.Run?.Lifecycle,
        snapshot.PlanRevision,
        snapshot.PlanPolicyRevision,
        snapshot.Project,
        snapshot.Plan,
        snapshot.IsolationRequirements,
        snapshot.SandboxBackends);

    private static bool SameDoctorBasis(DoctorBasis basis, State current)
    {
        if (basis.RunId != current.Run?.Id ||
            basis.Lifecycle != current.Run?.Lifecycle ||
            basis.PlanRevision != current.PlanRevision ||
            basis.PlanPolicyRevision != current.PlanPolicyRevision ||
            !Equals(basis.Project, current.Project))
            return false;

        if (!ReferenceEquals(basis.Plan, current.Plan) && !PlanEquivalent(basis.Plan, current.Plan))
            return false;
        if (!ReferenceEquals(basis.IsolationRequirements, current.IsolationRequirements) &&
            !IsolationEquivalent(basis.IsolationRequirements, current.IsolationRequirements))
            return false;
        if (!ReferenceEquals(basis.SandboxBackends, current.SandboxBackends) &&
            !DockerBackendEquivalent(basis.SandboxBackends, current.SandboxBackends))
            return false;
        return true;
    }

    private static bool PlanEquivalent(PlannedTask[]? left, PlannedTask[]? right)
    {
        if (left == null && right == null) return true;
        if (left == null || right == null || left.Length != right.Length) return false;
        for (var i = 0; i < left.Length; i++)
        {
            var a = left[i];
            var b = right[i];
            if (a.Id != b.Id || a.Outcome != b.Outcome || a.Acceptance != b.Acceptance ||
                a.EstimatedMinutes != b.EstimatedMinutes || a.ReviewEstimatedMinutes != b.ReviewEstimatedMinutes ||
                !ListEquivalent(a.Prerequisites, b.Prerequisites) ||
                !ListEquivalent(a.ExclusiveResources, b.ExclusiveResources) ||
                !ListEquivalent(a.Files, b.Files) ||
                !ListEquivalent(a.RequiredCapabilities, b.RequiredCapabilities))
                return false;
        }
        return true;
    }

    private static bool ListEquivalent(IReadOnlyList<string>? left, IReadOnlyList<string>? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null || left.Count != right.Count) return false;
        for (var i = 0; i < left.Count; i++)
            if (!string.Equals(left[i], right[i], StringComparison.Ordinal)) return false;
        return true;
    }

    private static bool IsolationEquivalent(Dictionary<string, IsolationRequirement>? left,
        Dictionary<string, IsolationRequirement>? right)
    {
        if ((left?.Count ?? 0) != (right?.Count ?? 0)) return false;
        if (left == null || right == null) return true;
        foreach (var (key, value) in left)
            if (!right.TryGetValue(key, out var other) || other != value) return false;
        return true;
    }

    private static bool DockerBackendEquivalent(SandboxBackend[]? left, SandboxBackend[]? right)
    {
        var a = (left ?? []).FirstOrDefault(item => item.Id == "docker");
        var b = (right ?? []).FirstOrDefault(item => item.Id == "docker");
        if (a == null && b == null) return true;
        if (a == null || b == null) return false;
        return a.Id == b.Id && a.Available == b.Available && a.Configuration == b.Configuration &&
            a.MissingPrerequisites.AsSpan().SequenceEqual(b.MissingPrerequisites);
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

    private async Task<Reply> InspectChangesAsync(SlowCommand operation, CancellationToken cancellationToken)
    {
        if (operation.Project == null) return new("Select a Git project to inspect changes.", operation.CapturedRun);
        try
        {
            var report = await WorktreeChanges.QueryAsync(operation.Project.Root, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return new(DescribeChanges(report), operation.CapturedRun, Changes: report);
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            return new($"Changes inspection failed: {error.Message}", operation.CapturedRun);
        }
    }
}
