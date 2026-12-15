import assert from "node:assert/strict";
import test from "node:test";
import { clockHands, sceneWidgets } from "./scene-audio-templates.mjs";

const clock = { script: "let now = new Date(); now.getHours(); now.getMinutes();" };
const calendar = { script: "let now = new Date(); now.getMonth(); now.getDate(); now.getFullYear();" };
const visible = user => ({ user, value: true });
const bool = (value, text) => ({ type: "bool", value, text });

test("clock switching hides a complete component without activating alternate languages", () => {
  const manifest = { general: { properties: { language: { value: "en" } } } };
  const objects = ["en", "fr"].flatMap((condition, i) => [
    { id: i * 10, text: calendar, visible: visible({ name: "language", condition }) },
    { id: i * 10 + 1, parent: i * 10, text: clock },
    { id: i * 10 + 2, parent: i * 10, name: "separator" },
  ]);
  assert.deepEqual(sceneWidgets({ objects }, manifest), [{ key: "datetime", defaultEnabled: true, targets: [0] }]);
  assert.deepEqual(sceneWidgets({ objects: [...objects, { id: 1 }] }, manifest), []);
  assert.deepEqual(sceneWidgets({ objects: [{ id: 6, text: { script: "fetch('clock')" } }] }), []);
});

test("individual switches survive a hidden parent and named secondary clocks", () => {
  const properties = { time: bool(false, "时间"), clock: bool(true, "时钟"), date: bool(true, "日期"), secondary: bool(false, "时间②") };
  const objects = [
    { id: 5, name: "时间组件", visible: visible("time") },
    { id: 6, parent: 5, text: clock, visible: visible("clock") },
    { id: 7, parent: 5, text: calendar, visible: visible("date") },
    { id: 8, text: clock, visible: visible("secondary") },
  ];
  assert.deepEqual(sceneWidgets({ objects }, { general: { properties } }), [
    { key: "datetime", defaultEnabled: false, targets: [5] },
    { key: "clock", defaultEnabled: true, targets: [6], requires: "datetime" },
    { key: "clock2", defaultEnabled: false, targets: [8] },
    { key: "date", defaultEnabled: true, targets: [7], requires: "datetime" },
  ]);
});

test("meter and media are opt-in and no audio effect can hide the background", () => {
  const effects = [{ file: "effects/abc/Simple_Audio_Bars/effect.json" }];
  const objects = [
    { id: 1, name: "Background", image: "models/photo.json", effects },
    { id: 2, name: "Audio bar", image: "models/util/composelayer.json", effects },
    { id: 3, text: { script: "export function mediaPropertiesChanged(e) {}" } },
    { id: 4, name: "Audio bar", image: "models/util/composelayer.json", effects, visible: false },
  ];
  assert.deepEqual(sceneWidgets({ objects }), [
    { key: "audio", defaultEnabled: false, targets: [2] },
    { key: "media", defaultEnabled: false, targets: [] },
  ]);
  assert.deepEqual(sceneWidgets({ objects: [{ id: 7, name: "image" }] }), []);
});

test("analog hands only use known time-of-day rotations", () => {
  const arm = (id, expression) => ({ id, angles: { script: "export function update(value){ value.z = " + expression + "; return value; }" } });
  const hands = [arm(2, "engine.timeOfDay * -720"), arm(3, "((engine.timeOfDay * 24) % 1) * -360"),
    arm(4, "((engine.timeOfDay * 1440) % 1) * -360"), arm(6, "engine.timeOfDay + bad()")];
  assert.deepEqual(clockHands(hands), [[2, "h"], [3, "m"], [4, "s"]]);
  assert.deepEqual(clockHands([...hands, hands[0]]), [[3, "m"], [4, "s"]]);
});

test("toggling hands includes their pivot but keeps the illustration and separate dial intact", () => {
  const properties = { show: bool(true, "clock"), face: bool(false, "dial") };
  const objects = [
    { id: 1, name: "Second arm", visible: visible("show") },
    { id: 2, name: "白点", visible: visible("show") },
    { id: 3, name: "Background", visible: visible("show") },
    { id: 4, name: "数字表盘", visible: visible("face") },
    { id: 5, name: "白点", visible: visible("other") },
  ];
  assert.deepEqual(sceneWidgets({ objects }, { general: { properties } }, [[1, "s"]]), [
    { key: "hands", defaultEnabled: true, targets: [1, 2] },
    { key: "dial", defaultEnabled: false, targets: [4] },
  ]);
});

test("ambient switches require known direct boolean bindings and preserve the author's defaults", () => {
  const properties = {
    rain: bool(false, "🌧️ Rain / 雨滴"), cloud: bool(true, "Moving_Clouds"), other: bool(true, "Anything"),
    camera: { type: "slider", text: "Rain", value: 1 }, fake: { type: "bool", text: "Snow", value: "true" },
  };
  const objects = [
    { id: 8, visible: visible("rain") }, { id: 9, visible: visible("rain") },
    { id: 10, visible: visible("cloud") }, { id: 11, visible: visible("other") },
    { id: 12, visible: visible("camera") }, { id: 13, visible: visible("fake") },
    { id: 14, visible: { ...visible("rain"), script: "return true;" } },
    { id: 15, name: "Background", visible: visible("cloud") },
    { id: 16, visible: visible({ name: "cloud", condition: "true" }) },
  ];
  assert.deepEqual(sceneWidgets({ objects }, { general: { properties } }), [
    { key: "movingclouds", defaultEnabled: true, targets: [10] },
    { key: "rain", defaultEnabled: false, targets: [8, 9] },
  ]);
});
