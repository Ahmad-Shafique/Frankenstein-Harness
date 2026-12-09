using System.Diagnostics;
using Xunit;

public sealed class CsvProjectAssertionTests
{
    [WindowsOnlyFact]
    [Trait("Category", "WindowsOnly")]
    public async Task CsvProjectRunsItsNamedContractAssertions()
    {
        using var root = new ContractTempDirectory("harness-csv-project-");
        var fixture = CreateGitFixture(root.Path);
        var actual = await ContractSuiteRunCache.GetAsync("csv-project",
            check => ContractSuiteScenarios.RunCsvAsync(fixture, check));

        Assert.True(actual.UnexpectedException == null,
            $"CSV project scenario threw: {actual.UnexpectedException}");
        Assert.True(actual.Checks.Count >= 220,
            $"CSV project produced {actual.Checks.Count} assertions; expected at least 220.");
        var failed = actual.Checks.Where(check => !check.Passed).ToArray();
        Assert.True(failed.Length == 0,
            "CSV project assertion failures:" + Environment.NewLine +
            string.Join(Environment.NewLine, failed.Select(check => $"[{check.Index + 1}] {check.Name}")));
    }

    private static string CreateGitFixture(string root)
    {
        var repository = Path.Combine(root, "repo");
        Directory.CreateDirectory(repository);
        var source = Path.Combine(ContractTestRepositoryRoot.Find(), "tests", "fixtures", "csv", "people.csv");
        File.Copy(source, Path.Combine(repository, "people.csv"));
        RunGit(repository, "init", "-b", "main");
        RunGit(repository, "add", "people.csv");
        RunGit(repository, "-c", "user.name=Harness fixture", "-c", "user.email=fixture@example.invalid",
            "commit", "-m", "Seed CSV project");
        return Path.Combine(repository, "people.csv");
    }

    private static void RunGit(string repository, params string[] arguments)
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
        var combined = output.GetAwaiter().GetResult() + error.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Git fixture command failed ({process.ExitCode}): {combined}");
    }
}

internal sealed class WindowsOnlyFactAttribute : FactAttribute
{
    public WindowsOnlyFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
            Skip = "Windows-only contract suite (credential store and process-crash fixtures).";
    }
}
