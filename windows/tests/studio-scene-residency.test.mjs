import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { runInNewContext } from "node:vm";

const code = await readFile(new URL("../studio-scene/live-client.js", import.meta.url), "utf8");

async function play({ prime = false, mode = "variable", active = () => true, fps = () => 60, stopAt = 4300,
  setting = () => 0, resolution = () => 0, adapter = "Graphics", tickRate = () => 120, width = 2560, height = 1440 } = {}) {
  const encoders = [], packets = [], probes = [], rates = [], posters = [];
  let time = 0, stop, playing, opened = 0, closed = 0;
  const root = { dataset: { width: String(width), height: String(height), prime: prime ? "1" : "0" }, style: {} };
  // Like the bundled engine, the drawing buffer follows the parent at render time.
  const canvas = {
    width, height,
    toBlob(callback) {
      posters.push([this.width, this.height, rates.at(-1)]);
      callback({ size: 320000 });
    },
    getContext: () => ({ getExtension: () => null, getParameter: () => adapter }),
  };
  const scene = {
    canvas, load() {}, setFps(rate) { rates.push(rate); },
    pause() { playing = false; }, resume() { playing = true; },
  };
  class VideoEncoder {
    static async isConfigSupported(config) {
      probes.push(config);
      if (mode === "limited") return { supported: config.width <= 1280 && config.hardwareAcceleration === "no-preference" };
      if (mode === "integrated") return config.width <= 1920 || config.hardwareAcceleration === "no-preference"
        ? { supported: true } : { supported: false };
      if (mode === "vp8") return { supported: config.codec === "vp8" && config.hardwareAcceleration === "no-preference" };
      if (mode === "busy" || mode === "cpu") return { supported: config.hardwareAcceleration === "no-preference" };
      const known = config.hardwareAcceleration === "no-preference" || mode === "fixed" || mode === "stalled";
      return { supported: known || (mode !== "software" && config.framerate === undefined) };
    }
    constructor(callbacks) {
      this.callbacks = callbacks;
      this.encodeQueueSize = 0;
      this.start = time;
      this.inputs = [];
      encoders.push(this);
    }
    configure(config) {
      this.config = config;
      if (mode === "reject" && !config.framerate) throw Error("driver rejected configuration");
    }
    encode({ timestamp }, { keyFrame }) {
      this.inputs.push({ time, timestamp, keyFrame, playing, width: canvas.width, height: canvas.height });
      if (mode === "stalled" && this.config.hardwareAcceleration === "prefer-hardware") {
        this.encodeQueueSize = 3;
        return;
      }
      if (mode === "busy" && this.config.framerate === 15 && !(this.inputs.length % 2)) return;
      if (mode === "cpu" && rates.at(-1) > 8 && !(this.inputs.length % 2)) return;
      if (!this.config.framerate) {
        if (mode === "blocked") this.encodeQueueSize = 3;
        if (mode === "drops" && this.inputs.length % 2) return;
        if (mode === "error") { this.callbacks.error(Error("device lost")); return; }
        if (mode === "throws") throw Error("device lost");
      }
      this.callbacks.output({ byteLength: 8, type: keyFrame ? "key" : "delta", timestamp, copyTo() {} },
        { decoderConfig: this.config });
    }
    close() {
      this.end = time;
      this.state = "closed";
      // An old codec's callbacks can arrive after another codec takes over.
      queueMicrotask(() => {
        this.callbacks.error(Error("stale error"));
        this.callbacks.output({ byteLength: 8, type: "key", timestamp: -1, copyTo() {} });
      });
    }
  }
  function tick(ms, callback) {
    time += ms;
    if (playing && root.style.width) {
      canvas.width = parseInt(root.style.width, 10);
      canvas.height = parseInt(root.style.height, 10);
    }
    if (time >= stopAt) stop();
    callback(time);
  }
  runInNewContext(code, {
    AbortController, VideoEncoder, btoa,
    VideoFrame: class { constructor(_, options) { opened++; this.timestamp = options.timestamp; } close() { closed++; } },
    document: { getElementById: () => root, createElement: () => ({}) },
    WebWallGL: { createScene: () => scene, httpSource: () => ({}) },
    window: { addEventListener(_, callback) { stop = callback; } },
    performance: { now: () => time }, requestAnimationFrame: callback => tick(1000 / tickRate(time), callback),
    setTimeout: (callback, ms) => tick(ms, callback),
    async fetch(path, { body }) {
      if (path === "./activity") return { status: active(time) ? 204 : 202,
        headers: { get: name => name === "X-Studio-Fps" ? String(fps(time)) :
          name === "X-Studio-Performance" ? setting(time)?.toString() ?? null :
          name === "X-Studio-Resolution" ? String(resolution(time)) : "0" } };
      if (path === "./packet") packets.push(JSON.parse(body));
      return { ok: true };
    },
  });
  await new Promise(resolve => setImmediate(resolve));
  assert.ok(time >= stopAt && !playing);
  assert.equal(opened, closed);
  assert.ok(encoders.every(e => e.state === "closed" && e.inputs.every(f => f.playing)));
  const stamps = packets.flatMap(p => p.frames.map(f => f[1]));
  assert.ok(stamps.every((v, i) => v > 0 && (!i || v > stamps[i - 1])));
  return { encoders, packets, probes, rates, posters };
}

test("directory reads use ordinals, share in-flight work and evict large assets and failed reads", async () => {
  const requests = [];
  const start = code.indexOf("async function sceneDirectory(");
  const make = runInNewContext(code.slice(start, code.indexOf("async function run()", start)) + "\nsceneDirectory", {
    atob, async fetch(route) {
      if (route === "./scene/index") return { ok: true,
        json: async () => ({ names: ["scene.json", "model", "texture", "retry"], inline: [[0, btoa("{}")]] }) };
      requests.push(route);
      if (route.endsWith("/3") && requests.filter(r => r === route).length === 1) return { ok: false };
      return { ok: true, arrayBuffer: async () => new ArrayBuffer(route.endsWith("/2") ? 80000 : 4) };
    },
  });
  const directory = await make();
  assert.equal(directory.entry, "scene.json");
  assert.equal(new TextDecoder().decode(await directory.read("scene.json")), "{}");
  assert.equal(await directory.read("../project.json"), null);
  await directory.read("model");
  await directory.read("model");
  const both = await Promise.all([directory.read("texture"), directory.read("texture")]);
  assert.equal(both[0], both[1]);
  await directory.read("texture");
  await assert.rejects(directory.read("retry"), /unavailable/);
  await directory.read("retry");
  assert.equal(directory.bytes(), 10);
  assert.deepEqual(requests, [1, 2, 2, 3, 3].map(id => "./scene/part/" + id));
});

test("a staged scene can wait indefinitely for its first viewer without allocating a codec", async () => {
  const result = await play({ active: () => false });
  assert.equal(result.probes.length + result.encoders.length + result.packets.length, 0);
});

test("imminent switches overlap just the capability query and never start encoding while hidden", async () => {
  const waiting = await play({ prime: true, active: () => false });
  assert.equal(waiting.probes.length, 1);
  assert.equal(waiting.encoders.length + waiting.packets.length, 0);
  const full = await play({ prime: true, mode: "fixed" });
  assert.equal(full.probes.length, 1);
  assert.equal(full.encoders[0].config.width, 2560);
  const balanced = await play({ prime: true, mode: "fixed", setting: () => 2 });
  assert.equal(balanced.probes.length, 2);
  assert.equal(balanced.encoders[0].config.width, 1920);
  assert.equal(balanced.encoders[0].config.framerate, 30);
});

test("keep the exact hardware mode first, then use timestamps without reducing QHD bitrate or cadence", async () => {
  for (const mode of ["fixed", "variable", "software"]) {
    const { encoders, packets, probes } = await play({ mode, setting: () => mode === "software" ? 1 : 0 });
    assert.equal(encoders.length, 1);
    const { config, inputs } = encoders[0];
    assert.equal(config.hardwareAcceleration, mode === "software" ? "no-preference" : "prefer-hardware");
    assert.equal(config.framerate, mode === "variable" ? undefined : 60);
    assert.equal(config.codec, "avc1.640033");
    assert.equal(config.width, 2560);
    assert.equal(config.height, 1440);
    assert.equal(config.bitrate, probes[0].bitrate);
    assert.equal(probes[0].framerate, 60);
    assert.ok(inputs.length >= 255);
    assert.ok(packets.length > 65 && packets[0].frames[0][0] === 1);
  }
});

test("brief interruptions reuse the encoder, long idle drops it, wake sends a fresh key and honors FPS", async () => {
  const { encoders, rates, packets } = await play({
    active: t => (t >= 600 && t < 1400) || (t >= 2000 && t < 3000) || t >= 8000,
    fps: t => t < 6000 ? 30 : 15, stopAt: 10800,
  });
  assert.equal(encoders.length, 2);
  assert.ok(encoders[0].start >= 600 && encoders[0].end >= 6200 && encoders[0].end < 6700);
  assert.ok(encoders[1].start >= 8000 && encoders[1].start < 8250);
  assert.deepEqual(encoders.map(e => e.inputs.filter(f => f.keyFrame).length), [2, 1]);
  assert.equal(rates.at(-1), 15);
  assert.ok(encoders[1].inputs.length >= 38 && encoders[1].inputs.length <= 43);
  assert.equal(packets.filter(p => p.frames[0][0] === 1).length, 3);
});

function streamPlan({ encoders }) {
  return encoders.map(({ config }) => [config.width, config.height, config.framerate]);
}

test("smart is the default, including older profiles and fast integrated graphics", async () => {
  for (const [name, setting] of [["Integrated Graphics", null], ["Graphics", 0],
    ["Discrete Graphics", 0], ["", 7], ["", "invalid"]]) {
    const result = await play({ mode: "fixed", setting: () => setting, adapter: name });
    assert.deepEqual(streamPlan(result), [[2560, 1440, 60]]);
    assert.equal(result.encoders[0].config.bitrate, 17_694_720);
    assert.ok(result.encoders[0].inputs.length >= 255);
  }
});

test("smart probes the actual encoder and retries at 1080p for limited devices", async () => {
  for (const mode of ["integrated", "software", "vp8"]) {
    const result = await play({ mode });
    assert.deepEqual(streamPlan(result), [[1920, 1080, 30]]);
    const { config, inputs } = result.encoders[0];
    assert.equal(config.hardwareAcceleration, mode === "integrated" ? "prefer-hardware" : "no-preference");
    assert.equal(config.codec, mode === "vp8" ? "vp8" : "avc1.640033");
    assert.ok(inputs.every(f => f.width === 1920 && f.height === 1080));
    assert.ok(inputs.length >= 124 && inputs.length <= 130);
    assert.equal(result.probes[0].width, 2560);
    assert.ok(result.probes.some(p => p.width === 1920 && p.framerate === 30));
  }
});

test("manual modes cap the actual canvas and respect a lower user FPS without upscaling", async () => {
  for (const [mode, w, h, expectedW, expectedH, fps] of [
    [1, 2560, 1440, 2560, 1440, 60],
    [2, 2560, 1440, 1920, 1080, 30],
    [3, 2560, 1440, 1280, 720, 15],
    [2, 1440, 2560, 1080, 1920, 30],
    [3, 2560, 1080, 1280, 540, 15],
    [2, 1800, 1800, 1080, 1080, 30],
    [3, 854, 480, 854, 480, 15],
  ]) {
    const result = await play({ mode: "fixed", width: w, height: h, setting: () => mode, fps: () => 15 });
    assert.deepEqual(streamPlan(result), [[expectedW, expectedH, fps]]);
    assert.equal(result.rates.at(-1), 15);
    const frames = result.encoders[0].inputs;
    assert.ok(frames.every(f => f.width === expectedW && f.height === expectedH));
    assert.ok(frames.length >= 62 && frames.length <= 65);
  }
});

test("live changes send one fresh key, preserve the user cap and leave no stale frames", async () => {
  const result = await play({ mode: "fixed", stopAt: 8000, setting: t => t < 1400 ? 0 : t < 2700 ? 2 :
    t < 4000 ? 3 : t < 5500 ? 1 : 0 });
  assert.deepEqual(streamPlan(result), [[2560, 1440, 60], [1920, 1080, 30], [1280, 720, 15], [2560, 1440, 60]]);
  assert.deepEqual(result.rates, [60, 30, 15, 60]);
  for (const { config, inputs } of result.encoders) {
    assert.ok(inputs[0].keyFrame && inputs.slice(1).every(f => !f.keyFrame));
    assert.ok(inputs.every(f => f.width === config.width && f.height === config.height));
  }
  assert.equal(result.packets.filter(p => p.frames[0][0]).length, 4);
  const sleeping = await play({ mode: "fixed", stopAt: 6000,
    active: t => t < 1200 || t >= 5000, setting: t => t < 1600 ? 0 : 3 });
  assert.deepEqual(streamPlan(sleeping), [[2560, 1440, 60], [1280, 720, 15]]);
  assert.ok(sleeping.encoders[1].start >= 5000 && sleeping.encoders[1].inputs[0].keyFrame);
});

test("smart reduces sustained load, recovers slowly and ignores interruptions", async () => {
  const pressured = await play({ mode: "fixed", tickRate: t => t < 6200 ? 22 : 120, stopAt: 29000 });
  assert.deepEqual(streamPlan(pressured), [[2560, 1440, 60], [1920, 1080, 30], [2560, 1440, 60]]);
  assert.ok(pressured.encoders[1].start >= 4000 && pressured.encoders[2].start >= 24000);
  const brief = await play({ mode: "fixed", tickRate: t => t < 2100 ? 22 : 120, stopAt: 8200 });
  assert.deepEqual(streamPlan(brief), [[2560, 1440, 60]]);
  const manual = await play({ mode: "fixed", setting: () => 1, tickRate: () => 22, stopAt: 10500 });
  assert.deepEqual(streamPlan(manual), [[2560, 1440, 60]]);
  const limited = await play({ mode: "fixed", fps: () => 15, tickRate: () => 30, stopAt: 9200 });
  assert.deepEqual(streamPlan(limited), [[2560, 1440, 60]]);
  assert.equal(limited.rates.at(-1), 15);
});

test("software poster throttling preserves full resolution and ends before playback", async () => {
  const cpu = await play({ mode: "software", adapter: "SwiftShader", setting: () => 1 });
  assert.deepEqual(cpu.posters, [[2560, 1440, 3]]);
  assert.deepEqual(cpu.rates, [3, 60]);
  assert.deepEqual(streamPlan(cpu), [[2560, 1440, 60]]);
  const gpu = await play({ mode: "fixed", setting: () => 3 });
  assert.deepEqual(gpu.posters, [[2560, 1440, undefined]]);
  assert.deepEqual(gpu.rates, [15]);
});

test("CPU-only WebGL keeps a working slow encoder, falls back under pressure and honors manual override", async () => {
  for (const adapter of ["ANGLE (SwiftShader Device)", "llvmpipe", "Microsoft Basic Render Driver"]) {
    const result = await play({ mode: "software", adapter });
    assert.deepEqual(streamPlan(result), [[1280, 720, 15]]);
    assert.ok(result.encoders[0].inputs.length >= 60);
  }
  const result = await play({ mode: "busy", adapter: "SwiftShader", stopAt: 11000,
    setting: t => t < 8200 ? 0 : 1 });
  assert.deepEqual(streamPlan(result), [[1280, 720, 15], [960, 540, 10], [2560, 1440, 60]]);
  assert.ok(result.encoders[1].start >= 4000 && result.encoders[1].inputs.length >= 35);
  assert.equal(result.encoders[1].config.codec, "avc1.640033");
  assert.ok(result.packets.at(-1).frames.at(-1)[1] > 10_000_000);
});

test("severe CPU pressure frees encoding time without rebuilding the smallest canvas", async () => {
  const result = await play({ mode: "cpu", adapter: "SwiftShader", stopAt: 15500 });
  assert.deepEqual(streamPlan(result), [[1280, 720, 15], [960, 540, 10]]);
  assert.deepEqual(result.rates.slice(-3), [15, 10, 8]);
  assert.ok(result.packets.at(-1).frames.at(-1)[1] >= 15_000_000);
  const last = result.encoders.at(-1).inputs.filter(f => f.time > 10000);
  assert.ok(last.length >= 42 && last.length <= 45 && last.every(f => !f.keyFrame));
});

test("a stalled fixed-rate driver and a 720p-only encoder still produce playable streams", async () => {
  const stalled = await play({ mode: "stalled", stopAt: 7700 });
  assert.deepEqual(streamPlan(stalled), [[2560, 1440, 60], [1920, 1080, 30], [1920, 1080, 30]]);
  assert.equal(stalled.encoders.at(-1).config.hardwareAcceleration, "no-preference");
  assert.ok(stalled.packets.at(-1).frames.at(-1)[1] > 7_000_000);
  const limited = await play({ mode: "limited", stopAt: 6000 });
  assert.deepEqual(streamPlan(limited), [[1280, 720, 15]]);
  assert.ok(limited.encoders[0].inputs[0].keyFrame);
});

test("repeated overload spaces out automatic retries while a user selection takes precedence", async () => {
  const start = code.indexOf("const sceneMode =");
  const makePolicy = runInNewContext(code.slice(start, code.indexOf("async function* encoderChoices", start)) + "\nplaybackPolicy");
  const control = makePolicy(false);
  let time = 0;
  function feed(n, ratio) { for (let i = 0; i < n; i++) control.observe(time += 2000, ratio); }
  feed(2, .6); assert.equal(control.tier, 1);
  feed(10, 1); assert.equal(control.tier, 0);
  feed(2, .6); feed(39, 1); assert.equal(control.tier, 1);
  feed(1, 1); assert.equal(control.tier, 0);
  feed(2, .6); feed(100, 1); assert.equal(control.tier, 1);
  assert.equal(control.select(1), true);
  feed(10, .2); assert.equal(control.tier, 0);
  control.select(0); feed(6, .2); assert.equal(control.tier, 3);
  feed(30, 1); assert.equal(control.tier, 0);
});

for (const mode of ["reject", "error", "throws", "blocked", "drops"]) {
  test("fallback keeps a playable stream after " + mode, async () => {
    const { encoders, packets } = await play({ mode, setting: () => 1 });
    assert.equal(encoders.length, 2);
    assert.ok(encoders[0].end < 2200);
    assert.equal(encoders[1].config.hardwareAcceleration, "no-preference");
    assert.ok(encoders[1].inputs[0].keyFrame && encoders[1].inputs.length >= 125);
    assert.ok(packets.length >= 35);
  });
}


test("custom resolution and frame rate change the live encoder", async () => {
  const result = await play({ mode: "fixed", stopAt: 6000, setting: () => 4,
    resolution: t => t < 2400 ? 720 : 480, fps: t => t < 4000 ? 24 : 45 });
  assert.deepEqual(streamPlan(result), [[1280, 720, 24], [854, 480, 24], [854, 480, 45]]);
  assert.equal(result.rates.at(-1), 45);
  assert.ok(result.encoders.every(e => e.inputs[0].keyFrame));
});
