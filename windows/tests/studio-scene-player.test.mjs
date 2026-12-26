import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import vm from "node:vm";

// Exercise the actual, self-contained worker player with a deterministic clock.
// No decoder, timers or graphics resources escape the fixture.
const script = await readFile(new URL("../assets/renderer-inject.js", import.meta.url), "utf8");
const source = script.slice(script.indexOf("function createScenePlayer("), script.indexOf("function sceneWorkerMain("));
assert.ok(source.startsWith("function createScenePlayer("));

function playback(width = 2538, height = 1450) {
  let time = 0, nextId = 0, batch = 0, open = 0;
  const jobs = new Map(), drawn = [];
  const create = vm.runInNewContext(`(${source})`, {
    performance: { now: () => time },
    setTimeout(callback, delay) {
      jobs.set(++nextId, { at: time + delay, callback });
      return nextId;
    },
    clearTimeout: id => jobs.delete(id),
    EncodedVideoChunk: class { constructor({ timestamp }) { this.timestamp = timestamp; } },
    VideoDecoder: class {
      constructor({ output }) { this.output = output; }
      configure() {}
      close() { this.state = "closed"; }
      decode({ timestamp }) {
        open++;
        let closed = false;
        this.output({ timestamp, close() { assert.equal(closed, false); closed = true; open--; } });
      }
    },
  });
  const player = create(s => s, image => drawn.push([time, image.timestamp]), () => true, 280, 24, frame => frame);
  const config = { codec: "avc1.640033", width, height, description: "" };
  function advance(to) {
    let count = 0;
    for (;;) {
      assert.ok(++count < 100, "no idle spin");
      const item = [...jobs].sort((a, b) => a[1].at - b[1].at)[0];
      if (!item || item[1].at > to) break;
      jobs.delete(item[0]);
      time = item[1].at;
      item[1].callback();
    }
    time = to;
  }
  function send(stamps) {
    const frames = stamps.map(stamp => [1, Math.round(stamp * 1000), "AA=="]);
    assert.ok(player.push("local", ++batch, config, frames, false));
    assert.ok(open <= 9, "QHD decoded frame budget");
  }
  return { advance, send, drawn, stop() {
    player.stop();
    assert.equal(open, 0);
    assert.equal(jobs.size, 0);
  } };
}

for (const [width, height] of [[1280, 720], [1920, 1080], [2560, 1440]]) {
  test(`a newly decoded ${height}p scene starts within one short packet`, () => {
    const { advance, send, drawn, stop } = playback(width, height);
    send([0, 16.67, 33.33]);
    advance(65);
    assert.deepEqual(drawn, [[64, 0]]);
    advance(105);
    assert.equal(drawn.length, 3);
    stop();
  });
}

for (const fps of [15, 30, 60]) {
  test(`QHD ${fps} fps keeps presenting after a keyframe burst and overflow`, () => {
    const { advance, send, drawn, stop } = playback();
    const period = 1000 / fps;
    send(Array.from({ length: 6 }, (_, i) => i * period));
    for (let i = 1; i <= fps * 6; i++) {
      advance(i * period);
      send([(5 + i) * period]);
    }
    const steady = drawn.filter(([time]) => time >= 1000);
    assert.ok(steady.length >= fps * 4.8, `presented ${steady.length} frames in 5 seconds`);
    assert.ok(steady.every(([time], i) => !i || time - steady[i - 1][0] <= period + 2));
    const count = drawn.length;
    // Resume an already active ticket with a discontinuous source timestamp.
    send(Array.from({ length: 10 }, (_, i) => 25000 + i * period));
    advance(6105);
    assert.ok(drawn.length > count && drawn.at(-1)[1] >= 25000000, "resume without waiting on the old clock");
    stop();
  });
}

test("an early clock jump without a full buffer cannot park the worker", () => {
  const { advance, send, drawn, stop } = playback();
  send([0]);
  advance(320);
  send([12000]);
  advance(350);
  assert.equal(drawn.at(-1)[1], 12000000);
  stop();
});

test("a fractional clock origin cannot loop at a frame deadline", () => {
  const { advance, send, drawn, stop } = playback();
  advance(25.2);
  send([0, 50]);
  advance(180);
  assert.deepEqual(drawn.map(([, timestamp]) => timestamp), [0, 50000]);
  stop();
});

// The worker receives batches of frames. One interruption can leave the
// first frame of *every* batch overdue even after delivery is regular again.
for (const [fps, size, stall] of [[60, 3, 375], [30, 2, 700], [15, 1, 500]]) {
  test(`QHD ${fps} fps recovers cadence after the playback queue runs dry`, () => {
    const { advance, send, drawn, stop } = playback();
    const period = 1000 / fps;
    let frame = 0;
    const burst = () => send(Array.from({ length: size }, () => frame++ * period));
    burst();
    for (let i = 0; i < 160; i++) {
      advance(stall + i * size * period + (i * 47 % 29) * 23 / 29);
      burst();
    }
    const fresh = drawn.find(([time]) => time >= stall);
    assert.ok(fresh && fresh[0] <= stall + 1, "no extra preroll after a stall");
    const steady = drawn.filter(([time]) => time >= stall + 20 * size * period);
    assert.ok(steady.length >= size * 137, `lost cadence: ${steady.length} frames`);
    assert.ok(steady.every(([time, stamp], i) => !i ||
      (time - steady[i - 1][0] <= period + 6 && stamp > steady[i - 1][1])));
    stop();
  });
}
