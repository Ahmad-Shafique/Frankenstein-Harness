function newId() {
  if (globalThis.crypto?.randomUUID) return globalThis.crypto.randomUUID();
  const bytes = new Uint8Array(16);
  globalThis.crypto?.getRandomValues?.(bytes);
  if (!bytes.some(Boolean)) for (let index = 0; index < bytes.length; index++) bytes[index] = Math.floor(Math.random() * 256);
  bytes[6] = (bytes[6] & 0x0f) | 0x40;
  bytes[8] = (bytes[8] & 0x3f) | 0x80;
  const hex = [...bytes].map((value) => value.toString(16).padStart(2, "0")).join("");
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}

/** Correlated calls for the closed M4Bridge utility.* operation set. */
export class UtilityBridgeClient {
  constructor(webview, { timeoutMs = 8000 } = {}) {
    if (!webview?.postMessage || !webview?.addEventListener) throw new TypeError("A WebView message surface is required.");
    this.webview = webview;
    this.timeoutMs = timeoutMs;
    this.session = null;
    this.pending = new Map();
    this.ready = new Promise((resolve) => { this.resolveReady = resolve; });
    this.handleMessage = (event) => this.receive(event?.data ?? {});
    webview.addEventListener("message", this.handleMessage);
  }

  receive(message) {
    if (!message || typeof message !== "object") return;
    if (message.type === "hello-ack" && typeof message.bridgeSession === "string") {
      this.session = message.bridgeSession;
      this.resolveReady(this.session);
      return;
    }
    if (message.type !== "utility-ack" || message.bridgeSession !== this.session || typeof message.requestId !== "string") return;
    const request = this.pending.get(message.requestId);
    if (!request || request.operation !== message.operation) return;
    clearTimeout(request.timer);
    this.pending.delete(message.requestId);
    if (!message.success) {
      request.reject(new Error(`${message.operation}: ${message.reason ?? message.reasonCode ?? message.status ?? "request failed"}`));
      return;
    }
    request.resolve(message.reply);
  }

  async request(operation, args = {}) {
    if (!/^utility\.[A-Za-z]+\.[A-Za-z]+$/.test(operation)) throw new TypeError("Invalid utility operation.");
    await this.ready;
    if (!this.session) throw new Error("The M4Bridge session is unavailable.");
    const requestId = newId();
    return new Promise((resolve, reject) => {
      const request = { operation, resolve, reject, timer: null };
      request.timer = setTimeout(() => {
        if (!this.pending.delete(requestId)) return;
        reject(new Error(`${operation}: timed out waiting for the Coordinator reply`));
      }, this.timeoutMs);
      this.pending.set(requestId, request);
      try {
        this.webview.postMessage({ type: operation, requestId, bridgeSession: this.session, arguments: args, sentAt: Date.now() });
      } catch (error) {
        clearTimeout(request.timer);
        this.pending.delete(requestId);
        reject(error);
      }
    });
  }

  dispose() {
    this.webview.removeEventListener?.("message", this.handleMessage);
    for (const [id, request] of this.pending) {
      clearTimeout(request.timer);
      request.reject(new Error(`${request.operation}: utility client closed`));
      this.pending.delete(id);
    }
  }
}
