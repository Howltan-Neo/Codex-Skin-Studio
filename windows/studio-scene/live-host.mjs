import { spawn } from "node:child_process";
import { createHash, randomBytes } from "node:crypto";
import { createReadStream } from "node:fs";
import { lstat, open, readFile, realpath, rename, writeFile } from "node:fs/promises";
import { createServer } from "node:http";
import { Readable } from "node:stream";
import { pipeline } from "node:stream/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { readScenePatch } from "./scene-audio-templates.mjs";

const here = path.dirname(fileURLToPath(import.meta.url));
const [sceneFile, output, renderWidth = "2560", renderHeight = "1440"] = process.argv.slice(2);
// Inspector mode is opt-in for an owned child process. Frames travel on
// its bounded stdout pipe. It never publishes a wallpaper, file or ticket.
const inspector = process.argv[6] === "--inspect-scene" && process.env.CODEX_SKIN_STUDIO_PARENT_PIPE === "1";
const width = Number(renderWidth);
const height = Number(renderHeight);
if (!Number.isInteger(width) || !Number.isInteger(height) || width % 2 || height % 2 ||
    width < 2 || width > 2560 || height < 2 || height > 2560 || width * height > 2560 * 1440) {
  throw Error("Invalid scene resolution");
}
if (inspector && (width > 1280 || height > 1280 || width * height > 1280 * 720))
  throw Error("Invalid inspector resolution");
if (!sceneFile || !output || !path.isAbsolute(sceneFile) || !path.isAbsolute(output) ||
    path.extname(sceneFile).toLowerCase() !== ".pkg" || path.relative(output, await realpath(output))) {
  throw Error("Invalid scene session paths");
}
const engine = path.join(here, "webwallgl.global.min.js");
const pkg = await lstat(sceneFile);
if (!pkg.isFile() || pkg.size < 16 || pkg.size > 128 * 1024 * 1024 ||
    path.relative(sceneFile, await realpath(sceneFile))) throw Error("Scene package outside the supported limits");
const sceneHandle = await open(sceneFile, "r");
const sceneInfo = await sceneHandle.stat();
if (!sceneInfo.isFile() || sceneInfo.dev !== pkg.dev || sceneInfo.ino !== pkg.ino ||
    sceneInfo.size !== pkg.size || sceneInfo.mtimeMs !== pkg.mtimeMs) {
  await sceneHandle.close();
  throw Error("Scene package changed during opening");
}
const scenePatch = await readScenePatch(sceneHandle).catch(() => null);
// Keep a single verified bundle. Patching the ASCII hook in bytes avoids
// keeping both the original and a UTF-16 copy alive for the whole session.
async function readEngineWithClock() {
  const info = await lstat(engine);
  if (!info.isFile() || info.size !== 1122847) throw Error("Scene engine integrity check failed");
  const bytes = await readFile(engine);
  if (createHash("sha256").update(bytes).digest("hex") !==
      "469e79fb50ba2991ce1e26af967ccffb797c8937fa927fce148e9340dae85d43") throw Error("Scene engine integrity check failed");
  // The verified 3.1.1 hook retains scripts-off rejection for every other author script.
  const factory = "Be=>ln(Be,Q.textScriptProps,pe())";
  const index = bytes.indexOf(factory);
  if (index < 0 || bytes.indexOf(factory, index + 1) >= 0) throw Error("Scene engine text hook changed");
  return Buffer.concat([
    bytes.subarray(0, index),
    Buffer.from("Be=>(cn&&globalThis.createStudioClock?.(Be,Q,Ke))||ln(Be,Q.textScriptProps,pe())"),
    bytes.subarray(index + factory.length),
  ]);
}
const engineWithClock = await readEngineWithClock();

const browsers = [process.env["ProgramFiles"], process.env["ProgramFiles(x86)"]].filter(Boolean)
  .flatMap((root) => ["Google/Chrome/Application/chrome.exe", "Microsoft/Edge/Application/msedge.exe"].map(name => path.join(root, name)));
let browser;
for (const candidate of browsers) {
  if ((await lstat(candidate).catch(() => null))?.isFile()) { browser = candidate; break; }
}
if (!browser) throw Error("No local Chromium rendering engine");

const token = "/" + randomBytes(24).toString("hex");
const manifestPath = path.join(path.dirname(sceneFile), "project.json");
let manifest = { type: "scene", file: "scene.pkg" };
try {
  const info = await lstat(manifestPath);
  if (info.isFile() && info.size <= 256 * 1024 && !path.relative(manifestPath, await realpath(manifestPath))) {
    const raw = JSON.parse(await readFile(manifestPath, "utf8"));
    if (raw && typeof raw === "object" && !Array.isArray(raw))
      manifest = { ...raw, type: "scene", file: "scene.pkg" };
  }
} catch { /* The scene package can operate with a minimal manifest. */ }
const firstFrame = path.join(output, "first.jpg");
const activity = path.join(output, "playing");
const csp = "default-src 'none'; script-src 'self' 'wasm-unsafe-eval'; style-src 'unsafe-inline'; img-src 'self' data: blob:; media-src 'self' blob:; connect-src 'self' blob:; worker-src blob:; frame-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'";
let first = true;
let writing = false;
let lastContact = Date.now();
let sequence = 0;
let lastTimestamp = -1;
let keyPacket = 0;

async function publish(request, response, isPoster) {
  const limit = isPoster ? 1_500_000 : 2_500_000;
  const mime = isPoster ? "image/jpeg" : "application/json";
  if (writing || request.headers["content-type"] !== mime ||
      Number(request.headers["content-length"]) > limit) { response.writeHead(400).end(); return; }
  writing = true;
  try {
    const chunks = [];
    let size = 0;
    for await (const chunk of request) {
      size += chunk.length;
      if (size > limit) { response.writeHead(413).end(); return; }
      chunks.push(chunk);
    }
    // Ordinary packets fit in one read. Forward that buffer directly and
    // release any split chunks before waiting on a pipe or the filesystem.
    const body = chunks.length === 1 ? chunks[0] : Buffer.concat(chunks, size);
    chunks.length = 0;
    if (inspector) {
      if (!isPoster || size < 16 || body[0] !== 0xff || body[1] !== 0xd8 ||
          body[size - 2] !== 0xff || body[size - 1] !== 0xd9) {
        response.writeHead(400).end(); return;
      }
      const header = Buffer.alloc(4);
      header.writeUInt32LE(size);
      // Waiting for the consumer prevents queuing old frames during a drag.
      await new Promise((resolve, reject) => {
        process.stdout.write(header);
        process.stdout.write(body, error => error ? reject(error) : resolve());
      });
      first = false;
    } else if (isPoster) {
      if (!first || size < 16 || body[0] !== 0xff || body[1] !== 0xd8 ||
          body[size - 2] !== 0xff || body[size - 1] !== 0xd9) {
        response.writeHead(400).end(); return;
      }
      const frame = body;
      const incoming = path.join(output, "first-incoming.jpg");
      await writeFile(incoming, frame, { flag: "wx" });
      await rename(incoming, firstFrame);
      first = false;
      console.log("studio-scene-ready");
    } else {
      const packet = JSON.parse(body.toString("utf8"));
      if (first || !validPacket(packet)) { response.writeHead(400).end(); return; }
      const next = sequence + 1;
      const reference = packet.frames.some(([key]) => key === 1) ? next : keyPacket;
      await replace("packet-incoming.json", `packet-${next % 32}.json`, JSON.stringify({
        n: next, config: packet.config, frames: packet.frames,
      }));
      await replace("packet-index-incoming.json", "packet-index.json", JSON.stringify({ n: next, keyPacket: reference }));
      keyPacket = reference;
      sequence = next;
      lastTimestamp = packet.frames.at(-1)[1];
    }
    lastContact = Date.now();
    response.writeHead(204).end();
  } finally { writing = false; }
}

async function replace(tempName, name, contents) {
  const temporary = path.join(output, tempName);
  await writeFile(temporary, contents);
  const destination = path.join(output, name);
  // A Windows reader can briefly prevent replacing the packet or its index.
  // Keep the old file readable and retry only the atomic rename, within one
  // packet interval. A lost delta would otherwise force a new keyframe.
  for (let wait = 1; ; wait *= 2) {
    try { await rename(temporary, destination); return; }
    catch (error) {
      if (wait > 16 || !["EPERM", "EBUSY", "EACCES"].includes(error.code)) throw error;
      await new Promise(resolve => setTimeout(resolve, wait));
    }
  }
}

function isBase64(value, limit) {
  return typeof value === "string" && value.length <= limit && value.length % 4 === 0 &&
    /^[A-Za-z0-9+/]*={0,2}$/.test(value);
}

function validPacket(packet) {
  const config = packet?.config;
  const frames = packet?.frames;
  if (!config || typeof config.codec !== "string" || !/^(?:avc1\.[a-f0-9]{6}|vp8)$/i.test(config.codec) ||
      !Number.isInteger(config.width) || !Number.isInteger(config.height) ||
      config.width < 2 || config.height < 2 || config.width > width || config.height > height ||
      !isBase64(config.description, 4096) || !Array.isArray(frames) || !frames.length || frames.length > 10) return false;
  let previous = lastTimestamp;
  for (const frame of frames) {
    if (!Array.isArray(frame) || frame.length !== 3 || (frame[0] !== 0 && frame[0] !== 1) ||
        !Number.isSafeInteger(frame[1]) || frame[1] <= previous ||
        !isBase64(frame[2], 1_500_000) || !frame[2]) return false;
    previous = frame[1];
  }
  return true;
}

const routes = new Map([
  [token + "/", ["text/html; charset=utf-8", `<!doctype html><meta charset=utf-8><div id=wallpaper data-width=${width} data-height=${height} data-inspector=${inspector ? 1 : 0} style='position:fixed;top:0;left:0;width:${width}px;height:${height}px'></div><script src=engine.js></script><script src=live.js></script>`]],
  [token + "/scene/project.json", ["application/json", JSON.stringify(manifest)]],
  [token + "/engine.js", ["text/javascript", engineWithClock]],
]);

const server = createServer(async (request, response) => {
  const origin = `http://127.0.0.1:${server.address().port}`;
  try {
    const url = new URL(request.url, origin);
    if (url.origin !== origin || url.search || request.headers.host !== new URL(origin).host) {
      response.writeHead(403).end(); return;
    }
    response.setHeader("Content-Security-Policy", csp);
    response.setHeader("Cache-Control", "no-store");
    response.setHeader("X-Content-Type-Options", "nosniff");
    if (request.method === "POST" && [token + "/poster", token + "/packet"].includes(url.pathname)) {
      if (request.headers.origin !== origin) { response.writeHead(403).end(); return; }
      await publish(request, response, url.pathname.endsWith("/poster"));
      return;
    }
    if (request.method !== "GET") { response.writeHead(405).end(); return; }
    if (url.pathname === token + "/activity") {
      lastContact = Date.now();
      const status = await lstat(activity).catch(() => null);
      const age = Date.now() - (status?.mtimeMs ?? 0);
      if (status?.isFile() && status.size <= 19 && age >= -1000 && age < 2800) {
        const heartbeat = await readFile(activity, "utf8").catch(() => "");
        const fields = /^(15|30|60)(?::([1-9]\d{0,15}))?$/.exec(heartbeat);
        const after = Number(fields?.[2]);
        // A heartbeat can be observed more than once. Ignore the request
        // once the requested random access point is in the ring.
        const refresh = Number.isSafeInteger(after) && after >= keyPacket && after <= sequence;
        response.writeHead(204, { "X-Studio-Fps": fields?.[1] ?? "60", "X-Studio-Key": refresh ? "1" : "0" }).end();
      } else response.writeHead(202).end();
      return;
    }
    if (routes.has(url.pathname)) {
      const [type, body] = routes.get(url.pathname);
      response.writeHead(200, { "Content-Type": type }).end(body); return;
    }
    let resource, mime;
    if (url.pathname === token + "/live.js") [resource, mime] = [path.join(here, "live-client.js"), "text/javascript"];
    if (url.pathname === token + "/scene/scene.pkg") [resource, mime] = [sceneFile, "application/octet-stream"];
    if (!resource || path.relative(resource, await realpath(resource))) { response.writeHead(404).end(); return; }
    if (resource === sceneFile) {
      const current = await sceneHandle.stat();
      if (current.size !== sceneInfo.size || current.mtimeMs !== sceneInfo.mtimeMs) {
        response.writeHead(409).end(); return;
      }
      response.writeHead(200, { "Content-Type": mime, "Content-Length": sceneInfo.size });
      if (!scenePatch) {
        await pipeline(createReadStream(sceneFile, { fd: sceneHandle.fd, autoClose: false,
          start: 0, end: sceneInfo.size - 1 }), response);
        return;
      }
      async function* patchedPackage() {
        if (scenePatch.offset > 0)
          yield* createReadStream(sceneFile, { fd: sceneHandle.fd, autoClose: false,
            start: 0, end: scenePatch.offset - 1 });
        yield scenePatch.bytes;
        const tail = scenePatch.offset + scenePatch.bytes.length;
        if (tail < sceneInfo.size)
          yield* createReadStream(sceneFile, { fd: sceneHandle.fd, autoClose: false,
            start: tail, end: sceneInfo.size - 1 });
      }
      await pipeline(Readable.from(patchedPackage()), response);
      return;
    }
    response.writeHead(200, { "Content-Type": mime });
    createReadStream(resource).on("error", () => response.destroy()).pipe(response);
  } catch { if (response.headersSent) response.destroy(); else response.writeHead(500).end(); }
});
server.on("connect", (_, socket) => socket.destroy());
server.requestTimeout = 5000;
await new Promise((resolve, reject) => server.once("error", reject).listen(0, "127.0.0.1", resolve));
const origin = `http://127.0.0.1:${server.address().port}`;
const child = spawn(browser, [
  // One local document per disposable profile. Avoid the extra browser
  // window and spare renderers. Chromium still isolates sites and workers.
  "--headless=new", "--disable-default-apps", "--no-default-browser-check", "--renderer-process-limit=2",
  "--no-first-run", "--disable-background-networking", "--disable-sync", "--disable-component-update",
  "--disable-extensions", "--disable-quic", "--force-webrtc-ip-handling-policy=disable_non_proxied_udp",
  `--proxy-server=${origin}`, "--proxy-bypass-list=<-loopback>",
  "--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1",
  `--user-data-dir=${path.join(output, "profile")}`, `--window-size=${width},${height}`,
  "--enable-gpu", "--enable-unsafe-swiftshader", "--app=" + origin + token + "/",
], { windowsHide: true, stdio: "ignore" });
let closed = false;
function close() {
  if (closed) return;
  closed = true;
  if (process.env.CODEX_SKIN_STUDIO_PARENT_PIPE === "1") process.stdin.destroy();
  clearInterval(watch);
  child.kill();
  server.closeAllConnections();
  server.close();
  void sceneHandle.close().catch(() => {});
}
const watch = setInterval(() => {
  if (Date.now() - lastContact > (first ? 18000 : 6000)) close();
}, 1000);
if (inspector) process.stdout.once("error", close);
child.once("error", close);
child.once("exit", close);
if (process.env.CODEX_SKIN_STUDIO_PARENT_PIPE === "1") {
  process.stdin.once("end", close);
  process.stdin.once("error", close);
  process.stdin.resume();
}
process.on("SIGINT", close);
process.on("SIGTERM", close);
