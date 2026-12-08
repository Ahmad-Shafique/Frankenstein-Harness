using Xunit;

internal static class M4TestSupport
{
    public static string RepositoryRoot
    {
        get
        {
            var current = new DirectoryInfo(Environment.CurrentDirectory);
            while (current != null)
            {
                if (File.Exists(Path.Combine(current.FullName, "docs", "contracts", "m4", "README.md")))
                    return current.FullName;
                current = current.Parent;
            }
            throw new DirectoryNotFoundException("Could not find the repository root containing the M4 contract README.");
        }
    }

    public static Action<bool, string> AssertCheck => (passed, name) => Assert.True(passed, name);

    public static void AssertSelected(Action<Action<bool, string>> run, Func<string, bool> selected)
    {
        var checkedCount = 0;
        var failures = new List<string>();
        run((passed, name) =>
        {
            if (!selected(name)) return;
            checkedCount++;
            if (!passed) failures.Add(name);
        });
        Assert.True(checkedCount > 0, "The scenario did not expose any named assertions.");
        Assert.True(failures.Count == 0, "Failed assertions:" + Environment.NewLine + string.Join(Environment.NewLine, failures));
    }

    public static void WithTemp(string name, Action<string> action)
    {
        using var root = new ContractTempDirectory($"m4-{name}-");
        action(root.Path);
    }
}
