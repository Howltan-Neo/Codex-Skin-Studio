import assert from "node:assert/strict";
import { execFile } from "node:child_process";
import { fileURLToPath } from "node:url";
import { promisify } from "node:util";
import { createHash } from "node:crypto";
import fs, { lstat, mkdir, mkdtemp, readdir, readFile, realpath, rm, stat, symlink, unlink, utimes, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import test from "node:test";
import { runInNewContext } from "node:vm";
import { createStudioLookDeadline } from "../scripts/injector.mjs";
import { applyStudioAction, mountControls, readStudioPreferences, refreshWallpaperLook, restoreStudioSelection, restoreStudioNotification, studioWallpaperIdentity, watchStudioWidgets } from "../scripts/studio-session.mjs";

test("upgrades preserve global settings across a restart and refuse to overwrite unreadable state", async () => {
  const root = await mkdtemp(join(await realpath(tmpdir()), "studio-upgrade-"));
  try {
    const pause = join(root, "paused"), settings = join(root, "studio-appearance.json");
    const glass = { enabled: true, sidebar: false, titlebar: true, blur: 13, gloss: 71, topFade: false };
    await writeFile(settings, "\uFEFF" + JSON.stringify({ version: 1, glass, future: { choice: 3 } }));
    await applyStudioAction(pause, { kind: "scene-fps", value: 45 });
    const saved = await readStudioPreferences(pause);
    assert.deepEqual(saved.glass, glass);
    assert.equal(saved.sceneFps, 45);
    assert.deepEqual(JSON.parse(await readFile(settings, "utf8")).future, { choice: 3 });
    for (const broken of ["{", "null", '{"version":2,"glass":{"blur":22}}']) {
      await writeFile(settings, broken);
      await readStudioPreferences(pause);
      await assert.rejects(applyStudioAction(pause, "resume"), /已保留原文件/);
      assert.equal(await readFile(settings, "utf8"), broken);
    }
    await writeFile(settings, JSON.stringify({ version: 1, glass }));
    await applyStudioAction(pause, "pause");
    assert.deepEqual((await readStudioPreferences(pause)).glass, glass);
  } finally { await rm(root, { recursive: true, force: true }); }
});

test("legacy and malformed mode values keep automatic playback and the user's frame cap", async () => {
  const root = await mkdtemp(join(await realpath(tmpdir()), "studio-performance-"));
  try {
    const pause = join(root, "paused");
    for (const mode of [undefined, true, -1, 5, 1.25, "1", {}]) {
      await writeFile(join(root, "studio-appearance.json"),
        JSON.stringify({ version: 1, sceneFps: 30, scenePerformance: mode }));
      const preferences = await readStudioPreferences(pause);
      assert.equal(preferences.scenePerformance ?? 0, 0);
      assert.equal(preferences.sceneFps, 30);
    }
  } finally { await rm(root, { recursive: true, force: true }); }
});

test("Widget notifications track only committed changes to the active scene, including reset", async () => {
  const root = await mkdtemp(join(await realpath(tmpdir()), "studio-widget-watch-"));
  const pause = join(root, "paused"), dir = join(root, "scene-widgets");
  const first = "a".repeat(64), second = "b".repeat(64);
  let active = first, watcher, events = 0;
  const settle = () => new Promise(resolve => setTimeout(resolve, 100));
  const changed = async edit => {
    const before = events;
    await edit();
    for (let i = 0; i < 30 && events === before; i++) await settle();
    assert.ok(events > before, "Expected a notification for the visible wallpaper");
    await settle();
  };
  try {
    watcher = await watchStudioWidgets(pause, () => active, () => events++);
    const temp = join(dir, first + ".json.pending");
    await writeFile(join(dir, second + ".json"), "{}");
    await writeFile(temp, '{"audio":true}');
    await settle();
    assert.equal(events, 0);
    await changed(() => fs.rename(temp, join(dir, first + ".json")));
    await changed(() => unlink(join(dir, first + ".json")));
    active = second;
    const previous = events;
    await writeFile(join(dir, first + ".json"), "{}");
    await settle();
    assert.equal(events, previous);
    await changed(() => unlink(join(dir, second + ".json")));
    watcher.close();
    await rm(dir, { recursive: true });
    const target = join(root, "outside");
    await mkdir(target);
    await symlink(target, dir, process.platform === "win32" ? "junction" : "dir");
    await assert.rejects(watchStudioWidgets(pause, () => active, () => {}));
    assert.deepEqual(await readdir(target), []);
    await unlink(dir);
  } finally {
    watcher?.close();
    await rm(root, { recursive: true, force: true });
  }
});

test("the native settings CLI and workspace share all four-digit scene resolutions", async () => {
  const root = await mkdtemp(join(await realpath(tmpdir()), "studio-native-scene-"));
  try {
    const pause = join(root, "paused");
    const cli = fileURLToPath(new URL("../scripts/studio-session.mjs", import.meta.url));
    const set = n => promisify(execFile)(process.execPath,
      [cli, "setting", pause, "scene-resolution", String(n)], { timeout: 12000, windowsHide: true });
    await writeFile(join(root, "studio-appearance.json"),
      JSON.stringify({ version: 1, scenePerformance: 2, sceneFps: 60 }));
    for (const n of [1080, 1440, 2160, 0]) {
      await set(n);
      const p = await readStudioPreferences(pause);
      assert.deepEqual([p.scenePerformance, p.sceneFps, p.sceneResolution], [4, 30, n]);
    }
    await assert.rejects(set(1000), /playback action/);
    assert.equal((await readStudioPreferences(pause)).sceneResolution, 0);
  } finally { await rm(root, { recursive: true, force: true }); }
});

test("the real resume CLI completes even when Studio cannot reconnect", async () => {
  // A direct import misses the circular entry-point dependency on injector.mjs.
  const cli = fileURLToPath(new URL("../scripts/studio-session.mjs", import.meta.url));
  const { stdout, stderr } = await promisify(execFile)(process.execPath,
    [cli, "resume-selection", "65534", "unavailable-fixture", "0".repeat(96)], { timeout: 12000 });
  assert.equal(stdout.trim(), "unavailable");
  assert.doesNotMatch(stderr, /unsettled top-level await/i);
});

test("A Windows replacement pair is one click, rapid edits wait for the last value", () => {
  const due = createStudioLookDeadline();
  assert.equal(due(1000), 1002);
  assert.equal(due(1001), 1003);
  assert.equal(due(1018), 1050);
  assert.equal(due(1019), 1051);
  assert.equal(due(1030), 1062);
  assert.equal(due(1200), 1202);
  assert.equal(due(880), 882, "A clock adjustment cannot hold a pending edit");
});

test("A deferred external color survives canceling an active preview", async () => {
  const frames = [];
  const colors = [];
  const button = { textContent: "Help", matches: () => true, getBoundingClientRect: () => ({ width: 1, height: 1 }) };
  const anchor = { children: [button], getBoundingClientRect: () => ({ width: 1, height: 1 }) };
  const renderer = { revision: "revision", setStudioPaletteMode: (mode, color) => colors.push([mode, color]) };
  const env = {
    window: { __CODEX_DREAM_SKIN_STATE__: renderer },
    document: { querySelectorAll: () => [anchor] },
    getComputedStyle: () => ({ visibility: "visible" }),
    requestAnimationFrame: callback => { frames.push(callback); return frames.length; },
    cancelAnimationFrame: () => {},
    console, setTimeout, clearTimeout,
  };
  const session = { evaluate: expression => Promise.resolve(runInNewContext(expression, env)) };
  const source = `globalThis.createStudioAppearance = options => {
    window.testOptions = options;
    return { isMounted: () => true, refresh() {}, refreshColor() {}, refreshHost() {}, destroy() {} };
  };`;
  const initial = { wallpaperIdentity: "a".repeat(64), paletteMode: 0, accentColor: "#112233", reveal: 100 };
  const latest = { ...initial, accentColor: "#445566" };
  assert.equal(await mountControls(session, source, initial), true);
  env.window.testOptions.onPreview({ kind: "glass-blur", value: 8 }, [{ kind: "glass-blur", value: 8 }], true);
  assert.equal(await refreshWallpaperLook(session, latest, "revision"), false);
  // The existing watcher's next audit supplies its latest cached preferences.
  assert.equal(await mountControls(session, source, latest), true);
  env.window.testOptions.onPreview(null, [], false);
  while (frames.length) frames.shift()(100);
  assert.deepEqual(colors.at(-1), [0, "#445566"]);
  assert.equal(env.window.testOptions.getState().accentColor, "#445566");
});

test("Wallpaper colors, framing overlays, filters and six glass regions follow the selected source", async () => {
  const root = await mkdtemp(join(await realpath(tmpdir()), "studio-looks-"));
  try {
    const pause = join(root, "paused");
    const folder = join(root, "wallpaper-appearance");
    const a = "a".repeat(64), b = "b".repeat(64);
    const look = id => readStudioPreferences(pause, id);
    const set = (id, kind, value) => applyStudioAction(pause, { kind, value }, id);
    assert.equal(studioWallpaperIdentity({ id: "same", wallpaperFramingIdentity: a }), a);
    assert.equal(studioWallpaperIdentity({ id: "same", wallpaperFramingIdentity: b }), b);
    assert.equal(studioWallpaperIdentity({ id: "same", wallpaperFramingIdentity: "../bad" }),
      createHash("sha256").update("theme:same").digest("hex"));
    await set(null, "palette-mode", 1);
    await set(null, "region-user-enabled", 1);
    await set(null, "effect-brightness", 120);
    const original = await readFile(join(root, "studio-appearance.json"), "utf8");
    const defaults = await look(null);
    assert.deepEqual(await look(a), defaults);
    assert.deepEqual(await look(b), defaults);
    assert.deepEqual(await readdir(root), ["studio-appearance.json"], "Browsing must not allocate a file per wallpaper");
    await set(a, "glass-top-fade", 0);
    await set(a, "region-titlebar-reset", 0);
    assert.equal((await look(a)).glass.topFade, false);
    assert.equal((await look(b)).glass.topFade, true);
    await set(a, "reset-glass", 0);
    assert.equal((await look(a)).glass.topFade, true);
    const chosen = await set(a, "accent-color", 0);
    assert.equal(chosen.accentColor, "#000000");
    assert.equal(chosen.paletteMode, 0, "Choosing a color enables the wallpaper palette");
    await Promise.all([
      set(a, "effect-saturation", 6), set(a, "glass-blur", 8), set(a, "set-reveal", 0),
      set(a, "set-transparency", 33), set(b, "accent-color", 0xffffff), set(b, "region-user-reset", 0),
    ]);
    const areas = ["sidebar", "menu", "titlebar", "composer", "assistant", "user"];
    for (const [i, area] of areas.entries()) {
      for (const [key, value] of [["enabled", i % 2], ["blur", i], ["gloss", i + 10], ["transparency", i + 50]]) {
        await set(a, "region-" + area + "-" + key, value);
      }
    }
    const first = await look(a);
    for (const [i, area] of areas.entries()) {
      assert.deepEqual(first.glass.regions[area], { enabled: Boolean(i % 2), blur: i, gloss: i + 10, transparency: i + 50 });
    }
    assert.equal(first.glass.blur, 8);
    assert.equal(first.reveal, 0);
    assert.equal(first.transparency, 33);
    assert.equal(first.effects.brightness, 120);
    assert.equal(first.effects.saturation, 6);
    const second = await look(b);
    assert.equal(second.accentColor, "#FFFFFF");
    assert.equal(second.glass.regions?.user, undefined);
    assert.equal(second.reveal, undefined);
    assert.equal(second.effects.saturation, defaults.effects.saturation);
    assert.deepEqual(await look(a), first, "A → B → A restores the original composition");
    assert.deepEqual(await look("c".repeat(64)), defaults);
    assert.equal(await readFile(join(root, "studio-appearance.json"), "utf8"), original);
    assert.ok((await stat(join(folder, a + ".json"))).size < 2048);
    assert.deepEqual((await readdir(folder)).sort(), [a + ".json", b + ".json"]);
    assert.equal((await set(a, "accent-color", -1)).accentColor, undefined);
    assert.equal((await set(a, "accent-color", 0x01a0b9)).accentColor, "#01A0B9");
    assert.equal((await set(a, "palette-mode", 1)).accentColor, undefined);
    await set(a, "reset-filters", 0);
    assert.equal((await look(a)).effects.brightness, 100);
    assert.deepEqual(await look(b), second);
    await set(a, "scene-fps", 60);
    for (const value of [3, 1, 2, 0]) {
      await set(a, "scene-performance", value);
      assert.equal((await look(b)).scenePerformance, value);
      assert.equal((await look(a)).sceneFps, value === 3 ? 15 : value === 2 ? 30 : 60);
      assert.equal((await look(a)).sceneResolution, value === 3 ? 720 : value === 2 ? 1080 : 0);
    }
    for (const invalid of [-1, 5, 1.5, "2", null]) {
      await assert.rejects(set(a, "scene-performance", invalid), /Unknown Studio action/);
    }
    assert.equal((await look(a)).scenePerformance, 0);
    await set(a, "scene-resolution", 1440);
    assert.equal((await look(a)).scenePerformance, 4);
    assert.equal((await look(a)).sceneFps, 60);
    await set(a, "scene-fps", 24);
    assert.equal((await look(a)).sceneResolution, 1440);
    await set(a, "scene-performance", 4);
    assert.equal((await look(a)).sceneFps, 24);
    await set(a, "scene-performance", 0);
    await assert.rejects(set(a, "scene-resolution", 100), /Unknown Studio action/);
    await set(a, "set-panel-scale", 115);
    assert.equal((await look(b)).sceneFps, 60);
    assert.equal((await look(b)).panelScale, 115);
    assert.equal((await look(b)).accentColor, "#FFFFFF");
    const lone = "d".repeat(64);
    await set(null, "palette-mode", 0);
    const staleLease = join(folder, lone + ".json.lock");
    await writeFile(staleLease, "");
    await utimes(staleLease, new Date(0), new Date(0));
    await set(lone, "accent-color", 0x5f386a);
    await set(lone, "accent-color", -1);
    await assert.rejects(stat(join(folder, lone + ".json")), { code: "ENOENT" });
  } finally { await rm(root, { recursive: true, force: true }); }
});

test("The chrome switch changes only three flags in one wallpaper profile", async () => {
  const root = await mkdtemp(join(await realpath(tmpdir()), "studio-chrome-"));
  try {
    const pause = join(root, "paused");
    const id = "a".repeat(64), other = "b".repeat(64);
    const file = join(root, "wallpaper-appearance", id + ".json");
    const set = (kind, value, key = id) => applyStudioAction(pause, { kind, value }, key);
    await set("glass-chrome", 0, null);
    await set("glass-top-fade", 0);
    await set("region-menu-enabled", 1);
    await set("region-menu-blur", 17);
    await set("region-titlebar-gloss", 32);
    await set("region-sidebar-transparency", 53);
    await set("region-composer-enabled", 0);
    await set("region-assistant-enabled", 1);
    await set("region-user-enabled", 1);
    const defaults = await readStudioPreferences(pause, other);
    const expected = JSON.parse(await readFile(file, "utf8"));
    const areas = ["menu", "titlebar", "sidebar"];
    for (const value of [1, 0, 1]) {
      await set("glass-chrome", value);
      for (const area of areas) expected.settings["region-" + area + "-enabled"] = value;
      assert.deepEqual(JSON.parse(await readFile(file, "utf8")), expected);
      const { glass } = await readStudioPreferences(pause, id);
      assert.deepEqual(areas.map(area => glass.regions[area].enabled), Array(3).fill(Boolean(value)));
      assert.deepEqual(await readStudioPreferences(pause, other), defaults);
    }
    const { glass } = await set("region-menu-reset", 0);
    assert.equal(glass.regions.menu, undefined);
    assert.ok(glass.regions.titlebar.enabled && glass.regions.sidebar.enabled);
    const prior = await readFile(file, "utf8");
    for (const n of [-1, 2, 0.5, "1"]) await assert.rejects(set("glass-chrome", n), /Unknown Studio action/);
    assert.equal(await readFile(file, "utf8"), prior);
    const global = await set("glass-chrome", 1, null);
    assert.deepEqual(global.glass.regions, { menu: { enabled: true }, titlebar: { enabled: true }, sidebar: { enabled: true } });
  } finally { await rm(root, { recursive: true, force: true }); }
});

test("An open reader only delays a look commit, a persistent conflict keeps the last good file", async (t) => {
  const root = await mkdtemp(join(await realpath(tmpdir()), "studio-reader-"));
  try {
    const id = "e".repeat(64), pause = join(root, "paused");
    const folder = join(root, "wallpaper-appearance"), file = join(folder, id + ".json");
    const save = value => applyStudioAction(pause, { kind: "accent-color", value }, id);
    await save(0xabcdef);
    const rename = fs.rename;
    let denied = 2;
    const mock = t.mock.method(fs, "rename", async (source, destination) => {
      if (destination === file && denied-- > 0) throw Object.assign(new Error("Reader open"), { code: "EPERM" });
      return rename(source, destination);
    });
    assert.equal((await save(0x112233)).accentColor, "#112233");
    assert.equal(mock.mock.callCount(), 3);
    denied = 100;
    await assert.rejects(save(0x555555), { code: "EPERM" });
    assert.equal(mock.mock.callCount(), 9);
    assert.equal((await readStudioPreferences(pause, id)).accentColor, "#112233");
    assert.deepEqual(await readdir(folder), [id + ".json"]);
  } finally { await rm(root, { recursive: true, force: true }); }
});

test("An invalid or redirected wallpaper profile cannot overwrite other settings", async () => {
  const root = await mkdtemp(join(await realpath(tmpdir()), "studio-look-boundary-"));
  try {
    const pause = join(root, "paused"), id = "0".repeat(64);
    const folder = join(root, "wallpaper-appearance"), file = join(folder, id + ".json");
    const set = (key, value = 0) => applyStudioAction(pause, { kind: "accent-color", value }, key);
    for (const key of [null, "", "../x", "A".repeat(64), "a".repeat(63), id + "/x"]) await assert.rejects(set(key));
    for (const value of [-2, 1.5, 0x1000000, "#ff00ff"]) await assert.rejects(set(id, value));
    await mkdir(folder);
    for (const invalid of ["x".repeat(2049), "{}", '{"version":1,"settings":{"accent-color":16777216}}',
      '{"version":1,"settings":{"glass-chrome":1}}', '{"version":1,"settings":{"paused":1}}', '{"version":1,"settings":{"region-menu-reset":0}}']) {
      await writeFile(file, invalid);
      await assert.rejects(readStudioPreferences(pause, id));
      await assert.rejects(set(id));
      assert.equal(await readFile(file, "utf8"), invalid);
      assert.deepEqual(await readdir(folder), [id + ".json"]);
    }
    await rm(folder, { recursive: true });
    const target = join(root, "redirect");
    await mkdir(target);
    await symlink(target, folder, process.platform === "win32" ? "junction" : "dir");
    await assert.rejects(set(id));
    await assert.rejects(readStudioPreferences(pause, id));
    assert.deepEqual(await readdir(target), []);
    await unlink(folder);
  } finally { await rm(root, { recursive: true, force: true }); }
});

test("Composer breathing follows wallpaper overrides and rejects invalid settings", async () => {
  const root = await mkdtemp(join(await realpath(tmpdir()), "studio-breathing-"));
  try {
    const pause = join(root, "paused");
    const a = "a".repeat(64), b = "b".repeat(64);
    const set = (id, kind, value) => applyStudioAction(pause, { kind, value }, id);
    const look = id => readStudioPreferences(pause, id);
    assert.equal((await look(null)).glass?.regions?.composer?.breathing, undefined);
    await set(null, "region-composer-breathing", 0);
    assert.equal((await look(null)).glass.regions.composer.breathing, false);
    await set(a, "region-composer-breathing", 1);
    assert.equal((await look(a)).glass.regions.composer.breathing, true);
    assert.equal((await look(b)).glass.regions.composer.breathing, false);
    for (const [key, value] of [["region-composer-breathing", 2], ["region-composer-breathing", -2],
      ["region-composer-breathing", 0.5], ["region-user-breathing", 1]]) {
      await assert.rejects(set(a, key, value), /Unknown Studio action/);
    }
    await set(a, "glass-enabled", 0);
    await set(a, "glass-gloss", 0);
    await set(a, "glass-enabled", 1);
    await set(a, "glass-gloss", 80);
    assert.equal((await look(a)).glass.regions.composer.breathing, true);
    await set(a, "region-composer-breathing", -1);
    assert.equal((await look(a)).glass.regions?.composer?.breathing, undefined);
    await set(a, "region-composer-breathing", 0);
    await set(a, "region-composer-reset", 0);
    assert.equal((await look(a)).glass.regions?.composer, undefined);
    assert.equal((await look(b)).glass.regions.composer.breathing, false);
    const settings = join(root, "studio-appearance.json");
    const raw = JSON.parse(await readFile(settings, "utf8"));
    raw.glass.regions.composer.breathing = "false";
    raw.glass.regions.user = { breathing: true };
    await writeFile(settings, JSON.stringify(raw));
    assert.equal((await look(null)).glass.regions?.composer?.breathing, undefined);
    assert.equal((await look(null)).glass.regions?.user, undefined);
  } finally { await rm(root, { force: true, recursive: true }); }
});

test("Studio's six surfaces store bounded overrides and restore individual defaults", async () => {
  // Hosted Windows can expose TEMP through its 8.3 name. Use the actual parent
  // for the valid fixture and exercise redirected directories separately.
  const root = await mkdtemp(join(await realpath(tmpdir()), "studio-materials-"));
  try {
    const pause = join(root, "paused");
    const settings = join(root, "studio-appearance.json");
    const set = (kind, value = 0) => applyStudioAction(pause, { kind, value });
    await set("set-panel-scale", 150);
    await set("palette-mode", 3);
    await set("scene-fps", 60);
    await set("scene-performance", 3);
    await set("effect-saturation", 200);
    await set("effect-dim", 77);
    await set("effect-flip", 1);
    await set("glass-blur", 21);
    await set("glass-top-fade", 0);
    const areas = ["sidebar", "menu", "titlebar", "composer", "assistant", "user"];
    for (const area of areas) {
      for (const [field, value] of [["enabled", 0], ["blur", 24], ["gloss", 100], ["transparency", 100]]) {
        await set("region-" + area + "-" + field, value);
      }
    }
    const bytes = (await stat(settings)).size;
    assert.ok(bytes < 1024, "All regions and controls fit the original size contract");
    const raw = await readFile(settings, "utf8");
    for (const [key, n] of [["glass-top-fade", 2], ["glass-top-fade", -1], ["glass-gloss", -1], ["region-sidebar-enabled", 2], ["region-menu-blur", 25],
      ["region-user-transparency", 101], ["region-composer-gloss", -2], ["region-titlebar-reset", -1],
      ["region-assistant-blur", 2.5], ["region-__proto__-reset", 0], ["region-menu-enabled-extra", 1],
      ["region-user-color", 0], ["region-menu-reset ", 0], ["reset-framing", 1], ["reset-filters", 2]]) {
      await assert.rejects(set(key, n), /Unknown Studio action/);
    }
    assert.equal(await readFile(settings, "utf8"), raw, "Invalid settings cannot change the file");
    await set("reset-filters");
    await set("region-sidebar-enabled", 1);
    await set("region-sidebar-transparency", -1);
    await set("region-menu-reset");
    const after = await readStudioPreferences(pause);
    assert.equal(after.sceneFps, 15);
    assert.equal(after.sceneResolution, 720);
    assert.equal(after.scenePerformance, 3);
    assert.equal(after.panelScale, 150);
    assert.equal(after.paletteMode, 3);
    assert.deepEqual(after.effects, { blur: 0, brightness: 100, contrast: 100, saturation: 100, dim: 77, flip: 1 });
    assert.equal(after.glass.blur, 21);
    assert.equal(after.glass.topFade, false);
    assert.deepEqual(after.glass.regions.sidebar, { enabled: true, blur: 24, gloss: 100 });
    assert.equal(after.glass.regions.menu, undefined);
    assert.equal(after.glass.regions.titlebar.transparency, 100);
    await set("reset-glass");
    const reset = await readStudioPreferences(pause);
    assert.equal(reset.glass.blur, 12);
    assert.equal(reset.glass.topFade, true);
    assert.deepEqual(reset.glass.regions, after.glass.regions);
    assert.equal(reset.scenePerformance, 3);
    const corrupted = JSON.parse(raw);
    corrupted.glass.regions.sidebar = { blur: "30px", color: "url(foo)", transparency: 0, enabled: "no" };
    corrupted.glass.regions.newpane = { enabled: true };
    corrupted.glass.regions.user = [];
    await writeFile(settings, JSON.stringify(corrupted));
    const sanitized = (await readStudioPreferences(pause)).glass.regions;
    assert.deepEqual(sanitized.sidebar, { transparency: 0 });
    assert.equal(sanitized.user, undefined);
    assert.equal(sanitized.newpane, undefined);
    for (const area of areas) await set("region-" + area + "-reset");
    assert.equal((await readStudioPreferences(pause)).glass.regions, undefined);
  } finally { await rm(root, { force: true, recursive: true }); }
});

test("Restart opens at most one unambiguous local row and yields to the user's input", async () => {
  const salt = "94".repeat(16);
  const proof = salt + createHash("sha256").update(salt + "Studio 工作区").digest("hex").toUpperCase();
  async function simulate(options = {}) {
    let clicks = 0, current = options.selected, tick = 0;
    let retryCount = 0;
    const control = { getClientRects: () => [{}], closest: () => null };
    const retry = { ...control, innerText: "重试", click() { retryCount++; } };
    const fork = { ...control, innerText: "创建聊天分支", click() { assert.fail("must never fork"); } };
    retry.parentElement = { ...control, innerText: options.unrelated ? "生成失败" :
      "已在另一个应用中打开 请先在那边关闭会话，才能在这里继续。 重试 创建聊天分支",
      querySelectorAll: () => [retry, fork] };
    const frame = { isConnected: true, querySelectorAll: selector => selector === "button"
      ? [retry, fork] : options.locked && (!retryCount || options.stuck) ? [] : [control] };
    const events = new Map();
    const row = {
      isConnected: true,
      getClientRects: () => [{}],
      getBoundingClientRect: () => ({ top: 50, bottom: 82, left: 8, right: 198 }),
      closest: () => null,
      getAttribute: name => name === "aria-current" ? current ? "page" : null
        : name.endsWith("-id") ? options.recycled && tick > 0 ? "local:12345678-1234-5678-9123-123456789def"
          : "local:12345678-1234-5678-9123-123456789abc" : " Studio   工作区 ",
      click() { clicks++; current = true; },
    };
    const env = {
      TextEncoder, crypto, proof: options.proof ?? proof,
      window: {
        innerWidth: 1200, innerHeight: 720,
        addEventListener: (type, handler) => events.set(type, handler),
        removeEventListener: type => events.delete(type),
      },
      performance: { now: () => tick, getEntriesByType: () => [] },
      setTimeout: (cb, ms) => { tick += ms; if (options.interrupt) events.get("pointerdown")?.(); cb(); },
      document: {
        documentElement: { getAttribute: () => "active" },
        hidden: false, querySelector: selector => selector === "[data-app-shell-frame]" ? frame : null,
        querySelectorAll: selector => {
          assert.ok(selector.includes("aside.app-shell-left-panel") && selector.includes('host-id="local"'));
          if (options.secondEntry) {
            const other = {
              ...row,
              getBoundingClientRect: () => ({ top: 1200, bottom: 1232, left: 8, right: 198 }),
              getAttribute: name => name === "aria-current" ? null
                : name.endsWith("-id") && options.differentId ? "local:12345678-1234-5678-9123-123456789aaa"
                : row.getAttribute(name),
              click() { assert.fail("A second sidebar entry should not be invoked"); },
            };
            return [other, row];
          }
          return options.duplicate ? [row, { ...row }] : [row];
        },
      },
    };
    const result = await runInNewContext("(" + restoreStudioSelection.toString() + ")(proof)", env);
    assert.equal(events.size, 0);
    assert.equal(retryCount, options.retries ?? 0);
    return { clicks, result };
  }
  assert.deepEqual(await simulate({ selected: true, locked: true, retries: 1 }), { clicks: 0, result: true });
  assert.deepEqual(await simulate({ locked: true, stuck: true, retries: 1 }), { clicks: 1, result: false });
  assert.deepEqual(await simulate({ selected: true, locked: true, unrelated: true }), { clicks: 0, result: false });
  assert.deepEqual(await simulate({ selected: true, locked: true, interrupt: true }), { clicks: 0, result: false });
  assert.deepEqual(await simulate(), { clicks: 1, result: true });
  assert.deepEqual(await simulate({ selected: true }), { clicks: 0, result: true });
  assert.deepEqual(await simulate({ secondEntry: true }), { clicks: 1, result: true });
  assert.deepEqual(await simulate({ secondEntry: true, selected: true }), { clicks: 0, result: true });
  assert.deepEqual(await simulate({ secondEntry: true, differentId: true }), { clicks: 0, result: false });
  assert.deepEqual(await simulate({ secondEntry: true, selected: true, differentId: true }), { clicks: 0, result: false });
  assert.deepEqual(await simulate({ recycled: true }), { clicks: 0, result: false });
  for (const options of [{ duplicate: true }, { proof: "0".repeat(96) }, { proof: "not a digest" }, { interrupt: true }]) {
    assert.deepEqual(await simulate(options), { clicks: 0, result: false });
  }
});

test("Glass settings never follow a redirected configuration directory", async () => {
  const root = await mkdtemp(join(await realpath(tmpdir()), "studio-region-links-"));
  try {
    const actual = join(root, "actual");
    const alias = join(root, "alias");
    const settings = join(actual, "studio-appearance.json");
    await mkdir(actual);
    await writeFile(settings, "{}");
    await symlink(actual, alias, process.platform === "win32" ? "junction" : "dir");
    try {
      assert.ok((await lstat(alias)).isSymbolicLink());
      // Some Windows volumes refuse to resolve junctions at all. Require the
      // same realpath failure in that case, never an unrelated write error.
      const rejected = await realpath(alias).then(target => {
        assert.equal(target, actual);
        return /Studio settings directory cannot be a link/;
      }, error => {
        assert.equal(error.syscall, "realpath");
        assert.equal(error.path, alias);
        return { syscall: error.syscall, path: alias, code: error.code };
      });
      await assert.rejects(
        applyStudioAction(join(alias, "paused"), { kind: "region-assistant-blur", value: 8 }),
        rejected,
      );
      assert.equal(await readFile(settings, "utf8"), "{}");
    } finally { await unlink(alias); }
  } finally {
    await rm(root, { recursive: true, force: true });
  }
});

test("a stale toast can only select its exact local row once, without touching a prompt", async () => {
  const id = "local:01234567-89ab-4cde-8fab-0123456789ab";
  const salt = "0E".repeat(16);
  const digest = createHash("sha256").update(salt + id).digest("hex").toUpperCase();
  async function run(scenario) {
    let clicks = 0, current = scenario === "selected";
    const events = new Map();
    const row = {
      isConnected: true, matches: () => true, closest: () => null, getClientRects: () => [{}],
      getAttribute(key) {
        if (key === "aria-current") return current ? "page" : null;
        if (key === "data-app-action-sidebar-thread-id") return id;
        assert.fail("Nothing except a row id and current selection may be inspected");
      },
      click() { clicks++; current = true; },
    };
    const unrelated = { ...row,
      getAttribute: key => key === "aria-current" ? null : "local:12345678-1234-5678-9123-123456789aaa",
      click() { assert.fail("Another conversation was selected"); } };
    const env = {
      proof: scenario === "wrong" ? "F".repeat(96) : salt + digest,
      deadline: Date.now() + (scenario === "old" ? -10 : 1200),
      crypto: globalThis.crypto, TextEncoder,
      window: { addEventListener(key, cb) { events.set(key, cb); }, removeEventListener(key) { events.delete(key); } },
      setTimeout(cb) {
        if (scenario === "interrupt") events.get("keydown")();
        if (scenario === "recycle") row.isConnected = false;
        if (scenario === "arrived") current = true;
        queueMicrotask(cb);
      },
      document: {
        hidden: scenario === "hidden", hasFocus: () => scenario !== "blurred",
        documentElement: { getAttribute: () => scenario === "paused" ? "paused" : "active" },
        querySelector: () => scenario === "dialog" ? {} : null,
        querySelectorAll(selector) {
          assert.match(selector, /data-app-action-sidebar-thread-host-id="local"/);
          return scenario === "duplicate" ? [row, { ...row }] : [unrelated, row];
        },
      },
    };
    const result = await runInNewContext("(" + restoreStudioNotification.toString() + ")(proof, deadline)", env);
    assert.equal(events.size, 0);
    return { result, clicks };
  }
  assert.deepEqual(await run("target"), { result: true, clicks: 1 });
  for (const scenario of ["selected", "arrived"]) {
    assert.deepEqual(await run(scenario), { result: true, clicks: 0 });
  }
  for (const scenario of ["wrong", "old", "duplicate", "interrupt", "recycle", "dialog", "hidden", "paused", "blurred"]) {
    assert.deepEqual(await run(scenario), { result: false, clicks: 0 }, scenario);
  }
});
