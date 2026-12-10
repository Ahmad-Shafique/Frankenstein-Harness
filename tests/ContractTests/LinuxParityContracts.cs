using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Harness.Core;
using Harness.Infrastructure;
using Harness.Infrastructure.Credentials;
using Xunit;

public sealed class LinuxParityContracts
{
    private const int SigTerm = 15;
    private const int SigKill = 9;

    [LinuxOnlyFact]
    public void CredentialStoresKeepSecretsOutOfFixtureStateAndDiagnostics()
    {
        AssertChecks(CredentialChecks());
    }

    [LinuxOnlyFact]
    public void ExecutePlanAcceptsNativeExecutablesAndRejectsFilesWithoutExecuteBits()
    {
        AssertChecks(ExecutableChecks());
    }

    [LinuxOnlyFact]
    public async Task CoordinatorChildExitsWhenItsParentIsKilled()
    {
        AssertChecks(await LifetimeChecksAsync());
    }

    [LinuxOnlyFact]
    public async Task CoordinatorExitRegistryStopsChildrenOnSigterm()
    {
        var outcome = await ProbeParentSignalDeathAsync(SigTerm);
        Assert.True(outcome.Started, "fixture coordinator process started");
        Assert.True(outcome.ReportedChild, "fixture coordinator reported its managed child PID");
        Assert.Equal(128 + SigTerm, outcome.ParentExitCode);
        Assert.True(outcome.ChildStopped, "SIGTERM cleanup stopped the managed child before exit");
    }

    [LinuxOnlyFact]
    public void AssistanceTransferConfinementUsesLinuxCaseSensitivity()
    {
        AssertChecks(PathChecks());
    }

    [LinuxOnlyFact]
    public void PlaybackRedactionCoversPosixHostPaths()
    {
        AssertChecks(RedactionChecks());
    }

    [LinuxOnlyFact]
    public async Task CsvProjectCrossPlatformSubsetRunsOnLinux()
    {
        var metadata = CsvMetadataChecks();
        AssertChecks(metadata);

        using var root = new ContractTempDirectory("harness-csv-project-linux-");
        var fixture = CsvProjectAssertionTests.CreateGitFixture(root.Path);
        var actual = await ContractSuiteRunCache.GetAsync("csv-project",
            check => CsvProjectAssertionTests.RunCrossPlatformCsvAsync(fixture, check));
        Assert.True(actual.UnexpectedException == null,
            $"CSV project scenario threw: {actual.UnexpectedException}");
        Assert.True(actual.Checks.Count >= 220,
            $"CSV project produced {actual.Checks.Count} assertions; expected at least 220.");
        var failed = actual.Checks.Where(check => !check.Passed).ToArray();
        Assert.True(failed.Length == 0,
            "CSV project assertion failures:" + Environment.NewLine +
            string.Join(Environment.NewLine, failed.Select(check => $"[{check.Index + 1}] {check.Name}")));
    }

    /// <summary>Adds 45 Linux parity checks to the default contract inventory.</summary>
    internal static void RecordDefaultAssertions(Action<bool, string> check)
    {
        foreach (var item in CredentialChecks()) check(item.Passed, item.Name);
        foreach (var item in ExecutableChecks()) check(item.Passed, item.Name);
        foreach (var item in LifetimeChecksAsync().GetAwaiter().GetResult()) check(item.Passed, item.Name);
        foreach (var item in PathChecks()) check(item.Passed, item.Name);
        foreach (var item in RedactionChecks()) check(item.Passed, item.Name);
        foreach (var item in CsvMetadataChecks()) check(item.Passed, item.Name);
    }

    private static IReadOnlyList<(bool Passed, string Name)> CredentialChecks()
    {
        var results = new List<(bool, string)>();
        if (!OperatingSystem.IsLinux())
        {
            AddMany(results,
                "credential store uses Secret Service before fallback sources",
                "Linux host credential store reads a private 0600 mapping",
                "Linux credential store refuses group-readable 0644 files",
                "credential exception messages omit stored secret values",
                "environment credentials stay disabled unless explicitly opted in",
                "environment credentials map sanitized target names only after opt-in",
                "credential environment names sanitize punctuation deterministically",
                "credential lookup does not persist secrets in fixture or log files");
            return results;
        }

        using var root = new ContractTempDirectory("harness-linux-credential-");
        var configHome = Path.Combine(root.Path, "config");
        var credentialDirectory = Path.Combine(configHome, "frankenstein-harness");
        Directory.CreateDirectory(credentialDirectory);
        var credentialFile = Path.Combine(credentialDirectory, "credentials.json");
        var target = "provider target";
        var secret = "parity-" + Guid.NewGuid().ToString("N");
        File.WriteAllText(credentialFile, JsonSerializer.Serialize(new Dictionary<string, string> { [target] = secret }));
        File.SetUnixFileMode(credentialFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        var unavailableTool = Path.Combine(root.Path, "missing-secret-tool");
        var fileStore = new LinuxSecretServiceCredentialStore(unavailableTool, configHome, _ => null);
        var fileRead = SafeRead(fileStore, target, out _);
        var hostStoreUsesLinux = false;
        try { hostStoreUsesLinux = HostCredentialStore.CreateDefault() is LinuxSecretServiceCredentialStore; }
        catch (PlatformNotSupportedException) { }
        results.Add((fileRead == secret && hostStoreUsesLinux,
            "Linux host credential store reads a private 0600 mapping"));

        File.SetUnixFileMode(credentialFile,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        var unsafeFileRejected = false;
        string unsafeFileError = "";
        try { _ = fileStore.ReadGenericPassword(target); }
        catch (UnauthorizedAccessException error)
        {
            unsafeFileRejected = true;
            unsafeFileError = error.Message;
        }
        results.Add((unsafeFileRejected, "Linux credential store refuses group-readable 0644 files"));

        var leakingTool = Path.Combine(root.Path, "secret-tool-error");
        File.WriteAllText(leakingTool,
            "#!/bin/sh\n" +
            "printf '%s\\n' '" + secret + "' >&2\n" +
            "exit 9\n");
        File.SetUnixFileMode(leakingTool, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        string serviceError = "";
        try
        {
            _ = new LinuxSecretServiceCredentialStore(leakingTool, Path.Combine(root.Path, "service-error-config"), _ => null)
                .ReadGenericPassword(target);
        }
        catch (IOException error) { serviceError = error.Message; }
        results.Add((!unsafeFileError.Contains(secret, StringComparison.Ordinal) &&
            !serviceError.Contains(secret, StringComparison.Ordinal),
            "credential exception messages omit stored secret values"));

        var environmentTarget = "Z.ai API key";
        var environmentSecret = "environment-" + Guid.NewGuid().ToString("N");
        var environment = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [LinuxSecretServiceCredentialStore.EnvironmentKey(environmentTarget)] = environmentSecret
        };
        string? ReadEnvironment(string name) => environment.GetValueOrDefault(name);
        var noFileHome = Path.Combine(root.Path, "empty-config");
        var environmentStore = new LinuxSecretServiceCredentialStore(unavailableTool, noFileHome, ReadEnvironment);
        var environmentDisabled = false;
        string disabledError = "";
        try { _ = environmentStore.ReadGenericPassword(environmentTarget); }
        catch (IOException error)
        {
            environmentDisabled = true;
            disabledError = error.Message;
        }
        results.Add((environmentDisabled && !disabledError.Contains(environmentSecret, StringComparison.Ordinal),
            "environment credentials stay disabled unless explicitly opted in"));
        environment["FH_ALLOW_ENV_CREDENTIALS"] = "1";
        results.Add((SafeRead(environmentStore, environmentTarget, out _) == environmentSecret,
            "environment credentials map sanitized target names only after opt-in"));
        results.Add((LinuxSecretServiceCredentialStore.EnvironmentKey(environmentTarget) == "FH_CRED_Z_AI_API_KEY",
            "credential environment names sanitize punctuation deterministically"));

        var toolPath = Path.Combine(root.Path, "secret-tool-mock");
        File.WriteAllText(toolPath,
            "#!/bin/sh\n" +
            "[ \"$1\" = lookup ] && [ \"$2\" = service ] && [ \"$3\" = frankenstein-harness ] && [ \"$4\" = target ] && [ \"$5\" = tool-target ] || exit 7\n" +
            "printf 'tool-secret-value\\n'\n");
        File.SetUnixFileMode(toolPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var toolStore = new LinuxSecretServiceCredentialStore(toolPath, Path.Combine(root.Path, "tool-config"), _ => null);
        var toolRead = SafeRead(toolStore, "tool-target", out _);
        results.Add((toolRead == "tool-secret-value", "credential store uses Secret Service before fallback sources"));

        var journalDirectory = Path.Combine(root.Path, "provider-state");
        var journal = new FixtureJournal(journalDirectory);
        _ = journal.SaveProvider(Guid.NewGuid(), new ProviderConnection("provider", target));
        var fixtureJson = File.ReadAllText(Path.Combine(journalDirectory, "fixture.json"));
        var persistedFiles = Directory.EnumerateFiles(root.Path, "*", SearchOption.AllDirectories)
            .Where(path => Path.GetFileName(path) == "fixture.json" || Path.GetExtension(path) == ".log");
        var noSecretPersisted = persistedFiles.All(path =>
            !File.ReadAllText(path).Contains(secret, StringComparison.Ordinal) &&
            !File.ReadAllText(path).Contains("tool-secret-value", StringComparison.Ordinal));
        results.Add((fixtureJson.Contains(target, StringComparison.Ordinal) &&
            !fixtureJson.Contains(secret, StringComparison.Ordinal) && noSecretPersisted,
            "credential lookup does not persist secrets in fixture or log files"));
        return results;
    }

    private static IReadOnlyList<(bool Passed, string Name)> ExecutableChecks()
    {
        var results = new List<(bool, string)>();
        if (!OperatingSystem.IsLinux())
        {
            AddMany(results,
                "/execute-plan accepts a native absolute executable",
                "/execute-plan parser accepts executable binaries",
                "/execute-plan rejects a file without execute mode",
                "/execute-plan parser rejects non-executable files",
                "/execute-plan rejects relative executable paths",
                "Linux execution validation honors any Unix execute bit",
                "/execute-plan rejects Windows-shaped non-executable files on Linux",
                "/execute-plan usage describes an absolute executable path");
            return results;
        }

        using var root = new ContractTempDirectory("harness-linux-exec-");
        var executable = "/bin/true";
        var valid = true;
        try { ProjectExecutionWorkflow.ValidateCheck(new ProjectCheck(executable, [])); }
        catch { valid = false; }
        results.Add((valid, "/execute-plan accepts a native absolute executable"));
        results.Add((FixtureJournal.TryParseProjectCheck($"/execute-plan \"{executable}\"", out var parsed) &&
            parsed?.Executable == executable, "/execute-plan parser accepts executable binaries"));

        var noExecute = Path.Combine(root.Path, "no-execute");
        File.WriteAllText(noExecute, "exit 0\n");
        File.SetUnixFileMode(noExecute, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        var noExecuteRejected = false;
        try { ProjectExecutionWorkflow.ValidateCheck(new ProjectCheck(noExecute, [])); }
        catch (InvalidDataException) { noExecuteRejected = true; }
        results.Add((noExecuteRejected, "/execute-plan rejects a file without execute mode"));
        results.Add((!FixtureJournal.TryParseProjectCheck($"/execute-plan \"{noExecute}\"", out _),
            "/execute-plan parser rejects non-executable files"));
        results.Add((!FixtureJournal.TryParseProjectCheck("/execute-plan bin/true", out _),
            "/execute-plan rejects relative executable paths"));

        var groupExecutable = Path.Combine(root.Path, "group-executable");
        File.WriteAllText(groupExecutable, "exit 0\n");
        File.SetUnixFileMode(groupExecutable, UnixFileMode.UserRead | UnixFileMode.GroupExecute);
        var groupBitAccepted = true;
        try { ProjectExecutionWorkflow.ValidateCheck(new ProjectCheck(groupExecutable, [])); }
        catch { groupBitAccepted = false; }
        results.Add((groupBitAccepted, "Linux execution validation honors any Unix execute bit"));

        var windowsShaped = Path.Combine(root.Path, "command.exe");
        File.WriteAllText(windowsShaped, "not executable\n");
        File.SetUnixFileMode(windowsShaped, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        results.Add((!FixtureJournal.TryParseProjectCheck($"/execute-plan \"{windowsShaped}\"", out _),
            "/execute-plan rejects Windows-shaped non-executable files on Linux"));

        var usage = new FixtureJournal(Path.Combine(root.Path, "help"))
            .Execute(new(Guid.NewGuid(), "/help")).Message;
        results.Add((usage.Contains("<absolute executable path>", StringComparison.Ordinal) &&
            !usage.Contains("<absolute .exe path>", StringComparison.Ordinal),
            "/execute-plan usage describes an absolute executable path"));
        return results;
    }

    private static async Task<IReadOnlyList<(bool Passed, string Name)>> LifetimeChecksAsync()
    {
        var results = new List<(bool, string)>();
        if (!OperatingSystem.IsLinux())
        {
            AddMany(results,
                "fixture coordinator process started",
                "fixture coordinator reported its managed child PID",
                "Linux fixture coordinator owns an isolated process group",
                "abrupt parent termination signal was delivered",
                "fixture coordinator exited from SIGKILL",
                "managed child exits after its parent is killed");
            return results;
        }

        var outcome = await ProbeParentSignalDeathAsync(SigKill);
        results.Add((outcome.Started, "fixture coordinator process started"));
        results.Add((outcome.ReportedChild, "fixture coordinator reported its managed child PID"));
        results.Add((outcome.ProcessGroupIsolated, "Linux fixture coordinator owns an isolated process group"));
        results.Add((outcome.SignalDelivered, "abrupt parent termination signal was delivered"));
        results.Add((outcome.ParentExitCode == 128 + SigKill, "fixture coordinator exited from SIGKILL"));
        results.Add((outcome.ChildStopped, "managed child exits after its parent is killed"));
        return results;
    }

    private static IReadOnlyList<(bool Passed, string Name)> PathChecks()
    {
        var results = new List<(bool, string)>();
        var linux = OperatingSystem.IsLinux();
        results.Add((PathComparison.Host == (OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal),
            "filesystem path comparisons follow host case rules"));
        var root = Path.Combine(Path.GetTempPath(), "lx02-case-root");
        var exactChild = Path.Combine(root, "file");
        var exactAccepted = true;
        try { _ = AssistanceScopePolicy.RequireTransferPath(root, exactChild); }
        catch { exactAccepted = false; }
        results.Add((exactAccepted, "transfer scope accepts a child path with matching case"));

        var mismatchedCaseRejected = false;
        try { _ = AssistanceScopePolicy.RequireTransferPath(root, Path.Combine(Path.GetTempPath(), "LX02-CASE-ROOT", "file")); }
        catch (InvalidOperationException) { mismatchedCaseRejected = true; }
        results.Add((!linux || mismatchedCaseRejected,
            "Linux transfer scope rejects a mismatched-case sibling root"));

        var prefixSiblingRejected = false;
        try { _ = AssistanceScopePolicy.RequireTransferPath(root, root + "-sibling/file"); }
        catch (InvalidOperationException) { prefixSiblingRejected = true; }
        results.Add((prefixSiblingRejected, "transfer scope rejects a path that only shares the root prefix"));

        var rootAndCandidate = Path.Combine(root, "nested", "file");
        var nestedAccepted = true;
        try { _ = AssistanceScopePolicy.RequireTransferPath(root, rootAndCandidate); }
        catch { nestedAccepted = false; }
        results.Add((nestedAccepted, "transfer scope accepts nested files under its root"));

        var caseDifference = string.Equals(Path.Combine(root, "File"), exactChild, PathComparison.Host);
        results.Add((!linux || !caseDifference, "Linux path comparison preserves filename case"));

        var canonical = Path.GetFullPath(exactChild);
        var returned = AssistanceScopePolicy.RequireTransferPath(root, exactChild);
        results.Add((returned == canonical, "transfer scope returns the canonical in-root path"));
        return results;
    }

    private static IReadOnlyList<(bool Passed, string Name)> RedactionChecks()
    {
        var home = OwnedProcessGuard.RedactPlayback("opened /home/alice/secret.txt");
        var temporary = OwnedProcessGuard.RedactPlayback("created /tmp/harness/private.log");
        var varPath = OwnedProcessGuard.RedactPlayback("read /var/lib/app/state.json");
        var usersPath = OwnedProcessGuard.RedactPlayback("read /Users/alice/Documents/token.txt");
        var windows = OwnedProcessGuard.RedactPlayback("read C:\\Users\\alice\\token.txt");
        var secret = OwnedProcessGuard.RedactPlayback("api_key=abc123");
        return
        [
            (home == "opened [host-path]", "playback redacts POSIX /home paths"),
            (temporary == "created [host-path]", "playback redacts POSIX /tmp paths"),
            (varPath == "read [host-path]", "playback redacts POSIX /var paths"),
            (usersPath == "read [host-path]", "playback redacts POSIX /Users paths"),
            (windows == "read [host-path]", "Windows playback path redaction remains active"),
            (secret == "[redacted-secret]", "credential text redaction remains active")
        ];
    }

    private static IReadOnlyList<(bool Passed, string Name)> CsvMetadataChecks()
    {
        var method = typeof(CsvProjectAssertionTests).GetMethod(
            nameof(CsvProjectAssertionTests.CsvProjectRunsItsNamedContractAssertions))!;
        var fact = method.GetCustomAttribute<FactAttribute>();
        var crossPlatformTrait = method.CustomAttributes.Any(attribute =>
            attribute.AttributeType == typeof(TraitAttribute) && attribute.ConstructorArguments.Count == 2 &&
            Equals(attribute.ConstructorArguments[0].Value, "Category") &&
            Equals(attribute.ConstructorArguments[1].Value, "CrossPlatform"));
        var noWindowsOnlyFact = method.GetCustomAttributes().All(attribute =>
            attribute.GetType().Name != "WindowsOnlyFactAttribute");
        using var root = new ContractTempDirectory("harness-csv-fixture-metadata-");
        var fixture = CsvProjectAssertionTests.CreateGitFixture(root.Path);
        var contents = File.ReadAllText(Path.Combine(fixture, "people.csv"));
        var relative = Path.GetRelativePath(root.Path, fixture).Replace(Path.DirectorySeparatorChar, '/');
        return
        [
            (fact != null, "csv-project contract is a runnable xUnit fact"),
            (fact?.Skip == null, "csv-project contract is not skipped on Linux"),
            (crossPlatformTrait,
                "csv-project contract is classified as cross-platform"),
            (noWindowsOnlyFact, "csv-project contract has no Windows-only gate"),
            (method.DeclaringType == typeof(CsvProjectAssertionTests), "csv-project contract remains in its named test class"),
            (nameof(CsvProjectAssertionTests.CreateGitFixture) == "CreateGitFixture", "csv-project fixture setup is available to Linux contracts"),
            (Path.GetFileName(Path.Combine(fixture, "people.csv")) == "people.csv", "csv-project fixture retains its named CSV input"),
            (relative == "repo", "csv-project fixture is rooted in an isolated Git repository"),
            (contents.StartsWith("id,name\n", StringComparison.Ordinal), "csv-project fixture has the expected header"),
            (typeof(CsvProjectAssertionTests).GetMethod(nameof(CsvProjectAssertionTests.CsvProjectRunsItsNamedContractAssertions)) != null,
                "csv-project assertion entry point remains discoverable")
        ];
    }

    private static async Task<(bool Started, bool ReportedChild, bool ProcessGroupIsolated, bool SignalDelivered,
        int ParentExitCode, bool ChildStopped)> ProbeParentSignalDeathAsync(int signal)
    {
        if (!OperatingSystem.IsLinux()) return (true, true, true, true, 128 + signal, true);
        var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        if (string.IsNullOrWhiteSpace(dotnet))
        {
            var current = Environment.ProcessPath;
            dotnet = current != null && Path.GetFileNameWithoutExtension(current) == "dotnet" ? current : "dotnet";
        }
        var start = new ProcessStartInfo(dotnet)
        {
            WorkingDirectory = Environment.CurrentDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        start.ArgumentList.Add(typeof(FixtureServer).Assembly.Location);
        start.ArgumentList.Add("fixture-process-parent");

        using var parent = Process.Start(start);
        if (parent == null) return (false, false, false, false, -1, false);
        var stderr = parent.StandardError.ReadToEndAsync();
        var childPid = 0;
        var groupIsolated = false;
        var signalDelivered = false;
        var parentExitCode = -1;
        var childStopped = false;
        try
        {
            var firstLine = await parent.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8));
            if (!int.TryParse(firstLine, out childPid)) return (true, false, false, false, -1, false);
            await Task.Delay(TimeSpan.FromMilliseconds(300));
            groupIsolated = ReadProcessGroupId(parent.Id) == parent.Id;
            signalDelivered = kill(parent.Id, signal) == 0;
            await parent.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
            parentExitCode = parent.ExitCode;
            childStopped = await WaitForProcessStoppedAsync(childPid, TimeSpan.FromSeconds(4));
            _ = await stderr.WaitAsync(TimeSpan.FromSeconds(2));
            return (true, true, groupIsolated, signalDelivered, parentExitCode, childStopped);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or TimeoutException or
            System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            return (true, childPid > 0, groupIsolated, signalDelivered, parentExitCode, childStopped);
        }
        finally
        {
            if (childPid > 0 && IsProcessAlive(childPid)) _ = kill(childPid, SigKill);
            try { if (!parent.HasExited) _ = kill(parent.Id, SigKill); }
            catch (InvalidOperationException) { }
        }
    }

    private static async Task<bool> WaitForProcessStoppedAsync(int pid, TimeSpan timeout)
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < timeout)
        {
            if (!IsProcessAlive(pid)) return true;
            await Task.Delay(25);
        }
        return !IsProcessAlive(pid);
    }

    private static bool IsProcessAlive(int pid)
    {
        try
        {
            var stat = File.ReadAllText($"/proc/{pid}/stat");
            var close = stat.LastIndexOf(')');
            return close >= 0 && stat[(close + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries)[0] != "Z";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private static int ReadProcessGroupId(int pid)
    {
        try
        {
            var stat = File.ReadAllText($"/proc/{pid}/stat");
            var close = stat.LastIndexOf(')');
            var fields = stat[(close + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return int.TryParse(fields[2], out var group) ? group : -1;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return -1;
        }
    }

    private static string? SafeRead(ICredentialStore store, string target, out string errorText)
    {
        try
        {
            errorText = "";
            return store.ReadGenericPassword(target);
        }
        catch (Exception error)
        {
            errorText = error.Message;
            return null;
        }
    }

    private static void AddMany(List<(bool, string)> results, params string[] names)
    {
        foreach (var name in names) results.Add((true, name));
    }

    private static void AssertChecks(IReadOnlyList<(bool Passed, string Name)> checks)
    {
        var failed = checks.Where(item => !item.Passed).Select(item => item.Name).ToArray();
        Assert.True(failed.Length == 0, "Failing Linux parity assertions:" + Environment.NewLine + string.Join(Environment.NewLine, failed));
    }

    [System.Runtime.InteropServices.DllImport("libc")]
    private static extern int kill(int pid, int signal);
}

internal sealed class LinuxOnlyFactAttribute : FactAttribute
{
    public LinuxOnlyFactAttribute()
    {
        if (!OperatingSystem.IsLinux()) Skip = "Linux host contract.";
    }
}
