import { createHash } from 'node:crypto';
import { lstat, open, readFile, readdir, realpath, stat } from 'node:fs/promises';
import { basename, extname, isAbsolute, join, relative, resolve, win32 } from 'node:path';
import { createSteamDiscoveryKit } from './vendor/steam-discovery.mjs';
import { createWallpaperScanKit } from './vendor/wallpaper-scan.mjs';

const APP_ID = '431960';
const MAX_PROJECT_BYTES = 2 * 1024 * 1024;
const imageExtensions = new Set(['.jpg', '.jpeg', '.png', '.webp', '.gif', '.bmp', '.avif']);
const videoExtensions = new Set(['.mp4', '.webm', '.mkv', '.avi', '.mov']);

async function isFile(path) {
  try { return (await stat(path)).isFile(); } catch { return false; }
}

async function isDirectory(path) {
  try { return (await stat(path)).isDirectory(); } catch { return false; }
}

async function exists(path) {
  try { await stat(path); return true; } catch { return false; }
}

function within(root, target) {
  const part = relative(root, target);
  return part !== '' && part !== '..' && !part.startsWith(`..${process.platform === 'win32' ? '\\' : '/'}`) && !isAbsolute(part);
}

// Require real paths as well as lexical containment. Untrusted project metadata
// must not make a later asset server traverse links outside its project root.
async function safeAsset(root, name) {
  if (typeof name !== 'string' || !name.trim() || isAbsolute(name)) return null;
  const target = resolve(root, name);
  if (!within(root, target)) return null;
  try {
    const realRoot = await realpath(root);
    const realTarget = await realpath(target);
    return within(realRoot, realTarget) ? realTarget : null;
  } catch { return null; }
}

function stableId(source, path) {
  const key = process.platform === 'win32' ? path.toLowerCase() : path;
  return `${source}-${createHash('sha256').update(key).digest('hex').slice(0, 24)}`;
}

function candidates(type, hasFile, hasPreview, hasEmbeddedVideo = false) {
  const result = [];
  if (type === 'application') return [{ backend: 'application', status: 'unsupported', reason: '不运行第三方程序' }];
  if (type === 'scene') {
    result.push({ backend: 'webwallgl', status: hasFile ? 'unverified' : 'unavailable', reason: hasFile ? '尚未验证场景渲染器' : '场景文件缺失' });
    result.push({ backend: 'sceneviewer', status: 'unverified', reason: '尚未检查备用渲染器' });
    if (hasEmbeddedVideo) result.push({ backend: 'embedded-video', status: 'unverified', reason: '可尝试项目目录内视频，尚未验证解码' });
  } else if (type === 'web') {
    result.push({ backend: 'isolated-web', status: hasFile ? 'unverified' : 'unavailable', reason: hasFile ? '尚未验证隔离环境' : '网页入口缺失' });
  } else {
    result.push({ backend: type === 'video' ? 'video' : 'picture', status: hasFile ? 'unverified' : 'unavailable', reason: hasFile ? '尚未验证解码' : '媒体文件缺失' });
  }
  if (hasPreview) result.push({ backend: 'preview', status: 'unverified', reason: '可尝试项目预览图' });
  result.push({ backend: 'previous', status: 'available', reason: '保留当前外观' });
  return result;
}

const scanKit = createWallpaperScanKit({
  WE_APPID: APP_ID,
  pathExistsP: exists,
  isFileP: isFile,
  isDirectoryP: isDirectory,
  extOf: (path) => extname(path).slice(1).toLowerCase(),
  schemeToCss: () => null,
});

async function projectRecord(directory, source) {
  try {
    const info = await lstat(directory);
    if (!info.isDirectory() || info.isSymbolicLink()) return null;
    const projectFile = await safeAsset(directory, 'project.json');
    if (!projectFile || (await stat(projectFile)).size > MAX_PROJECT_BYTES) return null;
    const metadata = JSON.parse(await readFile(projectFile, 'utf8'));
    if (!metadata || typeof metadata !== 'object' || Array.isArray(metadata)) return null;
    // Upstream's picture parser enumerates preset paths before it validates them.
    // Validate those paths before invoking it, including their resolved targets.
    for (const field of ['customdirectory', 'image']) {
      const value = metadata.preset?.[field];
      if (typeof value === 'string' && value.trim() && !(await safeAsset(directory, value))) return null;
    }
    const project = await scanKit.readProjectP(directory);
    if (!project) return null;
    let main = await safeAsset(directory, project.file);
    if (project.type === 'scene' && !main) {
      // Only feed the upstream resolver a verified declared path.
      const sceneFile = await scanKit.resolveSceneMainFileP(directory, null);
      main = await safeAsset(directory, sceneFile);
    }
    if (main && !(await isFile(main))) main = null;
    let preview = await safeAsset(directory, project.preview);
    if (preview && !(await isFile(preview))) preview = null;
    const slides = [];
    for (const slide of project.slides || []) {
      const file = await safeAsset(directory, slide);
      if (file && await isFile(file)) slides.push(file);
    }
    let embeddedVideo = null;
    if (project.type === 'scene') {
      const entries = await readdir(directory, { withFileTypes: true });
      for (const entry of entries) {
        if (!entry.isFile() || !videoExtensions.has(extname(entry.name).toLowerCase())) continue;
        embeddedVideo = await safeAsset(directory, entry.name);
        if (embeddedVideo) break;
      }
    }
    const type = project.type === 'image' ? (slides.length > 1 ? 'slideshow' : 'picture') : project.type;
    const resolved = await realpath(directory);
    const id = stableId(source, resolved);
    return {
      public: { id, title: project.title, type, source,
        rating: typeof metadata.contentrating === 'string' ? metadata.contentrating.toLowerCase().slice(0, 20) : null,
        candidates: candidates(type, Boolean(main), Boolean(preview), Boolean(embeddedVideo)), slideCount: slides.length, slideIntervalMs: project.slideIntervalMs },
      private: { directory: resolved, main, preview, slides, embeddedVideo },
    };
  } catch { return null; }
}

async function fileRecord(file, source) {
  try {
    const info = await lstat(file);
    if (!info.isFile() || info.isSymbolicLink()) return null;
    const extension = extname(file).toLowerCase();
    const type = imageExtensions.has(extension) ? 'picture' : videoExtensions.has(extension) ? 'video' : null;
    if (!type) return null;
    const main = await realpath(file);
    return { public: { id: stableId(source, main), title: basename(file), type, source, candidates: candidates(type, true, false), slideCount: 0, slideIntervalMs: null }, private: { main, preview: null, slides: [] } };
  } catch { return null; }
}

async function hiddenNames(root) {
  try {
    const path = await safeAsset(root, 'visibility.json');
    if (!path || (await stat(path)).size > MAX_PROJECT_BYTES) return new Set();
    const names = new Set();
    const visit = (node) => {
      if (!node || typeof node !== 'object' || Array.isArray(node)) return;
      for (const [key, value] of Object.entries(node)) {
        if (value === false) names.add(key.split(/[\\/]/).pop());
        else if (value && typeof value === 'object') visit(value);
      }
    };
    visit(JSON.parse(await readFile(path, 'utf8')));
    return names;
  } catch { return new Set(); }
}

// Read the WE-owned configuration independently of the display-only vendor
// reader. A failed read must never look like an authoritative empty list.
async function readPlaylistSource(root) {
  let handle;
  try {
    handle = await open(join(root, 'config.json'), 'r');
    const info = await handle.stat();
    if (!info.isFile() || info.size > 8 * 1024 * 1024) return { status: 'invalid', rows: [] };
    const buffer = Buffer.alloc(info.size + 1);
    let offset = 0;
    while (offset < buffer.length) {
      const { bytesRead } = await handle.read(buffer, offset, buffer.length - offset, offset);
      if (!bytesRead) break;
      offset += bytesRead;
    }
    if (offset !== info.size) return { status: 'invalid', rows: [] };
    const config = JSON.parse(buffer.subarray(0, offset).toString('utf8'));
    if (!config || typeof config !== 'object' || Array.isArray(config)) return { status: 'invalid', rows: [] };
    let status = 'complete';
    let recognized = false;
    const rows = [];
    for (const [profileName, profile] of Object.entries(config)) {
      const general = profile?.general;
      let list;
      let selected = false;
      if (Array.isArray(general?.playlists)) {
        recognized = true;
        list = general.playlists;
      } else if (general?.playlists != null) {
        status = 'partial';
        continue;
      }
      const monitors = general?.wallpaperconfig?.selectedwallpapers;
      if (!list && monitors && typeof monitors === 'object' && !Array.isArray(monitors)) {
        // A monitor can keep the last selected list even after it was deleted.
        // Without the inventory these entries cannot authorize pruning.
        status = 'partial';
        selected = true;
        list = Object.values(monitors).map((monitor) => monitor?.playlist).filter((row) => row != null);
        if (list.length) recognized = true;
      }
      // Config also contains global scalar values and profiles with only
      // editor/user settings. Neither is a playlist source.
      if (!list) continue;
      const names = new Map();
      const selectedSeen = new Set();
      for (const row of list) {
        if (!row || typeof row !== 'object' || !Array.isArray(row.items)) { status = 'partial'; continue; }
        if (row.items.some((item) => typeof item !== 'string' || !item.trim())) status = 'partial';
        const items = row.items.filter((item) => typeof item === 'string' && item.trim());
        const name = typeof row.name === 'string' ? row.name.replace(/[\u0000-\u001f\u007f]/g, ' ').trim().slice(0, 80) : '';
        if (!name) { status = 'partial'; continue; }
        // Monitor fallback may repeat the same playlist on multiple displays.
        const settings = row.settings && typeof row.settings === 'object' ? row.settings : {};
        const signature = JSON.stringify([name, items, settings.order, settings.delay]);
        if (selected && selectedSeen.has(signature)) continue;
        selectedSeen.add(signature);
        const key = name.toLowerCase();
        const occurrence = names.get(key) ?? 0;
        names.set(key, occurrence + 1);
        rows.push({ profileName, name, occurrence, items, settings });
      }
    }
    return { status: recognized ? status : 'invalid', rows };
  } catch (error) {
    return { status: error?.code === 'ENOENT' ? 'missing' : 'invalid', rows: [] };
  } finally {
    await handle?.close();
  }
}

// Overlap independent filesystem requests without creating a task or opening
// handles for every wallpaper. Preserve discovery order for ties and playlists.
export async function mapCatalogItems(rows, read) {
  const output = new Array(rows.length);
  let cursor = 0;
  async function worker() {
    while (cursor < rows.length) {
      const index = cursor++;
      output[index] = await read(rows[index]);
    }
  }
  await Promise.all(Array.from({ length: Math.min(4, rows.length) }, worker));
  return output;
}

async function enumerateRoot(root, source, records) {
  let entries;
  try { entries = await readdir(root, { withFileTypes: true }); } catch { return; }
  const hidden = await hiddenNames(root);
  const found = await mapCatalogItems(entries, (entry) => {
    if (hidden.has(entry.name) || entry.isSymbolicLink()) return null;
    const path = join(root, entry.name);
    return entry.isDirectory() ? projectRecord(path, source) : source === 'custom' ? fileRecord(path, source) : null;
  });
  for (const record of found) {
    if (record) records.set(record.public.id, record);
  }
}

function rootKey(root) {
  const absolute = resolve(root);
  return process.platform === 'win32' ? absolute.toLowerCase() : absolute;
}

// Steam probes and libraryfolders.vdf can spell the same root differently.
// Match playlist identity before scanning, keeping the first path for I/O.
function distinctRoots(roots) {
  const unique = new Map();
  for (const root of roots) {
    const key = rootKey(root);
    if (!unique.has(key)) unique.set(key, root);
  }
  return [...unique.values()];
}

/** Build a local catalog; only snapshot() is suitable for the renderer. */
export async function createCatalog({ steamRoots = [], customRoots = [], autoDiscover = true } = {}) {
  const records = new Map();
  const discovery = createSteamDiscoveryKit({ WE_APPID: APP_ID, pathExistsP: exists });
  const libraries = new Set(steamRoots.filter(isAbsolute).map((path) => resolve(path)));
  let install = null;
  if (autoDiscover) {
    install = await discovery.locateWallpaperEngineP();
    for (const library of await discovery.owningLibrariesP()) libraries.add(resolve(library));
    // A workshop library need not itself own the app. Include every library
    // listed by Steam and let enumerateRoot check for workshop content.
    for (const root of await discovery.steamProbeDirsP()) {
      try {
        const vdf = await readFile(join(root, 'steamapps', 'libraryfolders.vdf'), 'utf8');
        for (const match of vdf.matchAll(/^\s*"path"\s+"([^"]+)"\s*$/gm)) {
          const path = match[1].replace(/\\\\/g, '\\');
          if (isAbsolute(path)) libraries.add(resolve(path));
        }
      } catch { /* A missing Steam library index is normal. */ }
    }
  }
  const installCandidates = install ? [install] : [];
  for (const library of distinctRoots(libraries)) {
    const candidate = join(library, 'steamapps', 'common', 'wallpaper_engine');
    if (await isDirectory(candidate)) installCandidates.push(candidate);
    await enumerateRoot(join(library, 'steamapps', 'workshop', 'content', APP_ID), 'workshop', records);
  }
  const installRoots = distinctRoots(installCandidates);
  for (const root of installRoots) {
    await enumerateRoot(join(root, 'projects', 'defaultprojects'), 'wallpaper-engine', records);
    await enumerateRoot(join(root, 'projects', 'myprojects'), 'wallpaper-engine', records);
  }
  for (const root of customRoots.filter(isAbsolute)) {
    const path = resolve(root);
    if (await isFile(path)) {
      const record = await fileRecord(path, 'custom');
      if (record) records.set(record.public.id, record);
    } else if (await isDirectory(path)) {
      const record = await projectRecord(path, 'custom');
      if (record) records.set(record.public.id, record);
      else await enumerateRoot(path, 'custom', records);
    }
  }
  return {
    snapshot: () => [...records.values()].map((item) => structuredClone(item.public)).sort((a, b) => a.title.localeCompare(b.title)),
    resolveLocal: (id) => records.has(id) ? structuredClone(records.get(id).private) : null,
    async playlists() {
      return (await this.playlistSnapshot()).playlists;
    },
    async playlistSnapshot() {
      const pathKey = (file) => win32.normalize(file).toLowerCase();
      const byPath = new Map();
      const workshop = new Map();
      for (const { public: item, private: local } of records.values()) {
        if (!local.directory) continue;
        for (const asset of [local.directory, join(local.directory, 'project.json'), local.main]) {
          if (asset) byPath.set(pathKey(asset), item.id);
        }
        if (item.source === 'workshop') workshop.set(basename(local.directory), item.id);
      }
      const playlists = [];
      const statuses = [];
      let unresolvedCount = 0;
      for (const root of installRoots) {
        const source = await readPlaylistSource(root);
        statuses.push(source.status);
        for (const row of source.rows) {
          if (playlists.length >= 60) { statuses.push('partial'); break; }
          const items = new Set();
          for (const entry of row.items) {
            const match = /(?:^|[\\/])431960[\\/](\d+)(?:[\\/]|$)/.exec(entry);
            const id = byPath.get(pathKey(entry)) ?? byPath.get(pathKey(join(root, entry)))
              ?? workshop.get(entry) ?? workshop.get(match?.[1]);
            if (!id) { unresolvedCount++; continue; }
            if (items.size >= 1000 && !items.has(id)) { statuses.push('partial'); continue; }
            items.add(id);
          }
          const identity = JSON.stringify([rootKey(root),
            row.profileName, row.name.toLowerCase(), row.occurrence]);
          playlists.push({
            id: `steam-${createHash('sha256').update(identity).digest('hex').slice(0, 24)}`,
            name: row.name, wallpaperIds: [...items],
            intervalMinutes: Math.max(1, Math.min(1440, Math.round(Number.isFinite(row.settings.delay) ? row.settings.delay : 5))),
            shuffle: row.settings.order === 'random',
          });
        }
      }
      const status = !statuses.length ? 'missing'
        : statuses.every((value) => value === 'complete') ? 'complete'
          : statuses.every((value) => value === 'missing') ? 'missing'
            : statuses.every((value) => value === 'invalid') ? 'invalid' : 'partial';
      return { status, unresolvedCount, playlists };
    },
  };
}
