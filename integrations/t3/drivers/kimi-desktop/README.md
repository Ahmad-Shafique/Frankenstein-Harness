# D4: Kimi Work desktop route assessment

QK identified the supplied desktop as **Kimi Work** (“Kimi” Work + Chat),
version 3.2.29.38. For this desktop product, the only documented same-task
round-trip route is **same-account Remote Control**: the client pairs through
the desktop's QR/access link and the desktop remains the execution host. The
route requires a signed-in account, a membership tier that includes Kimi Code
benefits, pairing, and transport discovery before a driver can be bound.

T3's `kimiAcp.ts` adapter targets **Kimi Code CLI** sessions (`kimi acp` and
`~/.kimi-code`). That is a separate capability and cannot identify or resume a
Kimi Work desktop task. The `kimi://` and `kimi-work://` deep links are registered
but their payload semantics are undocumented. QK observed the
`wss://www.kimi.com/api-claw/bots/agent-ws` endpoint family in desktop logs;
that is only a transport lead. No Remote Control request/response frames or
operation mapping were available in the signed-out state, so it is not treated
as a supported driver protocol yet.

`route-assessment.mjs` encodes this boundary and reports the evidence still
needed. It does not sign in, contact Kimi, store credentials, or claim that a
round-trip has passed.

## Offline check

```powershell
node run-route-vectors.mjs
```

This validates route selection and readiness states only. It cannot prove
desktop task identity, follow-up, approval, reconnect, or supported transport.
