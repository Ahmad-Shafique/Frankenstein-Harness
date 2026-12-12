import { spawn } from "node:child_process";
import { readFileSync } from "node:fs";
import type {
  M4CapabilityEntry,
  M4DriverEvent,
  M4InstanceDescriptor,
  M4ModelDescriptor,
  M4TurnReceipt,
  M4ThreadBinding,
  SessionOwnership,
} from "./m4-types.ts";
import { CodexOfflineStub } from "./codex-app-server-stub.ts";

/**
 * Codex driver binding for M4/1.
 *
 * Wire: newline-delimited JSON-RPC over stdio to `codex.exe app-server`
 * (Store package resources binary; same framing as T3's `effect-codex-app-server`,
 * see vendor pin `packages/effect-codex-app-server/src/protocol.ts`).
 *
 * M4/1 surface: start/attach session, submit turn (idempotent by commandId), event
 * stream with per-thread cursor, decision response, interrupt, resume by native
 * thread id, model catalog, capability descriptor.
 */

export interface CodexDriverOptions {
  /** Full path to the codex CLI binary (the app-server host). */
  codexExe: string;
  /** M4/1 environment id this host instance is bound to. */
  environmentId: string;
  /** Harness instance id used in bindings/descriptors. */
  harnessInstanceId?: string;
  /** CODEX_HOME override (defaults to the host `~/.codex`); never read by this driver. */
  codeHome?: string;
  /** When set, connect the wire to the scripted offline stub instead of a real process. */
  offlineStub?: CodexOfflineStub;
  /** Injectable clock for deterministic vector runs. */
  now?: () => Date;
  /** Optional stderr sink for app-server diagnostics. */
  onStderr?: (line: string) => void;
  /** Receives each mapped event for the sidecar transport. */
  onEvent?: (event: M4DriverEvent) => void;
  /** JSON-RPC request timeout in ms (defaults to 30_000). */
  rpcTimeoutMs?: number;
}

interface PendingRequest {
  resolve: (result: unknown) => void;
  reject: (error: Error) => void;
  timer: ReturnType<typeof setTimeout>;
}

/** Server -> client approval requests awaiting a decision response. */
export interface PendingApproval {
  rpcId: number | string;
  nativeThreadId: string;
  kind: "exec_approval" | "apply_patch_approval" | "permissions";
  item: unknown;
  decisionId: string;
}

interface CommandIntent {
  commandId: string;
  receiptId: string;
  nativeTurnId: string | null;
  status: "in_flight" | "uncertain" | "applied";
  beforeTurnIds: Set<string>;
  submittedEventRecorded: boolean;
}

const RPC_TIMEOUT_MS = 30_000;

export class CodexDriver {
  readonly environmentId: string;
  readonly harnessInstanceId: string;

  private readonly options: CodexDriverOptions;
  private child: ReturnType<typeof spawn> | null = null;
  private buffer = "";
  private nextRpcId = 1;
  private nativeUserAgent: string | null = null;
  private readonly pending = new Map<number | string, PendingRequest>();
  private readonly driverNonce = Math.random().toString(36).slice(2, 10);
  private readonly notificationHandlers = new Map<string, Array<(params: unknown) => void>>();
  private readonly requestHandlers = new Map<string, Array<(rpcId: number | string, params: any) => void>>();
  private readonly lateTurnStarts = new Map<number | string, { nativeThreadId: string; commandId: string }>();
  private stderrLines: string[] = [];

  /** nativeThreadId -> per-thread driver state (sequence cursor, buffered events, pending turns). */
  private readonly threads = new Map<
    string,
    {
      sequence: number;
      events: M4DriverEvent[];
      bindings: M4ThreadBinding[];
      pendingTurn: { commandId: string; receiptId: string; nativeTurnId: string | null } | null;
      settledCommandIds: Set<string>;
      observedTurnIds: Set<string>;
      commands: Map<string, CommandIntent>;
    }
  >();

  /** Last observed native turn id per thread (interrupt target resolution). */
  private readonly lastTurnIds = new Map<string, string | null>();

  constructor(options: CodexDriverOptions) {
    this.options = options;
    this.environmentId = options.environmentId;
    this.harnessInstanceId = options.harnessInstanceId ?? "inst-codex-default";
  }

  // ------------------------------------------------------------------
  // Wire lifecycle
  // ------------------------------------------------------------------

  /** Starts the app-server process (or the offline stub transport). */
  async start(): Promise<void> {
    if (this.options.offlineStub) {
      this.options.offlineStub.attachClient({
        send: (message) => this.handleWireMessage(message),
      });
      this.options.offlineStub.start();
      return;
    }

    const args = ["app-server"];
    this.child = spawn(this.options.codexExe, args, {
      stdio: ["pipe", "pipe", "pipe"],
      env: {
        ...process.env,
        ...(this.options.codeHome ? { CODEX_HOME: this.options.codeHome } : {}),
      },
      windowsHide: true,
    });

    this.child.stdout!.setEncoding("utf8");
    this.child.stdout!.on("data", (chunk: string) => {
      this.buffer += chunk;
      let newline = this.buffer.indexOf("\n");
      while (newline !== -1) {
        const line = this.buffer.slice(0, newline).trim();
        this.buffer = this.buffer.slice(newline + 1);
        if (line.length > 0) this.handleWireMessage(line);
        newline = this.buffer.indexOf("\n");
      }
    });

    this.child.stderr!.setEncoding("utf8");
    this.child.stderr!.on("data", (chunk: string) => {
      for (const line of chunk.split(/\r?\n/)) {
        if (line.length > 0) {
          this.stderrLines.push(line);
          if (this.stderrLines.length > 200) this.stderrLines.shift();
          this.options.onStderr?.(line);
        }
      }
    });

    const exited = new Promise<never>((_, reject) => {
      this.child!.once("exit", (code) =>
        reject(new Error(`codex app-server exited early with code ${code}: ${this.stderrTail()}`)));
    });
    this.child.once("spawn", () => {
      // Spawned successfully; clear the early-exit guard by replacing it via a no-op race winner.
    });

    // Give the process a moment to fail fast on bad binaries, then resolve.
    await new Promise<void>((resolve, reject) => {
      const timer = setTimeout(resolve, 750);
      exited.catch((error) => {
        clearTimeout(timer);
        reject(error);
      });
    });

    // App-server handshake (observed live: every other method answers
    // "Not initialized" until this completes; shape per the pinned T3
    // effect-codex-app-server client tests at the vendor checkout).
    const init = await this.request("initialize", {
      clientInfo: {
        name: "frankenstein-harness-m4-codex-driver",
        title: "Frankenstein Harness M4 Codex driver",
        version: "0.1.0",
      },
      capabilities: { experimentalApi: true, optOutNotificationMethods: null },
    });
    this.nativeUserAgent = typeof (init as any)?.userAgent === "string" ? (init as any).userAgent : null;
  }

  /** Native app-server user agent from the initialize handshake (live wire only). */
  get nativeAppVersion(): string | null {
    return this.nativeUserAgent;
  }

  /** Stops the wire cleanly. */
  async stop(): Promise<void> {
    if (this.options.offlineStub) {
      this.options.offlineStub.stop();
      return;
    }
    const child = this.child;
    if (child == null) return;
    await new Promise<void>((resolve) => {
      child.once("exit", () => resolve());
      child.kill();
      setTimeout(() => {
        try { child.kill("kill"); } catch { /* already gone */ }
        resolve();
      }, 2000);
    });
    this.child = null;
  }

  stderrTail(): string {
    return this.stderrLines.slice(-5).join(" | ");
  }

  /** Test hook: feeds one raw wire line as if it arrived from the app-server. */
  wireForTest(line: string): void {
    this.handleWireMessage(line);
  }

  private send(message: unknown): void {
    const line = JSON.stringify(message) + "\n";
    if (this.options.offlineStub) {
      // The stub's send callback feeds the line back into our own handler path.
      this.options.offlineStub.feedClientLine(line);
      return;
    }
    this.child?.stdin?.write(line);
  }

  private handleWireMessage(line: string): void {
    let message: any;
    try {
      message = JSON.parse(line);
    } catch {
      return;
    }

    if (message.id !== undefined && (message.result !== undefined || message.error !== undefined) &&
        !message.method) {
      const pending = this.pending.get(message.id);
      if (pending) {
        this.pending.delete(message.id);
        this.lateTurnStarts.delete(message.id);
        clearTimeout(pending.timer);
        if (message.error) pending.reject(new Error(`rpc ${message.id} failed: ${message.error.message}`));
        else pending.resolve(message.result);
      } else {
        const late = this.lateTurnStarts.get(message.id);
        if (late) {
          this.lateTurnStarts.delete(message.id);
          const lateTurnId = message.result?.turnId ?? message.result?.turn?.id ?? message.result?.turn_id ?? null;
          if (lateTurnId && !message.error) {
            const thread = this.threadState(late.nativeThreadId);
            const intent = thread.commands.get(late.commandId);
            if (intent) {
              intent.nativeTurnId = String(lateTurnId);
              intent.status = "applied";
              thread.settledCommandIds.add(late.commandId);
              this.lastTurnIds.set(late.nativeThreadId, intent.nativeTurnId);
            }
          }
        }
      }
      return;
    }

    if (message.method) {
      if (message.id !== undefined) {
        // Server -> client request (e.g. exec/patch approval). Fan out; default-deny if unhandled.
        const handlers = this.requestHandlers.get(message.method) ?? [];
        for (const handler of handlers) handler(message.id, message.params);
        if (handlers.length === 0) {
          this.send({ jsonrpc: "2.0", id: message.id, result: { decision: "denied" } });
        }
        return;
      }
      if (message.method === "turn/started" || message.method === "turn/completed") {
        const threadId = String(message.params?.threadId ?? message.params?.thread?.id ?? "");
        const turnId = message.params?.turnId ?? message.params?.turn?.id ?? null;
        if (threadId && turnId) {
          this.threadState(threadId).observedTurnIds.add(String(turnId));
        }
      }
      const handlers = this.notificationHandlers.get(message.method) ?? [];
      for (const handler of handlers) handler(message.params);
    }
  }

  private requestWithId(method: string, params: unknown): { id: number; promise: Promise<any> } {
    const id = this.nextRpcId++;
    const timeoutMs = this.options.rpcTimeoutMs ?? RPC_TIMEOUT_MS;
    const promise = new Promise<any>((resolve, reject) => {
      const timer = setTimeout(() => {
        this.pending.delete(id);
        reject(new Error(`rpc ${method} timed out after ${timeoutMs}ms`));
      }, timeoutMs);
      this.pending.set(id, { resolve, reject, timer });
    });
    this.send({ jsonrpc: "2.0", id, method, params });
    return { id, promise };
  }

  private request(method: string, params: unknown): Promise<any> {
    return this.requestWithId(method, params).promise;
  }

  private respond(rpcId: number | string, result: unknown): void {
    this.send({ jsonrpc: "2.0", id: rpcId, result });
  }

  onNotification(method: string, handler: (params: unknown) => void): void {
    const list = this.notificationHandlers.get(method) ?? [];
    list.push(handler);
    this.notificationHandlers.set(method, list);
  }

  /** Registers a handler for server -> client requests (approvals). Unhandled requests default-deny. */
  onRequest(method: string, handler: (rpcId: number | string, params: any) => void): void {
    const list = this.requestHandlers.get(method) ?? [];
    list.push(handler);
    this.requestHandlers.set(method, list);
  }

  // ------------------------------------------------------------------
  // Thread state + M4/1 mapping
  // ------------------------------------------------------------------

  private threadState(nativeThreadId: string) {
    let state = this.threads.get(nativeThreadId);
    if (!state) {
      state = {
        sequence: 0,
        events: [],
        bindings: [],
        pendingTurn: null,
        settledCommandIds: new Set<string>(),
        observedTurnIds: new Set<string>(),
        commands: new Map<string, CommandIntent>(),
      };
      this.threads.set(nativeThreadId, state);
    }
    return state;
  }

  private appendEvent(nativeThreadId: string, event: Omit<M4DriverEvent, "sequence">): M4DriverEvent {
    const state = this.threadState(nativeThreadId);
    state.sequence += 1;
    const mapped: M4DriverEvent = { ...event, sequence: state.sequence };
    state.events.push(mapped);
    this.options.onEvent?.(mapped);
    return mapped;
  }

  /** Returns buffered events strictly after `cursor` (M4/1 replay-from-cursor). */
  streamEvents(nativeThreadId: string, cursor: number): M4DriverEvent[] {
    return this.threadState(nativeThreadId).events.filter((event) => event.sequence > cursor);
  }

  /** Current per-thread cursor (last applied sequence). */
  cursor(nativeThreadId: string): number {
    return this.threadState(nativeThreadId).sequence;
  }

  bindingFor(nativeThreadId: string): M4ThreadBinding {
    const state = this.threadState(nativeThreadId);
    if (state.bindings.length === 0) throw new Error(`Unknown native thread ${nativeThreadId}`);
    return state.bindings[state.bindings.length - 1];
  }

  /**
   * Segment id for event mapping; tolerates notifications that arrive before the binding is
   * registered (native `thread/started` fires inside the `thread/start` reply).
   */
  private segmentFor(nativeThreadId: string): string {
    const state = this.threadState(nativeThreadId);
    return state.bindings.length > 0
      ? state.bindings[state.bindings.length - 1].segmentId
      : `seg-native-${nativeThreadId}`;
  }

  // ------------------------------------------------------------------
  // M4/1 capability surface
  // ------------------------------------------------------------------

  /**
   * Lists the model catalog for this instance. Maps the native `model/list` response onto
   * K0 `capabilities.schema.json` model descriptors. Falls back to the offline catalog in stub mode.
   */
  async listModels(): Promise<M4ModelDescriptor[]> {
    const result = await this.request("model/list", {});
    // Live reply: { data: [...] }; scripted/offline reply: { models: [...] }.
    const native = Array.isArray(result?.models) ? result.models : Array.isArray(result?.data) ? result.data : [];
    if (native.length > 0) {
      return native.map((entry: any, index: number) => ({
        modelId: String(entry.id ?? entry.model ?? entry.slug ?? `model-${index}`),
        displayName: String(entry.displayName ?? entry.label ?? entry.id ?? entry.model ?? `Model ${index}`),
        availability: entry.availability === "unavailable" ? "unavailable" as const : "available" as const,
        unavailableReason: typeof entry.unavailableReason === "string" ? entry.unavailableReason : null,
        isDefault: typeof entry.isDefault === "boolean" ? entry.isDefault : index === 0,
        supportsNextTurnSwitch: entry.supportsNextTurnSwitch !== false,
        requiresFreshSession: entry.requiresFreshSession === true,
      }));
    }
    if (this.options.offlineStub) return this.options.offlineStub.models;
    return [];
  }

  /**
   * Starts a new native thread (M4/1 `sessionOwnership: "managed"`).
   * Returns the binding; nativeThreadId is the resume key.
   */
  async startThread(localThreadId: string, modelId?: string, cwd?: string): Promise<M4ThreadBinding> {
    const params: Record<string, unknown> = {};
    if (cwd) params.cwd = cwd;
    if (modelId) params.model = modelId;
    const result = await this.request("thread/start", params);
    // Live reply nests the thread: { thread: { id, ... } }; scripted reply is flat.
    const nativeThreadId = String(
      result?.threadId ?? result?.thread_id ?? result?.thread?.id ?? result?.sessionId ?? result?.id ??
      (this.options.offlineStub ? this.options.offlineStub.nextThreadId() : throwMissingId()));
    const binding: M4ThreadBinding = {
      environmentId: this.environmentId,
      localThreadId,
      nativeThreadId,
      harnessInstanceId: this.harnessInstanceId,
      harnessKind: "codex",
      sessionOwnership: "managed",
      segmentId: `seg-${localThreadId}-${this.driverNonce}-1`,
      effectiveModelId: modelId ?? result?.model ?? result?.thread?.model ?? null,
      createdAt: this.options.now?.().toISOString() ?? new Date().toISOString(),
    };
    this.threadState(nativeThreadId).bindings.push(binding);
    this.appendEvent(nativeThreadId, {
      nativeThreadId,
      nativeTurnId: null,
      segmentId: binding.segmentId,
      eventKind: "thread_started",
      summary: `Thread started (managed) as ${nativeThreadId}.`,
      recordedAt: binding.createdAt,
      completionId: null,
      decisionId: null,
    });
    return binding;
  }

  /**
   * Attaches to an existing native thread. M4/1 `sessionOwnership`: resuming a thread this
   * driver started stays `managed`; attaching to a thread the Codex desktop app created is
   * `attached_desktop` (state lives in CODEX_HOME either way — the distinction is who owns
   * the session lifecycle).
   */
  async attachThread(localThreadId: string, nativeThreadId: string, ownership: SessionOwnership = "managed"): Promise<M4ThreadBinding> {
    const result = await this.request("thread/resume", { threadId: nativeThreadId });
    const binding: M4ThreadBinding = {
      environmentId: this.environmentId,
      localThreadId,
      nativeThreadId,
      harnessInstanceId: this.harnessInstanceId,
      harnessKind: "codex",
      sessionOwnership: ownership,
      segmentId: `seg-${localThreadId}-${this.driverNonce}-r${this.threadState(nativeThreadId).bindings.length + 1}`,
      effectiveModelId: result?.model ?? result?.thread?.model ?? null,
      createdAt: this.options.now?.().toISOString() ?? new Date().toISOString(),
    };
    this.threadState(nativeThreadId).bindings.push(binding);
    this.appendEvent(nativeThreadId, {
      nativeThreadId,
      nativeTurnId: null,
      segmentId: binding.segmentId,
      eventKind: "thread_resumed",
      summary: `Thread resumed (${ownership}) via native id ${nativeThreadId}.`,
      recordedAt: binding.createdAt,
      completionId: null,
      decisionId: null,
    });
    // Historical native items are renumbered into the M4 stream so a fresh viewer can replay them.
    const items = Array.isArray(result?.items) ? result.items : [];
    for (const item of items) {
      this.appendEvent(nativeThreadId, {
        nativeThreadId,
        nativeTurnId: item.turnId ?? null,
        segmentId: binding.segmentId,
        eventKind: `native.${item.type ?? "item"}`,
        summary: String(item.text ?? item.summary ?? item.type ?? "native item"),
        recordedAt: this.options.now?.().toISOString() ?? new Date().toISOString(),
        completionId: null,
        decisionId: null,
      });
    }
    return binding;
  }

  /**
   * Submits one turn. Idempotent by `commandId`: a retry of an in-flight, settled, or uncertain
   * command reconciles against observed notifications and `thread/read` before sending anything,
   * and replays the identical receipt with no second `turn/start` if the turn already landed.
   */
  async submitTurn(nativeThreadId: string, commandId: string, prompt: string, modelId?: string): Promise<M4TurnReceipt> {
    const state = this.threadState(nativeThreadId);
    const receiptId = `rcpt-${commandId}`;
    const binding = this.bindingFor(nativeThreadId);

    let intent = state.commands.get(commandId);
    if (intent) {
      if (intent.status === "applied" || intent.status === "in_flight") {
        return {
          commandId,
          receiptId: intent.receiptId,
          nativeThreadId,
          nativeTurnId: intent.nativeTurnId,
          outcome: "replayed",
          deduplicated: true,
          effectApplied: false,
        };
      }

      // Uncertain previous attempt: reconcile against observed turn notifications and thread/read
      // before sending any new turn/start.
      const foundTurnId = await this.reconcileUncertainTurn(nativeThreadId, intent);
      if (foundTurnId) {
        intent.nativeTurnId = foundTurnId;
        intent.status = "applied";
        state.settledCommandIds.add(commandId);
        this.lastTurnIds.set(nativeThreadId, foundTurnId);
        return {
          commandId,
          receiptId: intent.receiptId,
          nativeThreadId,
          nativeTurnId: foundTurnId,
          outcome: "replayed",
          deduplicated: true,
          effectApplied: false,
        };
      }
      if (foundTurnId === undefined) {
        // Reconciliation itself could not reach the server; remain uncertain without resending.
        return {
          commandId,
          receiptId: intent.receiptId,
          nativeThreadId,
          nativeTurnId: null,
          outcome: "uncertain",
          deduplicated: false,
          effectApplied: null,
        };
      }
      // foundTurnId === null: thread/read confirmed no new turn landed; safe to dispatch below.
      intent.status = "in_flight";
    } else {
      const beforeTurnIds = new Set<string>(state.observedTurnIds);
      for (const event of state.events) {
        if (event.nativeTurnId) beforeTurnIds.add(event.nativeTurnId);
      }
      intent = {
        commandId,
        receiptId,
        nativeTurnId: null,
        status: "in_flight",
        beforeTurnIds,
        submittedEventRecorded: false,
      };
      state.commands.set(commandId, intent);
    }

    state.pendingTurn = { commandId, receiptId: intent.receiptId, nativeTurnId: null };
    if (!intent.submittedEventRecorded) {
      intent.submittedEventRecorded = true;
      const submitAt = this.options.now?.().toISOString() ?? new Date().toISOString();
      this.appendEvent(nativeThreadId, {
        nativeThreadId, nativeTurnId: null, segmentId: binding.segmentId,
        eventKind: "turn_submitted", summary: prompt,
        recordedAt: submitAt, completionId: null, decisionId: null,
      });
    }

    const params: Record<string, unknown> = { threadId: nativeThreadId, input: [{ type: "text", text: prompt }] };
    if (modelId) params.model = modelId;
    const { id: rpcId, promise } = this.requestWithId("turn/start", params);
    this.lateTurnStarts.set(rpcId, { nativeThreadId, commandId });
    try {
      const result = await promise;
      this.lateTurnStarts.delete(rpcId);
      // Live reply nests the turn: { threadId, turn: { id, ... } }; scripted reply is flat.
      const nativeTurnId = result?.turnId ?? result?.turn?.id ?? result?.turn_id ?? null;
      if (nativeTurnId) {
        intent.nativeTurnId = String(nativeTurnId);
        state.observedTurnIds.add(String(nativeTurnId));
      }
      intent.status = "applied";
      state.settledCommandIds.add(commandId);
      state.pendingTurn = null;
      this.lastTurnIds.set(nativeThreadId, intent.nativeTurnId);
      return {
        commandId, receiptId: intent.receiptId, nativeThreadId, nativeTurnId: intent.nativeTurnId,
        outcome: "applied", deduplicated: false, effectApplied: true,
      };
    } catch {
      intent.status = "uncertain";
      state.pendingTurn = null;
      return {
        commandId, receiptId: intent.receiptId, nativeThreadId, nativeTurnId: intent.nativeTurnId,
        outcome: "uncertain", deduplicated: false, effectApplied: null,
      };
    }
  }

  /**
   * Reconciles an uncertain command against observed turn notifications and `thread/read`.
   * Returns:
   * - `string`: the nativeTurnId that already started/completed for this command.
   * - `null`: `thread/read` succeeded and confirmed no new turn exists for this command.
   * - `undefined`: reconciliation failed (e.g. `thread/read` timed out), so state remains uncertain.
   */
  private async reconcileUncertainTurn(nativeThreadId: string, intent: CommandIntent): Promise<string | null | undefined> {
    const state = this.threadState(nativeThreadId);
    const claimedByOthers = new Set<string>();
    for (const other of state.commands.values()) {
      if (other.commandId !== intent.commandId && other.nativeTurnId) {
        claimedByOthers.add(other.nativeTurnId);
      }
    }

    const pickUnclaimed = (candidates: Iterable<string>): string | null => {
      for (const id of candidates) {
        if (id && !intent.beforeTurnIds.has(id) && !claimedByOthers.has(id)) {
          return id;
        }
      }
      return null;
    };

    const observedCandidates: string[] = [...state.observedTurnIds];
    for (const event of state.events) {
      if ((event.eventKind === "turn_started" || event.eventKind === "turn_completed") && event.nativeTurnId) {
        observedCandidates.push(event.nativeTurnId);
      }
    }
    const fromObserved = pickUnclaimed(observedCandidates);
    if (fromObserved) return fromObserved;

    try {
      const readResult = await this.request("thread/read", { threadId: nativeThreadId });
      const readCandidates: string[] = [];
      const items = Array.isArray(readResult?.items) ? readResult.items : [];
      for (const item of items) {
        if (item?.turnId) readCandidates.push(String(item.turnId));
      }
      const turns = Array.isArray(readResult?.turns)
        ? readResult.turns
        : Array.isArray(readResult?.thread?.turns)
          ? readResult.thread.turns
          : [];
      for (const turn of turns) {
        const tid = turn?.id ?? turn?.turnId;
        if (tid) readCandidates.push(String(tid));
      }
      return pickUnclaimed(readCandidates);
    } catch {
      return undefined;
    }
  }

  /** Registers approval-request handling: maps server requests onto M4 approval events. */
  enableApprovals(): void {
    for (const method of [
      "item/commandExecution/requestApproval",
      "item/fileChange/requestApproval",
      "item/permissions/requestApproval",
    ]) {
      this.onRequest(method, (rpcId, params) => {
        const nativeThreadId = String(params?.threadId ?? this.threads.keys().next().value ?? "");
        if (!this.threads.has(nativeThreadId)) return;
        const decisionId = `dec-${method}-${rpcId}`;
        this.appendEvent(nativeThreadId, {
          nativeThreadId, nativeTurnId: params?.turnId ?? null,
          segmentId: this.segmentFor(nativeThreadId),
          eventKind: "approval_requested",
          summary: `${method} requires a decision.`,
          recordedAt: this.options.now?.().toISOString() ?? new Date().toISOString(),
          completionId: null,
          decisionId,
        });
        this.pendingApprovals.push({ rpcId, nativeThreadId, kind: classifyApproval(method), item: params, decisionId });
      });
    }
  }

  readonly pendingApprovals: PendingApproval[] = [];

  /** Responds to a pending approval (M4/1 decision response). Never auto-approves. */
  respondDecision(approval: PendingApproval, decision: "approved" | "denied"): void {
    this.respond(approval.rpcId, { decision: decision === "approved" ? "approved" : "denied" });
    const index = this.pendingApprovals.indexOf(approval);
    if (index >= 0) this.pendingApprovals.splice(index, 1);
    this.appendEvent(approval.nativeThreadId, {
      nativeThreadId: approval.nativeThreadId, nativeTurnId: null,
      segmentId: this.bindingFor(approval.nativeThreadId).segmentId,
      eventKind: decision === "approved" ? "decision_approved" : "decision_denied",
      summary: `Decision ${approval.decisionId} ${decision}.`,
      recordedAt: this.options.now?.().toISOString() ?? new Date().toISOString(),
      completionId: null, decisionId: approval.decisionId,
    });
  }

  /** Interrupts the in-flight turn (M4/1 interrupt capability). The live
   * app-server requires the turn id; it is resolved from the driver's own
   * submit bookkeeping unless passed explicitly. */
  async interrupt(nativeThreadId: string, nativeTurnId?: string): Promise<void> {
    const turnId = nativeTurnId ??
      this.threadState(nativeThreadId).pendingTurn?.nativeTurnId ??
      this.lastTurnIds.get(nativeThreadId) ?? null;
    if (!turnId) {
      throw new Error(`interrupt: no native turn id known for ${nativeThreadId}; pass nativeTurnId explicitly`);
    }
    await this.request("turn/interrupt", { threadId: nativeThreadId, turnId });
    this.appendEvent(nativeThreadId, {
      nativeThreadId, nativeTurnId: turnId,
      segmentId: this.segmentFor(nativeThreadId),
      eventKind: "turn_interrupted",
      summary: "Turn interrupted by user.",
      recordedAt: this.options.now?.().toISOString() ?? new Date().toISOString(),
      completionId: null, decisionId: null,
    });
  }

  /**
   * Instance descriptor per K0 `capabilities.schema.json`, with `sessionOwnership` and a
   * capability list where each unavailable entry carries a reason.
   */
  describeInstance(models: M4ModelDescriptor[], ownership: SessionOwnership = "managed"): M4InstanceDescriptor {
    const capabilities: M4CapabilityEntry[] = [
      { capability: "start_session", status: "available", reason: null },
      { capability: "resume_session", status: "available", reason: null },
      { capability: "submit_turn", status: "available", reason: null },
      { capability: "stream_events", status: "available", reason: null },
      { capability: "approval_decision", status: "available", reason: null },
      { capability: "interrupt", status: "available", reason: null },
      { capability: "model_switch_next_turn", status: "available", reason: null },
      { capability: "attach_desktop_session", status: ownership === "attached_desktop" ? "available" : "available", reason: null },
      { capability: "cross_harness_handoff", status: "unavailable", reason: "handoff_requires_target_bridge_ready" },
    ];
    return {
      harnessInstanceId: this.harnessInstanceId,
      environmentId: this.environmentId,
      harnessKind: "codex",
      displayName: "Codex (app-server binding)",
      accountAlias: "codex-auth-json", // opaque alias; auth.json contents are never read
      sessionOwnership: ownership,
      bridgeStatus: "ready",
      capabilities,
      models,
    };
  }

  // ------------------------------------------------------------------
  // Notification wiring: map native stream onto M4/1 events
  // ------------------------------------------------------------------

  /** Wires native notifications onto the M4/1 event stream. Call once after start(). */
  enableEventMapping(): void {
    // Live notifications nest objects ({ thread: { id }, turn: { id } }); the
    // scripted stub emits flat ids. These readers accept both shapes.
    const threadIdOf = (params: any): string =>
      String(params?.threadId ?? params?.thread?.id ?? "");
    const turnIdOf = (params: any): string | null =>
      params?.turnId ?? params?.turn?.id ?? params?.item?.turnId ?? null;

    this.onNotification("thread/started", (params) => {
      const id = threadIdOf(params);
      if (id) this.appendEvent(id, {
        nativeThreadId: id, nativeTurnId: null,
        segmentId: this.segmentFor(id),
        eventKind: "native.thread_started",
        summary: "Native thread started.",
        recordedAt: this.options.now?.().toISOString() ?? new Date().toISOString(),
        completionId: null, decisionId: null,
      });
    });

    this.onNotification("turn/started", (params) => {
      const id = threadIdOf(params);
      if (!id) return;
      this.appendEvent(id, {
        nativeThreadId: id, nativeTurnId: turnIdOf(params),
        segmentId: this.segmentFor(id),
        eventKind: "turn_started",
        summary: "Turn started.",
        recordedAt: this.options.now?.().toISOString() ?? new Date().toISOString(),
        completionId: null, decisionId: null,
      });
    });

    this.onNotification("item/agentMessage/delta", (params) => {
      const id = threadIdOf(params);
      if (!id) return;
      const delta = String((params as any)?.delta ?? (params as any)?.text ?? "");
      this.appendEvent(id, {
        nativeThreadId: id, nativeTurnId: turnIdOf(params),
        segmentId: this.segmentFor(id),
        eventKind: "agent_message_delta",
        summary: delta,
        recordedAt: this.options.now?.().toISOString() ?? new Date().toISOString(),
        completionId: null, decisionId: null,
      });
    });

    this.onNotification("item/completed", (params) => {
      const id = threadIdOf(params);
      if (!id) return;
      const item = (params as any)?.item ?? {};
      this.appendEvent(id, {
        nativeThreadId: id, nativeTurnId: turnIdOf(params),
        segmentId: this.segmentFor(id),
        eventKind: `item_completed.${item.type ?? "unknown"}`,
        summary: String(item.text ?? item.summary ?? item.type ?? "item"),
        recordedAt: this.options.now?.().toISOString() ?? new Date().toISOString(),
        completionId: null, decisionId: null,
      });
    });

    this.onNotification("turn/completed", (params) => {
      const id = threadIdOf(params);
      if (!id) return;
      const turnId = turnIdOf(params);
      const completionId = `comp-${turnId ?? `${id}-unknown`}`;
      this.appendEvent(id, {
        nativeThreadId: id, nativeTurnId: turnId,
        segmentId: this.segmentFor(id),
        eventKind: "turn_completed",
        summary: "Turn completed.",
        recordedAt: this.options.now?.().toISOString() ?? new Date().toISOString(),
        completionId, decisionId: null,
      });
    });
  }
}

function classifyApproval(method: string): "exec_approval" | "apply_patch_approval" | "permissions" {
  if (method.includes("commandExecution")) return "exec_approval";
  if (method.includes("fileChange")) return "apply_patch_approval";
  return "permissions";
}

function throwMissingId(): never {
  throw new Error("thread/start returned no thread id");
}

/** Reads only non-secret config facts (version string) from config.toml if present; never auth.json. */
export function readCodexVersionProbe(configPath: string): string | null {
  try {
    const raw = readFileSync(configPath, "utf8");
    const match = raw.match(/BROWSER_USE_CODEX_APP_VERSION\s*=\s*"([^"]+)"/);
    return match ? match[1]! : null;
  } catch {
    return null;
  }
}
