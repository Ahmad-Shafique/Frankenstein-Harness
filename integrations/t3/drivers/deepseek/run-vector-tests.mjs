import assert from "node:assert/strict";
import {
  createDeepSeekAcpAdapter,
  DEEPSEEK_ACP_BUSY_ERROR_MESSAGE,
  DEEPSEEK_ACP_PROFILE_ARGS,
  DEEPSEEK_PROVIDER_DRIVER_KIND,
  isDeepSeekAcpPromptInFlightFailure,
  mapDeepSeekAcpPromptFailure,
  makeDeepSeekAcpDriverBinding,
  makeDeepSeekAcpSettings,
} from "./deepseek-acp-driver.ts";

let passed = 0;
const failures = [];

async function check(name, run) {
  try {
    await run();
    passed += 1;
    console.log(`PASS ${name}`);
  } catch (error) {
    failures.push({ name, error });
    console.log(`FAIL ${name}: ${error.message}`);
  }
}

await check("selects the pinned local dsh ACP profile without registry installation", () => {
  const settings = makeDeepSeekAcpSettings();
  assert.deepEqual(settings, {
    source: "local",
    agentId: "",
    commandPath: "dsh",
    commandArgs: ["--profile", "acp"],
    distribution: "auto",
    customModels: [],
  });
  assert.equal(settings.source, "local");
});

await check("keeps executable and argv separate so shell metacharacters stay literal", () => {
  const settings = makeDeepSeekAcpSettings("/portable/DeepSeek Harness/dsh.exe");
  assert.equal(settings.commandPath, "/portable/DeepSeek Harness/dsh.exe");
  assert.deepEqual(settings.commandArgs, ["--profile", "acp"]);
  assert.equal(settings.commandArgs.some((arg) => arg.includes(";")), false);
});

await check("rejects an empty provider-instance ID before adapter creation", () => {
  assert.throws(() => makeDeepSeekAcpDriverBinding({ instanceId: " " }), /instanceId/);
});

await check("rejects an empty executable override", () => {
  assert.throws(() => makeDeepSeekAcpSettings("  "), /commandPath/);
});

await check("forwards each provider instance and local profile to the pinned ACP Registry driver", () => {
  const calls = [];
  const driver = {
    driverKind: DEEPSEEK_PROVIDER_DRIVER_KIND,
    create(input) {
      calls.push(input);
      return { runtime: "pinned-acp-registry", instanceId: input.instanceId };
    },
  };
  const adapter = createDeepSeekAcpAdapter(driver, {
    instanceId: "deepseek-workspace-A",
    commandPath: "/portable/tools/DeepSeek/dsh.exe",
    environment: { DSH_PROFILE: "workstation" },
  });
  assert.deepEqual(adapter, {
    runtime: "pinned-acp-registry",
    instanceId: "deepseek-workspace-A",
  });
  assert.equal(calls.length, 1);
  assert.equal(calls[0].instanceId, "deepseek-workspace-A");
  assert.deepEqual(calls[0].config.commandArgs, ["--profile", "acp"]);
  assert.equal(calls[0].config.commandPath, "/portable/tools/DeepSeek/dsh.exe");
  assert.equal(calls[0].config.source, "local");
  assert.equal(calls[0].enabled, true);
  assert.equal(calls[0].environment.DSH_PROFILE, "workstation");
});

await check("keeps settings isolated across two provider instances", () => {
  const a = makeDeepSeekAcpDriverBinding({ instanceId: "dsh-A" });
  const b = makeDeepSeekAcpDriverBinding({ instanceId: "dsh-B" });
  assert.notEqual(a.instanceId, b.instanceId);
  assert.notEqual(a, b);
  assert.notEqual(a.config, b.config);
  assert.equal(a.config.source, "local");
  assert.equal(b.config.source, "local");
});

await check("passes the user environment through without serializing credentials", () => {
  const environment = { API_TOKEN: "test-only-secret", PATH: "/portable/tools" };
  const binding = makeDeepSeekAcpDriverBinding({ instanceId: "dsh-redaction", environment });
  assert.equal(binding.environment, environment);
  assert.equal(JSON.stringify(binding.config).includes("test-only-secret"), false);
  assert.equal(Object.hasOwn(binding.config, "authMethodId"), false);
});

await check("refuses to route DeepSeek through a non-ACP provider driver", () => {
  assert.throws(
    () =>
      createDeepSeekAcpAdapter(
        { driverKind: "codex", create: () => ({}) },
        { instanceId: "dsh-wrong-driver" },
      ),
    /requires acpRegistry/,
  );
});

await check("maps only the observed ACP session/prompt busy error to M4/1 unavailable", () => {
  const error = {
    _tag: "AcpRequestError",
    code: -32602,
    method: "session/prompt",
    errorMessage: DEEPSEEK_ACP_BUSY_ERROR_MESSAGE,
  };
  const mapping = mapDeepSeekAcpPromptFailure(
    { commandId: "cmd-busy", receiptId: "receipt-busy", nativeThreadId: "session-native" },
    error,
  );

  assert.deepEqual(mapping, {
    contractVersion: "M4/1",
    commandId: "cmd-busy",
    receiptId: "receipt-busy",
    nativeThreadId: "session-native",
    nativeTurnId: null,
    outcome: "rejected_unavailable",
    deduplicated: false,
    effectApplied: false,
    reasonCode: "acp_session_prompt_in_flight",
    reasonDetail:
      "The native session already has a prompt in flight. Retry after that native turn settles.",
    retryCondition: "native_session_idle",
    automaticRetry: false,
  });
});

await check("recognizes T3's normalized provider failure and nested ACP cause", () => {
  const providerFailure = {
    class: "provider_error",
    code: "-32602",
    message: DEEPSEEK_ACP_BUSY_ERROR_MESSAGE,
    retryable: null,
  };
  const acpFailure = {
    _tag: "AcpRequestError",
    code: -32602,
    method: "session/prompt",
    errorMessage: DEEPSEEK_ACP_BUSY_ERROR_MESSAGE,
  };

  assert.equal(isDeepSeekAcpPromptInFlightFailure(providerFailure), true);
  assert.equal(isDeepSeekAcpPromptInFlightFailure({ cause: { cause: acpFailure } }), true);
});

await check("does not map other invalid-params errors or nearby text", () => {
  assert.equal(
    isDeepSeekAcpPromptInFlightFailure({
      _tag: "AcpRequestError",
      code: -32602,
      method: "session/new",
      errorMessage: DEEPSEEK_ACP_BUSY_ERROR_MESSAGE,
    }),
    false,
  );
  assert.equal(
    isDeepSeekAcpPromptInFlightFailure({
      class: "provider_error",
      code: "-32602",
      message: "Invalid params: model is unavailable",
    }),
    false,
  );
  assert.equal(
    mapDeepSeekAcpPromptFailure(
      { commandId: "cmd-other", receiptId: "receipt-other", nativeThreadId: "session-native" },
      { code: -32602, message: DEEPSEEK_ACP_BUSY_ERROR_MESSAGE },
    ),
    null,
  );
});

await check("busy mapping keeps raw provider text out and never requests an automatic resend", () => {
  const mapping = mapDeepSeekAcpPromptFailure(
    { commandId: "cmd-safe", receiptId: "receipt-safe", nativeThreadId: "session-safe" },
    {
      _tag: "AcpRequestError",
      code: -32602,
      method: "session/prompt",
      errorMessage: DEEPSEEK_ACP_BUSY_ERROR_MESSAGE,
      cause: new Error("credential-like provider detail"),
    },
  );
  assert.ok(mapping);
  assert.equal(mapping.automaticRetry, false);
  assert.equal(mapping.retryCondition, "native_session_idle");
  assert.equal(mapping.effectApplied, false);
  assert.equal(JSON.stringify(mapping).includes("credential-like"), false);
});

assert.deepEqual(DEEPSEEK_ACP_PROFILE_ARGS, ["--profile", "acp"]);
console.log(`\n${passed}/${passed + failures.length} D3 profile vectors passed`);
if (failures.length > 0) process.exitCode = 1;
