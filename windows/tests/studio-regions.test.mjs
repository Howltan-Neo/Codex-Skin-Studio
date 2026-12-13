import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import { lstat, mkdir, mkdtemp, readFile, realpath, rm, stat, symlink, unlink, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import test from "node:test";
import { runInNewContext } from "node:vm";
import { applyStudioAction, readStudioPreferences, restoreStudioSelection } from "../scripts/studio-session.mjs";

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
    await set("effect-saturation", 200);
    await set("effect-dim", 77);
    await set("effect-flip", 1);
    await set("glass-blur", 21);
    const areas = ["sidebar", "menu", "titlebar", "composer", "assistant", "user"];
    for (const area of areas) {
      for (const [field, value] of [["enabled", 0], ["blur", 24], ["gloss", 100], ["transparency", 100]]) {
        await set("region-" + area + "-" + field, value);
      }
    }
    const bytes = (await stat(settings)).size;
    assert.ok(bytes < 1024, "All regions and controls fit the original size contract");
    const raw = await readFile(settings, "utf8");
    for (const [key, n] of [["glass-gloss", -1], ["region-sidebar-enabled", 2], ["region-menu-blur", 25],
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
    assert.equal(after.sceneFps, 60);
    assert.equal(after.panelScale, 150);
    assert.equal(after.paletteMode, 3);
    assert.deepEqual(after.effects, { blur: 0, brightness: 100, contrast: 100, saturation: 100, dim: 77, flip: 1 });
    assert.equal(after.glass.blur, 21);
    assert.deepEqual(after.glass.regions.sidebar, { enabled: true, blur: 24, gloss: 100 });
    assert.equal(after.glass.regions.menu, undefined);
    assert.equal(after.glass.regions.titlebar.transparency, 100);
    await set("reset-glass");
    const reset = await readStudioPreferences(pause);
    assert.equal(reset.glass.blur, 12);
    assert.deepEqual(reset.glass.regions, after.glass.regions);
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
        hidden: false, querySelector: () => null,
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
    return { clicks, result };
  }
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
