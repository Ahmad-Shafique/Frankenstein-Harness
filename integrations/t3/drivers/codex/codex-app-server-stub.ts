/**
 * Scripted offline stub for the Codex app-server wire (newline-delimited JSON-RPC over stdio).
 * Speaks the same framing/method surface the driver needs so K0 vectors run without auth and
 * without launching the real binary. Deterministic ids make vector runs reproducible.
 */

import type { M4ModelDescriptor } from "./m4-types.ts";

export interface StubClientHandle {
  /** Called with a raw JSON-RPC line produced by the driver; the stub parses and replies. */
  send: (line: string) => void;
}

interface StubThread {
  nativeThreadId: string;
  modelId: string | null;
  turns: Array<{ turnId: string; prompt: string; deltas: string[]; completed: boolean }>;
}

export class CodexOfflineStub {
  readonly models: M4ModelDescriptor[] = [
    {
      modelId: "codex-standard", displayName: "Codex Standard", availability: "available",
      unavailableReason: null, isDefault: true, supportsNextTurnSwitch: true, requiresFreshSession: false,
    },
    {
      modelId: "codex-mini", displayName: "Codex Mini", availability: "available",
      unavailableReason: null, isDefault: false, supportsNextTurnSwitch: true, requiresFreshSession: false,
    },
    {
      modelId: "codex-experimental", displayName: "Codex Experimental", availability: "unavailable",
      unavailableReason: "not_enabled_for_this_account", isDefault: false,
      supportsNextTurnSwitch: false, requiresFreshSession: true,
    },
  ];

  private client: StubClientHandle | null = null;
  private nextId = 1;
  private threadCounter = 0;
  private turnCounter = 0;
  private readonly threads = new Map<string, StubThread>();
  private running = false;
  private dropTurnStartReplies = 0;

  /** Test hook: drops the next `count` JSON-RPC replies to `turn/start` while still executing the turn. */
  dropNextTurnStartReply(count = 1): void {
    this.dropTurnStartReplies += count;
  }

  /** Thread id sequence for the driver's stub fallback path. */
  nextThreadId(): string {
    this.threadCounter += 1;
    return `thread-stub-${this.threadCounter}`;
  }

  attachClient(handle: StubClientHandle): void {
    this.client = handle;
  }

  start(): void {
    this.running = true;
  }

  stop(): void {
    this.running = false;
  }

  /** Driver-side hook: delivers one raw wire line from the driver into the stub. */
  feedClientLine(line: string): void {
    if (!this.running) return;
    let message: any;
    try {
      message = JSON.parse(line);
    } catch {
      return;
    }
    if (message.method === undefined || message.id === undefined) return;
    this.handle(message.id as number, String(message.method), message.params ?? {});
  }

  private reply(id: number, result: unknown): void {
    this.client?.send(JSON.stringify({ jsonrpc: "2.0", id, result }) + "\n");
  }

  private notify(method: string, params: unknown): void {
    // The driver's notification handlers receive objects via handleWireMessage; the stub
    // emits native notifications by feeding them through the same wire path.
    this.client?.send(JSON.stringify({ jsonrpc: "2.0", method, params }) + "\n");
  }

  private handle(id: number, method: string, params: any): void {
    switch (method) {
      case "model/list":
        this.reply(id, {
          models: this.models.map((m) => ({
            id: m.modelId,
            displayName: m.displayName,
            availability: m.availability,
            unavailableReason: m.unavailableReason,
            isDefault: m.isDefault,
          })),
        });
        return;

      case "thread/start": {
        this.threadCounter += 1;
        const nativeThreadId = `thread-stub-${this.threadCounter}`;
        const modelId = typeof params?.model === "string" ? params.model : "codex-standard";
        this.threads.set(nativeThreadId, { nativeThreadId, modelId, turns: [] });
        this.reply(id, { threadId: nativeThreadId, model: modelId });
        this.notify("thread/started", { threadId: nativeThreadId, model: modelId });
        return;
      }

      case "thread/resume": {
        const nativeThreadId = String(params?.threadId ?? "");
        const thread = this.threads.get(nativeThreadId);
        if (!thread) {
          this.reply(id, { threadId: nativeThreadId, items: [] });
          return;
        }
        const items = thread.turns.map((turn) => ({
          type: "agent_message", turnId: turn.turnId, text: turn.deltas.join(""),
        }));
        this.reply(id, { threadId: nativeThreadId, model: thread.modelId, items });
        return;
      }

      case "thread/read": {
        const nativeThreadId = String(params?.threadId ?? "");
        const thread = this.threads.get(nativeThreadId);
        const items = (thread?.turns ?? []).map((turn) => ({
          type: "agent_message", turnId: turn.turnId, text: turn.deltas.join(""),
        }));
        this.reply(id, { threadId: nativeThreadId, model: thread?.modelId ?? null, items });
        return;
      }

      case "turn/start": {
        const nativeThreadId = String(params?.threadId ?? "");
        const thread = this.threads.get(nativeThreadId);
        if (!thread) {
          this.reply(id, { error: "unknown_thread" });
          return;
        }
        this.turnCounter += 1;
        const turnId = `turn-stub-${this.turnCounter}`;
        const prompt = Array.isArray(params?.input)
          ? params.input.map((part: any) => part?.text ?? "").join("")
          : String(params?.input ?? "");
        const deltas = [`Stub reply to: ${prompt}`, " (deterministic offline response)."];
        thread.turns.push({ turnId, prompt, deltas, completed: false });

        if (this.dropTurnStartReplies > 0) {
          this.dropTurnStartReplies -= 1;
        } else {
          this.reply(id, { turnId, threadId: nativeThreadId });
        }
        this.notify("turn/started", { threadId: nativeThreadId, turnId });
        for (const delta of deltas) {
          this.notify("item/agentMessage/delta", { threadId: nativeThreadId, turnId, delta });
        }
        this.notify("item/completed", {
          threadId: nativeThreadId, turnId,
          item: { type: "agent_message", text: deltas.join("") },
        });
        this.notify("turn/completed", { threadId: nativeThreadId, turnId });
        return;
      }

      case "turn/interrupt": {
        const nativeThreadId = String(params?.threadId ?? "");
        this.reply(id, { threadId: nativeThreadId, interrupted: true });
        return;
      }

      default:
        // Unknown methods: JSON-RPC method-not-found so the driver surfaces drift loudly.
        this.client?.send(JSON.stringify({
          jsonrpc: "2.0", id,
          error: { code: -32601, message: `stub: method not found: ${method}` },
        }) + "\n");
        return;
    }
  }
}
