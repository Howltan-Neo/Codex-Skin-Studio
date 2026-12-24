import assert from "node:assert/strict";
import { execFile } from "node:child_process";
import { copyFile, mkdir, mkdtemp, readFile, realpath, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { test } from "node:test";
import { promisify } from "node:util";
import { listNativeGallery } from "../studio-catalog/gallery.mjs";
import { loadPayload } from "../scripts/injector.mjs";

const png = resolve("windows/assets/blank.png");
const longName = "月".repeat(79) + "🌙" + "雪原 · 4K " + "夜景🌟".repeat(40) + " – 完整标题";
async function fixture(t) {
  const root = await mkdtemp(join(await realpath(tmpdir()), "studio-title-"));
  t.after(() => rm(root, { recursive: true, force: true }));
  return root;
}

function commands(state) {
  const shell = join(process.env.SystemRoot, "System32/WindowsPowerShell/v1.0");
  // Match PowerShellRunner: a pwsh host can expose incompatible Utility cmdlets to Windows PowerShell.
  const env = { ...process.env, LOCALAPPDATA: state };
  for (const key of Object.keys(env)) if (key.toLowerCase() === "psmodulepath") delete env[key];
  env.PSModulePath = join(shell, "Modules");
  return async (action, ...args) => {
    const { stdout } = await promisify(execFile)(join(shell, "powershell.exe"),
      ["-NoProfile", "-NonInteractive", "-File", resolve("windows/scripts/manager-command.ps1"),
        "-Action", action, "-StateRoot", state, ...args],
      { windowsHide: true, timeout: 60000, env });
    return JSON.parse(stdout);
  };
}

test("the active renderer accepts long display names while IDs and control characters stay restricted", async t => {
  const dir = await fixture(t);
  await copyFile(png, join(dir, "bg.png"));
  const read = async (name, id = "custom") => {
    await writeFile(join(dir, "theme.json"), JSON.stringify({ schemaVersion: 1, id, image: "bg.png", name }));
    return (await loadPayload(dir)).theme;
  };
  for (const n of [79, 80, 81, 85, 119, 120, 121, 255, 512, 1024, 2048]) {
    const name = "🌿".repeat(n);
    assert.equal((await read(name)).name, name);
  }
  assert.equal((await read("雪".repeat(2049))).name, "雪".repeat(2047) + "…");
  await assert.rejects(read("🌙".repeat(2048) + "\u0000"), /invalid name field/);
  await assert.rejects(read("name", "a".repeat(81)), /invalid id field/);
  await assert.rejects(read("bad\u0000name"), /invalid name field/);
  await assert.rejects(read({ title: "bad" }), /invalid name field/);
  await assert.rejects(read("a".repeat(1024 * 1024)), /metadata exceeds/);
});

test("gallery retains suffixes and stable IDs, even at the old UTF-16 cut; extreme titles stay playable", async t => {
  const root = await fixture(t);
  const project = join(root, "steamapps", "workshop", "content", "431960", "1234");
  await mkdir(project, { recursive: true });
  await copyFile(png, join(project, "preview.png"));
  await writeFile(join(project, "scene.pkg"), "fixture");
  const gallery = async title => {
    await writeFile(join(project, "project.json"), JSON.stringify({ title, type: "scene", file: "scene.json", preview: "preview.png" }));
    const [row] = await listNativeGallery({ steamRoots: [root], autoDiscover: false });
    return row;
  };
  const title = "a".repeat(119) + "🌺" + longName;
  const first = await gallery(title);
  assert.equal(first.title, title);
  const max = await gallery("春".repeat(2047) + "🌸");
  assert.equal(max.id, first.id);
  assert.equal(max.title, "春".repeat(2047) + "🌸");
  const huge = await gallery("🌕".repeat(2049));
  assert.equal(huge.title, "🌕".repeat(2047) + "…");
  assert.equal(huge.id, first.id);
  await writeFile(join(project, "theme.json"), JSON.stringify({ schemaVersion: 1, image: "preview.png", name: huge.title }));
  assert.equal((await loadPayload(project)).theme.name, huge.title);
});

test("Windows manager applies, saves and reopens a long name without changing the source", async t => {
  const root = await fixture(t);
  const state = join(root, "state"), active = join(state, "active-theme");
  const manager = commands(state);
  const source = join(root, "source.png");
  await copyFile(png, source);
  const read = async () => (await loadPayload(active)).theme.name;
  const applied = await manager("SetWallpaper", "-Path", source, "-Name", longName);
  assert.equal(applied.name, longName);
  assert.equal(await read(), longName);
  const title = "图".repeat(2046) + "🌿🌙";
  const saved = await manager("SaveTheme", "-Name", title);
  assert.equal(saved.name, title);
  assert.equal((await manager("UseTheme", "-ThemeId", saved.themeId)).name, title);
  assert.equal(await read(), title);
  await assert.rejects(manager("SaveTheme", "-Name", title + "a"), /2048/);
  assert.equal(await read(), title);
  assert.deepEqual(await readFile(source), await readFile(png));
});

test("Workshop scene previews and direct video references agree with both gallery readers", async t => {
  const root = await fixture(t), state = join(root, "state");
  const manager = commands(state);
  const content = join(root, "steamapps", "workshop", "content", "431960");
  const scene = join(content, "123456"), video = join(content, "789012");
  const sceneName = "Night wall test" + " ".repeat(48) + "[ 3 scenes in 1 ] (4K)";
  assert.equal(sceneName.length, 85);
  const videoName = "🌿".repeat(2049);
  await mkdir(scene, { recursive: true });
  await mkdir(join(video, "sub"), { recursive: true });
  await copyFile(png, join(scene, "preview.png"));
  await writeFile(join(scene, "scene.pkg"), "test scene");
  await writeFile(join(scene, "project.json"), JSON.stringify({
    title: sceneName, type: "scene", file: "scene.json", preview: "preview.png",
  }));
  const media = join(video, "sub", "clip.webm");
  await copyFile(resolve("windows/tests/fixtures/studio-color-bars.webm"), media);
  await writeFile(join(video, "project.json"), JSON.stringify({ title: videoName, type: "video", file: "sub/clip.webm" }));
  const rows = await listNativeGallery({ steamRoots: [root], autoDiscover: false });
  const native = await manager("ListWallpaperEngine", "-SteamLibraryPath", root);
  for (const [id, expected] of [["123456", sceneName], ["789012", "🌿".repeat(2047) + "…"]]) {
    assert.equal(native.items.find(item => item.workshopId === id)?.name, expected);
    assert.equal(rows.find(item => item.projectDirectory === join(content, id))?.title, expected);
  }
  const activeTitle = async () => (await loadPayload(join(state, "active-theme"))).theme.name;
  await manager("UseScenePreview", "-Path", join(scene, "scene.pkg"));
  assert.equal(await activeTitle(), sceneName);
  await manager("UseWallpaperEngine", "-Path", media);
  assert.equal(await activeTitle(), "🌿".repeat(2047) + "…");
  assert.equal(JSON.parse(await readFile(join(video, "project.json"), "utf8")).title, videoName);
});
