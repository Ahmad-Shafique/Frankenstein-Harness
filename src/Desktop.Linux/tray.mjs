/**
 * Pure tray menu model and close-to-tray state transitions matching
 * src/Desktop/M4/Host/M4DesktopWindow.cs:124-147.
 */

import { randomUUID } from "node:crypto";

export const TRAY_LABELS = Object.freeze({
  OPEN: "Open Harness",
  STOP_ASSISTANCE: "Stop browser assistance",
  EXIT: "Exit Harness",
});

/**
 * Build the exact 4-entry tray menu model.
 */
export function createTrayMenuModel({
  onOpenHarness = () => {},
  onStopAssistance = () => {},
  onExitHarness = () => {},
} = {}) {
  return [
    { label: TRAY_LABELS.OPEN, click: onOpenHarness },
    { label: TRAY_LABELS.STOP_ASSISTANCE, click: onStopAssistance },
    { type: "separator" },
    { label: TRAY_LABELS.EXIT, click: onExitHarness },
  ];
}

/**
 * Pure close-to-tray decision:
 * - When exitRequested is false, prevent default close and hide window to tray.
 * - When exitRequested is true ("Exit Harness" from tray), allow close and quit Electron
 *   while leaving Coordinator running.
 *
 * @param {{ exitRequested: boolean }} state
 * @returns {{ preventDefault: boolean, action: 'hide-to-tray' | 'quit' }}
 */
export function decideWindowClose(state) {
  if (!state || !state.exitRequested) {
    return { preventDefault: true, action: "hide-to-tray" };
  }
  return { preventDefault: false, action: "quit" };
}

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

function asGuid(value) {
  return typeof value === "string" && GUID.test(value) ? value : null;
}

function runIdFromReply(reply) {
  const run = reply?.Run ?? reply?.run;
  return asGuid(run?.Id ?? run?.id);
}

/**
 * Tracks the bridge session and active run from bridge frames, and turns the tray's
 * "Stop browser assistance" into the coordinator's typed assistance action.
 * With no known run or session it sends nothing and logs a notice.
 */
export function createAssistanceStop({ sendToBridge, log = () => {}, newRequestId = randomUUID }) {
  let bridgeSession = null;
  let runId = null;

  return {
    get bridgeSession() { return bridgeSession; },
    get runId() { return runId; },
    /** Observe an inbound bridge frame (or an outbound renderer frame naming a run). */
    observe(frame) {
      if (!frame || typeof frame !== "object") return;
      const session = asGuid(frame.bridgeSession);
      if (session && session !== bridgeSession) {
        bridgeSession = session;
      }
      if (frame.type === "hello-ack") {
        // A new bridge session starts without a known run.
        runId = null;
      }
      const observedRun = asGuid(frame.coordinatorRunId) ?? runIdFromReply(frame.reply) ?? asGuid(frame.arguments?.runId);
      if (observedRun) runId = observedRun;
    },
    stop() {
      if (!runId || !bridgeSession) {
        log(`Stop browser assistance ignored: no active ${runId ? "bridge session" : "run"}.`);
        return null;
      }
      const message = {
        type: "utility.assistance.action",
        requestId: newRequestId(),
        bridgeSession,
        arguments: { action: "stop", runId },
      };
      sendToBridge(message);
      return message;
    },
  };
}

/**
 * Pure tray controller state machine for testing and Electron runtime wiring.
 */
export function createTrayState({
  showWindow = () => {},
  hideWindow = () => {},
  stopAssistance = () => {},
  destroyTray = () => {},
  quitApp = () => {},
} = {}) {
  let exitRequested = false;

  const actions = {
    get exitRequested() {
      return exitRequested;
    },
    openHarness() {
      showWindow();
    },
    stopAssistance() {
      return stopAssistance();
    },
    exitFromTray() {
      exitRequested = true;
      destroyTray();
      quitApp();
    },
    onWindowClose(event) {
      const decision = decideWindowClose({ exitRequested });
      if (decision.preventDefault) {
        if (event && typeof event.preventDefault === "function") {
          event.preventDefault();
        }
        hideWindow();
      }
      return decision;
    },
    buildMenuTemplate() {
      return createTrayMenuModel({
        onOpenHarness: actions.openHarness,
        onStopAssistance: actions.stopAssistance,
        onExitHarness: actions.exitFromTray,
      });
    },
  };

  return actions;
}
