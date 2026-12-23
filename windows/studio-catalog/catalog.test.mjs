import assert from 'node:assert/strict';
import { mkdtemp, mkdir, realpath, rm, symlink, truncate, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';
import { createCatalog, mapCatalogItems } from './catalog.mjs';
import { listNativeGallery } from './gallery.mjs';

test('playlist snapshots distinguish source failures, empty lists and stale references', async () => {
  const base = await mkdtemp(join(tmpdir(), 'skin-studio-playlists-'));
  try {
    const library = join(base, 'steam');
    const install = join(library, 'steamapps', 'common', 'wallpaper_engine');
    const project = join(library, 'steamapps', 'workshop', 'content', '431960', '123');
    await mkdir(install, { recursive: true });
    await mkdir(project, { recursive: true });
    await writeFile(join(project, 'project.json'), JSON.stringify({ title: 'Example', type: 'video', file: 'a.mp4' }));
    const snapshot = async () => (await createCatalog({ steamRoots: [library], autoDiscover: false })).playlistSnapshot();
    const config = async (value) => writeFile(join(install, 'config.json'), value);
    assert.equal((await snapshot()).status, 'missing');
    await config('{');
    assert.equal((await snapshot()).status, 'invalid');
    await config(JSON.stringify({ profile: { general: { playlists: [] } } }));
    assert.deepEqual(await snapshot(), { status: 'complete', unresolvedCount: 0, playlists: [] });
    const wallpaperconfig = { selectedwallpapers: { primary: { playlist: { name: 'Deleted', items: ['123'] } } } };
    await config(JSON.stringify({ profile: { general: { playlists: [], wallpaperconfig } } }));
    assert.deepEqual(await snapshot(), { status: 'complete', unresolvedCount: 0, playlists: [] });
    await config(JSON.stringify({ profile: { general: { wallpaperconfig } } }));
    assert.equal((await snapshot()).status, 'partial');
    const lists = [
      { name: 'Same', items: [project, '999'] },
      { name: 'Same', items: [] },
      { name: 'Other', items: ['123'] },
    ];
    const encode = (playlists) => JSON.stringify({ global: 'metadata', profile: { general: { playlists } } });
    await config(encode(lists));
    const first = await snapshot();
    assert.equal(first.status, 'complete');
    assert.equal(first.unresolvedCount, 1);
    assert.equal(first.playlists.length, 3);
    assert.notEqual(first.playlists[0].id, first.playlists[1].id);
    assert.deepEqual(first.playlists[0].wallpaperIds, first.playlists[2].wallpaperIds);
    await config(encode([lists[2], ...lists.slice(0, 2)]));
    const reordered = await snapshot();
    assert.equal(reordered.playlists[0].id, first.playlists[2].id);
    assert.equal(reordered.playlists[1].id, first.playlists[0].id);
    await config(encode([lists[0], { name: 'broken', items: null }]));
    assert.equal((await snapshot()).status, 'partial');
  } finally {
    await rm(base, { recursive: true, force: true });
  }
});

test('Windows Steam path casing cannot duplicate a WE source or merge distinct same-name lists',
  { skip: process.platform !== 'win32' }, async () => {
    const base = await mkdtemp(join(tmpdir(), 'skin-studio-steam-roots-'));
    try {
      const primary = join(base, 'Steam');
      const alias = join(base, 'STEAM');
      const secondary = join(base, 'other');
      const config = (root) => join(root, 'steamapps', 'common', 'wallpaper_engine', 'config.json');
      const row = { name: 'Same', items: ['123'] };
      for (const root of [primary, secondary]) {
        await mkdir(join(root, 'steamapps', 'common', 'wallpaper_engine'), { recursive: true });
        await writeFile(config(root), JSON.stringify({
          first: { general: { playlists: [row, row] } },
          second: { general: { playlists: [row] } },
        }));
      }
      const snapshot = async (...steamRoots) =>
        (await createCatalog({ steamRoots, autoDiscover: false })).playlistSnapshot();
      const expected = await snapshot(primary, secondary);
      assert.equal(expected.status, 'complete');
      assert.equal(new Set(expected.playlists.map(p => p.id)).size, 6);
      assert.equal(expected.unresolvedCount, 6);
      assert.deepEqual(await snapshot(primary, alias, secondary), expected);
      assert.deepEqual(await snapshot(alias, secondary, primary), expected);
      await writeFile(config(secondary), '{');
      assert.equal((await snapshot(primary, alias, secondary)).status, 'partial');
    } finally {
      await rm(base, { recursive: true, force: true });
    }
  });

test('bounds filesystem reads and restores catalog order when metadata finishes out of order', async () => {
  const rows = Array.from({ length: 41 }, (_, i) => i);
  let reading = 0;
  let peak = 0;
  const values = await mapCatalogItems(rows, async (index) => {
    peak = Math.max(peak, ++reading);
    await new Promise((resolve) => setTimeout(resolve, index % 3 === 0 ? 2 : 0));
    reading--;
    return index % 5 ? index : null;
  });
  assert.ok(peak > 1 && peak <= 4);
  assert.equal(reading, 0);
  assert.deepEqual(values, rows.map((i) => i % 5 ? i : null));
  assert.deepEqual(await mapCatalogItems([], () => assert.fail()), []);
  await assert.rejects(mapCatalogItems([1], () => { throw new Error('unavailable'); }), /unavailable/);
});

test('discovers projects safely and returns stable path-free records', async () => {
  const base = await mkdtemp(join(tmpdir(), 'skin-studio-catalog-'));
  try {
    const library = join(base, 'steam');
    const workshop = join(library, 'steamapps', 'workshop', 'content', '431960');
    async function project(id, metadata, files = {}) {
      const directory = join(workshop, id);
      await mkdir(directory, { recursive: true });
      await writeFile(join(directory, 'project.json'), JSON.stringify(metadata));
      for (const [name, content] of Object.entries(files)) {
        await mkdir(join(directory, name, '..'), { recursive: true });
        await writeFile(join(directory, name), content);
      }
    }
    await project('1', { title: 'Scene', type: 'scene', file: 'scene.json', preview: 'preview.jpg' }, { 'scene.pkg': 'pkg', 'preview.jpg': 'image', 'fallback.mp4': 'video' });
    await project('2', { title: 'Video', type: 'video', file: 'video.mp4' }, { 'video.mp4': 'video' });
    await project('3', { title: 'Web', type: 'web', file: 'index.html' }, { 'index.html': 'html' });
    await project('4', { title: 'Slides', preset: { wallpapermode: 2, customdirectory: 'slides', imageswitchtimes: 1 } }, { 'slides/2.jpg': 'b', 'slides/1.jpg': 'a' });
    await project('5', { title: 'Missing', type: 'video', file: 'gone.mp4' });
    await project('6', { title: 'Application', type: 'application', file: 'app.exe' }, { 'app.exe': 'not executed' });
    await project('7', { title: 'Hidden', type: 'video', file: 'a.mp4' }, { 'a.mp4': 'video' });
    await writeFile(join(workshop, 'visibility.json'), JSON.stringify({ '7': false }));
    await project('8', { title: 'Escape', preset: { wallpapermode: 2, customdirectory: '../../' } });
    await project('9', { title: 'EscapeFile', type: 'video', file: '../2/video.mp4' });
    const outside = join(base, 'outside');
    await mkdir(outside);
    await writeFile(join(outside, 'a.jpg'), 'image');
    await project('10', { title: 'Link', preset: { wallpapermode: 2, customdirectory: 'link' } });
    await symlink(outside, join(workshop, '10', 'link'), process.platform === 'win32' ? 'junction' : 'dir');
    const custom = join(base, 'custom');
    await mkdir(custom);
    await writeFile(join(custom, 'mine.png'), 'image');

    const options = { steamRoots: [library], customRoots: [custom], autoDiscover: false };
    const catalog = await createCatalog(options);
    const rows = catalog.snapshot();
    const byTitle = Object.fromEntries(rows.map((row) => [row.title, row]));
    assert.deepEqual(Object.keys(byTitle).sort(), ['Application', 'EscapeFile', 'Missing', 'Scene', 'Slides', 'Video', 'Web', 'mine.png'].sort());
    assert.equal(byTitle.Scene.type, 'scene');
    assert.match(catalog.resolveLocal(byTitle.Scene.id).main, /scene\.pkg$/);
    assert.ok(byTitle.Scene.candidates.some((candidate) => candidate.backend === 'embedded-video'));
    assert.match(catalog.resolveLocal(byTitle.Scene.id).embeddedVideo, /fallback\.mp4$/);
    assert.equal(byTitle.Slides.type, 'slideshow');
    assert.equal(byTitle.Slides.slideIntervalMs, 60000);
    assert.equal(byTitle.Slides.slideCount, 2);
    assert.equal(byTitle.Missing.candidates[0].status, 'unavailable');
    assert.equal(byTitle.EscapeFile.candidates[0].status, 'unavailable');
    assert.equal(byTitle.Application.candidates[0].status, 'unsupported');
    assert.ok(!JSON.stringify(rows).includes(base));
    assert.equal(catalog.resolveLocal('unknown'), null);
    assert.deepEqual(rows.map((row) => row.id), (await createCatalog(options)).snapshot().map((row) => row.id));
    const gallery = Object.fromEntries((await listNativeGallery(options)).map((row) => [row.title, row]));
    assert.equal(gallery.Scene.applyMode, 'video');
    assert.match(gallery.Scene.scenePath, /scene\.pkg$/);
    assert.match(gallery.Scene.previewPath, /preview\.jpg$/);
    assert.equal(gallery.Video.applyMode, 'reference');
    assert.equal(gallery.Video.previewPath, gallery.Video.applyPath);
    assert.equal(gallery.Slides.applyMode, 'preview');
    assert.equal(gallery.Application.applyPath, null);
    assert.equal(gallery.EscapeFile.applyPath, null);
    assert.equal(gallery['mine.png'].projectDirectory, await realpath(custom));
    const fullScene = catalog.resolveLocal(byTitle.Scene.id).main;
    await truncate(fullScene, 192 * 1024 * 1024);
    assert.equal((await listNativeGallery(options)).find((row) => row.id === byTitle.Scene.id).scenePath, fullScene);
    await truncate(fullScene, 192 * 1024 * 1024 + 1);
    assert.equal((await listNativeGallery(options)).find((row) => row.id === byTitle.Scene.id).scenePath, null);
    const fullVideo = catalog.resolveLocal(byTitle.Video.id).main;
    await truncate(fullVideo, 186_510_160);
    const supported = (await listNativeGallery(options)).find((row) => row.id === byTitle.Video.id);
    assert.equal(supported.applyMode, 'reference');
    assert.equal(supported.applyPath, fullVideo);
    await truncate(fullVideo, 256 * 1024 * 1024 + 1);
    const oversized = (await listNativeGallery(options)).find((row) => row.id === byTitle.Video.id);
    assert.equal(oversized.applyPath, null);
    const install = join(library, 'steamapps', 'common', 'wallpaper_engine');
    await mkdir(install, { recursive: true });
    await writeFile(join(install, 'config.json'), JSON.stringify({ default: { general: {
      playlists: [{ name: 'Local playlist', items: [join(workshop, '2', 'project.json'), 'C:/missing'], settings: { delay: 12, order: 'random' } }],
    } } }));
    const playlists = await (await createCatalog(options)).playlists();
    assert.equal(playlists[0].name, 'Local playlist');
    assert.deepEqual(playlists[0].wallpaperIds, [gallery.Video.id]);
    assert.equal(playlists[0].intervalMinutes, 12);
    assert.equal(playlists[0].shuffle, true);
  } finally {
    await rm(base, { recursive: true, force: true });
  }
});
