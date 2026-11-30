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
            buildCommand: "F:\\Tools\\dotnet\\dotnet.exe build src\\Core\\Core.csproj --no-restore -m:1 -p:UseSharedCompilation=false");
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
