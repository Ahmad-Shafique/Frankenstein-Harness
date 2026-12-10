import { createAnnouncer } from "../accessibility/web/announcer.js";

const TITLES = {
  planning: "Planning",
  usage: "Usage",
  sessions: "Sessions and timeline",
  changes: "Changes",
  readiness: "Readiness",
  models: "Model profiles",
  "switch-model": "Switch model",
  assistance: "Browser assistance",
};

export function createUtilityDrawerHost({ root, app, content, title, kicker, closeButton, focusReturn, client, views }) {
  const announcer = createAnnouncer({ doc: document, container: document.body });
  const toolbar = document.getElementById("utility-toolbar");
  let active = null;
  const reportFailure = () => announcer.announce({ kind: "connection_lost", threadTitle: "" });

  async function close({ restoreFocus = true } = {}) {
    if (!active) return;
    const current = active;
    active = null;
    document.removeEventListener("keydown", onKeyDown, true);
    current.viewHandle?.dispose?.();
    root.hidden = true;
    app.inert = false;
    current.invoker.setAttribute("aria-expanded", "false");
    content.replaceChildren();
    if (restoreFocus) focusReturn.closeOverlay(current.focusId);
    else focusReturn.forget(current.focusId);
  }

  function onKeyDown(event) {
    if (event.key === "Tab" && active) {
      const dialog = root.querySelector('[role="dialog"]');
      const focusable = [...dialog.querySelectorAll(
        'a[href],button:not(:disabled),input:not(:disabled),select:not(:disabled),textarea:not(:disabled),[tabindex]:not([tabindex="-1"])',
      )].filter((node) => !node.hidden && node.getAttribute("aria-hidden") !== "true" && node.getClientRects().length > 0);
      const first = focusable[0];
      const last = focusable.at(-1);
      if (!first) {
        event.preventDefault();
        dialog.focus({ preventScroll: true });
      } else if (event.shiftKey && (document.activeElement === first || !dialog.contains(document.activeElement))) {
        event.preventDefault();
        last.focus({ preventScroll: true });
      } else if (!event.shiftKey && (document.activeElement === last || !dialog.contains(document.activeElement))) {
        event.preventDefault();
        first.focus({ preventScroll: true });
      }
      return;
    }
    if (event.key !== "Escape" || !active) return;
    event.preventDefault();
    event.stopPropagation();
    close();
  }

  async function open(invoker, key, scope = null) {
    if (active) await close({ restoreFocus: false });
    const view = views[key];
    if (!view) throw new Error(`Unknown utility drawer: ${key}`);
    const focusId = focusReturn.openOverlay();
    const context = {
      client,
      scope: scope ?? "project",
      reportFailure,
      activeRun: async () => {
        const reply = await client.request("utility.planning.get");
        return reply?.run ?? null;
      },
    };
    const entry = { invoker, focusId, viewHandle: null };
    active = entry;
    invoker.setAttribute("aria-expanded", "true");
    app.inert = true;
    root.hidden = false;
    kicker.textContent = "Coordinator utility";
    title.textContent = TITLES[key];
    closeButton.focus({ preventScroll: true });
    document.addEventListener("keydown", onKeyDown, true);
    try {
      const viewHandle = await view.mount(content, context);
      if (active === entry) entry.viewHandle = viewHandle;
      else viewHandle?.dispose?.();
    } catch (error) {
      if (active !== entry) return null;
      reportFailure();
      const notice = document.createElement("p");
      notice.className = "utility-error";
      notice.setAttribute("role", "status");
      notice.textContent = error.message;
      content.replaceChildren(notice);
    }
    return active === entry ? entry : null;
  }

  toolbar.addEventListener("click", (event) => {
    const invoker = event.target.closest("[data-utility]");
    if (!invoker) return;
    open(invoker, invoker.dataset.utility, invoker.dataset.scope ?? null);
  });
  closeButton.addEventListener("click", () => close());
  root.addEventListener("click", (event) => { if (event.target === root) close(); });

  return {
    open,
    close,
    dispose() {
      document.removeEventListener("keydown", onKeyDown, true);
      active?.viewHandle?.dispose?.();
      focusReturn.dispose();
      client.dispose();
    },
  };
}
