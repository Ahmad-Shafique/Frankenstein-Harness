# S10 · Live SSH remote execution adapter qualification · attempt 1 · passed

| Field | Recorded value |
|---|---|
| Slice / acceptance | **S10 / M3-10 (SSH adapter)** — live SSH host qualification (one receipt per supported adapter). Plan revision **M3-plan-r3**. |
| Claim (direct mode) | ZCode, single assistant, direct mode. Installed Portable Win32-OpenSSH (`Microsoft.OpenSSH.Preview 10.4.0.0`) onto `F:\Tools\openssh` via non-elevated `msiexec /a`, booted a real user-mode `sshd.exe` on `127.0.0.1:22223` with a disposable ED25519 keypair, and ran the live `SshExecutionAdapter` qualification drill. |
| Tested revision | **`5dc5c20c0d20aa049de4cf074dcab670e02634b7`** ("Support custom port and key identity in SshExecutionAdapter for live SSH qualification"). |
| Entry point | `artifacts/evidence/manual/run-s10-ssh-live.ps1` invoking `ContractTests.dll --ssh-live <evidence> Daemon@127.0.0.1 22223 <ed25519-key> F:\Harnesses\custom-harness F:\Tools\openssh\Program Files\OpenSSH\ssh.exe`. |
| Expected / observed | **3/3 LIVE SSH PASS:** (1) `PASS live SSH host Daemon@127.0.0.1:22223 is reachable` (`sshd.exe` accepted ED25519 publickey auth: `Accepted publickey for Daemon from 127.0.0.1 ... ssh2: ED25519 SHA256:N+d+GzVqRRTpRY35AB98gmOji+O3ErFgus1o9Nd1+F0`); (2) `PASS ssh adapter runs permitted build, identifies host and credential reference, and resumes from cursor` — executed a real `dotnet build src\Core\Core.csproj --no-restore -m:1 -p:UseSharedCompilation=false` over live SSH, recorded owning host `ssh:Daemon@127.0.0.1` and credential reference `cred:f-tools-openssh-ed25519` (zero raw key material in journal), disconnected client 1 and resumed exact missed build event from saved cursor; (3) `PASS ssh adapter revokes client 1 while authorized client 2 continues`. |
| Evidence (relative to Git root) | Live run log `artifacts/evidence/manual/s10-ssh-live-5dc5c20.log`; live `sshd.exe` server log `artifacts/evidence/manual/s10-ssh-live/sshd.log`; Focused `RemoteAdapters` manifest `artifacts/evidence/M0/0b065bcc08a04c74b3b3650f2ec5c2af/manifest.json`. |
| Host / identity context | Windows 10.0.26300 x64, user `Daemon`, live OpenSSH `10.4.0.0` unpacked on `F:\Tools\openssh`. |
| Status | **SSH adapter live-qualified.** See `docs/evidence/milestone-3/s10/attempt-1.md` for the remaining WSL host blocker (requires elevated `wsl --install`). |
