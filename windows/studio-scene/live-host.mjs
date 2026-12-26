import { spawn } from "node:child_process";
import { sceneBrowserArgs, sceneBrowserPath } from "./scene-browser.mjs";
import { createHash, randomBytes } from "node:crypto";
import { createReadStream } from "node:fs";
import { lstat, open, readFile, realpath, rename, writeFile } from "node:fs/promises";
import { createServer } from "node:http";
import { Readable } from "node:stream";
import { pipeline } from "node:stream/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { readImageMetadata } from "../scripts/image-metadata.mjs";
import { readScenePatch, sceneDirectoryIndex, sceneWidgets } from "./scene-audio-templates.mjs";

const here = path.dirname(fileURLToPath(import.meta.url));
const [sceneFile, output, renderWidth = "2560", renderHeight = "1440"] = process.argv.slice(2);
// Inspector mode is opt-in for an owned child process. Frames travel on
// its bounded stdout pipe. It never publishes a wallpaper, file or ticket.
const inspector = process.argv[6] === "--inspect-scene" && process.env.CODEX_SKIN_STUDIO_PARENT_PIPE === "1";
const primeEncoder = process.env.CODEX_SKIN_STUDIO_PARENT_PIPE === "1" &&
  process.env.CODEX_SKIN_STUDIO_PRIME_ENCODER === "1" && !inspector;
delete process.env.CODEX_SKIN_STUDIO_PRIME_ENCODER;
const shared = !inspector && process.env.CODEX_SKIN_STUDIO_PARENT_PIPE === "1" &&
  process.env.CODEX_SKIN_STUDIO_SHARED_BROWSER === "1";
delete process.env.CODEX_SKIN_STUDIO_SHARED_BROWSER;
const width = Number(renderWidth);
const height = Number(renderHeight);
if (!Number.isInteger(width) || !Number.isInteger(height) || width % 2 || height % 2 ||
    width < 2 || width > 2560 || height < 2 || height > 2560 || width * height > 2560 * 1440) {
  throw Error("Invalid scene resolution");
}
if (inspector && (width > 1280 || height > 1280 || width * height > 1280 * 720))
  throw Error("Invalid inspector resolution");
const describeOnly = output === "--widget-options";
if (!sceneFile || !output || !path.isAbsolute(sceneFile) || (!describeOnly && !path.isAbsolute(output)) ||
    path.extname(sceneFile).toLowerCase() !== ".pkg" || (!describeOnly && path.relative(output, await realpath(output)))) {
  throw Error("Invalid scene session paths");
}
const engine = path.join(here, "webwallgl.global.min.js");
const pkg = await lstat(sceneFile);
if (!pkg.isFile() || pkg.size < 16 || pkg.size > 192 * 1024 * 1024 ||
    path.relative(sceneFile, await realpath(sceneFile))) throw Error("Scene package outside the supported limits");
const sceneHandle = await open(sceneFile, "r");
const sceneInfo = await sceneHandle.stat();
if (!sceneInfo.isFile() || sceneInfo.dev !== pkg.dev || sceneInfo.ino !== pkg.ino ||
    sceneInfo.size !== pkg.size || sceneInfo.mtimeMs !== pkg.mtimeMs) {
  await sceneHandle.close();
  throw Error("Scene package changed during opening");
}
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
let widgets = [];
// Reuse the bounded header read. Small archives are faster in one request.
let directory;
const indexLargeScene = !describeOnly && sceneInfo.size >= 16 * 1024 * 1024;
const scenePatch = await readScenePatch(sceneHandle, (metadata, hands) => {
  widgets = sceneWidgets(metadata, manifest, hands);
}, indexLargeScene ? files => { directory = files; } : undefined).catch(() => null);
if (describeOnly) {
  await sceneHandle.close();
  const result = JSON.stringify(widgets.map(({ key, defaultEnabled, requires }) => ({ key, defaultEnabled, requires })));
  // The small result fits in the owned child pipe. No browser is launched.
  await new Promise(resolve => process.stdout.end(result, resolve));
  process.exit(0);
}

function validSettings(value) {
  if (!value || typeof value !== "object" || Array.isArray(value)) return {};
  return Object.fromEntries(widgets.filter(w => Object.hasOwn(value, w.key) && typeof value[w.key] === "boolean")
    .map(w => [w.key, value[w.key]]));
}
let settings = {};
const initial = process.env.STUDIO_SCENE_WIDGETS;
delete process.env.STUDIO_SCENE_WIDGETS;
if (initial && initial.length <= 1024) {
  try { settings = validSettings(JSON.parse(initial)); } catch { /* Use scene defaults. */ }
}
let stream, pendingSettings = false;
// A visible Studio inspector can borrow one still from the active renderer.
// The ready line has already been consumed. A bounded binary response follows
// only a parent-initiated request, never a page-initiated event or a timer.
let stillId = 0, stillRequest;
function finishStill(id, bytes) {
  if (stillRequest?.id !== id) return;
  clearTimeout(stillRequest.timer);
  stillRequest = undefined;
  const header = Buffer.alloc(4);
  header.writeUInt32LE(bytes?.length ?? 0);
  process.stdout.write(header);
  if (bytes) process.stdout.write(bytes);
}
function requestStill() {
  if (inspector || first || stillRequest) return;
  const id = ++stillId;
  stillRequest = { id, timer: setTimeout(() => finishStill(id), 1800) };
  if (!stream || stream.destroyed || stream.writableNeedDrain) finishStill(id);
  else stream.write("data: " + JSON.stringify({ still: id }) + "\n\n");
}
function sendSettings() {
  if (!stream || stream.destroyed) return;
  if (stream.writableNeedDrain) { pendingSettings = true; return; }
  pendingSettings = false;
  stream.write("data: " + JSON.stringify({ settings }) + "\n\n");
}
function receive(line) {
  if (line.length > 1024) return;
  try {
    const message = JSON.parse(line);
    if (shared && message?.dedicated === true) {
      startDedicated();
    } else if (message?.settings && typeof message.settings === "object" && !Array.isArray(message.settings)) {
      settings = validSettings(message.settings);
      sendSettings();
    } else if (message?.still === true) {
      requestStill();
    } else if (settings.media === true && typeof message?.track === "string" && message.track.length <= 175 &&
        !/[\u0000-\u001f\u007f]/.test(message.track) && stream && !stream.destroyed && !stream.writableNeedDrain) {
      stream.write("data: " + JSON.stringify({ track: message.track }) + "\n\n");
    } else if (settings.audio === true && Number.isInteger(message?.peak) && message.peak >= 0 &&
      message.peak <= 100 && stream && !stream.destroyed && !stream.writableNeedDrain) {
      stream.write("data: " + JSON.stringify({ peak: message.peak }) + "\n\n");
    }
  } catch { /* Never evaluate data from the parent pipe. */ }
}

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
  // Use the editor's radians-based transform without enabling SceneScript.
  // Only numeric layer IDs derived from validated metadata reach these setters.
  const marker = "p=vn,wt&&fe(t,e,";
  const setters = scenePatch?.hands?.length || widgets.some(w => w.targets.length);
  const pose = setters ? bytes.indexOf(marker) : -1;
  if (setters && (pose < index || bytes.indexOf(marker, pose + 1) >= 0))
    throw Error("Scene engine rotation hook changed");
  return Buffer.concat([
    bytes.subarray(0, index),
    Buffer.from("Be=>(cn&&globalThis.createStudioClock?.(Be,Q,Ke))||ln(Be,Q.textScriptProps,pe())"),
    bytes.subarray(index + factory.length, pose < 0 ? bytes.length : pose),
    ...(pose < 0 ? [] : [
      Buffer.from("globalThis.studioLayerVisible=(id,visible)=>Xu(id,{visible}),globalThis.studioRotate=(id,z)=>Xu(id,{angles:[,,z]}),"),
      bytes.subarray(pose),
    ]),
  ]);
}
const engineWithClock = await readEngineWithClock();

const browser = await sceneBrowserPath();
let child, routeTimeout, recovering = false;
let acceptedDocument = false;

let token = "/" + randomBytes(24).toString("hex");
const firstFrame = path.join(output, "first.jpg");
const activity = path.join(output, "playing");
const csp = "default-src 'none'; script-src 'self' 'wasm-unsafe-eval'; style-src 'unsafe-inline'; img-src 'self' data: blob:; media-src 'self' blob:; connect-src 'self' blob:; worker-src blob:; frame-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'";
let first = true;
let writing = false;
let lastContact = Date.now();
let sequence = 0;
let lastTimestamp = -1;
let keyPacket = 0;

async function publish(request, response, isPoster, still) {
  const generation = token;
  const limit = isPoster ? 1_500_000 : 2_500_000;
  const mime = isPoster ? "image/jpeg" : "application/json";
  if ((still ? still.receiving : writing) || request.headers["content-type"] !== mime ||
      Number(request.headers["content-length"]) > limit) { response.writeHead(400).end(); return; }
  if (still) still.receiving = true;
  else writing = true;
  try {
    const chunks = [];
    let size = 0;
    for await (const chunk of request) {
      size += chunk.length;
      if (size > limit) { response.writeHead(413).end(); return; }
      chunks.push(chunk);
    }
    if (generation !== token) { response.writeHead(409).end(); return; }
    // Ordinary packets fit in one read. Forward that buffer directly and
    // release any split chunks before waiting on a pipe or the filesystem.
    const body = chunks.length === 1 ? chunks[0] : Buffer.concat(chunks, size);
    chunks.length = 0;
    if (still || inspector) {
      if (!isPoster || size < 16 || body[0] !== 0xff || body[1] !== 0xd8 ||
          body[size - 2] !== 0xff || body[size - 1] !== 0xd9) {
        response.writeHead(400).end(); return;
      }
      if (still) {
        finishStill(still.id, body);
        response.writeHead(204).end();
        return;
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
      if ((!first && !recovering) || size < 16 || size > 1_500_000 || !readImageMetadata(body, ".jpg") || body[0] !== 0xff || body[1] !== 0xd8 ||
          body[size - 2] !== 0xff || body[size - 1] !== 0xd9) {
        response.writeHead(400).end(); return;
      }
      if (recovering) {
        // The replacement browser has a new media clock. Keep the immutable
        // poster, ticket and packet numbering. Do not write into the still pipe.
        recovering = false;
        lastTimestamp = -1;
        lastContact = Date.now();
        response.writeHead(204).end();
        return;
      }
      const frame = body;
      const incoming = path.join(output, "first-incoming.jpg");
      await writeFile(incoming, frame, { flag: "wx" });
      await rename(incoming, firstFrame);
      first = false;
      if (generation !== token) recovering = true;
      // Only the parent receives the digest of the exact validated bytes.
      // A modified file on disk must never inherit this validation.
      if (process.env.CODEX_SKIN_STUDIO_POSTER_RECEIPT === "1")
        console.log("studio-scene-ready:" + createHash("sha256").update(frame).digest("hex"));
      else console.log("studio-scene-ready");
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
  } finally { if (!still) writing = false; }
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
  ["/", ["text/html; charset=utf-8", `<!doctype html><meta charset=utf-8><div id=wallpaper data-prime=${primeEncoder ? 1 : 0} data-widgets='${JSON.stringify({widgets,settings})}' data-hands='${JSON.stringify(scenePatch?.hands ?? [])}' data-width=${width} data-height=${height} data-indexed=${directory ? 1 : 0} data-inspector=${inspector ? 1 : 0} style='position:fixed;top:0;left:0;width:${width}px;height:${height}px'></div><script src=engine.js></script><script src=live.js></script>`]],
  ["/scene/project.json", ["application/json", JSON.stringify(manifest)]],
  ["/engine.js", ["text/javascript", engineWithClock]],
]);

const entryPrefix = "/scene/part/";

const server = createServer(async (request, response) => {
  const origin = `http://127.0.0.1:${server.address().port}`;
  try {
    const url = new URL(request.url, origin);
    if (url.origin !== origin || url.search || request.headers.host !== new URL(origin).host) {
      response.writeHead(403).end(); return;
    }
    if (!url.pathname.startsWith(token + "/")) { response.writeHead(404).end(); return; }
    const route = url.pathname.slice(token.length);
    response.setHeader("Content-Security-Policy", csp);
    response.setHeader("Cache-Control", "no-store");
    response.setHeader("X-Content-Type-Options", "nosniff");
    if (request.method === "POST" && stillRequest && route === "/still/" + stillRequest.id) {
      if (request.headers.origin !== origin) { response.writeHead(403).end(); return; }
      await publish(request, response, true, stillRequest);
      return;
    }
    if (request.method === "POST" && ["/poster", "/packet"].includes(route)) {
      if (request.headers.origin !== origin) { response.writeHead(403).end(); return; }
      await publish(request, response, route.endsWith("/poster"));
      return;
    }
    if (request.method !== "GET") { response.writeHead(405).end(); return; }
    if (widgets.length && route === "/events") {
      stream?.end();
      stream = response;
      response.writeHead(200, { "Content-Type": "text/event-stream", "Cache-Control": "no-store" });
      response.on("close", () => { if (stream === response) stream = null; });
      response.on("drain", () => { if (stream === response && pendingSettings) sendSettings(); });
      sendSettings();
      return;
    }
    if (route === "/activity") {
      lastContact = Date.now();
      const status = await lstat(activity).catch(() => null);
      const age = Date.now() - (status?.mtimeMs ?? 0);
      if (status?.isFile() && status.size <= 32 && age >= -1000 && age < 2800) {
        const heartbeat = await readFile(activity, "utf8").catch(() => "");
        const fields = /^(15|24|30|45|60)(?::([1-9]\d{0,15}))?(?:@([1-4]))?(?:~(0|360|480|540|720|900|1080|1440|2160))?$/.exec(heartbeat);
        // Reading during a heartbeat write can yield an empty file. Preserve the
        // last known mode, instead of briefly rebuilding the full-size stream.
        if (!fields) { response.writeHead(204).end(); return; }
        const after = Number(fields[2]);
        // A heartbeat can be observed more than once. Ignore the request
        // once the requested random access point is in the ring.
        const refresh = Number.isSafeInteger(after) && after >= keyPacket && after <= sequence;
        response.writeHead(204, { "X-Studio-Fps": fields[1], "X-Studio-Performance": fields[3] ?? "0",
          "X-Studio-Resolution": fields[4] ?? "0", "X-Studio-Key": refresh ? "1" : "0" }).end();
      } else response.writeHead(202).end();
      return;
    }
    if (routes.has(route)) {
      if (shared && route === "/") {
        if (acceptedDocument) { response.writeHead(409).end(); return; }
        acceptedDocument = true;
        clearTimeout(routeTimeout);
      }
      const [type, body] = routes.get(route);
      response.writeHead(200, { "Content-Type": type }).end(body); return;
    }
    let resource, mime, part;
    const readIndex = directory && route === "/scene/index";
    if (readIndex) resource = sceneFile;
    // A request can select only a checked entry by ordinal. Package names
    // never become host paths, and clients cannot specify arbitrary ranges.
    if (directory && route.startsWith(entryPrefix)) {
      const index = route.slice(entryPrefix.length);
      if (/^(?:0|[1-9]\d{0,3})$/.test(index)) part = directory[Number(index)];
      if (!part) { response.writeHead(404).end(); return; }
      [resource, mime] = [sceneFile, "application/octet-stream"];
    }
    if (route === "/live.js") [resource, mime] = [path.join(here, "live-client.js"), "text/javascript"];
    if (route === "/scene/scene.pkg") [resource, mime] = [sceneFile, "application/octet-stream"];
    if (!resource || path.relative(resource, await realpath(resource))) { response.writeHead(404).end(); return; }
    if (resource === sceneFile) {
      const current = await sceneHandle.stat();
      if (current.size !== sceneInfo.size || current.mtimeMs !== sceneInfo.mtimeMs) {
        response.writeHead(409).end(); return;
      }
      if (readIndex) {
        const index = await sceneDirectoryIndex(sceneHandle, directory, scenePatch);
        response.writeHead(200, { "Content-Type": "application/json" }).end(JSON.stringify(index));
        return;
      }
      if (part) {
        response.writeHead(200, { "Content-Type": mime, "Content-Length": part.length });
        if (scenePatch && part.offset === scenePatch.offset) response.end(scenePatch.bytes);
        else await pipeline(createReadStream(sceneFile, { fd: sceneHandle.fd, autoClose: false,
          start: part.offset, end: part.offset + part.length - 1 }), response);
        return;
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
let closed = false;
function startDedicated() {
  if (closed || child) return;
  clearTimeout(routeTimeout);
  // If discovery times out, a late pooled navigation must not claim the
  // dedicated document or post more frames under the old capability.
  if (shared) {
    token = "/" + randomBytes(24).toString("hex");
    stream?.end();
    server.closeAllConnections();
  }
  acceptedDocument = false;
  recovering = !first;
  lastContact = Date.now();
  child = spawn(browser, [
    ...sceneBrowserArgs(output, origin), "--window-size=" + width + "," + height, "--app=" + origin + token + "/",
  ], { windowsHide: true, stdio: "ignore" });
  child.once("error", close);
  child.once("exit", close);
}
if (shared) {
  // Only the manager reads this line. No debugging service or scene paths
  // are exposed to a page. An unsupported browser uses our original path.
  console.log("studio-scene-route:" + server.address().port + " " + token.slice(1));
  routeTimeout = setTimeout(() => {
    if (acceptedDocument || closed || child) return;
    console.error("studio-scene-route-failed");
    startDedicated();
  }, 4000);
} else startDedicated();
function close() {
  if (closed) return;
  closed = true;
  if (process.env.CODEX_SKIN_STUDIO_PARENT_PIPE === "1") process.stdin.destroy();
  clearInterval(watch);
  clearTimeout(routeTimeout);
  child?.kill();
  server.closeAllConnections();
  server.close();
  void sceneHandle.close().catch(() => {});
}
const watch = setInterval(() => {
  if (Date.now() - lastContact > (first || recovering ? 18000 : 6000)) close();
}, 1000);
if (shared || inspector || widgets.length) process.stdout.once("error", close);
if (process.env.CODEX_SKIN_STUDIO_PARENT_PIPE === "1") {
  process.stdin.once("end", close);
  process.stdin.once("error", close);
  if (shared || widgets.length) {
    let partial = "", discard = false;
    process.stdin.setEncoding("utf8");
    process.stdin.on("data", chunk => {
      // Lines may span reads. Discard a whole oversized message, including its tail.
      const lines = chunk.split("\n");
      for (let i = 0; i < lines.length; i++) {
        if (partial.length + lines[i].length > 1024) discard = true;
        if (!discard) partial += lines[i];
        if (i < lines.length - 1) {
          if (!discard) receive(partial.trim());
          partial = "";
          discard = false;
        }
      }
    });
  }
  process.stdin.resume();
}
process.on("SIGINT", close);
process.on("SIGTERM", close);
