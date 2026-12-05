// Inspect packaged scene metadata without evaluating any author code.
const MAX_ENTRIES = 4096;
const MAX_NAME_BYTES = 1024;
const MAX_SCENE_BYTES = 4 * 1024 * 1024;
const MAX_SCRIPT_BYTES = 100_000;

function findSceneEntry(packageBytes, totalLength) {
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
    for (let index = 0; index < count; index++) {
      const nameLength = readU32();
      if (nameLength < 1 || nameLength > MAX_NAME_BYTES || position + nameLength > packageBytes.length) return null;
      const name = packageBytes.subarray(position, position + nameLength).toString("utf8");
      position += nameLength;
      const offset = readU32();
      const length = readU32();
      if (name === "scene.json") {
        if (entry || !length || length > MAX_SCENE_BYTES) return null;
        entry = { offset, length };
      }
    }
    if (!entry || entry.offset + entry.length > totalLength - position) return null;
    return { offset: position + entry.offset, length: entry.length };
  } catch {
    return null;
  }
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

export async function readScenePatch(file) {
  const info = await file.stat();
  if (!info.isFile() || info.size < 16 || info.size > 128 * 1024 * 1024) return null;
  const maxIndexBytes = 16 + MAX_ENTRIES * (12 + MAX_NAME_BYTES);
  const index = Buffer.alloc(Math.min(info.size, maxIndexBytes));
  const indexRead = await file.read(index, 0, index.length, 0);
  const entry = findSceneEntry(index.subarray(0, indexRead.bytesRead), info.size);
  if (!entry) return null;
  const bytes = Buffer.alloc(entry.length);
  const content = await file.read(bytes, 0, bytes.length, entry.offset);
  if (content.bytesRead !== bytes.length) return null;
  let metadata;
  try { metadata = JSON.parse(bytes.toString("utf8")); } catch { return null; }
  const ids = new Set(audioTemplateIds(metadata));
  if (!ids.size) return null;
  for (const object of metadata.objects) {
    if (ids.has(object.id)) object.visible = false;
  }
  const patched = Buffer.from(JSON.stringify(metadata), "utf8");
  if (patched.length > bytes.length) return null;
  const padded = Buffer.alloc(bytes.length, 0x20);
  patched.copy(padded);
  return { offset: entry.offset, bytes: padded };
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
