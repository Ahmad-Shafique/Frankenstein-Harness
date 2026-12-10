import { button, element, messageOf, status } from "./ui.js";

export const title = "Readiness";

export async function mount(container, context) {
  const notice = status("Run the readiness doctor to inspect current prerequisites.");
  const summary = element("div", { id: "readiness-summary", className: "utility-card" }, "No readiness probes have run in this view yet.");
  const probes = element("ul", { id: "readiness-probes", className: "utility-list", "aria-label": "Readiness probe results" });
  const handoff = element("div", { id: "readiness-handoff", className: "utility-card" }, "Preview a portable handoff when you are ready.");
  const doctor = button("Run Doctor", runDoctor, { primary: true, id: "readiness-doctor" });
  const preview = button("Preview handoff", runHandoff, { id: "readiness-handoff-preview" });
  const body = element("div");
  body.append(notice, element("div", { className: "utility-actions" }, [doctor, preview]),
    element("h3", { text: "Readiness checks" }), summary, probes,
    element("h3", { text: "Portable handoff" }), handoff);
  container.replaceChildren(body);

  async function runDoctor() {
    doctor.disabled = true;
    try {
      const reply = await context.client.request("utility.readiness.doctor");
      const report = reply?.readiness;
      notice.textContent = messageOf(reply);
      notice.className = "utility-status utility-muted";
      if (!report) {
        summary.textContent = messageOf(reply);
        probes.replaceChildren();
        return;
      }
      summary.textContent = `Identity ${report.identity} · Runnable ${report.runnable?.length ?? 0} · Held ${report.holds?.length ?? 0}${report.blockedQualification ? ` · Blocked: ${report.blockedQualification}` : ""}`;
      probes.replaceChildren(...(report.probes ?? []).map((probe) => element("li", { className: "utility-card" }, [
        element("strong", { text: `[${probe.ready ? "READY" : "HELD"}] ${probe.target}` }),
        element("p", { text: `${probe.prerequisite} (${probe.probe}) · ${probe.detail}` }),
        ...(probe.remediation ? [element("p", { className: "utility-muted", text: `Remediation: ${probe.remediation}` })] : []),
      ])));
      if (!probes.children.length) probes.append(element("li", { className: "utility-card", text: "No planned tasks to probe." }));
    } catch (error) {
      context.reportFailure(); notice.textContent = error.message; notice.className = "utility-status utility-error";
    } finally { doctor.disabled = false; }
  }

  async function runHandoff() {
    preview.disabled = true;
    try {
      const reply = await context.client.request("utility.readiness.handoffPreview");
      const report = reply?.handoff;
      notice.textContent = messageOf(reply);
      notice.className = "utility-status utility-muted";
      if (!report) { handoff.textContent = messageOf(reply); return; }
      handoff.replaceChildren(
        element("p", { text: `Run ${report.runId} · ${report.lifecycle}` }),
        element("p", { className: "utility-muted", text: `Tested: ${report.testedCommit ?? "unknown"} · Integrated: ${report.integratedCommit ?? "unknown"}` }),
        element("p", { text: `Blockers: ${(report.blockers ?? []).join("; ") || "none"}` }),
        element("p", { text: `Resume step: ${report.resumeStep}` }),
      );
    } catch (error) {
      context.reportFailure(); notice.textContent = error.message; notice.className = "utility-status utility-error";
    } finally { preview.disabled = false; }
  }

  await runDoctor();
  return { dispose() {} };
}
