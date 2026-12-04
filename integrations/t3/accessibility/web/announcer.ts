/**
 * U1 web announcer — DOM adapter for the pure announcer policy.
 *
 * One polite live region for the whole window (references-u1.md section 2):
 * `role="status" aria-live="polite" aria-atomic="true"`, visually hidden,
 * never `assertive`. C1 mounts this once (App bootstrap) and calls
 * `announce(event)` on every transition from workflow/states.md T1-T7.
 *
 * Framework-agnostic: works with React (useEffect), Preact, or the plain
 * A0 spike (see integration-patches.md).
 */

import {
  initialAnnouncerState,
  offer,
  completeAnnounce,
  takeHead,
  type AnnouncerPolicyOptions,
  type AnnouncerState,
} from "../core/announcer-policy.ts";
import type { AnnouncementEvent, RenderOptions } from "../core/strings.ts";

export interface WebAnnouncerOptions extends AnnouncerPolicyOptions {
  /** Defaults to `document`. Adapters may inject a clone for tests. */
  doc?: Document;
  /** Element to host the live region. Default: document.body. */
  container?: HTMLElement;
  /** Injectable clock/timeout for tests. Defaults to performance.now/setTimeout. */
  now?: () => number;
  schedule?: (fn: () => void, waitMs: number) => () => void;
}

export interface WebAnnouncer {
  /** Offer one transition; the policy decides speak/queue/dedupe/drop. */
  announce(event: AnnouncementEvent, render?: RenderOptions): void;
  /** Test/inspection hook: the live policy state. */
  state(): AnnouncerState;
  /** Stop timers and detach the live region. */
  dispose(): void;
}

const LIVE_REGION_ID = "ch-announcer-live";

function ensureLiveRegion(doc: Document, container: HTMLElement): HTMLElement {
  const existing = doc.getElementById(LIVE_REGION_ID);
  if (existing && existing.isConnected) return existing;
  const el = doc.createElement("div");
  el.id = LIVE_REGION_ID;
  el.setAttribute("role", "status");
  el.setAttribute("aria-live", "polite");
  el.setAttribute("aria-atomic", "true");
  el.setAttribute("data-ch", "announcer");
  // Visually hidden but rendered (display:none is ignored by some screen readers).
  const style = doc.createElement("style");
  style.textContent =
    `#${LIVE_REGION_ID}{position:absolute;width:1px;height:1px;margin:-1px;` +
    `padding:0;border:0;clip:rect(0 0 0 0);clip-path:inset(50%);overflow:hidden;white-space:nowrap;}`;
  el.appendChild(style);
  container.appendChild(el);
  return el;
}

export function createAnnouncer(options: WebAnnouncerOptions = {}): WebAnnouncer {
  const doc = options.doc ?? document;
  const container = options.container ?? doc.body;
  const now = options.now ?? (() => performance.now());
  const schedule =
    options.schedule ??
    ((fn: () => void, waitMs: number) => {
      const t = setTimeout(fn, Math.max(0, waitMs));
      return () => clearTimeout(t);
    });

  const live = ensureLiveRegion(doc, container);
  let state = initialAnnouncerState();
  let cancelTimer: (() => void) | null = null;

  const deliver = (text: string, key: string) => {
    // Swap text in two steps so an identical re-announcement still fires
    // (defensive; the policy normally suppresses identical consecutive text).
    live.textContent = "";
    requestAnimationFrame(() => {
      live.textContent = text;
    });
    state = completeAnnounce(state, key, now());
    pump();
  };

  const pump = () => {
    if (cancelTimer) cancelTimer();
    const head = takeHead(state, now(), options);
    state = head.state;
    if (head.text !== null && head.key !== null) {
      // takeHead recorded the dedupe entry; deliver without re-recording.
      live.textContent = "";
      requestAnimationFrame(() => {
        live.textContent = head.text as string;
      });
      pump();
      return;
    }
    if (head.waitMs !== null) {
      cancelTimer = schedule(pump, head.waitMs);
    } else {
      cancelTimer = null;
    }
  };

  return {
    announce(event, render = {}) {
      const result = offer(state, event, now(), options, render);
      state = result.state;
      if (result.action.type === "speak") {
        deliver(result.action.text, result.action.key);
      } else if (result.action.type === "queued") {
        pump();
      }
      // ignore (deduped / non_actionable / dropped_overflow): nothing to do.
    },
    state() {
      return state;
    },
    dispose() {
      if (cancelTimer) cancelTimer();
      cancelTimer = null;
      live.remove();
    },
  };
}
