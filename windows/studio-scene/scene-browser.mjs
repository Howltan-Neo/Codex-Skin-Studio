// The manager owns this process and its private Chromium child. No debugging
// socket is opened. Each document lives in a fresh disposable browser context,
// with the same isolated proxy boundary as the single-scene renderer.
import { spawn } from "node:child_process";
import { lstat, realpath } from "node:fs/promises";
import path from "node:path";
import { pathToFileURL } from "node:url";

export async function sceneBrowserPath() {
  for (const root of [process.env.ProgramFiles, process.env["ProgramFiles(x86)"]].filter(Boolean)) {
    for (const name of ["Google/Chrome/Application/chrome.exe", "Microsoft/Edge/Application/msedge.exe"]) {
      const file = path.join(root, name);
      if ((await lstat(file).catch(() => null))?.isFile()) return file;
    }
  }
  throw Error("No local Chromium rendering engine");
}

export function sceneBrowserArgs(output, proxy) {
  return [
    "--headless=new", "--disable-default-apps", "--no-default-browser-check", "--renderer-process-limit=2",
    "--no-first-run", "--disable-background-networking", "--disable-sync", "--disable-component-update",
    // --disable-extensions alone still launches Chromium's bundled background
    // pages. They have no role in this disposable, offline WebGL profile.
    "--disable-component-extensions-with-background-pages",
    "--disable-extensions", "--disable-quic", "--force-webrtc-ip-handling-policy=disable_non_proxied_udp",
    "--proxy-server=" + proxy, "--proxy-bypass-list=<-loopback>",
    "--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1",
    "--user-data-dir=" + path.join(output, "profile"), "--enable-gpu", "--enable-unsafe-swiftshader",
  ];
}

// Only the owned scene worker issues the random route. Do not accept URLs,
// filenames, arbitrary methods or options from the application or a page.
export function parseSceneRequest(line) {
  const match = /^open ([0-9a-f]{32}) ([1-9][0-9]{0,4}) ([0-9a-f]{48}) ([1-9][0-9]{0,3}) ([1-9][0-9]{0,3})$/.exec(line);
  if (!match) return null;
  const [, id, port, token, w, h] = match;
  const width = Number(w), height = Number(h);
  if (+port < 1024 || +port > 65535 || width % 2 || height % 2 ||
      width > 2560 || height > 2560 || width * height > 2560 * 1440) return null;
  const origin = "http://127.0.0.1:" + port;
  return { id, origin, url: origin + "/" + token + "/", width, height };
}

export function sceneContexts(call, failed, retire, first = null) {
  const sessions = new Map();
  // The first page starts directly in the new private profile. Chromium
  // may not have reported its target yet when an impatient user switches.
  let initial = first && { id: first.id, url: first.url, initial: true };
  if (initial) sessions.set(initial.id, initial);
  const dispose = async entry => {
    if (entry.initial) {
      if (entry.target) {
        try {
          if (!(await call("Target.closeTarget", { targetId: entry.target }))?.success) retire();
        } catch { retire(); }
      }
      return;
    }
    const browserContextId = entry.context;
    entry.context = null;
    if (browserContextId) {
      // Losing track of a context could leave an unowned renderer running.
      try { await call("Target.disposeBrowserContext", { browserContextId }); }
      catch { retire(); }
    }
  };
  async function remove(entry, report) {
    if (sessions.get(entry.id) !== entry) return;
    sessions.delete(entry.id);
    await dispose(entry);
    if (report) failed(entry.id);
  }
  async function open(request) {
    const { id, origin, url, width, height } = request;
    if (sessions.has(id)) return;
    if (sessions.size >= 4) { failed(id); return; }
    const entry = { id };
    sessions.set(id, entry);
    try {
      const context = await call("Target.createBrowserContext", {
        disposeOnDetach: true, proxyServer: origin, proxyBypassList: "<-loopback>",
      });
      if (!context?.browserContextId) throw Error("Missing isolated context");
      entry.context = context.browserContextId;
      if (sessions.get(id) !== entry) { await dispose(entry); return; }
      const page = await call("Target.createTarget", {
        url, browserContextId: entry.context, newWindow: true, width, height,
      });
      if (!page?.targetId) throw Error("Missing scene window");
      entry.target = page.targetId;
    } catch { await remove(entry, true); }
  }
  return {
    accept(line) {
      const drop = /^drop ([a-f0-9]{32})$/.exec(line);
      if (drop) {
        const entry = sessions.get(drop[1]);
        if (entry) return remove(entry, false);
        return;
      }
      const request = parseSceneRequest(line);
      if (request) return open(request);
    },
    discover(info) {
      if (!initial || info?.type !== "page" || info.url !== initial.url || !info.targetId) return false;
      const entry = initial;
      initial = null;
      entry.target = info.targetId;
      if (sessions.get(entry.id) !== entry) void dispose(entry);
      return true;
    },
    lost(target, crashed = false) {
      if (!target) return;
      for (const entry of sessions.values()) {
        if (entry.target !== target) continue;
        if (!crashed) entry.target = null;
        return remove(entry, true);
      }
    },
  };
}

async function run(output) {
  if (process.env.CODEX_SKIN_STUDIO_PARENT_PIPE !== "1" || !output || !path.isAbsolute(output) ||
      path.relative(output, await realpath(output)) || !(await lstat(output)).isDirectory()) throw Error("Missing owner");
  const browser = await sceneBrowserPath();
  let contexts, incoming = "", closed = false;
  let stop;
  function shutdown() {
    if (closed) return;
    closed = true;
    process.stdin.destroy();
    stop?.();
  }
  for (const stream of [process.stdin, process.stdout]) stream.once("error", shutdown);
  process.stdin.once("end", shutdown);
  process.stdin.setEncoding("utf8");
  process.stdin.on("data", part => {
    incoming += part;
    for (let at; (at = incoming.indexOf("\n")) >= 0;) {
      if (closed || at > 160) { shutdown(); return; }
      const line = incoming.slice(0, at).replace(/\r$/, "");
      incoming = incoming.slice(at + 1);
      if (contexts) { void contexts.accept(line); continue; }
      const request = parseSceneRequest(line);
      if (!request) continue;
      try {
        ({ contexts, stop } = startBrowser(browser, output, request, shutdown));
      } catch { shutdown(); return; }
    }
    if (incoming.length > 160) shutdown();
  });
}

function startBrowser(browser, output, first, shutdown) {
  // Launch the first scene directly: an empty window followed by a second
  // navigation would serialize browser startup with the first GPU work.
  const child = spawn(browser, [
    ...sceneBrowserArgs(output, first.origin), "--remote-debugging-pipe", "--incognito",
    "--window-size=" + first.width + "," + first.height, "--app=" + first.url,
  ], { windowsHide: true, stdio: ["ignore", "ignore", "ignore", "pipe", "pipe"] });
  const writer = child.stdio[3], reader = child.stdio[4];
  const pending = new Map();
  let done = false, serial = 0;
  const discoverTimeout = setTimeout(shutdown, 4000);
  function stop() {
    if (done) return;
    done = true;
    clearTimeout(discoverTimeout);
    for (const op of pending.values()) { clearTimeout(op.timer); op.reject(Error("Renderer stopped")); }
    pending.clear();
    // Let Chromium wind down its renderer/GPU children and profile handles.
    // The manager still bounds the entire process tree on an unresponsive exit.
    if (child.exitCode === null && !child.signalCode) {
      if (writer.writable) writer.end(JSON.stringify({ id: ++serial, method: "Browser.close" }) + "\0");
      const force = setTimeout(() => child.kill(), 500);
      child.once("exit", () => clearTimeout(force));
      force.unref();
    }
  }
  function call(method, params) {
    if (done || pending.size >= 24) return Promise.reject(Error("Renderer unavailable"));
    const id = ++serial;
    return new Promise((resolve, reject) => {
      const timer = setTimeout(shutdown, 4000);
      pending.set(id, { resolve, reject, timer });
      writer.write(JSON.stringify({ id, method, params }) + "\0");
    });
  }
  const contexts = sceneContexts(call, id => {
    if (!done) process.stdout.write("failed " + id + "\n");
  }, shutdown, first);
  child.once("exit", shutdown);
  child.once("error", shutdown);
  for (const stream of [reader, writer]) stream.on("error", shutdown);
  reader.once("end", shutdown);
  let buffer = "";
  reader.setEncoding("utf8");
  reader.on("data", part => {
    if (done) return;
    buffer += part;
    if (buffer.length > 256 * 1024) { shutdown(); return; }
    for (let at; (at = buffer.indexOf("\0")) >= 0;) {
      let msg;
      try { msg = JSON.parse(buffer.slice(0, at)); } catch { shutdown(); return; }
      buffer = buffer.slice(at + 1);
      const op = pending.get(msg.id);
      if (op) {
        clearTimeout(op.timer);
        pending.delete(msg.id);
        if (msg.error) op.reject(Error("Renderer command failed"));
        else op.resolve(msg.result);
      } else if (msg.method === "Target.targetCreated" || msg.method === "Target.targetInfoChanged") {
        if (contexts.discover(msg.params?.targetInfo)) clearTimeout(discoverTimeout);
      } else if (msg.method === "Target.targetDestroyed" || msg.method === "Target.targetCrashed") {
        void contexts.lost(msg.params?.targetId, msg.method === "Target.targetCrashed");
      }
    }
  });
  void call("Target.setDiscoverTargets", { discover: true }).catch(shutdown);
  return { contexts, stop };
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  await run(process.argv[2]).catch(() => { process.exitCode = 1; });
}
