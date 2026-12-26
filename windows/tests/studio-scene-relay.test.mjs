import assert from "node:assert/strict";
import fs from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { setTimeout as delay } from "node:timers/promises";
import { test } from "node:test";
import { relayStudioScene } from "../scripts/studio-scene-relay.mjs";

// Windows can expose TEMP as an 8.3 alias. Use its canonical path so the
// relay's check against redirected scene directories stays enabled.
async function makeSceneRoot(prefix) {
  return fs.mkdtemp(path.join(await fs.realpath(os.tmpdir()), prefix));
}

test("a blocked scene window does not stall other windows and catches up at a keyframe", async () => {
  const root = await makeSceneRoot("studio-scene-relay-");
  const id = "a".repeat(32);
  const sha256 = "b".repeat(64);
  const directory = path.join(root, "scene-live", id);
  await fs.mkdir(directory, { recursive: true });
  await fs.writeFile(path.join(root, "studio-scene-active.json"), JSON.stringify({ id, sha256 }));
  async function publish(n) {
    await fs.writeFile(path.join(directory, `packet-${n % 32}.json`), JSON.stringify({
      n, config: {}, frames: [[1, n, "AA=="]],
    }));
    await fs.writeFile(path.join(directory, "packet-index.json"), JSON.stringify({ n, keyPacket: n }));
  }
  const slow = [];
  const fast = [];
  let release;
  const blocked = new Promise((resolve) => { release = resolve; });
  const makeSession = (received, blockFirstPacket) => ({
    async evaluate(expression) {
      const delimiter = "setStudioScenePacket?.(...";
      if (!expression.includes(delimiter)) return true;
      const [, n] = JSON.parse(expression.split(delimiter)[1].slice(0, -1));
      received.push(n);
      if (blockFirstPacket && n === 1) await blocked;
      return true;
    },
  });
  async function until(predicate) {
    const deadline = Date.now() + 2500;
    while (!predicate() && Date.now() < deadline) await delay(20);
    assert.ok(predicate(), "Timed out waiting for scene packet delivery");
  }

  await publish(1);
  const sessions = [makeSession(slow, true), makeSession(fast, false)];
  let stopping = false;
  const relay = relayStudioScene(path.join(root, "pause"), () => ({
    payload: { mediaRevision: sha256, revision: "test" }, sessions, paused: false, sceneFps: 60,
  }), () => stopping);
  try {
    await until(() => slow.includes(1) && fast.includes(1));
    await publish(6);
    await until(() => fast.includes(6));
    assert.deepEqual(slow, [1]);
    release();
    await until(() => slow.includes(6));
    assert.deepEqual(slow, [1, 6]);
  } finally {
    stopping = true;
    release();
    await relay;
    await fs.rm(root, { recursive: true, force: true });
  }
});

test("mid-stream joins and a stalled decoder share fresh references without replaying old deltas",
  t => exerciseStall(t, 108, 0));
test("a decoder requesting a reference early skips later deltas while its neighbour advances",
  t => exerciseStall(t, 107, 24));
test("a stalled decoder can catch up from the last cached keyframe during slow writes",
  t => exerciseStall(t, 106, 66));

async function exerciseStall(t, sampleAt, writeDelay) {
  // Only advance the relay's sampling clock at packet boundaries. Keep the
  // filesystem, polling timers and test deadline independent of that clock.
  let clock = Date.now();
  const relayClock = t.mock.method(Date, "now", () => clock);
  const root = await makeSceneRoot("studio-scene-join-");
  const id = "c".repeat(32), sha256 = "d".repeat(64);
  const dir = path.join(root, "scene-live", id);
  const heartbeat = () => fs.readFile(path.join(dir, "playing"), "utf8").catch(() => "");
  async function until(predicate, phase) {
    const deadline = performance.now() + 3500;
    while (!await predicate()) {
      assert.ok(performance.now() < deadline, "Timed out waiting for " + phase);
      await delay(20);
    }
  }
  const expectHeartbeat = value => until(async () => await heartbeat() === value, "heartbeat " + value);
  async function publish(n, keyPacket) {
    if (writeDelay) await delay(writeDelay);
    await fs.writeFile(path.join(dir, `packet-${n % 32}.json`), JSON.stringify({
      n, config: {}, frames: [[Number(n === keyPacket), n, "AA=="]],
    }));
    await fs.writeFile(path.join(dir, "packet-index.json"), JSON.stringify({ n, keyPacket }));
  }
  function viewer() {
    return {
      seen: [], batch: 0, stalled: false,
      async evaluate(expression) {
        const delimiter = "setStudioScenePacket?.(...";
        if (!expression.includes(delimiter)) return this.batch;
        const [, n, , frames] = JSON.parse(expression.split(delimiter)[1].slice(0, -1));
        this.seen.push(n);
        if (frames[0][0]) this.stalled = false;
        if (!this.stalled) this.batch = n;
        return true;
      },
    };
  }
  const a = viewer(), b = viewer();
  let stopping = false, relay, scenePerformance, sceneResolution, sceneFps = 30;
  try {
    await fs.mkdir(dir, { recursive: true });
    await fs.writeFile(path.join(root, "studio-scene-active.json"), JSON.stringify({ id, sha256 }));
    relay = relayStudioScene(path.join(root, "pause"), () => ({
      payload: { mediaRevision: sha256, revision: "test" }, sessions: [a, b], paused: false, sceneFps, scenePerformance, sceneResolution,
    }), () => stopping);
    await expectHeartbeat("30");
    await publish(100, 1);
    await expectHeartbeat("30:100");
    assert.deepEqual([a.seen, b.seen], [[], []]);
    await publish(101, 101);
    await until(() => a.batch === 101 && b.batch === 101, "both decoders to join at 101");
    clock += 1000; // Sample batch 101 and clear the initial request cooldown.
    await expectHeartbeat("30");
    scenePerformance = 3;
    await expectHeartbeat("30@3");
    b.stalled = true;
    for (let i = 102; i <= sampleAt; i++) {
      await publish(i, 101);
      await until(() => a.batch === i && b.seen.includes(i), "delivery of packet " + i);
    }
    assert.equal(b.batch, 101);
    const sent = [101, 102, 103, 104, 105, 106, 107, 108];
    const beforeStall = sent.filter(n => n <= sampleAt);
    assert.deepEqual(b.seen, beforeStall);

    // The next visibility poll detects the stall. Let periodic heartbeats
    // run normally from here, including while a fresh reference is pending.
    const resumed = performance.now();
    relayClock.mock.mockImplementation(() => clock + 550 + Math.floor(performance.now() - resumed));
    const cached = sampleAt === 106; // Keyframe 101 plus at most five deltas.
    if (cached) {
      await until(() => b.batch === sampleAt, "catch-up from cached keyframe 101");
      assert.deepEqual(b.seen, [...beforeStall, ...beforeStall]);
      await expectHeartbeat("30@3");
    } else {
      await expectHeartbeat("30:" + sampleAt + "@3");
    }
    for (let i = sampleAt + 1; i <= 108; i++) {
      await publish(i, 101);
      await until(() => a.batch === i && (!cached || b.batch === i), "playback of packet " + i);
    }
    assert.equal(b.batch, cached ? 108 : 101);
    await publish(109, 109);
    await until(() => a.batch === 109 && b.batch === 109, "both decoders to reach 109");
    assert.deepEqual(a.seen, [...sent, 109]);
    assert.deepEqual(b.seen, cached ? [...beforeStall, ...sent, 109] : [...beforeStall, 109]);
    scenePerformance = 1;
    await expectHeartbeat("30@1");
    scenePerformance = 2;
    await expectHeartbeat("30@2");
    scenePerformance = 4;
    sceneResolution = 1440;
    await expectHeartbeat("30@4~1440");
    sceneFps = 60;
    await expectHeartbeat("60@4~1440");
    sceneFps = 30;
    scenePerformance = 99;
    await expectHeartbeat("30");
  } finally {
    stopping = true;
    await relay;
    await fs.rm(root, { recursive: true, force: true });
  }
}

test("a pause does not age the shown scene, but a vanished stream still times out after wake", async t => {
  const root = await makeSceneRoot("studio-scene-resume-");
  const id = "1".repeat(32), sha256 = "2".repeat(64);
  const dir = path.join(root, "scene-live", id);
  let paused = false, sampledPause = false, stopping = false, batch = 0, clears = 0;
  let skew = 0;
  const now = Date.now;
  t.mock.method(Date, "now", () => now() + skew);
  async function until(predicate) {
    const deadline = performance.now() + 3000;
    while (!await predicate()) {
      assert.ok(performance.now() < deadline, "Timed out waiting for the scene relay");
      await delay(10);
    }
  }
  const viewer = {
    async evaluate(expression) {
      if (expression.includes("clearStudioSceneFrame")) { clears++; return true; }
      const marker = "setStudioScenePacket?.(...";
      if (!expression.includes(marker)) return batch;
      batch = JSON.parse(expression.split(marker)[1].slice(0, -1))[1];
      return true;
    },
  };
  let relay;
  try {
    await fs.mkdir(dir, { recursive: true });
    await fs.writeFile(path.join(root, "studio-scene-active.json"), JSON.stringify({ id, sha256 }));
    await fs.writeFile(path.join(dir, "packet-1.json"), JSON.stringify({
      n: 1, config: {}, frames: [[1, 1, "AA=="]],
    }));
    await fs.writeFile(path.join(dir, "packet-index.json"), JSON.stringify({ n: 1, keyPacket: 1 }));
    relay = relayStudioScene(path.join(root, "pause"), () => {
      if (paused) sampledPause = true;
      return { payload: { mediaRevision: sha256, revision: "test" }, sessions: [viewer], paused,
        scenePerformance: sampledPause ? 3 : 0, sceneFps: 60 };
    }, () => stopping);
    await until(() => batch === 1);
    paused = true;
    await until(() => sampledPause);
    skew = 8000;
    paused = false;
    await until(async () => await fs.readFile(path.join(dir, "playing"), "utf8").catch(() => "") === "60@3");
    await delay(80);
    assert.equal(clears, 0, "Keep the last canvas while the encoder restarts");
    skew += 5000;
    await until(() => clears > 0);
    assert.equal(clears, 1, "A host that never responds still loses its stale canvas");
  } finally {
    stopping = true;
    await relay;
    await fs.rm(root, { recursive: true, force: true });
  }
});

test("another window confirming a switch rechecks visibility before the idle heartbeat", async () => {
  const root = await makeSceneRoot("studio-ready-");
  const id = "2".repeat(32), sha256 = "e".repeat(64), revision = "ready";
  const directory = path.join(root, "scene-live", id);
  let stopping = false, ready = false, checks = 0, first = 0, second = 0, relay;
  const events = new EventTarget();
  const sessions = [0, 1].map(i => ({
    async evaluate(expression) {
      if (expression.includes("setStudioScenePacket")) {
        if (i) second++; else first++;
        return true;
      }
      assert.match(expression, /isStudioSceneActive/);
      assert.ok(expression.includes(JSON.stringify(revision)));
      if (i) checks++;
      return !i || ready ? 0 : false;
    },
  }));
  const until = async (predicate, timeout) => {
    const end = Date.now() + timeout;
    while (!predicate() && Date.now() < end) await delay(8);
    assert.ok(predicate(), "Timed out waiting for a confirmed window");
  };
  try {
    await fs.mkdir(directory, { recursive: true });
    await fs.writeFile(path.join(root, "studio-scene-active.json"), JSON.stringify({ id, sha256 }));
    await fs.writeFile(path.join(directory, "packet-index.json"), JSON.stringify({ n: 1, keyPacket: 1 }));
    await fs.writeFile(path.join(directory, "packet-1.json"), JSON.stringify({ n: 1, config: {}, frames: [[1, 0, "AA=="]] }));
    relay = relayStudioScene(path.join(root, "pause"), () => ({
      payload: { mediaRevision: sha256, revision }, sessions, paused: false, sceneFps: 60,
    }), () => stopping, events);
    await until(() => first === 1, 2000);
    const oldChecks = checks;
    events.dispatchEvent(new Event("ready"));
    await until(() => checks > oldChecks, 350);
    assert.equal(second, 0, "confirmation alone cannot start a hidden renderer");
    ready = true;
    events.dispatchEvent(new Event("ready"));
    await until(() => second === 1, 350);
    assert.equal(first, 1);
  } finally {
    stopping = true;
    events.dispatchEvent(new Event("ready"));
    await relay;
    await fs.rm(root, { recursive: true, force: true });
  }
});
