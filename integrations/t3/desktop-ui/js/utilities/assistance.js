import { button, element, field, messageOf, status } from "./ui.js";

export const title = "Browser assistance";

const ACTIONS = [
  ["takeover", "Take control"], ["release", "Return control"], ["reconnect", "Reconnect"],
  ["observe", "Observe"], ["capture", "Save redacted evidence"], ["stop", "Stop assistance"],
];

export async function mount(container, context) {
  const notice = status("Checking browser assistance status…");
  const url = element("input", { id: "assistance-url", type: "url", value: "http://127.0.0.1:8765/", "aria-label": "Local page URL" });
  const transferRoot = element("input", { id: "assistance-transfer-root", type: "text", value: "", "aria-label": "Transfer folder" });
  const sendOrigin = element("input", { id: "assistance-send-origin", type: "url", value: "", "aria-label": "Allowed send origin" });
  const ownership = element("div", { id: "assistance-ownership", className: "utility-card", "aria-live": "polite" }, "No active browser assistance");
  const interaction = element("div", { id: "assistance-interaction", className: "utility-card" }, "Start a local check with an explicit URL scope. Transfer and send scopes are optional.");
  const start = button("Start local check", () => act("start"), { primary: true, id: "assistance-start" });
  const controls = element("div", { className: "utility-actions", role: "group", "aria-label": "Browser assistance ownership controls" });
  const actionButtons = new Map();
  for (const [action, label] of ACTIONS) {
    const control = button(label, () => act(action), { id: `assistance-${action}` });
    control.dataset.assistanceAction = action;
    actionButtons.set(action, control);
    controls.append(control);
  }
  const body = element("div", { id: "assistance-form" });
  body.append(notice, field("Local page", url), field("Transfer folder", transferRoot), field("Allowed send origin", sendOrigin),
    ownership, interaction, element("div", { className: "utility-actions" }, start), controls);
  container.replaceChildren(body);
  let runId = null;
  let active = null;
  let busy = false;
  let pollCount = 0;

  function applySession(sessions = []) {
    active = sessions.filter((session) => session.runId === runId && !session.closedAt).at(-1) ?? null;
    pollCount++;
    body.dataset.pollCount = String(pollCount);
    if (!active) {
      ownership.textContent = "No active browser assistance";
      interaction.textContent = "Start a local check with an explicit URL scope. Transfer and send scopes are optional.";
    } else {
      ownership.textContent = active.paused
        ? `Paused · control belongs to ${active.owner === "screen-lock" ? "screen lock" : "you"}`
        : "Active · control belongs to the run";
      const targets = (active.knownReferences ?? []).slice(0, 5).map((reference, index) =>
        `${reference} · ${active.referenceLabels?.[index] ?? "accessible target"}`);
      interaction.replaceChildren(
        element("p", { text: `Interaction ${active.id}` }),
        element("p", { className: "utility-muted", text: `${active.title ?? "Local browser"} · generation ${active.generation} · UI inputs ${active.uiActionCount ?? 0}` }),
        element("p", { text: active.url ?? "No current URL" }),
        ...(targets.length ? [element("p", { className: "utility-muted", text: targets.join("\n") })] : []),
      );
      url.value = active.url ?? url.value;
      transferRoot.value = active.transferRoot ?? "";
      sendOrigin.value = active.allowedSendOrigins?.[0] ?? "";
    }
    start.disabled = !!active || !runId;
    actionButtons.get("takeover").disabled = !active || active.paused;
    actionButtons.get("release").disabled = !active || !active.paused || !["user", "screen-lock"].includes(active.owner);
    actionButtons.get("reconnect").disabled = !active?.targetId;
    for (const action of ["observe", "capture", "stop"]) actionButtons.get(action).disabled = !active;
    if (busy) {
      start.disabled = true;
      for (const control of actionButtons.values()) control.disabled = true;
    }
  }

  async function refresh() {
    if (busy || !runId) return;
    try {
      const reply = await context.client.request("utility.assistance.status", { runId });
      applySession(reply?.assistance ?? []);
      if (pollCount === 1) notice.textContent = messageOf(reply);
      notice.className = "utility-status utility-muted";
    } catch (error) {
      context.reportFailure();
      ownership.textContent = "Coordinator unavailable";
      interaction.textContent = "Reconnect to review the same assistance interaction.";
      notice.textContent = error.message;
      notice.className = "utility-status utility-error";
    }
  }

  async function act(action) {
    if (busy || !runId) return;
    busy = true;
    applySession(active ? [active] : []);
    notice.textContent = `${action[0].toUpperCase()}${action.slice(1)} browser assistance…`;
    try {
      const args = { action, runId };
      if (action === "start") {
        args.url = url.value.trim();
        if (transferRoot.value.trim()) args.transferRoot = transferRoot.value.trim();
        if (sendOrigin.value.trim()) args.sendOrigin = sendOrigin.value.trim();
      }
      const reply = await context.client.request("utility.assistance.action", args);
      notice.textContent = messageOf(reply);
      notice.className = "utility-status utility-success";
      applySession(reply?.assistance ?? (active ? [active] : []));
      await refresh();
    } catch (error) {
      context.reportFailure();
      notice.textContent = error.message;
      notice.className = "utility-status utility-error";
    } finally { busy = false; applySession(active ? [active] : []); }
  }

  try {
    const run = await context.activeRun();
    runId = run?.id ?? null;
    if (!runId) {
      notice.textContent = "Start or select an active run before browser assistance.";
      applySession([]);
    } else await refresh();
  } catch (error) {
    context.reportFailure(); notice.textContent = error.message; notice.className = "utility-status utility-error";
  }
  const timer = runId ? setInterval(refresh, 1000) : null;
  return { dispose() { if (timer) clearInterval(timer); } };
}
