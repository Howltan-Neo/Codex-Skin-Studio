import assert from "node:assert/strict";
import test from "node:test";
import { audioTemplateIds, isAudioTemplate, readSceneMetadata, readScenePatch } from "./scene-audio-templates.mjs";

const audioTemplate = `
  const audio = engine.registerAudioBuffers(64);
  export function init() {
    for (let i = 0; i < 64; i++) {
      let bar = thisScene.createLayer("models/bar.json");
      thisScene.sortLayer(bar, 1);
    }
    thisLayer.visible = false;
  }
`;

function packageFor(entries) {
  const version = Buffer.from("PKGV0019");
  const integer = (number) => { const data = Buffer.alloc(4); data.writeUInt32LE(number); return data; };
  let offset = 0;
  const index = [];
  const payload = [];
  for (const [name, value] of entries) {
    const filename = Buffer.from(name);
    const data = Buffer.from(value);
    index.push(integer(filename.length), filename, integer(offset), integer(data.length));
    payload.push(data);
    offset += data.length;
  }
  return Buffer.concat([integer(version.length), version, integer(entries.length), ...index, ...payload]);
}

test("hides only the known audio visualizer's direct initialization template", () => {
  assert.equal(isAudioTemplate(audioTemplate), true);
  assert.equal(isAudioTemplate(audioTemplate.replace("thisLayer.visible = false;", "if (audio) { thisLayer.visible = false; }")), false);
  assert.equal(isAudioTemplate(audioTemplate.replace("thisLayer.visible = false;", "if (audio)\n thisLayer.visible = false;")), false);
  assert.equal(isAudioTemplate(audioTemplate.replace("engine.registerAudioBuffers", "other.registerAudioBuffers")), false);
  assert.equal(isAudioTemplate(audioTemplate.replace("thisScene.sortLayer(bar, 1);", "")), false);
  assert.equal(isAudioTemplate(audioTemplate.replace("thisLayer.visible = false;", "// thisLayer.visible = false;")), false);
  assert.equal(isAudioTemplate(audioTemplate.replace("thisLayer.visible = false;", "'thisLayer.visible = false;';")), false);
  assert.equal(isAudioTemplate("export function init(){ thisLayer.visible=false; }"), false);
  assert.equal(isAudioTemplate("export function init(){ return new Date().getHours(); }"), false);
  assert.equal(isAudioTemplate(audioTemplate + "`template`"), false);
});

test("bounded package parsing preserves other layers and rejects malformed or duplicate metadata", () => {
  const scene = { objects: [
    { id: 4, visible: { script: audioTemplate, value: true } },
    { id: 5, visible: { script: "export function init(){ thisLayer.visible=false; }", value: true } },
    { id: 6, text: { script: "export function update(){ return new Date().getHours(); }" } },
  ] };
  const bytes = packageFor([["assets/a.txt", "x"], ["scene.json", JSON.stringify(scene)]]);
  assert.deepEqual(audioTemplateIds(readSceneMetadata(bytes)), [4]);
  assert.deepEqual(audioTemplateIds(readSceneMetadata(bytes.subarray(0, bytes.length - 1))), []);
  assert.deepEqual(audioTemplateIds(readSceneMetadata(packageFor([
    ["scene.json", JSON.stringify(scene)], ["scene.json", JSON.stringify(scene)],
  ]))), []);
  assert.deepEqual(audioTemplateIds({ objects: [scene.objects[0], scene.objects[0]] }), []);
});

test("patches only eligible visibility without changing package length or source bytes", async () => {
  const scene = { objects: [
    { id: 4, visible: { script: audioTemplate, value: true } },
    { id: 5, visible: { script: "export function init(){ thisLayer.visible=false; }", value: true } },
    { id: 6, text: { script: "export function update(){ return new Date().getHours(); }" } },
  ] };
  const bytes = packageFor([["scene.json", JSON.stringify(scene)], ["assets/a.txt", "unchanged"]]);
  const original = Buffer.from(bytes);
  const file = {
    stat: async () => ({ isFile: () => true, size: bytes.length }),
    read: async (target, start, length, position) => {
      const count = bytes.copy(target, start, position, position + length);
      return { bytesRead: count };
    },
  };
  const patch = await readScenePatch(file);
  assert.ok(patch);
  const output = Buffer.from(bytes);
  patch.bytes.copy(output, patch.offset);
  assert.equal(output.length, bytes.length);
  assert.deepEqual(bytes, original);
  const updated = readSceneMetadata(output);
  assert.equal(updated.objects[0].visible, false);
  assert.deepEqual(updated.objects.slice(1), scene.objects.slice(1));
  assert.equal(output.subarray(-9).toString(), "unchanged");
});
