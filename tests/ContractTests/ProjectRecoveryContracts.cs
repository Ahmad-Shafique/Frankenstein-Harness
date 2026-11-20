using Harness.Core;
using Harness.Infrastructure;

internal static class ProjectRecoveryContracts
{
    public static async Task RunAsync(string repository, Action<bool, string> check)
    {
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
    }
}
