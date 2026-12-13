import assert from "node:assert/strict";
import fs from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { builtInThemeCss, readThemeTransparency, themePreferencesPath } from "../runtime/theme-preferences.mjs";
import * as mac from "../macos/scripts/injector.mjs";
import * as windows from "../windows/scripts/injector.mjs";

const root = fileURLToPath(new URL("../", import.meta.url));
const temp = await fs.mkdtemp(path.join(os.tmpdir(), "dream-skin-preferences-"));
const preferencesPath = path.join(temp, "theme-preferences.json");
const warnings = [];
const options = { preferencesPath, warn: (message) => warnings.push(message) };
const write = (themes) => fs.writeFile(preferencesPath, JSON.stringify({ schemaVersion: 1, themes }));
try {
  for (const platform of ["windows", "macos"]) {
    const css = await fs.readFile(path.join(root, platform, "assets", "dream-skin.css"), "utf8");
    const slim = builtInThemeCss(css, "wallpaper-only");
    assert.equal(builtInThemeCss(css, "full"), css);
    assert.ok(slim.length < css.length * .65);
    assert.ok(!slim.includes("begin full UI") && !slim.includes("end full UI"));
    assert.ok(slim.includes("dreamskin-accessibility") && slim.includes("--ds-area-filter"));
    for (const group of css.matchAll(/\/\* begin full UI \*\/([\s\S]*?)\/\* end full UI \*\//g)) {
      const rules = group[1].replace(/\/\*[\s\S]*?\*\//g, "");
      assert.equal(rules.split("{").length, rules.split("}").length);
      for (const match of rules.matchAll(/([^{}]+)\{/g)) {
        const selector = match[1].trim();
        if (/^@(media|layer) /.test(selector)) continue;
        // Collapse nested :is(), :not(), and :has() before checking all
        // comma-separated selectors in a rule, including shared declarations.
        let flat = selector;
        while (/\([^()]*\)/.test(flat)) flat = flat.replace(/\([^()]*\)/g, "");
        for (const part of flat.split(",")) {
          assert.match(part.trim(), /^(?:html|:root)\[data-dream-skin="active"\]\[data-dream-ui="full"\]/,
            "Only full-skin selectors may be omitted from the wallpaper payload");
        }
      }
    }
  }
  assert.equal(themePreferencesPath("darwin", {}, "/test"), path.join("/test", "Library", "Application Support", "CodexDreamSkinStudio", "theme-preferences.json"));
  assert.equal(themePreferencesPath("win32", { LOCALAPPDATA: "/local" }, "/test"), path.join("/local", "CodexSkinStudio", "theme-preferences.json"));
  assert.equal(await readThemeTransparency("test", options), undefined);
  for (const transparency of [0, 30, 100]) {
    await write({ test: { transparency }, other: { transparency: 75 } });
    assert.equal(await readThemeTransparency("test", options), transparency);
    assert.equal(await readThemeTransparency("other", options), 75);
    assert.equal(await readThemeTransparency("absent", options), undefined);
  }
  for (const transparency of [-1, 101, "30", null]) {
    await write({ test: { transparency } });
    assert.equal(await readThemeTransparency("test", options), undefined);
  }
  for (const invalid of ['{"secret":"DO_NOT_LOG"', JSON.stringify({ schemaVersion: 2, themes: {} }), "x".repeat(262145)]) {
    await fs.writeFile(preferencesPath, invalid);
    assert.equal(await readThemeTransparency("test", options), undefined);
  }
  assert.ok(warnings.length > 0);
  assert.ok(warnings.every((message) => !message.includes("DO_NOT_LOG")));
  const themeDir = path.join(temp, "theme");
  await fs.mkdir(themeDir);
  await fs.copyFile(path.join(root, "macos/assets/portal-hero.png"), path.join(themeDir, "background.png"));
  await fs.writeFile(path.join(themeDir, "theme.json"), JSON.stringify({
    schemaVersion: 1, id: "test", image: "background.png", userTransparency: 99,
  }));
  for (const [name, api] of [["macOS", mac], ["Windows", windows]]) {
    await write({});
    const absent = await api.loadTheme(themeDir, options);
    assert.equal(Object.hasOwn(absent.theme, "userTransparency"), false, `${name} must ignore package-supplied override`);
    const revisions = [];
    const fingerprints = [];
    for (const transparency of [0, 100]) {
      await write({ test: { transparency } });
      const loaded = await api.loadTheme(themeDir, options);
      assert.equal(loaded.theme.userTransparency, transparency);
      const payload = name === "macOS"
        ? await api.loadPayload(themeDir, options)
        : await api.loadPayload(themeDir, loaded);
      revisions.push(payload.revision);
      fingerprints.push(loaded.fingerprint);
    }
    assert.notEqual(revisions[0], revisions[1], `${name} preference changes must invalidate renderer revision`);
    if (name === "Windows") assert.notEqual(fingerprints[0], fingerprints[1], "Polling must detect preference-only changes");
  }
  const config = path.join(themeDir, "theme.json");
  const theme = JSON.parse(await fs.readFile(config, "utf8"));
  for (const framing of [
    { mode: "cover", zoom: 2, x: 0.25, y: 0 },
    { mode: "contain", zoom: 3, x: 0, y: 1 },
    { mode: "cover", zoom: 4, x: 0.5, y: 0.5 },
  ]) {
    await fs.writeFile(config, JSON.stringify({ ...theme, wallpaperFraming: framing }));
    for (const api of [mac, windows]) {
      if (framing.zoom > 3) {
        await assert.rejects(api.loadTheme(themeDir, options), /wallpaperFraming/);
      } else {
        const loaded = await api.loadTheme(themeDir, options);
        assert.deepEqual(loaded.theme.wallpaperFraming, framing.mode === "contain"
          ? { mode: "contain", zoom: 1, x: 0.5, y: 0.5 } : framing);
      }
    }
  }
  console.log("PASS: local per-theme transparency preferences and injector revisions");
} finally {
  await fs.rm(temp, { recursive: true, force: true });
}
