namespace Harness.Infrastructure;

public sealed record GitResult(int ExitCode, string Output, string Error)
{
    public string RequireSuccess()
    {
        if (ExitCode != 0) throw new IOException(Error.Trim());
        return Output.Trim();
    }
}

public sealed record VerifiedIntegration(string Ref, string Previous, string Candidate, string Worktree);
public enum CandidateRejectionReason { MergeFailed, CheckRejected }
public sealed record CandidateVerification(string? Integrated, CandidateRejectionReason? Rejection);

public sealed class GitIntegration(string repository, string scratch)
{
    private static readonly SemaphoreSlim WorktreeCommands = new(1, 1);

    public async Task<string?> VerifyAsync(
        string integrationRef, string candidateCommit, Func<string, Task<bool>> check,
        Func<VerifiedIntegration, Task>? beforePublish = null, Func<VerifiedIntegration, Task>? afterPublish = null)
        => (await VerifyDetailedAsync(integrationRef, candidateCommit, check, beforePublish, afterPublish)).Integrated;

    public async Task<CandidateVerification> VerifyDetailedAsync(
        string integrationRef, string candidateCommit, Func<string, Task<bool>> check,
        Func<VerifiedIntegration, Task>? beforePublish = null, Func<VerifiedIntegration, Task>? afterPublish = null)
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
            if (merge.ExitCode != 0) return new(null, CandidateRejectionReason.MergeFailed);

            var result = (await RunAsync(tree, "rev-parse", "HEAD")).RequireSuccess();
            if (!await check(tree)) return new(null, CandidateRejectionReason.CheckRejected);
            if ((await RunAsync(tree, "rev-parse", "HEAD")).RequireSuccess() != result)
                throw new IOException("Verification changed the candidate commit.");
            var dirty = (await RunAsync(tree, "status", "--porcelain")).RequireSuccess();
            if (dirty.Length != 0) throw new IOException("Verification changed the candidate worktree.");
            var verified = new VerifiedIntegration(integrationRef, head, result, tree);
            if (beforePublish != null) await beforePublish(verified);
            await PublishAsync(verified);
            if (afterPublish != null) await afterPublish(verified);
            return new(result, null);
        }
        finally
        {
            (await RunAsync(repository, "worktree", "remove", "--force", "--", tree)).RequireSuccess();
        }
    }

    public async Task PublishAsync(VerifiedIntegration intent)
    {
        if (!intent.Ref.StartsWith("refs/heads/harness/", StringComparison.Ordinal))
            throw new ArgumentException("Expected a harness integration branch.", nameof(intent));
        var worktrees = (await RunAsync(repository, "worktree", "list", "--porcelain")).RequireSuccess();
        if (worktrees.Split('\n').Any(line => line.TrimEnd() == $"branch {intent.Ref}"))
            throw new IOException("The integration branch is checked out.");
        (await RunAsync(repository, "update-ref", intent.Ref, intent.Candidate, intent.Previous)).RequireSuccess();
    }

    public async Task<string> ReconcileAsync(VerifiedIntegration intent)
    {
        var actual = (await RunAsync(repository, "rev-parse", "--verify", "--end-of-options",
            intent.Ref + "^{commit}")).RequireSuccess();
        if (actual == intent.Candidate) return "observed";
        if (actual != intent.Previous)
            throw new IOException($"Integration ref diverged (observed {actual}).");
        await PublishAsync(intent);
        return "published";
    }

    public static async Task<GitResult> RunAsync(string directory, params string[] arguments)
        => await RunAsync(directory, CancellationToken.None, arguments);

    public static async Task<GitResult> RunAsync(string directory, CancellationToken cancellationToken,
        params string[] arguments)
    {
        var start = SupervisedProcess.StartInfo("git", directory, arguments);
        if (arguments.FirstOrDefault() != "worktree") return await SupervisedProcess.RunAsync(start, cancellationToken);

        // Git enumerates the shared worktree registry even when removing a single worktree.
        await WorktreeCommands.WaitAsync(cancellationToken);
        try { return await SupervisedProcess.RunAsync(start, cancellationToken); }
        finally { WorktreeCommands.Release(); }
    }
}
