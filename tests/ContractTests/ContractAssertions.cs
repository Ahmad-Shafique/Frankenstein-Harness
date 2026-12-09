using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;

internal sealed record CapturedContractCheck(int Index, string Name, bool Passed);

internal sealed record CapturedContractSuite(
    string Name,
    IReadOnlyList<CapturedContractCheck> Checks,
    Exception? UnexpectedException);

internal sealed class ContractAssertionCapture
{
    private readonly object gate = new();
    private readonly List<CapturedContractCheck> checks = [];

    public void Record(bool passed, string name)
    {
        lock (gate)
            checks.Add(new(checks.Count, name, passed));
    }

    public CapturedContractSuite Snapshot(string suite, Exception? unexpectedException = null)
    {
        lock (gate)
            return new(suite, checks.ToArray(), unexpectedException);
    }
}

/// <summary>Runs each stateful contract scenario once per testhost process.</summary>
internal static class ContractSuiteRunCache
{
    private static readonly ConcurrentDictionary<string, Lazy<Task<CapturedContractSuite>>> runs = new(StringComparer.Ordinal);

    public static Task<CapturedContractSuite> GetAsync(string name, Func<Action<bool, string>, Task> run)
    {
        var lazy = runs.GetOrAdd(name, _ => new Lazy<Task<CapturedContractSuite>>(
            () => ExecuteAsync(name, run), LazyThreadSafetyMode.ExecutionAndPublication));
        return lazy.Value;
    }

    public static Task<CapturedContractSuite> GetAsync(string name, Action<Action<bool, string>> run) =>
        GetAsync(name, check =>
        {
            run(check);
            return Task.CompletedTask;
        });

    private static async Task<CapturedContractSuite> ExecuteAsync(
        string name,
        Func<Action<bool, string>, Task> run)
    {
        var capture = new ContractAssertionCapture();
        Exception? unexpected = null;
        try
        {
            await run(capture.Record);
        }
        catch (Exception error)
        {
            unexpected = error;
        }
        return capture.Snapshot(name, unexpected);
    }
}

internal static class ContractAssertionCatalog
{
    public static IReadOnlyList<string> Load(string suite)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var suffix = $".assertions.{suite}.json";
        var resource = assembly.GetManifestResourceNames()
            .SingleOrDefault(name => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
        if (resource == null)
            throw new InvalidOperationException($"No embedded assertion catalog ending in '{suffix}' was found.");
        using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The assertion catalog '{resource}' could not be opened.");
        var names = JsonSerializer.Deserialize<string[]>(stream)
            ?? throw new InvalidDataException($"The assertion catalog '{resource}' was empty or invalid.");
        if (names.Length == 0 || names.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException($"The assertion catalog '{resource}' has an empty name.");
        return names;
    }

    public static IEnumerable<object[]> Rows(string suite) =>
        Load(suite).Select((name, index) => new object[] { index, name });
}

internal static class ContractAssertionChecks
{
    public static void AssertCase(CapturedContractSuite actual, int index, string expectedName)
    {
        var matches = actual.Checks.Where(check => string.Equals(check.Name, expectedName, StringComparison.Ordinal)).ToArray();
        if (matches.Length == 0)
        {
            Xunit.Assert.Fail(
                $"{actual.Name} case #{index + 1} '{expectedName}' was not recorded. " +
                $"Recorded checks: {actual.Checks.Count}." +
                (actual.UnexpectedException == null ? string.Empty : $" Scenario error: {actual.UnexpectedException}"));
            return;
        }

        var failed = matches.Where(check => !check.Passed).ToArray();
        Xunit.Assert.True(failed.Length == 0,
            $"{actual.Name} case #{index + 1} '{expectedName}' failed " +
            $"(expected: all {matches.Length} matching check(s) passed; actual: {failed.Length} failed at index " +
            $"{string.Join(", ", failed.Select(check => check.Index + 1))})." +
            (actual.UnexpectedException == null ? string.Empty : $" Scenario error: {actual.UnexpectedException}"));
    }

    public static void AssertInventory(CapturedContractSuite actual, IReadOnlyList<string> expected)
    {
        Xunit.Assert.True(actual.UnexpectedException == null,
            $"{actual.Name} scenario threw before completing its assertion inventory: {actual.UnexpectedException}");
        Xunit.Assert.True(actual.Checks.Count >= expected.Count,
            $"{actual.Name} recorded {actual.Checks.Count} assertions; expected at least {expected.Count}.");

        var recordedNames = actual.Checks.Select(check => check.Name).ToHashSet(StringComparer.Ordinal);
        var missing = expected.Where(name => !recordedNames.Contains(name)).ToArray();
        Xunit.Assert.True(missing.Length == 0,
            $"{actual.Name} missed {missing.Length} cataloged assertion(s): {string.Join(", ", missing.Take(10))}");

        var failed = actual.Checks.Where(check => !check.Passed).ToArray();
        Xunit.Assert.True(failed.Length == 0,
            $"{actual.Name} recorded {failed.Length} failing assertion(s): " +
            string.Join("; ", failed.Take(10).Select(check => $"[{check.Index + 1}] {check.Name}")));
    }
}

internal static class ContractTestRepositoryRoot
{
    public static string Find()
    {
        var configured = Environment.GetEnvironmentVariable("FH_REPOSITORY_ROOT");
        if (!string.IsNullOrWhiteSpace(configured) && IsRepositoryRoot(configured))
            return Path.GetFullPath(configured);

        foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            var current = new DirectoryInfo(start);
            while (current != null)
            {
                if (IsRepositoryRoot(current.FullName)) return current.FullName;
                current = current.Parent;
            }
        }

        throw new DirectoryNotFoundException("Could not find the repository root containing the M4 contract README.");
    }

    private static bool IsRepositoryRoot(string path) =>
        File.Exists(Path.Combine(path, "docs", "contracts", "m4", "README.md")) &&
        File.Exists(Path.Combine(path, "Harness.sln"));
}
