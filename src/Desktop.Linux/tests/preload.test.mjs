import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";
import vm from "node:vm";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const PRELOAD_PATH = path.resolve(__dirname, "..", "preload.cjs");

function loadPreloadWithMocks() {
  const exposed = {};
  const sent = [];
  const invoked = [];
  const ipcHandlers = new Map();

  const mockElectron = {
    contextBridge: {
      exposeInMainWorld(key, value) {
        exposed[key] = value;
      },
    },
    ipcRenderer: {
      send(channel, payload) {
        sent.push({ channel, payload });
      },
      invoke(channel, ...args) {
        invoked.push({ channel, args });
        return Promise.resolve({ name: "skill.md", markdown: "# Skill\n" });
      },
      on(channel, listener) {
        if (!ipcHandlers.has(channel)) ipcHandlers.set(channel, []);
        ipcHandlers.get(channel).push(listener);
      },
    },
  };

  class FakeMessageEvent {
    constructor(type, init) {
      this.type = type;
      this.data = init?.data;
    }
  }

  const code = fs.readFileSync(PRELOAD_PATH, "utf8");
  const moduleObj = { exports: {} };
  const sandbox = {
    module: moduleObj,
    exports: moduleObj.exports,
    require(id) {
      if (id === "electron") return mockElectron;
      throw new Error(`Unexpected require in preload.cjs: ${id}`);
    },
    MessageEvent: FakeMessageEvent,
    Set,
    Object,
  };
  vm.runInNewContext(code, sandbox, { filename: PRELOAD_PATH });
  return { exposed, sent, invoked, ipcHandlers };
}

test("preload.cjs exposes exact window.chrome.webview surface and nothing else", async () => {
  const { exposed, sent, invoked, ipcHandlers } = loadPreloadWithMocks();

  assert.deepEqual(Object.keys(exposed).sort(), ["chrome", "fhDesktop"]);
  assert.deepEqual(Object.keys(exposed.chrome), ["webview"]);
  assert.deepEqual(
    Object.keys(exposed.chrome.webview).sort(),
    ["addEventListener", "postMessage", "removeEventListener"],
  );
  assert.equal(Object.isFrozen(exposed.chrome), true);
  assert.equal(Object.isFrozen(exposed.chrome.webview), true);

  // postMessage forwards to fh:webview-post
  exposed.chrome.webview.postMessage({ type: "hello" });
  assert.deepEqual(sent, [{ channel: "fh:webview-post", payload: { type: "hello" } }]);

  // addEventListener / removeEventListener dispatch MessageEvent
  const received = [];
  const listener = (evt) => received.push(evt.data);
  exposed.chrome.webview.addEventListener("message", listener);
  exposed.chrome.webview.addEventListener("click", listener); // ignored

  const handlers = ipcHandlers.get("fh:webview-message") ?? [];
  assert.equal(handlers.length, 1);
  handlers[0]({}, { type: "hello-ack" });
  assert.deepEqual(received, [{ type: "hello-ack" }]);

  exposed.chrome.webview.removeEventListener("message", listener);
  handlers[0]({}, { type: "second" });
  assert.deepEqual(received, [{ type: "hello-ack" }]);

  // fhDesktop exposes only pickMarkdownSkill
  assert.deepEqual(Object.keys(exposed.fhDesktop), ["pickMarkdownSkill"]);
  const picked = await exposed.fhDesktop.pickMarkdownSkill();
  // The renderer (planning.js chooseSkill) needs { name, markdown }, not a path.
  assert.deepEqual(picked, { name: "skill.md", markdown: "# Skill\n" });
  assert.deepEqual(invoked, [{ channel: "fh:pick-markdown-skill", args: [] }]);
});
