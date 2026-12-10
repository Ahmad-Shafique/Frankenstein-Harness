using System.Text.Json;
using Harness.Core;
using Harness.Infrastructure;
using Harness.Providers;

internal static class ProjectCandidateRepairContracts
{
    public static async Task RunAsync(string directory, Action<bool, string> check)
    {
        Directory.CreateDirectory(directory);
        using var fixtureDirectory = new ContractTempDirectory("hpr-");
        var fixtureRoot = fixtureDirectory.Path;
        var repository = Path.Combine(fixtureRoot, "project");
        Directory.CreateDirectory(repository);
        var file = Path.Combine(repository, "people.csv");
        const string original = "id,name\nseed,base\n";
        await File.WriteAllTextAsync(file, original);
        await CodingRun.Git(repository, "init", "-b", "main");
        await CodingRun.Git(repository, "config", "user.name", "Candidate repair fixture");
        await CodingRun.Git(repository, "config", "user.email", "fixture@example.invalid");
        await CodingRun.Git(repository, "add", "people.csv");
        await CodingRun.Git(repository, "commit", "-m", "Seed repair project");
        var baseCommit = await CodingRun.Git(repository, "rev-parse", "HEAD");
        var localFile = Path.Combine(repository, "local-only.txt");
        await File.WriteAllTextAsync(localFile, "Keep this checkout edit.\n");
        var localFileHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            await File.ReadAllBytesAsync(localFile)));

        const string goal = "Repair a rejected project candidate";
        var route = new ModelRoute("project-repair", "worker-v1");
        var provider = new ProviderConnection(route.ConnectionId, "fixture-credential", [route.ModelId]);
        var workerTurns = 0;
        var repairContextValid = false;
        string? failedCandidate = null;
        var connection = new ScriptedConnection(route.ConnectionId, route.ModelId, input =>
        {
            var jsonStart = input.IndexOf('{');
            using var document = JsonDocument.Parse(input[jsonStart..]);
            var context = document.RootElement;
            if (!context.TryGetProperty("task", out var task))
            {
                if (context.GetProperty("goal").GetString() != goal)
                    throw new InvalidOperationException("Project planner received the wrong goal.");
                return JsonSerializer.Serialize(new[]
                {
                    new PlannedTask("repair", "Add the repaired row", [], "Keep the base row and add a repaired row", 5,
                        Files: ["people.csv"])
                });
            }

            if (task.GetProperty("Id").GetString() != "repair")
                throw new InvalidOperationException("Unexpected project worker assignment.");
            var current = context.GetProperty("files").EnumerateArray().Single(value =>
                value.GetProperty("Path").GetString() == "people.csv").GetProperty("Content").GetString();
            var normalizedCurrent = current?.Replace("\r\n", "\n", StringComparison.Ordinal);
            var taskBase = context.GetProperty("baseRevision").GetString();
            var repair = context.GetProperty("repair");
            var turn = Interlocked.Increment(ref workerTurns);
            if (turn == 1)
            {
                if (repair.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) ||
                    taskBase != baseCommit || normalizedCurrent != original)
                    throw new InvalidOperationException($"Initial project worker turn used base {taskBase}, repair {repair.ValueKind}, and content {JsonSerializer.Serialize(normalizedCurrent)}.");
                return JsonSerializer.Serialize(new[]
                {
                    new { Path = "people.csv", Content = "id,name  \nseed,invalid\n" }
                });
            }

            if (turn != 2 || repair.ValueKind != JsonValueKind.Object || taskBase != baseCommit || normalizedCurrent != original ||
                repair.GetProperty("reason").GetString() != "task acceptance check failed" ||
                repair.GetProperty("failedCandidate").GetString() is not { Length: 40 or 64 } candidate ||
                !repair.GetProperty("failedChange").GetString()!.Contains("id,name  ", StringComparison.Ordinal))
                throw new InvalidOperationException("Project worker repair omitted the failure, candidate diff, or current base.");

            failedCandidate = candidate;
            repairContextValid = true;
            return JsonSerializer.Serialize(new[]
            {
                new { Path = "people.csv", Content = "id,name\nseed,repaired\n" }
            });
        });

        var stateDirectory = Path.Combine(fixtureRoot, "state");
        var pipe = "HarnessProjectRepair." + Guid.NewGuid().ToString("N");
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(50));
        var server = FixtureServer.RunAsync(stateDirectory, pipe, providerFactory: _ => connection, serverToken: stop.Token);
        try
        {
            await Task.Delay(100, stop.Token);
            if (server.IsFaulted) throw new InvalidOperationException("Project repair fixture server failed to start.", server.Exception);
            async Task<Reply> Send(string text) => await FixtureClient.SendAsync(pipe,
                new(Guid.NewGuid(), text), stop.Token);

            var added = await Send("/provider add-deepseek-manual project-repair fixture-credential");
            var models = await Send("/provider set-models project-repair worker-v1");
            var selected = await FixtureClient.SendAsync(pipe,
                new(Guid.NewGuid(), "", new(repository, baseCommit)), stop.Token);
            var profile = await FixtureClient.SendAsync(pipe,
                new(Guid.NewGuid(), "", SaveProfile: new(selected.Project,
                    new ProjectModelProfile(route, [route], null))), stop.Token);
            var launch = await Send("/plan-project " + goal);
            var status = launch;
            var planDeadline = DateTimeOffset.UtcNow.AddSeconds(10);
            while (DateTimeOffset.UtcNow < planDeadline)
            {
                status = await Send("/status");
                if (status.Run?.Events.Any(item => item.Kind == "Plan accepted") == true) break;
                if (status.Run?.Lifecycle == RunLifecycle.Rejected)
                    throw new InvalidOperationException(status.Run.Events[^1].Text);
                await Task.Delay(50, stop.Token);
            }
            if (status.Run?.Events.Any(item => item.Kind == "Plan accepted") != true)
                throw new TimeoutException("Project repair plan was not accepted.");

            var executionCommand = OperatingSystem.IsWindows()
                ? $"/execute-plan \"{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe")}\" -NoProfile -Command \"exit 0\""
                : "/execute-plan \"/bin/sh\" -c \"exit 0\"";
            var execution = await Send(executionCommand);
            if (execution.Run?.Id == null) throw new InvalidOperationException("Project plan execution did not start.");
            var integrationRef = $"refs/heads/harness/run-{execution.Run.Id:N}";

            async Task<Guid> WaitForApprovalAsync()
            {
                var deadline = DateTimeOffset.UtcNow.AddSeconds(12);
                while (DateTimeOffset.UtcNow < deadline)
                {
                    var pending = await Send("/approvals");
                    if (pending.Approvals is { Length: 1 }) return pending.Approvals[0].Id;
                    if (pending.Approvals is { Length: > 1 })
                        throw new InvalidOperationException("Unexpected project repair approval count.");
                    var snapshot = await Send("/status");
                    if (snapshot.Run?.Lifecycle == RunLifecycle.Rejected)
                        throw new InvalidOperationException(snapshot.Run.Events[^1].Text);
                    await Task.Delay(50, stop.Token);
                }
                throw new TimeoutException("Project worker proposal did not reach approval.");
            }

            var firstApproval = await WaitForApprovalAsync();
            if (await CodingRun.Git(repository, "rev-parse", "--verify", integrationRef) != baseCommit)
                throw new InvalidOperationException("A worker proposal changed the integration ref before acceptance.");
            _ = await Send($"/approve {firstApproval:D}");

            var repairApproval = await WaitForApprovalAsync();
            var repairStatus = await Send("/status");
            if (repairStatus.Run?.Events.Count(item => item.Text == "repairing repair after task acceptance check failed") != 1 ||
                await CodingRun.Git(repository, "rev-parse", "--verify", integrationRef) != baseCommit)
                throw new InvalidOperationException("Rejected candidate was published or its repair was not bounded.");
            _ = await Send($"/approve {repairApproval:D}");

            var completionDeadline = DateTimeOffset.UtcNow.AddSeconds(12);
            while (DateTimeOffset.UtcNow < completionDeadline)
            {
                status = await Send("/status");
                if (status.Run?.Lifecycle == RunLifecycle.Completed) break;
                if (status.Run?.Lifecycle == RunLifecycle.Rejected)
                    throw new InvalidOperationException(status.Run.Events[^1].Text);
                await Task.Delay(50, stop.Token);
            }

            var accepted = await CodingRun.Git(repository, "rev-parse", "--verify", integrationRef);
            var acceptedParent = await CodingRun.Git(repository, "rev-parse", $"{accepted}^");
            var content = await CodingRun.Git(repository, "show", $"{accepted}:people.csv");
            var events = status.Run!.Events.Select(item => item.Text).ToArray();
            check(added.Message.StartsWith("Provider connection saved", StringComparison.Ordinal) &&
                models.Message.StartsWith("Saved 1 manual models", StringComparison.Ordinal) &&
                profile.Profile?.Planner == route && workerTurns == 2 && repairContextValid &&
                failedCandidate is { Length: 40 or 64 } && accepted != baseCommit && accepted != failedCandidate &&
                acceptedParent == baseCommit && content == "id,name\nseed,repaired",
                "project plan repairs a rejected worker candidate from the current integration head");
            check(events.Count(text => text.StartsWith("candidate check repair ", StringComparison.Ordinal) &&
                    !text.EndsWith(" exit 0", StringComparison.Ordinal)) == 1 &&
                events.Count(text => text.StartsWith("candidate check repair ", StringComparison.Ordinal) && text.EndsWith(" exit 0", StringComparison.Ordinal)) == 1 &&
                events.Count(text => text == "repairing repair after task acceptance check failed") == 1 &&
                events.Any(text => text == $"integrated repair {accepted}") &&
                events.Any(text => text == $"final project check {accepted} exit 0"),
                "project candidate repair publishes only the passing replacement");
            check(await CodingRun.Git(repository, "rev-parse", "HEAD") == baseCommit &&
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(localFile))) == localFileHash,
                "project candidate repair preserves the selected checkout");
            var evidence = new
            {
                fixtureRoot,
                runId = execution.Run.Id,
                baseCommit,
                failedCandidate,
                acceptedCommit = accepted,
                repairContextValid,
                workerTurns,
                candidateChecks = events.Where(text => text.StartsWith("candidate check repair ", StringComparison.Ordinal))
            };
            await File.WriteAllTextAsync(Path.Combine(directory, "project-candidate-repair.json"),
                JsonSerializer.Serialize(evidence, new JsonSerializerOptions { WriteIndented = true }));
        }
        finally
        {
            await stop.CancelAsync();
            try { await server; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        }
    }
}
