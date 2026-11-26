using System.Text.Json;
using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

internal static class SandboxExecutionContracts
{
    private const string Image = "mcr.microsoft.com/dotnet/sdk:9.0";

    public static async Task RunAsync(string directory, Action<bool, string> check)
    {
        await RunPolicyAsync(directory, check);
        await VerifyProductEntryPointAsync(Path.Combine(directory, "product-entry"), check);
    }

    public static async Task RunPolicyAsync(string directory, Action<bool, string> check)
    {
        Directory.CreateDirectory(directory);
        var workspace = Path.Combine(directory, "docker-policy", "workspace");
        var child = Path.Combine(workspace, "src");
        Directory.CreateDirectory(child);
        await File.WriteAllTextAsync(Path.Combine(child, "input.txt"), "fixture");
        var docker = new FakeDockerCommandRunner();
        var backend = new DockerSandboxBackend(docker);
        var discovered = await backend.DiscoverAsync(Image);
        check(discovered is { Id: "docker", Available: true, Configuration: Image } &&
            docker.Calls.Select(call => call[0]).SequenceEqual(["version", "info", "context", "image"]),
            "Docker discovery checks the selected engine, Linux mode, context, and local image");

        var request = new SandboxExecutionRequest("task:build", workspace, child, Image, "dotnet",
            ["build", "Fixture.csproj", "-p:BaseIntermediateOutputPath=/tmp/obj/"],
            NetworkAccess: false, CredentialTargets: [], ProcessLimit: 64);
        var result = await backend.ExecuteAsync(request);
        var create = docker.Calls.Single(call => call[0] == "create");
        check(result.ExitCode == 0 && docker.Calls.Any(call => call.SequenceEqual(["start", "--attach", docker.ContainerId])) &&
            create.Count(argument => argument == "--mount") == 1 &&
            create.Contains($"type=bind,source={Path.GetFullPath(workspace)},target=/workspace") &&
            create.Contains("--network") && create.Contains("none") && create.Contains("--read-only") &&
            create.Contains("--cap-drop") && create.Contains("ALL") && create.Contains("--pids-limit") &&
            create.Contains("64") && !create.Contains("--privileged"),
            "the Docker command grants only the task worktree, disables network, drops capabilities, and cleans up");

        var beforeDeniedCalls = docker.Calls.Count;
        var outside = Path.Combine(directory, "docker-policy", "outside");
        Directory.CreateDirectory(outside);
        await ThrowsAsync<UnauthorizedAccessException>(() => backend.ExecuteAsync(request with
        {
            WorkingDirectory = outside
        }), "a working directory outside the task workspace is denied");
        await ThrowsAsync<UnauthorizedAccessException>(() => backend.ExecuteAsync(request with
        {
            NetworkAccess = true
        }), "a task cannot grant network access to the Docker backend");
        await ThrowsAsync<UnauthorizedAccessException>(() => backend.ExecuteAsync(request with
        {
            CredentialTargets = ["provider-secret"]
        }), "a task cannot pass host credentials into the Docker backend");
        check(docker.Calls.Count == beforeDeniedCalls,
            "out-of-scope filesystem, network, and credential requests fail before starting Docker");

        var cancelDocker = new FakeDockerCommandRunner { BlockStart = true };
        var cancelBackend = new DockerSandboxBackend(cancelDocker);
        using (var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(150)))
        {
            try
            {
                await cancelBackend.ExecuteAsync(request, cancellation.Token);
                throw new InvalidOperationException("Expected sandbox cancellation.");
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        }
        check(cancelDocker.Calls.Any(call => call[0] == "rm" && call[1] == "--force" &&
                call[2] == cancelDocker.ContainerName),
            "cancellation removes the container so its process tree cannot outlive the task");

        var createCancelDocker = new FakeDockerCommandRunner { BlockCreate = true };
        var createCancelBackend = new DockerSandboxBackend(createCancelDocker);
        using (var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(150)))
            await ThrowsAsync<OperationCanceledException>(() => createCancelBackend.ExecuteAsync(request, cancellation.Token),
                "cancellation during container creation is surfaced");
        check(createCancelDocker.Calls.Any(call => call[0] == "rm" && call[1] == "--force" &&
                call[2] == createCancelDocker.ContainerName),
            "cancellation attempts cleanup by the assigned container name even before its ID returns");

        var missingDocker = new FakeDockerCommandRunner { EngineAvailable = false };
        var unavailable = await new DockerSandboxBackend(missingDocker).DiscoverAsync(Image);
        check(!unavailable.Available && unavailable.MissingPrerequisites.Any(item => item.Contains("not reachable", StringComparison.Ordinal)),
            "an unreachable Docker engine is returned as an explicit missing prerequisite");

        var disappearingDocker = new FakeDockerCommandRunner { DisappearOnStart = true };
        var disappearance = await ThrowsAsync<SandboxBackendUnavailableException>(
            () => new DockerSandboxBackend(disappearingDocker).ExecuteAsync(request),
            "a Docker engine that disappears during container startup is surfaced as unavailable");
        check(!disappearance.Backend.Available && disappearance.Target == "task:build" &&
            disappearingDocker.Calls.Any(call => call[0] == "rm" && call[1] == "--force"),
            "backend disappearance preserves the task target and attempts container cleanup");

        var journalDirectory = Path.Combine(directory, "backend-loss-journal");
        var journal = new FixtureJournal(journalDirectory, coding: true);
        journal.StartCoding();
        journal.SetTaskIsolation("task:build", IsolationRequirement.Required);
        journal.RecordSandboxBackend(new SandboxBackend("docker", true, [], Image));
        journal.RecordSandboxExecutionUnavailable("task:build",
            new SandboxBackend("docker", false, ["engine stopped during build"], Image));
        check(journal.SandboxBackends().Single().Available == false &&
            journal.Snapshot()!.Events.Any(item => item.Kind == "Sandbox backend unavailable" && item.Target == "task:build") &&
            journal.Snapshot()!.Events.Any(item => item.Kind == "Task held" && item.Target == "task:build" &&
                item.Text.Contains("engine stopped during build", StringComparison.Ordinal)),
            "backend loss durably holds the required task with its missing prerequisite");
    }

    private static async Task VerifyProductEntryPointAsync(string evidenceDirectory, Action<bool, string> check)
    {
        Directory.CreateDirectory(evidenceDirectory);
        var fixtureRoot = Path.Combine(evidenceDirectory, "p");
        var repository = Path.Combine(fixtureRoot, "project");
        Directory.CreateDirectory(repository);
        var csv = Path.Combine(repository, "people.csv");
        const string original = "id,name\nseed,base\n";
        await File.WriteAllTextAsync(csv, original);
        await CodingRun.Git(repository, "init", "-b", "main");
        await CodingRun.Git(repository, "config", "user.name", "Sandbox acceptance fixture");
        await CodingRun.Git(repository, "config", "user.email", "fixture@example.invalid");
        await CodingRun.Git(repository, "add", "people.csv");
        await CodingRun.Git(repository, "commit", "-m", "Seed sandbox acceptance project");
        var baseCommit = await CodingRun.Git(repository, "rev-parse", "HEAD");
        var localEdit = Path.Combine(repository, "local-only.txt");
        await File.WriteAllTextAsync(localEdit, "preserve the user's checkout edit\n");
        var originalStatus = await CodingRun.Git(repository, "status", "--porcelain");
        var localEditHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            await File.ReadAllBytesAsync(localEdit)));

        const string goal = "Add one row and verify the project build in a bounded sandbox";
        var route = new ModelRoute("sandbox-fixture", "fixture-model");
        var workerTurns = 0;
        var connection = new ScriptedConnection(route.ConnectionId, route.ModelId, input =>
        {
            using var document = JsonDocument.Parse(input[input.IndexOf('{')..]);
            var root = document.RootElement;
            if (!root.TryGetProperty("task", out _))
            {
                if (root.GetProperty("goal").GetString() != goal)
                    throw new InvalidOperationException("The sandbox fixture planner received a different goal.");
                return JsonSerializer.Serialize(new[]
                {
                    new PlannedTask("build", "Add a build row", [], "Keep the seed row and add one build row", 5,
                        Files: ["people.csv"])
                });
            }
            if (root.GetProperty("task").GetProperty("Id").GetString() != "build")
                throw new InvalidOperationException("The sandbox fixture assigned an unexpected task.");
            Interlocked.Increment(ref workerTurns);
            return JsonSerializer.Serialize(new[]
            {
                new { Path = "people.csv", Content = "id,name\nseed,base\nbuild,passed\n" }
            });
        });

        var sandbox = new RecordingSandboxBackend { Available = false };
        var stateDirectory = Path.Combine(fixtureRoot, "state");
        var pipe = "HarnessSandboxAcceptance." + Guid.NewGuid().ToString("N");
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var server = FixtureServer.RunAsync(stateDirectory, pipe, providerFactory: _ => connection,
            serverToken: stop.Token, sandboxBackend: sandbox);
        try
        {
            await Task.Delay(100, stop.Token);
            if (server.IsFaulted) throw new InvalidOperationException("Sandbox product fixture failed to start.", server.Exception);
            async Task<Reply> SendCommand(Command command)
            {
                var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
                while (true)
                {
                    try { return await FixtureClient.SendAsync(pipe, command, stop.Token); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException &&
                        DateTimeOffset.UtcNow < deadline && !stop.IsCancellationRequested)
                    {
                        if (server.IsFaulted) throw new InvalidOperationException("Sandbox product fixture server failed.", server.Exception);
                        await Task.Delay(50, stop.Token);
                    }
                }
            }
            Task<Reply> Send(string text, Guid? id = null) => SendCommand(new(id ?? Guid.NewGuid(), text));

            _ = await Send("/provider add-deepseek-manual sandbox-fixture fixture-credential");
            _ = await Send("/provider set-models sandbox-fixture fixture-model");
            var selected = await SendCommand(new(Guid.NewGuid(), "", new(repository, baseCommit)));
            _ = await SendCommand(new(Guid.NewGuid(), "", SaveProfile: new(selected.Project,
                    new ProjectModelProfile(route, [route], null))));
            var plan = await Send("/plan-project " + goal);
            var planDeadline = DateTimeOffset.UtcNow.AddSeconds(12);
            while (DateTimeOffset.UtcNow < planDeadline)
            {
                plan = await Send("/status");
                if (plan.Run?.Events.Any(item => item.Kind == "Plan accepted") == true) break;
                if (plan.Run?.Lifecycle == RunLifecycle.Rejected)
                    throw new InvalidOperationException(plan.Run.Events[^1].Text);
                await Task.Delay(50, stop.Token);
            }
            if (plan.Run?.Events.Any(item => item.Kind == "Plan accepted") != true)
                throw new TimeoutException("Sandbox project plan was not accepted.");

            var discoveredOffline = await Send("/sandbox discover " + Image);
            var isolation = await Send("/isolation task:build required");
            var execution = await Send($"/execute-plan --sandbox {Image} /bin/sh -c \"test -f people.csv\"");
            if (!execution.Run!.ProjectExecution) throw new InvalidOperationException("Sandbox project execution was not queued.");
            var heldDeadline = DateTimeOffset.UtcNow.AddSeconds(5);
            while (DateTimeOffset.UtcNow < heldDeadline)
            {
                execution = await Send("/status");
                if (execution.Run?.Events.Any(item => item.Kind == "Task held" &&
                        item.Target == "task:build" && item.Text.Contains("engine stopped", StringComparison.Ordinal)) == true) break;
                await Task.Delay(50, stop.Token);
            }
            var heldBeforeRecovery = execution.Run?.Events.Any(item => item.Kind == "Task held" && item.Target == "task:build") == true;
            var workerCallsBeforeRecovery = workerTurns;
            sandbox.Available = true;
            var rediscovered = await Send("/sandbox discover " + Image);

            async Task<Guid> WaitForApprovalAsync()
            {
                var deadline = DateTimeOffset.UtcNow.AddSeconds(12);
                while (DateTimeOffset.UtcNow < deadline)
                {
                    var pending = await Send("/approvals");
                    if (pending.Approvals is { Length: 1 }) return pending.Approvals[0].Id;
                    var current = await Send("/status");
                    if (current.Run?.Lifecycle == RunLifecycle.Rejected)
                        throw new InvalidOperationException(current.Run.Events[^1].Text);
                    await Task.Delay(50, stop.Token);
                }
                throw new TimeoutException("Sandbox project proposal did not reach its approval gate.");
            }

            var approval = await WaitForApprovalAsync();
            _ = await Send($"/approve {approval:D}");
            var completionDeadline = DateTimeOffset.UtcNow.AddSeconds(15);
            while (DateTimeOffset.UtcNow < completionDeadline)
            {
                execution = await Send("/status");
                if (execution.Run?.Lifecycle == RunLifecycle.Completed) break;
                if (execution.Run?.Lifecycle == RunLifecycle.Rejected)
                    throw new InvalidOperationException(execution.Run.Events[^1].Text);
                await Task.Delay(50, stop.Token);
            }

            var finalCommit = await CodingRun.Git(repository, "rev-parse", $"refs/heads/harness/run-{execution.Run!.Id:N}");
            var request = sandbox.Executions.Last();
            var preserved = await CodingRun.Git(repository, "status", "--porcelain") == originalStatus &&
                await CodingRun.Git(repository, "rev-parse", "HEAD") == baseCommit &&
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(localEdit))) == localEditHash;
            check(discoveredOffline.Message.Contains("unavailable", StringComparison.OrdinalIgnoreCase) &&
                isolation.Message.Contains("required", StringComparison.OrdinalIgnoreCase) && heldBeforeRecovery &&
                workerCallsBeforeRecovery == 0 && rediscovered.Message.Contains("available", StringComparison.OrdinalIgnoreCase) &&
                execution.Run.Lifecycle == RunLifecycle.Completed && request.Image == Image &&
                request.Executable == "/bin/sh" && request.NetworkAccess == false &&
                request.CredentialTargets is { Length: 0 } && request.ProcessLimit == 64 &&
                await CodingRun.Git(repository, "show", $"{finalCommit}:people.csv") == "id,name\nseed,base\nbuild,passed" && preserved,
                "the public project flow holds required isolation, resumes after discovery, checks in scope, and preserves checkout state");

            var events = execution.Run.Events;
            check(events.Any(item => item.Kind == "Task held" && item.Target == "task:build") &&
                events.Any(item => item.Kind == "Sandbox backend discovered" && item.Text.Contains("available", StringComparison.Ordinal)) &&
                events.Any(item => item.Text == $"final project check {finalCommit} exit 0 sandbox docker") &&
                sandbox.Executions.Count == 1,
                "the product journal records the hold, backend recovery, and isolated final build once");
            await File.WriteAllTextAsync(Path.Combine(evidenceDirectory, "f09-product-fixture.json"),
                JsonSerializer.Serialize(new
                {
                    runId = execution.Run.Id,
                    baseCommit,
                    finalCommit,
                    checkoutStatus = originalStatus,
                    checkoutHash = localEditHash,
                    heldBeforeRecovery,
                    workerCallsBeforeRecovery,
                    sandbox = new { request.Target, request.Image, request.Executable, request.Arguments, request.NetworkAccess, request.ProcessLimit },
                    eventKinds = events.Select(item => item.Kind)
                }, new JsonSerializerOptions { WriteIndented = true }));
        }
        finally
        {
            await stop.CancelAsync();
            try { await server; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        }
    }

    private static async Task<T> ThrowsAsync<T>(Func<Task> operation, string assertion) where T : Exception
    {
        try
        {
            await operation();
            throw new InvalidOperationException(assertion);
        }
        catch (T error)
        {
            Console.WriteLine("PASS " + assertion);
            return error;
        }
    }

    private sealed class RecordingSandboxBackend : ISandboxExecutionBackend
    {
        private int available;
        public bool Available { get => Volatile.Read(ref available) != 0; set => Volatile.Write(ref available, value ? 1 : 0); }
        public List<SandboxExecutionRequest> Executions { get; } = [];

        public Task<SandboxBackend> DiscoverAsync(string image, CancellationToken cancellationToken = default) =>
            Task.FromResult(Available
                ? new SandboxBackend("docker", true, [], image)
                : new SandboxBackend("docker", false, ["engine stopped"], image));

        public Task<SandboxExecutionResult> ExecuteAsync(SandboxExecutionRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Executions.Add(request);
            return Task.FromResult(new SandboxExecutionResult(0, "fixture build passed", ""));
        }
    }

    private sealed class FakeDockerCommandRunner : IDockerCommandRunner
    {
        public List<string[]> Calls { get; } = [];
        public string ContainerId { get; } = "c" + Guid.NewGuid().ToString("N");
        public string ContainerName { get; private set; } = "";
        public bool BlockStart { get; init; }
        public bool BlockCreate { get; init; }
        public bool EngineAvailable { get; set; } = true;
        public bool DisappearOnStart { get; init; }

        public async Task<GitResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            var call = arguments.ToArray();
            Calls.Add(call);
            switch (call[0])
            {
                case "version": return EngineAvailable ? new(0, "26.1\n", "") : new(1, "", "engine stopped");
                case "info": return EngineAvailable ? new(0, "linux\n", "") : new(1, "", "engine stopped");
                case "context": return new(0, "desktop-linux\n", "");
                case "image": return new(0, "sha256:fixture\n", "");
                case "create":
                    var cidIndex = Array.IndexOf(call, "--cidfile");
                    var nameIndex = Array.IndexOf(call, "--name");
                    ContainerName = call[nameIndex + 1];
                    if (BlockCreate) await Task.Delay(Timeout.Infinite, cancellationToken);
                    await File.WriteAllTextAsync(call[cidIndex + 1], ContainerId, cancellationToken);
                    return new(0, "", "");
                case "start" when BlockStart:
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                    return new(0, "", "");
                case "start" when DisappearOnStart:
                    EngineAvailable = false;
                    return new(1, "", "Docker daemon stopped");
                case "start": return new(0, "fixture build passed", "");
                case "rm": return new(0, "", "");
                default: return new(2, "", "unexpected Docker command");
            }
        }
    }
}
