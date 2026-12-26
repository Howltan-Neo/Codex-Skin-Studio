import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { mkdtemp, realpath, rm } from "node:fs/promises";
import { createServer } from "node:http";
import { tmpdir } from "node:os";
import path from "node:path";
import { setTimeout as delay } from "node:timers/promises";
import { fileURLToPath } from "node:url";
import { test } from "node:test";
import { parseSceneRequest, sceneBrowserArgs, sceneContexts } from "../studio-scene/scene-browser.mjs";
import { refreshAttachedWallpapers } from "../scripts/injector.mjs";

const id = i => i.toString(16).padStart(32, "0");
const token = "a".repeat(48);
const request = i => `open ${id(i)} ${3030 + i} ${token} 2560 1440`;
const drop = i => "drop " + id(i);

test("the controller accepts only bounded worker capabilities, never arbitrary URLs or commands", () => {
  const valid = request(1);
  assert.deepEqual(parseSceneRequest(valid), {
    id: id(1), origin: "http://127.0.0.1:3031", url: "http://127.0.0.1:3031/" + token + "/",
    width: 2560, height: 1440,
  });
  for (const bad of [
    valid + " --disable-web-security", valid + "\n" + valid, valid.replace(token, "x".repeat(48)),
    valid.replace("3031", "80"), valid.replace("3031", "65536"), valid.replace("3031", "localhost:9090"),
    valid.replace("2560", "2559"), valid.replace("1440", "1442"), valid.replace("1440", "0"),
    valid.replace(token, token + "/../"), "open https://example.invalid", "Target.createTarget",
  ]) assert.equal(parseSceneRequest(bad), null);
  const args = sceneBrowserArgs("profileRoot", "http://127.0.0.1:3031");
  assert.ok(args.includes("--disable-component-extensions-with-background-pages"));
  assert.ok(args.includes("--proxy-bypass-list=<-loopback>"));
  assert.ok(args.includes("--proxy-server=http://127.0.0.1:3031"));
  assert.ok(!args.some(v => /remote-debugging-port|no-sandbox|disable-web-security/.test(v)));
});

function harness({ first, invoke } = {}) {
  const calls = [], failures = [];
  let serial = 0, retired = 0;
  const controller = sceneContexts(async (method, params) => {
    calls.push({ method, params });
    if (invoke) return invoke(method, params);
    if (method === "Target.createBrowserContext") return { browserContextId: "context-" + ++serial };
    if (method === "Target.createTarget") return { targetId: "target-" + serial };
    if (method === "Target.closeTarget") return { success: true };
    return {};
  }, key => failures.push(key), () => { retired++; }, first);
  return { controller, calls, failures, retired: () => retired };
}

test("each scene has a disposable context and an independent proxy even under rapid switching", async () => {
  const { controller, calls, failures, retired } = harness();
  await controller.accept(request(1));
  await controller.accept(request(1));
  await controller.accept(request(2));
  assert.equal(calls.length, 4);
  for (const i of [1, 2]) {
    const { origin, url } = parseSceneRequest(request(i));
    assert.deepEqual(calls[i * 2 - 2], { method: "Target.createBrowserContext",
      params: { disposeOnDetach: true, proxyServer: origin, proxyBypassList: "<-loopback>" } });
    assert.deepEqual(calls[i * 2 - 1], { method: "Target.createTarget",
      params: { url, browserContextId: "context-" + i, newWindow: true, width: 2560, height: 1440 } });
  }
  await controller.accept(drop(1));
  await controller.lost("target-1");
  assert.deepEqual(failures, []);
  await controller.lost("target-2", true);
  await controller.lost("target-2");
  assert.deepEqual(failures, [id(2)]);
  assert.deepEqual(calls.slice(4).map(x => x.params.browserContextId), ["context-1", "context-2"]);
  assert.equal(retired(), 0);
});

test("the first app window can be cancelled before Chromium reports its ID", async () => {
  const first = parseSceneRequest(request(1));
  const { controller, calls, failures } = harness({ first });
  await controller.accept(drop(1));
  const info = { targetId: "initial", type: "page", url: first.url };
  assert.equal(controller.discover({ ...info, url: first.url + "other" }), false);
  assert.equal(controller.discover({ ...info, type: "worker" }), false);
  assert.deepEqual(calls, []);
  assert.equal(controller.discover(info), true);
  assert.equal(controller.discover(info), false);
  assert.deepEqual(calls, [{ method: "Target.closeTarget", params: { targetId: "initial" } }]);
  await controller.lost("initial");
  assert.deepEqual(failures, []);
});

test("a cancelled allocation never navigates after its handle arrives", async () => {
  const deferred = Promise.withResolvers();
  const { controller, calls, failures } = harness({
    invoke: method => method.endsWith("createBrowserContext") ? deferred.promise : {},
  });
  const allocating = controller.accept(request(3));
  await controller.accept(drop(3));
  deferred.resolve({ browserContextId: "pending" });
  await allocating;
  assert.deepEqual(calls.map(x => x.method), ["Target.createBrowserContext", "Target.disposeBrowserContext"]);
  assert.deepEqual(failures, []);
});

test("a failed page releases only its own context and failed cleanup retires the browser", async () => {
  const { controller, failures, retired, calls } = harness({ invoke(method) {
    if (method === "Target.createBrowserContext") return { browserContextId: "bad" };
    throw new Error("renderer unavailable");
  } });
  await controller.accept(request(1));
  assert.deepEqual(failures, [id(1)]);
  assert.equal(calls.at(-1).method, "Target.disposeBrowserContext");
  assert.equal(retired(), 1);
});

test("the lease limit includes the cold-start window and releases slots", async () => {
  const first = parseSceneRequest(request(1));
  const { controller, failures, calls } = harness({ first });
  for (let i = 2; i <= 5; i++) await controller.accept(request(i));
  assert.deepEqual(failures, [id(5)]);
  assert.equal(calls.length, 6);
  await controller.accept(drop(3));
  await controller.accept(request(5));
  assert.equal(calls.at(-1).params.url, parseSceneRequest(request(5)).url);
});

test("a slow reload script cannot block another scene window, with at most two in flight", async () => {
  const deferred = Promise.withResolvers(), starts = [];
  let active = 0, peak = 0;
  const work = refreshAttachedWallpapers([[1], [2], [3]], { mediaType: "image", artDataUrl: "poster" },
    async ([index]) => {
      starts.push(index);
      peak = Math.max(peak, ++active);
      if (index < 3) await deferred.promise;
      active--;
    });
  assert.deepEqual(starts, [1, 2]);
  deferred.resolve();
  await work;
  assert.deepEqual(starts, [1, 2, 3]);
  assert.equal(peak, 2);
});

test("large artwork and videos stay bounded, and a video reference cannot escape its delivery batch", async () => {
  for (const payload of [{ mediaType: "image", artDataUrl: "x".repeat(2_100_001) },
    { mediaType: "video", studioRenderer: "r" }]) {
    const order = [];
    for (let round = 0; round < 2; round++) {
      await refreshAttachedWallpapers([[1], [2]], payload, async ([index], sibling) => {
        order.push(index);
        if (payload.mediaType === "video") {
          assert.equal(sibling.payload, payload);
          if (index === 1) {
            assert.equal(sibling.url, null);
            sibling.url = "blob:sibling";
          } else assert.equal(sibling.url, "blob:sibling");
        } else assert.equal(sibling, null);
        await Promise.resolve();
        order.push(-index);
      });
    }
    assert.deepEqual(order, [1, -1, 2, -2, 1, -1, 2, -2]);
  }
});

test("a verified video starts reaching peers while its owner installs the reload script", async () => {
  const poster = Promise.withResolvers();
  const starts = [];
  let streaming = 0;
  const work = refreshAttachedWallpapers([[1], [2], [3], [4]], { mediaType: "video", studioRenderer: "r" },
    async ([index], sibling) => {
      starts.push(index);
      if (index === 1) return; // hidden
      if (index === 2) {
        sibling.url = "blob:verified";
        sibling.sourceReady();
        await poster.promise;
        starts.push(-index);
        return;
      }
      assert.equal(sibling.url, "blob:verified");
      assert.equal(++streaming, 1, "a fallback upload must be serial");
      await Promise.resolve();
      starts.push(-index);
      --streaming;
    });
  try {
    await new Promise(resolve => setImmediate(resolve));
    assert.deepEqual(starts, [1, 2, 3, -3, 4, -4]);
  } finally { poster.resolve(); }
  await work;
  assert.equal(starts.at(-1), -2);
});

// Exercise the installed browser's real per-context proxy semantics. Two
// loopback listeners represent two unrelated scene workers. Neither page
// may contact the other's listener or see its first-party storage.
test("isolated Chromium pages stay on their own worker and retire independently", { timeout: 25000 }, async () => {
  const root = await realpath(tmpdir());
  const profile = await mkdtemp(path.join(root, "studio-owner-"));
  const servers = [], events = [], failures = [];
  let processOwner, exit;
  async function fixture(index) {
    const server = createServer((req, res) => {
      const own = "http://127.0.0.1:" + server.address().port;
      const url = new URL(req.url, own);
      if (url.origin !== own) {
        if (url.pathname === "/must-not-reach") events.push("blocked-" + index);
        res.writeHead(403).end();
        return;
      }
      if (url.pathname === "/" + token + "/") {
        const other = "http://127.0.0.1:" + servers[1 - index].address().port;
        res.writeHead(200, { "Content-Type": "text/html", "Cache-Control": "no-store" });
        res.end(`<!doctype html><script>
          (async () => {
            if (localStorage.getItem("test")) await fetch("/storage-leak");
            localStorage.setItem("test", "1");
            await fetch("${other}/must-not-reach", { mode: "no-cors" }).catch(() => {});
            await fetch("/ready");
          })();
        </script>`);
      } else {
        if (url.pathname === "/must-not-reach" || url.pathname === "/storage-leak") failures.push(url.pathname);
        if (url.pathname === "/ready") events.push("ready-" + index);
        res.writeHead(204).end();
      }
    });
    server.on("connect", (_, socket) => socket.destroy());
    servers.push(server);
    await new Promise((resolve, reject) => server.once("error", reject).listen(0, "127.0.0.1", resolve));
  }
  async function open(index, key) {
    const line = request(key).replace(" " + (3030 + key) + " ", " " + servers[index].address().port + " ");
    const expected = events.filter(x => x === "ready-" + index).length + 1;
    processOwner.stdin.write(line + "\n");
    const deadline = Date.now() + 6000;
    while (Date.now() < deadline && !failures.length && processOwner.exitCode === null &&
           events.filter(x => x === "ready-" + index).length < expected) await delay(20);
    assert.deepEqual(failures, []);
    assert.equal(events.filter(x => x === "ready-" + index).length, expected, "page not ready");
    assert.equal(events.filter(x => x === "blocked-" + index).length, expected, "wrong origin reached a different proxy");
  }
  try {
    await fixture(0);
    await fixture(1);
    processOwner = spawn(process.execPath, [
      fileURLToPath(new URL("../studio-scene/scene-browser.mjs", import.meta.url)), profile,
    ], { windowsHide: true, stdio: ["pipe", "pipe", "pipe"],
      env: { ...process.env, CODEX_SKIN_STUDIO_PARENT_PIPE: "1" } });
    exit = once(processOwner, "exit");
    processOwner.stdout.on("data", () => failures.push("lost context"));
    processOwner.stderr.on("data", () => failures.push("browser error"));
    processOwner.stdin.on("error", () => failures.push("closed owner pipe"));
    await open(0, 1);
    await open(1, 2);
    processOwner.stdin.write(drop(1) + "\n");
    await open(0, 3);
    processOwner.stdin.write(drop(2) + "\n" + drop(3) + "\n");
    processOwner.stdin.end();
    assert.deepEqual(await exit, [0, null]);
    assert.deepEqual(failures, []);
  } finally {
    if (processOwner?.exitCode === null) {
      processOwner.stdin.end();
      await Promise.race([exit, delay(2000, null, { ref: false })]);
      if (processOwner.exitCode === null) processOwner.kill();
      await exit;
    }
    for (const s of servers) {
      s.closeAllConnections();
      await new Promise(resolve => s.close(resolve));
    }
    await rm(profile, { recursive: true, maxRetries: 8, retryDelay: 200 });
  }
});
