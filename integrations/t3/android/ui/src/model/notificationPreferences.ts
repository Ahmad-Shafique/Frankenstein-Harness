/**
 * Notification preferences — N1 adoption of P1's contract (README.md §N1 adoption 1).
 *
 * Three independent toggles (questions / approvals / completedWork) per account+device,
 * opt-in defaults (all OFF) + constant generic lock-screen preview ON. Every change is
 * persisted through P1's fail-closed store and hands the new record to the caller's
 * re-register hook (ANDROID-CONFIG §5: re-register with the relay on every change).
 *
 * Durable persistence (AsyncStorage/SharedPreferences) is supplied by the app shell at
 * integration; tests use P1's createInMemoryPersistence.
 */
import {
  createPreferenceStore,
  defaultPreferences,
  preferenceEnabledForKind,
  withPreference,
  type PreferencePersistence,
  type PreferenceStore,
} from "../../../notifications/core/preferences.ts";
import type {
  NotificationCategory,
  NotificationPreferences,
} from "../../../notifications/core/types.ts";

export interface NotificationPreferencesModel {
  readonly get: () => NotificationPreferences;
  /** One toggle: questions / approvals / completedWork (never the preview flag). */
  readonly toggle: (
    category: NotificationCategory,
    enabled: boolean,
  ) => NotificationPreferences;
  /** Row state for the three settings rows (M4-19). */
  readonly isEnabled: (category: NotificationCategory) => boolean;
}

export interface NotificationPreferencesOptions {
  readonly persistence: PreferencePersistence;
  readonly accountId: string;
  readonly deviceId: string;
  /** Called after every persisted change with the new preferences (relay re-registration). */
  readonly onPreferenceChanged?: (preferences: NotificationPreferences) => void;
}

export function createNotificationPreferencesModel(
  options: NotificationPreferencesOptions,
): NotificationPreferencesModel {
  const store: PreferenceStore = createPreferenceStore(options.persistence);
  let current = store.get(options.accountId, options.deviceId);
  const persist = (next: NotificationPreferences): NotificationPreferences => {
    current = store.set(options.accountId, options.deviceId, next).preferences;
    options.onPreferenceChanged?.(current);
    return current;
  };
  return {
    get: () => current,
    toggle(category, enabled) {
      const kind = category;
      return persist(withPreference(current, kind, enabled));
    },
    isEnabled(category) {
      return preferenceEnabledForKind(category, current);
    },
  };
}

/** Defaults for first-run UI rows (all OFF, preview ON) — surfaced for the settings sheet. */
export function initialPreferencesForDisplay(): NotificationPreferences {
  return defaultPreferences();
}
