import { button, element, messageOf, status } from "./ui.js";

export const title = "Changes";

export async function mount(container, context) {
  const notice = status("Inspecting the selected Git worktree…");
  const heading = element("div", { id: "changes-scope", className: "utility-card" });
  const entries = element("ul", { id: "changes-files", className: "utility-list", "aria-label": "Staged, unstaged, and untracked paths" });
  const notes = element("p", { className: "utility-muted", id: "changes-notes" });
  const diff = element("pre", { id: "changes-diff", className: "utility-pre", "aria-label": "Bounded unified diff" });
  const refresh = button("Refresh changes", load, { primary: true });
  let report = null;
  const body = element("div");
  body.append(notice, heading, element("div", { className: "utility-actions" }, refresh), notes,
    element("h3", { text: "Changed paths" }), entries,
    element("h3", { text: "Diff preview" }), diff);
  container.replaceChildren(body);

  async function load() {
    refresh.disabled = true;
    try {
      const reply = await context.client.request("utility.changes.get");
      report = reply?.changes ?? null;
      notice.textContent = messageOf(reply);
      notice.className = "utility-status utility-muted";
      if (!report) {
        heading.textContent = "No Git changes report is available. Select a Git project to inspect its worktree.";
        entries.replaceChildren();
        diff.textContent = "";
        return;
      }
      heading.replaceChildren(
        element("p", { text: `Changes · ${report.scope.branch} · ${String(report.scope.headCommit).slice(0, 12)}` }),
        element("p", { className: "utility-muted", text: `${report.scope.root}\n${report.scope.comparisonLabel} · ${report.entries.length} path(s)${report.entriesTruncated ? " · entries truncated" : ""}${report.diffTruncated ? " · diff truncated" : ""}` }),
      );
      notes.textContent = (report.notes ?? []).join(" · ");
      entries.replaceChildren(...report.entries.map((entry, index) => {
        const li = element("li", { className: "utility-card" });
        const select = button(`[${entry.staging}] ${entry.indexStatus}${entry.workingTreeStatus} ${entry.path}${entry.oldPath ? ` (from ${entry.oldPath})` : ""}${entry.binary ? " · binary" : ""}`,
          () => showDiff(index));
        select.dataset.entryIndex = String(index);
        li.append(select);
        return li;
      }));
      if (!report.entries.length) entries.append(element("li", { className: "utility-card", text: "Clean worktree — no local changes." }));
      showDiff(report.entries.length ? 0 : -1);
    } catch (error) {
      context.reportFailure();
      notice.textContent = error.message;
      notice.className = "utility-status utility-error";
    } finally { refresh.disabled = false; }
  }

  function showDiff(index) {
    for (const control of entries.querySelectorAll("button")) control.setAttribute("aria-current", String(Number(control.dataset.entryIndex) === index));
    if (!report || index < 0) { diff.textContent = report ? "Working tree matches HEAD." : ""; return; }
    const entry = report.entries[index];
    if (entry.staging === "untracked") { diff.textContent = `Untracked path: ${entry.path}\nUntracked files are listed separately from the whole-worktree vs HEAD patch.`; return; }
    if (entry.binary) { diff.textContent = `Binary path: ${entry.path}\nBinary diff bytes are omitted.`; return; }
    diff.textContent = extractFileDiff(report.unifiedDiff, entry.path) || report.unifiedDiff || "(No textual unified diff lines.)";
  }

  try { await load(); }
  catch { /* The status text already explains the failure. */ }
  return { dispose() {} };
}

function extractFileDiff(unifiedDiff, path) {
  if (!unifiedDiff) return "";
  const normalized = path.replaceAll("\\", "/");
  const marker = `diff --git a/${normalized} b/${normalized}`;
  const selected = [];
  let active = false;
  for (const line of unifiedDiff.split("\n")) {
    if (line.startsWith("diff --git ")) {
      if (active) break;
      active = line === marker || line.endsWith(` b/${normalized}`);
    }
    if (active) selected.push(line);
  }
  return selected.join("\n").trim();
}
