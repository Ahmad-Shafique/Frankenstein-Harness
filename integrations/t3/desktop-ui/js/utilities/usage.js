import { button, element, field, messageOf, routeKey, status } from "./ui.js";

export const title = "Usage";

export async function mount(container, context) {
  const notice = status("Loading usage history…");
  const scope = element("select", { "aria-label": "Usage scope" }, [
    option("All runs and projects", "all"), option("Current run", "current"),
    option("Project", "project"), option("Run ID", "run"),
  ]);
  const groupBy = element("select", { "aria-label": "Group usage by" }, [
    option("Model", "model"), option("Role", "role"), option("Connection", "connection"),
    option("Task", "task"), option("Run", "run"), option("Project", "project"),
  ]);
  const project = element("input", { type: "text", "aria-label": "Project folder" });
  const run = element("input", { type: "text", "aria-label": "Run ID" });
  const since = element("input", { type: "date", "aria-label": "Usage start date" });
  const until = element("input", { type: "date", "aria-label": "Usage end date" });
  const timeZone = element("input", { type: "text", value: Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC", "aria-label": "Time zone" });
  const filters = element("div", { className: "utility-card" });
  const totals = element("div", { id: "usage-totals", className: "utility-card" });
  const groups = element("ul", { id: "usage-groups", className: "utility-list" });
  const table = element("table", { id: "usage-attempts", className: "utility-table" });
  const wrap = element("div", { className: "utility-table-wrap" }, table);
  const apply = button("Refresh usage", load, { primary: true, id: "usage-refresh" });
  const body = element("div");
  filters.append(
    field("Scope", scope), field("Project path", project), field("Run ID", run), field("Group by", groupBy),
    element("div", { className: "utility-grid" }, [field("Since", since), field("Until", until)]),
    field("Time zone", timeZone), element("div", { className: "utility-actions" }, apply),
  );
  body.append(notice, filters, element("h3", { text: "Totals" }), totals,
    element("h3", { text: "Grouped usage" }), groups,
    element("h3", { text: "Request attempts" }), wrap);
  container.replaceChildren(body);
  scope.addEventListener("change", () => {
    project.disabled = scope.value !== "project";
    run.disabled = scope.value !== "run";
  });
  project.disabled = true;
  run.disabled = true;
  since.addEventListener("change", load);
  until.addEventListener("change", load);
  groupBy.addEventListener("change", load);

  async function load() {
    const args = { scope: scope.value, groupBy: groupBy.value, timeZone: timeZone.value };
    if (scope.value === "project") args.projectRoot = project.value.trim();
    if (scope.value === "run") args.runId = run.value.trim();
    if (since.value) args.since = `${since.value}T00:00:00`;
    if (until.value) args.until = `${until.value}T23:59:59.9999999`;
    apply.disabled = true;
    notice.textContent = "Loading usage history…";
    try {
      const reply = await context.client.request("utility.usage.get", args);
      const summary = reply?.usage;
      const attempts = reply?.breakdown?.attempts ?? [];
      notice.textContent = messageOf(reply);
      notice.className = "utility-status utility-muted";
      totals.replaceChildren(
        element("p", { text: `${summary?.attempts ?? 0} attempts · ${summary?.operations ?? 0} operations · ${summary?.retries ?? 0} retries` }),
        element("p", { className: "utility-muted", text: `Input ${summary?.input ?? "unavailable"} · Output ${summary?.output ?? "unavailable"} · Unknown ${summary?.unknownUsage ?? 0} · Unresolved ${summary?.unresolved ?? 0}` }),
        element("p", { className: "utility-muted", text: summary?.cost?.total == null ? "Cost unavailable" : `Estimated cost ${summary.cost.currency ?? ""} ${summary.cost.total}` }),
      );
      groups.replaceChildren(...(reply?.breakdown?.groups ?? []).map((group) => {
        const row = element("li", { className: "utility-card" });
        row.append(element("strong", { text: group.key }), element("p", { className: "utility-muted", text: `${group.usage.attempts} attempts · input ${group.usage.input ?? "unknown"} · output ${group.usage.output ?? "unknown"}` }));
        return row;
      }));
      const headers = ["Created", "Run", "Project", "Role", "Task", "Purpose", "Model", "Outcome", "Tokens", "Request"];
      table.replaceChildren(element("thead", {}, element("tr", {}, headers.map((header) => element("th", { scope: "col", text: header })))));
      const tbody = element("tbody");
      if (!attempts.length) tbody.append(element("tr", {}, element("td", { colspan: headers.length, text: "No request attempts match these filters." })));
      for (const attempt of attempts) {
        tbody.append(element("tr", {}, [
          attempt.createdAt ? new Date(attempt.createdAt).toLocaleString() : "unknown",
          attempt.runId ?? "unknown", attempt.projectRoot ?? "No project", attempt.role ?? "unknown",
          attempt.taskId ?? "—", attempt.purpose ?? "—", routeKey(attempt.route), attempt.outcome ?? "unknown",
          `${attempt.tokens?.input ?? "?"} in / ${attempt.tokens?.output ?? "?"} out`, attempt.requestId ?? attempt.attemptId,
        ].map((text) => element("td", { text }))));
      }
      table.append(tbody);
    } catch (error) {
      context.reportFailure();
      notice.textContent = error.message;
      notice.className = "utility-status utility-error";
    } finally { apply.disabled = false; }
  }

  try {
    const active = await context.activeRun();
    if (active?.id) run.value = active.id;
    if (active?.project?.root) project.value = active.project.root;
    await load();
  } catch (error) {
    context.reportFailure();
    notice.textContent = error.message;
    notice.className = "utility-status utility-error";
  }
  return { dispose() {} };
}

function option(label, value) { return element("option", { value, text: label }); }
