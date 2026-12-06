import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import vm from "node:vm";

class Element {
  constructor(document) {
    this.ownerDocument = document;
    this.children = [];
    this.listeners = new Map();
    this.attributes = {};
    this.hidden = false;
    this.disabled = false;
    this.textContent = "";
  }
  appendChild(child) { child.parent = this; this.children.push(child); return child; }
  attachShadow() { this.shadowRoot = new Element(this.ownerDocument); return this.shadowRoot; }
  setAttribute(name, value) { this.attributes[name] = value; }
  addEventListener(name, handler) { this.listeners.set(name, handler); }
  removeEventListener(name) { this.listeners.delete(name); }
  remove() { this.parent.children = this.parent.children.filter((child) => child !== this); }
  focus() { this.ownerDocument.activeElement = this; }
  click() { if (!this.disabled) this.listeners.get("click")?.(); }
}
class Document extends Element {
  constructor() { super(null); this.ownerDocument = this; }
  createElement() { return new Element(this); }
}

const document = new Document();
const anchor = new Element(document);
const context = vm.createContext({});
vm.runInContext(await readFile(new URL("../assets/studio-appearance.js", import.meta.url), "utf8"), context);
let state = {
  paused: false, focused: false, reveal: 75,
  availableActions: ["pause", "resume", "focus", "unfocus", "restore", "set-reveal", "set-panel-scale"],
};
const calls = [];
let subscriber;
let unsubscribed = false;
const api = context.createStudioAppearance({
  anchor,
  getState: () => state,
  onAction: async (action) => {
    calls.push(action);
    if (action === "pause") state = { ...state, paused: true };
    if (action === "focus") state = { ...state, focused: true };
    if (action === "restore") throw new Error("failure");
    if (action.kind === "set-panel-scale") state = { ...state, panelScale: action.value };
  },
  subscribe: (callback) => { subscriber = callback; return () => { unsubscribed = true; }; },
});
assert.equal(context.createStudioAppearance({ anchor, getState: () => state, onAction() {} }), api);
assert.equal(anchor.children.length, 1);
const root = anchor.children[0].shadowRoot;
const [, trigger, menu, panel] = root.children;
const [openSettings, , pause, focus, , restore] = menu.children;
assert.equal(menu.hidden, true);
trigger.click();
assert.equal(menu.hidden, false);
assert.equal(trigger.attributes["aria-expanded"], "true");
pause.click();
await new Promise((resolve) => setImmediate(resolve));
assert.deepEqual(calls, ["pause"]);
assert.equal(pause.textContent, "继续播放壁纸");
focus.click();
await new Promise((resolve) => setImmediate(resolve));
assert.equal(focus.textContent, "退出专注模式");
openSettings.click();
assert.equal(panel.hidden, false);
const scale = panel.children.flatMap((element) => element.children)
  .find((element) => element.attributes["data-setting"] === "set-panel-scale");
assert.equal(scale.attributes["data-setting"], "set-panel-scale");
scale.value = "130";
scale.listeners.get("change")();
await new Promise((resolve) => setImmediate(resolve));
assert.equal(calls.at(-1).kind, "set-panel-scale");
assert.equal(calls.at(-1).value, 130);
assert.equal(anchor.children[0].attributes["data-studio-scale"], "130");
state = { ...state, availableActions: ["restore"] };
subscriber();
assert.equal(pause.disabled, true);
assert.equal(focus.disabled, true);
restore.click();
await new Promise((resolve) => setImmediate(resolve));
assert.ok(panel.children.some((child) => child.textContent === "操作未完成，请重试。"));
assert.equal(panel.hidden, false);
assert.equal(menu.hidden, true);
let stopped = false;
root.listeners.get("keydown")({ key: "Escape", stopPropagation() { stopped = true; } });
assert.equal(stopped, true);
assert.equal(panel.hidden, true);
assert.equal(document.activeElement, trigger);
api.destroy();
api.destroy();
assert.equal(anchor.children.length, 0);
assert.equal(document.listeners.has("pointerdown"), false);
assert.equal(unsubscribed, true);
console.log("Studio appearance behavior passed");
