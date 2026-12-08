using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;
using System.Diagnostics;
using System.Text.Json;

internal static class ProjectRecoveryContracts
{
    public static async Task VerifyPublicationInterruptionAsync(string repository, string directory,
        Action<bool, string> check)
    {
        var basis = await CodingRun.Git(repository, "rev-parse", "HEAD");
        var tree = await CodingRun.Git(repository, "rev-parse", "HEAD^{tree}");
        var candidate = await CodingRun.Git(repository, "-c", "user.name=Fixture", "-c",
            "user.email=fixture@example.invalid", "commit-tree", tree, "-p", basis, "-m", "Verified text edit");
        var journal = new FixtureJournal(directory);
        var project = new ProjectContext(repository, basis, false);
        journal.Execute(new(Guid.NewGuid(), "", new(repository, basis)), project);
        journal.SaveProvider(Guid.NewGuid(), new("recovery-fixture", "fixture", ["worker"]));
        journal.Execute(new(Guid.NewGuid(), "/profile planner recovery-fixture/worker"));
        journal.Execute(new(Guid.NewGuid(), "/profile workers recovery-fixture/worker"));
        journal.Execute(new(Guid.NewGuid(), "/plan-project Recover the saved candidate"));
        journal.SavePlan([new("edit", "Apply an approved edit", [], "Verify the candidate",
            EstimatedMinutes: 5, Files: ["people.csv"])]);
        var run = journal.Snapshot()!;
        var scratch = Path.Combine(directory, "runs", run.Id.ToString("N"));
        Directory.CreateDirectory(scratch);
        var reference = $"refs/heads/harness/run-{run.Id:N}";
        var pipe = "HarnessTaskPublication." + Guid.NewGuid().ToString("N");
        var command = TestProcess.NoOpCommand;
        var execution = journal.Execute(new(Guid.NewGuid(), $"/execute-plan {command}"));
        if (execution.Run?.ProjectExecution != true) throw new InvalidOperationException(execution.Message);
        journal.RecordWorkerCandidate(new("edit", basis, candidate, Path.Combine(scratch, "worker")));
        await CodingRun.Git(repository, "update-ref", reference, basis);

        await InterruptPublicationAsync(repository, directory, pipe, reference, basis, "before-ref");
        var pending = new FixtureJournal(directory).TaskPublications().Single();
        var worktree = pending.Intent.Worktree;
        check(!pending.Published && pending.Intent.Candidate == candidate && Directory.Exists(worktree) &&
            await CodingRun.Git(repository, "rev-parse", reference) == basis,
            "interrupted publisher preserves the pending intent before ref update");

        await VerifyCoordinatorRestartAsync(directory, pipe, candidate, check);
        var replay = new FixtureJournal(directory);
        await ProjectExecutionWorkflow.RecoverPublicationAsync(replay, project, scratch, reference, default);
        check(replay.TaskPublications().Single().Published &&
            replay.Snapshot()!.Events.Count(entry => entry.Kind == "Task integration published") == 1 &&
            await CodingRun.Git(repository, "rev-parse", reference) == candidate &&
            await CodingRun.Git(repository, "rev-parse", "HEAD") == basis && !Directory.Exists(worktree),
            "interrupted publisher restarts and publishes the durable candidate once");
    }

    public static async Task RunAsync(string repository, Action<bool, string> check)
    {
        var scratchRoot = Path.GetDirectoryName(Path.GetFullPath(repository))!;
        foreach (var name in new[]
                 {
                     "edit-recovery-False", "edit-recovery-True",
                     "task-recovery-before-ref", "task-recovery-after-ref",
                     "task-recovery-after-cleanup", "task-recovery-diverged",
                     "policy-publication-recovery", "final-check-path-contract"
                 })
        {
            var stale = Path.Combine(scratchRoot, name);
            if (Directory.Exists(stale)) Directory.Delete(stale, recursive: true);
        }

        var basis = await CodingRun.Git(repository, "rev-parse", "HEAD");
        var tree = await CodingRun.Git(repository, "rev-parse", "HEAD^{tree}");
        var candidate = await CodingRun.Git(repository, "-c", "user.name=Fixture", "-c",
            "user.email=fixture@example.invalid", "commit-tree", tree, "-p", basis, "-m", "Verified text edit");
        var project = new ProjectContext(repository, basis, false);
        foreach (var alreadyAdvanced in new[] { false, true })
        {
            var directory = Path.Combine(Path.GetDirectoryName(repository)!, $"edit-recovery-{alreadyAdvanced}");
            var journal = new FixtureJournal(directory);
            journal.Execute(new(Guid.NewGuid(), "", new(repository, basis)), project);
            var edit = new ProjectTextEdit("people.csv", "before", "after",
                Check: new(Path.Combine(directory, "missing-check.exe"), []));
            var launch = journal.Execute(new(Guid.NewGuid(), "", EditProject: edit));
            var run = launch.Run ?? throw new InvalidOperationException(launch.Message);
            var scratch = Path.Combine(directory, "runs", run.Id.ToString("N"));
            Directory.CreateDirectory(scratch);
            var worktree = Path.Combine(scratch, "verified");
            var reference = $"refs/heads/harness/run-{run.Id:N}";
            await CodingRun.Git(repository, "update-ref", reference, alreadyAdvanced ? candidate : basis);
            await CodingRun.Git(repository, "worktree", "add", "--detach", worktree, candidate);
            journal.RecordIntegrationIntent(new(reference, basis, candidate, worktree));

            var reopened = new FixtureJournal(directory);
            var recovered = await ProjectTextWorkflow.RunAsync(project, run.Id, edit, scratch, reopened, default);
            check(recovered && reopened.IntegrationCheckpoint().Published &&
                reopened.Snapshot()!.Events.Count(entry => entry.Kind == "Integration published") == 1 &&
                await CodingRun.Git(repository, "rev-parse", reference) == candidate &&
                await CodingRun.Git(repository, "rev-parse", "HEAD") == basis && !Directory.Exists(worktree),
                alreadyAdvanced ? "checked edit observes the previously advanced ref" :
                    "checked edit publishes the saved candidate without rerunning its check");
        }

        foreach (var boundary in new[] { "before-ref", "after-ref", "after-cleanup", "diverged" })
        {
            var directory = Path.Combine(Path.GetDirectoryName(repository)!, $"task-recovery-{boundary}");
            var journal = new FixtureJournal(directory);
            var coordinatorCrash = boundary is "before-ref" or "after-ref";
            if (coordinatorCrash)
            {
                journal.Execute(new(Guid.NewGuid(), "", new(repository, basis)), project);
                journal.SaveProvider(Guid.NewGuid(), new("recovery-fixture", "fixture", ["worker"]));
                journal.Execute(new(Guid.NewGuid(), "/profile planner recovery-fixture/worker"));
                journal.Execute(new(Guid.NewGuid(), "/profile workers recovery-fixture/worker"));
                journal.Execute(new(Guid.NewGuid(), "/plan-project Recover the saved candidate"));
            }
            else journal.StartCoding();
            journal.SavePlan([new("edit", "Apply an approved edit", [], "Verify the candidate",
                EstimatedMinutes: 5, Files: ["people.csv"])]);
            var run = journal.Snapshot()!;
            var scratch = Path.Combine(directory, "runs", run.Id.ToString("N"));
            Directory.CreateDirectory(scratch);
            var worktree = Path.Combine(scratch, "verified");
            var reference = $"refs/heads/harness/run-{run.Id:N}";
            var expectedRef = boundary switch
            {
                "before-ref" => basis,
                "diverged" => await CodingRun.Git(repository, "-c", "user.name=Fixture", "-c",
                    "user.email=fixture@example.invalid", "commit-tree", tree, "-p", basis, "-m", "Unexpected head"),
                _ => candidate
            };
            var pipe = "HarnessTaskPublication." + Guid.NewGuid().ToString("N");
            if (coordinatorCrash)
            {
                var execution = journal.Execute(new(Guid.NewGuid(), "/execute-plan " + TestProcess.NoOpCommand));
                if (execution.Run?.ProjectExecution != true) throw new InvalidOperationException(execution.Message);
                journal.RecordWorkerCandidate(new("edit", basis, candidate, Path.Combine(scratch, "worker")));
                await CodingRun.Git(repository, "update-ref", reference, basis);
                await InterruptPublicationAsync(repository, directory, pipe, reference, expectedRef, boundary);
                var pending = new FixtureJournal(directory).TaskPublications().Single();
                worktree = pending.Intent.Worktree;
                check(!pending.Published && pending.Intent.Candidate == candidate &&
                    Directory.Exists(worktree) && await CodingRun.Git(repository, "rev-parse", reference) == expectedRef,
                    $"terminated publisher leaves the expected durable state at {boundary}");
            }
            else
            {
                await CodingRun.Git(repository, "update-ref", reference, expectedRef);
                if (boundary != "after-cleanup")
                    await CodingRun.Git(repository, "worktree", "add", "--detach", worktree, candidate);
                journal.RecordTaskPublication("edit", new(reference, basis, candidate, worktree));
            }

            var reopened = new FixtureJournal(directory);
            if (boundary == "diverged")
            {
                try
                {
                    await ProjectExecutionWorkflow.RecoverPublicationAsync(reopened, project, scratch, reference, default);
                    throw new InvalidOperationException("A divergent task ref was accepted.");
                }
                catch (IOException error) when (error.Message.Contains("Integration ref diverged", StringComparison.Ordinal))
                {
                    check(!reopened.TaskPublications().Single().Published &&
                        await CodingRun.Git(repository, "rev-parse", reference) == expectedRef && Directory.Exists(worktree),
                        "variable-plan recovery keeps the divergent head and pending evidence");
                    await CodingRun.Git(repository, "worktree", "remove", "--", worktree);
                }
                continue;
            }

            if (coordinatorCrash)
                await VerifyCoordinatorRestartAsync(directory, pipe, candidate, check);
            else
                await ProjectExecutionWorkflow.RecoverPublicationAsync(reopened, project, scratch, reference, default);
            var replay = new FixtureJournal(directory);
            await ProjectExecutionWorkflow.RecoverPublicationAsync(replay, project, scratch, reference, default);
            var events = replay.Snapshot()!.Events;
            var mode = boundary == "before-ref" ? "published" : "observed";
            check(replay.TaskPublications().Single().Published &&
                events.Count(entry => entry.Kind == "Task integration published") == 1 &&
                events.Count(entry => entry.Text == $"recovered task integration edit {mode}") == 1 &&
                replay.Snapshot()?.Staffing?.Recommendation?.Duration == TimeSpan.Zero &&
                await CodingRun.Git(repository, "rev-parse", reference) == candidate &&
                await CodingRun.Git(repository, "rev-parse", "HEAD") == basis && !Directory.Exists(worktree),
                $"variable-plan recovery {boundary} retains one publication and the selected checkout");
        }

        await VerifyPolicyChangeDuringPublicationAsync(
            Path.Combine(Path.GetDirectoryName(repository)!, "policy-publication-recovery"), check);
        await VerifyFinalCheckPathAsync(repository,
            Path.Combine(Path.GetDirectoryName(repository)!, "final-check-path-contract"), check);
    }

    public static async Task VerifyFinalCheckPathAsync(string repository, string directory, Action<bool, string> check)
    {
        var runId = Guid.NewGuid();
        var revision = await CodingRun.Git(repository, "rev-parse", "HEAD");
        var stateDirectory = Path.Combine(directory, runId.ToString("N"));
        var journal = new FixtureJournal(stateDirectory);
        journal.StartCoding();

        var scratchBase = Path.Combine(stateDirectory, "runs", runId.ToString("N"));
        var legacyLeaf = "final-check-" + Guid.NewGuid().ToString("N");
        var padding = Math.Max(1, 216 - scratchBase.Length - legacyLeaf.Length - 2);
        var scratch = Path.Combine(scratchBase, new string('r', padding));
        Directory.CreateDirectory(scratch);
        var legacyPath = Path.Combine(scratch, legacyLeaf);
        check(legacyPath.Length >= 216, "fixture reaches the long final-check worktree path");

        var acceptedRef = $"refs/heads/harness/run-{runId:N}";
        await CodingRun.Git(repository, "update-ref", acceptedRef, revision, new string('0', revision.Length));
        var finalTree = ProjectExecutionWorkflow.FinalCheckTreePath(runId);
        var checkExecutable = TestProcess.FailCheck.Executable;
        var checkArguments = TestProcess.FailCheck.Arguments;
        try
        {
            var passed = await ProjectExecutionWorkflow.RunFinalCheckAsync(repository, scratch, runId, revision,
                new(checkExecutable, checkArguments), journal, default);
            var checkEvent = journal.Snapshot()!.Events.LastOrDefault(entry =>
                entry.Text.StartsWith("final project check ", StringComparison.Ordinal));
            var owner = Path.GetDirectoryName(finalTree)!;
            check(!passed && checkEvent?.Text == $"final project check {revision} exit 1" &&
                !Directory.Exists(finalTree) && !Directory.Exists(owner) &&
                await CodingRun.Git(repository, "rev-parse", acceptedRef) == revision &&
                await CodingRun.Git(repository, "rev-parse", "HEAD") == revision,
                "failed final check uses and removes the short worktree while preserving the accepted ref");
        }
        finally
        {
            await CodingRun.Git(repository, "update-ref", "-d", acceptedRef);
        }
    }

    public static async Task VerifyPolicyChangeDuringPublicationAsync(string directory, Action<bool, string> check)
    {
        directory = Path.GetFullPath(directory);
        var repository = Path.Combine(directory, "project");
        Directory.CreateDirectory(repository);
        await File.WriteAllTextAsync(Path.Combine(repository, "people.csv"), "id,name\nseed,base\n");
        await File.WriteAllTextAsync(Path.Combine(repository, "coverage.txt"), "coverage seed\n");
        await CodingRun.Git(repository, "init", "-b", "main");
        await CodingRun.Git(repository, "config", "user.name", "Policy recovery fixture");
        await CodingRun.Git(repository, "config", "user.email", "fixture@example.invalid");
        await CodingRun.Git(repository, "add", "--all");
        await CodingRun.Git(repository, "commit", "-m", "Seed policy recovery project");
        var baseCommit = await CodingRun.Git(repository, "rev-parse", "HEAD");
        var project = new ProjectContext(repository, baseCommit, false);
        var route = new ModelRoute("policy-recovery", "worker-v1");
        var provider = new ProviderConnection(route.ConnectionId, "fixture", [route.ModelId], MaxConcurrentTurns: 2);
        var plan = new[]
        {
            new PlannedTask("edit", "Update the project data", [], "The edit candidate passes", 5,
                Files: ["people.csv"]),
            new PlannedTask("coverage", "Verify the project change", ["edit"], "The coverage candidate passes", 5,
                Files: ["coverage.txt"])
        };
        var now = DateTimeOffset.UtcNow;
        var run = new FixtureRun(Guid.NewGuid(), "Change policy during candidate publication", 0,
            [new(1, "Goal", "Change policy during candidate publication", RecordedAt: now),
             new(2, "Plan accepted", "2 tasks · policy revision 0", RequestId: "initial-plan", RecordedAt: now)],
            Lifecycle: RunLifecycle.Running, Project: project,
            Models: new ProjectModelProfile(route, [route]), RunProviders: [provider],
            ProviderBounds: new(4096, 128), Staffing: new(now), Policy: new(),
            ProjectPlanning: true, ProjectExecution: true,
            ExecutionCheck: new(TestProcess.NoOpExecutable, TestProcess.NoOpArguments));
        var history = new FixtureJournal.PlanRevisionSnapshot(1, 0, "initial-plan", plan, [], [], now);
        Directory.CreateDirectory(directory);
        var state = new FixtureJournal.State(run, [], Plan: plan, Providers: [provider],
            PlanRevision: 1, PlanPolicyRevision: 0, PlanHistory: [history]);
        File.WriteAllText(Path.Combine(directory, "fixture.json"), JsonSerializer.Serialize(state));

        var workerTurns = 0;
        var plannerTurns = 0;
        var revisionContextValid = false;
        var connection = new ScriptedConnection(route.ConnectionId, route.ModelId, input =>
        {
            var jsonStart = input.IndexOf('{');
            using var document = JsonDocument.Parse(input[jsonStart..]);
            var context = document.RootElement;
            if (context.TryGetProperty("task", out var task))
            {
                Interlocked.Increment(ref workerTurns);
                return task.GetProperty("Id").GetString() switch
                {
                    "edit" => JsonSerializer.Serialize(new[]
                        { new { Path = "people.csv", Content = "id,name\nseed,edited\n" } }),
                    "coverage-v2" => JsonSerializer.Serialize(new[]
                        { new { Path = "coverage.txt", Content = "coverage verified\n" } }),
                    var id => throw new InvalidOperationException($"Unexpected worker task {id}.")
                };
            }

            Interlocked.Increment(ref plannerTurns);
            var priorPlan = context.GetProperty("project").GetProperty("priorPlan");
            var completed = priorPlan.GetProperty("completedTasks").EnumerateArray()
                .Select(item => item.GetProperty("Id").GetString()).ToHashSet(StringComparer.Ordinal);
            var unfinished = priorPlan.GetProperty("unfinishedTasks").EnumerateArray()
                .Select(item => item.GetProperty("Id").GetString()).ToArray();
            if (context.GetProperty("planning").GetProperty("policyRevision").GetInt64() != 1 ||
                !completed.SetEquals(["edit"]) || !unfinished.SequenceEqual(["coverage"]))
                throw new InvalidOperationException("The revised planner did not receive policy and publication evidence.");
            revisionContextValid = true;
            return JsonSerializer.Serialize(new[]
            {
                new PlannedTask("coverage-v2", "Verify the revised project change", ["edit"],
                    "The revised coverage candidate passes", 5, Files: ["coverage.txt"])
            });
        }, usage: new TokenUsage(10, 5, "scripted"));

        var pipe = "HarnessPolicyPublication." + Guid.NewGuid().ToString("N");
        using var firstStop = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var firstServer = FixtureServer.RunAsync(directory, pipe, hold: "--hold-task-before-ref",
            providerFactory: _ => connection, serverToken: firstStop.Token);
        try
        {
            await Task.Delay(100, firstStop.Token);
            async Task<Reply> Send(string text) => await FixtureClient.SendAsync(pipe,
                new(Guid.NewGuid(), text), firstStop.Token);

            var approvalDeadline = DateTimeOffset.UtcNow.AddSeconds(15);
            ToolAction[] pending = [];
            while (DateTimeOffset.UtcNow < approvalDeadline)
            {
                pending = (await Send("/approvals")).Approvals ?? [];
                if (pending is [{ Target: "task:edit" }]) break;
                var status = await Send("/status");
                if (status.Run?.Lifecycle == RunLifecycle.Rejected)
                    throw new InvalidOperationException(status.Run.Events[^1].Text);
                await Task.Delay(50, firstStop.Token);
            }
            if (pending is not [{ Target: "task:edit" }])
                throw new TimeoutException("The original task did not reach approval.");
            _ = await Send($"/approve {pending[0].Id:D}");

            var intentDeadline = DateTimeOffset.UtcNow.AddSeconds(15);
            Reply intentStatus;
            do
            {
                intentStatus = await Send("/status");
                if (intentStatus.Run?.Events.Any(item => item.Kind == "Task integration intent" &&
                        item.Target == "edit") == true) break;
                if (intentStatus.Run?.Lifecycle == RunLifecycle.Rejected)
                    throw new InvalidOperationException(intentStatus.Run.Events[^1].Text);
                await Task.Delay(50, firstStop.Token);
            } while (DateTimeOffset.UtcNow < intentDeadline);
            if (intentStatus.Run?.Events.Any(item => item.Kind == "Task integration intent" &&
                    item.Target == "edit") != true)
                throw new TimeoutException("The task publication did not reach its pre-ref checkpoint.");

            var policy = await Send("/planning instructions Apply the new verification approach to unfinished tasks.");
            var interrupted = new FixtureJournal(directory);
            if (policy.Run?.Policy?.Revision != 1 || interrupted.TaskPublications() is not
                    [{ Task: "edit", Published: false }] || interrupted.Snapshot()?.Events.Any(item =>
                    item.Text.StartsWith("integrated edit ", StringComparison.Ordinal)) == true)
                throw new InvalidOperationException("Policy change did not remain pending with its task publication.");

            await firstStop.CancelAsync();
            try { await firstServer; }
            catch (OperationCanceledException) when (firstStop.IsCancellationRequested) { }

            using var restartStop = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var restartedServer = FixtureServer.RunAsync(directory, pipe, providerFactory: _ => connection,
                serverToken: restartStop.Token);
            try
            {
                await Task.Delay(100, restartStop.Token);
                async Task<Reply> RestartSend(string text) => await FixtureClient.SendAsync(pipe,
                    new(Guid.NewGuid(), text), restartStop.Token);

                var repairApprovalDeadline = DateTimeOffset.UtcNow.AddSeconds(30);
                ToolAction[] revisedApprovals = [];
                Reply status;
                while (DateTimeOffset.UtcNow < repairApprovalDeadline)
                {
                    revisedApprovals = (await RestartSend("/approvals")).Approvals ?? [];
                    if (revisedApprovals is [{ Target: "task:coverage-v2" }]) break;
                    status = await RestartSend("/status");
                    if (status.Run?.Lifecycle == RunLifecycle.Rejected)
                        throw new InvalidOperationException(status.Run.Events[^1].Text);
                    await Task.Delay(50, restartStop.Token);
                }
                if (revisedApprovals is not [{ Target: "task:coverage-v2" }])
                    throw new TimeoutException("The revised unfinished task did not reach approval.");
                _ = await RestartSend($"/approve {revisedApprovals[0].Id:D}");

                var completionDeadline = DateTimeOffset.UtcNow.AddSeconds(25);
                do
                {
                    status = await RestartSend("/status");
                    if (status.Run?.Lifecycle == RunLifecycle.Completed) break;
                    if (status.Run?.Lifecycle == RunLifecycle.Rejected)
                        throw new InvalidOperationException(status.Run.Events[^1].Text);
                    await Task.Delay(50, restartStop.Token);
                } while (DateTimeOffset.UtcNow < completionDeadline);
                if (status.Run?.Lifecycle != RunLifecycle.Completed)
                    throw new TimeoutException("The revised project did not complete after restart.");

                var persisted = new FixtureJournal(directory);
                var events = status.Run.Events;
                int EventIndex(Func<RunEvent, bool> predicate) => Array.FindIndex(events, item => predicate(item));
                var recovered = EventIndex(item => item.Text == "recovered task integration edit published");
                var revised = EventIndex(item => item.Kind == "Plan revised");
                var replacementStarted = EventIndex(item => item.Text.StartsWith("started coverage-v2 ", StringComparison.Ordinal));
                var finalRef = await CodingRun.Git(repository, "rev-parse", $"refs/heads/harness/run-{run.Id:N}");
                check(workerTurns == 2 && plannerTurns == 1 && revisionContextValid &&
                    recovered >= 0 && revised > recovered && replacementStarted > revised &&
                    events.Count(item => item.Kind == "Task integration published" && item.Target == "edit") == 1 &&
                    events.Count(item => item.Text.StartsWith("integrated coverage-v2 ", StringComparison.Ordinal)) == 1 &&
                    events.All(item => !item.Text.StartsWith("started coverage ", StringComparison.Ordinal)) &&
                    persisted.CurrentPlanRevision() == 2 && persisted.PlanHistory().Length == 2 &&
                    persisted.PlanHistory()[1].CompletedTasks.SequenceEqual(["edit"]) &&
                    persisted.TaskPublications().Length == 2 && persisted.TaskPublications().All(item => item.Published) &&
                    await CodingRun.Git(repository, "show", $"{finalRef}:people.csv") == "id,name\nseed,edited" &&
                    await CodingRun.Git(repository, "show", $"{finalRef}:coverage.txt") == "coverage verified" &&
                    await CodingRun.Git(repository, "rev-parse", "HEAD") == baseCommit,
                    "policy changed during a pending task publication is recovered before replanning only unfinished work");
            }
            finally
            {
                await restartStop.CancelAsync();
                try { await restartedServer; }
                catch (OperationCanceledException) when (restartStop.IsCancellationRequested) { }
            }
        }
        finally
        {
            await firstStop.CancelAsync();
            try { await firstServer; }
            catch (OperationCanceledException) when (firstStop.IsCancellationRequested) { }
        }
    }

    public static Task<int> ServePublicationFixtureAsync(string directory, string pipe, string? boundary,
        CancellationToken token) =>
        FixtureServer.RunAsync(directory, pipe, hold: boundary == null ? null : $"--hold-task-{boundary}",
            providerFactory: provider => new ScriptedConnection(provider.Id, "worker",
                _ => throw new InvalidOperationException("Publication recovery dispatched another worker turn.")),
            serverToken: token);

    private static async Task InterruptPublicationAsync(string repository, string directory, string pipe,
        string reference, string expectedRef, string boundary)
    {
        var executable = Environment.ProcessPath ?? throw new IOException("Test process executable unavailable.");
        string[] arguments = ["--task-publication-crash", directory, pipe, boundary];
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            arguments = [typeof(ProjectRecoveryContracts).Assembly.Location, .. arguments];
        using var child = Process.Start(SupervisedProcess.StartInfo(executable, directory, arguments))
            ?? throw new IOException("Could not start the publication fixture.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            while (true)
            {
                if (child.HasExited) throw new InvalidOperationException($"Coordinator exited early with {child.ExitCode}.");
                var status = await FixtureClient.SendAsync(pipe, new(Guid.NewGuid(), "/status"), timeout.Token);
                if (status.Run?.Lifecycle == RunLifecycle.Rejected)
                    throw new InvalidOperationException(status.Run.Events[^1].Text);
                if (status.Run?.Events.Any(item => item.Kind == "Task integration intent") == true &&
                    await CodingRun.Git(repository, "rev-parse", reference) == expectedRef) break;
                await Task.Delay(40, timeout.Token);
            }
            if (child.HasExited) throw new InvalidOperationException("Coordinator exited before interruption.");
        }
        finally
        {
            if (!child.HasExited) child.Kill(entireProcessTree: true);
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await child.WaitForExitAsync(cleanup.Token);
        }
    }

    private static async Task VerifyCoordinatorRestartAsync(string directory, string pipe, string candidate, Action<bool, string> check)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var server = ServePublicationFixtureAsync(directory, pipe, null, stop.Token);
        try
        {
            while (true)
            {
                var status = await FixtureClient.SendAsync(pipe, new(Guid.NewGuid(), "/status"), stop.Token);
                if (status.Run?.Lifecycle is RunLifecycle.Completed or RunLifecycle.Rejected)
                {
                    check(status.Run.Lifecycle == RunLifecycle.Completed && status.Usage?.Attempts == 0 &&
                        status.Run.Events.Any(item => item.Text == $"final project check {candidate} exit 0"),
                        "restarted coordinator completes the recovered project without another model attempt");
                    return;
                }
                await Task.Delay(40, stop.Token);
            }
        }
        finally
        {
            await stop.CancelAsync();
            try { await server; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        }
    }
}
