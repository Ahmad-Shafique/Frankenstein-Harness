import os from "node:os";
import path from "node:path";
import { computeLinuxSafePipeName } from "./pipe-naming.mjs";

export const DEFAULT_PIPE_NAME = "FrankensteinHarness.Fixture";

/**
 * Resolve the default state directory on Linux (${XDG_DATA_HOME:-~/.local/share}/frankenstein-harness/fixture).
 */
export function getDefaultStateDirectory(env = process.env, homeDir = os.homedir()) {
  const xdgDataHome = env.XDG_DATA_HOME && env.XDG_DATA_HOME.trim().length > 0
    ? env.XDG_DATA_HOME
    : path.join(homeDir, ".local", "share");
  return path.join(xdgDataHome, "frankenstein-harness", "fixture");
}

/**
 * Parse CLI arguments with exact parity to src/Desktop/Program.cs:18-85.
 * @param {string[]} args
 * @param {{ defaultPipe?: string }} [options]
 */
export function parseCliArgs(args, { defaultPipe = DEFAULT_PIPE_NAME } = {}) {
  if (!Array.isArray(args)) {
    throw new TypeError("args must be an array of strings.");
  }

  // Filter out Chromium/Electron internal switches when launched via electron binary
  // only if callers pass them; unit tests pass raw argv directly.
  if (args.length === 3 && args[0] === "--smoke") {
    return {
      mode: "smoke",
      pipe: args[1],
      runId: args[2],
      exitCode: 0,
    };
  }

  if (args.length === 2 && args[0] === "--start-coordinator") {
    return {
      mode: "start-coordinator",
      stateDirectory: args[1],
      exitCode: 0,
    };
  }

  if (args.length === 0) {
    return {
      mode: "desktop",
      pipe: defaultPipe,
      demoMode: false,
      windowSmoke: false,
      exitCode: 0,
    };
  }

  const first = args[0];

  if (first === "--m4-host") {
    return {
      mode: "error",
      exitCode: 2,
      stderr: "--m4-host was retired. Use the M4 desktop workspace.",
    };
  }

  if (first === "--m4-desktop" || first === "--m4-desktop-demo") {
    const rest = args.slice(1);
    const windowSmoke = rest.includes("--smoke-handshake");
    const demoMode = first === "--m4-desktop-demo" || windowSmoke || rest.includes("--demo");
    const positional = rest.filter((arg) => arg !== "--demo" && arg !== "--smoke-handshake");

    if (positional.length > 1 || positional.some((arg) => arg.startsWith("--"))) {
      return {
        mode: "error",
        exitCode: 2,
        stderr: "Usage: Desktop.Linux [--m4-desktop [--demo] [--smoke-handshake] [pipe]] | --m4-desktop-demo [pipe]",
      };
    }

    return {
      mode: "desktop",
      pipe: positional[0] ?? defaultPipe,
      demoMode,
      windowSmoke,
      exitCode: 0,
    };
  }

  if (first.startsWith("--")) {
    return {
      mode: "error",
      exitCode: 2,
      stderr: `Unknown or retired Desktop switch: ${first}`,
    };
  }

  if (args.length === 1) {
    return {
      mode: "desktop",
      pipe: first,
      demoMode: false,
      windowSmoke: false,
      exitCode: 0,
    };
  }

  return {
    mode: "error",
    exitCode: 2,
    stderr: "Usage: Desktop.Linux [pipe]",
  };
}

/**
 * Compute the default pipe name for a Linux state directory.
 */
export function resolveDefaultLinuxPipe(env = process.env, homeDir = os.homedir()) {
  return computeLinuxSafePipeName(getDefaultStateDirectory(env, homeDir));
}
