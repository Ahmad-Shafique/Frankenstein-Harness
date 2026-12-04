/**
 * U1 native back/draft-preservation helper (M4-18, states.md persistence).
 *
 * Back must never destroy content:
 *  - back while the keyboard is open: dismiss the keyboard, KEEP the draft,
 *    consume the press (second Back then navigates),
 *  - back with an unsent draft and a visible overlay/sheet: close the
 *    overlay (caller-provided closer), KEEP the draft, consume the press,
 *  - back otherwise: let the system navigate; the draft persists through
 *    ordinary navigation anyway (R1 draft store).
 *
 * N1 wires this in the thread screen composer + model sheet
 * (integration-patches.md). RN's BackHandler is injected; this module is
 * testable in node.
 */

/** Structural surface of RN's BackHandler subscriptions. */
export interface NativeBackHandler {
  addEventListener(eventName: "hardwareBackPress", handler: () => boolean): {
    remove(): void;
  };
}

export interface BackDraftGuardOptions {
  backHandler: NativeBackHandler;
  /** Is the soft keyboard currently open? */
  isKeyboardVisible: () => boolean;
  /** Dismiss the keyboard without clearing the draft. */
  dismissKeyboard: () => void;
  /** True when the thread has an unsent draft. */
  hasUnsavedDraft: () => boolean;
  /** Close a visible overlay (model sheet / drawer), if any. */
  closeOverlay?: () => boolean;
  /** Fires whenever a press was consumed to protect content (probe/log hook). */
  onDraftKept?: (reason: "keyboard" | "overlay") => void;
}

export interface BackDraftGuard {
  /** Start listening; returns the unsubscribe function. */
  subscribe(): () => void;
}

export function createBackDraftGuard(
  options: BackDraftGuardOptions,
): BackDraftGuard {
  const handleBack = (): boolean => {
    if (options.isKeyboardVisible()) {
      options.dismissKeyboard(); // draft preserved by the composer store
      options.onDraftKept?.("keyboard");
      return true; // consume: second Back navigates
    }
    if (options.closeOverlay?.() === true) {
      options.onDraftKept?.("overlay");
      return true;
    }
    // No overlay: navigation proceeds; the unsent draft persists (R1).
    void options.hasUnsavedDraft();
    return false;
  };

  return {
    subscribe() {
      const subscription = options.backHandler.addEventListener(
        "hardwareBackPress",
        handleBack,
      );
      return () => subscription.remove();
    },
  };
}
