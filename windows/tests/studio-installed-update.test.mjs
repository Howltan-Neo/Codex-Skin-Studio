import assert from "node:assert/strict";
import fs from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { readInstalledCodexUpdate } from "../scripts/studio-session.mjs";

test("only newer numeric Store versions reach the wallpaper controls", async t => {
  // Windows hosted runners can expose TEMP with an 8.3 alias. Exercise a redirected folder separately.
  const root = await fs.mkdtemp(path.join(await fs.realpath(os.tmpdir()), "studio-update-"));
  t.after(() => fs.rm(root, { recursive: true, force: true }));
  const pause = path.join(root, "paused");
  const file = path.join(root, "studio-codex-update.json");
  const browserId = "current-browser";
  const value = { available: true, runningVersion: "26.9.5006.0", installedVersion: "26.10.2770.0" };
  assert.equal(await readInstalledCodexUpdate(pause, browserId), null);
  await fs.writeFile(file, "\uFEFF" + JSON.stringify({ ...value, browserId, ignored: "data" }));
  assert.deepEqual(await readInstalledCodexUpdate(pause, browserId), value);
  assert.equal(await readInstalledCodexUpdate(pause, "previous-browser"), null);
  const redirected = path.join(root, "redirected");
  await fs.symlink(root, redirected, process.platform === "win32" ? "junction" : "dir");
  try {
    assert.equal(await readInstalledCodexUpdate(path.join(redirected, "paused"), browserId), null);
  } finally { await fs.unlink(redirected); }
  for (const invalid of ["26.1.9999.0", value.runningVersion, "27.65536.0.0", "<label>"]) {
    await fs.writeFile(file, JSON.stringify({ ...value, browserId, installedVersion: invalid }));
    assert.equal(await readInstalledCodexUpdate(pause, browserId), null);
  }
  await fs.writeFile(file, " ".repeat(512) + JSON.stringify(value));
  assert.equal(await readInstalledCodexUpdate(pause, browserId), null);
});
