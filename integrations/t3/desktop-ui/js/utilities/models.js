import { button, element, field, messageOf, routeKey, status } from "./ui.js";

export const title = "Model profiles";

export async function mount(container, context) {
  const notice = status("Loading configured model routes…");
  const scope = element("select", { id: "model-profile-scope", "aria-label": "Model profile scope" }, [
    element("option", { value: "project", text: "Project profile" }),
    element("option", { value: "application", text: "Application profile" }),
  ]);
  scope.value = context.scope;
  const routes = [];
  const form = element("div", { id: "model-profile-form" });
  const save = button("Save profile", saveProfile, { primary: true, id: "model-profile-save" });
  const body = element("div");
  body.append(notice, field("Edit profile", scope), form,
    element("p", { className: "utility-muted", text: "Project profile roles can inherit missing model choices from the application profile. Run route switches are handled separately." }),
    element("div", { className: "utility-actions" }, save));
  container.replaceChildren(body);
  let projectContext = null;
  let busy = false;
  let selectors = null;

  scope.addEventListener("change", load);

  async function load() {
    save.disabled = true;
    notice.textContent = "Loading model catalog and profile…";
    try {
      const reply = await context.client.request("utility.models.get", { scope: scope.value });
      routes.splice(0, routes.length, ...(reply?.models ?? []));
      projectContext = reply?.project ?? null;
      selectors = buildEditor(reply?.profile ?? {}, routes);
      form.replaceChildren(...selectors.controls);
      notice.textContent = messageOf(reply);
      notice.className = "utility-status utility-muted";
      save.disabled = routes.length === 0;
      if (!routes.length) notice.textContent = `${messageOf(reply)} No model routes are available to configure.`;
    } catch (error) {
      context.reportFailure();
      notice.textContent = error.message;
      notice.className = "utility-status utility-error";
      form.replaceChildren();
    }
  }

  async function saveProfile() {
    if (busy || !selectors || routes.length === 0) return;
    const profile = {
      planner: selectedRoute(selectors.planner, routes),
      workers: [...selectors.workers.selectedOptions].map((option) => findRoute(option.value, routes)).filter(Boolean),
      reviewer: selectedRoute(selectors.reviewer, routes),
      fallbacks: {
        planner: selectedRoute(selectors.plannerFallback, routes),
        worker: selectedRoute(selectors.workerFallback, routes),
        reviewer: selectedRoute(selectors.reviewerFallback, routes),
      },
    };
    if (!profile.planner || !profile.reviewer || profile.workers.length === 0) {
      notice.textContent = "Choose a planner, at least one worker, and a reviewer route.";
      notice.className = "utility-status utility-error";
      return;
    }
    busy = true;
    save.disabled = true;
    try {
      const args = { scope: scope.value, profile };
      if (scope.value === "project") args.project = projectContext;
      const reply = await context.client.request("utility.models.save", args);
      notice.textContent = messageOf(reply);
      notice.className = "utility-status utility-success";
      await load();
    } catch (error) {
      context.reportFailure(); notice.textContent = error.message; notice.className = "utility-status utility-error";
    } finally { busy = false; save.disabled = routes.length === 0; }
  }

  try { await load(); }
  catch { /* The status text already explains the failure. */ }
  return { dispose() {} };
}

function buildEditor(profile, routes) {
  const controls = [];
  const makeSelect = (label, current, allowDefault = false, multiple = false) => {
    const options = [];
    if (allowDefault) options.push(element("option", { value: "", text: "Use inherited/default" }));
    for (const route of routes) options.push(element("option", { value: routeKey(route), text: routeLabel(route) }));
    const control = element("select", { "aria-label": label, multiple }, options);
    if (multiple) {
      const chosen = new Set((current ?? []).map(routeKey));
      for (const option of control.options) option.selected = chosen.has(option.value);
      if (!chosen.size && routes[0]) control.options[0].selected = true;
      control.size = Math.min(5, Math.max(2, routes.length));
    } else control.value = current ? routeKey(current) : "";
    controls.push(field(label, control));
    return control;
  };
  const planner = makeSelect("Planner", profile.planner ?? routes[0]);
  const workers = makeSelect("Worker pool", profile.workers?.length ? profile.workers : routes.slice(0, 1), false, true);
  const reviewer = makeSelect("Reviewer", profile.reviewer ?? routes[0]);
  const plannerFallback = makeSelect("Planner fallback", profile.fallbacks?.planner, true);
  const workerFallback = makeSelect("Worker fallback", profile.fallbacks?.worker, true);
  const reviewerFallback = makeSelect("Reviewer fallback", profile.fallbacks?.reviewer, true);
  return { controls, planner, workers, reviewer, plannerFallback, workerFallback, reviewerFallback };
}

function selectedRoute(select, routes) { return select?.value ? findRoute(select.value, routes) : null; }
function findRoute(key, routes) { return routes.find((route) => routeKey(route) === key) ?? null; }
function routeLabel(route) { return `${route.connectionId}/${route.modelId}`; }
