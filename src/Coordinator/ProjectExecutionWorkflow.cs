using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

internal static class ProjectExecutionWorkflow
{
    private const int MaximumTaskContextBytes = 24 * 1024;
    private const int MaximumFileBytes = 256 * 1024;
    private const int MaximumProposalBytes = 256 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private sealed record FileValue(string Path, string Content);

    public static async Task<ProjectExecutionOutcome> RunAsync(FixtureRun run, FixtureJournal journal,
        Func<ProviderConnection, IModelConnection> connect, string scratch, CancellationToken cancellationToken,
        string? hold = null, ISandboxExecutionBackend? sandboxBackend = null)
    {
        if (!run.ProjectPlanning || !run.ProjectExecution || run.Project is not { } project ||
            run.Models is not { Workers.Length: > 0 } profile || run.RunProviders is not { Length: > 0 } providers ||
            run.ProviderBounds is not { } bounds || run.ExecutionCheck is not { } check ||
            journal.SavedPlan() is not { Length: > 0 } plan)
            throw new InvalidOperationException("The project execution snapshot is incomplete.");
        ValidateCheck(check);

        var requiredTarget = journal.IsolationRequirements()
            .Where(item => item.Value == IsolationRequirement.Required)
            .Select(item => item.Key)
            .FirstOrDefault(target => plan.Any(task => $"task:{task.Id}" == target));
        if (requiredTarget != null && journal.TaskIsolationHoldReason(requiredTarget, check.SandboxImage) is { } holdReason)
        {
            journal.RecordSandboxHold(requiredTarget, holdReason);
            return ProjectExecutionOutcome.Held;
        }

        var connections = providers.Select(connect).ToArray();
        var catalog = new ModelCatalog();
        var snapshots = await Task.WhenAll(connections.Select(connection =>
            catalog.LoadAsync(connection, providers.Single(item => item.Id == connection.Id).ManualModelIds, cancellationToken)));
        var available = snapshots.SelectMany(snapshot => snapshot.Models).Select(item => item.Route).ToHashSet();
        journal.SetRunProviderRoutes(available);
        var router = new ModelRouter(catalog, connections, providers);
        var workerTurns = new TrackedModelTurns(router, journal, bounds,
            "For the assigned task, return only a JSON array of objects with exact Path and complete replacement Content. " +
            "Use only the task's owned files. When repair context is present, resolve its failure against current file contents. " +
            "Do not include Markdown or change other paths.");
        var reviewerTurns = new TrackedModelTurns(router, journal, bounds,
            "Review the proposed task change against its outcome and acceptance check. Return only approve or reject.");
        var integrationRef = $"refs/heads/harness/run-{run.Id:N}";
        Directory.CreateDirectory(scratch);
        await EnsureIntegrationRefAsync(project, integrationRef);
        await RecoverPublicationAsync(journal, project, scratch, integrationRef, cancellationToken);

        var completed = journal.TaskPublications().Where(item => item.Published).Select(item => item.Task)
            .Concat(journal.Snapshot()!.Events.Where(item => item.Text.StartsWith("integrated ", StringComparison.Ordinal))
                .Select(item => item.Text.Split(' ', 3)[1]))
            .ToHashSet(StringComparer.Ordinal);
        if (completed.Any(id => !plan.Any(task => task.Id == id)))
            throw new InvalidDataException("The journal contains an integration for a task outside the saved plan.");
        var remaining = plan.Where(task => !completed.Contains(task.Id))
            .Select(task => task with { Prerequisites = task.Prerequisites.Where(id => !completed.Contains(id)).ToArray() })
            .ToArray();
        var workerLimit = journal.Execute(new(Guid.NewGuid(), "/workers")).Workers?.Limit ?? 1;
        var runner = new CodingRun(project.Root, scratch, integrationRef, workerLimit);
        var definitions = new List<CodingTask>(remaining.Length);
        var resumedCandidates = new Dictionary<string, string>(StringComparer.Ordinal);
        var resumedTrees = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var task in remaining)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (task.Files is not { Count: > 0 } || task.Files.Distinct(StringComparer.Ordinal).Count() != task.Files.Count)
                throw new InvalidDataException($"Task {task.Id} has no unique file ownership list.");

            var target = $"task:{task.Id}";
            var workerIndex = Array.FindIndex(plan, candidate => candidate.Id == task.Id) % profile.Workers.Length;
            var workerCapabilities = (task.RequiredCapabilities ?? [])
                .Append(ModelCapabilities.StructuredOutput)
                .Distinct(StringComparer.Ordinal).ToArray();
            var defaultRoute = router.SelectPoolRoute(profile.Workers, workerIndex, workerCapabilities);
            var currentHead = await CodingRun.Git(project.Root, "rev-parse", "--verify", integrationRef);
            var savedCandidate = journal.WorkerCandidates().LastOrDefault(candidate => candidate.Task == task.Id);
            if (savedCandidate != null)
            {
                if (await CodingRun.Git(project.Root, "rev-parse", "--verify", $"{savedCandidate.Commit}^") != savedCandidate.Base ||
                    (await GitIntegration.RunAsync(project.Root, "merge-base", "--is-ancestor", savedCandidate.Base, currentHead)).ExitCode != 0)
                    throw new InvalidDataException($"The saved candidate for task {task.Id} no longer descends from the integration head.");
                var changed = (await CodingRun.Git(project.Root, "diff-tree", "--no-commit-id", "--name-only", "-r",
                    savedCandidate.Commit)).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(path => path.TrimEnd('\r'));
                if (changed.Any(path => !task.Files.Contains(path, StringComparer.Ordinal)))
                    throw new InvalidDataException($"The saved candidate for task {task.Id} changed an unowned file.");
                await PinCandidateAsync(project.Root, run.Id, savedCandidate, journal);
                resumedCandidates.Add(task.Id, savedCandidate.Commit);
            }
            var savedAction = journal.ActionsFor(target).LastOrDefault(action => action.VerifiedSha256 == null ||
                action.WorkspacePath != null && Directory.Exists(action.WorkspacePath));
            var resumedTree = savedCandidate == null
                ? await ResolveResumedTreeAsync(task, savedAction, project, scratch, integrationRef, journal)
                : null;
            if (resumedTree != null) resumedTrees.Add(task.Id, resumedTree);
            definitions.Add(new CodingTask(task,
                (tree, waitWithoutSlot) => WorkAsync(tree, task, defaultRoute, target, waitWithoutSlot),
                tree => CheckCandidateAsync(tree, task),
                profile.Reviewer == null ? null : (tree, revision, waitWithoutSlot) =>
                    ReviewAsync(tree, task, revision, waitWithoutSlot),
                (tree, repair, waitWithoutSlot) => WorkAsync(tree, task, defaultRoute, target, waitWithoutSlot, repair)));
        }

        if (definitions.Count > 0)
        {
            var passed = await runner.ExecuteAsync(definitions, message => journal.RecordCodingEvent(message),
                checkpoint: () => journal.WaitUntilRunningAsync(cancellationToken), journal: journal,
                resumedCandidates: resumedCandidates, resumedTrees: resumedTrees,
                beforeTaskPublication: (taskId, intent) =>
                {
                    journal.RecordTaskPublication(taskId, intent);
                    return hold == "--hold-task-before-ref" ? Task.Delay(Timeout.Infinite, cancellationToken) : Task.CompletedTask;
                },
                afterTaskPublication: (taskId, intent) =>
                {
                    if (hold == "--hold-task-after-ref") return Task.Delay(Timeout.Infinite, cancellationToken);
                    journal.MarkTaskPublished(taskId, intent.Candidate);
                    return Task.CompletedTask;
                },
                candidateReady: async candidate =>
                {
                    var candidateTask = remaining.SingleOrDefault(task => task.Id == candidate.Task)
                        ?? throw new InvalidDataException("The candidate task is outside the remaining plan.");
                    var changed = (await CodingRun.Git(project.Root, "diff-tree", "--no-commit-id", "--name-only", "-r",
                        candidate.Commit)).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(path => path.TrimEnd('\r'));
                    if (changed.Any(path => !candidateTask.Files!.Contains(path, StringComparer.Ordinal)))
                        throw new InvalidDataException("The committed worker candidate changed an unowned file.");
                    var current = await CodingRun.Git(project.Root, "rev-parse", "--verify", integrationRef);
                    if ((await GitIntegration.RunAsync(project.Root, "merge-base", "--is-ancestor", candidate.Base, current)).ExitCode != 0)
                        throw new InvalidDataException("The worker candidate base is outside the current integration history.");
                    journal.RecordWorkerCandidate(candidate);
                    await PinCandidateAsync(project.Root, run.Id, candidate, journal);
                },
                retainInterruptedWorktree: () => remaining.SelectMany(task => journal.ActionsFor($"task:{task.Id}"))
                    .Any(action => action.Approval != ApprovalDecision.Denied && action.WorkspacePath != null &&
                        Directory.Exists(action.WorkspacePath)),
                pauseDispatch: journal.PlanRevisionRequestedAtBoundary,
                cancellationToken: cancellationToken);
            if (!passed)
            {
                if (journal.PlanRevisionNeeded())
                {
                    var revised = await ProjectPlanningWorkflow.ReviseAsync(journal.Snapshot() ?? run, journal,
                        connect, cancellationToken);
                    if (revised)
                        return await RunAsync(journal.Snapshot() ?? run, journal, connect, scratch,
                            cancellationToken, hold, sandboxBackend);
                }
                return ProjectExecutionOutcome.Rejected;
            }
        }

        var current = await CodingRun.Git(project.Root, "rev-parse", "--verify", integrationRef);
        if (!await RunFinalCheckAsync(project.Root, scratch, run.Id, current, check, journal, cancellationToken,
                sandboxBackend, requiredTarget))
            return ProjectExecutionOutcome.Rejected;
        journal.RecordCodingEvent($"project plan integrated {current}");
        return ProjectExecutionOutcome.Completed;

        async Task WorkAsync(string tree, PlannedTask assigned, ModelRoute workerRoute, string actionTarget,
            Func<Func<Task>, Task> waitWithoutSlot, CandidateRepairContext? repair = null)
        {
            var action = journal.ActionsFor(actionTarget).LastOrDefault(item => item.WorkspacePath == tree);
            if (action != null)
            {
                await ApplyActionAsync(action, tree, assigned, actionTarget, waitWithoutSlot);
                return;
            }

            var before = await ReadFilesAsync(tree, assigned.Files!, cancellationToken);
            var taskBase = await CodingRun.Git(tree, "rev-parse", "HEAD");
            var steering = journal.Pending(actionTarget);
            var actions = journal.ActionsFor(actionTarget);
            object? repairHint = null;
            if (repair != null)
            {
                var diffArguments = new[]
                    { "diff", "--no-ext-diff", "--no-color", $"{repair.FailedCandidate}^", repair.FailedCandidate, "--" }
                    .Concat(assigned.Files!).ToArray();
                var failedChange = await CodingRun.Git(tree, diffArguments);
                if (failedChange.Length > 2_048) failedChange = failedChange[..2_048] + "\n[repair diff truncated]";
                repairHint = new
                {
                    reason = repair.Reason,
                    failedCandidate = repair.FailedCandidate,
                    failedChange
                };
            }
            var context = JsonSerializer.Serialize(new
            {
                goal = journal.Snapshot()?.Goal ?? run.Goal,
                task = assigned,
                files = before,
                baseRevision = taskBase,
                direction = steering,
                completedActionIds = actions.Where(action => action.VerifiedSha256 != null).Select(action => action.Id),
                pendingActionIds = actions.Where(action => action.VerifiedSha256 == null).Select(action => action.Id),
                repair = repairHint,
                project = new { project.BaseCommit, integrationRef }
            });
            string CompactTaskContext() => CompactJson.Serialize(new
            {
                goal = journal.Snapshot()?.Goal ?? run.Goal,
                task = new
                {
                    assigned.Id,
                    assigned.Outcome,
                    assigned.Prerequisites,
                    assigned.Acceptance,
                    assigned.RequiredCapabilities
                },
                baseRevision = taskBase,
                files = before,
                steering = steering.Select(item => new { item.Number, item.Kind, item.Text, item.Target, item.MessageId, item.ActionId }),
                completedActionIds = actions.Where(action => action.VerifiedSha256 != null).Select(action => action.Id),
                pendingActionIds = actions.Where(action => action.VerifiedSha256 == null).Select(action => action.Id),
                repair = repairHint,
                project = new { baseCommit = project.BaseCommit, integrationRef }
            });
            if (Encoding.UTF8.GetByteCount(context) > MaximumTaskContextBytes)
                context = CompactTaskContext();
            if (Encoding.UTF8.GetByteCount(context) > MaximumTaskContextBytes)
                throw new InvalidDataException($"Task {assigned.Id} exceeds the bounded project context size.");
            var (actualRoute, turn) = await workerTurns.TurnAsync(workerRoute, context, "worker", assigned.Id,
                cancellationToken, _ => CompactTaskContext(),
                (assigned.RequiredCapabilities ?? []).Append(ModelCapabilities.StructuredOutput)
                    .Distinct(StringComparer.Ordinal).ToArray(),
                $"worker task {assigned.Id} JSON file proposal", waitWithoutSlot,
                profile.Fallbacks?.Worker);
            journal.RecordCodingEvent($"model worker {actualRoute.ConnectionId} {actualRoute.ModelId} {turn.RequestId}",
                target: actionTarget);
            var proposed = JsonSerializer.Deserialize<FileValue[]>(turn.Text, JsonOptions)
                ?? throw new InvalidDataException("The worker response was not a file replacement array.");
            ValidateProposal(assigned, before, proposed);
            var originalJson = JsonSerializer.Serialize(before);
            var proposedJson = JsonSerializer.Serialize(proposed);
            var expectedHash = HashFiles(proposed);
            var originalHash = HashFiles(before);
            var pending = journal.BeginAction(actionTarget, turn.RequestId, "apply approved project file replacements",
                expectedHash, tree, requireApproval: true, proposedText: proposedJson,
                originalSha256: originalHash, originalText: originalJson);
            await ApplyActionAsync(pending, tree, assigned, actionTarget, waitWithoutSlot);
        }

        async Task ApplyActionAsync(ToolAction action, string tree, PlannedTask assigned, string actionTarget,
            Func<Func<Task>, Task> waitWithoutSlot)
        {
            if (action.RunId != run.Id || action.Target != actionTarget || action.WorkspacePath != tree ||
                action.Operation != "apply approved project file replacements" || action.ProposedText == null ||
                action.OriginalText == null || action.OriginalSha256 == null)
                throw new InvalidDataException("The saved project action does not match the assigned worktree.");
            var before = JsonSerializer.Deserialize<FileValue[]>(action.OriginalText, JsonOptions)
                ?? throw new InvalidDataException("The saved project action has no original file snapshot.");
            var proposed = JsonSerializer.Deserialize<FileValue[]>(action.ProposedText, JsonOptions)
                ?? throw new InvalidDataException("The saved project action has no replacement snapshot.");
            ValidateProposal(assigned, before, proposed);
            if (HashFiles(before) != action.OriginalSha256 || HashFiles(proposed) != action.ExpectedSha256)
                throw new InvalidDataException("The saved project action digest changed.");

            var observed = await ReadFilesAsync(tree, assigned.Files!, cancellationToken);
            foreach (var current in observed)
            {
                var original = before.Single(value => value.Path == current.Path).Content;
                var replacement = proposed.Single(value => value.Path == current.Path).Content;
                if (current.Content != original && current.Content != replacement)
                    throw new InvalidDataException("An owned project file changed while the action awaited approval.");
            }
            await waitWithoutSlot(() => journal.WaitForApprovalAsync(action.Id, cancellationToken));
            foreach (var replacement in proposed)
            {
                var targetPath = ResolveFile(tree, replacement.Path);
                var original = before.Single(value => value.Path == replacement.Path).Content;
                var current = await File.ReadAllTextAsync(targetPath, Utf8, cancellationToken);
                if (current == replacement.Content) continue;
                if (current != original) throw new InvalidDataException("An owned project file changed before the approved write.");
                await File.WriteAllTextAsync(targetPath, replacement.Content, Utf8, cancellationToken);
            }
            var verified = await ReadFilesAsync(tree, assigned.Files!, cancellationToken);
            await VerifyScopeAsync(tree, assigned);
            journal.SettleAction(action.Id, HashFiles(verified));
        }

        async Task<bool> CheckCandidateAsync(string tree, PlannedTask assigned)
        {
            var revision = await CodingRun.Git(tree, "rev-parse", "HEAD");
            await journal.WaitUntilRunningAsync(cancellationToken);
            var result = await CheckIntegratedDiffAsync(tree, revision);
            journal.RecordCodingEvent($"candidate check {assigned.Id} {revision} exit {result.ExitCode}", target: assigned.Id);
            return result.ExitCode == 0;
        }

        async Task<bool> ReviewAsync(string tree, PlannedTask assigned, string revision,
            Func<Func<Task>, Task> waitWithoutSlot)
        {
            journal.RecordCodingEvent($"review started {assigned.Id} {revision}", target: assigned.Id);
            try
            {
                var diff = await CodingRun.Git(tree, "show", "--format=", "--no-ext-diff", "--no-renames", revision);
                var input = JsonSerializer.Serialize(new { task = assigned, revision, diff, check = "passed" });
                var compact = CompactJson.Serialize(new
                {
                    task = new { assigned.Id, assigned.Outcome, assigned.Prerequisites, assigned.Acceptance },
                    revision,
                    diff,
                    check = "passed"
                });
                var (actualRoute, turn) = await reviewerTurns.TurnAsync(profile.Reviewer!, input, "reviewer",
                    cancellationToken: cancellationToken, compactInput: _ => compact, waitWithoutSlot: waitWithoutSlot,
                    configuredFallback: profile.Fallbacks?.Reviewer);
                var decision = turn.Text.Trim().Equals("approve", StringComparison.OrdinalIgnoreCase);
                journal.RecordCodingEvent($"model review {actualRoute.ConnectionId} {actualRoute.ModelId} {turn.RequestId} " +
                    (decision ? "approved" : "rejected"), target: assigned.Id);
                journal.RecordCodingEvent($"review ended {assigned.Id} {revision} {(decision ? "approved" : "rejected")}",
                    target: assigned.Id);
                return decision;
            }
            catch
            {
                journal.RecordCodingEvent($"review ended {assigned.Id} {revision} failed", target: assigned.Id);
                throw;
            }
        }
    }

    internal static Task<GitResult> CheckIntegratedDiffAsync(string tree, string revision) =>
        GitIntegration.RunAsync(tree, "diff", "--check", revision + "^1", revision, "--");

    internal static void ValidateCheck(ProjectCheck check)
    {
        if (check.SandboxImage != null)
        {
            if (!DockerSandboxBackend.ValidImageReference(check.SandboxImage) ||
                string.IsNullOrWhiteSpace(check.Executable) || check.Executable.Any(char.IsControl) ||
                check.Arguments == null || check.Arguments.Any(argument => argument == null || argument.Any(char.IsControl)))
                throw new InvalidDataException("Choose a valid sandbox image and command for the project check.");
            return;
        }
        var executable = Path.IsPathFullyQualified(check.Executable) && File.Exists(check.Executable) &&
            (OperatingSystem.IsWindows()
                ? string.Equals(Path.GetExtension(check.Executable), ".exe", StringComparison.OrdinalIgnoreCase)
                : HasUnixExecutePermission(check.Executable));
        if (!executable || check.Arguments == null || check.Arguments.Any(argument => argument == null))
            throw new InvalidDataException("Choose an existing executable by absolute path and an argument array for the project check.");
    }

    private static bool HasUnixExecutePermission(string path)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return false;
        try
        {
            return (File.GetUnixFileMode(path) &
                (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    internal static async Task<bool> RunFinalCheckAsync(string repository, string scratch, Guid runId,
        string revision, ProjectCheck check, FixtureJournal journal, CancellationToken cancellationToken,
        ISandboxExecutionBackend? sandboxBackend = null, string? requiredTarget = null)
    {
        var tree = FinalCheckTreePath(runId);
        await PrepareFinalCheckTreeAsync(repository, runId, tree);
        try
        {
            await CodingRun.Git(repository, "worktree", "add", "--detach", "--", tree, revision);
            await journal.WaitUntilRunningAsync(cancellationToken);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            try
            {
                SandboxExecutionResult? sandboxResult = null;
                var discovered = check.SandboxImage == null ? null : journal.SandboxBackends()
                    .FirstOrDefault(item => item.Id == "docker" && item.Available &&
                        (item.Configuration == null || item.Configuration == check.SandboxImage));
                var useSandbox = sandboxBackend != null && check.SandboxImage != null && discovered != null;
                if (requiredTarget != null && !useSandbox)
                {
                    var unavailable = discovered ?? new SandboxBackend("docker", false,
                        ["required sandbox image is not available"], check.SandboxImage);
                    throw new SandboxBackendUnavailableException(
                        $"Docker sandbox for {requiredTarget} is unavailable.", unavailable, requiredTarget);
                }
                if (useSandbox)
                    sandboxResult = await sandboxBackend!.ExecuteAsync(new SandboxExecutionRequest(
                        requiredTarget ?? "task:project-check", tree, tree, check.SandboxImage!,
                        check.Executable, check.Arguments, NetworkAccess: false, CredentialTargets: [], ProcessLimit: 64),
                        timeout.Token);
                else if (check.SandboxImage != null)
                {
                    var missing = journal.SandboxBackends().FirstOrDefault(item => item.Id == "docker")?.MissingPrerequisites ??
                        ["sandbox backend has not been discovered"];
                    journal.RecordCodingEvent($"optional sandbox unavailable for final project check ({string.Join("; ", missing)}); running on coordinator host");
                }
                var result = sandboxResult == null
                    ? await SupervisedProcess.RunAsync(SupervisedProcess.StartInfo(check.Executable, tree, check.Arguments), timeout.Token)
                    : new GitResult(sandboxResult.ExitCode, sandboxResult.Output, sandboxResult.Error);
                var head = await CodingRun.Git(tree, "rev-parse", "HEAD");
                var dirty = (await CodingRun.Git(tree, "status", "--porcelain")).Length != 0;
                var passed = result.ExitCode == 0 && head == revision && !dirty;
                journal.RecordCodingEvent($"final project check {revision} exit {result.ExitCode}" +
                    (sandboxResult != null ? " sandbox docker" : "") +
                    (dirty ? " changed the verification worktree" : "") + (head != revision ? " changed HEAD" : ""));
                return passed;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                journal.RecordCodingEvent($"final project check {revision} timed out");
                return false;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                journal.RecordCodingEvent($"final project check {revision} did not start");
                return false;
            }
        }
        finally
        {
            await CleanupFinalCheckTreeAsync(repository, runId, tree);
        }
    }

    internal static string FinalCheckTreePath(Guid runId) =>
        Path.Combine(Path.GetTempPath(), "hfc-" + runId.ToString("N"), "worktree");

    private static async Task PrepareFinalCheckTreeAsync(string repository, Guid runId, string tree)
    {
        var fullTree = Path.GetFullPath(tree);
        var owner = Path.GetDirectoryName(fullTree)!;
        var marker = Path.Combine(owner, ".harness-final-check");
        var markerValue = Path.GetFullPath(repository) + "\n" + runId.ToString("N");

        if (Directory.Exists(owner))
        {
            if (!File.Exists(marker) || !string.Equals(await File.ReadAllTextAsync(marker), markerValue, StringComparison.Ordinal))
            {
                if (Directory.EnumerateFileSystemEntries(owner).Any())
                    throw new IOException("The short final-check worktree path is already in use.");
                Directory.Delete(owner);
            }
            else
            {
                var listed = (await GitIntegration.RunAsync(repository, "worktree", "list", "--porcelain")).RequireSuccess();
                if (listed.Contains(fullTree, PathComparison.Host))
                    (await GitIntegration.RunAsync(repository, "worktree", "remove", "--force", "--", fullTree)).RequireSuccess();
                if (Directory.Exists(fullTree)) Directory.Delete(fullTree, recursive: true);
                File.Delete(marker);
                Directory.Delete(owner);
            }
        }

        Directory.CreateDirectory(owner);
        await File.WriteAllTextAsync(marker, markerValue);
    }

    private static async Task CleanupFinalCheckTreeAsync(string repository, Guid runId, string tree)
    {
        var fullTree = Path.GetFullPath(tree);
        var owner = Path.GetDirectoryName(fullTree)!;
        var marker = Path.Combine(owner, ".harness-final-check");
        var markerValue = Path.GetFullPath(repository) + "\n" + runId.ToString("N");
        var listed = (await GitIntegration.RunAsync(repository, "worktree", "list", "--porcelain")).RequireSuccess();
        if (listed.Contains(fullTree, PathComparison.Host))
            (await GitIntegration.RunAsync(repository, "worktree", "remove", "--force", "--", fullTree)).RequireSuccess();

        if (File.Exists(marker) && string.Equals(await File.ReadAllTextAsync(marker), markerValue, StringComparison.Ordinal))
        {
            if (Directory.Exists(fullTree)) Directory.Delete(fullTree, recursive: true);
            File.Delete(marker);
            if (Directory.Exists(owner) && !Directory.EnumerateFileSystemEntries(owner).Any()) Directory.Delete(owner);
        }
    }

    private static async Task EnsureIntegrationRefAsync(ProjectContext project, string integrationRef)
    {
        var actual = await GitIntegration.RunAsync(project.Root, "rev-parse", "--verify", "--end-of-options",
            integrationRef + "^{commit}");
        if (actual.ExitCode == 0)
        {
            if ((await GitIntegration.RunAsync(project.Root, "merge-base", "--is-ancestor", project.BaseCommit, integrationRef)).ExitCode != 0)
                throw new InvalidDataException("The project integration ref no longer descends from the selected base.");
            return;
        }
        await CodingRun.Git(project.Root, "update-ref", integrationRef, project.BaseCommit, new string('0', project.BaseCommit.Length));
    }

    internal static async Task RecoverPublicationAsync(FixtureJournal journal, ProjectContext project, string scratch,
        string integrationRef, CancellationToken cancellationToken)
    {
        var pending = journal.TaskPublications().SingleOrDefault(publication => !publication.Published);
        if (pending == null) return;
        var intent = pending.Intent;
        if (intent.Ref != integrationRef || !IsUnder(scratch, intent.Worktree))
            throw new InvalidDataException("The task publication does not belong to this project run.");
        await journal.WaitUntilRunningAsync(cancellationToken);
        if (Directory.Exists(intent.Worktree) &&
            (await CodingRun.Git(intent.Worktree, "rev-parse", "HEAD") != intent.Candidate ||
             await CodingRun.Git(intent.Worktree, "rev-parse", "--path-format=absolute", "--git-common-dir") !=
             await CodingRun.Git(project.Root, "rev-parse", "--path-format=absolute", "--git-common-dir") ||
             (await CodingRun.Git(intent.Worktree, "status", "--porcelain")).Length != 0))
            throw new InvalidDataException("The task integration worktree changed during recovery.");
        var git = new GitIntegration(project.Root, scratch);
        var mode = await git.ReconcileAsync(intent);
        if (Directory.Exists(intent.Worktree)) await CodingRun.Git(project.Root, "worktree", "remove", "--", intent.Worktree);
        journal.MarkTaskPublished(pending.Task, intent.Candidate);
        journal.RecordCodingEvent($"recovered task integration {pending.Task} {mode}", target: pending.Task);
    }

    private static async Task<string?> ResolveResumedTreeAsync(PlannedTask task, ToolAction? action, ProjectContext project,
        string scratch, string integrationRef, FixtureJournal journal)
    {
        var start = journal.Snapshot()!.Events.LastOrDefault(item => item.Text.StartsWith($"started {task.Id} ", StringComparison.Ordinal));
        if (start == null) return null;
        var parts = start.Text.Split(' ', 4);
        if (parts.Length != 4 || parts[1] != task.Id) throw new InvalidDataException("The saved worker start event is malformed.");
        var tree = Path.GetFullPath(action?.WorkspacePath ?? parts[3]);
        if (!IsUnder(scratch, tree) || !Directory.Exists(tree) ||
            await CodingRun.Git(tree, "rev-parse", "HEAD") != parts[2] ||
            (await GitIntegration.RunAsync(project.Root, "merge-base", "--is-ancestor", parts[2], integrationRef)).ExitCode != 0 ||
            await CodingRun.Git(project.Root, "rev-parse", "--path-format=absolute", "--git-common-dir") !=
            await CodingRun.Git(tree, "rev-parse", "--path-format=absolute", "--git-common-dir"))
            throw new InvalidDataException("The interrupted worker worktree no longer matches its recorded base or project.");
        return tree;
    }

    private static async Task PinCandidateAsync(string repository, Guid runId, FixtureJournal.WorkerCandidate candidate,
        FixtureJournal journal)
    {
        var reference = $"refs/heads/harness/candidates/{runId:N}/{candidate.Task}";
        var existing = await GitIntegration.RunAsync(repository, "rev-parse", "--verify", "--end-of-options", reference);
        if (existing.ExitCode == 0)
        {
            var existingCommit = existing.Output.Trim();
            if (existingCommit == candidate.Commit) return;
            if (journal.Snapshot()?.Events.Any(item => item.Kind == "Worker candidate ready" &&
                    item.Target == candidate.Task && item.Text == existingCommit) != true)
                throw new InvalidDataException("A different candidate already owns the task reference.");
            await CodingRun.Git(repository, "update-ref", reference, candidate.Commit, existingCommit);
            return;
        }
        await CodingRun.Git(repository, "update-ref", reference, candidate.Commit, new string('0', candidate.Commit.Length));
    }

    private static async Task<FileValue[]> ReadFilesAsync(string tree, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var values = new List<FileValue>(paths.Count);
        var total = 0;
        foreach (var path in paths.Order(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!SafePath(path)) throw new InvalidDataException("A task declared an unsafe project path.");
            var entry = await CodingRun.Git(tree, "ls-tree", "HEAD", "--", ":(literal)" + path);
            if (!(entry.StartsWith("100644 blob ", StringComparison.Ordinal) || entry.StartsWith("100755 blob ", StringComparison.Ordinal)))
                throw new InvalidDataException($"Task-owned path is not a regular tracked file: {path}");
            var file = ResolveFile(tree, path);
            var info = new FileInfo(file);
            if (info.Length > MaximumFileBytes) throw new InvalidDataException($"Task-owned file is too large: {path}");
            var bytes = await File.ReadAllBytesAsync(file, cancellationToken);
            total = checked(total + bytes.Length);
            if (total > MaximumTaskContextBytes) throw new InvalidDataException("The task's owned files exceed the bounded context size.");
            try { values.Add(new(path, Utf8.GetString(bytes))); }
            catch (DecoderFallbackException) { throw new InvalidDataException($"Task-owned file is not UTF-8 text: {path}"); }
        }
        return values.ToArray();
    }

    private static void ValidateProposal(PlannedTask task, FileValue[] before, FileValue[] proposed)
    {
        if (task.Files == null || before.Length != task.Files.Count || proposed.Length != task.Files.Count ||
            proposed.Any(value => value == null || value.Content == null || value.Content.Contains('\0') ||
                !SafePath(value.Path) || !task.Files.Contains(value.Path, StringComparer.Ordinal)) ||
            proposed.Select(value => value.Path).Distinct(StringComparer.Ordinal).Count() != task.Files.Count ||
            before.Select(value => value.Path).Distinct(StringComparer.Ordinal).Count() != before.Length ||
            before.Any(value => !task.Files.Contains(value.Path, StringComparer.Ordinal)))
            throw new InvalidDataException($"Task {task.Id} returned a missing, duplicate, or unowned project path.");
        try
        {
            if (proposed.Sum(value => checked(Encoding.UTF8.GetByteCount(value.Path) + Encoding.UTF8.GetByteCount(value.Content))) > MaximumProposalBytes)
                throw new InvalidDataException($"Task {task.Id} proposal exceeds the bounded action size.");
        }
        catch (EncoderFallbackException)
        {
            throw new InvalidDataException($"Task {task.Id} proposal is not valid UTF-8 text.");
        }
    }

    private static string HashFiles(IEnumerable<FileValue> values)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var value in values.OrderBy(item => item.Path, StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(value.Path + "\0"));
            hash.AppendData(Encoding.UTF8.GetBytes(value.Content));
            hash.AppendData([0]);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static string ResolveFile(string tree, string path)
    {
        var current = tree;
        foreach (var segment in path.Split('/'))
        {
            current = Path.Combine(current, segment);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("A task-owned file traverses a link.");
        }
        return current;
    }

    private static bool SafePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\\')) return false;
        return path.Split('/').All(segment => !string.IsNullOrEmpty(segment) && segment is not ("." or "..") &&
            !segment.Equals(".git", StringComparison.OrdinalIgnoreCase) && !segment.EndsWith('.') && !segment.EndsWith(' ') &&
            segment.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);
    }

    private static async Task VerifyScopeAsync(string tree, PlannedTask task)
    {
        var changed = (await CodingRun.Git(tree, "diff", "--name-only", "--no-renames", "HEAD")).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(path => path.TrimEnd('\r')).ToHashSet(StringComparer.Ordinal);
        var untracked = (await CodingRun.Git(tree, "ls-files", "--others", "--exclude-standard")).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(path => path.TrimEnd('\r'));
        if (changed.Any(path => !task.Files!.Contains(path, StringComparer.Ordinal)) ||
            untracked.Any(path => !task.Files!.Contains(path, StringComparer.Ordinal)))
            throw new InvalidDataException("A worker changed a path outside its declared task ownership.");
    }

    private static bool IsUnder(string root, string path)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var fullPath = Path.GetFullPath(path);
        return fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, PathComparison.Host);
    }
}

internal enum ProjectExecutionOutcome { Completed, Rejected, Held }
