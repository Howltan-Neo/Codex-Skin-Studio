import { lstat } from 'node:fs/promises';
import { dirname, extname, isAbsolute, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';
import { createCatalog, mapCatalogItems } from './catalog.mjs';
import { catalogWallpaperTitle } from '../assets/theme-preferences.mjs';

const imageFormats = new Set(['.png', '.jpg', '.jpeg', '.webp', '.gif']);
const previewFormats = new Set([...imageFormats, '.gif', '.bmp', '.avif']);
const videoFormats = new Set(['.mp4', '.webm']);
const sceneFormats = new Set(['.pkg']);

async function usableFile(file, formats, maxBytes) {
  if (!file || !formats.has(extname(file).toLowerCase())) return null;
  const stats = await lstat(file).catch(() => null);
  return stats?.isFile() && stats.size > 0 && stats.size <= maxBytes ? file : null;
}

export async function listNativeGallery(options) {
  const catalog = await createCatalog(options);
  return buildGallery(catalog);
}

async function buildGallery(catalog) {
  return mapCatalogItems(catalog.snapshot(), async (item) => {
    const local = catalog.resolveLocal(item.id);
    const mainImage = (item.type === 'picture' || item.type === 'slideshow')
      ? await usableFile(local.main ?? local.slides[0], imageFormats, 10 * 1024 * 1024) : null;
    const cover = await usableFile(local.preview, previewFormats, 10 * 1024 * 1024);
    const workshopVideo = item.source === 'workshop' && item.type === 'video';
    const videoPath = await usableFile(item.type === 'video' ? local.main : local.embeddedVideo,
      videoFormats, (workshopVideo ? 256 : 128) * 1024 * 1024);
    const scenePath = item.type === 'scene'
      ? await usableFile(local.main, sceneFormats, (item.source === 'workshop' ? 192 : 128) * 1024 * 1024) : null;
    // A large local movie can still supply a shell thumbnail. For a large
    // package the manager reads only small texture mip levels by offset.
    // Neither path is an input to playback, theme import or live rendering.
    const posterPath = !videoPath && item.type === 'video'
      ? await usableFile(local.main, videoFormats, 512 * 1024 * 1024)
      : !scenePath && item.type === 'scene'
        ? await usableFile(local.main, sceneFormats, 192 * 1024 * 1024) : null;
    // cover already passed the same file, link and size checks above.
    const still = mainImage ?? (cover && imageFormats.has(extname(cover).toLowerCase()) ? cover : null);
    const applyPath = item.type === 'application' ? null : videoPath ?? still;
    const applyMode = !applyPath ? null : videoPath ? (workshopVideo ? 'reference' : 'video')
      : item.type === 'picture' && mainImage ? 'image' : extname(applyPath).toLowerCase() === '.gif' ? 'animated-preview' : 'preview';
    // These paths are for the native manager's own process. The public catalog CLI stays path-free.
    return {
      id: item.id,
      title: catalogWallpaperTitle(item.title),
      type: item.type,
      source: item.source,
      rating: item.rating,
      projectDirectory: local.directory ?? dirname(local.main),
      previewPath: cover ?? mainImage ?? videoPath,
      applyPath,
      applyMode,
      scenePath,
      ...(posterPath ? { posterPath } : {}),
    };
  });
}

if (process.argv[1] && pathToFileURL(resolve(process.argv[1])).href === import.meta.url) {
  const args = process.argv.slice(2);
  if (args.length > 0 && (args.length !== 2 || args[0] !== '--steam-root' || !isAbsolute(args[1]))) {
    throw new Error('Expected an absolute Steam library path');
  }
  const catalog = await createCatalog(args.length ? { steamRoots: [args[1]], autoDiscover: false } : {});
  const [items, snapshot] = await Promise.all([buildGallery(catalog), catalog.playlistSnapshot()]);
  const { playlists, status, unresolvedCount } = snapshot;
  console.log(JSON.stringify({ items, playlists, playlistSnapshot: { status, unresolvedCount } }));
}
