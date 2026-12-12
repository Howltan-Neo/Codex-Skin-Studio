import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { copyFile, mkdir, mkdtemp, readFile, rm, stat, writeFile } from "node:fs/promises";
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

test("a warm video accepts only a valid, final crop on the commit line", windowsOnly, async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "studio-framed-video-"));
  try {
    const media = "tests/fixtures/studio-color-bars.webm";
    const commit = crop => gatedApply(root, media, ["studio-media-preflight", "studio-scene-ready|" + crop]);
    const active = path.join(root, "active-theme", "theme.json");
    const success = await commit("cover|1.671875|0.118784|1");
    assert.equal(success.code, 0, success.error);
    const saved = await readFile(active);
    const theme = JSON.parse(saved.toString("utf8").replace(/^\uFEFF/, ""));
    assert.deepEqual(theme.wallpaperFraming, { mode: "cover", zoom: 1.671875, x: .118784, y: 1 });
    for (const invalid of ["fill|1|0|1", "cover|3.2|1|0", "cover|1|1.01|0", "cover|NaN|0|0", "x".repeat(132)]) {
      const rejected = await commit(invalid);
      assert.notEqual(rejected.code, 0);
      assert.deepEqual(await readFile(active), saved, "rejected crop must not mutate the last active media");
    }
  } finally { await rm(root, { recursive: true, force: true }); }
});


// Run the actual PowerShell entry points under a private state root. A barrier
// at the slow step makes both races deterministic without any production hooks.
async function runSelectionScript(root, name, script, onStage) {
  const file = path.join(root, name + ".ps1");
  await writeFile(file, "\uFEFF" + "$ErrorActionPreference = 'Stop'\n" + script);
  const child = spawn("powershell.exe", ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "RemoteSigned",
    "-File", file], { cwd: windowsRoot, env: { ...process.env, STUDIO_TEST_ROOT: root }, windowsHide: true });
  const exit = once(child, "close");
  let output = "", error = "", barrier;
  child.stderr.on("data", chunk => { error += chunk; });
  child.stdout.on("data", chunk => {
    output += chunk;
    if (onStage && !barrier && output.includes("stage-ready")) {
      barrier = Promise.resolve().then(onStage).then(
        result => { child.stdin.end("continue\n"); return result; },
        reason => { child.stdin.end(); return { code: -1, error: String(reason) }; });
    }
  });
  if (!onStage) child.stdin.end();
  const timeout = setTimeout(() => child.kill(), 30000);
  try {
    const [code] = await exit;
    return { code, output, error, duringStage: await barrier };
  } finally {
    clearTimeout(timeout);
  }
}

test("a removed or changed Workshop original cannot overwrite the active theme after transcoding", windowsOnly, async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "studio-source-change-"));
  try {
    const initial = await gatedApply(root, "assets/blank.png", ["studio-scene-preflight", "studio-scene-ready"]);
    assert.equal(initial.code, 0, initial.error);
    const active = path.join(root, "active-theme/theme.json");
    const saved = await readFile(active);
    const workshop = path.join(root, "steamapps/workshop/content/431960/234567");
    await mkdir(workshop, { recursive: true });
    for (const mutation of ["remove", "change"]) {
      await copyFile(path.join(windowsRoot, "tests/fixtures/studio-color-bars.webm"), path.join(workshop, "clip.webm"));
      const result = await runSelectionScript(root, mutation, {
        remove: "$script:change = $false\n", change: "$script:change = $true\n",
      }[mutation] + `
. ./scripts/common-windows.ps1
. ./scripts/theme-windows.ps1
function New-DreamSkinPerformanceProxy {
  param($Reference, $StateRoot)
  if ($script:change) {
    $stamp = [IO.File]::GetLastWriteTimeUtc($Reference.MediaPath)
    [IO.File]::SetLastWriteTimeUtc($Reference.MediaPath, $stamp.AddMinutes(1))
  } else { [IO.File]::Delete($Reference.MediaPath) }
  [Console]::WriteLine('source-changed')
  return $null
}
$file = Join-Path $env:STUDIO_TEST_ROOT 'steamapps/workshop/content/431960/234567/clip.webm'
Set-DreamSkinActiveWallpaperEngineTheme -MediaPath $file -StateRoot $env:STUDIO_TEST_ROOT -SynchronizeCommit
`);
      assert.match(result.output, /source-changed/, result.error);
      assert.notEqual(result.code, 0, "changed media must be rejected");
      assert.deepEqual(await readFile(active), saved, "must not replace the last usable wallpaper");
    }
  } finally { await rm(root, { recursive: true, force: true }); }
});

test("local media staging lets a separate manager adjust opacity before the final swap", windowsOnly, async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "studio-staging-lock-"));
  try {
    const initial = await gatedApply(root, "assets/blank.png", ["studio-scene-preflight", "studio-scene-ready"]);
    assert.equal(initial.code, 0, initial.error);
    const result = await runSelectionScript(root, "media", `
function Copy-Item {
  param($LiteralPath, $Destination, [switch]$Force)
  if ($LiteralPath -like '*studio-color-bars.webm' -and $Destination -like '*.dream-tmp-*') {
    [Console]::WriteLine('stage-ready')
    if ([Console]::ReadLine() -cne 'continue') { throw 'Staging cancelled' }
  }
  Microsoft.PowerShell.Management\\Copy-Item -LiteralPath $LiteralPath -Destination $Destination -Force:$Force
}
$file = Join-Path (Get-Location) 'tests/fixtures/studio-color-bars.webm'
& ./scripts/manager-command.ps1 -StateRoot $env:STUDIO_TEST_ROOT -Action SetWallpaper -Path $file
`, () => runSelectionScript(root, "setting",
      "& ./scripts/manager-command.ps1 -StateRoot $env:STUDIO_TEST_ROOT -Action SetReveal -Percent 63"));
    assert.match(result.output, /stage-ready/, result.error);
    assert.equal(result.duringStage?.code, 0, result.duringStage?.error);
    assert.equal(result.code, 0, result.error);
    const active = JSON.parse((await readFile(path.join(root, "active-theme/theme.json"), "utf8")).replace(/^\uFEFF/, ""));
    assert.equal(active.media.type, "video");
    assert.equal(active.media.opacity, .63);
  } finally { await rm(root, { recursive: true, force: true }); }
});
