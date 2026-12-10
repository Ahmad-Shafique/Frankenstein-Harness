import assert from "node:assert/strict";
import test from "node:test";
import {
  computeLegacyWindowsPipeName,
  computeLinuxSafePipeName,
  fitsSunPathLimit,
  getLinuxSocketPath,
  SUN_PATH_MAX_BYTES,
} from "../pipe-naming.mjs";

test("pipe naming: Linux-safe pipe matches fh-<16hex> format and is deterministic", () => {
  const pipe = computeLinuxSafePipeName("/home/dev/.local/share/frankenstein-harness/fixture/");
  assert.match(pipe, /^fh-[0-9a-f]{16}$/);
  assert.equal(
    pipe,
    computeLinuxSafePipeName("/home/dev/.local/share/frankenstein-harness/fixture"),
  );
});

test("pipe naming: stays under 107-byte sun_path limit for deep XDG_RUNTIME_DIR", () => {
  const deepRuntimeDir = "/run/user/1000/xdg-runtime/frankenstein-harness/deep-session-dir";
  const linuxPipe = computeLinuxSafePipeName("/home/dev/.local/share/frankenstein-harness/fixture");
  const linuxSocket = getLinuxSocketPath(linuxPipe, deepRuntimeDir);

  assert.equal(fitsSunPathLimit(linuxSocket), true);
  assert.ok(Buffer.byteLength(linuxSocket, "utf8") <= SUN_PATH_MAX_BYTES);

  // Contrast with legacy Windows name which would overflow sun_path
  const legacyPipe = computeLegacyWindowsPipeName("/home/dev/.local/share/frankenstein-harness/fixture");
  const legacySocket = getLinuxSocketPath(legacyPipe, deepRuntimeDir);
  assert.equal(fitsSunPathLimit(legacySocket), false);
});
