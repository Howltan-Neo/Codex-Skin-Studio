import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { mkdtemp, readFile, rm, stat } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { once } from "node:events";
import { fileURLToPath } from "node:url";
import { test } from "node:test";

const windowsRoot = fileURLToPath(new URL("../", import.meta.url));
const windowsOnly = { skip: process.platform !== "win32" };

async function gatedApply(root, relativeMedia, signals) {
  const process = spawn("powershell.exe", ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "RemoteSigned",
    "-File", path.join(windowsRoot, "scripts/manager-command.ps1"), "-Action", "SetWallpaper",
    "-StateRoot", root, "-Path", path.join(windowsRoot, relativeMedia), "-WaitForSceneReady"], { windowsHide: true });
  const exit = once(process, "close");
  let error = "";
  process.stderr.on("data", chunk => { error += chunk; });
  process.stdout.resume();
  process.stdin.end(signals.join("\n") + "\n");
  return { code: (await exit)[0], error };
}

test("poster preflight followed by EOF leaves the active wallpaper untouched", windowsOnly, async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "studio-cancel-preload-"));
  try {
    const result = await gatedApply(root, "assets/blank.png", ["studio-scene-preflight"]);
    assert.notEqual(result.code, 0);
    assert.match(result.error, /Scene preparation did not complete/);
    assert.equal(await stat(path.join(root, "active-theme")).catch(() => null), null);
  } finally { await rm(root, { recursive: true, force: true }); }
});

test("video preflight commits the original video after the final signal", windowsOnly, async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "studio-video-preload-"));
  try {
    const media = "tests/fixtures/studio-color-bars.webm";
    const result = await gatedApply(root, media, ["studio-media-preflight", "studio-scene-ready"]);
    assert.equal(result.code, 0, result.error);
    const active = path.join(root, "active-theme");
    const theme = JSON.parse((await readFile(path.join(active, "theme.json"), "utf8")).replace(/^\uFEFF/, ""));
    assert.equal(theme.media.type, "video");
    assert.deepEqual(await readFile(path.join(active, theme.image)), await readFile(path.join(windowsRoot, media)));
  } finally { await rm(root, { recursive: true, force: true }); }
});
