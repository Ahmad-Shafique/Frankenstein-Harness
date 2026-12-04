/**
 * P1 reference adapter: build an H1-shaped registry lookup from a fixture.
 *
 * Owner: card P1. The fixture (fixtures/registry-fixture.json) mirrors the
 * integrated H1 environment registry's projections —
 * src/Coordinator/M4/Environments/M4EnvironmentRegistryModels.cs
 * (M4EnvironmentHostListing / viewer metadata / thread state) — and the
 * adapter enforces the same authorization ORDER the registry does:
 * environment known → account owns it → viewer grant status. N1 replaces this
 * adapter with the real bridge; the decision/routing cores never change.
 *
 * Pure module: no imports, no DOM, no React Native. Node-testable.
 */

import type { RegistryLookup, RegistryLookupResult } from "./deep-link.ts";
import type { ThreadGroup, ThreadKey } from "./types.ts";

export interface RegistryFixtureHost {
  environmentId: string;
  ownerAccountId: string;
  friendlyName: string;
  displayLabel: string;
  connectionStatus: "online" | "offline" | "reconnecting" | "unauthorized";
  lastConfirmedAt: string;
  lastStateConfirmed: boolean;
}

export interface RegistryFixtureViewer {
  accountId: string;
  clientId: string;
  status: "active" | "pending_approval" | "revoked";
}

export interface RegistryFixtureThreadState {
  group: ThreadGroup;
  pendingDecisionIds: string[];
  latestCompletionId: string | null;
  reviewedCompletionId: string | null;
  currentSequence: number;
}

export interface RegistryFixture {
  hosts: RegistryFixtureHost[];
  viewers: Record<string, RegistryFixtureViewer>;
  /** Keyed by `<environmentId>/<localThreadId>`. */
  threads: Record<string, RegistryFixtureThreadState>;
}

export function compositeKey(threadKey: ThreadKey): string {
  return `${threadKey.environmentId}/${threadKey.localThreadId}`;
}

/** Authorization order mirrors the H1 registry: env → account → viewer. */
export function createRegistryLookup(fixture: RegistryFixture): RegistryLookup {
  return (threadKey, signedInAccountId, viewerTokenId) => {
    const host = fixture.hosts.find((entry) => entry.environmentId === threadKey.environmentId);
    if (host === undefined) {
      return {
        found: false,
        denialReasonCode: "environment_not_found",
        listing: null,
        threadState: null,
        viewerStatus: null,
      };
    }
    if (signedInAccountId == null || signedInAccountId !== host.ownerAccountId) {
      return {
        found: false,
        denialReasonCode: "account_mismatch",
        listing: null,
        threadState: null,
        viewerStatus: null,
      };
    }
    const viewer =
      viewerTokenId != null ? fixture.viewers[viewerTokenId] ?? null : null;
    const viewerStatus = viewer?.status ?? "revoked"; // unknown token fails closed
    return {
      found: true,
      denialReasonCode: null,
      listing: {
        connectionStatus: host.connectionStatus,
        lastConfirmedAt: host.lastConfirmedAt,
        lastStateConfirmed: host.lastStateConfirmed,
      },
      threadState: fixture.threads[compositeKey(threadKey)] ?? null,
      viewerStatus,
    };
  };
}
