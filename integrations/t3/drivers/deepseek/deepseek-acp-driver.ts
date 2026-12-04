/**
 * DeepSeek Harness binding for the pinned T3 ACP Registry adapter.
 *
 * The `dsh` ACP profile is a local ACP agent, so it is configured through
 * `AcpRegistryAdapterV2Driver` rather than a second protocol implementation.
 * ACP session lifecycle, model discovery, resume, and busy-session handling
 * remain owned by T3's `makeAcpRegistryAdapterV2` / `makeAcpAdapterV2` path.
 */

export const DEEPSEEK_PROVIDER_DRIVER_KIND = "acpRegistry";
export const DEEPSEEK_ACP_PROFILE_ARGS = Object.freeze(["--profile", "acp"]);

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
 * initialize/session/new/session/load/prompt, model options, and its busy queue.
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
