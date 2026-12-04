# D3: DeepSeek Harness

This module binds a dedicated DeepSeek provider instance to T3's existing
`AcpRegistryAdapterV2Driver`. It selects the local `dsh --profile acp` route;
it does not implement a second ACP wire client or trigger a registry install.
The T3 adapter owns ACP initialization, session creation/load, prompt delivery,
model option discovery, and the queue for a prompt sent while an agent is busy.

The profile defaults to PATH lookup for `dsh`. Pass an absolute `commandPath`
when the installed product needs one. `commandArgs` stays a separate argument
array. Instance-specific environment is forwarded to T3 without copying it
into settings or logs. DSH authentication remains in its own profile.

## Offline check

With Node 26 or later:

```powershell
node run-vector-tests.mjs
```

This checks the adapter binding and the exact local profile configuration. It
does not launch DSH or prove the live ACP handshake, session resume, discovered
models, or occupied-session behavior. Those require an installed DeepSeek
Harness and its own authenticated profile.
