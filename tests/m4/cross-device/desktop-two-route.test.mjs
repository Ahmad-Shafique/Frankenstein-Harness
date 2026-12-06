import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { CodexDriver } from "../../../integrations/t3/drivers/codex/codex-driver.ts";
import {
  createDeepSeekAcpAdapter,
  DEEPSEEK_ACP_BUSY_ERROR_MESSAGE,
  DEEPSEEK_PROVIDER_DRIVER_KIND,
  mapDeepSeekAcpPromptFailure,
} from "../../../integrations/t3/drivers/deepseek/deepseek-acp-driver.ts";

const fixture = JSON.parse(await readFile(new URL("./desktop-two-route.fixture.json", import.meta.url), "utf8"));
const codexRoute = fixture.routes.codex;
const deepseekRoute = fixture.routes.deepseek;
const checks = [];

function check(name, condition) {
  assert.ok(condition, name);
  checks.push(name);
  console.log(`PASS ${name}`);
}

class SharedNativeCodexState {
  threads = new Map();
  nextTurn = 0;
}

/** Controlled JSON-RPC transport with the same hooks CodexDriver expects from its offline stub. */
class ControlledCodexWire {
  constructor(state) {
    this.state = state;
    this.client = null;
    this.nextThread = 0;
    this.pendingTurnStarts = [];
    this.turnStartCalls = [];
    this.resumeCalls = [];
    this.models = [
      { modelId: "codex-standard", displayName: "Codex Standard", availability: "available", unavailableReason: null,
        isDefault: true, supportsNextTurnSwitch: true, requiresFreshSession: false },
    ];
  }

  attachClient(handle) { this.client = handle; }
  start() {}
  stop() {}
  nextThreadId() { this.nextThread += 1; return `native-codex-created-${this.nextThread}`; }

  feedClientLine(line) {
    const request = JSON.parse(line);
    if (request.method === "model/list") {
      this.reply(request.id, { models: this.models.map((model) => ({ id: model.modelId, displayName: model.displayName })) });
      return;
    }
    if (request.method === "thread/start") {
      const nativeThreadId = codexRoute.nativeSessionId;
      this.state.threads.set(nativeThreadId, { modelId: request.params?.model ?? "codex-standard", turns: [] });
      this.reply(request.id, { threadId: nativeThreadId, model: request.params?.model ?? "codex-standard" });
      return;
    }
    if (request.method === "thread/resume") {
      const nativeThreadId = String(request.params?.threadId ?? "");
      this.resumeCalls.push(nativeThreadId);
      const thread = this.state.threads.get(nativeThreadId);
      this.reply(request.id, {
        threadId: nativeThreadId,
        model: thread?.modelId ?? "codex-standard",
        items: (thread?.turns ?? []).map((turn) => ({
          type: "user_message", turnId: turn.turnId, text: turn.prompt,
        })),
      });
      return;
    }
    if (request.method === "turn/start") {
      const nativeThreadId = String(request.params?.threadId ?? "");
      const prompt = (request.params?.input ?? []).map((part) => part?.text ?? "").join("");
      const pending = { id: request.id, nativeThreadId, prompt };
      this.pendingTurnStarts.push(pending);
      this.turnStartCalls.push({ nativeThreadId, prompt });
      return;
    }
    if (request.method === "turn/interrupt") {
      this.reply(request.id, { threadId: request.params?.threadId, interrupted: true });
      return;
    }
    throw new Error(`Unexpected Codex fixture RPC: ${request.method}`);
  }

  notify(method, params) {
    this.client?.send(JSON.stringify({ jsonrpc: "2.0", method, params }) + "\n");
  }

  reply(id, result) {
    this.client?.send(JSON.stringify({ jsonrpc: "2.0", id, result }) + "\n");
  }

  completeTurn(pending, { turnId, deltas }) {
    const thread = this.state.threads.get(pending.nativeThreadId);
    assert.ok(thread, "native Codex thread exists");
    thread.turns.push({ turnId, prompt: pending.prompt, output: deltas.join("") });
    this.notify("turn/started", { threadId: pending.nativeThreadId, turnId });
    for (const delta of deltas) {
      this.notify("item/agentMessage/delta", { threadId: pending.nativeThreadId, turnId, delta });
    }
    this.notify("item/completed", {
      threadId: pending.nativeThreadId, turnId,
      item: { type: "agent_message", text: deltas.join("") },
    });
    this.notify("turn/completed", { threadId: pending.nativeThreadId, turnId });
    this.reply(pending.id, { threadId: pending.nativeThreadId, turnId });
  }
}

/** T3 ACP-shaped fixture adapter. D3 binding and busy mapping are real; provider I/O is simulated. */
class ScriptedAcpSession {
  constructor(binding) {
    this.binding = binding;
    this.sessionId = deepseekRoute.nativeSessionId;
    this.activePrompt = null;
    this.promptAttempts = 0;
    this.acceptedPrompts = [];
    this.events = [];
    this.configOptions = [{
      id: "model",
      name: "Model",
      type: "select",
      currentValue: "deepseek-v4-flash",
      options: [{ value: "deepseek-v4-flash", name: "DeepSeek V4 Flash" }],
    }];
  }

  async initialize() {
    return { protocolVersion: 1, agentInfo: { name: "scripted-dsh-fixture", version: "offline" } };
  }

  async newSession() {
    return { sessionId: this.sessionId, configOptions: this.configOptions };
  }

  prompt(text) {
    this.promptAttempts += 1;
    if (this.activePrompt) {
      const cause = {
        _tag: "AcpRequestError",
        code: -32602,
        method: "session/prompt",
        errorMessage: DEEPSEEK_ACP_BUSY_ERROR_MESSAGE,
      };
      const error = {
        class: "provider_error",
        code: "-32602",
        message: DEEPSEEK_ACP_BUSY_ERROR_MESSAGE,
        cause,
      };
      return Promise.reject(error);
    }

    this.acceptedPrompts.push(text);
    return new Promise((resolve) => {
      this.activePrompt = { text, resolve };
    });
  }

  emitUpdate(update) {
    const event = { sessionId: this.sessionId, ...update };
    this.events.push(event);
    return event;
  }

  completePrompt(stopReason = "end_turn") {
    assert.ok(this.activePrompt, "DeepSeek prompt is active before completion");
    const prompt = this.activePrompt;
    this.activePrompt = null;
    prompt.resolve({ sessionId: this.sessionId, stopReason });
  }

  async resume(sessionId) {
    assert.equal(sessionId, this.sessionId, "DeepSeek resume uses the original native session ID");
    return { sessionId: this.sessionId, events: [...this.events] };
  }
}

// Bind both route adapters with the same host account and separate provider instances/profiles.
const codexState = new SharedNativeCodexState();
const codexWire = new ControlledCodexWire(codexState);
const codex = new CodexDriver({
  codexExe: "fixture-codex",
  environmentId: codexRoute.environmentId,
  harnessInstanceId: codexRoute.harnessInstanceId,
  offlineStub: codexWire,
  now: () => new Date("2026-12-06T00:00:00.000Z"),
});
await codex.start();
codex.enableEventMapping();
const codexModels = await codex.listModels();
const codexBinding = await codex.startThread(codexRoute.localThreadId, codexModels[0].modelId);
assert.equal(codexBinding.nativeThreadId, codexRoute.nativeSessionId);

const dshSession = new ScriptedAcpSession({
  instanceId: deepseekRoute.harnessInstanceId,
  config: { commandPath: "dsh", commandArgs: ["--profile", "acp"] },
  environment: {},
});
const registryDriver = {
  driverKind: DEEPSEEK_PROVIDER_DRIVER_KIND,
  create(binding) {
    assert.equal(binding.instanceId, deepseekRoute.harnessInstanceId);
    assert.equal(binding.config.commandPath, "dsh");
    assert.deepEqual(binding.config.commandArgs, ["--profile", "acp"]);
    assert.equal(binding.environment?.DEEPSEEK_API_KEY, undefined);
    return dshSession;
  },
};
const dsh = createDeepSeekAcpAdapter(registryDriver, {
  instanceId: deepseekRoute.harnessInstanceId,
  commandPath: "dsh",
  environment: {},
});
const dshInitialize = await dsh.initialize();
const dshSessionInfo = await dsh.newSession();

check("Codex and DeepSeek bind distinct native sessions and provider instances", codexBinding.nativeThreadId !== dshSessionInfo.sessionId &&
  codexBinding.harnessInstanceId !== deepseekRoute.harnessInstanceId &&
  codexBinding.environmentId === deepseekRoute.environmentId);
check("DeepSeek ACP initialize and model configOptions are available through the offline binding", dshInitialize.protocolVersion === 1 &&
  dshSessionInfo.sessionId === deepseekRoute.nativeSessionId &&
  dshSessionInfo.configOptions.some((option) => option.options?.some((model) => model.value === "deepseek-v4-flash")));

// Submit both independent native turns before either one settles.
const codexTurnPromise = codex.submitTurn(codexBinding.nativeThreadId, codexRoute.commandId, codexRoute.prompt);
const codexPending = codexWire.pendingTurnStarts[0];
assert.ok(codexPending, "Codex turn is pending at the native wire");
const dshPromptPromise = dsh.prompt(deepseekRoute.prompt);
assert.ok(dshSession.activePrompt, "DeepSeek prompt is active while Codex is active");
const activeRouteCount = Number(Boolean(codexPending)) + Number(Boolean(dshSession.activePrompt));
check("two different route streams are concurrently active", activeRouteCount === fixture.expectations.activeRouteCount &&
  codex.streamEvents(codexBinding.nativeThreadId, 0).some((event) => event.eventKind === "turn_submitted") &&
  dshSession.acceptedPrompts.length === fixture.expectations.deepseekAcceptedSends);

// Interleave one partial from each live-shaped offline stream before either completes.
codexWire.notify("turn/started", { threadId: codexBinding.nativeThreadId, turnId: codexRoute.nativeTurnId });
codexWire.notify("item/agentMessage/delta", {
  threadId: codexBinding.nativeThreadId, turnId: codexRoute.nativeTurnId, delta: "Codex streamed review-ready output. ",
});
const dshPartial = dsh.emitUpdate({ type: "agent_message_delta", text: "DeepSeek streamed while Codex remained active. " });
check("interleaved stream deltas remain attributed to their original native sessions", codex.streamEvents(codexBinding.nativeThreadId, 0)
  .some((event) => event.eventKind === "agent_message_delta" && event.nativeThreadId === codexRoute.nativeSessionId) &&
  dshPartial.sessionId === deepseekRoute.nativeSessionId);

// A DSH same-session busy response is mapped to a user retry condition; it is never resent.
let busyError;
try {
  await dsh.prompt("duplicate while first prompt is active");
} catch (error) {
  busyError = error;
}
assert.ok(busyError, "the active DeepSeek session rejects an overlapping prompt");
const busyMapping = mapDeepSeekAcpPromptFailure({
  commandId: "cmd-dsh-busy-retry-01",
  receiptId: "receipt-dsh-busy-01",
  nativeThreadId: dshSessionInfo.sessionId,
}, busyError);
check("DeepSeek busy mapping forbids an automatic duplicate send", busyMapping?.outcome === "rejected_unavailable" &&
  busyMapping.retryCondition === fixture.expectations.deepseekBusyRetryCondition &&
  busyMapping.automaticRetry === fixture.expectations.deepseekBusyAutomaticRetry &&
  busyMapping.effectApplied === false &&
  dshSession.acceptedPrompts.length === fixture.expectations.deepseekAcceptedSends);

const decisionEvent = dsh.emitUpdate({
  type: "approval_requested",
  decisionId: deepseekRoute.decisionId,
  summary: "Approve the DeepSeek release step?",
});
check("the pending decision belongs to the DeepSeek recipient while Codex is still running", decisionEvent.decisionId === fixture.expectations.deepseekDecisionId &&
  codexWire.pendingTurnStarts.length === 1 && dshSession.activePrompt !== null);

codexWire.completeTurn(codexPending, {
  turnId: codexRoute.nativeTurnId,
  deltas: ["Codex streamed review-ready output. ", "Final result ready."],
});
dshSession.completePrompt("end_turn");
const [codexReceipt, dshResult] = await Promise.all([codexTurnPromise, dshPromptPromise]);
check("Codex review result and DeepSeek approval event complete without route crossing", codexReceipt.outcome === "applied" &&
  codexReceipt.nativeThreadId === codexRoute.nativeSessionId &&
  dshResult.stopReason === "end_turn" && dshSession.events.some((event) => event.decisionId === deepseekRoute.decisionId));

// Model a host receipt persisted while the client disconnects before observing its acknowledgement.
// Resume the same native session on a fresh driver instance; matching history reconciles the pending command.
await codex.stop();
const resumedWire = new ControlledCodexWire(codexState);
const resumedCodex = new CodexDriver({
  codexExe: "fixture-codex",
  environmentId: codexRoute.environmentId,
  harnessInstanceId: codexRoute.harnessInstanceId,
  offlineStub: resumedWire,
  now: () => new Date("2026-12-06T00:01:00.000Z"),
});
await resumedCodex.start();
resumedCodex.enableEventMapping();
const resumedBinding = await resumedCodex.attachThread(codexRoute.localThreadId, codexRoute.nativeSessionId, "managed");
const resumedHistory = resumedCodex.streamEvents(codexRoute.nativeSessionId, 0);
const recoveredPrompt = resumedHistory.find((event) => event.summary === codexRoute.prompt);
check("reconnect resumes the original Codex thread and reconciles accepted native delivery", resumedBinding.nativeThreadId === codexBinding.nativeThreadId &&
  resumedBinding.localThreadId === codexRoute.localThreadId &&
  resumedBinding.harnessInstanceId === codexRoute.harnessInstanceId &&
  resumedWire.resumeCalls.length === 1 && recoveredPrompt?.nativeThreadId === codexRoute.nativeSessionId);
check("uncertain Codex delivery does not trigger a second native send", codexWire.turnStartCalls.length + resumedWire.turnStartCalls.length ===
  fixture.expectations.codexAcceptedSends && codexReceipt.commandId === codexRoute.commandId);

const dshResumed = await dsh.resume(deepseekRoute.nativeSessionId);
check("DeepSeek reconnect keeps the original ACP session and decision event", dshResumed.sessionId === deepseekRoute.nativeSessionId &&
  dshResumed.events.some((event) => event.decisionId === deepseekRoute.decisionId));

await resumedCodex.stop();
console.log(`\n${checks.length}/${checks.length} E1/01 offline driver checks passed`);
