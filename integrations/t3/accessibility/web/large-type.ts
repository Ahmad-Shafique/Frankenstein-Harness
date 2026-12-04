/**
 * U1 web large-type adapter — effective font-scale observation.
 *
 * Windows text scaling and browser text-size settings change the ROOT font
 * size; the transcript/rem-based UI scales with it. This adapter watches the
 * document element's computed font size and feeds core/shouldStackActions so
 * review actions stack at 200% (M4-18).
 *
 * C1 call site: ReviewActions container — recompute on change + resize
 * (see integration-patches.md).
 */

import {
  effectiveFontScale,
  shouldStackActions,
  type StackDecision,
} from "../core/large-type.ts";

export interface LargeTypeObserverOptions {
  doc?: Document;
  /** Element whose width bounds the action row (the content column). */
  container: HTMLElement;
  /** Element(s) whose natural (100%) width is measured for the action row. */
  rowElement: HTMLElement;
  horizontalPaddingPx?: number;
  onChange?: (decision: StackDecision, fontScale: number) => void;
}

export interface LargeTypeObserver {
  fontScale(): number;
  decision(): StackDecision;
  /** Re-measure now (also called automatically on resize/font change). */
  update(): StackDecision;
  dispose(): void;
}

export function observeLargeType(
  options: LargeTypeObserverOptions,
): LargeTypeObserver {
  const doc = options.doc ?? document;
  const root = doc.documentElement;

  const measure = (): { scale: number; decision: StackDecision } => {
    const rootFontPx = parseFloat(getComputedStyle(root).fontSize) || 16;
    const scale = effectiveFontScale(rootFontPx);
    const rowWidth = options.rowElement.getBoundingClientRect().width || 0;
    const containerWidth = options.container.getBoundingClientRect().width || 0;
    const decision = shouldStackActions({
      fontScale: scale,
      rowWidthPx: rowWidth,
      containerWidthPx: containerWidth,
      horizontalPaddingPx: options.horizontalPaddingPx,
    });
    return { scale, decision };
  };

  let current = measure();
  const notify = () => options.onChange?.(current.decision, current.scale);

  const observer =
    typeof ResizeObserver !== "undefined"
      ? new ResizeObserver(() => {
          current = measure();
          notify();
        })
      : null;
  observer?.observe(root);
  observer?.observe(options.container);

  return {
    fontScale() {
      return current.scale;
    },
    decision() {
      return current.decision;
    },
    update() {
      current = measure();
      notify();
      return current.decision;
    },
    dispose() {
      observer?.disconnect();
    },
  };
}

/** Stacking helper for CSS-driven layouts: returns the class the row should carry. */
export function stackClassFor(decision: StackDecision): "ch-actions-row" | "ch-actions-stack" {
  return decision.stacked ? "ch-actions-stack" : "ch-actions-row";
}
