# OpenAI compatible HTTP transport

`OpenAiHttpRequests` owns only common bearer-header validation, buffered JSON response parsing, SSE response-header validation, HTTP status classification, and transport disposal. DeepSeek and Z.ai keep their endpoint, payload, streaming body timeout, event parsing, token accounting, and capability policy in their adapters. Provider discovery and credential-facing CLI probes remain separate.
