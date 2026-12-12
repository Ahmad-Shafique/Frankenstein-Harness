import { spawn, spawnSync } from "node:child_process";
import { randomUUID } from "node:crypto";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { parseCliArgs, resolveDefaultLinuxPipe } from "./cli.mjs";
import {
  resolveCoordinatorLaunch,
  resolveLinuxHostLaunch,
  resolveUiDirectory,
  startCoordinatorForSignIn,
} from "./coordinator-launcher.mjs";
import { handleWindowOpen, isAllowedNavigation } from "./navigation.mjs";
import { createAssistanceStop, createTrayState } from "./tray.mjs";

export { createAssistanceStop };

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const REPO_ROOT = path.resolve(__dirname, "..", "..");

/** Matches the Coordinator's cap on skill Markdown (UtilityCommands.cs, planning "skill"). */
export const SKILL_MARKDOWN_MAX_BYTES = 65536;

/**
 * Read a Markdown skill as UTF-8 and return the shape planning.js expects: { name, markdown }.
 * Oversized, unreadable or non-UTF-8 files reject; nothing is truncated.
 */
export async function readMarkdownSkill(filePath) {
  const name = path.basename(filePath);
  let bytes;
  try {
    const handle = await fs.promises.open(filePath, "r");
    try {
      const { size } = await handle.stat();
      if (size > SKILL_MARKDOWN_MAX_BYTES) {
        throw new RangeError(`Markdown skill ${name} is ${size} bytes; the limit is 64 KiB (${SKILL_MARKDOWN_MAX_BYTES} bytes).`);
      }
      // Read one byte past the cap so a file that grew after stat() is still rejected.
      const buffer = Buffer.alloc(SKILL_MARKDOWN_MAX_BYTES + 1);
      const { bytesRead } = await handle.read(buffer, 0, buffer.length, 0);
      if (bytesRead > SKILL_MARKDOWN_MAX_BYTES) {
        throw new RangeError(`Markdown skill ${name} exceeds the 64 KiB (${SKILL_MARKDOWN_MAX_BYTES} bytes) limit.`);
      }
      bytes = buffer.subarray(0, bytesRead);
    } finally {
      await handle.close();
    }
  } catch (error) {
    if (error instanceof RangeError) throw error;
    throw new Error(`Could not read Markdown skill ${name}: ${error?.code || error?.message || error}`);
  }
  try {
    return { name, markdown: new TextDecoder("utf-8", { fatal: true }).decode(bytes) };
  } catch {
    throw new Error(`Could not read Markdown skill ${name}: the file is not valid UTF-8.`);
  }
}

/** Run the open dialog and return { name, markdown }, or null when the user cancels. */
export async function pickMarkdownSkill(showOpenDialog) {
  const result = await showOpenDialog();
  if (!result || result.canceled || !Array.isArray(result.filePaths) || result.filePaths.length === 0) {
    return null;
  }
  return readMarkdownSkill(result.filePaths[0]);
}

/**
 * Window-smoke verdict for a bridge frame: 0 for a coordinator-backed hello-ack, 1 for any other
 * hello-ack (for example a local-binding echo), null when the frame is not a hello-ack.
 */
export function smokeHandshakeExitCode(frame) {
  if (!frame || typeof frame !== "object" || frame.type !== "hello-ack") return null;
  return frame.echoMode === "coordinator" ? 0 : 1;
}

/**
 * `--smoke <pipe> <runId>`: ask the Coordinator for /status with a fresh GUID command id and
 * exit 0 only when the active run id matches (parity with src/Desktop/Program.cs).
 */
export function runSmoke({ pipe, runId, launch, spawnSyncImpl = spawnSync }) {
  if (!launch) return 3;
  const res = spawnSyncImpl(launch.command, [...launch.argsPrefix, "send", pipe, randomUUID(), "/status"], {
    cwd: launch.cwd,
    encoding: "utf8",
    timeout: 10_000,
  });
  if (res.status !== 0) return 3;
  try {
    const reply = JSON.parse(res.stdout.trim().split(/\r?\n/).pop());
    const activeRunId = reply?.Run?.Id;
    return typeof activeRunId === "string" && activeRunId.toLowerCase() === String(runId).toLowerCase() ? 0 : 3;
  } catch {
    return 3;
  }
}

export function isMainModule(argv = process.argv, moduleUrl = import.meta.url, versions = process.versions) {
  // Electron's main process (packaged or `electron .`) always runs this file as its entrypoint.
  if (versions.electron && !process.env.ELECTRON_RUN_AS_NODE) return true;
  if (!argv[1]) return false;
  try {
    return fs.realpathSync(path.resolve(argv[1])) === fs.realpathSync(fileURLToPath(moduleUrl));
  } catch {
    return false;
  }
}

function getRawAppArgs(argv) {
  // When invoked as `electron . ...` (defaultApp) or `node main.mjs ...`, strip executable + entrypoint.
  if (process.defaultApp || (argv[1] && path.resolve(argv[1]) === path.resolve(fileURLToPath(import.meta.url)))) {
    return argv.slice(2);
  }
  return argv.slice(1);
}

function getPersistentUserDataDir(env = process.env, homeDir = os.homedir()) {
  const xdgDataHome = env.XDG_DATA_HOME && env.XDG_DATA_HOME.trim().length > 0
    ? env.XDG_DATA_HOME
    : path.join(homeDir, ".local", "share");
  return path.join(xdgDataHome, "frankenstein-harness", "desktop-profile");
}

function isAccessibilityEnabled(env = process.env) {
  if (env.ACCESSIBILITY_ENABLED === "1") {
    return true;
  }
  try {
    const res = spawnSync("gsettings", ["get", "org.gnome.desktop.interface", "toolkit-accessibility"], {
      encoding: "utf8",
      timeout: 1000,
    });
    return res.status === 0 && res.stdout.trim() === "true";
  } catch {
    return false;
  }
}

function spawnLinuxHost({ pipe, uiDir, demoMode, smokeHandshake }) {
  const launch = resolveLinuxHostLaunch({ baseDir: __dirname, repoRoot: REPO_ROOT });
  if (!launch) {
    throw new Error("LinuxHost binary or project was not found.");
  }

  const args = [...launch.argsPrefix, "--pipe", pipe, "--ui-dir", uiDir];
  if (demoMode) args.push("--demo");
  if (smokeHandshake) args.push("--smoke-handshake");

  const child = spawn(launch.command, args, {
    cwd: launch.cwd,
    stdio: ["ignore", "pipe", "pipe"],
  });

  return new Promise((resolve, reject) => {
    let buffer = "";
    let stderr = "";
    const timer = setTimeout(() => {
      child.kill("SIGTERM");
      reject(new Error(`LinuxHost READY timeout. stderr=${stderr}`));
    }, 20_000);

    child.stdout.setEncoding("utf8");
    child.stdout.on("data", (chunk) => {
      buffer += chunk;
      const lines = buffer.split(/\r?\n/);
      buffer = lines.pop() ?? "";
      for (const line of lines) {
        const match = /^READY url=(\S+) token=(\S+)$/.exec(line.trim());
        if (match) {
          clearTimeout(timer);
          resolve({ child, url: match[1], token: match[2] });
          return;
        }
      }
    });

    child.stderr.setEncoding("utf8");
    child.stderr.on("data", (chunk) => {
      stderr += chunk;
    });

    child.once("exit", (code, signal) => {
      clearTimeout(timer);
      reject(new Error(`LinuxHost exited early (code=${code}, signal=${signal}). stderr=${stderr}`));
    });
  });
}

async function runCliOrApp() {
  const defaultPipe = resolveDefaultLinuxPipe();
  const parsed = parseCliArgs(getRawAppArgs(process.argv), { defaultPipe });

  if (parsed.mode === "error") {
    process.stderr.write(`${parsed.stderr}\n`);
    process.exit(parsed.exitCode);
  }

  if (parsed.mode === "start-coordinator") {
    const code = await startCoordinatorForSignIn(parsed.stateDirectory, {
      baseDir: __dirname,
      repoRoot: REPO_ROOT,
    });
    process.exit(code);
  }

  if (parsed.mode === "smoke") {
    const launch = resolveCoordinatorLaunch({ baseDir: __dirname, repoRoot: REPO_ROOT });
    process.exit(runSmoke({ pipe: parsed.pipe, runId: parsed.runId, launch }));
  }

  // Interactive / desktop mode requires Electron.
  const {
    app,
    BrowserWindow,
    Menu,
    Tray,
    dialog,
    ipcMain,
    nativeTheme,
  } = await import("electron");

  if (!parsed.demoMode && !parsed.windowSmoke) {
    const gotLock = app.requestSingleInstanceLock();
    if (!gotLock) {
      app.quit();
      return;
    }
  }

  let tempProfileDir = null;
  if (parsed.demoMode || parsed.windowSmoke) {
    tempProfileDir = fs.mkdtempSync(path.join(os.tmpdir(), "fh-desktop-demo-"));
    app.setPath("userData", tempProfileDir);
  } else {
    const userDataDir = getPersistentUserDataDir();
    fs.mkdirSync(userDataDir, { recursive: true });
    app.setPath("userData", userDataDir);
  }

  if (isAccessibilityEnabled()) {
    app.commandLine.appendSwitch("force-renderer-accessibility");
  }

  let mainWindow = null;
  let tray = null;
  let linuxHostChild = null;
  let bridgeSocket = null;
  const pendingOutbound = [];

  app.on("second-instance", () => {
    if (!mainWindow) return;
    if (mainWindow.isMinimized()) mainWindow.restore();
    mainWindow.show();
    mainWindow.focus();
  });

  app.whenReady().then(async () => {
    const uiDir = resolveUiDirectory({ baseDir: __dirname, repoRoot: REPO_ROOT });
    const host = await spawnLinuxHost({
      pipe: parsed.pipe,
      uiDir,
      demoMode: parsed.demoMode,
      smokeHandshake: parsed.windowSmoke,
    });
    linuxHostChild = host.child;

    const allowedOrigin = new URL(host.url).origin;

    const wsUrl = `${allowedOrigin.replace(/^http:/, "ws:")}/__m4_ws`;
    bridgeSocket = new WebSocket(wsUrl, {
      headers: {
        Authorization: `Bearer ${host.token}`,
        Origin: allowedOrigin,
      },
    });

    const sendToBridge = (payload) => {
      const frame = typeof payload === "string" ? payload : JSON.stringify(payload);
      if (bridgeSocket && bridgeSocket.readyState === WebSocket.OPEN) {
        bridgeSocket.send(frame);
      } else {
        pendingOutbound.push(frame);
      }
    };

    const assistance = createAssistanceStop({
      sendToBridge,
      log: (notice) => process.stderr.write(`Desktop.Linux: ${notice}\n`),
    });

    bridgeSocket.addEventListener("open", () => {
      while (pendingOutbound.length > 0) {
        bridgeSocket.send(pendingOutbound.shift());
      }
    });

    let smokeTimer = null;
    if (parsed.windowSmoke) {
      smokeTimer = setTimeout(() => {
        app.exit(1);
      }, 15_000);
    }

    const trayState = createTrayState({
      showWindow: () => {
        if (!mainWindow) return;
        if (mainWindow.isMinimized()) mainWindow.restore();
        mainWindow.show();
        mainWindow.focus();
      },
      hideWindow: () => {
        if (mainWindow) mainWindow.hide();
      },
      stopAssistance: () => {
        assistance.stop();
      },
      destroyTray: () => {
        if (tray) {
          tray.destroy();
          tray = null;
        }
      },
      quitApp: () => {
        app.quit();
      },
    });

    bridgeSocket.addEventListener("message", (event) => {
      let data;
      try {
        data = JSON.parse(event.data);
      } catch {
        data = event.data;
      }

      assistance.observe(data);

      if (mainWindow && !mainWindow.isDestroyed()) {
        mainWindow.webContents.send("fh:webview-message", data);
      }

      const smokeExit = parsed.windowSmoke ? smokeHandshakeExitCode(data) : null;
      if (smokeExit !== null) {
        if (smokeTimer) clearTimeout(smokeTimer);
        if (smokeExit !== 0) {
          process.stderr.write(`Desktop.Linux: window smoke failed; hello-ack echoMode=${data.echoMode ?? "missing"}, expected coordinator.\n`);
          app.exit(1);
          return;
        }
        setTimeout(() => {
          trayState.exitFromTray();
        }, 200);
      }
    });

    ipcMain.on("fh:webview-post", (_event, message) => {
      if (message && message.type === "theme") {
        const appearance = message.appearance;
        if (appearance === "light" || appearance === "dark" || appearance === "system") {
          nativeTheme.themeSource = appearance;
        }
      }
      sendToBridge(message);
      assistance.observe(message);
    });

    ipcMain.handle("fh:pick-markdown-skill", async () => {
      if (!mainWindow) return null;
      return pickMarkdownSkill(() => dialog.showOpenDialog(mainWindow, {
        title: "Select Markdown Skill",
        properties: ["openFile"],
        filters: [{ name: "Markdown files", extensions: ["md", "markdown"] }],
      }));
    });

    ipcMain.handle("fh:pick-workspace-dir", async () => {
      if (!mainWindow) return null;
      const result = await dialog.showOpenDialog(mainWindow, {
        title: "Select Git Workspace",
        properties: ["openDirectory"],
      });
      return result.canceled || result.filePaths.length === 0 ? null : result.filePaths[0];
    });

    mainWindow = new BrowserWindow({
      width: 1440,
      height: 860,
      minWidth: 420,
      minHeight: 320,
      title: "Frankenstein Harness",
      webPreferences: {
        contextIsolation: true,
        nodeIntegration: false,
        sandbox: true,
        preload: path.join(__dirname, "preload.cjs"),
      },
    });

    mainWindow.webContents.on("will-navigate", (event, targetUrl) => {
      if (!isAllowedNavigation(targetUrl, allowedOrigin)) {
        event.preventDefault();
      }
    });

    mainWindow.webContents.setWindowOpenHandler(() => handleWindowOpen());

    mainWindow.on("close", (event) => {
      trayState.onWindowClose(event);
    });

    const iconPath = path.join(__dirname, "assets", "tray-icon.png");
    tray = new Tray(iconPath);
    tray.setToolTip("Frankenstein Harness");
    tray.setContextMenu(Menu.buildFromTemplate(trayState.buildMenuTemplate()));
    tray.on("double-click", () => trayState.openHarness());

    await mainWindow.loadURL(host.url);
  });

  app.on("before-quit", () => {
    if (bridgeSocket) {
      try { bridgeSocket.close(); } catch {}
    }
    if (linuxHostChild && linuxHostChild.exitCode === null) {
      try { linuxHostChild.kill("SIGTERM"); } catch {}
    }
    if (tempProfileDir && fs.existsSync(tempProfileDir)) {
      try { fs.rmSync(tempProfileDir, { recursive: true, force: true }); } catch {}
    }
  });

  app.on("window-all-closed", (event) => {
    event.preventDefault();
  });
}

if (isMainModule()) {
  runCliOrApp().catch((error) => {
    process.stderr.write(`Desktop.Linux fatal error: ${error?.stack || error}\n`);
    process.exit(1);
  });
}
