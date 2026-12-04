import assert from "node:assert/strict";
import { assessKimiRoute } from "./route-assessment.mjs";

let passed = 0;
const failures = [];

async function check(name, run) {
  try {
    await run();
    passed += 1;
    console.log(`PASS ${name}`);
  } catch (error) {
    failures.push({ name, error });
    console.log(`FAIL ${name}: ${error.message}`);
  }
}

await check("Kimi Work desktop defaults to blocked Remote Control with explicit prerequisites", () => {
  const result = assessKimiRoute({ product: "kimi-work-desktop" });
  assert.equal(result.route, "same-account-remote-control");
  assert.equal(result.readiness, "blocked");
  assert.equal(result.matchesDesktopCard, true);
  assert.deepEqual(result.missing, [
    "accountSignedIn",
    "qualifyingMembership",
    "controllerPaired",
    "transportProtocolObserved",
  ]);
});

await check("signed-in and paired desktop is probe-ready until the transport is observed", () => {
  const result = assessKimiRoute({
    product: "kimi-work-desktop",
    evidence: {
      accountSignedIn: true,
      qualifyingMembership: true,
      controllerPaired: true,
    },
  });
  assert.equal(result.readiness, "probe-ready");
  assert.deepEqual(result.missing, ["transportProtocolObserved"]);
});

await check("binding readiness still does not mark the live round-trip accepted", () => {
  const result = assessKimiRoute({
    product: "kimi-work-desktop",
    evidence: {
      accountSignedIn: true,
      qualifyingMembership: true,
      controllerPaired: true,
      transportProtocolObserved: true,
    },
  });
  assert.equal(result.readiness, "binding-ready");
  assert.match(result.reason, /live same-task round trip still needs its own receipt/);
});

await check("Kimi Code CLI ACP is kept separate from the Kimi Work desktop card", () => {
  const result = assessKimiRoute({ product: "kimi-code-cli" });
  assert.equal(result.route, "t3-acp-cli");
  assert.equal(result.readiness, "separate-capability");
  assert.equal(result.matchesDesktopCard, false);
});

await check("unknown Kimi products are not mapped onto the desktop transport", () => {
  const result = assessKimiRoute({ product: "kimi-code-desktop" });
  assert.equal(result.route, null);
  assert.equal(result.readiness, "unsupported-product");
  assert.equal(result.matchesDesktopCard, false);
});

console.log(`\n${passed}/${passed + failures.length} D4 route vectors passed`);
if (failures.length > 0) process.exitCode = 1;
