import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import { mkdir, writeFile } from "node:fs/promises";
import { join } from "node:path";
import { pathToFileURL } from "node:url";
import { applyToSession, loadPayload } from "../scripts/injector.mjs";
import { restoreStudioNotification } from "../scripts/studio-session.mjs";
import { openFixtureBrowser } from "./fixture-browser.mjs";

// An isolated synthetic transcript. Measure renderer work, never user messages.
// No wall-clock assertions: GPU, refresh rate and CI load differ across machines.
async function exercise() {
  const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
  const frame = () => new Promise(resolve => requestAnimationFrame(resolve));
  const main = document.querySelector("main");
  const skin = window.__CODEX_DREAM_SKIN_STATE__;
  const rows = 240;
  const samples = [];
  const rawQuery = Document.prototype.querySelectorAll;
  let queries = 0, allNodes = 0;
  Document.prototype.querySelectorAll = function(selector) {
    queries++;
    if (selector === "*") allNodes++;
    return rawQuery.call(this, selector);
  };
  try {
    for (let n = 0; n < 7; n++) {
      const content = Array.from({ length: rows }, (_, i) => {
        const role = i % 2 ? "assistant" : "user";
        const text = "Thread " + n + " message " + i;
        return '<section data-turn-activity-window data-open="true"><div data-transcript-key="message-' + i +
          '"><article data-message-author-role="' + role + '" data-markdown-text-style="' + role + '-message">' +
          '<p>' + text + ' <strong>details</strong> and <code>code</code></p><ul><li>One</li><li>Two</li></ul>' +
          '<pre><code><span>let a</span><span> = 1</span></code></pre></article></div></section>';
      }).join("");
      await delay(150);
      const before = { ...skin.metrics };
      const q = queries, all = allNodes;
      let watch = true, peak = 0, last = performance.now();
      const tick = () => {
        const now = performance.now();
        peak = Math.max(peak, now - last);
        last = now;
        if (watch) requestAnimationFrame(tick);
      };
      requestAnimationFrame(tick);
      const start = performance.now();
      main.innerHTML = content;
      await frame();
      await frame();
      const framePairMs = performance.now() - start;
      const paragraph = main.lastElementChild.querySelector("p");
      for (let i = 0; i < 20; i++) {
        paragraph.append(" streamed");
        await delay(8);
      }
      await delay(265);
      watch = false;
      samples.push({
        framePairMs: +framePairMs.toFixed(1), peakFrameGapMs: +peak.toFixed(1),
        queries: queries - q, universal: allNodes - all,
        predicateMs: +(skin.metrics.predicateMs - before.predicateMs).toFixed(1),
        writes: skin.metrics.predicateWrites - before.predicateWrites,
        partPasses: skin.metrics.partPasses - before.partPasses,
        marked: main.querySelectorAll('[data-ds-part="message"]').length,
        first: main.firstElementChild.textContent.startsWith("Thread " + n + " message 0 "),
        last: paragraph.textContent.startsWith("Thread " + n + " message " + (rows - 1) + " "),
        glass: document.documentElement.getAttribute("data-dream-studio-glass"),
      });
    }
  } finally { Document.prototype.querySelectorAll = rawQuery; }
  return { samples, rows };
}

const { profile, command, evaluate, close } = await openFixtureBrowser();
try {
  // WebCrypto needs a secure origin. Use a blank local fixture and the same
  // foreground check and selectors as a real notification handoff.
  const page = join(profile, "thread-switch.html");
  await writeFile(page, "<!doctype html><meta charset=utf-8><title>Fixture</title><body></body>");
  await command("Page.navigate", { url: pathToFileURL(page).href });
  await command("Page.bringToFront");
  for (let retry = 0; retry < 100 && !await evaluate("document.title === 'Fixture' && !!document.body"); retry++)
    await new Promise(resolve => setTimeout(resolve, 20));
  assert.ok(await evaluate("document.title === 'Fixture' && document.hasFocus() && !!crypto.subtle"));
  await command("Emulation.setDeviceMetricsOverride", { width: 1100, height: 740, deviceScaleFactor: 1, mobile: false });
  await evaluate(`document.body.innerHTML = '<div id="root" data-app-shell-frame="true">' +
    '<div data-app-shell-workspace-row><div data-app-shell-titlebar="true"></div>' +
    '<aside class="app-shell-left-panel"><nav data-app-navigation-rail id="sidebar"></nav></aside>' +
    '<main data-app-shell-main-surface class="thread-scroll-container"></main></div></div>';
    document.getElementById('sidebar').innerHTML = Array.from({length:120}, (_,i) => '<button>Chat '+i+'</button>').join('');
    document.querySelector('aside').style.cssText = 'position:fixed;width:260px;height:100vh';
    document.querySelector('main').style.cssText = 'margin-left:260px;overflow:auto;height:100vh';`);
  const theme = join(profile, "fixture-theme");
  await mkdir(theme);
  const png = await evaluate(`(() => {
    const canvas = document.createElement("canvas");
    const context = canvas.getContext("2d");
    context.fillStyle = "#426a83";
    context.fillRect(0, 0, canvas.width, canvas.height);
    return canvas.toDataURL().split(",")[1];
  })()`);
  await writeFile(join(theme, "bg.png"), Buffer.from(png, "base64"));
  await writeFile(join(theme, "theme.json"), JSON.stringify({ schemaVersion: 1, id: "fixture", image: "bg.png", ui: "wallpaper-only" }));
  await applyToSession({ evaluate, send: async () => assert.fail("Unexpected CDP command") }, await loadPayload(theme));
  assert.equal(await evaluate(`window.__CODEX_DREAM_SKIN_STATE__.setStudioGlass({
    enabled: true, sidebar: true, titlebar: true, blur: 12, gloss: 50 })`), true);
  const thread = "local:01234567-89ab-4cde-8fab-0123456789ab";
  const salt = "A5".repeat(16);
  const proof = salt + createHash("sha256").update(salt + thread).digest("hex").toUpperCase();
  const returned = await evaluate(`(async () => {
    const row = document.createElement("div");
    row.setAttribute("role", "group");
    row.setAttribute("data-app-action-sidebar-thread-row", "");
    row.setAttribute("data-app-action-sidebar-thread-kind", "local");
    row.setAttribute("data-app-action-sidebar-thread-host-id", "local");
    row.setAttribute("data-app-action-sidebar-thread-id", "${thread}");
    row.textContent = "Fixture";
    const other = row.cloneNode(true);
    other.setAttribute("data-app-action-sidebar-thread-id", "local:12345678-1234-5678-9123-123456789aaa");
    document.querySelector("aside").prepend(other, row);
    let clicks = 0, wrong = 0;
    row.onclick = () => { row.setAttribute("aria-current", "page"); clicks++; };
    other.onclick = () => { wrong++; };
    const select = () => (${restoreStudioNotification.toString()})("${proof}", Date.now() + 1400);
    const first = await select(), repeat = await select();
    row.removeAttribute("aria-current");
    const during = select();
    window.dispatchEvent(new Event("pointerdown"));
    const interrupted = await during;
    row.remove(); other.remove();
    return { first, repeat, clicks, wrong, interrupted, focused: document.hasFocus() };
  })()`);
  assert.deepEqual(returned, { first: true, repeat: true, clicks: 1, wrong: 0, interrupted: false, focused: true });
  const { samples, rows } = await evaluate(`(${exercise.toString()})()`);
  for (const sample of samples) {
    assert.ok(sample.first && sample.last && sample.marked === rows && sample.glass === "on", JSON.stringify(sample));
    assert.equal(sample.universal, 0, "a thread change should not scan every descendant for the empty overlay");
    assert.ok(sample.writes < rows * 5, "ordinary paragraphs and tokens must not receive structural markers");
    assert.ok(sample.partPasses <= 2, "streaming should not repeatedly scan the transcript");
  }
  // Some releases put the fade attribute on the entire live conversation.
  // Exercise all transitions, including reuse of the same wrapper.
  const flags = await evaluate(`(async () => {
    const fade = document.createElement("div");
    const main = document.querySelector("main");
    fade.setAttribute("data-app-shell-main-content-top-fade", "");
    main.prepend(fade);
    const flags = [];
    const next = async () => {
      await new Promise(resolve => setTimeout(resolve, 250));
      flags.push(fade.getAttributeNames().filter(name => name.startsWith("data-dream-has-")).sort());
    };
    await next();
    fade.append(document.createElement("article"));
    await next();
    fade.replaceChildren();
    await next();
    fade.append(document.createElement("article"));
    await next();
    fade.removeAttribute("data-app-shell-main-content-top-fade");
    await next();
    return flags;
  })()`);
  // Other predicates (such as a later transcript sibling) can legitimately
  // mark the same element. Only its child-presence marker should toggle.
  const toggled = flags[1].filter(name => !flags[0].includes(name));
  assert.equal(toggled.length, 1);
  assert.deepEqual(flags.map(list => list.includes(toggled[0])), [false, true, false, true, false],
    "fade guard should follow wrapper reuse, children and attribute removal");
  const median = key => samples.map(x => x[key]).sort((a, b) => a - b)[Math.floor(samples.length / 2)];
  console.log(JSON.stringify({ rows, samples, median: Object.fromEntries(
    ["framePairMs", "peakFrameGapMs", "queries", "universal", "predicateMs", "writes", "partPasses"].map(key => [key, median(key)])) }));
} finally {
  await close();
}
