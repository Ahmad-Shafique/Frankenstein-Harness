import { button, element, field, messageOf, status } from "./ui.js";

export const title = "Planning";

export async function mount(container, context) {
  const notice = status("Loading planning state…");
  const summary = element("div", { className: "utility-card", id: "planning-summary" }, "Coordinator planning details will appear here.");
  const deadline = element("input", { type: "text", value: "", "aria-label": "Delivery target" });
  deadline.placeholder = "YYYY-MM-DD, 15d, or 1mo";
  const workers = element("input", { type: "number", min: "1", max: "20", value: "1", "aria-label": "Worker limit" });
  const instructions = element("textarea", { "aria-label": "Direct planning instructions", placeholder: "Instructions for the planner" });
  const picker = element("input", { type: "file", accept: ".md,.markdown", hidden: true, "aria-label": "Choose a Markdown skill" });
  const preview = element("section", { id: "planning-skill-preview", hidden: true, "aria-label": "Markdown skill preview" });
  const previewBody = element("textarea", { readonly: true, "aria-label": "Markdown skill content" });
  const previewName = element("p", { className: "utility-muted" });
  const activateSkill = button("Activate skill", null, { primary: true, id: "planning-activate-skill" });
  const controls = element("div", { className: "utility-actions" });
  const form = element("div");
  const body = element("div");
  body.append(notice, summary,
    element("h3", { text: "Delivery and staffing" }),
    field("Delivery target", deadline, "Use an absolute date, day interval, month interval, or none."),
    field("Worker limit", workers, "Choose 1–20 workers, or let staffing use Auto."),
    controls,
    element("h3", { text: "Planning instructions" }),
    field("Direct instructions", instructions),
    element("div", { className: "utility-actions" }, [
      button("Save instructions", () => update({ action: "instructions", value: instructions.value })),
      button("Reset instructions", () => update({ action: "resetInstructions" })),
    ]),
    element("h3", { text: "Planning skill" }),
    element("p", { className: "utility-muted", text: "Preview a Markdown file before activating it for this run." }),
    element("div", { className: "utility-actions" }, [
      button("Preview Markdown skill", chooseSkill, { id: "planning-pick-skill" }),
      button("Unload skill", () => update({ action: "unloadSkill" })),
      picker,
    ]),
    preview);
  preview.append(previewName, previewBody, activateSkill);
  container.replaceChildren(body);

  let currentRun = null;
  let selectedSkill = null;
  let busy = false;
  async function reload() {
    const reply = await context.client.request("utility.planning.get");
    currentRun = reply?.run ?? null;
    const staff = reply?.workers;
    const policy = currentRun?.policy;
    summary.replaceChildren();
    summary.append(
      element("p", { text: currentRun ? currentRun.goal : "No active run is selected." }),
      element("p", { className: "utility-muted", text: currentRun
        ? `Run ${currentRun.id} · ${currentRun.lifecycle} · ${staff?.active ?? 0}/${staff?.limit ?? 0} workers${staff?.draining ? " · draining" : ""}`
        : messageOf(reply) }),
      element("p", { className: "utility-muted", text: `Planning method · ${policy?.skill?.name ?? "Built-in decomposition"}` }),
      element("p", { className: "utility-muted", text: policy?.skill?.sha256 ? `SHA-256 ${policy.skill.sha256}` : "No Markdown skill is active." }),
    );
    if (staff?.limit) workers.value = String(staff.limit);
    deadline.value = staff?.staffing?.deadline ? new Date(staff.staffing.deadline).toISOString().slice(0, 10) : deadline.value;
    if (typeof policy?.instructions === "string" && (!instructions.matches(":focus") || instructions.value === ""))
      instructions.value = policy.instructions;
    const enabled = !!currentRun && ["running", "paused"].includes(currentRun.lifecycle);
    for (const control of body.querySelectorAll("input, textarea, button")) control.disabled = !enabled;
    picker.disabled = !enabled;
    notice.textContent = messageOf(reply);
    notice.className = "utility-status utility-muted";
    return reply;
  }

  async function update(args) {
    if (busy || !currentRun) return;
    busy = true;
    for (const control of controls.querySelectorAll("button")) control.disabled = true;
    try {
      const reply = await context.client.request("utility.planning.update", args);
      notice.textContent = messageOf(reply);
      notice.className = "utility-status utility-success";
      await reload();
    } catch (error) {
      context.reportFailure();
      notice.textContent = error.message;
      notice.className = "utility-status utility-error";
    } finally {
      busy = false;
      for (const control of controls.querySelectorAll("button")) control.disabled = !currentRun;
    }
  }

  controls.append(
    button("Set target", () => update({ action: "deadline", value: deadline.value }), { primary: true }),
    button("Clear target", () => update({ action: "deadline", value: "none" })),
    button("Pin worker limit", () => update({ action: "workers", value: Number(workers.value) })),
    button("Use Auto", () => update({ action: "workers", value: "auto" })),
  );

  async function chooseSkill() {
    const nativePicker = window.fhDesktop?.pickMarkdownSkill;
    if (typeof nativePicker === "function") {
      const chosen = await nativePicker();
      if (chosen) {
        if (typeof chosen.markdown !== "string") throw new Error("The desktop skill picker did not return Markdown content.");
        return showSkill(chosen.name ?? "Planning skill.md", chosen.markdown);
      }
      return;
    }
    picker.click();
  }

  async function showSkill(name, markdown) {
    selectedSkill = { name, markdown };
    previewName.textContent = `${name} · SHA-256 ${await digest(markdown)}`;
    previewBody.value = markdown;
    preview.hidden = false;
  }

  picker.addEventListener("change", async () => {
    const file = picker.files?.[0];
    if (!file) return;
    try {
      const markdown = await file.text();
      await showSkill(file.name, markdown);
    } catch {
      notice.textContent = "The selected Markdown file could not be read.";
      notice.className = "utility-status utility-error";
    } finally { picker.value = ""; }
  });
  activateSkill.addEventListener("click", async () => {
    if (selectedSkill && currentRun) await update({ action: "skill", runId: currentRun.id, ...selectedSkill });
  });

  try { await reload(); }
  catch (error) { context.reportFailure(); notice.textContent = error.message; notice.className = "utility-status utility-error"; }
  return { dispose() {} };
}

async function digest(text) {
  if (!globalThis.crypto?.subtle) return "digest unavailable";
  const bytes = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(text));
  return [...new Uint8Array(bytes)].map((value) => value.toString(16).padStart(2, "0")).join("").toUpperCase();
}
