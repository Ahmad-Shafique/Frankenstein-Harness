# Host credentials

Provider configuration stores credential target names only. `HostCredentialStore.CreateDefault()` reads the value when a provider connection is created.

On Linux, lookups first call `secret-tool lookup service frankenstein-harness target <target>`. If Secret Service is unavailable, the reader checks `$XDG_CONFIG_HOME/frankenstein-harness/credentials.json` (or `~/.config/frankenstein-harness/credentials.json` when `XDG_CONFIG_HOME` is unset). The JSON object maps target names to string values. The file must be owner-readable and must have no group or other permission bits; create it with mode `0600`.

Environment credentials are disabled by default. To opt in for a process, set `FH_ALLOW_ENV_CREDENTIALS=1` and provide `FH_CRED_<SANITIZED_TARGET>`, where the target is uppercased and every non-ASCII-letter-or-digit becomes `_`.

Secret Service output, file contents, and environment values are never included in diagnostics. Do not copy credential values into the fixture journal or logs.
