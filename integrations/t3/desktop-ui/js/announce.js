import { createAnnouncer } from "./accessibility/web/announcer.js";
import { renderModelRowLabel } from "./accessibility/core/strings.js";

const announcer = createAnnouncer();

const transitionKinds = {
  "t2-ready": "ready_for_review",
  "t4-question": "question",
  "t4-approval": "approval_needed",
  "t4-decision": "recovery_decision",
  "t1-working": "working",
  "t3-settled": "settled",
  "t7-lost": "connection_lost",
  "t7-connected": "connected",
};

export function announceTransition(threadTitle, transitionId, hostName) {
  const kind = transitionKinds[transitionId];
  if (!kind) return;
  announcer.announce({ kind, threadTitle, hostName });
}

export function modelRowAccessibleName(name, reason) {
  return renderModelRowLabel({
    modelName: name,
    availability: reason ? "unavailable" : "available",
    unavailableReason: reason,
  });
}
