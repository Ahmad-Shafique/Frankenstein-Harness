/**
 * U1 web reduced-motion switch — matchMedia adapter with explicit-setting
 * precedence (core/motion-preference.ts).
 *
 * Precedence (references-u1.md section 8, tokens.md section 4):
 *   1. an explicit in-app setting (persisted by the host app, "Reduce motion"
 *      on/off) — wins over the OS,
 *   2. otherwise the system preference via
 *      `(prefers-reduced-motion: reduce)`.
 *
 * C1 wires `setUserSetting` to the persisted appearance/accessibility
 * choice; list-animation and sheet-slide call sites read `isReduced()`.
 */

import {
  resolveMotionPreference,
  type ExplicitMotionSetting,
} from "../core/motion-preference.ts";

export interface WebReducedMotionOptions {
  win?: Window;
  /** Initial explicit setting (e.g. from persisted preferences). */
  initialUserSetting?: ExplicitMotionSetting;
}

export interface WebReducedMotionSwitch {
  /** Current resolution; re-evaluates on every query and setting change. */
  isReduced(): boolean;
  source(): "user" | "system";
  /** Persist an explicit choice; pass null to follow the system again. */
  setUserSetting(setting: ExplicitMotionSetting): void;
  /** Subscribe to any change (system query or explicit setting). Returns off(). */
  subscribe(listener: (reduced: boolean) => void): () => void;
  dispose(): void;
}

const QUERY = "(prefers-reduced-motion: reduce)";

export function createReducedMotionSwitch(
  options: WebReducedMotionOptions = {},
): WebReducedMotionSwitch {
  const win = options.win ?? window;
  const query = win.matchMedia(QUERY);
  let userSetting: ExplicitMotionSetting = options.initialUserSetting ?? null;
  const listeners = new Set<(reduced: boolean) => void>();

  const evaluate = () =>
    resolveMotionPreference(userSetting, query.matches).reduceMotion;

  const onQueryChange = () => {
    const reduced = evaluate();
    listeners.forEach((listener) => listener(reduced));
  };
  query.addEventListener("change", onQueryChange);

  return {
    isReduced: evaluate,
    source() {
      return resolveMotionPreference(userSetting, query.matches).source;
    },
    setUserSetting(setting) {
      userSetting = setting;
      onQueryChange();
    },
    subscribe(listener) {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
    dispose() {
      query.removeEventListener("change", onQueryChange);
      listeners.clear();
    },
  };
}
