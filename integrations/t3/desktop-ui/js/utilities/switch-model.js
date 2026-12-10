import { button, element, field, messageOf, routeKey, status } from "./ui.js";

export const title = "Switch model";

export async function mount(container, context) {
  const notice = status("Loading active run model routes…");
  const current = element("div", { id: "switch-model-current", className: "utility-card" });
  const target = element("select", { id: "switch-model-target", "aria-label": "Model switch target" });
  const route = element("select", { id: "switch-model-route", "aria-label": "Replacement model route" });
  const apply = button("Switch model", applySwitch, { primary: true, id: "switch-model-apply" });
  const body = element("div");
  body.append(notice, current, field("Target (planner, reviewer, or task)", target),
    field("Connection / model", route), element("div", { className: "utility-actions" }, apply));
  container.replaceChildren(body);
  let runId = null;
  let session = null;

  async function load() {
    apply.disabled = true;
    try {
      const listing = await context.client.request("utility.sessions.list");
      const active = (listing?.sessions?.sessions ?? []).find((item) => !item.archived && ["running", "paused"].includes(String(item.lifecycle).toLowerCase()));
      if (!active) {
        runId = null;
        notice.textContent = "There is no active run to switch.";
        notice.className = "utility-status utility-muted";
        current.textContent = messageOf(listing);
        target.replaceChildren(); route.replaceChildren();
        return;
      }
      const opened = await context.client.request("utility.sessions.get", { runId: active.runId, cursor: active.cursor });
      session = opened?.session ?? null;
      runId = session?.runId ?? null;
      if (!session) throw new Error(messageOf(opened));
      const targets = ["planner", "reviewer", ...(session.plan ?? []).map((task) => `task:${task.id}`)];
      target.replaceChildren(...targets.map((value) => element("option", { value, text: value })));
      const routes = session.availableRoutes ?? [];
      route.replaceChildren(...routes.map((item) => element("option", { value: routeKey(item), text: routeKey(item) })));
      if (!routes.length) route.append(element("option", { value: "", text: "No routes are available" }));
      current.replaceChildren(
        element("p", { text: `${session.goal}` }),
        element("p", { className: "utility-muted", text: `Run ${session.runId} · ${session.archived || session.readOnly ? "read-only" : session.lifecycle}` }),
      );
      updateBinding();
      notice.textContent = routes.length ? "The selected route applies on the next eligible turn for this active run." : "No model routes are available for this run.";
      notice.className = "utility-status utility-muted";
      apply.disabled = session.readOnly || session.archived || !routes.length;
    } catch (error) {
      context.reportFailure(); notice.textContent = error.message; notice.className = "utility-status utility-error";
    }
  }

  target.addEventListener("change", updateBinding);
  function updateBinding() {
    if (!session || !target.value) return;
    const binding = session.bindings?.[target.value];
    const effective = binding?.effective ? routeKey(binding.effective) : "unknown";
    const pending = binding?.pending ? routeKey(binding.pending) : "none";
    current.dataset.binding = `${effective}; pending ${pending}`;
    const line = current.querySelector("p.utility-binding");
    if (line) line.textContent = `Current binding: ${effective} · pending: ${pending}`;
    else current.append(element("p", { className: "utility-muted utility-binding", text: `Current binding: ${effective} · pending: ${pending}` }));
  }

  async function applySwitch() {
    if (!runId || !target.value || !route.value) return;
    apply.disabled = true;
    try {
      const routeValue = route.value;
      const slash = routeValue.indexOf("/");
      const reply = await context.client.request("utility.switchModel.apply", {
        runId,
        target: target.value,
        route: { connectionId: routeValue.slice(0, slash), modelId: routeValue.slice(slash + 1) },
      });
      notice.textContent = messageOf(reply);
      notice.className = "utility-status utility-success";
      await load();
    } catch (error) {
      context.reportFailure(); notice.textContent = error.message; notice.className = "utility-status utility-error";
    } finally { apply.disabled = !session || session.readOnly || !(session.availableRoutes ?? []).length; }
  }

  await load();
  return { dispose() {} };
}
