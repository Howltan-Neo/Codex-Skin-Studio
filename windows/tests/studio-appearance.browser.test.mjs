import assert from "node:assert/strict";
import { execFile } from "node:child_process";
import { mkdir, readFile, writeFile } from "node:fs/promises";
import { createServer } from "node:http";
import { join, resolve } from "node:path";
import { pathToFileURL } from "node:url";
import { promisify } from "node:util";
import { applyToSession, isWallpaperPresentationChange, loadPayload, removeFromSession,
  setWallpaperPresentationOnSession } from "../scripts/injector.mjs";
import {
  applyStudioAction, beginVideoStage, disposeVideoStage, finishStudioCovers, finishStudioWorkspace, mountControls,
  readControlAction, readStudioPreferences, refreshWallpaperLook, updateControls,
} from "../scripts/studio-session.mjs";

import { openFixtureBrowser } from "./fixture-browser.mjs";
import { checkVisualizationPaper } from "./visualization-paper.mjs";
import { checkGlassReflections, checkOrbitPalette, checkWorkspaceReflection } from "./glass-reflections.mjs";

const evidence = resolve(".local-evidence/studio-appearance");
await mkdir(evidence, { recursive: true });

const { profile, socket, command, evaluate, close } = await openFixtureBrowser();
// CDP replaces the complete feature list. An omitted feature follows the host,
// which is different from explicitly requesting the ordinary fixture state.
const ordinary = {
  "prefers-color-scheme": "dark",
  "prefers-reduced-motion": "no-preference",
  "prefers-reduced-transparency": "no-preference",
  "forced-colors": "none",
};
const display = {
  read: () => evaluate(`({
    "prefers-color-scheme": matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light",
    "prefers-reduced-motion": matchMedia("(prefers-reduced-motion: reduce)").matches ? "reduce" : "no-preference",
    "prefers-reduced-transparency": matchMedia("(prefers-reduced-transparency: reduce)").matches ? "reduce" : "no-preference",
    "forced-colors": matchMedia("(forced-colors: active)").matches ? "active" : "none"
  })`),
  apply: preferences => command("Emulation.setEmulatedMedia", {
    features: Object.entries(preferences).map(([name, value]) => ({ name, value })),
  }),
  reset: () => command("Emulation.setEmulatedMedia", { features: [] }),
};
let fixtureServer;
try {
  async function screenshot(name) {
    const result = await command("Page.captureScreenshot", { format: "png", fromSurface: true });
    await writeFile(join(evidence, name), Buffer.from(result.data, "base64"));
  }
  async function checkPanelName(name) {
    const { nodes } = await command("Accessibility.getFullAXTree");
    assert.ok(nodes.some(node => node.role?.value === "group" && node.name?.value === name), name);
    assert.ok(nodes.some(node => node.role?.value === "heading" && node.name?.value === name), name);
  }
  await command("Page.enable");
  const systemDisplay = await display.read();
  const light = { ...ordinary, "prefers-color-scheme": "light" };
  await command("Emulation.setDeviceMetricsOverride", { width: 1100, height: 740, deviceScaleFactor: 1, mobile: false });
  await display.apply(light);
  await command("Page.navigate", { url: pathToFileURL(resolve("windows/tests/fixtures/studio-appearance.html")).href });
  let ready = false;
  for (let attempt = 0; attempt < 100; attempt++) {
    ready = await evaluate("Boolean(window.demoAppearance)");
    if (ready) break;
    await new Promise((resolveDelay) => setTimeout(resolveDelay, 50));
  }
  assert.equal(ready, true, "Fixture did not initialize");
  const root = `document.querySelector('[data-codex-skin-studio]').shadowRoot`;
  // Press feedback is immediate, and releasing outside does not open the menu.
  const initialTriggerBox = await evaluate(`(() => {
    const rect = ${root}.querySelector('.trigger').getBoundingClientRect();
    return { x: rect.x + rect.width / 2, y: rect.y + rect.height / 2 };
  })()`);
  await command("Input.dispatchMouseEvent", { type: "mouseMoved", ...initialTriggerBox });
  await command("Input.dispatchMouseEvent", { type: "mousePressed", button: "left", clickCount: 1, ...initialTriggerBox });
  assert.equal(await evaluate(`getComputedStyle(${root}.querySelector('.trigger')).opacity`), "0.7");
  await command("Input.dispatchMouseEvent", { type: "mouseMoved", x: 2, y: 2 });
  await command("Input.dispatchMouseEvent", { type: "mouseReleased", button: "left", clickCount: 1, x: 2, y: 2 });
  assert.equal(await evaluate(`getComputedStyle(${root}.querySelector('.trigger')).opacity`), "1");
  assert.equal(await evaluate(`${root}.querySelector('[aria-label="外观菜单"]').hidden`), true);

  await evaluate(`(() => {
    const tile = document.createElement('button');
    tile.className = 'studio-tile';
    tile.innerHTML = '<img alt="">';
    ${root}.appendChild(tile);
  })()`);
  const imageMotion = `${root}.querySelector('.studio-tile img')`;
  assert.equal(await evaluate(`getComputedStyle(${imageMotion}).transitionDuration`), "0.11s");
  assert.equal(await evaluate(`getComputedStyle(${imageMotion}).transitionProperty`), "opacity");
  assert.equal(await evaluate(`getComputedStyle(${imageMotion}).objectFit`), "contain");
  await display.apply({ ...light, "prefers-reduced-motion": "reduce" });
  assert.equal(await evaluate(`getComputedStyle(${imageMotion}).transitionDuration`), "0s");
  await evaluate(`${root}.querySelector('.studio-tile').remove()`);
  await display.apply(light);
  await evaluate(`${root}.querySelector('.trigger').click()`);
  assert.equal(await evaluate(`${root}.querySelector('[aria-label="外观菜单"]').hidden`), false);
  assert.equal(await evaluate(`${root}.querySelector('.trigger').getAttribute('aria-expanded')`), "true");
  assert.equal(await evaluate(`getComputedStyle(${root}.querySelector('[aria-label="外观菜单"]')).backgroundColor`), "rgb(255, 255, 255)");
  await screenshot("light-menu.png");
  await evaluate(`${root}.querySelectorAll('[aria-label="外观菜单"] button')[1].click()`);
  await evaluate("new Promise(resolve => setTimeout(resolve, 0))");
  assert.equal(await evaluate(`${root}.querySelectorAll('[aria-label="外观菜单"] button')[1].textContent`), "继续播放壁纸");
  await command("Input.dispatchKeyEvent", { type: "keyDown", key: "Escape", code: "Escape", windowsVirtualKeyCode: 27 });
  await command("Input.dispatchKeyEvent", { type: "keyUp", key: "Escape", code: "Escape", windowsVirtualKeyCode: 27 });
  assert.equal(await evaluate(`${root}.querySelector('[aria-label="外观菜单"]').hidden`), true);
  assert.equal(await evaluate(`${root}.activeElement === ${root}.querySelector('.trigger')`), true);
  await display.apply(ordinary);
  await evaluate(`${root}.querySelector('.trigger').click()`);
  assert.equal(await evaluate(`getComputedStyle(${root}.querySelector('[aria-label="外观菜单"]')).backgroundColor`), "rgb(36, 36, 36)");
  await screenshot("dark-menu.png");
  await command("Emulation.setDeviceMetricsOverride", { width: 760, height: 740, deviceScaleFactor: 1, mobile: false });
  await evaluate(`${root}.querySelector('[aria-label="外观菜单"] button').click()`);
  const panelInfo = await evaluate(`(() => {
    const panel = ${root}.querySelector('[aria-labelledby="studio-panel-heading"]');
    const rect = panel.getBoundingClientRect();
    return { visible: !panel.hidden, left: rect.left, right: rect.right, width: innerWidth,
      popupWidth: rect.width, fontSize: parseFloat(getComputedStyle(panel).fontSize),
      transparency: !!panel.querySelector('[data-setting="set-transparency"]') };
  })()`);
  assert.ok(panelInfo.visible && panelInfo.transparency && panelInfo.left >= 0 && panelInfo.right <= panelInfo.width);
  await checkPanelName("个性化设置");
  assert.equal(panelInfo.fontSize, await evaluate("parseFloat(getComputedStyle(document.documentElement).fontSize) * .8125"));
  assert.equal(await evaluate(`(() => {
    const fit = ${root}.querySelector('[data-setting="set-fit"]');
    fit.value = "1";
    fit.dispatchEvent(new Event("change"));
    return ${root}.querySelector('[data-setting="set-zoom"]').disabled;
  })()`), true);
  const scaleControl = `${root}.querySelector('[data-setting="set-panel-scale"]')`;
  await evaluate(`(() => {
    const scale = ${scaleControl};
    scale.value = "150";
    scale.dispatchEvent(new Event("change"));
  })()`);
  assert.ok(await evaluate(`(() => {
    const popup = ${root}.querySelector('.settings');
    return parseFloat(getComputedStyle(popup).fontSize) === ${panelInfo.fontSize} * 1.5 &&
      popup.getBoundingClientRect().width > ${panelInfo.popupWidth};
  })()`), "Text and popup width should scale together");
  await screenshot("dark-panel-760.png");
  await command("Emulation.setDeviceMetricsOverride", { width: 350, height: 260, deviceScaleFactor: 2, mobile: false });
  await evaluate("document.documentElement.style.fontSize = '20px'");
  await evaluate("new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
  const narrow = await evaluate(`(() => {
    const panel = ${root}.querySelector('.settings');
    const box = panel.getBoundingClientRect();
    return { text: parseFloat(getComputedStyle(panel).fontSize), box: box.toJSON(),
      width: innerWidth, height: innerHeight, scrolls: panel.scrollHeight > panel.clientHeight };
  })()`);
  assert.ok(narrow.text === 20 * .8125 * 1.5 && narrow.box.left >= 0 && narrow.box.right <= narrow.width &&
    narrow.box.top >= 0 && narrow.box.bottom <= narrow.height && narrow.scrolls, JSON.stringify(narrow));
  await screenshot("dark-panel-350-150.png");
  console.log(`Browser checks passed. Screenshots: ${evidence}`);

  fixtureServer = createServer((request, response) => {
    response.setHeader("Content-Type", "text/html; charset=utf-8");
    response.setHeader("Content-Security-Policy", "default-src 'none'; img-src data: blob:; media-src blob:; worker-src blob:; style-src 'unsafe-inline'");
    response.end(`<!doctype html>
    <html data-theme="light"><style>
      body{margin:0}
      html[data-theme="light"]{--color-text:#101010;--color-text-primary-ghost:#101010;--color-text-prose:#101010;--color-text-user-message:#101010}
      html[data-theme="dark"]{--color-text:#fff;--color-text-primary-ghost:#fff;--color-text-prose:#fff;--color-text-user-message:#fff}
      #root{position:relative;height:100vh;color:var(--color-text)}
      #assistant p{color:var(--color-text-prose)}
      #assistant a{color:var(--color-token-text-link-foreground)}
      #structured[data-theme="light"]{--fixture-prose:#1a1c1f;--fixture-card:#f7f8fa;--fixture-link:#145592}
      #structured[data-theme="dark"]{--fixture-prose:#f0f1f3;--fixture-card:#22242a;--fixture-link:#b8d8f7}
      #structured{--color-text:var(--fixture-prose);--color-text-prose:var(--fixture-prose);
        --color-text-emphasis:var(--fixture-prose);--color-token-text-link-foreground:var(--fixture-link);
        color:var(--color-text)}
      #structured [data-d-text-flow]{color:var(--color-text)}
      #structured strong{color:var(--color-text-emphasis)}
      #structured-card, #structured-badge{background:var(--fixture-card)}
      #structured-badge span{color:var(--color-text-tertiary)}
      #structured-badge strong{color:var(--color-text-secondary)}
      #structured-box{background:var(--smoothing-background-color)}
      [data-d-stream-run]{color:var(--d-stream-ink)}
      #settings-description{color:var(--color-text-secondary)}
      button.bg-background-neutral-soft-alpha{background:var(--color-background-neutral-soft-alpha,#f7f8fa);color:var(--color-text)}
      #settings-input{color:var(--color-text);background:var(--color-background-primary-soft,#f7f8fa)}
      #usage-tabs::after{content:"";position:absolute;inset:100% 0 auto;height:32px;background:linear-gradient(#111,transparent)}
      #structured-progress{color:#004f99;background:rgb(2 133 255/.13)}
      [data-d-component="radio-group"]{--radio-group-indicator-border-color:rgb(26 28 31/.117)}
      #structured-radio{color:var(--radio-group-indicator-border-color);
        box-shadow:0 0 0 1px var(--radio-group-indicator-border-color) inset}
      .fixture-quiz-submit{--button-text-color:#1a1c1f;--button-background-color:#1a1c1f;
        --button-background-color-hover:#26272b;--button-background-color-active:#242428;
        position:relative;isolation:isolate;color:var(--button-text-color);background:transparent}
      .fixture-quiz-submit::before{content:"";position:absolute;inset:0;z-index:-1;background:var(--button-background-color)}
      .fixture-quiz-submit:not([data-disabled]):hover::before{background:var(--button-background-color-hover)}
      .fixture-quiz-submit[data-disabled][data-variant]{--button-text-color:rgb(26 28 31/.495);--button-background-color:rgb(26 28 31/.05)}
      #user{color:var(--color-text-user-message)}
      html[data-theme="light"] aside{--wallpaper-sidebar-text:#101010}
      html[data-theme="dark"] aside{--wallpaper-sidebar-text:#fff}
      aside,.nav-label{--color-text:var(--wallpaper-sidebar-text)}
      .nav-label,aside button{color:var(--color-text)}
      #draft{color:var(--color-text-primary-ghost)}
      input::placeholder{color:var(--color-text-tertiary)}
      .text-secondary{color:var(--color-text-secondary)}
      .text-tertiary{color:var(--color-text-tertiary)}
      .bg-secondary-soft{background-color:var(--color-background-secondary-soft,rgba(26,28,31,.047))}
      .text-secondary-solid{color:var(--color-text-secondary-solid,rgba(26,28,31,.694))}
      #question-card [aria-checked="true"], #question-card [aria-checked]:hover{background-color:rgb(from currentColor r g b / .05)}
      .bg-background-mode-toggle-track{background:var(--color-background-mode-toggle-track,#f6f6f6)}
      #mode-indicator{background:var(--color-background-mode-toggle-selected,#fff)}
      .text-mode-toggle-primary{color:var(--color-text-mode-toggle-primary,var(--color-text-primary-ghost))}
      .text-mode-toggle-inactive{color:var(--color-text-mode-toggle-inactive,#303030)}
      .text-codex-description{color:var(--color-codex-description,#343434)}
      #add-menu [data-mention-section-id] > header{position:sticky;top:0;background:var(--suggestion-menu-header-background,#6b151e)}
      [data-mention-section-id] button{display:block;height:32px}
      .menu-row-opacity{opacity:.75}
      [data-list-navigation-item]:is(:hover,:focus,.bg-secondary-ghost-hover){background-color:var(--color-background-secondary-ghost-hover,#ddd)}
      [data-list-navigation-item]{background:transparent}
      #add-menu .text-secondary{color:var(--color-text-secondary,#343434)}
      .text-default{color:var(--color-text)}
      .text-warning{color:var(--color-text-warning,#e25507)}
      .text-danger{color:var(--color-text-danger,#b00)}
      .border-ring{border:1px solid transparent}
      .ProseMirror .placeholder::before{content:attr(data-placeholder);color:var(--color-codex-description,#343434);opacity:.5}
      .opacity-60{opacity:.6}
      .bg-primary-soft{background:var(--color-background-primary-soft,#f6f6f6)}
      .bg-background-neutral-soft-alpha{background:var(--color-background-neutral-soft-alpha,#f6f6f6)}
      .bg-background-neutral-soft-alpha[data-state="open"]{background:var(--color-background-secondary-ghost-hover,#eee)}
      button.bg-primary-solid{background:var(--color-background-primary-solid,#465168);color:var(--color-text-primary-solid,#000)}
      button.bg-primary-solid:disabled{opacity:.4}
      #question-card.rounded-3xl{border-radius:1.5rem}
      #rename-save{background:var(--color-background-primary-solid,#222);color:var(--color-text-primary-solid,#fff)}
      [data-app-shell-surface-backing]::before{content:"";position:absolute;inset:0;z-index:-1;background:rgb(51 33 25);pointer-events:none}
      [data-app-shell-surface-backing]::after{content:"";position:absolute;inset:0;border-radius:12px;box-shadow:inset 0 0 0 .5px rgb(255 255 255 / .08);pointer-events:none}
    </style>
    <div id="root" data-app-shell-frame="true" data-app-shell-application-menu-bar="true" style="--app-shell-titlebar-top-inset:8px">
      <div id="menu-row" style="display:flex;align-items:center;height:36px;padding-left:100px">
        <div id="native-menu" role="menubar" data-orientation="horizontal" style="display:none;gap:2px">
          <button role="menuitem" aria-haspopup="menu">文件</button>
          <button role="menuitem" aria-haspopup="menu">编辑</button>
          <button role="menuitem" aria-haspopup="menu">视图</button>
          <button role="menuitem" aria-haspopup="menu">帮助</button>
        </div>
      </div>
      <div data-app-shell-workspace-row style="position:relative;height:34px">
        <div data-app-shell-surface-backing style="position:absolute;inset:0 0 0 290px"></div>
        <div data-app-shell-titlebar="true" data-app-shell-application-menu-bar="true" style="position:absolute;top:8px;left:290px;right:0;margin-right:4px;z-index:30">
          <div data-app-shell-header-slot="start" style="display:grid;min-height:26px;pointer-events:none">
            <div></div><div><div id="legacy-actions" class="no-drag pointer-events-auto" style="display:inline-flex;pointer-events:auto"></div></div>
          </div>
        </div>
      </div>
      <aside class="app-shell-left-panel"><span class="nav-label">Library</span>
        <nav data-app-navigation-rail><button data-variant="ghost" data-selected>Home</button></nav>
      </aside>
      <main data-app-shell-main-surface>
        <div id="scroll" style="overflow:auto;height:80px"><div style="height:400px"></div></div>
        <div id="assistant" data-message-author-role="assistant"><p>Example <a href="#">link</a></p></div>
        <div id="user" class="bg-user-message">Example user message</div>
        <div class="ComposerLayoutRoot" style="border-radius:0">
          <div class="ComposerLayoutBody" id="composer" style="--composer-surface-border-radius:22px">
          <textarea id="draft">unsent text</textarea>
          <button id="send" style="background:var(--color-background-primary-solid,#fff);color:var(--color-text-primary-solid,#000)">Send</button>
          <button id="send-active" style="background:var(--color-background-primary-solid-active,#eee);color:var(--color-text-primary-solid,#000)">Send</button>
        </div></div>
        <div role="menu" id="popup">Menu surface</div>
        <div data-app-shell-focus-area="main"><div class="contents"><div class="contents">
          <div data-settings-panel="true">
            <section id="settings" class="h-full electron:bg-surface">
              Settings surface
              <div data-settings-search-entry="general-language">
                <p id="settings-description">Application language</p>
                <button id="settings-dropdown" class="bg-background-neutral-soft-alpha" aria-haspopup="dialog">Automatic</button>
                <input id="settings-input" aria-label="Filter languages" placeholder="Search">
              </div>
              <div id="usage-scroll" style="height:100px;overflow:auto">
                <div class="group/settings">
                  <div id="usage-tabs" class="sticky bg-surface after:from-surface -top-(--settings-scroll-padding,0px)" style="position:sticky;top:0">
                    <div><div role="group">
                      <button id="usage-overview" class="bg-segmented-selected">Overview</button>
                      <button id="usage-analysis" style="background-color:transparent">Analysis</button>
                    </div></div>
                  </div>
                  <div style="height:220px">Plan limits</div>
                </div>
              </div>
              <div id="quota-card" class="rounded-2xl" style="background-color: var(--color-background-panel, #fff)">
                <div class="@container/settings-row">
                  <div id="quota-title" class="text-default">Weekly limit</div>
                  <span id="quota-reset" class="text-secondary">Resets in six days</span>
                  <span id="quota-remaining" class="text-secondary">63% left</span>
                  <progress id="quota-progress" value="63" max="100" aria-label="Weekly limit"></progress>
                  <progress id="quota-warning" class="[&amp;::-webkit-progress-value]:bg-warning-solid" value="8" max="100" aria-label="5-hour limit"></progress>
                </div>
              </div>
            </section>
          </div>
        </div></div></div>
      </main>
    </div>`);
  });
  await new Promise((ready, reject) => {
    fixtureServer.once("error", reject);
    fixtureServer.listen(0, "127.0.0.1", ready);
  });
  const fixtureUrl = `http://127.0.0.1:${fixtureServer.address().port}/`;
  await command("Emulation.setDeviceMetricsOverride", { width: 760, height: 640, deviceScaleFactor: 1, mobile: false });
  await command("Page.navigate", { url: fixtureUrl });
  for (let attempt = 0; attempt < 100 && !await evaluate("Boolean(document.getElementById('draft'))"); attempt++) {
    await new Promise((ready) => setTimeout(ready, 50));
  }
  await evaluate(`(() => {
    window.documentMarker = 42;
    window.draftMarker = document.getElementById('draft');
    document.getElementById('scroll').scrollTop = 130;
  })()`);
  const fixtureStore = join(profile, "themes");
  await mkdir(fixtureStore);
  const makePayload = async (id, name, bytes, media = {}, extras = {}) => {
    const dir = join(fixtureStore, id);
    await mkdir(dir);
    await writeFile(join(dir, name), bytes);
    await writeFile(join(dir, "theme.json"), JSON.stringify({ schemaVersion: 1, id, image: name, media, ...extras }));
    return loadPayload(dir, null);
  };
  const picture = (color) => evaluate(`(() => {
    const canvas = document.createElement('canvas');
    canvas.width = 64;
    canvas.height = 36;
    const ctx = canvas.getContext('2d');
    ctx.fillStyle = ${JSON.stringify(color)};
    ctx.fillRect(0, 0, 64, 36);
    return canvas.toDataURL().split(',')[1];
  })()`);
  const blue = await makePayload("blue", "bg.png", Buffer.from(await picture("#3676aa"), "base64"));
  const blueAlt = await makePayload("blue-alt", "bg.png", Buffer.from(await picture("#c46a2a"), "base64"));
  const session = { evaluate, send: async (method) => assert.fail(`Unneeded CDP command ${method}`) };
  const active = "window.__CODEX_DREAM_SKIN_STATE__";
  await applyToSession(session, blue);
  session.studioPayload = blue;
  const streaming = await evaluate(`(async () => {
    const state = window.__CODEX_DREAM_SKIN_STATE__;
    const paragraph = document.querySelector("#assistant p");
    await new Promise(resolve => setTimeout(resolve, 140));
    const before = { parts: state.metrics.partPasses, routes: state.metrics.routePasses };
    for (let i = 0; i < 20; i++) {
      const word = document.createElement("span");
      word.textContent = String(i);
      paragraph.appendChild(word);
      await new Promise(resolve => setTimeout(resolve, 90));
    }
    await new Promise(resolve => setTimeout(resolve, 120));
    const after = { parts: state.metrics.partPasses, routes: state.metrics.routePasses };
    const dialog = document.createElement("div");
    dialog.setAttribute("role", "dialog");
    paragraph.appendChild(dialog);
    await new Promise(resolve => setTimeout(resolve, 120));
    const dialogPart = dialog.getAttribute("data-ds-part");
    dialog.remove();
    paragraph.querySelectorAll("span").forEach(node => node.remove());
    await new Promise(resolve => setTimeout(resolve, 120));
    const message = document.createElement("div");
    message.setAttribute("data-message-author-role", "assistant");
    document.querySelector("main").appendChild(message);
    await new Promise(resolve => setTimeout(resolve, 120));
    const newMessagePart = message.getAttribute("data-ds-part");
    message.remove();
    return { before, after, dialogPart, newMessagePart };
  })()`);
  assert.deepEqual(streaming.after, streaming.before,
    "Incremental assistant output should not repeatedly scan the whole DOM");
  assert.equal(streaming.dialogPart, "dialog", "A structural dialog in a message still receives its skin part");
  assert.equal(streaming.newMessagePart, "message", "A newly added assistant message still receives its skin part");
  await applyToSession(session, blueAlt);
  assert.equal(await evaluate(`${active}.themeId`), "blue-alt");
  assert.equal(await evaluate("!!document.getElementById('codex-skin-studio-wallpaper-transition')"), true);
  await evaluate(`(async () => {
    const transition = document.getElementById("codex-skin-studio-wallpaper-transition");
    await transition?.getAnimations()[0]?.finished;
    await new Promise(resolve => requestAnimationFrame(resolve));
  })()`);
  assert.equal(await evaluate("!!document.getElementById('codex-skin-studio-wallpaper-transition')"), false);
  session.studioPayload = null;
  assert.deepEqual(await evaluate(`(async () => {
    const source = document.createElement('canvas');
    source.width = 64;
    source.height = 36;
    const context = source.getContext('2d');
    const frames = [];
    const encoder = new VideoEncoder({
      output(chunk) {
        const bytes = new Uint8Array(chunk.byteLength);
        chunk.copyTo(bytes);
        frames.push([Number(chunk.type === "key"), chunk.timestamp, btoa(String.fromCharCode(...bytes))]);
      },
      error(error) { throw error; },
    });
    encoder.configure({ codec: "vp8", width: 64, height: 36, framerate: 60, bitrate: 200000 });
    for (let index = 0; index < 6; index++) {
      context.fillStyle = index % 2 ? "#900" : "#090";
      context.fillRect(0, 0, 64, 36);
      const frame = new VideoFrame(source, { timestamp: 17000 * index });
      encoder.encode(frame, { keyFrame: index === 0 });
      frame.close();
    }
    await encoder.flush();
    encoder.close();
    const state = ${active};
    const originalWorker = window.Worker;
    window.Worker = undefined;
    const accepted = state.setStudioScenePacket("0".repeat(32), 1,
      { codec: "vp8", width: 64, height: 36, description: "" }, frames);
    let stats;
    for (let i = 0; i < 30; i++) {
      await new Promise(resolve => setTimeout(resolve, 20));
      stats = state.getStudioSceneStats();
      if (stats?.rendered >= 4 && stats.buffered === 0) break;
    }
    const nativeRequestFrame = window.requestAnimationFrame;
    const delayed = [];
    const prior = stats;
    let caughtUp;
    try {
      window.requestAnimationFrame = callback => delayed.push(callback);
      const offset = frames.at(-1)[1] + 17000;
      const nextFrames = frames.map(([key, timestamp, data]) => [key, timestamp + offset, data]);
      state.setStudioScenePacket("0".repeat(32), 2,
        { codec: "vp8", width: 64, height: 36, description: "" }, nextFrames);
      for (let i = 0; i < 30 && state.getStudioSceneStats()?.buffered !== frames.length; i++) {
        await new Promise(resolve => setTimeout(resolve, 20));
      }
      window.requestAnimationFrame = nativeRequestFrame;
      const resumedAt = performance.now() + 240;
      for (const callback of delayed) callback(resumedAt);
      const recovered = state.getStudioSceneStats();
      caughtUp = recovered?.rendered === prior.rendered + 1 &&
        recovered.buffered === 0 && recovered.dropped === prior.dropped + frames.length - 1;
    } finally {
      window.requestAnimationFrame = nativeRequestFrame;
      window.Worker = originalWorker;
    }
    const sceneLayer = document.getElementById("codex-skin-studio-scene");
    const neutral = { brightness: 100, contrast: 100, saturation: 100, dim: 0, blur: 0, flip: 0 };
    const sceneFilter = () => getComputedStyle(sceneLayer).filter;
    if (!sceneLayer?.hasAttribute("data-ready") || sceneFilter() !== "blur(0px)")
      throw new Error("The first live frame must preserve the glass compositing boundary");
    state.setStudioEffects({ ...neutral, brightness: 80 });
    if (sceneFilter() !== "brightness(0.8) blur(0px)" ||
        getComputedStyle(document.body, "::before").filter !== "brightness(0.8)")
      throw new Error("The no-op spatial filter must not affect static artwork");
    if (!state.previewStudioWallpaper({ opacity: 1, effects: { ...neutral, blur: 4 } }) ||
        sceneFilter() !== "blur(4px)" ||
        !state.previewStudioWallpaper({ opacity: 1, effects: neutral }) ||
        sceneFilter() !== "blur(0px)")
      throw new Error("Scene filter changed incorrectly during a live slider gesture");
    state.previewStudioWallpaper(null);
    if (sceneFilter() !== "brightness(0.8) blur(0px)")
      throw new Error("Ending the gesture should restore the committed scene filter");
    state.setStudioEffects(neutral);
    state.clearStudioSceneFrame();
    const cleared = !state.getStudioSceneStats() && !document.getElementById('codex-skin-studio-scene');
    const workerTicket = "1".repeat(32);
    for (let i = 0; i < 3; i++) {
      const replay = frames.map(([key, timestamp, data]) => [key, timestamp + i * frames.length * 17000, data]);
      state.setStudioScenePacket(workerTicket, i === 2 ? 4 : i + 1,
        { codec: "vp8", width: 64, height: 36, description: "" }, replay);
      await new Promise(resolve => setTimeout(resolve, 30));
    }
    // The first worker report can still describe batch 2. Start the stall
    // only when the worker has reported the last packet and its frame queue.
    for (let i = 0; i < 70; i++) {
      const ready = state.getStudioSceneStats();
      if (ready?.worker && ready.batch === 4 && ready.buffered >= 12) break;
      await new Promise(resolve => setTimeout(resolve, 20));
    }
    const beforeBlock = state.getStudioSceneStats();
    const blockStart = performance.now();
    const waitUntil = blockStart + 140;
    while (performance.now() < waitUntil) { /* Simulate a native layout stall. */ }
    await new Promise(resolve => setTimeout(resolve, 80));
    const afterBlock = state.getStudioSceneStats();
    const duringBlock = afterBlock?.presented?.filter(time => time >= performance.timeOrigin + blockStart && time <= performance.timeOrigin + waitUntil) ?? [];
    const threaded = Boolean(duringBlock.length >= 2 && beforeBlock?.worker && beforeBlock.batch === 4 && beforeBlock.buffered >= 12 &&
      afterBlock?.batch === 4 && afterBlock.rendered >= beforeBlock.rendered + 3 && afterBlock.maxFrameGap < 110);
    // Switching performance modes keeps the same ticket and canvas. Exercise
    // both directions with actual VP8 streams, not just fabricated metadata.
    const displayed = document.getElementById("codex-skin-studio-scene");
    const resized = [];
    for (const [batch, width, height, fps] of [[5, 32, 18, 15], [6, 64, 36, 60]]) {
      source.width = width;
      source.height = height;
      const next = new VideoEncoder({
        output(chunk) {
          const bytes = new Uint8Array(chunk.byteLength);
          chunk.copyTo(bytes);
          resized.push([Number(chunk.type === "key"), chunk.timestamp, btoa(String.fromCharCode(...bytes))]);
        }, error(error) { throw error; },
      });
      next.configure({ codec: "vp8", width, height, framerate: fps, bitrate: 200000 });
      for (let i = 0; i < 5; i++) {
        context.fillStyle = i % 2 ? "#007" : "#700";
        context.fillRect(0, 0, width, height);
        const frame = new VideoFrame(source, { timestamp: batch * 1000000 + Math.round(i * 1000000 / fps) });
        next.encode(frame, { keyFrame: i === 0 });
        frame.close();
      }
      await next.flush();
      next.close();
      if (!state.setStudioScenePacket(workerTicket, batch, { codec: "vp8", width, height, description: "" }, resized.splice(0)))
        throw new Error("The player rejected a mode change");
      for (let i = 0; i < 60 && state.getStudioSceneStats()?.batch !== batch; i++)
        await new Promise(resolve => setTimeout(resolve, 20));
      const played = state.getStudioSceneStats();
      if (!played?.worker || played.batch !== batch || played.width !== width || played.height !== height ||
          played.rendered < 1 || !displayed?.isConnected || displayed !== document.getElementById("codex-skin-studio-scene"))
        throw new Error("A resolution change must present new frames without replacing the live canvas");
    }
    state.clearStudioSceneFrame();
    return { accepted, advanced: stats?.rendered >= 4,
      caughtUp, cleared, threaded: threaded || { beforeBlock, afterBlock },
      workerCleared: !state.getStudioSceneStats() && !document.getElementById('codex-skin-studio-scene') };
  })()`), { accepted: true, advanced: true, caughtUp: true, cleared: true, threaded: true, workerCleared: true });
  async function screenPixel(x = 745, y = 605) {
    const png = await command("Page.captureScreenshot", { format: "png", fromSurface: true,
      clip: { x, y, width: 1, height: 1, scale: 1 } });
    return evaluate(`(async () => {
      const image = new Image();
      image.src = "data:image/png;base64,${png.data}";
      await image.decode();
      const canvas = document.createElement("canvas");
      const context = canvas.getContext("2d");
      context.drawImage(image, 0, 0);
      return [...context.getImageData(0, 0, 1, 1).data];
    })()`);
  }
  await evaluate(`(async () => {
    for (let frame = 0; frame < 30; frame++) {
      await new Promise(resolve => requestAnimationFrame(resolve));
      if (Number(getComputedStyle(document.body, "::before").opacity) >= .99) return;
    }
    throw new Error("The static wallpaper did not return after removing the scene");
  })()`);
  // Computed opacity can lead the compositor when the worker canvas is
  // detached. Allow a paint on each side of the backing change.
  const paintedPixel = async () => {
    await evaluate("new Promise(done => requestAnimationFrame(() => requestAnimationFrame(() => done(true))))");
    return screenPixel();
  };
  const fullPixel = await paintedPixel();
  // On 26.1218 the shell paints above the wallpaper even when the scene
  // decoder is running. Check the compositor, not just the canvas contents.
  const backingSelector = '[data-app-shell-workspace-row] [data-app-shell-surface-backing]';
  const backingStyle = await evaluate(`(() => {
    const backing = document.querySelector('${backingSelector}');
    const original = backing.style.cssText;
    backing.style.cssText = 'position:fixed;inset:70px 0 0 290px;isolation:isolate;pointer-events:none';
    return original;
  })()`);
  assert.deepEqual(await paintedPixel(), fullPixel, "The full-height workspace backing must not cover the image");
  assert.equal(await evaluate(`(async () => {
    const tile = document.createElement("canvas");
    const ctx = tile.getContext("2d");
    ctx.fillStyle = "#16b973";
    ctx.fillRect(0, 0, tile.width, tile.height);
    return ${active}.setStudioSceneFrame(tile.toDataURL("image/jpeg"));
  })()`), true);
  const livePixel = await screenPixel();
  assert.ok(livePixel[0] < 50 && livePixel[1] > 155 && livePixel[2] > 85,
    `Live wallpaper must reach the window, got ${livePixel}`);
  await evaluate(`(() => {
    ${active}.clearStudioSceneFrame();
    document.querySelector('${backingSelector}').style.cssText = ${JSON.stringify(backingStyle)};
  })()`);
  const reframed = { ...blueAlt, revision: "presentation-test", theme: { ...blueAlt.theme, artKey: "changed",
    media: { ...blueAlt.theme.media, opacity: 0 }, userTransparency: 100,
    wallpaperFraming: { mode: "contain", zoom: 1, x: 0.5, y: 0.5 } } };
  assert.equal(isWallpaperPresentationChange(blueAlt, reframed), true);
  assert.equal(isWallpaperPresentationChange(blue, reframed), false);
  await setWallpaperPresentationOnSession(session, reframed);
  assert.equal(await evaluate(`${active}.revision`), "presentation-test");
  const withoutWallpaper = await screenPixel();
  assert.ok(withoutWallpaper[0] > fullPixel[0] + 5 && withoutWallpaper[2] > fullPixel[2] + 12,
    JSON.stringify({ fullPixel, withoutWallpaper }));
  assert.match(await evaluate("getComputedStyle(document.body, '::before').backgroundSize"), /contain$/);
  async function surfacePixels() {
    return evaluate(`(() => {
      const context = document.createElement("canvas").getContext("2d");
      return ["root", "composer", "popup", "assistant"].map((id) => {
        context.clearRect(0, 0, 1, 1);
        context.fillStyle = getComputedStyle(document.getElementById(id)).backgroundColor;
        context.fillRect(0, 0, 1, 1);
        return [...context.getImageData(0, 0, 1, 1).data];
      });
    })()`);
  }
  const lightMaterials = await surfacePixels();
  assert.equal(lightMaterials[0][3], 0);
  assert.ok(lightMaterials[1][0] >= 220 && lightMaterials[1][3] >= 130 && lightMaterials[3][3] >= 165);
  assert.equal(lightMaterials[2][3], 255);
  await evaluate("document.documentElement.setAttribute('data-theme','dark')");
  await evaluate("new Promise(resolve => setTimeout(resolve, 100))");
  const darkMaterials = await surfacePixels();
  assert.ok(darkMaterials.every((material) => material[0] <= 65), JSON.stringify(darkMaterials));
  assert.equal(darkMaterials[2][3], 255);
  assert.ok(await evaluate(`(() => {
    const active = ${active};
    active.setStudioEffects({ brightness: 80, contrast: 110, saturation: 150, dim: 0, blur: 2, flip: 1 });
    active.setStudioGlass({ enabled: true, sidebar: true, titlebar: true, blur: 15, gloss: 90 });
    const pane = getComputedStyle(document.querySelector('[data-dream-titlebar-layer]'), '::before');
    const titlebar = document.querySelector('[data-app-shell-titlebar]');
    return getComputedStyle(document.body, '::before').filter.includes('brightness(0.8)')
      && getComputedStyle(document.body, '::before').transform.startsWith('matrix(-1.01')
      && getComputedStyle(document.getElementById('root')).filter === 'none'
      && getComputedStyle(document.getElementById('composer')).backdropFilter.includes('blur(1px)')
      && pane.backdropFilter.includes('blur(15px)') && getComputedStyle(titlebar).backdropFilter === 'none';
  })()`));
  const materials = await evaluate(`(() => {
    const state = ${active};
    const style = (id, pseudo) => getComputedStyle(id === 'glass'
      ? document.querySelector('[data-dream-titlebar-layer]') : document.getElementById(id), pseudo);
    const global = { enabled: true, sidebar: true, titlebar: true, blur: 15, gloss: 90 };
    const areas = ['sidebar','menu','titlebar','composer','assistant','user'];
    const regions = Object.fromEntries(areas.map((area,i) => [area, {
      enabled: true, blur: 3 + i, gloss: 20 + i * 10, transparency: 15 + i * 10,
    }]));
    if (!state.setStudioGlass({ ...global, regions })) return { failed: 'rejected' };
    const read = () => [getComputedStyle(document.querySelector('aside.app-shell-left-panel')),
      style('glass','::after'), style('glass','::before'), style('composer'), style('assistant'), style('user')]
      .map(x => [x.backdropFilter, x.backgroundColor, x.boxShadow]);
    const initial = read();
    const invalid = state.setStudioGlass({ ...global, regions: { user: { gloss: 101 } } });
    const remained = read();
    state.setStudioGlass({ ...global, regions: { ...regions, composer: { ...regions.composer, blur: 22 } } });
    const changed = read();
    const partial = { gloss: 52, transparency: 37 };
    state.setStudioGlass({ ...global, regions: { composer: partial } });
    const inheritedBlur = style('composer').backdropFilter;
    state.setStudioGlass({ ...global, regions: { composer: { ...partial, blur: 0 } } });
    const sharp = style('composer').backdropFilter;
    state.setStudioGlass({ ...global, regions: { ...regions, composer: { enabled: false } } });
    const off = read()[3];
    state.setStudioGlass({ ...global, regions, enabled: false });
    const disabled = [style('glass','::after').content, style('composer').backdropFilter, style('user').backdropFilter];
    state.setStudioGlass(global);
    return { initial, invalid, remained, changed, inheritedBlur, sharp, off, disabled, restored: [style('composer').backdropFilter,
      style('glass','::before').backdropFilter, style('glass','::after').content] };
  })()`);
  assert.equal(materials.invalid, false);
  assert.deepEqual(materials.remained, materials.initial);
  for (let i = 0; i < 6; i++) {
    const [filter, ink, shadow] = materials.initial[i];
    assert.ok(filter.includes(`blur(${3 + i}px)`), JSON.stringify({ i, ...materials }));
    const alpha = Number(ink.match(/(?:\/|,)\s*([0-9.]+)\)$/)?.[1]);
    assert.ok(Math.abs(alpha - (.85 - i * .10)) < .008, JSON.stringify({i,ink}));
    assert.ok(shadow.includes("inset"), shadow);
    if (i !== 3) assert.deepEqual(materials.changed[i], materials.initial[i], "Unrelated panels keep their material");
  }
  assert.ok(materials.changed[3][0].includes("blur(22px)"));
  assert.ok(materials.inheritedBlur.includes("blur(1px)"), "Other composer settings retain the 1 px default");
  assert.equal(materials.sharp, "none", "Explicit zero blur must override the default");
  assert.equal(materials.off[0], "none");
  assert.deepEqual(materials.disabled, ["none", "none", "none"]);
  assert.ok(materials.restored[0].includes("blur(1px)") && materials.restored[1].includes("blur(15px)"),
    "Resetting the composer restores its own blur without changing the title bar");
  assert.equal(materials.restored[2], "none");
  const topJoins = await evaluate(`(() => {
    const state = ${active};
    const base = { enabled: true, sidebar: true, titlebar: true, blur: 12, gloss: 80 };
    const layer = document.querySelector("[data-dream-titlebar-layer]");
    const read = regions => {
      state.setStudioGlass({ ...base, regions });
      const pane = getComputedStyle(layer, "::before"), menu = getComputedStyle(layer, "::after");
      return [pane.clipPath.split("(")[0], pane.backdropFilter, menu.content, menu.boxShadow,
        pane.backgroundColor, menu.backdropFilter];
    };
    const custom = { enabled: true, blur: 7, gloss: 55, transparency: 32 };
    try {
      return [read({}), read({menu:{enabled:true},titlebar:{enabled:true}}),
        read({menu:custom,titlebar:custom}), read({menu:custom}), read({menu:{enabled:false}})];
    } finally { state.setStudioGlass({...base,blur:15,gloss:90}); }
  })()`);
  assert.deepEqual(topJoins[0], topJoins[1], "Enabled-only rows keep one continuous menu surface");
  assert.equal(topJoins[2][0], "polygon");
  assert.match(topJoins[2][1], /blur\(7px\)/);
  assert.equal(topJoins[2][2], "none");
  assert.equal(topJoins[3][0], "inset");
  assert.match(topJoins[3][3], /0px 1px 0px 0px inset/);
  assert.match(topJoins[3][5], /blur\(7px\)/);
  assert.equal(topJoins[4][5], "none");
  const switches = await evaluate(`(async () => {
    const state = ${active};
    const layer = document.querySelector("[data-dream-titlebar-layer]");
    const motion = document.createElement("div");
    motion.id = "codex-skin-studio-scene";
    motion.setAttribute("data-ready", "");
    document.body.append(motion);
    // The structural selector cache is updated after the scene becomes ready.
    for (let attempt = 0; attempt < 40 && !getComputedStyle(layer).getPropertyValue("--ds-chrome-transmission"); attempt++) {
      await new Promise(resolve => setTimeout(resolve, 20));
    }
    const results = [];
    try {
      for (const titlebar of [true, false]) {
        for (const [m,t] of [[true,true],[false,true],[false,false],[true,false],[true,true]]) {
          state.setStudioGlass({ enabled:true, titlebar, sidebar:true, blur:12, gloss:80,
            regions:{ menu:{enabled:m}, titlebar:{enabled:t} } });
          const row = pseudo => {
            const s = getComputedStyle(layer, pseudo);
            const ctx = document.createElement("canvas").getContext("2d");
            ctx.fillStyle = s.backgroundColor;
            ctx.fillRect(0,0,1,1);
            return [s.backdropFilter,ctx.getImageData(0,0,1,1).data[3]];
          };
          const joined = getComputedStyle(layer, "::after").content === "none";
          results.push([m,t,joined,row(joined ? "::before" : "::after"),row("::before")]);
        }
      }
    } finally {
      motion.remove();
      state.setStudioGlass({enabled:true,titlebar:true,sidebar:true,blur:15,gloss:90});
    }
    return results;
  })()`);
  const lit = switches[0][3];
  assert.match(lit[0], /blur\(12px\)/);
  assert.ok(lit[1] < 255);
  const flat = switches[2][3];
  assert.equal(flat[0], "none");
  assert.ok(flat[1] > 0 && flat[1] < lit[1], JSON.stringify({flat,lit}));
  for (const [m,t,joined,menu,title] of switches) {
    assert.equal(joined, m === t);
    assert.deepEqual(menu, m ? lit : flat, "Only the menu switch changes the menu");
    assert.deepEqual(title, t ? lit : flat, "Only the title switch changes the title");
  }
  const materialPreview = await evaluate(`(() => {
    const state = ${active}, root = document.documentElement;
    const base = { enabled: true, sidebar: true, titlebar: true, blur: 15, gloss: 90 };
    const savedAlpha = root.style.getPropertyValue("--ds-user-surface-alpha");
    const restoreAlpha = savedAlpha ? Math.round(100 - Number(savedAlpha) * 100) : null;
    const applyOpacity = transparency => state.setWallpaperPresentation({
      opacity: state.config.wallpaperReveal, framing: ${JSON.stringify(reframed.theme.wallpaperFraming)}, transparency,
    }, true);
    const read = () => [getComputedStyle(document.querySelector('aside.app-shell-left-panel')),
      getComputedStyle(document.querySelector("[data-dream-titlebar-layer]"), "::before"), getComputedStyle(document.getElementById('composer'))]
      .map(s => [s.backgroundColor, s.backdropFilter, s.boxShadow]);
    const tests = [];
    for (const dark of [false, true]) {
      root.setAttribute("data-theme", dark ? "dark" : "light");
      state.setStudioPlayback({focused:true});
      state.setStudioPlayback({focused:false});
      for (const custom of [false, true]) {
        const regions = custom ? {sidebar: {transparency:32}, composer: {blur:7}, menu: {gloss:10}} : {};
        state.setStudioGlass({ ...base, regions });
        applyOpacity(78);
        const initial = read(), previous = root.style.cssText;
        const accepted = state.previewStudioGlass({ blur: 5, gloss: 20, transparency: 4 });
        const sample = read();
        const stableRoot = previous === root.style.cssText;
        const refused = !state.previewStudioGlass({ blur: -10 }) &&
          !state.previewStudioGlass({ transparency: "0; display:none" }) && !state.previewStudioGlass({gloss:NaN});
        const validAfterRejection = read();
        state.previewStudioGlass(null);
        const restored = read();
        state.setStudioGlass({ ...base, regions, blur: 5, gloss: 20 });
        applyOpacity(4);
        const committed = read();
        state.previewStudioGlass({blur:0});
        const zero = read().map(x => x[1]);
        state.previewStudioGlass(null);
        tests.push({custom,dark,accepted,stableRoot,initial,refused,sample,validAfterRejection,restored,committed,zero});
      }
    }
    state.setStudioGlass({ ...base, enabled:false });
    const blocked = !state.previewStudioGlass({ blur:15 });
    state.setStudioGlass(base);
    applyOpacity(restoreAlpha);
    return { tests, blocked };
  })()`);
  assert.equal(materialPreview.blocked, true);
  for (const row of materialPreview.tests) {
    assert.ok(row.accepted && row.stableRoot && row.refused, JSON.stringify(row));
    assert.notDeepEqual(row.initial, row.sample);
    assert.deepEqual(row.validAfterRejection, row.sample);
    assert.deepEqual(row.initial, row.restored, "Cancelled glass changes leave no temporary paint");
    assert.deepEqual(row.sample, row.committed, "Dark, light and partially overridden surfaces match the final frame");
    assert.equal(row.zero[0], "none");
    assert.equal(row.zero[1], "none");
    assert.ok(row.zero[2].includes(row.custom ? "blur(7px)" : "blur(1px)"),
      "The global preview keeps the explicit or default composer blur");
  }
  await checkGlassReflections({ command, evaluate, display, ordinary, systemDisplay });
  assert.deepEqual(await display.read(), ordinary, "Reflection tests restore the caller's display preferences");
  const runningBadge = await evaluate(`(() => {
    const wrap = document.createElement('div');
    wrap.dataset.codexComposerRoot = "";
    wrap.innerHTML = '<div class="flex justify-center pb-2 select-none">' +
      '<span class="inline-flex rounded-full border bg-surface"><span class="text-persistent"></span>' +
      'Working <span class="text-secondary tabular-nums">30:36</span></span></div>' +
      '<span class="bg-surface rounded-full"></span>';
    document.getElementById('root').appendChild(wrap);
    const badge = wrap.firstElementChild.firstElementChild;
    const editor = document.getElementById("composer");
    const root = document.documentElement, theme = root.getAttribute("data-theme");
    const samples = [];
    try {
      for (const mode of ["light", "dark"]) {
        root.setAttribute("data-theme", mode);
        const sample = () => {
          const style = getComputedStyle(badge);
          return [style.backgroundColor, style.color, style.backdropFilter, style.fontVariantNumeric, style.boxShadow];
        };
        const before = sample();
        badge.lastElementChild.textContent = "30:37";
        const field = getComputedStyle(editor);
        samples.push({ before, after:sample(), field:[field.backgroundColor, field.backdropFilter, field.boxShadow],
          other:getComputedStyle(wrap.lastElementChild).backgroundColor });
      }
    } finally {
      wrap.remove();
      if (theme === null) root.removeAttribute("data-theme"); else root.setAttribute("data-theme", theme);
    }
    return samples;
  })()`);
  for (const row of runningBadge) {
    assert.deepEqual(row.before, row.after, "Elapsed time changes must not repaint a different material");
    assert.deepEqual([row.before[0], row.before[2], row.before[4]], row.field);
    assert.match(row.before[2], /blur\(1px\)/);
    assert.equal(row.before[3], "tabular-nums");
    assert.equal(row.other, "rgba(0, 0, 0, 0)", "Unrelated transparent surfaces are preserved");
  }
  const composerRadii = await evaluate(`(() => {
    const composer = document.getElementById("composer");
    const wrapper = composer.parentElement;
    const readRadius = () => getComputedStyle(composer).borderRadius;
    const home = readRadius();
    composer.style.setProperty("--composer-surface-border-radius", "28px");
    const homeExpanded = readRadius();
    wrapper.classList.add("ComposerSurface");
    composer.style.setProperty("--composer-surface-border-radius", "0px");
    wrapper.style.borderRadius = "9999px";
    const threadCompact = readRadius();
    wrapper.style.borderRadius = "22px";
    const threadExpanded = readRadius();
    wrapper.classList.remove("ComposerSurface");
    wrapper.style.borderRadius = "0px";
    composer.style.setProperty("--composer-surface-border-radius", "22px");
    return {home, homeExpanded, threadCompact, threadExpanded};
  })()`);
  assert.deepEqual(composerRadii, {home:"22px",homeExpanded:"28px",threadCompact:"9999px",threadExpanded:"22px"},
    "The glass follows whichever composer element owns the native radius");
  assert.equal(await evaluate(`(() => {
    const wrapper = document.createElement("div");
    wrapper.className = "ComposerLayoutRoot ComposerSurface";
    wrapper.innerHTML = '<div style="border-radius:3px"><div class="ComposerLayoutBody" style="--composer-surface-border-radius:28px"></div></div>';
    document.querySelector("main").append(wrapper);
    try { return getComputedStyle(wrapper.firstChild.firstChild).borderRadius; }
    finally { wrapper.remove(); }
  })()`), "28px", "A nested composer must keep its own radius beyond the direct child boundary");
  const composerMismatches = await evaluate(`(() => {
    const active = ${active};
    const main = document.querySelector("main");
    const glass = {sidebar: true, titlebar: true, blur: 15, gloss: 90};
    const mismatches = [];
    const states = [
      {name:"home compact", root:0, body:9999, width:650},
      {name:"home multiline", root:0, body:22, width:650},
      {name:"thread compact", root:9999, body:0, width:650},
      {name:"thread multiline", root:22, body:0, width:650},
      {name:"thread with attachment", root:28, body:0, width:470, attachment:true},
      {name:"docked thread", root:22, body:0, width:300, dock:true},
      {name:"document composer", root:8, body:0, width:300},
    ];
    const scales = Array.from({length: 26}, (_, index) => (index + 5) / 10);
    for (const enabled of [true, false]) {
      active.setStudioGlass({ ...glass, enabled });
      for (const zoom of scales) {
        for (const state of states) {
          const panel = document.createElement("div");
          panel.style.zoom = zoom;
          if (state.dock) panel.dataset.appShellTabPanelController = "right";
          const wrapper = document.createElement("div");
          wrapper.className = state.root ? "ComposerLayoutRoot ComposerSurface" : "ComposerLayoutRoot";
          wrapper.style.width = state.width + "px";
          wrapper.style.borderRadius = state.root + "px";
          const body = document.createElement("div");
          body.className = state.root ? "ComposerLayoutBody" : "ComposerLayoutBody ComposerSurface";
          body.style.setProperty("--composer-surface-border-radius", state.body + "px");
          if (state.attachment) {
            const attachment = document.createElement("div");
            attachment.className = "ComposerLayoutAttachments";
            attachment.textContent = "Local test attachment";
            body.append(attachment);
          }
          const editor = document.createElement("textarea");
          editor.style.width = "100%";
          body.append(editor);
          wrapper.append(body);
          panel.append(wrapper);
          main.append(panel);
          const rounded = getComputedStyle(body);
          const outer = getComputedStyle(wrapper);
          if (rounded.borderRadius !== (state.root || state.body) + "px" ||
              outer.backgroundColor !== "rgba(0, 0, 0, 0)" ||
              rounded.backgroundColor === "rgba(0, 0, 0, 0)" ||
              editor.getBoundingClientRect().width <= 0) {
            mismatches.push([state.name, zoom, enabled, rounded.borderRadius, outer.backgroundColor]);
          }
          panel.remove();
        }
      }
    }
    active.setStudioGlass({ ...glass, enabled: true });
    return mismatches;
  })()`);
  assert.deepEqual(composerMismatches, [], "Each composer has one rounded glass surface through state and zoom changes");
  assert.match(await evaluate(`(() => {
    window.dispatchEvent(new Event("resize"));
    return getComputedStyle(document.querySelector("[data-dream-titlebar-layer]"), "::before").backdropFilter;
  })()`), /blur\(15px\)/);
  await evaluate(`(() => {
    window.dispatchEvent(new Event("resize"));
    window.dispatchEvent(new Event("resize"));
  })()`);
  assert.equal(await evaluate("getComputedStyle(document.querySelector('[data-dream-titlebar-layer]'), '::before').backdropFilter"), "none");
  await evaluate("new Promise(resolve => setTimeout(resolve, 220))");
  assert.match(await evaluate("getComputedStyle(document.querySelector('[data-dream-titlebar-layer]'), '::before').backdropFilter"), /blur\(15px\)/);
  assert.deepEqual(await evaluate(`(() => {
    const row = document.getElementById('menu-row');
    const layer = getComputedStyle(document.querySelector('[data-dream-titlebar-layer]'), '::before');
    const backing = document.querySelector('[data-app-shell-surface-backing]');
    return [row.getBoundingClientRect().height, getComputedStyle(row, '::before').content,
      layer.height, layer.pointerEvents, getComputedStyle(backing, '::after').boxShadow];
  })()`), [36, "none", "70px", "none", "none"]);
  const glassLayerInfo = `(() => {
    const frame = document.getElementById('root');
    const layers = frame.querySelectorAll(':scope > [data-dream-titlebar-layer]');
    const layer = layers[0];
    return [layers.length, layer?.getAttribute('aria-hidden'), layer && getComputedStyle(layer).display,
      layer && getComputedStyle(layer, '::before').pointerEvents, getComputedStyle(frame, '::before').clipPath,
      frame.style.getPropertyValue('--ds-titlebar-pane-clip')];
  })()`;
  const decorativeLayer = [1, "true", "contents", "none", "none", ""];
  assert.deepEqual(await evaluate(glassLayerInfo), decorativeLayer, "Only the decorative child owns the glass");
  await evaluate("document.querySelector('[data-dream-titlebar-layer]').remove()");
  await evaluate(`(async () => {
    for (let i = 0; i < 40 && !document.querySelector('[data-dream-titlebar-layer]'); ++i) {
      await new Promise(resolve => setTimeout(resolve, 25));
    }
  })()`);
  assert.deepEqual(await evaluate(glassLayerInfo), decorativeLayer, "Repair a removed layer without duplicates");
  // Check rendered pixels, not just computed styles. A separate menu layer must
  // sit underneath the native buttons even at full opacity.
  await evaluate(`(() => {
    const ink = document.createElement('span');
    ink.id = 'menu-ink';
    ink.style.cssText = 'width:16px;height:16px;flex:none;background:rgb(231,55,11)!important';
    document.getElementById('menu-row').prepend(ink);
    ${active}.setStudioGlass({ enabled: true, sidebar: true, titlebar: true, blur: 0, gloss: 0,
      regions: { menu: { transparency: 0 }, titlebar: { transparency: 60 }, composer: { blur: 8 } } });
  })()`);
  assert.deepEqual(await screenPixel(108, 18), [231, 55, 11, 255],
    "Menu artwork stays in front of the independent glass backing");
  const menuPixel = await screenPixel(745, 32);
  const titlePixel = await screenPixel(745, 52);
  assert.notDeepEqual(menuPixel, titlePixel, "The two rows have independent opacity");
  assert.deepEqual(menuPixel, await screenPixel(745, 43), "Menu fills the inset above the title");
  assert.deepEqual(titlePixel, await screenPixel(745, 44), "Title joins without a line of unpainted wallpaper");
  assert.equal(await evaluate(`(() => {
    for (let i = 0; i < 3; ++i) window.dispatchEvent(new Event("resize"));
    return getComputedStyle(document.getElementById("composer")).backdropFilter;
  })()`), "none", "Resize also suspends a local blur when global blur is zero");
  await evaluate("new Promise(resolve => setTimeout(resolve, 220))");
  assert.match(await evaluate("getComputedStyle(document.getElementById('composer')).backdropFilter"), /blur\(8px\)/);
  await evaluate(`document.getElementById("menu-ink").remove();
    ${active}.setStudioGlass({ enabled: true, sidebar: true, titlebar: true, blur: 15, gloss: 90 })`);
  const coveredSeam = await screenPixel(745, 40);
  assert.deepEqual(coveredSeam, await screenPixel(745, 32));
  assert.deepEqual(coveredSeam, await screenPixel(291, 56));
  assert.deepEqual(coveredSeam, await screenPixel(758, 56));
  assert.notDeepEqual(coveredSeam, await screenPixel(288, 56));
  await evaluate("document.querySelector('[data-app-shell-titlebar]').style.left = '320px'");
  await evaluate("new Promise(resolve => setTimeout(resolve, 70))");
  assert.notDeepEqual(coveredSeam, await screenPixel(291, 56));
  assert.deepEqual(coveredSeam, await screenPixel(321, 56));
  await evaluate("document.querySelector('[data-app-shell-titlebar]').style.left = '290px'");
  await evaluate(`(() => {
    const frame = document.getElementById('root');
    frame.setAttribute('data-app-shell-sidebar-open', 'true');
    frame.setAttribute('data-app-shell-responsive-sidebar', 'false');
    frame.setAttribute('data-app-shell-docking-peek', 'false');
    const sidebar = document.createElement('aside');
    sidebar.className = 'app-shell-left-panel';
    sidebar.id = 'docked-sidebar';
    sidebar.style.cssText = 'position:absolute;inset:0 auto auto 0;width:290px;height:100px;box-sizing:border-box;margin-top:8px';
    const content = document.createElement('span');
    content.style.cssText = 'position:absolute;inset:0';
    sidebar.append(content);
    const wrapper = document.createElement('div');
    wrapper.style.display = 'contents';
    wrapper.append(sidebar);
    frame.querySelector('[data-app-shell-workspace-row]').prepend(wrapper);
  })()`);
  const sidebarTop = `(() => {
    const panel = document.getElementById('docked-sidebar');
    return [panel.getBoundingClientRect().top, panel.firstElementChild.getBoundingClientRect().top];
  })()`;
  const [originalSidebarTop, sidebarContentTop] = await evaluate(sidebarTop);
  // Compare effective tint, blur and edge highlight, including dormant overrides.
  const compareChrome = (state, panel, layer) => {
    const context = document.createElement("canvas").getContext("2d");
    const read = (node, pseudo) => {
      const css = getComputedStyle(node, pseudo);
      context.clearRect(0,0,1,1);
      context.fillStyle = css.backgroundColor;
      context.fillRect(0,0,1,1);
      const color = [...context.getImageData(0,0,1,1).data];
      const highlight = css.boxShadow.match(/rgba?\([^)]+\)/)?.[0] ?? "none";
      return [color, css.backdropFilter, highlight === "rgba(255, 255, 255, 0)" ? "none" : highlight];
    };
    const sample = () => {
      const joined = getComputedStyle(layer, "::after").content === "none";
      return [read(panel), read(layer, joined ? "::before" : "::after"), read(layer,"::before")];
    };
    const failed = [];
    let count = 0;
    const check = (label, actual, expected) => {
      count++;
      if (JSON.stringify(actual) !== JSON.stringify(expected) && failed.length < 4) failed.push({label,actual,expected});
    };
    const names = ["sidebar","menu","titlebar"];
    const base = {enabled:true, sidebar:true, titlebar:true, blur:12, gloss:80};
    const use = prefs => {
      if (!state.setStudioGlass(prefs)) throw Error("Invalid glass test");
      return sample();
    };
    const off = use({...base, enabled:false})[0];
    const on = use(base)[0];
    for(const enabled of [true,false]){
      const inherited = {...base,sidebar:enabled,titlebar:enabled};
      const rows = use(inherited);
      check("inherited",rows,names.map(()=> enabled ? on : off));
      for(let mask=0;mask<8;mask++){
        const regions = Object.fromEntries(names.map((k,i) => [k,mask & (1<<i) ? {enabled:true} :
          {enabled:false,blur:24,gloss:100,transparency:91}]));
        const current = use({...inherited,regions});
        check("overrides "+mask,current,names.map(k=>regions[k].enabled ? on : off));
        check("master off "+mask,use({...inherited,regions,enabled:false}),[off,off,off]);
      }
    }
    for(const blur of [0,12,15,24]){
      const prefs = {...base,blur,gloss:blur ? 55 : 0};
      const paints = use(prefs);
      check("global "+blur, paints,[paints[0],paints[0],paints[0]]);
      const region = {enabled:true, blur, gloss:prefs.gloss};
      const regions = Object.fromEntries(names.map(k=>[k,region]));
      check("explicit "+blur,use({...base,regions}),paints);
      for(const key of names) {
        const updated=use({...base,regions:{[key]:region}});
        check("only "+key+" "+blur,updated,names.map(k=> k===key ? paints[0] : on));
      }
    }
    const custom={enabled:true,blur:22,gloss:70,transparency:39};
    const all=use({...base,regions:Object.fromEntries(names.map(k=>[k,custom]))});
    check("custom",all,[all[0],all[0],all[0]]);
    for (const key of names) {
      const separate=use({...base,regions:{[key]:custom}});
      check("opacity "+key,separate,names.map(k=>k===key ? all[0] : on));
    }
    return {count,failed,off,on,custom:all[0]};
  };
  const chromeChecks = await evaluate(`(async () => {
    const state = ${active};
    const layer = document.querySelector("[data-dream-titlebar-layer]");
    const panel = document.getElementById("docked-sidebar");
    const scene = document.createElement("canvas");
    scene.id = "codex-skin-studio-scene";
    scene.dataset.ready = "";
    const html = document.documentElement;
    const original = html.getAttribute("data-theme");
    const checks = [];
    try {
      for (const live of [false,true]) {
        if (live) document.body.append(scene);
        for (const shell of ["light","dark"]) {
          html.setAttribute("data-theme",shell);
          for (let i=0; i<50; i++) {
            if (Boolean(getComputedStyle(layer).getPropertyValue("--ds-chrome-transmission")) === live &&
                html.getAttribute("data-dream-shell") === shell) break;
            await new Promise(resolve => setTimeout(resolve,20));
          }
          if (Boolean(getComputedStyle(layer).getPropertyValue("--ds-chrome-transmission")) !== live ||
              html.getAttribute("data-dream-shell") !== shell) throw Error("Chrome fixture did not settle");
          checks.push((${compareChrome})(state,panel,layer));
        }
      }
    } finally {
      scene.remove();
      html.setAttribute("data-theme",original);
      state.setStudioGlass({enabled:true,sidebar:true,titlebar:true,blur:15,gloss:90});
    }
    return checks;
  })()`);
  for (const check of chromeChecks) {
    assert.deepEqual(check.failed, []);
    assert.equal(check.off[1], "none");
    assert.equal(check.off[2], "none");
    assert.equal(check.on[1], "blur(12px) saturate(1.12)");
    assert.equal(check.on[2], "rgba(255, 255, 255, 0.16)");
    assert.equal(check.custom[0][3], 156);
  }
  console.log("Chrome material comparisons", chromeChecks.reduce((sum, x) => sum + x.count, 0));
  await evaluate("new Promise(resolve => setTimeout(resolve, 240))");
  for (const enabled of [true, false]) {
    await evaluate(`${active}.setStudioGlass({enabled:true,sidebar:true,titlebar:true,blur:12,gloss:80,
      regions:{sidebar:{enabled:${enabled}},menu:{enabled:${enabled}},titlebar:{enabled:${enabled}}}})`);
    const menuColor = await screenPixel(480, 22);
    assert.deepEqual(await screenPixel(480, 56), menuColor, "Titlebar and menu have the same fill");
    assert.deepEqual(await screenPixel(130, 56), menuColor, "Sidebar matches both rows on a uniform backdrop");
  }
  // Reproduce the real transparent border and both clipping ancestors. A
  // screenshot with no fade at all must not pass this alignment check.
  await evaluate(`(() => {
    const page = document.createElement("div");
    page.id = "join-probe";
    page.setAttribute("data-app-shell-active-page", "true");
    page.style.cssText = "position:absolute;top:34px;left:290px;width:140px;height:40px;z-index:80;background:white";
    page.innerHTML = '<style>#join-probe .border-l-hairline{border-left:.5px solid;--app-shell-main-content-border-width:.5px}</style>' +
      '<main data-app-shell-main-surface class="border-l-hairline" style="border-left-color: transparent">' +
      '<div style="overflow:hidden"><div data-app-shell-main-pane data-app-shell-workspace-layout="split" style="position:relative;overflow:hidden;height:40px">' +
      '<div data-app-shell-fade="true" class="pointer-events-none absolute inset-x-0 top-0 z-20 bg-[image:var(--app-shell-content-fade)]" ' +
      'style="position:absolute;inset:0;background-image:linear-gradient(#000,transparent)"></div></div></div></main>';
    document.querySelector("[data-app-shell-workspace-row]").append(page);
  })()`);
  try {
    for (const enabled of [true, false]) {
      const base = { enabled, sidebar:true, titlebar:true, blur:12, gloss:80 };
      const apply = topFade => evaluate(`${active}.setStudioGlass(${JSON.stringify({ ...base, topFade })})`);
      // The shared local frame now hosts the surface without an active-page flag.
      for (const shared of [false, true]) {
        await evaluate(`(() => {
          const page = document.getElementById("join-probe");
          if (${shared}) {
            page.removeAttribute("data-app-shell-active-page");
            page.setAttribute("data-app-shell-page-surface", "true");
          } else {
            page.removeAttribute("data-app-shell-page-surface");
            page.setAttribute("data-app-shell-active-page", "true");
          }
        })()`);
        for (const topFade of [undefined, false, true]) {
          assert.equal(await apply(topFade), true);
          const left = await screenPixel(290, 74);
          assert.deepEqual(left, await screenPixel(291, 74),
            `Gradient reaches the first column without a slit (shared=${shared})`);
          assert.equal(left[0] < (await screenPixel(290, 100))[0], topFade !== false,
            "The native gradient remains visible by default, independently of glass");
          assert.equal(await evaluate(`getComputedStyle(document.querySelector("#join-probe main"))
            .getPropertyValue("--app-shell-main-content-border-width").trim()`), "0px");
        }
      }
      assert.equal(await apply("false"), false);
      await apply(false);
    }
    assert.deepEqual(await evaluate(`(() => {
      const page = document.getElementById("join-probe");
      const fade = page.querySelector("[data-app-shell-fade]");
      const empty = getComputedStyle(fade).backgroundImage;
      fade.append(document.createElement("span"));
      const main = page.querySelector("main");
      page.setAttribute("data-app-shell-active-page", "false");
      const inactive = getComputedStyle(main).borderLeftWidth;
      page.setAttribute("data-app-shell-active-page", "true");
      main.style.borderLeftColor = "red";
      return [empty, getComputedStyle(fade).backgroundImage.startsWith("linear-gradient"),
        inactive, getComputedStyle(main).borderLeftWidth];
    })()`), ["none", true, "1px", "1px"], "Keep nonempty routes, inactive pages and visible dividers intact");
  } finally {
    await evaluate('document.getElementById("join-probe").remove()');
  }
  await evaluate(`${active}.setStudioGlass({enabled:true,sidebar:true,titlebar:true,blur:15,gloss:90})`);
  // Check both sides of the first physical sidebar row. With zero blur,
  // rounding the menu outwards at 110% used to double-paint this pixel.
  const oldZoom = await evaluate("document.getElementById('root').style.zoom");
  try {
    for (const zoom of [1, 1.1, 1.2]) {
      for (const enabled of [true,false]) {
        const seam = await evaluate(`(async () => {
          document.getElementById("root").style.zoom = ${zoom};
          ${active}.setStudioGlass({enabled:true,sidebar:${enabled},titlebar:${enabled},blur:0,gloss:0});
          await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
          return Math.round(document.getElementById("docked-sidebar").getBoundingClientRect().top);
        })()`);
        const tint = await screenPixel(48, seam - 4);
        for (const y of [seam - 1, seam, seam + 2]) {
          assert.deepEqual(await screenPixel(48, y), tint, `One tint at zoom ${zoom}, glass ${enabled}, row ${y}`);
        }
      }
    }
  } finally {
    await evaluate(`document.getElementById("root").style.zoom = ${JSON.stringify(oldZoom)};
      ${active}.setStudioGlass({enabled:true,sidebar:true,titlebar:true,blur:15,gloss:90})`);
    await evaluate("new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
  }
  // The native separator is a child of the sidebar. Its active half extends
  // into the next sibling, so checking the separator's bounds alone misses a
  // backdrop-filter stacking context that swallows every pointer event.
  const resizeTargets = await evaluate(`(() => {
    const state = ${active};
    const base = { enabled: true, sidebar: true, titlebar: true, blur: 15, gloss: 90 };
    const row = document.createElement("div");
    row.setAttribute("data-app-shell-workspace-row", "");
    row.style.cssText = "position:fixed;left:0;top:80px;width:220px;height:100px;display:flex;isolation:isolate;z-index:1000";
    row.innerHTML = '<aside class="app-shell-left-panel" style="position:relative;width:90px">' +
      '<div role="separator" aria-orientation="vertical" style="position:absolute;inset:0 -8px 0 auto;width:16px;z-index:20;pointer-events:none">' +
      '<span style="position:absolute;inset:0 0 0 50%;pointer-events:auto"></span></div></aside>' +
      '<main style="position:relative;flex:1;isolation:isolate"></main>';
    document.getElementById("root").append(row);
    const [panel, main] = row.children;
    const handle = panel.firstElementChild;
    const failures = [];
    try {
      for (const glass of [base, { ...base, titlebar: false },
        { ...base, sidebar: false, regions: { sidebar: { enabled: true, blur: 9 } } },
        { ...base, enabled: false }]) {
        state.setStudioGlass(glass);
        for (const zoom of [.5, 1, 1.1, 1.2, 1.5, 2, 3]) {
          row.style.zoom = zoom;
          for (const width of [90, 121.5, 74]) {
            panel.style.width = width + "px";
            const rect = panel.getBoundingClientRect();
            const hit = dx => document.elementFromPoint(rect.right + dx * zoom, rect.top + rect.height / 2);
            if (![1, 4, 6].every(dx => handle.contains(hit(dx))) ||
                !panel.contains(hit(-4)) || !main.contains(hit(11))) {
              failures.push([glass, zoom, width]);
            }
          }
        }
      }
      return failures;
    } finally {
      row.remove();
      state.setStudioGlass(base);
    }
  })()`);
  assert.deepEqual(resizeTargets, [], "Glass must preserve native resize and adjacent click targets");
  // Count affected elements, not wall-clock time. A class attribute above
  // another [class] selector can force a rematch of every project and chat
  // when the native separator changes its cursor on press and release.
  const cursorEvents = [];
  let traceComplete;
  const traced = new Promise(resolve => { traceComplete = resolve; });
  const collectCursorTrace = event => {
    const message = JSON.parse(event.data);
    if (message.method === "Tracing.tracingComplete") traceComplete();
    if (message.method !== "Tracing.dataCollected") return;
    for (const e of message.params.value) {
      if (e.name === "UpdateLayoutTree" || e.name === "sidebar-cursor-start" || e.name === "sidebar-cursor-end") {
        cursorEvents.push(e);
      }
    }
  };
  socket.addEventListener("message", collectCursorTrace);
  try {
    await command("Tracing.start", { categories: "devtools.timeline,blink.user_timing", transferMode: "ReportEvents" });
    let cursors;
    try {
      cursors = await evaluate(`(() => {
        const panel = document.getElementById("docked-sidebar");
        const rows = document.createElement("div");
        rows.className = "flex min-w-0 flex-1 overflow-hidden";
        rows.innerHTML = '<div class="project"><span class="label">Entry</span><button style="cursor:pointer">Open</button></div>'.repeat(320);
        const handle = document.createElement("div");
        handle.setAttribute("role", "separator");
        const sheet = document.createElement("style");
        sheet.textContent = "#docked-sidebar.cursor-col-resize {cursor:col-resize}";
        panel.append(sheet, rows, handle);
        try {
          void panel.offsetWidth;
          performance.mark("sidebar-cursor-start");
          panel.classList.add("cursor-col-resize");
          const read = node => getComputedStyle(node).cursor;
          const actual = [read(handle), read(rows.firstElementChild), read(rows.querySelector("button"))];
          panel.classList.remove("cursor-col-resize");
          void panel.offsetWidth;
          performance.mark("sidebar-cursor-end");
          return actual;
        } finally {
          panel.classList.remove("cursor-col-resize");
          sheet.remove(); rows.remove(); handle.remove();
        }
      })()`);
    } finally {
      await command("Tracing.end");
    }
    let deadline;
    try {
      await Promise.race([traced, new Promise((_, reject) => {
        deadline = setTimeout(() => reject(new Error("Sidebar cursor trace timeout")), 8000);
      })]);
    } finally {
      clearTimeout(deadline);
    }
    const start = cursorEvents.find(e => e.name === "sidebar-cursor-start");
    const end = cursorEvents.find(e => e.name === "sidebar-cursor-end");
    assert.ok(start && end && end.ts >= start.ts, "Both edges of the native resize gesture were traced");
    const counts = cursorEvents.filter(e => e.name === "UpdateLayoutTree" && e.tid === start.tid &&
      e.ts >= start.ts && e.ts <= end.ts).map(e => e.args.elementCount).filter(Number.isFinite);
    assert.ok(counts.length >= 2 && Math.max(...counts) < 32,
      "Press and release must avoid restyling 320 list rows: " + JSON.stringify(counts));
    assert.deepEqual(cursors, ["col-resize", "auto", "pointer"]);
    console.log("Sidebar press and release recalculated element counts", counts);
  } finally {
    socket.removeEventListener("message", collectCursorTrace);
  }
  // Drag through fractional widths in both directions. Read each frame
  // before the next move, without a resize event or a settling delay.
  const dragSeams = await evaluate(`(async () => {
    const frame = document.getElementById("root");
    const panel = document.getElementById("docked-sidebar");
    const title = document.querySelector("[data-app-shell-titlebar]");
    const layer = frame.querySelector(':scope > [data-dream-titlebar-layer]');
    const original = [frame, panel, title].map(el => el.style.cssText);
    const failures = [];
    const nextFrame = () => new Promise(resolve => requestAnimationFrame(resolve));
    try {
      frame.style.width = "600px";
      await nextFrame();
      for (const zoom of [1, 1.1, 1.2, 1.5, .8]) {
        frame.style.zoom = zoom;
        for (const width of [290.25, 296.75, 307.5, 320, 301.75, 277.25, 290]) {
          panel.style.width = title.style.left = width + "px";
          await nextFrame();
          const pane = getComputedStyle(layer, "::before");
          const edge = [...pane.clipPath.matchAll(/(-?[\\d.]+)px 100%/g)].at(-1);
          const right = panel.getBoundingClientRect().right;
          const left = frame.getBoundingClientRect().left + Number(edge?.[1]) * frame.currentCSSZoom;
          if (layer.parentElement !== frame || frame.style.getPropertyValue("--ds-titlebar-pane-clip") ||
              !edge || Math.round(left * devicePixelRatio) !== Math.round(right * devicePixelRatio) ||
              !pane.backdropFilter.includes("blur") || !getComputedStyle(panel).backdropFilter.includes("blur")) {
            failures.push({ zoom, width, left, right });
          }
        }
      }
    } finally {
      [frame, panel, title].forEach((el, i) => el.style.cssText = original[i]);
      await nextFrame();
    }
    return failures;
  })()`);
  assert.deepEqual(dragSeams, [], "Top glass must meet the moving sidebar on the same device pixel");
  // Sample at one height so the blurred menu contribution is constant.
  // A snapped join retains the same single highlight at fractional widths.
  const edgePixel = await screenPixel(289, 56);
  const resizePair = width => evaluate(`(async () => {
    document.getElementById("docked-sidebar").style.width =
      document.querySelector("[data-app-shell-titlebar]").style.left = ${width} + "px";
    await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
  })()`);
  try {
    for (const width of [296.75, 277.25]) {
      await resizePair(width);
      const x = Math.round(width);
      assert.deepEqual(await screenPixel(x - 1, 56), edgePixel, "No doubled glass at the sidebar edge");
      assert.deepEqual(await screenPixel(x, 56), coveredSeam, "No visible wallpaper gap at the header edge");
    }
  } finally {
    await resizePair(290);
  }
  const busyResize = await evaluate(`(async () => {
    const state = ${active};
    const panel = document.getElementById("docked-sidebar");
    const title = document.querySelector("[data-app-shell-titlebar]");
    const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
    // Let the new sidebar mount before simulating streaming DOM changes.
    await delay(200);
    const start = state.metrics.partPasses;
    const card = document.createElement("div");
    card.className = "rounded-2xl";
    card.hidden = true;
    document.getElementById("quota-card").after(card);
    try {
      for (let step = 0; step < 12; step++) {
        panel.style.width = title.style.left = 290 + Math.min(step + 1, 11 - step) * 3 + "px";
        card.innerHTML = '<div class="@container/settings-row"><progress value="' + step + '" max="12"></progress></div>';
        await delay(16);
      }
      const during = state.metrics.partPasses - start;
      await delay(200);
      return [during, state.metrics.partPasses - start,
        !!getComputedStyle(card).getPropertyValue("--ds-quota-track")];
    } finally {
      panel.style.width = title.style.left = "290px";
      card.remove();
    }
  })()`);
  assert.deepEqual(busyResize, [0, 1, true], "Merge pending content scans during a drag and cover the new content on release");
  const scrollGlass = await evaluate(`(async () => {
    const sidebar = document.getElementById("docked-sidebar");
    const thread = document.getElementById("scroll");
    const start = thread.scrollTop;
    thread.classList.add("thread-scroll-container");
    const frames = new Set();
    try {
      for (let i = 0; i < 24; i++) {
        thread.scrollTop = 20 + Math.abs(12 - i) * 15;
        await new Promise(resolve => requestAnimationFrame(resolve));
        const pane = getComputedStyle(document.querySelector("[data-dream-titlebar-layer]"), "::before");
        const side = getComputedStyle(sidebar);
        frames.add([pane.clipPath, pane.backdropFilter, side.backdropFilter,
          side.backgroundColor, pane.backgroundColor].join("|"));
      }
      return [frames.size, getComputedStyle(sidebar).willChange,
        getComputedStyle(document.querySelector("[data-dream-titlebar-layer]"), "::before").willChange,
        getComputedStyle(thread).willChange, getComputedStyle(document.body, "::before").willChange];
    } finally {
      thread.scrollTop = start;
      thread.classList.remove("thread-scroll-container");
    }
  })()`);
  assert.deepEqual(scrollGlass, [1, "backdrop-filter", "backdrop-filter", "scroll-position", "transform"]);
  const motionGlass = await evaluate(`(async () => {
    const canvas = document.createElement('canvas');
    canvas.id = 'codex-skin-studio-scene';
    const alpha = () => [getComputedStyle(document.getElementById('docked-sidebar')),
      getComputedStyle(document.querySelector('[data-dream-titlebar-layer]'), '::before')].map(style => {
        const ctx = document.createElement('canvas').getContext('2d');
        ctx.fillStyle = style.backgroundColor;
        ctx.fillRect(0, 0, 1, 1);
        return ctx.getImageData(0, 0, 1, 1).data[3];
      });
    const before = alpha();
    document.body.append(canvas);
    try {
      // The worker publishes its first frame after the canvas insertion pass.
      await new Promise(resolve => setTimeout(resolve, 220));
      const pending = alpha();
      canvas.dataset.ready = '';
      await new Promise(resolve => setTimeout(resolve, 180));
      return [before, pending, alpha()];
    } finally { canvas.remove(); }
  })()`);
  assert.deepEqual(motionGlass[0], motionGlass[1]);
  motionGlass[2].forEach((alpha, i) => assert.ok(
    Math.abs(255 - alpha - .35 * (255 - motionGlass[0][i])) < 2, JSON.stringify(motionGlass)));
  const nativeHeader = "document.querySelector('[data-app-shell-titlebar]')";
  const featureHeader = await evaluate(`(() => {
    const header = ${nativeHeader};
    const original = header.style.cssText;
    Object.assign(header.style, { top: "0px", height: "8px", boxShadow: "inset 0 -1px red" });
    return original;
  })()`);
  await evaluate("new Promise(resolve => setTimeout(resolve, 110))");
  assert.deepEqual(await screenPixel(48, 40), await screenPixel(745, 32),
    "The short feature header and menu cover the inset above the sidebar together");
  assert.equal(await evaluate(`getComputedStyle(${nativeHeader}).boxShadow`), "none");
  await evaluate(`${nativeHeader}.style.cssText = ${JSON.stringify(featureHeader)}`);
  await evaluate(`${active}.setStudioGlass({ enabled: true, sidebar: true, titlebar: false, blur: 15, gloss: 90 })`);
  assert.deepEqual(await evaluate(sidebarTop), [originalSidebarTop - 8, sidebarContentTop]);
  await evaluate("document.getElementById('root').setAttribute('data-app-shell-sidebar-open','false')");
  assert.deepEqual(await evaluate(sidebarTop), [originalSidebarTop - 8, sidebarContentTop]);
  await evaluate(`document.querySelector('#docked-sidebar > span').innerHTML = '<div data-sidebar-navigation-root><div data-slate-sidebar-content></div></div>'`);
  await evaluate("new Promise(resolve => setTimeout(resolve, 110))");
  assert.deepEqual(await evaluate(`(() => {
    const panel = document.querySelector('[data-slate-sidebar-content]');
    const css = getComputedStyle(panel);
    const canvas = document.createElement('canvas').getContext('2d');
    canvas.fillStyle = css.backgroundColor;
    canvas.fillRect(0, 0, 1, 1);
    return [getComputedStyle(document.getElementById('docked-sidebar')).backdropFilter,
      css.backdropFilter, canvas.getImageData(0, 0, 1, 1).data[3] >= 234];
  })()`), ["none", "blur(18px) saturate(1.12)", true]);
  const floatingReading = await evaluate(`(() => {
    const fixture = document.createElement("div");
    fixture.innerHTML = '<div data-placement="right" data-anchor-positioning class="bg-surface-elevated-secondary [--native-hover-card-width:21rem]" style="border-radius:12px"></div>' +
      '<div data-placement="right" data-anchor-positioning class="bg-surface-elevated-secondary" style="position-anchor:--chat-preview-fixture;border-radius:12px"><span>会话标题</span></div>' +
      '<div data-placement="right" data-anchor-positioning class="bg-surface-elevated-secondary" style="position-anchor:--unrelated-fixture"></div>' +
      '<div data-pip-obstacle="quick-chat" data-state="open" role="region" style="border-radius:22px"><div data-floating-chat-surface></div></div>';
    document.body.append(fixture);
    const ctx = document.createElement("canvas").getContext("2d");
    const swatches = [...fixture.children].map(el => {
      const css = getComputedStyle(el);
      ctx.clearRect(0, 0, 1, 1);
      ctx.fillStyle = css.backgroundColor;
      ctx.fillRect(0, 0, 1, 1);
      return { radius: css.borderRadius, blurred: css.backdropFilter.includes("blur"), alpha: ctx.getImageData(0, 0, 1, 1).data[3] };
    });
    fixture.remove();
    return swatches;
  })()`);
  const [projectPreview, chatPreview, unrelatedAnchor, quickChat] = floatingReading;
  for (const [surface, radius] of [[projectPreview, "12px"], [chatPreview, "12px"], [quickChat, "22px"]]) {
    assert.equal(surface.radius, radius);
    assert.ok(surface.blurred && surface.alpha >= 239, JSON.stringify(surface));
  }
  assert.deepEqual(unrelatedAnchor, { radius: "0px", blurred: false, alpha: 0 });
  await evaluate("document.getElementById('root').setAttribute('data-app-shell-responsive-sidebar','true')");
  assert.deepEqual(await evaluate(sidebarTop), [originalSidebarTop, sidebarContentTop]);
  await evaluate("document.getElementById('docked-sidebar').remove()");
  assert.equal(await evaluate("getComputedStyle(document.querySelector('[data-dream-titlebar-layer]'), '::before').backdropFilter"), "none");
  const flatHeader = await screenPixel(745, 56);
  assert.deepEqual(flatHeader, await screenPixel(758, 56));
  assert.deepEqual(flatHeader, await screenPixel(758, 40));
  assert.deepEqual(flatHeader, await screenPixel(758, 32), "Flat menu and titlebar retain one tint");
  assert.equal(await evaluate("getComputedStyle(document.querySelector('[data-app-shell-surface-backing]'), '::after').boxShadow"), "none");
  await evaluate(`${active}.setStudioGlass({ enabled: true, sidebar: true, titlebar: true, blur: 15, gloss: 90 })`);
  const contrastOf = (checks, wallpaper) => {
    const ctx = document.createElement("canvas").getContext("2d");
    const pixel = (value) => {
      ctx.clearRect(0, 0, 1, 1);
      ctx.fillStyle = value;
      ctx.fillRect(0, 0, 1, 1);
      return [...ctx.getImageData(0, 0, 1, 1).data];
    };
    const luminance = (rgb) => rgb.slice(0, 3).reduce((total, channel, i) => {
      const c = channel / 255;
      return total + [.2126, .7152, .0722][i] * (c <= .04045 ? c / 12.92 : ((c + .055) / 1.055) ** 2.4);
    }, 0);
    return checks.map(([foreground, background, pseudo, backingPseudo]) => {
      const ink = luminance(pixel(getComputedStyle(document.querySelector(foreground), pseudo).color));
      // A translucent table is layered over the answer, not directly over
      // the wallpaper. Composite the actual cell, scroller and reply paints.
      let paper;
      if (Array.isArray(background)) {
        ctx.clearRect(0, 0, 1, 1);
        for (const selector of background) {
          ctx.fillStyle = getComputedStyle(document.querySelector(selector)).backgroundColor;
          ctx.fillRect(0, 0, 1, 1);
        }
        paper = [...ctx.getImageData(0, 0, 1, 1).data];
      } else {
        paper = pixel(getComputedStyle(document.querySelector(background), backingPseudo).backgroundColor);
      }
      const alpha = paper[3] / 255;
      const surface = luminance(paper.slice(0, 3).map((c) => c * alpha + wallpaper * (1 - alpha)));
      return (Math.max(ink, surface) + .05) / (Math.min(ink, surface) + .05);
    });
  };
  const checks = [["#assistant p", "#assistant"], ["#assistant a", "#assistant"],
    ["#user", "#user"], [".nav-label", "aside"], ["aside button", "aside"], ["#draft", "#composer"]];
  const messagingFixture = `
    <section id="messaging-fixture" class="messaging-root messaging-embedded">
      <article class="message-row" data-message-id="assistant" data-dot-message>
        <div id="pet-reply" class="message-bubble" style="background-color:rgb(180 180 180 / .05);color:white">
          <div class="message-text"><div data-markdown-text-style="assistant-message" data-markdown-text-tone="inherit" style="color:white">
            <p>Reply over mixed wallpaper</p><pre style="color:#222;background:#fff">Sample code</pre>
          </div></div>
        </div>
      </article>
      <article class="message-row grouped-next" data-message-id="request" data-dot-message>
        <div class="message-surface"><div class="message-content-presentation">
          <div id="dot-question" data-dot-request-card="true" style="background:rgba(255,255,255,.05);padding:10px;border-radius:18px">
            <p data-markdown-text-tone="inherit" style="color:white">Choose a source for the report</p>
            <div role="group">
              <button data-dot-request-action data-option-picker-choice aria-pressed="true" disabled>Selected ✓</button>
              <button data-dot-request-action data-option-picker-choice aria-pressed="false" disabled>Other answer</button>
            </div>
          </div>
        </div></div>
        <style>[data-dot-request-card] button:disabled[aria-pressed="false"] {opacity:.4}</style>
      </article>
      <article class="message-row self" data-message-id="user">
        <div id="pet-user" class="message-bubble" style="background:#7c9cc3;color:white">
          <div class="message-text"><div data-markdown-text-tone="inherit" style="color:white">User message</div></div>
        </div>
      </article>
      <div class="timestamp-divider"><time id="pet-time">19:29</time></div>
    </section>`;
  await evaluate(`document.body.insertAdjacentHTML("beforeend", ${JSON.stringify(messagingFixture)})`);
  const messagingChecks = [["#pet-reply p", "#pet-reply"], ["#pet-reply pre", "#pet-reply pre"],
    ["#dot-question p", "#dot-question"],
    ...["true", "false"].map(value => {
      const row = '#dot-question button[aria-pressed="' + value + '"]';
      return [row, ["#dot-question", row]];
    }),
    ["#pet-user [data-markdown-text-tone]", "#pet-user"], ["#pet-time", "#pet-time"]];
  const processFixture = `
    <div data-above-composer-portal>
      <div id="process-rail" data-in-progress-fixed-content data-occupies-composer-rail>
        <div style="width:fit-content;max-width:100%;overflow:hidden;border-radius:20px">
          <div class="flex w-max rounded-3xl border bg-surface-elevated-secondary text-default" id="process-pill">
            <div id="process-time" class="whitespace-nowrap select-none">处理中 · 24 秒</div>
          </div>
        </div>
      </div>
    </div>
    <div id="process-fixture" data-turn-transcript>
      <div id="process-window" data-turn-activity-window data-open="true">
        <section id="process-history" data-history-section data-open="true">
          <div data-transcript-key="draft"><p id="process-comment">查看现有实现</p></div>
          <div data-local-conversation-item-target-ids><code id="process-command">node --check</code></div>
          <div id="process-history-note" data-message-author-role="assistant">已核对结果</div>
        </section>
      </div>
      <section id="process-tail" data-history-section data-open="true">准备验证</section>
      <div id="process-bridge" data-open="true">
        <div style="height:16px"></div>
        <div data-transcript-key="message-call-test"><div data-history-message-id>
          <div data-completed-response-item><div id="bridge-copy" data-markdown-text-style="assistant-message">进度说明<br>第二行</div></div>
        </div></div>
      </div>
      <div id="process-next" data-turn-activity-window data-open="true">下一条命令</div>
      <div id="sent-region" data-open="true"><div data-transcript-key="message-user"><div data-conversation-bubble>用户消息</div></div></div>
      <div id="process-live" data-live-response-surface>
        <div class="group/activity-header"><span id="process-status" data-shimmer-visibility-root style="color:transparent">正在检查</span></div>
      </div>
      <div id="process-standalone" class="group/activity-header">运行了命令</div>
      <div id="process-reply" data-local-conversation-final-assistant>
        <div id="process-reply-text">检查已完成</div>
        <div style="display:flex;flex-direction:column;width:100%">
          <div id="change-card" style="overflow:hidden;border:1px solid;border-radius:12px">
            <div class="group/turn-diff-header">已编辑 9 个文件</div>
            <div style="white-space:nowrap;overflow:hidden;text-overflow:ellipsis">windows/tests/studio-appearance.browser.test.mjs</div>
          </div>
        </div>
      </div>
    </div>`;
  await evaluate(`document.querySelector('main').insertAdjacentHTML('beforeend', ${JSON.stringify(processFixture)})`);
  await evaluate("new Promise(resolve => setTimeout(resolve, 110))");
  const processChecks = ["#bridge-copy", "#process-comment", "#process-command", "#process-history-note"]
    .map(id => [id, "#process-next", null, "::before"]);
  processChecks.push(["#process-status", "#process-live"],
    ["#process-time", "#process-pill"],
    ["#process-standalone", "#process-standalone"], ["#process-reply", "#process-reply"]);
  assert.match(await evaluate("getComputedStyle(document.getElementById('process-next'), '::before').backdropFilter"), /blur/);
  assert.equal(await evaluate("getComputedStyle(document.querySelector('#process-live > div')).backdropFilter"), "none");
  assert.deepEqual(await evaluate(`(() => {
    const style = id => getComputedStyle(document.getElementById(id));
    const bounds = id => document.getElementById(id).getBoundingClientRect();
    const activity = style("process-window");
    const tail = style("process-tail");
    const frame = bounds("process-window");
    const plate = getComputedStyle(document.getElementById("process-next"), "::before");
    const clear = "rgba(0, 0, 0, 0)";
    const pill = style("process-pill");
    const editor = style("composer");
    return {
      covered: [style("process-rail").backgroundColor, pill.backgroundColor !== clear &&
        ["backgroundColor", "backdropFilter", "backgroundImage", "boxShadow"].every(key => pill[key] === editor[key]),
        pill.pointerEvents],
      painted: ["process-live", "process-standalone", "process-reply"].every(id =>
        style(id).backgroundColor !== clear && style(id).boxShadow === "none") &&
        plate.backgroundColor !== clear && plate.boxShadow === "none" && plate.pointerEvents === "none" &&
        Math.abs(parseFloat(plate.height) - (bounds("process-next").bottom - frame.top)) < 1 &&
        Math.abs(parseFloat(plate.width) - frame.width) < 1 &&
        ["process-window", "process-tail", "process-bridge", "process-next"].every(id =>
          style(id).backgroundColor === clear && style(id).boxShadow === "none" && style(id).backdropFilter === "none"),
      nested: ["process-history", "process-history-note", "sent-region", "bridge-copy"].every(id => style(id).backgroundColor === "rgba(0, 0, 0, 0)"),
      joined: activity.borderBottomLeftRadius === "0px" && tail.borderTopLeftRadius === "0px" &&
        activity.borderTopLeftRadius !== "0px" && tail.borderBottomLeftRadius === "0px" &&
        style("process-bridge").borderRadius === "0px" && style("process-next").borderTopLeftRadius === "0px" &&
        Math.abs(bounds("process-bridge").left - frame.left) < 1 &&
        Math.abs(bounds("bridge-copy").left - bounds("process-fixture").left) < 1 &&
        Math.abs(bounds("process-tail").bottom - bounds("process-bridge").top) < 1 &&
        Math.abs(bounds("process-bridge").bottom - bounds("process-next").top) < 1 &&
        Math.abs(frame.bottom - bounds("process-tail").top) < 1,
      leftGutter: frame.left < bounds("process-fixture").left &&
        Math.abs(bounds("process-history-note").left - bounds("process-fixture").left) < 1,
      replyGutter: Math.abs(bounds("process-reply").left - frame.left) < 1 &&
        Math.abs(bounds("process-reply").right - frame.right) < 1 &&
        Math.abs(bounds("change-card").left - frame.left - (frame.right - bounds("change-card").right)) < 1 &&
        Math.abs(bounds("change-card").right - bounds("process-fixture").right) < 1 &&
        Math.abs(bounds("process-reply-text").left - bounds("process-fixture").left) < 1,
      standaloneReply: style("assistant").boxShadow !== "none",
    };
  })()`), { covered: ["rgba(0, 0, 0, 0)", true, "auto"], painted: true, nested: true, joined: true, leftGutter: true, replyGutter: true, standaloneReply: true });
  const conversation = await evaluate(`(() => {
    const state = ${active};
    const base = { enabled: true, sidebar: true, titlebar: true, blur: 15, gloss: 90 };
    const ids = ['process-window','process-tail','process-bridge','process-live','process-standalone','process-reply'];
    const layers = () => ids.map(id => {
      const node = document.getElementById(id);
      const joined = node.hasAttribute("data-dream-plate");
      const css = joined ? getComputedStyle(document.getElementById("process-next"), "::before") : getComputedStyle(node);
      return [css.backdropFilter, css.backgroundColor, node.offsetHeight];
    });
    const initial = layers();
    state.setStudioGlass({ ...base, regions: {
      assistant: { blur: 6, transparency: 41 }, user: { enabled: true },
    }});
    const changed = layers();
    const user = getComputedStyle(document.getElementById("user")).backgroundColor;
    const child = getComputedStyle(document.getElementById("process-history-note")).backdropFilter;
    state.setStudioGlass({ ...base, regions: { assistant: { enabled: false, blur: 6 } }});
    const flat = layers();
    state.setStudioGlass(base);
    return { initial, changed, child, user, flat, restored: layers() };
  })()`);
  assert.equal(conversation.child, "none", "Nested comments never stack another filter");
  assert.ok(conversation.changed.every(([fx, ink, height], index) =>
    fx.includes("blur(6px)") && ink === conversation.changed[0][1] && height === conversation.initial[index][2]),
    "Live, history and final responses share the reply material without moving text");
  assert.match(conversation.user, /(?:\/|,)\s*0?\.\d+\)$/, "Enabling sent-message glass reveals the wallpaper");
  assert.ok(conversation.flat.every(([fx]) => fx === "none"), "Turning off reply glass removes nested blur");
  assert.deepEqual(conversation.restored, conversation.initial);
  const questionCardFixture = `
    <section id="question-card" data-codex-composer-request-navigation tabindex="0"
      class="rounded-3xl border border-default bg-surface-elevated-secondary text-default @container/request-card">
      <header class="text-codex-description">问题</header>
      <p class="text-default">请选择需要验证的界面状态。</p>
      <button type="button" role="radio" aria-checked="false" class="text-default">
        <span class="text-tertiary">1</span> 默认设置
        <span class="bg-secondary-soft text-secondary-solid rounded-sm text-xs">推荐</span>
      </button>
      <button type="button" role="checkbox" aria-checked="true" class="text-default">
        <span class="text-tertiary">2</span> 深色主题
        <span class="bg-secondary-soft text-secondary-solid rounded-sm text-xs">Recommended</span>
      </button>
      <div class="ProseMirror" role="textbox" contenteditable="true">
        <p class="placeholder" data-placeholder="或自行撰写回复"></p>
      </div>
      <footer>
        <button id="question-skip" class="h-token-button-composer bg-background-neutral-soft-alpha" type="button"><span class="text-sm">跳过</span></button>
        <button id="question-send" class="h-token-button-composer bg-primary-solid text-primary-solid" type="button" disabled><span class="text-sm">发送</span></button>
      </footer>
    </section>`;
  const nativeControlFixture = `
    <div id="native-control-fixture">
      ${questionCardFixture}
      <div data-composer-overlay-floating-ui="true" id="add-anchor" style="--color-codex-description:rgb(26 28 31 / .49)">
        <div class="contents" style="display:contents">
        <div id="add-menu" class="bg-surface-elevated-secondary rounded-[var(--radius-suggestion-menu,var(--radius-2xl))]"
          style="border-radius:16px;overflow:hidden;padding:6px">
          <div data-mention-list-scroll-area class="vertical-scroll-fade-mask"
            style="height:88px;overflow:auto;--top-fade:16px;--bottom-fade:16px">
            <div data-mention-section-id="context-actions">
              <header class="text-codex-description">添加</header>
              <button type="button" class="text-default bg-secondary-ghost-hover" data-list-navigation-item="true">
                绘图 <span class="text-codex-description">绘制草图</span>
              </button>
              <button type="button" class="text-default menu-row-opacity" data-list-navigation-item="true">
                文件 <span class="text-tertiary">上传文件</span>
              </button>
            </div>
            <div data-mention-section-id="plugins">
              <header class="text-codex-description">插件</header>
              <button type="button" class="text-default menu-row-opacity" data-list-navigation-item="true">
                Calendar <span class="text-secondary">管理日历活动</span>
              </button>
              <button disabled class="menu-row-opacity" data-list-navigation-item="true">Unavailable</button>
              <div class="text-tertiary">没有匹配的结果</div>
            </div>
          </div>
        </div>
        </div>
      </div>
      <div data-composer-overlay-floating-ui="true">
        <div id="legacy-mention" class="bg-surface-elevated-secondary">
          <div data-mention-list-scroll-area role="listbox"><div class="text-codex-description">Mention</div></div>
        </div>
        <div id="unrelated-surface" class="bg-surface-elevated-secondary"></div>
      </div>
      <div data-radix-popper-content-wrapper>
        <div id="floating-picker" data-slot="popover-content" class="bg-surface-elevated-secondary/90">
          <div role="listbox"><div class="text-codex-description">选择项目</div></div>
        </div>
      </div>
      <div id="attachment-shell" class="group/resource-card electron:elevation-stroke" style="border:1px solid;border-radius:16px;box-shadow:inset 0 0 0 .5px black">
        <button class="peer/resource-card" style="background:transparent">
          <span class="group-hover/resource-card:inline">打开文件</span>
        </button>
        <button id="file-card-open" class="text-default bg-background-neutral-soft-alpha">打开</button>
      </div>
      <div class="[--resource-card-row-padding-x:0.75rem]">
        <span id="file-card-open-label" class="h-token-button-composer rounded-lg border-default text-default bg-background-neutral-soft-alpha">打开</span>
      </div>
      <div>
        <div id="mode-track" class="bg-background-mode-toggle-track"></div><div id="mode-indicator"></div>
        <button id="mode-chat" class="text-mode-toggle-primary" aria-pressed="true">聊天</button>
        <button id="mode-work" class="text-mode-toggle-inactive" aria-pressed="false">工作</button>
      </div>
      <div style="--color-codex-description:rgb(21 31 47 / .49)">
        <div id="sidebar-mode-menu" role="menu" data-overlay-owner="slate-sidebar">
          <div role="menuitem" class="text-default">
            ChatGPT <span class="text-tertiary"><span class="text-codex-description">创建、学习和探索</span></span>
          </div>
          <div role="menuitem" class="text-default">
            Codex <span class="text-tertiary"><span class="text-codex-description">构建、调试和发布</span></span>
          </div>
        </div>
        <div id="composer-model-menu" role="menu">
          <div role="group" data-model-picker-view="advanced">
            <div data-menu-section-label="true" class="text-codex-description">选择模型</div>
            <div role="menuitemradio" aria-checked="false" class="text-default">
              默认 <span class="text-tertiary">推荐模型集</span>
            </div>
            <div role="menuitemradio" aria-checked="true" class="text-default">GPT-6.2 Sol</div>
          </div>
        </div>
      </div>
      <div id="empty-list" data-sidebar-nav-list style="background:var(--ds-wallpaper-popup)">
        <div class="py-2 text-base text-codex-description opacity-50">No matching projects</div>
      </div>
      <div data-radix-popper-content-wrapper>
        <div id="workspace-picker" data-slot="popover-content" role="dialog">
          <div>
            <div class="text-codex-description flex min-h-6 items-center truncate px-row-x py-row-y text-sm leading-4">更多设置</div>
            <label class="text-default">新建工作树</label>
            <span data-menu-section-label="true" class="text-codex-description">分支</span>
          </div>
        </div>
      </div>
      <div id="rail-popup" data-slot="popover-content" role="dialog">
        <div data-thread-user-message-navigation-tooltip-preview="true">
          <strong>预览标题</strong>
          <div data-markdown-text-style="preview" style="color:rgba(26,28,31,.49)">
            <p>消息摘要 <a style="color:var(--markdown-link-color)">链接</a></p>
            <table><tbody><tr><td>内容</td></tr></tbody></table>
          </div>
        </div>
      </div>
      <div id="rename" class="codex-dialog text-default" role="dialog">
        <h2>重命名聊天</h2>
        <p class="text-codex-description">保持简短且易于识别</p>
        <input class="bg-primary-soft text-default" value="示例聊天" placeholder="标题">
        <button id="rename-cancel" class="bg-background-neutral-soft-alpha text-default">取消</button>
        <button id="rename-save">保存</button>
      </div>
      <div class="codex-dialog text-default" role="dialog">
        <div id="project-name" class="border bg-primary-soft text-default">
          <button><span class="text-codex-icon">图标</span></button>
          <input class="bg-transparent text-default" placeholder="项目名称" value="示例项目">
        </div>
        <div id="project-sources" class="border bg-primary-soft divide-y overflow-y-auto">
          <button class="text-secondary">在<span class="text-default">此电脑</span>上添加文件夹</button>
          <button class="text-default">添加</button>
        </div>
      </div>
      <div data-app-shell-header-slot="start">
        <input id="inline-title" class="no-drag border-ring bg-primary-soft text-default" size="16"
          aria-label="聊天标题" value="Skin Studio">
      </div>
      <div id="diff-shell" class="[--resource-card-row-padding-x:0.75rem] bg-surface-elevated-secondary/50 electron:elevation-stroke"
          style="border:1px solid;border-radius:12px;box-shadow:inset 0 0 0 .5px black">
        <div id="turn-review" class="group/turn-diff-header text-default">
          <span class="px-[var(--resource-card-row-padding-x)]">
            <span class="group-hover/turn-diff-header:invisible">+4 -3</span>
          </span>
          <div class="me-[var(--resource-card-row-padding-x)]">
            <button id="turn-undo" class="text-default" style="background:transparent">撤销</button>
            <button id="review-changes" class="bg-background-neutral-soft-alpha" style="color:inherit">查看变更</button>
            <button id="review-open" class="bg-background-neutral-soft-alpha" style="color:inherit" data-state="open">查看变更</button>
          </div>
        </div>
        <div class="group/turn-diff-file-row" style="border-top:1px solid">example.txt</div>
      </div>
      <div class="group/user-message" style="display:flex;flex-direction:column;align-items:flex-end">
        <div id="user-message-sample">示例消息</div>
        <div id="user-turn-actions" class="turn-action-controls">
          <span class="text-codex-description">14:05</span>
          <button class="text-tertiary" type="button" aria-label="复制消息">复制</button>
          <button class="text-tertiary" type="button" aria-label="编辑消息">编辑</button>
        </div>
        <form id="message-edit" style="border-radius:24px">
          <div>
            <div data-codex-escape-boundary>
              <div id="message-edit-text" role="textbox" aria-label="编辑消息" contenteditable="true">Example</div>
            </div>
            <div>
              <button id="message-edit-cancel" type="button" class="bg-background-neutral-soft-alpha text-default">取消</button>
              <button id="message-edit-send" type="submit" style="background:var(--color-background-primary-solid,#222);color:var(--color-text-primary-solid,#fff)">发送</button>
            </div>
          </div>
        </form>
      </div>
      <div class="messaging-root" data-floating>
        <div id="message-composer-sample" class="composer-wrap" style="background:var(--ds-wallpaper-paper)">
          <textarea id="message-composer-placeholder" style="background:transparent" placeholder="发送消息"></textarea>
          <div class="ProseMirror" contenteditable="true">
            <p id="message-rich-placeholder" class="placeholder" data-placeholder="发送消息"></p>
          </div>
        </div>
      </div>
      <div id="message-spinner-surface" style="background:var(--ds-wallpaper-paper)" data-slate-sidebar-content>
        <span style="color:rgba(21,31,47,.56)"><span id="message-spinner" data-loading-indicator>◌</span></span>
      </div>
      <div id="context-meter-background" class="@container/composer-control-slot"
        style="background:var(--ds-wallpaper-paper);--color-codex-description:rgb(21 31 47 / .49)">
        <span role="img" aria-label="上下文用量：69%" class="text-codex-description">
          <svg id="context-meter" viewBox="0 0 12 12" width="12" height="12">
            <circle cx="6" cy="6" r="5" stroke="currentColor" opacity="0.16" fill="none"/>
            <circle cx="6" cy="6" r="5" stroke="currentColor" pathLength="100" stroke-dasharray="100" stroke-dashoffset="31" fill="none"/>
          </svg>
        </span>
      </div>
      <div data-radix-popper-content-wrapper>
        <div id="context-meter-tooltip" class="w-38 text-center" style="background:var(--ds-wallpaper-paper)">
          <span class="whitespace-pre-line opacity-60">背景信息窗口：</span>
          <span class="opacity-60">69% 已用</span>
          已用 326k 标记，共 475k
        </div>
      </div>
      <div style="--color-codex-description:rgb(21 31 47 / .49)">
        <div id="permissions-menu" role="menu">
          <div class="text-codex-description">应如何批准 ChatGPT 操作？ <button type="button">了解更多</button></div>
          <div role="menuitem">
            请求批准 <span class="text-codex-description">编辑外部文件时询问</span>
          </div>
          <div role="menuitem" class="text-warning">完全访问权限</div>
        </div>
        <div id="thread-actions-menu" role="menu">
          <div role="menuitem" class="text-default">重命名 <kbd class="text-codex-description">R</kbd></div>
          <div class="text-codex-description" data-menu-section-label="true">Skin Studio</div>
          <div role="menuitem" class="text-danger">删除</div>
        </div>
      </div>
      <div id="approval-card" data-codex-approval-surface="true" class="@container/approval-card bg-surface text-default"
        style="border-radius:18px">
        <h2>允许这项操作？</h2>
        <p class="text-codex-description">此操作需要你的授权。</p>
        <div id="approval-details" data-codex-approval-surface="true" class="bg-surface">
          <code>工作区 · 只读</code>
        </div>
        <button class="bg-background-neutral-soft-alpha text-default">拒绝</button>
        <button class="text-default">允许一次</button>
      </div>
      <div id="approval-group" data-codex-approval-surface="true" role="group">
        <p class="text-secondary">请确认请求的权限。</p>
      </div>
      <div id="approval-dialog" class="@container/approval-card" role="dialog" aria-modal="false" data-state="open"
        style="border-radius:12px">
        <p class="text-codex-description">此操作需要确认。</p>
      </div>
    </div>`;
  assert.deepEqual(await evaluate(`(() => {
    document.body.insertAdjacentHTML("beforeend", ${JSON.stringify(nativeControlFixture)});
    // Read synchronously, before the structural predicate cache sees the list.
    const panel = getComputedStyle(document.getElementById("add-menu"));
    return [panel.backgroundColor !== "rgba(0, 0, 0, 0)", panel.backdropFilter.includes("blur")];
  })()`), [true, true], "The + menu must have a painted first frame inside display:contents");
  await evaluate("new Promise(resolve => setTimeout(resolve, 110))");
  assert.deepEqual(await evaluate(`(() => {
    const editor = document.getElementById("message-edit");
    const style = getComputedStyle(editor);
    return [style.backdropFilter.includes("blur"), style.borderRadius,
      getComputedStyle(editor.querySelector("[data-codex-escape-boundary]")).backgroundColor,
      getComputedStyle(editor.querySelector("[contenteditable]")).backgroundColor];
  })()`), [true, "24px", "rgba(0, 0, 0, 0)", "rgba(0, 0, 0, 0)"]);
  assert.deepEqual(await evaluate(`(() => {
    const [track, arc] = document.querySelectorAll("#context-meter circle");
    const labels = [...document.querySelectorAll("#context-meter-tooltip > .opacity-60")];
    return [getComputedStyle(track).opacity, ...labels.map(label => getComputedStyle(label).opacity),
      arc.getAttribute("stroke-dashoffset")];
  })()`), ["0.35", "1", "1", "31"]);
  assert.deepEqual(await evaluate(`(() => {
    const row = document.getElementById("user-turn-actions");
    const style = getComputedStyle(row);
    const bubble = document.getElementById("user-message-sample");
    return [style.backdropFilter.includes("blur"), style.borderRadius,
      row.firstElementChild.getBoundingClientRect().left - row.getBoundingClientRect().left,
      row.getBoundingClientRect().top - bubble.getBoundingClientRect().bottom];
  })()`), [true, "999px", 6, 3]);
  assert.equal(await evaluate(`(() => {
    const style = getComputedStyle(document.getElementById("inline-title"));
    return style.caretColor === style.color && style.borderColor !== "rgba(0, 0, 0, 0)";
  })()`), true);
  assert.deepEqual(await evaluate(`(() => {
    const css = id => getComputedStyle(document.getElementById(id));
    return ["approval-card", "approval-group", "approval-dialog", "approval-details"].map(id => {
      const style = css(id);
      return [style.backdropFilter.includes("blur"), style.borderRadius, style.backgroundColor === "rgba(0, 0, 0, 0)"];
    });
  })()`), [[true, "18px", false], [true, "12px", false], [true, "12px", false], [false, "0px", true]]);
  const approvalChecks = [
    ["#approval-card h2", "#approval-card"], ["#approval-card p", "#approval-card"],
    ["#approval-details code", "#approval-card"],
    ["#approval-card button:first-of-type", "#approval-card button:first-of-type"],
    ["#approval-card button:last-of-type", "#approval-card"],
    ["#approval-group p", "#approval-group"], ["#approval-dialog p", "#approval-dialog"],
  ];
  const fileCardChecks = [
    ["#file-card-open", "#file-card-open"], ["#file-card-open-label", "#file-card-open-label"],
  ];
  const questionCardChecks = [
    ["#question-card header", "#question-card"], ["#question-card > p", "#question-card"],
    ...["false", "true"].flatMap(checked => {
      const row = `#question-card [aria-checked="${checked}"]`;
      const badge = `${row} .text-secondary-solid`;
      return [[row, "#question-card"], [`${row} span`, "#question-card"], [badge, ["#question-card", row, badge]]];
    }),
    ["#question-card .placeholder", "#question-card", "::before"],
    ["#question-skip span", "#question-skip"], ["#question-send span", "#question-send"],
  ];
  const addMenuChecks = [
    ["#add-menu [data-mention-section-id='context-actions'] header", "#add-menu [data-mention-section-id='context-actions'] header"],
    ["#add-menu [data-mention-section-id='plugins'] header", "#add-menu [data-mention-section-id='plugins'] header"],
    ["#add-menu button", ["#add-menu", "#add-menu button"]],
    ["#add-menu button .text-codex-description", ["#add-menu", "#add-menu button"]],
    ["#add-menu button .text-tertiary", "#add-menu"], ["#add-menu div.text-tertiary", "#add-menu"],
    ["#add-menu button .text-secondary", "#add-menu"],
    ["#legacy-mention .text-codex-description", "#legacy-mention"],
    ["#floating-picker .text-codex-description", "#floating-picker"],
  ];
  const nativeControlChecks = [
    ...fileCardChecks,
    ...questionCardChecks,
    ...addMenuChecks,
    ["#mode-chat", "#mode-indicator"], ["#mode-work", "#mode-track"],
    ["#sidebar-mode-menu > :first-child .text-codex-description", "#sidebar-mode-menu"],
    ["#sidebar-mode-menu > :last-child .text-codex-description", "#sidebar-mode-menu"],
    ["#composer-model-menu [data-menu-section-label]", "#composer-model-menu"],
    ["#composer-model-menu .text-tertiary", "#composer-model-menu"],
    ['#composer-model-menu [aria-checked="true"]', "#composer-model-menu"],
    ["#rename h2", "#rename"], ["#rename p", "#rename"],
    ["#empty-list > div", "#empty-list"],
    ["#workspace-picker .text-codex-description", "#workspace-picker"],
    ["#workspace-picker [data-menu-section-label]", "#workspace-picker"],
    ["#workspace-picker label", "#workspace-picker"],
    ["#rail-popup strong", "#rail-popup"], ["#rail-popup p", "#rail-popup"],
    ["#rail-popup a", "#rail-popup"], ["#rail-popup td", "#rail-popup"],
    ["#project-name input", "#project-name"], ["#project-name input", "#project-name", "::placeholder"],
    ["#project-name .text-codex-icon", "#project-name"],
    ["#project-sources button", "#project-sources"], ["#project-sources span", "#project-sources"],
    ["#project-sources button:last-child", "#project-sources"],
    ["#rename input", "#rename input"], ["#rename input", "#rename input", "::placeholder"],
    ["#inline-title", "#inline-title"],
    ["#rename-cancel", "#rename-cancel"], ["#rename-save", "#rename-save"],
    ["#review-changes", "#review-changes"], ["#review-open", "#review-open"], ["#turn-undo", "#diff-shell"],
    ["#message-edit-text", "#message-edit"], ["#message-edit-cancel", "#message-edit-cancel"],
    ["#message-edit-send", "#message-edit-send"],
    ["#message-composer-placeholder", "#message-composer-sample", "::placeholder"],
    ["#message-rich-placeholder", "#message-composer-sample", "::before"],
    ["#message-spinner", "#message-spinner-surface"],
    ["#context-meter", "#context-meter-background"], ["#context-meter-tooltip > span", "#context-meter-tooltip"],
    ["#permissions-menu > .text-codex-description", "#permissions-menu"],
    ["#permissions-menu button", "#permissions-menu"],
    ["#permissions-menu [role='menuitem'] .text-codex-description", "#permissions-menu"],
    ["#permissions-menu .text-warning", "#permissions-menu"],
    ["#thread-actions-menu kbd", "#thread-actions-menu"],
    ["#thread-actions-menu [data-menu-section-label]", "#thread-actions-menu"],
    ["#thread-actions-menu .text-danger", "#thread-actions-menu"],
    ["#user-turn-actions span", "#user-turn-actions"],
    ['#user-turn-actions [aria-label="复制消息"]', "#user-turn-actions"],
    ['#user-turn-actions [aria-label="编辑消息"]', "#user-turn-actions"],
  ];
  const featureFixture = `
    <section id="feature-fixture" data-app-shell-main-content-layout="default">
      <div data-app-shell-inline-page-header="true">
        <div id="feature-description" class="text-secondary">Browse your workspace</div>
        <button id="feature-expand" class="text-codex-description" style="background:transparent">Show more</button>
        <input id="feature-search" class="text-default bg-primary-soft" value="Project" placeholder="Search">
      </div>
      <div id="feature-fade" aria-hidden="true" style="background-image:linear-gradient(black,transparent)"
        class="pointer-events-none absolute inset-x-0 top-0 z-20 bg-[image:var(--app-shell-content-fade,inherit)]"></div>
    </section>`;
  await evaluate(`document.querySelector("main").insertAdjacentHTML("beforeend", ${JSON.stringify(featureFixture)})`);
  assert.equal(await evaluate("getComputedStyle(document.getElementById('feature-fade')).backgroundImage"), "none");
  const featureChecks = [
    ["#feature-description", "#feature-fixture", null, "::before"],
    ["#feature-expand", "#feature-fixture", null, "::before"],
    ["#feature-search", "#feature-search"], ["#feature-search", "#feature-search", "::placeholder"],
  ];
  const diagramImage = (ink) => `data:image/svg+xml;charset=utf-8,${encodeURIComponent(
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 40 24" style="color:${ink}"><path stroke="currentColor" d="M2 4h36"/><text fill="currentColor" x="4" y="18">Cell</text></svg>`
  )}`;
  const structuredFixture = `
    <div id="structured-fixture" data-markdown-text-style="assistant-message">
      <div id="structured" data-theme="light"><div data-dil-response>
        <h2 id="structured-heading" data-d-text-flow data-d-component="title">Heading</h2>
        <div data-client-defined-widget="learning_block">
          <div id="graph" data-learning-block="true" data-conversation-learning-type="GRAPHABLE_FUNCTION_V2"
               style="background:Canvas;color:CanvasText">
            <div data-graph-mode="2d">
              <div data-graph-row-id="expression-1" class="text-token-text-primary" style="color:var(--color-token-text-primary)">
                <math-field>y=x</math-field>
              </div>
              <button class="text-token-text-secondary" style="color:var(--color-token-text-secondary)">Add More</button>
            </div>
            <button class="text-token-text-primary" style="color:var(--color-token-text-primary)">Window</button>
            <button class="text-tertiary">Share</button>
            <svg width="60" height="24"><text id="axis_ticks_1" class="JXGtext" fill="#888">1</text>
              <path stroke="#0088ff" d="M0 8L12 20"/></svg>
          </div>
          <div><button id="graph-feedback" data-slot="popover-trigger" class="text-tertiary">Feedback</button></div>
        </div>
        <p id="structured-paragraph" data-d-text-flow data-d-component="text">Prose <strong>emphasis</strong> <a href="#">link</a></p>
        <ul id="structured-list" data-d-component="list"><li>Item</li></ul>
        <div data-d-component="table" style="width:calc(100% + 112px);margin-inline:-56px">
          <div id="structured-viewport" data-d-table-viewport style="overflow:auto;padding-inline-start:56px">
            <table id="structured-table" style="width:calc(100% + 32px)">
              <tbody><tr><th id="structured-table-heading" data-d-component="table-cell">Header</th>
              <td id="structured-cell" data-d-component="table-cell">Entry</td></tr></tbody>
            </table>
          </div>
        </div>
        <div data-d-component="table" style="width:calc(100% + 112px);margin-inline:-56px">
          <div data-d-table-viewport style="overflow:auto;padding-inline-start:56px">
            <table id="wide-structured-table"><tbody><tr>
              <th>Heading</th><td><span style="display:inline-block;width:900px">Wide cell</span></td><td>Last</td>
            </tr></tbody></table>
          </div>
        </div>
        <div data-markdown-table="true" style="width:calc(100% + 112px);margin-inline:-56px">
          <div class="horizontal-scroll-fade-mask" style="overflow:auto;padding-inline-start:56px">
            <table id="plain-markdown-table" style="width:calc(100% + 32px)">
              <tbody><tr><th>Heading</th><td>Cell</td></tr></tbody>
            </table>
          </div>
        </div>
        <div id="structured-box" data-d-component="box" style="--smoothing-background-color:#f7f8fa">
          <h2 data-d-text-flow style="color:#2563eb">Tinted box
            <span data-d-text-flow="run" data-d-stream-run style="--d-stream-ink:#2563eb">heading</span>
          </h2>
        </div>
        <div id="structured-card" data-d-component="card"><p data-d-text-flow>Quiz option</p></div>
        <div id="structured-badge" data-d-component="badge"><strong data-d-text-flow>Label</strong> <span data-d-text-flow>Counter</span></div>
        <div id="structured-progress" data-d-component="badge" data-variant="soft">0/4</div>
        <div id="structured-radio-group" data-d-component="radio-group" role="radiogroup">
          <div data-d-component="radio"><label id="structured-quiz-label">
            <button id="structured-radio" role="radio" aria-checked="false"></button>Option
          </label></div>
        </div>
        <button id="structured-submit" class="fixture-quiz-submit" data-d-component="button" data-d-block data-color="primary" data-variant="solid"><span>Submit</span></button>
        <button id="structured-submit-disabled" class="fixture-quiz-submit" data-d-component="button" data-d-block data-color="primary" data-variant="solid" data-disabled disabled><span>Submit</span></button>
        <button id="structured-submit-aria-disabled" class="fixture-quiz-submit" data-d-component="button" data-d-block data-color="primary" data-variant="solid" data-disabled aria-disabled="true"><span>Submit</span></button>
        <div data-d-component="math"><span class="katex"><span id="structured-formula" class="base">2 + 2</span></span></div>
        <img id="diagram-dark-ink" data-d-component="svg" style="color:#1a1c1f" src="${diagramImage('#1a1c1f')}" alt="Comparator">
        <img id="diagram-light-ink" data-d-component="svg" style="color:#f1f2f3" src="${diagramImage('#f1f2f3')}" alt="Comparator">
        <img id="diagram-unrelated-image" src="${diagramImage('#1a1c1f')}" alt="Ordinary image">
        <div id="diagram-bare" data-d-component="box" data-d-has-border>
          <img data-d-component="svg" style="color:var(--color-text-prose)" alt="Circuit">A and B have equal potential.
        </div>
        <div id="diagram-pending" data-d-component="box"><img data-d-component="svg" alt="">Loading diagram</div>
        <div data-d-component="box">
          <img id="diagram-inherited" data-d-component="svg" alt="Equivalent circuit">
          <span id="diagram-caption" data-d-text-flow data-d-component="caption">Equivalent circuit</span>
        </div>
        <div data-d-component="card" style="background:var(--fixture-card)">
          <div id="diagram-native" data-d-component="box"><img data-d-component="svg" alt="Quiz">Native card</div>
        </div>
      </div><div data-dil-response>
        <button id="structured-unrelated-button" class="fixture-quiz-submit" data-d-component="button" data-d-block data-color="primary" data-variant="solid">Other action</button>
      </div></div>
      <div id="output-frame" data-local-conversation-final-assistant data-markdown-text-style="assistant-message">
        <div id="output-block" data-code-block data-markdown-copy="code-block" data-theme="light"
          style="background:white;color:black;color-scheme:light;width:calc(100% + 32px);margin-inline:-16px">
          <div id="output-heading" data-markdown-copy="exclude" style="position:sticky;top:0;background:white;color:black">
            JavaScript <button id="output-copy" style="color:black">Copy</button>
          </div>
          <div id="output-scroll" style="overflow:auto"><pre style="background:white;margin:0"><code id="output-code"
            style="color:black;display:block;width:1600px"><span id="output-keyword" style="color:var(--color-codex-syntax-keyword)">keyword</span>
            <span id="output-literal" style="color:var(--color-codex-syntax-literal)">literal</span>
            <span id="output-string" style="color:var(--color-codex-syntax-string)">string</span>
            <span id="output-variable" style="color:var(--color-codex-syntax-variable)">variable</span>
            <span id="output-name" style="color:var(--color-codex-syntax-name)">name</span>
            <span id="output-attribute" style="color:var(--color-codex-syntax-attribute)">attribute</span>
            <span id="output-comment" style="color:var(--color-codex-syntax-comment)">comment</span></code></pre></div>
        </div>
        <pre id="output-text" style="background:white;color:black">Plain text</pre>
        <p><code id="output-inline" style="background:white;color:black">inline</code></p>
        <div contenteditable="true"><pre id="output-editor" style="background:rgb(21 40 62)">Draft</pre></div>
      </div>
      <div id="native-table-container" data-markdown-table="true" style="position:relative">
        <div id="native-table-scroll" style="overflow:auto">
          <div><table id="native-table" style="width:calc(100% + 32px)">
            <thead><tr><th>Chapter</th><th>Topics</th><th>Review</th></tr></thead>
            <tbody>
              <tr><td style="padding-left:0;border-bottom:1px solid black">One</td><td>Probability</td><td>4/4</td></tr>
              <tr><td>Two</td><td>Statistics</td><td style="padding-right:0">3/4</td></tr>
            </tbody>
          </table></div>
        </div>
        <div data-block-actions="true" style="position:absolute;top:-4px;right:0"><button>Copy</button></div>
      </div>
      <div data-d-component="card"><div data-markdown-table="true"><div style="border-radius:2px">
        <table id="card-table" style="background:rgb(28 42 55);width:125px"><tbody><tr><td>Kept native</td></tr></tbody></table>
      </div></div></div>
    </div>`;
  await evaluate(`(() => {
    const assistant = document.getElementById("assistant");
    assistant.style.width = "calc(100% - 64px)";
    assistant.insertAdjacentHTML("beforeend", ${JSON.stringify(structuredFixture)});
    assistant.after(document.getElementById("output-frame"));
  })()`);
  const structuredChecks = ["#structured-heading", "#structured-paragraph", "#structured-paragraph strong",
    "#structured-paragraph a", "#structured-list li", "#structured-quiz-label", "#structured-formula"].map(selector => [selector, "#assistant"]);
  const quizChecks = ["#structured-submit", "#structured-submit-disabled", "#structured-submit-aria-disabled"]
    .map(selector => [`${selector} span`, selector, null, "::before"]);
  structuredChecks.push(["#structured-box h2", "#structured-box"], ["#structured-box span", "#structured-box"],
    ["#structured-card p", "#structured-card"], ["#structured-badge span", "#structured-badge"],
    ["#structured-badge strong", "#structured-badge"], ["#structured-progress", "#structured-progress"],
    ...["#structured-table-heading", "#structured-cell"].map(cell =>
      [cell, ["#assistant", "#structured-viewport", "#structured-table", cell]]),
    ...["#native-table th", "#native-table td"].map(cell =>
      [cell, ["#assistant", "#native-table-scroll", "#native-table", cell]]), ...quizChecks);
  await command("DOM.enable");
  await command("CSS.enable");
  const { root: { nodeId: quizRoot } } = await command("DOM.getDocument");
  const { nodeId: quizButton } = await command("DOM.querySelector", { nodeId: quizRoot, selector: "#structured-submit" });
  const quizFill = `getComputedStyle(document.getElementById('structured-submit'), '::before').backgroundColor`;
  const pageFixture = `
    <aside id="page-pane" data-app-shell-focus-area="right-panel" style="position:fixed;right:0;top:64px;width:340px">
      <div data-page-document-canvas="true" id="page-canvas" style="position:relative;overflow:hidden">
        <div data-page-document-scroll="true" style="height:154px;overflow:auto">
          <textarea readonly style="background:transparent;color:inherit">Document title</textarea>
          <div data-page-document-selection="true">
            <div class="ProseMirror" contenteditable="true">
              <p>Introduction</p><table><tr><th>Section</th><td>Notes</td></tr></table>
              <pre style="height:260px">Example</pre>
            </div>
          </div>
        </div>
      </div>
      <div id="page-sibling" class="ProseMirror" contenteditable="true">Other tab</div>
      <div role="tabpanel" data-app-shell-tab-panel-controller="right">
        <section id="file-viewer" class="bg-surface" style="position:relative;height:180px">
          <header data-viewer-placement="overlay" data-viewer-content-fade="artifact"
                  style="position:absolute;inset:0 0 auto;height:48px;z-index:30">
            <span data-viewer-header-item>Notes.md</span><button>Share</button>
          </header>
          <div data-writing-block-table-controls-container="true">
            <div id="file-scroll" style="overflow:auto;height:180px">
              <div data-markdown-copy-content="true" style="padding-top:72px">
                <div class="writing-block-editor">
                  <div class="ProseMirror" contenteditable="true" style="min-height:600px">
                    <h1>Notes</h1><p>Read this text</p><ol><li>First</li></ol>
                    <table><tr><th>Example</th><td>Value</td></tr></table>
                  </div>
                </div>
              </div>
            </div>
          </div>
        </section>
        <section id="static-viewer" class="bg-surface">
          <header data-viewer-placement="overlay">Read only.md</header>
          <div class="overflow-y-auto bg-surface"><div class="MarkdownRoot-fixture text-size-chat"
            data-selected-text-overlay-target="test"><h1>Summary</h1><p>Read-only file</p></div></div>
        </section>
        <section id="image-viewer" class="bg-surface"><header data-viewer-placement="overlay">Picture</header></section>
      </div>
    </aside>`;
  await evaluate(`document.getElementById('root').insertAdjacentHTML('beforeend', ${JSON.stringify(pageFixture)})`);
  const pageChecks = ["textarea", "p", "th", "td", "pre"].map(tag => ["#page-canvas " + tag, "#page-canvas"]);
  const fileChecks = ["h1", "p", "li", "th", "td"].map(tag => ["#file-viewer " + tag, "#file-viewer"]);
  fileChecks.push(["#file-viewer [data-viewer-header-item]", "#file-viewer header"],
    ["#static-viewer header", "#static-viewer header"], ["#static-viewer p", "#static-viewer"]);
  // The current desktop shell mounts the hover drawer beside the workspace,
  // without the old rail's .app-shell-left-panel or data-slate-sidebar-content.
  const drawerFixture = `
    <div data-pip-obstacle="app-shell-floating-left-panel" id="floating-drawer" style="position:fixed;left:0;top:40px;width:264px">
      <aside class="bg-surface" data-app-shell-floating-left-panel="true">
        <div data-sidebar-navigation-root="true" data-sidebar-flat="true">
          <div class="nav-label" data-app-action-sidebar-project-row>Project</div>
          <div class="nav-label" data-app-action-sidebar-thread-row style="display:flex">
            <span data-thread-title style="flex:1;min-width:0;overflow:hidden">Conversation with a long title</span>
            <div id="shortcut-slot" style="position:relative;width:26px">
              <div><div class="text-codex-description" style="position:absolute;right:0;width:52px"><kbd>Alt+1</kbd></div></div>
            </div>
          </div>
        </div>
      </aside>
    </div>`;
  const drawerChecks = ["[data-app-action-sidebar-project-row]", "[data-thread-title]"]
    .map(target => ["#floating-drawer " + target, "#floating-drawer aside"]);
  await evaluate(`document.getElementById("root").insertAdjacentHTML("beforeend", ${JSON.stringify(drawerFixture)})`);
  const graphChecks = ["math-field", ".text-token-text-secondary", "button.text-token-text-primary", ".text-tertiary"]
    .map(selector => ["#graph " + selector, "#graph"]);
  graphChecks.push(["#graph-feedback", "#assistant"], ["#shortcut-slot kbd", "#floating-drawer aside"]);
  // Both native schemes stay mounted while the wallpaper changes underneath.
  const studyContent = `
    <div data-client-defined-widget="learning_block">
      <section data-learning-block="true" data-conversation-component="learning" data-conversation-learning-type="BOX_PLOT"
               class="learning-block-color-scope">
        <div class="bg-surface-card" aria-hidden="true" style="background-color:var(--color-surface-card)"></div>
        <span class="text-token-text-primary" style="color:var(--color-token-text-primary)">Median</span>
        <span class="text-foreground" style="color:var(--color-foreground)">Range</span>
        <span class="text-secondary" style="color:var(--text-secondary)">Mean</span>
        <button class="text-tertiary" style="color:var(--color-text-tertiary)">Reset</button>
        <form data-learning-block-visualization-overlay class="bg-token-bg-primary" style="background:var(--color-token-bg-primary)">
          <input type="number" value="3" style="background:transparent;color:var(--color-token-text-secondary)">
        </form>
        <svg><text class="JXGtext" id="box_ticks_1" fill="#888">2</text><path stroke="#0987ff" d="M1 1L10 10"/></svg>
        <div class="graphable-function-v2-jsxgraph-tooltip"><svg><path fill="#ffc300"/></svg><span class="text-white">2</span></div>
      </section>
      <div data-learning-block-pending class="bg-surface-card" style="background-color:var(--color-surface-card)"><span class="text-secondary">Loading</span></div>
    </div>
    <section data-testid="client-flashcards-widget" style="background-color:var(--color-surface-elevated-secondary);color:var(--color-text)">
      <div data-testid="flashcard-active-card" style="background-color:var(--color-surface-card)">
        <span style="color:var(--color-text-prose)">Front</span>
        <span style="color:var(--color-text-tertiary)">Back</span>
      </div>
      <div data-testid="flashcard-summary" style="background-color:var(--color-surface-card)">
        <span style="color:var(--color-text-secondary)">Score</span>
        <i data-grade="missed" style="color:white;background:#a32127">1</i>
      </div>
    </section>
    <div data-testid="language-learning-card-surface">
      <div class="bg-surface-card" style="background-color:var(--color-surface-card)">
        <span style="color:var(--color-token-text-secondary)">Listen</span>
        <button style="color:var(--color-text-secondary)">Replay</button>
      </div>
      <div data-testid="language-learning-followup-platter" class="text-default">Try again</div>
    </div>
    <div class="dark bg-token-bg-tooltip text-token-text-primary" style="color-scheme:dark">Help</div>
    <div class="fixed border-token-border-light bg-token-bg-primary text-token-text-primary">Function</div>`;
  const studyChecks = [];
  for (const scheme of ["light", "dark"]) {
    const root = "#study-" + scheme;
    const block = `<div id="study-${scheme}" style="color-scheme:${scheme};position:fixed;left:-2000px;width:360px;
      --color-surface-card:Canvas;--color-token-bg-primary:Canvas;--text-secondary:CanvasText">
      ${studyContent.replace("box_ticks_1", scheme + "_ticks_1")}</div>`;
    await evaluate(`document.getElementById("structured").insertAdjacentHTML("beforeend", ${JSON.stringify(block)})`);
    for (const [text, surface] of [
      ["[data-learning-block] .text-token-text-primary", "[data-learning-block] .bg-surface-card"],
      ["[data-learning-block] .text-foreground", "[data-learning-block] .bg-surface-card"],
      ["[data-learning-block] .text-secondary", "[data-learning-block] .bg-surface-card"],
      ["[data-learning-block] .text-tertiary", "[data-learning-block] .bg-surface-card"],
      ["form input", "form"],
      ["[data-learning-block-pending] span", "[data-learning-block-pending]"],
      ["[data-testid=\"flashcard-active-card\"] span:first-child", "[data-testid=\"flashcard-active-card\"]"],
      ["[data-testid=\"flashcard-active-card\"] span:last-child", "[data-testid=\"flashcard-active-card\"]"],
      ["[data-testid=\"flashcard-summary\"] span", "[data-testid=\"flashcard-summary\"]"],
      ["[data-testid=\"language-learning-card-surface\"] span", "[data-testid=\"language-learning-card-surface\"] .bg-surface-card"],
      ["[data-testid=\"language-learning-card-surface\"] button", "[data-testid=\"language-learning-card-surface\"] .bg-surface-card"],
      ["[data-testid=\"language-learning-followup-platter\"]", "[data-testid=\"language-learning-followup-platter\"]"],
      [".bg-token-bg-tooltip", ".bg-token-bg-tooltip"], [".fixed", ".fixed"],
    ]) studyChecks.push([root + " " + text, root + " " + surface]);
  }
  for (const [index, [native, palette, color]] of [
    ["dark", "light", "#fdfdfd"], ["light", "dark", "#090909"],
    ["dark", "light", "#a2eec2"], ["light", "dark", "#9c2820"],
  ].entries()) {
    const wallpaper = await makePayload(`auto-${index}`, "bg.png", Buffer.from(await picture(color), "base64"));
    await evaluate(`document.documentElement.dataset.theme = '${native}';
      document.getElementById('structured').dataset.theme = '${native}';
      document.getElementById('graph').style.colorScheme = '${native}';
      for (const img of document.querySelectorAll('#structured [data-d-component="box"]:not(#diagram-pending) > img[data-d-component="svg"]')) {
        img.src = ${JSON.stringify(diagramImage(native === "dark" ? "#f0f1f3" : "#1a1c1f"))};
      }`);
    await applyToSession(session, wallpaper);
    await evaluate(`(async () => {
      ${active}.setStudioPaletteMode(0);
      ${active}.setWallpaperPresentation({ opacity: 1, framing: null, transparency: 100 }, true);
      for (let i = 0; i < 40 && !${active}.analysis; i++) await new Promise(r => setTimeout(r, 25));
    })()`);
    assert.equal(await evaluate("document.documentElement.dataset.dreamWallpaperPalette"), palette);
    assert.equal(await evaluate("document.documentElement.dataset.theme"), native);
    for (const backdrop of [0, 255]) {
      const ratios = await evaluate(`(${contrastOf})(${JSON.stringify(pageChecks)}, ${backdrop})`);
      assert.ok(ratios.every(r => r >= 4.5), `${palette} document glass on ${backdrop}: ${ratios}`);
      const fileRatios = await evaluate(`(${contrastOf})(${JSON.stringify(fileChecks)}, ${backdrop})`);
      assert.ok(fileRatios.every(r => r >= 4.5), `${palette} Markdown preview on ${backdrop}: ${fileRatios}`);
      const graphRatios = await evaluate(`(${contrastOf})(${JSON.stringify(graphChecks)}, ${backdrop})`);
      assert.ok(graphRatios.every(r => r >= 4.5), `${native} graph, ${palette} glass on ${backdrop}: ${graphRatios}`);
      const studyRatios = await evaluate(`(${contrastOf})(${JSON.stringify(studyChecks)}, ${backdrop})`);
      for (const [i, ratio] of studyRatios.entries()) {
        assert.ok(ratio >= 4.5, `${palette} wallpaper on ${backdrop}, ${studyChecks[i]}: ${ratio}`);
      }
      const drawer = await evaluate(`(${contrastOf})(${JSON.stringify(drawerChecks)}, ${backdrop})`);
      assert.ok(drawer.every(r => r >= 4.5), `${palette} floating sidebar on ${backdrop}: ${drawer}`);
    }
    assert.ok(await evaluate(`(() => {
      const graph = document.getElementById("graph"), css = sel => getComputedStyle(graph.querySelector(sel));
      const title = document.querySelector("#floating-drawer [data-thread-title]");
      return css("math-field").caretColor === css("math-field").color &&
        css("text").fill === css(".text-token-text-secondary").color &&
        css("path").stroke === "rgb(0, 136, 255)" &&
        title.getBoundingClientRect().right <= document.querySelector("#shortcut-slot kbd").getBoundingClientRect().left;
    })()`), "Graph labels, cursor and shortcut rail use the correct surface without recoloring the plot");
    assert.ok(await evaluate(`["light", "dark"].every(scheme => {
      const root = document.getElementById("study-" + scheme);
      const css = s => getComputedStyle(root.querySelector(s));
      return css("input").caretColor === css("input").color &&
        css("text").fill === css(".text-secondary").color &&
        css("svg path").stroke === "rgb(9, 135, 255)" &&
        css("[data-grade]").backgroundColor === "rgb(163, 33, 39)" &&
        css(".graphable-function-v2-jsxgraph-tooltip svg").filter === "brightness(0.44)";
    })`), "Controls follow local paper while plot and score colors remain native");
    assert.ok(await evaluate(`(() => {
      const slot = document.getElementById("shortcut-slot");
      const hint = slot.firstElementChild.firstElementChild;
      const mount = hint.parentElement;
      hint.remove();
      const released = slot.offsetWidth === 26;
      const fresh = hint.cloneNode(true);
      for (const node of [fresh, ...fresh.querySelectorAll("*")]) {
        for (const name of node.getAttributeNames()) if (name.startsWith("data-dream-has-")) node.removeAttribute(name);
      }
      mount.append(fresh);
      return released && slot.offsetWidth >= fresh.offsetWidth &&
        getComputedStyle(fresh).color === getComputedStyle(document.querySelector("#floating-drawer [data-thread-title]")).color;
    })()`), "Alt release and re-press update the shortcut rail in the same frame");
    const output = await evaluate(`(() => {
      const node = id => document.getElementById("output-" + id);
      const style = id => getComputedStyle(node(id));
      const frame = node("frame").getBoundingClientRect(), box = node("block").getBoundingClientRect();
      const scroll = node("scroll");
      scroll.scrollLeft = 400;
      return [style("block").colorScheme, style("heading").position, style("block").backgroundColor,
        style("code").backgroundColor, getComputedStyle(node("code").parentElement).backgroundColor,
        Math.abs(frame.right - box.right - (box.left - frame.left)) < 1, box.left > frame.left,
        scroll.scrollLeft > 0, style("inline").display, style("editor").backgroundColor,
        style("text").overflowX, style("copy").pointerEvents, style("variable").color !== style("code").color];
    })()`);
    assert.match(output[2], /\/ 0\.56\)/, "Only one translucent inset inside the reply");
    assert.deepEqual(output.slice(0, 2), [palette, "sticky"]);
    assert.deepEqual(output.slice(3), ["rgba(0, 0, 0, 0)", "rgba(0, 0, 0, 0)", true, true, true,
      "inline", "rgb(21, 40, 62)", "auto", "auto", true]);
    const themedChecks = [...checks, ...structuredChecks,
      ...["keyword", "literal", "string", "variable", "name", "attribute", "comment"]
        .map(key => ["#output-" + key, ["#output-frame", "#output-block"]]),
      ["#output-code", ["#output-frame", "#output-block"]], ["#output-copy", "#output-heading"],
      ["#output-text", ["#output-frame", "#output-text"]], ["#output-inline", ["#output-frame", "#output-inline"]], ["#send", "#send"], ["#send-active", "#send-active"],
      ["#settings", "#settings"], ["#settings-description", "#settings"], ["#settings-dropdown", "#settings-dropdown"],
      ["#quota-title", "#quota-card"], ["#quota-reset", "#quota-card"], ["#quota-remaining", "#quota-card"],
      ["#usage-overview", "#usage-overview"], ["#usage-analysis", "#usage-tabs"],
      ["#settings-input", "#settings-input", "::placeholder"]];
    const ratios = await evaluate(`(${contrastOf})(${JSON.stringify(themedChecks)}, ${palette === "light" ? 0 : 255})`);
    assert.ok(ratios.every((ratio) => ratio >= 4.5), `${palette} palette contrast: ${ratios}`);
    assert.deepEqual(await evaluate(`(() => {
      const bar = document.getElementById('usage-tabs');
      const scroller = document.getElementById('usage-scroll');
      const initialTop = bar.getBoundingClientRect().top;
      scroller.scrollTop = 50;
      const ctx = document.createElement('canvas').getContext('2d');
      ctx.fillStyle = getComputedStyle(bar).backgroundColor;
      ctx.fillRect(0, 0, 1, 1);
      const result = [getComputedStyle(bar, '::after').content, ctx.getImageData(0, 0, 1, 1).data[3],
        bar.getBoundingClientRect().top === initialTop, scroller.scrollTop === 50];
      scroller.scrollTop = 0;
      return result;
    })()`), ["none", 255, true, true], "Pinned settings tabs keep an opaque backing within their original bounds");
    const meters = await evaluate(`(() => ['quota-progress', 'quota-warning'].map(id => {
      const meter = document.getElementById(id);
      const style = getComputedStyle(meter);
      return [meter.value, style.accentColor, style.backgroundColor];
    }))()`);
    assert.deepEqual(meters.map(([value]) => value), [63, 8]);
    assert.ok(meters.every(([, fill, track]) => fill !== "auto" && fill !== track));
    assert.notEqual(meters[0][1], meters[1][1], "The low-quota warning keeps its distinct color");
    // Inline size/paint changes on the shell must not invalidate descendant
    // meter styles. The card is identifiable from its settings row alone.
    assert.equal(await evaluate(`(() => {
      const card = document.getElementById("quota-card");
      const old = card.style.cssText;
      const read = () => [getComputedStyle(card).backgroundColor,
        getComputedStyle(document.getElementById("quota-progress")).accentColor].join("|");
      const before = read();
      try {
        card.style.cssText = "background-color:white;width:320px";
        return before === read();
      } finally { card.style.cssText = old; }
    })()`), true, "Quota colors must be independent of inline style attributes");
    const graphicChecks = ["#diagram-dark-ink", "#diagram-light-ink", "#diagram-bare img"]
      .map(selector => [selector, selector]);
    const diagramRatios = await evaluate(`(${contrastOf})(${JSON.stringify(graphicChecks)}, ${palette === "light" ? 0 : 255})`);
    assert.ok(diagramRatios.every(ratio => ratio >= 7), `${palette} native diagram contrast: ${diagramRatios}`);
    assert.equal(await evaluate("getComputedStyle(document.getElementById('diagram-unrelated-image')).backgroundColor"), "rgba(0, 0, 0, 0)");
    // A bare text node inherits from the box. The SVG still needs its original ink to choose paper.
    const nativeInk = native === "dark" ? "rgb(240, 241, 243)" : "rgb(26, 28, 31)";
    assert.deepEqual(await evaluate(`["#diagram-bare img", "#diagram-inherited", "#diagram-native"]
      .map(s => getComputedStyle(document.querySelector(s)).color)`),
      [nativeInk, nativeInk, nativeInk], "Keep the diagram ink and native card independent of wallpaper colors");
    const captions = ["#diagram-bare", "#diagram-caption", "#diagram-pending"].map(selector => [selector, "#assistant"]);
    for (const backdrop of [0, 255]) {
      const contrast = await evaluate(`(${contrastOf})(${JSON.stringify(captions)}, ${backdrop})`);
      assert.ok(contrast.every(value => value >= 4.5), `${palette} diagram captions on ${backdrop}: ${contrast}`);
    }
    const [radioContrast] = await evaluate(`(${contrastOf})([["#structured-radio", "#assistant"]], ${palette === "light" ? 0 : 255})`);
    assert.ok(radioContrast >= 3, `The radio outline has ${radioContrast} contrast`);
    assert.deepEqual(await evaluate(`(() => {
      const table = document.getElementById("structured-table");
      const reply = table.closest('[data-dil-response]').getBoundingClientRect();
      const isAligned = node => {
        const box = node.getBoundingClientRect();
        return Math.abs(box.left - reply.left) < 1 && Math.abs(box.right - reply.right) < 1;
      };
      const wide = document.getElementById("wide-structured-table");
      const scroller = wide.parentElement;
      scroller.scrollLeft = scroller.scrollWidth;
      const lastCell = wide.querySelector("td:last-child").getBoundingClientRect();
      const ctx = document.createElement("canvas").getContext("2d");
      const paintAlpha = node => {
        ctx.clearRect(0, 0, 1, 1);
        ctx.fillStyle = getComputedStyle(node).backgroundColor;
        ctx.fillRect(0, 0, 1, 1);
        return ctx.getImageData(0, 0, 1, 1).data[3];
      };
      const plain = document.getElementById("plain-markdown-table");
      const native = document.getElementById("native-table");
      const area = document.getElementById("native-table-container");
      const scroll = document.getElementById("native-table-scroll");
      const head = native.querySelector("th");
      const first = native.querySelector("td");
      const last = native.querySelector("tbody tr:last-child td:last-child");
      const card = document.getElementById("card-table");
      const viewports = [table.parentElement, plain.parentElement, scroller, scroll];
      return {
        aligned: [table, plain, native, ...viewports].every(isAligned),
        reachable: scroller.scrollLeft > 0 && lastCell.left >= reply.left - 1 && lastCell.right <= reply.right + 1,
        singleSurface: [area, table, plain, wide, native, last].every(n => paintAlpha(n) === 0)
          && viewports.every(n => paintAlpha(n) > 0 && paintAlpha(n) <= 64 && parseFloat(getComputedStyle(n).borderRadius) >= 8),
        header: paintAlpha(head) > 0 && paintAlpha(head) < 50,
        singleRule: parseFloat(getComputedStyle(first).borderBottomWidth) > 0
          && getComputedStyle(last).borderTopWidth === "0px" && getComputedStyle(last).borderBottomWidth === "0px",
        padding: parseFloat(getComputedStyle(first).paddingInlineStart) >= 8
          && getComputedStyle(first).paddingInlineStart === getComputedStyle(last).paddingInlineEnd,
        controls: getComputedStyle(area).overflow === "visible" && getComputedStyle(area.lastElementChild).position === "absolute",
        card: getComputedStyle(card).backgroundColor === "rgb(28, 42, 55)" && getComputedStyle(card).width === "125px",
      };
    })()`), { aligned: true, reachable: true, singleSurface: true, header: true, singleRule: true, padding: true,
      controls: true, card: true }, "Reply tables use a single rounded scroller without clipping native actions, cards or wide columns");
    for (const backdrop of [0, 255]) {
      const tableChecks = structuredChecks.filter(([, background]) => Array.isArray(background));
      const values = await evaluate(`(${contrastOf})(${JSON.stringify(tableChecks)}, ${backdrop})`);
      assert.ok(values.every(ratio => ratio >= 4.5), JSON.stringify({ palette, backdrop, tableContrast: values }));
    }
    if (index < 2) {
      // Match the symmetric glass gutters of desktop final responses.
      // Zoom a real scroller with an inner wrapper, leaving its action rail still.
      const layouts = await evaluate(`(() => {
        const shell = document.createElement("div");
        shell.style.cssText = "position:fixed;left:16px;top:0;width:360px;pointer-events:none";
        shell.innerHTML = '<div data-local-conversation-final-assistant><div data-markdown-text-style="assistant-message"></div></div>';
        const answer = shell.firstElementChild;
        const box = document.getElementById("native-table-container").cloneNode(true);
        for (const n of [box, ...box.querySelectorAll("[id]")]) n.removeAttribute("id");
        const viewport = box.firstElementChild;
        const action = box.lastElementChild;
        const body = box.querySelector("tbody");
        body.querySelector("td:nth-child(2)").style.minWidth = "570px";
        answer.firstElementChild.append(box);
        document.body.append(shell);
        const results = [];
        try {
          for (const zoom of [.8, 1, 1.1, 1.2, 1.5]) {
            shell.style.zoom = zoom;
            viewport.scrollLeft = 0;
            const actionX = action.getBoundingClientRect().x;
            const outer = answer.getBoundingClientRect();
            const rect = viewport.getBoundingClientRect();
            const left = rect.left - outer.left;
            const right = outer.right - rect.right;
            viewport.scrollLeft = viewport.scrollWidth;
            const end = body.querySelector("tr:last-child td:last-child").getBoundingClientRect();
            results.push({ zoom, insets: left > 4 && Math.abs(left - right) < 1,
              accessible: viewport.scrollLeft > 0 && end.left >= rect.left && end.right <= rect.right + 1,
              corners: parseFloat(getComputedStyle(viewport).borderRadius) >= 8 && getComputedStyle(viewport).overflowX === "auto",
              fixed: Math.abs(action.getBoundingClientRect().x - actionX) < .5 });
          }
          return results;
        } finally { shell.remove(); }
      })()`);
      assert.ok(layouts.every(r => r.insets && r.accessible && r.corners && r.fixed), JSON.stringify(layouts));
    }
    assert.equal(await evaluate("document.getElementById('structured-submit-disabled').disabled"), true);
    assert.equal(await evaluate("document.getElementById('structured-submit-aria-disabled').getAttribute('aria-disabled')"), "true");
    const submitFill = await evaluate(quizFill);
    assert.notEqual(submitFill, await evaluate("getComputedStyle(document.getElementById('structured-submit-disabled'), '::before').backgroundColor"));
    assert.equal(await evaluate("getComputedStyle(document.getElementById('structured-unrelated-button'), '::before').backgroundColor"), "rgb(26, 28, 31)");
    await command("CSS.forcePseudoState", { nodeId: quizButton, forcedPseudoClasses: ["hover"] });
    assert.notEqual(await evaluate(quizFill), submitFill);
    const [hoverRatio] = await evaluate(`(${contrastOf})(${JSON.stringify(quizChecks.slice(0, 1))}, 255)`);
    assert.ok(hoverRatio >= 4.5, `Quiz submit hover contrast: ${hoverRatio}`);
    await command("CSS.forcePseudoState", { nodeId: quizButton, forcedPseudoClasses: [] });
    assert.equal(await evaluate('getComputedStyle(document.querySelector("#empty-list > div")).opacity'), "1");
    const nativeRatios = await evaluate(`(${contrastOf})(${JSON.stringify(nativeControlChecks)}, ${palette === "light" ? 0 : 255})`);
    assert.ok(nativeRatios.every((ratio) => ratio >= 4.5), `${palette} native control contrast: ${nativeRatios}`);
    const featureRatios = await evaluate(`(${contrastOf})(${JSON.stringify(featureChecks)}, ${palette === "light" ? 0 : 255})`);
    for (const backdrop of [0, 255]) {
      assert.deepEqual(await evaluate(`(() => {
        const card = document.getElementById("dot-question");
        const [chosen, other] = card.querySelectorAll("button");
        const fill = n => getComputedStyle(n).backgroundColor;
        return [fill(card) === fill(document.getElementById("pet-reply")), fill(chosen) !== fill(other),
          chosen.disabled && other.disabled, getComputedStyle(other).opacity];
      })()`), [true, true, true, "1"], "Dot answers retain selection and readability after submission");
      const messagingRatios = await evaluate(`(${contrastOf})(${JSON.stringify([...messagingChecks, ...processChecks])}, ${backdrop})`);
      assert.ok(messagingRatios.every(ratio => ratio >= 4.5), JSON.stringify({ palette, backdrop, messagingRatios }));
      const approvalRatios = await evaluate(`(${contrastOf})(${JSON.stringify(approvalChecks)}, ${backdrop})`);
      assert.ok(approvalRatios.every(ratio => ratio >= 4.5), JSON.stringify({ palette, backdrop, approvalRatios }));
    }
    assert.ok(featureRatios.every((ratio) => ratio >= 4.5), `${palette} feature page contrast: ${featureRatios}`);
    await evaluate(`${active}.setStudioPaletteMode(1)`);
    assert.equal(await evaluate("document.documentElement.hasAttribute('data-dream-wallpaper-palette')"), false);
    assert.notEqual(await evaluate("getComputedStyle(document.getElementById('page-canvas')).backgroundColor"),
      "rgba(0, 0, 0, 0)", "Following the native text palette must keep the wallpaper backing");
    assert.notEqual(await evaluate("getComputedStyle(document.getElementById('file-viewer')).backgroundColor"),
      "rgba(0, 0, 0, 0)", "Following the native palette must keep the Markdown backing too");
    assert.equal(await evaluate("getComputedStyle(document.getElementById('native-table-scroll')).backgroundColor"),
      "rgba(0, 0, 0, 0)", "Disabling the wallpaper palette removes the table tint");
    assert.equal(await evaluate("getComputedStyle(document.querySelector('#study-light [data-learning-block]')).getPropertyValue('--ds-study-paper')"),
      "", "Disabling the palette returns mounted learning cards to native colors");
    assert.equal(await evaluate("getComputedStyle(document.getElementById('structured-paragraph')).color"),
      native === "dark" ? "rgb(240, 241, 243)" : "rgb(26, 28, 31)");
    assert.equal(await evaluate("getComputedStyle(document.getElementById('diagram-bare')).color"), nativeInk,
      "Disabling the wallpaper palette restores the native diagram caption");
    assert.equal(await evaluate("getComputedStyle(document.getElementById('root')).color"),
      native === "dark" ? "rgb(255, 255, 255)" : "rgb(16, 16, 16)");
    const nativeQuizRatios = await evaluate(`(${contrastOf})(${JSON.stringify(quizChecks)}, ${native === "dark" ? 255 : 0})`);
    assert.ok(nativeQuizRatios.every(ratio => ratio >= 4.5), `Native ${native} quiz contrast: ${nativeQuizRatios}`);
  }
  // A recycled preview may change modes without remounting the viewer or its header.
  const fileSwitch = await evaluate(`(async () => {
    const viewer = document.getElementById("static-viewer"), header = viewer.querySelector("header");
    const body = viewer.querySelector("[data-selected-text-overlay-target]");
    const matches = async expected => {
      for (let i = 0; i < 50; i++) {
        if ([viewer, header].every(el =>
          (getComputedStyle(el).backgroundColor !== "rgba(0, 0, 0, 0)") === expected)) return true;
        await new Promise(resolve => setTimeout(resolve, 30));
      }
      return false;
    };
    const original = body.className;
    body.className = "text-size-chat";
    const clear = await matches(false);
    body.className = original;
    const restored = await matches(true);
    body.dataset.pageDocumentCanvas = "true";
    const separate = await matches(false) && getComputedStyle(body).backgroundColor !== "rgba(0, 0, 0, 0)";
    delete body.dataset.pageDocumentCanvas;
    return { clear, restored, separate, ready: await matches(true) };
  })()`);
  assert.deepEqual(fileSwitch, { clear: true, restored: true, separate: true, ready: true });
  const documentPaint = await evaluate(`(() => {
    const pane = document.getElementById("page-pane"), canvas = document.getElementById("page-canvas");
    const scroll = canvas.firstElementChild, style = getComputedStyle(canvas);
    const glass = { enabled: true, sidebar: false, titlebar: false, blur: 12, gloss: 80 };
    ${active}.setStudioGlass(glass);
    const blurred = style.backdropFilter.includes("blur(12px)");
    const aligned = [280, 470].every(width => {
      pane.style.width = width + "px";
      const before = canvas.getBoundingClientRect();
      scroll.scrollTop = width / 4;
      const after = canvas.getBoundingClientRect();
      return after.width === pane.getBoundingClientRect().width && after.top === before.top &&
        after.height === scroll.getBoundingClientRect().height && scroll.scrollTop > 0;
    });
    const layers = [...pane.querySelectorAll("*")].filter(el => getComputedStyle(el).backdropFilter !== "none");
    const viewer = document.getElementById("file-viewer"), fileStyle = getComputedStyle(viewer);
    const header = viewer.querySelector("header"), scroller = viewer.querySelector("#file-scroll");
    const ctx = document.createElement("canvas").getContext("2d");
    ctx.fillStyle = getComputedStyle(header).backgroundColor;
    ctx.fillRect(0, 0, 1, 1);
    const box = viewer.getBoundingClientRect(), head = header.getBoundingClientRect();
    scroller.scrollTop = 172;
    const fixed = scroller.scrollTop === 172 && box.top === viewer.getBoundingClientRect().top &&
      box.width === scroller.getBoundingClientRect().width && head.top === header.getBoundingClientRect().top &&
      ctx.getImageData(0, 0, 1, 1).data[3] === 255;
    const glassFile = fileStyle.backdropFilter.includes("blur(12px)");
    viewer.querySelector(".ProseMirror").contentEditable = "false";
    const readOnly = fileStyle.backdropFilter.includes("blur(12px)");
    const untouched = ["#image-viewer", "#image-viewer header", "#page-sibling"].every(selector =>
      getComputedStyle(document.querySelector(selector)).backgroundColor === "rgba(0, 0, 0, 0)");
    ${active}.setStudioGlass({ ...glass, enabled: false });
    const preview = document.getElementById("static-viewer");
    const off = [style, fileStyle, getComputedStyle(preview)].every(s =>
      s.backdropFilter === "none" && s.backgroundColor !== "rgba(0, 0, 0, 0)");
    ${active}.setStudioGlass({ ...glass, sidebar: true, titlebar: true });
    return { blurred, aligned, single: layers.length === 3 && layers[0] === canvas &&
        layers[1] === viewer && layers[2] === preview,
      off, fixed, glassFile, readOnly, untouched };
  })()`);
  assert.deepEqual(documentPaint, { blurred: true, aligned: true, single: true, off: true,
    fixed: true, glassFile: true, readOnly: true, untouched: true });
  const drawerPaint = await evaluate(`(() => {
    const pane = document.querySelector("#floating-drawer aside"), style = getComputedStyle(pane);
    const ctx = document.createElement("canvas").getContext("2d");
    const read = () => {
      ctx.clearRect(0, 0, 1, 1);
      ctx.fillStyle = style.backgroundColor;
      ctx.fillRect(0, 0, 1, 1);
      return [ctx.getImageData(0, 0, 1, 1).data[3] >= 234, style.backdropFilter, getComputedStyle(pane.firstElementChild).backdropFilter];
    };
    const base = { enabled: true, sidebar: true, titlebar: true, blur: 12, gloss: 80 };
    const paints = [{}, { regions: { sidebar: { blur: 7, transparency: 90 } } }, { sidebar: false }, { enabled: false }]
      .map(change => ${active}.setStudioGlass({ ...base, ...change }) && read());
    ${active}.setStudioGlass(base);
    return paints;
  })()`);
  assert.deepEqual(drawerPaint, [
    [true, "blur(18px) saturate(1.12)", "none"], [true, "blur(7px) saturate(1.12)", "none"],
    [true, "none", "none"], [true, "none", "none"],
  ]);
  await evaluate("document.getElementById('floating-drawer').remove()");
  await checkOrbitPalette(evaluate);
  await evaluate(`document.getElementById("page-pane").remove();
    document.getElementById("output-frame").remove();
    document.getElementById("structured-fixture").remove();
    document.getElementById("messaging-fixture").remove();
    document.getElementById("process-fixture").remove();
    document.getElementById("usage-scroll").remove();
    document.getElementById("assistant").style.removeProperty("width")`);
  const effortFixture = `
    <div id="effort-popup" role="menu" style="position:fixed">
      <div data-model-picker-view="simple">
        <span id="effort-caption" style="color:light-dark(var(--blue-600,#0156a4),var(--blue-100,#99ceff))">High</span>
        <span id="persistent-caption" style="color:var(--color-text-persistent,#be95fa)">Persistent</span>
        <div data-model-picker-power-slider>
          <span id="effort-range" style="color:var(--blue-400,#0285ff);background:currentColor"></span>
          <span id="effort-tick" class="Tick-fixture" data-selected="true" data-locked="false"
            style="background:currentColor"></span>
          <span id="effort-handle" style="color:var(--color-control-thumb-foreground,#6b6c7a);background:var(--white,#fff)">∞</span>
        </div>
      </div>
    </div>`;
  await evaluate(`document.body.insertAdjacentHTML("beforeend", ${JSON.stringify(effortFixture)})`);
  const appliedColors = [];
  for (const wallpaper of [blue, blueAlt]) {
    await applyToSession(session, wallpaper);
    appliedColors.push(await evaluate(`(async () => {
      ${active}.setStudioPaletteMode(0);
      for (let i = 0; i < 40 && !${active}.analysis; i++) await new Promise(r => setTimeout(r, 25));
      return {
        shell: document.documentElement.dataset.dreamWallpaperPalette,
        colors: ["#composer", "aside", "aside button", "#send", "#popup", "#settings", "#effort-range"].map(selector => {
          const ctx = document.createElement("canvas").getContext("2d");
          ctx.fillStyle = getComputedStyle(document.querySelector(selector)).backgroundColor;
          ctx.fillRect(0, 0, 1, 1);
          return [...ctx.getImageData(0, 0, 1, 1).data];
        }),
        text: getComputedStyle(document.getElementById("root")).color,
      };
    })()`));
    session.studioPayload = wallpaper;
  }
  assert.deepEqual(appliedColors.map(({ shell }) => shell), ["dark", "dark"]);
  for (const [[red1, , blue1], [red2, , blue2]] of appliedColors[0].colors.map((color, index) => [color, appliedColors[1].colors[index]])) {
    assert.ok(blue1 > red1 + 10 && red2 > blue2 + 10, JSON.stringify(appliedColors));
  }
  assert.notEqual(appliedColors[0].text, appliedColors[1].text);
  assert.equal(await evaluate("window.draftMarker === document.getElementById('draft')"), true);
  const homeFixture = `
    <div id="home-readability-fixture" role="main">
      <span data-testid="home-icon"></span>
      <div class="heading-xl"><span id="home-greeting" class="group/title text-default">What are we building?</span></div>
      <button id="home-project" class="text-default" data-composer-navigation-target="workspace-project">Project</button>
      <button id="home-permissions" data-composer-navigation-target="permissions"><span class="text-warning">Full access</span></button>
    </div>`;
  await evaluate(`document.querySelector("main").insertAdjacentHTML("beforeend", ${JSON.stringify(homeFixture)})`);
  await evaluate("new Promise(resolve => setTimeout(resolve, 110))");
  const homeChecks = [
    ["#home-greeting", "#home-greeting"],
    ["#home-project", "#home-project"],
    ["#home-permissions span", "#home-permissions"],
  ];
  const { root: { nodeId: rootNode } } = await command("DOM.getDocument");
  const { nodeId: menuRow } = await command("DOM.querySelector", { nodeId: rootNode, selector: "#add-menu button.menu-row-opacity" });
  const { nodeId: questionOption } = await command("DOM.querySelector", { nodeId: rootNode, selector: '#question-card [aria-checked="false"]' });
  const fileCardNodes = await Promise.all(fileCardChecks.map(async ([selector], index) => {
    const { nodeId } = await command("DOM.querySelector", { nodeId: rootNode, selector });
    return { nodeId, forcedPseudoClasses: [index === 0 ? "focus-visible" : "hover"] };
  }));
  const fileCardFills = `(${JSON.stringify(fileCardChecks)}).map(([selector]) =>
    getComputedStyle(document.querySelector(selector)).backgroundColor)`;
  const effortChecks = [["#effort-caption", "#effort-popup"], ["#persistent-caption", "#effort-popup"],
    ["#effort-handle", "#effort-handle"], ["#effort-range", "#effort-popup"], ["#effort-tick", "#effort-range"]];
  const effortPalette = `['effort-caption', 'persistent-caption', 'effort-range', 'effort-tick', 'effort-handle']
    .map(id => getComputedStyle(document.getElementById(id)).color)`;
  const effortColors = [];
  // Sample actual surfaces: nearby pinks previously collapsed to the same material.
  const swatches = ["#551926", "#875559", "#F74888", "#E59AA5", "#FAE5E6"];
  const swatchChecks = [...checks, ["#send", "#send"], ["#current-thread", "#current-thread"],
    ...nativeControlChecks, ...homeChecks];
  const sampleSwatch = `(() => {
    const canvas = document.createElement("canvas");
    canvas.width = canvas.height = 1;
    const ctx = canvas.getContext("2d");
    const surfaces = ["aside", "#composer", "#current-thread"].map(selector => {
      const style = getComputedStyle(document.querySelector(selector));
      ctx.clearRect(0, 0, 1, 1);
      ctx.fillStyle = style.backgroundColor;
      ctx.fillRect(0, 0, 1, 1);
      return [...ctx.getImageData(0, 0, 1, 1).data];
    });
    return { shell: document.documentElement.dataset.dreamWallpaperPalette, surfaces };
  })()`;
  await evaluate(`document.querySelector("aside").insertAdjacentHTML("beforeend",
    '<div id="current-thread" data-app-action-sidebar-thread-row aria-current="page">Current</div>');
    window.swatchDocumentMarker = document;
    window.swatchRendererMarker = ${active}`);
  for (const [mode, lockedShell] of [[0, null], [2, "light"], [3, "dark"]]) {
    await evaluate(`${active}.setStudioPaletteMode(${mode}, null)`);
    const automatic = await evaluate(sampleSwatch);
    const samples = [];
    for (const color of swatches) {
      assert.equal(await evaluate(`${active}.setStudioPaletteMode(${mode}, ${JSON.stringify(color)})`), true);
      const sample = await evaluate(sampleSwatch);
      if (lockedShell) assert.equal(sample.shell, lockedShell, `Mode ${mode}, ${color} stays ${lockedShell}`);
      const ratios = await evaluate(`(${contrastOf})(${JSON.stringify(swatchChecks)}, ${sample.shell === "light" ? 0 : 255})`);
      assert.ok(ratios.every(ratio => ratio >= 4.5), `Swatch ${color} mode ${mode} contrast: ${ratios}`);
      samples.push(sample);
    }
    if (mode === 0) {
      assert.deepEqual(samples.slice(0, 2).map(sample => sample.shell), ["dark", "dark"]);
      assert.deepEqual(samples.slice(3).map(sample => sample.shell), ["light", "light"]);
    }
    for (const [index, name] of ["sidebar", "composer", "current thread"].entries()) {
      const colors = samples.map(sample => sample.surfaces[index]);
      assert.ok(colors.every(color => color[3] > 0), `${name} must have a visible material: ${JSON.stringify(colors)}`);
      assert.equal(new Set(colors.map(color => color.slice(0, 3).join(","))).size, swatches.length,
        `Mode ${mode} ${name} must distinguish all five swatches: ${JSON.stringify(colors)}`);
      assert.ok(colors[3].slice(0, 3).some((channel, i) => Math.abs(channel - colors[4][i]) >= 10),
        `Mode ${mode} ${name} must visibly distinguish the two light pinks: ${JSON.stringify(colors)}`);
    }
    await evaluate(`${active}.setStudioPaletteMode(${mode}, null)`);
    assert.deepEqual(await evaluate(sampleSwatch), automatic, `Clearing mode ${mode} restores its wallpaper colors`);
  }
  assert.equal(await evaluate(`document === window.swatchDocumentMarker &&
    ${active} === window.swatchRendererMarker &&
    document.getElementById('draft') === window.draftMarker &&
    !document.documentElement.hasAttribute('data-dream-picked-color')`), true,
    "Clearing swatches keeps the document, draft and renderer and removes manual styling");
  await evaluate(`document.getElementById("current-thread").remove();
    delete window.swatchDocumentMarker;
    delete window.swatchRendererMarker;
    ${active}.setStudioPaletteMode(0, null)`);
  for (const [mode, shell] of [[2, "light"], [3, "dark"]]) {
    await evaluate(`${active}.setStudioPaletteMode(${mode})`);
    assert.equal(await evaluate("document.documentElement.dataset.dreamWallpaperPalette"), shell);
    assert.equal(await evaluate("document.documentElement.hasAttribute('data-dream-wallpaper-colors')"), true);
    const ratios = await evaluate(`(${contrastOf})(${JSON.stringify([...checks, ["#send", "#send"], ...nativeControlChecks, ...featureChecks, ...homeChecks])}, ${shell === "light" ? 0 : 255})`);
    assert.ok(ratios.every((ratio) => ratio >= 4.5), `Fixed ${shell} color contrast: ${ratios}`);
    const sliderRatios = await evaluate(`(${contrastOf})(${JSON.stringify(effortChecks)}, ${shell === "light" ? 0 : 255})`);
    assert.ok(sliderRatios.every((ratio, i) => ratio >= (i < 3 ? 4.5 : 3)), `Fixed ${shell} effort control contrast: ${sliderRatios}`);
    const palette = await evaluate(effortPalette);
    const tint = "document.documentElement.style.getPropertyValue('--ds-wallpaper-accent')";
    const automatic = await evaluate(tint);
    const chosen = new Set();
    for (const color of ["#000000", "#ffffff", "#c29bb5", "#ff0000", "#ffff00", "#00ff00", "#0000ff"]) {
      assert.equal(await evaluate(active + ".setStudioPaletteMode(" + mode + "," + JSON.stringify(color) + ")"), true);
      chosen.add(await evaluate(tint));
      const ratios = await evaluate("(" + contrastOf + ")(" +
        JSON.stringify([...checks, ["#send", "#send"], ...nativeControlChecks, ...homeChecks, ...effortChecks.slice(0, 3)]) +
        ", " + (shell === "light" ? 0 : 255) + ")");
      assert.ok(ratios.every(ratio => ratio >= 4.5), "Selected " + shell + " " + color + " contrast: " + ratios);
    }
    assert.equal(chosen.size, 7, "Very light, dark, neutral and saturated swatches remain distinguishable");
    const blue = await evaluate(tint);
    assert.equal(await evaluate(active + ".setStudioPaletteMode(" + mode + ", 'red;opacity:0')"), false);
    assert.equal(await evaluate(tint), blue);
    await evaluate(active + ".setStudioPaletteMode(" + mode + ", null)");
    assert.equal(await evaluate(tint), automatic, "Clearing a swatch must restore the original theme");
    assert.equal(palette[0], palette[1], "Normal and persistent effort highlights use the wallpaper palette");
    assert.notEqual(palette[2], "rgb(2, 133, 255)");
    effortColors.push(palette);
    for (const pseudo of ["hover", "focus"]) {
      await command("CSS.forcePseudoState", {nodeId: menuRow, forcedPseudoClasses: [pseudo]});
      const row = "#add-menu button.menu-row-opacity";
      const checks = [[row, ["#add-menu", row]], [row + " .text-tertiary", ["#add-menu", row]]];
      assert.notEqual(await evaluate(`getComputedStyle(document.querySelector('${row}')).backgroundColor`), "rgba(0, 0, 0, 0)");
      for (const backdrop of [0, 255]) {
        const ratios = await evaluate(`(${contrastOf})(${JSON.stringify(checks)}, ${backdrop})`);
        assert.ok(ratios.every(ratio => ratio >= 4.5), `${shell} ${pseudo} suggestion contrast: ${ratios}`);
      }
      await command("CSS.forcePseudoState", {nodeId: menuRow, forcedPseudoClasses: []});
    }
    const menus = await evaluate(`(() => {
      const state = ${active};
      const prefs = {enabled:true, sidebar:true, titlebar:true, blur:15, gloss:90};
      const anchor = document.getElementById('add-anchor');
      const panel = document.getElementById('add-menu');
      const scroll = panel.firstElementChild;
      const ctx = document.createElement('canvas').getContext('2d');
      const paint = n => {
        ctx.clearRect(0,0,1,1);
        ctx.fillStyle = getComputedStyle(n).backgroundColor;
        ctx.fillRect(0,0,1,1);
        return [...ctx.getImageData(0,0,1,1).data];
      };
      const clear = n => !paint(n)[3] && getComputedStyle(n).backdropFilter === 'none';
      const result = [];
      try {
        for (const enabled of [true, false, true]) {
          state.setStudioGlass({...prefs, enabled});
          for (const zoom of [1.1, 1.2, ...Array.from({length:26}, (_, i) => (i + 5) / 10), 1]) {
            anchor.style.zoom = zoom;
            scroll.scrollTop = 0;
            const top = scroll.getBoundingClientRect().top;
            scroll.scrollTop = 18;
            const paper = paint(panel);
            const surfaces = [panel, document.getElementById('legacy-mention'), document.getElementById('floating-picker')];
            const headers = [...panel.querySelectorAll('header')];
            const row = panel.querySelector('.menu-row-opacity');
            const checks = {
              surface: surfaces.every(n => paint(n)[3] === (enabled ? 240 : 255)
                && getComputedStyle(n).backdropFilter.includes('blur') === enabled),
              single: [anchor, anchor.firstElementChild, scroll, document.getElementById('unrelated-surface'),
                ...document.querySelectorAll('#legacy-mention [role=listbox], #floating-picker [role=listbox]')].every(clear),
              clipped: getComputedStyle(panel).borderRadius === '16px' && getComputedStyle(panel).overflow === 'hidden',
              sticky: scroll.scrollTop > 0 && Math.abs(headers[0].getBoundingClientRect().top - top) < 1
                && headers.every(h => paint(h)[3] === 255 && paint(h).slice(0,3).every((v,i) => Math.abs(v-paper[i]) <= 1)),
              fade: getComputedStyle(scroll).maskImage.includes('4px'),
              emphasis: getComputedStyle(row).opacity === '1' && paint(panel.querySelector('.bg-secondary-ghost-hover'))[3] > 0
                && getComputedStyle(panel.querySelector('button:disabled')).opacity === '0.75',
            };
            if (!Object.values(checks).every(Boolean)) result.push({enabled,zoom,paper,checks});
          }
        }
      } finally {
        anchor.style.removeProperty('zoom');
        scroll.scrollTop = 0;
        state.setStudioGlass(prefs);
      }
      return result;
    })()`);
    assert.deepEqual(menus, [], shell + " suggestion and floating menu glass");
    assert.deepEqual(await evaluate(`(async () => {
      const copy = document.getElementById("add-anchor").cloneNode(true);
      const panel = copy.querySelector("#add-menu");
      const list = panel.firstElementChild;
      const inner = document.createElement("div");
      // A fresh in-pane tree must not inherit the original cached predicates.
      for (const node of [copy, ...copy.querySelectorAll("*")]) {
        node.removeAttribute("id");
        for (const key of node.getAttributeNames()) if (key.startsWith("data-dream-has-")) node.removeAttribute(key);
      }
      panel.append(inner);
      inner.append(list);
      document.querySelector("main[data-app-shell-main-surface]").append(copy);
      try {
        await new Promise(resolve => setTimeout(resolve, 110));
        return [getComputedStyle(panel).backgroundColor !== 'rgba(0, 0, 0, 0)',
          getComputedStyle(panel).backdropFilter.includes("blur"),
          getComputedStyle(inner).backgroundColor, getComputedStyle(inner).backdropFilter];
      } finally { copy.remove(); }
    })()`), [true, true, "rgba(0, 0, 0, 0)", "none"], "In-pane menu has one surface across nested wrappers");
    assert.ok(await evaluate(`(() => {
      const shells = ["diff-shell", "attachment-shell"].map(id => document.getElementById(id));
      const transparent = "rgba(0, 0, 0, 0)";
      return shells.every(shell => {
        const s = getComputedStyle(shell);
        return s.backgroundColor !== transparent && s.boxShadow === "none" && parseFloat(s.borderWidth) > 0 &&
          [...shell.querySelectorAll('[class*="turn-diff"], [class*="resource-card"]')].every(child => {
            const inner = getComputedStyle(child);
            return inner.boxShadow === "none" && inner.backgroundColor === transparent;
          });
      }) && getComputedStyle(shells[0].lastElementChild).borderTopWidth === "1px";
    })()`), "Only the outer card has a surface and stroke, and file dividers survive");
    const normalFills = await evaluate(fileCardFills);
    await Promise.all(fileCardNodes.map(node => command("CSS.forcePseudoState", node)));
    const activeFills = await evaluate(fileCardFills);
    assert.ok(activeFills.every((fill, index) => fill !== normalFills[index]), "File card focus and hover have a visible fill");
    const activeRatios = await evaluate(`(${contrastOf})(${JSON.stringify(fileCardChecks)}, ${shell === "light" ? 0 : 255})`);
    assert.ok(activeRatios.every(ratio => ratio >= 4.5), `Fixed ${shell} file card action contrast: ${activeRatios}`);
    await Promise.all(fileCardNodes.map(({ nodeId }) => command("CSS.forcePseudoState", { nodeId, forcedPseudoClasses: [] })));
    for (const backdrop of [0, 255]) {
      const ratios = await evaluate(`(${contrastOf})(${JSON.stringify(questionCardChecks)}, ${backdrop})`);
      assert.ok(ratios.every(ratio => ratio >= 4.5), `Fixed ${shell} question card on ${backdrop}: ${ratios}`);
    }
    await command("CSS.forcePseudoState", { nodeId: questionOption, forcedPseudoClasses: ["hover"] });
    try {
      const highlighted = await evaluate(`(${contrastOf})(${JSON.stringify(questionCardChecks)}, ${shell === "light" ? 0 : 255})`);
      assert.ok(highlighted.every(ratio => ratio >= 4.5), `Hovered ${shell} question: ${highlighted}`);
      assert.ok(await evaluate(`[...document.querySelectorAll("#question-card .text-secondary-solid")].every(badge =>
        getComputedStyle(badge).color === getComputedStyle(document.querySelector("#question-card")).color)`),
        "Recommendation badges follow the question foreground even when native and wallpaper themes disagree");
    } finally {
      await command("CSS.forcePseudoState", { nodeId: questionOption, forcedPseudoClasses: [] });
    }
    assert.deepEqual(await evaluate(`(() => {
      const card = document.querySelector('#question-card');
      const send = document.querySelector('#question-send');
      const panel = getComputedStyle(card);
      const disabled = getComputedStyle(send);
      const disabledFill = disabled.backgroundColor;
      const opacity = disabled.opacity;
      send.disabled = false;
      const enabledFill = disabled.backgroundColor;
      send.disabled = true;
      return [panel.borderRadius, panel.backdropFilter.includes('blur'), opacity, disabledFill !== enabledFill];
    })()`), ["24px", true, "1", true]);
    const enabledSendRatio = await evaluate(`(() => {
      const send = document.querySelector('#question-send');
      send.disabled = false;
      try { return (${contrastOf})([["#question-send span", "#question-send"]], 255)[0]; }
      finally { send.disabled = true; }
    })()`);
    assert.ok(enabledSendRatio >= 4.5, `Fixed ${shell} enabled question send contrast: ${enabledSendRatio}`);
  }
  await evaluate(`${active}.setStudioGlass({ enabled: false, sidebar: true, titlebar: true, blur: 15, gloss: 90 })`);
  assert.equal(await evaluate("getComputedStyle(document.getElementById('question-card')).backdropFilter"), "none");
  const noBlurRatios = await evaluate(`(${contrastOf})(${JSON.stringify(questionCardChecks)}, 255)`);
  assert.ok(noBlurRatios.every(ratio => ratio >= 4.5), `Question card without blur: ${noBlurRatios}`);
  await evaluate(`${active}.setStudioGlass({ enabled: true, sidebar: true, titlebar: true, blur: 15, gloss: 90 })`);
  await evaluate(`${active}.setStudioPaletteMode(1)`);
  assert.equal(await evaluate("document.documentElement.hasAttribute('data-dream-wallpaper-colors')"), false);
  assert.notDeepEqual(effortColors[0], effortColors[1], "Effort colors update when switching wallpaper appearance");
  assert.equal((await evaluate(effortPalette))[2], "rgb(2, 133, 255)", "Disabling wallpaper colors restores the native effort range");
  await evaluate("document.getElementById('effort-popup').remove()");
  assert.equal(await evaluate("getComputedStyle(document.getElementById('send')).backgroundColor"), "rgb(255, 255, 255)");
  assert.equal(await evaluate("getComputedStyle(document.getElementById('mode-track')).backgroundColor"), "rgb(246, 246, 246)");
  await evaluate("document.getElementById('native-control-fixture').remove()");
  await evaluate("document.getElementById('home-readability-fixture').remove()");
  await evaluate(`(() => {
    const frame = document.getElementById("root");
    const automation = document.createElement("button");
    automation.setAttribute("data-sidebar-destination", "builtin:automations");
    automation.setAttribute("data-selected", "");
    frame.prepend(automation);
    document.querySelector("[data-app-shell-inline-page-header]").removeAttribute("data-app-shell-inline-page-header");
  })()`);
  assert.equal(await evaluate("getComputedStyle(document.getElementById('feature-fixture'), '::before').content"), '""');
  await evaluate("document.getElementById('feature-fixture').setAttribute('data-app-shell-workspace-layout', 'split')");
  assert.equal(await evaluate("getComputedStyle(document.getElementById('feature-fixture'), '::before').content"), "none");
  await evaluate("document.getElementById('feature-fixture').remove();document.querySelector('[data-sidebar-destination=\\'builtin:automations\\']').remove()");
  const blank = await makePayload("cleared", "blank.png", await readFile(new URL("../assets/blank.png", import.meta.url)));
  await evaluate(`document.getElementById("root").insertAdjacentHTML("beforeend", ${JSON.stringify(pageFixture)})`);
  await applyToSession(session, blank);
  assert.deepEqual(await evaluate(`(() => {
    const page = getComputedStyle(document.getElementById("page-canvas"));
    return [page.backgroundColor, page.backdropFilter];
  })()`), ["rgba(0, 0, 0, 0)", "none"], "Clearing wallpaper restores the document without a tinted layer");
  assert.ok(await evaluate(`["#file-viewer", "#file-viewer header", "#static-viewer", "#static-viewer header"].every(selector => {
    const style = getComputedStyle(document.querySelector(selector));
    return style.backgroundColor === "rgba(0, 0, 0, 0)" && style.backdropFilter === "none";
  })`), "Clearing wallpaper removes the file glass and the floating title backing");
  await evaluate("document.getElementById('page-pane').remove()");
  const themed = await makePayload("full-appearance", "bg.png", Buffer.from(await picture("#56c452"), "base64"),
    { opacity: 0.5 }, { ui: "full", colors: { panelAlt: "#10272ccd" } });
  await applyToSession(session, themed);
  assert.ok(await evaluate(`(() => {
    const art = document.documentElement.style.getPropertyValue("--dream-skin-art");
    return art.startsWith("-webkit-cross-fade") && CSS.supports("background-image", art);
  })()`));
  assert.deepEqual(await evaluate(`(() => {
    const overlay = document.createElement("div");
    overlay.dataset.composerOverlayFloatingUi = "true";
    overlay.innerHTML = '<div style="display:contents"><div class="bg-surface-elevated-secondary rounded-[var(--radius-suggestion-menu)]" ' +
      'style="background:var(--color-surface-elevated-secondary)"><div data-mention-list-scroll-area></div></div></div>';
    document.body.append(overlay);
    try {
      const panel = overlay.firstElementChild.firstElementChild;
      const ctx = document.createElement("canvas").getContext("2d");
      ctx.fillStyle = getComputedStyle(panel).backgroundColor;
      ctx.fillRect(0,0,1,1);
      return [getComputedStyle(overlay).backdropFilter, getComputedStyle(panel).backdropFilter,
        getComputedStyle(panel.firstElementChild).backdropFilter, ctx.getImageData(0,0,1,1).data[3]];
    } finally { overlay.remove(); }
  })()`), ["none", "blur(24px)", "none", 205], "Full themes keep the uploaded panel alpha with a single blur");
  await applyToSession(session, blueAlt);
  // Two 1×1 frames with a looping GIF animation. Sample rendered pixels
  // rather than assuming an accepted image URL animated.
  const gif = Buffer.from("47494638396101000100800000ff00000000ff21ff0b4e45545343415045322e30030100000021f904000a0000002c000000000100010000020244010021f904000a0000002c00000000010001000002024c01003b", "hex");
  const animated = await makePayload("animated-image", "bg.gif", gif);
  await applyToSession(session, animated);
  const frames = new Set();
  for (let n = 0; n < 8 && frames.size < 2; n++) {
    frames.add((await screenPixel()).join(","));
    await new Promise((ready) => setTimeout(ready, 65));
  }
  assert.equal(frames.size, 2, "The wallpaper should keep the GIF's animation");
  await applyToSession(session, blueAlt);
  await assert.rejects(() => applyToSession(session, {
    ...blue, artDataUrl: "data:image/png;base64,eA==",
  }), /wallpaper could not be decoded/);
  assert.equal(await evaluate(`${active}.themeId`), "blue-alt");
  // Synthetic 64x36 VP8 test pattern, generated with FFmpeg testsrc2 (no user media).
  const video = await readFile(resolve("windows/tests/fixtures/studio-color-bars.webm"));
  // A superseded transfer must release its stream even if it is partway
  // through commit. An incomplete or malformed transfer cannot replace art.
  const mediaStage = await beginVideoStage(session, "cancelled", video.length);
  assert.equal(await evaluate(`${mediaStage}.beginMedia({ mime:"video/webm", size:${video.length} })`), true);
  assert.equal(await evaluate(`${mediaStage}.appendMedia("%%%")`), false);
  assert.equal(await evaluate(`${mediaStage}.appendMedia("YQ==")`), true);
  assert.equal(await evaluate(`${mediaStage}.commitMedia()`), false);
  await disposeVideoStage(session);
  assert.equal(await evaluate(`Boolean(${mediaStage})`), false);
  await beginVideoStage(session, "late", video.length);
  assert.equal(await evaluate(`(async () => {
    const stage = ${mediaStage};
    stage.beginMedia({ mime: "video/webm", size: ${video.length} });
    stage.appendMedia(${JSON.stringify(video.toString("base64"))});
    const pending = stage.commitMedia();
    stage.dispose();
    return await pending || Boolean(stage.take("late"));
  })()`), false, "Disposing a pending blob cannot leave a live video");
  const moving = await makePayload("moving", "bg.webm", video, { type: "video" });
  const badVideo = await makePayload("bad-video", "bg.webm", Buffer.from([0x1a, 0x45, 0xdf, 0xa3, 0, 0, 0, 0]), { type: "video" });
  await applyToSession(session, moving);
  assert.equal(await evaluate(`${active}.themeId`), "moving");
  assert.equal(await evaluate(`(() => {
    const backing = document.querySelector('${backingSelector}').cloneNode(false);
    document.querySelector('[data-app-shell-workspace-row]').append(backing);
    try { return getComputedStyle(backing, '::before').backgroundColor; }
    finally { backing.remove(); }
  })()`), "rgba(0, 0, 0, 0)", "Remounting the page during video playback must not restore the opaque backing");
  assert.match(await evaluate(`${active}.mediaUrl`), /^blob:/);
  assert.ok(await evaluate(`(async () => {
    const renderer = ${active};
    renderer.setStudioPaletteMode(0);
    for (let i = 0; i < 40 && !renderer.analysis; i++) await new Promise(r => setTimeout(r, 25));
    return renderer.analysis?.accentRgb && document.documentElement.hasAttribute('data-dream-wallpaper-colors');
  })()`), "The decoded video frame should supply a wallpaper palette");
  const videoBefore = await evaluate(`${active}.mediaUrl`);
  // A screen capture or workspace overlay can change how Windows composites an
  // unfiltered video on HDR displays. Keep the decoded layer on the filtered
  // path even for neutral settings, including the paused preview keyframe.
  assert.deepEqual(await evaluate(`(() => {
    const renderer = ${active};
    const movie = document.getElementById("codex-dream-skin-media");
    const neutral = { brightness: 100, contrast: 100, saturation: 100, dim: 0, blur: 0, flip: 0 };
    const videoFilter = () => getComputedStyle(movie).filter;
    const stillFilter = () => getComputedStyle(document.body, "::before").filter;
    const values = [videoFilter(), stillFilter()];
    renderer.setStudioEffects({ ...neutral, brightness: 80, contrast: 110, saturation: 90 });
    values.push(videoFilter(), stillFilter());
    for (const blur of [4, 0]) {
      if (!renderer.previewStudioWallpaper({ opacity: 1, effects: { ...neutral, blur } }))
        throw new Error("Expected a live video preview");
      values.push(videoFilter());
    }
    renderer.previewStudioWallpaper(null);
    values.push(videoFilter());
    renderer.setStudioEffects(neutral);
    return [...values, videoFilter(), stillFilter(), movie === document.getElementById("codex-dream-skin-media")];
  })()`), [
    "blur(0px)", "none",
    "brightness(0.8) contrast(1.1) saturate(0.9) blur(0px)", "brightness(0.8) contrast(1.1) saturate(0.9)",
    "blur(4px)", "blur(0px)", "brightness(0.8) contrast(1.1) saturate(0.9) blur(0px)",
    "blur(0px)", "none", true,
  ]);
  assert.ok(await evaluate(`(() => {
    const renderer = ${active};
    const movie = document.getElementById("codex-dream-skin-media");
    if (!(movie instanceof HTMLVideoElement)) return false;
    const src = movie.currentSrc;
    const sameMovie = () => movie === document.getElementById("codex-dream-skin-media")
      && movie.currentSrc === src && renderer.mediaUrl === ${JSON.stringify(videoBefore)};
    const before = document.documentElement.getAttribute("data-dream-shell");
    const initial = getComputedStyle(document.querySelector("aside")).backgroundColor;
    const tints = new Set();
    for (const color of ${JSON.stringify(swatches)}) {
      if (!renderer.setStudioPaletteMode(0, color) || !sameMovie()) return false;
      tints.add(getComputedStyle(document.querySelector("aside")).backgroundColor);
    }
    renderer.setStudioPaletteMode(0);
    return sameMovie() && tints.size === 5 && document.documentElement.getAttribute("data-dream-shell") === before
      && getComputedStyle(document.querySelector("aside")).backgroundColor === initial;
  })()`), "A video keeps its source and restores its automatic palette after all five swatches");
  const zoomed = { ...moving, revision: "video-zoom-test", theme: { ...moving.theme,
    wallpaperFraming: { mode: "cover", zoom: 2, x: 0.25, y: 0.65 } } };
  await setWallpaperPresentationOnSession(session, zoomed);
  assert.equal(await evaluate(`${active}.mediaUrl`), videoBefore);
  assert.ok(await evaluate(`(() => {
    const movie = document.getElementById('codex-dream-skin-media');
    const transform = new DOMMatrix(getComputedStyle(movie).transform);
    return Math.abs(transform.a - 2) < .01 && Math.abs(transform.d - 2) < .01 && transform.e > 0 && transform.f < 0;
  })()`));
  await assert.rejects(() => applyToSession(session, badVideo), /rejected the completed video/);
  assert.equal(await evaluate(`${active}.themeId`), "moving");

  const mediaBox = "document.getElementById('codex-dream-skin-media')";
  assert.equal(await evaluate(`getComputedStyle(${mediaBox}).objectViewBox`), "none");

  const [previousWidth, previousHeight, previousDpr] = await evaluate("[innerWidth, innerHeight, devicePixelRatio]");
  const priorRootVisibility = await evaluate(`(() => {
    const root = document.getElementById("root");
    const prior = root.style.visibility;
    root.style.visibility = "hidden";
    return prior;
  })()`);
  try {
    // 96×54 with equal 12px bars and 192×88 with 16px/18px bars.
    for (const [name, expectedInsets] of [["studio-pillarbox", [12.5]], ["studio-pillarbox-wide", [9.375, 8.333]]]) {
      const paddedVideo = await readFile(resolve(`windows/tests/fixtures/${name}.webm`));
      await applyToSession(session, await makePayload(name, "bg.webm", paddedVideo, { type: "video" }));
      const crop = await evaluate(`(async () => {
        const media = ${mediaBox};
        for (let n = 0; n < 80 && !media.style.objectViewBox; n++) {
          await new Promise(resolve => setTimeout(resolve, 25));
        }
        return getComputedStyle(media).objectViewBox;
      })()`);
      const insets = [...crop.matchAll(/[\d.]+%/g)].map(([value]) => parseFloat(value));
      assert.ok(insets.length === expectedInsets.length && insets.every((value, i) => Math.abs(value - expectedInsets[i]) < 1.25),
        `Crop must match the encoded borders of ${name}: ${crop}`);
      assert.equal(await evaluate(`(async () => {
        const captured = await ${active}.captureStudioWallpaper();
        return captured.style.objectViewBox === ${mediaBox}.style.objectViewBox;
      })()`), true, "The outgoing transition should keep the crop");
      for (const [width, height, deviceScaleFactor] of [[2048, 1104, 1.25], [1019, 604, 1.25], [640, 760, 1], [2160, 805, 1]]) {
        await command("Emulation.setDeviceMetricsOverride", { width, height, deviceScaleFactor, mobile: false });
        const edge = await screenPixel(width - 6, Math.round(height / 3));
        assert.ok(edge[0] > 110 && edge[0] > edge[1] * 1.3 && edge[1] > edge[2] * 1.4,
          `${name} must cover the right edge at ${width}×${height}: ${edge}`);
      }
    }
  } finally {
    await evaluate(`document.getElementById("root").style.visibility = ${JSON.stringify(priorRootVisibility)}`);
    await command("Emulation.setDeviceMetricsOverride", { width: previousWidth, height: previousHeight,
      deviceScaleFactor: previousDpr, mobile: false });
  }
  await applyToSession(session, moving);
  assert.equal(await evaluate(`getComputedStyle(${mediaBox}).objectViewBox`), "none", "The next video must not inherit the crop");

  const preferencePath = join(fixtureStore, "paused");
  const preference = await readStudioPreferences(preferencePath);
  const previewPreferences = { ...preference, reveal: 100, transparency: null, framing: null };
  const appearanceSource = await readFile(resolve("windows/assets/studio-appearance.js"), "utf8");
  assert.equal(await mountControls(session, appearanceSource, previewPreferences), true);
  assert.equal(await evaluate("document.querySelector('[data-codex-skin-studio]').parentElement.id"), "legacy-actions");
  await evaluate("document.getElementById('native-menu').style.display = 'flex'");
  assert.equal(await readControlAction(session), null, "Replace the fallback when Codex creates its application menu");
  assert.equal(await mountControls(session, appearanceSource, previewPreferences), true);
  assert.deepEqual(await evaluate(`Array.from(document.getElementById('native-menu').children,
    node => node.shadowRoot?.querySelector('.trigger')?.textContent ?? node.textContent)`),
  ["文件", "编辑", "视图", "外观", "帮助"]);
  assert.equal(await evaluate("document.querySelectorAll('[data-codex-skin-studio]').length"), 1);
  const shortViewMenu = `(() => {
    const trigger = document.querySelector('#native-menu > :nth-child(3)');
    trigger.id = 'application-menu-trigger-view-menu';
    const box = trigger.getBoundingClientRect();
    const wrapper = document.createElement('div');
    wrapper.style.cssText = 'position:fixed;z-index:50;left:' + box.left + 'px;top:' + box.bottom + 'px';
    const popup = document.createElement('div');
    popup.id = 'application-menu-content';
    popup.setAttribute('role', 'menu');
    popup.setAttribute('data-side', 'bottom');
    popup.style.cssText = 'width:250px;background:white;overflow-y:auto;max-height:calc(100vh - 12px);translate:0 -24px';
    popup.style.setProperty('--radix-menubar-content-available-height', (innerHeight - box.bottom - 6) + 'px');
    for (let i = 0; i < 25; i++) {
      const option = document.createElement('button');
      option.setAttribute('role', 'menuitem');
      option.textContent = i ? 'View command ' + i : 'Toggle sidebar';
      option.style.cssText = 'display:block;width:100%;height:28px';
      popup.append(option);
    }
    const sidebar = document.querySelector('aside');
    popup.firstChild.addEventListener('click', () => sidebar.toggleAttribute('data-test-sidebar-toggled'));
    wrapper.append(popup);
    document.body.append(wrapper);
    return { x: box.left + box.width / 2, y: box.top + box.height / 2 };
  })()`;
  for (const [width, height, dpi, zoom] of [[760, 460, 1, 1], [540, 340, 1.5, 1.25]]) {
    await evaluate("document.getElementById('root').style.zoom = " + zoom);
    await command("Emulation.setDeviceMetricsOverride", { width, height, deviceScaleFactor: dpi, mobile: false });
    const point = await evaluate(shortViewMenu);
    assert.equal(await evaluate(`document.elementFromPoint(${point.x}, ${point.y}).id`),
      "application-menu-trigger-view-menu", "The native menu's first command never covers the View trigger");
    await command("Input.dispatchMouseEvent", { type: "mousePressed", button: "left", clickCount: 1, ...point });
    await command("Input.dispatchMouseEvent", { type: "mouseReleased", button: "left", clickCount: 1, ...point });
    assert.equal(await evaluate("document.querySelector('aside').hasAttribute('data-test-sidebar-toggled')"), false);
    assert.ok(await evaluate(`(() => {
      const popup = document.getElementById('application-menu-content');
      const bounds = popup.getBoundingClientRect();
      popup.lastChild.scrollIntoView({block:'nearest'});
      return bounds.bottom <= innerHeight - 5 && popup.scrollTop > 0 &&
        popup.lastChild.getBoundingClientRect().bottom <= bounds.bottom + 1;
    })()`), "The entire View menu stays below the trigger and its last command remains reachable");
    await evaluate("document.getElementById('application-menu-content').parentElement.remove()");
  }
  await evaluate("document.getElementById('root').style.removeProperty('zoom')");
  await command("Emulation.setDeviceMetricsOverride", { width: 760, height: 640, deviceScaleFactor: 1, mobile: false });
  const addNativeToolbar = (modern = false) => {
    const controls = document.createElement("div");
    controls.setAttribute("data-app-shell-header-slot", "end");
    controls.style.cssText = "position:absolute;inset:0 0 0 auto;display:flex;align-items:center;gap:4px;--color-background-secondary-ghost-hover:rgba(120,140,180,.19)";
    controls.innerHTML = `
      <style>
        #workspace-layout-toggle { display:grid;place-items:center;width:32px;height:32px;padding:0;
          border:1px solid transparent;border-radius:9999px;color:var(--color-text);background:transparent }
        #workspace-layout-toggle:is(:hover,[aria-pressed="true"]) { background:var(--color-background-secondary-ghost-hover) }
      </style>
      <button aria-label="摘要">摘要</button>
      <button id="workspace-layout-toggle" data-app-shell-workspace-layout-toggle="main" aria-label="显示标签页" aria-pressed="false">
        <svg width="17" height="17" viewBox="0 0 16 16" aria-hidden="true"><path fill="currentColor" d="M2 2h12v12h-12z"/></svg>
      </button>`;
    const titlebar = document.querySelector("[data-app-shell-titlebar]");
    if (modern) {
      const end = document.createElement("div");
      end.setAttribute("data-app-shell-header-slot", "end");
      titlebar.append(end);
      controls.removeAttribute("data-app-shell-header-slot");
      controls.setAttribute("data-app-shell-header-toolbar", "true");
      const wrapper = document.createElement("div");
      wrapper.style.display = "contents";
      const toggle = controls.querySelector("#workspace-layout-toggle");
      const hidden = toggle.cloneNode(true);
      hidden.removeAttribute("id");
      hidden.style.visibility = "hidden";
      controls.prepend(hidden);
      wrapper.append(toggle);
      controls.append(wrapper);
    }
    titlebar.append(controls);
  };
  await evaluate(`(() => {
    document.querySelector('aside').style.cssText = 'position:fixed;inset:36px auto 0 0;width:min(350px, 42vw);z-index:2147483647';
    const row = document.createElement('div');
    row.setAttribute('data-app-shell-tab-row', 'true');
    row.style.cssText = 'position:fixed;left:50%;right:0;top:36px;height:36px;display:flex;align-items:center';
    const focusArea = document.createElement('div');
    focusArea.style.cssText = 'display:flex;flex:1;min-width:0;align-items:center';
    const strip = document.createElement('div');
    strip.setAttribute('data-app-shell-tab-strip-controller', 'true');
    strip.style.cssText = 'display:flex;min-width:0;overflow:hidden';
    const nativeTab = document.createElement('button');
    nativeTab.textContent = '新标签页';
    nativeTab.id = 'native-tab';
    nativeTab.style.minWidth = '144px';
    strip.appendChild(nativeTab);
    focusArea.appendChild(strip);
    const trailing = document.createElement('button');
    trailing.id = 'native-window-control';
    trailing.style.cssText = 'width:72px;flex:none';
    trailing.textContent = '窗口';
    row.append(focusArea, trailing);
    const pane = document.createElement('div');
    pane.setAttribute('data-app-shell-tab-panel-controller', 'right');
    pane.style.cssText = 'position:fixed;left:50%;right:0;top:72px;bottom:0';
    pane.innerHTML = '<div data-new-tab-scroll-root><div id="launcher"><div data-menu-overlay-surface>' +
      '<input data-browser-sidebar-address-input placeholder="Search" style="color:var(--color-text);background:var(--color-background-viewer-control,#262626)"></div></div></div>';
    document.getElementById('root').append(row, pane);
  })()`);
  const mountDelay = await evaluate(`(async () => {
    const start = performance.now();
    (${addNativeToolbar})(true);
    await new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done)));
    const host = document.querySelector("[data-app-shell-header-toolbar] [data-studio-toolbar]");
    return host?.shadowRoot.querySelector("button svg")?.getBoundingClientRect().width > 0 ?
      performance.now() - start : null;
  })()`);
  assert.notEqual(mountDelay, null, "A late native toolbar gets a visible icon within two frames without polling");
  console.log("Late toolbar to workspace icon including two frames (ms)", mountDelay);
  await updateControls(session, previewPreferences, true);
  await evaluate(`(async () => {
    for (let i = 0; i < 40 && !getComputedStyle(document.getElementById('launcher'))
      .getPropertyValue('--ds-launcher-surface'); i++) await new Promise(r => setTimeout(r, 25));
  })()`);
  for (const mode of [2, 3]) {
    await evaluate(`${active}.setStudioPaletteMode(${mode})`);
    const ratios = await evaluate(`(${contrastOf})([["#launcher", "#launcher"],
      ["#launcher input", "#launcher input", "::placeholder"]], ${mode === 2 ? 0 : 255})`);
    const swatches = await evaluate(`Array.from(document.querySelectorAll('#root, #launcher, #launcher input'),
      node => [getComputedStyle(node).color, getComputedStyle(node).backgroundColor,
        node.matches('input') && getComputedStyle(node, '::placeholder').color])`);
    assert.ok(ratios.every((ratio) => ratio >= 4.5), `Right launcher contrast in mode ${mode}: ${ratios} ${JSON.stringify(swatches)}`);
  }
  const dock = `document.querySelector('[data-codex-skin-studio-dock]').shadowRoot.querySelector('button')`;
  assert.equal(await evaluate("document.querySelectorAll('[data-app-shell-header-toolbar] [data-studio-toolbar]').length"), 1,
    "A new header with an empty end slot has one workspace icon");
  assert.equal(await evaluate(`(async () => {
    const toggle = document.getElementById("workspace-layout-toggle");
    const replacement = toggle.cloneNode(true);
    toggle.replaceWith(replacement);
    await new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done)));
    return replacement.previousElementSibling?.matches("[data-studio-toolbar]");
  })()`), true, "Toolbar replacement repairs the anchor without an explicit host update");
  await updateControls(session, previewPreferences, true);
  assert.equal(await evaluate("document.querySelectorAll('[data-studio-toolbar]').length"), 1,
    "Replacing the native toggle leaves one workspace icon");
  const measureToolbar = `(() => {
    const read = (button) => {
      const style = getComputedStyle(button);
      const rect = button.getBoundingClientRect();
      const icon = button.querySelector("svg").getBoundingClientRect();
      return [rect.width, rect.height, icon.width, icon.height, style.borderRadius, style.color, style.backgroundColor];
    };
    return [read(${dock}), read(document.getElementById("workspace-layout-toggle"))];
  })()`;
  await command("Emulation.setDeviceMetricsOverride", { width: 470, height: 520, deviceScaleFactor: 1.25, mobile: false });
  const triggerBox = await evaluate(`${dock}.getBoundingClientRect().toJSON()`);
  assert.ok(await evaluate(`(() => {
    const host = ${dock}.getRootNode().host;
    const box = host.getBoundingClientRect();
    const toggle = document.getElementById('workspace-layout-toggle');
    const trailing = toggle.getBoundingClientRect();
    return host.nextElementSibling === toggle && box.right <= trailing.left &&
      Math.abs(box.top + box.height / 2 - trailing.top - trailing.height / 2) < 1 &&
      ${dock}.getAttribute('aria-label') === '壁纸工作区' && !!${dock}.querySelector('svg');
  })()`), "The wallpaper icon aligns with the native titlebar actions");
  const [wallpaperButton, nativeButton] = await evaluate(measureToolbar);
  assert.deepEqual(wallpaperButton, nativeButton, "The wallpaper button uses the native size, icon size, radius and color");
  await command("Input.dispatchMouseEvent", { type: "mouseMoved",
    x: triggerBox.left + triggerBox.width / 2, y: triggerBox.top + triggerBox.height / 2 });
  await evaluate("new Promise(resolve => setTimeout(resolve, 460))");
  assert.deepEqual(await evaluate(`(() => {
    const button = ${dock};
    const hint = button.nextElementSibling;
    const box = button.getBoundingClientRect();
    const tip = hint.getBoundingClientRect();
    return [hint.matches(':popover-open'), hint.textContent, getComputedStyle(button).borderRadius,
      tip.bottom < box.top, Math.abs(tip.x + tip.width / 2 - box.x - box.width / 2) < 1,
      getComputedStyle(hint).pointerEvents];
  })()`), [true, "壁纸工作区", "9999px", true, true, "none"]);
  const [hoverButton] = await evaluate(measureToolbar);
  await evaluate("document.getElementById('workspace-layout-toggle').setAttribute('aria-pressed', 'true')");
  const [, selectedNative] = await evaluate(measureToolbar);
  assert.deepEqual(hoverButton, selectedNative, "The wallpaper hover fill matches the native active fill");
  await command("Input.dispatchMouseEvent", { type: "mouseMoved", x: 240, y: 98 });
  assert.equal(await evaluate(`${dock}.nextElementSibling.matches(':popover-open')`), false);
  await command("Input.dispatchMouseEvent", { type: "mousePressed",
    x: triggerBox.left + triggerBox.width / 2, y: triggerBox.top + triggerBox.height / 2, button: "left", clickCount: 1 });
  await command("Input.dispatchMouseEvent", { type: "mouseReleased",
    x: triggerBox.left + triggerBox.width / 2, y: triggerBox.top + triggerBox.height / 2, button: "left", clickCount: 1 });
  assert.deepEqual(await evaluate(`(() => {
    const panel = ${root}.querySelector('.settings');
    const pane = document.querySelector('[data-app-shell-tab-panel-controller="right"]');
    const box = panel.getBoundingClientRect();
    return { open: panel.matches(':popover-open'), fits: box.left === pane.offsetLeft && box.width === pane.offsetWidth,
      selected: ${dock}.getAttribute('aria-pressed'), nativeTab: !!document.getElementById('native-tab') };
  })()`), { open: true, fits: true, selected: "true", nativeTab: true });
  assert.deepEqual((await evaluate(measureToolbar))[0], selectedNative, "The open wallpaper button uses the native active fill");
  const selectedTab = `${root}.querySelector('[role=tab][aria-selected=true]').textContent`;
  const workspaceHeaderOrder = `[...${root}.querySelector('.dock-content').children].slice(0, 3).map(node => node.className)`;
  assert.deepEqual(await evaluate(workspaceHeaderOrder), ["dock-heading", "studio-bar", "studio-tabs"]);
  await checkPanelName("壁纸工作区");
  assert.deepEqual(await evaluate(`[...${root}.querySelectorAll('[role=tab]')].map(tab => tab.textContent)`),
    ["播放", "外观", "我的收藏", "壁纸库"]);
  assert.equal(await evaluate(selectedTab), "播放");
  assert.equal(await evaluate(`(() => {
    const fps = ${root}.querySelector('[data-setting="scene-fps"]');
    const panel = fps.closest('[role=tabpanel]');
    return [...panel.children].findIndex(group => group.contains(fps));
  })()`), 1, "Scene FPS is in the second playback section");
  const measureWorkspaceGlass = `(() => {
    const panel = ${root}.querySelector('.settings');
    const material = getComputedStyle(panel);
    const group = getComputedStyle(panel.querySelector('.studio-controls-group'));
    return { layered: material.backgroundImage.startsWith('linear-gradient'),
      opaque: material.backgroundImage === 'none' && /^rgb\\(/.test(material.backgroundColor),
      filter: material.backdropFilter, readingSurface: group.backgroundColor !== 'rgba(0, 0, 0, 0)' };
  })()`;
  await updateControls(session, { ...previewPreferences, glass: { ...previewPreferences.glass, enabled: true } }, true);
  const material = await evaluate(measureWorkspaceGlass);
  assert.equal(material.layered, true);
  assert.equal(material.readingSurface, true);
  assert.match(material.filter, /blur\(/);
  await screenshot("workspace-playback-glass.png");
  await checkWorkspaceReflection({ command, evaluate, root });
  const beforeReduction = await display.read();
  try {
    await display.apply({ ...beforeReduction, "prefers-reduced-transparency": "reduce" });
    assert.deepEqual(await evaluate(measureWorkspaceGlass), {
      layered: false, opaque: true, filter: "none", readingSurface: true,
    }, "The controls remain readable without translucent materials");
  } finally {
    await display.apply(beforeReduction);
  }
  assert.deepEqual(await evaluate(measureWorkspaceGlass), material);
  const dragPreview = await evaluate(`(async () => {
    const shadow = ${root};
    const panel = shadow.querySelector(".settings");
    const input = shadow.querySelector('[data-setting="glass-blur"]');
    const frame = () => new Promise(r => requestAnimationFrame(r));
    const before = getComputedStyle(panel).backdropFilter;
    const prior = document.documentElement.style.getPropertyValue("--ds-glass-blur");
    for (const v of [7,18,10,9]) {
      input.value = v;
      input.dispatchEvent(new Event("input"));
      await frame();
    }
    const current = getComputedStyle(panel).backdropFilter;
    const after = document.documentElement.style.getPropertyValue("--ds-glass-blur");
    input.dispatchEvent(new Event("pointercancel"));
    await frame();
    return {current, before, prior, after, restored:getComputedStyle(panel).backdropFilter, local:panel.style.backdropFilter};
  })()`);
  assert.match(dragPreview.current, /blur\(9px\)/);
  assert.equal(dragPreview.after, dragPreview.prior);
  assert.equal(dragPreview.restored, dragPreview.before);
  assert.equal(dragPreview.local, "");
  await updateControls(session, { ...previewPreferences, glass: { ...previewPreferences.glass, enabled: false } }, true);
  assert.deepEqual(await evaluate(measureWorkspaceGlass), {
    layered: false, opaque: true, filter: "none", readingSurface: true,
  });
  await updateControls(session, previewPreferences, true);
  await evaluate("document.getElementById('workspace-layout-toggle').setAttribute('aria-pressed', 'false')");
  assert.deepEqual(await readControlAction(session), { action: null, workspace: { operation: "list" } });
  assert.deepEqual(await evaluate(`(() => {
    const mode = ${root}.querySelector('[data-setting="scene-performance"]');
    const fps = ${root}.querySelector('[data-setting="scene-fps"]');
    const group = mode.closest('section');
    return { value: mode.value, options: [...mode.options].map(o => [o.value, o.textContent]),
      beforeFps: !!(mode.compareDocumentPosition(fps) & Node.DOCUMENT_POSITION_FOLLOWING),
      hint: group.querySelector('#studio-scene-performance-hint').textContent,
      described: mode.getAttribute('aria-describedby') === fps.getAttribute('aria-describedby') };
  })()`), { value: "0", options: [["0", "智能模式"], ["1", "画质优先"], ["2", "均衡模式"], ["3", "节能模式"], ["4", "自定义"]],
    beforeFps: true, hint: "根据设备能力和实时负载，自动调整场景画质与帧率。", described: true });
  for (const mode of [1, 2, 3, 0]) {
    await evaluate(`(() => {
      const control = ${root}.querySelector('[data-setting="scene-performance"]');
      control.focus(); control.value = '${mode}'; control.dispatchEvent(new Event('change', { bubbles: true }));
    })()`);
    assert.deepEqual(await readControlAction(session), { action: { kind: "scene-performance", value: mode } });
    await updateControls(session, { ...previewPreferences, scenePerformance: mode, sceneFps: mode === 2 ? 30 : mode === 3 ? 15 : 60, sceneResolution: mode === 2 ? 1080 : mode === 3 ? 720 : 0 }, true);
    assert.deepEqual(await evaluate(`[${root}.querySelector('[data-setting="scene-performance"]').value,
      ${root}.querySelector('[data-setting="scene-fps"]').value,
      ${root}.querySelector('[data-setting="scene-resolution"]').value]`),
      [String(mode), String(mode === 2 ? 30 : mode === 3 ? 15 : 60), String(mode === 2 ? 1080 : mode === 3 ? 720 : 0)]);
    assert.match(await evaluate(`${root}.querySelector('#studio-scene-performance-hint').textContent`),
      [/自动调整/, /原始清晰度/, /1080p · 30 FPS/, /720p · 15 FPS/][mode]);
  }
  await evaluate(`(() => {
    const res = ${root}.querySelector('[data-setting="scene-resolution"]');
    res.value = '1440'; res.dispatchEvent(new Event('change', { bubbles: true }));
  })()`);
  assert.deepEqual(await readControlAction(session), { action: { kind: "scene-resolution", value: 1440 } });
  await updateControls(session, { ...previewPreferences, scenePerformance: 4, sceneFps: 45, sceneResolution: 1440 }, true);
  assert.deepEqual(await evaluate(`[...${root}.querySelectorAll('select[data-setting^="scene-"]')].map(el => el.value)`),
    ["4", "45", "1440"]);
  await updateControls(session, { ...previewPreferences, wallpaperIdentity: "a".repeat(64) }, true);
  await evaluate(`(() => {
    const mode = ${root}.querySelector('[data-setting="scene-performance"]');
    mode.value = '2'; mode.dispatchEvent(new Event('change'));
  })()`);
  await updateControls(session, { ...previewPreferences, wallpaperIdentity: "b".repeat(64) }, false);
  assert.deepEqual(await readControlAction(session), { action: { kind: "scene-performance", value: 2 } },
    "A device-wide setting remains valid across a rotation");
  assert.equal(await evaluate(`${root}.querySelector('[data-setting="scene-performance"]').value`), "2");
  await updateControls(session, previewPreferences, true);
  const favoritesId = "studio-favorites";
  const favorites = { id: favoritesId, name: "收藏", wallpaperIds: [], intervalMinutes: 5, shuffle: false };
  const normalList = { id: "ordinary", name: "日常", wallpaperIds: ["fixture-other"], intervalMinutes: 10, shuffle: false };
  const fixtureScene = { id: "fixture-scene", title: "Clock scene", type: "场景", canFavorite: true, favorite: false };
  const clock = { key: "clock", label: "数字时间", enabled: true, defaultEnabled: true };
  const audio = { key: "audio", label: "音频响应", enabled: false, defaultEnabled: false };
  await finishStudioWorkspace(session, {
    current: { ...fixtureScene, widgets: [clock, audio] }, favoritePlaylist: favorites, favoriteRotating: false,
    items: [{ id: "fixture-scene", type: "scene", title: "Clock scene", canApply: true },
      { id: "fixture-other", type: "picture", title: "Another wallpaper", canApply: true }],
    lists: [normalList], selected: "ordinary", rotating: true, imported: [],
  });
  const renderBounds = await evaluate(`(() => {
    const panel = ${root}.querySelector('.dock-controls');
    const mode = ${root}.querySelector('[data-setting="scene-performance"]');
    const cap = ${root}.querySelector('[data-setting="scene-fps"]');
    const rr = ${root}.querySelector('[data-setting="scene-resolution"]').getBoundingClientRect();
    const group = mode.closest('section');
    group.scrollIntoView({ block: "center", behavior: "instant" });
    const mr = mode.getBoundingClientRect(), cr = cap.getBoundingClientRect();
    const bounds = group.getBoundingClientRect(), viewport = panel.getBoundingClientRect();
    const labels = [...group.querySelectorAll(".setting-caption label")];
    return { oneLine: labels.length === 3 && labels.every(label =>
        label.clientHeight <= 1.8 * parseFloat(getComputedStyle(label).fontSize)), aligned: Math.abs(mr.left - cr.left) < 1 && Math.abs(mr.width - cr.width) < 1 && mr.bottom <= cr.top,
      readable: group.scrollWidth <= group.clientWidth + 1 && bounds.top >= viewport.top - 1 &&
        bounds.bottom <= viewport.bottom + 1 && mr.height > 20 && cr.height > 20 &&
        Math.abs(cr.left - rr.left) < 1 && cr.bottom <= rr.top && rr.height > 20 };
  })()`);
  assert.deepEqual(renderBounds, { oneLine: true, aligned: true, readable: true }, "Full mode and cap controls fit in the narrow workspace");
  await screenshot("workspace-performance.png");
  await evaluate(`[...${root}.querySelectorAll('.studio-management button')].find(b => b.textContent.includes("同步全部 WE 列表")).click()`);
  assert.deepEqual((await readControlAction(session)).workspace, { operation: "sync-lists" });
  await finishStudioWorkspace(session, { lists: [normalList], selected: normalList.id, syncMessage: "已同步 1 个 WE 列表" });
  assert.equal(await evaluate(`${root}.querySelector('.studio-management output').textContent`), "已同步 1 个 WE 列表");
  const widgetSection = `${root}.querySelector('.studio-widgets')`;
  assert.deepEqual(await evaluate(`[...${widgetSection}.querySelectorAll('input')].map(i => i.checked)`), [true, false]);
  // A native change is orthogonal to the appearance JSON. Use the very same
  // mount path as the running watcher, without closing or rebuilding the pane.
  const widgetLayout = `(() => {
    const panel = ${root}.querySelector('.dock-controls');
    const toggle = ${widgetSection}.querySelector('input');
    return [panel.scrollTop, Math.round(toggle.getBoundingClientRect().top), ${root}.activeElement === toggle];
  })()`;
  await evaluate(`(() => {
    const toggle = ${widgetSection}.querySelector('input');
    toggle.focus({preventScroll:true});
    toggle.scrollIntoView({block:'center',behavior:'instant'});
  })()`);
  const widgetAnchor = await evaluate(widgetLayout);
  assert.ok(widgetAnchor[0] > 0 && widgetAnchor[2]);
  await mountControls(session, appearanceSource, previewPreferences, 1);
  assert.deepEqual((await readControlAction(session)).workspace, { operation: "status" });
  await mountControls(session, appearanceSource, previewPreferences, 1);
  assert.deepEqual(await readControlAction(session), { action: null });
  await finishStudioWorkspace(session, { current: { ...fixtureScene, widgets: [clock, { ...audio, enabled: true }] } });
  assert.deepEqual(await evaluate(`[...${widgetSection}.querySelectorAll('input')].map(i => i.checked)`), [true, true]);
  assert.deepEqual(await evaluate(widgetLayout), widgetAnchor);
  await mountControls(session, appearanceSource, previewPreferences, 2);
  assert.deepEqual((await readControlAction(session)).workspace, { operation: "status" });
  // Do not lose another edit that arrives while the first reply is in flight.
  await mountControls(session, appearanceSource, previewPreferences, 3);
  await finishStudioWorkspace(session, { current: { ...fixtureScene, widgets: [clock, { ...audio, enabled: true }] } });
  assert.deepEqual((await readControlAction(session)).workspace, { operation: "status" });
  await finishStudioWorkspace(session, { current: { ...fixtureScene, widgets: [clock, audio] } });
  assert.deepEqual(await evaluate(widgetLayout), widgetAnchor);
  assert.deepEqual(await evaluate(`[...${widgetSection}.querySelectorAll('input')].map(i => i.checked)`), [true, false]);
  await evaluate("Object.defineProperty(document, 'hidden', {configurable:true, value:true})");
  await mountControls(session, appearanceSource, previewPreferences, 4);
  assert.deepEqual(await readControlAction(session), { action: null }, "A hidden workspace does no background read");
  await evaluate("delete document.hidden; document.dispatchEvent(new Event('visibilitychange'))");
  assert.deepEqual((await readControlAction(session)).workspace, { operation: "status" });
  await finishStudioWorkspace(session, { current: { ...fixtureScene, widgets: [clock, audio] } });
  // Even if a native filesystem event was missed, stable preferences may
  // not suppress reconciliation. A click must survive the background read.
  await evaluate("window.originalNow=Date.now;Date.now=()=>window.originalNow()+6000");
  try {
    await mountControls(session, appearanceSource, previewPreferences, 4);
  } finally {
    await evaluate("Date.now=window.originalNow;delete window.originalNow");
  }
  assert.deepEqual((await readControlAction(session)).workspace, { operation: "status" });
  await evaluate(`${root}.querySelector('[aria-label="下一张壁纸"]').click()`);
  await finishStudioWorkspace(session, { current: { ...fixtureScene, widgets: [clock, audio] } });
  assert.deepEqual((await readControlAction(session)).workspace, { operation: "next-active" });
  await finishStudioWorkspace(session, { current: { ...fixtureScene, widgets: [clock, audio] } });
  assert.deepEqual(await evaluate(widgetLayout), widgetAnchor);
  await evaluate(`${widgetSection}.querySelector('input').click()`);
  assert.deepEqual((await readControlAction(session)).workspace,
    { operation: "widget", id: fixtureScene.id, key: "clock", enabled: false });
  await evaluate(`${widgetSection}.querySelectorAll('input')[1].click()`);
  await finishStudioWorkspace(session, { current: { ...fixtureScene, widgets: [{ ...clock, enabled: false }, audio] } });
  assert.deepEqual((await readControlAction(session)).workspace,
    { operation: "widget", id: fixtureScene.id, key: "audio", enabled: true });
  await finishStudioWorkspace(session, { current: { ...fixtureScene, widgets: [{ ...clock, enabled: false }, { ...audio, enabled: true }] } });
  assert.deepEqual(await evaluate(`[...${widgetSection}.querySelectorAll('input')].map(i => i.checked)`), [false, true]);
  assert.deepEqual(await evaluate(widgetLayout), widgetAnchor);
  await evaluate(`${widgetSection}.querySelector('button').click()`);
  assert.deepEqual((await readControlAction(session)).workspace, { operation: "widget", id: fixtureScene.id, key: "reset" });
  await finishStudioWorkspace(session, { current: { ...fixtureScene, widgets: [
    { key: "datetime", label: "时间组件总开关", enabled: false, defaultEnabled: false },
    { ...clock, requires: "datetime" }, { key: "weekday", label: "星期", enabled: true, defaultEnabled: true, requires: "datetime" }, audio] } });
  assert.deepEqual(await evaluate(`[...${widgetSection}.querySelectorAll('label')].map(i => i.textContent.trim())`),
    ["时间组件总开关", "数字时间", "星期", "音频响应"], "Reused controls must follow the new scene's order");
  assert.deepEqual(await evaluate(`[...${widgetSection}.querySelectorAll('input')].map(i => [i.checked, i.disabled])`),
    [[false, false], [true, true], [true, true], [false, false]]);
  await evaluate(`${widgetSection}.querySelector('input').click()`);
  assert.deepEqual(await evaluate(`[...${widgetSection}.querySelectorAll('input')].map(i => i.disabled)`), [false, false, false, false]);
  assert.deepEqual((await readControlAction(session)).workspace,
    { operation: "widget", id: fixtureScene.id, key: "datetime", enabled: true });
  await finishStudioWorkspace(session, { current: fixtureScene });
  assert.equal(await evaluate(`${widgetSection}.hidden`), true, "Non-widget scenes must not retain previous controls");
  const visibleIds = `[...${root}.querySelectorAll('.studio-tile')].map(tile => tile.dataset.id)`;
  assert.deepEqual(await evaluate(visibleIds), ["fixture-other"]);
  await evaluate(`${root}.querySelector('#studio-tab-library').click()`);
  for (const [id, expected] of [["", ["fixture-scene", "fixture-other"]], ["ordinary", ["fixture-other"]]]) {
    await evaluate(`(() => {
      const select = ${root}.querySelector('[aria-label="图库播放列表"]');
      if (!${JSON.stringify(id)}) return select.parentElement.querySelector('button').click();
      select.value = ${JSON.stringify(id)};
      select.dispatchEvent(new Event('change'));
    })()`);
    assert.deepEqual(await readControlAction(session), { action: null, workspace: { operation: "select", id } });
    await finishStudioWorkspace(session, { selected: id || null, rotating: Boolean(id) });
    assert.deepEqual(await evaluate(visibleIds), expected);
    assert.equal(await evaluate(`(() => {
      const form = ${root}.querySelector('#studio-page-library form[data-playlist]');
      if (!form?.getBoundingClientRect().height) return false;
      form.querySelector('input').value = '12';
      form.querySelector('select').value = 'true';
      form.requestSubmit();
      return true;
    })()`), true);
    assert.deepEqual(await readControlAction(session), {
      action: null, workspace: { operation: "playlist-playback", id, minutes: 12, shuffle: true },
    });
    await finishStudioWorkspace(session, { standardMinutes: 12, standardShuffle: true });

  }
  await evaluate(`${root}.querySelector('#studio-tab-library').click()`);
  await evaluate(`${root}.querySelector('[data-id="fixture-other"]').focus()`);
  await new Promise((ready) => setTimeout(ready, 450));
  assert.deepEqual(await readControlAction(session), { action: null, hint: { id: "fixture-other" } },
    "Keyboard focus hints the target without occupying the workspace request");
  await evaluate(`${root}.querySelector('#studio-tab-play').focus()`);
  await new Promise((ready) => setTimeout(ready, 30));
  assert.deepEqual(await readControlAction(session), { action: null, hint: { id: null } });
  // Focus can warm the target but must not submit a switch.
  await evaluate(root + '.querySelector(".studio-bar button[aria-label=下一张壁纸]").focus()');
  assert.deepEqual(await readControlAction(session), { action: null, hint: { operation: "next-active" } });
  await evaluate(root + '.querySelector("#studio-tab-play").focus()');
  assert.deepEqual(await readControlAction(session), { action: null, hint: { id: null } });
  await evaluate(`${root}.querySelector('[aria-label="收藏当前壁纸"]').click()`);
  assert.deepEqual(await readControlAction(session), {
    action: null, workspace: { operation: "favorite", id: "fixture-scene", enabled: true },
  });
  await finishStudioWorkspace(session, { current: { ...fixtureScene, favorite: true },
    favoritePlaylist: { ...favorites, wallpaperIds: ["fixture-scene"] } });
  await evaluate(`[...${root}.querySelectorAll('[role=tab]')].find(tab => tab.textContent === '我的收藏').click()`);
  assert.deepEqual(await evaluate(`[...${root}.querySelectorAll('.studio-tile')].map(tile => tile.dataset.id)`), ["fixture-scene"]);
  assert.deepEqual(await evaluate(`(() => {
    const root = ${root};
    const panel = root.querySelector('.settings');
    const form = root.querySelector('[aria-label="收藏轮播"]');
    const center = ({ top, height }) => top + height / 2;
    const aligned = [...form.querySelectorAll('label')].every(label => {
      const range = document.createRange();
      const text = [...label.childNodes].find(node => node.nodeType === Node.TEXT_NODE);
      range.selectNodeContents(text);
      return Math.abs(center(range.getBoundingClientRect()) - center(label.querySelector('input').getBoundingClientRect())) < 2;
    });
    const corners = getComputedStyle(panel);
    return [aligned, parseFloat(corners.borderTopLeftRadius) > 0, parseFloat(corners.borderBottomLeftRadius) > 0,
      corners.borderTopRightRadius, corners.borderBottomRightRadius];
  })()`), [true, true, true, "0px", "0px"]);
  for (const [width, dpi] of [[380, 1], [380, 1.25], [419, 1.25], [470, 1.5], [525, 1.75],
    [380, 2], [601, 2], [711, 2.25], [867, 2.5], [380, 3], [1024, 3]]) {
    await command("Emulation.setDeviceMetricsOverride", { width, height: 520, deviceScaleFactor: dpi, mobile: false });
    for (const scale of [85, 100, 115, 130, 150]) {
      const result = await evaluate(`(async () => {
        const root = ${root};
        root.host.setAttribute('data-studio-scale', '${scale}');
        await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
        const [panel, native] = [root.querySelector('.settings'), document.querySelector('[data-app-shell-tab-panel-controller=right]')];
        const panelRect = panel.getBoundingClientRect(), nativeRect = native.getBoundingClientRect();
        const error = Math.max(...['top','left','right','bottom'].map(edge => Math.abs(panelRect[edge] - nativeRect[edge])));
        const controls = [...root.querySelectorAll('.studio-tabs, .studio-bar, .dock-heading, .dock-heading-actions, .studio-refresh-actions, .studio-list-tools, .studio-filters')];
        const overflow = controls.filter(el => el.clientWidth && el.scrollWidth > el.clientWidth + 1).map(el => el.className);
        const button = ${dock}.getBoundingClientRect();
        const toggle = document.getElementById('workspace-layout-toggle').getBoundingClientRect();
        const corner = root.querySelector('.studio-viewport > [data-icon=locate]').getBoundingClientRect();
        const grid = root.querySelector('.studio-grid').getBoundingClientRect();
        if (corner.width < 35 || corner.height !== corner.width || corner.right > grid.right - 10 ||
            corner.right < grid.right - 32 || corner.bottom > grid.bottom || corner.bottom < grid.bottom - 20 ||
            corner.top < grid.top || corner.left < grid.left) overflow.push("locator");
        return { error, overflow, center: Math.abs(button.top + button.height / 2 - toggle.top - toggle.height / 2),
          height: Math.abs(button.height - toggle.height), overlap: button.right > toggle.left };
      })()`);
      assert.deepEqual(result, { error: 0, overflow: [], center: 0, height: 0, overlap: false },
        `Alignment at width ${width}, DPI ${dpi}, workspace scale ${scale}%`);
    }
  }
  await command("Emulation.setDeviceMetricsOverride", { width: 470, height: 520, deviceScaleFactor: 1.25, mobile: false });
  await evaluate(`${root}.host.setAttribute('data-studio-scale', '100')`);
  // Codex's View menu uses CSS zoom inside the renderer, independently of DPR.
  await command("Emulation.setDeviceMetricsOverride", { width: 1100, height: 660, deviceScaleFactor: 1.25, mobile: false });
  await updateControls(session, previewPreferences, true);
  assert.deepEqual(await evaluate(`(async () => {
    ${active}.setStudioGlass({ enabled:true, sidebar:true, titlebar:true, blur:15, gloss:90 });
    const frame = document.getElementById('root');
    const shellStyle = document.documentElement.style;
    shellStyle.setProperty('--codex-window-zoom', '1');
    frame.style.zoom = 'var(--codex-window-zoom)';
    const failures = [];
    const levels = Array.from({length:26}, (_, i) => (i + 5) / 10);
    for (const zoom of [...levels, ...levels.slice().reverse(), 1.1, 1.2, 1.1, 1.2, 1]) {
      shellStyle.setProperty('--codex-window-zoom', String(zoom));
      // Observe the same DOM change Codex makes, without a resize event, a
      // control refresh, or a frame of settling time to mask stale geometry.
      await Promise.resolve();
      const panel = ${root}.querySelector('.settings').getBoundingClientRect();
      const target = document.querySelector('[data-app-shell-tab-panel-controller=right]').getBoundingClientRect();
      const titlebar = document.querySelector('[data-app-shell-titlebar]').getBoundingClientRect();
      const size = getComputedStyle(frame.querySelector('[data-dream-titlebar-layer]'), '::before');
      const [leftEdge] = [...size.clipPath.matchAll(/(-?[\\d.]+)px 100%/g)].slice(-1);
      const button = ${dock}.getBoundingClientRect();
      const toggle = document.getElementById('workspace-layout-toggle').getBoundingClientRect();
      const checks = [Math.abs(parseFloat(size.height) * frame.currentCSSZoom - titlebar.bottom) < 1,
        !!leftEdge && Math.abs(Number(leftEdge[1]) * frame.currentCSSZoom - titlebar.left) < 1,
        ['left','top','right','bottom'].every(edge => Math.abs(panel[edge] - target[edge]) < 1),
        Math.abs(button.height - toggle.height) < .1];
      if (!checks.every(Boolean)) failures.push({ zoom, checks });
    }
    return failures;
  })()`), [], "Every zoom mutation aligns the glass, dock and icon in the same rendering cycle");
  await evaluate("document.getElementById('root').style.removeProperty('zoom'); document.documentElement.style.removeProperty('--codex-window-zoom'); window.dispatchEvent(new Event('resize'))");
  await command("Emulation.setDeviceMetricsOverride", { width: 470, height: 520, deviceScaleFactor: 1.25, mobile: false });
  await updateControls(session, previewPreferences, true);
  assert.deepEqual(await evaluate(`(() => {
    const root = ${root};
    return { ordinary: root.querySelector('[aria-label="播放列表"]').value,
      ordinaryRotating: [...root.querySelectorAll('label')].find(label => label.textContent === '自动轮播').querySelector('input').checked,
      favoriteRotating: root.querySelector('[aria-label="切换到收藏轮播"]').checked,
      ordinaryOptions: [...root.querySelector('[aria-label="播放列表"]').options].map(option => option.value) };
  })()`), { ordinary: "ordinary", ordinaryRotating: true, favoriteRotating: false, ordinaryOptions: ["", "ordinary"] },
  "Opening favorites leaves the regular playlist and its rotation untouched");
  assert.deepEqual(await evaluate(`(() => {
    const root = ${root};
    const labels = selector => [...root.querySelectorAll(selector)].map(button => button.textContent);
    return {
      header: labels('.dock-heading-actions button'),
      current: labels('.studio-bar button'),
      corner: labels('.studio-viewport > button'),
      adjacent: root.querySelector('.studio-refresh-actions button').nextElementSibling
        .getAttribute('aria-label') === '取消收藏当前壁纸',
    };
  })()`), { header: ["清除壁纸并停止轮播", "关闭"], current: ["暂停壁纸", "下一张", "刷新", "♥ 已收藏"], corner: ["定位当前壁纸"], adjacent: true });
  const closeBox = await evaluate(`(() => {
    const box = ${root}.querySelector('.dock-close').getBoundingClientRect();
    return { x: box.x + box.width / 2, y: box.y + box.height / 2 };
  })()`);
  await command("Input.dispatchMouseEvent", { type: "mouseMoved", ...closeBox });
  assert.equal(await evaluate(`getComputedStyle(${root}.querySelector('.dock-close')).backgroundColor`),
    "rgb(188, 48, 66)", "Only the close button gets the red hover treatment");
  await command("Input.dispatchMouseEvent", { type: "mouseMoved", x: 2, y: 2 });
  assert.deepEqual(await evaluate(`(async () => {
    const image = ${root}.querySelector('.studio-current-cover');
    const tab = ${root}.querySelector('#studio-tab-play');
    const action = ${root}.querySelector('.studio-bar [data-playback]');
    const top = tab.getBoundingClientRect().top, left = action.getBoundingClientRect().left;
    const bounds = [];
    image.hidden = false;
    for (const [width, height] of [[240, 135], [90, 160]]) {
      const canvas = document.createElement('canvas');
      Object.assign(canvas, { width, height });
      image.src = canvas.toDataURL();
      await image.decode();
      const box = image.getBoundingClientRect();
      if (Math.abs(top - tab.getBoundingClientRect().top) > 1 || Math.abs(left - action.getBoundingClientRect().left) > 1)
        throw new Error("Loading a new cover moved the playback controls");
      bounds.push(Math.abs(box.width / box.height - width / height) < 0.03);
    }
    image.hidden = true;
    image.removeAttribute('src');
    return bounds;
  })()`), [true, true], "The current preview preserves landscape and portrait proportions");
  await evaluate(`${root}.querySelector('[aria-label="切换到收藏轮播"]').click()`);
  assert.deepEqual(await readControlAction(session), {
    action: null, workspace: { operation: "favorite-auto", enabled: true },
  });
  await finishStudioWorkspace(session, { rotating: false, favoriteRotating: true });
  assert.equal(await evaluate(`[...${root}.querySelectorAll('label')].find(label => label.textContent === '切换到列表轮播').querySelector('input').checked`), false);
  assert.equal(await evaluate(`${root}.querySelector('[aria-label="收藏自动轮播"]').checked`), true);
  await evaluate(`(() => {
    const form = ${root}.querySelector('[aria-label="收藏轮播"]');
    form.querySelector('[aria-label="收藏切换间隔（分钟）"]').value = '12';
    form.querySelector('[aria-label="收藏播放顺序"]').value = 'true';
    form.requestSubmit();
  })()`);
  assert.deepEqual(await readControlAction(session), {
    action: null, workspace: { operation: "favorite-playback", minutes: 12, shuffle: true },
  });
  await finishStudioWorkspace(session, { favoritePlaylist: {
    ...favorites, wallpaperIds: ["fixture-scene"], intervalMinutes: 12, shuffle: true,
  } });
  await evaluate(`${root}.querySelector('[aria-label="收藏下一张"]').click()`);
  assert.deepEqual(await readControlAction(session), { action: null, workspace: { operation: "favorite-next" } });
  await finishStudioWorkspace(session, {});
  await evaluate(`${root}.querySelector('[aria-label="取消收藏当前壁纸"]').click()`);
  assert.deepEqual(await readControlAction(session), {
    action: null, workspace: { operation: "favorite", id: "fixture-scene", enabled: false },
  });
  await finishStudioWorkspace(session, { current: fixtureScene, favoritePlaylist: favorites, favoriteRotating: false });
  assert.equal(await evaluate(`${root}.querySelectorAll('.studio-tile').length`), 0);
  await evaluate(`[...${root}.querySelectorAll('[role=tab]')].find(tab => tab.textContent === '壁纸库').click()`);
  await evaluate(`${root}.querySelector('.studio-refresh-actions button').click()`);
  assert.deepEqual(await readControlAction(session), { action: null, workspace: { operation: "refresh" } });
  await finishStudioWorkspace(session, { current: { title: "无壁纸" }, rotating: true });
  const stopRotation = `${root}.querySelector('.dock-heading-actions button')`;
  assert.equal(await evaluate(`${stopRotation}.textContent`), "停止轮播");
  assert.equal(await evaluate(`${stopRotation}.disabled`), false);
  await evaluate(`${stopRotation}.click()`);
  assert.deepEqual(await readControlAction(session), { action: null, workspace: { operation: "clear" } });
  await finishStudioWorkspace(session, { rotating: false });
  assert.equal(await evaluate(`${stopRotation}.disabled`), true);
  const manyItems = Array.from({ length: 100 }, (_, index) => ({
    id: `wallpaper-${index}`, type: "scene", title: `Wallpaper ${index}`, canApply: true, cover: false,
    addedAt: index === 17 ? 0 : 1000 - index,
  }));
  await evaluate(`Array.from(${root}.querySelectorAll('.studio-bar button')).find(button => button.textContent === "刷新").click()`);
  assert.deepEqual(await readControlAction(session), { action: null, workspace: { operation: "refresh" } });
  await finishStudioWorkspace(session, {
    current: { id: "wallpaper-0", title: "Wallpaper 0", type: "场景" },
    items: manyItems, lists: [], imported: [], selected: null,
    orders: { library: "newest", playlist: "source", favorites: "source" },
  });
  const browsing = await evaluate(`(() => {
    const root = ${root}, menu = root.querySelector('[aria-label="壁纸排序"]');
    const top = () => [...root.querySelectorAll(".studio-tile")].sort((a,b) => a.studioIndex - b.studioIndex)[0]?.dataset.id;
    const results = [top()];
    for (const value of ["oldest", "az", "za", "kind", "source", "newest"]) {
      menu.value = value;
      menu.dispatchEvent(new Event("change"));
      results.push(top());
    }
    return [results, root.querySelector(".studio-current strong").textContent];
  })()`);
  assert.deepEqual(browsing, [["wallpaper-0", "wallpaper-99", "wallpaper-0", "wallpaper-99",
    "wallpaper-0", "wallpaper-0", "wallpaper-0"], "Wallpaper 0"], "Sorting must not start another wallpaper");
  for (const value of ["oldest", "newest"]) {
    assert.deepEqual(await readControlAction(session),
      { action: null, workspace: { operation: "sort", scope: "library", sort: value } });
    await finishStudioWorkspace(session, { orders: { library: value, playlist: "source", favorites: "source" } });
    assert.equal(await evaluate(`${root}.querySelector('[aria-label="壁纸排序"]').value`), "newest",
      "A delayed sort receipt must not replace the latest intent");
  }
  const galleryHead = `[...${root}.querySelectorAll(".studio-tile")].sort((a,b) => a.studioIndex - b.studioIndex)[0]?.dataset.id`;
  await evaluate(`(() => {
    const menu = ${root}.querySelector('[aria-label="壁纸排序"]');
    menu.value = 'oldest'; menu.dispatchEvent(new Event("change"));
  })()`);
  assert.equal(await evaluate(galleryHead), "wallpaper-99");
  assert.equal((await readControlAction(session)).workspace.sort, "oldest");
  await finishStudioWorkspace(session, null, "排序未能保存");
  assert.equal(await evaluate(galleryHead), "wallpaper-0", "Restore the acknowledged playback order after a failed save");
  const quickNext = `${root}.querySelector('.studio-bar [aria-label="下一张壁纸"]')`;
  await evaluate(`${quickNext}.click(); ${quickNext}.click()`);
  assert.equal(await evaluate(`${quickNext}.disabled`), true);
  const loading = `${root}.querySelector('.wallpaper-loading')`;
  const settleActivity = () => evaluate("new Promise(resolve => setTimeout(resolve, 360))");
  await settleActivity();
  assert.deepEqual(await evaluate(`(() => {
    const badge = ${loading};
    return [badge?.textContent, badge?.getAttribute("role"), !!badge?.closest(".studio-current"),
      getComputedStyle(badge).pointerEvents, badge.querySelector("svg").getAnimations().length];
  })()`), ["正在切换壁纸", "status", true, "none", 1]);
  await screenshot("workspace-loading.png");
  assert.deepEqual(await readControlAction(session), { action: null, workspace: { operation: "next-active" } });
  assert.deepEqual(await readControlAction(session), { action: null });
  await finishStudioWorkspace(session, { current: { id: "wallpaper-1", title: "Wallpaper 1", type: "场景" } });
  assert.equal(await evaluate(`${root}.querySelector('.studio-current strong').textContent`), "Wallpaper 1");
  assert.equal(await evaluate(`${quickNext}.disabled`), false);
  await settleActivity();
  assert.equal(await evaluate(`!!${loading}`), false);
  await evaluate(`${root}.querySelector('.studio-tile[data-id="wallpaper-2"]').click()`);
  assert.equal((await readControlAction(session)).workspace.id, "wallpaper-2");
  await settleActivity();
  assert.equal(await evaluate(`${loading}?.textContent`), "正在应用壁纸");
  await evaluate(`(() => {
    const root = ${root};
    root.querySelector('.studio-tile[data-id="wallpaper-3"]').click();
    [...root.querySelectorAll('[role="tab"]')].find(tab => tab.textContent === '外观').click();
  })()`);
  await finishStudioWorkspace(session, { current: { id: "wallpaper-2", title: "Wallpaper 2", type: "场景" } });
  assert.deepEqual(await readControlAction(session), { action: null }, "Leaving the gallery cancels the queued selection");
  await evaluate(`[...${root}.querySelectorAll('[role="tab"]')].find(tab => tab.textContent === '壁纸库').click()`);
  assert.equal(await evaluate(`${root}.querySelector('.studio-current strong').textContent`), "Wallpaper 2");
  const layouts = await evaluate(`(() => {
    const root = ${root};
    const grid = root.querySelector('.studio-grid');
    const tiles = [...grid.querySelectorAll('.studio-tile')];
    const hasOverlap = () => {
      const a = tiles[0].getBoundingClientRect();
      const b = tiles.find(tile => tile.getBoundingClientRect().top > a.top + 1)?.getBoundingClientRect();
      return b && b.top < a.bottom - 1;
    };
    const rowsDoNotOverlap = !hasOverlap();
    const stack = [...root.querySelectorAll('.studio-filters button')].find(button => button.textContent === '叠放');
    const list = root.querySelector('[aria-label="切换列表和卡片视图"]');
    stack.click();
    const stacked = grid.hasAttribute('data-stack') && hasOverlap();
    list.click();
    const listed = grid.hasAttribute('data-list') && !grid.hasAttribute('data-stack');
    list.click();
    const returnedToCards = !grid.hasAttribute('data-list') && !grid.hasAttribute('data-stack') && !hasOverlap();
    return { rowsDoNotOverlap, stacked: Boolean(stacked), listed, returnedToCards };
  })()`);
  assert.deepEqual(layouts, { rowsDoNotOverlap: true, stacked: true, listed: true, returnedToCards: true },
    "The three gallery layouts have distinct, stable card geometry");
  const beforeRefresh = await evaluate(`(() => {
    const grid = ${root}.querySelector('.studio-grid');
    const tile = grid.querySelector('.studio-tile');
    window.studioPreservedTile = tile;
    window.studioPreservedImage = tile.querySelector('img');
    window.studioPreservedImage.src = 'data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///ywAAAAAAQABAAACAUwAOw==';
    grid.scrollTop = 1000;
    return grid.scrollTop;
  })()`);
  assert.ok(beforeRefresh > 0, "The fixture must exercise a scrollable gallery");
  await evaluate(`Array.from(${root}.querySelectorAll('.studio-bar button')).find(button => button.textContent === "刷新").click()`);
  assert.deepEqual(await readControlAction(session), { action: null, workspace: { operation: "refresh" } });
  await finishStudioWorkspace(session, {
    current: { id: "wallpaper-0", title: "Wallpaper 0", type: "场景" },
    items: manyItems, lists: [], imported: [],
  });
  assert.deepEqual(await evaluate(`(() => {
    const grid = ${root}.querySelector('.studio-grid');
    return { scroll: grid.scrollTop, sameTile: grid.querySelector('.studio-tile') === window.studioPreservedTile,
      sameImage: grid.querySelector('img') === window.studioPreservedImage,
      imageStillLoaded: Boolean(window.studioPreservedImage.getAttribute('src')) };
  })()`), { scroll: beforeRefresh, sameTile: true, sameImage: true, imageStillLoaded: true },
  "A repeated gallery result must retain scroll position and existing image nodes");
  const scrollRun = await evaluate(`new Promise(resolve => {
    const grid = ${root}.querySelector('.studio-grid');
    let replacements = 0;
    let frames = 0;
    let previous = 0;
    let longest = 0;
    const changes = new MutationObserver(records => {
      for (const record of records) replacements += record.removedNodes.length;
    });
    changes.observe(grid, { childList: true });
    function step(now) {
      if (previous) longest = Math.max(longest, now - previous);
      previous = now;
      grid.scrollTop = frames % 2 ? 0 : grid.scrollHeight;
      if (++frames < 30) requestAnimationFrame(step);
      else {
        changes.disconnect();
        resolve({ frames, replacements, longest });
      }
    }
    requestAnimationFrame(step);
  })`);
  assert.equal(scrollRun.frames, 30);
  assert.equal(scrollRun.replacements, 0, "Scrolling must not remove and recreate thumbnail cards");
  console.log(`Gallery scroll exercised ${scrollRun.frames} frames, longest interval ${scrollRun.longest.toFixed(1)} ms`);
  await evaluate("new Promise(resolve => setTimeout(resolve, 120))");
  const pendingCover = await readControlAction(session);
  if (pendingCover.workspace?.operation === "covers") await finishStudioWorkspace(session, {});
  await evaluate(`${root}.querySelector('[role="tab"][aria-selected="true"]').dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowLeft',bubbles:true}))`);
  assert.equal(await evaluate(selectedTab), "我的收藏");
  await evaluate(`${root}.querySelector('[role="tab"][aria-selected="true"]').dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowLeft',bubbles:true}))`);
  assert.equal(await evaluate(selectedTab), "外观");
  assert.equal(await evaluate(`${root}.querySelector('[data-setting="glass-titlebar"]').closest('[role=tabpanel]').hidden`), false);
  await evaluate(`document.getElementById('native-tab').dispatchEvent(new PointerEvent('pointerdown',{bubbles:true,composed:true}))`);
  assert.equal(await evaluate(`${root}.querySelector('.settings').hidden`), true);
  await evaluate(`document.querySelector('[data-app-shell-tab-row]').remove();
    document.querySelector('[data-app-shell-tab-panel-controller="right"]').remove()`);
  await command("Emulation.setDeviceMetricsOverride", { width: 760, height: 640, deviceScaleFactor: 1, mobile: false });
  await updateControls(session, previewPreferences, true);
  await evaluate(`${dock}.click()`);
  assert.equal(await evaluate(`(() => {
    const panel = ${root}.querySelector('.settings');
    const titlebar = document.querySelector('[data-app-shell-titlebar]');
    return panel.matches(':popover-open') && Math.abs(panel.getBoundingClientRect().top - titlebar.getBoundingClientRect().bottom) < 1;
  })()`), true, "The titlebar icon opens the floating workspace when the right tab area is closed");
  assert.equal(await evaluate(selectedTab), "播放", "Reopening resets the workspace to playback");
  assert.deepEqual(await evaluate(workspaceHeaderOrder), ["dock-heading", "studio-bar", "studio-tabs"]);
  assert.deepEqual(await readControlAction(session), { action: null, workspace: { operation: "list" } });
  await finishStudioWorkspace(session, {});
  await evaluate(`${dock}.click()`);
  const hit = await evaluate(`(() => {
    const trigger = ${root}.querySelector('.trigger');
    const rect = trigger.getBoundingClientRect();
    const x = rect.left + rect.width / 2;
    const y = rect.top + rect.height / 2;
    return {x, y, clickable: trigger.getRootNode().elementFromPoint(x,y) === trigger};
  })()`);
  assert.equal(hit.clickable, true);
  await command("Input.dispatchMouseEvent", { type: "mousePressed", x: hit.x, y: hit.y, button: "left", clickCount: 1 });
  await command("Input.dispatchMouseEvent", { type: "mouseReleased", x: hit.x, y: hit.y, button: "left", clickCount: 1 });
  assert.equal(await evaluate(`${root}.querySelector('[aria-label="外观菜单"]').hidden`), false);
  await evaluate("new Promise(resolve => setTimeout(resolve, 165))");
  assert.ok(await evaluate(`(() => {
    const menu = ${root}.querySelector('[aria-label="外观菜单"]');
    const rows = [...menu.querySelectorAll("button")];
    const left = rows[0].querySelector("span").getBoundingClientRect().left;
    return rows.length === 7 && rows.every(row => {
      const text = row.querySelector("span").getBoundingClientRect();
      const icon = row.querySelector("svg").getBoundingClientRect();
      return icon.width > 0 && icon.right < text.left && Math.abs(text.left - left) < 1 &&
        row.scrollWidth <= row.clientWidth && row.getBoundingClientRect().height >= 27;
    }) && menu.querySelector('[data-icon="focus"]').getAttribute("aria-pressed") === "false";
  })()`), "Appearance commands align with unclipped text, icons and a synchronized focus control");
  await screenshot("appearance-commands.png");
  await evaluate(`[...${root}.querySelectorAll('[aria-label="外观菜单"] button')]
    .find(button => button.textContent === '打开 Skin Studio').click()`);
  assert.deepEqual(await readControlAction(session), { action: null, workspace: { operation: "show" } });
  await finishStudioWorkspace(session, true);
  await evaluate(`${root}.querySelector('.trigger').click()`);
  const nextFromMenu = `[...${root}.querySelectorAll('[aria-label="外观菜单"] button')]
    .find(button => button.textContent === '下一张壁纸')`;
  await evaluate(`(${nextFromMenu}).click()`);
  assert.equal(await evaluate(`(${nextFromMenu}).disabled`), true);
  await settleActivity();
  assert.equal(await evaluate(`!!${loading}?.closest('[aria-label="外观菜单"] [data-icon="next"]')`), true);
  await screenshot("menu-loading.png");
  assert.deepEqual(await readControlAction(session), { action: null, workspace: { operation: "next-active" } });
  await finishStudioWorkspace(session, null, "没有找到可切换的下一张壁纸。");
  const menuStatus = `${root}.querySelector('[aria-label="外观菜单"] [role="status"]')`;
  assert.equal(await evaluate(`${menuStatus}.hidden`), false);
  assert.equal(await evaluate(`${menuStatus}.textContent`), "没有找到可切换的下一张壁纸。");
  await settleActivity();
  assert.equal(await evaluate(`!!${loading}`), false, "Failed commands release the floating indicator");
  await evaluate(`(${nextFromMenu}).click()`);
  assert.deepEqual(await readControlAction(session), { action: null, workspace: { operation: "next-active" } });
  const targetIdentity = "a".repeat(64);
  await finishStudioWorkspace(session, { current: { id: "wallpaper-2", title: "Wallpaper 2", appearanceIdentity: targetIdentity } });
  assert.equal(await evaluate(`${root}.querySelector('[aria-label="外观菜单"]').hidden`), true);
  await settleActivity();
  assert.equal(await evaluate(`${loading}?.matches(":popover-open")`), true, "The pending frame outlives the closed menu");
  await evaluate(`(() => {
    const controls = window.__CODEX_SKIN_STUDIO_CONTROLS__;
    controls.wallpaperTransfer("next", "${targetIdentity}", true);
    controls.wallpaperTransfer("next", "${targetIdentity}", false);
  })()`);
  await settleActivity();
  assert.equal(await evaluate(`!!${loading}`), false, "The completed handoff clears the waiting state");
  await evaluate(`${root}.querySelector('.trigger').click()`);
  assert.equal(await evaluate(`(() => {
    const menu = ${root}.querySelector('[aria-label="外观菜单"]');
    const box = menu.getBoundingClientRect();
    return ${root}.elementFromPoint(box.left + 12, box.top + 12)?.closest('.surface') === menu;
  })()`), true, "The left sidebar must not hit-test in front of the overlay");
  await evaluate(`(() => {
    ${root}.querySelector('[aria-label="外观菜单"] button').click();
    const input = ${root}.querySelector('[data-setting="set-reveal"]');
    input.focus();
    input.value = "35";
    input.dispatchEvent(new Event("input"));
  })()`);
  await evaluate("new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
  assert.equal(await evaluate("getComputedStyle(document.getElementById('codex-dream-skin-media')).opacity"), "0.35");
  assert.equal(await evaluate(`getComputedStyle(${mediaBox}).filter`), "blur(0px)");
  assert.deepEqual(await readControlAction(session), { action: null });
  await evaluate(`${root}.querySelector('[data-setting="set-reveal"]').blur()`);
  await evaluate("new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
  assert.equal(await evaluate("getComputedStyle(document.getElementById('codex-dream-skin-media')).opacity"), "1");
  assert.equal(await evaluate(`getComputedStyle(${mediaBox}).filter`), "blur(0px)");
  await evaluate(`${root}.querySelector('.trigger').click(); ${root}.querySelector('.trigger').click()`);
  await evaluate(`[...${root}.querySelectorAll('[aria-label="外观菜单"] button')]
    .find(button => button.textContent === '开启专注模式').click()`);
  const { action } = await readControlAction(session);
  assert.equal(action, "focus");
  const focused = await applyStudioAction(preferencePath, action);
  await updateControls(session, focused, true);
  assert.deepEqual(await readStudioPreferences(preferencePath), { paused: false, focused: true });
  assert.equal(await evaluate("document.getElementById('codex-dream-skin-media').paused"), true);
  assert.equal(await evaluate("document.documentElement.style.getPropertyValue('--ds-user-surface-alpha')"), "0.93");
  const invokePlayback = (...args) => promisify(execFile)(process.execPath, [
    resolve("windows/scripts/studio-session.mjs"), "apply", preferencePath, ...args,
  ]);
  await Promise.all([invokePlayback("unfocus"), invokePlayback("pause")]);
  const unfocused = await readStudioPreferences(preferencePath);
  assert.deepEqual(unfocused, { paused: true, focused: false });
  await updateControls(session, unfocused);
  assert.equal(await evaluate("document.documentElement.style.getPropertyValue('--ds-user-surface-alpha')"), "");

  await removeFromSession(session);
  assert.equal(await evaluate(`getComputedStyle(document.querySelector('${backingSelector}'), '::before').backgroundColor`),
    "rgb(51, 33, 25)", "Removing the skin restores the native surface");
  assert.equal(await evaluate("document.getElementById('root').hasAttribute('data-dream-titlebar-pane')"), false);
  assert.equal(await evaluate("document.querySelectorAll('[data-dream-titlebar-layer]').length"), 0);
  assert.deepEqual(await evaluate(`({sameDocument: window.documentMarker === 42,
    sameDraft: window.draftMarker === document.getElementById('draft'),
    draft: document.getElementById('draft').value, scroll: document.getElementById('scroll').scrollTop,
    restored: !${active} && !window.__CODEX_DREAM_SKIN_HEARTBEAT__ &&
      !document.querySelector('[data-codex-skin-studio]') && !document.getElementById('codex-dream-skin-media')})`),
  { sameDocument: true, sameDraft: true, draft: "unsent text", scroll: 130, restored: true });
  await command("Page.navigate", { url: "about:blank" });
  await checkVisualizationPaper(session, blue, blueAlt);
  await command("Page.navigate", { url: fixtureUrl + "?restart=1" });
  for (let attempt = 0; attempt < 80 && !await evaluate("location.search === '?restart=1' && Boolean(document.getElementById('draft'))"); attempt++) {
    await new Promise(ready => setTimeout(ready, 25));
  }
  await evaluate(`(${addNativeToolbar})()`);
  assert.equal(await mountControls(session, appearanceSource, previewPreferences), true);
  const [freshWallpaperButton, freshNativeButton] = await evaluate(measureToolbar);
  assert.deepEqual(freshWallpaperButton, freshNativeButton, "A fresh renderer mounts the same native-looking toolbar button");
  assert.equal(await evaluate("document.querySelectorAll('[data-studio-toolbar]').length"), 1);
  assert.deepEqual(await evaluate(`(async () => {
    const header = document.querySelector("[data-app-shell-titlebar]");
    const page = document.createElement("div");
    page.setAttribute("data-app-shell-active-page", "true");
    header.before(page);
    page.append(header);
    const other = page.cloneNode(true);
    other.querySelector("[data-studio-toolbar]")?.remove();
    other.setAttribute("data-app-shell-active-page", "false");
    page.after(other);
    const frames = () => new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done)));
    await frames();
    const result = [];
    for (const active of [other, page]) {
      for (const candidate of [page, other]) candidate.setAttribute("data-app-shell-active-page", String(active === candidate));
      await frames();
      result.push([!!active.querySelector("[data-studio-toolbar]"), document.querySelectorAll("[data-studio-toolbar]").length]);
    }
    other.remove();
    page.replaceWith(header);
    await frames();
    return result;
  })()`), [[true, 1], [true, 1]], "The icon follows cached active pages even when both are visible during a transition");
  await evaluate(`(() => {
    const toggle = document.getElementById("workspace-layout-toggle");
    const end = toggle.parentElement;
    const share = end.querySelector("button");
    share.setAttribute("data-chat-share-button", "");
    share.style.cssText = "width:32px;height:32px;flex:none;padding:0";
    end.style.gap = "6px";
    const capsule = document.createElement("div");
    capsule.style.cssText = "display:flex;gap:2px;padding:2px;align-items:center";
    end.append(capsule);
    toggle.style.width = toggle.style.height = "24px";
    capsule.append(toggle);
  })()`);
  for (const zoom of [1, 1.25, 1.5, 1]) {
    await evaluate(`document.getElementById("root").style.zoom = "${zoom}"`);
    await updateControls(session, previewPreferences, true);
    await updateControls(session, previewPreferences, true);
    assert.ok(await evaluate(`(() => {
      const [a, b, c] = [document.querySelector("[data-chat-share-button]"), ${dock},
        document.getElementById("workspace-layout-toggle")].map(el => el.getBoundingClientRect());
      const x = r => r.left + r.width / 2, y = r => r.top + r.height / 2;
      return Math.abs(x(a) + x(c) - 2 * x(b)) < 1 && Math.abs(y(a) - y(b)) < 1 &&
        a.right <= b.left && b.right <= c.left && document.querySelectorAll("[data-studio-toolbar]").length === 1;
    })()`), `Chat toolbar has balanced spacing and distinct click targets at zoom ${zoom}`);
  }
  await evaluate("document.getElementById('root').style.removeProperty('zoom')");
  await evaluate(`(() => {
    const sidebar = document.createElement('aside'); sidebar.className = 'app-shell-left-panel';
    const rail = document.createElement('nav'); rail.className = 'group/sidebar-rail';
    const usage = document.createElement('button'); usage.setAttribute('aria-label', 'Usage');
    rail.append(usage); sidebar.append(rail); document.body.append(sidebar);
  })()`);
  await updateControls(session, { ...previewPreferences, codexUpdate: {
    available: true, runningVersion: '26.1123.1', installedVersion: '26.1209.2',
  } });
  const updateNotice = await evaluate(`(() => {
    const host = document.querySelector('[data-codex-skin-studio-update]');
    const root = host?.shadowRoot;
    const badge = root?.querySelector('.badge');
    const result = { present: Boolean(badge), accessible: badge?.getAttribute('aria-label'),
      versions: root?.querySelector('.versions')?.textContent,
      instructions: root?.querySelector('.panel p:last-child')?.textContent,
      position: root ? getComputedStyle(host).left : null };
    badge?.click();
    result.dialogOpened = root?.querySelector('[role=dialog]')?.hidden === false;
    result.focusable = badge?.tagName === 'BUTTON' && badge?.tabIndex >= 0;
    return result;
  })()`);
  assert.deepEqual(updateNotice, {
    present: true, accessible: "Codex 新版已安装",
    versions: "当前版本 26.1123.1 · 已安装版本 26.1209.2",
    instructions: "保存当前工作后，彻底退出所有 Codex 和 ChatGPT 窗口及托盘程序，再从「Codex - 带壁纸启动」重新打开。",
    position: "0px", dialogOpened: true, focusable: true,
  }, "A keyboard-accessible update notice shows versions and safe restart steps");
  assert.equal(await evaluate("document.querySelector('[data-codex-skin-studio-update]')?.parentElement?.className"), "group/sidebar-rail",
    "The update badge is inserted into the narrow left rail");
  await evaluate(`(() => {
    const nativeUpdate = document.createElement('button');
    nativeUpdate.setAttribute('aria-label', 'Check for updates');
    document.querySelector('aside.app-shell-left-panel nav[class*="sidebar-rail"]').append(nativeUpdate);
  })()`);
  await updateControls(session, { ...previewPreferences, codexUpdate: {
    available: true, runningVersion: '26.1123.1', installedVersion: '26.1209.2',
  } });
  assert.equal(await evaluate("document.querySelector('[data-codex-skin-studio-update]')"), null,
    "A recognizable native update control suppresses the duplicate Studio notice");
  await evaluate("document.querySelector('[aria-label=\\\"Check for updates\\\"]')?.remove()");
  await updateControls(session, { ...previewPreferences, codexUpdate: {
    available: true, runningVersion: '26.1123.1', installedVersion: '26.1209.2',
  } });
  assert.ok(await evaluate("document.querySelector('[data-codex-skin-studio-update]')"),
    "The Studio notice returns after the native control disappears");
  await updateControls(session, { ...previewPreferences, codexUpdate: null });
  assert.equal(await evaluate("document.querySelector('[data-codex-skin-studio-update]')"), null,
    "The update notice is removed when no update is available");
  // A busy settings bridge should preserve the final value of each control.
  const settingsRoot = `document.querySelector('[data-codex-skin-studio]').shadowRoot`;
  const controlChange = (kind, value, commit = true) => evaluate(`(() => {
    const input = ${settingsRoot}.querySelector('[data-setting="${kind}"]');
    input.value = '${value}';
    input.dispatchEvent(new Event('input'));
    if (${commit}) input.dispatchEvent(new Event('change'));
  })()`);
  await evaluate(`${settingsRoot}.querySelector('.trigger').click();
    ${settingsRoot}.querySelector('[aria-label="外观菜单"] button').click()`);
  assert.equal(await evaluate(`${settingsRoot}.querySelectorAll('details:not(.region-options) [data-setting]').length`), 11);
  assert.equal(await evaluate(`${settingsRoot}.querySelectorAll('details [data-setting="scene-resolution"]').length`), 1);
  assert.equal(await evaluate(`${settingsRoot}.querySelectorAll('details [data-setting="scene-performance"]').length`), 1,
    "Closing the workspace restores exactly one mode control to the compact inspector");
  assert.equal(await evaluate(`${settingsRoot}.querySelectorAll('.region-options .glass-controls [data-setting]').length`), 4,
    "The compact inspector restores the same four region controls after docking");
  assert.equal(await evaluate(`${settingsRoot}.querySelectorAll('.region-options [data-setting="glass-top-fade"]').length`), 1,
    "Docking keeps exactly one independent gradient switch");
  const closedPreview = await evaluate(`(async () => {
    const shadow = ${settingsRoot};
    const input = shadow.querySelector('[data-setting="glass-gloss"]'), before = input.value;
    const frame = () => new Promise(r => requestAnimationFrame(r));
    input.value = Number(before) > 40 ? 10 : 80;
    input.dispatchEvent(new Event("input"));
    await frame();
    shadow.querySelector('.trigger').click();
    await frame();
    const after = input.value;
    shadow.querySelector('.trigger').click();
    shadow.querySelector('[aria-label="外观菜单"] button').click();
    return {before, after, opened: input.value, editing: input.editing};
  })()`);
  assert.equal(closedPreview.before, closedPreview.after, "Closing the inspector drops uncommitted glass input");
  assert.equal(closedPreview.before, closedPreview.opened);
  assert.equal(closedPreview.editing, false);
  assert.deepEqual(await readControlAction(session), { action: null });
  const lookA = { ...previewPreferences, wallpaperIdentity: "a".repeat(64), accentColor: "#C29BB5", paletteMode: 2 };
  const lookB = { ...previewPreferences, wallpaperIdentity: "b".repeat(64), reveal: 68, paletteMode: 3 };
  await applyToSession(session, blueAlt);
  assert.equal(await mountControls(session, appearanceSource, lookA), true);
  const colorRow = settingsRoot + ".querySelector('.look-color')";
  const reveal = settingsRoot + ".querySelector('[data-setting=\"set-reveal\"]')";
  assert.equal(await evaluate(colorRow + ".hidden"), false);
  assert.equal(await evaluate(colorRow + ".querySelector('.sample').textContent"), "#C29BB5");
  const currentRevision = await evaluate(active + ".revision");
  const swatch = { ...lookA, accentColor: "#7889C7" };
  const framePasses = await evaluate(active + ".metrics.rootPasses");
  assert.equal(await refreshWallpaperLook(session, swatch, "outdated"), false);
  assert.equal(await refreshWallpaperLook(session, lookB, currentRevision), false);
  assert.equal(await evaluate(colorRow + ".querySelector('.sample').textContent"), "#C29BB5");
  assert.equal(await refreshWallpaperLook(session, swatch, currentRevision), true);
  assert.equal(await evaluate(colorRow + ".querySelector('.sample').textContent"), "#7889C7");
  assert.equal(await evaluate(active + ".metrics.rootPasses"), framePasses, "Color-only edits must leave media and framing alone");
  assert.equal(await refreshWallpaperLook(session, { ...swatch, reveal: 62 }, currentRevision), true);
  assert.equal(await evaluate(reveal + ".value"), "62", "A mixed change must also refresh other fields");
  assert.equal(await refreshWallpaperLook(session, lookA, currentRevision), true);
  await evaluate(colorRow + ".querySelector('[aria-label=恢复这张壁纸的自动配色]').click()");
  assert.deepEqual(await readControlAction(session, 600),
    { identity: lookA.wallpaperIdentity, action: { kind: "accent-color", value: -1 } });
  assert.equal(await refreshWallpaperLook(session, swatch, currentRevision), false, "A file event cannot acknowledge a pending reset");
  await updateControls(session, { ...lookA, accentColor: null }, true, null, 600);
  assert.equal(await evaluate(colorRow + ".hidden"), false, "Automatic colors keep the picker accessible");
  assert.equal(await evaluate(colorRow + ".querySelector('[aria-label=恢复这张壁纸的自动配色]').getAttribute('aria-disabled')"), "true");
  const firstChip = colorRow + ".querySelector('.look-swatch:not([hidden])')";
  assert.equal(await evaluate(firstChip + ".value"), "#C46A2A", "Sample the original art, not the interface tint");
  const tint = "document.documentElement.style.getPropertyValue('--ds-wallpaper-tint')";
  const beforePick = await evaluate(tint);
  const beforeAnalysis = await evaluate(active + ".metrics.analysisRuns");
  await evaluate(firstChip + ".click()");
  assert.deepEqual(await readControlAction(session, 610),
    { identity: lookA.wallpaperIdentity, action: { kind: "accent-color", value: 0xc46a2a } });
  await evaluate("new Promise(resolve => requestAnimationFrame(() => resolve(true)))");
  assert.notEqual(await evaluate(tint), beforePick, "A pick previews before the setting is acknowledged");
  assert.equal(await evaluate(firstChip + ".getAttribute('aria-pressed')"), "true");
  await updateControls(session, { ...lookA, accentColor: "#C46A2A" }, true, null, 610);
  await evaluate(firstChip + ".click()");
  assert.deepEqual(await readControlAction(session, 611),
    { identity: lookA.wallpaperIdentity, action: { kind: "accent-color", value: -1 } });
  await updateControls(session, { ...lookA, accentColor: null, paletteMode: 1 }, true, null, 611);
  const pickButton = colorRow + ".querySelector('.sample')";
  const pickFrame = colorRow + ".querySelector('.pick-frame')";
  const openPicker = async () => {
    await evaluate(pickButton + ".click()");
    const rect = await evaluate(`(async () => {
      const frame = ${pickFrame};
      for (let i = 0; i < 100 && !frame.clientWidth; i++) await new Promise(r => setTimeout(r, 20));
      return frame.getBoundingClientRect().toJSON();
    })()`);
    assert.ok(rect.width > 0 && rect.height > 0 && rect.left >= 0 && rect.right <=
      await evaluate("innerWidth + 1"), "The complete wallpaper frame fits inside the editor");
    return { x: rect.left + rect.width / 4, y: rect.top + rect.height / 2 };
  };
  assert.equal(await evaluate(pickButton + ".textContent"), "取色");
  const startPick = await openPicker();
  await command("Input.dispatchMouseEvent", { type: "mouseMoved", ...startPick });
  await evaluate("new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(() => resolve(true))))");
  assert.equal(await evaluate(colorRow + ".querySelector('.pick-code').textContent"), "#C46A2A");
  assert.deepEqual(await readControlAction(session), { action: null }, "Moving the loupe must not save or recolor Codex");
  await command("Input.dispatchKeyEvent", { type: "keyDown", key: "Escape", code: "Escape", windowsVirtualKeyCode: 27 });
  await command("Input.dispatchKeyEvent", { type: "keyUp", key: "Escape", code: "Escape", windowsVirtualKeyCode: 27 });
  assert.equal(await evaluate(pickFrame + ".width"), 0, "Closing releases the frozen frame");
  assert.equal(await evaluate(settingsRoot + ".querySelector('.settings').hidden"), false, "Escape closes only the picker");
  assert.deepEqual(await readControlAction(session), { action: null });
  const artPick = await openPicker();
  await command("Input.dispatchMouseEvent", { type: "mousePressed", button: "left", clickCount: 1, ...artPick });
  await command("Input.dispatchMouseEvent", { type: "mouseReleased", button: "left", clickCount: 1, ...artPick });
  assert.deepEqual(await readControlAction(session, 613),
    { identity: lookA.wallpaperIdentity, action: { kind: "accent-color", value: 0xc46a2a } });
  await updateControls(session, { ...lookA, accentColor: "#C46A2A" }, true, null, 613);
  assert.equal(await evaluate(pickFrame + ".width"), 0);
  // A scene is a live renderer-owned source. Opening the picker must not
  // detach it, keep reading it on hover or write to a subsequent wallpaper.
  await evaluate(`(() => {
    const scene = document.createElement("canvas");
    scene.id = "codex-skin-studio-scene";
    scene.width = 2560; scene.height = 1440;
    scene.setAttribute("data-ready", "");
    scene.getContext("2d").fillStyle = "#01a0b9";
    scene.getContext("2d").fillRect(0, 0, 2560, 1440);
    document.body.appendChild(scene);
  })()`);
  await openPicker();
  assert.equal(await evaluate(`(() => {
    const scene = document.getElementById("codex-skin-studio-scene"), frame = ${pickFrame};
    scene.getContext("2d").clearRect(0, 0, 2560, 1440);
    frame.dispatchEvent(new KeyboardEvent("keydown", { key: "ArrowRight", bubbles: true }));
    return scene.isConnected && frame.width * frame.height <= 1048576 &&
      ${colorRow}.querySelector(".pick-code").textContent === "#01A0B9";
  })()`), true, "The bounded snapshot is independent of later live frames");
  await evaluate("document.getElementById('codex-skin-studio-scene').remove()");
  await updateControls(session, lookB);
  assert.equal(await evaluate(pickFrame + ".width"), 0);
  await evaluate(pickFrame + ".dispatchEvent(new KeyboardEvent('keydown',{key:'Enter', bubbles:true}))");
  assert.deepEqual(await readControlAction(session), { action: null }, "A stale frame cannot set another wallpaper's color");
  await updateControls(session, { ...lookA, accentColor: null, paletteMode: 1 });
  const customInput = colorRow + ".querySelector('.hex-edit input')";
  const sendHex = value => evaluate(customInput + ".value=" + JSON.stringify(value) + ";" +
    customInput + ".dispatchEvent(new KeyboardEvent('keydown',{key:'Enter', bubbles:true}))");
  await evaluate(colorRow + ".querySelector('.sample').click()");
  await sendHex("#xyz");
  assert.deepEqual(await readControlAction(session), { action: null });
  await sendHex("01a0b9");
  assert.deepEqual(await readControlAction(session, 612),
    { identity: lookA.wallpaperIdentity, action: { kind: "accent-color", value: 0x01a0b9 } });
  await updateControls(session, { ...lookA, accentColor: "#01A0B9", paletteMode: 0 }, true, null, 612);
  assert.equal(await evaluate(colorRow + ".querySelector('.sample').textContent"), "#01A0B9");
  assert.equal(await evaluate(active + ".metrics.analysisRuns"), beforeAnalysis, "Color edits reuse the original artwork readback");
  await evaluate(colorRow + ".querySelector('.sample').click()");
  await updateControls(session, lookB);
  await sendHex("FF0011");
  assert.deepEqual(await readControlAction(session), { action: null }, "A stale draft cannot color the next wallpaper");
  await updateControls(session, { ...lookA, accentColor: null });
  await evaluate(reveal + ".value='24';" + reveal + ".dispatchEvent(new Event('input'))");
  assert.equal(await refreshWallpaperLook(session, swatch, currentRevision), false, "A file event cannot interrupt dragging");
  await updateControls(session, lookB);
  await evaluate(reveal + ".value='28';" + reveal + ".dispatchEvent(new Event('change'))");
  assert.deepEqual(await readControlAction(session), { action: null }, "A drag never commits to the next wallpaper");
  assert.equal(await evaluate(reveal + ".value"), "68");
  await evaluate(reveal + ".dispatchEvent(new PointerEvent('pointerdown'))");
  await controlChange("set-reveal", 83);
  assert.deepEqual(await readControlAction(session, 601),
    { identity: lookB.wallpaperIdentity, action: { kind: "set-reveal", value: 83 } });
  await updateControls(session, { ...lookB, reveal: 83 }, true, null, 601);
  await updateControls(session, previewPreferences);
  await controlChange("set-reveal", 41);
  assert.deepEqual(await readControlAction(session, 604), { action: { kind: "set-reveal", value: 41 } });
  await updateControls(session, { ...previewPreferences, reveal: 7 }, true, null, 603);
  assert.equal(await evaluate(`${settingsRoot}.querySelector('[data-setting="set-reveal"]').value`), "41",
    "A late setting acknowledgement cannot roll back live input");
  await controlChange("set-zoom", 110);
  await controlChange("set-zoom", 126);
  await controlChange("glass-blur", 8);
  await controlChange("set-reveal", 73);
  assert.deepEqual(await readControlAction(session), { action: null });
  const queuedControls = `['set-reveal','set-zoom','glass-blur'].map(k =>
    ${settingsRoot}.querySelector('[data-setting="' + k + '"]').value)`;
  assert.deepEqual(await evaluate(queuedControls), ["73","126","8"]);
  let preferencesNow = { ...previewPreferences, reveal: 41 };
  for (const [kind, value, changes] of [
    ["set-zoom", 126, { zoom: 126, framing: { x: .5, y: .5, zoom: 1.26, mode: "cover" } }],
    ["glass-blur", 8, { glass: { enabled: true, blur: 8, sidebar: false, titlebar: false, gloss: 80 } }],
    ["set-reveal", 73, { reveal: 73 }],
  ]) {
    await updateControls(session, preferencesNow, true, null, kind === "set-zoom" ? 604 : null);
    assert.deepEqual(await readControlAction(session), { action: { kind, value } });
    assert.deepEqual(await evaluate(queuedControls), ["73","126","8"], "A previous reply cannot overwrite newer input");
    preferencesNow = { ...preferencesNow, ...changes };
  }
  await updateControls(session, preferencesNow, true);
  assert.deepEqual(await readControlAction(session), { action: null });
  assert.deepEqual(await evaluate(`(() => {
    const root = ${settingsRoot};
    const editor = root.querySelector('[data-setting="set-zoom"]').parentElement.querySelector('.value input');
    editor.focus();
    editor.value = '270';
    editor.dispatchEvent(new Event('input'));
    editor.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    return [root.querySelector('[data-setting="set-zoom"]').value, editor.value, root.querySelector('.settings').hidden];
  })()`), ["126", "126", false], "Escape discards the numeric edit without closing preferences");
  assert.deepEqual(await readControlAction(session), { action: null });
  await evaluate(`${settingsRoot}.querySelector('.trigger').click()`);
  await command("Emulation.setDeviceMetricsOverride", { width: 1030, height: 824, deviceScaleFactor: 1.25, mobile: false });
  await evaluate(`${dock}.click()`);
  assert.deepEqual(await readControlAction(session), { action: null, workspace: { operation: "list" } });
  const bigLibrary = Array.from({length: 5000}, (_,index) => ({
    id: "big-" + index, title: "山与海 [ " + index + " ]", type: "scene", canApply: true, cover: false,
  }));
  bigLibrary[3020].title += "🌌".repeat(160) + " Night train" + " ".repeat(48) + "[4K]";
  await finishStudioWorkspace(session, { current: fixtureScene, items: bigLibrary, lists: [], imported: [], favoritePlaylist: favorites });
  await evaluate(`${settingsRoot}.querySelector('#studio-tab-look').click()`);
  // The same editor is mounted inside the docked wallpaper workspace.
  // Verify video readback directly against a decoded frame, not its poster.
  await updateControls(session, { ...lookA, accentColor: null });
  await evaluate(`(async () => {
    const movie = document.createElement("video");
    movie.id = "codex-dream-skin-media";
    movie.muted = true;
    movie.src = URL.createObjectURL(new Blob([Uint8Array.from(atob("${video.toString("base64")}"), c => c.charCodeAt(0))],
      { type: "video/webm" }));
    document.body.appendChild(movie);
    await movie.play();
    movie.pause();
  })()`);
  await openPicker();
  assert.equal(await evaluate(`(() => {
    const movie = document.getElementById("codex-dream-skin-media"), frame = ${pickFrame};
    const expected = document.createElement("canvas");
    expected.width = movie.videoWidth;
    expected.height = movie.videoHeight;
    const ctx = expected.getContext("2d");
    ctx.drawImage(movie, 0, 0);
    const editor = ${colorRow}.querySelector(".hex-edit");
    const ok = editor.scrollWidth <= editor.clientWidth + 1 && frame.width === expected.width &&
      frame.height === expected.height && frame.toDataURL() === expected.toDataURL();
    URL.revokeObjectURL(movie.src);
    movie.remove();
    return ok;
  })()`), true, "The workspace uses the video frame and keeps its controls inside the dock");
  await evaluate(`${settingsRoot}.querySelector('#studio-tab-play').click()`);
  assert.equal(await evaluate(pickFrame + ".width"), 0, "Changing workspace tabs releases the sample");
  assert.deepEqual(await readControlAction(session), { action: null });
  await updateControls(session, preferencesNow, true);
  await evaluate(`${settingsRoot}.querySelector('#studio-tab-look').click()`);
  // Short split-screen docks must not wrap the playback actions and push
  // a glass setting out of view while the region diagram is in use.
  const compactGlass = await evaluate(`(() => {
    const root = ${settingsRoot}, css = document.createElement("style");
    const box = name => root.querySelector(name).getBoundingClientRect();
    root.appendChild(css);
    try {
      return [28, 31, 37.62].map(width => {
        css.textContent = ".settings[data-studio-docked]{width:" + width +
          "em!important;height:35.25em!important;max-height:none!important;max-width:none!important}";
        const cover = box(".studio-poster"), bar = box(".studio-bar");
        return box(".glass-editor").height > 0 &&
          box(".glass-editor").height <= box(".dock-controls").height + 1 &&
          box(".glass-diagram").right <= box(".glass-controls").left &&
          bar.height < box(".settings").height * .17 &&
          cover.width > 0 && Math.abs(cover.width - cover.height * 16 / 9) < 1;
      });
    } finally { css.remove(); }
  })()`);
  assert.deepEqual(compactGlass, [true, true, true], "The complete glass editor fits under a single 16:9 player row");

  // Rebind the very same switch before the previous write is acknowledged.
  const toggleTop = async (area, click = false) => evaluate(`(() => {
    const panel = ${settingsRoot};
    panel.querySelector('[data-region="${area}"]').click();
    const field = panel.querySelector('[data-setting="region-${area}-enabled"]');
    if (${click}) field.click();
    return [field.getAttribute("aria-checked"), field.disabled, panel.querySelector(".glass-state").textContent];
  })()`);
  const topPrefs = { ...preferencesNow, glass: { ...preferencesNow.glass, enabled:true, titlebar:false } };
  await updateControls(session, topPrefs);
  assert.deepEqual(await toggleTop("menu", true), ["true", false, "已开启 · 已自定义"]);
  assert.deepEqual((await readControlAction(session, 705)).action, {kind:"region-menu-enabled",value:1});
  assert.deepEqual(await toggleTop("titlebar"), ["false", false, "已关闭 · 跟随默认"]);
  assert.deepEqual(await toggleTop("titlebar", true), ["true", false, "已开启 · 已自定义"]);
  const menuOnly = { ...topPrefs, glass: { ...topPrefs.glass, regions: { menu: {enabled:true} } } };
  await updateControls(session, menuOnly, true, null, 705);
  assert.deepEqual((await readControlAction(session, 706)).action, {kind:"region-titlebar-enabled",value:1});
  assert.equal((await toggleTop("menu"))[0], "true");
  const bothOn = { ...topPrefs.glass, regions:{menu:{enabled:true},titlebar:{enabled:true}} };
  await updateControls(session, {...topPrefs,glass:bothOn}, true, null, 706);
  const chromeButton = `${settingsRoot}.querySelector('[data-setting="glass-chrome"]')`;
  const chromeState = () => evaluate(`((button) => [
    button.getAttribute("aria-checked"), button.disabled, button.offsetWidth > 0,
    button.getRootNode().getElementById(button.getAttribute("aria-describedby")).textContent,
    button.getRootNode().querySelector('[data-region][aria-checked=true]').dataset.region,
  ])(${chromeButton})`);
  const caption = "顶部菜单、会话标题栏和侧栏";
  const mixed = "部分开启 · 点击全部开启";
  assert.deepEqual(await chromeState(), ["false", false, true, mixed, "menu"]);
  const chromePrefs = enabled => ({ ...topPrefs, glass: { ...topPrefs.glass, regions:
    Object.fromEntries(["menu", "titlebar", "sidebar"].map(area => [area, { enabled }])) } });
  const clickChrome = () => evaluate(`${chromeButton}.click()`);
  await clickChrome();
  assert.deepEqual((await readControlAction(session, 801)).action, { kind: "glass-chrome", value: 1 });
  assert.deepEqual(await chromeState(), ["true", false, true, caption, "menu"]);
  for (const area of ["menu", "titlebar", "sidebar"]) assert.equal((await toggleTop(area))[0], "true");
  // Toggle again while the first write is in flight. An intervening region
  // reset must not land after the last click or erase the new checked state.
  await clickChrome();
  assert.deepEqual(await chromeState(), ["false", false, true, caption, "sidebar"]);
  await evaluate(`${settingsRoot}.querySelector('[data-reset-group="region"]').click()`);
  await clickChrome();
  await updateControls(session, chromePrefs(true), true, null, 801);
  assert.deepEqual((await readControlAction(session, 802)).action, { kind: "region-sidebar-reset", value: 0 });
  await updateControls(session, { ...topPrefs, glass: bothOn }, true, null, 802);
  assert.deepEqual((await readControlAction(session, 803)).action, { kind: "glass-chrome", value: 1 });
  assert.deepEqual(await chromeState(), ["true", false, true, caption, "sidebar"]);
  await updateControls(session, chromePrefs(true), true, null, 803);
  await toggleTop("sidebar", true);
  assert.deepEqual(await chromeState(), ["false", false, true, mixed, "sidebar"]);
  assert.deepEqual((await readControlAction(session, 804)).action, { kind: "region-sidebar-enabled", value: 0 });
  const partial = { ...topPrefs, glass: { ...bothOn, regions: { ...bothOn.regions, sidebar: { enabled: false } } } };
  await updateControls(session, partial, true, null, 804);
  await clickChrome();
  assert.deepEqual((await readControlAction(session, 805)).action, { kind: "glass-chrome", value: 1 });
  await updateControls(session, partial, true, "write rejected", 805);
  assert.deepEqual(await chromeState(), ["false", false, true, mixed, "sidebar"]);
  await updateControls(session, { ...topPrefs, glass: { ...topPrefs.glass, titlebar: true, sidebar: true } });
  assert.deepEqual(await chromeState(), ["true", false, true, caption, "sidebar"]);
  await clickChrome();
  assert.deepEqual((await readControlAction(session, 806)).action, { kind: "glass-chrome", value: 0 });
  await updateControls(session, chromePrefs(false), true, null, 806);
  for (const area of ["sidebar", "menu", "titlebar"]) assert.equal((await toggleTop(area))[0], "false");
  assert.deepEqual(await readControlAction(session), { action: null });
  await updateControls(session, {...topPrefs,glass:{...bothOn,enabled:false}});
  assert.deepEqual(await chromeState(), ["false", true, true, caption, "titlebar"]);
  await clickChrome();
  assert.deepEqual(await readControlAction(session), { action: null });
  for (const area of ["menu","titlebar","sidebar","user","composer","assistant"]) assert.deepEqual(await toggleTop(area), ["false",true,"玻璃已关闭"]);
  const fadeSwitch = `${settingsRoot}.querySelector('.glass-editor [data-setting="glass-top-fade"]')`;
  assert.deepEqual(await evaluate(`((button) => [button.getAttribute("role"), button.getAttribute("aria-checked"),
    button.disabled, button.offsetWidth > 0])(${fadeSwitch})`), ["switch", "true", false, true]);
  await evaluate(`${fadeSwitch}.click()`);
  assert.deepEqual((await readControlAction(session, 707)).action, {kind:"glass-top-fade",value:0});
  await updateControls(session, {...topPrefs,glass:{...bothOn,enabled:false,topFade:false}}, true, null, 707);
  await toggleTop("sidebar");
  assert.equal(await evaluate(`${fadeSwitch}.getAttribute("aria-checked")`), "false");
  await evaluate(`${fadeSwitch}.click()`);
  assert.deepEqual((await readControlAction(session, 708)).action, {kind:"glass-top-fade",value:1});
  await updateControls(session, {...topPrefs,glass:{...bothOn,enabled:false,topFade:true}}, true, null, 708);
  await updateControls(session, preferencesNow);
  await evaluate(`${settingsRoot}.querySelector('[data-region="sidebar"]').click()`);
  const breathingSwitch = `${settingsRoot}.querySelector('[data-setting="region-composer-breathing"]')`;
  assert.equal(await evaluate(`${breathingSwitch}.offsetWidth`), 0, "Keep the orbit control specific to the composer");
  const constancy = await evaluate(`(() => {
    const root = ${settingsRoot};
    const bindings = [...root.querySelectorAll('.glass-controls [data-setting]')];
    const geometry = () => bindings.map(field => {
      const { x, y, width, height } = field.getBoundingClientRect();
      return [x,y,width,height];
    });
    const start = JSON.stringify(geometry());
    return [...root.querySelectorAll('[data-region]')].map(area => {
      area.click();
      return [area.dataset.region, area.getAttribute('aria-checked'),
        bindings.every(field => field.isConnected && field.dataset.setting.startsWith('region-' + area.dataset.region + '-')),
        JSON.stringify(geometry()) === start];
    });
  })()`);
  assert.deepEqual(constancy, ["menu", "sidebar", "titlebar", "user", "assistant", "composer"].map(k => [k, "true", true, true]),
    "Rebinding the six surfaces must not move or replace a switch or slider");
  const composerBlur = () => evaluate(`${settingsRoot}.querySelector('[data-setting="region-composer-blur"]').value`);
  assert.equal(await composerBlur(), "1", "The composer has an independent default blur");
  assert.deepEqual(await evaluate(`((button) => [button.getAttribute("role"), button.getAttribute("aria-checked"),
    button.disabled, button.offsetWidth > 0])(${breathingSwitch})`), ["switch", "true", false, true]);
  await evaluate(`${breathingSwitch}.click()`);
  assert.deepEqual((await readControlAction(session, 709)).action, {kind:"region-composer-breathing", value:0});
  await updateControls(session, {...preferencesNow,glass:{...preferencesNow.glass,
    regions:{composer:{breathing:false}}}}, true, null, 709);
  assert.equal(await evaluate(`${breathingSwitch}.getAttribute("aria-checked")`), "false");
  await controlChange("region-composer-blur", 17);
  assert.deepEqual((await readControlAction(session, 710)).action, { kind: "region-composer-blur", value: 17 });
  const sampleGloss = () => evaluate(`Number(getComputedStyle(${settingsRoot}.querySelector('.glass-diagram')).getPropertyValue('--ds-map-lustre'))`);
  await controlChange("region-composer-gloss", 52);
  assert.equal(await sampleGloss(), .52, "The selected glass region previews live gloss before a save returns");
  assert.match(await evaluate(`${settingsRoot}.querySelector('[data-setting="region-composer-gloss"]').getAttribute("aria-description")`), /鼠标追光/);
  await evaluate(`${settingsRoot}.querySelector('[data-reset-group="region"]').click()`);
  await controlChange("region-composer-transparency", 37);
  const ack = async (receipt, row) => updateControls(session, { ...preferencesNow, glass: {
    ...preferencesNow.glass, regions: { composer: row } } }, true, null, receipt);
  await ack(710, { blur: 17 });
  assert.deepEqual((await readControlAction(session, 711)).action, { kind: "region-composer-reset", value: 0 });
  await ack(711, {});
  assert.equal(await evaluate(`${breathingSwitch}.getAttribute("aria-checked")`), "true", "Reset also restores the orbit");
  assert.deepEqual((await readControlAction(session, 712)).action, { kind: "region-composer-transparency", value: 37 });
  assert.deepEqual(await evaluate(`[...${settingsRoot}.querySelectorAll('.glass-controls [data-setting]')].map(c => c.value)`),
    ["1","1","80","37"], "A late preview write cannot replace a reset or subsequent edit");
  assert.equal(await sampleGloss(), .8, "The map returns to the inherited highlight after a reset");
  await ack(712, { transparency: 37 });
  await evaluate(`${settingsRoot}.querySelector('[data-reset="region-composer-transparency"]').click()`);
  assert.deepEqual((await readControlAction(session, 713)).action, { kind: "region-composer-transparency", value: -1 });
  await ack(713, {});
  await evaluate(`${settingsRoot}.querySelector('#studio-tab-play').click();
    ${settingsRoot}.querySelector('[data-reset-group="reset-framing"]').click()`);
  assert.deepEqual((await readControlAction(session, 714)).action, { kind: "reset-framing", value: 0 });
  await updateControls(session, { ...preferencesNow, zoom: 100, fit: 0, framing: { mode: "cover", zoom: 1, x: .5, y: .5 } }, true, null, 714);
  assert.equal(await evaluate(`${settingsRoot}.querySelectorAll('.studio-tile').length`), 0, "No large offscreen collection at startup");
  await evaluate(`${settingsRoot}.querySelector('#studio-tab-library').click()`);
  const gridState = await evaluate(`(async () => {
    const root = ${settingsRoot}, grid = root.querySelector('.studio-grid');
    const before = [...grid.children];
    const sleep = () => new Promise(ok => requestAnimationFrame(() => requestAnimationFrame(ok)));
    await sleep();
    grid.scrollTop = 25000;
    await sleep();
    if (grid.querySelectorAll('.tile-hit[tabindex="0"]').length !== 1) throw new Error('Virtual tab stop was lost');
    grid.scrollTop = 0;
    await sleep();
    const focusFirst = grid.querySelector('[data-id="big-0"] .tile-hit');
    focusFirst.focus();
    focusFirst.dispatchEvent(new KeyboardEvent('keydown', {key: 'End',bubbles:true}));
    await sleep();
    const target = root.activeElement?.closest('.studio-tile');
    const bounds = grid.getBoundingClientRect();
    return {
      firstCount: before.length, lastCount: grid.childElementCount, reused: before.every(el => el.isConnected),
      focused: target?.dataset.id, visible: target?.getBoundingClientRect().bottom <= bounds.bottom + 1,
      scrolled: grid.scrollTop > 50000, overflow: root.querySelector('.studio-gallery').scrollHeight - root.querySelector('.studio-gallery').clientHeight,
    };
  })()`);
  assert.ok(gridState.firstCount > 0 && gridState.firstCount <= 64, JSON.stringify(gridState));
  assert.deepEqual(gridState, {firstCount: gridState.firstCount, lastCount: gridState.firstCount, reused: true,
    focused: "big-4999", visible: true, scrolled: true, overflow: 0});
  await evaluate(`${settingsRoot}.activeElement.dispatchEvent(new KeyboardEvent('keydown', {key:'f', bubbles:true}))`);
  assert.deepEqual(await readControlAction(session), { action: null, workspace: { operation: "favorite", id:"big-4999", enabled:true } });
  await finishStudioWorkspace(session, { favoritePlaylist: {...favorites, wallpaperIds: ["big-4999"]} });
  assert.equal(await evaluate(`${settingsRoot}.querySelector('[data-id="big-4999"] .save').getAttribute("aria-pressed")`), "true");
  assert.deepEqual(await evaluate(`(() => {
    const root = ${settingsRoot}, find = root.querySelector('input[type=search]');
    const top = root.querySelector('.studio-grid').scrollTop;
    root.querySelector('#studio-tab-favorites').click();
    const visible = [...root.querySelectorAll('.studio-tile')].map(el => el.dataset.id);
    root.querySelector('#studio-tab-library').click();
    const restored = Math.abs(top-root.querySelector('.studio-grid').scrollTop)<1;
    find.value = '海 [ 227 ]'; find.dispatchEvent(new Event('input'));
    const found = root.querySelector('.studio-tile')?.dataset.id;
    find.value = 'TRAIN [4K]'; find.dispatchEvent(new Event('input'));
    const padded = root.querySelector('.studio-tile');
    const preserved = padded?.dataset.id === "big-3020" &&
      padded.querySelector('.tile-hit').title.includes("Night train" + " ".repeat(48) + "[4K]");
    find.value = 'no such wallpaper'; find.dispatchEvent(new Event('input'));
    const empty = !root.querySelector('.studio-empty').hidden;
    root.querySelector('.studio-empty button').click();
    return [visible, restored, found, preserved, empty, find.value];
  })()`), [["big-4999"], true, "big-227", true, true, ""]);
  assert.deepEqual(await evaluate(`(() => {
    const root = ${settingsRoot}, grid = root.querySelector('.studio-grid');
    const original = Array.from(grid.children);
    const search = root.querySelector('input[type=search]');
    const edit = query => { search.value = query; search.dispatchEvent(new Event('input')); };
    edit('海 [ 22');
    const filtered = grid.childElementCount;
    edit('no match anywhere');
    const empty = !grid.childElementCount && original.every(el => !el.querySelector('img[src]'));
    edit('');
    return { bounded: filtered <= original.length, empty, reused: original.every(el => el.parentNode === grid),
      first: grid.firstElementChild?.dataset.id, singleTabStop: grid.querySelectorAll('.tile-hit[tabindex="0"]').length === 1 };
  })()`), { bounded: true, empty: true, reused: true, first: "big-0", singleTabStop: true },
    "Changing a filter reuses the thumbnail slots without growing the grid or retaining images");
  await evaluate(`${settingsRoot}.querySelector('[data-icon="refresh"]').click()`);
  assert.deepEqual(await readControlAction(session), { action: null, workspace: { operation: "refresh" } });
  await finishStudioWorkspace(session, { current: bigLibrary[4999] });
  assert.deepEqual(await evaluate(`(async () => {
    const root = ${settingsRoot}, grid = root.querySelector('.studio-grid');
    const search = root.querySelector('input[type=search]');
    const locate = root.querySelector('[aria-label="定位当前壁纸"]');
    const wait = () => new Promise(ok => requestAnimationFrame(() => requestAnimationFrame(ok)));
    const waitLocated = async () => {
      const end = performance.now() + 1500;
      while (!grid.querySelector('[data-located]') && performance.now() < end) await wait();
    };
    grid.scrollTop = 0; await wait();
    const first = locate.getBoundingClientRect();
    locate.dispatchEvent(new WheelEvent('wheel', { deltaY: 155, bubbles: true, cancelable: true }));
    const wheel = grid.scrollTop > 100;
    locate.click(); await waitLocated();
    const target = grid.querySelector('[data-id="big-4999"]');
    const bounds = grid.getBoundingClientRect(), tile = target?.getBoundingClientRect();
    const last = locate.getBoundingClientRect();
    const fixed = wheel && last.width >= 36 && last.width === last.height &&
      first.top === last.top && first.left === last.left && last.right < bounds.left + grid.clientWidth &&
      last.bottom < bounds.bottom && last.bottom > bounds.bottom - 20 && last.right > bounds.right - 32 &&
      root.elementFromPoint(last.left + last.width / 2, last.top + last.height / 2) === locate;
    const remote = !!target && target.hasAttribute('data-located') && grid.scrollTop > 50000 &&
      tile.top >= bounds.top - 1 && tile.bottom <= last.top && grid.childElementCount <= 64;
    search.value = '海 [ 227 ]'; search.dispatchEvent(new Event('input'));
    locate.click(); await waitLocated();
    const hidden = grid.querySelector('[data-id="big-4999"]');
    const filtered = search.value === '海 [ 227 ]' && !!hidden?.hasAttribute('data-located') &&
      !!grid.querySelector('[data-id="big-227"]');
    search.value = '海 [ 228 ]'; search.dispatchEvent(new Event('input')); await wait();
    const restored = !!grid.querySelector('[data-id="big-228"]') && !grid.querySelector('[data-id="big-4999"]');
    search.value = ''; search.dispatchEvent(new Event('input')); await wait();
    return { fixed, remote, filtered, restored };
  })()`), { fixed: true, remote: true, filtered: true, restored: true },
  "Locate reaches the virtualized current wallpaper, reveals it through a filter and restores normal filtering");
  assert.deepEqual(await evaluate(`(async () => {
    const root = ${settingsRoot}, grid = root.querySelector('.studio-grid');
    const locate = root.querySelector('[data-icon=locate]');
    const wait = () => new Promise(ok => requestAnimationFrame(() => requestAnimationFrame(ok)));
    const results = [];
    for (const toggle of ['[aria-label="切换列表和卡片视图"]', '[data-icon=stack]', '[data-icon=stack]']) {
      root.querySelector(toggle).click();
      grid.scrollTop = grid.scrollHeight;
      await wait();
      const last = grid.querySelector('[data-id="big-4999"]').getBoundingClientRect();
      results.push(last.bottom <= locate.getBoundingClientRect().top);
    }
    return results;
  })()`), [true, true, true], "The last list, stacked and grid tiles scroll clear of the locator");
  assert.deepEqual(await readControlAction(session), { action: null }, "Locating never applies or changes playback");
  await evaluate(`${dock}.click(); ${dock}.click()`);
  const reopened = await readControlAction(session, 902);
  assert.deepEqual(reopened.workspace, { operation: "list" });
  await finishStudioWorkspace(session, { current: { title: "过期结果" } }, null, 901);
  assert.equal(await evaluate(`${settingsRoot}.querySelector('.studio-bar').getAttribute('aria-busy')`), "true",
    "An old reply cannot acknowledge the next view's pending request");
  await finishStudioWorkspace(session, { current: fixtureScene, favoritePlaylist: favorites,
    items: [bigLibrary[0],bigLibrary[1]], lists: [], imported: [] }, null, 902);
  assert.equal(await evaluate(`${settingsRoot}.querySelector('.studio-current strong').textContent`), fixtureScene.title);
  assert.equal(await evaluate(`${settingsRoot}.querySelectorAll('#studio-page-play [data-setting]').length`), 14,
    "Reopening restores all framing and playback fields");
  await evaluate(`${dock}.click()`);
  assert.equal(await evaluate(`${settingsRoot}.querySelectorAll('details:not(.region-options) [data-setting]').length`), 11);
  assert.deepEqual(await evaluate(`[...${settingsRoot}.querySelectorAll('.region-options [data-setting]')].map(
    item => item.dataset.setting.replace(/^region-[^-]+-/, ""))`),
    ["glass-chrome", "enabled", "blur", "gloss", "transparency", "breathing", "glass-top-fade"],
    "Repeated docking keeps one copy of every regional control, including the composer-only orbit");
  // Saving an older draft must not overwrite an edit made in the desktop.
  await evaluate(`${dock}.click()`);
  assert.equal((await readControlAction(session)).workspace.operation, "list");
  const dualList = { id: "paired", name: "海岸", wallpaperIds: ["big-0"], intervalMinutes: 19,
    shuffle: false, editVersion: "b".repeat(32) };
  await finishStudioWorkspace(session, { current: fixtureScene, favoritePlaylist: favorites, selected: dualList.id,
    items: bigLibrary.slice(0,2), lists: [dualList], imported: [] });
  const saveDraft = `${settingsRoot}.querySelector('.studio-draft button[type="submit"]')`;
  const draftInput = `${settingsRoot}.querySelector('.studio-draft input')`;
  await evaluate(`(() => {
    const root = ${settingsRoot};
    root.querySelector('.studio-management [data-icon=edit]').click();
    ${draftInput}.value = '工作区草稿';
    root.querySelector('[data-id="big-1"] .tile-hit').click();
    root.querySelector('#studio-tab-play').click();
    root.querySelector('.studio-management button').click();
  })()`);
  assert.equal(await evaluate(`${draftInput}.value`), "工作区草稿");
  await evaluate(`${saveDraft}.click()`);
  const intendedSave = { operation: "save", id: dualList.id, name: "工作区草稿", ids: ["big-0", "big-1"],
    minutes: 19, shuffle: false, editVersion: dualList.editVersion };
  assert.deepEqual((await readControlAction(session)).workspace, intendedSave);
  assert.equal(await evaluate(`${saveDraft}.disabled`), true);
  await finishStudioWorkspace(session, null, "原列表已在别处更改或删除。");
  assert.deepEqual((await readControlAction(session)).workspace, { operation: "status" });
  await finishStudioWorkspace(session, { lists: [{ ...dualList, editVersion: "c".repeat(32) }] });
  assert.deepEqual(await evaluate(`[${saveDraft}.textContent, ${draftInput}.value, ${saveDraft}.disabled]`),
    ["另存列表", "工作区草稿", false]);
  await evaluate(`${saveDraft}.click()`);
  const { editVersion, ...copyFields } = intendedSave;
  assert.deepEqual((await readControlAction(session)).workspace, { ...copyFields, id: "" });
  await finishStudioWorkspace(session, { lists: [dualList], selected: dualList.id });
  assert.equal(await evaluate(selectedTab), "播放");
  await evaluate(`${dock}.click()`);
  // A poster read and a user command must be independently serviceable.
  await evaluate(`${dock}.click()`);
  assert.equal((await readControlAction(session)).workspace.operation, "list");
  const withPosters = bigLibrary.slice(0, 500).map(item => ({ ...item, cover: true }));
  await finishStudioWorkspace(session, { current: fixtureScene, items: withPosters, lists: [], imported: [],
    favoritePlaylist: favorites, rotating: false });
  await evaluate(`${settingsRoot}.querySelector('#studio-tab-library').click()`);
  let heldPosters;
  for (let i = 0; i < 40 && !heldPosters; i++) {
    await new Promise(resolve => setTimeout(resolve, 25));
    heldPosters = (await readControlAction(session))?.covers;
  }
  assert.ok(heldPosters?.operation === "covers" && heldPosters.ids.length > 0 && heldPosters.ids.length <= 10);
  await evaluate(`${settingsRoot}.querySelector('[data-id="big-0"] .tile-hit').click()`);
  assert.equal((await readControlAction(session)).workspace.id, "big-0", "Apply bypasses a stalled cover read");
  await evaluate(`${settingsRoot}.querySelector('[data-id="big-1"] .save').click();${dock}.click()`);
  await finishStudioWorkspace(session, { current: withPosters[0] });
  assert.deepEqual((await readControlAction(session)).workspace,
    {operation: "favorite", id: "big-1", enabled: true}, "Closing keeps a confirmed favorite");
  await finishStudioWorkspace(session, { favoritePlaylist: { ...favorites, wallpaperIds: ["big-1"] } });
  await finishStudioCovers(session, {});
  assert.equal(await evaluate(`${settingsRoot}.querySelectorAll('.studio-tile').length`), 0);
  assert.equal((await readControlAction(session)).workspace, undefined, "A closed collection cannot request another batch");
  console.log("Hot apply, light/dark contrast, narrow right tabs, invalid-media rollback, settings sync and cleanup passed.");
} finally {
  fixtureServer?.close();
  try { await display.reset(); }
  finally { await close(); }
}
