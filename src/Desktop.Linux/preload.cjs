"use strict";

const { contextBridge, ipcRenderer } = require("electron");

const listeners = new Set();

const webview = Object.freeze({
  postMessage(message) {
    ipcRenderer.send("fh:webview-post", message);
  },
  addEventListener(type, callback) {
    if (type === "message" && typeof callback === "function") {
      listeners.add(callback);
    }
  },
  removeEventListener(type, callback) {
    if (type === "message") {
      listeners.delete(callback);
    }
  },
});

ipcRenderer.on("fh:webview-message", (_event, data) => {
  const messageEvent = new MessageEvent("message", { data });
  for (const callback of [...listeners]) {
    callback.call(webview, messageEvent);
  }
});

contextBridge.exposeInMainWorld("chrome", Object.freeze({ webview }));

const desktopApi = {
  pickMarkdownSkill: () => ipcRenderer.invoke("fh:pick-markdown-skill"),
};
Object.defineProperty(desktopApi, "pickWorkspaceDir", {
  value: () => ipcRenderer.invoke("fh:pick-workspace-dir"),
  enumerable: false,
});

contextBridge.exposeInMainWorld("fhDesktop", Object.freeze(desktopApi));
