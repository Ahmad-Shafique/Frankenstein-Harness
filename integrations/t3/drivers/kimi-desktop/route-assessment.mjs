const DESKTOP_PRODUCT = "kimi-work-desktop";
const CLI_PRODUCT = "kimi-code-cli";

const DESKTOP_REQUIREMENTS = Object.freeze([
  "accountSignedIn",
  "qualifyingMembership",
  "controllerPaired",
  "transportProtocolObserved",
]);

/**
 * Classify the requested Kimi product and report safe prerequisites for D4.
 * This never contacts Kimi, reads credentials, or claims a live connection.
 */
export function assessKimiRoute({ product, evidence = {} } = {}) {
  if (product === CLI_PRODUCT) {
    return Object.freeze({
      product,
      route: "t3-acp-cli",
      readiness: "separate-capability",
      matchesDesktopCard: false,
      missing: Object.freeze([]),
      reason: "T3's Kimi ACP route manages Kimi Code CLI sessions, not Kimi Work desktop tasks.",
    });
  }

  if (product !== DESKTOP_PRODUCT) {
    return Object.freeze({
      product: product ?? null,
      route: null,
      readiness: "unsupported-product",
      matchesDesktopCard: false,
      missing: Object.freeze([]),
      reason: "The observed desktop route is specific to the Kimi Work desktop product.",
    });
  }

  const missing = DESKTOP_REQUIREMENTS.filter((requirement) => evidence[requirement] !== true);
  const accountPrerequisites = missing.filter((requirement) =>
    ["accountSignedIn", "qualifyingMembership", "controllerPaired"].includes(requirement),
  );

  return Object.freeze({
    product,
    route: "same-account-remote-control",
    readiness:
      accountPrerequisites.length > 0
        ? "blocked"
        : missing.length > 0
          ? "probe-ready"
          : "binding-ready",
    matchesDesktopCard: true,
    missing: Object.freeze(missing),
    reason:
      missing.length === 0
        ? "Prerequisite evidence is present; the live same-task round trip still needs its own receipt."
        : "Do not bind or probe the desktop route until its listed prerequisites are verified.",
  });
}

export const KIMI_DESKTOP_ROUTE_REQUIREMENTS = DESKTOP_REQUIREMENTS;
