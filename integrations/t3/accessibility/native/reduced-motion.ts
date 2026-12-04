/**
 * U1 native reduced-motion hook — Android AccessibilityManager adapter.
 *
 * Follows the OS "Remove animations" setting via RN's AccessibilityInfo
 * (reduceMotionChanged), with the same explicit-setting precedence as web
 * (core/motion-preference.ts). N1 gates `threadListAnimations` and sheet
 * transitions with `isReduced()` (references-u1.md section 8: lists never
 * move or pulse rows; state changes are instant).
 */

import {
  resolveMotionPreference,
  type ExplicitMotionSetting,
} from "../core/motion-preference.ts";

/** Structural surface of RN's AccessibilityInfo used here. */
export interface NativeMotionAccessibilityInfo {
  isReduceMotionEnabled(callback: (result: boolean) => void): void;
  addEventListener(
    eventName: "reduceMotionChanged",
    handler: (reduced: boolean) => void,
  ): { remove(): void };
}

export interface NativeReducedMotionOptions {
  accessibilityInfo: NativeMotionAccessibilityInfo;
  /** Persisted in-app setting, if the app exposes one. */
  initialUserSetting?: ExplicitMotionSetting;
}

export interface NativeReducedMotion {
  /** Async initial read (call once on mount; also subscribes). */
  load(): Promise<boolean>;
  /** Synchronous last-known value (false until load() resolves). */
  isReduced(): boolean;
  source(): "user" | "system";
  setUserSetting(setting: ExplicitMotionSetting): void;
  /** Subscribe to changes; returns unsubscribe. */
  subscribe(listener: (reduced: boolean) => void): () => void;
  dispose(): void;
}

export function createNativeReducedMotion(
  options: NativeReducedMotionOptions,
): NativeReducedMotion {
  let userSetting: ExplicitMotionSetting =
    options.initialUserSetting ?? null;
  let systemReduced = false;
  let loaded = false;
  const listeners = new Set<(reduced: boolean) => void>();

  const evaluate = () =>
    resolveMotionPreference(userSetting, systemReduced).reduceMotion;

  const emit = () => {
    const reduced = evaluate();
    listeners.forEach((listener) => listener(reduced));
  };

  const subscription = options.accessibilityInfo.addEventListener(
    "reduceMotionChanged",
    (reduced) => {
      systemReduced = reduced;
      loaded = true;
      emit();
    },
  );

  return {
    load() {
      return new Promise<boolean>((resolve) => {
        options.accessibilityInfo.isReduceMotionEnabled((reduced) => {
          systemReduced = reduced;
          loaded = true;
          const value = evaluate();
          resolve(value);
          emit();
        });
      });
    },
    isReduced() {
      return loaded ? evaluate() : false;
    },
    source() {
      return resolveMotionPreference(userSetting, systemReduced).source;
    },
    setUserSetting(setting) {
      userSetting = setting;
      emit();
    },
    subscribe(listener) {
      listeners.add(listener);
      listener(evaluate());
      return () => listeners.delete(listener);
    },
    dispose() {
      subscription.remove();
      listeners.clear();
    },
  };
}
