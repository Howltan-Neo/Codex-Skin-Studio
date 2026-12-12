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
