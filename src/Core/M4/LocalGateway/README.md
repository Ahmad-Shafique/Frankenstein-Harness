# M4 local gateway protocol

This feature defines the closed typed payload carried by `Harness.Core.Command.M4` and returned by `Reply.M4`. The existing coordinator pipe JSON settings and legacy `Text` command remain unchanged.

The supported operation names are `thread.list`, `thread.get`, `thread.create`, `turn.send`, `turn.poll`, `review.settle`, `decision.resolve`, and `review.undo`. Example request and response shapes:

```json
{"Id":"2a6f2e79-3ac9-421f-9717-36ddf8cf6ad4","Text":"","M4":{"Operation":"thread.create"}}
```

```json
{"Success":true,"Status":"ok","Snapshot":{"ThreadKey":{"EnvironmentId":"env-local-…","LocalThreadId":"thread-…"},"ThroughCursor":0}}
```

The WebView bridge maps these to camel-case page messages and M4 string enum values. Local requests do not accept caller-selected identities, tokens, workspaces, executables, tools, or processes.
