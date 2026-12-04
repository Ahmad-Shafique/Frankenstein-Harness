/* K0 M4/1 fixture loader.
   Loads the byte-identical copies of tests/fixtures/m4/contracts/ living in
   ../fixtures/ (contract M4/1, manifest SHA
   ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581).
   The authoritative fixtures stay in tests/; this loader never edits them. */

export const CONTRACT_VERSION = "M4/1";
export const CONTRACT_MANIFEST_SHA =
  "ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581";

const AREAS = ["identifiers", "capabilities", "review", "cursor", "idempotency", "notifications"];
const CASES = ["active", "completion", "stale", "duplicate", "denied"];

/** area -> caseClass -> envelope */
const envelopes = new Map();
let loadPromise = null;

export function loadFixtures() {
  if (loadPromise) return loadPromise;
  loadPromise = (async () => {
    for (const area of AREAS) {
      const perCase = new Map();
      for (const caseClass of CASES) {
        // Relative to this module (not the document) so the loader works from
        // any document path, including the WebView2 virtual host sub-paths.
        const url = new URL(`../fixtures/${area}/${caseClass}.json`, import.meta.url);
        const response = await fetch(url);
        if (!response.ok) {
          throw new Error(`Fixture ${area}/${caseClass}.json failed to load: ${response.status}`);
        }
        perCase.set(caseClass, await response.json());
      }
      envelopes.set(area, perCase);
    }
    return envelopes;
  })();
  return loadPromise;
}

export function fixture(area, caseClass) {
  const perCase = envelopes.get(area);
  if (!perCase) throw new Error(`Fixtures not loaded (area ${area}).`);
  return perCase.get(caseClass);
}

/** Aggregate the identifier fixtures into the demo host + thread world. */
export function deriveHostsAndThreads() {
  const hosts = new Map();
  const threads = new Map();

  for (const caseClass of CASES) {
    const input = fixture("identifiers", caseClass).input;
    for (const host of input.hosts ?? []) {
      hosts.set(host.environmentId, host);
    }
    for (const thread of input.threads ?? []) {
      // First sight wins; later fixtures only enrich segments already present.
      const key = thread.threadKey.environmentId + "/" + thread.threadKey.localThreadId;
      if (!threads.has(key)) threads.set(key, thread);
    }
  }
  return { hosts, threads };
}

/** Aggregate the capabilities fixtures into per-instance catalogs. */
export function deriveInstanceCatalogs() {
  const instances = new Map();
  for (const caseClass of CASES) {
    const input = fixture("capabilities", caseClass).input;
    for (const instance of input.instances ?? []) {
      if (!instances.has(instance.harnessInstanceId)) {
        instances.set(instance.harnessInstanceId, instance);
      }
    }
  }
  return instances;
}

/**
 * Display label per the identifiers contract: unique friendly names render as
 * themselves; duplicates get the non-secret suffix from the environmentId.
 * K0 open question answered: "<friendlyName> (<suffix>)", suffix = last 4 hex
 * chars of environmentId.
 */
export function computeDisplayLabels(hosts) {
  const counts = new Map();
  for (const host of hosts.values()) {
    counts.set(host.friendlyName, (counts.get(host.friendlyName) ?? 0) + 1);
  }
  const labels = new Map();
  for (const host of hosts.values()) {
    labels.set(
      host.environmentId,
      counts.get(host.friendlyName) > 1
        ? `${host.friendlyName} (${host.environmentId.slice(-4)})`
        : host.friendlyName
    );
  }
  return labels;
}

/** Plain-language rendering of capability/model unavailability reason codes. */
const REASON_TEXT = {
  instance_quota_exhausted_until_2026_12_05: "Quota exhausted until Dec 5",
  instance_quota_exhausted_until_2026_12_05_lower: "Quota exhausted until Dec 5",
  handoff_requires_target_bridge_ready: "Target harness bridge is not ready yet",
  acp_adapter_does_not_expose_interrupt: "This harness cannot interrupt a running turn",
  desktop_controller_owns_interrupt: "The desktop app owns Stop for this harness",
};

export function reasonToText(reason) {
  if (!reason) return "";
  const key = reason.replaceAll("-", "_").toLowerCase();
  if (REASON_TEXT[key]) return REASON_TEXT[key];
  if (key.startsWith("instance_quota_exhausted_until_")) {
    const date = reason.slice("instance_quota_exhausted_until_".length);
    return `Quota exhausted until ${date.replaceAll("-", " ")}`;
  }
  if (key.endsWith("_until_")) return reason;
  return reason.replaceAll("_", " ");
}

/** Harness display names: the harness's own name (no vendor chrome). */
const HARNESS_NAMES = {
  codex: "Codex",
  claude_code: "Claude Code",
  deepseek_harness: "DeepSeek Harness",
  kimi_desktop: "Kimi Desktop",
  zcode: "ZCode",
};

export function harnessName(kind) {
  return HARNESS_NAMES[kind] ?? kind;
}
