/**
 * Deep-link tap routing — N1 adoption of P1's contract (README.md §N1 adoption 3).
 *
 * P1 `resolveTap` decides the action (auth gate first; revocation/account isolation
 * refuse; unknown environment degrades to the inbox; stale targets open CURRENT state).
 * This adapter maps the resolution to the N1 navigation intent and derives its landing
 * sequence from the matching screen's read position/transcript — a tap NEVER advances the
 * read anchor (R1 owns read mutations).
 */
import {
  resolveTap,
  type DeviceSession,
  type RegistryLookup,
} from "../../../notifications/core/deep-link.ts";
import type { ThreadKey } from "../contract/types.ts";
import type { ReadPosition } from "../contract/types.ts";
import { deepLinkOpenSequence, type TranscriptItem } from "./readPosition.ts";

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
  /** Current screen thread; local reading state is usable only when this composite key matches the tap target. */
  readonly screenThreadKey?: ThreadKey | null;
  /** The screen's current read position; snapshotted before resolving current host state. */
  readonly readPosition: ReadPosition | null;
  /** Items for screenThreadKey, when its local transcript is available. */
  readonly transcriptItems?: readonly TranscriptItem[] | null;
}): TapNavigationIntent {
  // Keep the tap's original local read/transcript snapshot even if current-state lookup
  // causes the screen's live objects to advance while the same tap is being resolved.
  const originalReadPosition = input.readPosition == null
    ? null
    : { ...input.readPosition, threadKey: { ...input.readPosition.threadKey } };
  const originalScreenThreadKey = input.screenThreadKey == null
    ? null
    : { ...input.screenThreadKey };
  const originalTranscriptItems = input.transcriptItems == null
    ? null
    : input.transcriptItems.map((item) => ({ ...item }));

  const resolution = resolveTap(input.uri, input.session, input.lookup);
  switch (resolution.action) {
    case "open_thread_current_state": {
      if (!resolution.target) {
        return { kind: "inbox", reason: resolution.reason ?? "no_target" };
      }
      const target = resolution.target;
      const screenMatchesTarget = originalScreenThreadKey !== null &&
        sameThreadKey(originalScreenThreadKey, target.threadKey);
      const targetReadPosition = screenMatchesTarget && originalReadPosition !== null &&
        sameThreadKey(originalReadPosition.threadKey, target.threadKey)
        ? originalReadPosition
        : null;
      const targetTranscript = screenMatchesTarget ? originalTranscriptItems : null;
      // Reuse R1's rule for an explicit anchor or the first transcript item after the
      // original read cursor. Without matching local items, the resolved target sequence
      // is its own current tail (never the selected screen's tail).
      const anchor = targetReadPosition !== null && targetTranscript !== null && targetTranscript.length > 0
        ? deepLinkOpenSequence(targetReadPosition, targetTranscript)
        : targetReadPosition?.unseenAnchorSequence ?? target.sequence;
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

function sameThreadKey(left: ThreadKey, right: ThreadKey): boolean {
  return left.environmentId === right.environmentId &&
    left.localThreadId === right.localThreadId;
}
