import assert from "node:assert/strict";
import test from "node:test";
import { audioTemplateIds, isAudioTemplate, readSceneMetadata, readScenePatch, sceneDirectoryIndex } from "./scene-audio-templates.mjs";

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

function fileFor(bytes) {
  return {
    stat: async () => ({ isFile: () => true, size: bytes.length }),
    read: async (buffer, start, length, position) =>
      ({ bytesRead: bytes.copy(buffer, start, position, position + length) }),
  };
}

test("large scene directory preserves ordinal offsets and patched widgets, skips texture payloads", async () => {
  const json = JSON.stringify({ objects: [{ id: 14, visible: { script: audioTemplate, value: true } }] });
  const texture = Buffer.alloc(100000, 42);
  const bytes = packageFor([["a.tex", texture], ["scene.json", json], ["路径/b.json", "b"]]);
  const file = fileFor(bytes);
  let files;
  const patch = await readScenePatch(file, undefined, index => { files = index; });
  const { names, inline } = await sceneDirectoryIndex(file, files, patch);
  assert.deepEqual(names, ["a.tex", "scene.json", "路径/b.json"]);
  assert.deepEqual(inline.map(([id]) => id), [1, 2]);
  const metadata = JSON.parse(Buffer.from(inline[0][1], "base64"));
  assert.equal(metadata.objects[0].visible, false);
  assert.equal(Buffer.from(inline[1][1], "base64").toString(), "b");
  assert.deepEqual(bytes.subarray(files[0].offset, files[0].offset + files[0].length), texture);
  assert.deepEqual(readSceneMetadata(bytes), JSON.parse(json));
});

test("the directory bounds both metadata bytes and reader fanout, no ambiguous spans are served", async () => {
  async function directory(bytes) {
    let files;
    await readScenePatch(fileFor(bytes), undefined, index => { files = index; });
    return files;
  }
  for (const [count, size] of [[300, 30], [32, 32768]]) {
    const bytes = packageFor([["scene.json", "{}"], ...Array.from({ length: count }, (_, i) => [String(i), Buffer.alloc(size)])]);
    const { inline } = await sceneDirectoryIndex(fileFor(bytes), await directory(bytes));
    assert.ok(inline.length > 0 && inline.length <= 256);
    assert.ok(inline.reduce((sum, [, b]) => sum + Buffer.byteLength(b, "base64"), 0) <= 512 * 1024);
  }
  const valid = packageFor([["scene.json", "{}"], ["b", "abc"]]);
  assert.equal((await directory(valid)).length, 2);
  assert.equal(await directory(valid.subarray(0, -1)), undefined);
  const overlap = Buffer.from(valid);
  overlap.writeUInt32LE(1, 16 + 12 + "scene.json".length + 4 + 1);
  assert.equal(await directory(overlap), undefined);
  const duplicate = packageFor([["scene.json", "{}"], ["b", "1"], ["b", "2"]]);
  assert.equal(await directory(duplicate), undefined);
});

test("patches only eligible visibility without changing package length or source bytes", async () => {
  const scene = { objects: [
    { id: 4, visible: { script: audioTemplate, value: true } },
    { id: 5, visible: { script: "export function init(){ thisLayer.visible=false; }", value: true } },
    { id: 6, text: { script: "export function update(){ return new Date().getHours(); }" } },
  ] };
  const bytes = packageFor([["scene.json", JSON.stringify(scene)], ["assets/a.txt", "unchanged"]]);
  const original = Buffer.from(bytes);
  const file = fileFor(bytes);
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

test("recognizes a shared clock group without evaluating it or moving unrelated layers", async () => {
  const parent = { id: 8, origin: "800 900 0", visible: { value: true,
    script: "let d = new Date(); shared.chTime_hours = d.getHours(); shared.chTime_minutes = d.getMinutes();",
    scriptproperties: { use24hFormat_chTime: false } } };
  const children = ["hours.charAt(0)", "hours.charAt(1)", "minutes.charAt(0)", "minutes.charAt(1)",
    "week", "year + '年'", "month + '月' + shared.chTime_day + '日'"].map((part, i) => ({
      id: i + 10, parent: 8, text: { value: "0",
        script: "export function update(value) { value = shared.chTime_" + part + "; return value; }" },
    }));
  const foreign = { ...children[0], id: 30, parent: 99 };
  const scene = { general: { orthogonalprojection: { height: 1000 }, bloom: true, hdr: true, bloomhdrstrength: 2 },
    objects: [parent, ...children, foreign] };
  async function render() {
    const bytes = packageFor([["scene.json", JSON.stringify(scene)]]);
    const patch = await readScenePatch({ stat: async () => ({ isFile: () => true, size: bytes.length }),
      read: async (b, start, length, position) => ({ bytesRead: bytes.copy(b, start, position, position + length) }) });
    if (!patch) return null;
    const output = Buffer.from(bytes);
    patch.bytes.copy(output, patch.offset);
    assert.deepEqual(readSceneMetadata(bytes), scene);
    return readSceneMetadata(output);
  }
  const result = await render();
  assert.equal(result.objects[0].origin, "800 760 0");
  assert.equal(result.general.bloomhdrstrength, .85);
  assert.deepEqual(result.objects.slice(1, 8).map(o => o.text.script), [
    "hours0", "hours1", "minutes0", "minutes1", "weekday", "year", "monthDay"
  ].map(field => "studio-clock:12:" + field));
  assert.deepEqual(result.objects.at(-1), foreign);
  parent.visible.value = false;
  assert.deepEqual((await render()).objects[0], parent);
  assert.equal((await render()).general.bloomhdrstrength, 2);
  parent.visible.value = true;
  parent.origin = "800 420 0";
  assert.equal((await render()).objects[0].origin, parent.origin);
  scene.objects.push(parent);
  assert.equal(await render(), null);
  scene.objects.pop();
  parent.visible.script = "// " + parent.visible.script;
  assert.equal(await render(), null);
});
