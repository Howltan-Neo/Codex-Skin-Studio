import fs from "node:fs/promises";
import { builtInThemeCss, limitWallpaperTitle, normalizeWallpaperFraming, readThemeTransparency, themePreferencesPath } from "../assets/theme-preferences.mjs";
import { constants as fsConstants, watch } from "node:fs";
import { createHash } from "node:crypto";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { readImageMetadata } from "./image-metadata.mjs";
import { relayStudioScene } from "./studio-scene-relay.mjs";
import {
  applyStudioAction, beginVideoStage, disposeVideoStage, mountControls, prepareImage,
  finishStudioCovers, finishStudioWorkspace, readControlAction, readInstalledCodexUpdate, readStudioPreferences,
  requestStudioCovers, requestStudioWorkspace, requestStudioHint, studioDefaults, studioLooksDirectory,
  refreshWallpaperLook, studioLookTransition, studioWallpaperIdentity, updateControls, watchStudioWidgets,
} from "./studio-session.mjs";
import {
  normalizeThemeColor,
  normalizeThemeText,
} from "../assets/theme-package-validator.mjs";
import { decodeAndValidateSafeCss } from "../assets/safe-css-validator.mjs";
import {
  applyCompatOverridesToTemplate,
  compatProfileCachePath,
  COMPAT_PROFILE_PUBLIC_KEYS,
  COMPAT_PROFILE_URL,
  fetchCompatProfile,
} from "../assets/compat-profile-client.mjs";

const scriptPath = fileURLToPath(import.meta.url);
const here = path.dirname(scriptPath);
const root = path.resolve(here, "..");
const SELECTOR_CONTRACT = JSON.parse(await fs.readFile(
  path.join(root, "assets", "selectors.json"), "utf8",
));
if (SELECTOR_CONTRACT.schema !== "codex-dream-skin-selectors/1" ||
  !Array.isArray(SELECTOR_CONTRACT.selectors)) {
  throw new Error("assets/selectors.json has an unsupported schema");
}
const SELECTOR_MAP = new Map();
for (const entry of SELECTOR_CONTRACT.selectors) {
  if (!entry?.key || !entry.selector || SELECTOR_MAP.has(entry.key)) {
    throw new Error(`assets/selectors.json has an invalid selector key: ${entry?.key || "<missing>"}`);
  }
  SELECTOR_MAP.set(entry.key, entry.selector);
}
const selectorFor = (key) => {
  const selector = SELECTOR_MAP.get(key);
  if (!selector) throw new Error(`Selector contract is missing ${key}`);
  return selector;
};
const selectorLiteral = (key) => JSON.stringify(selectorFor(key));
const stableTestidLiteral = (testid) => {
  if (!SELECTOR_CONTRACT.stableTestids?.includes(testid)) {
    throw new Error(`Selector contract is missing stable testid ${testid}`);
  }
  return JSON.stringify(`[data-testid="${testid}"]`);
};
const SKIN_VERSION = "2.4.6";
// .github/workflows/ci.yml's version-consistency check greps this file for a
// literal `const SKIN_VERSION = "...";` line, so the export stays a separate
// statement rather than an inline `export const`.
export { SKIN_VERSION };
// --- Remote compat profile (dreamskin-compat-profile/1) ----------------------
// The signed profile fetch runs asynchronously and
// never blocks skinning; until it lands — and whenever it fails closed — the
// built-in contract from assets/selectors.json serves every session. A
// verified result only replaces selector strings of keys already present in
// SELECTOR_MAP (CDP probes stay in sync with the renderer contract) and is
// folded into the NEXT payload build; already-injected renderers are
// deliberately not retro-patched. The fetch starts from the main entry for
// payload-building modes only, so unit tests importing this module never touch
// the network and installer-facing --check-payload / --self-test runs stay
// deterministic and offline (run-tests.ps1 parses their combined output as
// JSON). DREAMSKIN_COMPAT_PROFILE=0 disables the fetch entirely.
const COMPAT_PROFILE_FETCH_MODES = new Set(["watch", "once", "verify"]);
let compatSelectorOverrides = null;
let compatProfileReady = Promise.resolve(false);
function startCompatProfileFetch() {
  if (process.env.DREAMSKIN_COMPAT_PROFILE === "0") return;
  compatProfileReady = fetchCompatProfile({
    url: COMPAT_PROFILE_URL,
    publicKeys: COMPAT_PROFILE_PUBLIC_KEYS,
    cachePath: compatProfileCachePath(),
    clientVersion: SKIN_VERSION,
    localContract: SELECTOR_MAP,
    onStatus: (reason) => console.error(`[dream-skin] compat profile not applied: ${reason}`),
  }).then((result) => {
    if (!result) return false;
    compatSelectorOverrides = result.overrides;
    for (const [key, selector] of Object.entries(result.overrides)) {
      SELECTOR_MAP.set(key, selector);
    }
    console.error(`[dream-skin] compat profile revision ${result.profile.revision} active ` +
      `(${Object.keys(result.overrides).length} selector overrides)`);
    return true;
  }).catch(() => false);
}
const MAX_ART_BYTES = 16 * 1024 * 1024;
const MAX_THEME_METADATA_BYTES = 1024 * 1024; // Read-DreamSkinThemeMetadata
const MAX_SAFE_CSS_BYTES = 256 * 1024;
const MAX_VIDEO_BYTES = 128 * 1024 * 1024;
const MAX_WORKSHOP_VIDEO_BYTES = 256 * 1024 * 1024;
const VIDEO_CHUNK_BYTES = 256 * 1024;
const STRONG_THEME_AUDIT_MS = 30000;
const MIN_RENDERER_VIEWPORT_WIDTH = 320;
const MIN_RENDERER_VIEWPORT_HEIGHT = 240;
const VISIBLE_WINDOW_STATES = new Set(["normal", "maximized", "fullscreen"]);
const LOOPBACK_HOSTS = new Set(["127.0.0.1", "localhost", "[::1]", "::1"]);
const BROWSER_ID_PATTERN = /^[A-Za-z0-9._-]{1,200}$/;
const WALLPAPER_ENGINE_CONTENT_SUFFIX = path.join("steamapps", "workshop", "content", "431960");
const OPERATION_UI_HOST_ID = "chatgpt-dream-skin-operation";
const OPERATION_UI_REGISTRY_KEY = "__CHATGPT_DREAM_SKIN_OPERATION_UI__";
const OPERATION_KINDS = new Set(["apply", "pause", "switch"]);
const OPERATION_UI_STATES = new Set(["success", "error", "cancelled"]);
// Remote desktop sessions composite through WARP (software D3D): a
// full-window video wallpaper there burns CPU in Chromium's "GPU" process
// and floods the remote stream. When the start script sets
// CODEX_DREAM_SKIN_POSTER=1 before spawning us, video themes degrade to a
// single captured poster frame in the renderer instead of continuous
// playback. Managed here as module state so tests can drive it directly.
let posterTransport = process.env.CODEX_DREAM_SKIN_POSTER === "1";
export function setPosterTransport(enabled) {
  posterTransport = enabled === true;
}
// In-renderer progress for pause and apply.
const OPERATION_UI_CSS = `
  :host {
    all: initial;
    position: fixed;
    top: var(--dream-skin-operation-top, 0px);
    left: var(--dream-skin-operation-left, 0px);
    width: var(--dream-skin-operation-width, 100vw);
    height: var(--dream-skin-operation-height, 100vh);
    z-index: 2147483647;
    pointer-events: none;
    opacity: 0;
    display: grid;
    place-items: center;
    transition: opacity 180ms cubic-bezier(0.16, 1, 0.3, 1);
    font-family: "Segoe UI Variable Text", "Segoe UI", "Microsoft YaHei UI", system-ui, sans-serif;
  }
  :host([data-visible="true"]) { opacity: 1; }
  .status {
    box-sizing: border-box;
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 12px;
    width: min(220px, calc(100% - 32px));
    min-height: 112px;
    padding: 18px 20px;
    border: 1px solid rgba(238, 239, 244, 0.16);
    border-radius: 8px;
    background: rgba(32, 33, 38, 0.94);
    color: #f3f3f6;
    box-shadow: 0 8px 24px rgba(12, 14, 19, 0.22);
    font-size: 13px;
    font-weight: 550;
    line-height: 1.35;
    text-align: center;
    transform: translateY(-4px) scale(0.98);
    transition: transform 180ms cubic-bezier(0.16, 1, 0.3, 1);
  }
  :host([data-visible="true"]) .status { transform: translateY(0) scale(1); }
  :host([data-tone="light"]) .status {
    border-color: #d9dbe3;
    background: rgba(248, 248, 251, 0.96);
    color: #25262c;
    box-shadow: 0 8px 24px rgba(31, 35, 48, 0.14);
  }
  .indicator {
    box-sizing: border-box;
    flex: 0 0 22px;
    width: 22px;
    height: 22px;
    color: #78a8f5;
  }
  :host([data-state="loading"]) .indicator {
    border: 2px solid currentColor;
    border-top-color: transparent;
    border-radius: 50%;
    animation: dream-skin-operation-spin 720ms linear infinite;
  }
  :host([data-state="success"]) .indicator,
  :host([data-state="error"]) .indicator,
  :host([data-state="cancelled"]) .indicator {
    display: grid;
    place-items: center;
    border-radius: 50%;
    font-size: 16px;
    font-weight: 750;
  }
  :host([data-state="success"]) .indicator { color: #53b77b; }
  :host([data-state="success"]) .indicator::before { content: "✓"; }
  :host([data-state="error"]) .indicator { color: #e26d7e; }
  :host([data-state="error"]) .indicator::before { content: "!"; }
  :host([data-state="cancelled"]) .indicator { color: #a5a7b0; }
  :host([data-state="cancelled"]) .indicator::before { content: "×"; }
  .message { min-width: 0; overflow-wrap: anywhere; }
  @keyframes dream-skin-operation-spin { to { transform: rotate(360deg); } }
  @media (prefers-reduced-motion: reduce) {
    :host, .status { transition: none; }
    :host([data-state="loading"]) .indicator {
      animation: none;
      border-top-color: currentColor;
      opacity: 0.65;
    }
  }
`;
let operationSequence = 0;

class CdpIdentityMismatchError extends Error {}

function parseArgs(argv) {
  const options = {
    port: 9335,
    mode: "watch",
    timeoutMs: 30000,
    screenshot: null,
    browserId: null,
    themeDir: path.join(root, "assets"),
    pauseFile: null,
    onlineCompatProfile: false,
    operationKind: null,
    operationUiState: null,
    operationMessage: null,
    operationToken: null,
  };
  for (let i = 0; i < argv.length; i += 1) {
    const arg = argv[i];
    if (arg === "--port") options.port = Number(argv[++i]);
    else if (arg === "--once") options.mode = "once";
    else if (arg === "--watch") options.mode = "watch";
    else if (arg === "--verify") options.mode = "verify";
    else if (arg === "--remove") options.mode = "remove";
    else if (arg === "--begin-operation") options.mode = "begin-operation";
    else if (arg === "--finish-operation") options.mode = "finish-operation";
    else if (arg === "--timeout-ms") options.timeoutMs = Number(argv[++i]);
    else if (arg === "--browser-id") options.browserId = argv[++i];
    else if (arg === "--theme-dir") options.themeDir = path.resolve(argv[++i]);
    else if (arg === "--pause-file") options.pauseFile = path.resolve(argv[++i]);
    else if (arg === "--online-compat-profile") options.onlineCompatProfile = true;
    else if (arg === "--screenshot") options.screenshot = path.resolve(argv[++i]);
    else if (arg === "--operation-kind") options.operationKind = argv[++i];
    else if (arg === "--operation-ui-state") options.operationUiState = argv[++i];
    else if (arg === "--operation-message") options.operationMessage = argv[++i];
    else if (arg === "--operation-token") options.operationToken = argv[++i];
    else if (arg === "--self-test") options.mode = "self-test";
    else if (arg === "--check-payload") options.mode = "check-payload";
    else throw new Error(`Unknown argument: ${arg}`);
  }
  if (!Number.isInteger(options.port) || options.port < 1024 || options.port > 65535) {
    throw new Error(`Invalid port: ${options.port}`);
  }
  if (!Number.isInteger(options.timeoutMs) || options.timeoutMs < 250 || options.timeoutMs > 120000) {
    throw new Error(`Invalid timeout: ${options.timeoutMs}`);
  }
  if (options.browserId !== null && !BROWSER_ID_PATTERN.test(options.browserId)) {
    throw new Error(`Invalid browser ID: ${options.browserId}`);
  }
  if (options.operationToken !== null && !/^\d{1,12}:\d{13}:\d{1,8}$/.test(options.operationToken)) {
    throw new Error("Invalid operation token");
  }
  if (options.mode === "begin-operation") {
    if (!OPERATION_KINDS.has(options.operationKind)) {
      throw new Error("Begin operation requires --operation-kind apply, pause, or switch");
    }
    if (!options.browserId) throw new Error("--browser-id is required in begin-operation mode");
  }
  if (options.mode === "finish-operation") {
    if (!OPERATION_UI_STATES.has(options.operationUiState)) {
      throw new Error("Finish operation requires --operation-ui-state success, error, or cancelled");
    }
    if (!options.operationToken) throw new Error("Finish operation requires --operation-token");
    if (typeof options.operationMessage !== "string" || options.operationMessage.length > 240
      || /[\r\n]/.test(options.operationMessage)) {
      throw new Error("Finish operation requires a single-line --operation-message up to 240 characters");
    }
    if (!options.browserId) throw new Error("--browser-id is required in finish-operation mode");
  }
  if (["watch", "once", "verify", "remove"].includes(options.mode) && !options.browserId) {
    throw new Error(`--browser-id is required in ${options.mode} mode`);
  }
  return options;
}

function validatedDebuggerUrl(target, port) {
  const url = new URL(target.webSocketDebuggerUrl);
  const pathIsValid = /^\/devtools\/(?:page|browser)\/[A-Za-z0-9._-]{1,200}$/.test(url.pathname);
  if (url.protocol !== "ws:" || !LOOPBACK_HOSTS.has(url.hostname) || Number(url.port) !== port ||
      url.username || url.password || url.search || url.hash || !pathIsValid) {
    throw new Error("Rejected a CDP WebSocket URL outside the allowed loopback endpoint shape");
  }
  return url.href;
}

function parseCdpMessage(data) {
  try {
    const message = JSON.parse(String(data));
    return message && typeof message === "object" ? message : null;
  } catch {
    return null;
  }
}

function browserIdFromVersion(version, port) {
  const url = validatedDebuggerUrl(version, port);
  const parsed = new URL(url);
  const match = parsed.pathname.match(/^\/devtools\/browser\/([A-Za-z0-9._-]{1,200})$/);
  if (!match || parsed.search || parsed.hash || !BROWSER_ID_PATTERN.test(match[1])) {
    throw new Error("Rejected an invalid CDP browser identity URL");
  }
  return match[1];
}

function isValidCdpPageTarget(item, port) {
  if (item?.type !== "page" || !item.url?.startsWith("app://") || typeof item.id !== "string" ||
      !BROWSER_ID_PATTERN.test(item.id) || !item.webSocketDebuggerUrl) return false;
  try {
    const debuggerUrl = new URL(validatedDebuggerUrl(item, port));
    return debuggerUrl.pathname === `/devtools/page/${item.id}`;
  } catch {
    return false;
  }
}

class CdpSession {
  constructor(target, port) {
    this.target = target;
    this.ws = new WebSocket(validatedDebuggerUrl(target, port));
    this.nextId = 1;
    this.pending = new Map();
    this.listeners = new Map();
    this.closed = false;
  }

  async open() {
    await new Promise((resolve, reject) => {
      const timeout = setTimeout(() => {
        try { this.ws.close(); } catch {}
        reject(new Error("CDP WebSocket open timed out"));
      }, 5000);
      this.ws.addEventListener("open", () => { clearTimeout(timeout); resolve(); }, { once: true });
      this.ws.addEventListener("error", () => { clearTimeout(timeout); reject(new Error("CDP WebSocket open failed")); }, { once: true });
    });
    this.ws.addEventListener("message", (event) => this.onMessage(event));
    this.ws.addEventListener("error", () => this.close());
    this.ws.addEventListener("close", () => {
      this.closed = true;
      for (const waiter of this.pending.values()) {
        clearTimeout(waiter.timeout);
        waiter.reject(new Error("CDP socket closed"));
      }
      this.pending.clear();
    });
    await this.send("Runtime.enable");
    await this.send("Page.enable");
    return this;
  }

  onMessage(event) {
    const message = parseCdpMessage(event.data);
    if (!message) {
      this.close();
      return;
    }
    if (message.id) {
      const waiter = this.pending.get(message.id);
      if (!waiter) return;
      clearTimeout(waiter.timeout);
      this.pending.delete(message.id);
      if (message.error) {
        // Keep the numeric CDP code on the rejection: classifyNativeWindowError
        // reads it directly instead of re-parsing the human-readable message,
        // which Codex builds are free to reword at any time.
        const error = new Error(`${message.error.message} (${message.error.code})`);
        error.cdpCode = message.error.code;
        waiter.reject(error);
      } else waiter.resolve(message.result);
      return;
    }
    for (const listener of this.listeners.get(message.method) ?? []) listener(message.params ?? {});
  }

  on(method, listener) {
    const listeners = this.listeners.get(method) ?? [];
    listeners.push(listener);
    this.listeners.set(method, listeners);
  }

  send(method, params = {}) {
    if (this.closed) return Promise.reject(new Error("CDP session is closed"));
    return new Promise((resolve, reject) => {
      const id = this.nextId++;
      const timeout = setTimeout(() => {
        this.pending.delete(id);
        reject(new Error(`CDP command timed out: ${method}`));
      }, 10000);
      this.pending.set(id, { resolve, reject, timeout });
      try {
        this.ws.send(JSON.stringify({ id, method, params }));
      } catch (error) {
        clearTimeout(timeout);
        this.pending.delete(id);
        reject(error);
      }
    });
  }

  async evaluate(expression) {
    const result = await this.send("Runtime.evaluate", {
      expression,
      awaitPromise: true,
      returnByValue: true,
      userGesture: false,
    });
    if (result.exceptionDetails) {
      const detail = result.exceptionDetails.exception?.description ?? result.exceptionDetails.text;
      throw new Error(`Renderer evaluation failed: ${detail}`);
    }
    return result.result?.value;
  }

  close() {
    for (const waiter of this.pending.values()) {
      clearTimeout(waiter.timeout);
      waiter.reject(new Error("CDP session closed"));
    }
    this.pending.clear();
    if (!this.closed) {
      try { this.ws.close(); } catch {}
    }
    this.closed = true;
  }
}

class BrowserIdentityAnchor {
  constructor(url) {
    this.ws = new WebSocket(url);
    this.closed = false;
    this.ws.addEventListener("close", () => { this.closed = true; });
    this.ws.addEventListener("error", () => {
      this.closed = true;
      try { this.ws.close(); } catch {}
    });
  }

  async open() {
    await new Promise((resolve, reject) => {
      const timeout = setTimeout(() => {
        this.close();
        reject(new Error("CDP browser identity WebSocket open timed out"));
      }, 5000);
      this.ws.addEventListener("open", () => { clearTimeout(timeout); resolve(); }, { once: true });
      this.ws.addEventListener("error", () => {
        clearTimeout(timeout);
        reject(new Error("CDP browser identity WebSocket open failed"));
      }, { once: true });
      this.ws.addEventListener("close", () => {
        clearTimeout(timeout);
        reject(new Error("CDP browser identity WebSocket closed during startup"));
      }, { once: true });
    });
    if (this.closed) throw new Error("CDP browser identity WebSocket is already closed");
    return this;
  }

  watchAppWindows(wake) {
    // Discovery only wakes the audited loop. Never attach using event data.
    // A window may be created as about:blank before navigating to app://.
    this.ws.addEventListener("message", event => {
      if (this.closed || typeof event.data !== "string" || event.data.length > 65536) return;
      const message = parseCdpMessage(event.data);
      if (message?.method !== "Target.targetCreated" && message?.method !== "Target.targetInfoChanged") return;
      const info = message.params?.targetInfo;
      if (info?.type === "page" && typeof info.url === "string" && info.url.startsWith("app://") &&
          typeof info.targetId === "string" && BROWSER_ID_PATTERN.test(info.targetId)) wake(info.targetId);
    });
    if (!this.closed) this.ws.send(JSON.stringify({ id: 1, method: "Target.setDiscoverTargets",
      params: { discover: true, filter: [{ type: "page" }] } }));
  }

  close() {
    if (!this.closed) {
      try { this.ws.close(); } catch {}
    }
    this.closed = true;
  }
}

async function fetchCdpJson(port, resource) {
  const controller = new AbortController();
  const timeout = setTimeout(() => controller.abort(), 2000);
  try {
    const response = await fetch(`http://127.0.0.1:${port}${resource}`, {
      redirect: "error",
      signal: controller.signal,
    });
    if (!response.ok) throw new Error(`HTTP ${response.status}`);
    return await response.json();
  } finally {
    clearTimeout(timeout);
  }
}

async function listAppTargets(port, expectedBrowserId = null) {
  const targets = await fetchCdpJson(port, "/json/list");
  if (!Array.isArray(targets)) throw new Error("CDP target list is not an array");
  if (expectedBrowserId) {
    const version = await fetchCdpJson(port, "/json/version");
    const actualBrowserId = browserIdFromVersion(version, port);
    if (actualBrowserId !== expectedBrowserId) {
      throw new CdpIdentityMismatchError(
        `CDP browser identity changed from ${expectedBrowserId} to ${actualBrowserId}`,
      );
    }
  }
  return targets.filter((item) => isValidCdpPageTarget(item, port));
}

async function connectBrowserIdentityAnchor(port, expectedBrowserId) {
  const version = await fetchCdpJson(port, "/json/version");
  const actualBrowserId = browserIdFromVersion(version, port);
  if (actualBrowserId !== expectedBrowserId) {
    throw new CdpIdentityMismatchError(
      `CDP browser identity changed from ${expectedBrowserId} to ${actualBrowserId}`,
    );
  }
  return new BrowserIdentityAnchor(validatedDebuggerUrl(version, port)).open();
}

const THEME_CHOICES = {
  // "none" keeps the PowerShell side entirely away from Codex config.toml:
  // no appearanceTheme pin, no managed light-code/chrome keys, no transaction.
  // It renders like "auto" (the shell follows Codex/OS natively).
  appearance: new Set(["auto", "light", "dark", "none"]),
  ui: new Set(["wallpaper-only", "full"]),
  safeArea: new Set(["auto", "left", "right", "center", "none"]),
  taskMode: new Set(["auto", "ambient", "banner", "full", "off"]),
};

function normalizedUnit(value, name) {
  if (value === null || value === undefined || value === "") return null;
  const number = Number(value);
  if (!Number.isFinite(number) || number < 0 || number > 1) {
    throw new Error(`${name} must be null or a number between 0 and 1`);
  }
  return number;
}

function normalizedChoice(value, name, choices, fallback) {
  if (value === null || value === undefined || value === "") return fallback;
  if (!choices.has(value)) throw new Error(`${name} has an unsupported value: ${value}`);
  return value;
}

function normalizedText(value, name, fallback, maxLength = 120) {
  if (value === null || value === undefined || value === "") return fallback;
  if (typeof value !== "string" || value.length > maxLength || /[\u0000-\u001f]/.test(value)) {
    throw new Error(`${name} must be a short single-line string`);
  }
  return value;
}

function normalizedLoopbackStreamUrl(value) {
  if (value === null || value === undefined || value === "") return null;
  const text = normalizedText(value, "media.streamUrl", null, 400);
  let parsed;
  try {
    parsed = new URL(text);
  } catch {
    throw new Error("media.streamUrl must be an absolute URL");
  }
  const safePath = /^\/[A-Za-z0-9_-]{16,128}\/stream\.mp4$/.test(parsed.pathname);
  if (parsed.protocol !== "http:" || !LOOPBACK_HOSTS.has(parsed.hostname) || !parsed.port ||
      parsed.username || parsed.password || parsed.search || parsed.hash || !safePath) {
    throw new Error("media.streamUrl must be a tokenized loopback HTTP MP4 endpoint");
  }
  return parsed.href;
}

function isPathInside(rootPath, candidatePath) {
  const relative = path.relative(rootPath, candidatePath);
  return Boolean(relative) && !relative.startsWith(`..${path.sep}`) && relative !== ".." &&
    !path.isAbsolute(relative);
}

function normalizeRelativeMediaPath(value, name) {
  const relativePath = normalizedText(value, name, null, 240);
  if (!relativePath || path.isAbsolute(relativePath)) {
    throw new Error(`${name} must be a relative path`);
  }
  const normalized = path.normalize(relativePath);
  if (!isPathInside(".", normalized)) {
    throw new Error(`${name} must remain inside the Wallpaper Engine item directory`);
  }
  return normalized;
}

function normalizeWallpaperEngineReference(rawMedia) {
  if (rawMedia.source === null || rawMedia.source === undefined || rawMedia.source === "") {
    return null;
  }
  if (rawMedia.source !== "wallpaper-engine-local") {
    throw new Error("media.source has an unsupported value");
  }
  const workshopId = normalizedText(rawMedia.workshopId, "media.workshopId", null, 20);
  if (!workshopId || !/^\d{1,20}$/.test(workshopId)) {
    throw new Error("media.workshopId must be a numeric Workshop item ID");
  }
  const workshopRoot = normalizedText(rawMedia.workshopRoot, "media.workshopRoot", null, 1024);
  if (!workshopRoot || !path.isAbsolute(workshopRoot)) {
    throw new Error("media.workshopRoot must be an absolute Steam Workshop content path");
  }
  const normalizedRoot = path.normalize(workshopRoot).replace(/[\\/]+$/, "");
  if (!normalizedRoot.toLowerCase().endsWith(WALLPAPER_ENGINE_CONTENT_SUFFIX.toLowerCase())) {
    throw new Error("media.workshopRoot is not the Wallpaper Engine Workshop content directory");
  }
  return {
    workshopId,
    workshopRoot: normalizedRoot,
    relativePath: normalizeRelativeMediaPath(rawMedia.relativePath, "media.relativePath"),
  };
}

async function resolveWallpaperEngineMedia(reference) {
  const realWorkshopRoot = await fs.realpath(reference.workshopRoot);
  const workshopDirectory = path.resolve(reference.workshopRoot, reference.workshopId);
  if (!isPathInside(reference.workshopRoot, workshopDirectory)) {
    throw new Error("Wallpaper Engine Workshop item directory escaped its content root");
  }
  const realWorkshopDirectory = await fs.realpath(workshopDirectory);
  if (!isPathInside(realWorkshopRoot, realWorkshopDirectory)) {
    throw new Error("Wallpaper Engine Workshop item directory escaped through a link or junction");
  }
  const mediaPath = path.resolve(workshopDirectory, reference.relativePath);
  if (!isPathInside(workshopDirectory, mediaPath)) {
    throw new Error("Wallpaper Engine media escaped its item directory");
  }
  const realMediaPath = await fs.realpath(mediaPath);
  if (!isPathInside(realWorkshopDirectory, realMediaPath)) {
    throw new Error("Wallpaper Engine media escaped through a link or junction");
  }
  return realMediaPath;
}

async function resolvePerformanceProxy(rawMedia, themeDir) {
  if (rawMedia.proxy === null || rawMedia.proxy === undefined || rawMedia.proxy === "") return null;
  const relativePath = normalizeRelativeMediaPath(rawMedia.proxy, "media.proxy");
  const parts = relativePath.split(/[\\/]+/);
  if (parts.length !== 2 || parts[0].toLowerCase() !== "media-cache") {
    throw new Error("media.proxy must be a file directly inside media-cache");
  }
  const directoryName = path.basename(themeDir).toLowerCase();
  const parent = path.dirname(themeDir);
  const stateRoot = directoryName === "active-theme" ? parent
    : path.basename(parent).toLowerCase() === "themes" ? path.dirname(parent)
    : null;
  if (!stateRoot) throw new Error("media.proxy requires a managed theme directory");
  const cacheRoot = path.resolve(stateRoot, "media-cache");
  const proxyPath = path.resolve(stateRoot, relativePath);
  if (!isPathInside(cacheRoot, proxyPath)) {
    throw new Error("media.proxy escaped media-cache");
  }
  const [realCacheRoot, realProxyPath] = await Promise.all([
    fs.realpath(cacheRoot),
    fs.realpath(proxyPath),
  ]);
  if (!isPathInside(realCacheRoot, realProxyPath)) {
    throw new Error("media.proxy escaped media-cache through a link or junction");
  }
  if (!new Set([".mp4", ".webm"]).has(path.extname(realProxyPath).toLowerCase())) {
    throw new Error("media.proxy must be an MP4 or WebM video");
  }
  return realProxyPath;
}

async function readVideoSignature(videoPath, extension) {
  const handle = await fs.open(videoPath, "r");
  try {
    const buffer = Buffer.alloc(64);
    const { bytesRead } = await handle.read(buffer, 0, buffer.length, 0);
    const header = buffer.subarray(0, bytesRead);
    if (extension === ".mp4" && header.length >= 12 && header.toString("ascii", 4, 8) === "ftyp") {
      return "video/mp4";
    }
    if (extension === ".webm" && header.length >= 4 &&
        header[0] === 0x1a && header[1] === 0x45 && header[2] === 0xdf && header[3] === 0xa3) {
      return "video/webm";
    }
  throw new Error(`Video container signature does not match ${extension}`);
  } finally {
    await handle.close();
  }
}

function sameFileStat(left, right) {
  return left.isFile() && right.isFile()
    && left.dev === right.dev
    && left.ino === right.ino
    && left.size === right.size
    && left.mtimeMs === right.mtimeMs
    && left.ctimeMs === right.ctimeMs;
}

function isContainedRelativePath(relativePath) {
  return relativePath !== ""
    && !path.isAbsolute(relativePath)
    && relativePath !== ".."
    && !relativePath.startsWith(`..${path.sep}`);
}

async function loadSafeCss(themeRoot) {
  const cssPath = path.join(themeRoot, "theme.css");
  let handle;
  try {
    handle = await fs.open(cssPath, fsConstants.O_RDONLY | (fsConstants.O_NOFOLLOW ?? 0));
  } catch (error) {
    if (error.code === "ENOENT") return null;
    if (error.code === "ELOOP") throw new Error("Theme Safe CSS must not be a symbolic link");
    throw error;
  }
  try {
    const before = await handle.stat();
    if (!before.isFile() || before.size < 1 || before.size > MAX_SAFE_CSS_BYTES) {
      throw new Error(`Theme Safe CSS must be a non-empty file no larger than ${MAX_SAFE_CSS_BYTES} bytes`);
    }
    const bytes = await handle.readFile();
    const after = await handle.stat();
    if (!sameFileStat(before, after) || bytes.length !== after.size) {
      throw new Error("Theme Safe CSS changed while being loaded");
    }
    const { source, runtimeSource, validation } = decodeAndValidateSafeCss(bytes);
    return { path: cssPath, runtimeSource, source, stat: after, validation };
  } finally {
    await handle.close();
  }
}

export async function loadTheme(themeDir, preferenceOptions = {}) {
  const realThemeDir = await fs.realpath(themeDir);
  const themePath = path.join(realThemeDir, "theme.json");
  if ((await fs.stat(themePath)).size > MAX_THEME_METADATA_BYTES) throw new Error("Theme metadata exceeds 1 MiB");
  const themeText = await fs.readFile(themePath, "utf8");
  if (Buffer.byteLength(themeText) > MAX_THEME_METADATA_BYTES) throw new Error("Theme metadata exceeds 1 MiB");
  const raw = JSON.parse(themeText);
  if (!raw || typeof raw !== "object" || Array.isArray(raw)) {
    throw new Error("Theme root must be an object");
  }
  if (raw.schemaVersion !== 1) {
    throw new Error("Theme must use schemaVersion 1");
  }
  const image = normalizedText(raw.image, "image", null, 240);
  if (!image || path.isAbsolute(image)) throw new Error("Theme image must be a relative path");
  const imagePath = path.resolve(realThemeDir, image);
  const relativeImage = path.relative(realThemeDir, imagePath);
  if (!isContainedRelativePath(relativeImage)) {
    throw new Error("Theme image must remain inside the selected theme directory");
  }
  const rawMedia = raw.media && typeof raw.media === "object" && !Array.isArray(raw.media)
    ? raw.media : {};
  const streamUrl = normalizedLoopbackStreamUrl(rawMedia.streamUrl);
  const sceneStream = rawMedia.type === "scene";
  if (sceneStream !== Boolean(streamUrl)) {
    throw new Error("media.type scene and media.streamUrl must be used together");
  }
  if (sceneStream && (typeof rawMedia.codec !== "string" ||
      !/^avc1\.[0-9a-f]{6}$/.test(rawMedia.codec))) {
    throw new Error(
      "Scene streams require media.codec avc1.XXYYZZ as measured from the stream's avcC box",
    );
  }
  const wallpaperEngineReference = normalizeWallpaperEngineReference(rawMedia);
  const mediaFile = normalizedText(raw.image, "image", null, 240);
  if (!mediaFile || path.isAbsolute(mediaFile)) throw new Error("Theme media must be a relative path");
  const imageExtensions = new Set([".png", ".jpg", ".jpeg", ".webp", ".gif"]);
  const videoExtensions = new Set([".mp4", ".webm"]);
  const expectedRelativePath = wallpaperEngineReference?.relativePath;
  if (expectedRelativePath && path.normalize(mediaFile) !== expectedRelativePath) {
    throw new Error("Theme image must match media.relativePath for Wallpaper Engine media");
  }
  let sourceMediaPath;
  let originalWorkshopMedia = false;
  if (wallpaperEngineReference) {
    try {
      sourceMediaPath = await resolveWallpaperEngineMedia(wallpaperEngineReference);
      originalWorkshopMedia = true;
    } catch (error) {
      // The Steam Workshop item can disappear after the theme was captured
      // (Steam uninstalled or the subscription removed). Fall back to the
      // managed media inside the theme directory; every containment check
      // below still applies to the fallback path.
      sourceMediaPath = path.resolve(realThemeDir, mediaFile);
      if (!isPathInside(realThemeDir, sourceMediaPath) || !await fileExists(sourceMediaPath)) {
        throw error;
      }
    }
  } else {
    sourceMediaPath = path.resolve(realThemeDir, mediaFile);
  }
  if (!wallpaperEngineReference && !isPathInside(realThemeDir, sourceMediaPath)) {
    throw new Error("Theme media must remain inside the selected theme directory");
  }
  const sourceExtension = path.extname(sourceMediaPath).toLowerCase();
  if (!imageExtensions.has(sourceExtension) && !videoExtensions.has(sourceExtension)) {
    throw new Error(`Unsupported theme media format: ${sourceExtension || "missing"}`);
  }
  if (wallpaperEngineReference && sceneStream) {
    throw new Error("Scene stream previews must be copied into the managed theme directory");
  }
  if (wallpaperEngineReference && !videoExtensions.has(sourceExtension)) {
    throw new Error("Wallpaper Engine direct references only support MP4 or WebM video media");
  }
  const realMediaPath = wallpaperEngineReference
    ? await resolvePerformanceProxy(rawMedia, realThemeDir) || sourceMediaPath
    : await fs.realpath(sourceMediaPath);
  const extension = path.extname(realMediaPath).toLowerCase();
  const videoByteLimit = originalWorkshopMedia && realMediaPath === sourceMediaPath
    ? MAX_WORKSHOP_VIDEO_BYTES : MAX_VIDEO_BYTES;
  if (!wallpaperEngineReference && !isPathInside(realThemeDir, realMediaPath)) {
    throw new Error("Theme media cannot escape through a link or junction");
  }
  const sourceMediaType = videoExtensions.has(extension) ? "video" : "image";
  const inferredMediaType = sourceMediaType;
  const requestedMediaType = normalizedChoice(
    rawMedia.type,
    "media.type",
    new Set(["image", "video", "scene"]),
    sourceMediaType,
  );
  if ((!sceneStream && requestedMediaType !== sourceMediaType) ||
      (sceneStream && sourceMediaType !== "image")) {
    throw new Error(`Theme media type ${requestedMediaType} does not match ${extension}`);
  }
  const playbackRate = rawMedia.playbackRate === null || rawMedia.playbackRate === undefined
    ? 1 : Number(rawMedia.playbackRate);
  if (!Number.isFinite(playbackRate) || playbackRate < 0.25 || playbackRate > 2) {
    throw new Error("media.playbackRate must be between 0.25 and 2");
  }
  const opacity = rawMedia.opacity === null || rawMedia.opacity === undefined
    ? 1 : Number(rawMedia.opacity);
  if (!Number.isFinite(opacity) || opacity < 0 || opacity > 1) {
    throw new Error("media.opacity must be between 0 and 1");
  }
  const art = raw.art && typeof raw.art === "object" && !Array.isArray(raw.art) ? raw.art : {};
  const palette = raw.palette && typeof raw.palette === "object" && !Array.isArray(raw.palette)
    ? { ...raw.palette } : {};
  const legacyColors = raw.colors && typeof raw.colors === "object" && !Array.isArray(raw.colors)
    ? raw.colors : {};
  if (palette.accent === undefined && legacyColors.accent !== undefined) {
    // Theme v1 packs may name this field `colors`; normalize it to `palette`.
    palette.accent = legacyColors.accent;
  } else if (typeof palette.accent === "string" && typeof legacyColors.accent === "string"
    && palette.accent.trim() !== legacyColors.accent.trim()) {
    throw new Error("Theme palette.accent conflicts with colors.accent");
  }
  const rawColors = raw.colors && typeof raw.colors === "object" && !Array.isArray(raw.colors)
    ? raw.colors : null;
  const colorKeys = [
    "background", "panel", "panelAlt", "accent", "accentAlt", "secondary",
    "highlight", "text", "muted", "line",
  ];
  const colors = {
    background: normalizeThemeColor(rawColors?.background, "#071116"),
    panel: normalizeThemeColor(rawColors?.panel, "#0b1a20"),
    panelAlt: normalizeThemeColor(rawColors?.panelAlt, "#10272c"),
    accent: normalizeThemeColor(rawColors?.accent, "#7cff46"),
    accentAlt: normalizeThemeColor(rawColors?.accentAlt, "#b8ff3d"),
    secondary: normalizeThemeColor(rawColors?.secondary, "#36d7e8"),
    highlight: normalizeThemeColor(rawColors?.highlight, "#642a8c"),
    text: normalizeThemeColor(rawColors?.text, "#e9fff1"),
    muted: normalizeThemeColor(rawColors?.muted, "#9ebdb3"),
    line: normalizeThemeColor(rawColors?.line, "rgba(124, 255, 70, .28)"),
  };
  let themeAccent = null;
  if (typeof palette.accent === "string" && palette.accent.trim()) {
    themeAccent = palette.accent.trim();
    if (!/^(?:#[\da-f]{3,8}|(?:rgb|hsl|oklch|oklab)\([^;{}]{1,96}\))$/i.test(themeAccent)) {
      throw new Error("palette.accent is not a supported CSS color");
    }
  }
  const theme = {
    schemaVersion: 1,
    id: normalizeThemeText(raw.id, "custom", 80, "id", themePath),
    // Old installations could already have saved a longer Workshop title.
    // Validate the entire string before shortening only its display value.
    name: limitWallpaperTitle(normalizeThemeText(raw.name, "Codex Dream Skin", MAX_THEME_METADATA_BYTES, "name", themePath)),
    brandSubtitle: normalizeThemeText(raw.brandSubtitle, "CODEX DREAM SKIN", 120, "brandSubtitle", themePath),
    tagline: normalizeThemeText(raw.tagline, "Make something wonderful.", 120, "tagline", themePath),
    projectPrefix: normalizeThemeText(raw.projectPrefix, "选择项目 · ", 120, "projectPrefix", themePath),
    projectLabel: normalizeThemeText(raw.projectLabel, "◉  选择项目", 120, "projectLabel", themePath),
    statusText: normalizeThemeText(raw.statusText, "DREAM SKIN ONLINE", 120, "statusText", themePath),
    quote: normalizeThemeText(raw.quote, "MAKE SOMETHING WONDERFUL", 120, "quote", themePath),
    image: mediaFile,
    appearance: normalizedChoice(raw.appearance, "appearance", THEME_CHOICES.appearance, "none"),
    ui: normalizedChoice(raw.ui, "ui", THEME_CHOICES.ui, "wallpaper-only"),
    wallpaperFraming: normalizeWallpaperFraming(raw.wallpaperFraming),
    art: {
      focusX: normalizedUnit(art.focusX, "art.focusX"),
      focusY: normalizedUnit(art.focusY, "art.focusY"),
      safeArea: normalizedChoice(art.safeArea, "art.safeArea", THEME_CHOICES.safeArea, "auto"),
      taskMode: normalizedChoice(art.taskMode, "art.taskMode", THEME_CHOICES.taskMode, "auto"),
    },
    ...(themeAccent ? { palette: { accent: themeAccent } } : {}),
    media: {
      type: inferredMediaType,
      playbackRate,
      opacity,
    },
    colorMode: rawColors ? "explicit" : "auto",
    explicitColorKeys: rawColors ? colorKeys.filter((key) => Object.hasOwn(rawColors, key)) : [],
    colors,
  };
  if (sceneStream) theme.media.fallback = "scene-preview";
  if (wallpaperEngineReference) {
    theme.media.source = "wallpaper-engine-local";
  }
  const userTransparency = await readThemeTransparency(theme.id, { preferencesPath: themePreferencesPath("win32"), ...preferenceOptions });
  if (userTransparency !== undefined) theme.userTransparency = userTransparency;
  const [themeStat, mediaStat, safeCss] = await Promise.all([
    fs.stat(themePath),
    fs.stat(realMediaPath),
    loadSafeCss(realThemeDir),
  ]);
  if (!mediaStat.isFile()) throw new Error("Theme media is not a file");
  if (mediaStat.size < 1) throw new Error("Theme media cannot be empty");
  const fingerprintHash = createHash("sha256").update(themeText, "utf8").update("\0");
  let mediaBytes = null;
  let mediaMime = null;
  let artMime = null;
  if (sourceMediaType === "image") {
    if (mediaStat.size > MAX_ART_BYTES) {
      throw new Error(`Theme image exceeds the ${MAX_ART_BYTES / 1024 / 1024} MB limit`);
    }
    mediaBytes = await fs.readFile(realMediaPath);
    if (mediaBytes.length < 1 || mediaBytes.length > MAX_ART_BYTES) {
      throw new Error(`Theme image must be between 1 byte and ${MAX_ART_BYTES / 1024 / 1024} MB`);
    }
    const artMetadata = readImageMetadata(mediaBytes, extension);
    if (!artMetadata) {
      throw new Error("Theme image metadata is invalid or exceeds the 16384px / 50MP safety limit");
    }
    theme.artMetadata = artMetadata;
    artMime = extension === ".jpg" || extension === ".jpeg" ? "image/jpeg"
      : extension === ".webp" ? "image/webp" : extension === ".gif" ? "image/gif" : "image/png";
    mediaMime = artMime;
    fingerprintHash.update(mediaBytes);
  } else {
    if (mediaStat.size > videoByteLimit) {
      throw new Error(`Theme video exceeds the ${videoByteLimit / 1024 / 1024} MiB limit`);
    }
    mediaMime = await readVideoSignature(realMediaPath, extension);
    theme.artMetadata = { ratio: 16 / 9 };
    fingerprintHash
      .update(String(mediaStat.size))
      .update("\0")
      .update(String(mediaStat.mtimeMs));
  }
  theme.media.mime = mediaMime;
  theme.media.size = mediaStat.size;
  fingerprintHash
    .update(JSON.stringify({ userTransparency: theme.userTransparency }))
    .update("\0")
    .update(safeCss?.source ?? "");
  const fingerprint = fingerprintHash.digest("hex");
  return {
    theme,
    wallpaperIdentity: studioWallpaperIdentity(raw),
    themePath,
    imagePath: realMediaPath,
    mediaPath: realMediaPath,
    imageBytes: sourceMediaType === "image" ? mediaBytes : null,
    safeCss: safeCss?.source ?? "",
    safeCssRuntime: safeCss?.runtimeSource ?? "",
    safeCssPath: safeCss?.path ?? null,
    safeCssStatus: safeCss ? "validated" : "none",
    mediaBytes,
    artMime,
    mediaMime,
    mediaSize: mediaStat.size,
    videoByteLimit,
    mediaType: inferredMediaType,
    mediaRevision: mediaBytes ? createHash("sha256").update(mediaBytes).digest("hex")
      : `${mediaStat.size}:${mediaStat.mtimeMs}`,
    fingerprint,
    sourceStamp: `${themeStat.size}:${themeStat.mtimeMs}:${mediaStat.size}:${mediaStat.mtimeMs}:` +
      (safeCss ? `${safeCss.stat.size}:${safeCss.stat.mtimeMs}` : "none"),
  };
}

export async function loadPayload(themeDir = path.join(root, "assets"), candidateTheme = null) {
  const loadedTheme = candidateTheme ?? await loadTheme(themeDir);
  const [styles, template] = await Promise.all([
    fs.readFile(path.join(root, "assets", "dream-skin.css"), "utf8"),
    fs.readFile(path.join(root, "assets", "renderer-inject.js"), "utf8"),
  ]);
  const css = builtInThemeCss(styles, loadedTheme.theme.ui);
  const combinedCss = loadedTheme.safeCssRuntime
    ? `${css}\n${loadedTheme.safeCssRuntime}\n` : css;
  // Static image themes ship their wallpaper as the CSS art layer. Scene
  // stream themes must NOT: the staged poster can be a placeholder (it has
  // shipped as the bundled reference portrait), and painting it on the body
  // replaces Codex's own loading page with an unrelated picture until the
  // video layer attaches. Streams carry the wallpaper through
  // #codex-dream-skin-media; runtime poster transport still swaps in a real
  // captured frame if the video element is ever reclaimed.
  const isImageArt = loadedTheme.mediaType === "image" && Boolean(loadedTheme.imageBytes);
  const mime = loadedTheme.artMime ?? "image/png";
  if (isImageArt && (!["image/png", "image/jpeg", "image/gif", "image/webp"].includes(mime) ||
      !Buffer.isBuffer(loadedTheme.imageBytes) || loadedTheme.imageBytes.length < 1 ||
      loadedTheme.imageBytes.length > MAX_ART_BYTES)) {
    throw new Error("Invalid wallpaper image");
  }
  const styleRevision = createHash("sha256").update(combinedCss).digest("hex").slice(0, 20);
  // Stable for both image and video themes; loadTheme already folds media bytes
  // (or size+mtime for video) plus Safe CSS into the fingerprint.
  loadedTheme.theme.artKey = loadedTheme.fingerprint.slice(0, 20);
  if (posterTransport) {
    loadedTheme.theme.media = { ...(loadedTheme.theme.media || {}), transport: "poster" };
  }
  const revision = createHash("sha256")
    .update(SKIN_VERSION)
    .update(combinedCss)
    .update(template)
    .update(JSON.stringify(loadedTheme.theme))
    .digest("hex")
    .slice(0, 20);
  // Every replacement uses a function so String.prototype.replace never
  // interprets $$, $&, $` or $' inside the substituted JSON. Theme text is
  // user-controlled (theme.json legitimately allows "$"), and a literal-string
  // replacement would splice the template source back into the payload -- a
  // stray "$`" produced a SyntaxError, while "$&"/"$$" silently corrupted the
  // theme name. Verified compat-profile overrides (if any landed before this
  // build) are folded in first via the same function-replacement discipline.
  const renderer = applyCompatOverridesToTemplate(template, compatSelectorOverrides);
  const source = renderer
    .replace("__DREAM_SKIN_CSS_JSON__", () => JSON.stringify(combinedCss))
    .replace("__DREAM_SKIN_THEME_JSON__", () => JSON.stringify(loadedTheme.theme))
    .replace("__DREAM_SKIN_VERSION_JSON__", () => JSON.stringify(SKIN_VERSION))
    .replace("__DREAM_SKIN_STYLE_REVISION_JSON__", () => JSON.stringify(styleRevision))
    .replace("__DREAM_SKIN_PAYLOAD_REVISION_JSON__", () => JSON.stringify(revision));
  // Validate the exact program with an empty string in the fixed art slot.
  // V8 can retain compiled source for several generations. Compiling the
  // wallpaper bytes here would keep old multi-megabyte images in that cache.
  const parts = source.split("__DREAM_SKIN_ART_JSON__");
  if (parts.length !== 2) throw new Error("Payload art placeholder is missing or duplicated");
  const [head, tail] = parts;
  const payload = head + '""' + tail;
  // Defence in depth for every caller, not just --check-payload: a template
  // splice leaves an unreplaced placeholder token behind and usually breaks the
  // syntax outright, so refuse to hand a corrupted script to the renderer.
  if (/__DREAM_SKIN_[A-Z0-9_]+_JSON__/.test(payload)) {
    throw new Error("Payload placeholders were not fully replaced");
  }
  try {
    // Compile-only: this parses the payload and discards the result. It never
    // runs the renderer script here.
    new Function(payload);
  } catch (error) {
    throw new Error(`Payload failed to parse as JavaScript: ${error.message}`);
  }
  const { imageBytes: _imageBytes, mediaBytes: _mediaBytes, ...themeState } = loadedTheme;
  // A live swap must never carry over a different template, compatibility
  // profile, stylesheet or stream transport. Reload those through the full path.
  if (loadedTheme.theme.ui === "wallpaper-only" && !loadedTheme.safeCss && !loadedTheme.safeCssRuntime &&
      !loadedTheme.theme.media?.streamUrl && !posterTransport && loadedTheme.theme.media?.transport !== "poster") {
    themeState.studioRenderer = createHash("sha256").update(SKIN_VERSION).update(combinedCss).update(renderer).digest("hex");
  }
  if (!isImageArt) {
    const result = { ...themeState, payload, revision, artDataUrl: "" };
    if (loadedTheme.mediaType === "video") videoStarts.set(result, { head, tail });
    return result;
  }
  const artDataUrl = `data:${mime};base64,${Buffer.prototype.toString.call(loadedTheme.imageBytes, "base64")}`;
  return imagePayload(themeState, revision, head, tail, artDataUrl);
}

// A new window can paint a frame from the very same video while it receives
// its own blob. Never use a theme's unrelated cover or save frames on disk.
const videoStarts = new WeakMap();
export function startupPayload(payload) {
  return videoStarts.get(payload)?.preview ?? payload.payload;
}

async function rememberVideoFrame(session, payload) {
  const start = videoStarts.get(payload);
  if (!start || start.preview) return;
  const frame = await session.evaluate(`(() => {
    const state = window.__CODEX_DREAM_SKIN_STATE__;
    const video = document.getElementById("codex-dream-skin-media");
    if (state?.revision !== ${JSON.stringify(payload.revision)} || !state.mediaUrl ||
        video?.currentSrc !== state.mediaUrl || video.readyState < 2 || !video.videoWidth || !video.videoHeight) return null;
    const canvas = document.createElement("canvas");
    const scale = Math.min(1, 1280 / Math.max(video.videoWidth, video.videoHeight));
    canvas.width = Math.max(1, Math.round(video.videoWidth * scale));
    canvas.height = Math.max(1, Math.round(video.videoHeight * scale));
    canvas.getContext("2d").drawImage(video, 0, 0, canvas.width, canvas.height);
    const data = canvas.toDataURL("image/jpeg", .82);
    return data.length <= 512 * 1024 ? data : null;
  })()`);
  if (typeof frame !== "string" || frame.length > 512 * 1024 ||
      !/^data:image\/jpeg;base64,[A-Za-z0-9+/]+={0,2}$/.test(frame)) return;
  const { width, height } = readImageMetadata(Buffer.from(frame.split(",")[1], "base64"), ".jpg");
  if (width <= 1280 && height <= 1280) start.preview = start.head + JSON.stringify(frame) + start.tail;
}

// Keep one image string and no closure over loadTheme's input buffers.
// A fixed MIME and Buffer's base64 alphabet contain no JSON escapes.
// The complete source is only materialized by a transport that needs it.
function imagePayload(themeState, revision, head, tail, artDataUrl) {
  const prefix = head + '"';
  const suffix = '"' + tail;
  return {
    ...themeState, revision, artDataUrl,
    get payload() { return prefix + artDataUrl + suffix; },
  };
}

export function isOpacityOnlyThemeChange(previous, next) {
  if (!previous || !next ||
      previous.mediaPath !== next.mediaPath ||
      previous.mediaType !== next.mediaType ||
      previous.mediaMime !== next.mediaMime ||
      previous.mediaSize !== next.mediaSize) return false;
  const withoutOpacity = (theme) => {
    const comparable = structuredClone(theme);
    if (comparable.media) delete comparable.media.opacity;
    return comparable;
  };
  return JSON.stringify(withoutOpacity(previous.theme)) === JSON.stringify(withoutOpacity(next.theme)) &&
    previous.theme?.media?.opacity !== next.theme?.media?.opacity;
}

export function isWallpaperPresentationChange(previous, next) {
  if (!previous || !next || previous.mediaPath !== next.mediaPath ||
      previous.mediaRevision !== next.mediaRevision || previous.safeCss !== next.safeCss) return false;
  const comparable = ({ artKey, media, wallpaperFraming, userTransparency, ...theme }) => {
    const { opacity, ...mediaSource } = media;
    return JSON.stringify({ ...theme, media: mediaSource });
  };
  return comparable(previous.theme) === comparable(next.theme);
}

async function fileExists(filePath) {
  if (!filePath) return false;
  try {
    return (await fs.stat(filePath)).isFile();
  } catch (error) {
    if (error?.code === "ENOENT") return false;
    throw error;
  }
}

async function readThemeSourceStamp(loadedTheme) {
  const [themeStat, imageStat, cssStat] = await Promise.all([
    fs.stat(loadedTheme.themePath),
    fs.stat(loadedTheme.mediaPath ?? loadedTheme.imagePath),
    fs.stat(path.join(path.dirname(loadedTheme.themePath), "theme.css")).catch((error) => {
      if (error.code === "ENOENT") return null;
      throw error;
    }),
  ]);
  return `${themeStat.size}:${themeStat.mtimeMs}:${imageStat.size}:${imageStat.mtimeMs}:` +
    (cssStat ? `${cssStat.size}:${cssStat.mtimeMs}` : "none");
}

async function probeSession(session) {
  return session.evaluate(`(() => {
    const initialRoute = new URLSearchParams(String(location.search || ''))
      .get('initialRoute') || '';
    const pathname = String(location.pathname || '');
    const excludedPetSurface = location.protocol === 'app:' && (
      pathname.endsWith('/avatar-overlay-composition-surface.html') ||
      initialRoute === '/avatar-overlay' || initialRoute.startsWith('/avatar-overlay/')
    );
    const genericCodexSurface = () => {
      if (location.protocol !== 'app:') return false;
      const main = document.querySelector('main, [role="main"]');
      const input = document.querySelector('textarea, [contenteditable="true"], [role="textbox"]');
      const branded = Boolean(document.querySelector(
        ${stableTestidLiteral("app-shell-header-context-menu-surface")},
      ));
      return Boolean(main && input && branded);
    };
    const markers = {
      shell: Boolean(document.querySelector(${selectorLiteral("shell-main")})),
      sidebar: Boolean(document.querySelector(${selectorLiteral("left-panel")})),
      composer: Boolean(document.querySelector(${selectorLiteral("composer-chrome")})),
      main: Boolean(document.querySelector(${selectorLiteral("home-route")})),
      generic: genericCodexSurface(),
    };
    const settings = Boolean(document.querySelector(${selectorLiteral("settings-panel")})) ||
      Boolean(document.querySelector(${selectorLiteral("appearance-radio")})) ||
      Boolean(document.querySelector(${stableTestidLiteral("theme-preview")}));
    return {
      markers,
      excludedPetSurface,
      codex: !excludedPetSurface && location.protocol === 'app:' &&
        ((markers.shell && markers.sidebar) || settings || markers.main || markers.generic),
    };
  })()`);
}

async function waitForCodexProbe(session, timeoutMs = 1800) {
  const deadline = Date.now() + timeoutMs;
  let probe = null;
  while (Date.now() < deadline) {
    try {
      probe = await probeSession(session);
      if (probe?.codex) return probe;
    } catch {
      // The renderer may be between documents while the early payload waits.
    }
    await new Promise((resolve) => setTimeout(resolve, 50));
  }
  return probe;
}

async function connectTarget(target, port) {
  return new CdpSession(target, port).open();
}

function unavailableNativeWindow(error) {
  const message = String(error?.message ?? "");
  const cdpCode = Number(error?.cdpCode);
  const withoutCode = message.replace(/\s*\(-?\d+\)\s*$/, "").trim();
  const domainUnsupported = cdpCode === -32601
    || /\(-32601\)\s*$/.test(message)
    || /^method(?: ['"]Browser\.getWindowForTarget['"])? not found$/i.test(withoutCode)
    || /^['"]?Browser\.getWindowForTarget['"]? (?:wasn't|was not) found$/i.test(withoutCode);
  // Codex 26.721.x (Chrome/150) answers -32000 "Browser window not found" for
  // the app's real, focused, on-screen window -- verified live via CDP: the
  // error is identical before and after actually activating the window, while
  // documentVisibility correctly flips hidden -> visible. The domain exists but
  // this build never resolves a window for our target, so -32000 is exactly as
  // uninformative here as -32601 elsewhere. Treat both the same way and lean on
  // documentVisible, which stays a hard requirement in windowPass below, as the
  // real visibility signal. See #256.
  const windowNotFound = cdpCode === -32000
    || /\(-32000\)\s*$/.test(message)
    || /^browser window not found$/i.test(withoutCode)
    || /^no window with given target found$/i.test(withoutCode);
  return {
    pass: false,
    bound: false,
    unsupported: domainUnsupported || windowNotFound,
    reason: domainUnsupported ? "browser-window-api-unavailable"
      : windowNotFound ? "browser-window-not-found"
      : "target-window-unavailable",
  };
}

export async function inspectTargetWindow(session, targetId) {
  if (typeof targetId !== "string" || !BROWSER_ID_PATTERN.test(targetId)) {
    return { pass: false, bound: false, reason: "invalid-target-id" };
  }

  let binding;
  try {
    binding = await session.send("Browser.getWindowForTarget", { targetId });
  } catch (error) {
    return unavailableNativeWindow(error);
  }
  if (!Number.isInteger(binding?.windowId) || binding.windowId <= 0) {
    return { pass: false, bound: false, reason: "invalid-window-binding" };
  }

  let latest;
  try {
    latest = await session.send("Browser.getWindowBounds", { windowId: binding.windowId });
  } catch (error) {
    return unavailableNativeWindow(error);
  }
  const bounds = { ...(binding.bounds ?? {}), ...(latest?.bounds ?? {}) };
  const state = typeof bounds.windowState === "string" ? bounds.windowState : null;
  const width = Number.isFinite(bounds.width) ? Number(bounds.width) : null;
  const height = Number.isFinite(bounds.height) ? Number(bounds.height) : null;
  const statePass = VISIBLE_WINDOW_STATES.has(state);
  const boundsPass = width !== null && height !== null &&
    width >= MIN_RENDERER_VIEWPORT_WIDTH && height >= MIN_RENDERER_VIEWPORT_HEIGHT;
  return {
    pass: statePass && boundsPass,
    bound: true,
    windowId: binding.windowId,
    state,
    width,
    height,
    reason: !statePass ? "window-not-visible" : !boundsPass ? "window-bounds-too-small" : null,
  };
}

export async function connectCodexTargets(port, timeoutMs, expectedBrowserId) {
  const deadline = Date.now() + timeoutMs;
  let lastError;
  while (Date.now() < deadline) {
    try {
      const targets = await listAppTargets(port, expectedBrowserId);
      const connected = [];
      for (const target of targets) {
        let session;
        try {
          session = await connectTarget(target, port);
          const probe = await probeSession(session);
          if (probe?.codex) connected.push({ target, session, probe });
          else {
            if (probe?.excludedPetSurface && !await cleanupExcludedSurface(session)) {
              throw new Error("Excluded Pet surface cleanup did not verify");
            }
            session.close();
          }
        } catch (error) {
          session?.close();
          lastError = error;
        }
      }
      if (connected.length) return connected;
      lastError = new Error("No page matched the expected Codex shell markers");
    } catch (error) {
      if (error instanceof CdpIdentityMismatchError) throw error;
      lastError = error;
    }
    await new Promise((resolve) => setTimeout(resolve, 350));
  }
  throw new Error(`No verified Codex renderer on 127.0.0.1:${port}: ${lastError?.message ?? "timed out"}`);
}

export async function transferVideoToSession(session, loadedPayload, stateExpression = "window.__CODEX_DREAM_SKIN_STATE__") {
  if (!loadedPayload?.mediaPath ||
      (loadedPayload.mediaType && loadedPayload.mediaType !== "video")) {
    throw new Error("Video transfer requires a loaded video theme");
  }
  const mediaPath = loadedPayload.mediaPath;
  const mediaMime = loadedPayload.mediaMime;
  const mediaSize = loadedPayload.mediaSize;
  const videoByteLimit = loadedPayload.videoByteLimit === MAX_WORKSHOP_VIDEO_BYTES
    ? MAX_WORKSHOP_VIDEO_BYTES : MAX_VIDEO_BYTES;
  if (!["video/mp4", "video/webm"].includes(mediaMime) ||
      !Number.isSafeInteger(mediaSize) || mediaSize < 1 || mediaSize > videoByteLimit) {
    throw new Error("Video transfer metadata is invalid");
  }
  const stat = await fs.stat(mediaPath);
  if (!stat.isFile() || stat.size !== mediaSize) {
    throw new Error("Theme video changed before transfer completed");
  }
  const began = await session.evaluate(
    `${stateExpression}?.beginMedia(${JSON.stringify({ mime: mediaMime, size: mediaSize })}) === true`,
  );
  if (!began) throw new Error("Renderer rejected the video transfer");
  const handle = await fs.open(mediaPath, "r");
  let offset = 0;
  let chunks = 0;
  // CDP evaluates these synchronous append calls in socket order. Overlap
  // disk, encoding and acknowledgement without queuing an entire movie.
  // Cap outstanding input at 4 x 256 KiB, including on a stalled renderer.
  const pending = [];
  const confirmOldest = async () => {
    if (!await pending.shift()) throw new Error("Renderer rejected a video transfer chunk");
  };
  try {
    const buffer = Buffer.alloc(VIDEO_CHUNK_BYTES);
    while (offset < mediaSize) {
      const length = Math.min(buffer.length, mediaSize - offset);
      const { bytesRead } = await handle.read(buffer, 0, length, offset);
      if (bytesRead < 1) throw new Error("Theme video ended during transfer");
      const encoded = buffer.subarray(0, bytesRead).toString("base64");
      // Buffer's base64 alphabet never contains a quote, backslash or line
      // break. The CDP envelope already JSON-encodes the complete expression.
      const receipt = session.evaluate(
        `${stateExpression}?.appendMedia("${encoded}") === true`,
      ).catch(() => false);
      pending.push(receipt);
      if (pending.length === 4) await confirmOldest();
      offset += bytesRead;
      chunks += 1;
    }
    while (pending.length) await confirmOldest();
  } finally {
    // Drain every submitted write before the caller can tear down the
    // staging buffer or retry this exact file in the same window.
    await Promise.all(pending);
    await handle.close();
  }
  const completedStat = await fs.stat(mediaPath);
  if (!completedStat.isFile() || completedStat.size !== stat.size ||
      completedStat.mtimeMs !== stat.mtimeMs) {
    throw new Error("Theme video changed during transfer");
  }
  const committed = await session.evaluate(`${stateExpression}?.commitMedia()`);
  if (!committed) throw new Error("Renderer rejected the completed video transfer");
  return { bytes: offset, chunks };
}

export async function setOpacityOnSession(session, value, revision = null) {
  const opacity = normalizedUnit(value, "media.opacity");
  if (opacity === null) throw new Error("media.opacity must be a number between 0 and 1");
  const applied = await session.evaluate(`(() => {
    const requested = ${JSON.stringify(opacity)};
    const state = window.__CODEX_DREAM_SKIN_STATE__;
    const actual = state?.setWallpaperReveal?.(requested);
    const passed = Number.isFinite(actual) && Math.abs(actual - requested) < 0.000001;
    const revision = ${JSON.stringify(revision)};
    if (passed && typeof revision === 'string') state.revision = revision;
    return passed;
  })()`);
  if (!applied) throw new Error("Renderer rejected the wallpaper reveal update");
  return opacity;
}

export async function setWallpaperPresentationOnSession(session, payload, preferences = {}, previousRevision = null) {
  const presentation = {
    opacity: Number.isFinite(preferences.reveal) ? preferences.reveal / 100 : payload.theme.media.opacity,
    framing: payload.theme.wallpaperFraming ?? null,
    transparency: preferences.transparency ?? payload.theme.userTransparency ?? null,
  };
  const applied = await session.evaluate(`(() => {
    const state = window.__CODEX_DREAM_SKIN_STATE__;
    const expected = ${JSON.stringify(previousRevision)};
    if (expected && state?.revision !== expected) return false;
    if (!state?.setWallpaperPresentation?.(${JSON.stringify(presentation)})) return false;
    state.revision = ${JSON.stringify(payload.revision)};
    return true;
  })()`);
  if (!applied) await applyToSession(session, payload);
}

function hasWallpaper(session, payload) {
  return session.evaluate(`(() => {
    const state = window.__CODEX_DREAM_SKIN_STATE__;
    return state?.revision === ${JSON.stringify(payload.revision)} &&
      (state.config.mediaType !== 'video' || Boolean(state.mediaUrl || state.posterArtUrl));
  })()`);
}

export async function applyToSession(session, loadedPayload, controls = null, sibling = null) {
  if (!loadedPayload?.payload || !loadedPayload.revision) throw new Error("A loaded theme is required");
  if (session.studioApplying) {
    return session.studioApplying.catch(() => {}).then(() => applyToSession(session, loadedPayload, controls, sibling));
  }
  const applying = (async () => {
    if (await hasWallpaper(session, loadedPayload)) return;
    const video = loadedPayload.mediaType === "video";
    const transition = session.studioPayload?.mediaRevision &&
      session.studioPayload.mediaRevision !== loadedPayload.mediaRevision;
    const swapInPlace = transition && !session.studioRetry && loadedPayload.studioRenderer &&
      session.studioPayload.studioRenderer === loadedPayload.studioRenderer;
    try {
      if (video) {
        const stage = await beginVideoStage(session, loadedPayload.revision, loadedPayload.mediaSize);
        let copied = false;
        if (sibling?.payload === loadedPayload && sibling.url) {
          copied = await session.evaluate(
            `${stage}?.copyMedia(${JSON.stringify(sibling.url)}, ${JSON.stringify(loadedPayload.mediaMime)})`,
          ).catch(() => false);
          // A closing window, a different partition or a rejected decoder
          // should only lose the fast path. Discard even a partial stage.
          if (!copied) await beginVideoStage(session, loadedPayload.revision, loadedPayload.mediaSize);
        }
        if (!copied) await transferVideoToSession(session, loadedPayload, stage);
      } else if (!await prepareImage(session, loadedPayload.artDataUrl, swapInPlace ? loadedPayload.revision : null)) {
        throw new Error("The new wallpaper could not be decoded; current appearance was retained");
      }
      if (loadedPayload.sourceStamp && loadedPayload.sourceStamp !== await readThemeSourceStamp(loadedPayload)) {
        throw new Error("The wallpaper changed during preparation; current appearance was retained");
      }
      const firstLook = studioLookTransition(session, controls);
      if (!transition) {
        await session.evaluate(firstLook ? loadedPayload.payload + "\n;" + firstLook : loadedPayload.payload);
        return;
      }
      const transitionScript = install => `(async () => {
        const previous = await window.__CODEX_DREAM_SKIN_STATE__?.captureStudioWallpaper?.();
        ${install}
        ;${firstLook}
        if (!previous || !document.body) return true;
        const id = "codex-skin-studio-wallpaper-transition";
        document.getElementById(id)?.remove();
        previous.id = id;
        document.body.appendChild(previous);
        const remove = () => previous.remove();
        const safetyTimer = setTimeout(remove, 750);
        const fade = previous.animate([{ opacity: Number(previous.style.opacity) }, { opacity: 0 }],
          { duration: 175, easing: "cubic-bezier(.23,1,.32,1)", fill: "forwards" });
        fade.finished.catch(() => {}).finally(() => { clearTimeout(safetyTimer); remove(); });
        return true;
      })()`;
      if (swapInPlace) {
        const args = [session.studioPayload.revision, loadedPayload.revision, loadedPayload.theme];
        const swap = `if (!window.__CODEX_DREAM_SKIN_STATE__?.replaceStudioWallpaper?.(...${JSON.stringify(args)})) return false;`;
        if (await session.evaluate(transitionScript(swap))) return;
      }
      await session.evaluate(transitionScript(loadedPayload.payload));
    } finally {
      if (video) await disposeVideoStage(session).catch(() => {});
    }
  })();
  session.studioApplying = applying;
  try {
    return await applying;
  } finally {
    if (session.studioApplying === applying) delete session.studioApplying;
  }
}

export function earlyPayloadFor(payload, revision) {
  return `(() => {
    const generationKey = "__CODEX_DREAM_SKIN_EARLY_GENERATION__";
    const appliedKey = "__CODEX_DREAM_SKIN_EARLY_APPLIED__";
    const generation = ${JSON.stringify(revision)};
    window[generationKey] = generation;
    let bootstrapTimer = null;
    let timeout = null;
    const stop = () => {
      if (bootstrapTimer) clearInterval(bootstrapTimer);
      bootstrapTimer = null;
      if (timeout) clearTimeout(timeout);
      timeout = null;
    };
    const hasCodexSurface = () => {
      if (location.protocol !== "app:") return false;
      const shell = document.querySelector(${selectorLiteral("shell-main")});
      const sidebar = document.querySelector(${selectorLiteral("left-panel")});
      const main = document.querySelector(${selectorLiteral("home-route")});
      const settings = document.querySelector(${selectorLiteral("settings-panel")}) ||
        document.querySelector(${selectorLiteral("appearance-radio")}) ||
        document.querySelector(${stableTestidLiteral("theme-preview")});
      const genericMain = document.querySelector('main, [role="main"]');
      const genericInput = document.querySelector('textarea, [contenteditable="true"], [role="textbox"]');
      const branded = Boolean(document.querySelector(
        ${stableTestidLiteral("app-shell-header-context-menu-surface")},
      ));
      return Boolean((shell && sidebar) || settings || main ||
        (genericMain && genericInput && branded));
    };
    const install = () => {
      if (window[generationKey] !== generation) { stop(); return true; }
      const root = document.documentElement;
      // The shared renderer can install against documentElement before body is
      // committed; requiring body here would create a visible unskinned first
      // frame on cold navigation.
      if (!root || !hasCodexSurface()) return false;
      stop();
      ${payload};
      window[appliedKey] = generation;
      return true;
    };
    if (install()) return;
    document.addEventListener?.("DOMContentLoaded", install, { once: true });
    bootstrapTimer = setInterval(install, 250);
    timeout = setTimeout(stop, 10000);
  })()`;
}

async function registerEarlyPayload(session, payload, revision) {
  const result = await session.send("Page.addScriptToEvaluateOnNewDocument", {
    source: earlyPayloadFor(payload, revision),
  });
  return result.identifier ?? null;
}

async function removeEarlyPayload(session, identifier) {
  if (!identifier || session.closed) return;
  await session.send("Page.removeScriptToEvaluateOnNewDocument", { identifier }).catch(() => {});
}


function nextOperationToken() {
  operationSequence += 1;
  return `${process.pid}:${Date.now()}:${operationSequence}`;
}

function operationKindMessage(kind) {
  if (kind === "pause") return "正在暂停皮肤…";
  if (kind === "switch") return "正在切换主题…";
  return "正在应用皮肤…";
}

function operationUiExpression(action, token, state = "loading", message = "") {
  const config = { action, token, state, message };
  return `(() => {
    const config = ${JSON.stringify(config)};
    const hostId = ${JSON.stringify(OPERATION_UI_HOST_ID)};
    const registryKey = ${JSON.stringify(OPERATION_UI_REGISTRY_KEY)};
    const css = ${JSON.stringify(OPERATION_UI_CSS)};
    const revealDelayMs = 16;
    const minimumLoadingMs = 700;
    const stateTtl = (value) => value === "loading" ? 180000
      : value === "success" ? 1800 : value === "cancelled" ? 2400 : 6000;
    const issuedAt = (value) => Number(String(value).split(":")[1]) || 0;
    const positionInMainArea = (host) => {
      const main = document.querySelector(${selectorLiteral("shell-main")}) ||
        document.querySelector("main") ||
        document.querySelector('[role="main"]') || document.documentElement;
      const rect = main.getBoundingClientRect();
      const top = Math.max(0, rect.top);
      const left = Math.max(0, rect.left);
      const width = Math.max(1, Math.min(innerWidth - left, rect.width || innerWidth));
      const height = Math.max(1, Math.min(innerHeight - top, rect.height || innerHeight));
      host.style.setProperty("--dream-skin-operation-top", String(top) + "px");
      host.style.setProperty("--dream-skin-operation-left", String(left) + "px");
      host.style.setProperty("--dream-skin-operation-width", String(width) + "px");
      host.style.setProperty("--dream-skin-operation-height", String(height) + "px");
    };
    const clearTimer = (timer) => { if (timer) clearTimeout(timer); };
    const removeHost = (expectedToken, force = false) => {
      const host = document.getElementById(hostId);
      const registry = window[registryKey];
      if (!force && host?.dataset.operationToken !== expectedToken) return false;
      if (!force && registry?.token && registry.token !== expectedToken) return false;
      clearTimer(registry?.showTimer);
      clearTimer(registry?.expiryTimer);
      clearTimer(registry?.terminalTimer);
      host?.remove();
      if (force || registry?.token === expectedToken) delete window[registryKey];
      return true;
    };
    if (config.action === "clear") {
      removeHost("", true);
      return { visible: false, cleared: true };
    }
    if (config.action === "hide") {
      return { visible: false, removed: removeHost(config.token) };
    }
    let host = document.getElementById(hostId);
    if (config.action === "show") {
      const currentIssuedAt = Number(host?.dataset.operationIssuedAt || 0);
      if (host?.dataset.operationToken !== config.token && currentIssuedAt > issuedAt(config.token)) {
        return { visible: false, stale: true };
      }
      removeHost("", true);
      host = document.createElement("div");
      host.id = hostId;
      host.dataset.operationToken = config.token;
      host.dataset.operationIssuedAt = String(issuedAt(config.token));
      host.dataset.state = config.state;
      host.setAttribute("role", "status");
      host.setAttribute("aria-live", "polite");
      host.setAttribute("aria-atomic", "true");
      const rgb = getComputedStyle(document.body || document.documentElement).backgroundColor.match(/\\d+(?:\\.\\d+)?/g)?.map(Number);
      const light = rgb?.length >= 3
        ? (0.2126 * rgb[0] + 0.7152 * rgb[1] + 0.0722 * rgb[2]) > 150
        : matchMedia("(prefers-color-scheme: light)").matches;
      host.dataset.tone = light ? "light" : "dark";
      positionInMainArea(host);
      const shadow = host.attachShadow({ mode: "open" });
      const styleNode = document.createElement("style");
      styleNode.textContent = css;
      const statusNode = document.createElement("div");
      statusNode.className = "status";
      const indicator = document.createElement("span");
      indicator.className = "indicator";
      indicator.setAttribute("aria-hidden", "true");
      const messageNode = document.createElement("span");
      messageNode.className = "message";
      messageNode.textContent = config.message;
      statusNode.append(indicator, messageNode);
      shadow.append(styleNode, statusNode);
      document.documentElement.append(host);
      const registry = {
        token: config.token,
        startedAt: Date.now(),
        showTimer: null,
        expiryTimer: null,
        terminalTimer: null,
      };
      registry.showTimer = setTimeout(() => {
        const current = document.getElementById(hostId);
        if (current?.dataset.operationToken === config.token) current.dataset.visible = "true";
      }, revealDelayMs);
      registry.expiryTimer = setTimeout(() => removeHost(config.token), stateTtl(config.state));
      window[registryKey] = registry;
      return { visible: true, state: config.state };
    }
    if (!host || host.dataset.operationToken !== config.token) {
      return { visible: false, stale: true };
    }
    const registry = window[registryKey];
    clearTimer(registry?.terminalTimer);
    clearTimer(registry?.expiryTimer);
    positionInMainArea(host);
    const terminal = config.state === "success" || config.state === "error" || config.state === "cancelled";
    const remainingLoadingMs = terminal && host.dataset.state === "loading" && registry?.startedAt
      ? Math.max(0, registry.startedAt + minimumLoadingMs - Date.now())
      : 0;
    if (remainingLoadingMs > 0 && registry?.token === config.token) {
      registry.terminalTimer = setTimeout(() => {
        const current = document.getElementById(hostId);
        const currentRegistry = window[registryKey];
        if (current?.dataset.operationToken !== config.token || currentRegistry?.token !== config.token) return;
        current.dataset.state = config.state;
        current.dataset.visible = "true";
        const currentMessage = current.shadowRoot?.querySelector(".message");
        if (currentMessage) currentMessage.textContent = config.message;
        clearTimer(currentRegistry.expiryTimer);
        currentRegistry.expiryTimer = setTimeout(() => removeHost(config.token), stateTtl(config.state));
      }, remainingLoadingMs);
      return { visible: true, state: "loading", deferred: true };
    }
    host.dataset.state = config.state;
    host.dataset.visible = "true";
    const messageNode = host.shadowRoot?.querySelector(".message");
    if (messageNode) messageNode.textContent = config.message;
    if (registry?.token === config.token) {
      registry.expiryTimer = setTimeout(() => removeHost(config.token), stateTtl(config.state));
    }
    return { visible: true, state: config.state };
  })()`;
}

async function updateOperationUi(session, action, token, state, message, timeoutMs = 10000) {
  if (session.closed) return false;
  const result = await session.evaluate(
    operationUiExpression(action, token, state, message),
    timeoutMs,
  );
  return Boolean(result?.visible || result?.cleared || result?.removed);
}

async function bestEffortOperationUi(session, action, token, state, message, timeoutMs = 10000) {
  try {
    return await updateOperationUi(session, action, token, state, message, timeoutMs);
  } catch (error) {
    console.error(`[dream-skin] client status unavailable: ${error.message}`);
    return false;
  }
}

async function presentOperationUi(session, token, state, message, timeoutMs = 10000) {
  const updated = await bestEffortOperationUi(
    session, "update", token, state, message, timeoutMs,
  );
  if (updated) return true;
  return bestEffortOperationUi(session, "show", token, state, message, timeoutMs);
}

export async function removeFromSession(session) {
  return session.evaluate(`(() => {
      window.__CODEX_DREAM_SKIN_DISABLED__ = true;
      window.__CODEX_SKIN_STUDIO_CONTROLS__?.destroy?.();
      window.__CODEX_SKIN_STUDIO_VIDEO__?.dispose?.();
      clearInterval(window.__CODEX_DREAM_SKIN_HEARTBEAT__?.timer);
      delete window.__CODEX_DREAM_SKIN_HEARTBEAT__;
      const state = window.__CODEX_DREAM_SKIN_STATE__;
      let cleaned = false;
      try { cleaned = Boolean(state?.cleanup && state.cleanup()); } catch {}
      if (cleaned) return true;
      try { state?.clearVisualizationViews?.(); } catch {}
      const root = document.documentElement;
      for (const attribute of [...(root?.attributes || [])]) {
        if (attribute.name.startsWith('data-dream-')) root.removeAttribute(attribute.name);
      }
      for (const property of [...(root?.style || [])]) {
        if (property.startsWith('--dream-') || property.startsWith('--ds-')) {
          root.style.removeProperty(property);
        }
      }
      for (const node of document.querySelectorAll('[data-ds-part]')) {
        node.removeAttribute('data-ds-part');
      }
      const sheets = window.__CODEX_DREAM_SKIN_STYLE_SHEETS__;
      if (sheets && 'adoptedStyleSheets' in document) {
        document.adoptedStyleSheets = [...document.adoptedStyleSheets]
          .filter((sheet) => !sheets.has(sheet));
      }
      delete window.__CODEX_DREAM_SKIN_STYLE_SHEETS__;
      try { if (state?.artUrl) URL.revokeObjectURL(state.artUrl); } catch {}
      document.getElementById('codex-dream-skin-style')?.remove();
      document.getElementById('codex-dream-skin-chrome')?.remove();
      document.getElementById('codex-dream-skin-media')?.remove();
      delete window.__CODEX_DREAM_SKIN_STATE__;
      return true;
    })()`);
}

async function verifyRemovedSession(session) {
  return session.evaluate(`(() => {
    const root = document.documentElement;
    const hasAttributes = [...root.attributes].some((attribute) =>
      attribute.name.startsWith('data-dream-'));
    const hasVariables = [...root.style].some((property) =>
      property.startsWith('--dream-') || property.startsWith('--ds-'));
    const hasParts = Boolean(document.querySelector('[data-ds-part]'));
    const sheets = window.__CODEX_DREAM_SKIN_STYLE_SHEETS__;
    const hasSheets = Boolean(sheets?.size && 'adoptedStyleSheets' in document &&
      [...document.adoptedStyleSheets].some((sheet) => sheets.has(sheet)));
    return !hasAttributes && !hasVariables && !hasParts && !hasSheets &&
      !document.getElementById('codex-dream-skin-style') &&
      !document.getElementById('codex-dream-skin-media') &&
      !window.__CODEX_DREAM_SKIN_STATE__;
  })()`);
}

export async function cleanupExcludedSurface(session) {
  if (!await removeFromSession(session)) return false;
  return verifyRemovedSession(session);
}

export async function verifySession(
  session,
  targetId,
  expectedThemeId = null,
  expectedRevision = null,
) {
  const nativeWindow = await inspectTargetWindow(session, targetId);
  return session.evaluate(`(() => {
    const box = (node) => {
      if (!node) return null;
      const r = node.getBoundingClientRect();
      const style = getComputedStyle(node);
      const opacity = Number.parseFloat(style.opacity);
      const right = Number.isFinite(r.right) ? r.right : r.x + r.width;
      const bottom = Number.isFinite(r.bottom) ? r.bottom : r.y + r.height;
      let cssVisible = r.width > 0 && r.height > 0 && style.display !== 'none' &&
        style.visibility !== 'hidden' && style.visibility !== 'collapse' &&
        style.contentVisibility !== 'hidden' && (!Number.isFinite(opacity) || opacity > 0);
      try {
        if (typeof node.checkVisibility === 'function') {
          cssVisible = cssVisible && node.checkVisibility({
            checkOpacity: true,
            checkVisibilityCSS: true,
          });
        }
      } catch {}
      const intersectsViewport = right > 0 && bottom > 0 && r.x < innerWidth && r.y < innerHeight;
      return {
        x: Math.round(r.x), y: Math.round(r.y),
        width: Math.round(r.width), height: Math.round(r.height),
        visible: Boolean(node.isConnected !== false && cssVisible && intersectsViewport),
        withinViewport: r.x >= 0 && r.y >= 0 && right <= innerWidth + 1 && bottom <= innerHeight + 1,
      };
    };
    const activeNodes = (selector) => [...document.querySelectorAll(selector)]
      .filter((node) => !node.closest?.('[data-app-shell-active-page="false"]'));
    // Hidden home-icon is an intentional theme rule: use ancestry for signals,
    // and the existing visibility test only for measured layout landmarks.
    const firstActive = (selector) => activeNodes(selector)[0] ?? null;
    const firstVisible = (selector) => {
      const nodes = activeNodes(selector);
      return nodes.find((node) => box(node)?.visible) ?? nodes[0] ?? null;
    };
    const homeIndicator = firstActive(${selectorLiteral("home-icon")});
    const homeSignal = homeIndicator ?? firstActive(${selectorLiteral("game-source")}) ??
      firstActive(${selectorLiteral("home-suggestions")});
    const homeRoute = homeSignal?.closest('[role="main"]') ?? null;
    // Codex 26.721.x can render the home content before home-icon. Reuse the
    // already-resolved semantic home container so a healthy home session is
    // not rejected solely because the stricter home-icon selector is late.
    const home = firstVisible(${selectorLiteral("home-route")}) ?? homeRoute;
    const suggestions = home?.querySelector(${selectorLiteral("home-suggestions")}) ?? null;
    const cardButtons = suggestions ? [...suggestions.querySelectorAll('button')] : [];
    const cards = cardButtons.map(box);
    const visibleCards = cards.filter((item) => item?.visible);
    const suggestionLabels = cardButtons.flatMap((button) => {
      const expectedColor = getComputedStyle(button).color;
      return [...button.querySelectorAll('*')]
        .filter((node) => [...node.childNodes].some((child) =>
          child.nodeType === 3 && child.textContent.trim()))
        .map((node) => ({
          ...box(node),
          text: String(node.textContent ?? "").trim().slice(0, 80),
          color: getComputedStyle(node).color,
          expectedColor,
        }));
    });
    const visibleSuggestionLabels = suggestionLabels.filter((item) => item?.visible);
    const suggestionLabelColorsMatch = visibleSuggestionLabels.every((item) =>
      item.color === item.expectedColor);
    const settingsAnchor = firstVisible(${selectorLiteral("settings-panel")}) ||
      firstVisible(${selectorLiteral("appearance-radio")}) ||
      firstVisible(${stableTestidLiteral("theme-preview")});
    const runtime = window.__CODEX_DREAM_SKIN_STATE__;
    const adopted = runtime?.styleMode === 'adopted' &&
      [...document.adoptedStyleSheets].includes(runtime.styleSheet);
    const fallback = runtime?.styleMode === 'style' &&
      document.getElementById('codex-dream-skin-style') === runtime.styleNode;
    // Codex 26.721+ moved the real home content out of home.firstElementChild's
    // descendant chain: that wrapper now only holds the (usually empty) native
    // .home-banners slot, and the actual content became its sibling instead
    // (see #244). Prefer a sibling of the banner-holding wrapper when present;
    // fall back to the pre-26.721 first-child chain (deepest visible node)
    // otherwise, so older Codex builds keep working unchanged.
    const homeChildren = home?.children ? Array.from(home.children) : [];
    const bannerHolder = homeChildren.find((el) => el.querySelector(${selectorLiteral("home-banners")}));
    const siblingCandidates = homeChildren.filter((el) => el !== bannerHolder).map(box);
    const heroChain = [];
    for (let node = home?.firstElementChild ?? null; node && heroChain.length < 3;
      node = node.firstElementChild) heroChain.push(node);
    const boxableChain = heroChain.filter((node) => typeof node?.getBoundingClientRect === "function");
    const chainCandidates = boxableChain.map(box);
    const hero = siblingCandidates.find((item) => item?.visible && item.width >= 280 && item.height >= 120)
      ?? chainCandidates.findLast((item) => item?.visible)
      ?? siblingCandidates.find((item) => item?.visible)
      ?? box(boxableChain[boxableChain.length - 1]);
    const result = {
      installed: document.documentElement.getAttribute('data-dream-skin') === 'active',
      version: runtime?.version ?? null,
      expectedVersion: ${JSON.stringify(SKIN_VERSION)},
      themeId: runtime?.themeId ?? null,
      revision: runtime?.revision ?? null,
      styleMode: runtime?.styleMode ?? null,
      stylePresent: Boolean(adopted || fallback),
      scope: runtime?.scope ?? null,
      businessClassPollution: [...document.querySelectorAll('[class]')].filter((node) =>
        [...node.classList].some((name) => /^(?:dream-|codex-dream-skin(?:-|$))/.test(name))
      ).length,
      mediaType: window.__CODEX_DREAM_SKIN_STATE__?.config?.mediaType ?? 'image',
      transport: window.__CODEX_DREAM_SKIN_STATE__?.config?.transport ?? 'video',
      posterReady: Boolean(window.__CODEX_DREAM_SKIN_STATE__?.posterArtUrl),
      mediaStream: Boolean(window.__CODEX_DREAM_SKIN_STATE__?.config?.streamUrl),
      streamStats: window.__CODEX_DREAM_SKIN_STATE__?.streamStats ?? null,
      wallpaperReveal: window.__CODEX_DREAM_SKIN_STATE__?.config?.wallpaperReveal ?? null,
      mediaPresent: Boolean(document.getElementById('codex-dream-skin-media')),
      mediaReady: Boolean(window.__CODEX_DREAM_SKIN_STATE__?.mediaUrl),
      mediaElementOpacity: (() => {
        const media = document.getElementById('codex-dream-skin-media');
        const style = media ? getComputedStyle(media) : null;
        return style ? style.opacity : null;
      })(),
      homePresent: Boolean(home),
      suggestionsPresent: Boolean(suggestions),
      homeSurface: box(home),
      settingsAnchor: box(settingsAnchor),
      hero,
      cards,
      visibleCardCount: visibleCards.length,
      suggestionLabels,
      suggestionLabelColorsMatch,
      composer: box(firstVisible(${selectorLiteral("composer-chrome")})),
      shell: box(firstVisible(${selectorLiteral("shell-main")})),
      sidebar: box(firstVisible(${selectorLiteral("left-panel")})),
      genericMain: box(firstVisible('[data-ds-part="main"], [data-ds-part="home"]')),
      genericInput: box(firstVisible('[data-ds-part="composer"]')),
      nativeWindow: ${JSON.stringify(nativeWindow)},
      documentVisibility: document.visibilityState ?? null,
      documentHidden: document.hidden === true,
      viewport: { width: innerWidth, height: innerHeight },
      documentOverflow: {
        x: document.documentElement.scrollWidth > document.documentElement.clientWidth,
        y: document.documentElement.scrollHeight > document.documentElement.clientHeight,
      },
    };
    const homeScope = result.scope?.baseState === 'home' || result.homePresent;
    const l1ScopePass = result.scope?.level === 'L1' &&
      Array.isArray(result.scope?.missingL1) && result.scope.missingL1.length === 0;
    const genericStructurePass = l1ScopePass && Boolean(result.genericMain?.visible) &&
      Boolean(result.genericInput?.visible || (homeScope && result.homeSurface?.visible));
    const l0SettingsPass = result.scope?.level === 'L0' &&
      result.scope?.baseState === 'settings' && Boolean(result.settingsAnchor?.visible);
    // Codex 26.11xx degrades Home and thread scopes to L0 because that build
    // omits the header tint marker, even though the shell, sidebar and the page
    // surface are plainly visible. Accept those L0 pages so a rendered
    // conversation is not reported as a structural failure that aborts the
    // whole start. Missing shell or sidebar anchors still fail closed.
    const l0SurfacePass = result.scope?.level === 'L0' &&
      Boolean(result.shell?.visible && result.sidebar?.visible) &&
      (Boolean(result.settingsAnchor?.visible) ||
       Boolean(result.homeSurface?.visible) ||
       Boolean((result.composer ?? result.genericInput)?.visible));
    // The compact shell can unmount the sidebar completely. Prove the
    // active native page, its own toolbar and composer instead of accepting
    // a generic input, a hidden cached page or an unrelated overlay.
    const compactShell = () => {
      if (result.scope?.level !== 'L0' || !['thread', 'home'].includes(result.scope.baseState) ||
          result.scope.missingL1?.length !== 1 || result.scope.missingL1[0] !== 'left-panel' ||
          result.sidebar || !result.shell?.visible || !result.composer?.visible) return false;
      const main = firstVisible(${selectorLiteral("shell-main")});
      const page = main?.closest?.('[data-app-shell-active-page="true"]');
      const frame = page?.closest('[data-app-shell-workspace-row="true"]')?.closest(
        '[data-app-shell-frame="true"][data-app-shell-sidebar-open="false"][data-app-shell-page-sidebar="false"]');
      // Rendered equations may themselves be editable. Only the editor
      // within this page's actual composer is a readiness signal.
      const composer = firstVisible(${selectorLiteral("composer-chrome")});
      return Boolean(frame && main.contains(composer) && main.contains(composer.closest('[data-app-shell-main-pane]')) &&
        box(composer.querySelector('[contenteditable="true"]'))?.visible &&
        box(page.querySelector('[data-app-shell-titlebar="true"] button[data-app-shell-workspace-layout-toggle="main"]'))?.visible);
    };
    result.compactShell = compactShell();
    const structurePass = l0SettingsPass || l0SurfacePass || result.compactShell || (l1ScopePass &&
      (Boolean(result.shell?.visible && result.sidebar?.visible) || genericStructurePass));
    const documentPass = result.documentVisibility === 'visible' && !result.documentHidden;
    const viewportPass = result.viewport.width >= ${MIN_RENDERER_VIEWPORT_WIDTH} &&
      result.viewport.height >= ${MIN_RENDERER_VIEWPORT_HEIGHT};
    const nativeWindowPass = result.nativeWindow?.pass === true;
    // Codex 26.721.x (Chrome/150) cannot resolve a native window for our target
    // even when that window is real, focused and on-screen (-32000), and older
    // builds omit the Browser domain outright (-32601). The injector classifies
    // both as unsupported; in that case fall back to the renderer's own
    // visibility evidence instead of failing every install. documentPass and
    // viewportPass below stay hard requirements, so a genuinely hidden or
    // collapsed window still fails closed. See #256.
    const fallbackWindowPass = result.nativeWindow?.unsupported === true;
    const windowPass = nativeWindowPass || fallbackWindowPass;
    const expectedThemeId = ${JSON.stringify(expectedThemeId)};
    const expectedRevision = ${JSON.stringify(expectedRevision)};
    const payloadPass = (!expectedThemeId || result.themeId === expectedThemeId) &&
      (!expectedRevision || result.revision === expectedRevision);
    result.expectedThemeId = expectedThemeId;
    result.expectedRevision = expectedRevision;
    result.readiness = {
      windowPass, documentPass, viewportPass, structurePass,
      nativeWindowPass, fallbackWindowPass,
    };
    // A visible shell can coexist with a Home composer pushed below the window.
    // Mere intersection is insufficient: the observed Windows regression left
    // only 37px of a 98px composer inside a 600px viewport. Keep this requirement
    // scoped to Home, since tool/settings pages can legitimately omit input.
    const homeComposer = result.composer ?? result.genericInput;
    result.homeComposerPass = !homeScope || Boolean(
      homeComposer?.visible && homeComposer.withinViewport
    );
    const homePass = !homeScope || (
      result.homeComposerPass &&
      result.homePresent && Boolean(result.homeSurface?.visible) &&
      ((result.hero?.visible && result.hero.width >= 280 && result.hero.height >= 120) ||
        Boolean(result.genericMain?.visible)) &&
      (!result.suggestionsPresent || result.visibleCardCount === 0 || (
        result.suggestionLabels.filter((item) => item?.visible).length >= result.visibleCardCount &&
        result.suggestionLabelColorsMatch
      ))
    );
    // A hidden document whose shell is installed, structured and in-viewport
    // is a deferred-render session, not a failed one: the renderer's revival
    // machinery (stream revive / element rebuild on visibilitychange) starts
    // the wallpaper the moment the user actually looks at the window. Requiring
    // live visibility and streaming evidence here fails every start launched
    // while the user is in another maximized window.
    const visibilityDeferred = !documentPass && windowPass && viewportPass && structurePass &&
      result.installed && result.stylePresent;
    result.readiness.visibilityDeferred = visibilityDeferred;
    result.pass = result.installed && result.version === result.expectedVersion &&
      result.stylePresent && result.businessClassPollution === 0 && !result.documentOverflow.x &&
      windowPass && (documentPass || visibilityDeferred) && viewportPass && structurePass &&
      payloadPass && homePass &&
      (visibilityDeferred || result.mediaType !== 'video' ||
        (result.transport === 'poster'
          ? result.posterReady
          : (Number.isFinite(result.wallpaperReveal) && result.wallpaperReveal >= 0 &&
          result.wallpaperReveal <= 1 &&
          result.mediaPresent && result.mediaReady && result.mediaElementOpacity === '1' &&
          (!result.mediaStream ||
            (result.streamStats?.chunks > 0 && result.streamStats?.bytes > 0)))));
    return result;
  })()`);
}

async function waitForVerifiedSession(
  session,
  targetId,
  timeoutMs,
  expectedThemeId = null,
  expectedRevision = null,
) {
  const deadline = Date.now() + timeoutMs;
  let lastResult;
  let lastError;
  while (Date.now() < deadline) {
    try {
      lastResult = await verifySession(session, targetId, expectedThemeId, expectedRevision);
      lastError = null;
      if (lastResult.pass) return lastResult;
    } catch (error) {
      lastError = error;
    }
    await new Promise((resolve) => setTimeout(resolve, 500));
  }
  if (!lastResult && lastError) throw lastError;
  return lastResult;
}

async function capture(session, outputPath) {
  await fs.mkdir(path.dirname(outputPath), { recursive: true });
  const result = await session.send("Page.captureScreenshot", {
    format: "png",
    fromSurface: true,
    captureBeyondViewport: false,
  });
  await fs.writeFile(outputPath, Buffer.from(result.data, "base64"));
}

async function runBeginOperation(options) {
  const connected = await connectCodexTargets(options.port, options.timeoutMs, options.browserId);
  const operationToken = options.operationToken ?? nextOperationToken();
  let shown = false;
  try {
    const results = await Promise.all(connected.map(({ session }) => presentOperationUi(
      session,
      operationToken,
      "loading",
      operationKindMessage(options.operationKind),
      Math.max(250, Math.floor(options.timeoutMs / 2)),
    )));
    shown = results.some(Boolean);
  } finally {
    for (const { session } of connected) session.close();
  }
  if (!shown) throw new Error("Could not show operation progress in the verified Codex renderer");
  process.stdout.write(`${operationToken}\n`);
}

async function runFinishOperation(options) {
  const connected = await connectCodexTargets(options.port, options.timeoutMs, options.browserId);
  let shown = false;
  try {
    const results = await Promise.all(connected.map(({ session }) => presentOperationUi(
      session,
      options.operationToken,
      options.operationUiState,
      options.operationMessage,
      Math.max(250, Math.floor(options.timeoutMs / 2)),
    )));
    shown = results.some(Boolean);
  } finally {
    for (const { session } of connected) session.close();
  }
  if (!shown) throw new Error("Could not show the completed operation state in the verified Codex renderer");
}

async function runOneShot(options) {
  const connected = await connectCodexTargets(options.port, options.timeoutMs, options.browserId);
  const operationToken = options.mode === "once" || options.mode === "remove"
    ? options.operationToken ?? nextOperationToken()
    : null;
  if (operationToken) {
    const message = options.mode === "remove" ? "正在暂停皮肤…" : "正在准备皮肤…";
    const action = options.operationToken ? presentOperationUi : (session, token, state, text) =>
      bestEffortOperationUi(session, "show", token, state, text);
    await Promise.all(connected.map(({ session }) => action(
      session, operationToken, "loading", message,
    )));
  }
  let loadedPayload = null;
  try {
    loadedPayload = (options.mode === "once" || options.mode === "verify")
      ? await loadPayload(options.themeDir) : null;
  } catch (error) {
    if (operationToken) {
      await Promise.all(connected.map(({ session }) => presentOperationUi(
        session, operationToken, "error", "皮肤准备失败",
      )));
    }
    for (const { session } of connected) session.close();
    throw error;
  }
  const results = [];
  let screenshotCaptured = false;
  try {
    for (const { target, session, probe } of connected) {
      try {
        if (options.mode === "remove") await removeFromSession(session);
        else if (options.mode === "once") {
          if (operationToken) {
            await bestEffortOperationUi(
              session, "update", operationToken, "loading",
              `正在应用「${loadedPayload.theme.name}」…`,
            );
          }
          await applyToSession(session, loadedPayload);
          await new Promise((resolve) => setTimeout(resolve, 850));
        }
        if (operationToken) {
          await presentOperationUi(
            session,
            operationToken,
            "loading",
            options.mode === "remove" ? "正在确认皮肤已暂停…" : "正在检查显示效果…",
          );
        }
        const verified = options.mode === "remove"
          ? await verifyRemovedSession(session)
          : (options.mode === "once" || options.mode === "verify")
            ? await waitForVerifiedSession(
              session,
              target.id,
              options.timeoutMs,
              loadedPayload?.theme.id ?? null,
              loadedPayload?.revision ?? null,
            )
            : await verifySession(session, target.id);
        results.push({ targetId: target.id, markers: probe.markers, result: verified });
        if (operationToken) {
          const passed = options.mode === "remove" ? verified === true : verified?.pass;
          await presentOperationUi(
            session,
            operationToken,
            passed ? "success" : "error",
            passed
              ? options.mode === "remove" ? "皮肤已暂停" : `已应用「${loadedPayload.theme.name}」`
              : options.mode === "remove" ? "暂停校验失败" : "显示校验失败",
          );
        }
        if (options.screenshot && !screenshotCaptured) {
          if (operationToken) {
            await bestEffortOperationUi(session, "hide", operationToken, "loading", "");
          }
          await capture(session, options.screenshot);
          screenshotCaptured = true;
        }
      } catch (error) {
        if (operationToken) {
          await presentOperationUi(
            session,
            operationToken,
            "error",
            options.mode === "remove" ? "暂停失败，请重试" : "应用失败，请重试",
          );
        }
        results.push({ targetId: target.id, markers: probe?.markers, error: error.message });
      } finally {
        session.close();
      }
    }
  } finally {
    for (const { session } of connected) session.close();
  }
  console.log(JSON.stringify({ mode: options.mode, port: options.port, targets: results }, null, 2));
  const failed = results.length === 0 || results.some((item) =>
    item.error || (options.mode === "remove" ? item.result !== true : !item.result?.pass));
  if (failed) process.exitCode = 2;
}

export function studioControlValues(preferences, payload) {
  const theme = payload?.theme;
  return {
    ...preferences,
    wallpaperIdentity: payload?.wallpaperIdentity,
    reveal: theme ? preferences.reveal ?? Math.round(theme.media.opacity * 100) : null,
    transparency: preferences.transparency ?? theme?.userTransparency ?? null,
    fit: theme?.wallpaperFraming?.mode === "contain" ? 1 : 0,
    zoom: Math.round((theme?.wallpaperFraming?.zoom ?? 1) * 100),
    framing: theme?.wallpaperFraming ?? null,
  };
}

export function createStudioLookDeadline() {
  let previous = -Infinity;
  let burstStart;
  return now => {
    // An atomic replacement can report removal and arrival in the same few
    // milliseconds. Coalesce the pair once, then debounce rapid further edits.
    if (now - previous >= 90 || now < previous) burstStart = now;
    previous = now;
    return now + (now - burstStart < 6 ? 2 : 32);
  };
}

// Chromium may defer loadeddata indefinitely in an occluded window. Leave the
// previous wallpaper in place and wake the existing audit once on return.
async function deferHiddenVideo(session, payload) {
  return payload.mediaType === "video" && await session.evaluate(`(() => {
      if (!document.hidden) return false;
      const key = Symbol.for("skin-studio:video-resume");
      if (!document[key]) {
        document[key] = () => {
          if (document.hidden) return;
          document.removeEventListener("visibilitychange", document[key]);
          delete document[key];
          console.debug("skin-studio:request-ready");
        };
        document.addEventListener("visibilitychange", document[key]);
      }
      return true;
    })()`);
}

// Use the existing ordered session. A status update must never hold up a
// decoder, add a round trip to the switch, or cause a failed media retry.
async function signalWallpaperTransfer(session, token, identity, starting) {
  try {
    await session.evaluate(`window.__CODEX_SKIN_STUDIO_CONTROLS__?.wallpaperTransfer?.(${JSON.stringify(token)}, ${JSON.stringify(identity)}, ${starting})`);
  } catch { /* A closing window or old controls require no feedback. */ }
}

// The file revision is shared, but delivery succeeds or fails per window.
// Never queue old payloads: each audit retries only the latest revision.
export async function deliverWallpaper(session, payload, preferences, controls, force = false, sibling = null) {
  const retry = session.studioRetry;
  if (!force && retry?.revision === payload.revision && Date.now() < retry.until) return false;
  if (!force && !retry && session.studioPayload?.revision === payload.revision) return false;
  let token;
  try {
    if (!force && !retry && isWallpaperPresentationChange(session.studioPayload, payload)) {
      await setWallpaperPresentationOnSession(session, payload, preferences, session.studioPayload.revision);
    } else {
      if (await deferHiddenVideo(session, payload)) return false;
      if (controls && session.studioPayload?.mediaRevision && session.studioPayload.mediaRevision !== payload.mediaRevision &&
          retry?.revision !== payload.revision) {
        token = nextOperationToken();
        void signalWallpaperTransfer(session, token, payload.wallpaperIdentity, true);
      }
      await applyToSession(session, payload, controls, sibling);
    }
    if (!await hasWallpaper(session, payload)) throw new Error("Wallpaper revision was not confirmed");
    session.studioPayload = payload;
    delete session.studioRetry;
    if (payload.mediaType === "video") {
      if (sibling?.payload === payload && !sibling.url) {
        const url = await session.evaluate(`(() => {
          const state = window.__CODEX_DREAM_SKIN_STATE__;
          const media = document.getElementById("codex-dream-skin-media");
          if (state?.revision !== ${JSON.stringify(payload.revision)} || !state.mediaUrl ||
              media?.currentSrc !== state.mediaUrl || media.readyState < 2) return null;
          return state.mediaUrl;
        })()`).catch(() => null);
        if (typeof url === "string" && url.startsWith("blob:") && url.length <= 256) {
          sibling.url = url;
          sibling.sourceReady?.();
        }
      }
      // The next window can decode now. Only the optional startup poster
      // needs to wait for a pending capture (and retry if that capture failed).
      if (sibling?.capture) await sibling.capture;
      const capture = rememberVideoFrame(session, payload).catch(() => {});
      if (sibling?.payload === payload) sibling.capture = capture;
      await capture;
    }
    return true;
  } catch (error) {
    const failures = retry?.revision === payload.revision ? retry.failures + 1 : 1;
    const delay = Math.min(30000, 1000 * 2 ** Math.min(failures - 1, 5));
    session.studioRetry = { revision: payload.revision, failures, until: Date.now() + delay };
    throw error;
  } finally {
    if (token) void signalWallpaperTransfer(session, token, payload.wallpaperIdentity, false);
  }
}

// A scene poster is small, already bounded, and decoded independently in each
// window. Let the next attached window start before the previous one finishes
// installing its reload script. Keep large images and video transfers serial.
export async function refreshAttachedWallpapers(entries, payload, refresh) {
  const queue = [...entries];
  const sibling = queue.length > 1 && payload?.mediaType === "video" && payload.studioRenderer
    ? { payload, url: null } : null;
  const concurrent = payload?.mediaType === "image" && payload.artDataUrl?.length <= 2_100_000;
  let index = 0;
  const next = async () => {
    while (index < queue.length) await refresh(queue[index++], sibling);
  };
  if (sibling) {
    // A hidden or failed window cannot supply the video. Find the first
    // confirmed owner in order, then overlap only its post-install work with
    // the serial copy queue. A revoked URL can never cause parallel uploads.
    const ready = new Promise(resolve => { sibling.sourceReady = resolve; });
    const owner = (async () => {
      while (index < queue.length && !sibling.url) await refresh(queue[index++], sibling);
    })();
    await Promise.all([owner, Promise.race([owner, ready]).then(next)]);
  } else if (concurrent && queue.length > 1) await Promise.all([next(), next()]);
  else await next();
}

async function runWatch(options) {
  const controlsSource = options.pauseFile
    ? await fs.readFile(path.join(root, "assets", "studio-appearance.js"), "utf8") : null;
  const identityAnchor = await connectBrowserIdentityAnchor(options.port, options.browserId);
  const sessions = new Map();
  const earlyScripts = new Map();
  const fallbackTargets = new Map();
  const fallbackListeners = new Set();
  const targetFailures = new Map();
  let stopping = false;
  let listFailures = 0;
  let lastListErrorLogAt = 0;
  let lastThemeErrorLogAt = 0;
  let lastStrongThemeAuditAt = 0;
  let loadedPayload = null;
  let paused = false;
  let preferences = studioDefaults;
  let preferencesFor = null;
  let preferencesDue = 0;
  let watchedPreferences = true;
  let codexUpdate = null;
  let nextUpdateRead = 0;
  let controlReceipt = 0;
  let widgetRevision = 0;
  // Wake the normal, identity-checked loop on input or an atomic theme swap.
  // Remember events received during an audit and coalesce bursts into one pass.
  let signalled = false;
  let resume;
  const wake = () => { signalled = true; resume?.(); };
  let lookDue = 0;
  const nextLookDeadline = createStudioLookDeadline();
  const invalidateLook = () => {
    preferencesDue = 0;
    const deadline = nextLookDeadline(Date.now());
    if (!lookDue || deadline < lookDue) resume?.();
    lookDue = deadline;
  };
  const directoryWatchers = [];
  function watchSettings(directory, names, onChange = wake) {
    const accepted = typeof names === "function" ? names : name => names.includes(name);
    try {
      const watcher = watch(directory, (_, name) => {
        if (!name || accepted(name.toLowerCase())) onChange();
      });
      watcher.on("error", () => { watchedPreferences = false; watcher.close(); });
      directoryWatchers.push(watcher);
    } catch { watchedPreferences = false; }
  }
  if (controlsSource) {
    if (options.themeDir) watchSettings(options.themeDir, ["theme.json"]);
    // Do not scan the library or open one file per picture on each tick. Only
    // the final atomic rename for the visible wallpaper needs to wake us.
    const invalidate = () => { preferencesDue = 0; wake(); };
    watchSettings(path.dirname(options.pauseFile), ["studio-appearance.json", path.basename(options.pauseFile).toLowerCase()], invalidate);
    try {
      watchSettings(await studioLooksDirectory(options.pauseFile),
        name => name === loadedPayload?.wallpaperIdentity + ".json", invalidateLook);
    } catch { watchedPreferences = false; }
    try {
      directoryWatchers.push(await watchStudioWidgets(options.pauseFile,
        () => loadedPayload?.wallpaperIdentity, () => { widgetRevision++; wake(); }));
    } catch { /* An open workspace also reconciles on the normal audit cycle. */ }
  }
  let lastPreferencesError = 0;
  async function refreshPreferences() {
    if (!controlsSource || !loadedPayload) return;
    const identity = loadedPayload.wallpaperIdentity;
    if (identity === preferencesFor && watchedPreferences && Date.now() < preferencesDue) return;
    lookDue = 0;
    preferencesDue = Date.now() + 15000;
    preferencesFor = identity;
    try { preferences = await readStudioPreferences(options.pauseFile, identity); }
    catch (error) {
      // A damaged look must not keep the previous wallpaper's colors or pause
      // state on screen. Retain valid general settings while it is repaired.
      preferences = await readStudioPreferences(options.pauseFile).catch(() => studioDefaults);
      if (Date.now() - lastPreferencesError >= 30000) {
        console.error(`[skin-studio] appearance settings unavailable: ${error.code ?? "invalid settings file"}`);
        lastPreferencesError = Date.now();
      }
    }
  }
  const sceneWindows = new EventTarget();
  const relay = relayStudioScene(options.pauseFile, () => ({
    payload: loadedPayload,
    sessions: [...sessions.values()],
    paused: paused || preferences.paused || preferences.focused,
    sceneFps: preferences.sceneFps,
    sceneResolution: preferences.sceneResolution,
    scenePerformance: preferences.scenePerformance,
  }), () => stopping, sceneWindows);
  const stop = () => { stopping = true; wake(); };
  const rejectTarget = (target, baseDelayMs, error = null) => {
    const previous = targetFailures.get(target.id) ?? { failures: 0, lastLogAt: 0 };
    const failures = previous.failures + 1;
    const delayMs = Math.min(30000, baseDelayMs * (2 ** Math.min(failures - 1, 4)));
    const now = Date.now();
    if (error && (failures === 1 || now - previous.lastLogAt >= 30000)) {
      console.error(`[dream-skin] inject failed for ${target.id}: ${error.message}; retrying in ${delayMs}ms`);
      previous.lastLogAt = now;
    }
    targetFailures.set(target.id, { failures, lastLogAt: previous.lastLogAt, until: now + delayMs });
  };
  const attachLoadFallback = (id, target, session) => {
    if (fallbackListeners.has(id)) return;
    fallbackListeners.add(id);
    let lastReinjectErrorLogAt = 0;
    session.on("Page.loadEventFired", () => {
      if (!fallbackTargets.get(id) && loadedPayload?.mediaType !== "video") return;
      setTimeout(() => {
        const operation = (async () => {
          if (!(await probeSession(session))?.codex) return;
          if (paused) await removeFromSession(session);
          else if (sessions.get(id) === session) {
            session.studioRetry = { revision: loadedPayload.revision, failures: 0, until: 0 };
            wake();
          }
        })();
        operation.catch((error) => {
          if (Date.now() - lastReinjectErrorLogAt >= 30000) {
            console.error(`[dream-skin] reinject failed for ${target.id}: ${error.message}`);
            lastReinjectErrorLogAt = Date.now();
          }
        });
      }, 250);
    });
  };
  process.on("SIGINT", stop);
  process.on("SIGTERM", stop);

  try {
    loadedPayload = await loadPayload(options.themeDir);
    lastStrongThemeAuditAt = Date.now();
    // Compat overrides may land after the first payload build. Restage the
    // payload so future sessions (new renderers, reloads) use the merged
    // contract; sessions already injected keep what they have by design.
    void compatProfileReady.then(async (applied) => {
      if (!applied || stopping) return;
      try {
        loadedPayload = await loadPayload(options.themeDir);
      } catch {
        // Keep serving the previous payload; the audit loop owns surfacing
        // theme errors.
      }
    });
    paused = await fileExists(options.pauseFile);
    if (controlsSource) identityAnchor.watchAppWindows(id => {
      if (!paused && !sessions.has(id) && !targetFailures.has(id)) wake();
    });
    while (!stopping) {
      signalled = false;
      const cycleStart = Date.now();
      if (identityAnchor.closed) {
        console.error("[dream-skin] original CDP browser identity closed; watcher is stopping instead of reconnecting");
        process.exitCode = 3;
        break;
      }
      let targets = [];
      try {
        targets = await listAppTargets(options.port, options.browserId);
        listFailures = 0;
      } catch (error) {
        if (error instanceof CdpIdentityMismatchError) throw error;
        listFailures += 1;
        const retryMs = Math.min(10000, 1000 * (2 ** Math.min(listFailures - 1, 4)));
        if (listFailures === 1 || Date.now() - lastListErrorLogAt >= 30000) {
          console.error(`[dream-skin] ${new Date().toISOString()} ${error.message}; retrying in ${retryMs}ms`);
          lastListErrorLogAt = Date.now();
        }
        await new Promise((resolve) => setTimeout(resolve, retryMs));
        continue;
      }

      const activeIds = new Set(targets.map((target) => target.id));
      if (controlsSource && !paused) {
        if (Date.now() >= nextUpdateRead) {
          codexUpdate = await readInstalledCodexUpdate(options.pauseFile, options.browserId);
          nextUpdateRead = Date.now() + 5000;
        }
        await refreshPreferences();
        for (const [id, session] of sessions) {
          if (!activeIds.has(id)) continue;
          const payload = session.studioPayload ?? loadedPayload;
          const current = payload.wallpaperIdentity === preferencesFor;
          const retained = current ? null : await readStudioPreferences(options.pauseFile, payload.wallpaperIdentity)
            .catch(() => studioDefaults);
          const values = () => ({ ...studioControlValues(retained ?? preferences, payload), codexUpdate });
          try {
            await mountControls(session, controlsSource, values(), widgetRevision);
            const receipt = ++controlReceipt;
            const pending = await readControlAction(session, receipt);
            if (pending?.hint) requestStudioHint(pending.hint.id, pending.hint.operation);
            if (pending?.workspace) {
              void Promise.resolve().then(() => requestStudioWorkspace(pending.workspace))
                .then((value) => finishStudioWorkspace(session, value, null, receipt),
                  (error) => finishStudioWorkspace(session, null, error.message, receipt)).catch(() => {});
            }
            if (pending?.covers) {
              void Promise.resolve().then(() => requestStudioCovers(pending.covers))
                .then(value => finishStudioCovers(session, value, null, receipt),
                  error => finishStudioCovers(session, null, error.message, receipt)).catch(() => {});
            }
            if (pending?.action) {
              try {
                if (!current || (pending.identity && pending.identity !== payload.wallpaperIdentity)) {
                  await updateControls(session, values(), true, "壁纸已切换，请在新壁纸上重新调整", receipt);
                  continue;
                }
                preferences = await applyStudioAction(options.pauseFile, pending.action, payload.wallpaperIdentity);
                const updated = values();
                if (pending.action.kind === "set-reveal") updated.reveal = pending.action.value;
                if (pending.action.kind === "set-transparency") updated.transparency = pending.action.value;
                if (pending.action.kind === "reset-framing") {
                  updated.fit = 0;
                  updated.zoom = 100;
                  updated.framing = { mode: "cover", x: .5, y: .5, zoom: 1 };
                }
                if (pending.action.kind === "set-fit") {
                  updated.fit = pending.action.value;
                  if (updated.fit === 1) updated.zoom = 100;
                }
                // Keep the acknowledged crop visible until the theme file is reloaded.
                if (["set-fit", "set-zoom", "set-x", "set-y"].includes(pending.action.kind)) {
                  const field = pending.action.kind.slice(4);
                  const framing = { x: .5, y: .5, zoom: 1, ...updated.framing, mode: updated.fit === 1 ? "contain" : "cover" };
                  if (field !== "fit") framing[field] = pending.action.value / 100;
                  if (framing.mode === "contain") framing.zoom = 1;
                  updated.framing = framing;
                  updated.zoom = Math.round(framing.zoom * 100);
                }
                await updateControls(session, updated, true, null, receipt);
              } catch { await updateControls(session, values(), true, "无法保存外观设置", receipt); }
            }
          } catch { /* A disconnected tab will be removed by the target check below. */ }
        }
      }
      const nextPaused = await fileExists(options.pauseFile);
      let nextPayload = loadedPayload;
      if (!nextPaused) {
        try {
          const now = Date.now();
          let shouldAudit = !loadedPayload || now - lastStrongThemeAuditAt >= STRONG_THEME_AUDIT_MS;
          if (!shouldAudit) {
            const userTransparency = await readThemeTransparency(loadedPayload.theme.id, {
              preferencesPath: themePreferencesPath("win32"),
            });
            shouldAudit = userTransparency !== loadedPayload.theme.userTransparency;
          }
          if (!shouldAudit) {
            try {
              shouldAudit = await readThemeSourceStamp(loadedPayload) !== loadedPayload.sourceStamp;
            } catch {
              shouldAudit = true;
            }
          }
          if (shouldAudit) {
            const candidateTheme = await loadTheme(options.themeDir);
            lastStrongThemeAuditAt = now;
            if (!loadedPayload || candidateTheme.fingerprint !== loadedPayload.fingerprint) {
              nextPayload = await loadPayload(options.themeDir, candidateTheme);
            } else {
              loadedPayload.sourceStamp = candidateTheme.sourceStamp;
            }
          }
        } catch (error) {
          if (Date.now() - lastThemeErrorLogAt >= 30000) {
            console.error(`[dream-skin] theme update rejected: ${error.message}; keeping the active theme`);
            lastThemeErrorLogAt = Date.now();
          }
        }
      }
      const pauseChanged = nextPaused !== paused;
      const payloadChanged = !nextPaused && nextPayload !== loadedPayload;
      loadedPayload = nextPayload;
      paused = nextPaused;

      if (pauseChanged || !paused) {
        if (!paused && (payloadChanged || pauseChanged)) await refreshPreferences();
        // Follow the client's current target order, not the historical order
        // in which windows connected. A hidden video will still defer below.
        const attached = [...activeIds].filter(id => sessions.has(id)).map(id => [id, sessions.get(id)]);
        await refreshAttachedWallpapers(attached, payloadChanged ? loadedPayload : null, async ([id, session], sibling) => {
          if (!paused && !pauseChanged && !session.studioRetry &&
              session.studioPayload?.revision === loadedPayload.revision) return;
          try {
            const previousEarlyScript = earlyScripts.get(id);
            if (paused) {
              await removeFromSession(session);
              await removeEarlyPayload(session, previousEarlyScript);
              earlyScripts.delete(id);
              fallbackTargets.delete(id);
              delete session.studioPayload;
              delete session.studioRetry;
            } else {
              if (!await deliverWallpaper(session, loadedPayload, preferences, controlsSource
                ? { ...studioControlValues(preferences, loadedPayload), codexUpdate } : null, pauseChanged, sibling)) return;
              if (loadedPayload.mediaType === "image") sceneWindows.dispatchEvent(new Event("ready"));
              if (controlsSource) {
                await updateControls(session, { ...studioControlValues(preferences, loadedPayload), codexUpdate }).catch(() => {});
              }
              let nextEarlyScript = null;
              try {
                nextEarlyScript = await registerEarlyPayload(
                  session,
                  startupPayload(loadedPayload),
                  loadedPayload.fingerprint,
                );
                if (!nextEarlyScript) throw new Error("CDP did not return an early-script identifier");
                fallbackTargets.set(id, false);
              } catch (error) {
                fallbackTargets.set(id, true);
                console.error(`[dream-skin] early theme refresh unavailable for ${id}: ${error.message}`);
                attachLoadFallback(id, { id }, session);
              }
              if (nextEarlyScript) earlyScripts.set(id, nextEarlyScript);
              else earlyScripts.delete(id);
              await removeEarlyPayload(session, previousEarlyScript);
              if (loadedPayload.mediaType === "video") attachLoadFallback(id, { id }, session);
            }
          } catch (error) {
            console.error(`[dream-skin] live theme update failed for ${id}: ${error.message}`);
          }
        });
        if (paused) console.log("[dream-skin] paused");
      }

      for (const id of targetFailures.keys()) {
        if (!activeIds.has(id)) targetFailures.delete(id);
      }
      for (const [id, session] of sessions) {
        if (!activeIds.has(id) || session.closed) {
          await removeEarlyPayload(session, earlyScripts.get(id));
          earlyScripts.delete(id);
          fallbackTargets.delete(id);
          fallbackListeners.delete(id);
          session.close();
          sessions.delete(id);
          targetFailures.delete(id);
        }
      }

      for (const target of targets) {
        if (identityAnchor.closed) break;
        if (sessions.has(target.id)) continue;
        if ((targetFailures.get(target.id)?.until ?? 0) > Date.now()) continue;
        let session;
        let earlyScriptId = null;
        let earlyControls = false;
        try {
          session = await connectTarget(target, options.port);
          if (identityAnchor.closed) throw new CdpIdentityMismatchError("Original CDP browser identity closed");
          let earlyInjectionFallback = false;
          if (!paused) {
            try {
              earlyScriptId = await registerEarlyPayload(
                session,
                startupPayload(loadedPayload),
                loadedPayload.fingerprint,
              );
              if (!earlyScriptId) throw new Error("CDP did not return an early-script identifier");
              await session.evaluate(earlyPayloadFor(startupPayload(loadedPayload), loadedPayload.fingerprint));
            } catch (error) {
              await removeEarlyPayload(session, earlyScriptId);
              earlyScriptId = null;
              earlyInjectionFallback = true;
              console.error(`[dream-skin] early injection unavailable for ${target.id}: ${error.message}`);
            }
          }
          const probe = await waitForCodexProbe(session);
          if (!probe?.codex) {
            await removeEarlyPayload(session, earlyScriptId);
            if (probe?.excludedPetSurface && !await cleanupExcludedSurface(session)) {
              throw new Error("Excluded Pet surface cleanup did not verify");
            }
            rejectTarget(target, 5000);
            session.close();
            continue;
          }
          fallbackTargets.set(target.id, earlyInjectionFallback);
          if (earlyInjectionFallback || loadedPayload.mediaType === "video") {
            attachLoadFallback(target.id, target, session);
          }
          if (identityAnchor.closed) throw new CdpIdentityMismatchError("Original CDP browser identity closed");
          let earlyApplied = false;
          if (!paused && !earlyInjectionFallback) {
            earlyApplied = await session.evaluate(
              `window.__CODEX_DREAM_SKIN_EARLY_APPLIED__ === ${JSON.stringify(loadedPayload.fingerprint)}`,
            ).catch(() => false);
          }
          if (paused) await removeFromSession(session);
          else if (!earlyApplied || loadedPayload.mediaType === "video") {
            // Do not queue the toolbar behind a large video transfer. The
            // normal mount below reconciles the new renderer and its palette.
            if (controlsSource && loadedPayload.mediaType === "video") {
              earlyControls = await mountControls(session, controlsSource,
                { ...studioControlValues(preferences, loadedPayload), codexUpdate }, widgetRevision).catch(() => false);
            }
            await deliverWallpaper(session, loadedPayload, preferences, null);
          } else {
            session.studioPayload = loadedPayload;
          }
          if (!paused) {
            if (controlsSource) {
              await mountControls(session, controlsSource, { ...studioControlValues(preferences, loadedPayload), codexUpdate }, widgetRevision)
                .catch(() => {});
            }
          }
          sessions.set(target.id, session);
          if (controlsSource) session.on("Page.domContentEventFired", wake);
          if (controlsSource) session.on("Runtime.consoleAPICalled", ({ type, args }) => {
            if (type === "debug" && args?.length === 1 && args[0].value === "skin-studio:request-ready") wake();
          });
          if (earlyScriptId) earlyScripts.set(target.id, earlyScriptId);
          targetFailures.delete(target.id);
          console.log(`[dream-skin] injected target ${target.id}`);
        } catch (error) {
          if (earlyControls) await session.evaluate("window.__CODEX_SKIN_STUDIO_CONTROLS__?.destroy?.()").catch(() => {});
          await removeEarlyPayload(session, earlyScriptId);
          fallbackTargets.delete(target.id);
          fallbackListeners.delete(target.id);
          session?.close();
          if (identityAnchor.closed || error instanceof CdpIdentityMismatchError) break;
          rejectTarget(target, 2500, error);
        }
      }
      // Use the existing sleep, not another timer or a concurrent reader.
      // Native edits can touch only already-attached sessions for this exact
      // wallpaper. A window, pause, theme or control event takes the full path.
      const nextAudit = Date.now() + 1200;
      while (!signalled && !stopping && !identityAnchor.closed && Date.now() < nextAudit) {
        const due = !paused && lookDue ? Math.min(nextAudit, lookDue) : nextAudit;
        if (Date.now() < due) {
          await new Promise((resolve) => {
            const timer = setTimeout(resolve, due - Date.now());
            resume = () => { clearTimeout(timer); resolve(); };
          });
          resume = undefined;
          continue;
        }
        if (paused || !lookDue) break;
        await refreshPreferences();
        if (lookDue || signalled || stopping || identityAnchor.closed) continue;
        const payload = loadedPayload;
        if (!payload || preferencesFor !== payload.wallpaperIdentity) break;
        const values = { ...studioControlValues(preferences, payload), codexUpdate };
        await Promise.allSettled([...sessions.values()]
          .filter(session => session.studioPayload?.revision === payload.revision)
          .map(session => refreshWallpaperLook(session, values, payload.revision)));
      }
      if (signalled && !stopping) {
        const remaining = cycleStart + 75 - Date.now();
        if (remaining > 0) await new Promise((resolve) => setTimeout(resolve, remaining));
      }
    }
  } finally {
    stopping = true;
    for (const watcher of directoryWatchers) watcher.close();
    await relay.catch(() => {});
    for (const [id, session] of sessions) {
      await removeEarlyPayload(session, earlyScripts.get(id));
      await removeFromSession(session).catch(() => {});
      session.close();
    }
    identityAnchor.close();
    earlyScripts.clear();
    fallbackTargets.clear();
    fallbackListeners.clear();
  }
}

if (path.resolve(process.argv[1] || "") === path.resolve(scriptPath)) {
  const options = parseArgs(process.argv.slice(2));
  if (options.onlineCompatProfile && COMPAT_PROFILE_FETCH_MODES.has(options.mode)) startCompatProfileFetch();
  if (options.mode === "self-test") {
  const valid = validatedDebuggerUrl({ webSocketDebuggerUrl: `ws://127.0.0.1:${options.port}/devtools/page/test` }, options.port);
  const browserId = browserIdFromVersion({
    webSocketDebuggerUrl: `ws://127.0.0.1:${options.port}/devtools/browser/test-browser`,
  }, options.port);
  const invalid = [
    "ws://example.com/devtools/page/test",
    `ws://127.0.0.1:${options.port + 1}/devtools/page/test`,
    `wss://127.0.0.1:${options.port}/devtools/page/test`,
    `ws://user@127.0.0.1:${options.port}/devtools/page/test`,
    `ws://127.0.0.1:${options.port}/unexpected/test`,
    `ws://127.0.0.1:${options.port}/devtools/page/test?query=1`,
  ];
  for (const value of invalid) {
    let rejected = false;
    try { validatedDebuggerUrl({ webSocketDebuggerUrl: value }, options.port); } catch { rejected = true; }
    if (!rejected) throw new Error(`CDP URL validation accepted an unsafe URL: ${value}`);
  }
  const invalidBrowserUrls = [
    `ws://127.0.0.1:${options.port}/devtools/page/not-a-browser`,
    `ws://127.0.0.1:${options.port}/devtools/browser/bad%20id`,
    `ws://127.0.0.1:${options.port}/devtools/browser/test?query=1`,
  ];
  for (const value of invalidBrowserUrls) {
    let rejected = false;
    try { browserIdFromVersion({ webSocketDebuggerUrl: value }, options.port); } catch { rejected = true; }
    if (!rejected) throw new Error(`Browser identity validation accepted an unsafe URL: ${value}`);
  }
  const validPageTarget = {
    id: "page-test",
    type: "page",
    url: "app://codex/",
    webSocketDebuggerUrl: `ws://127.0.0.1:${options.port}/devtools/page/page-test`,
  };
  const invalidPageTargets = [
    { ...validPageTarget, webSocketDebuggerUrl: `ws://127.0.0.1:${options.port}/devtools/browser/page-test` },
    { ...validPageTarget, id: "other-page" },
    { ...validPageTarget, id: 123 },
    { ...validPageTarget, type: "other" },
  ];
  if (!valid || browserId !== "test-browser" || !isValidCdpPageTarget(validPageTarget, options.port) ||
      invalidPageTargets.some((item) => isValidCdpPageTarget(item, options.port))) {
    throw new Error("CDP URL and target validation self-test failed");
  }
  const validMessage = parseCdpMessage('{"id":7,"result":{"ok":true}}');
  const invalidMessages = ["{not-json", "null", '"text"', "42", "true"];
  if (validMessage?.id !== 7 || validMessage.result?.ok !== true ||
      invalidMessages.some((value) => parseCdpMessage(value) !== null)) {
    throw new Error("CDP message validation self-test failed");
  }
  if (/dispatchKeyEvent|dispatchMouseEvent/.test(capture.toString())) {
    throw new Error("Screenshot capture must not dispatch renderer input events");
  }
  console.log(JSON.stringify({ pass: true, version: SKIN_VERSION, test: "loopback-cdp-validation" }));
  } else if (options.mode === "check-payload") {
    const loaded = await loadPayload(options.themeDir);
    const unresolved = /__DREAM_SKIN_[A-Z0-9_]+_JSON__/.test(loaded.payload);
    if (unresolved) {
      throw new Error("Payload placeholders were not fully replaced");
    }
    console.log(JSON.stringify({
      pass: true,
      version: SKIN_VERSION,
      payloadBytes: Buffer.byteLength(loaded.payload),
      themeId: loaded.theme.id,
      appearance: loaded.theme.appearance,
      ui: loaded.theme.ui,
      colorMode: loaded.theme.colorMode,
      explicitColorKeys: loaded.theme.explicitColorKeys,
      hasColors: !!loaded.theme.colors && typeof loaded.theme.colors === "object",
      hasPalette: Object.hasOwn(loaded.theme, "palette"),
      art: loaded.theme.art,
      palette: loaded.theme.palette,
      artMetadata: loaded.theme.artMetadata ?? null,
      media: loaded.theme.media,
      safeCssStatus: loaded.safeCssStatus,
    }));
  } else if (options.mode === "begin-operation") await runBeginOperation(options);
  else if (options.mode === "finish-operation") await runFinishOperation(options);
  else if (options.mode === "watch") await runWatch(options);
  else await runOneShot(options);
}
