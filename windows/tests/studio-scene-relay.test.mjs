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

test("mid-stream joins and a stalled decoder share fresh references without replaying old deltas", async () => {
  const root = await makeSceneRoot("studio-scene-join-");
  const id = "c".repeat(32), sha256 = "d".repeat(64);
  const dir = path.join(root, "scene-live", id);
  const heartbeat = () => fs.readFile(path.join(dir, "playing"), "utf8").catch(() => "");
  async function until(predicate) {
    const deadline = Date.now() + 3500;
    while (!await predicate()) {
      assert.ok(Date.now() < deadline, "scene relay did not recover");
      await delay(20);
    }
  }
  async function publish(n, keyPacket) {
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
  let stopping = false, relay, scenePerformance, sceneResolution;
  try {
    await fs.mkdir(dir, { recursive: true });
    await fs.writeFile(path.join(root, "studio-scene-active.json"), JSON.stringify({ id, sha256 }));
    await publish(100, 1);
    relay = relayStudioScene(path.join(root, "pause"), () => ({
      payload: { mediaRevision: sha256, revision: "test" }, sessions: [a, b], paused: false, sceneFps: 30, scenePerformance, sceneResolution,
    }), () => stopping);
    await until(async () => await heartbeat() === "30:100");
    assert.deepEqual([a.seen, b.seen], [[], []]);
    await publish(101, 101);
    await until(() => a.batch === 101 && b.batch === 101);
    await until(async () => await heartbeat() === "30");
    scenePerformance = 3;
    await until(async () => await heartbeat() === "30@3");
    b.stalled = true;
    for (let i = 102; i <= 108; i++) {
      await publish(i, 101);
      await until(() => a.batch === i && b.seen.includes(i));
    }
    await until(async () => await heartbeat() === "30:108@3");
    await publish(109, 109);
    await until(() => a.batch === 109 && b.batch === 109);
    assert.deepEqual(a.seen, [101, 102, 103, 104, 105, 106, 107, 108, 109]);
    assert.equal(b.seen[0], 101);
    scenePerformance = 1;
    await until(async () => await heartbeat() === "30@1");
    scenePerformance = 2;
    await until(async () => await heartbeat() === "30@2");
    scenePerformance = 4;
    sceneResolution = 1440;
    await until(async () => await heartbeat() === "30@4~1440");
    scenePerformance = 99;
    await until(async () => await heartbeat() === "30");
  } finally {
    stopping = true;
    await relay;
    await fs.rm(root, { recursive: true, force: true });
  }
});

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
