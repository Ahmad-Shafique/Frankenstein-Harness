import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";
import { DEFAULT_PIPE_NAME, parseCliArgs } from "../cli.mjs";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const MAIN_MJS = path.resolve(__dirname, "..", "main.mjs");

test("CLI parity: no args uses default pipe", () => {
  const res = parseCliArgs([]);
  assert.deepEqual(res, {
    mode: "desktop",
    pipe: DEFAULT_PIPE_NAME,
    demoMode: false,
    windowSmoke: false,
    exitCode: 0,
  });
});

test("CLI parity: single positional pipe", () => {
  const res = parseCliArgs(["fh-0123456789abcdef"]);
  assert.deepEqual(res, {
    mode: "desktop",
    pipe: "fh-0123456789abcdef",
    demoMode: false,
    windowSmoke: false,
    exitCode: 0,
  });
});

test("CLI parity: --m4-desktop and --m4-desktop-demo switches", () => {
  assert.deepEqual(parseCliArgs(["--m4-desktop"]), {
    mode: "desktop",
    pipe: DEFAULT_PIPE_NAME,
    demoMode: false,
    windowSmoke: false,
    exitCode: 0,
  });

  assert.deepEqual(parseCliArgs(["--m4-desktop", "--demo", "my-pipe"]), {
    mode: "desktop",
    pipe: "my-pipe",
    demoMode: true,
    windowSmoke: false,
    exitCode: 0,
  });

  assert.deepEqual(parseCliArgs(["--m4-desktop", "--smoke-handshake", "smoke-pipe"]), {
    mode: "desktop",
    pipe: "smoke-pipe",
    demoMode: true,
    windowSmoke: true,
    exitCode: 0,
  });

  assert.deepEqual(parseCliArgs(["--m4-desktop-demo", "demo-pipe"]), {
    mode: "desktop",
    pipe: "demo-pipe",
    demoMode: true,
    windowSmoke: false,
    exitCode: 0,
  });
});

test("CLI parity: --smoke and --start-coordinator", () => {
  assert.deepEqual(parseCliArgs(["--smoke", "p1", "11111111-1111-1111-1111-111111111111"]), {
    mode: "smoke",
    pipe: "p1",
    runId: "11111111-1111-1111-1111-111111111111",
    exitCode: 0,
  });

  assert.deepEqual(parseCliArgs(["--start-coordinator", "/tmp/fh-state"]), {
    mode: "start-coordinator",
    stateDirectory: "/tmp/fh-state",
    exitCode: 0,
  });
});

test("CLI parity: retired --m4-host and unknown --* switches return exit 2 with stderr", () => {
  const retired = parseCliArgs(["--m4-host"]);
  assert.equal(retired.mode, "error");
  assert.equal(retired.exitCode, 2);
  assert.match(retired.stderr, /--m4-host was retired/);

  const unknown = parseCliArgs(["--not-a-switch"]);
  assert.equal(unknown.mode, "error");
  assert.equal(unknown.exitCode, 2);
  assert.match(unknown.stderr, /Unknown or retired Desktop switch: --not-a-switch/);

  const nestedUnknown = parseCliArgs(["--m4-desktop", "--bad-flag"]);
  assert.equal(nestedUnknown.mode, "error");
  assert.equal(nestedUnknown.exitCode, 2);
  assert.match(nestedUnknown.stderr, /Usage:/);

  const extraPositional = parseCliArgs(["p1", "p2"]);
  assert.equal(extraPositional.mode, "error");
  assert.equal(extraPositional.exitCode, 2);
  assert.match(extraPositional.stderr, /Usage:/);
});

test("CLI process invocation: main.mjs --m4-host exits 2 with stderr", () => {
  const proc = spawnSync(process.execPath, [MAIN_MJS, "--m4-host"], {
    encoding: "utf8",
  });
  assert.equal(proc.status, 2);
  assert.match(proc.stderr, /--m4-host was retired/);
});

test("CLI process invocation: main.mjs --unknown exits 2 with stderr", () => {
  const proc = spawnSync(process.execPath, [MAIN_MJS, "--unknown-flag"], {
    encoding: "utf8",
  });
  assert.equal(proc.status, 2);
  assert.match(proc.stderr, /Unknown or retired Desktop switch: --unknown-flag/);
});
