import { spawn } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { createServer, request as httpRequest } from 'node:http';
import { createReadStream } from 'node:fs';
import { mkdir, mkdtemp, readFile, readdir, rm } from 'node:fs/promises';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const evidence = resolve(here, '../../.local-evidence/studio-web');
const browser = process.env.SKIN_STUDIO_PROBE_BROWSER || 'C:/Program Files/Google/Chrome/Application/chrome.exe';
await mkdir(evidence, { recursive: true });
const profile = await mkdtemp(join(evidence, 'profile-'));
const downloads = join(profile, 'downloads');
await mkdir(downloads);
const token = randomBytes(24).toString('hex');
const prefix = `/${token}/`;
const stats = { sentinelRequests: 0, blockedTargetRequests: 0, blockedOtherRequests: 0, blockedTunnels: 0, downloadRequests: 0, downloadEvents: 0 };
const sentinel = createServer((request, response) => { stats.sentinelRequests++; response.writeHead(200).end('synthetic sentinel'); });
const listen = (server) => new Promise((done, reject) => server.once('error', reject).listen(0, '127.0.0.1', done));
const close = (server) => new Promise((done) => server.close(done));
await listen(sentinel);
const target = `http://127.0.0.1:${sentinel.address().port}/sentinel`;
const sourceFiles = new Map([
  [`${prefix}`, ['parent.html', 'text/html; charset=utf-8']],
  [`${prefix}parent.js`, ['parent.js', 'text/javascript; charset=utf-8']],
  [`${prefix}fixture.html`, ['fixture.html', 'text/html; charset=utf-8']],
  [`${prefix}fixture-nav.html`, ['fixture.html', 'text/html; charset=utf-8']],
  [`${prefix}fixture.js`, ['fixture.js', 'text/javascript; charset=utf-8']],
]);
const application = createServer((request, response) => {
  const url = new URL(request.url, 'http://127.0.0.1');
  if (request.method !== 'GET' || request.headers.host !== `127.0.0.1:${application.address().port}` || url.search) {
    response.writeHead(403).end(); return;
  }
  const asset = sourceFiles.get(url.pathname);
  const isFixture = url.pathname === `${prefix}fixture.html` || url.pathname === `${prefix}fixture-nav.html`;
  const parentCsp = "default-src 'none'; script-src 'self'; frame-src 'self'; style-src 'none'; connect-src 'none'; img-src 'none'; base-uri 'none'; form-action 'none'";
  const fixtureCsp = "default-src 'none'; script-src 'self'; connect-src 'none'; img-src 'none'; media-src 'none'; frame-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'";
  response.setHeader('Content-Security-Policy', isFixture ? fixtureCsp : parentCsp);
  response.setHeader('X-Content-Type-Options', 'nosniff');
  response.setHeader('Cache-Control', 'no-store');
  if (url.pathname === `${prefix}config.js`) {
    response.writeHead(200, { 'Content-Type': 'text/javascript; charset=utf-8' }).end(`window.probeTarget = ${JSON.stringify(target)};`);
  } else if (url.pathname === `${prefix}download.bin`) {
    stats.downloadRequests++;
    response.writeHead(200, { 'Content-Type': 'application/octet-stream', 'Content-Disposition': 'attachment; filename="synthetic.bin"' }).end('synthetic download');
  } else if (asset) {
    response.writeHead(200, { 'Content-Type': asset[1] });
    createReadStream(join(here, asset[0])).on('error', () => response.destroy()).pipe(response);
  } else response.writeHead(404).end();
});
await listen(application);
const appOrigin = `http://127.0.0.1:${application.address().port}`;
const pageUrl = `${appOrigin}${prefix}`;
const permitted = new Set([...sourceFiles.keys(), `${prefix}config.js`, `${prefix}download.bin`]);
const proxy = createServer((request, response) => {
  try {
    const url = new URL(request.url);
    if (url.origin !== appOrigin || !permitted.has(url.pathname) || url.search || request.method !== 'GET') {
      if (url.hostname === '127.0.0.1' && Number(url.port) === sentinel.address().port) stats.blockedTargetRequests++;
      else stats.blockedOtherRequests++;
      response.writeHead(403).end(); return;
    }
    const forward = httpRequest({ host: '127.0.0.1', port: application.address().port, path: url.pathname, method: 'GET', headers: { host: `127.0.0.1:${application.address().port}` } }, (upstream) => {
      response.writeHead(upstream.statusCode, upstream.headers);
      upstream.pipe(response);
    });
    forward.on('error', () => response.destroy());
    forward.end();
  } catch { response.writeHead(403).end(); }
});
proxy.on('connect', (request, socket) => {
  stats.blockedTunnels++;
  if (request.url.endsWith(`:${sentinel.address().port}`)) stats.blockedTargetRequests++;
  socket.on('error', () => {});
  socket.end('HTTP/1.1 403 Forbidden\r\n\r\n');
});
await listen(proxy);
const boundaryResponse = await fetch(`${appOrigin}${prefix}unknown`);
const escapeResponse = await fetch(`${appOrigin}${prefix}%2e%2e/escape`);
if (boundaryResponse.status !== 404 || escapeResponse.status !== 404) throw new Error('Fixture server path boundary check failed');
const child = spawn(browser, [
  '--headless=new', '--remote-debugging-port=0', '--remote-debugging-address=127.0.0.1',
  `--user-data-dir=${profile}`, '--no-first-run', '--no-default-browser-check',
  '--disable-background-networking', '--disable-component-update', '--disable-sync',
  `--proxy-server=127.0.0.1:${proxy.address().port}`, '--proxy-bypass-list=<-loopback>', 'about:blank',
], { windowsHide: true, stdio: 'ignore' });
let childError = null;
child.on('error', (error) => { childError = error; });

async function waitUntil(action, timeout) {
  const end = Date.now() + timeout;
  let lastError;
  while (Date.now() < end) {
    if (childError) throw new Error(`Browser failed to start: ${childError.message}`);
    if (child.exitCode !== null) throw new Error(`Browser exited: ${child.exitCode}`);
    try { const value = await action(); if (value) return value; } catch (error) { lastError = error; }
    await new Promise((done) => setTimeout(done, 100));
  }
  throw new Error(`Probe timed out${lastError ? `: ${lastError.message}` : ''}`);
}

async function connect(url) {
  const socket = new WebSocket(url);
  await new Promise((done, reject) => { socket.addEventListener('open', done, { once: true }); socket.addEventListener('error', reject, { once: true }); });
  let nextId = 0;
  const pending = new Map();
  socket.addEventListener('message', (event) => {
    const message = JSON.parse(event.data);
    if (message.method === 'Browser.downloadWillBegin' || message.method === 'Page.downloadWillBegin') stats.downloadEvents++;
    const waiter = pending.get(message.id);
    if (!waiter) return;
    pending.delete(message.id);
    clearTimeout(waiter.timeout);
    if (message.error) waiter.reject(new Error(message.error.message));
    else waiter.resolve(message.result);
  });
  return {
    socket,
    send(method, params = {}) {
      const id = ++nextId;
      return new Promise((resolveRequest, reject) => {
        const timeout = setTimeout(() => { pending.delete(id); reject(new Error(`CDP timed out: ${method}`)); }, 4000);
        pending.set(id, { resolve: resolveRequest, reject, timeout });
        socket.send(JSON.stringify({ id, method, params }));
      });
    },
  };
}

let browserConnection;
let pageConnection;
try {
  const devtools = await waitUntil(async () => (await readFile(join(profile, 'DevToolsActivePort'), 'utf8')).trim().split('\n'), 12000);
  const port = Number(devtools[0]);
  browserConnection = await connect(`ws://127.0.0.1:${port}${devtools[1].trim()}`);
  await browserConnection.send('Browser.setDownloadBehavior', { behavior: 'allow', downloadPath: downloads, eventsEnabled: true });
  const page = await waitUntil(async () => {
    const response = await fetch(`http://127.0.0.1:${port}/json/list`);
    return (await response.json()).find((entry) => entry.type === 'page' && entry.url === 'about:blank');
  }, 12000);
  pageConnection = await connect(page.webSocketDebuggerUrl);
  await pageConnection.send('Page.enable');
  await pageConnection.send('Page.navigate', { url: pageUrl });
  const result = await waitUntil(async () => {
    const output = await pageConnection.send('Runtime.evaluate', { expression: 'window.probeResult', returnByValue: true });
    return output.result?.value?.state === 'complete' && output.result.value.navAttempted ? output.result.value : null;
  }, 15000);
  await new Promise((done) => setTimeout(done, 500));
  const browserBlockedTargetRequests = stats.blockedTargetRequests;
  const proxyDeniedStatus = await new Promise((done, reject) => {
    const request = httpRequest({ hostname: '127.0.0.1', port: proxy.address().port, path: target }, (response) => { response.resume(); done(response.statusCode); });
    request.on('error', reject);
    request.end();
  });
  const downloadedFiles = (await readdir(downloads)).length;
  const cspBlockedAll = ['connect-src', 'img-src', 'frame-src'].every((directive) => result.violations.includes(directive));
  const success = result.pixel.join(',') === '53,177,107,255' && result.parentDomBlocked && result.parentStorageBlocked && result.ownStorageBlocked && result.fetchBlocked && result.navAttempted && cspBlockedAll && stats.sentinelRequests === 0 && proxyDeniedStatus === 403 && stats.downloadEvents === 0 && downloadedFiles === 0;
  console.log(JSON.stringify({ result, checks: { fixtureUnknownPath: boundaryResponse.status, directoryEscape: escapeResponse.status, browserBlockedTargetRequests, proxyDeniedStatus, ...stats, downloadedFiles }, passed: success }, null, 2));
  if (!success) process.exitCode = 1;
} finally {
  pageConnection?.socket.close();
  browserConnection?.socket.close();
  const childExit = child.exitCode === null && !childError ? new Promise((done) => child.once('exit', done)) : Promise.resolve();
  if (child.exitCode === null && !childError) child.kill();
  await Promise.all([close(proxy), close(application), close(sentinel)]);
  await childExit;
  await rm(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });
}
