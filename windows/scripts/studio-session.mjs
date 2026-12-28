import { createHash, randomUUID } from "node:crypto";
import { execFile } from "node:child_process";
import { watch } from "node:fs";
import fs from "node:fs/promises";
import { createConnection } from "node:net";
import path from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { setTimeout as delay } from "node:timers/promises";
import { promisify } from "node:util";
import { readImageMetadata } from "./image-metadata.mjs";

// These expressions run only on the verified Codex renderer selected by the injector.
const stageKey = "__CODEX_SKIN_STUDIO_VIDEO__";
const controlsKey = "__CODEX_SKIN_STUDIO_CONTROLS__";
const rendererKey = "__CODEX_DREAM_SKIN_STATE__";
const applicationMenubar = '[data-app-shell-frame="true"][data-app-shell-application-menu-bar="true"] > * > [role="menubar"][data-orientation="horizontal"]';
const titlebar = '[data-app-shell-titlebar="true"][data-app-shell-application-menu-bar="true"]';
const actions = new Set(["pause", "resume", "focus", "unfocus", "restore"]);
const panelScales = new Set([85, 100, 115, 130, 150]);
const glassDefaults = { enabled: true, blur: 12, gloss: 80, sidebar: false, titlebar: false, topFade: true };
const glassFields = { "glass-enabled": "enabled", "glass-blur": "blur", "glass-gloss": "gloss",
  "glass-sidebar": "sidebar", "glass-titlebar": "titlebar", "glass-top-fade": "topFade" };
// The watcher, the embedded inspector and the native inspector share this
// sparse format. A missing field follows the global material. Never accept
// arbitrary CSS names or values from a renderer or a settings file.
const glassRegions = ["sidebar", "menu", "titlebar", "composer", "assistant", "user"];
const chromeRegions = ["menu", "titlebar", "sidebar"];
const regionFields = ["enabled", "blur", "gloss", "transparency"];
function regionSetting(kind) {
  if (typeof kind !== "string" || kind.length > 36) return null;
  const parts = kind.split("-");
  if (parts.length !== 3 || parts[0] !== "region" || !glassRegions.includes(parts[1]) ||
      !(regionFields.includes(parts[2]) || parts[2] === "reset" ||
        (parts[1] === "composer" && parts[2] === "breathing"))) return null;
  return { area: parts[1], field: parts[2] };
}
function validRegionNumber(field, n) {
  return Number.isInteger(n) && n >= 0 && n <= ((field === "enabled" || field === "breathing") ? 1 : field === "blur" ? 24 : 100);
}
function readRegions(source) {
  const regions = {};
  if (!source || typeof source !== "object" || Array.isArray(source)) return regions;
  for (const area of glassRegions) {
    const item = source[area];
    if (!item || typeof item !== "object" || Array.isArray(item)) continue;
    const overrides = {};
    for (const field of area === "composer" ? [...regionFields, "breathing"] : regionFields) {
      if (field === "enabled" || field === "breathing" ? typeof item[field] === "boolean" : validRegionNumber(field, item[field])) {
        overrides[field] = item[field];
      }
    }
    if (Object.keys(overrides).length) regions[area] = overrides;
  }
  return regions;
}
// Also stringified into the isolated controls closure for optimistic previews.
function applyRegion(glass, area, field, value) {
  const regions = { ...glass.regions };
  const row = { ...regions[area] };
  if (field === "reset") delete regions[area];
  else {
    if (value === -1) delete row[field];
    else row[field] = field === "enabled" || field === "breathing" ? Boolean(value) : value;
    if (Object.keys(row).length) regions[area] = row;
    else delete regions[area];
  }
  if (Object.keys(regions).length) glass.regions = regions;
  else delete glass.regions;
}
const effectRanges = { blur: [0, 24], brightness: [25, 175], contrast: [50, 150], saturation: [0, 200], dim: [0, 80], flip: [0, 1] };
const effectDefaults = { blur: 0, brightness: 100, contrast: 100, saturation: 100, dim: 0, flip: 0 };
const themeCommands = new Map([
  ["set-reveal", "SetReveal"],
  ["set-transparency", "SetPanelTransparency"],
  ["set-fit", "SetWallpaperFraming"],
  ["set-zoom", "SetWallpaperFraming"],
  ["set-x", "SetWallpaperFraming"],
  ["set-y", "SetWallpaperFraming"],
  ["reset-framing", "SetWallpaperFraming"],
]);
const runProcess = promisify(execFile);
export const studioDefaults = Object.freeze({ paused: false, focused: false });

const workspaceOperations = new Set(["list", "refresh", "status", "covers", "apply", "next", "next-active", "clear",
  "select", "sort", "widget", "auto", "save", "sync-lists", "delete", "favorite", "favorite-auto",
  "favorite-next", "favorite-playback", "playlist-playback", "show"]);

export function requestStudioWorkspace(request) {
  if (!workspaceOperations.has(request?.operation)) throw new Error("壁纸操作无效");
  return sendStudioRequest(request, false);
}

export function requestStudioCovers(request) {
  if (request?.operation !== "covers") throw new Error("封面操作无效");
  return sendStudioRequest(request, true);
}

function sendStudioRequest(request, coversOnly) {
  const payload = Buffer.from(JSON.stringify(request), "utf8");
  if (payload.length < 1 || payload.length > 50_000) throw new Error("壁纸请求超出限制");
  // The manager serves one request per pipe at a time. Serialize locally,
  // but let gallery covers and commands progress independently.
  const lane = coversOnly ? coverLane : workspaceLane;
  if (lane.size >= 32) return Promise.reject(new Error("Studio 正忙，请稍后重试"));
  const deadline = performance.now() + 36000;
  lane.size++;
  const next = lane.tail.then(async () => {
    const expires = Math.min(deadline, performance.now() + 2400);
    for (let attempt = 0; ; attempt++) {
      if (performance.now() >= deadline) throw new Error("Studio 管理器响应超时");
      try { return await exchangeStudioFrame(payload, coversOnly, deadline); }
      catch (error) {
        // Only a failed connect is safe to repeat. A write may already have
        // advanced the playlist, even if no reply made it back.
        if (!error.connectCode) throw error;
        const pause = Math.min(180, 12 * 2 ** Math.min(attempt, 4));
        if (performance.now() + pause >= expires) {
          throw new Error(error.connectCode === "EBUSY" ? "Studio 正忙，请稍后重试" :
            "暂时无法连接 Studio，请确认管理器正在运行后刷新");
        }
        await delay(pause);
      }
    }
  });
  const release = () => { lane.size--; };
  lane.tail = next.then(release, release);
  return next;
}

const workspaceLane = { tail: Promise.resolve(), size: 0 };
const coverLane = { tail: Promise.resolve(), size: 0 };

function exchangeStudioFrame(payload, coversOnly, deadline) {
  const prefix = Buffer.alloc(4);
  prefix.writeUInt32LE(payload.length);
  return new Promise((resolve, reject) => {
    const socket = createConnection(coversOnly ? String.raw`\\.\pipe\CodexSkinStudio.Covers.v1` : String.raw`\\.\pipe\CodexSkinStudio.Workspace.v1`);
    let parts = [];
    let total = 0;
    let settled = false;
    const settle = (error, data) => {
      if (settled) return;
      settled = true;
      clearTimeout(timeout);
      socket.destroy();
      if (error) reject(error);
      else resolve(data);
    };
    let connected = false;
    const timeout = setTimeout(() => settle(new Error("Studio 管理器响应超时")), Math.max(1, deadline - performance.now()));
    socket.once("connect", () => {
      if (settled) return;
      connected = true;
      socket.write(Buffer.concat([prefix, payload]));
    });
    socket.once("error", (error) => {
      if (!connected && ["ENOENT", "EBUSY", "ECONNREFUSED", "EAGAIN"].includes(error.code)) {
        settle(Object.assign(new Error("Studio 连接暂不可用"), { connectCode: error.code }));
      } else {
        settle(new Error(connected ? "Studio 连接中断，请刷新确认操作结果" : "无法连接 Studio，请检查访问权限"));
      }
    });
    socket.once("end", () => settle(new Error("Studio 管理器尚未完成响应")));
    socket.on("data", (chunk) => {
      parts.push(chunk);
      total += chunk.length;
      if (total > 1_500_004) return settle(new Error("壁纸数据超出限制"));
      if (total < 4) return;
      const first = parts[0].length >= 4 ? parts[0] : Buffer.concat(parts, total);
      const bytes = first.readUInt32LE();
      if (!bytes || bytes > 1_500_000) return settle(new Error("壁纸数据无效"));
      if (total < bytes + 4) return;
      try {
        if (total !== bytes + 4) throw new Error();
        const reply = JSON.parse(Buffer.concat(parts, total).subarray(4).toString("utf8"));
        if (reply?.success === true) settle(null, reply.data);
        else settle(new Error(typeof reply?.error === "string" ? reply.error.slice(0, 180) : "壁纸工作区响应无效"));
      } catch { settle(new Error("壁纸工作区响应无效")); }
    });
  });
}

let hintPending;
let hintSending = false;
export function requestStudioHint(id, operation) {
  if (operation !== undefined) {
    if (!["next", "next-active", "favorite-next"].includes(operation)) return;
    hintPending = { operation };
  } else {
    if (id !== null && (typeof id !== "string" || id.length < 1 || id.length > 64)) return;
    hintPending = { id };
  }
  if (hintSending) return;
  hintSending = true;
  void (async () => {
    while (hintPending !== undefined) {
      const current = hintPending;
      hintPending = undefined;
      const payload = Buffer.from(JSON.stringify(current), "utf8");
      const prefix = Buffer.alloc(4);
      prefix.writeUInt32LE(payload.length);
      await new Promise((resolve) => {
        const socket = createConnection(String.raw`\\.\pipe\CodexSkinStudio.Hint.v1`);
        const timer = setTimeout(() => socket.destroy(), 1500);
        socket.once("connect", () => socket.write(Buffer.concat([prefix, payload])));
        socket.once("data", () => {});
        socket.once("end", () => socket.end());
        socket.once("error", () => {});
        socket.once("close", () => { clearTimeout(timer); resolve(); });
      });
    }
    hintSending = false;
  })();
}

function normalizeAction(action) {
  if (actions.has(action)) return action;
  if (!action || typeof action !== "object" || typeof action.kind !== "string" || !Number.isInteger(action.value)) return null;
  const { kind, value } = action;
  const region = regionSetting(kind);
  if (region) {
    const valid = region.field === "reset" ? value === 0 : value === -1 || validRegionNumber(region.field, value);
    return valid ? { kind, value } : null;
  }
  if (["reset-framing", "reset-filters", "reset-glass"].includes(kind)) return value === 0 ? { kind, value } : null;
  const effect = typeof kind === "string" && kind.startsWith("effect-") ? kind.slice(7) : "";
  if (Object.hasOwn(effectRanges, effect)) {
    const [min, max] = effectRanges[effect];
    return value >= min && value <= max ? { kind, value } : null;
  }
  const allowed = kind === "set-panel-scale" ? panelScales.has(value)
    : kind === "palette-mode" ? value >= 0 && value <= 3
    : kind === "scene-performance" ? value >= 0 && value <= 4
    : kind === "accent-color" ? value >= -1 && value <= 0xffffff
    : kind === "scene-fps" ? [15, 24, 30, 45, 60].includes(value)
    : kind === "scene-resolution" ? [0, 360, 480, 540, 720, 900, 1080, 1440, 2160].includes(value)
    : ["glass-enabled", "glass-chrome", "glass-sidebar", "glass-titlebar", "glass-top-fade"].includes(kind) ? value === 0 || value === 1
    : kind === "glass-blur" ? value >= 0 && value <= 24
    : kind === "glass-gloss" ? value >= 0 && value <= 100
    : kind === "set-fit" ? value === 0 || value === 1
    : kind === "set-zoom" ? value >= 100 && value <= 300
    : themeCommands.has(kind) && value >= 0 && value <= 100;
  if (allowed) return { kind, value };
  return null;
}

async function verifyManagedFile(file, limit = 1024) {
  const directory = path.dirname(file);
  if (path.relative(directory, await fs.realpath(directory)) !== "") {
    throw new Error("Studio settings directory cannot be a link");
  }
  const stats = await fs.lstat(file).catch((error) => {
    if (error.code === "ENOENT") return null;
    throw error;
  });
  if (stats && (!stats.isFile() || stats.size > limit)) {
    throw new Error("Studio settings must be a small regular file");
  }
  return stats;
}

export async function readInstalledCodexUpdate(pauseFile, browserId) {
  const file = path.join(path.dirname(pauseFile), "studio-codex-update.json");
  let handle;
  try {
    if (!await verifyManagedFile(file)) return null;
    handle = await fs.open(file, "r");
    const bytes = Buffer.alloc(513);
    const { bytesRead } = await handle.read(bytes, 0, bytes.length, 0);
    if (!bytesRead || bytesRead === bytes.length) return null;
    const value = JSON.parse(bytes.toString("utf8", 0, bytesRead).replace(/^\uFEFF/, ""));
    const version = /^(?:0|[1-9]\d{0,4})(?:\.(?:0|[1-9]\d{0,4})){3}$/;
    if (typeof browserId !== "string" || !browserId || value?.browserId !== browserId ||
        value.available !== true || ![value.runningVersion, value.installedVersion].every(
      v => typeof v === "string" && version.test(v) && v.split(".").every(n => Number(n) <= 65535))) return null;
    const running = value.runningVersion.split(".").map(Number);
    const installed = value.installedVersion.split(".").map(Number);
    const difference = installed.findIndex((n, i) => n !== running[i]);
    if (difference < 0 || installed[difference] < running[difference]) return null;
    return { available: true, runningVersion: value.runningVersion, installedVersion: value.installedVersion };
  } catch { return null; }
  finally { await handle?.close(); }
}

async function readStudioDefaults(pauseFile, editing = null) {
  if (!pauseFile) return studioDefaults;
  const file = path.join(path.dirname(pauseFile), "studio-appearance.json");
  if (!await verifyManagedFile(file)) return studioDefaults;
  let saved;
  try { saved = JSON.parse((await fs.readFile(file, "utf8")).replace(/^\uFEFF/, "")); }
  catch (error) { if (!(error instanceof SyntaxError)) throw error; }
  if (saved?.version !== 1) {
    // Rendering can use defaults. A pause, resume or mode change must never
    // replace a partially written or newer settings file with those defaults.
    if (editing) throw new Error("无法读取当前版本的外观设置，已保留原文件。");
    return studioDefaults;
  }
  if (editing) editing.original = saved;
  const value = { paused: saved.paused === true, focused: saved.focused === true };
  if (panelScales.has(saved.panelScale)) value.panelScale = saved.panelScale;
  if ([0, 1, 2, 3].includes(saved.paletteMode)) value.paletteMode = saved.paletteMode;
  if ([15, 24, 30, 45, 60].includes(saved.sceneFps)) value.sceneFps = saved.sceneFps;
  if ([0, 1, 2, 3, 4].includes(saved.scenePerformance)) value.scenePerformance = saved.scenePerformance;
  if ([0, 360, 480, 540, 720, 900, 1080, 1440, 2160].includes(saved.sceneResolution)) value.sceneResolution = saved.sceneResolution;
  // Older builds stored the global FPS cap separately from the mode ceiling.
  if (value.sceneResolution == null && [2, 3].includes(value.scenePerformance)) {
    value.sceneFps = Math.min(value.sceneFps ?? 60, value.scenePerformance === 2 ? 30 : 15);
    value.sceneResolution = value.scenePerformance === 2 ? 1080 : 720;
  }
  const glass = saved.glass;
  if (glass && typeof glass.enabled === "boolean" && Number.isInteger(glass.blur) && glass.blur >= 0 && glass.blur <= 24 &&
      Number.isInteger(glass.gloss) && glass.gloss >= 0 && glass.gloss <= 100 && typeof glass.sidebar === "boolean") {
    value.glass = { enabled: glass.enabled, blur: glass.blur, gloss: glass.gloss, sidebar: glass.sidebar,
      topFade: glass.topFade !== false,
      ...(typeof glass.titlebar === "boolean" ? { titlebar: glass.titlebar } : {}) };
    const regions = readRegions(glass.regions);
    if (Object.keys(regions).length) value.glass.regions = regions;
  }
  if (saved.effects && typeof saved.effects === "object") {
    value.effects = Object.fromEntries(Object.entries(effectRanges).map(([field, [min, max]]) => {
      const setting = saved.effects[field];
      return [field, Number.isInteger(setting) && setting >= min && setting <= max ? setting : effectDefaults[field]];
    }));
  }
  return value;
}

async function writeManagedFile(file, content, limit = 1024) {
  if (Buffer.byteLength(content) > limit) throw new Error("Studio settings exceed the size limit");
  await verifyManagedFile(file, limit);
  const temporary = `${file}.${randomUUID()}.tmp`;
  const handle = await fs.open(temporary, "wx", 0o600);
  try {
    try { await handle.writeFile(content); }
    finally { await handle.close(); }
    await fs.rename(temporary, file);
  } finally {
    await fs.rm(temporary, { force: true });
  }
}

// The native inspector and this watcher share a sparse, bounded map of integer
// settings. Key by original media (or saved theme), never by a temporary poster.
// The pre-upgrade appearance stays intact as the default for unedited pictures.
const lookLimit = 2048;
const validIdentity = identity => typeof identity === "string" && /^[\da-f]{64}$/.test(identity);
export function studioWallpaperIdentity(theme) {
  if (validIdentity(theme?.wallpaperFramingIdentity)) return theme.wallpaperFramingIdentity;
  const id = typeof theme?.id === "string" && theme.id.length <= 80 && theme.id ? theme.id : "custom";
  return createHash("sha256").update("theme:" + id).digest("hex");
}

async function studioSettingsDirectory(pauseFile, folder) {
  const root = path.dirname(pauseFile);
  const dir = path.join(root, folder);
  if (path.relative(root, await fs.realpath(root))) throw new Error("Redirected Studio settings");
  await fs.mkdir(dir, { mode: 0o700 }).catch(error => { if (error.code !== "EEXIST") throw error; });
  if (!(await fs.lstat(dir)).isDirectory() || path.relative(dir, await fs.realpath(dir))) {
    throw new Error("Redirected wallpaper settings");
  }
  return dir;
}

export function studioLooksDirectory(pauseFile) {
  return studioSettingsDirectory(pauseFile, "wallpaper-appearance");
}

// Read the actual switches through the manager's existing workspace
// channel. A rename or deletion is just a signal, never a settings payload.
export async function watchStudioWidgets(pauseFile, activeIdentity, notify) {
  const dir = await studioSettingsDirectory(pauseFile, "scene-widgets");
  const watcher = watch(dir, (_, name) => {
    const identity = activeIdentity();
    if (validIdentity(identity) && (!name || name.toLowerCase() === identity + ".json")) notify();
  });
  watcher.on("error", () => watcher.close());
  return watcher;
}

function lookPath(pauseFile, identity) {
  if (!validIdentity(identity)) throw new Error("Invalid wallpaper identity");
  return path.join(path.dirname(pauseFile), "wallpaper-appearance", identity + ".json");
}
function isLookField(kind) {
  return kind === "accent-color" || kind === "palette-mode" || kind === "set-reveal" || kind === "set-transparency" ||
    Object.hasOwn(glassFields, kind) || (kind.startsWith("effect-") && Object.hasOwn(effectRanges, kind.slice(7))) ||
    Boolean(regionSetting(kind) && !kind.endsWith("-reset"));
}
async function readLook(file) {
  let handle;
  try {
    if (!await verifyManagedFile(file, lookLimit)) return {};
    handle = await fs.open(file, "r");
    const bytes = Buffer.alloc(lookLimit + 1);
    const { bytesRead } = await handle.read(bytes, 0, bytes.length, 0);
    if (!bytesRead || bytesRead > lookLimit) throw new Error("Invalid wallpaper settings length");
    const raw = JSON.parse(bytes.toString("utf8", 0, bytesRead));
    if (raw?.version !== 1 || Object.keys(raw).length !== 2 ||
        !raw.settings || typeof raw.settings !== "object" || Array.isArray(raw.settings)) {
      throw new Error("Invalid wallpaper settings");
    }
    for (const [kind, value] of Object.entries(raw.settings)) {
      if (!isLookField(kind) || !normalizeAction({ kind, value })) throw new Error("Invalid wallpaper setting");
    }
    return raw.settings;
  } catch (error) {
    if (error.code === "ENOENT") return {};
    throw error;
  } finally { await handle?.close(); }
}

function mergeLook(base, settings) {
  const value = { ...base };
  for (const [kind, n] of Object.entries(settings)) {
    if (kind === "palette-mode") value.paletteMode = n;
    else if (kind === "accent-color" && n >= 0) value.accentColor = "#" + n.toString(16).toUpperCase().padStart(6, "0");
    else if (kind === "set-reveal") value.reveal = n;
    else if (kind === "set-transparency") value.transparency = n;
    else if (kind.startsWith("effect-")) value.effects = { ...(value.effects ?? effectDefaults), [kind.slice(7)]: n };
    else if (Object.hasOwn(glassFields, kind)) {
      const field = glassFields[kind];
      value.glass = { ...(value.glass ?? glassDefaults), [field]: typeof glassDefaults[field] === "boolean" ? Boolean(n) : n };
    } else if (kind.startsWith("region-")) {
      const { area, field } = regionSetting(kind);
      value.glass = { ...(value.glass ?? glassDefaults) };
      applyRegion(value.glass, area, field, n);
    }
  }
  return value;
}

export async function readStudioPreferences(pauseFile, identity = null) {
  const base = await readStudioDefaults(pauseFile);
  if (!pauseFile || identity === null) return base;
  return mergeLook(base, await readLook(lookPath(pauseFile, identity)));
}

async function saveLook(pauseFile, identity, { kind, value }) {
  const file = lookPath(pauseFile, identity);
  await studioLooksDirectory(pauseFile);
  const lock = file + ".lock";
  let handle;
  for (let attempt = 0; ; attempt++) {
    try { handle = await fs.open(lock, "wx", 0o600); break; }
    catch (error) {
      if (!["EEXIST", "EACCES", "EPERM"].includes(error.code) || attempt === 30) throw error;
      // Native leases delete on close. A killed Node process can leave an
      // empty lease behind. Never follow a link or remove a non-empty file.
      if (!attempt && error.code === "EEXIST") {
        const info = await fs.lstat(lock).catch(() => null);
        if (info?.isFile() && !info.size && Date.now() - info.mtimeMs > 10 * 60_000) {
          await fs.unlink(lock).catch(() => {});
        }
      }
    }
    await delay(12);
  }
  try {
    // On Windows a reader can briefly deny a rename or final deletion.
    // Keep the same lease and validate the destination afresh on every retry.
    for (let attempt = 0; ; attempt++) {
      try { return await saveLocked(); }
      catch (error) {
        if (attempt >= 5 || !["EPERM", "EBUSY", "EACCES"].includes(error.code)) throw error;
        await delay(5 << attempt);
      }
    }
  } finally {
    await handle.close();
    await fs.unlink(lock);
  }
  async function saveLocked() {
    const [base, settings] = await Promise.all([readStudioDefaults(pauseFile), readLook(file)]);
    const before = JSON.stringify(settings);
    // One lease and one replacement. Only the three existing overrides
    // persist, so a later single-region edit always wins.
    if (kind === "glass-chrome") {
      for (const area of chromeRegions) settings["region-" + area + "-enabled"] = value;
    } else if (kind === "reset-glass") {
      for (const [key, field] of Object.entries(glassFields)) settings[key] = Number(glassDefaults[field]);
    } else if (kind === "reset-filters") {
      for (const field of ["blur", "brightness", "contrast", "saturation"]) settings["effect-" + field] = effectDefaults[field];
    } else if (regionSetting(kind)?.field === "reset") {
      for (const field of [...regionFields, ...(kind === "region-composer-reset" ? ["breathing"] : [])]) {
        settings[kind.slice(0, -5) + field] = -1;
      }
    } else {
      settings[kind] = value;
      if (kind === "accent-color" && value >= 0 && (settings["palette-mode"] ?? base.paletteMode) === 1) settings["palette-mode"] = 0;
      if ((kind === "accent-color" && value < 0) || (kind === "palette-mode" && value === 1)) delete settings["accent-color"];
    }
    if (before !== JSON.stringify(settings)) {
      if (Object.keys(settings).length === 0) await fs.unlink(file);
      else await writeManagedFile(file, JSON.stringify({ version: 1, settings }), lookLimit);
    }
    return mergeLook(base, settings);
  }
}

export async function applyStudioAction(pauseFile, action, identity = null) {
  action = normalizeAction(action);
  if (!pauseFile || !action || (identity !== null && !validIdentity(identity)) ||
      (action.kind === "accent-color" && !identity)) throw new Error("Unknown Studio action");
  if (action === "restore") {
    await writeManagedFile(pauseFile, "paused\r\n");
    return studioDefaults;
  }
  if (identity && typeof action === "object" && (isLookField(action.kind) ||
      ["glass-chrome", "reset-glass", "reset-filters"].includes(action.kind) || regionSetting(action.kind)?.field === "reset")) {
    return saveLook(pauseFile, identity, action);
  }
  if (themeCommands.has(action.kind)) {
    const powershell = path.join(process.env.SystemRoot, "System32", "WindowsPowerShell", "v1.0", "powershell.exe");
    const script = fileURLToPath(new URL("./manager-command.ps1", import.meta.url));
    const argumentsForAction = action.kind === "reset-framing"
      ? ["-FramingMode", "cover", "-FramingZoom", "1", "-FramingX", "0.5", "-FramingY", "0.5"]
      : action.kind === "set-fit" ? ["-FramingMode", action.value ? "contain" : "cover"]
      : action.kind === "set-zoom" ? ["-FramingZoom", String(action.value / 100)]
      : action.kind === "set-x" ? ["-FramingX", String(action.value / 100)]
      : action.kind === "set-y" ? ["-FramingY", String(action.value / 100)]
      : ["-Percent", String(action.value)];
    await runProcess(powershell, [
      "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "RemoteSigned", "-File", script,
      "-Action", themeCommands.get(action.kind), ...argumentsForAction, "-StateRoot", path.dirname(pauseFile),
      ...(identity ? ["-ExpectedWallpaperIdentity", identity] : []),
    ], { windowsHide: true, timeout: 10000, maxBuffer: 64 * 1024 });
    return readStudioPreferences(pauseFile, identity);
  }
  const file = path.join(path.dirname(pauseFile), "studio-appearance.json");
  const lockDirectory = `${file}.lock`;
  await verifyManagedFile(file);
  for (let attempt = 0; ; attempt++) {
    try { await fs.mkdir(lockDirectory); break; }
    catch (error) { if (error.code !== "EEXIST" || attempt === 10) throw error; }
    await delay(40);
  }
  try {
    const editing = {};
    const value = { ...await readStudioDefaults(pauseFile, editing) };
    if (action === "pause" || action === "resume") value.paused = action === "pause";
    else if (action.kind === "set-panel-scale") value.panelScale = action.value;
    else if (action.kind === "palette-mode") value.paletteMode = action.value;
    else if (action.kind === "scene-fps" || action.kind === "scene-resolution") {
      value.sceneFps ??= 60;
      value.sceneResolution ??= 0;
      if (action.kind === "scene-fps") value.sceneFps = action.value;
      else value.sceneResolution = action.value;
      value.scenePerformance = 4;
    }
    else if (action.kind === "scene-performance") {
      value.scenePerformance = action.value;
      const preset = [[60, 0], [60, 0], [30, 1080], [15, 720]][action.value];
      if (preset) [value.sceneFps, value.sceneResolution] = preset;
    }
    else if (action.kind === "reset-filters") {
      value.effects = { ...effectDefaults, dim: value.effects?.dim ?? 0, flip: value.effects?.flip ?? 0 };
    }
    else if (action.kind === "reset-glass") {
      value.glass = { ...glassDefaults, ...(value.glass?.regions ? { regions: value.glass.regions } : {}) };
    }
    else if (action.kind === "glass-chrome") {
      value.glass = { ...(value.glass ?? glassDefaults) };
      for (const area of chromeRegions) applyRegion(value.glass, area, "enabled", action.value);
    }
    else if (regionSetting(action.kind)) {
      const { area, field } = regionSetting(action.kind);
      value.glass = { ...(value.glass ?? glassDefaults) };
      applyRegion(value.glass, area, field, action.value);
    }
    else if (Object.hasOwn(glassFields, action.kind)) {
      const field = glassFields[action.kind];
      value.glass = { ...(value.glass ?? glassDefaults),
        [field]: typeof glassDefaults[field] === "boolean" ? Boolean(action.value) : action.value };
    }
    else if (action.kind?.startsWith("effect-")) {
      value.effects = { ...(value.effects ?? effectDefaults), [action.kind.slice(7)]: action.value };
    }
    else value.focused = action === "focus";
    await writeManagedFile(file, JSON.stringify({ ...editing.original, version: 1, ...value }));
    return identity ? mergeLook(value, await readLook(lookPath(pauseFile, identity))) : value;
  } finally {
    await fs.rmdir(lockDirectory);
  }
}

export function prepareImage(session, dataUrl, stageRevision = null) {
  if (!dataUrl) return Promise.resolve(true);
  return session.evaluate(`(async () => {
    const data = ${JSON.stringify(dataUrl)};
    const revision = ${JSON.stringify(stageRevision)};
    const state = window.__CODEX_DREAM_SKIN_STATE__;
    if (revision && state?.prepareStudioArtwork) return state.prepareStudioArtwork(revision, data);
    const image = new Image();
    image.src = data;
    let timer;
    try {
      return await Promise.race([
        image.decode().then(() => image.naturalWidth > 0 && image.naturalHeight > 0),
        new Promise((resolve) => { timer = setTimeout(() => resolve(false), 2500); }),
      ]);
    } catch { return false; }
    finally { clearTimeout(timer); }
  })()`);
}

export async function beginVideoStage(session, revision, expectedSize) {
  await session.evaluate(`(() => {
    const key = ${JSON.stringify(stageKey)};
    window[key]?.dispose?.();
    let input = null;
    let objectUrl = null;
    let probe = null;
    let decoded = false;
    let timer;
    const releaseProbe = () => {
      if (!probe) return;
      probe.removeAttribute('src');
      probe.load();
      probe = null;
    };
    async function decode(blob) {
      objectUrl = URL.createObjectURL(blob);
      probe = document.createElement('video');
      probe.muted = true;
      probe.preload = 'auto';
      let readyTimer;
      try {
        const readiness = new Promise((resolve) => {
          probe.addEventListener('loadeddata', () => resolve(probe.videoWidth > 0), {once: true});
          probe.addEventListener('error', () => resolve(false), {once: true});
          readyTimer = setTimeout(() => resolve(false), 4500);
        });
        probe.src = objectUrl;
        decoded = await readiness && window[key] === stage;
        return decoded;
      } finally {
        clearTimeout(readyTimer);
        if (!decoded) releaseProbe();
      }
    }
    const stage = {
      beginMedia({mime, size}) {
        if (input || objectUrl || !['video/mp4', 'video/webm'].includes(mime) ||
            !Number.isSafeInteger(size) || size < 1 || size !== ${JSON.stringify(expectedSize)}) return false;
        // Stream directly into the browser's blob store. Retaining every
        // decoded chunk and then constructing one Blob doubles the video
        // buffer at commit time, just as the decoder also needs memory.
        const transfer = { mime, size, received: 0, sealed: false };
        const stream = new ReadableStream({ start(controller) { transfer.writer = controller; } });
        transfer.result = new Response(stream, { headers: { 'Content-Type': mime } })
          .blob().catch(() => null);
        input = transfer;
        return true;
      },
      appendMedia(encoded) {
        if (!input || input.sealed || typeof encoded !== 'string' || encoded.length > 1024 * 1024) return false;
        try {
          const bytes = typeof Uint8Array.fromBase64 === 'function' ? Uint8Array.fromBase64(encoded)
            : Uint8Array.from(atob(encoded), byte => byte.charCodeAt(0));
          if (!bytes.length || input.received + bytes.length > input.size) return false;
          input.writer.enqueue(bytes);
          input.received += bytes.length;
          return true;
        } catch { return false; }
      },
      // Sibling windows in the same storage partition can obtain the original
      // bytes directly from Chromium. Never fetch a network or file URL, or
      // share the URL that the other window will eventually revoke.
      async copyMedia(url, mime) {
        if (input || objectUrl || !['video/mp4', 'video/webm'].includes(mime) ||
            typeof url !== 'string' || url.length > 256 || location.origin === 'null' ||
            !url.startsWith('blob:' + location.origin + '/')) return false;
        try {
          const address = new URL(url);
          if (address.protocol !== 'blob:' || address.origin !== location.origin ||
              address.search || address.hash) return false;
          const response = await fetch(address, { mode: 'same-origin', credentials: 'omit',
            redirect: 'error', signal: AbortSignal.timeout(900) });
          const size = ${JSON.stringify(expectedSize)};
          if (!response.ok || response.headers.get('content-length') !== String(size) ||
              response.headers.get('content-type') !== mime) return false;
          const blob = await response.blob();
          if (window[key] !== stage || input || objectUrl || blob.size !== size || blob.type !== mime) return false;
          return await decode(blob);
        } catch { return false; }
      },
      async commitMedia() {
        if (!input || input.sealed || input.received !== input.size || objectUrl) return false;
        const transfer = input;
        transfer.sealed = true;
        transfer.writer.close();
        const blob = await transfer.result;
        if (window[key] !== stage || input !== transfer || !blob ||
            blob.size !== transfer.size || blob.type !== transfer.mime) return false;
        input = null;
        return decode(blob);
      },
      take(revision) {
        if (revision !== ${JSON.stringify(revision)} || !decoded || !objectUrl || !probe) return null;
        const result = { url: objectUrl, element: probe };
        objectUrl = null;
        probe = null;
        stage.dispose();
        return result;
      },
      dispose() {
        clearTimeout(timer);
        releaseProbe();
        if (objectUrl) URL.revokeObjectURL(objectUrl);
        objectUrl = null;
        if (input && !input.sealed) input.writer.error(new Error('Video transfer cancelled'));
        input = null;
        if (window[key] === stage) delete window[key];
      },
    };
    timer = setTimeout(() => stage.dispose(), 60000);
    window[key] = stage;
  })()`);
  return `window.${stageKey}`;
}

export function disposeVideoStage(session) {
  return session.evaluate(`window.${stageKey}?.dispose?.()`);
}

// The source includes the complete UI and its styles. Reuse an existing mount while
// its version, window, menubar and native action row are still current.
const mountedControls = new WeakMap();
export async function mountControls(session, source, preferences, widgetRevision = 0) {
  const previous = mountedControls.get(session);
  const wallpaperIdentity = preferences.wallpaperIdentity;
  if (previous?.source === source) {
    const changed = previous.widgetRevision !== widgetRevision || previous.wallpaperIdentity !== wallpaperIdentity;
    const current = await session.evaluate(`(() => {
      const view = window.${controlsKey};
      if (!view || view.version !== ${JSON.stringify(previous.version)} || !view.isCurrent()) return false;
      view.update(${JSON.stringify(preferences)});
      view.pollWorkspace?.(${changed});
      return true;
    })()`);
    if (current) {
      previous.widgetRevision = widgetRevision;
      previous.wallpaperIdentity = wallpaperIdentity;
      return true;
    }
  }
  const version = previous?.source === source ? previous.version
    : createHash("sha256").update("studio-controls-v3\n").update(source).digest("hex");
  const ready = await session.evaluate(`(() => {
    const key = ${JSON.stringify(controlsKey)};
    const version = ${JSON.stringify(version)};
    const visible = (element) => {
      const box = element.getBoundingClientRect();
      return box.width > 0 && box.height > 0 && getComputedStyle(element).visibility === 'visible';
    };
    const locate = () => {
      const bars = [...document.querySelectorAll(${JSON.stringify(applicationMenubar)})].filter(visible);
      if (bars.length === 1) {
        const bar = bars[0];
        const triggers = [...bar.children].filter((child) =>
          child.matches('button[role="menuitem"][aria-haspopup="menu"]') && visible(child));
        if (triggers.length) {
          const help = triggers.find((button) => /^(?:帮助|幫助|说明|說明|Help)$/i.test(button.textContent.trim()));
          return { anchor: bar, before: help ?? null, inMenubar: true };
        }
      }
      const slots = [...document.querySelectorAll(${JSON.stringify(`${titlebar} > [data-app-shell-header-slot="start"]`)})].filter(visible);
      if (slots.length !== 1) return null;
      const slot = slots[0];
      // A bare grid item creates a new row in Codex. Use its existing action row.
      const anchor = getComputedStyle(slot).display === 'grid'
        ? slot.querySelector(':scope > * > .no-drag.pointer-events-auto') : slot;
      return anchor ? { anchor, before: null, inMenubar: false } : null;
    };
    const placement = locate();
    const anchor = placement?.anchor;
    const previous = window[key];
    if (!anchor || previous?.version !== version || previous.anchor !== anchor || !previous.isCurrent()) previous?.destroy();
    const preferences = ${JSON.stringify(preferences)};
    window.${rendererKey}?.setStudioPlayback?.(preferences);
    if (!anchor) {
      const target = window.${rendererKey};
      target?.setStudioGlass?.({ ...${JSON.stringify(glassDefaults)}, ...preferences.glass });
      target?.setStudioPaletteMode?.(preferences.paletteMode ?? 0, preferences.accentColor ?? null);
      target?.setStudioEffects?.({ ...${JSON.stringify(effectDefaults)}, ...preferences.effects });
      if (preferences.wallpaperIdentity && Number.isFinite(preferences.reveal)) {
        target?.setWallpaperPresentation?.({ framing: preferences.framing, opacity: preferences.reveal / 100,
          transparency: preferences.transparency ?? null }, true);
      }
      return false;
    }
    if (window[key]) { window[key].update(preferences); return true; }
    const create = (() => {
      const scope = {};
      (function (globalThis) { ${source}\n }).call(undefined, scope);
      return scope.createStudioAppearance;
    })();
    let selected = preferences;
    let lastControls = JSON.stringify(selected);
    let lastRenderer = window.${rendererKey};
    let pending = null;
    const channels = { workspace: null, covers: null };
    function submit(channel, request) {
      return new Promise((resolve, reject) => {
        if (channels[channel]) { reject(new Error('正在处理上一个壁纸操作')); return; }
        const timer = setTimeout(() => {
          channels[channel] = null;
          reject(new Error('Studio 管理器响应超时'));
        }, 38000);
        channels[channel] = { request, resolve, reject, timer, sent: false };
        console.debug('skin-studio:request-ready');
      });
    }
    let hint;
    const preview = new Map();
    let previewFrame = 0;
    const defaults = ${JSON.stringify(glassDefaults)};
    const effectDefaults = ${JSON.stringify(effectDefaults)};
    const fields = ${JSON.stringify(glassFields)};
    const glassRegions = ${JSON.stringify(glassRegions)};
    const regionFields = ${JSON.stringify(regionFields)};
    const regional = glassRegions.flatMap(area => [...regionFields, 'reset', ...(area === 'composer' ? ['breathing'] : [])].map(field => 'region-' + area + '-' + field));
    const applyRegion = ${applyRegion.toString()};
    let dragging = false;
    let fastLayer = null;
    let glassLayer = null;
    let lastPaint = -Infinity;
    let wasFraming = false;
    const readEffects = () => {
      const effects = { ...effectDefaults, ...selected.effects };
      for (const [kind, value] of preview) if (kind.startsWith('effect-')) effects[kind.slice(7)] = value;
      return effects;
    };
    const syncPalette = renderer => {
      const rgb = preview.get('accent-color');
      const mode = preview.get('palette-mode') ?? selected.paletteMode ?? 0;
      const color = rgb == null ? selected.accentColor ?? null :
        rgb < 0 ? null : '#' + rgb.toString(16).padStart(6, '0').toUpperCase();
      renderer?.setStudioPaletteMode?.(mode === 1 && rgb >= 0 ? 0 : mode, color);
    };
    const syncGlass = () => {
      const glass = { ...defaults, ...selected.glass };
      for (const [kind, value] of preview) {
        const field = fields[kind];
        if (field) glass[field] = typeof defaults[field] === 'boolean' ? Boolean(value) : value;
        if (regional.includes(kind)) {
          const [, area, property] = kind.split('-');
          applyRegion(glass, area, property, value);
        }
      }
      const renderer = window.${rendererKey};
      renderer?.setStudioGlass?.(glass);
      syncPalette(renderer);
      renderer?.setStudioEffects?.(readEffects());
    };
    let presentedRenderer;
    let presented;
    const syncPresentation = () => {
      const renderer = window.${rendererKey};
      if (!renderer || !selected.wallpaperIdentity || !Number.isFinite(selected.reveal)) return;
      // A color or glass change must not reapply the crop, reload media or
      // discard an active drag. A new renderer still needs its initial look.
      const signature = [selected.wallpaperIdentity, selected.reveal, selected.transparency,
        selected.framing?.mode, selected.framing?.zoom, selected.framing?.x, selected.framing?.y].join('|');
      if (renderer === presentedRenderer && signature === presented) return;
      renderer.setWallpaperPresentation?.({ framing: selected.framing ?? null,
        opacity: selected.reveal / 100, transparency: selected.transparency ?? null });
      presentedRenderer = renderer;
      presented = signature;
    };
    const paint = (time) => {
      previewFrame = 0;
      const renderer = window.${rendererKey};
      const framingChanged = ['set-fit','set-zoom','set-x','set-y'].some(key => preview.has(key));
      const isFraming = framingChanged || preview.has('set-reveal') || preview.has('set-transparency');
      let framing = selected.framing;
      if (framingChanged) {
        framing = { x: .5, y: .5, zoom: 1, ...framing, mode: (preview.get('set-fit') ?? selected.fit) === 1 ? 'contain' : 'cover' };
        for (const field of ['x', 'y', 'zoom']) {
          const key = 'set-' + field;
          if (preview.has(key)) framing[field] = preview.get(key) / 100;
        }
        if (framing.mode === 'contain') framing.zoom = 1;
      }
      const presentation = {
        framing, opacity: (preview.get('set-reveal') ?? selected.reveal) / 100,
        transparency: preview.get('set-transparency') ?? selected.transparency ?? null,
      };
      const kinds = [...preview.keys()];
      const material = dragging && kinds.length && kinds.every(kind =>
        kind === 'glass-blur' || kind === 'glass-gloss' || kind === 'set-transparency');
      if (material && renderer?.previewStudioGlass?.({
        blur: preview.get('glass-blur'), gloss: preview.get('glass-gloss'),
        transparency: preview.get('set-transparency'),
      })) {
        if (glassLayer && glassLayer !== renderer) glassLayer.previewStudioGlass(null);
        glassLayer = renderer;
        if (fastLayer) { fastLayer.previewStudioWallpaper(null); fastLayer = null; }
        return;
      }
      if (glassLayer) { glassLayer.previewStudioGlass(null); glassLayer = null; }
      // During a drag only the visible wallpaper needs new pixels. Avoid
      // modifying inherited variables, retinting the shell or remeasuring it.
      if (dragging && Number.isFinite(selected.reveal) && kinds.length &&
          kinds.every(kind => kind.startsWith('effect-') || ['set-fit','set-zoom','set-x','set-y','set-reveal'].includes(kind)) &&
          renderer?.previewStudioWallpaper?.({ ...presentation, effects: readEffects() })) {
        if (fastLayer && fastLayer !== renderer) fastLayer.previewStudioWallpaper(null);
        fastLayer = renderer;
        return;
      }
      // A whole-window tint/blur changes every reading surface. Keep range
      // values synchronous and bound only these expensive paints, never the
      // final pointer-up or cancellation frame.
      const broad = kinds.some(kind => kind.startsWith('glass-') || kind === 'set-transparency');
      if (dragging && broad && time - lastPaint < 28 && !fastLayer) {
        previewFrame = requestAnimationFrame(paint);
        return;
      }
      lastPaint = time ?? -Infinity;
      syncGlass();
      if (Number.isFinite(selected.reveal) && (isFraming || wasFraming)) {
        wasFraming = isFraming;
        renderer?.setWallpaperPresentation?.(presentation, true);
      }
      if (fastLayer) {
        fastLayer.previewStudioWallpaper(null);
        fastLayer = null;
      }
    };
    syncGlass();
    syncPresentation();
    const view = create({
      ...placement,
      // The sampler reads only this renderer's wallpaper, inside the page.
      // Never transfer the live scene canvas used for transitions, or pass
      // image bytes through the Studio action channel.
      getWallpaper() {
        const renderer = window.${rendererKey};
        if (!renderer || renderer !== lastRenderer || !renderer.installToken) return null;
        const scene = document.getElementById("codex-skin-studio-scene");
        const video = document.getElementById("codex-dream-skin-media");
        const layer = scene instanceof HTMLCanvasElement && !scene.hidden && scene.hasAttribute("data-ready") ? scene :
          video instanceof HTMLVideoElement && video.readyState >= 2 ? video : null;
        return { token: renderer.installToken, layer, art: renderer.posterArtUrl || renderer.artUrl };
      },
      getState: () => ({
        ...selected,
        swatches: window.${rendererKey}?.analysis?.swatches,
        glass: selected.glass ?? defaults,
        effects: selected.effects ?? effectDefaults,
        availableActions: ['pause', 'resume', 'focus', 'unfocus', 'restore', 'set-panel-scale', 'palette-mode', 'scene-performance', 'scene-fps', 'scene-resolution', ...Object.keys(fields), ...regional, 'glass-chrome', 'reset-glass',
          ...(selected.wallpaperIdentity ? ['accent-color'] : []),
          ...(Number.isFinite(selected.reveal) ? ['reset-filters', 'reset-framing', 'set-reveal', 'set-transparency', 'set-fit', 'set-zoom', 'set-x', 'set-y',
            ...Object.keys(effectDefaults).map(field => 'effect-' + field)] : [])],
      }),
      onPreview(action, layers = action ? [action] : [], editing = false) {
        dragging = editing;
        preview.clear();
        for (const layer of layers) preview.set(layer.kind, layer.value);
        if (!previewFrame) previewFrame = requestAnimationFrame(paint);
      },
      onWorkspace: request => submit('workspace', request),
      onCovers: request => submit('covers', request),
      onHint(id) {
        hint = id;
        console.debug('skin-studio:request-ready');
      },
      onAction: (action) => new Promise((resolve, reject) => {
        if (pending) { reject(new Error('正在应用上一项设置')); return; }
        const timer = setTimeout(() => {
          pending = null;
          reject(new Error('外观服务未响应'));
        }, 15000);
        // A scene can rotate between choosing a mode and the watcher taking
        // the request. These device settings never write a wallpaper profile.
        const playbackSetting = ['scene-performance', 'scene-fps', 'scene-resolution'].includes(action.kind);
        pending = {action, timer, resolve, reject, sent: false, identity: playbackSetting ? null : selected.wallpaperIdentity};
        console.debug('skin-studio:request-ready');
      }),
    });
    if (!view) return false;
    const settle = (error) => {
      if (!pending) return;
      clearTimeout(pending.timer);
      if (error) pending.reject(new Error(error));
      else pending.resolve();
      pending = null;
    };
    window[key] = {
      anchor,
      version,
      take(receipt) {
        if (!pending || pending.sent) return null;
        pending.sent = true;
        pending.receipt = receipt;
        return pending.action;
      },
      get pendingIdentity() { return pending?.identity; },
      wallpaperTransfer: view.wallpaperTransfer,
      pollWorkspace(changed) { view.pollWorkspace?.(changed); },
      takeWorkspace(channel = 'workspace', receipt = null) {
        const workspace = channels[channel];
        if (!workspace || workspace.sent) return null;
        workspace.sent = true;
        workspace.receipt = receipt;
        return workspace.request;
      },
      takeHint() {
        const value = hint;
        hint = undefined;
        if (value && typeof value === "object") return { operation: value.operation };
        return value === undefined ? null : { id: value };
      },
      finishWorkspace(value, error, channel = 'workspace', receipt = null) {
        const previous = channels[channel];
        if (!previous || (receipt !== null && previous.receipt !== receipt)) return;
        channels[channel] = null;
        clearTimeout(previous.timer);
        if (error) previous.reject(new Error(error));
        else previous.resolve(value);
      },
      isCurrent() {
        const current = locate();
        return current?.anchor === anchor && current.before === placement.before && view.isMounted();
      },
      refreshLook(value, revision) {
        const renderer = window.${rendererKey};
        if (!renderer || renderer !== lastRenderer || renderer.revision !== revision ||
            !value.wallpaperIdentity || value.wallpaperIdentity !== selected.wallpaperIdentity ||
            pending || dragging || preview.size || !this.isCurrent()) return false;
        const snapshot = JSON.stringify(value);
        if (snapshot === lastControls) return true;
        const otherSettings = ({ accentColor, paletteMode, ...rest }) => JSON.stringify(rest);
        if (view.refreshColor && otherSettings(selected) === otherSettings(value)) {
          renderer.setStudioPaletteMode(value.paletteMode ?? 0, value.accentColor ?? null);
          selected = value;
          lastControls = snapshot;
          view.refreshColor();
        } else this.update(value);
        return true;
      },
      update(value, applied = false, error = null, receipt = null) {
        if (applied && receipt !== null && pending?.receipt !== receipt) return;
        const snapshot = JSON.stringify(value);
        const renderer = window.${rendererKey};
        if (!applied && renderer === lastRenderer && snapshot === lastControls) {
          // Codex can replace toolbar slots and its native update notice
          // independently. Keep those live without repainting the inspector.
          view.refreshHost?.();
          return;
        }
        lastControls = snapshot;
        lastRenderer = renderer;
        if (selected.wallpaperIdentity !== value.wallpaperIdentity) {
          if (previewFrame) cancelAnimationFrame(previewFrame);
          previewFrame = 0;
          dragging = wasFraming = false;
          preview.clear();
          if (fastLayer) { fastLayer.previewStudioWallpaper(null); fastLayer = null; }
          if (glassLayer) { glassLayer.previewStudioGlass(null); glassLayer = null; }
        }
        selected = value;
        window.${rendererKey}?.setStudioPlayback?.(value);
        if (applied) settle(error);
        if (!dragging) syncPresentation();
        if (preview.size) {
          if (!previewFrame) previewFrame = requestAnimationFrame(paint);
        } else syncGlass();
        view.refresh();
      },
      destroy() {
        if (previewFrame) cancelAnimationFrame(previewFrame);
        dragging = false;
        if (preview.size || wasFraming || fastLayer || glassLayer) { preview.clear(); paint(); }
        settle('外观服务已关闭');
        this.finishWorkspace(null, '壁纸工作区已关闭');
        this.finishWorkspace(null, '封面读取已停止', 'covers');
        view.destroy();
        delete window[key];
      },
    };
    return true;
  })()`);
  if (ready) mountedControls.set(session, { source, version, widgetRevision, wallpaperIdentity });
  else mountedControls.delete(session);
  return ready;
}

// The watch loop issues one receipt per poll. A reply that outlives a
// timeout, a remount or a page navigation must not complete a newer job.
export async function readControlAction(session, receipt = null) {
  const pending = await session.evaluate(`(() => {
    const controls = window.${controlsKey};
    if (!controls?.isCurrent()) return null;
    const receipt = ${JSON.stringify(receipt)};
    const workspace = controls.takeWorkspace('workspace', receipt);
    const covers = controls.takeWorkspace('covers', receipt);
    const hint = controls.takeHint?.();
    return {action: controls.take(receipt), identity: controls.pendingIdentity, ...(workspace ? { workspace } : {}), ...(covers ? { covers } : {}), ...(hint ? { hint } : {})};
  })()`);
  return pending ? { action: normalizeAction(pending.action), ...(pending.action && pending.identity ? { identity: pending.identity } : {}),
    ...(pending.workspace ? { workspace: pending.workspace } : {}),
    ...(pending.covers ? { covers: pending.covers } : {}), ...(pending.hint ? { hint: pending.hint } : {}) } : null;
}

export function finishStudioWorkspace(session, value, error = null, receipt = null) {
  return session.evaluate(`window.${controlsKey}?.finishWorkspace(${JSON.stringify(value ?? null)}, ${JSON.stringify(error)}, "workspace", ${JSON.stringify(receipt)})`);
}

export function finishStudioCovers(session, value, error = null, receipt = null) {
  return session.evaluate(`window.${controlsKey}?.finishWorkspace(${JSON.stringify(value ?? null)}, ${JSON.stringify(error)}, "covers", ${JSON.stringify(receipt)})`);
}

export function updateControls(session, preferences, applied = false, error = null, receipt = null) {
  return session.evaluate(`window.${controlsKey}?.update(${JSON.stringify(preferences)}, ${applied}, ${JSON.stringify(error)}, ${JSON.stringify(receipt)})`);
}

// Only refresh a look on an existing, verified attachment. Never discover a
// target, transfer media, accept a command or acknowledge a pending edit here.
export async function refreshWallpaperLook(session, preferences, revision) {
  const mounted = mountedControls.get(session);
  if (!mounted || session.closed || !validIdentity(preferences.wallpaperIdentity) || !revision) return false;
  return session.evaluate(`(() => {
    const view = window.${controlsKey};
    return view?.version === ${JSON.stringify(mounted.version)} &&
      view.refreshLook?.(${JSON.stringify(preferences)}, ${JSON.stringify(revision)}) === true;
  })()`);
}

// Called before Chromium presents the first frame of a replacement wallpaper.
// Reuse the mounted inspector, without embedding a copy of the media payload.
export function studioLookTransition(session, preferences) {
  if (!preferences || !mountedControls.has(session)) return "";
  return `try { window.${controlsKey}?.update(${JSON.stringify(preferences)}); } catch {}`;
}

// A cold switch starts the trusted metadata process while Chromium renders.
// Hash exactly the bounded bytes checked here. The commit verifies the staged copy.
async function validateGeneratedPoster(file, stateRoot) {
  const sceneRoot = path.resolve(stateRoot, "scene-live");
  const relative = path.relative(sceneRoot, file).split(path.sep);
  if (relative.length !== 2 || !/^[a-f0-9]{32}$/.test(relative[0]) || relative[1] !== "first.jpg" ||
      !path.isAbsolute(file)) throw new Error("Invalid scene poster location");
  const deadline = Date.now() + 20000;
  while (true) {
    try {
      if (path.relative(file, await fs.realpath(file))) throw new Error("Invalid scene poster path");
      break;
    } catch (error) {
      if (error.code !== "ENOENT" || Date.now() >= deadline) throw error;
      await delay(20);
    }
  }
  const handle = await fs.open(file, "r");
  try {
    const info = await handle.stat();
    if (!info.isFile() || info.size < 16 || info.size > 1_500_000) throw new Error("Invalid scene poster size");
    const bytes = Buffer.alloc(info.size);
    let offset = 0;
    while (offset < bytes.length) {
      const { bytesRead } = await handle.read(bytes, offset, bytes.length - offset, offset);
      if (!bytesRead) throw new Error("Incomplete scene poster");
      offset += bytesRead;
    }
    if (bytes[0] !== 0xff || bytes[1] !== 0xd8 || !readImageMetadata(bytes, ".jpg")) throw new Error("Invalid scene poster");
    return createHash("sha256").update(bytes).digest("base64");
  } finally { await handle.close(); }
}

// Evaluated once after a user-authorized restart, in the authenticated app
// window only. Match a unique local thread without returning its title,
// path or identifier. Never submit a draft, run a prompt or retry a turn.
export async function restoreStudioSelection(proof) {
  if (typeof proof !== "string" || !/^[A-F0-9]{96}$/.test(proof) || document.hidden ||
      document.documentElement.getAttribute("data-dream-skin") !== "active") return false;
  const userBusy = () => document.hidden || document.querySelector('[role="dialog"][aria-modal="true"]') ||
    performance.getEntriesByType?.("first-input")?.length > 0;
  let interrupted = false;
  const stop = () => { interrupted = true; };
  for (const event of ["pointerdown", "keydown", "wheel"]) window.addEventListener(event, stop, true);
  try {
    const salt = proof.slice(0, 32);
    const expected = proof.slice(32);
    const selector = 'aside.app-shell-left-panel [data-app-action-sidebar-thread-row][role="group"]' +
      '[data-app-action-sidebar-thread-kind="local"][data-app-action-sidebar-thread-host-id="local"]' +
      '[data-app-action-sidebar-thread-title][data-app-action-sidebar-thread-id]';
    const digest = async row => {
      const title = row.getAttribute("data-app-action-sidebar-thread-title");
      if (!title?.trim() || title.length > 512 ||
          !/^local:[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(row.getAttribute("data-app-action-sidebar-thread-id"))) return null;
      const bytes = new TextEncoder().encode(salt + title.trim().normalize().replace(/\s+/g, " "));
      return [...new Uint8Array(await crypto.subtle.digest("SHA-256", bytes))]
        .map(value => value.toString(16).padStart(2, "0")).join("").toUpperCase();
    };
    const identity = row => row.getAttribute("data-app-action-sidebar-thread-id");
    // Codex can show a thread in both the project list and recent threads.
    // Distinct IDs with the same title must never be resolved by list order.
    const findSelection = async () => {
      const rows = [...document.querySelectorAll(selector)];
      if (rows.length > 256) return false;
      const ids = rows.map(identity);
      const hashes = await Promise.all(rows.map(digest));
      const matches = rows.filter((_, index) => hashes[index] === expected);
      if (!matches.length) return null;
      if (rows.some((row, i) => identity(row) !== ids[i])) return false;
      const id = identity(matches[0]);
      if (matches.some(row => identity(row) !== id)) return false;
      const selected = matches.filter(row => row.getAttribute("aria-current") === "page");
      if (selected.length > 1) return false;
      if (selected.length || matches.length === 1) return { id, row: selected[0] ?? matches[0] };
      const visible = matches.filter(row => {
        const rect = row.getBoundingClientRect?.();
        return rect && rect.bottom > 0 && rect.top < window.innerHeight &&
          rect.right > 0 && rect.left < window.innerWidth &&
          !row.closest('[inert],[aria-hidden="true"],[aria-disabled="true"]');
      });
      return visible.length === 1 ? { id, row: visible[0] } : false;
    };
    const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
    // Only resume the exact current local thread. A message's Retry or a
    // branch action is never an acceptable substitute for the lock panel.
    const finishSelection = async (row, id) => {
      const same = () => !interrupted && !userBusy() && row.isConnected &&
        identity(row) === id && row.getAttribute("aria-current") === "page";
      const frame = document.querySelector("[data-app-shell-frame]");
      if (!frame) return false;
      const visible = el => el.getClientRects().length && !el.closest('[inert],[aria-hidden="true"],[aria-disabled="true"]');
      const editor = () => [...frame.querySelectorAll('[contenteditable="true"],textarea')].some(el =>
        visible(el) && !el.disabled && !el.readOnly && !el.closest('aside,[role="dialog"]'));
      const panel = () => [...frame.querySelectorAll("button")].filter(button => {
        if (!visible(button) || button.disabled || !/^(重试|Retry)$/.test(button.innerText.trim())) return false;
        let parent = button.parentElement;
        for (let level = 0; parent && parent !== frame && level < 4; level++, parent = parent.parentElement) {
          if (parent.closest('aside,article,form,[role="dialog"],[data-message-author-role]')) break;
          const buttons = [...parent.querySelectorAll("button")].filter(visible);
          if (buttons.length !== 2 || !buttons.some(b => /^(创建聊天分支|Branch chat|Fork chat)$/i.test(b.innerText.trim()))) continue;
          const text = parent.innerText.trim();
          if (text.length < 240 && /^(已在另一个应用中打开|(?:Already )?open in another app)/i.test(text) &&
              /请先在那边关闭会话|close (?:the |this )?(?:conversation|thread) (?:over )?there/i.test(text)) return true;
        }
        return false;
      });
      let retried = false;
      for (let n = 0; n < 16 && same() && frame.isConnected; n++) {
        if (editor()) return true;
        if (!retried && [1, 4, 8].includes(n)) {
          const candidates = panel();
          if (candidates.length === 1 && same()) {
            retried = true;
            candidates[0].click();
          }
        }
        await wait(100);
      }
      return false;
    };
    const deadline = performance.now() + 3000;
    while (!interrupted && !userBusy() && performance.now() < deadline) {
      const found = await findSelection();
      if (found === false || interrupted || userBusy()) return false;
      if (!found) { await wait(180); continue; }
      const { row, id } = found;
      if (row.isConnected && row.getAttribute("aria-current") === "page") return await finishSelection(row, id);
      // Give native session restoration priority. Recheck after hydration,
      // including virtualization, duplicate titles, and intervening input.
      await wait(200);
      const settled = await findSelection();
      if (!settled || settled.id !== id || settled.row !== row || identity(row) !== id ||
          !row.isConnected || !row.getClientRects().length ||
          row.closest('[inert],[aria-hidden="true"],[aria-disabled="true"]') || interrupted || userBusy()) return false;
      if (row.getAttribute("aria-current") !== "page") row.click();
      for (let n = 0; n < 12 && !interrupted; n++) {
        if (userBusy()) return false;
        if (row.isConnected && row.getAttribute("aria-current") === "page" && identity(row) === id &&
            await digest(row) === expected && identity(row) === id && !interrupted && !userBusy()) return await finishSelection(row, id);
        await wait(85);
      }
      return false;
    }
    return false;
  } finally {
    for (const event of ["pointerdown", "keydown", "wheel"]) window.removeEventListener(event, stop, true);
  }
}

// Use only an unambiguous stale Windows activation. Native delivery remains
// authoritative. An opaque, short-lived ticket matches a local sidebar id,
// never a title, a project path or the last thread that happened to speak.
export async function restoreStudioNotification(proof, deadline) {
  if (typeof proof !== "string" || !/^[A-F0-9]{96}$/.test(proof) || !Number.isSafeInteger(deadline) ||
      deadline <= Date.now() || deadline - Date.now() > 1500) return false;
  const selector = 'aside.app-shell-left-panel [data-app-action-sidebar-thread-row][role="group"]' +
    '[data-app-action-sidebar-thread-kind="local"][data-app-action-sidebar-thread-host-id="local"]' +
    '[data-app-action-sidebar-thread-id]';
  const identity = row => row.getAttribute("data-app-action-sidebar-thread-id");
  const active = row => row.getAttribute("aria-current") === "page";
  const eligible = row => row.isConnected && row.matches(selector) && row.getClientRects().length &&
    !row.closest('[inert],[aria-hidden="true"],[aria-disabled="true"]');
  let interrupted = false;
  const stop = () => { interrupted = true; };
  const input = ["pointerdown", "wheel", "keydown", "blur"];
  const allowed = () => !interrupted && !document.hidden && document.hasFocus() &&
    Date.now() < deadline && document.documentElement.getAttribute("data-dream-skin") === "active" &&
    !document.querySelector('[role="dialog"][aria-modal="true"],dialog[open]');
  if (!allowed()) return false;
  for (const event of input) window.addEventListener(event, stop, true);
  try {
    const rows = [...document.querySelectorAll(selector)];
    if (!rows.length || rows.length > 256) return false;
    const salt = proof.slice(0, 32), want = proof.slice(32);
    const ids = new Set(rows.map(identity).filter(id => /^local:[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}$/.test(id)));
    const matches = await Promise.all([...ids].map(async id => {
      const hash = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(salt + id));
      const hex = [...new Uint8Array(hash)].map(byte => byte.toString(16).padStart(2, "0")).join("").toUpperCase();
      return hex === want ? id : null;
    }));
    const targets = matches.filter(Boolean);
    if (!allowed() || targets.length !== 1) return false;
    const [id] = targets;
    const candidates = () => [...document.querySelectorAll(selector)].filter(row => identity(row) === id && eligible(row));
    const found = candidates();
    if (found.some(active)) return true;
    if (found.length !== 1) return false;
    const [row] = found;
    // Recheck after native navigation and any virtualization on this frame.
    await new Promise(resolve => setTimeout(resolve, 50));
    if (!allowed()) return false;
    const current = candidates();
    if (current.some(active)) return true;
    if (current.length !== 1 || current[0] !== row) return false;
    row.click();
    for (let i = 0; i < 8 && allowed(); i++) {
      if (candidates().some(active)) return true;
      await new Promise(resolve => setTimeout(resolve, 40));
    }
    return false;
  } finally {
    for (const event of input) window.removeEventListener(event, stop, true);
  }
}

async function reopenSelection(port, browserId, proof, notificationDeadline = null) {
  const notify = notificationDeadline !== null;
  if (notify && (!Number.isSafeInteger(notificationDeadline) || notificationDeadline <= Date.now() ||
                 notificationDeadline - Date.now() > 1500)) return false;
  if (!Number.isInteger(port) || port < 1024 || port > 65535 ||
      !/^[a-zA-Z0-9._-]{1,200}$/.test(browserId ?? "") || !/^[A-F0-9]{96}$/.test(proof ?? "")) return false;
  const { connectCodexTargets } = await import("./injector.mjs");
  const targets = await connectCodexTargets(port, notify ? 1000 : 2500, browserId);
  try {
    const visible = [];
    for (const { session } of targets) {
      if (await session.evaluate('!document.hidden && !!document.querySelector("[data-app-shell-frame]")')) visible.push(session);
    }
    if (visible.length !== 1) return false;
    if (notify) {
      return await visible[0].evaluate(`(${restoreStudioNotification.toString()})(${JSON.stringify(proof)},${notificationDeadline})`) === true;
    }
    return await visible[0].evaluate(`(${restoreStudioSelection.toString()})(${JSON.stringify(proof)})`) === true;
  } finally {
    for (const { session } of targets) session.close();
  }
}

if (process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url &&
    ["resume-selection", "notification-selection"].includes(process.argv[2])) {
  // injector.mjs imports this module too. Finish evaluating the entry point
  // before importing the injector or the CLI deadlocks on its own top-level await.
  setImmediate(async () => {
    const deadline = process.argv[2] === "notification-selection" ? Number(process.argv[6]) : null;
    const ok = await reopenSelection(Number(process.argv[3]), process.argv[4], process.argv[5], deadline).catch(() => false);
    console.log(ok ? "selected" : "unavailable");
  });
} else if (process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url &&
    process.argv[2] === "validate-generated-poster") {
  console.log(await validateGeneratedPoster(process.argv[3], process.argv[4]));
} else if (process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url) {
  const [command, pauseFile, action, value] = process.argv.slice(2);
  const numeric = action === "scene-resolution" ? /^\d{1,4}$/ : /^(?:-1|\d{1,3})$/;
  const requested = command === "setting" && numeric.test(value)
    ? { kind: action, value: Number(value) }
    : command === "apply" && action !== "restore" && actions.has(action) ? action : null;
  if (!pauseFile || !requested || !normalizeAction(requested)) {
    throw new Error("A Studio playback action is required");
  }
  console.log(JSON.stringify(await applyStudioAction(pauseFile, requested)));
}
