import { button, element, field, messageOf, status } from "./ui.js";

export const title = "Sessions and timeline";

export async function mount(container, context) {
  const notice = status("Loading active and archived sessions…");
  const search = element("input", { type: "search", placeholder: "Project, goal, route, or run ID", "aria-label": "Filter sessions" });
  const rows = element("ul", { id: "session-list", className: "utility-list", "aria-label": "Active and archived sessions" });
  const selected = element("div", { id: "session-details", className: "utility-card" }, "Select a session to inspect its timeline.");
  const modes = element("div", { className: "utility-actions", role: "group", "aria-label": "Timeline view" });
  const timeline = element("ol", { id: "session-timeline", className: "utility-list", "aria-label": "Session timeline" });
  const refresh = button("Refresh sessions", load, { primary: true });
  let activeSnapshot = null;
  let timelineMode = "conversation";
  const body = element("div");
  body.append(notice, field("Filter sessions", search), element("div", { className: "utility-actions" }, refresh), rows,
    element("h3", { text: "Selected session" }), selected,
    element("h3", { text: "Timeline" }), modes, timeline);
  container.replaceChildren(body);
  for (const mode of ["conversation", "activity", "plan"]) {
    const control = button(mode[0].toUpperCase() + mode.slice(1), () => {
      timelineMode = mode;
      renderTimeline();
    });
    control.dataset.timelineMode = mode;
    modes.append(control);
  }
  search.addEventListener("keydown", (event) => { if (event.key === "Enter") load(); });
  let debounce;
  search.addEventListener("input", () => { clearTimeout(debounce); debounce = setTimeout(load, 220); });

  async function load() {
    refresh.disabled = true;
    try {
      const reply = await context.client.request("utility.sessions.list", { filter: search.value.trim() || undefined });
      const sessions = reply?.sessions?.sessions ?? [];
      notice.textContent = messageOf(reply);
      notice.className = "utility-status utility-muted";
      rows.replaceChildren(...sessions.map((session) => {
        const li = element("li", { className: "utility-card" });
        const open = button(`${session.archived ? "Archived" : session.lifecycle} · ${session.goal}\n${session.projectRoot ?? "No project"} · ${session.routeDisplay} · cursor ${session.cursor}`,
          () => openSession(session), { id: `session-open-${session.runId}` });
        open.dataset.runId = session.runId;
        li.append(open);
        return li;
      }));
      if (!sessions.length) rows.append(element("li", { className: "utility-card", text: "No matching active or archived session." }));
      if (activeSnapshot && !sessions.some((session) => session.runId === activeSnapshot.runId)) {
        activeSnapshot = null;
        renderTimeline();
      }
      return reply;
    } catch (error) {
      context.reportFailure();
      notice.textContent = error.message;
      notice.className = "utility-status utility-error";
      throw error;
    } finally { refresh.disabled = false; }
  }

  async function openSession(session) {
    notice.textContent = `Opening ${session.runId}…`;
    try {
      const reply = await context.client.request("utility.sessions.get", { runId: session.runId, cursor: session.cursor });
      activeSnapshot = reply?.session ?? null;
      if (!activeSnapshot) throw new Error(messageOf(reply));
      selected.replaceChildren(
        element("p", { text: `${activeSnapshot.archived || activeSnapshot.readOnly ? "Read-only history" : "Active session"} · ${activeSnapshot.goal}` }),
        element("p", { className: "utility-muted", text: `Run ${activeSnapshot.runId} · ${activeSnapshot.routeDisplay} · cursor ${activeSnapshot.cursor}` }),
        ...(activeSnapshot.project ? [element("p", { className: "utility-muted", text: activeSnapshot.project.root })] : []),
      );
      notice.textContent = messageOf(reply);
      notice.className = "utility-status utility-muted";
      renderTimeline();
    } catch (error) {
      context.reportFailure();
      notice.textContent = error.message;
      notice.className = "utility-status utility-error";
    }
  }

  function renderTimeline() {
    for (const control of modes.querySelectorAll("button")) control.setAttribute("aria-pressed", String(control.dataset.timelineMode === timelineMode));
    timeline.replaceChildren();
    if (!activeSnapshot) {
      timeline.append(element("li", { className: "utility-card", text: "Select a session to load its Conversation, Activity, or Plan timeline." }));
      return;
    }
    if (timelineMode === "plan") {
      const plan = activeSnapshot.plan ?? [];
      timeline.append(...(plan.length ? plan.map((task) => element("li", { className: "utility-card" }, [
        element("strong", { text: `${task.id} · ${task.outcome ?? "Task"}` }),
        element("p", { className: "utility-muted", text: `Acceptance · ${task.acceptance ?? "not recorded"}` }),
      ])) : [element("li", { className: "utility-card", text: "No plan events were recorded for this session." })]));
      return;
    }
    const events = activeSnapshot.events ?? [];
    timeline.append(...(events.length ? events.map((event) => element("li", { className: "utility-card" }, [
      element("strong", { text: timelineMode === "activity" ? `${event.kind} · ${event.recordedAt ? new Date(event.recordedAt).toLocaleString() : `#${event.number}`}` : `${event.kind} · #${event.number}` }),
      element("p", { text: event.text }),
      ...(event.target ? [element("p", { className: "utility-muted", text: `Target ${event.target}` })] : []),
    ])) : [element("li", { className: "utility-card", text: "No conversation or activity events are available." })]));
  }

  try { await load(); }
  catch { /* The status text already explains the failure. */ }
  return { dispose() { clearTimeout(debounce); } };
}
