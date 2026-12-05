import { randomBytes, createHash } from 'node:crypto';
import { spawn } from 'node:child_process';
import { createServer, request as httpRequest } from 'node:http';
import { createReadStream } from 'node:fs';
import { mkdtemp, readFile, realpath, rm, stat } from 'node:fs/promises';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { createCatalog } from '../studio-catalog/catalog.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const root = resolve(here, '../..');
const evidence = join(root, '.local-evidence', 'studio-scene');
const engine = join(evidence, 'dependencies', 'node_modules', 'webwallgl', 'webwallgl.global.min.js');
const browser = process.env.SKIN_STUDIO_PROBE_BROWSER || 'C:/Program Files/Google/Chrome/Application/chrome.exe';
const selectedId = process.argv[2];
const catalog = await createCatalog();
const scenes = catalog.snapshot().filter((item) => item.type === 'scene' && (!selectedId || item.id === selectedId));
const options = [];
for (const scene of scenes) {
  const local = catalog.resolveLocal(scene.id);
  if (!local.main || !local.main.toLowerCase().endsWith('.pkg')) continue;
  try { options.push({ id: scene.id, local, bytes: (await stat(local.main)).size }); } catch { /* Removed after scan. */ }
}
options.sort((a, b) => a.bytes - b.bytes);
if (!options.length) throw new Error('No readable scene.pkg found for the requested scene');
const selected = options[0];
const sceneRoot = await realpath(selected.local.directory);
const pkgPath = await realpath(selected.local.main);
if (dirname(pkgPath) !== sceneRoot || !(await stat(pkgPath)).isFile()) throw new Error('Scene package is outside its project directory');
await stat(engine);

const token = randomBytes(24).toString('hex');
const route = `/${token}`;
const csp = "default-src 'none'; script-src 'self' 'unsafe-eval'; style-src 'unsafe-inline'; connect-src 'self'; img-src 'self' data: blob:; media-src 'self' blob:; worker-src blob:; frame-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'";
const routes = new Map([
  [`${route}/`, { path: join(here, 'probe.html'), type: 'text/html; charset=utf-8' }],
  [`${route}/probe.js`, { path: join(here, 'probe-client.js'), type: 'text/javascript; charset=utf-8' }],
  [`${route}/engine.js`, { path: engine, type: 'text/javascript; charset=utf-8' }],
  [`${route}/scene/scene.pkg`, { path: pkgPath, type: 'application/octet-stream' }],
]);
const server = createServer(async (request, response) => {
  try {
    const url = new URL(request.url, 'http://127.0.0.1');
    if (request.method !== 'GET' || url.search || request.headers.host !== `127.0.0.1:${server.address().port}`) {
      response.writeHead(403).end(); return;
    }
    response.setHeader('Content-Security-Policy', csp);
    response.setHeader('X-Content-Type-Options', 'nosniff');
    response.setHeader('Cache-Control', 'no-store');
    if (url.pathname === `${route}/scene/project.json`) {
      response.writeHead(200, { 'Content-Type': 'application/json' });
      response.end(JSON.stringify({ type: 'scene', file: 'scene.pkg' }));
      return;
    }
    const item = routes.get(url.pathname);
    if (!item) { response.writeHead(404).end(); return; }
    // Revalidate the package when opened. Never follow a replaced link outside
    // the selected project or serve another resource based on user input.
    if (item.path === pkgPath && (await realpath(item.path)) !== pkgPath) { response.writeHead(403).end(); return; }
    response.writeHead(200, { 'Content-Type': item.type });
    createReadStream(item.path).on('error', () => response.destroy()).pipe(response);
  } catch { response.writeHead(500).end(); }
});
await new Promise((resolveListen, reject) => server.once('error', reject).listen(0, '127.0.0.1', resolveListen));
const profile = await mkdtemp(join(evidence, 'profile-'));
const pageUrl = `http://127.0.0.1:${server.address().port}${route}/`;
const baseUrl = `http://127.0.0.1:${server.address().port}`;
const wrongHostStatus = await new Promise((resolveStatus, reject) => {
  const request = httpRequest(pageUrl, { headers: { host: 'localhost' } }, (response) => {
    response.resume();
    resolveStatus(response.statusCode);
  });
  request.on('error', reject);
  request.end();
});
const checks = [
  { response: await fetch(`${baseUrl}${route}/scene/unknown`), expected: 404 },
  { response: await fetch(`${baseUrl}/outside`), expected: 404 },
  { response: await fetch(pageUrl, { method: 'POST' }), expected: 403 },
  { response: { status: wrongHostStatus }, expected: 403 },
];
if (checks.some(({ response, expected }) => response.status !== expected)) {
  await new Promise((done) => server.close(done));
  await rm(profile, { recursive: true, force: true });
  throw new Error(`Probe server boundary check failed: ${checks.map(({ response, expected }) => `${response.status}/${expected}`).join(', ')}`);
}
const child = spawn(browser, [
  '--headless=new', '--remote-debugging-port=0', '--remote-debugging-address=127.0.0.1',
  `--user-data-dir=${profile}`, '--no-first-run', '--no-default-browser-check',
  '--disable-background-networking', '--disable-component-update', '--disable-sync',
  '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1',
  '--enable-unsafe-swiftshader', '--window-size=640,360', pageUrl,
], { windowsHide: true, stdio: 'ignore' });
let childError = null;
child.on('error', (error) => { childError = error; });

async function waitUntil(action, timeout) {
  const end = Date.now() + timeout;
  let error;
  while (Date.now() < end) {
    if (childError) throw new Error(`Probe browser failed to start: ${childError.message}`);
    if (child.exitCode !== null) throw new Error(`Probe browser exited with code ${child.exitCode}`);
    try { const value = await action(); if (value) return value; } catch (caught) { error = caught; }
    await new Promise((resolveWait) => setTimeout(resolveWait, 250));
  }
  throw new Error(`Probe timed out${error ? `: ${error.message}` : ''}`);
}

let socket;
try {
  const port = await waitUntil(async () => Number((await readFile(join(profile, 'DevToolsActivePort'), 'utf8')).split('\n')[0]), 12000);
  const target = await waitUntil(async () => {
    const response = await fetch(`http://127.0.0.1:${port}/json/list`);
    return (await response.json()).find((entry) => entry.type === 'page' && entry.url === pageUrl);
  }, 12000);
  socket = new WebSocket(target.webSocketDebuggerUrl);
  await new Promise((resolveOpen, reject) => { socket.addEventListener('open', resolveOpen, { once: true }); socket.addEventListener('error', reject, { once: true }); });
  let sequence = 0;
  async function evaluate(expression) {
    const id = ++sequence;
    return new Promise((resolveEvaluation, reject) => {
      const timer = setTimeout(() => reject(new Error('CDP evaluation timed out')), 4000);
      const listener = (event) => {
        const message = JSON.parse(event.data);
        if (message.id !== id) return;
        clearTimeout(timer);
        socket.removeEventListener('message', listener);
        if (message.error || message.result?.exceptionDetails) reject(new Error('CDP evaluation failed'));
        else resolveEvaluation(message.result?.result?.value);
      };
      socket.addEventListener('message', listener);
      socket.send(JSON.stringify({ id, method: 'Runtime.evaluate', params: { expression, returnByValue: true } }));
    });
  }
  const result = await waitUntil(async () => {
    const value = await evaluate('window.sceneProbe');
    return value && value.state !== 'loading' ? value : null;
  }, 45000);
  if (result.state !== 'complete') throw new Error(`Renderer failed: ${result.message}; ${JSON.stringify(result.diagnostics)}`);
  const digest = (data) => createHash('sha256').update(Buffer.from(data.split(',')[1], 'base64')).digest('hex');
  const frame1 = digest(result.first.png);
  const frame2 = digest(result.second.png);
  console.log(JSON.stringify({ sceneId: selected.id, packageBytes: selected.bytes, serverChecksPassed: true, first: { ...result.first, png: undefined, sha256: frame1 }, second: { ...result.second, png: undefined, sha256: frame2 }, framesChanged: frame1 !== frame2, stats: result.stats, diagnostics: result.diagnostics }, null, 2));
  if (!result.first.nonBlackPixels || !result.second.nonBlackPixels) process.exitCode = 1;
} finally {
  if (socket) socket.close();
  if (child.exitCode === null && !childError) child.kill();
  await new Promise((done) => server.close(done));
  if (child.exitCode === null && !childError) await new Promise((done) => child.once('exit', done));
  await rm(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });
}
