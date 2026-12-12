using System.Diagnostics;
using Harness.Coordinator;
using Harness.Core;
using Xunit;

public sealed class CsvProjectAssertionTests
{
    [Fact]
    [Trait("Category", "CrossPlatform")]
    public async Task CsvProjectRunsItsNamedContractAssertions()
    {
        using var root = new ContractTempDirectory("harness-csv-project-");
        var fixture = CreateGitFixture(root.Path);
        var actual = await ContractSuiteRunCache.GetAsync("csv-project",
            check => RunCrossPlatformCsvAsync(fixture, check));

        Assert.True(actual.UnexpectedException == null,
            $"CSV project scenario threw: {actual.UnexpectedException}");
        Assert.True(actual.Checks.Count >= 220,
            $"CSV project produced {actual.Checks.Count} assertions; expected at least 220.");
        var failed = actual.Checks.Where(check => !check.Passed).ToArray();
        Assert.True(failed.Length == 0,
            "CSV project assertion failures:" + Environment.NewLine +
            string.Join(Environment.NewLine, failed.Select(check => $"[{check.Index + 1}] {check.Name}")));
    }

    [WindowsOnlyFact]
    [Trait("Category", "WindowsOnly")]
    public void WindowsTransferScopeAcceptsCaseOnlyPathDifferences()
    {
        var root = Path.Combine(Path.GetTempPath(), "fh-transfer-" + Guid.NewGuid().ToString("N"));
        var candidate = Path.Combine(root.ToUpperInvariant(), "file.txt");

        Assert.Equal(StringComparison.OrdinalIgnoreCase, PathComparison.Host);
        Assert.Equal(Path.GetFullPath(candidate), AssistanceScopePolicy.RequireTransferPath(root, candidate));
    }

    internal static async Task RunCrossPlatformCsvAsync(string fixture, Action<bool, string> check)
    {
        try
        {
            var fixtureDirectory = Path.GetDirectoryName(fixture)
                ?? throw new ArgumentException("The CSV repository must have a parent directory.", nameof(fixture));

            await GitContracts.RunAsync(fixture, check);
            await CodingRunContracts.RunAsync(fixture, check);
            await ProjectRecoveryContracts.RunAsync(fixture, check);
            await DeepSeekContracts.VerifyRunAsync(fixture, check);
            await DeepSeekContracts.VerifyRunAsync(fixture, check, manual: true);
            await DeepSeekContracts.VerifyContextWindowRejectionAsync(fixture, check);
            await DeepSeekContracts.VerifyCancellationAsync(fixture, check);
            await DeepSeekContracts.VerifyProposalAsync(fixtureDirectory, check);
            await DeepSeekContracts.VerifyConfigurationAsync(Path.Combine(fixtureDirectory, "provider-contract"), check);
            await DeepSeekContracts.VerifyStartupDiscoveryAsync(Path.Combine(fixtureDirectory, "provider-startup"), check);
            UsageContracts.Run(Path.Combine(fixtureDirectory, "usage-contract"), check);
            CommentContracts.Run(Path.Combine(fixtureDirectory, "comment-contract"), check);
            PermissionContracts.Run(Path.Combine(fixtureDirectory, "permission-contract"), check);
            await ArtifactContracts.RunAsync(Path.Combine(fixtureDirectory, "artifact-contract"), check);
            await HandoffContracts.RunAsync(Path.Combine(fixtureDirectory, "handoff-contract"), check);
            GitChangesContracts.Run(Path.Combine(fixtureDirectory, "git-changes-contract"), check);
            ReadinessContracts.Run(Path.Combine(fixtureDirectory, "doctor-contract"), check);
            await SessionContracts.RunAsync(Path.Combine(fixtureDirectory, "session-contract"), check);
            await DecisionExplanationContracts.RunAsync(Path.Combine(fixtureDirectory, "explain-contract"), check);
            SupervisorContracts.RunS01(Path.Combine(fixtureDirectory, "supervisor-s01"), check);
            SupervisorContracts.RunS02(Path.Combine(fixtureDirectory, "supervisor-s02"), check);
            SupervisorContracts.RunS03(Path.Combine(fixtureDirectory, "supervisor-s03"), check);
            SupervisorContracts.RunS04(Path.Combine(fixtureDirectory, "supervisor-s04"), check);
            RemoteAdapterContracts.Run(Path.Combine(fixtureDirectory, "remote-adapters"), check);
            GoalReviewContracts.Run(Path.Combine(fixtureDirectory, "goal-review-contract"), check);
            WorkflowContracts.Run(Path.Combine(fixtureDirectory, "workflow-contract"), check);
            SessionSearchContracts.Run(Path.Combine(fixtureDirectory, "session-search-contract"), check);
            IsolationContracts.Run(Path.Combine(fixtureDirectory, "isolation-contract"), check);
            await SandboxExecutionContracts.RunAsync(Path.Combine(fixtureDirectory, "sandbox-execution-contract"), check);
            await GoalJudgeContracts.RunAsync(Path.Combine(fixtureDirectory, "goal-judge-contract"), check);
            await ProviderReconnectionContracts.RunAsync(Path.Combine(fixtureDirectory, "provider-reconnection-contract"), check);
            await CacheWarmingContracts.RunAsync(Path.Combine(fixtureDirectory, "cache-warming-contract"), check);
            await ProposalContracts.RunAsync(Path.Combine(fixtureDirectory, "proposal-contract"), check);
            await ToolResultContracts.RunAsync(Path.Combine(fixtureDirectory, "tool-result-contract"), check);
            AssistanceContracts.Run(Path.Combine(fixtureDirectory, "assistance-contract"), check);
            ClientContracts.Run(Path.Combine(fixtureDirectory, "client-contract"), check);
            await CatalogContracts.RunAsync(Path.Combine(fixtureDirectory, "catalog-contract"), check);
            await ToolScriptContracts.RunAsync(Path.Combine(fixtureDirectory, "tool-script-contract"), check);
            StaffingContracts.VerifyOwnership(Path.Combine(fixtureDirectory, "staffing-contract"), check);
            StaffingContracts.VerifyProgress(Path.Combine(fixtureDirectory, "staffing-progress"), check);
            await StaffingContracts.VerifyPlannerFenceAsync(Path.Combine(fixtureDirectory, "planner-fence"), check);
            await StaffingContracts.VerifyProjectPlanningAsync(Path.Combine(fixtureDirectory, "project-planning"), fixture, check);
            await ProjectCandidateRepairContracts.RunAsync(Path.Combine(fixtureDirectory, "project-candidate-repair"), check);
        }
        finally
        {
            TestProcess.CleanupOwnedFiles();
        }
    }

    internal static string CreateGitFixture(string root)
    {
        var repository = Path.Combine(root, "repo");
        Directory.CreateDirectory(repository);
        var source = Path.Combine(ContractTestRepositoryRoot.Find(), "tests", "fixtures", "csv", "people.csv");
        File.Copy(source, Path.Combine(repository, "people.csv"));
        RunGit(repository, "init", "-b", "main");
        RunGit(repository, "add", "people.csv");
        RunGit(repository, "-c", "user.name=Harness fixture", "-c", "user.email=fixture@example.invalid",
            "commit", "-m", "Seed CSV project");
        return repository;
    }

    internal static string RunGit(string repository, params string[] arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo("git")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };
        process.StartInfo.ArgumentList.Add("-C");
        process.StartInfo.ArgumentList.Add(repository);
        foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
        if (!process.Start()) throw new IOException("Could not start Git for the CSV fixture.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            process.WaitForExit();
            throw new TimeoutException($"Git fixture command timed out: git {string.Join(' ', arguments)}");
        }
        var standardOutput = output.GetAwaiter().GetResult();
        var standardError = error.GetAwaiter().GetResult();
        var combined = standardOutput + standardError;
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Git fixture command failed ({process.ExitCode}): {combined}");
        return standardOutput;
    }
}

internal sealed class WindowsOnlyFactAttribute : FactAttribute
{
    public WindowsOnlyFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Windows host contract.";
    }
}
