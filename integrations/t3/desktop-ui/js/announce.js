/* U1 §2 transition announcements — one polite live region, deduplicated.
   U1 CALL SITE (typed): when U1 lands its shared helper
   (integrations/t3/accessibility/), replace `announceTransition`'s body with a
   call into U1's announcer (same string table contract) and delete the local
   table. The call sites in main.js are marked `U1: announce`. */

let lastKey = "";

function liveRegion() {
  return document.getElementById("live-region");
}

/** Exact strings from references-u1.md §2. Presentation-layer string table. */
export const STRINGS = {
  readyForReview: (title) => `${title} is ready for review.`,
  asksQuestion: (title) => `${title} asks a question.`,
  needsApproval: (title) => `${title} needs your approval.`,
  needsDecision: (title) => `${title} needs a decision.`,
  working: (title) => `${title} is working.`,
  settled: (title) => `${title} was settled.`,
  connectionLost: () => "Connection lost. Showing the last confirmed state.",
  connected: (host) => `Connected to ${host}.`,
};

/**
 * Announce one actionable transition. Deduplicates per thread+transition so
 * repeated events of the same kind do not repeat; non-actionable transitions
 * are simply never passed here (call sites decide, per states.md T5).
 */
export function announceTransition(threadTitle, transitionId, detail) {
  const key = `${threadTitle}|${transitionId}`;
  if (key === lastKey) return;
  lastKey = key;

  let text;
  switch (transitionId) {
    case "t2-ready": text = STRINGS.readyForReview(threadTitle); break;
    case "t4-question": text = STRINGS.asksQuestion(threadTitle); break;
    case "t4-approval": text = STRINGS.needsApproval(threadTitle); break;
    case "t4-decision": text = STRINGS.needsDecision(threadTitle); break;
    case "t1-working": text = STRINGS.working(threadTitle); break;
    case "t3-settled": text = STRINGS.settled(threadTitle); break;
    case "t7-lost": text = STRINGS.connectionLost(); break;
    case "t7-connected": text = STRINGS.connected(detail ?? "host"); break;
    default: return;
  }
  const region = liveRegion();
  if (!region) return;
  region.textContent = "";
  // Assign asynchronously so consecutive swaps both register in the live region.
  window.setTimeout(() => { region.textContent = text; }, 30);
}

/** Model row announcement content (§2 last row): «Model» — «reason». */
export function modelRowAccessibleName(name, reason) {
  return reason ? `${name} — ${reason}` : name;
}
