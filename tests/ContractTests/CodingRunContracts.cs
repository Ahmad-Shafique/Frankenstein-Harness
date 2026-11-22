using Harness.Core;
using Harness.Infrastructure;

internal static class CodingRunContracts
{
    public static async Task RunAsync(string fixture, Action<bool, string> check)
    {
        var root = Path.GetFullPath(fixture);
        var scratchRoot = Path.Combine(Path.GetDirectoryName(root)!, $"candidate-repair-{Guid.NewGuid():N}");
        var seedTree = Path.Combine(scratchRoot, "seed");
        var worktrees = Path.Combine(scratchRoot, "worktrees");
        var reference = $"refs/heads/harness/candidate-repair-{Guid.NewGuid():N}";
        var pauseReference = $"refs/heads/harness/plan-boundary-{Guid.NewGuid():N}";
        Directory.CreateDirectory(scratchRoot);
        var branchCreated = false;
        var pauseReferenceCreated = false;

        async Task<string> Git(string directory, params string[] arguments) =>
            (await GitIntegration.RunAsync(directory, arguments)).RequireSuccess();

        try
        {
            var original = await Git(root, "rev-parse", "HEAD");
            await Git(root, "worktree", "add", "--detach", "--", seedTree, original);
            await File.WriteAllTextAsync(Path.Combine(seedTree, "conflict.txt"), "base\n");
            await Git(seedTree, "add", "conflict.txt");
            await Git(seedTree, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid",
                "commit", "-m", "Seed candidate repair fixture");
            var baseCommit = await Git(seedTree, "rev-parse", "HEAD");
            await Git(root, "update-ref", reference, baseCommit);
            branchCreated = true;
            await Git(root, "worktree", "remove", "--force", "--", seedTree);

            var firstIntegrated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondCalls = 0;
            var secondRepairs = 0;
            var reports = new List<string>();
            var first = new CodingTask(new("first", "Set the initial value", [], "Keep the first value"),
                async (tree, _) =>
                {
                    await secondStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    await File.WriteAllTextAsync(Path.Combine(tree, "conflict.txt"), "first\n");
                },
                tree => Task.FromResult(ReadNormalized(Path.Combine(tree, "conflict.txt")) == "first\n"));
            var second = new CodingTask(new("second", "Add the second value", [], "Preserve the first value"),
                async (tree, _) =>
                {
                    var call = Interlocked.Increment(ref secondCalls);
                    secondStarted.TrySetResult();
                    var path = Path.Combine(tree, "conflict.txt");
                    if (call == 1)
                    {
                        await File.WriteAllTextAsync(path, "second\n");
                        await firstIntegrated.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    }
                    else
                    {
                        var current = ReadNormalized(path);
                        if (current != "first\n") throw new InvalidOperationException("Repair did not start from the accepted integration head.");
                        await File.WriteAllTextAsync(path, "first+second\n");
                    }
                },
                tree => Task.FromResult(ReadNormalized(Path.Combine(tree, "conflict.txt")) == "first+second\n"),
                Repair: async (tree, repair, _) =>
                {
                    if (repair.Reason != "merge conflict" || string.IsNullOrWhiteSpace(repair.FailedCandidate))
                        throw new InvalidOperationException("Merge repair did not include the failed candidate context.");
                    Interlocked.Increment(ref secondRepairs);
                    var path = Path.Combine(tree, "conflict.txt");
                    if (ReadNormalized(path) != "first\n")
                        throw new InvalidOperationException("Merge repair did not receive the current integrated file.");
                    await File.WriteAllTextAsync(path, "first+second\n");
                });

            var runner = new CodingRun(root, worktrees, reference, 2);
            var accepted = await runner.ExecuteAsync([first, second], message =>
            {
                Console.WriteLine($"candidate-repair: {message}");
                reports.Add(message);
                if (message.StartsWith("integrated first ", StringComparison.Ordinal)) firstIntegrated.TrySetResult();
            });
            var final = await Git(root, "show", $"{reference}:conflict.txt");
            check(accepted && final == "first+second" && secondCalls == 1 && secondRepairs == 1,
                "a conflicting candidate is retried from the current integration head");
            check(reports.Any(message => message.Contains("repairing second", StringComparison.OrdinalIgnoreCase)) &&
                reports.Count(message => message.StartsWith("integrated second ", StringComparison.Ordinal)) == 1,
                "candidate repair is visible and publishes exactly once");
            check(await Git(root, "rev-parse", "HEAD") == original && await Git(root, "status", "--porcelain") == "",
                "candidate repair preserves the selected checkout");

            var acceptedHead = await Git(root, "rev-parse", reference);
            var acceptanceCalls = 0;
            var acceptanceChecks = 0;
            var acceptanceRepairs = 0;
            var acceptanceReports = new List<string>();
            var acceptanceTask = new CodingTask(new("acceptance", "Repair the acceptance failure", [], "Set the value to good"),
                async (tree, _) =>
                {
                    var call = Interlocked.Increment(ref acceptanceCalls);
                    await File.WriteAllTextAsync(Path.Combine(tree, "conflict.txt"), call == 1 ? "bad\n" : "good\n");
                },
                async tree =>
                {
                    var attempt = Interlocked.Increment(ref acceptanceChecks);
                    if (attempt == 1 && await Git(root, "rev-parse", reference) != acceptedHead)
                        throw new InvalidOperationException("A rejected candidate advanced the integration ref.");
                    return ReadNormalized(Path.Combine(tree, "conflict.txt")) == "good\n";
                },
                Repair: async (tree, repair, _) =>
                {
                    if (repair.Reason != "task acceptance check failed" || string.IsNullOrWhiteSpace(repair.FailedCandidate))
                        throw new InvalidOperationException("Acceptance repair did not include the failed candidate context.");
                    Interlocked.Increment(ref acceptanceRepairs);
                    await File.WriteAllTextAsync(Path.Combine(tree, "conflict.txt"), "good\n");
                });
            var acceptanceAccepted = await new CodingRun(root, worktrees, reference, 1)
                .ExecuteAsync([acceptanceTask], acceptanceReports.Add);
            check(acceptanceAccepted && acceptanceCalls == 1 && acceptanceChecks == 2 && acceptanceRepairs == 1 &&
                await Git(root, "show", $"{reference}:conflict.txt") == "good",
                "a failed task acceptance check gets one replacement attempt");
            check(acceptanceReports.Any(message => message.Contains("repairing acceptance", StringComparison.OrdinalIgnoreCase)) &&
                await Git(root, "rev-parse", "HEAD") == original && await Git(root, "status", "--porcelain") == "",
                "acceptance repair is reported and leaves the selected checkout unchanged");

            var pauseBase = await Git(root, "rev-parse", reference);
            await Git(root, "update-ref", pauseReference, pauseBase);
            pauseReferenceCreated = true;
            var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var finishFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var pauseRequested = 0;
            var secondStarts = 0;
            var boundaryReports = new List<string>();
            var boundaryPlan = new[]
            {
                new CodingTask(new("boundary-first", "Complete the active task", [], "Publish the first task"),
                    async (tree, _) =>
                    {
                        firstStarted.TrySetResult();
                        await finishFirst.Task.WaitAsync(TimeSpan.FromSeconds(15));
                        await File.WriteAllTextAsync(Path.Combine(tree, "boundary-first.txt"), "done\n");
                    },
                    tree => Task.FromResult(ReadNormalized(Path.Combine(tree, "boundary-first.txt")) == "done\n")),
                new CodingTask(new("boundary-second", "Run the next task", [], "The next task is not dispatched yet"),
                    (tree, _) =>
                    {
                        Interlocked.Increment(ref secondStarts);
                        return File.WriteAllTextAsync(Path.Combine(tree, "boundary-second.txt"), "unexpected\n");
                    },
                    tree => Task.FromResult(File.Exists(Path.Combine(tree, "boundary-second.txt"))))
            };
            var boundaryRun = new CodingRun(root, worktrees, pauseReference, 1).ExecuteAsync(boundaryPlan,
                boundaryReports.Add, pauseDispatch: () => Volatile.Read(ref pauseRequested) != 0);
            await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Volatile.Write(ref pauseRequested, 1);
            finishFirst.TrySetResult();
            var boundaryAccepted = await boundaryRun;
            var boundaryValue = await Git(root, "show", $"{pauseReference}:boundary-first.txt");
            check(!boundaryAccepted && boundaryValue == "done" && secondStarts == 0 &&
                boundaryReports.Count(message => message.StartsWith("integrated boundary-first ", StringComparison.Ordinal)) == 1,
                "a live plan change stops new dispatch and settles the active task at its integration boundary");
        }
        finally
        {
            if (branchCreated)
                _ = await GitIntegration.RunAsync(root, "update-ref", "-d", reference);
            if (pauseReferenceCreated)
                _ = await GitIntegration.RunAsync(root, "update-ref", "-d", pauseReference);
            var registered = await GitIntegration.RunAsync(root, "worktree", "list", "--porcelain");
            if (registered.ExitCode == 0)
            {
                foreach (var worktree in registered.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                             .Where(line => line.StartsWith("worktree ", StringComparison.Ordinal))
                             .Select(line => line["worktree ".Length..].TrimEnd('\r'))
                             .Where(path => path.StartsWith(scratchRoot, StringComparison.OrdinalIgnoreCase)))
                    _ = await GitIntegration.RunAsync(root, "worktree", "remove", "--force", "--", worktree);
            }
            if (Directory.Exists(scratchRoot)) Directory.Delete(scratchRoot, recursive: true);
        }
    }

    private static string ReadNormalized(string path) =>
        File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);
}
