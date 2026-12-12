/**
 * Explicitly selected offline test transport for the Codex app-server wire.
 * It is never constructed by CodexDriver or selected by executable discovery.
 */

import { appendFileSync, existsSync, mkdirSync, readFileSync, renameSync, writeFileSync } from "node:fs";
import { dirname, isAbsolute, resolve, sep } from "node:path";
import type { M4ModelDescriptor } from "./m4-types.ts";

export interface StubClientHandle {
  /** Called with a raw JSON-RPC line produced by the driver. */
  send: (line: string) => void;
}

interface StubTurn {
  turnId: string;
  prompt: string;
  deltas: string[];
  completed: boolean;
}

interface StubThread {
  nativeThreadId: string;
  modelId: string | null;
  cwd: string | null;
  turns: StubTurn[];
}

interface PendingWireRequest {
  resolve: (value: any) => void;
}

/** A deterministic app-server peer used only by offline route tests. */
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
  private nextServerRequestId = 1;
  private threadCounter = 0;
  private turnCounter = 0;
  private readonly threads = new Map<string, StubThread>();
  private readonly pendingRequests = new Map<string, PendingWireRequest>();
  private readonly pendingInterrupts = new Map<string, { turnId: string; resolve: () => void }>();
  private running = false;
  private dropTurnStartReplies = 0;
  private readonly persistence: { stateFile?: string; rpcLogFile?: string };

  constructor(persistence: { stateFile?: string; rpcLogFile?: string } = {}) {
    this.persistence = persistence;
    this.loadState();
  }

  /** Test hook retained for the driver vectors. */
  dropNextTurnStartReply(count = 1): void {
    this.dropTurnStartReplies += count;
  }

  /** Thread id sequence for the driver's stub fallback path. */
  nextThreadId(): string {
    this.threadCounter += 1;
    return `thread-stub-${this.threadCounter}`;
  }

  attachClient(handle: StubClientHandle): void { this.client = handle; }
  start(): void { this.running = true; }

  stop(): void {
    this.running = false;
    for (const pending of this.pendingRequests.values()) pending.resolve({ decision: "denied" });
    this.pendingRequests.clear();
    for (const pending of this.pendingInterrupts.values()) pending.resolve();
    this.pendingInterrupts.clear();
  }

  /** Driver-side hook: delivers a raw JSON-RPC line from the driver. */
  feedClientLine(line: string): void {
    if (!this.running) return;
    let message: any;
    try { message = JSON.parse(line); } catch { return; }

    if (message.method === undefined && message.id !== undefined) {
      const requestId = String(message.id);
      const pending = this.pendingRequests.get(requestId);
      if (pending) {
        this.pendingRequests.delete(requestId);
        this.log({ direction: "client_response", id: message.id, result: message.result ?? null, error: message.error ?? null });
        pending.resolve(message.result ?? { decision: "denied" });
      }
      return;
    }
    if (message.method === undefined || message.id === undefined) return;
    this.log({ direction: "client_request", id: message.id, method: String(message.method), params: message.params ?? {} });
    void this.handle(message.id, String(message.method), message.params ?? {});
  }

  private reply(id: number | string, result: unknown): void {
    this.client?.send(JSON.stringify({ jsonrpc: "2.0", id, result }) + "\n");
  }

  private notify(method: string, params: unknown): void {
    this.client?.send(JSON.stringify({ jsonrpc: "2.0", method, params }) + "\n");
  }

  private async request(method: string, params: unknown): Promise<any> {
    const id = `offline-approval-${this.nextServerRequestId++}`;
    this.log({ direction: "server_request", id, method, params });
    return new Promise((resolvePromise) => {
      this.pendingRequests.set(id, { resolve: resolvePromise });
      this.client?.send(JSON.stringify({ jsonrpc: "2.0", id, method, params }) + "\n");
    });
  }

  private async handle(id: number | string, method: string, params: any): Promise<void> {
    switch (method) {
      case "model/list":
        this.reply(id, { models: this.models.map((model) => ({
          id: model.modelId, displayName: model.displayName, availability: model.availability,
          unavailableReason: model.unavailableReason, isDefault: model.isDefault,
          supportsNextTurnSwitch: model.supportsNextTurnSwitch, requiresFreshSession: model.requiresFreshSession,
        })) });
        return;

      case "thread/start": {
        const nativeThreadId = `thread-stub-${++this.threadCounter}`;
        const modelId = typeof params?.model === "string" ? params.model : "codex-standard";
        this.threads.set(nativeThreadId, {
          nativeThreadId, modelId, cwd: typeof params?.cwd === "string" ? params.cwd : null, turns: [],
        });
        this.saveState();
        this.reply(id, { threadId: nativeThreadId, model: modelId });
        this.notify("thread/started", { threadId: nativeThreadId, model: modelId });
        return;
      }

      case "thread/resume": {
        const nativeThreadId = String(params?.threadId ?? "");
        const thread = this.threads.get(nativeThreadId);
        if (!thread) {
          this.reply(id, { error: "unknown_thread" });
          return;
        }
        this.reply(id, { threadId: nativeThreadId, model: thread.modelId, items: this.history(thread) });
        return;
      }

      case "thread/read": {
        const thread = this.threads.get(String(params?.threadId ?? ""));
        this.reply(id, { threadId: thread?.nativeThreadId ?? null, model: thread?.modelId ?? null,
          items: thread ? this.history(thread) : [] });
        return;
      }

      case "turn/start": {
        const nativeThreadId = String(params?.threadId ?? "");
        const thread = this.threads.get(nativeThreadId);
        if (!thread) { this.reply(id, { error: "unknown_thread" }); return; }
        if (typeof params?.model === "string") thread.modelId = params.model;
        const turnId = `turn-stub-${++this.turnCounter}`;
        const prompt = Array.isArray(params?.input)
          ? params.input.map((part: any) => part?.text ?? "").join("")
          : String(params?.input ?? "");
        const turn: StubTurn = { turnId, prompt, deltas: [], completed: false };
        thread.turns.push(turn);
        this.saveState();
        if (this.dropTurnStartReplies > 0) this.dropTurnStartReplies--;
        else this.reply(id, { turnId, threadId: nativeThreadId });
        void this.runTurn(thread, turn);
        return;
      }

      case "turn/interrupt": {
        const nativeThreadId = String(params?.threadId ?? "");
        const turnId = String(params?.turnId ?? "");
        this.reply(id, { threadId: nativeThreadId, turnId, interrupted: true });
        const pending = this.pendingInterrupts.get(nativeThreadId);
        if (pending?.turnId === turnId) {
          this.pendingInterrupts.delete(nativeThreadId);
          pending.resolve();
        }
        return;
      }

      default:
        this.client?.send(JSON.stringify({ jsonrpc: "2.0", id,
          error: { code: -32601, message: `stub: method not found: ${method}` } }) + "\n");
    }
  }

  private async runTurn(thread: StubThread, turn: StubTurn): Promise<void> {
    const baseParams = { threadId: thread.nativeThreadId, turnId: turn.turnId };
    this.notify("turn/started", baseParams);

    const edit = /^FH_OFFLINE_STUB_EDIT:\s*([^:]+):\s*(.+)$/s.exec(turn.prompt);
    if (edit) {
      const [_, requestedPath, content] = edit;
      const result = await this.request("item/fileChange/requestApproval", {
        ...baseParams,
        reason: `Codex wants to edit ${requestedPath.trim()}.`,
        fileName: requestedPath.trim(),
      });
      if (result?.decision !== "approved") {
        this.notify("turn/completed", { ...baseParams, status: "interrupted" });
        return;
      }
      const target = this.safeTarget(thread.cwd, requestedPath.trim());
      const prior = existsSync(target) ? readFileSync(target, "utf8") : "";
      writeFileSync(target, `${prior}${prior.length > 0 && !prior.endsWith("\n") ? "\n" : ""}${content.trim()}\n`);
      const delta = `Updated ${requestedPath.trim()} after approval.`;
      this.emitDelta(thread, turn, delta);
      turn.completed = true;
      this.saveState();
      this.notify("item/completed", { ...baseParams, item: { type: "agent_message", text: delta } });
      this.notify("turn/completed", baseParams);
      return;
    }

    if (turn.prompt.startsWith("FH_OFFLINE_STUB_HOLD:")) {
      this.emitDelta(thread, turn, "Offline Codex is holding for interrupt.");
      await new Promise<void>((resolvePromise) => this.pendingInterrupts.set(thread.nativeThreadId,
        { turnId: turn.turnId, resolve: resolvePromise }));
      return;
    }

    const deltas = [`Stub reply to: ${turn.prompt}`, " (deterministic offline response)."];
    for (const delta of deltas) this.emitDelta(thread, turn, delta);
    turn.completed = true;
    this.saveState();
    this.notify("item/completed", { ...baseParams, item: { type: "agent_message", text: deltas.join("") } });
    this.notify("turn/completed", baseParams);
  }

  private emitDelta(thread: StubThread, turn: StubTurn, delta: string): void {
    turn.deltas.push(delta);
    this.saveState();
    this.notify("item/agentMessage/delta", {
      threadId: thread.nativeThreadId, turnId: turn.turnId, delta,
    });
  }

  private history(thread: StubThread): Array<{ type: string; turnId: string; text: string }> {
    return thread.turns.flatMap((turn) => turn.deltas.length > 0
      ? [{ type: "agent_message", turnId: turn.turnId, text: turn.deltas.join("") }]
      : []);
  }

  private safeTarget(cwd: string | null, requestedPath: string): string {
    if (!cwd || isAbsolute(requestedPath)) throw new Error("offline edit requires a relative path inside the worktree");
    const root = resolve(cwd);
    const target = resolve(root, requestedPath);
    if (target !== root && !target.startsWith(`${root}${sep}`)) throw new Error("offline edit path escaped the worktree");
    return target;
  }

  private loadState(): void {
    const file = this.persistence.stateFile;
    if (!file || !existsSync(file)) return;
    try {
      const state = JSON.parse(readFileSync(file, "utf8"));
      this.threadCounter = Number.isSafeInteger(state.threadCounter) ? state.threadCounter : 0;
      this.turnCounter = Number.isSafeInteger(state.turnCounter) ? state.turnCounter : 0;
      for (const thread of Array.isArray(state.threads) ? state.threads : []) {
        if (typeof thread?.nativeThreadId === "string" && Array.isArray(thread.turns))
          this.threads.set(thread.nativeThreadId, thread as StubThread);
      }
    } catch { /* a bad test transport checkpoint must fail on resume, not corrupt the product store */ }
  }

  private saveState(): void {
    const file = this.persistence.stateFile;
    if (!file) return;
    mkdirSync(dirname(file), { recursive: true });
    const temporary = `${file}.tmp`;
    writeFileSync(temporary, JSON.stringify({
      threadCounter: this.threadCounter,
      turnCounter: this.turnCounter,
      threads: [...this.threads.values()],
    }));
    renameSync(temporary, file);
  }

  private log(record: unknown): void {
    const file = this.persistence.rpcLogFile;
    if (!file) return;
    mkdirSync(dirname(file), { recursive: true });
    appendFileSync(file, `${JSON.stringify(record)}\n`);
  }
}
