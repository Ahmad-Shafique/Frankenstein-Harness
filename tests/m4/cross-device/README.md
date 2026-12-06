# E1/01 desktop two route fixture

Run from the repository root:

```powershell
& '.\tests\m4\cross-device\run.ps1'
```

The script locates the repository root relative to itself, so it can also be invoked by its
checkout's absolute path from another working directory.

The fixture uses D1's real `CodexDriver`, D3's real ACP binding and busy-error mapper, and
M4's real durable thread/review coordinators. Codex JSON-RPC and the T3 ACP registry transport
are scripted offline; this is not provider-live evidence. The Node stage checks concurrent
stream attribution, model options, busy rejection without resend, decision attribution,
native-session resume, and reconciliation to the original Codex recipient. The .NET stage
reopens the actual M4 sidecar and checks pending review/approval isolation, wrong-thread and
foreign-account refusal, same-command receipt replay after uncertain acknowledgement, and
once-only review settlement.

The fixture contract and deterministic identifiers live in
[`desktop-two-route.fixture.json`](desktop-two-route.fixture.json). All prompts, profiles and
IDs are synthetic. No provider credentials are read or required.
