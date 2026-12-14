const root = document.getElementById("wallpaper");
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const canvasBlob = (canvas, quality) => new Promise((resolve) => canvas.toBlob(resolve, "image/jpeg", quality));
const abort = new AbortController();
const submit = (route, body, contentType) => fetch(route, {
  method: "POST", headers: { "Content-Type": contentType }, body, signal: abort.signal,
});

// Treat the author text as format hints. Only these built-in formatters run.
globalThis.createStudioClock = (source, layer, properties) => {
  if (typeof source !== "string" || source.length > 16_000 || !/\bnew\s+Date\s*\(\s*\)/.test(source)) return null;
  const clock = /\.getHours\s*\(\s*\)/.test(source) && /\.getMinutes\s*\(\s*\)/.test(source);
  const calendar = /\.getDate\s*\(\s*\)/.test(source) && /\.getMonth\s*\(\s*\)/.test(source) &&
    /\.getFullYear\s*\(\s*\)/.test(source);
  if (!clock && !calendar) return null;
  const read = (key, fallback) => {
    const raw = layer.textScriptProps?.[key];
    const value = raw && typeof raw === "object" ? properties?.[raw.user] ?? raw.value : raw;
    return typeof value === typeof fallback ? value : fallback;
  };
  const safeSeparator = (key, fallback) => {
    const value = read(key, fallback);
    return /^[ .:/·—-]{0,4}$/u.test(value) ? value : fallback;
  };
  const pad = (value) => String(value).padStart(2, "0");
  let previousSecond = -1;
  let text = "";
  const format = () => {
    const second = Math.floor(Date.now() / 1000);
    if (second === previousSecond) return text;
    previousSecond = second;
    const now = new Date(second * 1000);
    if (clock) {
      const hour = read("use24hFormat", true) ? now.getHours() : now.getHours() % 12 || 12;
      const parts = [pad(hour), pad(now.getMinutes())];
      const delimiter = safeSeparator("delimiter", ":");
      if (read("showSeconds", /\d{2}:\d{2}:\d{2}/.test(layer.text ?? ""))) parts.push(pad(now.getSeconds()));
      text = parts.join(delimiter);
      if (/value\s*=\s*["']-["']\s*\+\s*hours/.test(source)) text = "-" + text + "-";
    } else {
      const weekday = ["SUN", "MON", "TUE", "WED", "THU", "FRI", "SAT"][now.getDay()];
      const styledDate = layer.textScriptProps?.monthFormat !== undefined;
      if (styledDate) {
        const monthFormat = read("monthFormat", "1");
        const month = monthFormat === "1" ? String(now.getMonth() + 1) :
          now.toLocaleString("en-US", { month: monthFormat === "2" ? "short" : "long" }).toUpperCase();
        const delimiter = read("useDelimiter", false) ? safeSeparator("addDelimiter", "/") : " ";
        const date = [now.getDate(), month, now.getFullYear()].join(delimiter || " ");
        const day = read("dayFormat", "1") === "2" ?
          now.toLocaleString("en-US", { weekday: "long" }).toUpperCase() : weekday;
        const dayOnly = /return\s+day\[date\.getDay\(\)\]\s*\}/.test(source);
        text = read("showDay", false) ? (dayOnly ? day : day + (read("alignVertical", false) ? "\n" : " ") + date) : date;
      } else {
        text = [now.getFullYear(), pad(now.getMonth() + 1), pad(now.getDate())].join("-");
        if (/\.getDay\s*\(\s*\)/.test(source)) text += " " + weekday;
      }
    }
    return text;
  };
  return {
    engine: {},
    hasUpdate: true,
    thisLayer: { get pointsize() { return layer.textPointsize; }, get font() { return layer.textFont; } },
    init: format,
    callUpdate: format,
    applyUserProperties(next) { properties = { ...properties, ...next }; previousSecond = -1; },
  };
};

function base64(bytes) {
  if (typeof bytes.toBase64 === "function") return bytes.toBase64();
  let value = "";
  for (let offset = 0; offset < bytes.length; offset += 16384)
    value += String.fromCharCode(...bytes.subarray(offset, offset + 16384));
  return btoa(value);
}

async function encoderChoices(width, height) {
  const choices = [];
  for (const [codec, hardware, maxWidth, fps] of [
    ["avc1.640033", "prefer-hardware", width, 60],
    ["avc1.640033", "no-preference", width, 60],
    ["vp8", "prefer-hardware", width, 30],
    ["vp8", "no-preference", Math.min(width, 1920), 30],
  ]) {
    const safeWidth = maxWidth - maxWidth % 2;
    const safeHeight = Math.max(2, Math.floor(height * safeWidth / width / 2) * 2);
    const config = {
      codec, width: safeWidth, height: safeHeight, framerate: fps,
      bitrate: Math.max(3_500_000, Math.round(safeWidth * safeHeight * fps * .08)),
      hardwareAcceleration: hardware, latencyMode: "realtime",
      ...(codec.startsWith("avc1") ? { avc: { format: "avc" } } : {}),
    };
    if ((await VideoEncoder.isConfigSupported(config).catch(() => null))?.supported) choices.push(config);
  }
  return choices;
}

// A scene can finish loading before its first video texture arrives. A
// tiny JPEG can be a clear color. Probe just those frames, once per host,
// and bound the wait so intentional flat backgrounds still open.
async function firstSceneFrame(source, quality) {
  const first = await canvasBlob(source, quality);
  if (!first || first.size > 1200 + source.width * source.height / 56 || abort.signal.aborted) return first;
  try {
    const probe = new OffscreenCanvas(24, 14).getContext("2d", { willReadFrequently: true });
    if (!probe) return first;
    const start = performance.now();
    for (let attempt = 0; attempt < 12 && !abort.signal.aborted; attempt++) {
      probe.drawImage(source, 0, 0, 24, 14);
      const pixels = probe.getImageData(0, 0, 24, 14).data;
      for (let p = 4; p < pixels.length; p += 4) {
        if (Math.abs(pixels[p] - pixels[0]) > 3 || Math.abs(pixels[p + 1] - pixels[1]) > 3 ||
            Math.abs(pixels[p + 2] - pixels[2]) > 3) return (await canvasBlob(source, quality)) ?? first;
      }
      if (performance.now() - start >= 760) break;
      await sleep(60);
      await new Promise(requestAnimationFrame);
    }
  } catch { /* A browser without a readable probe can still display its JPEG. */ }
  return first;
}

async function run() {
  const width = Number(root.dataset.width);
  const height = Number(root.dataset.height);
  const scene = WebWallGL.createScene(root, { fps: 60, renderDpr: 1, scripts: false, volume: 0, localAssets: "off" });
  await scene.load(WebWallGL.httpSource("./scene"));
  await new Promise(requestAnimationFrame);
  await new Promise(requestAnimationFrame);
  const source = scene.canvas;
  if (!source?.width || !source.height) return;
  if (root.dataset.inspector === "1") {
    // Studio alone requests this small, muted preview. One frame may be
    // in flight. The wallpaper's encoder and playback settings stay separate.
    scene.setFps(15);
    let initial = true;
    try {
      while (!abort.signal.aborted) {
        const start = performance.now();
        const frame = await (initial ? firstSceneFrame(source, .88) : canvasBlob(source, .88));
        initial = false;
        if (!frame || frame.size > 1_500_000 || !(await submit("./poster", frame, "image/jpeg")).ok) break;
        await sleep(Math.max(0, 1000 / 15 - (performance.now() - start)));
      }
    } finally { scene.pause(); }
    return;
  }
  for (const quality of [.93, .82, .7]) {
    const poster = await (quality === .93 ? firstSceneFrame(source, quality) : canvasBlob(source, quality));
    if (poster && poster.size <= 1_500_000) {
      if (!(await submit("./poster", poster, "image/jpeg")).ok) return;
      break;
    }
    if (quality === .7) return;
  }

  let rendererActive = false;
  let requestedFps = 60;
  let activeCheck = 0;
  // An intra frame can consume most of the encoder's budget for the next
  // quarter second. Request one only on startup, resume or lost references.
  let keyRequestedAt = -Infinity;
  let captureAt = 0;
  let needKey = true;
  let failure = false;
  let queue = [];
  let decoderConfig;
  let posting = false;
  let lastPost = 0;
  let choice = -1;
  let encoder;
  let target;
  const resized = document.createElement("canvas");
  let resizedContext;

  function configureNext() {
    if (encoder && encoder.state !== "closed") encoder.close();
    target = choices[++choice];
    if (!target) return false;
    const width = target.width, height = target.height;
    if (source.width !== width || source.height !== height) {
      resized.width = width;
      resized.height = height;
      resizedContext = resized.getContext("2d", { alpha: false });
    } else resizedContext = null;
    decoderConfig = null;
    queue = [];
    captureAt = 0;
    needKey = true;
    failure = false;
    keyRequestedAt = -Infinity;
    scene.setFps(Math.min(requestedFps, target.framerate));
    const currentEncoder = new VideoEncoder({
      error: () => { if (encoder === currentEncoder) failure = true; },
      output: (chunk, metadata) => {
        if (encoder !== currentEncoder) return;
        if (metadata?.decoderConfig) {
          const config = metadata.decoderConfig;
          decoderConfig = { codec: config.codec, width, height,
            description: config.description ? base64(new Uint8Array(config.description)) : "" };
        }
        if (chunk.byteLength > 1_100_000 || queue.length === 10) {
          queue = [];
          needKey = true;
          return;
        }
        if (needKey && !queue.length && chunk.type !== "key") return;
        if (chunk.type === "key") needKey = false;
        const bytes = new Uint8Array(chunk.byteLength);
        chunk.copyTo(bytes);
        queue.push([chunk.type === "key" ? 1 : 0, chunk.timestamp, base64(bytes)]);
      },
    });
    encoder = currentEncoder;
    try { encoder.configure(target); }
    catch { failure = true; }
    return true;
  }

  scene.pause();
  const choices = typeof VideoEncoder === "function" && typeof VideoFrame === "function"
    ? await encoderChoices(width, height) : [];
  if (!configureNext()) return;
  try {
    while (!abort.signal.aborted) {
      const now = performance.now();
      if (failure && !configureNext()) break;
      if (now >= activeCheck) {
        const activity = await fetch("./activity", { signal: abort.signal });
        const active = activity.status === 204;
        const fps = Number(activity.headers.get("X-Studio-Fps"));
        if ([15, 30, 60].includes(fps) && requestedFps !== fps) {
          requestedFps = fps;
          captureAt = 0;
          scene.setFps(Math.min(requestedFps, target.framerate));
        }
        if (active && activity.headers.get("X-Studio-Key") === "1") needKey = true;
        activeCheck = now + (active ? 240 : 160);
        if (active !== rendererActive) {
          rendererActive = active;
          if (active) { needKey = true; keyRequestedAt = -Infinity; captureAt = 0; scene.resume(); }
          else { scene.pause(); queue = []; }
        }
      }
      if (!rendererActive) {
        await sleep(100);
        continue;
      }
      if (encoder.encodeQueueSize < 3 && now + 1 >= captureAt) {
        // A slow encoder may not have emitted the requested slice yet.
        // Never queue a string of keyframes while waiting for its callback.
        const key = needKey && now - keyRequestedAt >= 240;
        if (key) keyRequestedAt = now;
        const period = 1000 / Math.min(requestedFps, target.framerate);
        // Use a media clock, not the exact wake-up time of the browser.
        // Keep sub-refresh jitter off the decoder timeline, but never encode
        // a burst of stale frames to catch up after a missed deadline.
        const stamp = captureAt && now - captureAt < period ? captureAt : now;
        captureAt = stamp + period;
        if (resizedContext) resizedContext.drawImage(source, 0, 0, resized.width, resized.height);
        const frame = new VideoFrame(resizedContext ? resized : source, { timestamp: Math.round(stamp * 1000) });
        try { encoder.encode(frame, { keyFrame: key }); }
        finally { frame.close(); }
      }
      if (!posting && decoderConfig && queue.length && now - lastPost >= 49) {
        posting = true;
        lastPost = now;
        const frames = queue;
        queue = [];
        void submit("./packet", JSON.stringify({ config: decoderConfig, frames }), "application/json")
          .then(response => { if (!response.ok) needKey = true; })
          .catch(() => { needKey = true; })
          .finally(() => { posting = false; });
      }
      await new Promise(requestAnimationFrame);
    }
  } finally {
    if (encoder.state !== "closed") encoder.close();
    scene.pause();
  }
}

window.addEventListener("pagehide", () => abort.abort(), { once: true });
run().catch(() => abort.abort());
