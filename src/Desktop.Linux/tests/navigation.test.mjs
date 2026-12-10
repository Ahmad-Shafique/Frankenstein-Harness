import assert from "node:assert/strict";
import test from "node:test";
import { handleWindowOpen, isAllowedNavigation } from "../navigation.mjs";

const ALLOWED_ORIGIN = "http://127.0.0.1:41234";

test("navigation guard allows loopback LinuxHost origin and about:blank", () => {
  assert.equal(isAllowedNavigation("http://127.0.0.1:41234/", ALLOWED_ORIGIN), true);
  assert.equal(isAllowedNavigation("http://127.0.0.1:41234/?demo=1", ALLOWED_ORIGIN), true);
  assert.equal(isAllowedNavigation("http://127.0.0.1:41234/js/main.js", ALLOWED_ORIGIN), true);
  assert.equal(isAllowedNavigation("about:blank", ALLOWED_ORIGIN), true);
});

test("navigation guard denies external URLs, other ports, prefix lookalikes, and file://", () => {
  assert.equal(isAllowedNavigation("https://example.com/", ALLOWED_ORIGIN), false);
  assert.equal(isAllowedNavigation("http://127.0.0.1:9999/", ALLOWED_ORIGIN), false);
  assert.equal(isAllowedNavigation("http://127.0.0.1:41234.evil.com/", ALLOWED_ORIGIN), false);
  assert.equal(isAllowedNavigation("http://localhost:41234/", ALLOWED_ORIGIN), false);
  assert.equal(isAllowedNavigation("file:///etc/passwd", ALLOWED_ORIGIN), false);
  assert.equal(isAllowedNavigation("", ALLOWED_ORIGIN), false);
});

test("window.open is always denied", () => {
  assert.deepEqual(handleWindowOpen(), { action: "deny" });
});
