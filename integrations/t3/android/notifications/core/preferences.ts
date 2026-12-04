/**
 * P1 preference model — three independent alert toggles per account+device.
 *
 * Owner: card P1. Mapped to the M4/1 notifications schema
 * (`docs/contracts/m4/schemas/notifications.schema.json` →
 * NotificationPreferences): questionsEnabled / approvalsEnabled /
 * completedWorkEnabled / genericLockScreenPreview. There is deliberately NO
 * fourth toggle: recovery decisions ride the approval channel (P1 decision,
 * recorded in the receipt) and failures ride completed_work.
 *
 * Persistence is per account+device via an injected persistence adapter, so
 * N1 can back it with AsyncStorage/SharedPreferences while this core stays
 * pure and Node-testable. Defaults are opt-in (all three alerts OFF) per
 * M4-19 "Opt into ... alerts independently", with the privacy-preserving
 * generic lock-screen preview default ON (fail closed).
 *
 * Pure module: no imports, no DOM, no React Native.
 */

import type { NotificationCategory, NotificationPreferences } from "./types.ts";

/** Schema version of the persisted record; bump on any shape change. */
export const PREFERENCES_SCHEMA_VERSION = 1;

/** Defaults: opt-in alerts (M4-19), generic lock-screen preview ON (privacy). */
export function defaultPreferences(): NotificationPreferences {
  return {
    questionsEnabled: false,
    approvalsEnabled: false,
    completedWorkEnabled: false,
    genericLockScreenPreview: true,
  };
}

/** The M4/1 dispatch context carries the preferences object directly. */
export function preferenceEnabledFor(
  category: NotificationCategory,
  preferences: NotificationPreferences,
): boolean {
  if (category === "question") return preferences.questionsEnabled;
  if (category === "approval") return preferences.approvalsEnabled;
  return preferences.completedWorkEnabled;
}

/**
 * Recovery decisions are approvals for alerting purposes (P1 decision): the
 * user must answer them, they pause the thread exactly like approvals, and
 * M4/1 has exactly three categories. Distinguish them in presentation via the
 * U1 string "needs a decision." — not via a fourth channel.
 */
export function preferenceEnabledForKind(
  kind: NotificationCategory | "recovery_decision",
  preferences: NotificationPreferences,
): boolean {
  return preferenceEnabledFor(kind === "recovery_decision" ? "approval" : kind, preferences);
}

/** Pure toggle; returns a new object (never mutates the stored record). */
export function withPreference(
  preferences: NotificationPreferences,
  category: NotificationCategory,
  enabled: boolean,
): NotificationPreferences {
  if (category === "question") return { ...preferences, questionsEnabled: enabled };
  if (category === "approval") return { ...preferences, approvalsEnabled: enabled };
  return { ...preferences, completedWorkEnabled: enabled };
}

/** Persisted record: preferences are scoped per account+device (M4-19). */
export interface StoredPreferenceRecord {
  schemaVersion: number;
  accountId: string;
  deviceId: string;
  preferences: NotificationPreferences;
}

export function serializePreferences(record: StoredPreferenceRecord): string {
  return JSON.stringify(record);
}

/** Storage key convention N1 must use: `<accountId>/<deviceId>`. */
export function preferenceStoreKey(accountId: string, deviceId: string): string {
  return `${accountId}/${deviceId}`;
}

/**
 * N1 injects this edge (AsyncStorage, SharedPreferences, or an in-memory map
 * in tests). Read returns the stored JSON string or null.
 */
export interface PreferencePersistence {
  read(storeKey: string): string | null;
  write(storeKey: string, json: string): void;
}

export interface PreferenceStore {
  get(accountId: string, deviceId: string): NotificationPreferences;
  set(accountId: string, deviceId: string, preferences: NotificationPreferences): StoredPreferenceRecord;
}

/**
 * Fail-closed store: a missing or corrupt record falls back to the safe
 * defaults (alerts off, generic preview on) rather than throwing or leaking.
 */
export function createPreferenceStore(persistence: PreferencePersistence): PreferenceStore {
  const parse = (json: string | null): NotificationPreferences => {
    if (json == null) return defaultPreferences();
    try {
      const parsed = JSON.parse(json) as Partial<StoredPreferenceRecord>;
      if (
        parsed.schemaVersion !== PREFERENCES_SCHEMA_VERSION ||
        typeof parsed.preferences !== "object" ||
        parsed.preferences === null ||
        typeof (parsed.preferences as NotificationPreferences).questionsEnabled !== "boolean" ||
        typeof (parsed.preferences as NotificationPreferences).approvalsEnabled !== "boolean" ||
        typeof (parsed.preferences as NotificationPreferences).completedWorkEnabled !== "boolean" ||
        typeof (parsed.preferences as NotificationPreferences).genericLockScreenPreview !== "boolean"
      ) {
        return defaultPreferences();
      }
      return {
        questionsEnabled: (parsed.preferences as NotificationPreferences).questionsEnabled,
        approvalsEnabled: (parsed.preferences as NotificationPreferences).approvalsEnabled,
        completedWorkEnabled: (parsed.preferences as NotificationPreferences).completedWorkEnabled,
        genericLockScreenPreview: (parsed.preferences as NotificationPreferences).genericLockScreenPreview,
      };
    } catch {
      return defaultPreferences();
    }
  };

  return {
    get(accountId, deviceId) {
      return parse(persistence.read(preferenceStoreKey(accountId, deviceId)));
    },
    set(accountId, deviceId, preferences) {
      const record: StoredPreferenceRecord = {
        schemaVersion: PREFERENCES_SCHEMA_VERSION,
        accountId,
        deviceId,
        preferences,
      };
      persistence.write(preferenceStoreKey(accountId, deviceId), serializePreferences(record));
      return record;
    },
  };
}

/** In-memory adapter for tests / preload; N1 supplies the durable one. */
export function createInMemoryPersistence(initial?: Record<string, string>): PreferencePersistence {
  const map = new Map<string, string>(Object.entries(initial ?? {}));
  return {
    read: (key) => map.get(key) ?? null,
    write: (key, json) => {
      map.set(key, json);
    },
  };
}
