import { spawn } from "node:child_process";
import { access, realpath, mkdtemp, readFile, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";

const browserPaths = [
  "C:/Program Files/Google/Chrome/Application/chrome.exe",
  "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe",
];

async function closeBrowser(browser, profile) {
  if (browser.exitCode === null && browser.signalCode === null && browser.pid) {
    const exit = new Promise((done) => browser.once("exit", done));
    browser.kill();
    await Promise.race([exit, new Promise((done) => setTimeout(done, 5000).unref())]);
  }
  await rm(profile, { recursive: true, force: true, maxRetries: 8, retryDelay: 300 });
}

async function startBrowser() {
  const temp = await realpath(tmpdir());
  const failures = [];
  for (const executable of browserPaths) {
    try { await access(executable); } catch { continue; }
    const profile = await mkdtemp(join(temp, "studio-appearance-browser-"));
    const browser = spawn(executable, [
      "--headless=new", "--disable-background-networking", "--no-first-run", "--no-default-browser-check",
      "--remote-debugging-address=127.0.0.1", "--remote-debugging-port=0", `--user-data-dir=${profile}`, "about:blank",
    ], { stdio: "ignore", windowsHide: true });
    let spawnError;
    browser.once("error", (error) => { spawnError = error; });
    const deadline = Date.now() + 45_000;
    while (!spawnError && browser.exitCode === null && browser.signalCode === null && Date.now() < deadline) {
      try {
        const lines = await readFile(join(profile, "DevToolsActivePort"), "utf8");
        const port = Number(lines.split("\n")[0]);
        if (Number.isInteger(port) && port > 0 && port <= 65535) return { browser, profile, port };
      } catch (error) {
        if (error.code !== "ENOENT" && error.code !== "EBUSY" && error.code !== "EPERM") {
          await closeBrowser(browser, profile);
          throw error;
        }
      }
      await new Promise((done) => setTimeout(done, 150));
    }
    failures.push(`${executable.split("/").pop()} (${spawnError?.code ?? browser.exitCode ?? "startup timeout"})`);
    await closeBrowser(browser, profile);
  }
  throw new Error(`No independent Chrome or Edge test endpoint available: ${failures.join(", ")}`);
}

export async function openFixtureBrowser() {
  const { browser, profile, port } = await startBrowser();
  let socket;
  const close = async () => {
    socket?.close();
    await closeBrowser(browser, profile);
  };
  try {
    const target = await fetch(`http://127.0.0.1:${port}/json/new?about:blank`, { method: "PUT" }).then((response) => response.json());
    socket = new WebSocket(target.webSocketDebuggerUrl);
    await new Promise((resolveOpen, reject) => {
      socket.addEventListener("open", resolveOpen, { once: true });
      socket.addEventListener("error", reject, { once: true });
    });
    let sequence = 0;
    const pending = new Map();
    socket.addEventListener("message", (event) => {
      const message = JSON.parse(event.data);
      if (!message.id || !pending.has(message.id)) return;
      const { resolve: resolveCommand, reject } = pending.get(message.id);
      pending.delete(message.id);
      if (message.error) reject(new Error(message.error.message));
      else resolveCommand(message.result);
    });
    function command(method, params = {}) {
      const id = ++sequence;
      return new Promise((resolveCommand, reject) => {
        pending.set(id, { resolve: resolveCommand, reject });
        socket.send(JSON.stringify({ id, method, params }));
      });
    }
    async function evaluate(expression) {
      const result = await command("Runtime.evaluate", { expression, returnByValue: true, awaitPromise: true });
      if (result.exceptionDetails) throw new Error(result.exceptionDetails.text);
      return result.result.value;
    }
    return { profile, socket, command, evaluate, close };
  } catch (error) {
    await close();
    throw error;
  }
}
