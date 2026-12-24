import assert from "node:assert/strict";
import { copyFile, mkdir, readFile, writeFile } from "node:fs/promises";
import { join, resolve } from "node:path";
import { deliverWallpaper, loadPayload, startupPayload, studioControlValues } from "../scripts/injector.mjs";
import { applyStudioAction, mountControls, readStudioPreferences } from "../scripts/studio-session.mjs";
import { openFixtureBrowser } from "./fixture-browser.mjs";

const { profile, evaluate, command, close } = await openFixtureBrowser();
try {
  const dir = join(profile, "delivery");
  await mkdir(dir);
  await copyFile(resolve("windows/tests/fixtures/studio-color-bars.webm"), join(dir, "bg.webm"));
  const videoName = "长标题🌙".repeat(32) + ' "$&" 4K';
  await writeFile(join(dir, "theme.json"), JSON.stringify({
    schemaVersion: 1, id: "delivery", name: videoName, image: "bg.webm", media: { type: "video" },
  }));
  const image = await loadPayload();
  const video = await loadPayload(dir);
  assert.equal(video.theme.name, videoName);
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

  // Recreate the renderer and the watcher session independently. Read from
  // disk after each navigation, with no old payload or cached preferences.
  const pause = join(profile, "paused"), identity = "b".repeat(64);
  const source = await readFile(resolve("windows/assets/studio-appearance.js"), "utf8");
  const picture = await evaluate(`(() => {
    const canvas = document.createElement("canvas"), ctx = canvas.getContext("2d");
    ctx.fillStyle = "#3676aa"; ctx.fillRect(0, 0, canvas.width, canvas.height);
    return canvas.toDataURL().split(",")[1];
  })()`);
  await writeFile(join(dir, "bg.png"), Buffer.from(picture, "base64"));
  const longTitle = "月🌕".repeat(1024);
  await writeFile(join(dir, "theme.json"), JSON.stringify({
    schemaVersion: 1, id: "updated", name: longTitle, image: "bg.png", wallpaperFramingIdentity: identity,
    wallpaperFraming: { mode: "cover", zoom: 1.5, x: .25, y: .75 },
  }));
  await applyStudioAction(pause, { kind: "glass-gloss", value: 75 });
  await applyStudioAction(pause, { kind: "glass-blur", value: 13 }, identity);
  await applyStudioAction(pause, { kind: "set-transparency", value: 37 }, identity);
  for (const generation of [1, 2]) {
    const url = "data:text/html," + encodeURIComponent(`<!doctype html><body id="generation-${generation}">
      <div data-app-shell-frame="true" data-app-shell-application-menu-bar="true">
        <div><div role="menubar" data-orientation="horizontal"><button role="menuitem" aria-haspopup="menu">Help</button></div></div>
        <div data-app-shell-workspace-row>
          <div data-app-shell-surface-backing style="position:fixed;inset:40px 0 0;background:#332119"></div>
          <main data-app-shell-main-surface></main>
        </div>
      </div>`);
    await command("Page.navigate", { url });
    let ready = false;
    for (let i = 0; i < 100 && !ready; i++) {
      await new Promise(r => setTimeout(r, 25));
      ready = await evaluate(`document.body?.id === "generation-${generation}"`).catch(() => false);
    }
    assert.ok(ready);
    assert.equal(await evaluate(`!!${active}`), false);
    const current = await loadPayload(dir), newSession = { evaluate, send: command };
    assert.equal(current.theme.name, longTitle);
    const settings = await readStudioPreferences(pause, current.wallpaperIdentity);
    const controls = studioControlValues(settings, current);
    assert.equal(await deliverWallpaper(newSession, current, settings, controls), true);
    assert.equal(await mountControls(newSession, source, controls), true);
    const result = await evaluate(`(async () => {
      for (let i = 0; i < 50; i++) {
        await new Promise(resolve => requestAnimationFrame(resolve));
        if (+getComputedStyle(document.body, "::before").opacity >= .99) break;
      }
      const style = getComputedStyle(document.documentElement);
      return ["--ds-glass-blur", "--ds-glass-gloss", "--ds-user-surface-alpha",
        "--dream-wallpaper-zoom", "--dream-wallpaper-position"].map(key => style.getPropertyValue(key).trim());
    })()`);
    assert.deepEqual(result, ["13px", "0.15", "0.63", "1.5", "25% 75%"]);
    const png = await command("Page.captureScreenshot", {
      format: "png", fromSurface: true, clip: { x: 220, y: 180, width: 1, height: 1, scale: 1 },
    });
    const pixel = await evaluate(`(async () => {
      const img = new Image(); img.src = "data:image/png;base64,${png.data}"; await img.decode();
      const ctx = document.createElement("canvas").getContext("2d");
      ctx.drawImage(img, 0, 0); return [...ctx.getImageData(0, 0, 1, 1).data];
    })()`);
    assert.deepEqual(pixel, [54, 118, 170, 255], "Recreated renderer must actually show the wallpaper");
  }
  console.log("PASS new renderer twice: disk-backed framing, global and per-wallpaper glass, composited pixels");
} finally {
  await close();
}
