/**
 * Deep-link tap routing — N1 adoption of P1's contract (README.md §N1 adoption 3).
 *
 * P1 `resolveTap` decides the action (auth gate first; revocation/account isolation
 * refuse; unknown environment degrades to the inbox; stale targets open CURRENT state).
 * This adapter maps the resolution to the N1 navigation intent and attaches the reading
 * anchor from the current read position — a tap NEVER advances the read anchor (R1 owns
 * read mutations); the anchor is passed through unchanged.
 */
import {
  resolveTap,
  type DeviceSession,
  type RegistryLookup,
} from "../../../notifications/core/deep-link.ts";
import type { ThreadKey } from "../contract/types.ts";
import type { ReadPosition } from "../contract/types.ts";

export type TapNavigationIntent =
  | {
      readonly kind: "open_thread";
      readonly threadKey: ThreadKey;
      /** Focus/scroll anchor = the first unseen item (U1 §4); never past skipped content. */
      readonly anchorSequence: number | null;
      readonly staleTarget: boolean;
      readonly lastStateConfirmed: boolean;
    }
  | { readonly kind: "inbox"; readonly reason: string }
  | { readonly kind: "reauth"; readonly reason: string }
  | { readonly kind: "refused"; readonly reason: string };

export function resolveTapNavigation(input: {
  readonly uri: string;
  readonly session: DeviceSession;
  readonly lookup: RegistryLookup;
  /** The thread's current read position (for the anchor); null when the thread is unknown locally. */
  readonly readPosition: ReadPosition | null;
  readonly transcriptTailSequence?: number | null;
}): TapNavigationIntent {
  const resolution = resolveTap(input.uri, input.session, input.lookup);
  switch (resolution.action) {
    case "open_thread_current_state": {
      if (!resolution.target) {
        return { kind: "inbox", reason: resolution.reason ?? "no_target" };
      }
      const target = resolution.target;
      // Anchor: unseen anchor → first-unseen → tail (readPosition.deepLinkOpenSequence
      // semantics); computed WITHOUT mutating the stored read position.
      const anchor =
        input.readPosition?.unseenAnchorSequence ??
        input.readPosition?.lastReadEventSequence ??
        input.transcriptTailSequence ??
        null;
      return {
        kind: "open_thread",
        threadKey: target.threadKey,
        anchorSequence: anchor,
        staleTarget: target.staleTarget,
        lastStateConfirmed: target.lastStateConfirmed,
      };
    }
    case "require_reauth":
      return { kind: "reauth", reason: resolution.reason ?? "auth_required" };
    case "refuse_denied":
      return { kind: "refused", reason: resolution.reason ?? "denied" };
  }
}
