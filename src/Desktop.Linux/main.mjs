import { spawn, spawnSync } from "node:child_process";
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
import { createTrayState } from "./tray.mjs";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const REPO_ROOT = path.resolve(__dirname, "..", "..");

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
    if (!launch) {
      process.exit(3);
    }
    const res = spawnSync(launch.command, [...launch.argsPrefix, "send", parsed.pipe, "/status"], {
      cwd: launch.cwd,
      encoding: "utf8",
      timeout: 10_000,
    });
    process.exit(res.status === 0 && res.stdout.includes(parsed.runId) ? 0 : 3);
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
    session,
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

    // Prevent LoopbackWebHost's injected /__m4_shim.js from opening a duplicate WebSocket;
    // preload.cjs provides window.chrome.webview backed by our authenticated main-process socket.
    session.defaultSession.webRequest.onBeforeRequest(
      { urls: [`${allowedOrigin}/__m4_shim.js`] },
      (_details, callback) => callback({ cancel: true }),
    );

    const wsUrl = `${allowedOrigin.replace(/^http:/, "ws:")}/__m4_ws?token=${host.token}`;
    bridgeSocket = new WebSocket(wsUrl, { headers: { Origin: allowedOrigin } });

    const sendToBridge = (payload) => {
      const frame = typeof payload === "string" ? payload : JSON.stringify(payload);
      if (bridgeSocket && bridgeSocket.readyState === WebSocket.OPEN) {
        bridgeSocket.send(frame);
      } else {
        pendingOutbound.push(frame);
      }
    };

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
        sendToBridge({ type: "send", text: "/assist stop" });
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

      if (mainWindow && !mainWindow.isDestroyed()) {
        mainWindow.webContents.send("fh:webview-message", data);
      }

      if (parsed.windowSmoke && data && data.type === "hello-ack") {
        if (smokeTimer) clearTimeout(smokeTimer);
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
    });

    ipcMain.handle("fh:pick-markdown-skill", async () => {
      if (!mainWindow) return null;
      const result = await dialog.showOpenDialog(mainWindow, {
        title: "Select Markdown Skill",
        properties: ["openFile"],
        filters: [{ name: "Markdown files", extensions: ["md", "markdown"] }],
      });
      if (result.canceled || result.filePaths.length === 0) {
        return null;
      }
      return result.filePaths[0];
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

runCliOrApp().catch((error) => {
  process.stderr.write(`Desktop.Linux fatal error: ${error?.stack || error}\n`);
  process.exit(1);
});
