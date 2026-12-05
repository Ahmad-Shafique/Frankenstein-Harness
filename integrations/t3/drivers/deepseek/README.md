# D3: DeepSeek Harness

This module binds a dedicated DeepSeek provider instance to T3's existing
`AcpRegistryAdapterV2Driver`. It selects the local `dsh --profile acp` route;
it does not implement a second ACP wire client or trigger a registry install.
The T3 adapter owns ACP initialization, session creation/load, prompt delivery,
model option discovery, streamed events, and native session resume.

DeepSeek's observed busy response is ACP `-32602` on `session/prompt` with the
exact message `Invalid params: a prompt is already in flight for this session`.
T3's registry adapter currently normalizes it to a provider error; its built-in
busy retry recognizes a different message and does not queue this DeepSeek
response. `mapDeepSeekAcpPromptFailure` matches only that exact response (or
T3's normalized form) and returns M4/1 `rejected_unavailable`, with
`effectApplied: false`, reason `acp_session_prompt_in_flight`, and a retry
condition of `native_session_idle`. The M4 caller keeps the draft and may
submit again only after the already-running native turn settles. The mapper
does not send or retry a prompt.

The profile defaults to PATH lookup for `dsh`. Pass an absolute `commandPath`
when the installed product needs one. `commandArgs` stays a separate argument
array. Instance-specific environment is forwarded to T3 without copying it
into settings or logs. DSH authentication remains in its own profile.

## Offline check

With Node 26 or later:

```powershell
node run-vector-tests.mjs
```

This checks the adapter binding, exact local profile configuration, and strict
M4/1 mapping for the observed busy rejection. It does not launch DSH or prove
the live T3 adapter handshake, session resume, discovered model options,
streamed events, or attachment to a desktop-owned session. Those require an
installed DeepSeek Harness and its own authenticated profile.
