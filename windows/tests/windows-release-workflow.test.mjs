import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { fileURLToPath } from "node:url";

const release = await readFile(fileURLToPath(new URL("../../.github/workflows/release.yml", import.meta.url)), "utf8");
const ci = await readFile(fileURLToPath(new URL("../../.github/workflows/ci.yml", import.meta.url)), "utf8");

// setup-dotnet probes the SDK before any repository script runs. The upgrade
// job can also build legacy sources that predate our local process guard.
for (const [workflow, job] of [[ci, "test"], [release, "package"], [release, "install"]]) {
  const block = workflow.replaceAll("\r\n", "\n").split(`\n  ${job}:\n`)[1]?.split(/\n  [\w-]+:/)[0];
  const header = block?.split(/\n    steps:/)[0];
  assert.match(header, /^    env:\n(?:      .*\n)*?      DOTNET_ADD_GLOBAL_TOOLS_TO_PATH: 'false'$/m, job);
}
assert.match(ci, /windows\/tests\/dotnet-path\.tests\.ps1/);

assert.match(release, /paths: \[windows\/VERSION\]/g);
assert.doesNotMatch(release, /macos\/|runs-on:\s*macos|\.dmg\b/i);
assert.doesNotMatch(ci, /macos\/|runs-on:\s*macos/i);
assert.match(ci, /windows\/tests\/windows-release-workflow\.test\.mjs/);
for (const source of ["windows/VERSION", "windows/scripts/injector.mjs", "windows/app/CodexDreamSkin.Manager/CodexDreamSkin.Manager.csproj", "windows/app/CodexDreamSkin.Manager/app.manifest"]) {
  assert.ok(release.includes(source), `Missing Windows version source ${source}`);
}
assert.match(release, /previous_version="\$\(git show "\$BEFORE_SHA:windows\/VERSION"/);
assert.match(release, /Release version must increase/);
assert.match(release, /git diff --name-only HEAD\^ HEAD \| grep -Fx 'windows\/VERSION'/);
assert.match(release, /ref: \$\{\{ github\.sha \}\}/);
assert.match(release, /event_sha="\$\(git rev-parse HEAD\)"/);
assert.match(release, /release_sha="\$event_sha"/);
assert.doesNotMatch(release, /ref: main\s*$/m);
assert.match(release, /node tools\/sync-runtime-assets\.mjs --check --windows-only/);
assert.match(release, /matrix:\s*\n\s*mode: \[fresh, upgrade\]/);
assert.match(release, /hosted-install-smoke\.ps1/);
assert.match(release, /needs: \[guard, regression, install\]/);
assert.match(release, /cat "docs\/releases\/v\$\{VERSION\}\.md" > release-notes\.md/);
assert.match(release, /sha256sum "CodexSkinStudio-Setup-v\$\{VERSION\}\.exe" > SHA256SUMS\.txt/);
assert.match(release, /Refusing to replace an already published/);
assert.match(release, /asset\.digest !== digest/);
assert.match(release, /release\.assets\.length !== expected\.length/g);
assert.equal((release.match(/"CodexSkinStudio-Setup-v" \+ process\.env\.VERSION \+ "\.exe",/g) || []).length, 2);
assert.equal((release.match(/"SHA256SUMS\.txt",/g) || []).length, 2);
console.log("PASS: Windows release workflow preserves pinned builds, installation tests, and publication checks.");
