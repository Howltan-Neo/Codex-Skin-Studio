const root = document.getElementById("wallpaper");
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const canvasBlob = (canvas, quality) => new Promise((resolve) => withMeter(canvas).toBlob(resolve, "image/jpeg", quality));
const abort = new AbortController();
const submit = (route, body, contentType) => fetch(route, {
  method: "POST", headers: { "Content-Type": contentType }, body, signal: abort.signal,
});

// Extract only bounded literal labels from common day/month tables. No
// author expression (including concatenation or interpolation) is evaluated.
function calendarLabels(source) {
  const labels = new Map();
  for (const match of source.matchAll(/\b(day|months|weekday)\s*=\s*\[([^\]]{1,640})\]/g)) {
    const values = match[2].split(",").map(item => /^['"]([\p{L} .|「」『』]{1,40})['"]$/u.exec(item.trim())?.[1]);
    if (values.some(v => !v) || values.length !== (match[1] === "months" ? 12 : 7)) continue;
    const key = /(?:day|month)Format\s*={2,3}\s*['"]?([123])['"]?\s*\)\s*\{\s*$/.exec(
      source.slice(Math.max(0, match.index - 80), match.index));
    labels.set(match[1] + (key?.[1] ?? ""), values);
  }
  return labels;
}

const branches = "子丑寅卯辰巳午未申酉戌亥";
let lunarDay, lunarYear;
function traditionalPart(part, now, read) {
  if (part.startsWith("ty")) {
    let year = now.getFullYear();
    const solar = read("solarYear", false);
    const term = read("spring" + year, "");
    if (solar && /^02-0[3-5] [0-2]\d:[0-5]\d$/.test(term)) {
      if (now < new Date(year + "-" + term.replace(" ", "T"))) year--;
    } else {
      // Compare at local noon so the calendar follows the user's local day.
      const day = new Date(year, now.getMonth(), now.getDate(), 12);
      if (lunarDay !== day.getTime()) {
        lunarDay = day.getTime();
        const related = new Intl.DateTimeFormat("en-u-ca-chinese", { year: "numeric" })
          .formatToParts(day).find(p => p.type === "relatedYear");
        lunarYear = related ? Number(related.value) : year;
      }
      year = lunarYear;
    }
    return ("甲乙丙丁戊己庚辛壬癸"[(year - 4) % 10] + branches[(year - 4) % 12] + "年")[Number(part[2]) - 1];
  }
  const hour = now.getHours(), minute = now.getMinutes(), mode = read("keMode", 0);
  const quarter = mode === 2 ? 1 + Math.floor(minute / 15) :
    (mode === 1 ? [14.4, 28.8, 43.2, 57.6] : [2.4, 16.8, 31.2, 45.6]).filter(t => minute >= t).length;
  return (branches[Math.floor((hour + 1) / 2) % 12] + (hour % 2 ? "初" : "正") +
    "初一二三四"[quarter] + "刻")[Number(part[2]) - 1];
}

// The audio widget plots a short history of the system output peak. These
// numbers are levels, never samples or a fabricated frequency spectrum.
let showMeter = false, meterContext, handsVisible = true, showTrack = false, track = "", secondsOption, clockRevision = 0;
const peaks = new Uint8Array(36);
let peakAt = -1;
function pushPeak(value) {
  const slot = Math.floor(performance.now() / 60);
  if (slot !== peakAt) {
    const count = Math.min(peaks.length, slot - peakAt);
    peaks.copyWithin(0, count);
    peaks.fill(0, peaks.length - count);
    peakAt = slot;
  }
  peaks[peaks.length - 1] = Math.max(peaks[peaks.length - 1], value);
}

function withMeter(canvas, destination = null, includeTrack = true) {
  if (!showMeter && !(includeTrack && track)) return canvas;
  const { width, height } = canvas;
  let context = destination;
  if (!context) {
    if (meterContext?.canvas.width !== width || meterContext.canvas.height !== height) {
      const layer = document.createElement("canvas");
      layer.width = width;
      layer.height = height;
      meterContext = layer.getContext("2d", { alpha: false });
    }
    context = meterContext;
    if (!context) return canvas;
    context.drawImage(canvas, 0, 0);
  }
  const unit = Math.min(height / 84, width / 128);
  if (includeTrack && track) {
    context.save();
    const y = height * (showMeter ? .73 : .785);
    context.font = "500 " + (unit * 1.7) + 'px "Segoe UI", "Microsoft YaHei UI", sans-serif';
    let label = track;
    if (context.measureText(label).width > width * .56) {
      const chars = Array.from(label);
      while (chars.length > 1 && context.measureText(chars.join("") + "…").width > width * .56) chars.pop();
      label = chars.join("") + "…";
    }
    const w = context.measureText(label).width + unit * 3;
    context.fillStyle = "rgba(14,18,28,.64)";
    context.beginPath();
    context.roundRect((width - w) / 2, y - unit * 1.85, w, unit * 3.7, unit * 1.85);
    context.fill();
    context.textAlign = "center";
    context.textBaseline = "middle";
    context.fillStyle = "#fff";
    context.fillText(label, width / 2, y);
    context.restore();
  }
  if (!showMeter) return context.canvas;
  pushPeak(0);
  context.save();
  context.translate((width - (peaks.length - 1) * unit) / 2, height * .795);
  context.beginPath();
  for (let i = 0; i < peaks.length; i++) {
    const y = unit * (.045 + 1.8 * Math.sqrt(peaks[i] / 100));
    context.moveTo(i * unit, -y);
    context.lineTo(i * unit, y);
  }
  context.lineCap = "round";
  context.lineWidth = .7 * unit;
  context.strokeStyle = "rgba(10,12,22,.38)";
  context.stroke();
  context.lineWidth = .48 * unit;
  context.strokeStyle = "rgba(255,255,255,.92)";
  context.stroke();
  context.restore();
  return context.canvas;
}

let pendingStill = 0, widgetUpdate;
async function sendWidgetStill(source, id) {
  await widgetUpdate;
  await new Promise(requestAnimationFrame);
  await new Promise(requestAnimationFrame);
  const preview = document.createElement("canvas");
  preview.width = Math.max(2, source.width / 2);
  preview.height = Math.max(2, source.height / 2);
  // Leave transient music metadata out of frozen previews and artwork caches.
  preview.getContext("2d", { alpha: false }).drawImage(withMeter(source, null, false),
    0, 0, preview.width, preview.height);
  const blob = await new Promise(resolve => preview.toBlob(resolve, "image/jpeg", .93));
  if (blob && blob.size <= 1_500_000) await submit("./still/" + id, blob, "image/jpeg");
}

async function startWidgets() {
  const { widgets, settings } = JSON.parse(root.dataset.widgets || '{"widgets":[]}');
  if (!widgets?.length) return;
  const previous = new Map();
  async function apply(overrides) {
    const changes = [];
    for (const { key, targets, defaultEnabled } of widgets) {
      const value = overrides?.[key] ?? defaultEnabled;
      if (previous.get(key) === value) continue;
      if (key === "audio") {
        showMeter = value;
        if (!value) { if (!track) meterContext = null; peaks.fill(0); }
      }
      if (key === "media") {
        showTrack = value;
        if (!value) { track = ""; if (!showMeter) meterContext = null; }
      }
      if (key === "seconds") { secondsOption = value; clockRevision++; }
      if (key === "hands") handsVisible = value;
      previous.set(key, value);
      for (const id of targets) changes.push(globalThis.studioLayerVisible(id, value));
    }
    // Missing optional layers must not interrupt unrelated artwork or clocks.
    await Promise.allSettled(changes);
  }
  await apply(settings);
  const events = new EventSource("./events");
  events.onmessage = event => {
    const message = JSON.parse(event.data);
    if (message.settings) widgetUpdate = apply(message.settings);
    if (Number.isSafeInteger(message.still) && message.still > 0) pendingStill = message.still;
    if (showMeter && Number.isInteger(message.peak)) pushPeak(message.peak);
    if (showTrack && typeof message.track === "string") {
      track = message.track;
      if (!track && !showMeter) meterContext = null;
    }
  };
  abort.signal.addEventListener("abort", () => events.close(), { once: true });
}

function startClockHands(rotate, hands) {
  if (!hands.length || typeof rotate !== "function") return;
  let timer;
  const tick = () => {
    if (abort.signal.aborted) return;
    const now = new Date(Date.now());
    const seconds = now.getHours() * 3600 + now.getMinutes() * 60 + now.getSeconds();
    if (handsVisible) for (const [id, unit] of hands) {
      const period = unit === "s" ? 60 : unit === "m" ? 3600 : 43200;
      const angle = -2 * Math.PI * (seconds % period) / period;
      rotate(id, angle).catch(() => {});
    }
    timer = setTimeout(tick, 1000 - Date.now() % 1000);
  };
  tick();
  abort.signal.addEventListener("abort", () => clearTimeout(timer), { once: true });
}

// Treat the author text as format hints. Only these built-in formatters run.
globalThis.createStudioClock = (source, layer, properties) => {
  if (typeof source !== "string" || source.length > 16_000) return null;
  const split = /^studio-clock:(12|24):(hours[01]|minutes[01]|year|monthDay|weekday)$/.exec(source);
  const traditional = /^studio-calendar:(ty[123]|th[1234])$/.exec(source);
  const japanese = source.includes("shared.jpc_showWeek") && source.includes("日曜日");
  if (!split && !traditional && !/\bnew\s+Date\s*\(\s*\)/.test(source)) return null;
  const clock = /\.getHours\s*\(\s*\)/.test(source) && /\.getMinutes\s*\(\s*\)/.test(source);
  const calendar = /\.getDate\s*\(\s*\)/.test(source) && /\.getMonth\s*\(\s*\)/.test(source) &&
    /\.getFullYear\s*\(\s*\)/.test(source);
  // Some templates compute every date field, but return a single component.
  // Use the text placeholder to distinguish e.g. a date layer from an AM/PM label.
  const hint = typeof layer.text === "string" ? layer.text.trim() : "";
  const period = clock && /^(AM|PM)$/i.test(hint);
  const chineseDate = calendar && /^\d{4}\s*年\s*\d{1,2}\s*月\s*\d{1,2}\s*日$/.test(hint);
  const monthDay = !calendar && /\.getMonth\s*\(\s*\)/.test(source) && /\.getDate\s*\(\s*\)/.test(source);
  const shortChinese = monthDay && /^\d{1,2}月\d{1,2}日\s*周[一二三四五六日]$/.test(hint);
  const shortEnglish = monthDay && /^\d{1,2}\s+[a-z]{3}$/i.test(hint);
  const weekdayOnly = !calendar && /\.getDay\s*\(\s*\)/.test(source) &&
    /^(Sunday|Monday|Tuesday|Wednesday|Thursday|Friday|Saturday)$/i.test(hint.replace(/\s/g, ""));
  if (!split && !traditional && !japanese && !clock && !calendar && !weekdayOnly && !shortChinese && !shortEnglish) return null;
  const read = (key, fallback) => {
    const raw = layer.textScriptProps?.[key];
    const value = raw && typeof raw === "object" ? properties?.[raw.user] ?? raw.value : raw;
    return typeof value === typeof fallback ? value : fallback;
  };
  const safeSeparator = (key, fallback) => {
    const value = read(key, fallback);
    return /^[ .:/·—-]{0,4}$/u.test(value) ? value : fallback;
  };
  const labels = calendarLabels(source);
  const pattern = calendar && source.includes("scriptProperties.format") ? read("format", "") : "";
  const vhs = calendar && clock && source.includes("meridiem") && source.includes("months[");
  const secondsDefault = /\d{2}:\d{2}:\d{2}/.test(hint) || /\b(?:let|var|const)\s+showSeconds\s*=\s*true\b/.test(source);
  const columnDate = /\bdtt\s*\[/.test(source) && source.includes("newLine");
  const columnDay = /\+\s*nl\s*\+/.test(source);
  const dayOnly = /return\s+day\[date\.getDay\(\)\]\s*;?\s*(?:\}|$)/.test(source);
  const pad = (value) => String(value).padStart(2, "0");
  const prefer24 = !/hours\s*=\s*hours\s*%\s*12\s*\|\|\s*12/.test(source);
  const weekdayNames = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];
  const monthNames = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];
  let previousSecond = -1, previousRevision = -1;
  let text = "";
  const format = () => {
    const nowMs = Date.now();
    const second = pattern.includes("S") ? nowMs : Math.floor(nowMs / 1000);
    if (second === previousSecond && clockRevision === previousRevision) return text;
    previousRevision = clockRevision;
    previousSecond = second;
    const now = new Date(nowMs);
    const hours = now.getHours();
    const hour12 = hours % 12 || 12;
    const weekdayCN = "日一二三四五六"[now.getDay()];
    if (split) {
      const field = split[2];
      if (field === "weekday") text = weekdayCN;
      else if (field === "year") text = now.getFullYear() + "年";
      else if (field === "monthDay") text = pad(now.getMonth() + 1) + "月" + pad(now.getDate()) + "日";
      else {
        const number = field.startsWith("minutes") ? now.getMinutes() : split[1] === "12" ? hour12 : hours;
        text = pad(number)[Number(field.at(-1))];
      }
    } else if (traditional) {
      text = traditionalPart(traditional[1], now, read);
    } else if (japanese) {
      text = read("showWeek", true) ? "日月火水木金土"[now.getDay()] +
        (read("shortWeek", false) ? "" : "曜日") : "";
    } else if (pattern && pattern.length <= 80 && /^[yMdhHmsSaW年月日时分秒 .:\/,\n—-]+$/.test(pattern)) {
      const language = read("language", "en");
      const locale = /^(?:zh-(?:TW|CN)|ja|en|fr|es|de|ko)$/.test(language) ? language : "en";
      const twelve = read("twelve", false);
      const hour = twelve ? hour12 : hours;
      const tokens = { yyyy: now.getFullYear(), yy: String(now.getFullYear()).slice(-2),
        M: now.getMonth() + 1, MM: pad(now.getMonth() + 1), d: now.getDate(), dd: pad(now.getDate()),
        h: hour, hh: pad(hour), H: hours, HH: pad(hours), m: now.getMinutes(), mm: pad(now.getMinutes()),
        s: now.getSeconds(), ss: pad(now.getSeconds()), a: twelve ? (hours < 12 ? "AM" : "PM") : "" };
      text = pattern.replace(/yyyy|yy|MM?|dd?|hh?|HH?|mm?|ss?|S{1,3}|a|W/g, part => {
        if (part === "W") return now.toLocaleDateString(locale, { weekday: read("week", "long") === "short" ? "short" : "long" });
        if (part.startsWith("S")) return String(now.getMilliseconds()).padStart(3, "0").slice(0, part.length);
        return tokens[part];
      });
    } else if (period) {
      text = hours >= 12 ? "PM" : "AM";
    } else if (chineseDate) {
      text = now.getFullYear() + " 年 " + pad(now.getMonth() + 1) + " 月 " + pad(now.getDate()) + " 日";
    } else if (shortChinese) {
      text = (now.getMonth() + 1) + "月" + pad(now.getDate()) + "日 周" + weekdayCN;
    } else if (shortEnglish) {
      text = now.getDate() + " " + monthNames[now.getMonth()];
    } else if (weekdayOnly) {
      const day = weekdayNames[now.getDay()];
      text = hint.includes(" ") ? [...day.toUpperCase()].join(" ") : hint === hint.toUpperCase() ? day.toUpperCase() : day;
    } else if (clock) {
      const use24 = read("use24hFormat", prefer24);
      const hour = use24 ? hours : hour12;
      const ampm = hours < 12 ? "AM" : "PM";
      const parts = [pad(hour), pad(now.getMinutes())];
      const delimiter = safeSeparator("delimiter", ":");
      const authorSeconds = layer.textScriptProps?.showSeconds?.user;
      if ((authorSeconds && secondsOption !== undefined) ? secondsOption : read("showSeconds", secondsDefault))
        parts.push(pad(now.getSeconds()));
      text = parts.join(delimiter);
      if (vhs) text = (use24 ? "" : ampm + " ") + text + "\n" + monthNames[now.getMonth()] + ". " + now.getDate() + " " + now.getFullYear();
      else if (/\bspacedHours\b/.test(source)) text = [...(use24 ? pad(hour) : String(hour))].join("\u200b") +
        "\u200a" + delimiter + "\u200a" + [...parts[1]].join("\u200b");
      else if (/\bnewString\s*=.*\bamPm\b/.test(source)) text = "-" + hour12 + ":" + parts[1] + " " + ampm + "-";
      else if (/value\s*=\s*["']-["']\s*\+\s*hours/.test(source)) text = "-" + text + "-";
      else if (!use24 && read("showToD", false)) text += " " + ampm;
    } else {
      const weekday = labels.get("weekday")?.[now.getDay()] ?? ["SUN", "MON", "TUE", "WED", "THU", "FRI", "SAT"][now.getDay()];
      if (layer.textScriptProps?.monthFormat !== undefined) {
        const monthFormat = read("monthFormat", "1"), dayFormat = read("dayFormat", "1");
        const month = labels.get("months" + monthFormat)?.[now.getMonth()]?.trim() ??
          (monthFormat === "1" ? String(now.getMonth() + 1) :
            now.toLocaleString("en-US", { month: monthFormat === "2" ? "short" : "long" }).toUpperCase());
        const day = (labels.get("day" + dayFormat) ?? labels.get("day"))?.[now.getDay()] ??
          (dayFormat === "2" ? weekdayNames[now.getDay()].toUpperCase() : weekday);
        const vertical = read("alignVertical", false);
        const delimiter = read("useDelimiter", false) ? safeSeparator("addDelimiter", "/") : " ";
        const parts = [now.getDate(), month, now.getFullYear()];
        const date = vertical && columnDate
          ? [pad(parts[0]), monthFormat === "1" ? pad(month) : month, parts[2]].map(p => [...String(p)].join("\n")).join("\n\n")
          : parts.join(delimiter || " ");
        const label = vertical && columnDay ? [...day].join("\n") : day;
        text = read("showDay", false) ? (dayOnly ? label : label + (vertical ? "\n" : " ") + date) : date;
      } else {
        const date = [pad(now.getMonth() + 1), pad(now.getDate())];
        if (read("showYear", true)) date.unshift(now.getFullYear());
        text = date.join(safeSeparator("delimiter", "-"));
        if (/\.getDay\s*\(\s*\)/.test(source)) text += " " + weekday;
        if ((read("showDate", false) && source.includes("scriptProperties.showDate")) || read("showCD", false)) text = "";
      }
    }
    return text;
  };
  return {
    engine: {},
    hasUpdate: true,
    thisLayer: { get pointsize() { return layer.textPointsize; }, get font() { return layer.textFont; } },
    init: format,
    callUpdate: format,
    applyUserProperties(next) { properties = { ...properties, ...next }; previousSecond = -1; },
  };
};

function base64(bytes) {
  if (typeof bytes.toBase64 === "function") return bytes.toBase64();
  let value = "";
  for (let offset = 0; offset < bytes.length; offset += 16384)
    value += String.fromCharCode(...bytes.subarray(offset, offset + 16384));
  return btoa(value);
}

// A mode is a device-wide playback preference. Only the current scene owns
// its adaptive tier, so loading a new scene never inherits an overload.
const sceneMode = Object.freeze({ auto: 0, quality: 1, balanced: 2, eco: 3, custom: 4 });
const full = 0, balanced = 1, eco = 2, overload = 3;
// The final two steps share one canvas and codec. If a saturated CPU still
// drops frames at 10 fps, leave the encoder more time without resizing again.
const tierRates = [60, 30, 15, 10, 8];

function sceneSize(width, height, tier) {
  if (tier === full) return [width, height];
  const edge = tier === balanced ? 1920 : tier === eco ? 1280 : 960;
  const scale = Math.min(1, edge / Math.max(width, height), edge * 9 / 16 / Math.min(width, height));
  const even = n => Math.max(2, Math.round(n * scale / 2) * 2);
  return [even(width), even(height)];
}

function softwareCanvas(canvas) {
  // Reuse the scene context. Never allocate a second device, store adapter
  // names or presume that integrated graphics are slow.
  try {
    const gl = canvas.getContext("webgl2") ?? canvas.getContext("webgl");
    const info = gl?.getExtension("WEBGL_debug_renderer_info");
    const renderer = gl?.getParameter(info ? info.UNMASKED_RENDERER_WEBGL : gl.RENDERER);
    return /swiftshader|llvmpipe|lavapipe|softpipe|software|basic render/i.test(renderer ?? "");
  } catch { return false; }
}

function playbackPolicy(software) {
  let mode = sceneMode.auto, best = software ? eco : full, tier = best;
  let slow = 0, steady = 0, retryAt = 0, retryDelay = 20000, promotedAt = -Infinity;
  function reset() { slow = steady = 0; }
  function select(next) {
    if (next === mode || !Number.isInteger(next) || next < sceneMode.auto || next > sceneMode.custom) return false;
    mode = next;
    reset();
    retryAt = 0;
    retryDelay = 20000;
    promotedAt = -Infinity;
    const previous = tier;
    tier = mode === sceneMode.auto ? best : mode === sceneMode.custom ? full : mode - 1;
    return tier !== previous;
  }
  function limitTo(next) {
    best = Math.max(best, next);
    if (mode !== sceneMode.auto || tier >= best) return false;
    reset();
    tier = best;
    return true;
  }
  function unavailable() {
    // No codec at this size. Preserve the preference for the next scene.
    if (tier >= overload) return false;
    tier++;
    best = Math.max(best, tier);
    reset();
    return true;
  }
  function observe(now, ratio) {
    if (mode !== sceneMode.auto) return false;
    slow = ratio < .78 ? slow + 1 : 0;
    steady = ratio >= .96 ? steady + 1 : 0;
    // Two bad windows to step down. Recover one level only after a long
    // stable period. A failed promotion must not cause repeated resizing.
    if (slow >= 2 && tier + 1 < tierRates.length) {
      tier++;
      // When a promotion fails, increasingly space out further probes.
      // A genuinely recovered device can still ascend one rung every 20s.
      retryDelay = now - promotedAt < 15000 ? Math.min(300000, retryDelay * 4) : 20000;
      retryAt = Math.max(retryAt, now + retryDelay);
      promotedAt = -Infinity;
    } else if (steady >= 10 && tier > best && now >= retryAt) {
      tier--;
      promotedAt = now;
      retryAt = now + 20000;
    } else return false;
    reset();
    return true;
  }
  return {
    get tier() { return Math.min(tier, overload); },
    get fps() { return tierRates[tier]; },
    select, limitTo, unavailable, reset, observe,
  };
}

async function* encoderChoices(width, height, tier, resolution = 0, customFps = 0, probe = null) {
  let [w, h] = sceneSize(width, height, tier);
  if (resolution) {
    const scale = Math.min(1, resolution * 16 / 9 / Math.max(width, height), resolution / Math.min(width, height));
    w = Math.max(2, Math.min(Math.floor(width / 2) * 2, Math.round(width * scale / 2) * 2));
    h = Math.max(2, Math.min(Math.floor(height / 2) * 2, Math.round(height * scale / 2) * 2));
  }
  const cap = customFps || tierRates[tier];
  // Probe in preference order on demand. Waiting for every software fallback
  // delays the first hardware keyframe even when the first choice works.
  for (const [codec, hardware, size, fps] of [
    ["avc1.640033", "prefer-hardware", [w, h], cap],
    ["avc1.640033", "no-preference", [w, h], cap],
    ["vp8", "prefer-hardware", [w, h], Math.min(cap, 30)],
    ["vp8", "no-preference", sceneSize(w, h, balanced), Math.min(cap, 30)],
  ]) {
    const [safeWidth, safeHeight] = size;
    const config = encoderConfig(codec, hardware, safeWidth, safeHeight, fps);
    const support = probe && codec === "avc1.640033" && hardware === "prefer-hardware" &&
      probe.width === safeWidth && probe.height === safeHeight && fps === tierRates[0]
      ? probe.result : VideoEncoder.isConfigSupported(config).catch(() => null);
    if ((await support)?.supported) {
      yield config;
    } else if (hardware === "prefer-hardware" && codec.startsWith("avc1")) {
      // Some drivers reject the optional fixed-rate hint above 1080p even
      // when they can encode the full stream. Keep the size and bitrate;
      // VideoFrame timestamps still carry the exact requested cadence.
      const { framerate, ...variableRate } = config;
      if ((await VideoEncoder.isConfigSupported(variableRate).catch(() => null))?.supported)
        yield variableRate;
    }
  }
}

function encoderConfig(codec, hardware, width, height, fps) {
  return {
    codec, width, height, framerate: fps,
    bitrate: Math.max(3_500_000, Math.round(width * height * fps * .08)),
    hardwareAcceleration: hardware, latencyMode: "realtime",
    ...(codec.startsWith("avc1") ? { avc: { format: "avc" } } : {}),
  };
}

// Asking for the first hardware capability can take longer than loading a
// texture. Only the manager's imminent switches opt in. Do not allocate a
// codec, capture a frame or send packets before the visibility lease arrives.
function primeHardware(width, height) {
  if (root.dataset.prime !== "1" || root.dataset.inspector === "1" ||
      typeof VideoEncoder !== "function" || typeof VideoFrame !== "function") return null;
  const fps = tierRates[0];
  const config = encoderConfig("avc1.640033", "prefer-hardware", width, height, fps);
  return { width, height, result: Promise.resolve().then(() => VideoEncoder.isConfigSupported(config)).catch(() => null) };
}

// A scene can finish loading before its first video texture arrives. A
// tiny JPEG can be a clear color. Probe just those frames, once per host,
// and bound the wait so intentional flat backgrounds still open.
async function firstSceneFrame(source, quality) {
  const first = await canvasBlob(source, quality);
  if (!first || first.size > 1200 + source.width * source.height / 56 || abort.signal.aborted) return first;
  try {
    const probe = new OffscreenCanvas(24, 14).getContext("2d", { willReadFrequently: true });
    if (!probe) return first;
    const start = performance.now();
    for (let attempt = 0; attempt < 12 && !abort.signal.aborted; attempt++) {
      probe.drawImage(source, 0, 0, 24, 14);
      const pixels = probe.getImageData(0, 0, 24, 14).data;
      for (let p = 4; p < pixels.length; p += 4) {
        if (Math.abs(pixels[p] - pixels[0]) > 3 || Math.abs(pixels[p + 1] - pixels[1]) > 3 ||
            Math.abs(pixels[p + 2] - pixels[2]) > 3) return (await canvasBlob(source, quality)) ?? first;
      }
      if (performance.now() - start >= 760) break;
      await sleep(60);
      await new Promise(requestAnimationFrame);
    }
  } catch { /* A browser without a readable probe can still display its JPEG. */ }
  return first;
}

// WebWallGL retains its source for late reads. Supplying the directory API
// for large packages lets it keep a small index instead of the whole archive.
async function sceneDirectory(signal) {
  const index = await fetch("./scene/index", { signal });
  if (!index.ok) return null;
  const { names, inline } = await index.json();
  const ids = new Map(names.map((name, id) => [name, id]));
  // Material definitions can be visited hundreds of times. Keep a small
  // bounded metadata cache and coalesce concurrent reads of large assets.
  const cache = new Map();
  let bytes = 0;
  for (const [id, content] of inline) {
    const data = typeof Uint8Array.fromBase64 === "function" ? Uint8Array.fromBase64(content)
      : Uint8Array.from(atob(content), c => c.charCodeAt(0));
    bytes += data.length;
    cache.set(id, data);
  }
  async function readEntry(id, signal) {
    const response = await fetch("./scene/part/" + id, { signal });
    if (!response.ok) throw new Error("Scene entry unavailable");
    return new Uint8Array(await response.arrayBuffer());
  }
  return {
    entry: "scene.json",
    async read(name, signal) {
      const id = ids.get(name);
      if (id === undefined) return null;
      if (cache.has(id)) return cache.get(id);
      const request = readEntry(id, signal);
      cache.set(id, request);
      try {
        const data = await request;
        if (data.length <= 64 * 1024 && bytes + data.length <= 1024 * 1024) {
          bytes += data.length;
          cache.set(id, data);
        }
        return data;
      } finally {
        if (cache.get(id) === request) cache.delete(id);
      }
    },
    bytes: () => bytes,
  };
}

async function run() {
  const width = Number(root.dataset.width);
  const height = Number(root.dataset.height);
  const scene = WebWallGL.createScene(root, { fps: 60, renderDpr: 1, scripts: false, volume: 0, localAssets: "off" });
  const assets = WebWallGL.httpSource("./scene");
  if (root.dataset.indexed === "1") assets.sceneDir = sceneDirectory;
  let codecProbe = primeHardware(width, height);
  await scene.load(assets);
  // On a software rasterizer, queued full-size draws can delay readback by
  // seconds. Leave time for late video textures during the 760 ms poster
  // probe. configure() sets the actual playback rate after the first frame.
  const software = root.dataset.inspector !== "1" && softwareCanvas(scene.canvas);
  if (software) scene.setFps(3);
  await startWidgets();
  startClockHands(globalThis.studioRotate, JSON.parse(root.dataset.hands ?? "[]"));
  await new Promise(requestAnimationFrame);
  await new Promise(requestAnimationFrame);
  const source = scene.canvas;
  if (!source?.width || !source.height) return;
  if (root.dataset.inspector === "1") {
    // Studio alone requests this small, muted preview. One frame may be
    // in flight. The wallpaper's encoder and playback settings stay separate.
    scene.setFps(15);
    let initial = true;
    try {
      while (!abort.signal.aborted) {
        const start = performance.now();
        const frame = await (initial ? firstSceneFrame(source, .88) : canvasBlob(source, .88));
        initial = false;
        if (!frame || frame.size > 1_500_000 || !(await submit("./poster", frame, "image/jpeg")).ok) break;
        await sleep(Math.max(0, 1000 / 15 - (performance.now() - start)));
      }
    } finally { scene.pause(); }
    return;
  }
  for (const quality of [.93, .82, .7]) {
    const poster = await (quality === .93 ? firstSceneFrame(source, quality) : canvasBlob(source, quality));
    if (poster && poster.size <= 1_500_000) {
      if (!(await submit("./poster", poster, "image/jpeg")).ok) return;
      break;
    }
    if (quality === .7) return;
  }

  let rendererActive = false;
  let requestedFps = 60;
  let activeCheck = 0;
  // An intra frame can consume most of the encoder's budget for the next
  // quarter second. Request one only on startup, resume or lost references.
  let keyRequestedAt = -Infinity;
  let captureAt = 0;
  let needKey = true;
  let failure = false;
  let queue = [];
  let decoderConfig;
  let posting = false;
  let lastPost = 0;
  let choices;
  let idleSince = 0;
  let sampleStart, submitted, delivered, blockedUntil;
  let encoder;
  let target;
  const resized = document.createElement("canvas");
  let resizedContext;

  const policy = playbackPolicy(software);
  let resizeUntil = 0;
  let selectedMode = 0, requestedResolution = 0;
  const streamFps = () => Math.min(requestedFps, policy.fps, target.framerate ?? 60);
  function restartTier() {
    releaseEncoder();
    choices = undefined;
    failure = false;
  }

  function releaseEncoder() {
    const old = encoder;
    encoder = undefined;
    if (old && old.state !== "closed") old.close();
    decoderConfig = null;
    queue = [];
    if (resizedContext) {
      resized.width = resized.height = 0;
      resizedContext = null;
    }
    meterContext = null;
  }

  function resetSample(now) {
    sampleStart = now;
    submitted = delivered = blockedUntil = 0;
  }

  function configure(candidate) {
    target = candidate;
    if (!target) return false;
    const width = target.width, height = target.height;
    if (root.style) {
      root.style.width = width + "px";
      root.style.height = height + "px";
    }
    resizeUntil = performance.now() + 130;
    captureAt = 0;
    needKey = true;
    failure = false;
    keyRequestedAt = -Infinity;
    scene.setFps(streamFps());
    const currentEncoder = new VideoEncoder({
      error: () => { if (encoder === currentEncoder) failure = true; },
      output: (chunk, metadata) => {
        if (encoder !== currentEncoder || !rendererActive) return;
        delivered++;
        if (metadata?.decoderConfig) {
          const config = metadata.decoderConfig;
          decoderConfig = { codec: config.codec, width, height,
            description: config.description ? base64(new Uint8Array(config.description)) : "" };
        }
        if (chunk.byteLength > 1_100_000 || queue.length === 10) {
          queue = [];
          needKey = true;
          return;
        }
        if (needKey && !queue.length && chunk.type !== "key") return;
        if (chunk.type === "key") needKey = false;
        const bytes = new Uint8Array(chunk.byteLength);
        chunk.copyTo(bytes);
        queue.push([chunk.type === "key" ? 1 : 0, chunk.timestamp, base64(bytes)]);
      },
    });
    encoder = currentEncoder;
    try { encoder.configure(target); }
    catch { failure = true; }
    return true;
  }

  scene.pause();
  if (typeof VideoEncoder !== "function" || typeof VideoFrame !== "function") return;
  const startupUntil = performance.now() + 1200;
  try {
    while (!abort.signal.aborted) {
      let now = performance.now();
      if (now >= activeCheck) {
        const activity = await fetch("./activity", { signal: abort.signal });
        const active = activity.status === 204;
        const setting = activity.headers.get("X-Studio-Performance");
        let reconfigure = false;
        if (active && setting != null) {
          const mode = Number(setting);
          if (Number.isInteger(mode) && mode >= 0 && mode <= 4) {
            const changed = mode !== selectedMode && (mode === 4 || selectedMode === 4);
            selectedMode = mode;
            reconfigure = policy.select(mode) || changed;
          }
          const resolution = Number(activity.headers.get("X-Studio-Resolution"));
          if (selectedMode === 4 && [0, 360, 480, 540, 720, 900, 1080, 1440, 2160].includes(resolution) && requestedResolution !== resolution) {
            requestedResolution = resolution;
            reconfigure = true;
          }
        }
        const fps = Number(activity.headers.get("X-Studio-Fps"));
        if ([15, 24, 30, 45, 60].includes(fps) && requestedFps !== fps) {
          requestedFps = fps;
          if (selectedMode === 4) reconfigure = true;
          policy.reset();
          captureAt = 0;
          if (encoder) scene.setFps(streamFps());
          resetSample(now);
        }
        if (reconfigure) restartTier();
        if (active && activity.headers.get("X-Studio-Key") === "1") needKey = true;
        activeCheck = now + (active ? 240 : now < startupUntil ? 30 : 160);
        if (active !== rendererActive) {
          rendererActive = active;
          policy.reset();
          if (active) {
            needKey = true;
            keyRequestedAt = -Infinity;
            captureAt = 0;
            resetSample(now);
            scene.resume();
          } else {
            idleSince = now;
            scene.pause();
            queue = [];
          }
        }
      }
      if (pendingStill) {
        const id = pendingStill;
        pendingStill = 0;
        if (rendererActive) void sendWidgetStill(source, id).catch(() => {});
        else {
          scene.resume();
          try { await sendWidgetStill(source, id).catch(() => {}); }
          finally { scene.pause(); }
        }
      }
      if (!rendererActive) {
        // The activity lease already filters short gaps. Keep the warm
        // scene for stills, but retire codec buffers after a longer pause.
        if (encoder && now - idleSince >= 3200) restartTier();
        await sleep(now < startupUntil ? 20 : 100);
        continue;
      }
      if (failure) {
        releaseEncoder();
        failure = false;
      }
      if (!encoder) {
        // Probes follow the actual stream size. Some integrated encoders
        // support 1080p at 30 fps but cannot encode the full source.
        choices ??= encoderChoices(width, height, policy.tier, selectedMode === 4 ? requestedResolution : 0,
          selectedMode === 4 ? requestedFps : 0, codecProbe);
        codecProbe = null;
        if (abort.signal.aborted) break;
        const candidate = (await choices.next()).value;
        if (abort.signal.aborted) break;
        if (policy.tier === full && candidate?.hardwareAcceleration !== "prefer-hardware"
            && policy.limitTo(balanced)) {
          restartTier();
          continue;
        }
        if (!configure(candidate)) {
          if (policy.unavailable()) { restartTier(); continue; }
          break;
        }
        if (failure) continue;
        now = performance.now();
        resetSample(now);
      }
      const period = 1000 / streamFps();
      const elapsed = now - sampleStart;
      if (elapsed >= 2000) {
        // A variable-rate hardware probe can silently drop frames. A busy
        // fixed-rate software encoder may still be productive. Keep it and
        // adapt to measured throughput instead of abandoning the scene.
        if (elapsed <= 3200 && ((submitted >= 3 && !delivered) ||
            (!target.framerate && submitted >= 12 && delivered < submitted * .75))) {
          failure = true;
          continue;
        }
        // Do not count a hidden/suspended window or one long OS stall as
        // sustained device pressure. No extra timers run in the background.
        const previousTier = policy.tier;
        if (elapsed > 3200) policy.reset();
        else if (policy.observe(now, delivered * period / elapsed)) {
          if (previousTier !== policy.tier) {
            restartTier();
            continue;
          }
          scene.setFps(streamFps());
          captureAt = 0;
          resetSample(now);
          continue;
        }
        resetSample(now);
      }
      if (encoder.encodeQueueSize >= 3 && now + 1 >= Math.max(captureAt, blockedUntil)) {
        submitted++;
        blockedUntil = now + period;
      }
      if (encoder.encodeQueueSize < 3 && now + 1 >= captureAt) {
        // WebWallGL follows the root's client size on its next render. Keep
        // the last displayed frame until then; use a bounded scaling fallback
        // for scene backends that do not resize their drawing buffer.
        const different = source.width !== target.width || source.height !== target.height;
        if (different && now < resizeUntil) {
          await new Promise(requestAnimationFrame);
          continue;
        }
        if (different && !resizedContext) {
          resized.width = target.width;
          resized.height = target.height;
          resizedContext = resized.getContext("2d", { alpha: false });
          if (!resizedContext) { failure = true; continue; }
        } else if (!different && resizedContext) {
          resized.width = resized.height = 0;
          resizedContext = null;
        }
        // A slow encoder may not have emitted the requested slice yet.
        // Never queue a string of keyframes while waiting for its callback.
        const key = needKey && now - keyRequestedAt >= 240;
        if (key) keyRequestedAt = now;
        // Use a media clock, not the exact wake-up time of the browser.
        // Keep sub-refresh jitter off the decoder timeline, but never encode
        // a burst of stale frames to catch up after a missed deadline.
        const stamp = captureAt && now - captureAt < period ? captureAt : now;
        captureAt = stamp + period;
        if (resizedContext) resizedContext.drawImage(source, 0, 0, resized.width, resized.height);
        const frame = new VideoFrame(withMeter(resizedContext ? resized : source, resizedContext), { timestamp: Math.round(stamp * 1000) });
        submitted++;
        try { encoder.encode(frame, { keyFrame: key }); }
        catch { failure = true; }
        finally { frame.close(); }
      }
      if (!posting && decoderConfig && queue.length && now - lastPost >= 49) {
        posting = true;
        lastPost = now;
        const sender = encoder;
        const frames = queue;
        queue = [];
        void submit("./packet", JSON.stringify({ config: decoderConfig, frames }), "application/json")
          .then(response => { if (encoder === sender && !response.ok) needKey = true; })
          .catch(() => { if (encoder === sender) needKey = true; })
          .finally(() => { posting = false; });
      }
      await new Promise(requestAnimationFrame);
    }
  } finally {
    releaseEncoder();
    scene.pause();
  }
}

window.addEventListener("pagehide", () => abort.abort(), { once: true });
run().catch(() => abort.abort());
