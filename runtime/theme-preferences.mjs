import fs from "node:fs/promises";
import os from "node:os";
import path from "node:path";

// Display metadata is independent of package IDs, media paths and playlist
// names. Count Unicode scalars, as the Windows manager does, not UTF-16 units.
export const WALLPAPER_TITLE_LIMIT = 2048;

export function catalogWallpaperTitle(value) {
  const title = typeof value === "string"
    ? value.toWellFormed().replace(/[\u0000-\u001f\u007f-\u009f]/gu, " ").trim() : "";
  return limitWallpaperTitle(title || "Wallpaper Engine");
}

export function limitWallpaperTitle(title) {
  if (title.length <= WALLPAPER_TITLE_LIMIT) return title;
  // Bound work on untrusted Workshop metadata. Keep the original project and
  // lookup ID intact, even if only a prefix of its title can be displayed.
  let count = 0, end = 0, last = 0;
  for (const point of title) {
    if (++count > WALLPAPER_TITLE_LIMIT) return title.slice(0, last) + "…";
    last = end;
    end += point.length;
  }
  return title;
}

// A wallpaper-only attachment never enables the full skin. Filter the trusted
// stylesheet before hashing or copying it into each renderer, and before any
// validated community CSS is appended. A different UI mode gets a new payload.
export function builtInThemeCss(css, ui) {
  return ui === "wallpaper-only"
    ? css.replace(/\/\* begin full UI \*\/[\s\S]*?\/\* end full UI \*\//g, "")
    : css;
}

// Local manager settings are serialized into the active theme so that a
// restored scene or a different renderer receives the same framing.
export function normalizeWallpaperFraming(value) {
  if (value === undefined) return undefined;
  if (!value || !["cover", "contain"].includes(value.mode) ||
      ![value.x, value.y].every(v => Number.isFinite(v) && v >= 0 && v <= 1) ||
      !Number.isFinite(value.zoom) || value.zoom < 1 || value.zoom > 3) {
    throw new Error("Invalid wallpaperFraming");
  }
  return value.mode === "contain"
    ? { mode: "contain", zoom: 1, x: 0.5, y: 0.5 }
    : { mode: "cover", zoom: value.zoom, x: value.x, y: value.y };
}

export function themePreferencesPath(platform = process.platform, env = process.env, home = os.homedir()) {
  const stateRoot = path.join(env.LOCALAPPDATA || path.join(home, "AppData", "Local"), "CodexSkinStudio");
  return path.join(stateRoot, "theme-preferences.json");
}

const MAX_BYTES = 256 * 1024;
const warned = new Set();
export async function readThemeTransparency(themeId, {
  preferencesPath = themePreferencesPath(),
  warn = (message) => console.error(message),
} = {}) {
  let handle;
  try {
    handle = await fs.open(preferencesPath, "r");
    const stat = await handle.stat();
    if (!stat.isFile() || stat.size > MAX_BYTES) throw new Error("invalid preferences");
    const bytes = Buffer.alloc(MAX_BYTES + 1);
    let length = 0;
    while (length < bytes.length) {
      const result = await handle.read(bytes, length, bytes.length - length, null);
      if (!result.bytesRead) break;
      length += result.bytesRead;
    }
    if (length > MAX_BYTES) throw new Error("invalid preferences");
    const data = JSON.parse(bytes.subarray(0, length).toString("utf8"));
    if (data?.schemaVersion !== 1 || !data.themes || typeof data.themes !== "object" || Array.isArray(data.themes)) {
      throw new Error("invalid preferences");
    }
    if (!Object.hasOwn(data.themes, themeId)) return undefined;
    const value = data.themes[themeId]?.transparency;
    if (typeof value !== "number" || !Number.isFinite(value) || value < 0 || value > 100) {
      throw new Error("invalid preferences");
    }
    warned.delete(preferencesPath);
    return value;
  } catch (error) {
    if (error.code !== "ENOENT" && !warned.has(preferencesPath)) {
      warned.add(preferencesPath);
      warn("[dream-skin] Local theme preferences unavailable or invalid; using theme transparency defaults.");
    }
    return undefined;
  } finally {
    await handle?.close();
  }
}
