/* M4 host spike script.
   Proves the window<->host round trip over the WebView2 post-message bridge:
   every action posts a typed message to the C# host, which records a binding,
   echoes it through the coordinator when reachable (local binding record
   otherwise), and acks. The "Bridge restart" button in the window chrome
   reloads this page and re-binds; the new bridge session id proves recovery. */

"use strict";

(function () {
  const vscode = window.chrome && window.chrome.webview;
  const bridgeSessionEl = document.getElementById("bridge-session");
  const bridgeEchoEl = document.getElementById("bridge-echo");
  const bridgeCountEl = document.getElementById("bridge-count");
  const bridgeLatencyEl = document.getElementById("bridge-latency");
  const toastEl = document.getElementById("toast");

  const state = {
    bridgeSession: null,
    echoMode: "—",
    roundTrips: 0,
    selectedKey: "t-export",
    running: false,
    threads: {
      "t-export": {
        key: "t-export", section: "attention", title: "Export Q4 ledger to CSV",
        status: "review", statusLabel: "Ready for review",
        host: "Studio PC (this device)", workspace: "~\\work\\ledger",
        harness: "Claude · Opus 4.6", completionId: "comp-0413",
      },
      "t-migrate": {
        key: "t-migrate", section: "attention", title: "Migrate fixtures to M4 contracts",
        status: "question", statusLabel: "Question",
        host: "Studio PC (this device)", workspace: "~\\harness\\m4",
        harness: "Codex · gpt-5.2-codex",
      },
      "t-refactor": {
        key: "t-refactor", section: "working", title: "Refactor session protocol",
        status: "working", statusLabel: "Working 04:12",
        host: "Studio PC (this device)", workspace: "~\\harness\\core",
        harness: "DeepSeek · dsh-profile",
      },
      "t-a11y": {
        key: "t-a11y", section: "working", title: "Draft accessibility helpers",
        status: "working", statusLabel: "Working 01:47",
        host: "Studio PC (this device)", workspace: "~\\harness\\ui",
        harness: "Claude · Opus 4.6",
      },
      "t-import": {
        key: "t-import", section: "settled", title: "Import M3 journal archives",
        status: "settled", statusLabel: "Settled",
        host: "Studio PC (this device)", workspace: "~\\harness\\infra",
        harness: "Codex · gpt-5.2-codex",
      },
      "t-theme": {
        key: "t-theme", section: "settled", title: "Persist explicit theme choice",
        status: "settled", statusLabel: "Settled",
        host: "Studio PC (this device)", workspace: "~\\harness\\desktop",
        harness: "Claude · Sonnet 4.8",
      },
      "t-diff": {
        key: "t-diff", section: "settled", title: "Diff view beside conversation",
        status: "settled", statusLabel: "Settled",
        host: "Studio PC (this device)", workspace: "~\\harness\\ui",
        harness: "ZCode · glm-5.3",
      },
    },
  };

  /* ---------- bridge ---------- */

  function post(message) {
    if (!vscode) {
      // Running in an ordinary browser (design preview): echo locally so the
      // spike stays inspectable without the WPF host.
      setTimeout(() => handleAck({ type: message.type + "-ack", ...message, echoMode: "browser-preview", bridgeSession: "preview", at: Date.now() }), 120);
      return;
    }
    vscode.postMessage(message);
  }

  function handleAck(msg) {
    state.roundTrips += 1;
    bridgeCountEl.textContent = String(state.roundTrips);
    if (msg.sentAt) {
      const ms = Math.max(0, Date.now() - msg.sentAt);
      bridgeLatencyEl.textContent = ms + " ms";
    }
    if (msg.bridgeSession && msg.bridgeSession !== state.bridgeSession) {
      state.bridgeSession = msg.bridgeSession;
      bridgeSessionEl.textContent = shortId(msg.bridgeSession);
    }
    if (msg.echoMode) {
      state.echoMode = msg.echoMode;
      bridgeEchoEl.textContent = msg.echoMode;
    }
    switch (msg.type) {
      case "hello-ack":
        toast("Bridge bound · session " + shortId(msg.bridgeSession) + " · echo via " + msg.echoMode);
        break;
      case "send-ack":
        onSendAck(msg);
        break;
      case "settle-ack":
        onSettleAck(msg);
        break;
      case "theme-ack":
        document.documentElement.dataset.theme = msg.theme;
        try { sessionStorage.setItem("m4-theme", msg.theme); } catch (_) { /* preview */ }
        break;
      case "error-ack":
        toast("Host error: " + msg.detail);
        break;
    }
  }

  if (vscode) {
    vscode.addEventListener("message", (event) => handleAck(event.data));
  }

  function shortId(id) {
    return String(id || "").slice(0, 8);
  }

  let toastTimer = null;
  function toast(text) {
    toastEl.textContent = text;
    toastEl.hidden = false;
    if (toastTimer) clearTimeout(toastTimer);
    toastTimer = setTimeout(() => { toastEl.hidden = true; }, 3800);
  }

  /* ---------- rows ---------- */

  const lists = {
    attention: document.getElementById("list-attention"),
    working: document.getElementById("list-working"),
    settled: document.getElementById("list-settled"),
  };

  const statusClass = {
    review: "status-review",
    question: "status-question",
    working: "status-working",
    settled: "status-settled",
  };

  function rowHtml(t) {
    const selected = t.key === state.selectedKey ? ' aria-current="page"' : "";
    const settle = t.section === "attention"
      ? '<span class="row-controls"><button class="row-settle" type="button" data-settle="' + t.key + '" aria-label="Settle thread ' + t.title + '">' +
        '<svg viewBox="0 0 16 16" width="12" height="12" aria-hidden="true"><path d="M3 8.5l3.5 3.5L13 5" stroke="currentColor" stroke-width="1.6" fill="none" stroke-linecap="round" stroke-linejoin="round"/></svg>' +
        "Settle</button></span>"
      : "";
    const card =
      '<div class="row-card" role="presentation">' +
      '<div class="card-title">' + t.title + "</div>" +
      '<dl class="card-grid">' +
      "<dt>Device</dt><dd>" + t.host + "</dd>" +
      "<dt>Workspace</dt><dd>" + t.workspace + "</dd>" +
      "<dt>Harness</dt><dd>" + t.harness + "</dd>" +
      "<dt>Status</dt><dd>" + t.statusLabel + "</dd>" +
      "</dl></div>";
    const li = document.createElement("li");
    li.className = "row";
    li.id = "row-" + t.key;
    li.setAttribute("role", "button");
    li.setAttribute("tabindex", "0");
    li.setAttribute("data-key", t.key);
    if (selected) li.setAttribute("aria-current", "page");
    li.setAttribute("aria-label", t.title + ", " + t.statusLabel);
    li.innerHTML =
      '<div class="row-main"><span class="row-title">' + t.title + "</span>" +
      '<span class="row-status-slot"><span class="status-label ' + statusClass[t.status] + '">' + t.statusLabel + "</span></span></div>" +
      '<div class="row-meta"><span>' + t.harness.split(" · ")[0] + "</span><span class=\"sep\"></span><span>" + t.workspace + "</span></div>" +
      settle + card;
    return li;
  }

  function renderRows() {
    for (const list of Object.values(lists)) list.innerHTML = "";
    let attention = 0;
    let working = 0;
    let settled = 0;
    for (const t of Object.values(state.threads)) {
      lists[t.section].appendChild(rowHtml(t));
      if (t.section === "attention") attention += 1;
      else if (t.section === "working") working += 1;
      else settled += 1;
    }
    document.querySelector('[data-count-for="list-attention"]').textContent = String(attention);
    document.querySelector('[data-count-for="list-working"]').textContent = String(working);
    document.querySelector('[data-count-for="list-settled"]').textContent = String(settled);
  }

  function selectRow(key) {
    state.selectedKey = key;
    for (const li of document.querySelectorAll(".row")) {
      if (li.getAttribute("data-key") === key) li.setAttribute("aria-current", "page");
      else li.removeAttribute("aria-current");
    }
  }

  document.querySelector(".sections").addEventListener("click", (event) => {
    const settleButton = event.target.closest("[data-settle]");
    if (settleButton) {
      settleThread(settleButton.getAttribute("data-settle"));
      return;
    }
    const row = event.target.closest(".row");
    if (row) selectRow(row.getAttribute("data-key"));
  });

  document.querySelector(".sections").addEventListener("keydown", (event) => {
    const row = event.target.closest(".row");
    if (!row) return;
    if (event.key === "Enter" || event.key === " ") {
      event.preventDefault();
      selectRow(row.getAttribute("data-key"));
      toast("Opened " + state.threads[row.getAttribute("data-key")].title + " (spike)");
    } else if (event.key === "ArrowDown" || event.key === "ArrowUp") {
      event.preventDefault();
      const rows = [...document.querySelectorAll(".row")].filter((li) => li.offsetParent !== null);
      const index = rows.indexOf(row);
      const next = rows[Math.min(rows.length - 1, Math.max(0, index + (event.key === "ArrowDown" ? 1 : -1)))];
      if (next) { selectRow(next.getAttribute("data-key")); next.focus(); }
    }
  });

  for (const head of document.querySelectorAll("[data-toggle]")) {
    head.addEventListener("click", () => {
      const list = document.getElementById(head.getAttribute("data-toggle"));
      const collapsed = list.classList.toggle("collapsed");
      head.setAttribute("aria-expanded", collapsed ? "false" : "true");
    });
  }

  /* ---------- settle flow ---------- */

  function settleThread(key) {
    const thread = state.threads[key];
    if (!thread || thread.section !== "attention") return;
    post({
      type: "settle",
      threadKey: key,
      completionId: thread.completionId,
      sentAt: Date.now(),
    });
  }

  function onSettleAck(msg) {
    const thread = state.threads[msg.threadKey];
    if (!thread) return;
    if (!msg.accepted) {
      toast("Settle rejected: " + (msg.reason || "unknown"));
      return;
    }
    thread.section = "settled";
    thread.status = "settled";
    thread.statusLabel = "Settled";
    renderRows();
    toast("Settled " + thread.title + " · completion " + msg.completionId + " acknowledged by host");
  }

  document.getElementById("settle-btn").addEventListener("click", () => {
    settleThread(state.selectedKey);
  });

  document.getElementById("request-changes-btn").addEventListener("click", () => {
    const input = document.getElementById("composer-input");
    input.value = "Please regenerate the export with headers quoted.";
    input.focus();
  });

  /* ---------- composer / send flow ---------- */

  const composerForm = document.getElementById("composer");
  const composerInput = document.getElementById("composer-input");
  const sendButton = document.getElementById("send-btn");
  const stopButton = document.getElementById("stop-btn");
  const transcript = document.getElementById("transcript");
  const tail = document.getElementById("transcript-tail");

  function appendMessage(className, html) {
    const div = document.createElement("div");
    div.className = "msg " + className;
    div.innerHTML = html;
    tail.before(div);
    transcript.scrollTop = transcript.scrollHeight;
    return div;
  }

  function setRunning(running) {
    state.running = running;
    sendButton.classList.toggle("hidden", running);
    stopButton.classList.toggle("hidden", !running);
    sendButton.setAttribute("aria-label", running ? "Run in progress" : "Send message");
  }

  composerForm.addEventListener("submit", (event) => {
    event.preventDefault();
    const text = composerInput.value.trim();
    if (!text || state.running) return;
    appendMessage("user", '<div class="bubble"></div>');
    const lastBubble = tail.previousElementSibling.querySelector(".bubble");
    lastBubble.textContent = text;
    composerInput.value = "";
    setRunning(true);
    post({
      type: "send",
      threadKey: state.selectedKey,
      commandId: crypto.randomUUID(),
      text: text,
      model: document.getElementById("model-label").textContent,
      sentAt: Date.now(),
    });
  });

  function onSendAck(msg) {
    setRunning(false);
    if (!msg.accepted) {
      appendMessage("echo", "<p>Send rejected by host: " + (msg.reason || "unknown") + " — draft kept.</p>");
      composerInput.value = composerInput.value || msg.text || "";
      return;
    }
    appendMessage(
      "echo",
      "<p>Round trip · binding <strong>" + (msg.bindingId || "?") + "</strong> · echo via " + msg.echoMode +
      (msg.coordinatorMessage ? " · coordinator: " + msg.coordinatorMessage : "") + "</p>"
    );
    appendMessage("assistant", "<p>Received on the host: “" + msg.text + "”. The bridge recorded the binding and acknowledged it.</p>");
  }

  stopButton.addEventListener("click", () => {
    setRunning(false);
    appendMessage("echo", "<p>Run stopped locally (spike).</p>");
  });

  /* ---------- theme ---------- */

  document.getElementById("theme-toggle").addEventListener("click", () => {
    const next = document.documentElement.dataset.theme === "dark" ? "light" : "dark";
    // Optimistic paint keeps the toggle instant; the host ack re-affirms it.
    document.documentElement.dataset.theme = next;
    post({ type: "theme", theme: next, sentAt: Date.now() });
  });

  try {
    const saved = sessionStorage.getItem("m4-theme");
    if (saved === "dark" || saved === "light") document.documentElement.dataset.theme = saved;
  } catch (_) { /* preview */ }

  /* ---------- new thread / search (visual only in spike) ---------- */

  document.getElementById("new-thread").addEventListener("click", () => {
    composerInput.focus();
    toast("New thread draft started (spike)");
  });

  document.getElementById("thread-search").addEventListener("input", (event) => {
    const query = event.target.value.trim().toLowerCase();
    for (const li of document.querySelectorAll(".row")) {
      const thread = state.threads[li.getAttribute("data-key")];
      const match = !query || thread.title.toLowerCase().includes(query);
      li.style.display = match ? "" : "none";
    }
  });

  /* ---------- boot: handshake with the host ---------- */

  renderRows();
  selectRow(state.selectedKey);
  post({ type: "hello", sentAt: Date.now(), draftBytes: composerInput.value.length });
  composerInput.focus({ preventScroll: true });
})();
