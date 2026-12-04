/**
 * Native ID scoping for the Claude driver.
 *
 * Per A0's observation (integrations/t3/host/MODULE-MANIFEST.md §5): every
 * native thread/turn ID is scoped by harness instance
 * (`acpScopedNativeId(instanceId, nativeId)` pattern) so two Claude Code
 * instances never share sessions. The raw native session ID is the
 * claude-agent-sdk session UUID; the scope key is what our bridge stores.
 */

import type { ExecutionSegmentBinding, ThreadKey } from "./contract.ts";

/** Storage key for a native session: instance-scoped, non-secret. */
export function scopedNativeId(harnessInstanceId: string, nativeId: string): string {
  return `${harnessInstanceId}:${nativeId}`;
}

/** Continuation/resume group key: the instance's config identity decides
 * which native sessions are resumable together (same CLAUDE_CONFIG_DIR). */
export function claudeContinuationKey(configDir: string): string {
  return `claude-agent-sdk:${normalizeConfigDir(configDir)}`;
}

function normalizeConfigDir(configDir: string): string {
  const trimmed = configDir.replace(/[\\/]+$/, "").toLowerCase();
  return trimmed.length > 0 ? trimmed : "$home";
}

/** Pull the raw native session id back out of a scope key (diagnostics). */
export function unscopedNativeId(scopeKey: string): string {
  const index = scopeKey.indexOf(":");
  return index >= 0 ? scopeKey.slice(index + 1) : scopeKey;
}

export function threadKeyId(threadKey: ThreadKey): string {
  return `${threadKey.environmentId}/${threadKey.localThreadId}`;
}

/** Resolve the active native binding for an instance from a segment list
 * (active segment first, then prior segments — same native session may be
 * resumed across segments; turn ids differ per turn). Returns the RAW
 * native ids plus the storage scope key. */
export function resolveNativeBinding(
  segments: { active: ExecutionSegmentBinding; prior?: ExecutionSegmentBinding[] | null },
  harnessInstanceId: string,
): {
  nativeSessionId: string | null;
  nativeTurnId: string | null;
  scopeKey: string | null;
  segmentId: string | null;
} {
  const candidates = [segments.active, ...(segments.prior ?? [])].filter(
    (segment) => segment.harnessInstanceId === harnessInstanceId,
  );
  const segment = candidates[0];
  if (!segment) {
    return { nativeSessionId: null, nativeTurnId: null, scopeKey: null, segmentId: null };
  }
  return {
    nativeSessionId: segment.nativeSessionId,
    nativeTurnId: segment.nativeTurnId ?? null,
    scopeKey: scopedNativeId(segment.harnessInstanceId, segment.nativeSessionId),
    segmentId: segment.segmentId,
  };
}
