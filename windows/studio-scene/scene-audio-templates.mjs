// Inspect packaged scene metadata without evaluating any author code.
const MAX_ENTRIES = 4096;
const MAX_NAME_BYTES = 1024;
const MAX_SCENE_BYTES = 4 * 1024 * 1024;
const MAX_SCRIPT_BYTES = 100_000;

// Only expose an indexed source when every span is unambiguous. Older or
// non-standard archives can still use the renderer's normal whole-file reader.
function directoryIsUsable(files, available) {
  const names = new Set();
  let end = 0;
  for (const { name, offset, length } of files.slice().sort((a, b) => a.offset - b.offset)) {
    if (names.has(name) || /[\u0000\ufffd]/u.test(name) || !length || offset < end || offset + length > available)
      return false;
    names.add(name);
    end = offset + length;
  }
  return true;
}

function findSceneEntry(packageBytes, totalLength, onDirectory) {
  if (!Buffer.isBuffer(packageBytes) || packageBytes.length < 16) return null;
  let position = 0;
  const readU32 = () => {
    if (position + 4 > packageBytes.length) throw new Error("Truncated package");
    const value = packageBytes.readUInt32LE(position);
    position += 4;
    return value;
  };
  try {
    if (readU32() !== 8) return null;
    const version = packageBytes.subarray(position, position + 8).toString("ascii");
    position += 8;
    if (!/^PKGV\d{4}$/.test(version)) return null;
    const count = readU32();
    if (count < 1 || count > MAX_ENTRIES) return null;
    let entry = null;
    const files = onDirectory ? [] : null;
    for (let index = 0; index < count; index++) {
      const nameLength = readU32();
      if (nameLength < 1 || nameLength > MAX_NAME_BYTES || position + nameLength > packageBytes.length) return null;
      const name = packageBytes.subarray(position, position + nameLength).toString("utf8");
      position += nameLength;
      const offset = readU32();
      const length = readU32();
      files?.push({ name, offset, length });
      if (name === "scene.json") {
        if (entry || !length || length > MAX_SCENE_BYTES) return null;
        entry = { offset, length };
      }
    }
    if (!entry || entry.offset + entry.length > totalLength - position) return null;
    if (files && directoryIsUsable(files, totalLength - position)) {
      for (const file of files) file.offset += position;
      onDirectory(files);
    }
    return { offset: position + entry.offset, length: entry.length };
  } catch {
    return null;
  }
}

// Pack the tiny definitions with the index so complex scenes do not need
// hundreds of sequential requests. All actual image/video bodies stay lazy.
export async function sceneDirectoryIndex(file, files, patch) {
  const names = files.map(f => f.name);
  const inline = [];
  let remaining = 512 * 1024;
  for (const [id, part] of files.entries()) {
    if (part.length > 32768 || part.length > remaining || inline.length >= 256) continue;
    let bytes;
    if (part.offset === patch?.offset) bytes = patch.bytes;
    else {
      bytes = Buffer.alloc(part.length);
      const { bytesRead } = await file.read(bytes, 0, bytes.length, part.offset);
      if (bytesRead !== bytes.length) throw new Error("Truncated scene entry");
    }
    inline.push([id, bytes.toString("base64")]);
    remaining -= bytes.length;
  }
  return { names, inline };
}

export function readSceneMetadata(packageBytes) {
  if (!Buffer.isBuffer(packageBytes)) return null;
  const entry = findSceneEntry(packageBytes, packageBytes.length);
  if (!entry) return null;
  try {
    return JSON.parse(packageBytes.subarray(entry.offset, entry.offset + entry.length).toString("utf8"));
  } catch {
    return null;
  }
}

export async function readScenePatch(file, describe, onDirectory) {
  const info = await file.stat();
  if (!info.isFile() || info.size < 16 || info.size > 192 * 1024 * 1024) return null;
  const maxIndexBytes = 16 + MAX_ENTRIES * (12 + MAX_NAME_BYTES);
  const index = Buffer.alloc(Math.min(info.size, maxIndexBytes));
  const indexRead = await file.read(index, 0, index.length, 0);
  const entry = findSceneEntry(index.subarray(0, indexRead.bytesRead), info.size, onDirectory);
  if (!entry) return null;
  const bytes = Buffer.alloc(entry.length);
  const content = await file.read(bytes, 0, bytes.length, entry.offset);
  if (content.bytesRead !== bytes.length) return null;
  let metadata;
  try { metadata = JSON.parse(bytes.toString("utf8")); } catch { return null; }
  const ids = new Set(audioTemplateIds(metadata));
  const clocks = bindClockComponents(metadata);
  const hands = clockHands(metadata?.objects);
  const media = adaptMediaWidgets(metadata);
  const calendar = bindCalendarWidgets(metadata);
  if (describe) describe(metadata, hands);
  if (!ids.size && !clocks && !calendar && !media && !hands.length) return null;
  for (const object of metadata.objects) {
    if (ids.has(object?.id)) object.visible = false;
  }
  const patched = Buffer.from(JSON.stringify(metadata), "utf8");
  if (patched.length > bytes.length) return null;
  const padded = Buffer.alloc(bytes.length, 0x20);
  patched.copy(padded);
  return { offset: entry.offset, bytes: padded, hands };
}

// A split clock writes shared values in its parent visibility script. Map
// only known text expressions to internal formats; never evaluate the script.
const clockFields = new Map([
  ["shared.chTime_week", "weekday"],
  ["shared.chTime_year+'年'", "year"],
  ["shared.chTime_month+'月'+shared.chTime_day+'日'", "monthDay"],
  ...["hours", "minutes"].flatMap(part => [0, 1].map(i =>
    ["shared.chTime_" + part + ".charAt(" + i + ")", part + i])),
]);

function bindClockComponents(metadata) {
  if (!Array.isArray(metadata?.objects) || metadata.objects.length > MAX_ENTRIES) return false;
  const parents = new Map();
  const seen = new Set();
  for (const layer of metadata.objects) {
    if (!Number.isSafeInteger(layer?.id)) continue;
    if (seen.has(layer.id)) { parents.delete(layer.id); continue; }
    seen.add(layer.id);
    const script = layer.visible?.script;
    if (typeof script !== "string" || script.length > MAX_SCRIPT_BYTES || !script.includes("chTime_hours")) continue;
    const code = codeOnly(script);
    if (code && /\bnew\s+Date\s*\(\s*\)/.test(code) &&
        /\bshared\.chTime_hours\s*=/.test(code) && /\bshared\.chTime_minutes\s*=/.test(code)) {
      parents.set(layer.id, { layer, fields: [], children: [] });
    }
  }
  if (!parents.size) return false;
  for (const child of metadata.objects) {
    const group = parents.get(child?.parent);
    if (!group) continue;
    group.children.push(child);
    const script = child.text?.script;
    if (typeof script !== "string" || script.length > 16000) continue;
    const body = /exportfunctionupdate\(value\)\{value=([^;]+);returnvalue;\}$/.exec(
      script.replace(/\s+/g, "").replaceAll('"', "'"));
    const field = body && clockFields.get(body[1]);
    if (field) group.fields.push([child, field]);
  }
  let changed = false;
  for (const { layer, fields, children } of parents.values()) {
    if (!fields.length) continue;
    const format = layer.visible.scriptproperties?.use24hFormat_chTime;
    const mode = (format?.value ?? format) === false ? "12" : "24";
    for (const [child, field] of fields) child.text.script = "studio-clock:" + mode + ":" + field;
    changed = true;
    // Keep this template's top row below the Codex title and action bars.
    // Move the group together, and leave mixed groups and custom anchors alone.
    const height = metadata.general?.orthogonalprojection?.height;
    if (layer.visible.value === false || new Set(fields.map(([, field]) => field)).size !== clockFields.size ||
        children.some(o => o.text == null) || layer.parent != null || typeof layer.origin !== "string" ||
        !Number.isFinite(height) || height < 1) continue;
    const xyz = layer.origin.trim().split(/\s+/).map(Number);
    if (xyz.length !== 3 || !xyz.every(Number.isFinite) || xyz[1] <= height * .76 || xyz[1] > height) continue;
    // Strong HDR bloom washes out the narrow strokes in this template.
    // Keep the effect, but cap its gain only for this visible top-edge clock.
    const general = metadata.general;
    if (general.hdr === true && general.bloom === true &&
        Number.isFinite(general.bloomhdrstrength) && general.bloomhdrstrength > .85) {
      general.bloomhdrstrength = .85;
    }
    xyz[1] = height * .76;
    layer.origin = xyz.join(" ");
  }
  return changed;
}

// Mask comments and quoted strings while preserving braces and offsets. Reject
// template literals because their embedded expressions require a full parser.
function codeOnly(source) {
  let result = "";
  let quote = "";
  let lineComment = false;
  let blockComment = false;
  for (let i = 0; i < source.length; i++) {
    const char = source[i];
    const next = source[i + 1];
    if (lineComment) {
      if (char === "\n" || char === "\r") { lineComment = false; result += char; }
      else result += " ";
    } else if (blockComment) {
      if (char === "*" && next === "/") { result += "  "; i++; blockComment = false; }
      else result += " ";
    } else if (quote) {
      if (char === "\\") { result += "  "; i++; }
      else if (char === quote) { quote = ""; result += " "; }
      else result += " ";
    } else if (char === "`") return null;
    else if (char === "/" && next === "/") { lineComment = true; result += "  "; i++; }
    else if (char === "/" && next === "*") { blockComment = true; result += "  "; i++; }
    else if (char === '"' || char === "'") { quote = char; result += " "; }
    else result += char;
  }
  return quote || blockComment ? null : result;
}

export function isAudioTemplate(source) {
  if (typeof source !== "string" || source.length > MAX_SCRIPT_BYTES) return false;
  const code = codeOnly(source);
  if (!code || !/\bengine\s*\.\s*registerAudioBuffers\s*\(/.test(code)) return false;
  const start = /\bexport\s+function\s+init\s*\(\s*\)\s*\{/.exec(code);
  if (!start) return false;
  const bodyStart = start.index + start[0].length;
  let depth = 1;
  let bodyEnd = -1;
  let topLevel = "";
  for (let i = bodyStart; i < code.length; i++) {
    const char = code[i];
    if (char === "{") depth++;
    else if (char === "}" && --depth === 0) { bodyEnd = i; break; }
    // Nested assignments may be conditional. Only accept a direct init statement.
    topLevel += depth === 1 ? (char === "{" ? " " : char) : " ";
  }
  if (bodyEnd < 0) return false;
  const body = code.slice(bodyStart, bodyEnd);
  return /\bthisScene\s*\.\s*createLayer\s*\(/.test(body) &&
    /\bthisScene\s*\.\s*sortLayer\s*\(/.test(body) &&
    /(?:^|[;}])\s*thisLayer\s*\.\s*visible\s*=\s*false\s*;/.test(topLevel);
}

export function audioTemplateIds(metadata) {
  if (!metadata || !Array.isArray(metadata.objects) || metadata.objects.length > MAX_ENTRIES) return [];
  const candidates = new Map();
  for (const object of metadata.objects) {
    if (!object || !Number.isSafeInteger(object.id) || object.id < 0) continue;
    const existing = candidates.get(object.id);
    if (existing !== undefined) { candidates.set(object.id, false); continue; }
    candidates.set(object.id, isAudioTemplate(object.visible?.script));
  }
  return [...candidates].filter(([, eligible]) => eligible).map(([id]) => id);
}


// Translate a small set of declarative clock bindings, not arbitrary code.
export function clockHands(objects) {
  if (!Array.isArray(objects) || objects.length > MAX_ENTRIES) return [];
  const hands = new Map(), seen = new Set();
  for (const o of objects) {
    if (!Number.isSafeInteger(o?.id) || o.id < 0) continue;
    if (seen.has(o.id)) { hands.delete(o.id); continue; }
    seen.add(o.id);
    const s = o.angles?.script;
    if (typeof s !== "string" || s.length > 16000 || !s.includes("timeOfDay")) continue;
    const code = codeOnly(s)?.replace(/\s/g, "");
    const match = /exportfunctionupdate\(value\)\{value\.z=(engine\.timeOfDay\*-720|\(\(engine\.timeOfDay\*(24|1440)\)%1\)\*-360);returnvalue;\}$/.exec(code);
    if (match) hands.set(o.id, match[2] === "1440" ? "s" : match[2] ? "m" : "h");
  }
  return hands.size <= 24 ? [...hands] : [];
}

function bindCalendarWidgets(scene) {
  if (!Array.isArray(scene?.objects) || scene.objects.length > MAX_ENTRIES) return false;
  const objects = scene.objects.filter(o => Number.isSafeInteger(o?.id));
  const {width, height} = scene.general?.orthogonalprojection ?? {};
  const sized = [width, height].every(x => Number.isFinite(x) && x > 0 && x <= 65536);
  const scripts = objects.filter(o => typeof o.visible?.script === "string" && o.visible.script.length <= MAX_SCRIPT_BYTES);
  const lunar = scripts.filter(o => o.visible.script.includes("shared.tyCount") && o.visible.script.includes("shared.thCount"));
  const jp = scripts.filter(o => o.visible.script.includes("shared.jpc_showWeek"));
  let changed = false;
  // Keep a clock and its nearby date in the same composition. A desktop
  // wallpaper can use the very top/bottom edge; the host has a title bar
  // and a central composer there. Exclude intentionally parked layers.
  if (sized) {
    const anchors = [];
    for (const o of objects) {
      const source = o.text?.script;
      if (o.parent != null || typeof o.origin !== "string" || typeof source !== "string" ||
          source.length > 16000 || !/\bnew\s+Date\s*\(\s*\)/.test(source) ||
          !/\.get(?:Day|Month|Date|Hours)\s*\(/.test(source)) continue;
      const point = o.origin.trim().split(/\s+/).map(Number);
      if (point.length !== 3 || !point.every(Number.isFinite)) continue;
      const x = point[0] / width, y = point[1] / height;
      if (x < 0 || x > 1 || y < 0 || y > 1) continue;
      anchors.push({ o, point, x, y });
    }
    if (anchors.length <= 128) {
      for (const { o, point, x, y } of anchors) {
        const near = anchors.filter(a => Math.abs(x - a.x) <= .11 && Math.abs(y - a.y) <= .21);
        const top = Math.max(...near.map(a => a.y)), bottom = Math.min(...near.map(a => a.y));
        const offset = top > .87 ? .805 - top : (bottom < .14 && x > .30 && x < .70) ? .23 - bottom : 0;
        const shift = x >= .95 ? .908 - x : x < .034 ? .085 - x : 0;
        if (offset || shift) {
          point[0] = +(point[0] + shift * width).toFixed(4);
          point[1] = +(point[1] + offset * height).toFixed(4);
          o.origin = point.join(" ");
          changed = true;
        }
        if (typeof o.alpha === "number" && o.alpha > .05 && o.alpha < .65) {
          o.alpha = .85;
          o.castshadow = true;
          changed = true;
        }
      }
    }
  }
  // A column template positions both labels relative to the time layer.
  // Reserve room for the full date and keep it below the title bar.
  const groups = new Map();
  for (const o of objects) {
    const s = o.text?.script;
    if (typeof s !== "string" || s.length > 16000 || !Number.isSafeInteger(o.parent) ||
        o.text.scriptproperties?.alignVertical !== true) continue;
    const group = groups.get(o.parent) ?? {};
    if (/\+\s*nl\s*\+/.test(s)) group.day = o;
    if (/\bdtt\s*\[/.test(s) && s.includes("newLine")) group.date = o;
    groups.set(o.parent, group);
  }
  if (sized) for (const parent of objects) {
    const group = groups.get(parent.id);
    if (!group?.day || !group.date || parent.parent != null ||
        typeof parent.text?.script !== "string" || !parent.text.script.includes("getHours") ||
        typeof parent.origin !== "string" || typeof parent.scale !== "string") continue;
    const position = parent.origin.trim().split(/\s+/).map(Number);
    const scale = parent.scale.trim().split(/\s+/).map(Number);
    if (position.length !== 3 || !position.every(Number.isFinite) || !(scale[1] > 0 && scale[1] < 1)) continue;
    position[0] = Math.max(width * .08, Math.min(position[0], width * .94));
    // The engine uses a different line height from the native text layer.
    // Leave a full baseline between the last weekday glyph and the digits.
    const dayOrigin = typeof group.day.origin === "string" ? group.day.origin.split(/\s+/).map(Number) : [];
    if (dayOrigin.length === 3 && dayOrigin.every(Number.isFinite)) {
      dayOrigin[1] += Math.max(0, (Number(group.day.pointsize) || 0) * 5);
      group.day.origin = dayOrigin.join(" ");
    }
    position[1] = Math.min(position[1], height * .86 - scale[1] * 3080);
    parent.origin = position.join(" ");
    for (const label of [parent, group.day, group.date]) {
      label.castshadow = true;
      label.brightness = 1;
      delete label.colorBlendMode;
    }
    changed = true;
  }
  for (const o of objects) {
    const source = o.text?.script;
    if (typeof source !== "string" || source.length > 16000) continue;
    if (source.includes("meridiem") && source.includes("months[") && source.includes("getHours")) {
      o.castshadow = true;
      changed = true;
    }
    const part = /\bvalue\s*=\s*shared\.(ty[123]|th[1234])\s*;\s*return\s+value\s*;\s*\}\s*$/.exec(source);
    if (part && lunar.length === 1) {
      const props = lunar[0].visible.scriptproperties;
      o.text.script = "studio-calendar:" + part[1];
      o.text.scriptproperties = { keMode: props?.newSlider, solarYear: props?.newCheckbox };
      for (const match of lunar[0].visible.script.matchAll(/"(20\d\d)"\s*:\s*\{\s*"立春"\s*:\s*"(02-0[3-5] \d\d:\d\d)"/g))
        o.text.scriptproperties["spring" + match[1]] = match[2];
      changed = true;
    }
    if (jp.length === 1 && source.includes("shared.jpc_showWeek") && source.includes("日曜日")) {
      const parent = jp[0], props = parent.visible.scriptproperties;
      o.text.scriptproperties = { showWeek: props?.showWeek, shortWeek: props?.shortWeekFormat };
      if (sized && o.origin?.script?.includes?.("shared.jpc_clockPosition")) {
        const pos = String(parent.origin?.value ?? parent.origin).trim().split(/\s+/).map(Number);
        if (pos.length === 3 && pos.every(Number.isFinite)) {
          pos[1] = Math.min(pos[1], height * .82);
          o.origin = pos.join(" ");
          o.horizontalalign = "center";
        }
      }
      changed = true;
    }
    // A script-created shadow/3D clock can be parked below the canvas.
    // Recover only a standalone clock with a demonstrably off-canvas anchor.
    if (sized && o.parent == null && typeof o.origin === "string" &&
        source.includes("shadowLayer.text") && source.includes("getHours()") && source.includes("getMinutes()")) {
      const pos = o.origin.trim().split(/\s+/).map(Number);
      if (pos.length === 3 && pos.every(Number.isFinite) && pos[1] < 0 && pos[0] >= 0 && pos[0] <= width) {
        pos[1] = height * .2;
        o.castshadow = true;
        o.origin = pos.join(" ");
        changed = true;
      }
    }
  }
  return changed;
}

export function adaptMediaWidgets(metadata) {
  if (!Array.isArray(metadata?.objects) || metadata.objects.length > MAX_ENTRIES) return false;
  const objects = metadata.objects.filter(o => o && typeof o === 'object');
  const children = new Map();
  for (const o of objects) {
    if (!Number.isSafeInteger(o.parent)) continue;
    if (!children.has(o.parent)) children.set(o.parent, []);
    children.get(o.parent).push(o);
  }
  const script = value => typeof value?.script === 'string' ? value.script : '';
  const mediaHandler = /\b(?:mediaPlaybackChanged|mediaPropertiesChanged|mediaThumbnailChanged|mediaTimelineChanged)\b/;
  const thumbnail = o => Array.isArray(o.instance?.usertextures) && o.instance.usertextures.some(t => t?.type === 'system' && /^\$media(?:Previous)?Thumbnail$/.test(t.name));
  const selected = new Set();
  for (const o of objects) {
    // Only visibility scripts that explicitly react to playback, or a shared
    // media controller whose own alpha handles playback, are hidden as a unit.
    if (/\bmediaPlaybackChanged\b/.test(script(o.visible)) ||
        (/\bshared\.st\b/.test(script(o.visible)) && /\bmediaPlaybackChanged\b/.test(script(o.alpha)))) selected.add(o);
    if (thumbnail(o) || mediaHandler.test(script(o.text))) selected.add(o);
    // Require both the media property and shared click channel for this button.
    if (/\bsmtcbtn\b/.test(script(o.visible)) && /\bshared\.btn\.token\b/.test(script(o.visible))) selected.add(o);
    // Only hide album-art effect layers when their own media event script also
    // controls the whole layer; keep unrelated reactive scenery intact.
    const passes = Array.isArray(o.effects) ? o.effects.flatMap(e => Array.isArray(e?.passes) ? e.passes : []) : [];
    const effectThumbnail = passes.some(p => Array.isArray(p?.usertextures) && p.usertextures.some(t => t?.type === 'system' && /^\$media(?:Previous)?Thumbnail$/.test(t.name)));
    const controlsLayer = passes.some(p => Object.values(p?.constantshadervalues || {}).some(v => /\bmediaThumbnailChanged\b/.test(script(v)) && /\bthisLayer\.visible\s*=/.test(script(v))));
    if (effectThumbnail && controlsLayer) selected.add(o);
  }
  // A named player container must contain both a thumbnail and media text.
  // This captures its otherwise static backdrop and progress bar without
  // classifying arbitrary ancestors or unrelated artwork as media widgets.
  for (const o of objects) {
    if (!/^(?:player[_ ]root|media[_ ]player)$/i.test(o.name || '')) continue;
    const stack = [...(children.get(o.id) || [])], seen = new Set();
    let hasCover = false, hasText = false;
    while (stack.length && seen.size < objects.length) {
      const child = stack.pop(); if (seen.has(child)) continue; seen.add(child);
      hasCover ||= thumbnail(child);
      hasText ||= mediaHandler.test(script(child.text));
      stack.push(...(children.get(child.id) || []));
    }
    if (hasCover && hasText) selected.add(o);
  }
  let changed = false;
  for (const o of selected) {
    if (o.visible !== false) { o.visible = false; changed = true; }
  }
  return changed;
}


// Match only opt-in, boolean visibility bindings. Unknown labels and effect
// parameters (strength, camera, shader arguments, etc.) are not switches.
const decorations = new Map([
  ["stars", ["shooting star", "shooting stars", "shootingstar", "流星"]],
  ["twinkle", ["blinking stars", "twinkling stars", "星光闪烁"]],
  ["aurora", ["aurora borealis", "aurora", "极光"]],
  ["galaxy", ["galaxy", "银河"]],
  ["fireflies", ["firefly", "fireflies", "萤火虫"]],
  ["rays", ["light rays", "moon rays", "sunshine", "阳光", "光束", "ray"]],
  ["bokeh", ["bokeh", "散景"]],
  ["fog", ["薄雾", "雾气", "fog", "foggy"]],
  ["clouds", ["clouds", "clouds at the bottom", "静止层云", "云层"]],
  ["movingclouds", ["moving cloud", "moving clouds", "运动层云"]],
  ["rain", ["rain", "雨滴", "雨水", "下雨"]],
  ["snow", ["snow", "snowfall", "雪花", "下雪"]],
  ["smoke", ["smoke trails", "烟迹", "呼吸气体"]],
  ["particles", ["particles", "particules", "粒子"]],
  ["candle", ["candle light", "烛光"]],
  ["ornament", ["纹饰", "ornamentation"]],
  ["birds", ["birds", "飞鸟"]],
  ["fish", ["fish", "ui aria fish", "游鱼"]],
  ["turbines", ["wind turbines", "风车"]],
  ["grass", ["grass", "草丛"]],
  ["petals", ["显示樱花", "sakura", "cherry blossoms", "花瓣"]],
  ["flowers", ["显示花", "flowers"]],
  ["leaves", ["树叶显示", "show leaves", "树叶"]],
]);
const decorationKeys = new Map([...decorations].flatMap(([key, names]) => names.map(name => [name, key])));
function decorationKey(label) {
  const name = label.replace(/^[\p{Extended_Pictographic}\uFE0F\s]+/u, "").split(/[/｜|]/, 1)[0]
    .replace(/[_\s]+/g, " ").trim().toLowerCase();
  return decorationKeys.get(name);
}

// Return only stable, built-in controls. Names and executable expressions from
// untrusted packages never become UI, code, file names or host commands.
export function sceneWidgets(metadata, manifest, hands = clockHands(metadata?.objects)) {
  if (!Array.isArray(metadata?.objects) || metadata.objects.length > MAX_ENTRIES) return [];
  const objects = new Map();
  for (const o of metadata.objects) {
    if (!Number.isSafeInteger(o?.id) || o.id < 0) continue;
    if (objects.has(o.id)) return [];
    objects.set(o.id, o);
  }
  const properties = manifest?.general?.properties;
  const prop = key => typeof key === "string" && properties && Object.hasOwn(properties, key) ? properties[key] : null;
  function enabled(o) {
    const binding = o.visible?.user;
    if (typeof binding === "string" && typeof prop(binding)?.value === "boolean") return prop(binding).value;
    const value = prop(binding?.name)?.value;
    if (value != null && typeof binding?.condition === "string" && /^[\w-]{1,30}$/.test(binding.condition))
      return String(value) === binding.condition;
    return (o.visible?.value ?? o.visible) !== false;
  }
  const groups = new Map(), timed = new Map();
  function group(key, o) {
    if (!groups.has(key)) groups.set(key, new Map());
    groups.get(key).set(o.id, enabled(o));
  }
  const handIds = new Set(hands.map(([id]) => id));
  const handBindings = new Set([...handIds].map(id => objects.get(id)?.visible?.user)
    .filter(key => typeof key === "string" && prop(key)?.type === "bool"));
  let audio = false, media = false, seconds;
  const audioLayers = new Set();
  for (const o of objects.values()) {
    const text = o.text?.script;
    const binding = o.visible?.user;
    const propName = typeof binding === "string" ? binding : binding?.name;
    const p = prop(propName);
    const label = typeof p?.text === "string" ? p.text.slice(0, 160) : "";
    if (handIds.has(o.id) || (handBindings.has(binding) &&
        /^(?:[白黄黑红蓝]点|中心点|(?:clock )?(?:pivot|center|pin))$/i.test(o.name))) group("hands", o);
    if (typeof text === "string" && /\bmedia(?:Properties|Playback|Thumbnail|Timeline)Changed\b/.test(text))
      media = true;
    const secondBinding = o.text?.scriptproperties?.showSeconds?.user;
    if (typeof text === "string" && text.includes("getHours") && typeof prop(secondBinding)?.value === "boolean")
      seconds = prop(secondBinding).value;
    if (/^(数字表盘|clock face|clock dial)$/i.test(o.name) && p?.type === "bool") group("dial", o);
    if (p?.type === "bool" && typeof p.value === "boolean" && typeof binding === "string" &&
        !o.visible?.script && !o.text && !o.sound && !handIds.has(o.id) && !/^(?:背景|background)$/i.test(o.name)) {
      const decoration = decorationKey(label);
      if (decoration) group(decoration, o);
    }
    if (/^(?:show_music_?bar|soundbar|audiobars?|audioresponsiveparticles)$/i.test(propName) ||
        /音频[图条]|显示音乐条|音频响应|audio (?:bar|visualizer|response)/i.test(label) ||
        (typeof o.visible?.script === "string" && o.visible.script.includes("registerAudioBuffers")) ||
        (Array.isArray(o.effects) && o.effects.some(e => /(?:simple_audio_bars|audio[ _]?visualizer)/i.test(e?.file)))) audio = true;
    // A dedicated bar may be a separate layer, including two halves of a
    // ring. Never hide the artwork merely because it has an audio effect.
    if (/^models\/util\/(?:compose|solid)layer\.json$/i.test(o.image) &&
        !o.visible?.script && o.visible !== false && enabled(o) &&
        (/^(?:show_music_?bar|soundbar|audiobar(?:above|below))$/i.test(propName) ||
        (Array.isArray(o.effects) && o.effects.some(e => /simple_audio_bars/i.test(e?.file)) &&
         /^(?:audio bars?|soundbar|音条|音乐|音频\d*|上|下)$/i.test(o.name)))) {
      audio = true;
      audioLayers.add(o.id);
    }
    if (typeof text !== "string" || text.length > 16000) continue;
    let key = null;
    if (text.startsWith("studio-clock:")) key = "datetime";
    else if (text.startsWith("studio-calendar:ty")) key = "year";
    else if (text.startsWith("studio-calendar:th")) key = "traditional";
    else if (text.includes("shared.jpc_showWeek")) key = "jpweek";
    else if (/\bnew\s+Date\s*\(\s*\)/.test(text)) {
      const pattern = o.text.scriptproperties?.format;
      if (/^\d{4}\s*年/.test(o.text.value) || (typeof pattern === "string" && /[yMd]/.test(pattern) && !/[hHm]/.test(pattern))) key = "date";
      else if (/\.getHours\s*\(/.test(text)) key = text.includes("meridiem") && text.includes("months[") ? "datetime" : "clock";
      else if (/\.get(?:Month|Date|FullYear)\s*\(/.test(text)) key = o.text.scriptproperties?.showDay === true ? "weekday" : "date";
      else if (/\.getDay\s*\(/.test(text)) key = "weekday";
    }
    if (key === "clock" && /^(时间②|时间2|clock 2)$/i.test(label)) key = "clock2";
    if (key) timed.set(o.id, key);
  }
  // Suppress the whole template (including separators and shadows). Never
  // activate all language or 12/24-hour variants at the same time.
  const roots = new Map(), dependencies = new Map();
  for (const [id, key] of timed) {
    let o = objects.get(id), skip = false;
    for (let i = 0; i < 12; i++) {
      const parent = objects.get(o.parent);
      if (!parent) break;
      if (parent.visible === false && /player|media|holder/i.test(parent.name)) { skip = true; break; }
      if (timed.has(parent.id) || key === "traditional" || key === "year" ||
          /^(?:时间组件(?:\/Time Component)?|Date Area|CLOCK|时刻|年|Clock Container)$/i.test(parent.name) ||
          (typeof parent.visible?.user === "string" && /time|clock|date|时间|日期/i.test(parent.visible.user + " " + prop(parent.visible.user)?.text))) {
        // Some authors expose a master group and individual child switches.
        // Preserve both instead of silently swallowing child preferences.
        if (parent.visible?.user === "time" && ["clock", "date", "weekday"].includes(o.visible?.user)
            && prop(o.visible.user)?.type === "bool") {
          group(key, o);
          dependencies.set(key, parent.id);
        }
        o = parent;
        if (key === "year" || key === "traditional") break;
      } else break;
    }
    if (skip) continue;
    if (!roots.has(o.id)) roots.set(o.id, new Set());
    roots.get(o.id).add(key);
  }
  for (const [id, types] of roots) {
    const key = types.size === 1 ? [...types][0] : (types.has("clock") || types.has("datetime")) ? "datetime" : "date";
    group(key, objects.get(id));
  }
  if (!audio) audio = /registerAudioBuffers|AUDIOPROCESSING|Simple_Audio_Bars/i.test(JSON.stringify(metadata));
  if (seconds !== undefined) groups.set("seconds", new Map());
  if (media) groups.set("media", new Map());
  if (audio) groups.set("audio", new Map([...audioLayers].map(id => [id, false])));
  const result = [];
  for (const key of ["datetime", "clock", "clock2", "seconds", "date", "weekday", "jpweek", "hands", "dial", "year",
    "traditional", "audio", "media", ...decorations.keys()]) {
    const entries = groups.get(key);
    if (!entries || entries.size > 128) continue;
    const active = [...entries].filter(([,on]) => on).map(([id]) => id);
    const ids = active.length ? active : [...entries.keys()];
    // With no active variant, choose one value per exclusive property.
    const choices = new Map();
    const targets = ids.filter(id => {
      const user = objects.get(id).visible?.user;
      if (!user?.name || typeof user.condition !== "string") return true;
      if (!choices.has(user.name)) choices.set(user.name, user.condition);
      return choices.get(user.name) === user.condition;
    });
    result.push({ key, defaultEnabled: key === "seconds" ? seconds : active.length > 0, targets });
  }
  for (const widget of result) {
    const parent = dependencies.get(widget.key);
    const master = result.find(w => w.key !== widget.key && w.targets.includes(parent));
    if (master) widget.requires = master.key;
    if (widget.key === "seconds") {
      const clock = result.find(w => w.key === "clock" || w.key === "datetime");
      if (clock) widget.requires = clock.key;
    }
  }
  return result;
}
