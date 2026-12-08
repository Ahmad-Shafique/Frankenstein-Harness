# M4 local deterministic gateway

`M4LocalGateway` composes the existing environment registry, thread store/coordinator, and reading sidecar under `<coordinator-directory>/m4-local/`. The synthetic owner and current-device identity are fixed in the server. It advertises one deterministic route and exposes a closed operation set over the existing fixture pipe.

`M4LocalTurnProvider` emits three literal `turn_delta` events and one root completion. Its per-step wait is injectable so contract tests can hold and release individual writes. The producer loop runs independently of WebView polling and reconstructs an unfinished local turn from its submitted event and committed deltas after restart.

## Pipe envelope

The existing named pipe carries the operation in `Command.M4`. It keeps the legacy command shape unchanged and omits the new property for legacy messages:

```json
{"Id":"c6f3543e-8065-4cf4-95ea-f7db602bdce2","Text":"","M4":{"Operation":"thread.create"}}
```

The reply uses `Reply.M4`; fields inside the .NET pipe payload retain the existing Pascal-case JSON convention. The bridge converts them to camel-case WebView messages and string enum values.

```json
{"Success":true,"Status":"ok","Snapshot":{"ThreadKey":{"EnvironmentId":"env-local-…","LocalThreadId":"thread-c6f3543e80654cf495eaf7db602bdce2"},"ThroughCursor":0}}
```

Every mutation uses `Command.Id` as its logical idempotency key. A retry preserves that UUID and its arguments. The closed request fields are:

| Operation | Required fields | Result |
| --- | --- | --- |
| `thread.list` | — | Host, route and grouped sidebar projections |
| `thread.get` | `ThreadKey` | Ordered snapshot, review projection, active turn and cursor |
| `thread.create` | — | A new thread or the original thread on exact retry |
| `turn.send` | `ThreadKey`, `Prompt` | Stable native turn ID, start cursor and receipt |
| `turn.poll` | `ThreadKey`, `NativeTurnId`, `AfterSequence` | Strictly-after replay page, next cursor and terminal flag |
| `turn.interrupt` | `ThreadKey`, `NativeTurnId` | Stops the active native turn, records a `Stopped` recovery decision and replays its durable receipt |
| `review.settle` | `ThreadKey`, `CompletionId` | Fenced settlement receipt and authoritative projection |
| `decision.resolve` | `ThreadKey`, `DecisionId`, `Approved` | Decision receipt and projection |
| `review.undo` | `ThreadKey`, `SettlementId`, `CompletionId` | Exact settlement undo receipt and projection |

The request contains no caller-selected actor, token, process, executable, workspace or tool. Unknown fields, out-of-range cursors, page sizes outside 1–100, and requests that mix M4 with a legacy command are rejected.
