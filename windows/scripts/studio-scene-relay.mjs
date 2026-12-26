import fs from "node:fs/promises";
import { watch } from "node:fs";
import path from "node:path";
import { readImageMetadata } from "./image-metadata.mjs";

async function readPacketFile(directory, name, limit) {
  const filename = path.join(directory, name);
  const info = await fs.lstat(filename).catch(() => null);
  if (!info?.isFile() || info.size < 1 || info.size > limit || Date.now() - info.mtimeMs > 4500) return null;
  const data = await fs.readFile(filename, "utf8");
  return data.length <= limit ? JSON.parse(data) : null;
}

export async function relayStudioScene(pauseFile, snapshot, isStopping, windows) {
  if (!pauseFile) return;
  const root = path.dirname(pauseFile);
  const ticketPath = path.join(root, "studio-scene-active.json");
  // A committed ticket can arrive while the idle relay is sleeping. Wake on
  // its atomic replacement; periodic audits remain the fallback for lost
  // filesystem notifications. Ignore writes to other state files.
  let wakePending = false, resume, watcher;
  try {
    watcher = watch(root, (_, name) => {
      if (name && String(name).toLowerCase() !== "studio-scene-active.json") return;
      wakePending = true;
      resume?.();
    });
    watcher.on("error", () => watcher.close());
    watcher.unref();
  } catch { /* Polling also works when the state directory is unavailable. */ }
  // A second window may commit after the first visibility check. Recheck
  // immediately on a confirmed delivery, not on the next 550 ms heartbeat.
  // A signal never grants visibility or authorizes a packet on its own.
  let windowReady = false;
  const onReady = () => { windowReady = true; resume?.(); };
  windows?.addEventListener("ready", onReady);
  const wait = ms => {
    if (wakePending || windowReady) return Promise.resolve();
    return new Promise(resolve => {
      const timer = setTimeout(() => { resume = undefined; resolve(); }, ms);
      resume = () => { clearTimeout(timer); resume = undefined; resolve(); };
    });
  };
  let ticket;
  let auditAfter = 0;
  let lastTime = 0;
  let lastActivity = 0;
  let activityCheck = 0;
  let checkingActivity = null;
  const delivered = new WeakMap();
  const retryAfter = new WeakMap();
  const encoded = new WeakMap();
  const sending = new WeakSet();
  const observed = new WeakMap();
  let refreshAfter = 0;
  let lastRefresh = -Infinity;
  let activeSessions = [];
  let activeTicket, suspendedTicket;
  let observedRevision, observedFps, observedPerformance, observedResolution;
  let switchingUntil = 0;
  try {
  while (!isStopping()) {
    if (windowReady) {
      windowReady = false;
      activityCheck = 0;
    }
    if (wakePending) {
      auditAfter = 0;
      // The ticket may be committed before the renderer publishes its new
      // revision. Poll briefly until that revision catches up.
      switchingUntil = Date.now() + 1500;
      wakePending = false;
    }
    let interval = 350;
    try {
      const now = Date.now();
      const { payload, sessions, paused, sceneFps, scenePerformance, sceneResolution } = snapshot();
      if (paused) suspendedTicket = activeTicket;
      if (sceneFps !== observedFps || scenePerformance !== observedPerformance || sceneResolution !== observedResolution) {
        observedFps = sceneFps;
        observedPerformance = scenePerformance;
        observedResolution = sceneResolution;
        activityCheck = 0;
      }
      if (observedRevision !== payload?.mediaRevision) {
        observedRevision = payload?.mediaRevision;
        switchingUntil = now + 1500;
        auditAfter = 0;
      }
      const switching = !paused && now < switchingUntil;
      if (switching) interval = 40;
      if (now >= auditAfter) {
        auditAfter = now + (switching ? 65 : 400);
        ticket = null;
        const info = await fs.lstat(ticketPath).catch(() => null);
        if (info?.isFile() && info.size <= 1024 && info.size > 0) {
          const stored = JSON.parse(await fs.readFile(ticketPath, "utf8"));
          if (/^[a-f0-9]{32}$/.test(stored.id) && /^[a-f0-9]{64}$/.test(stored.sha256)) {
            const directory = path.join(root, "scene-live", stored.id);
            if (!path.relative(directory, await fs.realpath(directory))) ticket = { ...stored, directory };
          }
        }
      }
      if (ticket && !paused && payload?.mediaRevision === ticket.sha256 && sessions.length) {
        interval = 22;
        if (activeTicket !== ticket.id) {
          activityCheck = 0;
          checkingActivity = null;
          activeSessions = [];
          refreshAfter = 0;
          lastRefresh = -Infinity;
          activeTicket = ticket.id;
        }
        const { id: ticketId, directory } = ticket;
        // A paused host retires its encoder. Its stale packet index is expected
        // on wake. Allow one normal timeout for a new keyframe before clearing
        // the visible canvas, only when resuming that same scene.
        if (suspendedTicket === ticketId) {
          activityCheck = 0;
          if (lastTime) lastTime = now;
        }
        suspendedTicket = undefined;
        const revision = JSON.stringify(payload.revision);
        const heartbeat = () => {
          const rate = [15, 24, 30, 45, 60].includes(sceneFps) ? sceneFps : 60;
          // Preserve the original heartbeat for automatic playback. The optional
          // suffix travels with keyframe requests, never in a wallpaper profile.
          const resolution = [360, 480, 540, 720, 900, 1080, 1440, 2160].includes(sceneResolution)
            ? sceneResolution : 0;
          const suffix = scenePerformance === 4 ? "@4~" + resolution
            : [1, 2, 3].includes(scenePerformance) ? "@" + scenePerformance : "";
          const signal = (refreshAfter ? rate + ":" + refreshAfter : String(rate)) + suffix;
          return fs.writeFile(path.join(directory, "playing"), signal).catch(() => {});
        };
        if (now >= activityCheck && !checkingActivity) {
          activityCheck = now + (switching && !activeSessions.length ? 70 : 550);
          const check = Promise.all(sessions.map(session => session.evaluate(
            `window.__CODEX_DREAM_SKIN_STATE__?.revision === ${revision} &&
              typeof VideoDecoder === "function" && window.__CODEX_DREAM_SKIN_STATE__.isStudioSceneActive?.() &&
              (window.__CODEX_DREAM_SKIN_STATE__.getStudioSceneStats?.()?.batch ?? 0)`
          ).catch(() => false))).then(async (visible) => {
            if (isStopping() || activeTicket !== ticketId || suspendedTicket === ticketId) return;
            activeSessions = sessions.filter((session, idx) => {
              const batch = visible[idx];
              if (batch !== true && !(Number.isSafeInteger(batch) && batch >= 0)) {
                encoded.delete(session);
                observed.delete(session);
                return false;
              }
              // A worker can reset after accepting a packet, or a window
              // can hide and resume between two visibility checks. A stalled
              // decoder then needs a new reference, not more delta frames.
              const sent = encoded.get(session);
              const sample = observed.get(session);
              // A second window can confirm a few milliseconds after the
              // first. Do not classify its neighbour's startup as a stall.
              if (sample?.id !== ticketId || sample.batch !== batch) {
                observed.set(session, { id: ticketId, batch, since: now });
              } else if (Number.isSafeInteger(batch) && sent?.id === ticketId &&
                         sent.n > batch && now - sample.since >= 400) {
                encoded.delete(session);
                sample.since = now;
              }
              return true;
            });
            if (activeSessions.length) await heartbeat();
          }).finally(() => { if (checkingActivity === check) checkingActivity = null; });
          checkingActivity = check;
        }
        // Hidden windows need visibility checks, not file reads at playback rate.
        if (!activeSessions.length && !switching && !checkingActivity) {
          await wait(Math.min(120, Math.max(22, activityCheck - now)));
          continue;
        }
        const index = await readPacketFile(directory, "packet-index.json", 128);
        if (Number.isSafeInteger(index?.n) && index.n > 0) {
          const targets = activeSessions.filter((session) => sessions.includes(session));
          const keyPacket = Number.isSafeInteger(index.keyPacket) && index.keyPacket > 0 &&
            index.keyPacket <= index.n ? index.keyPacket : index.n - 2;
          if (keyPacket > refreshAfter) refreshAfter = 0;
          const packets = new Map();
          const readPacket = (n) => {
            if (!packets.has(n)) packets.set(n, readPacketFile(directory, `packet-${n % 32}.json`, 2_500_100));
            return packets.get(n);
          };
          for (const session of targets) {
            if (sending.has(session)) continue;
            const previous = encoded.get(session);
            const next = previous?.id === ticketId && previous.revision === revision ? previous.n + 1 : keyPacket;
            // Joining mid-stream or falling beyond our short catch-up window:
            // ask for one fresh reference on the existing activity channel.
            // Coalesce requests across windows and bound retries on failure.
            if (index.n - Math.max(next, keyPacket) > 5) {
              if (!refreshAfter && now - lastRefresh >= 900) {
                refreshAfter = index.n;
                lastRefresh = now;
                await heartbeat();
              }
              continue;
            }
            // Catch up from a newer keyframe after a blocked renderer, but
            // retain the intervening packets during normal, short delays.
            const start = Math.max(1, index.n - 5, index.n - next >= 3 ? Math.max(next, keyPacket) : next);
            if (start > index.n) continue;
            sending.add(session);
            void (async () => {
              for (let n = start; n <= index.n && !isStopping() && activeTicket === ticketId; n++) {
                const packet = await readPacket(n);
                if (isStopping() || activeTicket !== ticketId) break;
                if (packet?.n !== n || !packet.config || !Array.isArray(packet.frames)) break;
                const input = JSON.stringify([ticketId, n, packet.config, packet.frames]);
                const expression = `window.__CODEX_DREAM_SKIN_STATE__?.revision === ${revision} &&
                  window.__CODEX_DREAM_SKIN_STATE__.setStudioScenePacket?.(...${input})`;
                if (!await session.evaluate(expression)) break;
                encoded.set(session, { id: ticketId, revision, n });
              }
            })().catch(() => {}).finally(() => sending.delete(session));
          }
          lastTime = now;
          await wait(interval);
          continue;
        }
        const filename = path.join(ticket.directory, "latest.jpg");
        const info = await fs.lstat(filename).catch(() => null);
        if (info?.isFile() && info.size <= 260_000 && info.size > 0 && now - info.mtimeMs < 4500) {
          const needsFrame = sessions.filter(session => delivered.get(session) !== info.mtimeMs &&
            (retryAfter.get(session) ?? 0) <= now);
          if (needsFrame.length) {
            const bytes = await fs.readFile(filename);
            if (bytes.length <= 260_000 && readImageMetadata(bytes, ".jpg")) {
              lastTime = info.mtimeMs;
              const input = JSON.stringify(`data:image/jpeg;base64,${bytes.toString("base64")}`);
              const results = await Promise.all(needsFrame.map(async (session) => {
                const success = await session.evaluate(`window.__CODEX_DREAM_SKIN_STATE__?.revision === ${JSON.stringify(payload.revision)}
                  && window.__CODEX_DREAM_SKIN_STATE__?.setStudioSceneFrame?.(${input})`).catch(() => false);
                if (success) delivered.set(session, info.mtimeMs);
                else retryAfter.set(session, now + 400);
                return success;
              }));
              if (results.some(Boolean) && now - lastActivity >= 500) {
                lastActivity = now;
                await fs.writeFile(path.join(ticket.directory, "playing"), "").catch(() => {});
              }
            }
          }
        } else if (lastTime && now - lastTime >= 4500) {
          lastTime = 0;
          await Promise.all(sessions.map(session => session.evaluate(
            "window.__CODEX_DREAM_SKIN_STATE__?.clearStudioSceneFrame?.()").catch(() => {})));
        }
      }
    } catch { /* An absent or invalid frame leaves the already applied wallpaper in place. */ }
    await wait(interval);
  }
  } finally {
    windows?.removeEventListener("ready", onReady);
    watcher?.close();
  }
}
