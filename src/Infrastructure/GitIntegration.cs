using System.Diagnostics;

namespace Harness.Infrastructure;

public sealed record GitResult(int ExitCode, string Output, string Error)
{
    public string RequireSuccess()
    {
        if (ExitCode != 0) throw new IOException(Error.Trim());
        return Output.Trim();
    }
}

public sealed class GitIntegration(string repository, string scratch)
{
    public async Task<string?> VerifyAsync(
        string integrationRef, string candidateCommit, Func<string, Task<bool>> check)
    {
        if (!integrationRef.StartsWith("refs/heads/harness/", StringComparison.Ordinal))
            throw new ArgumentException("Expected a harness integration branch.", nameof(integrationRef));

        var head = (await RunAsync(repository, "rev-parse", "--verify", "--end-of-options",
            integrationRef + "^{commit}")).RequireSuccess();
        var candidate = (await RunAsync(repository, "rev-parse", "--verify", "--end-of-options",
            candidateCommit + "^{commit}")).RequireSuccess();
        Directory.CreateDirectory(scratch);
        var tree = Path.GetFullPath(Path.Combine(scratch, Guid.NewGuid().ToString("N")));
        (await RunAsync(repository, "worktree", "add", "--detach", "--", tree, head)).RequireSuccess();

        try
        {
            var merge = await RunAsync(tree, "-c", "user.name=Harness", "-c",
                "user.email=harness@example.invalid", "merge", "--no-edit", "--", candidate);
            if (merge.ExitCode != 0) return null;

            var result = (await RunAsync(tree, "rev-parse", "HEAD")).RequireSuccess();
            if (!await check(tree)) return null;
            if ((await RunAsync(tree, "rev-parse", "HEAD")).RequireSuccess() != result)
                throw new IOException("Verification changed the candidate commit.");
            var dirty = (await RunAsync(tree, "status", "--porcelain")).RequireSuccess();
            if (dirty.Length != 0) throw new IOException("Verification changed the candidate worktree.");
            var worktrees = (await RunAsync(repository, "worktree", "list", "--porcelain")).RequireSuccess();
            if (worktrees.Split('\n').Any(line => line.TrimEnd() == $"branch {integrationRef}"))
                throw new IOException("The integration branch is checked out.");
            (await RunAsync(repository, "update-ref", integrationRef, result, head)).RequireSuccess();
            return result;
        }
        finally
        {
            (await RunAsync(repository, "worktree", "remove", "--force", "--", tree)).RequireSuccess();
        }
    }

    public static async Task<GitResult> RunAsync(string directory, params string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Could not start Git.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return new(process.ExitCode, await output, await error);
    }
}
