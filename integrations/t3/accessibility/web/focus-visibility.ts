/**
 * U1 focus-visibility utilities — the 2 px accent ring from tokens.md §5.
 *
 * Rule (references-u1.md §5): every interactive element shows a visible
 * keyboard focus ring in BOTH themes; `outline: none` without replacement is
 * a defect; touch may suppress the ring for touch-initiated focus only
 * (handled via :focus-visible); Windows High Contrast temporarily overrides
 * the ring color with the system Highlight color (M4-18 / U1 decision on
 * V0 open question #1).
 *
 * C1 injects `buildFocusRingCss()` once (App bootstrap / spike script) with
 * the packaged token values; the CSS uses the custom properties so a theme
 * swap is automatic.
 */

export interface FocusRingOptions {
  /** Light-theme ring color (tokens.md --ch-focus light). */
  accentLight: string;
  /** Dark-theme ring color (tokens.md --ch-focus dark). */
  accentDark: string;
  widthPx?: number;
  offsetPx?: number;
}

export const DEFAULT_FOCUS_RING: FocusRingOptions = {
  accentLight: "#C15F3C",
  accentDark: "#D97757",
  widthPx: 2,
  offsetPx: 2,
};

/** Selector group covering every interactive surface in the walkthrough
 * (states.md regions): rows, chips, buttons, fields, model rows, tabs. */
const INTERACTIVE = [
  "a",
  "button",
  "[role='button']",
  "[role='checkbox']",
  "[role='menuitem']",
  "[role='option']",
  "[role='tab']",
  "[role='row'][tabindex]",
  "[tabindex]:not([tabindex='-1'])",
  "input",
  "select",
  "textarea",
  "summary",
].join(",\n  ");

/** Build the full ring CSS (idempotent string; inject via applyFocusRing). */
export function buildFocusRingCss(
  options: FocusRingOptions = DEFAULT_FOCUS_RING,
): string {
  const width = options.widthPx ?? DEFAULT_FOCUS_RING.widthPx;
  const offset = options.offsetPx ?? DEFAULT_FOCUS_RING.offsetPx;
  return `
:root {
  --ch-focus-width: ${width}px;
  --ch-focus-offset: ${offset}px;
  --ch-focus: ${options.accentLight};
}
[data-theme="dark"] { --ch-focus: ${options.accentDark}; }
@media (prefers-color-scheme: dark) {
  [data-theme="system"], :root:not([data-theme]) { --ch-focus: ${options.accentDark}; }
}
${INTERACTIVE} {
  outline: none;
}
${INTERACTIVE}:focus-visible {
  outline: var(--ch-focus-width) solid var(--ch-focus);
  outline-offset: var(--ch-focus-offset);
}
/* Clay-filled controls: the offset gap shows the canvas between button and ring. */
[aria-pressed="true"]:focus-visible,
.ch-accent-fill:focus-visible {
  outline-color: var(--ch-focus);
}
/* Windows High Contrast takes precedence: system Highlight, never a theme hex. */
@media (forced-colors: active) {
  ${INTERACTIVE}:focus-visible {
    outline-color: Highlight;
  }
}
`;
}

const STYLE_ID = "ch-focus-ring";

/** Inject the ring CSS once. Safe to call repeatedly (idempotent). */
export function applyFocusRing(
  doc: Document,
  options: FocusRingOptions = DEFAULT_FOCUS_RING,
): HTMLStyleElement {
  const existing = doc.getElementById(STYLE_ID);
  if (existing && existing instanceof HTMLStyleElement) {
    existing.textContent = buildFocusRingCss(options);
    return existing;
  }
  const style = doc.createElement("style");
  style.id = STYLE_ID;
  style.textContent = buildFocusRingCss(options);
  doc.head.appendChild(style);
  return style;
}
