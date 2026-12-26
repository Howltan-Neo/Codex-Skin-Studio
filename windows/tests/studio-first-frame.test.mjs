import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { runInNewContext } from "node:vm";

const code = await readFile(new URL("../studio-scene/live-client.js", import.meta.url), "utf8");

async function firstFrame({ inspector, size, visibleAt, probeAvailable = true }) {
  let time = 0, reads = 0, probes = 0;
  const sent = [];
  const source = {
    width: 480, height: 270,
    toBlob(callback, type, quality) {
      assert.equal(type, "image/jpeg");
      reads++;
      callback({ size, quality, ready: time >= visibleAt });
    },
  };
  const scene = { canvas: source, load() {}, pause() {}, setFps() {} };
  class Probe {
    getContext() {
      if (!probeAvailable) return null;
      return {
        drawImage(canvas) { assert.equal(canvas, source); probes++; },
        getImageData() {
          return { data: new Uint8ClampedArray([178, 178, 178, 255, 178, time >= visibleAt ? 20 : 178, 178, 255]) };
        },
      };
    }
  }
  const env = {
    AbortController, OffscreenCanvas: Probe,
    document: { getElementById() { return { dataset: { width: "480", height: "270", inspector: inspector ? "1" : "0" } }; } },
    WebWallGL: { createScene() { return scene; }, httpSource() { return {}; } },
    window: { addEventListener() {} },
    performance: { now() { return time; } },
    requestAnimationFrame(callback) { time += 16; callback(time); },
    setTimeout(callback, delay) { time += delay; callback(); },
    async fetch(path, { body }) {
      sent.push({ path, ...body });
      return { ok: inspector && sent.length === 1 };
    },
  };
  runInNewContext(code, env);
  await new Promise(resolve => setImmediate(resolve));
  assert.equal(sent.length, inspector ? 2 : 1);
  assert.equal(sent[0].path, "./poster");
  assert.equal(sent[0].quality, inspector ? .88 : .93);
  return { time, reads, probes, first: sent[0] };
}

for (const inspector of [true, false]) {
  const mode = inspector ? "inspector" : "live";
  test(`${mode}: do not keep the flat frame before a scene video starts`, async () => {
    const result = await firstFrame({ inspector, size: 1522, visibleAt: 165 });
    assert.equal(result.first.ready, true);
    assert.equal(result.probes, 3);
    assert.equal(result.reads, inspector ? 3 : 2);
  });
  test(`${mode}: no extra readback on a detailed poster`, async () => {
    const result = await firstFrame({ inspector, size: 44012, visibleAt: 0 });
    assert.equal(result.probes, 0);
    assert.equal(result.reads, inspector ? 2 : 1);
  });
  test(`${mode}: solid-color posters and unavailable readback stay bounded`, async () => {
    const result = await firstFrame({ inspector, size: 1500, visibleAt: Infinity });
    assert.ok(result.probes > 1 && result.probes <= 12);
    assert.ok(result.time < 1050);
    const fallback = await firstFrame({ inspector, size: 1500, visibleAt: Infinity, probeAvailable: false });
    assert.equal(fallback.probes, 0);
    assert.equal(fallback.reads, inspector ? 2 : 1);
  });
}

test("encoder probing stops at the first supported mode until a fallback is needed", async () => {
  const start = code.indexOf("async function* encoderChoices");
  const end = code.indexOf("// A scene can finish loading", start);
  const probes = [];
  const encoderChoices = runInNewContext(code.slice(start, end) + "\nencoderChoices", {
    sceneSize: (w, h) => [w, h], tierRates: [60], balanced: 1,
    VideoEncoder: { async isConfigSupported(config) { probes.push(config); return { supported: true }; } },
  });
  const choices = encoderChoices(2560, 1440, 0);
  const first = (await choices.next()).value;
  assert.equal(probes.length, 1);
  assert.equal(first.width, 2560);
  assert.equal(first.height, 1440);
  assert.equal(first.framerate, 60);
  assert.equal(first.hardwareAcceleration, "prefer-hardware");
  const second = (await choices.next()).value;
  assert.equal(probes.length, 2);
  assert.equal(second.hardwareAcceleration, "no-preference");
});

for (const fps of [15, 30, 60]) {
  test(`live: ${fps} Hz pacing survives jitter, reference requests and visibility changes`, async () => {
    let time = 0, stop, requested = false, playing = false, missed = false;
    const samples = [], delivered = [];
    const canvas = { width: 480, height: 270, toBlob(callback) { callback({ size: 50000 }); } };
    const scene = { canvas, load() {}, setFps() {}, pause() { playing = false; }, resume() { playing = true; } };
    class VideoEncoder {
      static async isConfigSupported() { return { supported: true }; }
      encodeQueueSize = 0;
      constructor({ output }) { this.output = output; }
      configure(config) { this.config = config; }
      close() {}
      encode({ timestamp }, { keyFrame }) {
        samples.push({ time, timestamp, keyFrame, playing });
        this.output({ byteLength: 8, type: keyFrame ? "key" : "delta", timestamp, copyTo() {} },
          { decoderConfig: this.config });
      }
    }
    runInNewContext(code, {
      AbortController, VideoEncoder, btoa,
      VideoFrame: class { constructor(_, { timestamp }) { this.timestamp = timestamp; } close() {} },
      document: { getElementById: () => ({ dataset: { width: "480", height: "270" } }), createElement: () => ({}) },
      WebWallGL: { createScene: () => scene, httpSource() {} },
      window: { addEventListener(_, callback) { stop = callback; } },
      performance: { now: () => time },
      requestAnimationFrame(callback) {
        time += time % 2 ? 4 : 5;
        if (time >= 5400) stop();
        callback(time);
      },
      setTimeout(callback, delay) { time += delay; callback(); },
      async fetch(path, { body }) {
        if (path === "./activity") {
          const key = !requested && time > 2000;
          requested ||= key;
          return { status: time >= 3000 && time < 3700 ? 202 : 204,
            headers: { get: name => name === "X-Studio-Fps" ? String(fps) : key ? "1" : "0" } };
        }
        if (path === "./packet") {
          if (!missed && time > 4400) { missed = true; return { ok: false }; }
          delivered.push(...JSON.parse(body).frames);
        }
        return { ok: true };
      },
    });
    await new Promise(resolve => setImmediate(resolve));
    assert.ok(time >= 5400 && !playing);
    assert.ok(samples.every(s => s.playing));
    const keys = delivered.filter(([key]) => key).map(([, stamp]) => stamp / 1000);
    assert.equal(keys.length, 4, "only startup, explicit refresh, resume and lost post require a reference");
    assert.ok(keys[0] < 100 && keys[1] >= 2000 && keys[1] < 2400 && keys[2] >= 3700 && keys[2] < 4000 &&
      keys[3] >= 4400 && keys[3] < 4700);
    const steady = samples.filter(s => s.time < 3000);
    assert.ok(Math.abs(steady.length - 3 * fps) <= 1);
    for (let i = 1; i < steady.length; i++) {
      assert.ok(Math.abs(steady[i].timestamp - steady[i - 1].timestamp - 1e6 / fps) < 1);
    }
  });
}

test("atomic packet replacement tolerates short sharing conflicts without losing the delta", async () => {
  const host = await readFile(new URL("../studio-scene/live-host.mjs", import.meta.url), "utf8");
  const source = host.slice(host.indexOf("async function replace("), host.indexOf("function isBase64("));
  async function exercise(errors) {
    const writes = [], moves = [], waits = [];
    const replace = runInNewContext(source + "\nreplace", {
      output: "out", path: { join: (...parts) => parts.join("/") },
      writeFile: async (...args) => { writes.push(args); },
      rename: async (...args) => {
        moves.push(args);
        if (errors.length) throw Object.assign(new Error("rename"), { code: errors.shift() });
      },
      setTimeout: (run, ms) => { waits.push(ms); run(); },
    });
    const error = await replace("incoming", "current", "data").then(() => null, e => e.code);
    assert.deepEqual(writes, [["out/incoming", "data"]]);
    assert.ok(moves.every(([from, to]) => from === "out/incoming" && to === "out/current"));
    return { error, waits, attempts: moves.length };
  }
  assert.deepEqual(await exercise(["EPERM", "EBUSY", "EACCES"]), { error: null, waits: [1, 2, 4], attempts: 4 });
  assert.deepEqual(await exercise(["ENOENT"]), { error: "ENOENT", waits: [], attempts: 1 });
  assert.deepEqual(await exercise(Array(10).fill("EPERM")),
    { error: "EPERM", waits: [1, 2, 4, 8, 16], attempts: 6 });
});
