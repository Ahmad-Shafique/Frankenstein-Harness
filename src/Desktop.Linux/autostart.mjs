import fs from "node:fs";
import os from "node:os";
import path from "node:path";

export const AUTOSTART_DESKTOP_FILENAME = "frankenstein-harness-coordinator.desktop";

/**
 * Quote a single argument for a freedesktop.org `.desktop` `Exec=` line.
 * Wraps in double quotes when needed and escapes `\`, `"`, `$`, `` ` ``, and `%` (`%%`).
 * @param {string} arg
 */
export function quoteDesktopExecArg(arg) {
  if (typeof arg !== "string") {
    throw new TypeError("Exec argument must be a string.");
  }
  const escapedPercent = arg.replace(/%/g, "%%");
  if (/^[A-Za-z0-9_./:=+-]+$/.test(escapedPercent)) {
    return escapedPercent;
  }
  const escaped = escapedPercent.replace(/([\\"`$])/g, "\\$1");
  return `"${escaped}"`;
}

/**
 * Resolve the XDG autostart `.desktop` file path.
 */
export function getAutostartDesktopPath({
  configHome = process.env.XDG_CONFIG_HOME,
  homeDir = os.homedir(),
} = {}) {
  const baseConfig = configHome && configHome.trim().length > 0
    ? configHome
    : path.join(homeDir, ".config");
  return path.join(baseConfig, "autostart", AUTOSTART_DESKTOP_FILENAME);
}

/**
 * Build the `Exec=` line for `--start-coordinator <stateDir>`.
 */
export function buildAutostartExecLine({ execPath, stateDir }) {
  if (!execPath || !stateDir) {
    throw new Error("Both execPath and stateDir are required.");
  }
  const resolvedExec = path.resolve(execPath);
  const resolvedState = path.resolve(stateDir).replace(/\/+$/, "") || "/";
  return `${quoteDesktopExecArg(resolvedExec)} --start-coordinator ${quoteDesktopExecArg(resolvedState)}`;
}

/**
 * Build the complete `.desktop` entry contents.
 */
export function buildAutostartDesktopEntry({ execPath, stateDir }) {
  const execLine = buildAutostartExecLine({ execPath, stateDir });
  return [
    "[Desktop Entry]",
    "Type=Application",
    "Version=1.0",
    "Name=Frankenstein Harness Coordinator",
    "Comment=Start the Frankenstein Harness Coordinator on sign-in",
    `Exec=${execLine}`,
    "Terminal=false",
    "X-GNOME-Autostart-enabled=true",
    "",
  ].join("\n");
}

function readExecLine(desktopContents) {
  const match = desktopContents.match(/^Exec=(.*)$/m);
  return match ? match[1].trim() : null;
}

/**
 * Manage XDG autostart `.desktop` entry (`enable`, `disable`, `status`).
 * Refuses to overwrite or delete a `.desktop` file pointing to another package or state dir.
 */
export function manageAutostart({
  action,
  execPath,
  stateDir,
  configHome = process.env.XDG_CONFIG_HOME,
  homeDir = os.homedir(),
}) {
  if (!["enable", "disable", "status"].includes(action)) {
    throw new Error(`Invalid sign-in action '${action}'. Expected enable, disable, or status.`);
  }

  const desktopPath = getAutostartDesktopPath({ configHome, homeDir });
  const expectedExec = buildAutostartExecLine({ execPath, stateDir });
  const exists = fs.existsSync(desktopPath);

  let matches = false;
  let foreign = false;
  if (exists) {
    const existingContents = fs.readFileSync(desktopPath, "utf8");
    const existingExec = readExecLine(existingContents);
    matches = existingExec === expectedExec;
    foreign = !matches;
  }

  if (action === "status") {
    return {
      enabled: exists && matches,
      foreign,
      path: desktopPath,
    };
  }

  if (exists && foreign) {
    throw new Error("The existing autostart entry points to another package or state directory.");
  }

  if (action === "enable") {
    fs.mkdirSync(path.dirname(desktopPath), { recursive: true });
    fs.writeFileSync(desktopPath, buildAutostartDesktopEntry({ execPath, stateDir }), "utf8");
    return {
      enabled: true,
      foreign: false,
      path: desktopPath,
    };
  }

  // action === "disable"
  if (exists && matches) {
    fs.unlinkSync(desktopPath);
  }
  return {
    enabled: false,
    foreign: false,
    path: desktopPath,
  };
}
