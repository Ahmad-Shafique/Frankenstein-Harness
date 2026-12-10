let nextFieldId = 0;

export function element(tag, attributes = {}, children = []) {
  const node = document.createElement(tag);
  for (const [key, value] of Object.entries(attributes)) {
    if (value === undefined || value === null || value === false) continue;
    if (key === "className") node.className = value;
    else if (key === "text") node.textContent = value;
    else if (key === "value" || key === "checked" || key === "disabled" || key === "hidden" || key === "type") node[key] = value;
    else node.setAttribute(key, value === true ? "" : String(value));
  }
  for (const child of Array.isArray(children) ? children : [children]) {
    if (child === undefined || child === null || child === false) continue;
    node.append(child instanceof Node ? child : document.createTextNode(String(child)));
  }
  return node;
}

export function button(text, onClick, { primary = false, type = "button", id = null, title = null } = {}) {
  const control = element("button", {
    className: `utility-button${primary ? " primary" : ""}`,
    type,
    id: id ?? undefined,
    title: title ?? undefined,
    text,
  });
  if (onClick) control.addEventListener("click", onClick);
  return control;
}

export function field(labelText, control, hint = null) {
  const id = control.id || `utility-field-${++nextFieldId}`;
  control.id = id;
  const wrapper = element("div", { className: "utility-field" });
  wrapper.append(element("label", { for: id, text: labelText }), control);
  if (hint) wrapper.append(element("p", { className: "utility-muted", text: hint }));
  return wrapper;
}

export function status(text = "", kind = "muted") {
  const node = element("p", { className: `utility-status utility-${kind}`, role: "status", "aria-live": "polite", "aria-atomic": "true", text });
  return node;
}

export function messageOf(reply) {
  return typeof reply?.message === "string" && reply.message ? reply.message : "Coordinator returned the utility result.";
}

export function routeKey(route) {
  return route ? `${route.connectionId}/${route.modelId}` : "";
}

export function runIdOf(reply) {
  return typeof reply?.run?.id === "string" ? reply.run.id : null;
}
