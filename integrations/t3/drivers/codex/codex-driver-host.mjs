#!/usr/bin/env node
import readline from "node:readline";
import { CodexDriver } from "./codex-driver.ts";
import { CodexOfflineStub } from "./codex-app-server-stub.ts";
import { resolveCodexExecutable } from "./codex-discovery.mjs";

const offlineRequested = process.argv.includes("--offline-stub");
let driver = null;
let initialized = null;
let stopping = false;
const localToNative = new Map();
const write = (value) => process.stdout.write(`${JSON.stringify(value)}\n`);

function unavailableReason(error) {
  if (/Codex executable not found/i.test(String(error?.message ?? error))) return "codex_binary_not_found";
  if (offlineRequested && process.env.FH_CODEX_OFFLINE_STUB !== "1") return "offline_stub_not_authorized";
  return "codex_runtime_unavailable";
}

async function initialize(environmentId) {
  if (offlineRequested && process.env.FH_CODEX_OFFLINE_STUB !== "1")
    throw new Error("offline_stub_not_authorized: --offline-stub requires FH_CODEX_OFFLINE_STUB=1");
  const offlineStub = offlineRequested ? new CodexOfflineStub({
    stateFile: process.env.FH_CODEX_STUB_STATE_FILE,
    rpcLogFile: process.env.FH_CODEX_STUB_RPC_LOG,
  }) : undefined;
  const codexExe = offlineStub ? "offline-test-transport" : await resolveCodexExecutable();
  driver = new CodexDriver({
    codexExe,
    environmentId,
    harnessInstanceId: "m4-codex-native",
    ...(offlineStub ? { offlineStub } : {}),
    onEvent: (event) => write({ type: "event", event }),
    onStderr: (line) => process.stderr.write(`codex app-server: ${line}\n`),
  });
  await driver.start();
  driver.enableApprovals();
  driver.enableEventMapping();
  const models = await driver.listModels();
  return {
    ok: true,
    offlineTestTransport: Boolean(offlineStub),
    nativeAppVersion: driver.nativeAppVersion,
    harnessInstanceId: driver.harnessInstanceId,
    models,
  };
}

async function dispatch(message) {
  const id = message?.id;
  const operation = message?.operation;
  if (typeof id !== "string" || typeof operation !== "string") return;
  try {
    if (operation === "init") {
      initialized ??= initialize(String(message.environmentId ?? "m4-local"));
      const result = await initialized;
      write({ id, ...result });
      return;
    }
    if (!driver || !initialized) throw new Error("codex_driver_not_initialized");
    await initialized;
    switch (operation) {
      case "list_models":
        write({ id, ok: true, models: await driver.listModels() });
        return;
      case "thread_start": {
        const binding = await driver.startThread(String(message.localThreadId), message.modelId, message.cwd);
        localToNative.set(binding.localThreadId, binding.nativeThreadId);
        write({ id, ok: true, nativeSessionId: binding.nativeThreadId, segmentId: binding.segmentId,
          effectiveModelId: binding.effectiveModelId });
        return;
      }
      case "thread_resume": {
        const localThreadId = String(message.localThreadId);
        const nativeSessionId = String(message.nativeSessionId);
        const binding = await driver.attachThread(localThreadId, nativeSessionId, "managed");
        localToNative.set(localThreadId, binding.nativeThreadId);
        write({ id, ok: true, nativeSessionId: binding.nativeThreadId, segmentId: binding.segmentId,
          effectiveModelId: binding.effectiveModelId });
        return;
      }
      case "turn_start": {
        const nativeSessionId = String(message.nativeSessionId);
        const receipt = await driver.submitTurn(nativeSessionId, String(message.commandId), String(message.prompt),
          typeof message.modelId === "string" ? message.modelId : undefined);
        write({ id, ok: true, nativeSessionId, nativeTurnId: receipt.nativeTurnId, receipt });
        return;
      }
      case "decision_resolve": {
        const decisionId = String(message.decisionId);
        const approval = driver.pendingApprovals.find((item) => item.decisionId === decisionId);
        if (!approval) throw Object.assign(new Error("pending_decision_not_found"), { reasonCode: "pending_decision_not_found" });
        driver.respondDecision(approval, message.approved === true ? "approved" : "denied");
        write({ id, ok: true, approved: message.approved === true, decisionId });
        return;
      }
      case "turn_interrupt": {
        const nativeSessionId = String(message.nativeSessionId);
        await driver.interrupt(nativeSessionId, typeof message.nativeTurnId === "string" ? message.nativeTurnId : undefined);
        write({ id, ok: true, nativeSessionId, nativeTurnId: message.nativeTurnId ?? null });
        return;
      }
      case "shutdown":
        stopping = true;
        await driver.stop();
        write({ id, ok: true });
        setTimeout(() => process.exit(0), 20);
        return;
      default:
        throw Object.assign(new Error(`unsupported_operation:${operation}`), { reasonCode: "unsupported_operation" });
    }
  } catch (error) {
    write({ id, ok: false, reasonCode: error?.reasonCode ?? unavailableReason(error),
      error: String(error?.message ?? error) });
  }
}

const input = readline.createInterface({ input: process.stdin, crlfDelay: Infinity });
input.on("line", (line) => {
  if (stopping) return;
  try { void dispatch(JSON.parse(line)); }
  catch (error) { process.stderr.write(`codex sidecar input error: ${String(error?.message ?? error)}\n`); }
});
input.on("close", () => {
  stopping = true;
  void driver?.stop().finally(() => process.exit(0));
});
