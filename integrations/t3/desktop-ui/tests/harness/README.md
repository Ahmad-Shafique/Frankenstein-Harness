# CDP test harness

`cdp-harness.mjs` owns common loopback static hosting (including MIME, path traversal and optional cache policy), ephemeral ports, bounded browser discovery, CDP request deadlines/pending cleanup, browser startup and owned-resource shutdown. Each test still controls its source root, HTML transform, launch flags, viewport, assertions, cache header, profile and capture paths. The helper closes only the child process and WebSocket it creates and removes a profile only when it is below the supplied profile root.
