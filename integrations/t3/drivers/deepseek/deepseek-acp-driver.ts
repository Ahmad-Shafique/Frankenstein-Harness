/**
 * DeepSeek Harness binding for the pinned T3 ACP Registry adapter.
 *
 * The `dsh` ACP profile is a local ACP agent, so it is configured through
 * `AcpRegistryAdapterV2Driver` rather than a second protocol implementation.
 * T3 owns ACP session lifecycle, model discovery, event streaming, and resume.
 * DeepSeek's explicit busy rejection is mapped at the M4 boundary below; it is
 * never automatically resent.
 */

export const DEEPSEEK_PROVIDER_DRIVER_KIND = "acpRegistry";
export const DEEPSEEK_ACP_PROFILE_ARGS = Object.freeze(["--profile", "acp"]);
export const DEEPSEEK_ACP_BUSY_ERROR_MESSAGE =
  "Invalid params: a prompt is already in flight for this session";

const DEEPSEEK_ACP_BUSY_ERROR_CODE = -32602;
const DEEPSEEK_ACP_BUSY_ERROR_METHOD = "session/prompt";
const ACP_ERROR_CAUSE_WALK_LIMIT = 12;

export interface DeepSeekAcpBusyMappingContext {
  readonly commandId: string;
  readonly receiptId: string;
  readonly nativeThreadId: string;
}

/** M4/1 rejection plus the condition for a user initiated retry. */
export interface DeepSeekAcpBusyMapping {
  readonly contractVersion: "M4/1";
  readonly commandId: string;
  readonly receiptId: string;
  readonly nativeThreadId: string;
  readonly nativeTurnId: null;
  readonly outcome: "rejected_unavailable";
  readonly deduplicated: false;
  readonly effectApplied: false;
  readonly reasonCode: "acp_session_prompt_in_flight";
  readonly reasonDetail: string;
  readonly retryCondition: "native_session_idle";
  readonly automaticRetry: false;
}

/** Shape accepted by T3's AcpRegistryAdapterV2Driver.create. */
export interface AcpRegistryDriverLike<Input = unknown, Adapter = unknown> {
  readonly driverKind: string;
  create(input: Input): Adapter;
}

export interface DeepSeekAcpCreateInput<Environment = Record<string, string | undefined>> {
  /** Unique T3 provider-instance ID; T3 scopes ACP state to this instance. */
  readonly instanceId: string;
  /** Optional absolute `dsh` path; defaults to PATH resolution without a shell. */
  readonly commandPath?: string;
  /** Forwarded to T3's normal per-instance environment merger. */
  readonly environment?: Environment;
  readonly enabled?: boolean;
}

export interface DeepSeekAcpSettings {
  readonly source: "local";
  readonly agentId: "";
  readonly commandPath: string;
  readonly commandArgs: ReadonlyArray<string>;
  readonly distribution: "auto";
  readonly customModels: ReadonlyArray<never>;
}

export interface DeepSeekAcpDriverBinding<Environment = Record<string, string | undefined>> {
  readonly instanceId: string;
  readonly enabled: boolean;
  readonly config: DeepSeekAcpSettings;
  readonly environment: Environment;
}

function requireText(value: string, label: string): string {
  const normalized = value.trim();
  if (normalized.length === 0) throw new TypeError(`${label} must not be empty`);
  return normalized;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null;
}

function isDeepSeekBusyAcpFailure(value: Record<string, unknown>): boolean {
  if (
    value._tag === "AcpRequestError" &&
    value.code === DEEPSEEK_ACP_BUSY_ERROR_CODE &&
    value.method === DEEPSEEK_ACP_BUSY_ERROR_METHOD &&
    value.errorMessage === DEEPSEEK_ACP_BUSY_ERROR_MESSAGE
  ) {
    return true;
  }

  // T3's pinned AcpRegistryAdapterV2Driver normalizes AcpRequestError into a
  // ProviderFailure with these fields. Require the complete observed shape so
  // other invalid-params errors (for example, model selection) do not match.
  return (
    value.class === "provider_error" &&
    (value.code === String(DEEPSEEK_ACP_BUSY_ERROR_CODE) ||
      value.code === DEEPSEEK_ACP_BUSY_ERROR_CODE) &&
    value.message === DEEPSEEK_ACP_BUSY_ERROR_MESSAGE
  );
}

/** Match only the observed DSH busy response, including T3's normalized error. */
export function isDeepSeekAcpPromptInFlightFailure(error: unknown): boolean {
  const seen = new Set<unknown>();
  let current: unknown = error;

  for (let depth = 0; depth < ACP_ERROR_CAUSE_WALK_LIMIT; depth += 1) {
    if (!isRecord(current) || seen.has(current)) return false;
    seen.add(current);
    if (isDeepSeekBusyAcpFailure(current)) return true;
    current = current.cause;
  }

  return false;
}

/**
 * Convert DSH's explicit busy rejection to the M4/1 retryable-unavailable
 * result. It records no native effect and gives the caller no resend action;
 * retry is safe only after the already-running native turn settles.
 */
export function mapDeepSeekAcpPromptFailure(
  context: DeepSeekAcpBusyMappingContext,
  error: unknown,
): DeepSeekAcpBusyMapping | null {
  if (!isDeepSeekAcpPromptInFlightFailure(error)) return null;

  const commandId = requireText(context.commandId, "commandId");
  const receiptId = requireText(context.receiptId, "receiptId");
  const nativeThreadId = requireText(context.nativeThreadId, "nativeThreadId");

  return Object.freeze({
    contractVersion: "M4/1",
    commandId,
    receiptId,
    nativeThreadId,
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
}

/** Build the local `dsh --profile acp` settings accepted by the pinned T3 registry. */
export function makeDeepSeekAcpSettings(commandPath = "dsh"): DeepSeekAcpSettings {
  return Object.freeze({
    source: "local",
    agentId: "",
    commandPath: requireText(commandPath, "commandPath"),
    commandArgs: DEEPSEEK_ACP_PROFILE_ARGS,
    distribution: "auto",
    customModels: Object.freeze([]),
  });
}

/**
 * Bind a DeepSeek provider instance to the existing T3 ACP Registry driver.
 * No shell command is assembled here; T3 resolves and spawns the executable
 * with `commandArgs` as an argv array. Account credentials stay in DSH's own
 * profile and are never copied into provider settings.
 */
export function makeDeepSeekAcpDriverBinding<Environment = Record<string, string | undefined>>(
  input: DeepSeekAcpCreateInput<Environment>,
): DeepSeekAcpDriverBinding<Environment> {
  const instanceId = requireText(input.instanceId, "instanceId");
  return Object.freeze({
    instanceId,
    enabled: input.enabled ?? true,
    config: makeDeepSeekAcpSettings(input.commandPath),
    environment: input.environment ?? ({} as Environment),
  });
}

/**
 * Create the binding using the pinned T3 ACP Registry driver. The driver owns
 * initialize, session creation/load, prompt event streaming, model options,
 * and native resume. DSH's explicit busy error is mapped by the M4 caller with
 * `mapDeepSeekAcpPromptFailure`; it is not automatically resent here.
 */
export function createDeepSeekAcpAdapter<
  Environment = Record<string, string | undefined>,
  Adapter = unknown,
>(
  driver: AcpRegistryDriverLike<DeepSeekAcpDriverBinding<Environment>, Adapter>,
  input: DeepSeekAcpCreateInput<Environment>,
): Adapter {
  if (driver.driverKind !== DEEPSEEK_PROVIDER_DRIVER_KIND) {
    throw new TypeError(
      `DeepSeek ACP requires ${DEEPSEEK_PROVIDER_DRIVER_KIND}; received ${driver.driverKind}`,
    );
  }

  const binding = makeDeepSeekAcpDriverBinding(input);
  return driver.create(binding);
}
