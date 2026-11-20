using Harness.Core;
using Harness.Infrastructure;

internal static class ProjectIntake
{
    public static async Task<Reply> ExecuteAsync(FixtureJournal journal, Command command)
    {
        if (command.SelectProject is not { } selection) return journal.Execute(command);
        if (journal.FindReceipt(command.Id) is { } receipt) return receipt;
        try
        {
            if (!Path.IsPathFullyQualified(selection.Directory) || string.IsNullOrWhiteSpace(selection.Revision))
                return journal.Execute(command);
            var root = await CodingRun.Git(Path.GetFullPath(selection.Directory), "rev-parse", "--show-toplevel");
            var revision = await CodingRun.Git(root, "rev-parse", "--verify", "--end-of-options",
                selection.Revision + "^{commit}");
            var dirty = await CodingRun.Git(root, "--no-optional-locks", "status", "--porcelain");
            return journal.Execute(command, new ProjectContext(Path.GetFullPath(root), revision, dirty.Length != 0));
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return journal.Execute(command);
        }
    }
}
