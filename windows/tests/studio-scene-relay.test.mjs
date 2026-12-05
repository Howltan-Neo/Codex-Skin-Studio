import assert from "node:assert/strict";
import fs from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { setTimeout as delay } from "node:timers/promises";
import { test } from "node:test";
import { relayStudioScene } from "../scripts/studio-scene-relay.mjs";

test("a blocked scene window does not stall other windows and catches up at a keyframe", async () => {
  const root = await fs.mkdtemp(path.join(os.tmpdir(), "studio-scene-relay-"));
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
