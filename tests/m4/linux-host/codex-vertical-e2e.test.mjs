import assert from "node:assert/strict";
import { execFileSync, spawn } from "node:child_process";
import { createHash, randomUUID } from "node:crypto";
import { createConnection } from "node:net";
import { once } from "node:events";
import { lstat, mkdtemp, mkdir, readFile, readdir, rm, stat, unlink, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import test from "node:test";
import {
  cleanupBrowser,
  connectBrowser,
  startBrowser,
  unusedPort,
  waitFor,
} from "../../../integrations/t3/desktop-ui/tests/harness/cdp-harness.mjs";

const repo = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../../..");
const coordinatorProject = path.join(repo, "src/Coordinator/Coordinator.csproj");
const linuxHostProject = path.join(repo, "src/LinuxHost/LinuxHost.csproj");
const uiDirectory = path.join(repo, "integrations/t3/desktop-ui");
const dotnet = process.env.DOTNET || "dotnet";
const browserPath = process.env.C1_BROWSER_PATH;
const offlineEnabled = process.env.FH_CODEX_OFFLINE_STUB === "1";

test("Codex vertical journey uses the explicit offline transport across UI, bridge, worktree and restart", {
  skip: !offlineEnabled && "Set FH_CODEX_OFFLINE_STUB=1 for the offline Codex transport journey.",
}, async (t) => {
  assert.equal(process.env.FH_CODEX_OFFLINE_STUB, "1");
  assert.ok(browserPath, "C1_BROWSER_PATH must name the installed Chromium executable");

  const tempRoot = await mkdtemp(path.join(os.tmpdir(), "fh-codex-e2e-"));
  const workspace = path.join(tempRoot, "workspace");
  const stateDirectory = path.join(tempRoot, "coordinator-state");
  const profileRoot = path.join(tempRoot, "browser-profiles");
  const profileDirectory = path.join(profileRoot, "journey");
  const buildOptions = dotnetBuildOptions(tempRoot);
  await Promise.all([mkdir(workspace, { recursive: true }), mkdir(stateDirectory), mkdir(profileRoot)]);
  await writeFile(path.join(workspace, "notes.txt"), "base note\n");
  git(workspace, ["init", "-q"]);
  git(workspace, ["config", "user.name", "Offline E2E"]);
  git(workspace, ["config", "user.email", "offline-e2e@example.invalid"]);
  git(workspace, ["add", "notes.txt"]);
  git(workspace, ["commit", "-q", "-m", "initial"]).trim();
  buildProjects(buildOptions);

  const pipeName = `fh-${createHash("sha256").update(path.resolve(stateDirectory)).digest("hex").slice(0, 16)}`;
  const pipePath = path.join(tempRoot, `CoreFxPipe_${pipeName}`);
  const stubStateFile = path.join(stateDirectory, "m4-local", "codex-stub-state.json");
  const stubRpcLog = path.join(stateDirectory, "m4-local", "codex-stub-rpc.jsonl");
  const pipeDirectories = [...new Set([tempRoot, os.tmpdir(), "/tmp"])];
  const oldPipePaths = new Set((await Promise.all(pipeDirectories.flatMap((directory) =>
    readdir(directory).then((names) => names.filter((name) => name.startsWith("CoreFxPipe_")).map((name) => path.join(directory, name)))))).flat());
  let coordinator = null;
  let linuxHost = null;
  let browser = null;
  let cdp = null;
  let hostUrl = null;
  let pageErrors = [];
  let pageExceptions = [];

  t.after(async () => {
    await cleanupBrowser(browser, cdp, null, profileDirectory, { profileRoot });
    await stopChild(linuxHost);
    await stopChild(coordinator);
    if (hostUrl) await waitFor(async () => {
      try { await fetch(hostUrl, { cache: "no-store", signal: AbortSignal.timeout(300) }); return false; }
      catch { return true; }
    }, "LinuxHost listener shutdown", 3000);
    await waitFor(async () => {
      try { await queryStatus(pipePath); return false; }
      catch (error) { return error.code === "ECONNREFUSED" || error.code === "ENOENT"; }
    }, "Coordinator socket shutdown", 5000);
    if (await exists(pipePath)) {
      const socketInfo = await lstat(pipePath);
      assert.equal(socketInfo.isSocket(), true, `refusing to remove non-socket Coordinator path: ${pipePath}`);
      await unlink(pipePath);
    }
    const newPipePaths = (await Promise.all(pipeDirectories.flatMap((directory) =>
      readdir(directory).then((names) => names.filter((name) => name.startsWith("CoreFxPipe_")).map((name) => path.join(directory, name)))))).flat()
      .filter((name) => !oldPipePaths.has(name));
    assert.deepEqual(newPipePaths, [], `new Coordinator sockets remained: ${newPipePaths.join(", ")}`);
    await rm(tempRoot, { recursive: true, force: true, maxRetries: 4, retryDelay: 200 });
    assert.equal(await exists(tempRoot), false, `temporary test directory was not removed: ${tempRoot}`);
  });

  coordinator = startCoordinator(stateDirectory, pipeName, tempRoot, buildOptions, {
    "FH_CODEX_OFFLINE_STUB": "1",
    "FH_NODE_BIN": process.execPath,
    "FH_CODEX_STUB_STATE_FILE": stubStateFile,
    "FH_CODEX_STUB_RPC_LOG": stubRpcLog,
  }, true);
  await waitFor(async () => {
    if (hasExited(coordinator)) throw childFailure(coordinator, "Coordinator exited before /status was ready");
    try { return await queryStatus(pipePath); } catch { return null; }
  }, "Coordinator /status", 30000);

  linuxHost = startChild(dotnet, ["exec", hostBinary(tempRoot), "--pipe", pipeName, "--ui-dir", uiDirectory], "LinuxHost", { TMPDIR: tempRoot });
  const ready = await waitFor(() => {
    if (hasExited(linuxHost)) throw childFailure(linuxHost, "LinuxHost exited before READY");
    const match = linuxHost.stdout.match(/(?:^|\n)READY url=(http:\/\/127\.0\.0\.1:\d+\/\S*) token=([0-9a-f]{64})(?:\r?\n|$)/);
    return match ? { url: match[1], token: match[2] } : null;
  }, "LinuxHost READY", 30000);
  hostUrl = ready.url;
  assert.equal(await exists(pipePath), true, "Coordinator did not bind the expected socket");

  const debugPort = await unusedPort();
  await mkdir(profileDirectory, { recursive: true });
  browser = startBrowser(browserPath, debugPort, profileDirectory, "about:blank", [
    "--no-sandbox", "--disable-dev-shm-usage",
  ]);
  cdp = await connectBrowser(browser, debugPort, { timeoutMs: 20000, requestTimeoutMs: 15000 });
  await cdp.send("Log.enable");
  cdp.socket.addEventListener("message", (event) => {
    let message;
    try { message = JSON.parse(String(event.data)); } catch { return; }
    if (message.method === "Runtime.consoleAPICalled" && message.params?.type === "error") {
      pageErrors.push((message.params.args ?? []).map((arg) => arg.value ?? arg.description ?? "").join(" ") || "console.error");
    }
    if (message.method === "Runtime.exceptionThrown") pageExceptions.push(message.params?.exceptionDetails?.text ?? "uncaught page exception");
    if (message.method === "Log.entryAdded" && message.params?.entry?.level === "error") pageErrors.push(message.params.entry.text ?? "browser log error");
  });
  await cdp.send("Page.addScriptToEvaluateOnNewDocument", {
    source: `(() => {
      window.__m4BrowserErrors = [];
      addEventListener("error", event => window.__m4BrowserErrors.push(String(event.message || event.error || "page error")));
      addEventListener("unhandledrejection", event => window.__m4BrowserErrors.push(String(event.reason || "unhandled rejection")));
      window.fhDesktop = Object.freeze({ pickWorkspaceDir: async () => ${JSON.stringify(workspace)} });
    })();`,
  });
  const origin = new URL(ready.url).origin;
  const auth = await fetch(`${origin}/__m4_auth`, {
    method: "POST", headers: { Authorization: `Bearer ${ready.token}`, Origin: origin },
  });
  assert.equal(auth.status, 200);
  const cookie = /^__m4_session=([^;]+)/.exec(auth.headers.get("set-cookie") ?? "");
  assert.ok(cookie);
  await cdp.send("Network.enable");
  await cdp.send("Network.setCookie", { name: "__m4_session", value: cookie[1], url: ready.url, httpOnly: true, sameSite: "Strict" });
  await cdp.send("Page.navigate", { url: ready.url });

  const evaluate = async (expression) => {
    const result = await cdp.send("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true, userGesture: true });
    if (result.exceptionDetails) throw new Error(result.exceptionDetails.text || "page evaluation failed");
    return result.result?.value;
  };
  const click = async (selector) => {
    const didClick = await evaluate(`(() => { const element = document.querySelector(${JSON.stringify(selector)}); if (!element?.getClientRects().length || element.disabled) return false; element.click(); return true; })()`);
    assert.equal(didClick, true, `visible clickable element not found: ${selector}`);
  };
  const submitPrompt = async (prompt) => {
    await click("#composer-input");
    await cdp.send("Input.insertText", { text: prompt });
    await click("#send-btn");
  };
  const waitForHello = () => waitFor(() => evaluate(`window.__m4Shim?.inbound?.find(message => message.type === "hello-ack") ?? null`),
    "Coordinator-backed hello-ack", 20000);
  const threadState = (key) => evaluate(`(() => {
    const thread = window.__ch?.store?.threadsById.get(${JSON.stringify(key)});
    return thread ? { key: thread.key, lifecycle: thread.lifecycle, workspacePath: thread.workspacePath,
      nativeSessionId: thread.segment?.nativeSessionId, nativeTurnId: thread.activeNativeTurnId,
      completion: thread.completion, pendingDecision: thread.pendingDecision } : null;
  })()`);

  const hello = await waitForHello();
  assert.equal(hello.echoMode, "coordinator");
  await waitFor(() => evaluate(`window.__ch?.info().liveMode === true`), "live UI boot");
  await waitFor(() => evaluate(`window.__m4Shim?.inbound?.some(message => message.operation === "routes.list" && message.type === "m4-ack")`),
    "Routes[] response", 15000);
  const routes = await evaluate(`(() => window.__m4Shim.inbound.find(message => message.operation === "routes.list")?.result?.routes ?? null)()`);
  assert.ok(Array.isArray(routes), "Coordinator did not publish Routes[]");
  assert.deepEqual(routes.map(({ id, label, available, reason }) => ({ id, label, available, reason })), [
    { id: "codex", label: "Codex (offline test transport)", available: true, reason: "offline_test_transport" },
    { id: "deepseek_harness", label: "DeepSeek Harness", available: false,
      reason: "dsh_unavailable_on_linux_and_acp_resume_unqualified" },
  ]);
  t.diagnostic(`Routes[] payload: ${JSON.stringify(routes)}`);

  await click("#workspace-switcher");
  await waitFor(() => evaluate(`window.__m4Shim.outbound.some(message => message.operation === "workspace.select")`), "workspace.select from the shell picker");
  await waitFor(() => evaluate(`window.__ch.store.workspacePath === ${JSON.stringify(workspace)}`), "selected repository path");

  await click("#harness-picker");
  const deepseekRow = await waitFor(() => evaluate(`(() => [...document.querySelectorAll(".model-row")].find(row => row.innerText.includes("DeepSeek Harness"))?.innerText ?? null)()`),
    "unavailable DeepSeek Harness picker row");
  assert.match(deepseekRow, /dsh_unavailable_on_linux_and_acp_resume_unqualified/);
  await click(".model-row:not(.selected)");
  assert.equal(await evaluate(`window.__ch.store.selectedRouteId`), "codex", "unavailable DeepSeek selection must not substitute or replace Codex");
  assert.equal(await evaluate(`document.querySelector("#toast-region")?.innerText.includes("dsh_unavailable_on_linux_and_acp_resume_unqualified")`), true,
    "the UI must explain why DeepSeek Harness is unavailable");

  await click("#new-thread");
  await waitFor(() => evaluate(`window.__ch?.info().threads?.length === 1`), "thread creation in the selected workspace", 20000);
  const first = await evaluate(`window.__ch.info().threads[0]`);
  const firstKey = first.key;
  const firstState = await threadState(firstKey);
  assert.ok(firstState.nativeSessionId, "thread creation did not persist Codex NativeSessionId");
  assert.notEqual(firstState.workspacePath, workspace, "thread WorkspacePath must be its dedicated Git worktree");
  assert.equal(git(firstState.workspacePath, ["rev-parse", "--is-inside-work-tree"]).trim(), "true");

  const editPrompt = "FH_OFFLINE_STUB_EDIT: notes.txt: Approved by offline Codex.";
  await submitPrompt(editPrompt);
  await waitFor(() => evaluate(`document.querySelector(".question-card[aria-label='Approval needed']") !== null`),
    "native Codex approval surfaced in the conversation", 15000);
  const pending = await threadState(firstKey);
  assert.equal(pending.pendingDecision?.kind, "approval");
  const decisionId = pending.pendingDecision.decisionId;
  await click(".question-actions .btn.primary");
  await waitFor(() => evaluate(`window.__m4Shim.outbound.some(message => message.operation === "decision.resolve" && message.approved === true)`),
    "approved decision sent over the bridge");
  await waitFor(() => evaluate(`window.__m4Shim.inbound.some(message => message.operation === "decision.resolve" && message.result?.approved === true)`),
    "Coordinator decision acknowledgement", 15000);
  await waitFor(() => evaluate(`window.__ch.info().threads.find(thread => thread.key === ${JSON.stringify(firstKey)})?.lifecycle === "attention"`),
    "turn completion after approval", 20000);
  const completed = await threadState(firstKey);
  const worktreePath = completed.workspacePath;
  const worktreeText = await readFile(path.join(worktreePath, "notes.txt"), "utf8");
  assert.match(worktreeText, /Approved by offline Codex\./, "the Git worktree file must contain the actual edit");

  const repoDiff = git(worktreePath, ["diff", "HEAD"]);
  const snapshot = await evaluate(`(() => {
    const thread = window.__ch.store.threadsById.get(${JSON.stringify(firstKey)});
    return { unifiedDiff: thread.completion?.unifiedDiff, changedFiles: thread.completion?.changedFiles,
      transcript: document.querySelector("#transcript")?.innerText ?? "" };
  })()`);
  assert.ok(snapshot.unifiedDiff?.length > 0, "completion must include a non-empty UnifiedDiff");
  assert.equal(snapshot.unifiedDiff, repoDiff, "completion UnifiedDiff must match git diff HEAD in the worktree");
  assert.ok(snapshot.changedFiles?.some(file => file.path === "notes.txt" && file.added > 0), "ChangedFiles[] must include file stats");
  assert.match(snapshot.transcript, /Approved by offline Codex\./);

  await click("#details-opener");
  await waitFor(() => evaluate(`document.querySelector("#panel-changes")?.innerText.includes("Approved by offline Codex.")`),
    "Changes panel to render ChangedFiles[] and UnifiedDiff");

  const holdPrompt = "FH_OFFLINE_STUB_HOLD: wait for Stop.";
  await submitPrompt(holdPrompt);
  await waitFor(() => evaluate(`window.__ch.info().threads.find(thread => thread.key === ${JSON.stringify(firstKey)})?.lifecycle === "working"`),
    "second native turn started").catch(async (error) => {
      t.diagnostic(`Second turn debug: ${JSON.stringify(await evaluate(`(() => {
        const thread = window.__ch.store.threadsById.get(${JSON.stringify(firstKey)});
        return { lifecycle: thread?.lifecycle, activeWorkRunning: thread?.activeWorkRunning,
          activeNativeTurnId: thread?.activeNativeTurnId, messages: thread?.messages,
          outbound: window.__m4Shim.outbound.slice(-5).map(({operation, prompt, nativeTurnId}) => ({operation,prompt,nativeTurnId})),
          errors: window.__m4BrowserErrors ?? [] };
      })()`))}`);
      throw error;
    });
  await waitFor(() => evaluate(`window.__ch.store.threadsById.get(${JSON.stringify(firstKey)})?.messages.some(message => message.kind === "stream" && message.text.includes("holding for interrupt"))`),
    "second turn stream before interrupt", 15000);
  const secondTurn = await threadState(firstKey);
  assert.ok(secondTurn.nativeTurnId, "second turn did not retain the native turn id for Stop");
  await click("#stop-btn");
  await waitFor(() => evaluate(`window.__m4Shim.outbound.some(message => message.operation === "turn.interrupt")`), "turn.interrupt sent from the UI");
  await waitFor(() => evaluate(`window.__ch.info().threads.find(thread => thread.key === ${JSON.stringify(firstKey)})?.lifecycle === "attention"`),
    "interrupted turn stopped and moved to attention", 15000);
  assert.match(await evaluate(`document.querySelector("#transcript")?.innerText ?? ""`), /Stopped/);

  const initialRpc = await readFile(stubRpcLog, "utf8");
  const initialCalls = initialRpc.trim().split("\n").filter(Boolean).map(line => JSON.parse(line));
  assert.ok(initialCalls.some(call => call.direction === "server_request" && call.method === "item/fileChange/requestApproval" && call.params?.threadId === firstState.nativeSessionId),
    "offline Codex transport did not issue the real driver approval request");
  assert.ok(initialCalls.some(call => call.direction === "client_response" && call.result?.decision === "approved"),
    "approved decision did not travel back through CodexDriver to the transport");
  assert.equal(initialCalls.filter(call => call.method === "turn/start").length, 2, "both sends must reach the CodexDriver transport");

  await stopChild(coordinator);
  coordinator = startCoordinator(stateDirectory, pipeName, tempRoot, buildOptions, {
    "FH_CODEX_OFFLINE_STUB": "1",
    "FH_NODE_BIN": process.execPath,
    "FH_CODEX_STUB_STATE_FILE": stubStateFile,
    "FH_CODEX_STUB_RPC_LOG": stubRpcLog,
  }, true);
  await waitFor(async () => {
    if (hasExited(coordinator)) throw childFailure(coordinator, "restarted Coordinator exited before /status");
    try { return await queryStatus(pipePath); } catch { return null; }
  }, "restarted Coordinator /status", 30000);
  await cdp.send("Page.reload");
  const restartedHello = await waitForHello();
  assert.equal(restartedHello.echoMode, "coordinator");
  await waitFor(() => evaluate(`window.__ch?.info().threads?.some(thread => thread.key === ${JSON.stringify(firstKey)})`), "thread after Coordinator restart", 20000);
  const resumed = await evaluate(`(() => {
    const thread = window.__ch.store.threadsById.get(${JSON.stringify(firstKey)});
    return { nativeSessionId: thread?.segment?.nativeSessionId, unifiedDiff: thread?.completion?.unifiedDiff,
      changedFiles: thread?.completion?.changedFiles, lifecycle: thread?.lifecycle };
  })()`);
  assert.equal(resumed.nativeSessionId, firstState.nativeSessionId, "restart changed the persisted native Codex session id");
  assert.equal(resumed.unifiedDiff, repoDiff, "restart lost the completion UnifiedDiff");
  const allRpc = (await readFile(stubRpcLog, "utf8")).trim().split("\n").filter(Boolean).map(line => JSON.parse(line));
  const resumeCall = allRpc.find(call => call.method === "thread/resume" && call.params?.threadId === firstState.nativeSessionId);
  assert.ok(resumeCall, "restarted backend did not call thread_resume with the persisted NativeSessionId");

  assert.deepEqual(await evaluate("window.__m4BrowserErrors ?? []"), []);
  assert.deepEqual(pageErrors, []);
  assert.deepEqual(pageExceptions, []);
  t.diagnostic(`Approval round-trip: thread=${firstState.nativeSessionId} decision=${decisionId} requested → UI approved → CodexDriver response approved.`);
  t.diagnostic(`Worktree: ${worktreePath}; ChangedFiles[]=${JSON.stringify(snapshot.changedFiles)}.`);
  t.diagnostic(`Completion UnifiedDiff:\n${snapshot.unifiedDiff}\ngit diff HEAD from worktree:\n${repoDiff}`);
  t.diagnostic(`Interrupt: native turn=${secondTurn.nativeTurnId}; turn.interrupt sent; UI observed Stopped.`);
  t.diagnostic(`Restart resume: thread/resume threadId=${resumeCall.params.threadId}; lifecycle=${resumed.lifecycle}; persisted diff retained.`);
});

test("no-env route guard never substitutes the offline transport", { skip: offlineEnabled }, async (t) => {
  const tempRoot = await mkdtemp(path.join(os.tmpdir(), "fh-codex-guard-"));
  const stateDirectory = path.join(tempRoot, "coordinator-state");
  const workspace = path.join(tempRoot, "workspace");
  await Promise.all([mkdir(stateDirectory), mkdir(workspace)]);
  await writeFile(path.join(workspace, "guard.txt"), "No generated changes expected.\n");
  git(workspace, ["init", "-q"]);
  git(workspace, ["config", "user.name", "Codex route guard"]);
  git(workspace, ["config", "user.email", "route-guard@example.invalid"]);
  git(workspace, ["add", "guard.txt"]);
  git(workspace, ["commit", "-q", "-m", "route guard baseline"]);
  const buildOptions = dotnetBuildOptions(tempRoot);
  buildProjects(buildOptions);
  const pipeName = `fh-${createHash("sha256").update(path.resolve(stateDirectory)).digest("hex").slice(0, 16)}`;
  const pipePath = path.join(tempRoot, `CoreFxPipe_${pipeName}`);
  let coordinator = null;
  let worktreePath = null;
  t.after(async () => {
    await stopChild(coordinator);
    if (worktreePath) {
      try { git(workspace, ["worktree", "remove", "--force", worktreePath]); }
      catch { try { git(workspace, ["worktree", "prune", "--expire", "now"]); } catch { } }
    }
    if (await exists(pipePath)) {
      const socketInfo = await lstat(pipePath);
      assert.equal(socketInfo.isSocket(), true);
      await unlink(pipePath);
    }
    await rm(tempRoot, { recursive: true, force: true, maxRetries: 4, retryDelay: 200 });
  });

  coordinator = startCoordinator(stateDirectory, pipeName, tempRoot, buildOptions, {}, false);
  await waitFor(async () => {
    if (hasExited(coordinator)) throw childFailure(coordinator, "guard Coordinator exited before /status");
    try { return await queryStatus(pipePath); } catch { return null; }
  }, "guard Coordinator /status", 30000);
  const reply = await queryCommand(pipePath, { Id: randomUUID(), Text: "", M4: { Operation: "routes.list" } });
  const result = reply.M4 ?? reply.m4;
  const routes = result?.Routes ?? result?.routes;
  assert.ok(Array.isArray(routes), `Coordinator omitted Routes[]: ${JSON.stringify(reply)}`);
  const routeId = route => route.id ?? route.Id;
  const routeAvailable = route => route.available ?? route.Available;
  const routeReason = route => route.reason ?? route.Reason;
  const routeLabel = route => route.label ?? route.Label;
  assert.equal(routes.some(route => routeId(route) === "local_stub" || route.harnessKind === "local_stub" || route.HarnessKind === "local_stub"), false,
    `no-env route substituted local_stub: ${JSON.stringify(routes)}`);
  const codex = routes.find(route => routeId(route) === "codex");
  assert.ok(codex, `Coordinator omitted the Codex route: ${JSON.stringify(routes)}`);
  if (!routeAvailable(codex)) assert.equal(routeReason(codex), "codex_binary_not_found");
  assert.deepEqual(routes.filter(route => routeId(route) === "deepseek_harness").map(route => ({
    id: routeId(route), label: routeLabel(route), available: routeAvailable(route), reason: routeReason(route),
  })), [{
    id: "deepseek_harness", label: "DeepSeek Harness", available: false,
    reason: "dsh_unavailable_on_linux_and_acp_resume_unqualified",
  }]);
  t.diagnostic(`No-env guard Routes[] payload: ${JSON.stringify(routes)}`);
  t.diagnostic(`Substitution guard: codex.available=${routeAvailable(codex)}; reason=${routeReason(codex) ?? "none"}; local_stub=absent.`);
  if (routeAvailable(codex)) {
    const workspaceReply = await queryCommand(pipePath, {
      Id: randomUUID(), Text: "", M4: { Operation: "workspace.select", WorkspacePath: workspace },
    });
    assert.equal((workspaceReply.M4 ?? workspaceReply.m4)?.Success ?? (workspaceReply.M4 ?? workspaceReply.m4)?.success, true,
      `real Codex guard could not select its temporary Git workspace: ${JSON.stringify(workspaceReply)}`);
    const createReply = await queryCommand(pipePath, {
      Id: randomUUID(), Text: "", M4: { Operation: "thread.create", RouteId: "codex",
        ModelId: (codex.Models ?? codex.models)?.find(model => model.IsDefault ?? model.isDefault)?.ModelId ??
          (codex.Models ?? codex.models)?.[0]?.ModelId ?? (codex.models ?? [])[0]?.modelId },
    });
    const snapshot = (createReply.M4 ?? createReply.m4)?.Snapshot ?? (createReply.M4 ?? createReply.m4)?.snapshot;
    assert.ok(snapshot, `real Codex thread could not be created: ${JSON.stringify(createReply)}`);
    const key = snapshot.ThreadKey ?? snapshot.threadKey;
    worktreePath = snapshot.WorktreePath ?? snapshot.worktreePath ?? snapshot.WorkspacePath ?? snapshot.workspacePath;
    assert.ok(worktreePath);
    const modelId = (snapshot.ActiveSegment ?? snapshot.activeSegment)?.EffectiveModelId ??
      (snapshot.ActiveSegment ?? snapshot.activeSegment)?.effectiveModelId;
    const prompt = "For this route guard, reply with only: S08 real Codex check complete";
    const sendReply = await queryCommand(pipePath, {
      Id: randomUUID(), Text: "", M4: { Operation: "turn.send", ThreadKey: key, Prompt: prompt,
        RouteId: "codex", ModelId: modelId },
    });
    const submission = (sendReply.M4 ?? sendReply.m4)?.Submission ?? (sendReply.M4 ?? sendReply.m4)?.submission;
    assert.ok(submission, `real Codex sidecar did not accept the turn: ${JSON.stringify(sendReply)}`);
    const nativeTurnId = submission.NativeTurnId ?? submission.nativeTurnId;
    const startCursor = submission.StartCursor ?? submission.startCursor;
    assert.ok(nativeTurnId, `real Codex turn returned no native turn id: ${JSON.stringify(submission)}`);
    const completed = await waitFor(async () => {
      const pollReply = await queryCommand(pipePath, {
        Id: randomUUID(), Text: "", M4: { Operation: "turn.poll", ThreadKey: key, NativeTurnId: nativeTurnId,
          AfterSequence: startCursor, PageSize: 50 },
      });
      const poll = (pollReply.M4 ?? pollReply.m4)?.Poll ?? (pollReply.M4 ?? pollReply.m4)?.poll;
      return poll?.Done ?? poll?.done ? poll : null;
    }, "real Codex app-server turn completion", 180000);
    t.diagnostic(`Real binary guard turn: codex_available=true; model=${modelId}; nativeSessionId=${(snapshot.ActiveSegment ?? snapshot.activeSegment)?.NativeSessionId ?? (snapshot.ActiveSegment ?? snapshot.activeSegment)?.nativeSessionId}; nativeTurnId=${nativeTurnId}; terminalEvents=${completed.Events?.map(event => event.EventKind).join(",") ?? completed.events?.map(event => event.eventKind).join(",")}.`);
  }
});

function dotnetBuildOptions(tempRoot) {
  const supplied = process.env.FH_BUILD_ROOT?.trim();
  const buildRoot = supplied ? path.resolve(repo, supplied) : path.join(tempRoot, "build");
  return [`-p:FH_BUILD_ROOT=${buildRoot}`];
}

function buildRoot(tempRoot) {
  const supplied = process.env.FH_BUILD_ROOT?.trim();
  return supplied ? path.resolve(repo, supplied) : path.join(tempRoot, "build");
}

function coordinatorBinary(tempRoot) {
  return path.join(buildRoot(tempRoot), "bin/Coordinator/Debug/net9.0/Coordinator.dll");
}

function hostBinary(tempRoot) {
  return path.join(buildRoot(tempRoot), "bin/LinuxHost/Debug/net9.0/LinuxHost.dll");
}

function buildProjects(buildOptions) {
  for (const project of [coordinatorProject, linuxHostProject]) {
    execFileSync(dotnet, ["build", project, "--configuration", "Debug", "--verbosity", "quiet", ...buildOptions], {
      cwd: repo, encoding: "utf8", stdio: "pipe",
      env: { ...process.env, DOTNET_CLI_TELEMETRY_OPTOUT: "1", DOTNET_NOLOGO: "1" },
    });
  }
}

function startCoordinator(stateDirectory, pipeName, tempRoot, buildOptions, extraEnv, offlineStub) {
  return startChild(dotnet, ["exec", coordinatorBinary(tempRoot),
    "serve", stateDirectory, pipeName,
    ...(offlineStub ? ["--codex-offline-stub"] : []),
  ], offlineStub ? "Codex offline Coordinator" : "Codex guard Coordinator", {
    TMPDIR: tempRoot, ...extraEnv,
  });
}

function startChild(command, args, label, extraEnv = {}) {
  const child = spawn(command, args, {
    cwd: repo, detached: true, windowsHide: true,
    stdio: ["ignore", "pipe", "pipe"],
    env: { ...process.env, ...extraEnv, DOTNET_CLI_TELEMETRY_OPTOUT: "1", DOTNET_NOLOGO: "1" },
  });
  const record = { child, label, command, args, pid: child.pid, stdout: "", stderr: "", spawnError: null };
  child.stdout.setEncoding("utf8"); child.stderr.setEncoding("utf8");
  child.stdout.on("data", chunk => { record.stdout += chunk; });
  child.stderr.on("data", chunk => { record.stderr += chunk; });
  child.once("error", error => { record.spawnError = error; });
  return record;
}

function hasExited(record) {
  return !record || Boolean(record.spawnError) || record.child.exitCode !== null || record.child.signalCode !== null;
}

function childFailure(record, message) {
  return new Error(`${message}; ${record.label} pid=${record.pid} exit=${record.child.exitCode ?? record.child.signalCode ?? "unknown"}; ` +
    `${record.stderr.slice(-3000)}${record.spawnError ? `; ${record.spawnError.message}` : ""}`);
}

async function stopChild(record) {
  if (!record) return;
  try { process.kill(-record.pid, "SIGTERM"); } catch (error) { if (error.code !== "ESRCH") record.child.kill("SIGTERM"); }
  await waitForChildExit(record, 4000);
  if (processGroupAlive(record)) {
    try { process.kill(-record.pid, "SIGKILL"); } catch (error) { if (error.code !== "ESRCH") record.child.kill("SIGKILL"); }
    await waitForChildExit(record, 3000);
  }
  assert.equal(processGroupAlive(record), false, `owned ${record.label} process group remained alive`);
}

async function waitForChildExit(record, timeoutMs) {
  if (hasExited(record)) return;
  await Promise.race([once(record.child, "exit"), new Promise(resolve => setTimeout(resolve, timeoutMs))]);
}

function processGroupAlive(record) {
  try {
    const states = execFileSync("ps", ["-o", "stat=", "-g", String(record.pid)], { encoding: "utf8" })
      .split(/\r?\n/).map(value => value.trim()).filter(Boolean);
    return states.some(state => !state.startsWith("Z"));
  } catch { return false; }
}

function queryStatus(socketPath) { return queryCommand(socketPath, { Id: randomUUID(), Text: "/status" }); }

async function queryCommand(socketPath, command) {
  return new Promise((resolve, reject) => {
    const client = createConnection(socketPath);
    let received = "";
    const timer = setTimeout(() => { client.destroy(); reject(new Error("Coordinator command timed out")); }, 5000);
    client.once("connect", () => client.write(`${JSON.stringify(command)}\n`));
    client.on("data", chunk => {
      received += chunk.toString("utf8");
      const newline = received.indexOf("\n");
      if (newline < 0) return;
      clearTimeout(timer); client.end();
      try { resolve(JSON.parse(received.slice(0, newline))); } catch (error) { reject(error); }
    });
    client.once("error", error => { clearTimeout(timer); reject(error); });
  });
}

function git(directory, args) {
  return execFileSync("git", args, { cwd: directory, encoding: "utf8", env: { ...process.env, GIT_PAGER: "cat", PAGER: "cat", NO_COLOR: "1" } });
}

async function exists(filePath) {
  try { await stat(filePath); return true; } catch { return false; }
}
