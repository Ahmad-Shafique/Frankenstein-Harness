import assert from "node:assert/strict";
import test from "node:test";
import { createTrayMenuModel, createTrayState, decideWindowClose, TRAY_LABELS } from "../tray.mjs";

test("tray menu model has exact 3 items and separator", () => {
  const menu = createTrayMenuModel();
  assert.equal(menu.length, 4);
  assert.equal(menu[0].label, TRAY_LABELS.OPEN);
  assert.equal(menu[1].label, TRAY_LABELS.STOP_ASSISTANCE);
  assert.equal(menu[2].type, "separator");
  assert.equal(menu[3].label, TRAY_LABELS.EXIT);
});

test("close-to-tray hides window unless exitRequested is true", () => {
  assert.deepEqual(decideWindowClose({ exitRequested: false }), {
    preventDefault: true,
    action: "hide-to-tray",
  });
  assert.deepEqual(decideWindowClose({ exitRequested: true }), {
    preventDefault: false,
    action: "quit",
  });
});

test("tray controller: close hides to tray, quit from tray actually quits", () => {
  const events = [];
  const tray = createTrayState({
    showWindow: () => events.push("show"),
    hideWindow: () => events.push("hide"),
    stopAssistance: () => events.push("stop-assistance"),
    destroyTray: () => events.push("destroy-tray"),
    quitApp: () => events.push("quit"),
  });

  // Closing window normally hides to tray
  let prevented = false;
  const d1 = tray.onWindowClose({ preventDefault: () => { prevented = true; } });
  assert.equal(prevented, true);
  assert.equal(d1.action, "hide-to-tray");
  assert.equal(tray.exitRequested, false);
  assert.deepEqual(events, ["hide"]);

  // Menu actions work
  const menu = tray.buildMenuTemplate();
  menu[0].click();
  menu[1].click();
  assert.deepEqual(events, ["hide", "show", "stop-assistance"]);

  // Quit from tray sets exitRequested, destroys tray, quits, and allows window close
  menu[3].click();
  assert.equal(tray.exitRequested, true);
  assert.deepEqual(events, ["hide", "show", "stop-assistance", "destroy-tray", "quit"]);

  let preventedAfterExit = false;
  const d2 = tray.onWindowClose({ preventDefault: () => { preventedAfterExit = true; } });
  assert.equal(preventedAfterExit, false);
  assert.equal(d2.action, "quit");
});
