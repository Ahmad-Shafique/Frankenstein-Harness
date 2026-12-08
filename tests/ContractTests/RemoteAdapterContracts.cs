using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Harness.Core;
using Harness.Infrastructure;

internal static class RemoteAdapterContracts
{
    private sealed class DeterministicRemoteAdapter(string kind) : IRemoteExecutionAdapter
    {
        public string AdapterKind => kind;
        public RemoteHostProbe Probe(RemoteHostTarget target) =>
            new(kind, target.HostIdentity, Available: true, Detail: $"{kind} fixture host reachable.");

        public RemoteBuildReceipt RunPermittedBuild(RemoteHostTarget target, string command)
        {
            var output = $"{kind}@{target.HostIdentity}: {command} -> OK";
            var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(output)));
            return new RemoteBuildReceipt(Guid.NewGuid(), kind, target.HostIdentity, target.CredentialReference,
                command, ExitCode: 0, OutputDigest: digest, DateTimeOffset.UtcNow);
        }
    }

    public static void Run(string directory, Action<bool, string> check)
    {
        directory = Path.GetFullPath(Path.Combine(directory, Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(directory);

        // 1. Run full M3-10 drill separately for WSL and SSH deterministic adapters (permitted build,
        //    host & credential reference ownership, disconnect + cursor resume, two-client revocation).
        VerifyAdapterDrill(Path.Combine(directory, "wsl-drill"), new DeterministicRemoteAdapter("wsl"),
            new RemoteHostTarget("wsl", "wsl:Ubuntu-24.04", "cred:wsl-builder-key", "/workspace/app"), check);
        VerifyAdapterDrill(Path.Combine(directory, "ssh-drill"), new DeterministicRemoteAdapter("ssh"),
            new RemoteHostTarget("ssh", "ssh:builder@127.0.0.1", "cred:ssh-disposable-ed25519", "/srv/harness-test"), check);

        VerifySshPolicyAndQuoting(Path.Combine(directory, "ssh-arguments"), check);
        VerifyProcessExecution(Path.Combine(directory, "process-execution"), check);
        VerifyModelComparisonGitDrain(Path.Combine(directory, "comparison-git-process"), check);

        // 2. Real host probes for WSL and SSH fail cleanly with explicit unblock instructions when hosts are absent.
        var wslReal = new WslExecutionAdapter();
        var wslProbe = wslReal.Probe(new RemoteHostTarget("wsl", "wsl:Ubuntu", "cred:wsl-test", "/tmp"));
        check(wslProbe.AdapterKind == "wsl" && (wslProbe.Available || !string.IsNullOrWhiteSpace(wslProbe.UnblockStep)),
            "real WSL probe reports either availability or an explicit unblock step");

        var sshReal = new SshExecutionAdapter();
        var sshProbe = sshReal.Probe(new RemoteHostTarget("ssh", "ssh:nonexistent@127.0.0.1", "cred:ssh-test", "/tmp"));
        check(sshProbe.AdapterKind == "ssh" && !sshProbe.Available && !string.IsNullOrWhiteSpace(sshProbe.UnblockStep),
            "real SSH probe against an unprovisioned test host parks cleanly with an explicit unblock step");
    }

    public static void RunLiveSsh(string directory, string endpoint, int port, string identityFile, string workDir, string sshExe, Action<bool, string> check)
    {
        directory = Path.GetFullPath(Path.Combine(directory, Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(directory);
        var adapter = new SshExecutionAdapter(sshExe);
        var target = new RemoteHostTarget("ssh", $"ssh:{endpoint}", "cred:f-tools-openssh-ed25519", workDir, port, identityFile);
        var probe = adapter.Probe(target);
        check(probe.Available, $"live SSH host {endpoint}:{port} is reachable");
        VerifyAdapterDrill(Path.Combine(directory, "live-ssh-journal"), adapter, target, check,
            buildCommand: "dotnet build src/Core/Core.csproj --no-restore -m:1 -p:UseSharedCompilation=false");
    }

    public static async Task RunProcessFixtureAsync(string mode, string pidPath)
    {
        await File.WriteAllTextAsync(pidPath, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (mode == "flood")
        {
            Console.Error.Write(new string('e', 128 * 1024));
            Console.Out.Write("stdout-finished");
            return;
        }
        if (mode == "hang")
        {
            await Task.Delay(Timeout.InfiniteTimeSpan);
            return;
        }
        throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown process fixture mode.");
    }

    private static void VerifyProcessExecution(string directory, Action<bool, string> check)
    {
        Directory.CreateDirectory(directory);
        var executable = Environment.ProcessPath ?? throw new IOException("No current process executable.");
        var hostedByDotnet = Path.GetFileNameWithoutExtension(executable)
            .Equals("dotnet", StringComparison.OrdinalIgnoreCase);
        string[] Arguments(string mode, string pidPath) => hostedByDotnet
            ? [typeof(RemoteAdapterContracts).Assembly.Location, "--process-fixture", mode, pidPath]
            : ["--process-fixture", mode, pidPath];

        var floodPidPath = Path.Combine(directory, "flood.pid");
        (int ExitCode, string Stdout, string Stderr)? floodResult = null;
        Exception? floodError = null;
        var floodTask = Task.Run(() => WslExecutionAdapter.RunProcess(executable,
            Arguments("flood", floodPidPath), TimeSpan.FromSeconds(2)));
        var floodCompleted = false;
        try { floodCompleted = floodTask.Wait(TimeSpan.FromSeconds(4)); }
        catch (AggregateException error) { floodError = error.GetBaseException(); }
        if (!floodCompleted)
        {
            StopChild(floodPidPath);
            try { floodTask.Wait(TimeSpan.FromSeconds(2)); }
            catch (AggregateException error) { floodError = error.GetBaseException(); }
        }
        else if (floodTask.IsCompletedSuccessfully) floodResult = floodTask.Result;
        else if (floodTask.Exception != null) floodError = floodTask.Exception.GetBaseException();
        StopChild(floodPidPath);

        var hangPidPath = Path.Combine(directory, "hang.pid");
        Exception? timeoutError = null;
        var timeoutTask = Task.Run(() => WslExecutionAdapter.RunProcess(executable,
            Arguments("hang", hangPidPath), TimeSpan.FromMilliseconds(400)));
        var timeoutCompleted = false;
        try { timeoutCompleted = timeoutTask.Wait(TimeSpan.FromSeconds(4)); }
        catch (AggregateException error)
        {
            timeoutCompleted = timeoutTask.IsCompleted;
            timeoutError = error.GetBaseException();
        }
        if (!timeoutCompleted)
        {
            StopChild(hangPidPath);
            try { timeoutTask.Wait(TimeSpan.FromSeconds(2)); }
            catch (AggregateException error) { timeoutError = error.GetBaseException(); }
        }
        else if (timeoutTask.IsFaulted) timeoutError = timeoutTask.Exception?.GetBaseException();
        var timedOutChildExited = HasExited(hangPidPath);
        StopChild(hangPidPath);

        check(floodCompleted && floodError == null && floodResult is { ExitCode: 0 } output &&
              output.Stdout == "stdout-finished" && output.Stderr.Length > 64 * 1024,
            "remote process execution drains stdout and stderr concurrently beyond pipe capacity");
        check(timeoutCompleted && timeoutError is TimeoutException && timedOutChildExited,
            $"remote process timeout kills the child and reports TimeoutException (completed={timeoutCompleted}, error={timeoutError?.GetType().Name ?? "none"}, exited={timedOutChildExited})");
    }

    private static void VerifySshPolicyAndQuoting(string directory, Action<bool, string> check)
    {
        Directory.CreateDirectory(directory);
            var knownHostsPath = Path.Combine(directory, "known hosts");
        File.WriteAllText(knownHostsPath, "");
        var priorKnownHosts = Environment.GetEnvironmentVariable("HARNESS_SSH_KNOWN_HOSTS");
        try
        {
            Environment.SetEnvironmentVariable("HARNESS_SSH_KNOWN_HOSTS", null);
            var defaultArguments = new SshExecutionAdapter("ssh").BuildSshArguments(
                new RemoteHostTarget("ssh", "ssh:builder@example.invalid", "cred:test", "/srv/build"), "echo ok");
            var defaultIsStrict = defaultArguments.Contains("StrictHostKeyChecking=yes", StringComparer.Ordinal) &&
                !defaultArguments.Contains("StrictHostKeyChecking=no", StringComparer.Ordinal) &&
                !defaultArguments.Contains("UserKnownHostsFile=NUL", StringComparer.Ordinal) &&
                !defaultArguments.Any(argument => argument.StartsWith("UserKnownHostsFile=", StringComparison.Ordinal));

            Environment.SetEnvironmentVariable("HARNESS_SSH_KNOWN_HOSTS", knownHostsPath);
            var target = new RemoteHostTarget("ssh", "ssh:builder@example.invalid", "cred:test",
                "/srv/build dir's", Port: 2222, IdentityFile: "/keys/id test");
            var command = "dotnet build && echo \"$HOME\"";
            var remote = SshExecutionAdapter.BuildRemoteCommand(command, target.WorkingDirectory);
            var arguments = new SshExecutionAdapter("ssh").BuildSshArguments(target, remote);
            var endpointIndex = Array.IndexOf(arguments, "builder@example.invalid");
            var windowsWorkingDirectory = @"C:\Build Area\O'Hare";
            const string windowsCommand = "dotnet build; Write-Output 'special % & value'";
            var windowsRemote = SshExecutionAdapter.BuildRemoteCommand(windowsCommand, windowsWorkingDirectory);
            var encodedWindowsScript = windowsRemote.Split(' ', StringSplitOptions.RemoveEmptyEntries)[^1];
            var windowsScript = Encoding.Unicode.GetString(Convert.FromBase64String(encodedWindowsScript));
            var encodedCommand = Convert.ToBase64String(Encoding.UTF8.GetBytes(windowsCommand));
            var encodedWorkingDirectory = Convert.ToBase64String(Encoding.UTF8.GetBytes(windowsWorkingDirectory));
            var shellWorkingDirectory = Path.Combine(directory, "shell work dir's");
            Directory.CreateDirectory(shellWorkingDirectory);
            var safeRemote = SshExecutionAdapter.BuildRemoteCommand("printf '%s' safe-command", shellWorkingDirectory);
            var shellResult = WslExecutionAdapter.RunProcess("sh", ["-c", safeRemote], TimeSpan.FromSeconds(3));
            check(defaultIsStrict &&
                  arguments.Contains("StrictHostKeyChecking=yes", StringComparer.Ordinal) &&
                  arguments.Contains($"UserKnownHostsFile=\"{knownHostsPath}\"", StringComparer.Ordinal) &&
                  endpointIndex > 0 && arguments[endpointIndex - 1] == "--" &&
                  endpointIndex == arguments.Length - 2 && arguments[^1] == remote &&
                  remote == "cd -- '/srv/build dir'\\''s' && exec sh -lc 'exec sh -c -- \"$1\" harness-remote-build' harness-remote-build 'dotnet build && echo \"$HOME\"'" &&
                  shellResult is { ExitCode: 0, Stdout: "safe-command" } &&
                  windowsRemote.StartsWith("powershell.exe -NoProfile -NonInteractive -EncodedCommand ", StringComparison.Ordinal) &&
                  windowsScript.Contains($"FromBase64String('{encodedCommand}')", StringComparison.Ordinal) &&
                  windowsScript.Contains($"FromBase64String('{encodedWorkingDirectory}')", StringComparison.Ordinal) &&
                  windowsScript.Contains("[ScriptBlock]::Create($buildCommand)", StringComparison.Ordinal) &&
                  !windowsRemote.Contains(windowsCommand, StringComparison.Ordinal) &&
                  !windowsRemote.Contains(windowsWorkingDirectory, StringComparison.Ordinal),
                "SSH keeps strict host verification and builds safely quoted POSIX and encoded Windows remote commands");
        }
        finally
        {
            Environment.SetEnvironmentVariable("HARNESS_SSH_KNOWN_HOSTS", priorKnownHosts);
        }
    }

    private static void VerifyModelComparisonGitDrain(string directory, Action<bool, string> check)
    {
        Directory.CreateDirectory(directory);
        var executable = Environment.ProcessPath ?? throw new IOException("No current process executable.");
        var hostedByDotnet = Path.GetFileNameWithoutExtension(executable)
            .Equals("dotnet", StringComparison.OrdinalIgnoreCase);
        var pidPath = Path.Combine(directory, "comparison-git.pid");
        var arguments = hostedByDotnet
            ? new[] { typeof(RemoteAdapterContracts).Assembly.Location, "--process-fixture", "flood", pidPath }
            : new[] { "--process-fixture", "flood", pidPath };
        Exception? error = null;
        var task = Task.Run(() => ModelComparisonRunner.RunGitProcess(executable, directory, arguments));
        var completed = false;
        try { completed = task.Wait(TimeSpan.FromSeconds(4)); }
        catch (AggregateException failure) { error = failure.GetBaseException(); }
        if (!completed)
        {
            StopChild(pidPath);
            try { task.Wait(TimeSpan.FromSeconds(2)); }
            catch (AggregateException failure) { error = failure.GetBaseException(); }
        }
        else if (task.IsFaulted) error = task.Exception?.GetBaseException();
        StopChild(pidPath);
        check(completed && error == null,
            "model-comparison Git execution drains stderr and stdout concurrently beyond pipe capacity");
    }

    private static bool HasExited(string pidPath)
    {
        if (!File.Exists(pidPath)) return false;
        if (!int.TryParse(File.ReadAllText(pidPath), out var pid)) return false;
        try
        {
            using var child = Process.GetProcessById(pid);
            return child.HasExited;
        }
        catch (ArgumentException) { return true; }
    }

    private static void StopChild(string pidPath)
    {
        if (!File.Exists(pidPath) || !int.TryParse(File.ReadAllText(pidPath), out var pid)) return;
        try
        {
            using var child = Process.GetProcessById(pid);
            if (!child.HasExited) child.Kill(entireProcessTree: true);
            child.WaitForExit(2000);
        }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
    }

    private static void VerifyAdapterDrill(
        string journalDir,
        IRemoteExecutionAdapter adapter,
        RemoteHostTarget target,
        Action<bool, string> check,
        string buildCommand = "dotnet build --no-restore")
    {
        var journal = new FixtureJournal(journalDir, coding: true);
        journal.StartCoding();
        var runId = journal.Snapshot()!.Id;

        var client1 = journal.RegisterClient($"{adapter.AdapterKind}-client-1");
        var client2 = journal.RegisterClient($"{adapter.AdapterKind}-client-2");
        var cursorBefore = journal.ClientEvents(client1.Token, runId, 0).Cursor;

        // Permitted build records owning host and credential reference (no raw secret material).
        var receipt = adapter.RunPermittedBuild(target, buildCommand);
        journal.RecordCodingEvent(
            $"remote build {receipt.AdapterKind} host={receipt.HostIdentity} cred={receipt.CredentialReference} exit={receipt.ExitCode} sha={receipt.OutputDigest[..12]}",
            target: "task:export");

        // Disconnect and resume from saved cursor.
        var missed = journal.ClientEvents(client1.Token, runId, cursorBefore);
        check(receipt.ExitCode == 0 &&
              receipt.HostIdentity == target.HostIdentity &&
              receipt.CredentialReference == target.CredentialReference &&
              missed.Events.Length == 1 &&
              missed.Events[0].Text.Contains(target.HostIdentity, StringComparison.Ordinal) &&
              missed.Events[0].Text.Contains(target.CredentialReference, StringComparison.Ordinal),
            $"{adapter.AdapterKind} adapter runs permitted build, identifies host and credential reference, and resumes from cursor");

        // Revoke client 1 while client 2 continues!
        journal.RevokeClient(client1.Id);
        var revokedBlocked = false;
        try { _ = journal.ClientEvents(client1.Token, runId, 0); }
        catch (InvalidOperationException error) when (error.Message.Contains("revoked", StringComparison.Ordinal))
        { revokedBlocked = true; }
        var client2Replay = journal.ClientEvents(client2.Token, runId, 0);
        check(revokedBlocked && client2Replay.RunId == runId && client2Replay.Cursor == missed.Cursor + 1,
            $"{adapter.AdapterKind} adapter revokes client 1 while authorized client 2 continues");
    }
}
