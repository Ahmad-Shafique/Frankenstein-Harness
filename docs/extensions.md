# Extension author guide

The coordinator discovers extension manifests from `<coordinator-state>\extensions\<extension-id>\manifest.json` when it starts. Each extension runs as a separate child process and speaks newline-delimited JSON over standard input and output. Standard output is reserved for protocol replies; write diagnostics to standard error.

## Minimal provider and command

Save this manifest as `manifest.json` beside `server.py`:

```json
{
  "id": "hello-extension",
  "version": "1.0.0",
  "hostApiVersion": "1.0",
  "requiredPrivileges": ["process"],
  "executable": "python",
  "arguments": ["server.py"],
  "contributions": [
    { "id": "hello-extension.provider", "kind": "provider", "name": "Hello models" },
    { "id": "hello-extension.hello", "kind": "command", "name": "hello", "description": "Return a greeting" },
    { "id": "hello-extension.planning", "kind": "skill", "name": "Planning", "description": "Prefer small, verifiable tasks" }
  ]
}
```

`server.py`:

```python
import json
import sys
import uuid

PROTOCOL = "HarnessExtension/1"

for line in sys.stdin:
    request = json.loads(line)
    method = request["method"]
    arguments = request.get("arguments") or {}

    if method == "initialize":
        result = {"protocol": PROTOCOL, "apiVersion": "1.0"}
    elif method == "command.execute":
        text = arguments.get("text", "").strip()
        result = {"message": "Hello" + (f", {text}" if text else "!")}
    elif method == "provider.list":
        result = {"models": [{
            "id": "hello-model",
            "displayName": "Hello model",
            "contextWindow": 8192,
            "maxOutputTokens": 1024
        }]}
    elif method == "provider.turn":
        result = {"text": "Hello from the extension", "requestId": uuid.uuid4().hex}
    elif method == "skill.read" and arguments.get("contributionId") == "hello-extension.planning":
        result = {"markdown": "Prefer small tasks with independently checkable acceptance conditions."}
    else:
        print(json.dumps({"id": request["id"], "error": f"Unsupported method: {method}"}), flush=True)
        continue

    print(json.dumps({"id": request["id"], "result": result}), flush=True)
```

Each request is `{ "id", "method", "arguments" }`. Reply with the same `id` and either `result` or `error`. The host checks both `HarnessExtension/1` and the host API version during initialization. A timeout or cancellation stops the extension process tree; the next request starts a fresh process. A crash fails that extension request without stopping the coordinator.

Copy the folder to the coordinator state's `extensions` directory, then restart the coordinator. `/help` lists the active `/hello` command. `/extension list`, `/extension disable hello-extension`, and `/extension enable hello-extension` show and control the registration. An active run records its enabled extension versions at launch; `/extension changes` reports later disables or upgrades. If the pinned executable is no longer installed, calls are held until that version is restored or the run ends.

Skill descriptions are read directly from the manifest, so listing them does not start the extension process or fetch their bodies. Use `/extension skills` to discover the ID and description, then explicitly select one with `/extension skill load hello-extension.planning` while a run is active. The host calls `skill.read` only for that selected contribution, expects a `markdown` string, and stores its text and SHA-256 in that run's planning policy. The load command is durably replayable; a repeated command ID returns the saved receipt without rereading the body. A run pins enabled extension versions at launch, so a disabled, newly enabled, or upgraded extension cannot silently replace its skill mid-run. `/planning` shows the active skill and digest; `/planning unload` removes it.

## Model-callable tool declarations

A Tool contribution declares a stable model function name, description, and bounded JSON Schema object in the manifest:

```json
{
  "id": "hello-extension.lookup",
  "kind": "tool",
  "name": "Look up one value",
  "description": "Read one value from the extension's fixture store",
  "toolName": "lookup_value",
  "toolSchema": {
    "type": "object",
    "properties": { "key": { "type": "string" } },
    "required": ["key"],
    "additionalProperties": false
  }
}
```

Function names must be unique identifiers. The coordinator offers only tools from enabled extension versions pinned to the selected run. It persists the exact definitions with each model attempt. Returned calls must match an offered name and the same registered schema; each accepted call is stored with its extension version, contribution ID, call ID, and exact JSON arguments as a pending approval. `/approvals` displays that information, and `/approve <id>` or `/deny <id>` records the decision. Replaying staging or the same approval command does not create a duplicate action.

This boundary currently stops at approval: there is no extension tool execution or result-to-model loop yet. Staging and conformance do not call `tool.execute` or `tool.list`; approval alone does not invoke the extension. Imported MCP servers still lack per-tool manifest schemas and remain disabled. Do not advertise a tool as executable until a later slice adds the post-approval dispatch and result journal.

To add the provider through the normal provider setup path, run:

```text
/provider add hello-extension hello-local none
/models
```

The first command discovers the extension's model catalog. Select its exact route in the regular model settings. The extension factory receives no credential reader; secrets stay in the coordinator.

## Conformance check

From a fresh checkout, run the local conformance runner against the manifest:

```powershell
dotnet run --project src/Coordinator -- extension-conformance .\path\to\manifest.json
```

It reports manifest registration, the protocol handshake, and whether each declared, supported contribution answers its probe, including `skill.read` for a selected skill body. A Tool probe validates its declared function schema without invoking the tool. It returns exit code 0 for a compatible manifest and 1 for a failed check. Incomplete Tool descriptors and Panel contributions remain unsupported. This is a local compatibility check; it does not install the extension into the desktop, approve its privileges, or run a full project workflow.

For MCP stdio configuration, use `/extension import "<path-to-mcp-config.json>"`. The imported server is saved disabled. The reply names requested privileges and unsupported settings, and lists environment variable names without copying their values. Review the executable and manifest before enabling it.

## Current boundaries

Provider, command, and skill contributions are routed by the coordinator, and trusted `run.started` / `run.finished` hooks are claimed at most once per contribution and run. A coordinator crash after a hook claim but before its response can leave that hook unobserved; inspect the journal before manually repeating external effects. A complete Tool descriptor can be offered to a run-pinned model and its returned intent durably staged for explicit approval. There is no post-approval extension dispatch or result-to-model loop yet. The MCP adapter imports a server as a disabled tool contribution for privilege review because it has no per-tool schema discovery path. Extension panel rendering and mediated tool execution remain open.

Privilege names are persisted for review, and enabling an extension is an explicit command. They do not impose operating-system filesystem, process, or network restrictions on the child. Use only code you trust in this build; OS sandboxing and post-approval tool execution remain separate implementation work.
