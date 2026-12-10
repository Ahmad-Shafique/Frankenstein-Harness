import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";
import {
  AUTOSTART_DESKTOP_FILENAME,
  buildAutostartDesktopEntry,
  getAutostartDesktopPath,
  manageAutostart,
  quoteDesktopExecArg,
} from "../autostart.mjs";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const START_SCRIPT = path.resolve(__dirname, "..", "..", "..", "eng", "start-linux-package.sh");

test("autostart: quoteDesktopExecArg handles spaces, quotes, and %", () => {
  assert.equal(quoteDesktopExecArg("/usr/bin/harness"), "/usr/bin/harness");
  assert.equal(
    quoteDesktopExecArg("/opt/My Harness/Desktop.Linux"),
    '"/opt/My Harness/Desktop.Linux"',
  );
  assert.equal(
    quoteDesktopExecArg('/tmp/100% "quoted" $dir'),
    '"/tmp/100%% \\"quoted\\" \\$dir"',
  );
});

test("autostart: .desktop generation, idempotent rewrite, and cleanup under XDG_CONFIG_HOME", () => {
  const tempConfig = fs.mkdtempSync(path.join(os.tmpdir(), "fh-autostart-test-"));
  try {
    const execPath = "/opt/Frankenstein Harness/Desktop.Linux";
    const stateDir = "/tmp/my state dir/fixture";

    const expectedPath = getAutostartDesktopPath({ configHome: tempConfig });
    assert.equal(
      expectedPath,
      path.join(tempConfig, "autostart", AUTOSTART_DESKTOP_FILENAME),
    );

    const statusBefore = manageAutostart({
      action: "status",
      execPath,
      stateDir,
      configHome: tempConfig,
    });
    assert.deepEqual(statusBefore, { enabled: false, foreign: false, path: expectedPath });

    const enabled1 = manageAutostart({
      action: "enable",
      execPath,
      stateDir,
      configHome: tempConfig,
    });
    assert.deepEqual(enabled1, { enabled: true, foreign: false, path: expectedPath });
    const contents1 = fs.readFileSync(expectedPath, "utf8");
    assert.match(contents1, /^\[Desktop Entry\]/m);
    assert.match(
      contents1,
      /^Exec="\/opt\/Frankenstein Harness\/Desktop\.Linux" --start-coordinator "\/tmp\/my state dir\/fixture"$/m,
    );

    // Idempotent rewrite
    const enabled2 = manageAutostart({
      action: "enable",
      execPath,
      stateDir,
      configHome: tempConfig,
    });
    assert.deepEqual(enabled2, { enabled: true, foreign: false, path: expectedPath });
    assert.equal(fs.readFileSync(expectedPath, "utf8"), contents1);

    // Refuses to overwrite foreign entry
    assert.throws(
      () =>
        manageAutostart({
          action: "enable",
          execPath: "/other/Desktop.Linux",
          stateDir,
          configHome: tempConfig,
        }),
      /another package or state directory/,
    );

    const disabled = manageAutostart({
      action: "disable",
      execPath,
      stateDir,
      configHome: tempConfig,
    });
    assert.deepEqual(disabled, { enabled: false, foreign: false, path: expectedPath });
    assert.equal(fs.existsSync(expectedPath), false);
  } finally {
    fs.rmSync(tempConfig, { recursive: true, force: true });
  }
});

test("start-linux-package.sh --sign-in status/enable/disable lifecycle", () => {
  const tempConfig = fs.mkdtempSync(path.join(os.tmpdir(), "fh-signin-sh-"));
  const tempState = fs.mkdtempSync(path.join(os.tmpdir(), "fh-signin-state-"));
  try {
    const env = { ...process.env, XDG_CONFIG_HOME: tempConfig };

    const s1 = spawnSync("bash", [START_SCRIPT, "--state-dir", tempState, "--sign-in", "status"], {
      env,
      encoding: "utf8",
    });
    assert.equal(s1.status, 0);
    assert.equal(s1.stdout.trim(), "disabled");

    const en = spawnSync("bash", [START_SCRIPT, "--state-dir", tempState, "--sign-in", "enable"], {
      env,
      encoding: "utf8",
    });
    assert.equal(en.status, 0);
    assert.equal(en.stdout.trim(), "enabled");

    const s2 = spawnSync("bash", [START_SCRIPT, "--state-dir", tempState, "--sign-in", "status"], {
      env,
      encoding: "utf8",
    });
    assert.equal(s2.status, 0);
    assert.equal(s2.stdout.trim(), "enabled");

    const dis = spawnSync("bash", [START_SCRIPT, "--state-dir", tempState, "--sign-in", "disable"], {
      env,
      encoding: "utf8",
    });
    assert.equal(dis.status, 0);
    assert.equal(dis.stdout.trim(), "disabled");

    const s3 = spawnSync("bash", [START_SCRIPT, "--state-dir", tempState, "--sign-in", "status"], {
      env,
      encoding: "utf8",
    });
    assert.equal(s3.status, 0);
    assert.equal(s3.stdout.trim(), "disabled");
  } finally {
    fs.rmSync(tempConfig, { recursive: true, force: true });
    fs.rmSync(tempState, { recursive: true, force: true });
  }
});

test("buildAutostartDesktopEntry produces valid desktop entry", () => {
  const entry = buildAutostartDesktopEntry({
    execPath: "/opt/fh/Desktop.Linux",
    stateDir: "/home/user/.local/share/frankenstein-harness/fixture",
  });
  assert.match(entry, /Type=Application/);
  assert.match(entry, /Name=Frankenstein Harness Coordinator/);
  assert.match(entry, /X-GNOME-Autostart-enabled=true/);
});
