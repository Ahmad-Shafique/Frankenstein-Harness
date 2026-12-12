const MESSAGE_TYPES = {
  "routes.list": "m4.routes",
  "workspace.select": "m4.workspace",
  "thread.list": "m4.list",
  "thread.get": "m4.get",
  "thread.create": "m4.create",
  "turn.send": "m4.send",
  "turn.poll": "m4.poll",
  "turn.interrupt": "m4.interrupt",
  "review.settle": "m4.settle",
  "decision.resolve": "m4.decision",
  "review.undo": "m4.undo",
};

const READ_OPERATIONS = new Set(["routes.list", "thread.list", "thread.get", "turn.poll"]);

function newId() {
  if (globalThis.crypto?.randomUUID) return globalThis.crypto.randomUUID();
  const bytes = new Uint8Array(16);
  globalThis.crypto?.getRandomValues?.(bytes);
  if (!bytes.some(Boolean)) {
    for (let i = 0; i < bytes.length; i++) bytes[i] = Math.floor(Math.random() * 256);
  }
  bytes[6] = (bytes[6] & 0x0f) | 0x40;
  bytes[8] = (bytes[8] & 0x3f) | 0x80;
  const hex = [...bytes].map((value) => value.toString(16).padStart(2, "0")).join("");
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}

export class M4GatewayError extends Error {
  constructor(message, { requestId, result, uncertain = false } = {}) {
    super(message);
    this.name = "M4GatewayError";
    this.requestId = requestId;
    this.result = result;
    this.uncertain = uncertain;
  }
}

/** Correlated WebView bridge client. Mutation IDs stay available after an uncertain timeout. */
export class M4LocalGatewayClient {
  constructor(webview, { timeoutMs = 5000, onSession = () => {}, onMessage = () => {} } = {}) {
    if (!webview?.postMessage || !webview?.addEventListener) throw new TypeError("A WebView message surface is required.");
    this.webview = webview;
    this.timeoutMs = timeoutMs;
    this.onSession = onSession;
    this.onMessage = onMessage;
    this.session = null;
    this.pending = new Map();
    this.uncertain = new Map();
    this.polls = new Map();
    this.disposed = false;
    this._ready = new Promise((resolve) => { this._resolveReady = resolve; });
    this._handleMessage = (event) => this.receive(event?.data ?? {});
    webview.addEventListener("message", this._handleMessage);
  }

  get ready() { return this._ready; }

  receive(message) {
    if (this.disposed || !message || typeof message !== "object") return;
    if (message.type === "hello-ack" && typeof message.bridgeSession === "string") {
      const changed = this.session !== null && this.session !== message.bridgeSession;
      if (changed) this.discardPending("Bridge session changed.");
      this.session = message.bridgeSession;
      this._resolveReady(this.session);
      this.onSession(this.session, message);
      return;
    }
    if (message.type !== "m4-ack" && message.type !== "m4-event") return;
    if (!this.session || message.bridgeSession !== this.session || typeof message.requestId !== "string") return;
    const request = this.pending.get(message.requestId);
    if (!request || request.operation !== message.operation) return;
    this.complete(request, message);
  }

  async request(operation, payload = {}, { requestId = newId(), readRetries = 2 } = {}) {
    if (!MESSAGE_TYPES[operation]) throw new TypeError(`Unsupported M4 operation: ${operation}`);
    if (this.disposed) throw new M4GatewayError("The bridge client is closed.", { requestId });
    const pollKey = operation === "turn.poll"
      ? `${payload.threadKey?.environmentId}/${payload.threadKey?.localThreadId}/${payload.nativeTurnId}` : null;
    if (pollKey && this.polls.has(pollKey)) return this.polls.get(pollKey);

    const request = { id: requestId, operation, payload: { ...payload }, attempts: 0, resolve: null, reject: null, timer: null };
    const attempt = () => {
      request.promise = new Promise((resolve, reject) => { request.resolve = resolve; request.reject = reject; });
      this.pending.set(requestId, request);
      this.send(request);
      return request.promise;
    };
    const run = async () => {
      try {
        return await attempt();
      } catch (error) {
        if (READ_OPERATIONS.has(operation) && request.attempts <= readRetries && !this.disposed) {
          return run();
        }
        throw error;
      } finally {
        if (pollKey && this.polls.get(pollKey) === runPromise) this.polls.delete(pollKey);
      }
    };
    const runPromise = run();
    if (pollKey) this.polls.set(pollKey, runPromise);
    return runPromise;
  }

  async retry(requestId) {
    const request = this.uncertain.get(requestId);
    if (!request) throw new M4GatewayError("No uncertain request is available to retry.", { requestId });
    if (this.pending.has(requestId)) return this.pending.get(requestId).promise;
    const retry = { ...request, attempts: 0, resolve: null, reject: null, timer: null };
    retry.promise = new Promise((resolve, reject) => { retry.resolve = resolve; retry.reject = reject; });
    this.pending.set(requestId, retry);
    this.send(retry);
    return retry.promise;
  }

  async retryUncertain() {
    const ids = [...this.uncertain.keys()];
    return Promise.allSettled(ids.map((id) => this.retry(id)));
  }

  send(request) {
    if (this.disposed) return;
    const transmit = () => {
      if (!this.session) {
        request.timer = setTimeout(transmit, 25);
        return;
      }
      request.attempts++;
      const message = {
        ...request.payload,
        type: MESSAGE_TYPES[request.operation],
        requestId: request.id,
        operation: request.operation,
        bridgeSession: this.session,
        sentAt: Date.now(),
      };
      try {
        this.webview.postMessage(message);
      } catch {
        // A later explicit retry resends this exact logical operation with the same id.
      }
      request.timer = setTimeout(() => {
        if (!this.pending.has(request.id)) return;
        this.pending.delete(request.id);
        if (!READ_OPERATIONS.has(request.operation)) this.uncertain.set(request.id, request);
        request.reject(new M4GatewayError("The local host did not confirm the operation.", {
          requestId: request.id, uncertain: !READ_OPERATIONS.has(request.operation),
        }));
      }, this.timeoutMs);
    };
    if (request.timer) clearTimeout(request.timer);
    transmit();
  }

  complete(request, message) {
    clearTimeout(request.timer);
    this.pending.delete(request.id);
    const result = message.type === "m4-event"
      ? { success: true, status: "ok", poll: message.page, projection: message.projection }
      : message.result;
    const isUncertain = !READ_OPERATIONS.has(request.operation) &&
      (result?.uncertain === true || result?.status === "uncertain");
    if (isUncertain) {
      this.uncertain.set(request.id, request);
    } else {
      this.uncertain.delete(request.id);
    }
    if (!result?.success) {
      const error = new M4GatewayError(result?.reason ?? result?.reasonCode ?? "The local operation was refused.", {
        requestId: request.id, result, uncertain: isUncertain,
      });
      request.reject(error);
      return;
    }
    request.resolve(result);
    this.onMessage({ operation: request.operation, result, message });
  }

  discardPending(reason) {
    for (const request of this.pending.values()) {
      clearTimeout(request.timer);
      const uncertain = !READ_OPERATIONS.has(request.operation);
      if (uncertain) this.uncertain.set(request.id, request);
      request.reject(new M4GatewayError(reason, { requestId: request.id, uncertain }));
    }
    this.pending.clear();
    this.polls.clear();
  }

  dispose() {
    if (this.disposed) return;
    this.disposed = true;
    this.webview.removeEventListener?.("message", this._handleMessage);
    this.discardPending("The page was detached.");
  }
}
