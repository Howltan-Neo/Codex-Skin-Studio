import assert from "node:assert/strict";
import { EventEmitter } from "node:events";
import { readFile } from "node:fs/promises";
import { test } from "node:test";
import vm from "node:vm";

const source = await readFile(new URL("../scripts/studio-session.mjs", import.meta.url), "utf8");
const code = source.slice(source.indexOf("function sendStudioRequest("), source.indexOf("let hintPending;"));

function simulate(plan) {
  let connections = 0, writes = 0, clock = 0;
  function createConnection(pipe) {
    const step = plan[connections++];
    const socket = new EventEmitter();
    socket.destroy = () => {};
    socket.write = frame => {
      writes++;
      const request = JSON.parse(frame.subarray(4));
      assert.equal(frame.readUInt32LE(), frame.length - 4);
      if (step === "lost") return socket.emit("error", { code: "ECONNRESET" });
      const body = Buffer.from(JSON.stringify({ success: true, data: request.operation }));
      const header = Buffer.alloc(4);
      header.writeUInt32LE(body.length);
      setImmediate(() => {
        socket.emit("data", header.subarray(0, 2));
        socket.emit("data", Buffer.concat([header.subarray(2), body]));
      });
    };
    queueMicrotask(() => step && step !== "lost" ? socket.emit("error", { code: step }) : socket.emit("connect"));
    return socket;
  }
  const request = vm.runInNewContext(code + "\nsendStudioRequest", {
    Buffer, performance: { now: () => clock }, createConnection, setTimeout, clearTimeout,
    delay: async ms => { clock += ms; },
  });
  return { request, counts: () => [connections, writes] };
}

test("Transient absence and a busy listener recover before sending an action", async () => {
  const t = simulate(["ENOENT", "EBUSY"]);
  assert.deepEqual(await Promise.all(["next", "list", "status"].map(operation => t.request({ operation }, false))),
    ["next", "list", "status"]);
  assert.deepEqual(t.counts(), [5, 3]);
});

test("Lost replies never replay a mutation, nor poison the next read", async () => {
  const t = simulate(["lost"]);
  await assert.rejects(t.request({ operation: "next" }, false), /连接中断/);
  assert.equal(await t.request({ operation: "status" }, false), "status");
  assert.deepEqual(t.counts(), [2, 2]);
});

test("Repeated absence is bounded and access errors do not retry", async () => {
  const t = simulate(Array(64).fill("ENOENT"));
  await assert.rejects(t.request({ operation: "status" }, false), /无法连接/);
  assert.ok(t.counts()[0] < 24 && t.counts()[1] === 0);
  const denied = simulate(["EACCES"]);
  await assert.rejects(denied.request({ operation: "covers" }, true), /权限/);
  assert.deepEqual(denied.counts(), [1, 0]);
});
