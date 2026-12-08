internal static class AuditStaticContracts
{
    public static void Run(Action<bool, string> check)
    {
        var root = FindRepositoryRoot();
        var acceptancePath = Path.Combine(root, "eng", "test-acceptance.ps1");
        var acceptance = File.ReadAllText(acceptancePath);
        check(!acceptance.Contains("\"$fresh.Run.Id\"", StringComparison.Ordinal) &&
              acceptance.Contains("$null -ne $fresh.Run -and $fresh.Run.Id -eq $completedRunId", StringComparison.Ordinal),
            "AF-09 PowerShell assertion uses a null-guarded Run.Id comparison (runtime PENDING-WINDOWS)");
    }

    private static string FindRepositoryRoot()
    {
        foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            for (var directory = new DirectoryInfo(start); directory != null; directory = directory.Parent)
                if (File.Exists(Path.Combine(directory.FullName, "eng", "test-acceptance.ps1")))
                    return directory.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate eng/test-acceptance.ps1 from the contract test output directory.");
    }
}
