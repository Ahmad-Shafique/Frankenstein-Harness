# C1 local gateway client

The WebView client correlates every M4 operation with a UUID and the current bridge session. Read failures retry with the same request ID; polls allow one in-flight request per thread and native turn. Mutation timeouts retain the original operation and ID so the UI can retry after reconnect without clearing a draft.

Supported operations are `thread.list`, `thread.get`, `thread.create`, `turn.send`, `turn.poll`, `turn.interrupt`, `review.settle`, `decision.resolve`, and `review.undo`. The native bridge sends each over the existing coordinator pipe and returns `m4-ack`, except a successful poll, which returns `m4-event`. Requests carry no actor, token, process, tool, or workspace selection.
