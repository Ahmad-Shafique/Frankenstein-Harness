import assert from "node:assert/strict";
import { access, mkdir, mkdtemp, readdir, rm, symlink, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import path from "node:path";
import test from "node:test";
import {
  createCaptureContext,
  repositoryRoot,
  resolveBrowserExecutable,
  saveCapture,
} from "./browser-test-support.mjs";

test("capture helper uses unique temporary suites and retains explicit captures", async () => {
  const tempRoot = await mkdtemp(path.join(tmpdir(), "c1-capture-support-"));
  try {
    const first = await createCaptureContext("viewport smoke", { env: {}, tempRoot });
    const second = await createCaptureContext("viewport smoke", { env: {}, tempRoot });
    assert.notEqual(first.directory, second.directory);
    assert.equal(first.explicit, false);

    const explicit = await createCaptureContext("theme", {
      env: { C1_CAPTURE_DIR: path.join(tempRoot, "chosen output") },
      tempRoot,
    });
    assert.equal(explicit.explicit, true);
    const capturePath = await saveCapture({
      async send(method) {
        assert.equal(method, "Page.captureScreenshot");
        return { data: Buffer.from("png fixture").toString("base64") };
      },
    }, explicit, "light.png");
    await access(capturePath);
    assert.ok(capturePath.startsWith(path.join(tempRoot, "chosen output")));
  } finally {
    await rm(tempRoot, { recursive: true, force: true });
  }
});

test("capture helper rejects direct and symlinked checkout evidence paths before writing", async () => {
  const tempRoot = await mkdtemp(path.join(tmpdir(), "c1-capture-reject-"));
  const evidence = path.join(repositoryRoot, "docs", "evidence", "milestone-4");
  const link = path.join(tempRoot, "evidence alias");
  try {
    await assert.rejects(
      createCaptureContext("rejected", { env: { C1_CAPTURE_DIR: evidence } }),
      /blocked under checkout docs\/evidence/,
    );
    await symlink(evidence, link, process.platform === "win32" ? "junction" : "dir");
    await assert.rejects(
      createCaptureContext("rejected", { env: { C1_CAPTURE_DIR: link } }),
      /blocked under checkout docs\/evidence/,
    );
    assert.deepEqual(await readdir(link), await readdir(evidence));
  } finally {
    await rm(tempRoot, { recursive: true, force: true });
  }
});

test("browser discovery validates overrides and falls back to PATH", async () => {
  const root = await mkdtemp(path.join(tmpdir(), "c1-browser path "));
  const bin = path.join(root, "tools with spaces");
  const explicit = path.join(root, "custom browser");
  try {
    await mkdir(bin, { recursive: true });
    await writeFile(explicit, "#!/bin/sh\nexit 0\n", { mode: 0o755 });
    const resolvedOverride = await resolveBrowserExecutable({
      env: { C1_BROWSER_PATH: explicit },
      platform: process.platform,
    });
    assert.equal(resolvedOverride, explicit);

    const pathBrowser = path.join(bin, process.platform === "win32" ? "chromium.exe" : "chromium");
    await writeFile(pathBrowser, "#!/bin/sh\nexit 0\n", { mode: 0o755 });
    const resolvedPath = await resolveBrowserExecutable({ env: { PATH: bin }, platform: process.platform });
    assert.equal(resolvedPath, pathBrowser);

    await assert.rejects(
      resolveBrowserExecutable({ env: { C1_BROWSER_PATH: path.join(root, "missing browser") }, platform: process.platform }),
      /C1_BROWSER_PATH does not name an executable/,
    );
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});
