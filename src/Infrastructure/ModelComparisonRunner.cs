using System.Diagnostics;
using Harness.Core;

namespace Harness.Infrastructure;

/// <summary>
/// Runs controlled model comparison trials in separate disposable Git worktrees from one
/// pinned baseline commit while enforcing a shared token/spend budget cap (S07 / M3-07).
/// </summary>
public static class ModelComparisonRunner
{
    public sealed record TrialOutcome(
        bool Accepted,
        long ElapsedMs,
        int Retries,
        int HumanInterventions,
        long TokensUsed,
        decimal? Cost,
        string? Currency,
        string PricingProvenance,
        string? FailureReason = null);

    public static ComparisonReport Run(
        ComparisonSpec spec,
        string scratchRoot,
        long reserveTokensPerTrial,
        Func<ModelRoute, int, string, TrialOutcome> executeTrial,
        CancellationToken cancellationToken = default)
    {
        if (spec.CandidateRoutes.Length < 2)
            throw new ArgumentException("A comparison requires at least two candidate routes.", nameof(spec));
        if (spec.TrialsPerRoute < 1)
            throw new ArgumentOutOfRangeException(nameof(spec), "TrialsPerRoute must be at least 1.");
        if (spec.TotalTokenBudgetCap <= 0)
            throw new ArgumentOutOfRangeException(nameof(spec), "TotalTokenBudgetCap must be positive.");

        scratchRoot = Path.GetFullPath(scratchRoot);
        Directory.CreateDirectory(scratchRoot);
        var trials = new List<ComparisonTrialRecord>();
        var createdWorktrees = new List<string>();
        long spentTokens = 0;
        decimal spentCost = 0m;
        var stoppedByBudget = false;

        try
        {
            for (var trialIndex = 1; trialIndex <= spec.TrialsPerRoute; trialIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (var route in spec.CandidateRoutes)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (spentTokens + reserveTokensPerTrial > spec.TotalTokenBudgetCap ||
                        (spec.TotalSpendCap is { } maxSpend && spentCost >= maxSpend))
                    {
                        stoppedByBudget = true;
                        break;
                    }

                    var safeRoute = $"{route.ConnectionId}-{route.ModelId}".Replace('/', '-').Replace('\\', '-');
                    var worktreePath = Path.Combine(scratchRoot, $"wt-{safeRoute}-t{trialIndex}-{Guid.NewGuid():N}"[..Math.Min(48, $"wt-{safeRoute}-t{trialIndex}-{Guid.NewGuid():N}".Length)]);
                    if (Directory.Exists(Path.Combine(spec.FixturePath, ".git")) || File.Exists(Path.Combine(spec.FixturePath, ".git")))
                    {
                        createdWorktrees.Add(worktreePath);
                        RunGit(spec.FixturePath, cancellationToken, "worktree", "add", "--detach", worktreePath, spec.BaselineCommit);
                    }
                    else
                    {
                        Directory.CreateDirectory(worktreePath);
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    var outcome = executeTrial(route, trialIndex, worktreePath);
                    spentTokens += Math.Max(0, outcome.TokensUsed);
                    if (outcome.Cost is { } cost) spentCost += cost;

                    trials.Add(new ComparisonTrialRecord(
                        Guid.NewGuid(),
                        route,
                        trialIndex,
                        worktreePath,
                        spec.BaselineCommit,
                        outcome.Accepted,
                        outcome.ElapsedMs,
                        outcome.Retries,
                        outcome.HumanInterventions,
                        outcome.TokensUsed,
                        outcome.Cost,
                        outcome.Currency,
                        outcome.PricingProvenance,
                        outcome.FailureReason));
                }
                if (stoppedByBudget) break;
            }
        }
        finally
        {
            foreach (var worktree in createdWorktrees)
            {
                try { RunGit(spec.FixturePath, "worktree", "remove", "--force", worktree); }
                catch { /* best-effort disposable cleanup */ }
            }
        }

        return ModelComparisonPolicy.Summarize(spec, trials.ToArray(), stoppedByBudget);
    }

    private static void RunGit(string repository, params string[] arguments)
        => RunGitProcess("git", repository, arguments);

    private static void RunGit(string repository, CancellationToken cancellationToken, params string[] arguments)
        => RunGitProcess("git", repository, cancellationToken, arguments);

    internal static void RunGitProcess(string executable, string repository, params string[] arguments)
        => RunGitProcess(executable, repository, default, arguments);

    internal static void RunGitProcess(string executable, string repository, CancellationToken cancellationToken,
        params string[] arguments)
    {
        var info = new ProcessStartInfo(executable)
        {
            WorkingDirectory = repository,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in arguments) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException($"Could not start {executable}.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try { process.WaitForExitAsync(cancellationToken).GetAwaiter().GetResult(); }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            process.WaitForExit();
            throw;
        }
        Task.WhenAll(stdout, stderr).GetAwaiter().GetResult();
        if (process.ExitCode != 0)
            throw new IOException($"git {string.Join(' ', arguments)} failed: {stderr.Result.Trim()} {stdout.Result.Trim()}");
    }
}
