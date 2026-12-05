import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { runInNewContext } from "node:vm";

test("wallpaper clock updates through midnight without evaluating author code", async () => {
  const source = await readFile(new URL("../studio-scene/live-client.js", import.meta.url), "utf8");
  let timestamp = new Date(2026, 11, 3, 23, 59, 59).getTime();
  class TestDate extends Date { static now() { return timestamp; } }
  const environment = { Date: TestDate, AbortController, window: { addEventListener() {} },
    document: { getElementById() { return { dataset: { width: "2", height: "2" } }; } } };
  runInNewContext(source, environment);
  const readClock = environment.createStudioClock(
    "throw new Error('This should never run'); new Date(); clock.getHours(); clock.getMinutes();",
    { text: "00:21", textScriptProps: { use24hFormat: true, showSeconds: true } });
  const readDate = environment.createStudioClock(
    "new Date(); now.getFullYear(); now.getMonth(); now.getDate(); now.getDay();", {});
  assert.equal(readClock.init(), "23:59:59");
  assert.equal(readDate.init(), "2026-12-03 THU");
  timestamp += 1000;
  assert.equal(readClock.callUpdate(), "00:00:00");
  assert.equal(readDate.callUpdate(), "2026-12-04 FRI");
  assert.equal(environment.createStudioClock("new Date(); performance.now()", {}), null);
});
