import crypto from "node:crypto";
import os from "node:os";
import path from "node:path";

/** Linux sun_path limit (108 bytes including NUL terminator => 107 chars max). */
export const SUN_PATH_MAX_BYTES = 107;
export const DEFAULT_LINUX_SOCKET_PREFIX = "CoreFxPipe_";

/**
 * Normalize a path matching Harness.M4Bridge.PipeNaming.NormalizePath.
 * @param {string} targetPath
 * @param {{ caseInsensitive?: boolean }} [options]
 */
export function normalizePipeStatePath(targetPath, { caseInsensitive = false } = {}) {
  if (typeof targetPath !== "string" || targetPath.trim().length === 0) {
    throw new Error("stateDirectory must be a non-empty string.");
  }
  const fullPath = path.resolve(targetPath);
  const parsed = path.parse(fullPath);
  let trimmed = fullPath.replace(/[\\/]+$/, "");
  if (trimmed.length === 0) {
    trimmed = parsed.root || "/";
  }
  return caseInsensitive ? trimmed.toUpperCase() : trimmed;
}

/**
 * Compute the Linux-safe pipe name (`fh-<16hex>`) matching Harness.M4Bridge.PipeNaming.ComputeLinuxSafeName.
 * @param {string} stateDirectory
 */
export function computeLinuxSafePipeName(stateDirectory) {
  const normalized = normalizePipeStatePath(stateDirectory, { caseInsensitive: false });
  const hash = crypto.createHash("sha256").update(normalized, "utf8").digest("hex").toLowerCase();
  return `fh-${hash.slice(0, 16)}`;
}

/**
 * Compute the legacy Windows pipe name (`FrankensteinHarness.Fixture.<64HEX>`).
 * @param {string} stateDirectory
 */
export function computeLegacyWindowsPipeName(stateDirectory) {
  const normalized = normalizePipeStatePath(stateDirectory, { caseInsensitive: true });
  const hash = crypto.createHash("sha256").update(normalized, "utf8").digest("hex").toUpperCase();
  return `FrankensteinHarness.Fixture.${hash}`;
}

/**
 * Compute the Unix domain socket path used by .NET NamedPipeServerStream on Linux.
 * @param {string} pipeName
 * @param {string} [tmpDir]
 */
export function getLinuxSocketPath(pipeName, tmpDir = os.tmpdir()) {
  if (typeof pipeName !== "string" || pipeName.trim().length === 0) {
    throw new Error("pipeName must be a non-empty string.");
  }
  return path.join(tmpDir, `${DEFAULT_LINUX_SOCKET_PREFIX}${pipeName}`);
}

/**
 * Verify a Unix socket path fits within Linux's 107-byte sun_path limit.
 * @param {string} socketPath
 */
export function fitsSunPathLimit(socketPath) {
  return Buffer.byteLength(socketPath, "utf8") <= SUN_PATH_MAX_BYTES;
}
