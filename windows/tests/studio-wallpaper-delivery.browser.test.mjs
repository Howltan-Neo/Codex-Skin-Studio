import assert from "node:assert/strict";
import { copyFile, mkdir, writeFile } from "node:fs/promises";
import { join, resolve } from "node:path";
import { deliverWallpaper, loadPayload, startupPayload } from "../scripts/injector.mjs";
import { openFixtureBrowser } from "./fixture-browser.mjs";

const { profile, evaluate, close } = await openFixtureBrowser();
try {
  const dir = join(profile, "delivery");
  await mkdir(dir);
  await copyFile(resolve("windows/tests/fixtures/studio-color-bars.webm"), join(dir, "bg.webm"));
  await writeFile(join(dir, "theme.json"), JSON.stringify({
    schemaVersion: 1, id: "delivery", image: "bg.webm", media: { type: "video" },
  }));
  const image = await loadPayload();
  const video = await loadPayload(dir);
  await evaluate(`document.body.innerHTML = '<main data-app-shell-main-surface></main>'`);
  let attempts = 0, calls = 0;
  const session = { async evaluate(expr) {
    calls++;
    if (expr.endsWith("?.commitMedia()") && ++attempts === 1) return false;
    return evaluate(expr);
  } };
  const deliver = payload => deliverWallpaper(session, payload, {}, null);
  const active = "window.__CODEX_DREAM_SKIN_STATE__";
  assert.equal(await deliver(image), true);
  await evaluate(`(() => {
    window.wakes = 0;
    const debug = console.debug;
    console.debug = msg => msg === "skin-studio:request-ready" ? window.wakes++ : debug(msg);
    Object.defineProperty(document, "hidden", { configurable: true, value: true });
  })()`);
  assert.equal(await deliver(video), false);
  assert.equal(await deliver(video), false);
  assert.equal(attempts, 0);
  assert.equal(await evaluate(`${active}.revision`), image.revision);
  assert.equal(await evaluate(`(() => {
    delete document.hidden;
    document.dispatchEvent(new Event("visibilitychange"));
    document.dispatchEvent(new Event("visibilitychange"));
    return window.wakes;
  })()`), 1);
  await assert.rejects(deliver(video), /rejected the completed video transfer/);
  assert.equal(session.studioPayload, image);
  assert.equal(await evaluate(`${active}.revision`), image.revision);
  assert.equal(await deliver(video), false);
  assert.equal(attempts, 1);
  session.studioRetry.until = 0;
  assert.equal(await deliver(video), true);
  assert.equal(attempts, 2);
  assert.equal(await evaluate(`${active}.revision`), video.revision);
  assert.equal(await evaluate('document.getElementById("codex-dream-skin-media").readyState >= 2'), true);
  const before = calls;
  assert.equal(await deliver(video), false);
  assert.equal(calls, before, "Healthy windows do no work during retry audits");
  assert.equal(startupPayload(video) !== video.payload, true, "Cache the displayed video's own frame");
  const fresh = await loadPayload(dir);
  assert.equal(startupPayload(fresh) === fresh.payload, true);
  await evaluate(startupPayload(video));
  assert.ok(await evaluate(`Boolean(${active}.artUrl && !${active}.mediaUrl)`));
  assert.equal(await deliverWallpaper({ evaluate }, video, {}, null), true);
  assert.ok(await evaluate(`Boolean(${active}.mediaUrl)`), "A preview must never count as completed playback");
  session.studioRetry = { revision: video.revision, until: Date.now() + 30000, failures: 5 };
  assert.equal(await deliver(image), true, "A newer wallpaper bypasses the previous backoff");
  assert.equal(session.studioRetry, undefined);
  console.log("PASS hidden resume, failed transfer, retry, startup frame, video handoff and supersession");
} finally {
  await close();
}
