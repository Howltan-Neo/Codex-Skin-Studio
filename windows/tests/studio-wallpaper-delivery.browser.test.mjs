import assert from "node:assert/strict";
import { createServer } from "node:http";
import { copyFile, mkdir, readFile, writeFile } from "node:fs/promises";
import { join, resolve } from "node:path";
import { deliverWallpaper, loadPayload, startupPayload, studioControlValues } from "../scripts/injector.mjs";
import { applyStudioAction, beginVideoStage, disposeVideoStage, mountControls, readStudioPreferences } from "../scripts/studio-session.mjs";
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
  // Hold a real video transfer just before commit, leaving the old image on
  // screen. Exercise the watcher's signal independently of any dock action.
  await evaluate(`document.body.insertAdjacentHTML("afterbegin", '<div data-app-shell-frame="true" data-app-shell-application-menu-bar="true"><div><div role="menubar" data-orientation="horizontal"><button role="menuitem" aria-haspopup="menu">Help</button></div></div></div>')`);
  const setMotion = value => command("Emulation.setEmulatedMedia", {
    features: [{ name: "prefers-reduced-motion", value }]
  });
  await setMotion("no-preference");
  const currentSettings = await readStudioPreferences(pause, image.wallpaperIdentity);
  assert.equal(await mountControls({ evaluate, send: command }, source, studioControlValues(currentSettings, image)), true);
  const badge = `document.querySelector('[data-codex-skin-studio]').shadowRoot.querySelector(".wallpaper-loading")`;
  const controlsKey = "window.__CODEX_SKIN_STUDIO_CONTROLS__";
  const settle = () => evaluate("new Promise(resolve => setTimeout(resolve, 360))");
  let observed = false;
  const delayed = { studioPayload: image, async evaluate(expr) {
    if (!expr.endsWith("?.commitMedia()")) return evaluate(expr);
    await settle();
    assert.equal(await evaluate(`${active}.revision`), image.revision);
    assert.deepEqual(await evaluate(`(() => {
      const el = ${badge};
      return [el?.textContent, el?.matches(":popover-open"), getComputedStyle(el).pointerEvents,
        el.querySelector("svg").getAnimations().length];
    })()`), ["正在切换壁纸", true, "none", 1]);
    observed = true;
    return false;
  } };
  await assert.rejects(deliverWallpaper(delayed, video, currentSettings, studioControlValues(currentSettings, video)),
    /rejected the completed video transfer/);
  assert.ok(observed, "The indicator was present while waiting on the decoder");
  await settle();
  assert.equal(await evaluate(`!!${badge}`), false);
  const signal = (id, start) => evaluate(`${controlsKey}.wallpaperTransfer("${id}", "test", ${start})`);
  await signal("quick", true);
  await signal("quick", false);
  await settle();
  assert.equal(await evaluate(`!!${badge}`), false, "A fast delivery never reveals the badge");
  await setMotion("reduce");
  await signal("old", true);
  await signal("latest", true);
  await signal("old", false);
  await settle();
  assert.equal(await evaluate(`${badge}?.querySelector("svg").getAnimations().length`), 0);
  await evaluate(`Object.defineProperty(document, "hidden", { configurable: true, value: true });
    document.dispatchEvent(new Event("visibilitychange"))`);
  assert.equal(await evaluate(`!!${badge}`), false);
  await evaluate(`delete document.hidden; document.dispatchEvent(new Event("visibilitychange"))`);
  await settle();
  assert.equal(await evaluate(`${badge}?.textContent`), "正在切换壁纸");
  await signal("latest", false);
  await settle();
  assert.equal(await evaluate(`!!${badge}`), false);
  await command("Emulation.setEmulatedMedia", { features: [] });
  console.log("PASS switch activity, fast completion, failure, supersession, reduced motion and visibility");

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
    if (generation === 2) {
      await evaluate(`window.keptStudio = ${active}; window.keptSheet = ${active}.styleSheet;`);
      const swap = async (payload, hot = true) => {
        assert.equal(await deliverWallpaper(newSession, payload, settings, studioControlValues(settings, payload)), true);
        const info = await evaluate(`(() => {
          const s = ${active}, v = document.getElementById("codex-dream-skin-media");
          return { palette: !!s.analysis, ready: document.documentElement.getAttribute("data-dream-art-ready"),
            kept: s === window.keptStudio && s.styleSheet === window.keptSheet,
            revision: s.revision, type: s.config.mediaType, art: Boolean(s.artUrl),
            video: !!v && v.readyState >= 2 && v.currentSrc === s.mediaUrl };
        })()`);
        // A transparent clear has no visible pixels and must also clear the old palette.
        const palette = payload.theme.id !== "clear";
        assert.deepEqual(info, { palette, ready: String(palette), kept: hot, revision: payload.revision, type: payload.mediaType,
          art: payload.mediaType === "image", video: payload.mediaType === "video" });
      };
      const make = async (id, file, type) => {
        const target = join(profile, id);
        await mkdir(target);
        await copyFile(file, join(target, type === "image" ? "bg.png" : "bg.webm"));
        await writeFile(join(target, "theme.json"), JSON.stringify({
          schemaVersion: 1, id, name: id, image: type === "image" ? "bg.png" : "bg.webm", media: { type },
        }));
        return loadPayload(target);
      };
      const blank = await make("clear", resolve("windows/assets/blank.png"), "image");
      const moving = await make("clip", join(dir, "bg.webm"), "video");
      assert.ok(blank.studioRenderer && blank.studioRenderer === moving.studioRenderer);
      const missing = await evaluate(`${active}.replaceStudioWallpaper(${JSON.stringify(current.revision)}, ${JSON.stringify(blank.revision)}, ${JSON.stringify(blank.theme)})`);
      assert.equal(missing, false, "an image needs an exact, decoded stage");
      assert.equal(await evaluate(`${active}.prepareStudioArtwork("0123456789abcdef0123", "data:image/png;base64,AAAA")`), false);
      assert.equal(await evaluate(`${active}.revision`), current.revision);
      await swap(blank);
      await swap(current);
      await swap(moving);
      await swap(current);
      const again = await evaluate(`(async () => {
        const image = new Image(); image.src = ${active}.artUrl; await image.decode();
        const context = document.createElement("canvas").getContext("2d");
        context.drawImage(image, 0, 0);
        return [Array.from(context.getImageData(2, 2, 1, 1).data),
          document.documentElement.style.getPropertyValue("--dream-wallpaper-zoom")];
      })()`);
      assert.deepEqual(again, [[54,118,170,255], "1.5"]);
      assert.equal(await evaluate(`${active}.replaceStudioWallpaper("stale", "0123456789abcdef0123", {}, "")`), false);
      await swap({ ...blank, studioRenderer: "updated-runtime" }, false);
      console.log("PASS in-place clear, image, video and restored framing; incompatible runtimes reinstall");
    }
  }
  console.log("PASS new renderer twice: disk-backed framing, global and per-wallpaper glass, composited pixels");
  // Use a private same-origin document so Chromium enforces real Blob URL
  // ownership, revocation and decoder checks. No actual media goes over HTTP.
  const server = createServer((_, res) => {
    res.writeHead(200, { "Content-Type": "text/html" }).end('<main id="fixture" data-app-shell-main-surface></main>');
  });
  await new Promise((resolve, reject) => server.once("error", reject).listen(0, "127.0.0.1", resolve));
  try {
    const url = "http://127.0.0.1:" + server.address().port + "/";
    await command("Page.navigate", { url });
    for (let i = 0; i < 100; i++) {
      if (await evaluate("!!document.getElementById('fixture')").catch(() => false)) break;
      await new Promise(resolve => setTimeout(resolve, 20));
    }
    assert.equal(await evaluate("location.href"), url);
    const video = await loadPayload(join(profile, "clip"));
    let handoffs = 0;
    const peer = { payload: video, url: null, sourceReady() {
      assert.ok(this.url?.startsWith("blob:" + url));
      handoffs++;
    } };
    const owner = { evaluate };
    assert.equal(await deliverWallpaper(owner, video, {}, null, false, peer), true);
    assert.ok(peer.url?.startsWith("blob:" + url));
    assert.equal(handoffs, 1, "only a confirmed owner can release the copy queue");
    await evaluate(`new Promise(resolve => {
      const frame = document.createElement("iframe");
      frame.id = "peer";
      frame.onload = () => resolve(true);
      frame.src = "/sibling";
      document.body.appendChild(frame);
    })`);
    let transfers = 0;
    const child = { evaluate(expr) {
      if (expr.includes("?.appendMedia(")) transfers++;
      return evaluate(`document.getElementById('peer').contentWindow.eval(${JSON.stringify(expr)})`);
    } };
    assert.equal(await deliverWallpaper(child, video, {}, null, false, peer), true);
    assert.equal(transfers, 0, "the second renderer must not transfer the entire video again");
    const ownUrl = await child.evaluate(`${active}.mediaUrl`);
    assert.notEqual(ownUrl, peer.url);
    await evaluate(`URL.revokeObjectURL(${JSON.stringify(peer.url)})`);
    assert.equal(await child.evaluate(`fetch(${JSON.stringify(ownUrl)}).then(r => r.blob()).then(b => b.size)`), video.mediaSize);
    await deliverWallpaper(child, image, {}, null);
    assert.equal(await deliverWallpaper(child, video, {}, null, false, peer), true);
    assert.ok(transfers > 0, "a revoked URL must retry the independent transfer");
    assert.equal(await child.evaluate(`${active}.revision`), video.revision);
    const stage = await beginVideoStage(child, video.revision, video.mediaSize);
    await child.evaluate("window.fetch = () => { window.unexpectedFetch = true; throw Error(); }");
    for (const bad of [url, "file:///x", "blob:https://example.invalid/key", "blob:null/token"]) {
      assert.equal(await child.evaluate(`${stage}.copyMedia(${JSON.stringify(bad)}, "video/webm")`), false);
    }
    assert.equal(await child.evaluate("!!window.unexpectedFetch"), false);
    await disposeVideoStage(child);
    console.log("PASS sibling reuses the full video, owns its URL and recovers from revocation without network access");
  } finally {
    server.closeAllConnections();
    await new Promise(resolve => server.close(resolve));
  }
} finally {
  await close();
}
