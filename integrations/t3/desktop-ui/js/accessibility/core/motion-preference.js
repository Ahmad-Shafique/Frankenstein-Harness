/**
 * U1 motion preference — reduced-motion precedence resolver.
 *
 * Implements references-u1.md section 8 + workflow/tokens.md section 4:
 *  - an EXPLICIT in-app user setting wins over the OS ("Reduce motion" /
 *    Windows "Animation effects"),
 *  - with no explicit setting, follow the system preference,
 *  - under reduced motion every state change is instant; only opacity fades
 *    of at most 120 ms are permitted.
 *
 * Pure module: no imports.
 */
export function resolveMotionPreference(explicit, systemPrefersReduced) {
    if (explicit === "reduce")
        return { reduceMotion: true, source: "user" };
    if (explicit === "no_preference")
        return { reduceMotion: false, source: "user" };
    // Anything else (null/undefined/unknown string) follows the system.
    return { reduceMotion: systemPrefersReduced, source: "system" };
}
/** State-change animation duration: 0 ms under reduced motion. */
export function stateChangeDurationMs(baseMs, reduceMotion) {
    return reduceMotion ? 0 : baseMs;
}
/** tokens.md: the ONLY permitted reduced-motion animation is an opacity fade
 * of at most 120 ms; helpers should pass base 120 for opacity fades. */
export const OPACITY_FADE_MAX_MS = 120;
export function opacityFadeMs(reduceMotion, baseMs = OPACITY_FADE_MAX_MS) {
    return reduceMotion ? 0 : Math.min(baseMs, OPACITY_FADE_MAX_MS);
}
/** Duration for a sheet/drawer slide (tokens.md --ch-motion-sheet 280 ms). */
export const SHEET_SLIDE_MS = 280;
/** Normalized curve token for web (tokens.md --ch-ease). */
export const EASE_CURVE = "cubic-bezier(0.2, 0, 0, 1)";
