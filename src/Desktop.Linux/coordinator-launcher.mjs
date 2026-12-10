import { spawn, spawnSync } from "node:child_process";
import fs from "node:fs";
import net from "node:net";
import os from "node:os";
import path from "node:path";
import { computeLinuxSafePipeName, getLinuxSocketPath } from "./pipe-naming.mjs";

const STARTUP_TIMEOUT_MS = 15_000;
const POLL_INTERVAL_MS = 100;

/**
 * Resolve a .NET binary matching global.json if dotnet is not on PATH.
 */
export function resolveDotnetBin(env = process.env, homeDir = os.homedir()) {
  const candidates = [];
  if (env.DOTNET) candidates.push(env.DOTNET);
  if (homeDir) candidates.push(path.join(homeDir, ".dotnet", "dotnet"));
  candidates.push("dotnet");

  for (const candidate of candidates) {
    if (candidate === "dotnet" || (fs.existsSync(candidate) && fs.statSync(candidate).isFile())) {
      return candidate;
    }
  }
  return "dotnet";
}

/**
 * Locate packaged Coordinator binary or fall back to repo `src/Coordinator/Coordinator.csproj`.
 */
export function resolveCoordinatorLaunch({ baseDir, repoRoot }) {
  const packagedCandidates = [
    path.resolve(baseDir, "..", "coordinator", "Coordinator"),
    path.resolve(baseDir, "coordinator", "Coordinator"),
  ];
  for (const candidate of packagedCandidates) {
    if (fs.existsSync(candidate)) {
      return { command: candidate, argsPrefix: [], cwd: path.dirname(candidate) };
    }
  }

  const csproj = path.resolve(repoRoot, "src", "Coordinator", "Coordinator.csproj");
  if (fs.existsSync(csproj)) {
    return {
      command: resolveDotnetBin(),
      argsPrefix: ["run", "--project", csproj, "--no-build", "--"],
      cwd: repoRoot,
    };
  }

  return null;
}

/**
 * Locate packaged LinuxHost binary or fall back to repo `src/LinuxHost/LinuxHost.csproj`.
 */
export function resolveLinuxHostLaunch({ baseDir, repoRoot }) {
  const packagedCandidates = [
    path.resolve(baseDir, "..", "linux-host", "LinuxHost"),
    path.resolve(baseDir, "linux-host", "LinuxHost"),
  ];
  for (const candidate of packagedCandidates) {
    if (fs.existsSync(candidate)) {
      return { command: candidate, argsPrefix: [], cwd: path.dirname(candidate) };
    }
  }

  const csproj = path.resolve(repoRoot, "src", "LinuxHost", "LinuxHost.csproj");
  if (fs.existsSync(csproj)) {
    return {
      command: resolveDotnetBin(),
      argsPrefix: ["run", "--project", csproj, "--no-build", "--"],
      cwd: repoRoot,
    };
  }

  return null;
}

/**
 * Locate `integrations/t3/desktop-ui` either in packaged layout or repo layout.
 */
export function resolveUiDirectory({ baseDir, repoRoot }) {
  const candidates = [
    path.resolve(baseDir, "integrations", "t3", "desktop-ui"),
    path.resolve(baseDir, "..", "integrations", "t3", "desktop-ui"),
    path.resolve(repoRoot, "integrations", "t3", "desktop-ui"),
  ];
  for (const candidate of candidates) {
    if (fs.existsSync(path.join(candidate, "index.html"))) {
      return candidate;
    }
  }
  throw new Error(`Bundled desktop UI was not found (checked: ${candidates.join(", ")}).`);
}

/**
 * Check whether `coordinator.lock` is currently held via flock.
 */
export function isCoordinatorLockHeld(lockPath) {
  if (!fs.existsSync(lockPath)) {
    return false;
  }
  const probe = spawnSync("flock", ["-n", lockPath, "true"], { stdio: "ignore" });
  if (probe.error) {
    return false;
  }
  return probe.status !== 0;
}

function probeUnixSocket(socketPath, timeoutMs = 500) {
  return new Promise((resolve) => {
    const socket = net.connect(socketPath);
    const timer = setTimeout(() => {
      socket.destroy();
      resolve(false);
    }, timeoutMs);
    socket.once("connect", () => {
      clearTimeout(timer);
      socket.destroy();
      resolve(true);
    });
    socket.once("error", () => {
      clearTimeout(timer);
      socket.destroy();
      resolve(false);
    });
  });
}

function appendStartupError(stateDirectory, reason) {
  try {
    fs.mkdirSync(stateDirectory, { recursive: true });
    fs.appendFileSync(
      path.join(stateDirectory, "startup-error.log"),
      `${new Date().toISOString()} Packaged coordinator startup failed (${reason}).\n`,
      "utf8",
    );
  } catch {
    // Ignore secondary logging failure.
  }
}

/**
 * Start Coordinator for `--start-coordinator <stateDir>` matching src/Desktop/Program.cs:96-181.
 * Returns exit code 0 on readiness or 1 on failure.
 */
export async function startCoordinatorForSignIn(requestedStateDirectory, {
  baseDir,
  repoRoot,
  timeoutMs = STARTUP_TIMEOUT_MS,
} = {}) {
  const stateDirectory = path.resolve(requestedStateDirectory);
  let child = null;

  try {
    fs.mkdirSync(stateDirectory, { recursive: true });
    const pipeName = computeLinuxSafePipeName(stateDirectory);
    const socketPath = getLinuxSocketPath(pipeName);
    const launch = resolveCoordinatorLaunch({ baseDir, repoRoot });
    if (!launch) {
      appendStartupError(stateDirectory, "MissingPackageFile");
      return 1;
    }

    const lockPath = path.join(stateDirectory, "coordinator.lock");
    const alreadyRunning = isCoordinatorLockHeld(lockPath);

    if (!alreadyRunning) {
      child = spawn(launch.command, [...launch.argsPrefix, "serve", stateDirectory, pipeName], {
        cwd: launch.cwd,
        detached: true,
        stdio: "ignore",
      });
      child.unref();
    }

    const deadline = Date.now() + timeoutMs;
    while (Date.now() < deadline) {
      if (await probeUnixSocket(socketPath, 500)) {
        return 0;
      }
      await new Promise((r) => setTimeout(r, POLL_INTERVAL_MS));
    }

    if (child && child.exitCode === null) {
      try {
        process.kill(-child.pid, "SIGKILL");
      } catch {
        try { child.kill("SIGKILL"); } catch {}
      }
    }
    appendStartupError(stateDirectory, "StartupTimeout");
    return 1;
  } catch (error) {
    appendStartupError(stateDirectory, error?.name || "StartupError");
    return 1;
  }
}
