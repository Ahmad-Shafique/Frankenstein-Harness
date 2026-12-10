# Plan LX-02 · Fix non-Desktop Linux parity seams in Core, Infrastructure, and Coordinator

- **ID:** `LX-02`
- **One observable outcome:** The `.NET 9` Coordinator runs live provider credential lookups (`ICredentialStore` backed by Linux Secret Service / `secret-tool` with explicit env fallback), executes native Linux binaries in `/execute-plan`, cleans up child processes on coordinator exit on Linux, enforces case-sensitive path confinement on Linux filesystems, redacts POSIX `/home/` paths in playback logs, and runs the cross-platform subset of the `csv-project` contract suite on Linux — all proven by xUnit contract tests with negative controls.
- **Why now:** B1 proved that while ~95% of non-UI code is platform-neutral, 5 concrete Windows-only seams outside `src/Desktop` break real Linux product workflows: live provider connections throw `IOException` (`FixtureServer.cs:50`), live provider probes throw `PlatformNotSupportedException` (`ProviderProbe.cs:10,43`), `/execute-plan` rejects non-`.exe` binaries (`ProjectExecutionWorkflow.cs:346`, `Runs.cs:269`), process-tree lifetime supervision is a no-op (`CoordinatorProcessLifetime.cs:15`), and security path checks use `OrdinalIgnoreCase` on case-sensitive Linux filesystems (`AssistanceScopePolicy.cs:9`, `ProjectExecutionWorkflow.cs:627`).
- **Dependencies:** Independent of `LX-01`, though landing `LX-01` first proves the end-to-end UI path before investing in backend seams.
- **Size:** 14–16 files touched, ~450–620 LOC.

## Write boundary

May create or modify only:

- `src/Core/PathComparison.cs` (new)
- `src/Core/DesktopActivityProtocol.cs`
- `src/Infrastructure/Credentials/**` (new `ICredentialStore`, `WindowsCredentialStore`, `LinuxSecretServiceCredentialStore`, `HostCredentialStore`, `README.md`)
- `src/Infrastructure/WindowsCredential.cs` (keep public static method for backward compatibility; delegate from `WindowsCredentialStore`)
- `src/Infrastructure/WorktreeChanges.cs`
- `src/Infrastructure/FixtureJournal/{Runs,ModelProfiles,Usage,BuiltInCommandHandlers}.cs`
- `src/Infrastructure/FixtureJournal.cs` (usage string only, line 212)
- `src/Coordinator/{FixtureServer,ProviderProbe,CoordinatorProcessLifetime,AssistanceScopePolicy,ProjectExecutionWorkflow,ProjectTextWorkflow,CsvCodingFixture}.cs`
- `tests/ContractTests/{LinuxParityContracts,CsvProjectAssertionTests,ProjectCandidateRepairContracts,StaffingContracts,SandboxExecutionContracts}.cs` and `tests/ContractTests/assertions/default.json`

Must not modify `src/Desktop/**`, `integrations/t3/**`, or weaken any existing assertion in `tests/ContractTests/assertions/*.json`.

## Ordered steps

1. **Introduce `ICredentialStore` (`src/Infrastructure/Credentials/`):**
   - Define `ICredentialStore { string ReadGenericPassword(string target); }` and `HostCredentialStore.CreateDefault()`.
   - On Windows: wrap `WindowsCredential.ReadGenericPassword(target)`.
   - On Linux: implement `LinuxSecretServiceCredentialStore`:
     1. First query `secret-tool lookup service frankenstein-harness target <target>` (via `SupervisedProcess` with 5s timeout, no shell, stdin closed, zero secret logging).
     2. If `secret-tool` is absent or headless CI has no D-Bus keyring, support an opt-in user-owned `0600`-permissioned credential file at `$XDG_CONFIG_HOME/frankenstein-harness/credentials.json` (refusing world/group-readable modes `(mode & 0o077) != 0` with `UnauthorizedAccessException`) or explicitly mapped `FH_CRED_<SANITIZED_TARGET>` when `FH_ALLOW_ENV_CREDENTIALS=1`.
     3. Never log, echo, or persist raw secret values into `fixture.json` or exception messages.
   - Wire `HostCredentialStore.CreateDefault()` into `src/Coordinator/FixtureServer.cs:47-52` and `src/Coordinator/ProviderProbe.cs:8-48`, removing the unconditional `!OperatingSystem.IsWindows()` throws.
2. **Guard `.exe` extension checks to Windows only:**
   - Update `src/Coordinator/ProjectExecutionWorkflow.cs:345-348` and `src/Infrastructure/FixtureJournal/Runs.cs:268-270` to match `src/Coordinator/ProjectTextWorkflow.cs:45`:
     - On Windows: require `.exe` extension.
     - On Linux/macOS: require `Path.IsPathFullyQualified(path)`, `File.Exists(path)`, and Unix execute permission (`(File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0`).
   - Update usage text in `BuiltInCommandHandlers.cs:157` and `FixtureJournal.cs:212` (`<absolute executable path>`).
3. **Implement Linux child-process lifetime cleanup (`src/Coordinator/CoordinatorProcessLifetime.cs`):**
   - Keep the Win32 Job Object path when `OperatingSystem.IsWindows()`.
   - On Linux: install a process-group / `PosixSignalRegistration` (`SIGTERM`, `SIGINT`) + `AppDomain.CurrentDomain.ProcessExit` cleanup registry, AND expose a helper used by `SupervisedProcess` / `ExtensionProcess` (or child helper spawn) that sets `prctl(PR_SET_PDEATHSIG, SIGTERM)` via `libc` P/Invoke in coordinator-launched sub-modes (`f10-browser-host`, `f10-local-target`, `fixture-process-parent`) so an abrupt `SIGKILL` of `Coordinator` tears down managed children cleanly.
4. **Fix filesystem case-sensitivity assumptions (`src/Core/PathComparison.cs`):**
   - Add `public static class PathComparison { public static StringComparison Host => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal; }`.
   - Replace hardcoded `StringComparison.OrdinalIgnoreCase` on filesystem paths with `PathComparison.Host` at:
     - `src/Coordinator/AssistanceScopePolicy.cs:9`
     - `src/Coordinator/ProjectExecutionWorkflow.cs:437,456,627`
     - `src/Coordinator/ProjectTextWorkflow.cs:117`
     - `src/Coordinator/CsvCodingFixture.cs:45,281,377,607`
     - `src/Infrastructure/WorktreeChanges.cs:32`
     - `src/Infrastructure/FixtureJournal/ModelProfiles.cs:40,130,143`
     - `src/Infrastructure/FixtureJournal/Usage.cs:97`
5. **Redact POSIX home paths (`src/Core/DesktopActivityProtocol.cs:46-54`):**
   - Add POSIX path redaction regex `(?<![A-Za-z0-9_])/(?:home|Users|tmp|var|etc|opt|srv|mnt)/[^\s"'<>]+` alongside the existing `[A-Za-z]:\\[^\s"']+` pattern in `OwnedProcessGuard.RedactPlayback`.
6. **Add Linux parity contracts + unlock cross-platform `csv-project` checks:**
   - Add `tests/ContractTests/LinuxParityContracts.cs` testing:
     - `LinuxSecretServiceCredentialStore` rejects `0644` credential file (negative control) and reads `0600` file cleanly.
     - `/execute-plan` accepts a `chmod +x` `/bin/true` (or temp script) and rejects a non-executable `0644` file on Linux.
     - `AssistanceScopePolicy.RequireTransferPath` rejects `/tmp/Root/file` when transfer root is `/tmp/root` on Linux (case-sensitive confinement negative control).
     - `OwnedProcessGuard.RedactPlayback` redacts `/home/alice/secret.txt` to `[host-path]`.
     - `CoordinatorProcessLifetime` Linux child exits when parent is killed.
   - Update `ProjectCandidateRepairContracts.cs:116-118` and `StaffingContracts.cs:920-922` to pick `/bin/sh` with `-c` on Linux instead of `powershell.exe`, and relax `SandboxExecutionContracts.cs:127` to accept `"default"` on Linux as well as `"desktop-linux"` on Windows.

## Verification command (must fail on negative controls)

```bash
# 1. Full fast gate + new Linux parity assertions
PATH="$HOME/.dotnet:$PATH" bash eng/verify-linux.sh

# 2. Run focused Linux parity tests explicitly
PATH="$HOME/.dotnet:$PATH" dotnet test tests/ContractTests \
  --filter "FullyQualifiedName~LinuxParity" --verbosity normal

# 3. Negative control check: confirm AssistanceScopePolicy rejects mismatched-case sibling path on Linux
# (encoded as an explicit assertion in LinuxParityContracts.cs that fails if OrdinalIgnoreCase is restored)
```

## What this plan does not prove

- Does not prove interactive GNOME Keyring / KWallet `secret-tool` prompt unlock inside a real logged-in desktop session (headless CI tests the `0600` file store and `secret-tool` mock; interactive keyring unlock stays `PENDING-DESKTOP-SESSION`).
- Does not prove Windows Credential Manager (`advapi32.dll`) or Win32 Job Object behavior on Windows (`PENDING-WINDOWS`).
- Does not prove live Docker container execution unless the Linux host has a running Docker daemon.
