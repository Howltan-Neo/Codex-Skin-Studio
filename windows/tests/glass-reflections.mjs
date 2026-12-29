import assert from "node:assert/strict";

async function readPixels(data) {
  const image = new Image();
  image.src = "data:image/png;base64," + data;
  await image.decode();
  const canvas = document.createElement("canvas");
  canvas.width = image.width;
  canvas.height = image.height;
  const ctx = canvas.getContext("2d");
  ctx.drawImage(image, 0, 0);
  return ctx.getImageData(0, 0, image.width, image.height).data;
}

// Inspect pixels from Chromium's compositor. A translated, correctly sized
// light can still be invisible if the paint clip excludes the border box.
export async function checkGlassReflections({ command, evaluate, display, ordinary, systemDisplay }) {
  const state = "window.__CODEX_DREAM_SKIN_STATE__";
  const base = { enabled: true, sidebar: true, titlebar: true, blur: 15, gloss: 90 };
  const set = changes => evaluate(`${state}.setStudioGlass(${JSON.stringify({ ...base, ...changes })})`);
  const move = (x, y) => command("Input.dispatchMouseEvent", { type: "mouseMoved", pointerType: "mouse", x, y });
  const root = 'document.getElementById("glass-probe")';
  const lit = `document.querySelector("body > [data-dream-reflection][data-lit]")`;
  const settle = () => evaluate("new Promise(resolve => setTimeout(resolve, 125))");
  const hasLight = () => evaluate(`Boolean(${lit})`);
  const previous = await display.read();
  assert.deepEqual(previous, ordinary, "Start the reflection fixture with ordinary display preferences");
  const saved = await evaluate(`(() => {
    const outer = document.createElement("div");
    outer.id = "glass-probe";
    outer.style.cssText = "position:fixed;left:24px;top:80px;z-index:2147483000;background:#61748a;width:420px;height:140px";
    outer.innerHTML = '<div class="ComposerLayoutBody" style="width:100%;height:100%;border-radius:24px;--composer-surface-border-radius:24px"><textarea style="position:absolute;inset:20px;width:80%;height:50px;background:transparent;border:0">unsent</textarea></div>';
    document.body.append(outer);
    outer.childChanges = 0;
    outer.observer = new MutationObserver(rows => { outer.childChanges += rows.length; });
    outer.observer.observe(outer.firstElementChild, { subtree: true, childList: true });
    return document.documentElement.getAttribute('data-theme');
  })()`);
  let checks = 0;
  try {
    for (const [scheme, zoom] of [["dark", 1], ["light", 1.5], ["dark", 1.1], ["light", 1.25]]) {
      await move(5, 5);
      await evaluate(`(() => {
        document.documentElement.setAttribute("data-theme", "${scheme}");
        ${root}.style.zoom = "${zoom}";
        ${state}.setStudioPlayback({focused: true});
        ${state}.setStudioPlayback({focused: false});
      })()`);
      await set({ regions: { composer: { gloss: 90 } } });
      await settle();
      const clip = await evaluate(`(() => {
        const { x, y, width, height } = ${root}.firstElementChild.getBoundingClientRect();
        return {x,y,width,height,scale:1 / devicePixelRatio};
      })()`);
      const photo = async () => (await command("Page.captureScreenshot", { format: "png", clip })).data;
      const before = await photo();
      const extent = () => evaluate("[document.documentElement.scrollWidth, document.documentElement.scrollHeight]");
      const originalExtent = await extent();
      const w = Math.round(clip.width), h = Math.round(clip.height), midX = w / 2, midY = h / 2, d = 9 * zoom;
      for (const [x, y] of [[midX, 3], [w - d, d], [w - 3, midY], [w - d, h - d],
        [midX, h - 3], [d, h - d], [3, midY], [d, d]]) {
        await move(clip.x + x, clip.y + y);
        await settle();
        assert.ok(await hasLight(), `Missing reflection at ${scheme} ${x}/${y}`);
        const after = await photo();
        const delta = await evaluate(`(async () => {
          const read = ${readPixels};
          const a = await read("${before}"), b = await read("${after}");
          const peak = (cx,cy) => {
            let max = 0;
            for (let j = Math.max(0,Math.floor(cy)-10); j < Math.min(${h},cy+10); j++) {
              for (let i = Math.max(0,Math.floor(cx)-10); i < Math.min(${w},cx+10); i++) {
                const p = (i+j*${w})*4;
                for (let k = p; k < p+3; k++) max = Math.max(max,Math.abs(a[k]-b[k]));
              }
            }
            return max;
          };
          const layer = ${lit};
          const owner = ${root}.firstElementChild;
          const at = document.elementFromPoint(${clip.x+x},${clip.y+y});
          const ownerBox = owner.getBoundingClientRect(), lightBox = layer.getBoundingClientRect();
          // The fixed light relies on its rounded mask. The corners of the
          // bounding rectangle sit outside the glass and must stay unchanged.
          let spill = 0;
          for (const i of [1, ${w}-2]) for (const j of [1, ${h}-2]) {
            const index = (i + j * ${w}) * 4;
            for (let k = index; k < index + 3; k++) spill = Math.max(spill, Math.abs(a[k] - b[k]));
          }
          return [peak(${x},${y}), peak(${w-x},${h-y}), layer.contains(at), owner.contains(at),
            Math.abs(new DOMMatrix(getComputedStyle(layer.firstChild).transform).m41 - ${x / zoom}),
            layer.parentElement === document.body && owner.hasAttribute("data-dream-reflection-anchor"),
            Math.max(...["top","bottom","left","right"].map(k => Math.abs(lightBox[k]-ownerBox[k]))), spill];
        })()`);
        assert.ok(delta[0] > 33 && delta[1] < 8 && !delta[2] && delta[3] && delta[4] < 1.1 && delta[5] && delta[6] < 1,
          JSON.stringify({ scheme, x, y, delta }));
        assert.ok(delta[7] <= 4, `Light leaked through a rounded corner (${scheme}, ${zoom}, ${x}/${y}): ${delta[7]}`);
        assert.deepEqual(await extent(), originalExtent, "The moving light must not extend the native scroll area");
        checks++;
      }
      // Walk through the transparent area at the curve. Hit testing leaves
      // the element for a few pixels, but the highlight must not blink.
      await move(clip.x + 1, clip.y + 1);
      await settle();
      assert.ok(await hasLight(), "Rounded corner keeps the same moving light");
      await move(clip.x + midX, clip.y + midY);
      await settle();
      const centre = await photo();
      const face = await evaluate(`(async () => {
        const sample = async src => {
          const image = new Image();
          image.src = "data:image/png;base64," + src;
          await image.decode();
          const ctx = document.createElement("canvas").getContext("2d");
          ctx.drawImage(image,-${Math.floor(midX)},-${Math.floor(midY)});
          return Array.from(ctx.getImageData(0,0,1,1).data);
        };
        return Promise.all([sample("${before}"),sample("${centre}")]);
      })()`);
      assert.ok(face[0].every((v,i) => Math.abs(v-face[1][i]) <= 12), "The light stays out of the reading area");
    }
    const x = 203, y = 103;
    const stroke = async () => { await move(x, y); await settle(); return hasLight(); };
    for (const changes of [{ enabled: false }, { gloss: 0 },
      { regions: { composer: { enabled: false } } }, { regions: { composer: { gloss: 0 } } }]) {
      await set(changes);
      assert.equal(await stroke(), false, JSON.stringify(changes));
    }
    await set({ gloss: 0, regions: { composer: { gloss: 75 } } });
    assert.ok(await stroke(), "Regional gloss can be enabled independently");
    await evaluate("window.dispatchEvent(new Event('blur'))");
    assert.equal(await hasLight(), false);
    await set({ regions: { composer: { blur: 16, gloss: 85, transparency: 74 } } });
    const coating = () => evaluate(`(() => {
      const style = getComputedStyle(${root}.firstElementChild);
      return [style.backdropFilter, style.getPropertyValue('--ds-area-opacity').trim(),
        Number(style.getPropertyValue('--ds-light-level'))];
    })()`);
    const initialCoating = await coating();
    assert.ok(initialCoating[0].includes("16px") && +initialCoating[1] === .26);
    assert.equal(initialCoating[2], .85, "Use the composer's regional gloss");
    const rim = async () => (await command("Page.captureScreenshot", {
      format: "png", clip: { x: x - 10, y: y - 3, width: 20, height: 10, scale: 1 },
    })).data;
    async function checkPreference(expected, label) {
      const opaque = expected["prefers-reduced-transparency"] === "reduce" || expected["forced-colors"] === "active";
      const enabled = !opaque && expected["prefers-reduced-motion"] !== "reduce";
      const material = opaque ? ["none", "1", initialCoating[2]] : initialCoating;
      await settle();
      assert.deepEqual(await display.read(), expected, `${label} before pointer movement`);
      assert.equal(await hasLight(), false, `${label} must not leave a stale light`);
      assert.deepEqual(await coating(), material, label);
      const before = await rim();
      assert.equal(await stroke(), enabled, label);
      assert.deepEqual(await display.read(), expected, `${label} after pointer movement`);
      assert.deepEqual(await coating(), material, label);
      const after = await rim();
      const peak = await evaluate(`(async () => {
        const read = ${readPixels};
        const a = await read("${before}"), b = await read("${after}");
        return a.reduce((max, v, i) => Math.max(max, Math.abs(v - b[i])), 0);
      })()`);
      assert.ok(enabled ? peak > 33 : peak < 8, `${label} visible rim delta: ${peak}`);
      console.log(`${label}: reflection ${enabled ? "on" : "off"}, rim delta ${peak}`);
    }
    for (const [name, value] of [["prefers-reduced-motion", "reduce"], ["prefers-reduced-transparency", "reduce"],
      ["forced-colors", "active"]]) {
      const reduced = { ...ordinary, [name]: value };
      await display.apply(reduced);
      await checkPreference(reduced, name);
      await move(5, 5);
      await display.apply(ordinary);
      await checkPreference(ordinary, `Recovered the saved regional values after ${name}`);
    }
    // Removing emulation must respect the browser's original accessibility
    // settings, even when the following cadence checks require motion.
    await move(5, 5);
    await display.reset();
    await checkPreference(systemDisplay, "Host display preferences");
    console.log("Restored host display preferences", systemDisplay);
    await display.apply(ordinary);
    await settle();
    assert.deepEqual(await coating(), initialCoating, "Recovered the saved regional values");
    assert.ok(await stroke(), "Resume after a display preference change");
    // Drive a fixed sequence on the existing renderer instead of relying on
    // the test machine's monitor or the scheduler's notion of frame rate.
    const pacing = await evaluate(`(() => {
      const field = ${root}.firstElementChild;
      const rect = field.getBoundingClientRect();
      const native = window.requestAnimationFrame;
      const callbacks = [];
      let now = performance.now() + 120;
      const step = (offset, gap) => {
        field.dispatchEvent(new PointerEvent("pointermove", { bubbles:true, pointerType:"mouse",
          clientX:rect.left + offset, clientY:rect.bottom - 5 }));
        now += gap;
        for (const update of callbacks.splice(0)) update(now);
        return getComputedStyle(${lit}.firstElementChild).transitionDuration;
      };
      try {
        window.requestAnimationFrame = f => callbacks.push(f);
        const moments = [step(75, 100)];
        let x = 75;
        for (const dt of [16.7, 6.7, 11, 16.7]) {
          for (let i=0; i<20; i++) step(++x, dt);
          moments.push(step(++x, dt));
        }
        moments.push(step(419, 5));
        const beam = ${lit}.firstElementChild;
        const jump = Math.abs(new DOMMatrix(getComputedStyle(beam).transform).m41 - 419 / 1.25);
        return [moments.map(value => Math.round(parseFloat(value) * 1000)), jump < 1];
      } finally { window.requestAnimationFrame = native; }
    })()`);
    assert.deepEqual(pacing, [[0, 19, 10, 14, 19, 0], true], "Follow the delivered cadence and snap across large gaps");
    const result = await evaluate(`(async () => {
      const field = ${root}.firstElementChild;
      const draft = field.querySelector("textarea");
      const previous = ${lit};
      for (let i=0; i<80; i++) (i%2 ? draft : field).dispatchEvent(new PointerEvent("pointermove", {
        pointerType:"mouse", clientX:116+i, clientY:117, bubbles:true
      }));
      await new Promise(done=>setTimeout(done,120));
      const light = ${lit};
      const rect = field.getBoundingClientRect();
      const coord = new DOMMatrix(getComputedStyle(light.firstChild).transform).m41;
      const target = (195-rect.x)/1.25;
      const before = light.firstChild.style.cssText;
      await new Promise(done=>setTimeout(done,65));
      const ok = before === light.firstChild.style.cssText;
      ${state}.setStudioPlayback({focused:true});
      const cleared = !light.isConnected;
      ${state}.setStudioPlayback({focused:false});
      return [previous === light, Math.abs(target-coord) < 1, ok, cleared, draft.value];
    })()`);
    assert.deepEqual(result, [true,true,true,true,"unsent"], "One stable light, last position wins, text survives");
    const slot = 'document.querySelector("body > [data-dream-reflection-slot]")';
    assert.equal(await evaluate(`Boolean(${root}.probeSlot = ${slot})`), true, "Prepare a slot before entry");
    assert.ok(await stroke());
    assert.ok(await evaluate(`${root}.probeSlot === ${lit}`), "Light the prepared slot");
    const fade = await evaluate(`(() => {
      const contour = ${lit}, beam = contour.firstElementChild;
      const alpha = element => Number(getComputedStyle(element).opacity);
      const level = alpha(contour), start = alpha(beam);
      document.dispatchEvent(new Event("pointerleave"));
      const exit = beam.getAnimations().find(a => a.transitionProperty === "opacity");
      if (!exit) return null;
      exit.pause();
      exit.currentTime = exit.effect.getTiming().duration / 2;
      const half = alpha(beam);
      exit.finish();
      return [level > 0, alpha(contour) === level, contour.getAnimations().length, start, half > 0 && half < start, alpha(beam)];
    })()`);
    assert.deepEqual(fade, [true, true, 0, 1, true, 0], "Animate only the beam and never the positioned contour");
    await move(4, 4);
    await evaluate("new Promise(resolve => setTimeout(resolve, 190))");
    assert.deepEqual(await evaluate(`[!!document.querySelector("[data-dream-reflection]"),
      !!document.querySelector("[data-dream-reflection-anchor]"), ${root}.childChanges]`), [false,false,0],
      "Entering and leaving never inserts a child into the native editor");
    assert.deepEqual(await evaluate(`(() => {
      const former = ${root}.probeSlot;
      const style = getComputedStyle(former);
      const { width, height } = former.getBoundingClientRect();
      return [${slot} === former, width, height, style.display, style.pointerEvents, former.inert,
        style.maskImage, style.willChange, style.transform, former.firstElementChild.style.length];
    })()`), [true, 0, 0, "block", "none", true, "none", "auto", "none", 0],
      "Keep a zero-size, unpainted box without toggling layout or retaining a texture");
    assert.ok(await stroke());
    assert.ok(await evaluate(`${root}.probeSlot === ${lit}`), "Reuse the same box on re-entry");
    await set({ enabled: false });
    assert.ok(await evaluate(`!${slot} && !${root}.probeSlot.isConnected`), "Turning glass off releases the slot");
    await set({ regions: { composer: { blur: 16, gloss: 85, transparency: 74 } } });
    await evaluate(`${root}.observer.disconnect()`);
    await checkPortalGeometry({ evaluate, move, settle });
    await checkBreathing({ command, evaluate, move, set, settle, display, ordinary });
    await checkComposerStatus({ evaluate, move, set, settle });
    await checkStreamingLight({ command, evaluate, move, set, settle });
    await checkActivityOwner({ evaluate, move, set, settle });
    await checkContinuousBackdrop({ command, evaluate, set });
    await checkMixedTranscript({ command, evaluate, move, set, settle });
    await checkBackdropSampling({ command, evaluate, set });
    console.log("Glass perimeter pixel checks", checks);
  } finally {
    await display.apply(previous);
    await evaluate(`(() => {
      ${root}.observer.disconnect();
      ${root}.remove();
      const theme = ${JSON.stringify(saved)};
      if (theme === null) document.documentElement.removeAttribute('data-theme');
      else document.documentElement.setAttribute('data-theme', theme);
      ${state}.setStudioPlayback({focused:false});
    })()`);
    await set({});
  }
}

async function checkPortalGeometry({ evaluate, move, settle }) {
  const host = 'document.getElementById("glass-probe")';
  const inspect = () => evaluate(`(() => {
    const field = ${host}.firstElementChild;
    const layer = document.querySelector('body > [data-dream-reflection][data-lit]');
    if (!layer) return null;
    const b = layer.getBoundingClientRect(), f = field.getBoundingClientRect();
    return {
      error: Math.max(...["left","top","right","bottom"].map(k => Math.abs(b[k]-f[k]))),
      anchor: getComputedStyle(field).anchorName,
      clip: getComputedStyle(layer).clipPath,
      body: layer.parentNode === document.body,
    };
  })()`);
  await evaluate(`(() => {
    const root = ${host}, field = root.firstElementChild;
    root.style.cssText += ";zoom:1;overflow:hidden;height:86px";
    field.style.height = "148px";
    field.style.anchorName = "--app-suggestion-list";
  })()`);
  await move(80, 116);
  await settle();
  const appAnchor = await inspect();
  assert.ok(appAnchor?.body && appAnchor.error < 1 && appAnchor.anchor === "--app-suggestion-list",
    "A native popover anchor survives the manual bounds fallback");
  assert.match(appAnchor.clip, /inset\(0px 0px 62px/, "Clip highlights to the visible area");
  await move(4, 4);
  await evaluate("new Promise(done => setTimeout(done, 190))");
  await evaluate(`(() => {
    const root = ${host}, field = root.firstElementChild;
    root.style.overflow = "visible";
    root.style.height = "140px";
    field.style.height = "100%";
    field.style.removeProperty("anchor-name");
  })()`);
  await move(125, 122);
  await settle();
  await evaluate(`${host}.style.height = '112px'; ${host}.style.left = '36px'`);
  await settle();
  const moved = await inspect();
  assert.ok(moved?.body && moved.error < 1 && moved.clip === "none", "Track the resized and repositioned editor");
  await evaluate("window.dispatchEvent(new Event('scroll'))");
  assert.equal(await inspect(), null, "Scrolling immediately removes the detached reflection");
  await evaluate(`${host}.style.height = '140px'; ${host}.style.left = '24px'`);
}

async function checkBreathing({ command, evaluate, move, set, settle, display, ordinary }) {
  const host = 'document.getElementById("glass-probe")';
  const field = host + ".firstElementChild";
  const layer = `document.querySelector('body > [data-dream-orbit="' + ${field}.dataset.dreamOrbitAnchor + '"]')`;
  const motion = `${layer}.firstElementChild.getAnimations().find(a => a.id === "ds-orbit")`;
  const state = () => evaluate(`[${layer}?.hasAttribute("data-following"),
    ...Array.from(${layer}.children, beam => beam.getAnimations().find(a => a.id === "ds-orbit").playState)]`);
  await move(6, 6);
  await set({enabled:false});
  await evaluate(`${host}.style.zIndex = "10"`);
  for (const [scheme, zoom] of [["dark", 1], ["light", 1.25]]) {
    await evaluate(`document.documentElement.dataset.theme = "${scheme}"; ${host}.style.zoom = "${zoom}"`);
    await set({});
    await settle();
    assert.ok(await evaluate(`!!${layer}`), "Default composer orbit is visible");
    const clip = await evaluate(`(() => {
      const layer = ${layer}, field = ${field}, travel = ${motion};
      const box = field.getBoundingClientRect(), rim = layer.getBoundingClientRect();
      const pair = Array.from(layer.children, beam => {
        const glow = beam.getAnimations().find(a => a.animationName === "ds-orbit-breathe");
        glow.pause();
        glow.currentTime = glow.effect.getTiming().duration / 2;
        const run = beam.getAnimations().find(a => a.id === "ds-orbit");
        run.pause();
        return run;
      });
      let symmetryError = 0;
      const frames = travel.effect.getKeyframes();
      const point = (from, to) => {
        const time = travel.effect.getTiming().duration * (frames[from].computedOffset + frames[to].computedOffset) / 2;
        for (const a of pair) a.currentTime = time;
        const [m,n] = pair.map(a => new DOMMatrix(getComputedStyle(a.effect.target).transform));
        symmetryError = Math.max(symmetryError, Math.abs(m.m41+n.m41-field.offsetWidth), Math.abs(m.m42+n.m42-field.offsetHeight));
        return [Math.round(m.m41), Math.round(m.m42)];
      };
      for (let i = 1; i < frames.length; ++i) point(i-1, i);
      return { positions:[point(9,10),point(18,19),point(27,28),point(0,1)],
        count:pair.length, symmetryError, duration:travel.effect.getTiming().duration,
        error: Math.max(...["left","top","right","bottom"].map(k => Math.abs(box[k]-rim[k]))),
        inert: layer.inert && getComputedStyle(layer).pointerEvents === "none",
        clip: {x:box.x + box.width/2 - 24, y:box.y, width:48, height:16, scale:1/devicePixelRatio} };
    })()`);
    assert.ok(clip.error < 1 && clip.inert, JSON.stringify(clip));
    assert.ok(clip.count === 2 && clip.symmetryError < .01, JSON.stringify(clip));
    assert.ok(clip.duration >= 11500, "Even the shortest idle lap should be unhurried");
    assert.deepEqual(clip.positions, [[419,70],[210,139],[1,70],[210,1]], "Clockwise, with a continuous path through the corners");
    const photo = async () => (await command("Page.captureScreenshot", { format: "png", clip: clip.clip })).data;
    const on = await photo();
    await set({regions:{composer:{breathing:false}}});
    await settle();
    assert.equal(await evaluate(`!!${layer}`),false);
    const off = await photo();
    const delta = await evaluate(`(async () => {
      const read = ${readPixels}, a = await read("${on}"), b = await read("${off}");
      const diff = a.map((v,i) => Math.abs(v-b[i]));
      const centre = a.slice(4*24,4*24+3);
      return [Math.max(...diff), Math.max(...diff.slice(48*4*4)), Math.max(...centre)-Math.min(...centre)];
    })()`);
    assert.ok(delta[0] > 12 && delta[1] < 4 && delta[2] > 24, "Keep the strip coloured with no white core or spill: " + scheme + " " + delta);
    console.log(scheme, zoom, "orbit edge / interior delta and centre colour spread", ...delta);
    await move(90, 115);
    await settle();
    assert.ok(await evaluate(`${field}.hasAttribute("data-dream-reflection-anchor")`), "Pointer light survives disabling the orbit");
    await move(5, 5);
    await settle();
  }
  await evaluate(`${host}.style.zoom = "1"`);
  await set({});
  await settle();
  await evaluate(`(() => {
    const incoming = document.createElement("div");
    incoming.id = "incoming-composer";
    incoming.className = "ComposerLayoutBody";
    incoming.style.cssText = "position:fixed;left:30px;top:100px;width:400px;height:100px;z-index:11";
    document.body.append(incoming);
  })()`);
  await settle();
  assert.equal(await evaluate(`getComputedStyle(${layer}).display`), "none",
    "Do not project the old editor's strip through the new surface");
  await evaluate(`document.getElementById("incoming-composer").remove(); ${host}.style.zIndex = "2147483000"`);
  await settle();
  assert.equal(await evaluate(`getComputedStyle(${layer}).display`), "block");
  await move(125, 100);
  await settle();
  assert.deepEqual(await state(), [true, "paused", "paused"], "Pointer takes over the perimeter");
  await evaluate(`${field}.firstElementChild.dispatchEvent(new KeyboardEvent("keydown", { key:"a", bubbles:true }))`);
  await settle();
  assert.deepEqual(await state(), [false, "running", "running"], "Typing resumes the orbit under a stationary mouse");
  await evaluate(`${host}.savedTravel = ${motion}; ${host}.style.height="192px"`);
  await settle();
  assert.deepEqual(await evaluate(`[${host}.savedTravel === ${motion}, ${layer}.offsetHeight]`), [true,192],
    "Multiline typing must not start a new animation");
  assert.ok(await evaluate(`(() => {
    const [a,b] = Array.from(${layer}.children, beam => new DOMMatrix(getComputedStyle(beam).transform));
    return Math.abs(a.m41+b.m41-420)<.01 && Math.abs(a.m42+b.m42-192)<.01;
  })()`), "The two strips remain opposite after the editor grows");
  await evaluate(`${host}.style.height="140px"`);
  await display.apply({...ordinary,"prefers-reduced-motion":"reduce"});
  await settle();
  assert.equal(await evaluate(`!!${layer}`), false);
  await display.apply(ordinary);
  await settle();
  assert.deepEqual(await state(), [false,"running","running"]);
  await set({regions:{composer:{gloss:0}}});
  assert.equal(await evaluate(`!!${layer}`), false);
  await move(5, 5);
  await set({});
}

// Change the actual Studio palette mid-lap. Both strips on both surfaces
// should keep their positions and follow muted, saturated and neutral accents.
export async function checkOrbitPalette(evaluate) {
  const results = await evaluate(`(async () => {
    const studio = window.__CODEX_DREAM_SKIN_STATE__;
    const probe = document.createElement("div");
    probe.style.cssText = "position:fixed;left:10px;top:12px;width:280px;z-index:12";
    probe.innerHTML = '<div data-in-progress-fixed-content><div class="bg-surface-elevated-secondary" style="width:140px;height:36px"></div></div>' +
      '<div class="ComposerLayoutBody" style="height:60px"></div><span></span>';
    document.body.append(probe);
    const chip = probe.lastElementChild;
    const colour = value => {
      chip.style.color = "oklch(from " + value + " l c h)";
      return getComputedStyle(chip).color.slice(6,-1).split(" ").map(Number);
    };
    try {
      await new Promise(resolve => setTimeout(resolve,125));
      const slots = [...probe.querySelectorAll("[data-dream-orbit-anchor]")].map(node =>
        document.querySelector('body > [data-dream-orbit="' + node.dataset.dreamOrbitAnchor + '"]'));
      const beams = slots.flatMap(slot => [...slot.children]);
      const travel = beam => beam.getAnimations().find(a => a.id === "ds-orbit");
      const original = beams.map(travel);
      const rows = [];
      for (const mode of [0,2,3]) {
        for (const pick of ["#f46646","#edb34c","#36b784","#2363be","#985fdc","#eda3ba","#928388","#808080","#ffffff","#000000",null]) {
          studio.setStudioPaletteMode(mode,pick);
          const tones = beams.map(beam => {
            const style = getComputedStyle(beam);
            if (style.backgroundImage === "none") throw Error("Missing orbit paint");
            return colour(style.getPropertyValue("--ds-orbit-color"));
          });
          rows.push({ mode, pick, shell:document.documentElement.dataset.dreamShell,
            accent:colour("var(--ds-wallpaper-accent)"), tones,
            steady:original.every((a,i) => a && a === travel(beams[i]) && beams[i].isConnected) });
        }
      }
      return rows;
    } finally {
      studio.setStudioPaletteMode(0,null);
      probe.remove();
    }
  })()`);
  for (const row of results) {
    const detail = JSON.stringify(row);
    assert.ok(row.steady && row.tones.length === 4, detail);
    const [, chroma, hue] = row.accent;
    for (const [l,c,h] of row.tones) {
      assert.ok(row.shell === "light" ? l >= .44 && l < .60 : l > .67 && l < .82, detail);
      assert.ok(Math.abs(c - Math.min(chroma, .16)) < .002, detail);
      if (chroma > .002) assert.ok(Math.abs(h - hue) < 1, detail);
    }
  }
  console.log("Orbit palette changes without restarting either pair", results.length);
}

async function checkComposerStatus({ evaluate, move, set, settle }) {
  const host = 'document.getElementById("glass-probe")';
  await evaluate(`(() => {
    const panel = ${host};
    panel.innerHTML = '<div data-above-composer-portal><div data-in-progress-fixed-content>' +
      '<div style="overflow:hidden;border-radius:20px;width:190px"><div class="bg-surface-elevated-secondary" ' +
      'style="height:38px;border-radius:20px;border:1px solid"><span>Working</span></div></div></div></div>' +
      '<div class="ComposerLayoutBody" style="height:62px"></div>';
  })()`);
  for (const options of [{}, {regions:{composer:{blur:7,gloss:42,transparency:48}}},
    {regions:{composer:{enabled:false}}}, {enabled:false}]) {
    await set(options);
    const result = await evaluate(`(() => {
      const panel = ${host}, badge = panel.querySelector('.bg-surface-elevated-secondary');
      const material = node => {
        const s = getComputedStyle(node), rim = getComputedStyle(node, '::after');
        return [s.backgroundColor,s.backdropFilter,s.boxShadow,s.backgroundImage,
          s.getPropertyValue('--ds-light-level'),rim.opacity,rim.backgroundImage];
      };
      const before = material(badge);
      badge.firstChild.textContent = "Working 20:01";
      return [before,material(badge),material(panel.lastElementChild),
        getComputedStyle(panel.querySelector('[data-in-progress-fixed-content]')).backgroundColor];
    })()`);
    assert.deepEqual(result[0], result[1], "Ticking must not disturb the counter");
    assert.deepEqual(result[0], result[2], "The floating timer and composer share all material controls");
    assert.equal(result[3], "rgba(0, 0, 0, 0)");
    await move(5, 5);
    await settle();
    const orbits = await evaluate(`${host}.querySelectorAll("[data-dream-orbit-anchor]").length`);
    assert.equal(orbits, options.enabled !== false && options.regions?.composer.enabled !== false ? 2 : 0,
      "The timer and editor have independent paths and share their glass switch");
    await move(74, 85);
    await settle();
    const lit = await evaluate(`!!${host}.querySelector('.bg-surface-elevated-secondary[data-dream-reflection-anchor]')`);
    assert.equal(lit, options.enabled !== false && options.regions?.composer.enabled !== false);
  }
  await move(4, 4);
  await set({});
}

async function checkStreamingLight({ command, evaluate, move, set, settle }) {
  const host = 'document.getElementById("glass-probe")';
  const original = await evaluate(`(() => {
    const panel = ${host}, original = panel.style.cssText;
    panel.style.cssText += ";height:248px;overflow:auto;padding:0 24px;zoom:1";
    panel.setAttribute("data-app-action-timeline-scroll", "");
    panel.innerHTML = '<div data-turn-transcript><div data-open="true" data-live-response-surface style="height:480px"></div></div>';
    return original;
  })()`);
  const field = host + ".firstElementChild.firstElementChild";
  await set({ regions: { assistant:{ enabled:true, gloss:92 } } });
  await settle();
  const clip = await evaluate(`({x:${field}.getBoundingClientRect().left,y:130,width:10,height:55,scale:1})`);
  const actual = () => evaluate(`(() => {
    const light = document.querySelector('body > [data-dream-reflection][data-reading][data-lit]');
    if (!light) return null;
    const r = light.getBoundingClientRect();
    const { m42 } = new DOMMatrix(getComputedStyle(light.firstElementChild).transform);
    return [r.height, Math.abs(r.top + m42 - 156), getComputedStyle(light).clipPath];
  })()`);
  const photo = async () => (await command("Page.captureScreenshot",{format:"png",clip})).data;
  try {
    await move(clip.x + 2, 156);
    await settle();
    for (const height of [480, 681, 2400, 12000]) {
      await evaluate(`${field}.style.height = "${height}px"`);
      await settle();
      const light = await actual();
      assert.ok(light && light[0] <= 544 && light[1] < 1 && light[2].includes("inset"), JSON.stringify({height,light}));
    }
    await evaluate(`${host}.scrollTop = 7234`);
    await evaluate("new Promise(resolve => setTimeout(resolve, 270))");
    const resumed = await actual();
    assert.ok(resumed && resumed[0] <= 544 && resumed[1] < 1, "Resume on a tall reply under the stationary pointer");
    const on = await photo();
    await move(3, 3);
    await evaluate("new Promise(resolve => setTimeout(resolve, 180))");
    const off = await photo();
    const peak = await evaluate(`(async () => {
      const pixels = ${readPixels}, a = await pixels("${on}"), b = await pixels("${off}");
      return a.reduce((max,v,i) => Math.max(max,Math.abs(v-b[i])),0);
    })()`);
    assert.ok(peak > 15, "Long reply edge visibly lights up: " + peak);
    await move(clip.x + 2, 156);
    await settle();
    assert.ok(await actual(), "The middle of an already long reply accepts hover");
    await set({regions:{assistant:{gloss:0}}});
    await move(clip.x + 3, 156);
    await settle();
    assert.equal(await actual(), null);
    console.log("Streaming reply, 480 to 12000 px, edge delta", peak);
  } finally {
    await move(3, 3);
    await evaluate(`${host}.removeAttribute("data-app-action-timeline-scroll"); ${host}.style.cssText=${JSON.stringify(original)}`);
    await set({});
  }
}

async function checkActivityOwner({ evaluate, move, set, settle }) {
  const root = 'document.getElementById("glass-probe")';
  await evaluate(`(() => {
    const host = ${root};
    host.style.zoom = "1";
    host.innerHTML = '<div data-turn-transcript><div data-open="true" data-turn-activity-window style="height:50px"><div data-history-section data-open="true"><div data-message-author-role="assistant" style="height:50px">Running</div></div></div><div data-open="true" data-history-section style="height:50px">Step</div></div>';
  })()`);
  const owner = async () => {
    await move(60, 108);
    await settle();
    return evaluate(`(() => {
      const lights = document.querySelectorAll("body > [data-dream-reflection][data-lit]");
      return [lights.length, !!${root}.querySelector("[data-turn-activity-window][data-dream-reflection-anchor]"),
        !!lights[0] && getComputedStyle(lights[0]).maskImage.includes("to right")];
    })()`);
  };
  await set({});
  assert.deepEqual(await owner(), [1, true, true], "Only the joined outer plate can light up");
  const joinedContour = () => evaluate(`(() => {
    const panel = ${root}.firstElementChild, edge = document.querySelector("body > [data-dream-reflection][data-lit]");
    if (!edge) return false;
    const r = edge.getBoundingClientRect();
    return Math.abs(r.top - panel.firstElementChild.getBoundingClientRect().top) < 1 &&
      Math.abs(r.bottom - panel.lastElementChild.getBoundingClientRect().bottom) < 1 &&
      panel.firstElementChild.hasAttribute("data-dream-reflection-anchor");
  })()`);
  assert.ok(await joinedContour(), "The light extends across row boundaries");
  await move(60, 159);
  await settle();
  assert.ok(await joinedContour(), "Crossing a tool row keeps the same illuminated edges");
  await move(60, 108);
  await settle();
  // Tool progress lives outside the final answer. Text and spinner changes
  // must leave the entire conversation alone, even during a stationary hover.
  const updates = await evaluate(`(async () => {
    const frame = ${root}.firstElementChild;
    const label = document.createElement("span");
    label.className = "group/activity-header";
    label.hidden = true;
    frame.lastElementChild.append(label);
    const wait = () => new Promise(done => setTimeout(done, 145));
    await wait();
    const metrics = window.__CODEX_DREAM_SKIN_STATE__.metrics;
    const snapshot = () => [metrics.partPasses, metrics.predicatePasses, metrics.routePasses];
    const before = snapshot();
    const beam = () => document.querySelector("body > [data-dream-reflection][data-lit]");
    const initial = beam();
    label.innerHTML = '<span>Running <span><svg><path d="M0 0h2"/></svg></span></span>';
    await wait();
    label.replaceChildren("Elapsed", document.createElement("span"));
    label.innerHTML = '<button type="button"><span>Details</span></button>';
    await wait();
    const after = snapshot(), stable = initial !== null && initial === beam();
    label.innerHTML = '<div role="dialog"><span data-message-author-role="assistant">New reply</span></div>';
    await wait();
    const dialog = label.firstElementChild, reply = dialog.firstElementChild;
    const added = [dialog.dataset.dsPart, reply.dataset.dsPart];
    label.replaceChildren("Done");
    await wait();
    const cleared = !dialog.hasAttribute("data-ds-part") && !reply.hasAttribute("data-ds-part");
    label.remove();
    return { before, after, stable, added, cleared };
  })()`);
  assert.deepEqual(updates.after, updates.before, "Inline progress must not rescan every glass surface");
  assert.equal(updates.stable, true);
  assert.deepEqual(updates.added, ["dialog", "message"]);
  assert.equal(updates.cleared, true);
  // An unmarked separator is structural when placed between transcript rows.
  for (const split of [true, false]) {
    await evaluate(`(() => {
      const frame = ${root}.firstElementChild;
      if (${split}) {
        const separator = document.createElement("span");
        separator.hidden = true;
        frame.insertBefore(separator, frame.lastElementChild);
      } else {
        frame.firstElementChild.nextElementSibling.remove();
      }
    })()`);
    await settle();
    assert.equal(await evaluate(`document.querySelector("body > [data-dream-reflection][data-lit]")?.hasAttribute("data-joined")`),
      !split, "Inserting and removing a separator must update the stationary highlight");
  }
  // A streaming transition can split a joined plate without pointer motion.
  for (const [open, joined] of [["false", false], ["true", true]]) {
    await evaluate(`${root}.firstElementChild.lastElementChild.dataset.open = "${open}"`);
    await settle();
    const state = await evaluate(`(() => {
      const light = document.querySelector("body > [data-dream-reflection][data-lit]");
      const field = ${root}.querySelector("[data-dream-reflection-anchor]");
      return [!!light && getComputedStyle(light).maskImage.includes("to right"),
        !!field && !!light && getComputedStyle(field).borderRadius === getComputedStyle(light).borderRadius];
    })()`);
    assert.deepEqual(state, [joined, true], "A stationary light follows the live transcript edge");
  }
  await set({ regions: { assistant: { enabled: false } } });
  assert.deepEqual(await owner(), [0, false, false]);
  await set({ gloss: 0, regions: { assistant: { gloss: 90 } } });
  assert.deepEqual(await owner(), [1, true, true]);
  await evaluate(`${root}.firstElementChild.firstElementChild.replaceChildren("Updated")`);
  await settle();
  assert.deepEqual(await owner(), [1, true, true], "Reattach after a streaming update");
  await move(2, 2);
}

// Compare actual joins to a single uninterrupted filter, including fractional
// edges. Equal CSS colours and matching DOM rectangles do not prevent seams.
async function checkContinuousBackdrop({ command, evaluate, set }) {
  const host = 'document.getElementById("glass-probe")';
  const build = (single) => evaluate(`(() => {
    const panel = ${host};
    panel.style.cssText += ";height:286px;padding:12px 22px;background:repeating-linear-gradient(18deg,#101733 0 23px,#fff 23px 36px,#2157ba 36px 48px,#e3effe 48px 71px)";
    const row = (height, i) => '<div data-open="true" ' + (i % 2 ? 'data-history-section' : 'data-turn-activity-window') +
      ' style="height:'+height+'px"></div>';
    const group = heights => ${single} ? row(heights.reduce((a,b) => a+b),0) : heights.map(row).join("");
    panel.innerHTML = '<div data-turn-transcript>' + group([37.25,31.5,33.75,30.5,32]) +
      '<div data-local-conversation-user-anchor style="height:32px"><div data-user-message-bubble style="height:32px;margin-left:auto;width:42%"></div></div>' +
      group([22.5,28.5]) + '</div>';
  })()`);
  const sample = async () => {
    const clip = await evaluate(`(() => {
      const r = ${host}.firstElementChild.getBoundingClientRect();
      return { x:r.x+15, y:r.y+5, width:130, height:Math.floor(r.height)-10, scale:1 };
    })()`);
    return (await command("Page.captureScreenshot", { format:"png", clip })).data;
  };
  for (const [scheme, zoom] of [["light", 1.25], ["dark", 1]]) {
    // The renderer observes native theme changes asynchronously. Otherwise
    // the joined surface and its reference can be captured in different themes.
    const applied = await evaluate(`(async () => {
      const html = document.documentElement;
      html.setAttribute("data-theme", "${scheme}");
      ${host}.style.zoom = "${zoom}";
      for (let i = 0; i < 50 && html.dataset.dreamShell !== "${scheme}"; i++) {
        await new Promise(resolve => setTimeout(resolve, 20));
      }
      return html.dataset.dreamShell;
    })()`);
    assert.equal(applied, scheme, "Wait for the requested glass theme before comparing pixels");
    await set({ regions: { assistant: { enabled:true, blur:12, transparency:38, gloss:57 } } });
    await build(false);
    const geometry = await evaluate(`(() => {
      const parent = ${host}.firstElementChild;
      const spans = [...parent.querySelectorAll("[data-dream-plate-from]")];
      return spans.map(end => {
        const plate = getComputedStyle(end, "::before");
        return [parseFloat(plate.top), parseFloat(plate.height), plate.backdropFilter, plate.pointerEvents];
      });
    })()`);
    assert.deepEqual(geometry, [[0,165,"blur(12px) saturate(1.12)","none"],[197,51,"blur(12px) saturate(1.12)","none"]]);
    const joined = await sample();
    await build(true);
    const reference = await sample();
    const delta = await evaluate(`(async () => {
      const pixels = ${readPixels};
      const a = await pixels("${joined}"), b = await pixels("${reference}");
      if (a.length !== b.length || !a.length) return -1;
      return a.reduce((max, value, index) => Math.max(max, Math.abs(value-b[index])), 0);
    })()`);
    assert.ok(delta >= 0 && delta <= 1, "Continuous glass must match the unsplit reference, max channel delta " + delta);
  }
  await evaluate(`${host}.style.zoom = "1"`);
}

// A sent turn sometimes shares an activity/history wrapper with both the
// previous and the next answer. The left side must show the same pixels as
// the unpainted wallpaper, including after recycling a virtualized row.
async function checkMixedTranscript({ command, evaluate, move, set, settle }) {
  const root = 'document.getElementById("glass-probe")';
  const mixed = `<div data-turn-transcript>
    <div data-turn-activity-window data-open="true" id="above">Assistant</div>
    <div data-turn-activity-window data-open="true" id="mixed">
      <div data-open="true" id="sent">
        <div style="height:6px"></div><div data-transcript-key="up-1">
          <div data-conversation-bubble="true"><div data-history-message-id>
            <div class="group/user-message">
              <div class="bg-user-message" data-user-message-bubble id="bubble"
                style="width:57%;margin-left:auto;line-height:36px;border-radius:16px;padding-inline:16px">Sent</div>
              <div class="turn-action-controls" style="margin-left:auto;width:52px">Copy</div>
            </div>
          </div></div>
        </div>
      </div>
      <div data-open="true" id="answer"><div data-transcript-key="message-2">
        <div data-markdown-text-style="assistant-message" id="text">Response</div>
      </div></div>
    </div>
    <section data-history-section data-open="true" id="history">
      <div data-local-conversation-user-anchor><div class="bg-user-message" data-user-message-bubble
        style="width:44%;margin-left:auto">Attachment</div></div>
    </section>
  </div>`;
  await evaluate(`(() => {
    const panel = ${root};
    panel.style.height = "242px";
    panel.style.padding = "12px 18px";
    panel.style.background = "repeating-linear-gradient(90deg,#afdcff 0 16px,#9f8cb9 16px 32px)";
    panel.setAttribute("data-app-action-timeline-scroll", "");
    panel.innerHTML = ${JSON.stringify(mixed)};
  })()`);
  const measure = () => evaluate(`(() => {
    const node = id => document.getElementById(id), style = id => getComputedStyle(node(id));
    const clear = id => {
      const s = style(id);
      return s.backgroundColor === "rgba(0, 0, 0, 0)" && s.backgroundImage === "none" &&
        s.backdropFilter === "none" && !s.getPropertyValue("--ds-reflective");
    };
    return { empty: ["mixed", "sent", "history", "text"].every(clear),
      sides: ["above","answer","bubble"].every(id => style(id).backgroundColor !== "rgba(0, 0, 0, 0)"),
      corners: style("above").borderBottomLeftRadius !== "0px" && style("answer").borderTopLeftRadius !== "0px",
      area: ["answer","bubble"].map(id => style(id).backdropFilter),
      width: node("bubble").getBoundingClientRect().width < node("sent").getBoundingClientRect().width * .7 };
  })()`);
  for (const scheme of ["light", "dark"]) {
    await evaluate(`document.documentElement.setAttribute("data-theme", "${scheme}")`);
    for (const enabled of [false, true]) {
      await set({ enabled, regions: { user: { enabled: true, blur: 13 }, assistant: { blur: 5 } } });
      await settle();
      assert.deepEqual(await evaluate(`(() => {
        const anchor = ${root}.querySelector("[data-local-conversation-user-anchor]");
        return [anchor.hasAttribute("data-ds-part"), anchor.firstElementChild.dataset.dsPart];
      })()`), [false, "message"], "Theme packages must target the native bubble, never its full-width anchor");
      const check = await measure();
      assert.deepEqual([check.empty, check.sides, check.corners, check.width], [true, true, true, true],
        "Only the sent bubble and the assistant branches can own a material");
      assert.deepEqual(check.area.map(filter => filter.split(" ")[0]), enabled ? ["blur(5px)", "blur(13px)"] : ["none", "none"]);
    }
    const clip = await evaluate(`(() => {
      const b = document.getElementById("bubble").getBoundingClientRect();
      const panel = ${root}.getBoundingClientRect();
      return {x:panel.left+48, y:b.top+6, width:44, height:18, scale:1};
    })()`);
    const capture = async () => (await command("Page.captureScreenshot", { format: "png", clip })).data;
    const actual = await capture();
    await evaluate(`${root}.firstElementChild.style.visibility = "hidden"`);
    const bare = await capture();
    await evaluate(`${root}.firstElementChild.style.visibility = ""`);
    // Dithering a composited gradient can round a channel by one level.
    // Check every pixel on both sides of the stripes, not the encoded PNG.
    assert.ok(await evaluate(`(async () => {
      const read = ${readPixels};
      const a = await read("${actual}"), b = await read("${bare}");
      return a.length > 0 && a.length === b.length && a.every((v, i) => Math.abs(v - b[i]) <= 1);
    })()`), "The wallpaper left of the sent text is unobstructed");
  }

  const updates = await evaluate(`(async () => {
    const panel = ${root}, state = window.__CODEX_DREAM_SKIN_STATE__;
    const turn = panel.firstElementChild, shell = turn.querySelector("#mixed");
    const sent = shell.firstElementChild;
    const painted = node => {
      const shared = node.hasAttribute("data-dream-plate-from");
      const s = getComputedStyle(node, shared ? "::before" : null);
      return s.backgroundColor !== "rgba(0, 0, 0, 0)" && (!shared || parseFloat(s.height) >= node.offsetHeight);
    };
    const out = [];
    sent.remove();
    await Promise.resolve();
    out.push(painted(shell), !painted(shell.lastElementChild));
    shell.prepend(sent);
    await Promise.resolve();
    out.push(!painted(shell), painted(shell.lastElementChild));
    shell.setAttribute("data-message-author-role", "assistant");
    await Promise.resolve();
    out.push(!painted(shell), painted(shell.lastElementChild));
    shell.removeAttribute("data-message-author-role");
    // A virtualizer can reparent a painted row and reuse it for the user
    // without creating a new element. A nested transcript is independent.
    const other = document.createElement("div");
    other.setAttribute("data-turn-transcript", "");
    panel.append(other);
    const row = turn.firstElementChild;
    other.append(row);
    row.append(sent);
    await Promise.resolve();
    out.push(!painted(row), painted(shell));
    row.replaceChildren("Plain");
    await Promise.resolve();
    out.push(painted(row));
    const nested = document.createElement("div");
    nested.setAttribute("data-turn-transcript", "");
    row.append(nested);
    await Promise.resolve();
    nested.append(sent);
    await Promise.resolve();
    out.push(!painted(row), !painted(sent), painted(sent.querySelector("#bubble")));
    shell.prepend(sent);
    other.remove();
    await Promise.resolve();
    out.push(!painted(shell), painted(shell.lastElementChild));
    const wait = ms => new Promise(done => setTimeout(done, ms));
    await wait(200);
    const scans = () => [state.metrics.routePasses, state.metrics.partPasses, state.metrics.predicatePasses];
    const start = scans();
    let clear = true, unlit = true, released = true;
    for (let i = 0; i < 10; i++) {
      panel.dispatchEvent(new Event("scroll"));
      const former = panel.firstElementChild;
      panel.innerHTML = ${JSON.stringify(mixed)};
      await Promise.resolve();
      released &&= !former.matches("[data-dream-plates]") &&
        !former.querySelector("[data-dream-reading],[data-dream-plate],[data-dream-plate-from],[data-dream-plates]");
      const group = panel.querySelector("#mixed");
      clear &&= !painted(group) && painted(group.lastElementChild);
      group.lastElementChild.dispatchEvent(new PointerEvent("pointermove",
        { bubbles:true, pointerType:"mouse", clientX:95, clientY:161 }));
      unlit &&= !document.querySelector("[data-dream-reflection-anchor]");
      await wait(24);
    }
    const moving = scans();
    await wait(275);
    return {out, clear, unlit, released, start, moving, end:scans()};
  })()`);
  assert.deepEqual(updates.out, Array(14).fill(true), "Restitch replies immediately when an interim user turn moves");
  assert.ok(updates.clear && updates.unlit && updates.released, JSON.stringify(updates));
  assert.deepEqual(updates.moving, updates.start, "Recycled transcript rows are handled locally during a scroll");
  assert.deepEqual(updates.end, updates.start.map(n => n + 1), "One reconciliation after scrolling stops");
  const point = await evaluate(`(() => {
    const r = document.getElementById("answer").getBoundingClientRect();
    return [r.left + 8, r.top + 4];
  })()`);
  await move(...point);
  await settle();
  assert.equal(await evaluate(`document.getElementById("answer").hasAttribute("data-dream-reflection-anchor")`),
    true, "Hover resumes on the right answer after scrolling");
  await move(3, 3);
  await evaluate(`${root}.removeAttribute("data-app-action-timeline-scroll"); ${root}.style.padding = ""; ${root}.style.height = "140px"`);
  await set({});
}

export async function checkWorkspaceReflection({ command, evaluate, root }) {
  const sample = `(() => {
    const dock = ${root};
    const bar = dock.querySelector(".studio-bar");
    const rect = bar.getBoundingClientRect();
    const tile = [...dock.querySelectorAll(".studio-controls-group")].find(el =>
      el.offsetHeight && el.getBoundingClientRect().top > rect.bottom);
    const light = dock.querySelector("[data-dream-reflection]");
    const css = light && getComputedStyle(light);
    const bounds = node => {
      const {x, y, width, height} = node.getBoundingClientRect();
      return {x,y,width,height};
    };
    return {bar:bounds(bar), tile:bounds(tile), onBar:light?.parentElement === bar, onTile:light?.parentElement === tile,
      opacity:light ? Number(css.opacity) * Number(getComputedStyle(light.firstChild).opacity) : 0,
      count:dock.querySelectorAll("[data-dream-reflection]").length,
      visible:css?.position === "absolute" && css.pointerEvents === "none"
        && getComputedStyle(light.firstChild).backgroundImage.startsWith("radial-gradient")};
  })()`;
  const move = async ({x,y,width,height}) => {
    await command("Input.dispatchMouseEvent", { type:"mouseMoved", pointerType:"mouse", x:x+width-4, y:y+Math.min(44,height/2) });
    await evaluate("new Promise(done=>setTimeout(done,140))");
    return evaluate(sample);
  };
  const initial = await evaluate(sample);
  const player = await move(initial.bar);
  assert.ok(player.visible && player.count === 1 && player.onBar && player.opacity > .2, JSON.stringify(player));
  assert.deepEqual(player.bar, initial.bar, "The playback buttons stay put");
  const group = await move(initial.tile);
  assert.ok(group.visible && group.count === 1 && group.onTile && group.opacity > 0 && group.opacity < player.opacity,
    JSON.stringify(group));
  assert.deepEqual(group.tile, initial.tile, "A hovered parameter group keeps its size");
  await evaluate(`${root}.querySelector(".studio-controls-group").dispatchEvent(new Event("scroll"))`);
  assert.equal((await evaluate(sample)).count, 0, "Scrolling inside the shadow root releases the light");
  await command("Input.dispatchMouseEvent", { type:"mouseMoved", x:8, y:8 });
}

// The app can report blur(12px) even when a native border-box clip has
// isolated all glass from the wallpaper. Check the actual stripe contrast.
async function checkBackdropSampling({ command, evaluate, set }) {
  const root = 'document.getElementById("glass-probe")';
  await evaluate(`(() => {
    const host = ${root};
    host.setAttribute("data-app-shell-workspace-row","");
    // Four CSS pixels per stripe land on whole device pixels at the
    // supported 100%, 125%, 150%, 175% and 200% display scales.
    host.style.background = "repeating-linear-gradient(90deg,#000 0 4px,#fff 4px 8px)";
    host.innerHTML = '<style>:where(.native-boundary) { clip-path:border-box }</style><main class="native-boundary [clip-path:border-box]" data-app-shell-main-surface style="width:100%;height:100%;margin:0;padding:0;border-radius:16px"><div class="ComposerLayoutBody" style="width:100%;height:100%;padding:0"></div></main>';
  })()`);
  const main = `${root}.querySelector("main")`;
  const geometry = async () => evaluate(`(() => {
    const style=getComputedStyle(${main});
    return [style.clipPath,style.overflow,style.borderRadius];
  })()`);
  await set({ gloss: 0, regions: { composer: { blur: 12 } } });
  assert.deepEqual(await geometry(), ["none", "clip", "16px"]);
  const contrast = async () => {
    const clip = await evaluate(`(() => {
      const r = ${main}.getBoundingClientRect();
      return {x:r.x+90,y:r.y+48,width:140,height:22,scale:1/devicePixelRatio};
    })()`);
    const { data } = await command("Page.captureScreenshot", { format:"png", clip });
    return evaluate(`(async () => {
      const image = new Image();
      image.src = "data:image/png;base64,${data}";
      await image.decode();
      const ctx = document.createElement("canvas").getContext("2d");
      ctx.drawImage(image,0,0);
      const red = [...ctx.getImageData(0,10,130,1).data].filter((_,i)=>i%4===0);
      return Math.max(...red)-Math.min(...red);
    })()`);
  };
  const blurred = await contrast();
  await set({ gloss: 0, regions: { composer: { blur: 0 } } });
  const sharp = await contrast();
  assert.ok(blurred <= 6 && sharp >= 20, JSON.stringify({ blurred, sharp }));
  await set({ enabled:false });
  assert.equal((await geometry())[0], "border-box", "Leave the native clip when disabled");
  await set({});
  await evaluate(`${main}.setAttribute("data-app-shell-active-page","false")`);
  assert.equal((await geometry())[0], "border-box", "Leave inactive pages alone");
  await evaluate(`${main}.removeAttribute("data-app-shell-active-page"); ${main}.style.clipPath = "inset(3px)"`);
  assert.equal((await geometry())[0], "inset(3px)", "Respect a native route transition");
  console.log("Backdrop stripe range with blur / without blur", blurred, sharp);
}
