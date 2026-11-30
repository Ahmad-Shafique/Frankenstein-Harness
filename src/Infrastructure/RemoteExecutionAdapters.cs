using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Harness.Core;

namespace Harness.Infrastructure;

/// <summary>
/// Host-side WSL and SSH execution adapters with harmless availability probes and
/// credential-reference attribution (S10 / M3-10). Never embeds raw secrets in commands or receipts.
/// </summary>
public sealed class WslExecutionAdapter : IRemoteExecutionAdapter
{
    public string AdapterKind => "wsl";

    public RemoteHostProbe Probe(RemoteHostTarget target)
    {
        if (!string.Equals(target.AdapterKind, "wsl", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Target adapter kind must be 'wsl'.", nameof(target));
        try
        {
            var (code, stdout, stderr) = RunProcess("wsl.exe", ["--status"]);
            var combined = (stdout + " " + stderr).Trim();
            if (code == 0 && !combined.Contains("not installed", StringComparison.OrdinalIgnoreCase))
                return new("wsl", target.HostIdentity, Available: true, Detail: "WSL runtime available.");
            return new("wsl", target.HostIdentity, Available: false,
                Detail: "WSL is not installed on this host.",
                UnblockStep: "Run 'wsl --install -d Ubuntu' from an elevated Administrator PowerShell, reboot, then rerun the S10 WSL qualification.");
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException)
        {
            return new("wsl", target.HostIdentity, Available: false,
                Detail: "wsl.exe unavailable on host.",
                UnblockStep: "Install Windows Subsystem for Linux from an elevated Administrator shell.");
        }
    }

    public RemoteBuildReceipt RunPermittedBuild(RemoteHostTarget target, string command)
    {
        var probe = Probe(target);
        if (!probe.Available)
            throw new InvalidOperationException($"WSL host unavailable ({target.HostIdentity}): {probe.Detail}");
        var distro = target.HostIdentity.StartsWith("wsl:", StringComparison.OrdinalIgnoreCase)
            ? target.HostIdentity[4..]
            : target.HostIdentity;
        var (code, stdout, stderr) = RunProcess("wsl.exe", ["-d", distro, "--cd", target.WorkingDirectory, "--", "sh", "-lc", command]);
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(stdout + "\n" + stderr)));
        return new RemoteBuildReceipt(Guid.NewGuid(), "wsl", target.HostIdentity, target.CredentialReference,
            command, code, digest, DateTimeOffset.UtcNow);
    }

    internal static (int ExitCode, string Stdout, string Stderr) RunProcess(string fileName, string[] arguments)
    {
        var info = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in arguments) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException($"Could not start {fileName}.");
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit(15000);
        return (process.ExitCode, stdout, stderr);
    }
}

public sealed class SshExecutionAdapter(string sshExecutable = "ssh.exe") : IRemoteExecutionAdapter
{
    public string AdapterKind => "ssh";

    private string[] BuildSshArguments(RemoteHostTarget target, string remoteCommand)
    {
        var endpoint = target.HostIdentity.StartsWith("ssh:", StringComparison.OrdinalIgnoreCase)
            ? target.HostIdentity[4..]
            : target.HostIdentity;
        var args = new List<string>
        {
            "-o", "BatchMode=yes",
            "-o", "ConnectTimeout=5",
            "-o", "StrictHostKeyChecking=no",
            "-o", "UserKnownHostsFile=NUL",
            "-o", "LogLevel=ERROR"
        };
        if (target.Port is { } port)
        {
            args.Add("-p");
            args.Add(port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        if (!string.IsNullOrWhiteSpace(target.IdentityFile))
        {
            args.Add("-i");
            args.Add(target.IdentityFile);
        }
        args.Add(endpoint);
        args.Add(remoteCommand);
        return args.ToArray();
    }

    public RemoteHostProbe Probe(RemoteHostTarget target)
    {
        if (!string.Equals(target.AdapterKind, "ssh", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Target adapter kind must be 'ssh'.", nameof(target));
        var endpoint = target.HostIdentity.StartsWith("ssh:", StringComparison.OrdinalIgnoreCase)
            ? target.HostIdentity[4..]
            : target.HostIdentity;
        if (string.IsNullOrWhiteSpace(endpoint))
            return new("ssh", target.HostIdentity, Available: false,
                Detail: "No SSH host endpoint configured.",
                UnblockStep: "Provision an authorized disposable SSH host and key identity, then rerun S10 SSH qualification.");
        try
        {
            var (code, stdout, _) = WslExecutionAdapter.RunProcess(sshExecutable, BuildSshArguments(target, "echo harness-ok"));
            if (code == 0 && stdout.Contains("harness-ok", StringComparison.Ordinal))
                return new("ssh", target.HostIdentity, Available: true, Detail: "SSH host reachable.");
            return new("ssh", target.HostIdentity, Available: false,
                Detail: $"SSH host '{endpoint}' unreachable or unauthorized in BatchMode.",
                UnblockStep: "Provision a disposable authorized SSH test host (e.g. OpenSSH Server or remote Linux VM with key auth) and rerun S10 SSH qualification.");
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException)
        {
            return new("ssh", target.HostIdentity, Available: false,
                Detail: $"{sshExecutable} unavailable on host.",
                UnblockStep: "Install OpenSSH Client and provision an authorized disposable SSH test host.");
        }
    }

    public RemoteBuildReceipt RunPermittedBuild(RemoteHostTarget target, string command)
    {
        var probe = Probe(target);
        if (!probe.Available)
            throw new InvalidOperationException($"SSH host unavailable ({target.HostIdentity}): {probe.Detail}");
        var remote = string.IsNullOrWhiteSpace(target.WorkingDirectory)
            ? command
            : $"cd /d \"{target.WorkingDirectory}\" && {command}";
        var (code, stdout, stderr) = WslExecutionAdapter.RunProcess(sshExecutable, BuildSshArguments(target, remote));
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(stdout + "\n" + stderr)));
        return new RemoteBuildReceipt(Guid.NewGuid(), "ssh", target.HostIdentity, target.CredentialReference,
            command, code, digest, DateTimeOffset.UtcNow);
    }
}
