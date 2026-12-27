import assert from "node:assert/strict";

// Inspect pixels from Chromium's compositor. A translated, correctly sized
// light can still be invisible if the paint clip excludes the border box.
export async function checkGlassReflections({ command, evaluate }) {
  const state = "window.__CODEX_DREAM_SKIN_STATE__";
  const base = { enabled: true, sidebar: true, titlebar: true, blur: 15, gloss: 90 };
  const set = changes => evaluate(`${state}.setStudioGlass(${JSON.stringify({ ...base, ...changes })})`);
  const move = (x, y) => command("Input.dispatchMouseEvent", { type: "mouseMoved", pointerType: "mouse", x, y });
  const root = 'document.getElementById("glass-probe")';
  const lit = `document.querySelector("body > [data-dream-reflection][data-lit]")`;
  const settle = () => evaluate("new Promise(resolve => setTimeout(resolve, 125))");
  const hasLight = () => evaluate(`Boolean(${lit})`);
  const media = (overrides = []) => command("Emulation.setEmulatedMedia", {
    features: [{ name: "prefers-color-scheme", value: "dark" }, ...overrides],
  });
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
          const read = async data => {
            const image = new Image();
            image.src = "data:image/png;base64," + data;
            await image.decode();
            const canvas = document.createElement("canvas");
            canvas.width = image.width;
            canvas.height = image.height;
            const ctx = canvas.getContext("2d");
            ctx.drawImage(image, 0, 0);
            return ctx.getImageData(0,0,image.width,image.height).data;
          };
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
      return [style.backdropFilter, style.getPropertyValue('--ds-area-opacity').trim()];
    })()`);
    const initialCoating = await coating();
    assert.ok(initialCoating[0].includes("16px") && +initialCoating[1] === .26);
    for (const [name, value] of [["prefers-reduced-motion", "reduce"], ["prefers-reduced-transparency", "reduce"],
      ["forced-colors", "active"]]) {
      await media([{ name, value }]);
      await settle();
      assert.equal(await stroke(), false, name);
      assert.deepEqual(await coating(), name === "prefers-reduced-motion" ? initialCoating : ["none", "1"], name);
    }
    await media();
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
    await checkActivityOwner({ evaluate, move, set, settle });
    await checkBackdropSampling({ command, evaluate, set });
    console.log("Glass perimeter pixel checks", checks);
  } finally {
    await media();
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
  await set({ gloss: 0, blur: 12 });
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
  await set({ gloss: 0, blur: 0 });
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
