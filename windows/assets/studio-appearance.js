/* Codex Skin Studio appearance controls. The host owns all application state. */
(function (global) {
  "use strict";

  const mounted = new WeakMap();

  function createStudioCodexUpdateNotice(document, fallbackAnchor = null) {
    let host = null;
    let currentStatus = null;
    let nativeUpdatePresent = false;
    let dispose = null;
    const updatePattern = /(?:check\s+for\s+)?updates?|更新/i;
    const isNativeUpdate = (element) => {
      const label = [element.getAttribute("aria-label"), element.getAttribute("title"), element.textContent]
        .filter(Boolean).join(" ");
      if (!updatePattern.test(label)) return false;
      const bounds = element.getBoundingClientRect();
      return bounds.width > 0 && bounds.height > 0;
    };
    const findNativeUpdate = () => {
      const rail = document.querySelector('aside.app-shell-left-panel nav[class*="sidebar-rail"]');
      return Boolean(rail && [...rail.querySelectorAll("button, a, [role=button]")].some(isNativeUpdate));
    };
    const placeInRail = (rail) => {
      const usage = rail.querySelector('button[aria-label*="usage" i],button[aria-label*="用量"],button[aria-label*="额度"]');
      let row = usage ?? rail.lastElementChild;
      while (row && row.parentElement !== rail) row = row.parentElement;
      rail.insertBefore(host, row);
    };
    const render = () => {
      if (!currentStatus?.available || nativeUpdatePresent) {
        dispose?.(); host?.remove(); host = null; return;
      }
      if (host?.isConnected) {
        const rail = document.querySelector('aside.app-shell-left-panel nav[class*="sidebar-rail"]');
        if (rail && host.parentElement !== rail) {
          placeInRail(rail);
        }
        const versions = host.shadowRoot.querySelector(".versions");
        versions.textContent = `当前版本 ${currentStatus.runningVersion || "未知"} · 已安装版本 ${currentStatus.installedVersion || "未知"}`;
        return;
      }
      dispose?.();
      host = document.createElement("div");
      host.setAttribute("data-codex-skin-studio-update", "");
      const root = host.attachShadow({ mode: "open" });
      const style = document.createElement("style");
      style.textContent = `
        :host { display:flex; position:relative; z-index:30; align-self:center; pointer-events:auto;
          color:var(--color-text-secondary,CanvasText); font:inherit; -webkit-app-region:no-drag; }
        * { box-sizing:border-box; } button { font:inherit; color:inherit; cursor:pointer; }
        .badge { display:grid; place-items:center; width:2.25rem; height:2.25rem; padding:0;
          border:0; border-radius:.5rem; background:transparent; }
        .badge svg { width:1.25rem; height:1.25rem; }
        .badge:hover,.badge[aria-expanded=true],.close:hover { background:color-mix(in srgb,currentColor 9%,transparent); }
        button:focus-visible { outline:2px solid currentColor; outline-offset:-2px; }
        .panel { position:fixed; inset:auto; z-index:2147482500; width:min(380px,calc(100vw - 72px));
          margin:0; font:435 .8125rem/1.6 "Segoe UI Variable Text","Segoe UI","Noto Sans SC","MiSans","Microsoft YaHei UI",sans-serif;
          max-height:calc(100vh - 16px); overflow:auto; overscroll-behavior:contain; scrollbar-width:thin;
          padding:1.15em 1.3em; color:#1a2235; background:#fff;
          border:1px solid color-mix(in srgb,currentColor 13%,transparent);
          border-radius:1em; box-shadow:0 1em 3em #0a102126,0 .15em .5em #0a102113; }
        .panel[data-dark] { color:#f0f2fb; background:#252834; }
        .panel[hidden] { display:none; }
        h2 { margin:0 3em .65em 0; font-size:1.15em; font-weight:600; }
        p { margin:.6em 0 0; overflow-wrap:anywhere; }
        .versions { padding:.45em .8em; border-radius:.65em; font-variant-numeric:tabular-nums;
          background:color-mix(in srgb,var(--ds-wallpaper-accent,#6073ef) 14%,transparent); }
        .close { position:absolute; top:.85em; right:.85em; border:0; border-radius:.65em;
          background:transparent; padding:.38em .68em; }
        .badge:active,.close:active { opacity:.72; }
        @media (prefers-reduced-motion:no-preference) {
          .badge,.close { transition:background-color .13s; }
          .panel:popover-open { animation:show-notice .14s ease-out; }
          @keyframes show-notice { from { opacity:.72; } }
        }
      `;
      const badge = document.createElement("button");
      badge.type = "button"; badge.className = "badge"; badge.title = "Codex 新版已安装";
      const icon = document.createElementNS("http://www.w3.org/2000/svg", "svg");
      icon.setAttribute("viewBox", "0 0 24 24"); icon.setAttribute("aria-hidden", "true");
      const glyph = document.createElementNS(icon.namespaceURI, "path");
      glyph.setAttribute("d", "M12 3.75v10.5m-4-4 4 4 4-4M4.5 15v3A2.25 2.25 0 0 0 6.75 20.25h10.5A2.25 2.25 0 0 0 19.5 18v-3");
      glyph.setAttribute("fill", "none"); glyph.setAttribute("stroke", "currentColor");
      glyph.setAttribute("stroke-width", "1.65"); glyph.setAttribute("stroke-linecap", "round");
      glyph.setAttribute("stroke-linejoin", "round"); icon.append(glyph); badge.append(icon);
      badge.setAttribute("aria-label", "Codex 新版已安装"); badge.setAttribute("aria-expanded", "false");
      const panel = document.createElement("section");
      panel.className = "panel"; panel.setAttribute("role", "dialog");
      panel.setAttribute("aria-label", "Codex 更新");
      panel.setAttribute("popover", "manual");
      const heading = document.createElement("h2"); heading.textContent = "Codex 新版已安装";
      const close = document.createElement("button"); close.type = "button";
      close.className = "close"; close.textContent = "关闭"; close.setAttribute("aria-label", "关闭更新提示");
      const versions = document.createElement("p"); versions.className = "versions";
      const steps = document.createElement("p");
      steps.textContent = "保存当前工作后，彻底退出所有 Codex 和 ChatGPT 窗口及托盘程序，再从「Codex - 带壁纸启动」重新打开。";
      panel.append(heading, close, versions, steps); root.append(style, badge, panel);
      const viewport = document.defaultView;
      function position() {
        if (!panel.matches(":popover-open")) return;
        const scale = panel.currentCSSZoom || 1;
        const rect = badge.getBoundingClientRect();
        panel.style.maxWidth = Math.max(0, (viewport.innerWidth - 16) / scale) + "px";
        panel.style.maxHeight = Math.max(0, (viewport.innerHeight - 16) / scale) + "px";
        const size = panel.getBoundingClientRect();
        panel.style.left = (Math.max(8, Math.min(rect.right + 8, viewport.innerWidth - size.width - 8)) / scale) + "px";
        panel.style.top = (Math.max(8, Math.min(rect.top, viewport.innerHeight - size.height - 8)) / scale) + "px";
      }
      function dismiss(focus = false) {
        if (panel.matches(":popover-open")) panel.hidePopover();
        badge.setAttribute("aria-expanded", "false");
        document.removeEventListener("pointerdown", outside, true);
        viewport.removeEventListener("resize", position);
        if (focus) badge.focus({ preventScroll: true });
      }
      function outside(event) {
        if (!event.composedPath().includes(host)) dismiss();
      }
      dispose = () => { dismiss(); dispose = null; };
      badge.addEventListener("click", () => {
        if (panel.matches(":popover-open")) { dismiss(); return; }
        const scheme = document.documentElement.getAttribute("data-dream-shell");
        panel.toggleAttribute("data-dark", scheme === "dark" || (!scheme && viewport.matchMedia("(prefers-color-scheme: dark)").matches));
        panel.showPopover();
        position();
        document.addEventListener("pointerdown", outside, true);
        viewport.addEventListener("resize", position);
        badge.setAttribute("aria-expanded", "true");
        close.focus({ preventScroll: true });
      });
      close.addEventListener("click", () => dismiss(true));
      panel.addEventListener("keydown", event => {
        if (event.key === "Escape") { event.stopPropagation(); dismiss(true); }
      });
      const rail = document.querySelector('aside.app-shell-left-panel nav[class*="sidebar-rail"]');
      if (rail) {
        placeInRail(rail);
      } else if (fallbackAnchor?.parentNode) {
        fallbackAnchor.parentNode.insertBefore(host, fallbackAnchor.nextSibling);
      }
      versions.textContent = `当前版本 ${currentStatus.runningVersion || "未知"} · 已安装版本 ${currentStatus.installedVersion || "未知"}`;
    };
    return {
      update(status) {
        currentStatus = status?.available === true ? status : null;
        nativeUpdatePresent = currentStatus ? findNativeUpdate() : false;
        render();
      },
      destroy() { dispose?.(); host?.remove(); host = null; currentStatus = null; },
    };
  }

  function createStudioAppearance({ anchor, before = null, inMenubar = false, getState, getWallpaper, onAction, onPreview, onWorkspace, onCovers, onHint, subscribe }) {
    if (!anchor || typeof anchor.appendChild !== "function" || !anchor.ownerDocument) {
      throw new TypeError("A host-provided anchor element is required");
    }
    if (typeof getState !== "function" || typeof onAction !== "function") {
      throw new TypeError("getState and onAction callbacks are required");
    }
    if (mounted.has(anchor)) return mounted.get(anchor);

    const document = anchor.ownerDocument;
    const host = document.createElement("span");
    host.setAttribute("data-codex-skin-studio", "appearance");
    host.lang = "zh-CN";
    if (inMenubar) host.setAttribute("data-studio-menubar", "");
    const root = host.attachShadow({ mode: "open" });
    const updateNotice = createStudioCodexUpdateNotice(document, anchor);
    const viewport = document.defaultView?.visualViewport;
    const style = document.createElement("style");
    style.textContent = `
      :host {
        --studio-scale: 1;
        display: inline-flex; position: relative; align-self: center; flex: none;
        pointer-events: auto; -webkit-app-region: no-drag; font: inherit; color: inherit;
      }
      :host([data-studio-scale="85"]) { --studio-scale: .85; }
      :host([data-studio-scale="115"]) { --studio-scale: 1.15; }
      :host([data-studio-scale="130"]) { --studio-scale: 1.3; }
      :host([data-studio-scale="150"]) { --studio-scale: 1.5; }
      *, ::before, ::after { box-sizing: border-box; }
      [hidden] { display: none !important; }
      button, select, input { font: inherit; color: inherit; margin: 0; min-width: 0; }
      button, select, summary, input:is([type=range], [type=checkbox]) { cursor: pointer; }
      button { appearance: none; border: 0; background: none; padding: 0; }
      button > *, svg { pointer-events: none; }
      svg { display: inline-block; flex: none; width: 1.36em; height: 1.36em; vertical-align: middle; }
      :disabled, .setting:has(:disabled) { opacity: .48; cursor: default; }
      .setting :disabled { opacity: 1; }
      .trigger {
        display: inline-flex; gap: .42em; align-items: center; padding: .36em .65em;
        white-space: nowrap; border-radius: .5em; transition: background-color .12s;
      }
      .trigger::before {
        content: ""; display: inline-block; width: .88em; height: .88em; border-radius: 50%;
        border: 1.3px solid currentColor; background: linear-gradient(110deg, currentColor 50%, transparent 51%);
      }
      :host([data-studio-menubar]) .trigger {
        border: 1px solid transparent; border-radius: .5rem; padding: .25rem .56rem; font-size: .875rem;
        font-weight: 400; line-height: 1; color: var(--color-text-tertiary, currentColor);
      }
      .trigger:hover, .trigger[aria-expanded="true"] { background: color-mix(in srgb, currentColor 10%, transparent); }
      :is(.trigger,.item):active:not(:disabled) { opacity: .7; }
      .surface, :host > .wallpaper-loading {
        --paper: #fff; --canvas: #f3f5fa; --ink: #1a2235; --tone: #4054c9;
        --muted: #59657d; --line: #3c4b7224; --lift: #fff; --heart: #c73456;
        --accent: color-mix(in srgb, var(--tone) 86%, var(--ds-wallpaper-accent, var(--tone)));
        --wash: color-mix(in srgb, var(--accent) 12%, transparent);
        --hover: color-mix(in srgb, var(--ink) 7%, transparent);
        --field: color-mix(in srgb, var(--ink) 5%, transparent);
        --outline: color-mix(in srgb, var(--accent) 70%, transparent);
        --curve: cubic-bezier(.2,.75,.22,1);
        color-scheme: light; color: var(--ink); accent-color: var(--accent);
        font: 435 calc(.8125rem * var(--studio-scale))/1.5 "Segoe UI Variable Text", "Segoe UI", "Noto Sans SC", "MiSans", "Microsoft YaHei UI", sans-serif;
        font-synthesis: none; text-rendering: auto; -webkit-font-smoothing: auto;
        font-variant-numeric: tabular-nums; text-align: start; letter-spacing: normal; text-transform: none;
      }
      .surface {
        position: absolute; z-index: 2147483000; top: 100%; left: 0; width: 19em;
        padding: .46em; border: 1px solid var(--line); border-radius: 1.08em;
        background: var(--paper); box-shadow: 0 1em 3em #0a102126, 0 .15em .5em #0a102113;
        overflow: auto; overscroll-behavior: contain; scrollbar-width: thin;
        scrollbar-color: color-mix(in srgb, var(--muted) 38%, transparent) transparent;
      }
      :host([data-studio-scheme=dark]) :is(.surface, .wallpaper-loading) {
        --paper: #242424; --canvas: #171922; --ink: #f0f2fb; --muted: #b4bcd1; --line: #b2bde929;
        --lift: #252834; --tone: #acb7ff; --heart: #ff829b; color-scheme: dark;
      }
      @media (prefers-color-scheme: dark) {
        :host(:not([data-studio-scheme])) :is(.surface, .wallpaper-loading) {
          --paper: #242424; --canvas: #171922; --ink: #f0f2fb; --muted: #b4bcd1; --line: #b2bde929;
          --lift: #252834; --tone: #acb7ff; --heart: #ff829b; color-scheme: dark;
        }
      }
      .surface:popover-open { position: fixed; inset: auto; margin: 0; }
      .surface:popover-open:not([data-studio-docked]) { animation: open-popup .13s var(--curve); }
      :host([data-studio-workspace-glass=on]) .surface[data-wallpaper]:not([data-studio-docked]) {
        background: linear-gradient(148deg, color-mix(in srgb, var(--lift) 95%, var(--ds-wallpaper-accent, var(--tone))), var(--lift) 90%);
      }
      .surface .item {
        position: relative; display: inline-flex; align-items: center; justify-content: center; gap: .5em;
        min-height: 2.6em; padding: .42em .8em; border-radius: .66em;
        background: var(--field); transition: background-color .13s, color .13s, scale .13s var(--curve);
      }
      .surface:not(.settings) {
        width: 16.75em; padding: .38em; border-radius: 1em; font-weight: 400;
        box-shadow: inset 0 1px 0 #ffffff12, 0 .18em .42em #060c1810, 0 .85em 2.5em #060c1826;
      }
      :host([data-studio-workspace-glass=on]) .surface[data-wallpaper]:not(.settings) {
        background: linear-gradient(155deg, color-mix(in srgb, var(--accent) 8%, transparent), transparent 60%),
          color-mix(in srgb, var(--lift) 87%, transparent);
        backdrop-filter: blur(18px) saturate(1.22);
        border-color: color-mix(in srgb, var(--ink) 13%, transparent);
      }
      @media (prefers-reduced-transparency: reduce), (forced-colors: active) {
        :host([data-studio-workspace-glass=on]) .surface[data-wallpaper]:not(.settings) {
          background: var(--paper); backdrop-filter: none;
        }
      }
      .surface:not(.settings) .item {
        display: flex; width: 100%; min-height: max(28px, 2.52em); justify-content: start;
        text-align: start; gap: .68em; padding: .32em .76em; border-radius: .64em; background: transparent;
      }
      .surface:not(.settings) .item > svg {
        width: 1.3em; height: 1.3em; margin-inline: .25em;
        color: color-mix(in srgb, var(--ink) 45%, var(--muted));
      }
      .surface:not(.settings) .item:is([data-nav],[data-icon=studio]) { min-height: 2.72em; }
      .surface:not(.settings) .item:is([data-nav],[data-icon=studio]) > svg {
        width: 1.8em; height: 1.8em; margin: 0; padding: .25em; border-radius: .55em;
        background: var(--wash); color: var(--accent);
      }
      .surface:not(.settings) .separator { margin: .3em .76em; }
      .surface:not(.settings) .item[data-nav]::after {
        content: ""; flex: none; width: .48em; height: .48em; border: solid var(--muted);
        border-width: 1.4px 1.4px 0 0; rotate: 45deg; margin-inline: auto .24em;
      }
      .surface:not(.settings) .item[data-icon=studio]::after {
        content: ""; flex: none; width: .96em; height: .96em; margin-inline-start: auto;
        background: var(--muted);
        clip-path: polygon(22% 13%, 87% 13%, 87% 78%, 76% 78%, 76% 32%, 20% 88%, 12% 80%, 68% 24%, 22% 24%);
      }
      .surface:not(.settings) .item[data-icon=focus]::after {
        content: ""; flex: none; margin-inline-start: auto; width: 2em; height: 1.14em; border-radius: 2em;
        background: radial-gradient(circle, white 66%, transparent 72%) .15em center / .84em .84em no-repeat,
          color-mix(in srgb, var(--muted) 55%, transparent);
        box-shadow: inset 0 0 0 1px var(--line); transition: background-position .16s var(--curve), background-color .14s;
      }
      .surface:not(.settings) .item[data-icon=focus][aria-pressed=true]::after {
        background-position: calc(100% - .15em) center; background-color: var(--tone);
      }
      .surface:not(.settings) .item:not(:disabled):is(:hover,:focus-visible) {
        color: var(--ink); background: var(--wash); outline-offset: -2px;
      }
      .surface .item:not(:disabled):is(:hover,:focus-visible), .surface:not(.settings) .item:hover svg {
        background-color: var(--wash); color: var(--accent);
      }
      .surface:not(.settings) .item:hover svg { background-color: transparent; }
      .surface .item:active:not(:disabled) { scale: .97; transition-duration: 0s; }
      .surface .item[data-glyph] {
        min-height: 0; flex: none; width: 2.6em; height: 2.6em; padding: 0; gap: 0;
        background: transparent; color: var(--muted);
      }
      .item[data-glyph] > span, .sr-only {
        position: absolute; width: 1px; height: 1px; padding: 0; margin: -1px; overflow: hidden;
        clip-path: inset(50%); white-space: nowrap; border: 0;
      }
      .separator { margin: .42em .72em; border: 0; border-top: 1px solid var(--line); }
      .status { margin: .45em .9em; font-size: .97em; color: var(--heart); overflow-wrap: anywhere; }
      .status:empty { display: none; }
      .settings:not([data-studio-docked]) { width: 29.5em; padding: .72em; }
      .settings:not([data-studio-docked]) > .heading {
        display: flex; align-items: center; gap: .55em; min-height: 2.6em; margin: 0 .5em .45em;
        padding-inline-end: 4.5em; border-bottom: 1px solid var(--line);
      }
      .settings:not([data-studio-docked]) > .back { position: absolute; top: .62em; right: .9em; background: transparent; color: var(--muted); }
      .heading { font-size: 1.2em; font-weight: 600; color: var(--ink); outline: none; }
      .heading > svg, h3 > svg { color: var(--accent); width: 1.24em; height: 1.24em; }
      details { margin: .4em 0; border-top: 1px solid var(--line); }
      details > summary { padding: .68em; border-radius: .5em; color: var(--muted); }
      details > summary:hover { background: var(--hover); color: var(--ink); }
      .setting {
        display: grid; grid-template-columns: minmax(0,1fr) minmax(0,auto); align-items: center;
        gap: .12em .7em; padding: .36em .62em; min-width: 0; border-radius: .6em; cursor: default;
      }
      .setting:focus-within { background: var(--field); }
      .setting-caption { display: inline-flex; gap: .3em; min-width: 0; align-items: center; }
      .setting-caption label { min-width: 0; overflow-wrap: anywhere; }
      .setting.look-color { container: picker / inline-size; display: flex; align-items: center; gap: .5em .55em; flex-wrap: wrap; }
      .look-color > span:first-child { margin-inline-end: auto; }
      .look-color [aria-disabled=true] { opacity: .5; cursor: default; }
      .look-color .hex-edit .item { margin: 0; min-height: 0; }
      .look-color .hex-edit .item:last-child { width: 2.1em; padding: .2em; }
      @container picker (max-width: 29em) {
        .look-swatches { order: 1; flex-basis: 100%; justify-content: space-evenly; }
      }
      @container picker (max-width: 17em) {
        .look-color > span:first-child { font-size: .9em; }
        .look-color .sample { min-width: 0; padding-inline: .4em; }
      }
      .look-swatches { display: flex; gap: .14em; flex-wrap: wrap; }
      .look-swatch { position: relative; width: 2em; height: 2.2em; border-radius: .5em; }
      .look-swatch::before { content: ""; position: absolute; inset: .34em .24em; border-radius: 50%;
        background: var(--chip); box-shadow: inset 0 0 0 1px #80808038;
        transition: transform .12s var(--curve); }
      .look-swatch:hover::before { transform: scale(1.11); }
      .look-swatch:active::before { transform: scale(.93); }
      .look-swatch[aria-pressed=true]::before { outline: 1.5px solid var(--ink); outline-offset: 1px; }
      .look-swatch[aria-pressed=true]::after { content: ""; position: absolute;
        left: 41%; top: 30%; width: .29em; height: .58em; transform: rotate(45deg);
        border: solid var(--tick); border-width: 0 2px 2px 0; }
      .look-color .hex-edit {
        order: 2; flex: 0 0 100%; display: grid; min-width: 0; align-items: center; gap: .55em .38em;
        grid-template-columns: minmax(0, 1fr) auto auto auto;
        padding: .54em; background: var(--field); border-radius: .8em;
      }
      .pick-stage { position: relative; justify-self: center; grid-column: 1 / -1;
        width: min(100%, calc(min(19em, 32vh) * var(--art-ratio))); }
      .pick-frame { display: block; width: 100%; height: auto; border-radius: .55em; cursor: crosshair;
        touch-action: none; background: #10131a; }
      .pick-frame:focus-visible { outline: 2px solid var(--accent); outline-offset: 2px; }
      .pick-frame:focus:not(:focus-visible) { outline: none; }
      .pick-probe, .pick-lens { position: absolute; pointer-events: none; inset: 0 auto auto 0; }
      .pick-probe { width: 12px; height: 12px; margin: -6px; border: 1.5px solid #fff; border-radius: 50%;
        box-shadow: 0 0 0 1px #000b, inset 0 0 0 1px #000a; }
      .pick-lens { display: flex; align-items: center; border-radius: 30px; height: 50px;
        width: 136px; padding: 4px; gap: 7px; background: #161a24f2; color: #fff;
        border: 1px solid #ffffff70; box-shadow: 0 3px 12px #0002; font: 13px/1 Consolas, monospace; }
      .pick-lens canvas { width: 40px; height: 40px; border-radius: 50%; image-rendering: pixelated;
        outline: 1px solid #ffffff70; background: #161a24; }
      .pick-lens::after { content:""; position: absolute; width: 5px; height: 5px; left: 21.5px; top: 21.5px;
        border: 1px solid #fff; box-shadow: 0 0 0 1px #000c; }
      .pick-lens[data-small] { width: 90px; height: 28px; justify-content: center; }
      .pick-lens[data-small] canvas, .pick-lens[data-small]::after { display: none; }
      .pick-code { display: flex; gap: 6px; align-items: center; }
      .pick-code::before, .sample[data-color]::before { content: ""; flex: none; width: .96em; height: .96em;
        border-radius: 50%; background: var(--sample); box-shadow: inset 0 0 0 1px #8887; }
      .pick-hint { color: var(--muted); font-size: .88em; line-height: 1.35; overflow-wrap: anywhere; }
      .look-color .hex-edit input { width: 7.4em; text-align: center; font-size: .93em; }
      @container picker (max-width: 26em) {
        .pick-hint { grid-column: 1 / -1; text-align: center; }
        .look-color .hex-edit { grid-template-columns: minmax(0,1fr) auto auto; }
        .look-color .hex-edit input { width: 100%; min-width: 0; }
      }
      .look-color .hex-edit input[aria-invalid=true] { border-color: var(--error, #d44); }
      .look-color .hex-edit button { color: var(--accent); padding: .4em; border-radius: .45em; }
      .look-color .hex-edit button:hover { background: var(--wash); }
      .look-color .sample { display: inline-flex; align-items: center; gap: .4em; border-radius: .5em;
        padding: .5em .55em; min-width: min(7.2em, 35cqi); justify-content: center;
        font-size: .92em; white-space: nowrap; font-variant-numeric: tabular-nums;
        color: var(--accent); background: var(--wash); transition: background-color .12s; }
      .look-color .sample:hover, .look-color .sample[aria-expanded=true] { background: var(--hover); }
      .look-color .sample svg { width: 1.25em; height: 1.25em; }
      .surface .look-color .item { padding: .35em .55em;
        background: var(--field); color: var(--accent); font-size: .9em; white-space: nowrap; }
      .look-color[hidden] { display: none; }
      .surface .setting .item[data-reset] {
        flex: none; width: 1.8em; height: 1.8em; border-radius: .45em; color: var(--muted);
        opacity: .62; transition: opacity .12s, background-color .12s, color .12s;
      }
      .setting .item[data-reset] svg { width: 1.12em; height: 1.12em; }
      .surface .setting .item[data-modified], .surface .setting:is(:hover,:focus-within) .item[data-reset] {
        color: var(--accent); opacity: 1;
      }
      .surface .item[data-reset-group] {
        padding: .16em .55em; min-height: 2em; color: var(--muted); font-weight: 460;
        font-size: .87em; margin-inline-start: auto; gap: .34em; background: transparent; white-space: nowrap;
      }
      .surface .item[data-reset-group] svg { width: 1.15em; height: 1.15em; color: inherit; }
      .surface .item[data-reset-group]:not(:disabled):hover { background: var(--wash); }
      .glass-editor { min-width: 0; }
      .glass-head { display: flex; align-items: center; min-height: 2.25em; gap: .55em; margin: 0 .35em .55em; }
      .glass-head strong { display: flex; align-items: center; gap: .52em; font-size: 1.05em; font-weight: 570; }
      .glass-head strong svg { color: var(--accent); width: 1.25em; height: 1.25em; }
      .glass-state { font-size: .87em; color: var(--muted); }
      .glass-diagram {
        display: grid; grid-template-columns: 24% 1fr 1fr 1fr;
        grid-template-areas: "menu menu menu menu" "sidebar titlebar titlebar titlebar"
          "sidebar . user user" "sidebar assistant assistant ." "sidebar composer composer composer";
        gap: .35em; min-width: 0; margin: 0 .32em .62em; padding: .42em;
        background: linear-gradient(145deg, var(--wash), var(--field));
        border: 1px solid var(--line); border-radius: .94em;
      }
      .surface .glass-diagram .item {
        background-color: color-mix(in srgb,var(--lift) 74%,transparent);
        color: var(--muted); padding: .16em .35em; min-width: 0; min-height: 2.05em;
        font-size: .9em; font-weight: 490; border-radius: .45em; overflow-wrap: anywhere;
      }
      .surface .glass-diagram .item:is([data-region=user],[data-region=assistant]) { border-radius: .9em; }
      .surface .glass-diagram .item[data-region=composer] { min-height: 2.38em; border-radius: .86em; }
      .surface .glass-diagram .item[data-region=sidebar] { min-height: 100%; }
      .surface .glass-diagram .item[data-region=sidebar]::before,
      .surface .glass-diagram .item[data-region=sidebar]::after {
        content: ""; position: absolute; width: 62%; height: 2px; background: currentColor;
        border-radius: 1em; opacity: .23; left: 19%; top: 16%; box-shadow: 0 .44em, 0 .88em;
      }
      .surface .glass-diagram .item[data-region=sidebar]::after { top: auto; bottom: 26%; }
      .surface .glass-diagram .item[data-region=menu]::before {
        content: ""; position: absolute; left: .85em; width: .34em; height: .34em; border-radius: 50%;
        opacity: .62; background: currentColor; box-shadow: .56em 0, 1.12em 0;
      }
      .surface .glass-diagram .item[aria-checked=true], .surface .glass-diagram .item[aria-checked=true]:hover {
        color: var(--on-accent, var(--paper)); background: var(--accent); font-weight: 590;
      }
      @media (forced-colors: none) and (prefers-reduced-transparency: no-preference) {
        .surface .glass-diagram .item[aria-checked=true],
        .surface .glass-diagram .item[aria-checked=true]:hover {
          box-shadow: inset 0 1.5px 0 rgb(255 255 255 / calc(.68 * var(--ds-map-lustre, 0))),
            inset 0 -1.5px 0 rgb(255 255 255 / calc(.31 * var(--ds-map-lustre, 0)));
          background-image: linear-gradient(135deg, rgb(255 255 255 / calc(.23 * var(--ds-map-lustre, 0))),
            transparent 31% 74%, rgb(255 255 255 / calc(.12 * var(--ds-map-lustre, 0))));
        }
      }
      .surface .glass-diagram .item[data-custom]::after {
        content: ""; position: absolute; right: .47em; top: .46em; width: .34em; height: .34em;
        box-shadow: none; left: auto; opacity: .84; background: currentColor; border-radius: 50%;
      }
      .glass-controls { min-width: 0; }
      .glass-controls .setting { min-height: 2.85em; }
      .glass-breathing, .glass-fade { margin-top: .65em; padding-top: .4em; border-top: 1px solid var(--line); }
      .glass-chrome { margin-bottom: .55em; }
      .glass-editor .setting-caption:has(small) { flex-wrap: wrap; gap: .15em .7em; }
      .glass-editor .setting-caption small { color: var(--muted); font-size: .87em; }
      .studio-controls-group.glass-editor { grid-column: 1 / -1; }
      .surface:not([data-studio-docked]) .glass-editor { margin-block: .62em; }
      @container workspace (min-width: 28em) {
        .glass-body { display: grid; grid-template-columns: minmax(min(15.8em, 46%), .91fr) minmax(0, 1.25fr); align-items: center; gap: .85em; }
        .glass-diagram { margin: 0; }
        .studio-controls-group.glass-editor .setting:has([type=range]) {
          display: grid; grid-template-columns: 1fr auto; gap: 0 .3em; min-height: 0; padding-block: .15em;
        }
        .studio-controls-group.glass-editor .setting input[type=range] { grid-column: 1 / -1; grid-row: 2; }
        .studio-controls-group.glass-editor .setting .value { grid-column: 2; }
      }
      select, .surface input:is([type=text]:not([inputmode]),[type=number],[type=search]) {
        min-height: 2.6em; border: 1px solid transparent; background-color: var(--field);
        border-radius: .65em; padding: .35em .68em; max-width: 100%; transition: border-color .12s, background-color .12s;
      }
      select {
        appearance: none; padding-inline-end: 2.1em; text-overflow: ellipsis;
        background-image: linear-gradient(45deg, transparent 40%, var(--muted) 42% 61%, transparent 63%),
          linear-gradient(135deg, transparent 40%, var(--muted) 42% 61%, transparent 63%);
        background-size: .42em .48em; background-repeat: no-repeat;
        background-position: right 1.03em center, right .68em center;
      }
      option { color: var(--ink); background: var(--lift); }
      select:not(:disabled):hover, .surface input:is([type=text]:not([inputmode]),[type=number],[type=search]):hover {
        border-color: var(--line); background-color: var(--hover);
      }
      .setting select { min-width: min(9.4em, 100%); justify-self: end; }
      .setting select:is([data-setting=scene-performance], [data-setting=scene-fps], [data-setting=scene-resolution]) {
        width: 8.2em; min-width: 0;
      }
      .surface :is(select,input[type=text]:not([inputmode]),input[type=number],input[type=search]):focus {
        border-color: var(--outline); background-color: var(--lift); box-shadow: 0 0 0 2px var(--wash); outline: none;
      }
      .value {
        display: inline-flex; align-items: center; justify-content: flex-end; gap: .13em; color: color-mix(in srgb, var(--ink) 74%, var(--muted));
        font-weight: 470; font-variant-numeric: tabular-nums;
        border-radius: .4em; background: var(--field); min-height: 1.85em; padding-inline: .5em;
      }
      .value input { background: none; border: 0; outline: 0; width: 4.4ch; padding: 0; text-align: right; color: inherit; }
      .value:is(:hover,:focus-within) { color: var(--accent); background: var(--wash); }
      .value:focus-within { box-shadow: 0 0 0 1px var(--outline); }
      .setting input[type=range] {
        --level: 0%; display: block; width: 100%; min-width: 0; height: 1.52em; padding: 0;
        grid-column: 1 / -1; appearance: none; background: transparent;
      }
      .setting input[type=range]::-webkit-slider-runnable-track {
        height: .32em; border-radius: 2em;
        background: linear-gradient(to right, var(--accent) var(--level), var(--line) var(--level));
      }
      .setting input[type=range]::-webkit-slider-thumb {
        appearance: none; width: 1.06em; height: 1.06em; margin-top: -.37em;
        background-color: var(--accent); border: .13em solid var(--lift); border-radius: 50%;
        box-shadow: 0 .06em .26em #070d2a55; transition: box-shadow .12s, scale .12s var(--curve);
      }
      .setting input[type=range]:hover::-webkit-slider-thumb { box-shadow: 0 0 0 .34em var(--wash); scale: 1.13; }
      .setting input[type=range]:active::-webkit-slider-thumb { scale: 1.04; box-shadow: 0 0 0 .44em var(--wash); }
      .surface :is([role=switch],input[type=checkbox]) {
        flex: none; width: 2.65em; height: 1.53em; padding: .21em; border: none; border-radius: 2em;
        appearance: none; background-color: color-mix(in srgb, var(--muted) 32%, transparent);
        transition: background-color .16s;
      }
      .surface :is([role=switch],input[type=checkbox])::before {
        content: ""; display: block; width: 1.11em; height: 1.11em; border-radius: 50%;
        background: #fff; box-shadow: 0 1px 3px #0002; transition: translate .16s var(--curve), scale .13s;
      }
      .surface :is([role=switch],input[type=checkbox]):is([aria-checked=true],:checked) { background-color: var(--accent); }
      .surface :is([role=switch],input[type=checkbox]):is([aria-checked=true],:checked)::before { translate: 1.12em; background: var(--lift); }
      .surface :is([role=switch],input[type=checkbox]):hover:not(:disabled) { box-shadow: 0 0 0 .24em var(--wash); }
      .surface :is([role=switch],input[type=checkbox]):active::before { scale: .88; }
      .settings[data-studio-docked] {
        --reading: color-mix(in srgb, var(--lift) 82%, transparent);
        --panel-pad: clamp(9px, 1.18em, 23px);
        container: workspace / size; width: auto; max-width: none; padding: 0; border: 0;
        border-radius: 1em 0 0 1em; background: var(--canvas); box-shadow: none; overflow: hidden;
      }
      :host([data-studio-workspace-glass=on]) .settings[data-studio-docked] {
        --tint: color-mix(in srgb, var(--canvas) 93%, var(--ds-wallpaper-accent, var(--tone)));
        --reading: color-mix(in srgb, var(--lift) 67%, transparent);
        background: linear-gradient(155deg, color-mix(in srgb, var(--tint) 80%, transparent),
          color-mix(in srgb, var(--canvas) 88%, transparent) 58%);
        backdrop-filter: var(--ds-glass-filter, blur(clamp(6px, var(--ds-glass-blur, 12px), 18px)) saturate(1.15));
        box-shadow: inset 0 1px var(--ds-glass-highlight, #ffffff42);
      }
      .settings[data-floating] {
        border-radius: 1.08em; box-shadow: 0 1.2em 3.5em #0d122b30; outline: 1px solid var(--line);
      }
      /* One frosted pane. The player and parameter groups catch light without
         sampling the video again through more backdrop filters. */
      @media (forced-colors: none) and (prefers-reduced-transparency: no-preference) {
        :host([data-studio-workspace-glass=on]) .settings[data-studio-docked] {
          --energy: var(--live-gloss, calc(var(--ds-glass-gloss, .16) * 5));
          --hue: var(--ds-wallpaper-accent, var(--tone));
          --rim: color-mix(in srgb, var(--hue) 22%, white);
          --sheen: rgb(255 255 255 / calc(.4 * var(--energy)));
          --thin: rgb(255 255 255 / calc(.55 * var(--energy)));
          --shade: #1c305036;
          --ambient: color-mix(in srgb, var(--hue) calc(24% * var(--energy)), transparent);
          --reading: color-mix(in srgb, var(--lift) 65%, transparent);
          background:
            linear-gradient(152deg, var(--sheen), transparent 18%),
            radial-gradient(ellipse 85% 27% at 100% 4%, var(--ambient), transparent 95%),
            linear-gradient(150deg, color-mix(in srgb, var(--tint) 71%, transparent), color-mix(in srgb, var(--canvas) 88%, transparent) 60%);
          box-shadow: inset 1px 1px 3px var(--thin), 0 14px 42px -8px var(--shade);
        }
        :host([data-studio-scheme=dark][data-studio-workspace-glass=on]) .settings[data-studio-docked] {
          --sheen: rgb(220 236 255 / calc(.17 * var(--energy)));
          --thin: rgb(230 242 255 / calc(.16 * var(--energy)));
          --shade: #00081b66;
        }
        :host([data-studio-workspace-glass=on]) .settings[data-studio-docked]::after,
        :host([data-studio-workspace-glass=on]) .studio-bar::after {
          content: ""; position: absolute; inset: 0; z-index: 2; box-sizing: border-box;
          pointer-events: none; border-radius: inherit; padding: 1px; opacity: var(--energy);
          background: linear-gradient(136deg, white, #ffffff12 19%, transparent 65%, var(--rim) 106%);
          mask: linear-gradient(#000 0 0) content-box, linear-gradient(#000 0 0);
          mask-composite: exclude;
        }
        :host([data-studio-scheme=dark][data-studio-workspace-glass=on]) .studio-bar::after {
          opacity: calc(.68 * var(--energy));
        }
        :host([data-studio-workspace-glass=on]) .settings[data-studio-docked] :is(.studio-bar, .studio-controls-group) {
          --ds-reflective: workspace;
          --ds-lustre: calc(.5 * var(--energy));
          position: relative;
        }
        :host([data-studio-workspace-glass=on]) .settings[data-studio-docked] .studio-bar {
          --ds-lustre: calc(.75 * var(--energy));
        }
        :host([data-studio-workspace-glass=on]) .studio-bar {
          background-image:
            radial-gradient(ellipse 62% 101% at 16% -36%, var(--sheen), transparent),
            radial-gradient(ellipse 54% 111% at 100% 146%, var(--sheen), transparent),
            linear-gradient(109deg, var(--ambient), transparent 72%);
          box-shadow: inset 0 1px var(--sheen), inset 0 0 0 1px var(--thin),
            inset 0 -2px 5px rgb(27 38 67 / calc(.1 * var(--energy))), 0 7px 20px -13px var(--shade);
        }
        :host([data-studio-workspace-glass=on]) .studio-poster {
          box-shadow: 0 3px 12px -3px var(--shade);
        }
        :host([data-studio-workspace-glass=on]) .studio-bar .item[data-playback] {
          box-shadow: inset 0 1px 2px var(--thin), 0 4px 13px var(--ambient);
          background-image: linear-gradient(158deg, var(--sheen), transparent 63%, #0a16451f);
        }
        :host([data-studio-workspace-glass=on]) .studio-controls-group {
          box-shadow: inset 0 1px 1px var(--thin), inset 1px 0 0 var(--thin), 0 3px 11px -9px var(--shade);
          background-image: linear-gradient(124deg, rgb(255 255 255 / calc(.045 * var(--energy))), transparent 42%);
        }
      }
      @media (prefers-reduced-transparency: reduce), (forced-colors: active) {
        :host([data-studio-workspace-glass=on]) .settings[data-studio-docked] {
          --reading: var(--lift); background: var(--canvas);
          backdrop-filter: none !important; box-shadow: none;
        }
      }
      .dock-content {
        display: flex; flex-direction: column; height: 100%; max-width: 68em; gap: .67em; margin-inline: auto;
        padding: .85em var(--panel-pad) .9em; overflow: auto; overscroll-behavior: contain;
      }
      .dock-content > * { min-width: 0; }
      .dock-controls {
        min-height: 6em; flex: 1; margin-inline: -.3em; padding: .2em .3em; overscroll-behavior: contain;
        overflow: auto; scrollbar-width: thin; scroll-padding: .6em; scrollbar-gutter: stable;
      }
      .dock-heading, .dock-heading-actions, .studio-refresh-actions, .studio-tabs, .studio-bar, .studio-list-tools,
      .studio-filters, .studio-controls-group h3, .dock-heading .heading { display: flex; gap: .55em; align-items: center; }
      .dock-heading { flex: none; justify-content: space-between; flex-wrap: wrap; padding-left: .15em; }
      .dock-heading .heading { font-size: 1.22em; letter-spacing: .005em; }
      .dock-heading-actions { margin-inline-start: auto; min-width: 0; max-width: 100%; gap: .28em; }
      .dock-heading-actions .item { background: transparent; color: var(--muted); overflow-wrap: anywhere; }
      .dock-heading-actions .item:not(.dock-close) { padding: .4em .6em; }
      .dock-content .dock-heading .dock-close:is(:hover,:focus-visible) {
        background: #bc3042; color: #fff; transition-duration: 0s;
      }
      .studio-bar {
        position: relative; flex: none; flex-wrap: nowrap; padding: .78em .95em .78em .78em;
        border-radius: 1.08em; gap: .56em; background-color: var(--reading);
        background-image: linear-gradient(113deg, color-mix(in srgb, var(--ds-wallpaper-accent, var(--tone)) 12%, transparent), transparent 74%);
      }
      .studio-poster {
        display: flex; align-items: center; justify-content: center; flex: none;
        width: clamp(5.1em, 100cqi - 23.7em, 9em); aspect-ratio: 16 / 9; height: auto; margin-inline-end: .4em;
        background: var(--field); border-radius: .67em; overflow: hidden;
      }
      .studio-poster > svg { color: var(--muted); width: 1.9em; height: 1.9em; opacity: .72; }
      .studio-current-cover:not([hidden]) + svg { display: none; }
      .studio-current-cover {
        width: auto; height: auto; display: block; flex: none; object-fit: contain;
        max-width: 100%; max-height: 100%; border-radius: .5em;
      }
      .studio-current { flex: 1 1 6em; min-width: 0; position: relative; }
      .wallpaper-loading {
        display: inline-flex; align-items: center; justify-content: center; gap: .56em;
        white-space: nowrap; user-select: none; pointer-events: none;
        -webkit-app-region: no-drag; font-weight: 530; color: var(--accent);
        animation: loading-in .14s cubic-bezier(.22,.76,.26,1);
      }
      .wallpaper-loading svg {
        width: 1.28em; height: 1.28em; stroke-width: 2.6;
        animation: loading-turn .9s linear infinite;
      }
      .wallpaper-loading svg path:first-child { opacity: .2; }
      .wallpaper-loading span { overflow: hidden; text-overflow: ellipsis; }
      .studio-current:has(> .wallpaper-loading) small:not([data-error]) { visibility: hidden; }
      .studio-current > .wallpaper-loading {
        position: absolute; bottom: 0; left: 0; max-width: 100%; font-size: .94em; line-height: 1.5;
      }
      .studio-current:has(small[data-error]) > .wallpaper-loading { display: none; }
      .surface:not(.settings) .item:has(> .wallpaper-loading) { opacity: 1; }
      .surface:not(.settings) .item:has(> .wallpaper-loading) > :not(.wallpaper-loading) { visibility: hidden; }
      .surface:not(.settings) .item > .wallpaper-loading {
        position: absolute; inset: 0 .95em; justify-content: start; gap: .95em;
      }
      :host > .wallpaper-loading {
        position: fixed; inset: clamp(4em, 9vh, 7em) auto auto 50%; translate: -50% 0; margin: 0; z-index: 2147483001;
        width: max-content; max-width: 92vw; padding: .46em 1em .46em .8em;
        color: var(--accent); font-weight: 530;
        background: color-mix(in srgb, var(--accent) 9%, var(--lift));
        border: 1px solid color-mix(in srgb, var(--accent) 21%, var(--lift));
        border-radius: 99em; box-shadow: 0 .2em .85em #09133121;
      }
      @keyframes loading-turn { to { transform: rotate(1turn); } }
      @keyframes loading-in { from { opacity: 0; transform: translateY(-2px); } }
      .studio-current strong, .studio-current small {
        overflow: hidden; text-overflow: ellipsis; display: block; white-space: nowrap;
      }
      .studio-current strong { font-size: 1.14em; font-weight: 585; }
      .studio-current small { color: var(--muted); margin-top: .24em; font-size: .94em; }
      .studio-current small[data-error] { color: var(--heart); white-space: normal; overflow-wrap: anywhere; }
      .studio-current small[data-wait] { color: var(--accent); }
      .studio-refresh-actions { flex: none; gap: .3em; }
      .studio-bar .item[data-glyph] { border-radius: 50%; color: var(--ink); }
      .studio-bar .item[data-playback] { background: var(--accent); color: var(--lift); width: 3em; height: 3em; }
      .studio-bar .item[data-playback]:not(:disabled):is(:hover,:focus-visible) {
        background: color-mix(in srgb, var(--accent) 88%, var(--ink)); color: var(--lift);
        box-shadow: 0 0 0 .32em var(--wash);
      }
      .studio-bar .item[data-icon=heart][aria-pressed=true] { color: var(--heart); background: color-mix(in srgb, var(--heart) 13%, transparent); }
      [data-icon=heart][aria-pressed=true] svg, [data-playback] svg { fill: currentColor; }
      .studio-tabs { position: relative; flex: none; border-bottom: 1px solid var(--line); gap: .2em; }
      .studio-tabs .item {
        flex: 1; min-width: 0; min-height: 2.84em; padding-inline: .18em; gap: .42em; white-space: nowrap;
        background: none; border-radius: .55em .55em 0 0; color: var(--muted);
      }
      .studio-tabs .item[aria-selected=true] { color: var(--accent); font-weight: 600; }
      .studio-tabs::after {
        content: ""; position: absolute; bottom: -1px; left: 0; width: 25%; height: 2px; pointer-events: none;
        background: var(--accent); border-radius: 1em; translate: var(--tab-offset,0%);
        transition: translate .18s var(--curve);
      }
      .studio-tabs .item svg { width: 1.25em; height: 1.25em; }
      .studio-controls-group { border-radius: .98em; padding: .85em; background: var(--reading); margin: 0 0 .77em; }
      .studio-controls-group:last-child { margin-bottom: 0; }
      .studio-controls-group h3 {
        font-size: 1.05em; font-weight: 565; margin: 0 .32em .6em; min-width: 0; overflow-wrap: anywhere;
      }
      .studio-controls-group h3 > svg { height: 1.3em; width: 1.3em; }
      .studio-controls-group p { color: var(--muted); }
      #studio-scene-performance-hint { color: var(--muted); margin: .25em 0 0; font-size: .93em; line-height: 1.5; }
      .dock-content .setting { padding: .35em .36em; }
      .studio-list-tools { flex-wrap: wrap; margin: 0; gap: .56em; }
      .studio-list-tools > label {
        min-width: 0; max-width: 100%; display: inline-flex; align-items: center; gap: .6em;
        cursor: pointer; min-height: 2.6em; overflow-wrap: anywhere;
      }
      .studio-list-tools input[type=number] { text-align: center; padding: .3em; flex: 0 1 5em; }
      .studio-list-tools input[type=number]::-webkit-inner-spin-button { margin: 0; }
      .studio-list-tools > :is(button,select) { min-width: 0; max-width: 100%; overflow-wrap: anywhere; }
      .studio-list-tools select { flex: 1 1 8em; }
      .studio-list-tools button[type=submit], .studio-filters .item[aria-pressed=true] {
        background: var(--wash); color: var(--accent);
      }
      .studio-list-tools button[type=submit]:hover { background: var(--accent); color: var(--lift); }
      .studio-list-tools button[type=submit][data-dirty] { box-shadow: inset 0 0 0 1px var(--outline); }
      .studio-widgets[hidden] { display: none; }
      .studio-widgets h3 { display: flex; align-items: center; gap: .4em; }
      .studio-widgets h3 .item { margin-inline-start: auto; }
      .studio-widget-rows { display: flex; flex-wrap: wrap; gap: .35em 1em; }
      .studio-widget-rows label { display: inline-flex; align-items: center; gap: .5em; min-height: 2.4em; cursor: pointer; overflow-wrap: anywhere; }
      .studio-widget-rows input { accent-color: var(--accent); }
      .studio-widget-rows label:has(input:disabled) { opacity: .6; cursor: default; }
      .studio-rotation > .studio-list-tools { gap: .5em; }
      .studio-rotation .studio-list-tools > select[aria-label="播放列表"] { min-width: min(10em, 100%); flex: 1; }
      .studio-rotation form.studio-list-tools { margin-block-start: .65em; }
      .studio-rotation .studio-management { padding: .62em 0 0; border-top: 1px solid var(--line); margin-top: .66em; }
      .studio-management output { flex: 1 0 100%; font-size: .9em; color: inherit; }
      .studio-rotation .studio-management .item { color: var(--muted); background: transparent; }
      .studio-rotation form > select { flex: 1 1 7em; }
      .studio-gallery {
        display: flex; flex-direction: column; min-height: 13.5em; flex: 1; gap: .57em;
        overflow-y: auto; overscroll-behavior: contain; scrollbar-width: thin;
      }
      .studio-gallery > :not(.studio-viewport) { flex: none; min-width: 0; }
      /* The grid recycles its children. Keep the locator on the viewport so
         it stays put and the last tile can scroll clear of its hit target. */
      .studio-viewport {
        --locate-size: clamp(36px, 3em, 48px);
        --locate-gap: .6em;
        --locate-room: calc(var(--locate-size) + 2 * var(--locate-gap));
        position: relative; display: flex; flex: 1; min-height: 6em; min-width: 0;
      }
      .studio-viewport:has(> .item:disabled) { --locate-room: 0px; }
      .surface .studio-viewport > .item[data-icon=locate] {
        position: absolute; z-index: 3; right: calc(10px + var(--locate-gap)); bottom: var(--locate-gap);
        width: var(--locate-size); height: var(--locate-size); border-radius: 50%;
        background: color-mix(in srgb, var(--accent) 6%, var(--lift)); color: var(--accent);
        box-shadow: 0 2px 6px #080f2926, inset 0 0 0 1px color-mix(in srgb, var(--accent) 22%, var(--line));
      }
      .surface .studio-viewport > .item[data-icon=locate]:disabled { display: none; }
      .surface .studio-viewport > .item[data-icon=locate]:is(:hover,:focus-visible) {
        background: var(--accent); color: var(--lift);
      }
      .studio-viewport > .item svg { width: 55%; height: 55%; }
      .studio-gallery .studio-footer {
        display: flex; align-items: center; justify-content: space-between; flex-wrap: wrap; min-height: 2.45em; gap: .25em;
      }
      .studio-footer .studio-filters { min-width: 0; gap: .15em; }
      .studio-footer .studio-links select { flex: none; width: 7.65em; min-width: 0; min-height: 2.36em; font-size: .96em; margin: 0; }
      .studio-footer .item { min-height: 2.4em; padding-inline: .5em; font-size: .96em; }
      .studio-gallery .studio-list-tools > button[aria-expanded=true] { background: var(--wash); color: var(--accent); }
      .studio-gallery .studio-list-tools > button[aria-expanded] { padding-inline: .62em; }
      .studio-tile > .tile-hit { position: absolute; inset: 0; width: 100%; height: 100%; background: transparent; border-radius: inherit; }
      .studio-tile[data-located] .art { outline: 3px solid var(--accent); outline-offset: -3px; box-shadow: 0 0 0 4px var(--wash); }
      .studio-tile:focus-within .art { outline: 2px solid var(--accent); outline-offset: 0; }
      .studio-tile > .tile-hit:focus-visible { outline: none; }
      .studio-tile[data-unavailable] { opacity: .65; cursor: default; }
      .studio-tile[data-unavailable] img { filter: grayscale(.6); }
      .studio-tile .mark { pointer-events: none; }
      .studio-tile .save { z-index: 1; }
      .studio-tile .mark { z-index: 1; }
      .studio-current:has(small[data-error]) { min-width: min(9em, 100%); }
      .studio-refresh-actions { min-width: 0; max-width: 100%; flex-wrap: wrap; }
      .studio-rotation hr { margin-inline: 0; }
      .studio-list-tools > label:has(input[type=checkbox]) { gap: .48em; }
      .studio-gallery .studio-list-tools { margin-inline: .18em; }
      .studio-list-tools > button[aria-expanded] { margin-inline-start: auto; }
      .studio-gallery .studio-links button { overflow-wrap: anywhere; max-width: 100%; }
      .studio-gallery .studio-rotation:has(.studio-list-tools) { min-width: 0; }
      .studio-gallery .studio-grid:not([data-list]) .studio-tile .art { min-height: 1px; }
      .studio-gallery > .studio-rotation { background: none; margin: 0; padding: 0; }
      .studio-gallery [role=status] {
        margin: 0; font-size: .94em; color: var(--muted); padding-inline: .3em; overflow-wrap: anywhere;
      }
      .studio-filters { flex-wrap: wrap; gap: .44em; }
      .studio-filters .item { background: transparent; color: var(--muted); }
      .studio-filters .item[data-glyph] { width: 2.48em; height: 2.48em; }
      .studio-filters select { flex: 1 1 7em; min-width: min(7.5em, 100%); }
      .studio-filters input { flex: 1.5 1 11em; }
      .studio-filters .compact-tools { display: none; }
      .studio-filters .compact-tools:is([aria-expanded=true],[data-filtered]) { color: var(--accent); background: var(--wash); }
      .studio-filters .search-field { position: relative; display: flex; align-items: center; flex: 1 1 11em; min-width: 0; }
      .studio-filters .search-field svg { position: absolute; left: .65em; color: var(--muted); }
      .surface .studio-filters .search-field input[type=search] { width: 100%; padding-inline-start: 2.5em; background: var(--reading); }
      .surface input::placeholder { opacity: 1; color: var(--muted); }
      .studio-gallery .studio-draft { padding: .64em; background: var(--reading); border-radius: .87em; }
      .studio-draft input[type=text] { flex: 1 1 8em; }
      .studio-draft input[type=number] { width: 5em; }
      .studio-grid {
        --gap: .76em; --columns: 3; --pitch: 9.2em; --caption: 2.25em;
        position: relative; flex: 1; min-width: 0; display: grid; align-content: start;
        scroll-padding-bottom: var(--locate-room);
        grid-template-columns: repeat(var(--columns), minmax(0, 1fr)); grid-auto-rows: var(--pitch);
        grid-template-rows: var(--lead,3px) repeat(var(--rows,1), var(--pitch)) calc(var(--tail,3px) + var(--locate-room));
        gap: 0 var(--gap); padding-inline: .2em; overflow-x: hidden; overflow-y: auto;
        overscroll-behavior: contain; scrollbar-width: thin; scrollbar-gutter: stable;
        overflow-anchor: none; outline: none;
      }
      .studio-grid::before, .studio-grid::after { content: ""; grid-column: 1 / -1; }
      .studio-grid::before { order: -1; }
      .studio-grid::after { order: 9999; }
      .studio-tile {
        position: relative; width: 100%; height: var(--tile-height); align-self: start; display: grid;
        grid-template-columns: auto minmax(0,1fr); grid-template-rows: minmax(0,1fr) var(--caption);
        column-gap: .42em; align-items: center; text-align: start; border-radius: .72em;
        appearance: none; cursor: pointer; padding: 0; container-type: inline-size;
      }
      .studio-tile > .art {
        position: relative; width: 100%; height: 100%; display: grid; place-items: center;
        grid-column: 1 / -1; border-radius: .68em; background: var(--reading); overflow: hidden;
        box-shadow: inset 0 0 0 1px var(--line);
      }
      .studio-tile .art svg { color: var(--muted); width: 2em; height: 2em; }
      .studio-tile .art:has(img[src]) svg { visibility: hidden; }
      .studio-tile[data-no-cover] .art::before {
        content: "暂无封面"; position: absolute; inset-inline: 0; bottom: .56em;
        color: var(--muted); text-align: center; font-size: .9em;
      }
      .studio-grid[data-list] .studio-tile .art::before { display: none; }
      .studio-tile img {
        position: absolute; inset: 0; display: block; width: 100%; height: 100%; object-fit: contain;
        transition: opacity .11s ease-out;
      }
      .studio-tile img:not([src]) { visibility: hidden; }
      .studio-tile:not([data-unavailable]):active img { opacity: .7; transition-duration: 0s; }
      .studio-tile:not([data-unavailable]):is(:hover,:focus-within) .art { box-shadow: 0 0 0 1px var(--outline), 0 .3em .72em #0d122b20; }
      .studio-tile .art::after { content: ""; position: absolute; inset: 0; border: 1px solid var(--line); border-radius: inherit; }
      .studio-tile[data-selected] .art { outline: 2px solid var(--accent); outline-offset: 1px; }
      .studio-tile[data-selected] strong { color: var(--accent); font-weight: 600; }
      .studio-tile strong { display: block; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; font-weight: 435; }
      .studio-tile small { color: var(--muted); margin-left: .14em; }
      .studio-tile .mark, .studio-tile .save {
        position: absolute; top: .5em; display: inline-flex; align-items: center; justify-content: center;
        gap: .36em; background: #0e1226bc; color: white; border-radius: 1.5em;
      }
      .studio-tile .mark { left: .55em; padding: .25em .58em; font-size: .87em; }
      .studio-tile[data-current] .mark::before { content: ""; background: #6fe6b2; width: .66em; height: .66em; border-radius: 50%; }
      .studio-tile .save {
        opacity: 0; right: .55em; width: 2.16em; height: 2.16em; pointer-events: auto;
        transition: opacity .12s, scale .14s, background-color .14s;
      }
      .studio-tile .save svg { width: 1.38em; height: 1.38em; }
      .studio-tile .save:is(:hover,:focus-visible) { background: #0e1226e0; scale: 1.08; }
      .studio-tile:is(:hover,:focus-within) .save, .studio-tile .save[aria-pressed=true] { opacity: 1; }
      .studio-tile .save[aria-pressed=true] { color: #ff7893; }
      .studio-tile .save[aria-pressed=true] svg { fill: currentColor; }
      .studio-tile[data-pending] .art { outline: 2px solid var(--accent); }
      .studio-tile[data-pending] .mark { color: var(--lift); background: var(--accent); }
      .studio-grid[data-list] .studio-tile {
        display: grid; grid-template-columns: 6.4em 1.6em minmax(0,1fr) auto 3em; grid-template-rows: 100%;
        gap: .55em; color: inherit; padding-inline: .22em; background: var(--reading);
      }
      .studio-grid[data-list] .studio-tile:hover { background: var(--wash); }
      .studio-grid[data-list] .art { grid-column: 1; height: calc(100% - .4em); }
      .studio-grid[data-list] .save { opacity: 1; position: static; grid-column: 5; background: none; justify-self: center; color: var(--muted); }
      .studio-grid[data-list] .save[aria-pressed=true] { color: var(--heart); }
      .studio-grid[data-list] .mark { grid-column: 4; grid-row: 1; position: static; color: var(--accent); background: var(--wash); }
      .studio-grid[data-stack] .studio-tile { overflow: hidden; }
      .studio-grid[data-stack] .studio-tile:is(:hover,:focus-within) { z-index: 2; }
      .studio-grid[data-stack] .art { grid-row: 1 / -1; }
      .studio-grid[data-stack] .art::after { background: linear-gradient(#070e23d6, transparent 56%); }
      .studio-grid[data-stack] .studio-tile strong {
        position: absolute; top: .6em; left: .7em; right: 3.1em; color: white; text-shadow: 0 1px 4px #000a;
      }
      .studio-grid[data-stack] .studio-tile small { display: none; }
      .studio-grid[data-stack] .studio-tile .mark { top: 2.7em; }
      .studio-empty {
        display: flex; flex-direction: column; gap: .9em; align-items: center; justify-content: center;
        flex: 1; min-width: 0; margin: auto; padding: 1em 1em var(--locate-room); color: var(--muted); text-align: center;
      }
      .studio-viewport:has(> .studio-empty:not([hidden])) { flex-basis: auto; }
      .studio-empty svg { width: 2.6em; height: 2.6em; }
      .studio-empty .item { color: var(--accent); background: var(--wash); }
      @container workspace (min-width: 28em) {
        .dock-content .studio-controls-group:not(.studio-rotation) { padding: 1.04em 1em; }
        .studio-controls-group[data-columns] {
          display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); column-gap: 1.1em; row-gap: .3em;
        }
        .studio-controls-group[data-columns] h3, .studio-controls-group[data-columns] .setting:has(select,[role=switch]) {
          grid-column: 1 / -1;
        }
        .studio-controls-group[data-columns] .setting:has([data-setting=set-zoom]) { grid-column: 1 / -1; }
        .studio-controls-group[data-wide] .setting:has([type=range]) {
          grid-template-columns: 8.3em minmax(0,1fr) 5.9em; gap: 1em; min-height: 3.2em;
        }
        .studio-controls-group[data-wide] .setting input[type=range] { grid-column: 2; grid-row: 1; }
        .studio-controls-group[data-wide] .setting .value { grid-column: 3; justify-self: end; }
      }
      @container workspace (max-width: 32em) {
        .studio-bar { gap: .4em; padding-inline: .42em; }
        .studio-poster { margin-inline-end: .2em; }
        .surface .glass-diagram .item[data-region=sidebar] { padding-inline: .08em; }
      }
      @container workspace (width < 28em) {
        .dock-content { padding-inline: .84em; }
        .studio-bar { display: grid; grid-template-columns: auto minmax(0,1fr) auto auto; gap: .42em; padding: .65em; }
        .studio-current { grid-column: 2; }
        .studio-poster { grid-row: 1 / 3; width: 6.6em; }
        .studio-bar .item[data-playback] { grid-row: 1 / 3; grid-column: 3; }
        .studio-bar > .item[data-icon=next] { grid-column: 4; grid-row: 1 / 3; }
        .studio-bar .studio-refresh-actions { grid-column: 2; grid-row: 2; gap: .48em; }
        .studio-refresh-actions .item[data-glyph] { width: 2em; height: 1.9em; }
        .studio-current strong { font-size: 1em; }
        .studio-current small { margin-top: .15em; }
      }
      @container workspace (max-width: 30em) {
        .studio-tabs .item { gap: .28em; }
        .studio-rotation > .studio-list-tools:has([aria-label="播放列表"]) { display: grid; grid-template-columns: minmax(0,1fr) auto; }
        .studio-rotation > .studio-list-tools:has([aria-label="播放列表"]) > select { grid-column: 1 / -1; }
        .studio-rotation form > button[type=submit] { flex: 1 1 auto; }
        .studio-filters:has(.search-field) { display: grid; grid-template-columns: minmax(0,1fr) minmax(0,1fr) auto auto; }
        .studio-filters .search-field { grid-column: 1 / -1; }
        .studio-filters select { min-width: 0; }
        .studio-filters .item[data-glyph] { width: 2.25em; }
      }
      @container workspace (max-width: 26em) {
        .studio-tabs .item svg, .dock-heading-actions .item:not(.dock-close) > span { display: none; }
        .dock-heading-actions .item:not(.dock-close) > svg { display: inline-block; width: 1.5em; height: 1.5em; }
      }
      @container workspace (max-width: 22em) {
        .dock-content { padding: .5em; gap: .45em; }
        .dock-heading .heading { font-size: 1.13em; }
        .dock-heading .heading svg { display: none; }
        .dock-heading-actions .item:not(.dock-close) { font-size: .88em; }
        .studio-bar { grid-template-columns: repeat(4,minmax(0,1fr)); justify-items: center; gap: .35em; padding: .5em; }
        .studio-current { grid-column: 2 / -1; grid-row: 1; justify-self: stretch; }
        .studio-poster { grid-column: 1; grid-row: 1; width: 100%; margin: 0; }
        .studio-bar .item[data-playback] { grid-area: 2 / 1; width: 2.35em; height: 2.35em; }
        .studio-bar > .item[data-icon=next] { grid-area: 2 / 2; }
        .studio-bar .studio-refresh-actions { display: contents; }
        .studio-bar .studio-refresh-actions .item { grid-row: 2; }
        .studio-bar .item[data-glyph] { width: min(2.35em,100%); height: 2.35em; }
        .studio-controls-group { padding: .55em; }
        .studio-grid[data-list] .studio-tile { grid-template-columns: 4.1em minmax(0,1fr) auto 2.3em; }
        .studio-grid[data-list] .studio-tile small { display: none; }
        .studio-grid[data-list] .mark { grid-column: 3; }
        .studio-grid[data-list] .save { grid-column: 4; }
      }
      @container workspace (max-width: 16em) {
        .studio-tabs { gap: 0; }
        .studio-tabs .item { font-size: min(.86em, 6.7cqi); padding-inline: 0; }
        .studio-tabs .item:nth-child(3) { flex: 2; }
        .studio-tabs .item:last-child { flex: 1.5; }
        .studio-tabs .item[aria-selected=true] { background: var(--wash); box-shadow: inset 0 -2px var(--accent); }
        .studio-tabs::after { display: none; }
        .dock-heading-actions { flex-wrap: wrap; }
        .dock-heading-actions .item:not(.dock-close) { flex: 1; min-width: 0; }
        .studio-list-tools label { flex-wrap: wrap; }
        .setting select { min-width: 0; max-width: 7.3em; }
        .studio-filters:has(.search-field) { grid-template-columns: minmax(0,1fr) auto auto; }
        .studio-filters .search-field { grid-column: 1 / 2; grid-row: 1; }
        .studio-filters select { grid-row: 2; }
        .studio-filters select[aria-label="内容分级"] { grid-column: 2 / -1; }
        .studio-filters:has(.search-field) > button { grid-row: 1; }
      }
      /* On short windows the glass map, heading and three sliders should
         fit at once. Keep the original type and input hit areas. */
      @container workspace (max-height: 41em) {
        .dock-content .studio-controls-group.glass-editor { padding-block: .62em; }
        .glass-editor .glass-head { margin-block-end: .16em; }
        .glass-editor .glass-chrome { margin-block-end: .22em; }
        .glass-editor :is(.glass-breathing, .glass-fade) { margin-top: .28em; padding-top: .22em; }
        .glass-editor :is(.glass-breathing, .glass-fade, .glass-chrome) .setting { padding-block: .16em; }
      }
      @container workspace (max-height: 39em) {
        .dock-content { padding-block: .42em; gap: .36em; }
        .studio-bar { padding: .42em; }
        .studio-poster { max-width: calc(3.85em * 16 / 9); max-height: 3.85em; }
        .studio-tabs .item { min-height: 2.64em; }
        .studio-gallery { min-height: 11em; }
      }
      @container workspace (max-height: 24em) {
        .dock-content > .dock-controls { min-height: 10em; }
        .dock-content:has(.studio-gallery:not([hidden])) .studio-bar {
          display: flex; flex-wrap: nowrap; gap: .2em; padding: .32em;
        }
        .dock-content:has(.studio-gallery:not([hidden])) .studio-poster { display: none; }
        .dock-content:has(.studio-gallery:not([hidden])) .studio-current { padding-inline-start: .28em; }
        .dock-content:has(.studio-gallery:not([hidden])) .studio-bar .item[data-glyph] { width: 1.98em; height: 1.98em; }
      }
      @container workspace (max-width: 16em) and (max-height: 24em) {
        .dock-content:has(.studio-gallery:not([hidden])) .studio-bar {
          display: grid; grid-template-columns: repeat(4, minmax(0,1fr)); padding: .25em; gap: .15em;
        }
        .dock-content:has(.studio-gallery:not([hidden])) .studio-current { grid-column: 1 / -1; }
        .dock-content:has(.studio-gallery:not([hidden])) .studio-current small:not([data-error]) { display: none; }
        .dock-content:has(.studio-gallery:not([hidden])) .studio-current:has(> .wallpaper-loading) strong { visibility: hidden; }
        .dock-content:has(.studio-gallery:not([hidden])) .studio-bar .item[data-glyph] {
          width: min(100%, 1.98em); padding: 0; min-width: 0;
        }
      }
      @container workspace ((max-width: 24em) and (max-height: 38em)) or (max-height: 24em) {
        .studio-gallery { min-height: 10em; }
        .studio-gallery[data-tools], .studio-gallery:has(.studio-draft:not([hidden])) { min-height: 24em; }
        .studio-gallery:not([data-tools]) > :is(.studio-rotation,form[aria-label="收藏轮播"]),
        .studio-gallery:not([data-tools]) .studio-filters:has(.search-field) > select { display: none; }
        .studio-gallery .studio-filters:has(.search-field) {
          display: grid; grid-template-columns: minmax(0,1fr) repeat(3,auto); gap: .2em;
        }
        .studio-gallery .studio-filters .search-field { grid-column: 1; grid-row: 1; }
        .studio-gallery .studio-filters select { grid-row: 2; margin-top: .32em; }
        .studio-gallery .studio-filters select[aria-label="壁纸类型"] { grid-column: 1; }
        .studio-gallery .studio-filters select[aria-label="内容分级"] { grid-column: 2 / -1; }
        .studio-gallery .studio-filters .compact-tools { display: inline-flex; }
        .studio-gallery .studio-filters .item[data-glyph] { width: 2.1em; }
        .studio-gallery .studio-footer .item > span { display: none; }
        .studio-gallery .studio-footer .item { padding: .44em; }
        .studio-gallery .studio-footer { min-height: 2em; }
      }
      :is(button,input,select,summary,[role=button]):focus-visible {
        outline: 2px solid var(--accent, Highlight); outline-offset: 1px;
      }
      .surface .value input:focus-visible { outline: none; }
      .studio-tile:focus-visible { outline-offset: 0; }
      .status, [role=tabpanel]:not(.studio-gallery) { animation: show-content .15s var(--curve); }
      .item[data-feedback] svg, .save[data-feedback] svg { animation: saved .24s var(--curve); }
      @keyframes open-popup { from { opacity: .94; translate: 0 -.2em; } }
      @keyframes show-content { from { opacity: .66; translate: 0 .28em; } }
      @keyframes saved { 42% { scale: 1.26; } }
      @media (hover: none) { .studio-tile .save { opacity: 1; } }
      @media (prefers-reduced-motion: reduce) {
        *, *::before, *::after, .studio-tile img { animation: none !important; transition: none !important; }
        .studio-tile:hover img, .surface .item:active { scale: none !important; }
        .setting input[type=range]::-webkit-slider-thumb { transition: none !important; scale: none !important; }
      }
      @media (forced-colors: active) {
        .surface, .surface .item, .studio-tile, .surface [role=switch] { border: 1px solid ButtonText; }
        .surface select, .surface input[type=range], .surface input[type=checkbox] { appearance: auto; }
        .surface [role=switch]::before, .surface :is([role=switch],input[type=checkbox]):checked::before { background: ButtonText; }
        .dock-content .dock-heading .dock-close:is(:hover,:focus-visible), .studio-tabs [aria-selected=true] {
          background: Highlight; border-color: Highlight; color: HighlightText;
        }
        .studio-tile[data-selected] .art { outline-color: Highlight; }
      }
    `;
    root.appendChild(style);
    const trigger = document.createElement("button");
    trigger.type = "button";
    trigger.className = "trigger";
    trigger.textContent = "外观";
    if (inMenubar) trigger.setAttribute("role", "menuitem");
    trigger.setAttribute("aria-expanded", "false");
    trigger.setAttribute("aria-haspopup", "true");
    root.appendChild(trigger);
    const menu = document.createElement("div");
    menu.className = "surface";
    menu.hidden = true;
    menu.setAttribute("role", "group");
    menu.setAttribute("aria-label", "外观菜单");
    const topLayer = typeof menu.showPopover === "function";
    if (topLayer) menu.setAttribute("popover", "manual");
    root.appendChild(menu);
    const panel = document.createElement("div");
    panel.className = "surface settings";
    panel.hidden = true;
    panel.setAttribute("role", "group");
    panel.setAttribute("aria-labelledby", "studio-panel-heading");
    if (topLayer) panel.setAttribute("popover", "manual");
    root.appendChild(panel);

    const symbols = {
      tune: "M3 6h5m4 0h9M3 12h10m4 0h4M3 18h3m4 0h11M12 6a2 2 0 1 1-4 0 2 2 0 0 1 4 0m5 6a2 2 0 1 1-4 0 2 2 0 0 1 4 0m-7 6a2 2 0 1 1-4 0 2 2 0 0 1 4 0",
      photo: "M5 4h14q2 0 2 2v12q0 2-2 2H5q-2 0-2-2V6q0-2 2-2ZM3 16l5.5-5.5 5 5 2.5-2.5 5 5m-4.5-9a1.5 1.5 0 1 1-3 0 1.5 1.5 0 1 1 3 0",
      studio: "M4.5 4h15A1.5 1.5 0 0 1 21 5.5v13a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 18.5v-13A1.5 1.5 0 0 1 4.5 4ZM3 8h18m-12 0v12",
      pause: "M6.5 5h3v14h-3zm8 0h3v14h-3z",
      play: "M7 4.5 19 12 7 19.5Z",
      next: "M18.5 5v14M5.5 5.5 15 12l-9.5 6.5Z",
      focus: "M9 3H5a2 2 0 0 0-2 2v4m12-6h4a2 2 0 0 1 2 2v4M9 21H5a2 2 0 0 1-2-2v-4m12 6h4a2 2 0 0 0 2-2v-4m-5-3a4 4 0 1 1-8 0 4 4 0 1 1 8 0",
      reset: "M3.5 4.5v5h5M3.7 9.1a8.6 8.6 0 1 1 .9 7.2",
      back: "m10 5-7 7 7 7M3 12h18",
      close: "M6 6l12 12M18 6 6 18",
      clear: "M3 6h18M9 6V3h6v3M5.5 6l1 13q.1 2 2.1 2h6.8q2 0 2.1-2l1-13M10 10v7m4-7v7",
      refresh: "M4 10a8.2 8.2 0 0 1 14-4l2 2V3m0 5h-5M20 14a8.2 8.2 0 0 1-14 4l-2-2v5m0-5h5",
      heart: "M12 21 4.1 13.3C-2 7 6.1.2 11 5.2l1 1.1 1-1.1C18-.1 26 7 19.8 13.3Z",
      locate: "M12 18.5C10.6 17.4 5 12.5 5 8.8a7 7 0 0 1 14 0c0 3.7-5.6 8.6-7 9.7ZM14.35 8.8a2.35 2.35 0 1 1-4.7 0 2.35 2.35 0 1 1 4.7 0ZM7.5 21.5h9",
      search: "M18 10.5a7.5 7.5 0 1 1-15 0 7.5 7.5 0 1 1 15 0Zm-2.3 5.3L21 21",
      loading: "M12 3a9 9 0 0 1 8 13",
      cycle: "M18 2.5 21 6l-3 3M3 10V9q0-3 3-3h15M6 21.5 3 18l3-3m15-1v1q0 3-3 3H3",
      clock: "M12 6v6l4 2m5-2a9 9 0 1 1-18 0 9 9 0 1 1 18 0",
      plus: "M12 5v14M5 12h14",
      edit: "M14.5 5.5l4 4M5 15 16.8 3.2a1.6 1.6 0 0 1 2.3 0l1.7 1.7a1.6 1.6 0 0 1 0 2.3L9 19l-5 1zM13 20h8",
      list: "M4 5h1M9 5h11M4 12h1M9 12h11M4 19h1M9 19h11",
      stack: "m12 2 10 5-10 5L2 7zm-10 10 10 5 10-5M2 17l10 5 10-5",
      grid: "M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h7v7h-7z",
      info: "M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0ZM12 11v5.5M12 7.3v.25",
      external: "M13 4h7v7m0-7L10 14M9 5H5a1 1 0 0 0-1 1v13a1 1 0 0 0 1 1h13a1 1 0 0 0 1-1v-4",
      scene: "M5 3.5h14q2 0 2 2v10q0 2-2 2H5q-2 0-2-2v-10q0-2 2-2ZM7 13l3.4-3.6 2.5 2.4 4.2-4.3M12 17.5V21m-4.5 0h9",
      video: "M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0ZM10 8l6 4-6 4z",
      palette: "M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0Z",
      dropper: "m14 5 2.2-2.2a3.5 3.5 0 0 1 5 5L17 12m-7-5 7 7m-5.5-5.5L4 16l-.3 2.5L2.5 21.6 5.6 20.4 8 20l7.5-7.5M12 9l4-4",
      crop: "M6 3v13q0 2 2 2h13M3 6h13q2 0 2 2v13",
      sun: "M17 12a5 5 0 1 1-10 0 5 5 0 1 1 10 0ZM12 2v2m0 16v2M2 12h2m16 0h2M5 5l1.3 1.3m11.4 11.4L19 19M5 19l1.3-1.3M17.7 6.3 19 5",
    };
    function glyph(name) {
      const ns = "http://www.w3.org/2000/svg";
      const icon = document.createElementNS(ns, "svg");
      for (const [key, value] of Object.entries({ viewBox: "0 0 24 24", fill: "none", stroke: "currentColor",
        "stroke-width": "1.75", "stroke-linecap": "round", "stroke-linejoin": "round", "aria-hidden": "true",
        focusable: "false" })) icon.setAttribute(key, value);
      const path = document.createElementNS(ns, "path");
      path.setAttribute("d", symbols[name]);
      if (name === "loading") {
        const track = document.createElementNS(ns, "path");
        track.setAttribute("d", "M12 3a9 9 0 1 1 0 18 9 9 0 1 1 0-18");
        icon.appendChild(track);
      }
      if (name === "palette") {
        const half = document.createElementNS(ns, "path");
        half.setAttribute("d", "M12 3a9 9 0 1 0 0 18Z");
        half.setAttribute("fill", "currentColor");
        icon.appendChild(half);
      }
      icon.appendChild(path);
      return icon;
    }
    function decorate(item, text, icon, iconOnly = false) {
      if (iconOnly) {
        item.setAttribute("data-glyph", "");
        if (item.title !== text) item.title = text;
      }
      if (!document.createElementNS) { item.textContent = text; return item; }
      if (item.dataset.icon === icon && item.textContent === text) return item;
      const caption = document.createElement("span");
      caption.textContent = text;
      item.dataset.icon = icon;
      item.replaceChildren(glyph(icon), caption);
      return item;
    }
    function pulse(item) {
      if (!item || item.hasAttribute("data-feedback") || ownerWindow?.matchMedia?.("(prefers-reduced-motion: reduce)").matches) return;
      item.setAttribute("data-feedback", "");
      const done = () => {
        clearTimeout(timer);
        delete item.studioEndPulse;
        item.removeAttribute("data-feedback");
        item.removeEventListener("animationend", done);
        item.removeEventListener("animationcancel", done);
      };
      // An element removed before its first frame never gets animationend.
      const timer = setTimeout(done, 400);
      item.studioEndPulse = done;
      item.addEventListener("animationend", done);
      item.addEventListener("animationcancel", done);
    }

    function button(container, label, handler, icon, iconOnly = false) {
      const item = document.createElement("button");
      item.type = "button";
      item.className = "item";
      if (icon) decorate(item, label, icon, iconOnly);
      else item.textContent = label;
      item.addEventListener("click", handler);
      container.appendChild(item);
      return item;
    }

    function separator(container) {
      const line = document.createElement("hr");
      line.className = "separator";
      container.appendChild(line);
    }

    const openSettings = button(menu, "个性化设置", () => setView("panel"), "tune");
    openSettings.setAttribute("data-nav", "");
    if (onWorkspace) {
      const workspace = button(menu, "壁纸工作区", () => setView("workspace"), "photo");
      workspace.setAttribute("data-nav", "");
    }
    menu.addEventListener("keydown", event => {
      if (!["ArrowDown", "ArrowUp", "Home", "End"].includes(event.key)) return;
      const enabled = [...menu.querySelectorAll("button:not(:disabled)")];
      if (!enabled.length) return;
      event.preventDefault();
      event.stopPropagation();
      const index = enabled.indexOf(root.activeElement);
      const next = { ArrowDown: (index + 1) % enabled.length, ArrowUp: (index - 1 + enabled.length) % enabled.length,
        Home: 0, End: enabled.length - 1 }[event.key];
      enabled[next].focus();
    });
    // A cover request may still be returning when the workspace is reopened.
    let workspaceTail = Promise.resolve();
    let coverTail = Promise.resolve();
    let deferredError = "";
    const persistentActions = new Set(["favorite","auto","favorite-auto","playlist-playback","favorite-playback",
      "save","sync-lists","select","sort","widget"]);
    function reportDeferredError(error) {
      deferredError = error?.message || "部分修改未保存，请刷新工作区重试。";
      if (!menu.hidden) {
        menuWorkspaceStatus.textContent = deferredError;
        menuWorkspaceStatus.hidden = false;
      } else if (!panel.hidden) status.textContent = deferredError;
    }
    // The workspace command and the renderer handoff can finish in either order.
    // Keep one indicator across the two, including when the user closes the dock.
    const wallpaperActions = new Set(["apply", "next", "next-active", "favorite-next"]);
    let activity = null, transfer = null, requestLabel = "", expectedIdentity = null;
    let handoffLabel = "", settledIdentity = null;
    let revealTimer, hideTimer, handoffTimer, transferTimer, shownAt = 0;
    function positionActivity() {
      if (!activity) return;
      const slot = !menu.hidden ? menu.querySelector('.item[data-icon="next"]')
        : dockMode && !panel.hidden && panel.querySelector(".studio-current");
      if (slot) {
        if (activity.parentNode !== slot) {
          if (topLayer && activity.matches(":popover-open")) activity.hidePopover();
          activity.removeAttribute("popover");
          slot.appendChild(activity);
        }
      } else if (activity.parentNode !== root) {
        root.appendChild(activity);
        if (topLayer) {
          activity.setAttribute("popover", "manual");
          activity.showPopover();
        }
      }
    }
    function removeActivity() {
      if (revealTimer) clearTimeout(revealTimer);
      if (hideTimer) clearTimeout(hideTimer);
      revealTimer = hideTimer = null;
      activity?.remove();
      activity = null;
      document.removeEventListener("visibilitychange", syncActivity);
    }
    function syncActivity() {
      if (destroyed) return;
      if (!requestLabel && !transfer && !expectedIdentity) {
        if (!activity || document.hidden) return removeActivity();
        if (!hideTimer) hideTimer = setTimeout(removeActivity, Math.max(0, shownAt + 300 - performance.now()));
        return;
      }
      clearTimeout(hideTimer);
      hideTimer = null;
      document.addEventListener("visibilitychange", syncActivity);
      if (document.hidden) {
        clearTimeout(revealTimer);
        revealTimer = null;
        activity?.remove();
        activity = null;
        return;
      }
      if (!activity && !revealTimer) {
        revealTimer = setTimeout(() => {
          revealTimer = null;
          if (destroyed || document.hidden || !host.isConnected) return;
          activity = document.createElement("span");
          activity.className = "wallpaper-loading";
          activity.setAttribute("role", "status");
          activity.setAttribute("aria-live", "polite");
          activity.append(glyph("loading"), document.createElement("span"));
          shownAt = performance.now();
          syncActivity();
        }, 160);
      }
      if (activity) {
        const label = requestLabel || handoffLabel || "正在切换壁纸";
        if (activity.lastChild.textContent !== label) activity.lastChild.textContent = label;
        positionActivity();
      }
    }
    function endHandoff() {
      if (handoffTimer) clearTimeout(handoffTimer);
      handoffTimer = expectedIdentity = null;
      handoffLabel = "";
    }
    function wallpaperTransfer(token, identity, starting) {
      if (destroyed) return;
      if (starting) {
        clearTimeout(transferTimer);
        transfer = token;
        // A watcher may exit mid-transfer. Never leave a spinning badge behind.
        transferTimer = setTimeout(() => wallpaperTransfer(token, identity, false), 45000);
      } else {
        if (transfer !== token) return;
        clearTimeout(transferTimer);
        transfer = null;
        if (requestLabel) settledIdentity = identity;
      }
      if (!starting && expectedIdentity === identity) endHandoff();
      syncActivity();
    }
    async function changeWallpaper(request) {
      endHandoff();
      settledIdentity = null;
      requestLabel = request.operation === "apply" ? "正在应用壁纸" : "正在切换壁纸";
      syncActivity();
      try {
        const result = await onWorkspace(request);
        const identity = result?.current?.appearanceIdentity;
        // A successful pipe reply can precede the watcher's new frame. A missed
        // notification must not prevent the next command or leave the UI busy.
        if (!destroyed && identity && identity !== settledIdentity && identity !== state.wallpaperIdentity) {
          expectedIdentity = identity;
          handoffLabel = requestLabel;
          handoffTimer = setTimeout(() => { endHandoff(); syncActivity(); }, 4000);
        }
        return result;
      } catch (error) {
        // Let the command's error take priority over the minimum display time.
        if (!transfer) removeActivity();
        throw error;
      } finally {
        requestLabel = "";
        syncActivity();
      }
    }
    function sendWorkspace(request, valid = () => true) {
      const job = workspaceTail.then(() => {
        if (!valid()) return null;
        return wallpaperActions.has(request.operation) ? changeWallpaper(request) : onWorkspace(request);
      });
      workspaceTail = job.catch(() => {});
      return job;
    }
    // The hint has no effect on the playlist cursor. The manager resolves
    // the same scope and ordering as the eventual click, including shuffle.
    let nextHint = null;
    function releaseNextHint(control = nextHint) {
      if (!control || control !== nextHint) return;
      nextHint = null;
      onHint?.(null);
    }
    function hintNextOn(control, target) {
      const warm = () => {
        if (control.disabled || document.hidden || nextHint === control) return;
        nextHint = control;
        onHint?.({ operation: target() });
      };
      control.addEventListener("pointerenter", warm);
      control.addEventListener("focus", warm);
      control.addEventListener("pointerleave", () => {
        if (!control.matches(":focus-visible")) releaseNextHint(control);
      });
      control.addEventListener("blur", () => {
        if (!control.matches(":hover")) releaseNextHint(control);
      });
    }
    const workspaceMenuButtons = [];
    const menuWorkspaceStatus = document.createElement("div");
    menuWorkspaceStatus.className = "status";
    menuWorkspaceStatus.setAttribute("role", "status");
    menuWorkspaceStatus.hidden = true;
    function workspaceMenuButton(label, operation) {
      workspaceMenuButtons.push(button(menu, label, async () => {
        for (const control of workspaceMenuButtons) control.disabled = true;
        menuWorkspaceStatus.hidden = true;
        try {
          await sendWorkspace({ operation });
          if (!menu.hidden) {
            setView("closed");
            if (operation === "next-active") trigger.focus({ preventScroll: true });
          }
        } catch (error) {
          menuWorkspaceStatus.textContent = error.message;
          menuWorkspaceStatus.hidden = false;
        } finally {
          for (const control of workspaceMenuButtons) control.disabled = false;
        }
      }, operation === "show" ? "studio" : "next"));
      if (operation === "next-active") hintNextOn(workspaceMenuButtons.at(-1), () => operation);
    }
    if (onWorkspace) workspaceMenuButton("打开 Skin Studio", "show");
    separator(menu);
    const pauseButton = button(menu, "暂停壁纸", () => run(state.paused ? "resume" : "pause"));
    if (onWorkspace) workspaceMenuButton("下一张壁纸", "next-active");
    const focusButton = button(menu, "专注模式", () => run(state.focused ? "unfocus" : "focus"));
    if (onWorkspace) menu.appendChild(menuWorkspaceStatus);
    separator(menu);
    const restoreButton = button(menu, "恢复官方外观", () => run("restore"), "reset");
    const heading = document.createElement("div");
    heading.className = "heading";
    heading.id = "studio-panel-heading";
    decorate(heading, "个性化设置", "tune");
    heading.tabIndex = -1;
    heading.setAttribute("role", "heading");
    heading.setAttribute("aria-level", "2");
    panel.appendChild(heading);
    const resetValues = { "glass-enabled": 1, "set-reveal": 100, "set-transparency": 30, "set-zoom": 100,
      "set-x": 50, "set-y": 50, "glass-blur": 12, "glass-gloss": 80, "glass-top-fade": 1,
      "effect-brightness": 100, "effect-contrast": 100, "effect-saturation": 100 };
    const cancelPictureEdits = [];
    function setting(label, kind, { options, min = 0, max = 100, unit = "%", regional = false, container = panel, description, layersFor, paintSample } = {}) {
      const row = document.createElement("div");
      row.className = "setting";
      const caption = document.createElement("label");
      caption.textContent = label;
      const heading = document.createElement("div");
      heading.className = "setting-caption";
      heading.appendChild(caption);
      row.appendChild(heading);
      const binary = options?.length === 2 && options.some(([, text]) => text === "开启");
      const control = document.createElement(binary ? "button" : options ? "select" : "input");
      control.id = "studio-setting-" + kind;
      caption.htmlFor = control.id;
      control.setAttribute("aria-label", label);
      control.setAttribute("data-setting", kind);
      let hint;
      if (description) {
        hint = document.createElement("small");
        hint.id = control.id + "-hint";
        hint.textContent = description;
        heading.appendChild(hint);
        control.setAttribute("aria-describedby", hint.id);
      }
      let abandoned = false;
      const commit = () => {
        if (abandoned) { refresh(); return; }
        control.editing = false;
        livePreviews.delete(kind);
        const value = Number(control.value);
        void run({ kind, value }, layersFor?.(value));
      };
      const reset = () => {
        if (control.disabled) return;
        if (resetButton) pulse(resetButton);
        control.editing = false;
        livePreviews.delete(kind);
        void run({ kind, value: regional ? -1 : resetValues[kind] ?? 0 });
      };
      const resetButton = !options || regional ? button(heading, "复位" + label, reset, "reset", true) : null;
      if (resetButton) {
        resetButton.setAttribute("aria-label", "复位" + label);
        resetButton.setAttribute("data-reset", kind);
        resetButton.title = "复位" + label + (regional ? "，跟随本张壁纸的默认值" : "至 " + (resetValues[kind] ?? 0) + unit);
      }
      const readout = document.createElement("input");
      const suffix = document.createElement("span");
      function paint(number, isDefault = false, modified = number !== (resetValues[kind] ?? 0)) {
        if (resetButton) {
          resetButton.disabled = control.disabled;
          resetButton.toggleAttribute?.("data-modified", modified);
        }
        if (binary) {
          control.setAttribute("aria-checked", String(number === 1));
          control.title = label + (number === 1 ? "已开启" : "已关闭");
        }
        const value = String(number);
        if (control.value !== value) control.value = value;
        if (options) return;
        paintSample?.(number, control.disabled);
        const progress = ((number - min) / (max - min)) * 100;
        control.style?.setProperty("--level", progress + "%");
        control.setAttribute("aria-valuetext", isDefault ? "默认" : value + unit);
        readout.disabled = control.disabled;
        if (root.activeElement !== readout) {
          readout.value = isDefault ? "" : value;
          const text = isDefault ? "" : unit.trim();
          if (suffix.textContent !== text) suffix.textContent = text;
        }
        readout.setAttribute("aria-valuenow", value);
      }
      if (binary) {
        control.type = "button";
        control.setAttribute("role", "switch");
        control.addEventListener("click", () => {
          control.value = control.value === "1" ? "0" : "1";
          commit();
        });
      } else if (options) {
        for (const [choice, title] of options) {
          const option = document.createElement("option");
          option.value = String(choice);
          option.textContent = title;
          control.appendChild(option);
        }
      } else {
        control.type = "range";
        control.min = String(min);
        control.max = String(max);
        control.title = regional ? "双击恢复本张壁纸的默认值" : "双击恢复到 " + (resetValues[kind] ?? 0) + unit;
        const preview = () => {
          if (abandoned) { refresh(); return; }
          control.editing = true;
          const value = Number(control.value);
          paint(value);
          livePreviews.set(kind, { kind, value });
          publishPreview();
        };
        const cancel = () => {
          if (!control.editing) return;
          control.editing = false;
          livePreviews.delete(kind);
          publishPreview();
          refresh();
        };
        control.addEventListener("input", preview);
        control.addEventListener("blur", cancel);
        control.addEventListener("pointercancel", cancel);
        control.addEventListener("dblclick", reset);
        const value = document.createElement("span");
        value.className = "value";
        readout.type = "text";
        readout.inputMode = "numeric";
        readout.placeholder = regional ? "自动" : "默认";
        readout.setAttribute("role", "spinbutton");
        readout.setAttribute("aria-label", label + "数值" + unit.trim());
        readout.setAttribute("aria-valuemin", String(min));
        readout.setAttribute("aria-valuemax", String(max));
        readout.setAttribute("autocomplete", "off");
        readout.maxLength = 3;
        let changed = false;
        cancelPictureEdits.push(() => {
          // A range can still have a captured pointer while native focus is
          // elsewhere. Ignore its remaining input/change until a new gesture.
          abandoned ||= Boolean(control.editing);
          changed = control.editing = false;
          if (root.activeElement === readout) readout.blur();
        });
        control.addEventListener("pointerdown", () => { abandoned = false; });
        control.addEventListener("keydown", () => { abandoned = false; });
        readout.addEventListener("focus", () => {
          abandoned = false;
          changed = false;
          readout.value = control.value;
          suffix.textContent = unit.trim();
          readout.select();
        });
        const updateNumber = () => {
          changed = true;
          if (!/^\d+$/.test(readout.value)) return;
          const number = Number(readout.value);
          if (number < min || number > max) return;
          control.value = String(number);
          preview();
        };
        readout.addEventListener("input", updateNumber);
        readout.addEventListener("keydown", event => {
          if (event.key === "ArrowUp" || event.key === "ArrowDown") {
            const step = (event.key === "ArrowUp" ? 1 : -1) * (event.shiftKey ? 10 : 1);
            readout.value = String(Math.min(max, Math.max(min, Number(control.value) + step)));
            updateNumber();
          } else if (event.key === "Enter" || event.key === "Escape") {
            if (event.key === "Escape") changed = false;
            readout.blur();
            // Deactivated native windows can move focus without dispatching blur.
            if (changed || control.editing) finishNumber();
            control.focus({ preventScroll: true });
          } else return;
          event.stopPropagation();
          event.preventDefault();
        });
        function finishNumber() {
          if (changed && /^\d+$/.test(readout.value)) {
            control.value = String(Math.max(min, Math.min(max, Number(readout.value))));
            commit();
          } else if (control.editing) cancel();
          else refresh();
          changed = false;
        }
        readout.addEventListener("blur", finishNumber);
        value.appendChild(readout);
        value.appendChild(suffix);
        row.appendChild(value);
      }
      control.addEventListener("change", commit);
      row.appendChild(control);
      container.appendChild(row);
      return {
        control, paint, hint, caption, key: () => kind,
        bind(next) {
          if (kind === next) return;
          if (root.activeElement === readout) readout.blur();
          if (livePreviews.delete(kind)) publishPreview();
          control.editing = false;
          kind = next;
          control.id = "studio-setting-" + kind;
          caption.htmlFor = control.id;
          control.setAttribute("data-setting", kind);
          resetButton?.setAttribute("data-reset", kind);
        },
      };
    }
    const reveal = setting("壁纸透出程度", "set-reveal");
    const fit = setting("壁纸适配", "set-fit", { options: [[0, "填满窗口"], [1, "完整显示"]] });
    const zoom = setting("壁纸缩放", "set-zoom", { min: 100, max: 300 });
    separator(panel);
    const transparency = setting("面板透明度", "set-transparency");
    const palette = setting("界面配色", "palette-mode", {
      options: [[0, "随壁纸"], [1, "跟随 Codex"], [2, "浅色"], [3, "深色"]],
    });
    const colorRow = document.createElement("div");
    colorRow.className = "setting look-color";
    colorRow.hidden = true;
    const colorCaption = document.createElement("span");
    colorCaption.textContent = "此壁纸主题色";
    colorRow.appendChild(colorCaption);
    const swatchRow = document.createElement("div");
    swatchRow.className = "look-swatches";
    swatchRow.setAttribute("role", "group");
    swatchRow.setAttribute("aria-label", "壁纸色板");
    colorRow.appendChild(swatchRow);
    const hexPattern = /^#[0-9A-F]{6}$/i;
    let editingColor = null;
    function chooseAccent(hex) {
      if (hex !== null && !hexPattern.test(hex)) return;
      closeHex();
      void run({ kind: "accent-color", value: hex === null ? -1 : parseInt(hex.slice(1), 16) });
    }
    const swatchButtons = Array.from({ length: 5 }, () => {
      const chip = button(swatchRow, "", () => {
        if (!chip.hidden) chooseAccent(chip.getAttribute("aria-pressed") === "true" ? null : chip.value);
      });
      chip.className = "look-swatch";
      chip.hidden = true;
      return chip;
    });
    const colorChip = button(colorRow, "取色", () => {
      if (editingColor) { closeHex(); return; }
      const source = getWallpaper?.();
      const session = { identity: state.wallpaperIdentity, token: source?.token };
      editingColor = session;
      colorChip.setAttribute("aria-expanded", "true");
      hexEdit.hidden = false;
      hexInput.value = colorChip.getAttribute("data-color") ?? "";
      hexInput.setAttribute("aria-invalid", "false");
      pickHint.textContent = "正在读取壁纸…";
      void openFrame(session, source);
    }, "dropper");
    colorChip.className = "sample";
    colorChip.setAttribute("aria-expanded", "false");
    const hexEdit = document.createElement("div");
    hexEdit.className = "hex-edit";
    hexEdit.hidden = true;
    colorRow.appendChild(hexEdit);
    function pickerPart(container, tag, name) {
      const part = document.createElement(tag);
      part.className = name;
      return container.appendChild(part);
    }
    const stage = pickerPart(hexEdit, "div", "pick-stage");
    stage.hidden = true;
    const frame = pickerPart(stage, "canvas", "pick-frame");
    frame.width = frame.height = 0;
    frame.tabIndex = 0;
    frame.setAttribute("role", "button");
    frame.setAttribute("aria-label", "点击壁纸取色，方向键微调，回车确认，Esc 取消");
    const probe = pickerPart(stage, "span", "pick-probe");
    const lens = pickerPart(stage, "div", "pick-lens");
    lens.setAttribute("aria-hidden", "true");
    const magnifier = pickerPart(lens, "canvas", "");
    magnifier.width = magnifier.height = 9;
    const code = pickerPart(lens, "span", "pick-code");
    const pickHint = pickerPart(hexEdit, "span", "pick-hint");
    const hexInput = pickerPart(hexEdit, "input", "");
    hexInput.type = "text";
    hexInput.autocomplete = "off";
    hexInput.spellcheck = false;
    hexInput.placeholder = "#RRGGBB";
    hexInput.setAttribute("aria-label", "自定义主题色，输入六位十六进制色值");
    let sampleFrame = 0;
    function closeHex() {
      const session = editingColor;
      if (!session) return;
      editingColor = null;
      if (sampleFrame) ownerWindow.cancelAnimationFrame(sampleFrame);
      sampleFrame = 0;
      session.image?.removeAttribute("src");
      if (session.pointer != null && frame.hasPointerCapture(session.pointer)) frame.releasePointerCapture(session.pointer);
      frame.width = frame.height = 0;
      stage.hidden = hexEdit.hidden = probe.hidden = lens.hidden = true;
      colorChip.setAttribute("aria-expanded", "false");
    }
    function currentPick(session) {
      return session && session === editingColor && !destroyed &&
        session.identity === state.wallpaperIdentity && session.token === getWallpaper?.()?.token;
    }

    // Read a bounded copy once. A video or offscreen scene keeps playing in
    // Codex while the user aims at this stable frame. No desktop capture.
    async function openFrame(session, source) {
      function draw(image) {
        const w = image.videoWidth || image.naturalWidth || image.width;
        const h = image.videoHeight || image.naturalHeight || image.height;
        if (!(w && h)) return false;
        const scale = Math.min(1, 1280 / w, 864 / h, Math.sqrt(1048576 / (w * h)));
        frame.width = Math.max(1, Math.round(w * scale));
        frame.height = Math.max(1, Math.round(h * scale));
        const ctx = frame.getContext("2d", { willReadFrequently: true });
        const { brightness = 100, contrast = 100, saturation = 100, dim = 0, blur = 0, flip = 0 } = state.effects ?? {};
        if (brightness !== 100 || contrast !== 100 || saturation !== 100 || dim || blur) {
          ctx.filter = "brightness(" + brightness / 100 * (1 - dim / 100) + ") contrast(" + contrast +
            "%) saturate(" + saturation + "%) blur(" + blur + "px)";
        }
        if (flip) ctx.setTransform(-1, 0, 0, 1, frame.width, 0);
        ctx.drawImage(image, 0, 0, frame.width, frame.height);
        // Verify readback before showing the canvas. Cross-origin streams and
        // a scene without its first frame can still have valid dimensions.
        const alpha = ctx.getImageData(frame.width >> 1, frame.height >> 1, 1, 1).data[3];
        if (!alpha && image.localName === "canvas") {
          // Do not reject a transparent center in an otherwise visible scene.
          const pixels = ctx.getImageData(0, 0, frame.width, frame.height).data;
          let i = 3;
          while (i < pixels.length && !pixels[i]) i += 4;
          if (i >= pixels.length) return false;
        }
        session.ctx = ctx;
        return true;
      }
      let ready = false;
      if (source?.layer) {
        try { ready = draw(source.layer); } catch { /* Try this wallpaper's own still below. */ }
      }
      if (!ready && /^(blob:|data:image\/jpeg;base64,)/.test(source?.art)) {
        const image = session.image = new ownerWindow.Image();
        try {
          image.src = source.art;
          await image.decode();
          if (!currentPick(session)) { if (editingColor === session) closeHex(); return; }
          ready = draw(image);
        } catch { /* Manual entry remains available if the still is unreadable. */ }
        finally { session.image = null; }
      }
      if (!currentPick(session)) {
        if (editingColor === session) closeHex();
        return;
      }
      if (ready) {
        stage.style.setProperty("--art-ratio", String(frame.width / frame.height));
        stage.hidden = false;
        lens.hidden = probe.hidden = true;
        pickHint.textContent = "点选画面取色，或输入色值";
        if (root.activeElement !== hexInput) frame.focus({ preventScroll: true });
      } else {
        frame.width = frame.height = 0;
        pickHint.textContent = "画面暂不可用，请输入色值";
        hexInput.focus({ preventScroll: true });
        hexInput.select();
      }
      scheduleSurfacePosition();
      hexEdit.scrollIntoView?.({ block: "nearest", inline: "nearest" });
    }

    function sampleAt(session, x, y, commit) {
      if (!session?.ctx || session !== editingColor) return;
      if (x < 0 || y < 0 || x >= frame.width || y >= frame.height) {
        session.point = null;
        probe.hidden = lens.hidden = true;
        return;
      }
      const region = session.ctx.getImageData(x - 4, y - 4, 9, 9);
      const i = 4 * 40;
      if (!region.data[i + 3]) {
        session.point = null;
        probe.hidden = lens.hidden = true;
        return;
      }
      const rgb = (region.data[i] << 16) | (region.data[i + 1] << 8) | region.data[i + 2];
      const hex = "#" + rgb.toString(16).padStart(6, "0").toUpperCase();
      session.point = { x, y };
      if (commit) {
        if (!currentPick(session)) return closeHex();
        chooseAccent(hex);
        colorChip.focus({ preventScroll: true });
        return;
      }
      const w = frame.clientWidth, h = frame.clientHeight;
      const px = (x + .5) * w / frame.width, py = (y + .5) * h / frame.height;
      probe.style.transform = "translate(" + px + "px," + py + "px)";
      probe.hidden = false;
      // A compact readout leaves the target clear even in a narrow dock.
      const small = w < 136 || h < 124;
      const width = small ? 90 : 136, height = small ? 28 : 50;
      let left = Math.max(0, Math.min(w - width, px - width / 2));
      let top = py >= height + 12 ? py - height - 12 : py + 12;
      if (top + height > h) {
        top = Math.max(0, Math.min(py - height / 2, h - height));
        left = px >= width + 12 ? px - width - 12 : px + 12;
      }
      lens.hidden = left + width > w || top + height > h;
      if (!lens.hidden) {
        lens.toggleAttribute("data-small", small);
        if (!small) magnifier.getContext("2d").putImageData(region, 0, 0);
        code.textContent = hex;
        code.style.setProperty("--sample", hex);
        lens.style.transform = "translate(" + left + "px," + top + "px)";
      }
    }
    function samplePointer(event, commit) {
      const box = frame.getBoundingClientRect();
      if (!box.width || !box.height) return;
      sampleAt(editingColor, Math.floor((event.clientX - box.left) * frame.width / box.width),
        Math.floor((event.clientY - box.top) * frame.height / box.height), commit);
    }
    frame.addEventListener("pointermove", event => {
      const session = editingColor;
      if (!session || (session.pointer != null && event.pointerId !== session.pointer)) return;
      session.move = event;
      if (!sampleFrame) sampleFrame = ownerWindow.requestAnimationFrame(() => {
        sampleFrame = 0;
        if (session === editingColor && session.move) samplePointer(session.move, false);
      });
    });
    frame.addEventListener("pointerdown", event => {
      if (event.button || !editingColor || !event.isPrimary) return;
      event.preventDefault();
      frame.focus({ preventScroll: true });
      editingColor.move = null;
      editingColor.pointer = event.pointerId;
      frame.setPointerCapture(event.pointerId);
      samplePointer(event, false);
    });
    frame.addEventListener("pointerup", event => {
      if (editingColor?.pointer !== event.pointerId || event.button) return;
      editingColor.pointer = null;
      editingColor.move = null;
      samplePointer(event, true);
    });
    frame.addEventListener("lostpointercapture", event => {
      if (editingColor?.pointer === event.pointerId) closeHex();
    });
    frame.addEventListener("pointerleave", () => {
      if (editingColor) {
        editingColor.move = null;
        editingColor.point = null;
      }
      probe.hidden = lens.hidden = true;
    });
    frame.addEventListener("contextmenu", event => { event.preventDefault(); closeHex(); colorChip.focus({ preventScroll: true }); });
    frame.addEventListener("keydown", event => {
      const session = editingColor;
      if (!session?.ctx || !["Enter", " ", "ArrowLeft", "ArrowRight", "ArrowUp", "ArrowDown"].includes(event.key)) return;
      event.stopPropagation();
      event.preventDefault();
      session.move = null;
      let { x, y } = session.point ?? { x: frame.width >> 1, y: frame.height >> 1 };
      const step = event.shiftKey ? 10 : 1;
      if (event.key === "ArrowLeft") x -= step;
      if (event.key === "ArrowRight") x += step;
      if (event.key === "ArrowUp") y -= step;
      if (event.key === "ArrowDown") y += step;
      sampleAt(session, Math.max(0, Math.min(frame.width - 1, x)), Math.max(0, Math.min(frame.height - 1, y)),
        session.point && (event.key === "Enter" || event.key === " "));
    });
    function commitHex() {
      if (!currentPick(editingColor)) return closeHex();
      const hex = "#" + hexInput.value.trim().replace(/^#/, "").toUpperCase();
      if (!hexPattern.test(hex)) {
        hexInput.setAttribute("aria-invalid", "true");
        hexInput.focus();
        hexInput.select();
        return;
      }
      chooseAccent(hex);
      colorChip.focus({ preventScroll: true });
    }
    hexInput.addEventListener("input", () => hexInput.setAttribute("aria-invalid", "false"));
    hexInput.addEventListener("keydown", event => {
      if (event.isComposing || !["Escape", "Enter"].includes(event.key)) return;
      event.preventDefault();
      event.stopPropagation();
      if (event.key === "Enter") commitHex();
      else { closeHex(); colorChip.focus({ preventScroll: true }); }
    });
    button(hexEdit, "应用", commitHex);
    button(hexEdit, "取消", closeHex, "close", true);
    const resetAccent = button(colorRow, "恢复自动", () => {
      if (resetAccent.getAttribute("aria-disabled") !== "true") chooseAccent(null);
    }, "reset", true);
    resetAccent.title = "恢复这张壁纸的自动配色";
    resetAccent.setAttribute("aria-label", "恢复这张壁纸的自动配色");
    panel.appendChild(colorRow);
    const scaling = setting("外观弹窗缩放", "set-panel-scale", {
      options: [85, 100, 115, 130, 150].map((percent) => [percent, `${percent}%`]),
    });
    separator(panel);
    const glass = setting("液态玻璃", "glass-enabled", { options: [[1, "开启"], [0, "关闭"]] });
    const blur = setting("雾化", "glass-blur", { max: 24, unit: " px" });
    const gloss = setting("边缘高光", "glass-gloss");
    const glassSidebar = setting("侧栏默认开关", "glass-sidebar", { options: [[0, "关闭"], [1, "开启"]] });
    const glassTitlebar = setting("顶部默认开关", "glass-titlebar", { options: [[0, "关闭"], [1, "开启"]] });
    // Keep one set of controls mounted. Switching panes changes the binding
    // and values only, so the pointer, focus ring and the scrollbar stay put.
    const areaNames = [["menu", "顶部菜单"], ["sidebar", "侧栏"], ["titlebar", "会话标题栏"],
      ["user", "我的消息"], ["assistant", "助手回复"], ["composer", "输入框"]];
    let activeArea = "sidebar";
    const regionDetails = document.createElement("details");
    regionDetails.className = "region-options";
    const summary = document.createElement("summary");
    summary.textContent = "分区玻璃";
    regionDetails.appendChild(summary);
    panel.appendChild(regionDetails);
    regionDetails.addEventListener("toggle", () => positionSurface());
    const editor = document.createElement("div");
    editor.className = "glass-editor";
    regionDetails.appendChild(editor);
    const regionNode = (parent, css, tag = "div") => {
      const result = document.createElement(tag);
      result.className = css;
      parent.appendChild(result);
      return result;
    };
    const regionHead = regionNode(editor, "glass-head");
    const regionTitle = regionNode(regionHead, "", "strong");
    decorate(regionTitle, "分区玻璃", "stack");
    const regionStatus = regionNode(regionHead, "glass-state", "span");
    regionStatus.setAttribute("aria-live", "polite");
    const regionReset = button(regionHead, "复位", () => {
      const area = activeArea;
      const layers = [...regional.map(([, field]) => ({ kind: regionKey(area, field), value: -1 })),
        ...(area === "composer" ? [{ kind: regionKey(area, "breathing"), value: -1 }] : [])];
      pulse(regionReset);
      void run({ kind: regionKey(area, "reset"), value: 0 }, layers);
    }, "reset");
    regionReset.setAttribute("data-reset-group", "region");
    const regionKey = (area, field) => "region-" + area + "-" + field;
    const chromeAreas = ["menu", "titlebar", "sidebar"];
    const chromeRow = regionNode(editor, "glass-chrome");
    const chromeDescription = "顶部菜单、会话标题栏和侧栏";
    const chromeGlass = setting("顶栏与侧栏", "glass-chrome", {
      options: [[0, "关闭"], [1, "开启"]], container: chromeRow, description: chromeDescription,
      layersFor: value => chromeAreas.map(area => ({ kind: regionKey(area, "enabled"), value })),
    });
    const regionBody = regionNode(editor, "glass-body");
    const diagram = regionNode(regionBody, "glass-diagram");
    diagram.setAttribute("role", "radiogroup");
    diagram.setAttribute("aria-label", "选择要调整的 Codex 区域");
    const regionControls = regionNode(regionBody, "glass-controls");
    regionControls.setAttribute("role", "group");
    const regional = [
      ["玻璃效果", "enabled", { options: [[0, "关闭"], [1, "开启"]] }],
      ["雾化", "blur", { max: 24, unit: " px" }],
      ["高光", "gloss", { paintSample(value, disabled) {
        diagram.style?.setProperty("--ds-map-lustre", String(disabled ? 0 : value / 100));
      } }],
      ["透明度", "transparency", {}],
    ].map(([label, field, options]) =>
      [setting(label, regionKey(activeArea, field), { ...options, regional: true, container: regionControls }), field]);
    const breathingRow = regionNode(editor, "glass-breathing");
    const breathing = setting("边框呼吸光", regionKey("composer", "breathing"), {
      options: [[0, "关闭"], [1, "开启"]], regional: true, container: breathingRow,
      description: "空闲或输入时沿边框移动，鼠标经过时跟随指针",
    });
    const fadeRow = regionNode(editor, "glass-fade");
    const topFade = setting("顶部渐变", "glass-top-fade", {
      options: [[0, "关闭"], [1, "开启"]], container: fadeRow,
      description: "让会话内容在标题栏下方逐渐淡出",
    });
    function selectArea(area) {
      if (area === activeArea) return;
      activeArea = area;
      for (const [item, field] of regional) item.bind(regionKey(area, field));
      paintRegions();
    }
    const regionButtons = areaNames.map(([area, label], index) => {
      const item = button(diagram, label, () => selectArea(area));
      item.style?.setProperty("grid-area", area);
      item.setAttribute("role", "radio");
      item.setAttribute("data-region", area);
      item.addEventListener("keydown", event => {
        let target = index;
        if (event.key === "Home") target = 0;
        else if (event.key === "End") target = areaNames.length - 1;
        else if (["ArrowRight", "ArrowDown"].includes(event.key)) target++;
        else if (["ArrowLeft", "ArrowUp"].includes(event.key)) target--;
        else return;
        event.stopPropagation();
        event.preventDefault();
        target = (target + areaNames.length) % areaNames.length;
        selectArea(areaNames[target][0]);
        regionButtons[target].focus({ preventScroll: true });
      });
      return item;
    });
    function paintRegions() {
      const enabled = Boolean(pendingSettings.get("glass-enabled")?.value ?? state.glass?.enabled ?? true);
      const actions = state.availableActions ?? [];
      const available = actions.includes(regionKey(activeArea, "reset"));
      regionDetails.hidden = editor.hidden = !available;
      fadeRow.hidden = !actions.includes("glass-top-fade");
      if (!available) return;
      const global = field => pendingSettings.get("glass-" + field)?.value ?? state.glass?.[field];
      const overrides = area => {
        const row = { ...state.glass?.regions?.[area] };
        for (const field of [...regional.map(([, field]) => field), ...(area === "composer" ? ["breathing"] : [])]) {
          const latest = pendingSettings.get(regionKey(area, field));
          if (latest?.value === -1) delete row[field];
          else if (latest) row[field] = latest.value;
        }
        return row;
      };
      const current = overrides(activeArea);
      const changed = Object.keys(current).length > 0;
      const areaLabel = areaNames.find(([area]) => area === activeArea)[1];
      const followsGlass = area => area === "sidebar" ? global("sidebar")
        : area === "titlebar" || area === "menu" ? global("titlebar") : area === "composer" || area === "assistant";
      const isEnabled = area => enabled && Boolean(overrides(area).enabled ?? followsGlass(area));
      chromeRow.hidden = !actions.includes("glass-chrome");
      const count = chromeAreas.filter(isEnabled).length;
      const mixed = count > 0 && count < chromeAreas.length;
      chromeGlass.control.disabled = !enabled;
      chromeGlass.paint(Number(count === chromeAreas.length));
      const hint = mixed ? "部分开启 · 点击全部开启" : chromeDescription;
      if (chromeGlass.hint.textContent !== hint) chromeGlass.hint.textContent = hint;
      if (mixed) chromeGlass.control.title = chromeDescription + "部分开启，点击全部开启";
      const follow = followsGlass(activeArea);
      const active = Boolean(current.enabled ?? follow);
      const defaults = { enabled: Number(Boolean(follow)),
        blur: activeArea === "composer" ? 1 : global("blur") ?? 12, gloss: global("gloss") ?? 80,
        transparency: ({ composer: 30, assistant: 14, user: 30 })[activeArea] ?? 40 };
      const mode = changed ? "已自定义" : "跟随默认";
      const message = !enabled ? "玻璃已关闭" : (active ? "已开启" : "已关闭") + " · " + mode;
      if (regionStatus.textContent !== message) regionStatus.textContent = message;
      regionControls.setAttribute("aria-label", areaLabel + "玻璃参数");
      regionReset.title = "让" + areaLabel + "跟随本张壁纸的默认值";
      regionReset.setAttribute("aria-label", "复位" + areaLabel + "玻璃");
      regionReset.disabled = !enabled || !changed;
      regionButtons.forEach((item, index) => {
        const [area, label] = areaNames[index];
        const custom = Object.keys(overrides(area)).length > 0;
        item.toggleAttribute?.("data-custom", custom);
        const isOn = isEnabled(area);
        item.title = label + (isOn ? " · 玻璃已开启" : " · 玻璃已关闭") +
          (custom ? " · 已自定义" : " · 跟随默认");
        item.setAttribute("aria-checked", String(area === activeArea));
        item.tabIndex = area === activeArea ? 0 : -1;
      });
      breathingRow.hidden = activeArea !== "composer" || !actions.includes(regionKey("composer", "breathing"));
      breathing.control.disabled = !enabled || !active || Number(current.gloss ?? defaults.gloss) === 0;
      if (!breathing.control.editing) breathing.paint(Number(current.breathing ?? true), false, current.breathing !== undefined);
      const help = {
        blur: "数值越大，玻璃背后的画面越模糊。",
        gloss: chromeAreas.includes(activeArea) ? "调节边缘高光，设为 0 可关闭。" : "调节边缘高光和鼠标追光，设为 0 可关闭。",
        transparency: "数值越大，壁纸越清晰。文字看不清时，点复位恢复自动透明度。",
      };
      for (const [item, field] of regional) {
        if (help[field] && item.caption.title !== help[field]) {
          item.caption.title = help[field];
          item.control.setAttribute("aria-description", help[field]);
        }
        item.control.disabled = !enabled || (field !== "enabled" && !active) ||
          !actions.includes(regionKey(activeArea, field));
        if (!item.control.editing) {
          const isGlobal = current[field] === undefined;
          const value = field === "enabled" ? Number(enabled && active)
            : isGlobal ? defaults[field] : Number(current[field]);
          item.paint(value, isGlobal && field === "transparency", !isGlobal);
        }
      }
    }
    const playback = document.createElement("details");
    const playbackLabel = document.createElement("summary");
    playbackLabel.textContent = "更多播放设置";
    playback.appendChild(playbackLabel);
    panel.appendChild(playback);
    playback.addEventListener("toggle", () => positionSurface());
    const x = setting("水平位置", "set-x", { container: playback });
    const y = setting("垂直位置", "set-y", { container: playback });
    const performanceHint = document.createElement("p");
    performanceHint.id = "studio-scene-performance-hint";
    const performanceMode = setting("性能模式", "scene-performance", { container: playback, options: [[0, "智能模式"], [1, "画质优先"], [2, "均衡模式"], [3, "节能模式"], [4, "自定义"]] });
    const fps = setting("帧率上限", "scene-fps", { container: playback, options: [[15, "15 FPS"], [24, "24 FPS"], [30, "30 FPS"], [45, "45 FPS"], [60, "60 FPS"]] });
    const resolution = setting("分辨率上限", "scene-resolution", { container: playback, options: [[0, "原始"], ...[360, 480, 540, 720, 900, 1080, 1440, 2160].map(value => [value, `${value}p`])] });
    playback.appendChild(performanceHint);
    const effects = [
      ["模糊", "blur", { max: 24, unit: " px" }, 0],
      ["亮度", "brightness", { min: 25, max: 175 }, 100],
      ["对比度", "contrast", { min: 50, max: 150 }, 100],
      ["饱和度", "saturation", { max: 200 }, 100],
      ["暗化", "dim", { max: 80 }, 0],
      ["水平翻转", "flip", { options: [[0, "关闭"], [1, "开启"]] }, 0],
    ].map(([label, field, options, fallback]) =>
      [setting(label, `effect-${field}`, { ...options, container: playback }), field, fallback]);
    const status = document.createElement("p");
    status.className = "status";
    status.setAttribute("role", "status");
    panel.appendChild(status);
    const menuStatus = document.createElement("p");
    menuStatus.className = "status";
    menuStatus.setAttribute("role", "status");
    menu.appendChild(menuStatus);
    const returnButton = button(panel, "返回", () => setView("menu"), "back");
    returnButton.className = "item back";

    let dockHost = null;
    let dockTrigger = null;
    let dockTarget = null;
    let dockRow = null;
    let dockAnchor = null;
    let toolbarToggle = null;
    let zoomFrame = null;
    let appliedZoom = "";
    const zoomToken = (frame) => frame ? [frame.style.zoom, frame.style.getPropertyValue("--codex-window-zoom"),
      document.documentElement.style.getPropertyValue("--codex-window-zoom")].join(";") : "";
    let dismissToolbarHint = null;
    let positionToolbarHint = null;
    let dockMode = false;
    let dockControls = null;
    let dockWorkspace = null;
    const fallbackOrders = { library: "newest", playlist: "source", favorites: "source" };
    // DOM rectangles are measured after Codex's CSS zoom. Inline lengths are not.
    const localPixels = (element, length) => `${length / (element.currentCSSZoom || 1)}px`;
    const sizeToolbarButton = () => {
      if (!toolbarToggle || !dockHost) return;
      const buttonBox = toolbarToggle.getBoundingClientRect();
      const iconBox = toolbarToggle.querySelector("svg")?.getBoundingClientRect();
      const radius = document.defaultView.getComputedStyle(toolbarToggle).borderRadius;
      for (const [name, value] of [
        ["--studio-toolbar-size", localPixels(dockHost, buttonBox.height)],
        ["--studio-toolbar-radius", radius],
        ["--studio-toolbar-icon-size", iconBox?.height ? localPixels(dockHost, iconBox.height) : "16px"],
      ]) {
        if (dockHost.style.getPropertyValue(name) !== value) dockHost.style.setProperty(name, value);
      }
      // A chat share action can sit in a separate, larger capsule. Balance
      // the hit target between its two neighbours without moving either one.
      // Measure the unshifted host so repeated layout passes never accumulate.
      const group = toolbarToggle.closest('[data-app-shell-header-slot="end"], [data-app-shell-header-toolbar]');
      const share = group?.querySelector("button[data-chat-share-button]");
      let offset = 0;
      if (share) {
        const left = share.getBoundingClientRect();
        const slot = dockHost.getBoundingClientRect();
        const center = rect => rect.left + rect.width / 2;
        const delta = (center(left) + center(buttonBox)) / 2 - center(slot);
        if (left.width && slot.width && left.right <= slot.left && slot.right <= buttonBox.left &&
            Math.abs(left.top + left.height / 2 - buttonBox.top - buttonBox.height / 2) < 2 &&
            Math.abs(delta) <= slot.width / 3) {
          offset = Math.max(left.right - slot.left, Math.min(buttonBox.left - slot.right, delta));
        }
      }
      const shift = localPixels(dockHost, offset);
      if (dockTrigger.style.left !== shift) dockTrigger.style.left = shift;
    };
    const getRightDock = () => {
      if (!topLayer || !document.querySelector) return null;
      const target = document.querySelector('[data-app-shell-tab-panel-controller="right"]');
      const box = target?.getBoundingClientRect();
      if (!box || box.width < 185 || box.height < 100) return null;
      for (const strip of document.querySelectorAll("[data-app-shell-tab-strip-controller]")) {
        const row = strip.closest('[data-app-shell-tab-row="true"]');
        const bounds = row?.getBoundingClientRect();
        if (bounds && bounds.width >= 185 && Math.abs(bounds.left - box.left) < 24 &&
            Math.abs(bounds.bottom - box.top) < 12) return { target, row, strip };
      }
      return null;
    };

    // The native menu often precedes the toolbar. Cached pages can also swap
    // titlebars without replacing the menu. Watch header content and only the
    // direct shell edges above it, never the streaming conversation subtree.
    let dockFrame = null;
    const scheduleDock = () => {
      if (destroyed || dockFrame !== null || document.hidden) return;
      dockFrame = ownerWindow.requestAnimationFrame(() => {
        dockFrame = null;
        if (!destroyed && host.isConnected) refreshDock();
      });
    };
    const dockChanges = topLayer && document.defaultView?.MutationObserver
      ? new document.defaultView.MutationObserver(records => {
        // Skip animated status icons, hover classes and title text updates.
        if (records.some(change => change.type === "childList"
          ? [...change.addedNodes, ...change.removedNodes].some(node => node.nodeType === 1 &&
            (node === dockHost || node === toolbarToggle || node.contains(toolbarToggle) ||
              node.matches(dockParts) || node.querySelector(dockParts)))
          : change.attributeName === "data-app-shell-active-page" ||
            change.attributeName === "data-app-shell-workspace-layout-toggle" ||
            change.target.contains(toolbarToggle) || change.target.querySelector("button[data-app-shell-workspace-layout-toggle]"))) {
          scheduleDock();
        }
      }) : null;
    const dockParts = "[data-app-shell-titlebar], [data-app-shell-active-page], [data-app-shell-page-surface], " +
      "[data-app-shell-workspace-row], [data-app-shell-workspace-layout-toggle], [data-chat-share-button]";
    function watchDock() {
      if (!dockChanges) return;
      const frame = anchor.closest('[data-app-shell-frame]') ?? document.body;
      const edges = new Set([frame, ...frame.querySelectorAll(
        '[data-app-shell-workspace-row], [data-app-shell-active-page], [data-app-shell-active-page] > [data-app-shell-page-surface]')]);
      for (const bar of frame.querySelectorAll('[data-app-shell-titlebar="true"]')) {
        dockChanges.observe(bar, { childList: true, subtree: true, attributes: true,
          attributeFilter: ["data-app-shell-workspace-layout-toggle", "inert", "aria-hidden", "hidden", "style", "class"] });
        for (let edge = bar.parentElement; edge && edge !== frame; edge = edge.parentElement) edges.add(edge);
      }
      for (const edge of edges) dockChanges.observe(edge, { childList: true, attributes: true,
        attributeFilter: ["data-app-shell-active-page", "inert", "aria-hidden", "hidden"] });
    }

    function refreshDock() {
      // Ignore our own button insertion and sizing writes.
      dockChanges?.disconnect();
      const found = getRightDock();
      dockRow = found?.row ?? null;
      // Recent clients keep an empty end slot and put the action group inside
      // the header toolbar. Anchor to the native toggle in either titlebar.
      const toggles = topLayer && document.querySelectorAll ? [...document.querySelectorAll(
        '[data-app-shell-titlebar="true"] button[data-app-shell-workspace-layout-toggle]'
      )].filter(control => {
        const box = control.getBoundingClientRect();
        return box.width > 0 && box.height > 0 && !control.closest('[inert], [aria-hidden="true"], [data-app-shell-active-page="false"]') &&
          document.defaultView.getComputedStyle(control).visibility === "visible";
      }) : [];
      const nextToggle = toggles.find(control => control.getAttribute("data-app-shell-workspace-layout-toggle") === "main")
        ?? toggles[0] ?? null;
      if (nextToggle !== toolbarToggle) {
        if (toolbarToggle) observer?.unobserve(toolbarToggle);
        toolbarToggle = nextToggle;
        if (toolbarToggle) observer?.observe(toolbarToggle);
      }
      const nextZoomFrame = (toolbarToggle ?? found?.target)?.closest('[data-app-shell-frame]') ?? null;
      if (nextZoomFrame !== zoomFrame) {
        zoomObserver?.disconnect();
        zoomFrame = nextZoomFrame;
        appliedZoom = zoomToken(zoomFrame);
        if (zoomFrame) {
          zoomObserver?.observe(zoomFrame, { attributes: true, attributeFilter: ["style"] });
          zoomObserver?.observe(document.documentElement, { attributes: true, attributeFilter: ["style"] });
        }
      }
      const nextAnchor = toolbarToggle ?? found?.strip ?? null;
      if (nextAnchor !== dockAnchor || (nextAnchor && (!dockHost?.isConnected || dockHost.nextElementSibling !== nextAnchor))) {
        dismissToolbarHint?.();
        dismissToolbarHint = null;
        positionToolbarHint = null;
        dockHost?.remove();
        dockHost = dockTrigger = null;
        dockAnchor = nextAnchor;
        if (dockAnchor) {
          dockHost = document.createElement("span");
          dockHost.setAttribute("data-codex-skin-studio-dock", "");
          if (toolbarToggle) dockHost.setAttribute("data-studio-toolbar", "");
          const shadow = dockHost.attachShadow({ mode: "open" });
          const rules = document.createElement("style");
          rules.textContent = `
            :host { display: inline-flex; flex: none; align-self: center; margin-inline-end: .35rem;
              pointer-events: auto; -webkit-app-region: no-drag; }
            button { font-family: inherit; font-size: .75rem;
              font-weight: 400; line-height: 1.45; color: var(--color-text-primary, currentColor);
              border: 1px solid transparent; border-radius: .5rem; white-space: nowrap;
              background: color-mix(in srgb, currentColor 7%, transparent); padding: .28rem .55rem; cursor: pointer; }
            button:hover, button[aria-pressed="true"] { background: var(--color-token-dropdown-background, Canvas);
              border-color: color-mix(in srgb, currentColor 16%, transparent); }
            button:focus-visible { outline: 2px solid Highlight; }
            @media (prefers-reduced-motion: no-preference) {
              svg { transition: scale .16s cubic-bezier(.2,.75,.22,1); }
              button:active svg { scale: .83; transition-duration: .06s; }
            }
            :host([data-studio-toolbar]) { position: relative; margin-inline-end: 0; }
            :host([data-studio-toolbar]) button { position: relative; display: grid; place-items: center;
              width: var(--studio-toolbar-size, 1.75rem); height: var(--studio-toolbar-size, 1.75rem);
              padding: 0; border-radius: var(--studio-toolbar-radius, 9999px);
              color: var(--color-text, currentColor); background: transparent; border-color: transparent; }
            :host([data-studio-toolbar]) button:is(:hover, [aria-pressed="true"]) {
              background: var(--color-background-secondary-ghost-hover, color-mix(in srgb, currentColor 10%, transparent)); }
            :host([data-studio-toolbar]) button:focus-visible {
              outline: 2px solid var(--color-ring, Highlight); outline-offset: -2px; }
            /* Use the same surface, typography and timing as the adjacent
               Codex toolbar actions. Older shells omit some of the tokens. */
            :host([data-studio-toolbar]) button {
              font: var(--tooltip-font-weight, 430) var(--tooltip-font-size, 13px)/var(--tooltip-line-height, 18px) var(--font-sans, "Segoe UI", sans-serif);
              cursor: var(--cursor-interaction, pointer);
            }
            .toolbar-hint { position: fixed; inset: auto; margin: 0; box-sizing: border-box; pointer-events: none;
              width: max-content; text-align: center; overflow-wrap: anywhere;
              border: 1px solid var(--tooltip-border-color, rgb(255 255 255 / .05));
              padding: var(--tooltip-padding-block, 5px) var(--tooltip-padding-inline, 12px);
              border-radius: var(--tooltip-border-radius, 16px);
              corner-shape: var(--tooltip-corner-shape, round);
              box-shadow: var(--tooltip-box-shadow, 0 8px 18px rgb(15 23 42 / .2));
              font-family: var(--font-sans, "Segoe UI", sans-serif); font-size: var(--tooltip-font-size, 13px);
              font-weight: var(--tooltip-font-weight, 430); line-height: var(--tooltip-line-height, 18px);
              color: var(--tooltip-text-color, var(--color-text-tooltip, white));
              background: var(--tooltip-background-color, var(--color-background-tooltip, #1a1c1f)); }
            svg { width: var(--studio-toolbar-icon-size, 16px); height: var(--studio-toolbar-icon-size, 16px); }
          `;
          shadow.appendChild(rules);
          dockTrigger = document.createElement("button");
          dockTrigger.type = "button";
          dockTrigger.setAttribute("aria-label", "壁纸工作区");
          const hint = toolbarToggle ? document.createElement("span") : null;
          if (toolbarToggle) {
            const namespace = "http://www.w3.org/2000/svg";
            const icon = document.createElementNS(namespace, "svg");
            for (const [name, value] of Object.entries({ viewBox: "0 0 16 16", fill: "none",
              stroke: "currentColor", "stroke-width": "1.2", "stroke-linecap": "round",
              "stroke-linejoin": "round", "aria-hidden": "true", focusable: "false" })) icon.setAttribute(name, value);
            const path = document.createElementNS(namespace, "path");
            path.setAttribute("d", "M1.8 11.9 5.6 8a.55.55 0 0 1 .8 0l2.4 2.4 1.2-1a.55.55 0 0 1 .75 0L14 12.5");
            const frame = document.createElementNS(namespace, "rect");
            for (const [name, value] of Object.entries({ x: "1.5", y: "2.5", width: "13", height: "11", rx: "2.2" })) frame.setAttribute(name, value);
            const sun = document.createElementNS(namespace, "circle");
            for (const [name, value] of Object.entries({ cx: "10.7", cy: "5.9", r: "1.06", fill: "currentColor", stroke: "none" })) sun.setAttribute(name, value);
            icon.append(frame, path, sun);
            dockTrigger.appendChild(icon);
            hint.className = "toolbar-hint";
            hint.textContent = "壁纸工作区";
            hint.setAttribute("aria-hidden", "true");
            hint.setAttribute("popover", "manual");
            const control = dockTrigger;
            let hintTimer = null;
            const hideHint = () => {
              clearTimeout(hintTimer);
              hintTimer = null;
              if (hint.matches(":popover-open")) hint.hidePopover();
            };
            const showHint = () => {
              if (!control.isConnected || control.getAttribute("aria-pressed") !== "false") return;
              if (!hint.matches(":popover-open")) hint.showPopover();
              positionToolbarHint();
            };
            positionToolbarHint = () => {
              if (!hint.matches(":popover-open")) return;
              const box = control.getBoundingClientRect();
              const inset = 8, gap = 2;
              const left = viewport?.offsetLeft ?? 0;
              const top = viewport?.offsetTop ?? 0;
              const width = viewport?.width ?? document.defaultView.innerWidth;
              const height = viewport?.height ?? document.defaultView.innerHeight;
              hint.style.maxWidth = localPixels(hint, Math.max(0, width - inset * 2));
              const tip = hint.getBoundingClientRect();
              const x = Math.max(left + inset, Math.min(box.left + (box.width - tip.width) / 2, left + width - tip.width - inset));
              const above = box.top - tip.height - gap;
              const below = Math.min(box.bottom + gap, top + height - tip.height - inset);
              hint.style.left = localPixels(hint, x);
              hint.style.top = localPixels(hint, Math.max(top + inset, above >= top + inset ? above : below));
            };
            dismissToolbarHint = hideHint;
            control.addEventListener("pointerenter", event => {
              if (event.pointerType === "touch") return;
              clearTimeout(hintTimer);
              const nearby = event.relatedTarget?.closest?.('button[aria-describedby], button[data-state="open"]');
              hintTimer = setTimeout(showHint, nearby && nearby.closest?.('[data-app-shell-titlebar]') ? 0 : 250);
            });
            control.addEventListener("pointerleave", hideHint);
            control.addEventListener("focus", () => { if (control.matches(":focus-visible")) showHint(); });
            control.addEventListener("blur", hideHint);
            control.addEventListener("keydown", event => { if (event.key === "Escape") hideHint(); });
          } else {
            dockTrigger.textContent = "壁纸";
            dockTrigger.title = "壁纸工作区";
          }
          dockTrigger.addEventListener("click", () => {
            dismissToolbarHint?.();
            if (!panel.hidden && dockMode) setView("closed");
            else setView("workspace");
          });
          shadow.appendChild(dockTrigger);
          if (hint) shadow.appendChild(hint);
          dockAnchor.before(dockHost);
        }
      }
      sizeToolbarButton();
      const nextTarget = found?.target ?? null;
      if (nextTarget !== dockTarget) {
        if (dockTarget) observer?.unobserve(dockTarget);
        dockTarget = nextTarget;
        if (dockTarget) observer?.observe(dockTarget);
      }
      if (!dockTarget && dockMode && !floatingWorkspace) setView("closed");
      dockTrigger?.setAttribute("aria-pressed", String(dockMode && !panel.hidden));
      watchDock();
    }

    function panelLayout(docked) {
      panel.toggleAttribute?.("data-floating", floatingWorkspace);
      panel.toggleAttribute?.("data-studio-docked", docked);
      if (docked === Boolean(dockControls)) return;
      if (docked) {
        const children = [...panel.children];
        const body = document.createElement("div");
        body.className = "dock-content";
        const header = document.createElement("div");
        header.className = "dock-heading";
        decorate(heading, "壁纸工作区", "photo");
        const headingActions = document.createElement("div");
        headingActions.className = "dock-heading-actions";
        const close = button(headingActions, "关闭", () => { setView("closed"); dockTrigger?.focus(); }, "close", true);
        close.classList.add("dock-close");
        header.append(heading, headingActions);
        dockControls = document.createElement("div");
        dockControls.className = "dock-controls";
        for (const item of children.slice(1)) dockControls.appendChild(item);
        body.append(header, dockControls);
        if (onWorkspace) dockWorkspace = buildDockWorkspace(body, dockControls, headingActions, close);
        panel.appendChild(body);
      } else {
        const body = dockControls.parentElement;
        dockWorkspace?.destroy();
        dockWorkspace = null;
        decorate(heading, "个性化设置", "tune");
        panel.append(heading, ...dockControls.children);
        body.remove();
        dockControls = null;
      }
      returnButton.hidden = docked;
    }

    function buildDockWorkspace(body, controls, headingActions, close) {
      const element = (tag, css, value) => {
        const node = document.createElement(tag);
        if (css) node.className = css;
        if (value) node.textContent = value;
        return node;
      };
      const originals = [...controls.children];
      const advanced = [...playback.children];
      const banner = element("div", "studio-bar");
      const poster = element("span", "studio-poster");
      const cover = element("img", "studio-current-cover");
      cover.alt = "";
      cover.decoding = "async";
      cover.hidden = true;
      poster.append(cover, glyph("photo"));
      const current = element("div", "studio-current");
      const title = element("strong", "", "当前壁纸");
      const detail = element("small", "", "正在读取…");
      current.append(title, detail);
      banner.append(poster, current);
      const pause = button(banner, state.paused ? "继续播放壁纸" : "暂停壁纸",
        () => run(state.paused ? "resume" : "pause"), state.paused ? "play" : "pause", true);
      pause.disabled = busy || !state.availableActions?.includes(state.paused ? "resume" : "pause");
      pause.setAttribute("data-playback", "");
      const skipTarget = () => activeTab === "favorites" ? "favorite-next"
        : activeTab === "library" && snapshot.favoriteRotating ? "next" : "next-active";
      const skip = button(banner, "下一张", () => void operation(skipTarget()), "next", true);
      hintNextOn(skip, skipTarget);
      skip.setAttribute("aria-label", "下一张壁纸");
      const clear = button(headingActions, "清除壁纸", () => void operation("clear"), "clear");
      clear.disabled = true;
      headingActions.insertBefore(clear, close);
      const refreshActions = element("div", "studio-refresh-actions");
      banner.appendChild(refreshActions);
      const reload = button(refreshActions, "刷新", () => void operation("refresh"), "refresh", true);
      const favorite = button(refreshActions, "♡ 收藏", () => {
        const item = snapshot.current;
        if (item?.canFavorite) toggleFavorite(item.id, favorite);
      }, "heart", true);
      favorite.disabled = true;
      const tabs = element("div", "studio-tabs");
      tabs.setAttribute("role", "tablist");
      tabs.setAttribute("aria-label", "壁纸工作区");
      const gallery = element("div", "studio-gallery");
      const tools = element("div", "studio-filters studio-links");
      const properties = button(tools, "壁纸属性", () => {
        showingProperties = !showingProperties;
        renderLibrary();
      }, "info");
      properties.title = properties.textContent;
      properties.setAttribute("aria-label", properties.title);
      const filters = element("div", "studio-filters");
      const search = element("input");
      search.type = "search";
      search.placeholder = "搜索壁纸";
      search.setAttribute("aria-label", "搜索本地壁纸");
      const searchBox = element("div", "search-field");
      searchBox.append(glyph("search"), search);
      filters.appendChild(searchBox);
      const choose = (parent, label, options) => {
        const control = element("select");
        control.setAttribute("aria-label", label);
        for (const [value, text] of options) {
          const option = element("option", "", text);
          option.value = value;
          control.appendChild(option);
        }
        parent.appendChild(control);
        return control;
      };
      const types = { scene: "场景", video: "视频", picture: "图片", web: "网页", slideshow: "幻灯片", application: "应用" };
      const collection = element("section", "studio-controls-group studio-rotation");
      const collectionRow = element("div", "studio-list-tools");
      collection.appendChild(collectionRow);
      const allWallpapers = button(collectionRow, "全部", () => {
        if (snapshot.selected) {
          setExpanded(true);
          void operation("select", { id: "" });
        }
      }, "reset", true);
      allWallpapers.title = "切换到全部壁纸";
      const galleryList = choose(collectionRow, "图库播放列表", [["", "全部"]]);
      galleryList.addEventListener("change", () => {
        setExpanded(true);
        void operation("select", { id: galleryList.value });
      });
      const type = choose(filters, "壁纸类型", [["", "全部类型"], ...Object.entries(types)]);
      const sort = choose(tools, "壁纸排序", [["newest", "最新入库"], ["oldest", "最早入库"],
        ["az", "名称正序"], ["za", "名称倒序"], ["kind", "壁纸类型"], ["source", "原始顺序"]]);
      tools.prepend(sort);
      const sortIntents = new Map();
      const scopeForView = () => favoritesOnly ? "favorites" : !editing && snapshot.selected ? "playlist" : "library";
      function currentOrder() {
        const scope = scopeForView();
        return sortIntents.get(scope)?.sort ?? snapshot.orders?.[scope] ?? fallbackOrders[scope];
      }
      sort.title = "顺序播放按当前排序切换，搜索和筛选只影响显示";
      sort.disabled = true;
      sort.addEventListener("change", () => {
        const scope = scopeForView();
        const intent = { scope, sort: sort.value };
        if (snapshot.orders) sortIntents.set(scope, intent);
        else fallbackOrders[scope] = intent.sort;
        grid.scrollTop = 0;
        hintWallpaper(null);
        renderLibrary();
        if (snapshot.orders) void operation("sort", intent).then(() => {
          if (closed || sortIntents.get(scope) !== intent) return;
          sortIntents.delete(scope);
          if (scopeForView() === scope && currentOrder() !== intent.sort) renderLibrary();
        });
      });
      const rating = choose(filters, "内容分级", [["", "全部分级"], ["everyone", "全年龄"],
        ["pg13", "PG-13"], ["mature", "成人级"], ["", "未标注"]]);
      rating.lastChild.value = "unknown";
      const viewport = element("div", "studio-viewport");
      const grid = element("div", "studio-grid");
      viewport.appendChild(grid);
      let locateFrame = 0;
      function stopLocating() {
        if (locateFrame) ownerWindow.cancelAnimationFrame(locateFrame);
        locateFrame = 0;
      }
      for (const event of ["wheel", "pointerdown", "keydown"])
        viewport.addEventListener(event, stopLocating, { passive: true, capture: true });
      const locate = button(viewport, "定位当前壁纸", () => {
        const id = snapshot.current?.id;
        if (!snapshot.items?.some(item => item.id === id)) return;
        stopLocating();
        if (!(favoritesOnly && marked.has(id)) && selectedMembers() && !selectedMembers().includes(id)) {
          feedback.textContent = "当前壁纸不在此列表中，请切换到「全部」后定位。";
          return;
        }
        if (!favoritesOnly || !marked.has(id)) setTab("library");
        showingProperties = false;
        clearTimeout(locateTimer);
        grid.querySelector("[data-located]")?.removeAttribute("data-located");
        locatedId = id;
        if (!matched.some(item => item.id === id) || grid.hidden) renderLibrary();
        else layoutTiles();
        const index = matched.findIndex(item => item.id === id);
        if (index < 0 || !metrics) return;
        const targetTop = () => {
          const row = Math.floor(index / metrics.columns);
          const inset = Math.max(0, (metrics.visibleHeight - metrics.pitch - metrics.overlap) / 2);
          return Math.max(0, Math.min(grid.scrollHeight - grid.clientHeight, row * metrics.pitch - inset));
        };
        const end = targetTop();
        const distance = end - grid.scrollTop;
        const origin = end - Math.sign(distance) * Math.min(Math.abs(distance), metrics.visibleHeight);
        const instant = Math.abs(distance) < 8 || ownerWindow.matchMedia("(prefers-reduced-motion: reduce)").matches;
        const started = ownerWindow.performance.now();
        function step(now) {
          locateFrame = 0;
          if (closed || gallery.hidden || grid.hidden || locatedId !== id ||
              snapshot.current?.id !== id || matched[index]?.id !== id) return;
          const t = instant ? 1 : Math.min(1, Math.max(0, (now - started) / 225));
          const target = targetTop();
          grid.scrollTop = target + (origin - target) * (1 - t) ** 3;
          if (t < 1) {
            drawTiles(grid.scrollTop, false);
            locateFrame = ownerWindow.requestAnimationFrame(step);
            return;
          }
          // Resolve the tile by identity only after virtualization has caught up.
          selectedIndex = index;
          drawTiles(grid.scrollTop);
          tiles.get(id)?.setAttribute("data-located", "");
          locateTimer = setTimeout(() => tiles.get(id)?.removeAttribute("data-located"), 1800);
        }
        step(started);
      }, "locate", true);
      locate.setAttribute("aria-label", "定位当前壁纸");
      locate.disabled = true;
      locate.addEventListener("wheel", event => {
        if (event.ctrlKey || grid.hidden || !event.deltaY || grid.scrollHeight <= grid.clientHeight) return;
        event.preventDefault();
        const unit = event.deltaMode === 2 ? grid.clientHeight : event.deltaMode === 1 ? 16 : 1;
        grid.scrollTop += event.deltaY * unit;
      }, { passive: false });
      const view = button(filters, "列表", () => {
        const list = !grid.hasAttribute("data-list");
        grid.toggleAttribute("data-list", list);
        grid.removeAttribute("data-stack");
        decorate(view, list ? "卡片" : "列表", list ? "grid" : "list", true);
        view.setAttribute("aria-pressed", String(list));
        stack.setAttribute("aria-pressed", "false");
        layoutTiles(true);
      }, "list", true);
      view.setAttribute("aria-pressed", "false");
      view.setAttribute("aria-label", "切换列表和卡片视图");
      const stack = button(filters, "叠放", () => {
        const enabled = !grid.hasAttribute("data-stack");
        grid.toggleAttribute("data-stack", enabled);
        grid.removeAttribute("data-list");
        stack.setAttribute("aria-pressed", String(enabled));
        view.setAttribute("aria-pressed", "false");
        decorate(view, "列表", "list", true);
        layoutTiles(true);
      }, "stack", true);
      stack.setAttribute("aria-pressed", "false");
      const compactTools = button(filters, "筛选与轮播", () => {
        compactTools.setAttribute("aria-expanded", String(gallery.toggleAttribute("data-tools")));
      }, "tune", true);
      compactTools.classList.add("compact-tools");
      compactTools.setAttribute("aria-expanded", "false");
      const feedback = element("p", "", "正在扫描本地壁纸…");
      feedback.setAttribute("role", "status");
      const details = element("div", "studio-controls-group");
      const empty = element("div", "studio-empty");
      const reason = element("span");
      const clearFilter = button(empty, "清除筛选", () => {
        locatedId = null;
        search.value = type.value = rating.value = "";
        renderLibrary();
        search.focus();
      });
      empty.prepend(glyph("search"), reason);
      empty.hidden = true;
      const footer = element("div", "studio-footer");
      footer.append(feedback, tools);
      const draft = element("form", "studio-draft studio-list-tools");
      draft.hidden = true;
      const draftName = element("input");
      draftName.type = "text";
      draftName.maxLength = 80;
      draftName.placeholder = "列表名称";
      draftName.setAttribute("aria-label", "列表名称");
      const minutes = element("input");
      minutes.type = "number";
      minutes.min = "1";
      minutes.max = "1440";
      minutes.required = true;
      minutes.setAttribute("aria-label", "切换间隔（分钟）");
      const random = element("input");
      random.type = "checkbox";
      const randomLabel = element("label", "", "随机顺序");
      randomLabel.prepend(random);
      draft.append(draftName, minutes, randomLabel);
      const save = element("button", "item", "保存列表");
      save.type = "submit";
      draft.appendChild(save);
      const cancelDraft = button(draft, "取消", () => { editing = null; draft.hidden = true; renderLibrary(); });
      const draftNote = element("span", "status");
      draftNote.setAttribute("role", "status");
      draft.appendChild(draftNote);
      draft.addEventListener("submit", async event => {
        event.preventDefault();
        if (!editing || save.disabled) return;
        if (!draftName.value.trim() || !editing.ids.size) {
          draftNote.textContent = "请填写列表名称并选择至少一张壁纸。";
          return;
        }
        const request = { id: editing.id, ids: [...editing.ids], name: draftName.value.trim(),
          minutes: Number(minutes.value), shuffle: random.checked };
        if (editing.editVersion) request.editVersion = editing.editVersion;
        const buttons = [save, cancelDraft, draftName, minutes, random];
        for (const control of buttons) control.disabled = true;
        const saved = await operation("save", request);
        if (closed) return;
        for (const control of buttons) control.disabled = false;
        if (saved) {
          editing = null;
          draft.hidden = true;
          if (activeTab === "library") setTab("play");
        } else if (request.editVersion) {
          await operation("status");
          if (!closed && editing?.id === request.id &&
              snapshot.lists?.find(list => list.id === request.id)?.editVersion !== request.editVersion) {
            editing.id = "";
            editing.editVersion = null;
            save.textContent = "另存列表";
            draftNote.textContent = "原列表已更改或删除。可将草稿另存为新列表。";
          }
        }
      });
      const favoriteControls = element("form", "studio-list-tools");
      favoriteControls.hidden = true;
      favoriteControls.setAttribute("aria-label", "收藏轮播");
      const favoriteAuto = element("input");
      favoriteAuto.type = "checkbox";
      favoriteAuto.setAttribute("aria-label", "收藏自动轮播");
      const favoriteAutoLabel = element("label");
      const favoriteAutoText = document.createTextNode("收藏自动轮播");
      favoriteAutoLabel.append(favoriteAuto, favoriteAutoText);
      favoriteControls.appendChild(favoriteAutoLabel);
      favoriteAuto.addEventListener("change", async () => {
        if (!await operation("favorite-auto", { enabled: favoriteAuto.checked }) && !closed) paintLists();
      });
      const favoriteNext = button(favoriteControls, "下一张", () => void operation("favorite-next"));
      hintNextOn(favoriteNext, () => "favorite-next");
      favoriteNext.setAttribute("aria-label", "收藏下一张");
      function playbackFields(form, label, commit) {
        const minutes = element("input");
        minutes.type = "number";
        minutes.min = "1";
        minutes.max = "1440";
        minutes.required = true;
        minutes.setAttribute("aria-label", label + "切换间隔（分钟）");
        minutes.style.width = "5em";
        const caption = element("label", "", "间隔（分钟）");
        caption.appendChild(minutes);
        form.appendChild(caption);
        const shuffle = choose(form, label + "播放顺序", [["false", "顺序播放"], ["true", "随机播放"]]);
        const save = element("button", "item", "保存轮播设置");
        save.type = "submit";
        form.appendChild(save);
        const dirty = () => save.setAttribute("data-dirty", "");
        minutes.addEventListener("input", dirty);
        shuffle.addEventListener("change", dirty);
        form.addEventListener("submit", async event => {
          event.preventDefault();
          const values = { minutes: Number(minutes.value), shuffle: shuffle.value === "true" };
          if (!form.reportValidity()) return;
          save.disabled = true;
          try {
            if (await commit(values) && !closed && Number(minutes.value) === values.minutes && (shuffle.value === "true") === values.shuffle) {
              save.removeAttribute("data-dirty");
              save.textContent = "已保存";
              clearTimeout(save.studioTimer);
              save.studioTimer = setTimeout(() => { save.textContent = "保存轮播设置"; }, 1450);
            }
          } finally { save.disabled = false; }
        });
        return { minutes, shuffle, save };
      }
      const { minutes: favoriteMinutes, shuffle: favoriteShuffle, save: favoriteSave } =
        playbackFields(favoriteControls, "收藏", values => operation("favorite-playback", values));
      viewport.insertBefore(empty, locate);
      gallery.append(collection, favoriteControls, draft, filters, details, viewport, footer);
      const look = element("div", "");
      const play = element("div", "");
      const group = (parent, label, rows = [], icon = "cycle") => {
        const block = element("section", "studio-controls-group");
        const heading = element("h3");
        decorate(heading, label, icon);
        block.append(heading, ...rows.map(({ control }) => control.parentElement));
        parent.appendChild(block);
        return block;
      };
      const addReset = (block, label, rows, batch) => {
        const reset = button(block.firstElementChild, "复位", () => {
          const layers = rows.map(item => ({ kind: item.key(), value: resetValues[item.key()] ?? 0 }));
          const changed = layers.filter((layer, i) => Number(rows[i].control.value) !== layer.value);
          if (!changed.length) return;
          pulse(reset);
          if (batch && state.availableActions?.includes(batch)) {
            const combined = layers.filter(layer => layer.kind !== "effect-flip");
            if (changed.some(item => item.kind !== "effect-flip")) void run({ kind: batch, value: 0 }, combined);
            for (const item of changed) if (item.kind === "effect-flip") void run(item);
          } else for (const item of changed) void run(item);
        }, "reset");
        reset.setAttribute("data-reset-group", batch ?? "exposure");
        reset.title = "复位" + label;
        reset.setAttribute("aria-label", reset.title);
        groupResets.push({ reset, rows });
      };
      const groupResets = [];
      const quickGlass = [glass, blur, gloss, glassSidebar, glassTitlebar];
      editor.className = "studio-controls-group glass-editor";
      group(look, "主题与界面", [palette, { control: colorChip }, transparency, scaling], "palette").setAttribute("data-wide", "");
      look.appendChild(editor);
      const material = group(look, "此壁纸的默认玻璃", quickGlass, "stack");
      material.setAttribute("data-wide", "");
      addReset(material, "此壁纸的默认玻璃", [...quickGlass, topFade], "reset-glass");
      const rotation = group(play, "播放列表与自动轮播");
      rotation.classList.add("studio-rotation");
      const rotationControls = element("div", "studio-list-tools");
      rotation.appendChild(rotationControls);
      const standardForm = element("form", "studio-list-tools");
      rotation.appendChild(standardForm);
      const standardFields = playbackFields(standardForm, "列表", values =>
        operation("playlist-playback", { ...values, id: lists.value }));
      const lists = choose(rotationControls, "播放列表", [["", "全部"]]);
      lists.addEventListener("change", () => void operation("select", { id: lists.value }));
      const auto = element("input");
      auto.type = "checkbox";
      const autoLabel = element("label");
      const autoText = document.createTextNode("自动轮播");
      autoLabel.append(auto, autoText);
      rotationControls.appendChild(autoLabel);
      auto.addEventListener("change", async () => {
        if (!await operation("auto", { enabled: auto.checked }) && !closed) paintLists();
      });
      const nextWallpaper = button(rotationControls, "下一张", () => void operation("next"), "next");
      hintNextOn(nextWallpaper, () => "next");
      const management = element("div", "studio-list-tools studio-management");
      rotation.appendChild(management);
      const newList = button(management, "新建", () => startEdit(null), "plus");
      const edit = button(management, "编辑", () => startEdit(snapshot.lists?.find(list => list.id === lists.value)), "edit");
      const syncLists = button(management, "同步全部 WE 列表", async () => {
        syncLists.disabled = true;
        syncStatus.hidden = false;
        syncStatus.textContent = "正在读取 Wallpaper Engine…";
        try {
          const ok = await operation("sync-lists");
          if (!closed) syncStatus.textContent = ok ? snapshot.syncMessage || "已同步" : workspaceError || "同步未完成";
        } finally { syncLists.disabled = false; }
      }, "refresh");
      syncLists.title = "按 Wallpaper Engine 最新列表更新，移除失效的导入副本。保留本地列表和收藏。";
      const syncStatus = element("output");
      syncStatus.hidden = true;
      management.append(syncStatus);
      const rendering = group(play, "实时渲染", [performanceMode, fps, resolution], "scene");
      performanceMode.control.setAttribute("aria-describedby", performanceHint.id);
      fps.control.setAttribute("aria-describedby", performanceHint.id);
      resolution.control.setAttribute("aria-describedby", performanceHint.id);
      rendering.appendChild(performanceHint);
      const widgetGroup = group(play, "场景组件", [], "scene");
      widgetGroup.classList.add("studio-widgets"); widgetGroup.hidden = true;
      const widgetRows = element("div", "studio-widget-rows"); widgetGroup.appendChild(widgetRows);
      const widgetReset = button(widgetGroup.firstElementChild, "恢复默认", () => {
        const id = snapshot.current?.id; if (!id) return;
        for (const [key, job] of queued) if (job.kind === "widget" && job.fields.id === id) cancelQueued(key);
        const version = ++widgetVersion;
        for (const item of validWidgets()) widgetIntents.set(id + "|" + item.key, { value: item.defaultEnabled, version });
        paintWidgets();
        void operation("widget", { id, key: "reset" }).then(() => finishWidgets(id, version));
      }, "reset");
      for (const [label, rows, icon, batch] of [
        ["画面滤镜", effects.slice(0, 4).map(([row]) => row), "tune", "reset-filters"],
        ["构图与适配", [fit, zoom, x, y, effects[5][0]], "crop", "reset-framing"],
        ["明暗与透出", [reveal, effects[4][0]], "sun"],
      ]) {
        const section = group(play, label, rows, icon);
        section.setAttribute("data-columns", "");
        addReset(section, label, rows, batch);
      }
      controls.replaceChildren(look, play);
      controls.before(banner, tabs);
      body.append(gallery, status);
      gallery.id = "studio-page-library";
      look.id = "studio-page-look";
      play.id = "studio-page-play";
      const tabEntries = [
        ["play", "播放", play], ["look", "外观", look],
        ["favorites", "我的收藏", gallery], ["library", "壁纸库", gallery],
      ];
      const tabButtons = tabEntries.map(([key, label], i) =>
        button(tabs, label, () => setTab(key), ["video", "palette", "heart", "grid"][i]));
      tabButtons.forEach((tab, index) => {
        const [key, , page] = tabEntries[index];
        tab.id = `studio-tab-${key}`;
        tab.setAttribute("role", "tab");
        tab.setAttribute("aria-controls", page.id);
        page.setAttribute("role", "tabpanel");
        page.setAttribute("aria-labelledby", tab.id);
        tab.addEventListener("keydown", (event) => {
          const count = tabButtons.length;
          const target = { ArrowLeft: (index - 1 + count) % count, ArrowRight: (index + 1) % count,
            Home: 0, End: count - 1 }[event.key];
          if (target === undefined) return;
          event.preventDefault();
          setTab(tabEntries[target][0]);
          tabButtons[target].focus();
        });
      });
      const expand = button(collectionRow, "轮播设置", () => setExpanded(standardForm.hidden), "clock");
      const expandFavorite = button(favoriteControls, "轮播设置", () => setExpanded(favoriteMinutes.parentElement.hidden), "clock");
      favoriteControls.insertBefore(expandFavorite, favoriteMinutes.parentElement);
      const expanded = { library: false, favorites: false };
      function setExpanded(show) {
        if (show) {
          gallery.setAttribute("data-tools", "");
          compactTools.setAttribute("aria-expanded", "true");
        }
        if (favoritesOnly) {
          expanded.favorites = show;
          for (const item of [favoriteMinutes.parentElement, favoriteShuffle, favoriteSave]) item.hidden = !show;
          expandFavorite.setAttribute("aria-expanded", String(show));
        } else {
          expanded.library = show;
          standardForm.hidden = !show;
          expand.setAttribute("aria-expanded", String(show));
        }
      }
      let locatedId = null, locateTimer;
      let snapshot = {};
      let editing = null;
      let showingProperties = false;
      let favoritesOnly = false;
      let closed = false;
      let pending = null;
      const queued = new Map();
      const favoriteIntents = new Map();
      const widgetIntents = new Map(), widgetControls = new Map();
      let widgetVersion = 0;
      function validWidgets() {
        return (Array.isArray(snapshot.current?.widgets) ? snapshot.current.widgets : []).filter(item =>
          item && typeof item.key === "string" && item.key && item.key !== "reset" &&
          typeof item.label === "string" && item.label.trim() && typeof item.enabled === "boolean" && typeof item.defaultEnabled === "boolean");
      }
      function finishWidgets(id, version) {
        for (const [key, intent] of widgetIntents) if (key.startsWith(id + "|") && intent.version === version) widgetIntents.delete(key);
        if (!closed) paintWidgets();
      }
      function paintWidgets() {
        const id = snapshot.current?.id, items = validWidgets();
        widgetGroup.hidden = !id || !items.length;
        const keys = new Set(items.map(item => item.key));
        for (const [key, control] of widgetControls) if (!keys.has(key)) { control.label.remove(); widgetControls.delete(key); }
        for (const [index, item] of items.entries()) {
          let control = widgetControls.get(item.key);
          if (!control) {
            const label = element("label"), input = element("input"), text = document.createTextNode("");
            input.type = "checkbox"; label.append(input, text); widgetRows.appendChild(label);
            control = { label, input, text }; widgetControls.set(item.key, control);
            input.addEventListener("change", () => {
              const currentId = snapshot.current?.id; if (!currentId) return;
              const version = ++widgetVersion;
              widgetIntents.set(currentId + "|" + item.key, { value: input.checked, version }); paintWidgets();
              void operation("widget", { id: currentId, key: item.key, enabled: input.checked }).then(() => finishWidgets(currentId, version));
            });
          }
          // Keep a surviving switch aligned with its parent when rotating
          // between scenes that share only part of their controls.
          if (widgetRows.children[index] !== control.label)
            widgetRows.insertBefore(control.label, widgetRows.children[index] ?? null);
          if (control.text.data !== item.label) control.text.data = item.label;
          if (item.key === "media") control.label.title = "仅在系统播放器提供信息时显示曲名和歌手";
          if (item.key === "audio") control.label.title = "显示系统输出音量的变化，不使用麦克风";
          const parent = items.find(w => w.key === item.requires);
          control.input.disabled = !!parent && !(widgetIntents.get(id + "|" + parent.key)?.value ?? parent.enabled);
          control.input.checked = widgetIntents.get(id + "|" + item.key)?.value ?? item.enabled;
        }
        widgetReset.disabled = !items.some(item => (widgetIntents.get(id + "|" + item.key)?.value ?? item.enabled) !== item.defaultEnabled);
      }
      let applyingId = "";
      let activeTab = "";
      const scrollPositions = new Map();
      const galleryViews = new Map();
      let nextStatusCheck = 0;
      let statusDirty = false;
      // A native widget edit does not change the appearance preferences.
      // Keep its notification until an in-flight action or draft is finished.
      function pollStatus(changed = false) {
        if (closed) return;
        if (changed) statusDirty = true;
        if (pending || editing || document.hidden || !snapshot.items) return;
        if (!statusDirty && Date.now() < nextStatusCheck) return;
        statusDirty = false;
        void operation("status");
      }
      let workspaceError = "";
      let statusFailed = false;
      let coverTimer;
      let loadingCovers = false;
      let hintTimer;
      let hintedId = null;
      function hintWallpaper(id) {
        clearTimeout(hintTimer);
        if (!id) {
          if (hintedId !== null) { hintedId = null; onHint?.(null); }
          return;
        }
        if (id === hintedId || (editing && !favoritesOnly)) return;
        hintTimer = setTimeout(() => {
          if (closed || gallery.hidden || document.hidden || !tiles.has(id)) return;
          nextHint = null;
          hintedId = id;
          onHint?.(id);
        }, 110);
      }
      // Bound both the retained data URLs and the number of decoder-backed <img>s.
      // The current wallpaper may have a higher fidelity poster than the gallery.
      const cache = new Map();
      const tiles = new Map();
      const visible = new Set();
      const delayed = new Set();
      const pool = [];
      // Keep a bounded set of image-free slots across successive search edits.
      const spare = [];
      let cacheChars = 0;
      let coverEpoch = 0;
      let currentPoster = null;
      let metrics = null;
      let matched = [];
      let marked = new Set();
      let drawFrame = 0;
      let selectedIndex = 0;
      function remember(id, data) {
        if (cache.has(id)) {
          cacheChars -= cache.get(id).length;
          cache.delete(id);
        }
        cache.set(id, data);
        cacheChars += data.length;
        while (cache.size > 96 || cacheChars > 6 * 1024 * 1024) {
          const oldest = cache.keys().next().value;
          cacheChars -= cache.get(oldest).length;
          cache.delete(oldest);
        }
      }
      function send(operation, fields = {}) {
        if (operation === "covers") {
          const job = coverTail.then(() => {
            if (closed || document.hidden) return null;
            const ids = fields.ids.filter(id => visible.has(id) || id === snapshot.current?.id);
            if (!ids.length) return null;
            return (onCovers ?? onWorkspace)({ operation, ...fields, ids });
          });
          coverTail = job.catch(() => {});
          return job;
        }
        return sendWorkspace({ operation, ...fields }, () => persistentActions.has(operation) || !closed);
      }
      function assignImage(image, data) {
        if (data && image.getAttribute("src") !== data) image.src = data;
        else if (!data && image.hasAttribute("src")) image.removeAttribute("src");
      }
      function queueCovers() {
        if (coverTimer || loadingCovers || closed || pending || document.hidden) return;
        const current = snapshot.current;
        const needCurrent = current?.cover && current.id && currentPoster?.id !== current.id;
        const shouldLoad = id => !cache.has(id) && !tiles.get(id)?.studioLoaded;
        if (!needCurrent && ![...visible].some(shouldLoad)) return;
        coverTimer = setTimeout(async () => {
          coverTimer = null;
          if (closed || pending || document.hidden) return;
          const current = snapshot.current;
          const id = current?.cover && currentPoster?.id !== current.id ? current.id : null;
          const ids = [...new Set([id, ...visible].filter(key => key && (key === id ||
            (shouldLoad(key) && !delayed.has(key)))))].slice(0, 10);
          const compose = !ids.length;
          if (compose) {
            const next = [...visible].find(key => delayed.has(key) && shouldLoad(key));
            if (next) ids.push(next);
          }
          if (!ids.length) return;
          loadingCovers = true;
          const epoch = coverEpoch;
          try {
            const loaded = await send("covers", { ids, progressive: true, compose, ...(id ? { currentId: id } : {}) }) ?? {};
            if (closed || epoch !== coverEpoch) return;
            const waiting = new Set(typeof loaded.$waiting === "string" ? loaded.$waiting.split(",") : []);
            for (const key of ids) {
              if (!compose && waiting.has(key) && key !== id) { delayed.add(key); continue; }
              delayed.delete(key);
              const data = loaded[key] || "";
              if (key === id && snapshot.current?.id === key) currentPoster = { id: key, data };
              if (!visible.has(key)) continue;
              if (key !== id || data) remember(key, data);
              const tile = tiles.get(key);
              if (!tile || !tile.studioHasCover) continue;
              assignImage(tile.parts.image, data);
              tile.studioLoaded = Boolean(data) || key !== id;
              tile.toggleAttribute("data-no-cover", !data);
            }
            if (id && snapshot.current?.id === id) paintPoster();
          } catch {
            if (!closed) {
              // Failed IO must not turn into a tight retry loop. A refresh retries.
              if (id && snapshot.current?.id === id) currentPoster = { id, data: "" };
              for (const key of ids) if (visible.has(key)) remember(key, "");
            }
          } finally {
            loadingCovers = false;
            queueCovers();
          }
        }, needCurrent ? 12 : 58);
      }
      function paintPoster() {
        const id = snapshot.current?.id;
        const image = currentPoster?.id === id ? currentPoster?.data : cache.get(id);
        cover.hidden = !image;
        assignImage(cover, image);
      }
      function isFavorite(id) {
        if (favoriteIntents.has(id)) return favoriteIntents.get(id);
        if (id === snapshot.current?.id && typeof snapshot.current.favorite === "boolean") return snapshot.current.favorite;
        return marked.has(id);
      }
      function toggleFavorite(id, control) {
        const enabled = !isFavorite(id);
        favoriteIntents.set(id, enabled);
        if (enabled) pulse(control);
        paintFavorite(id);
        void operation("favorite", { id, enabled });
      }
      function paintFavorite(id) {
        const active = isFavorite(id);
        if (snapshot.current?.id === id) {
          decorate(favorite, active ? "♥ 已收藏" : "♡ 收藏", "heart", true);
          favorite.setAttribute("aria-pressed", String(active));
          favorite.title = active ? "取消收藏当前壁纸" : "收藏当前壁纸";
          favorite.setAttribute("aria-label", favorite.title);
        }
        const tile = tiles.get(id);
        if (!tile) return;
        const save = tile.parts.save;
        save.setAttribute("aria-pressed", String(active));
        save.title = (active ? "取消收藏" : "收藏") + "  ·  F";
        save.setAttribute("aria-label", (active ? "取消收藏 " : "收藏 ") + tile.studioWallpaper.title);
      }
      function paintCurrent() {
        const item = snapshot.current;
        const name = item?.title || "当前无壁纸";
        if (title.textContent !== name) title.textContent = title.title = name;
        const mode = item?.mode === "scene-live" ? "实时渲染" : item?.mode === "preview" ? "静态预览" : item?.type;
        const hasWallpaper = Boolean(item?.title && item.title !== "无壁纸");
        const summary = [hasWallpaper && (state.focused ? "专注模式" : state.paused ? "已暂停" : "使用中"), mode].filter(Boolean).join(" · ");
        const line = workspaceError || summary;
        if (detail.textContent !== line) detail.textContent = line;
        if (detail.title !== line) detail.title = line;
        detail.toggleAttribute("data-error", Boolean(workspaceError));
        detail.removeAttribute("data-wait");
        decorate(pause, state.paused ? "继续播放壁纸" : "暂停壁纸", state.paused ? "play" : "pause", true);
        pause.disabled = busy || !state.availableActions?.includes(state.paused ? "resume" : "pause");
        const rotating = snapshot.rotating || snapshot.favoriteRotating;
        decorate(clear, rotating ? (hasWallpaper ? "清除壁纸并停止轮播" : "停止轮播") : "清除壁纸", "clear");
        clear.disabled = !hasWallpaper && !rotating;
        clear.title = clear.textContent;
        clear.setAttribute("aria-label", clear.title);
        locate.disabled = !snapshot.items?.some(row => row.id === item?.id);
        favorite.disabled = !item?.canFavorite;
        paintFavorite(item?.id);
        paintPoster();
      }
      function favoriteIds() {
        return snapshot.favoritePlaylist?.wallpaperIds ?? [];
      }
      function selectedMembers() {
        return snapshot.lists?.find(list => list.id === snapshot.selected)?.wallpaperIds;
      }
      function createTile() {
        const tile = element("div", "studio-tile");
        tile.tabIndex = -1;
        tile.setAttribute("role", "group");
        const image = element("img");
        image.alt = "";
        image.decoding = "async";
        const art = element("span", "art");
        art.append(glyph("photo"), image);
        const kind = element("small");
        const title = element("strong");
        const mark = element("span", "mark");
        const hit = element("button", "tile-hit");
        const save = element("button", "save");
        hit.type = save.type = "button";
        save.appendChild(glyph("heart"));
        save.tabIndex = -1;
        hit.setAttribute("aria-keyshortcuts", "F");
        tile.append(art, kind, title, mark, hit, save);
        tile.parts = { image, kind, title, mark, hit, save };
        const warm = () => { if (tile.studioWallpaper?.canApply) hintWallpaper(tile.dataset.id); };
        tile.addEventListener("pointerenter", warm);
        tile.addEventListener("pointerleave", () => { if (!tile.matches(":focus-within")) hintWallpaper(null); });
        tile.addEventListener("focusin", warm);
        tile.addEventListener("focusout", () => { if (!tile.matches(":hover")) hintWallpaper(null); });
        tile.addEventListener("pointerdown", () => { tile.pressedId = tile.dataset.id; });
        tile.addEventListener("click", event => {
          const item = tile.studioWallpaper;
          if (!item?.canApply || (event.detail && tile.pressedId !== item.id)) return;
          clearTimeout(hintTimer);
          if (event.target === save) {
            toggleFavorite(item.id, save);
          } else if (editing && !favoritesOnly) {
            if (draft.querySelector("button[type=submit]").disabled) return;
            if (!editing.ids.has(item.id) && editing.ids.size >= 1000) {
              draftNote.textContent = "已选满 1000 张，请先移除一些壁纸。";
              return;
            }
            draftNote.textContent = "";
            if (!editing.ids.delete(item.id)) editing.ids.add(item.id);
            updateTileState(tile);
            feedback.textContent = "已选 " + editing.ids.size + " 张";
          } else void operation("apply", { id: item.id, title: item.title });
        });
        return tile;
      }
      function updateTileState(tile) {
        if (!tile) return;
        const item = tile.studioWallpaper;
        const { mark, hit, save } = tile.parts;
        const choosing = editing && !favoritesOnly;
        const current = item.id === snapshot.current?.id;
        const selected = choosing ? editing.ids.has(item.id) : current;
        const working = applyingId === item.id;
        tile.toggleAttribute("data-selected", selected);
        tile.toggleAttribute("data-current", current && !choosing && !working);
        tile.toggleAttribute("data-pending", working);
        hit.setAttribute("aria-pressed", String(selected));
        const note = !item.canApply ? "不可用" : working ? "应用中" : choosing ? selected ? "已选" : "" : current ? "使用中" : "";
        mark.hidden = !note;
        if (mark.textContent !== note) mark.textContent = note;
        save.hidden = Boolean(choosing) || !item.canApply;
        paintFavorite(item.id);
      }
      function bindTile(tile, item, index) {
        const same = tile.dataset.id === item.id;
        if (!same) tile.removeAttribute("data-located");
        const { image, title, kind, hit } = tile.parts;
        if (!same || (tile.studioHasCover && !item.cover)) {
          if (tile.dataset.id === hintedId) hintWallpaper(null);
          assignImage(image, null);
          tile.studioLoaded = false;
          tile.removeAttribute("data-no-cover");
          if (!same) {
            tile.parts.save.studioEndPulse?.();
            if (tile.matches(":focus-within")) grid.focus({ preventScroll: true });
          }
        }
        tile.studioWallpaper = item;
        tile.studioIndex = index;
        tile.studioHasCover = Boolean(item.cover);
        if (!same) tile.dataset.id = item.id;
        if (title.textContent !== item.title) title.textContent = item.title;
        const typeName = types[item.type] ?? "图片";
        if (kind.title !== typeName) {
          kind.title = typeName;
          kind.replaceChildren(glyph(item.type === "scene" ? "scene" : item.type === "video" ? "video" : "photo"));
        }
        hit.title = item.title + " · " + typeName + (item.canApply ? "" : " · 不可用");
        hit.setAttribute("aria-label", hit.title);
        hit.disabled = !item.canApply;
        hit.tabIndex = index === selectedIndex ? 0 : -1;
        tile.toggleAttribute("data-unavailable", !item.canApply);
        updateTileState(tile);
      }
      function layoutTiles(keepAnchor = false) {
        if (closed || gallery.hidden || grid.hidden) return;
        // Complete layout reads before changing the CSS tracks. A full redraw
        // otherwise forces the browser to reflow both old and new results.
        const { clientWidth, clientHeight, scrollTop } = grid;
        if (!clientWidth) return;
        const style = ownerWindow.getComputedStyle(grid);
        const em = parseFloat(style.fontSize);
        const visibleHeight = Math.max(1, clientHeight - (parseFloat(style.scrollPaddingBottom) || 0));
        const width = clientWidth - em * .4;
        const list = grid.hasAttribute("data-list");
        const stack = grid.hasAttribute("data-stack");
        const gap = em * .76;
        let columns = list ? 1 : Math.max(1, Math.floor((width + gap) / ((stack ? 13 : 10.35) * em + gap)));
        if (!list && !stack && columns === 1 && width >= em * 14 && clientHeight < width * 9 / 16 + 2.5 * em)
          columns = 2;
        const art = ((width - gap * (columns - 1)) / columns) * 9 / 16;
        const height = list ? em * 4.05 : stack ? art : art + em * 2.25;
        const pitch = Math.round(stack ? Math.max(2.85 * em, art * .46) : height + em * .43);
        const anchor = keepAnchor && metrics ? scrollTop / metrics.pitch * metrics.columns : null;
        grid.style.setProperty("--columns", String(columns));
        grid.style.setProperty("--pitch", pitch + "px");
        grid.style.setProperty("--tile-height", height + "px");
        metrics = { columns, pitch, visibleHeight, overlap: Math.max(0, height - pitch), height: clientHeight };
        if (anchor !== null) {
          const top = Math.round(anchor / columns * pitch);
          drawTiles(top);
          grid.scrollTop = top;
        } else drawTiles(scrollTop);
      }
      function drawTiles(top, force = true) {
        // Only keep the full grid for small collections. A filter returning
        // 100 results in a large collection must not grow the viewport pool.
        const small = matched.length <= 24 || (snapshot.items?.length ?? 0) <= 128;
        const canDraw = !closed && !gallery.hidden && !grid.hidden && metrics;
        if (!canDraw && !(small && !closed && matched.length <= 24)) return;
        const { columns, height, pitch, overlap } = metrics ?? { columns: 1, height: 0, pitch: 1, overlap: 0 };
        const rows = Math.ceil(matched.length / columns);
        const row = Math.max(0, Math.floor((top - overlap) / pitch));
        const span = Math.ceil((height + overlap) / pitch) + 1;
        const count = small ? rows : Math.min(rows, span + 4);
        const first = small ? 0 : Math.max(0, Math.min(row - 2, rows - count));
        const start = first * columns;
        const capacity = Math.min(matched.length, count * columns);
        const stop = Math.min(start + capacity, matched.length);
        if (!force && metrics?.row === row) return;
        if (metrics) metrics.row = row;
        if (canDraw) {
          grid.style.setProperty("--lead", (first * pitch + 3) + "px");
          grid.style.setProperty("--rows", String(Math.max(1, count)));
          grid.style.setProperty("--tail", ((rows - first - count) * pitch + overlap + 3) + "px");
        }
        // A ring of keyed slots keeps overlap rows intact while scrolling. CSS order
        // changes the visible origin without removing nodes from the live grid.
        while (pool.length > capacity) {
          const tile = pool.pop();
          if (tile.dataset.id === hintedId) hintWallpaper(null);
          tile.remove();
          if (spare.length >= 48) continue;
          assignImage(tile.parts.image, null);
          tile.studioWallpaper = null;
          tile.studioLoaded = false;
          tile.pressedId = null;
          tile.parts.save.studioEndPulse?.();
          spare.push(tile);
        }
        if (pool.length < capacity) {
          const batch = document.createDocumentFragment();
          while (pool.length < capacity) {
            const tile = spare.pop() ?? createTile();
            pool.push(tile);
            batch.appendChild(tile);
          }
          grid.appendChild(batch);
        }
        tiles.clear();
        visible.clear();
        for (let index = start; index < start + capacity; index++) {
          const tile = pool[index % capacity];
          if (index >= stop) {
            tile.hidden = true;
            assignImage(tile.parts.image, null);
            tile.studioLoaded = false;
            continue;
          }
          const item = matched[index];
          tiles.set(item.id, tile);
          if (tile.hidden) tile.hidden = false;
          const order = index - start;
          if (tile.studioOrder !== order) {
            tile.studioOrder = order;
            tile.style.order = String(order);
          }
          if (force || tile.studioWallpaper !== item || tile.studioIndex !== index) bindTile(tile, item, index);
          if (!item.cover) continue;
          const near = canDraw && !document.hidden && index >= (row - 1) * columns && index < (row + span + 1) * columns;
          if (!near) {
            if (tile.studioLoaded) assignImage(tile.parts.image, null);
            tile.studioLoaded = false;
            continue;
          }
          visible.add(item.id);
          if (!tile.studioLoaded && cache.has(item.id)) {
            const data = cache.get(item.id);
            remember(item.id, data);
            assignImage(tile.parts.image, data);
            tile.studioLoaded = true;
            tile.toggleAttribute("data-no-cover", !data);
          }
        }
        if (!canDraw) return;
        // Scrolling may recycle the tab stop. Leave one visible, enabled entry
        // so Tab and Shift+Tab both reach the viewport, even after a large jump.
        const from = row * columns;
        const end = Math.min(stop, (row + span) * columns);
        if (selectedIndex < from || selectedIndex >= end || !matched[selectedIndex]?.canApply) {
          const previous = tiles.get(matched[selectedIndex]?.id);
          if (previous) previous.parts.hit.tabIndex = -1;
          selectedIndex = from;
          while (selectedIndex < end && !matched[selectedIndex]?.canApply) selectedIndex++;
          if (selectedIndex < end) tiles.get(matched[selectedIndex].id).parts.hit.tabIndex = 0;
          else selectedIndex = Math.min(from, matched.length - 1);
        }
        grid.tabIndex = matched[selectedIndex]?.canApply ? -1 : 0;
        queueCovers();
      }
      function scheduleTiles() {
        if (closed || drawFrame || !metrics || gallery.hidden) return;
        if (!grid.contains(root.activeElement)) hintWallpaper(null);
        drawFrame = ownerWindow.requestAnimationFrame(() => {
          drawFrame = 0;
          if (metrics && !gallery.hidden && !grid.hidden) drawTiles(grid.scrollTop, false);
        });
      }
      const tileResize = new ownerWindow.ResizeObserver(() => layoutTiles(true));
      tileResize.observe(grid, { box: "border-box" });
      grid.addEventListener("scroll", scheduleTiles, { passive: true });
      grid.tabIndex = -1;
      grid.setAttribute("role", "group");
      grid.setAttribute("aria-label", "壁纸列表，方向键浏览，Enter 应用，F 收藏");
      grid.addEventListener("focusin", event => {
        const index = event.target.closest(".studio-tile")?.studioIndex;
        if (index == null || selectedIndex === index || !matched[index]) return;
        const previous = tiles.get(matched[selectedIndex]?.id);
        if (previous) previous.parts.hit.tabIndex = -1;
        selectedIndex = index;
        tiles.get(matched[index].id).parts.hit.tabIndex = 0;
      });
      grid.addEventListener("keydown", event => {
        if (event.ctrlKey || event.altKey || event.metaKey || !metrics || !matched.length) return;
        const index = event.target.closest(".studio-tile")?.studioIndex ?? selectedIndex;
        const item = matched[index];
        if (!item) return;
        if (event.key.toLowerCase() === "f" && (!editing || favoritesOnly) && item.canApply) {
          event.preventDefault();
          event.stopPropagation();
          if (!event.repeat) toggleFavorite(item.id, tiles.get(item.id)?.parts.save);
          return;
        }
        const { pitch, visibleHeight: height, columns } = metrics;
        const page = Math.max(1, Math.floor(height / pitch)) * columns;
        const target = { ArrowRight: index + 1, ArrowLeft: index - 1, ArrowDown: index + columns,
          ArrowUp: index - columns, PageDown: index + page, PageUp: index - page, Home: 0, End: matched.length - 1 }[event.key];
        if (target === undefined) return;
        event.preventDefault();
        event.stopPropagation();
        let next = Math.max(0, Math.min(matched.length - 1, target));
        const step = event.key === "End" ? -1 : event.key === "Home" || next > index ? 1 : -1;
        while (matched[next] && !matched[next].canApply) next += step;
        if (!matched[next]) return;
        const top = Math.floor(next / columns) * pitch;
        if (top < grid.scrollTop) grid.scrollTop = top;
        else if (top + pitch + metrics.overlap > grid.scrollTop + height)
          grid.scrollTop = Math.min(top, top + pitch + metrics.overlap - height + 3);
        drawTiles(grid.scrollTop, false);
        tiles.get(matched[next].id)?.parts.hit.focus({ preventScroll: true });
      });
      const searchText = new WeakMap();
      let ordered = [], sortedInventory, sortedBy;
      const names = new Intl.Collator("zh-CN", { sensitivity: "accent" });
      function libraryRows() {
        const rows = snapshot.items;
        if (!rows) return [];
        const galleryOrder = currentOrder();
        if (galleryOrder === "source" && scopeForView() !== "library") {
          const ids = favoritesOnly ? favoriteIds() : selectedMembers() ?? [];
          const index = new Map(rows.map(item => [item.id, item]));
          return [...new Set(ids)].map(id => index.get(id)).filter(Boolean);
        }
        if (sortedInventory === rows && sortedBy === galleryOrder) return ordered;
        sortedInventory = rows;
        sortedBy = galleryOrder;
        // Cache a view, preserving the source order for playlists and equal
        // timestamps. Search edits and status updates never sort a second time.
        if (sortedBy === "source" || (["newest", "oldest"].includes(sortedBy) && !rows.some(x => x.addedAt > 0)))
          return ordered = rows;
        const ranks = sortedBy === "kind" ? snapshot.typeRanks :
          sortedBy === "az" || sortedBy === "za" ? snapshot.nameRanks : null;
        if (Array.isArray(ranks) && ranks.length === rows.length) {
          const direction = sortedBy === "za" ? -1 : 1;
          return ordered = rows.map((_, i) => i).sort((a, b) => direction * (ranks[a] - ranks[b])).map(i => rows[i]);
        }
        ordered = rows.slice();
        ordered.sort((a, b) => {
          if (sortedBy === "az") return names.compare(a.title, b.title);
          if (sortedBy === "za") return names.compare(b.title, a.title);
          if (sortedBy === "kind") return names.compare(types[a.type] || a.type, types[b.type] || b.type);
          const l = a.addedAt || 0, r = b.addedAt || 0;
          return !l || !r ? Number(!l) - Number(!r) : sortedBy === "oldest" ? l - r : r - l;
        });
        return ordered;
      }
      function renderLibrary() {
        properties.setAttribute("aria-pressed", String(showingProperties));
        properties.hidden = favoritesOnly;
        sort.disabled = !snapshot.items;
        if (sort.value !== currentOrder()) sort.value = currentOrder();
        sort.hidden = showingProperties;
        compactTools.toggleAttribute("data-filtered", Boolean(type.value || rating.value || (!favoritesOnly && snapshot.selected)));
        collection.hidden = favoritesOnly || Boolean(editing) || showingProperties;
        details.hidden = !showingProperties;
        feedback.hidden = showingProperties;
        filters.hidden = viewport.hidden = grid.hidden = showingProperties;
        empty.hidden = true;
        if (showingProperties) {
          dropPosters();
          const item = snapshot.items?.find(row => row.id === snapshot.current?.id);
          details.replaceChildren(element("h3", "", snapshot.current?.title || "当前无壁纸"));
          if (item) details.append(element("p", "", [types[item.type], item.source === "workshop" ? "Wallpaper Engine" : "本地",
            item.live ? "支持实时渲染" : item.applyMode === "preview" ? "静态封面" : ""].filter(Boolean).join(" · ")));
          button(details, "调整取景与滤镜", () => setTab("play"), "tune");
          return;
        }
        // The manager exposes up to 5,000 projects. A closed library needs
        // neither the search index nor its individual card controls.
        if (gallery.hidden && (snapshot.items?.length ?? 0) > 24) return;
        const filter = search.value.trim().replace(/ {2,}/g, " ").toLocaleLowerCase();
        const typeFilter = type.value, ratingFilter = rating.value;
        const members = !editing && !favoritesOnly && selectedMembers() ? new Set(selectedMembers()) : null;
        const previousId = matched[selectedIndex]?.id;
        matched = libraryRows().filter(item => {
          if ((typeFilter && item.type !== typeFilter) || (ratingFilter && (item.rating || "unknown") !== ratingFilter) ||
              (favoritesOnly ? !marked.has(item.id) : members && !members.has(item.id))) return false;
          if (!filter) return true;
          if (!searchText.has(item)) searchText.set(item, item.title.replace(/ {2,}/g, " ").toLocaleLowerCase());
          return searchText.get(item).includes(filter);
        });
        const located = locatedId && (!members || members.has(locatedId)) && (!favoritesOnly || marked.has(locatedId)) && !editing && locatedId === snapshot.current?.id
          ? snapshot.items?.find(item => item.id === locatedId) : null;
        if (located && !matched.some(item => item.id === located.id)) matched.push(located);
        selectedIndex = matched.findIndex(item => item.canApply && item.id === previousId);
        if (selectedIndex < 0) selectedIndex = Math.max(0, matched.findIndex(item => item.canApply));
        if (snapshot.items) feedback.textContent = editing && !favoritesOnly ? "已选 " + editing.ids.size + " 张"
          : matched.length + " 张壁纸";
        if (!matched.length && snapshot.items) {
          empty.hidden = false;
          grid.hidden = true;
          clearFilter.hidden = !(filter || type.value || rating.value);
          reason.textContent = !clearFilter.hidden ? "没有符合条件的壁纸"
            : favoritesOnly ? "还没有收藏。点击壁纸右上角的心形即可收藏。"
            : members ? "此列表还没有壁纸，可在播放页编辑列表。" : "未找到可用的本地壁纸，请在 Studio 中添加壁纸。";
          drawTiles(0);
        } else if (gallery.hidden) drawTiles(0);
        else layoutTiles();
      }
      function syncOptions(select, options, selected) {
        if (!options) return;
        // Keep the open dropdown and native keyboard focus through a status poll.
        let index = 1;
        for (const { id, name } of options) {
          const option = select.options[index] ?? select.appendChild(element("option"));
          if (option.value !== id) option.value = id;
          if (option.textContent !== name) option.textContent = name;
          index++;
        }
        while (select.options.length > index) select.lastChild.remove();
        if (select.value !== (selected ?? "")) select.value = selected ?? "";
      }
      function paintLists() {
        const choice = queued.get("select")?.fields.id ?? snapshot.selected;
        syncOptions(lists, snapshot.lists, choice);
        syncOptions(galleryList, snapshot.lists, choice);
        allWallpapers.hidden = !choice;
        auto.checked = queued.get("auto")?.fields.enabled ?? Boolean(snapshot.rotating);
        autoText.data = snapshot.favoriteRotating ? "切换到列表轮播" : "自动轮播";
        edit.disabled = Boolean(editing) || !snapshot.selected;
        nextWallpaper.disabled = !(snapshot.canRotateStandard ??
          (snapshot.selected ? snapshot.lists?.find(list => list.id === snapshot.selected)?.wallpaperIds?.length
            : snapshot.items?.some(item => item.canApply)));
        auto.disabled = !auto.checked && nextWallpaper.disabled;
        const selectedList = snapshot.lists?.find(list => list.id === choice);
        const changedList = standardForm.dataset.playlist !== lists.value;
        if (changedList) {
          standardForm.dataset.playlist = lists.value;
          standardFields.save.removeAttribute("data-dirty");
        }
        if (!standardFields.save.hasAttribute("data-dirty")) {
          if (changedList || root.activeElement !== standardFields.minutes)
            standardFields.minutes.value = String(snapshot.standardMinutes ?? selectedList?.intervalMinutes ?? 5);
          if (changedList || root.activeElement !== standardFields.shuffle)
            standardFields.shuffle.value = String(Boolean(snapshot.standardShuffle ?? selectedList?.shuffle));
        }
        const favorites = snapshot.favoritePlaylist;
        favoriteAuto.checked = queued.get("favorite-auto")?.fields.enabled ?? Boolean(snapshot.favoriteRotating);
        favoriteAutoText.data = snapshot.rotating ? "切换到收藏轮播" : "收藏自动轮播";
        favoriteAuto.setAttribute("aria-label", favoriteAutoText.data);
        favoriteAuto.disabled = favoriteNext.disabled = !favorites?.wallpaperIds?.length;
        favoriteSave.disabled = !favorites;
        if (!favoriteSave.hasAttribute("data-dirty")) {
          if (root.activeElement !== favoriteMinutes) favoriteMinutes.value = String(favorites?.intervalMinutes ?? 5);
          if (root.activeElement !== favoriteShuffle) favoriteShuffle.value = String(Boolean(favorites?.shuffle));
        }
      }
      function cancelQueued(key) {
        const job = queued.get(key);
        queued.delete(key);
        job?.resolve(false);
      }
      function setTab(key) {
        if (activeTab === key) return;
        stopLocating();
        locatedId = null;
        closeHex();
        const showGallery = key === "library" || key === "favorites";
        if (!gallery.hidden && activeTab) {
          galleryViews.set(activeTab, { query: search.value, type: type.value, rating: rating.value,
            top: grid.scrollTop, index: selectedIndex });
          cancelQueued("apply");
          hintWallpaper(null);
          if (!showGallery) dropPosters();
          visible.clear();
        } else if (activeTab) scrollPositions.set(activeTab, controls.scrollTop);
        activeTab = key;
        if (showGallery) {
          favoritesOnly = key === "favorites";
          const view = galleryViews.get(key);
          showingProperties = false;
          search.value = view?.query ?? "";
          type.value = view?.type ?? "";
          rating.value = view?.rating ?? "";
        }
        if (key === "library") {
          collectionRow.insertBefore(autoLabel, expand);
          collection.appendChild(standardForm);
          setExpanded(expanded.library);
        } else if (key === "play") {
          rotationControls.insertBefore(autoLabel, nextWallpaper);
          rotation.insertBefore(standardForm, management);
          standardForm.hidden = false;
          decorate(newList, editing ? "继续编辑" : "新建", editing ? "edit" : "plus");
          edit.disabled = Boolean(editing) || !snapshot.selected;
        } else if (key === "favorites") setExpanded(expanded.favorites);
        collection.hidden = favoritesOnly || Boolean(editing);
        gallery.hidden = !showGallery;
        look.hidden = key !== "look";
        play.hidden = key !== "play";
        tabButtons.forEach((tab, position) => {
          const selected = key === tabEntries[position][0];
          tab.setAttribute("aria-selected", String(selected));
          tab.tabIndex = selected ? 0 : -1;
          if (selected) {
            tabs.style.setProperty("--tab-offset", (position * 100) + "%");
            tabEntries[position][2].setAttribute("aria-labelledby", tab.id);
          }
        });
        controls.hidden = showGallery;
        if (showGallery) {
          tools.hidden = false;
          favoriteControls.hidden = !favoritesOnly;
          draft.hidden = !editing || favoritesOnly;
          renderLibrary();
          const view = galleryViews.get(key);
          if (view) {
            grid.scrollTop = view.top;
            if (matched[view.index]?.canApply) selectedIndex = view.index;
            drawTiles(grid.scrollTop);
          } else if (grid.scrollTop) {
            grid.scrollTop = 0;
            drawTiles(0, false);
          }
        } else controls.scrollTop = scrollPositions.get(key) ?? 0;
      }
      function startEdit(list) {
        if (save.disabled) return;
        if (editing) { setTab("library"); draftName.focus(); return; }
        editing = { id: list?.id ?? "", editVersion: list?.editVersion, ids: new Set(list?.wallpaperIds ?? []) };
        save.textContent = "保存列表";
        draftNote.textContent = "";
        draftName.value = list?.name ?? "";
        draftName.readOnly = false;
        minutes.value = String(list?.intervalMinutes ?? 5);
        random.checked = Boolean(list?.shuffle);
        draft.hidden = false;
        showingProperties = false;
        setTab("library");
        renderLibrary();
        draftName.focus();
      }
      function operation(kind, fields = {}) {
        if (closed) return Promise.resolve(false);
        const key = kind === "widget" ? "widget:" + fields.id + ":" + fields.key : kind === "sort" ? "sort:" + fields.scope :
          ["favorite", "playlist-playback", "save"].includes(kind) ? kind + ":" + fields.id : kind;
        if (!pending) return execute(kind, fields);
        if (kind === "status" || (pending !== "status" &&
            ["next", "next-active", "favorite-next", "refresh"].includes(kind))) {
          return Promise.resolve(false);
        }
        if (queued.size >= 32 && !queued.has(key)) {
          if (kind === "favorite") {
            favoriteIntents.delete(fields.id);
            paintFavorite(fields.id);
          }
          detail.textContent = "还有操作在保存，请稍后再试。";
          return Promise.resolve(false);
        }
        cancelQueued(key);
        if (kind === "apply") {
          const previous = applyingId;
          applyingId = fields.id;
          updateTileState(tiles.get(previous));
          updateTileState(tiles.get(applyingId));
          detail.textContent = "正在准备 · " + fields.title;
        }
        return new Promise(resolve => queued.set(key, { kind, fields, resolve }));
      }
      function updateSnapshot(kind, result) {
        const previousId = snapshot.current?.id;
        const previousMembers = selectedMembers();
        const previousFavorites = favoriteIds();
        const previousOrder = currentOrder();
        const oldSelection = snapshot.selected;
        const updates = Object.fromEntries(Object.entries(result).filter(([, value]) => value !== null));
        if (Object.hasOwn(result, "selected")) updates.selected = result.selected;
        snapshot = { ...snapshot, ...updates };
        const favorites = favoriteIds();
        const favoritesChanged = favorites.length !== marked.size || favorites.some((id, i) => id !== previousFavorites[i]);
        if (favoritesChanged) marked = new Set(favorites);
        const members = selectedMembers();
        const listChanged = snapshot.selected !== oldSelection || members?.length !== previousMembers?.length ||
          members?.some((id, index) => id !== previousMembers[index]);
        const currentChanged = previousId !== snapshot.current?.id;
        if (kind === "refresh") {
          cache.clear();
          cacheChars = 0;
          coverEpoch++;
          delayed.clear();
          currentPoster = null;
          for (const tile of tiles.values()) tile.studioLoaded = false;
        } else if (currentChanged || !snapshot.current?.cover) currentPoster = null;
        const orderChanged = previousOrder !== currentOrder();
        if (Array.isArray(result.items) || listChanged || orderChanged || (showingProperties && currentChanged) ||
            (favoritesOnly && favoritesChanged)) {
          if (listChanged || orderChanged) grid.scrollTop = 0;
          renderLibrary();
        } else if (favoritesChanged) {
          for (const id of tiles.keys()) paintFavorite(id);
        }
        if (currentChanged) {
          updateTileState(tiles.get(previousId));
          updateTileState(tiles.get(snapshot.current?.id));
        }
      }
      async function execute(kind, fields) {
        if (closed) return false;
        pending = kind;
        if (kind !== "status") {
          skip.disabled = nextWallpaper.disabled = favoriteNext.disabled = reload.disabled = true;
          banner.setAttribute("aria-busy", "true");
          workspaceError = "";
          statusFailed = false;
          detail.removeAttribute("data-error");
          if (!wallpaperActions.has(kind)) {
            detail.setAttribute("data-wait", "");
            detail.textContent = kind === "list" ? "正在读取…" : "正在处理…";
          } else if (fields.title) detail.title = "正在准备 · " + fields.title;
        }
        if (kind === "apply") {
          applyingId = fields.id;
          updateTileState(tiles.get(applyingId));
        }
        try {
          // The long title is only needed for local progress feedback.
          const result = await send(kind, kind === "apply" ? { id: fields.id } : fields);
          if (closed) return false;
          if (kind === "status" && statusFailed) {
            workspaceError = "";
            statusFailed = false;
          }
          if (result && typeof result === "object") updateSnapshot(kind, result);
          return true;
        } catch (error) {
          if (!closed) {
            // A background poll must not replace an actionable command error.
            if (kind !== "status" || !workspaceError || statusFailed) {
              statusFailed = kind === "status";
              workspaceError = error.message || "未能更新壁纸，请重试。";
            }
          }
          else if (persistentActions.has(kind)) reportDeferredError(error);
          return false;
        } finally {
          pending = null;
          if (kind === "favorite" && !queued.has("favorite:" + fields.id)) favoriteIntents.delete(fields.id);
          if (!closed) {
            skip.disabled = reload.disabled = false;
            banner.removeAttribute("aria-busy");
            nextStatusCheck = Date.now() + 5500;
            const previous = applyingId;
            applyingId = queued.get("apply")?.fields.id ?? "";
            if (previous && previous !== applyingId) updateTileState(tiles.get(previous));
            if (kind === "favorite") paintFavorite(fields.id);
            paintCurrent();
            paintLists();
            paintWidgets();
            if (queued.size) {
              const [key, job] = queued.entries().next().value;
              queued.delete(key);
              void execute(job.kind, job.fields).then(job.resolve);
            } else {
              queueCovers();
              if (statusDirty) pollStatus();
            }
          }
        }
      }
      for (const control of [search, type, rating]) control.addEventListener("input", () => {
        locatedId = null;
        grid.scrollTop = 0;
        hintWallpaper(null);
        renderLibrary();
      });
      function dropPosters() {
        delayed.clear();
        for (const id of visible) {
          const tile = tiles.get(id);
          if (!tile) continue;
          assignImage(tile.parts.image, null);
          tile.studioLoaded = false;
        }
        visible.clear();
      }
      const resumeCovers = () => {
        if (document.hidden) {
          hintWallpaper(null);
          dropPosters();
        } else {
          if (!gallery.hidden) layoutTiles();
          queueCovers();
          pollStatus(true);
        }
      };
      document.addEventListener("visibilitychange", resumeCovers);
      setTab("play");
      void operation("list");
      return {
        pollStatus,
        refresh() {
          for (const { reset, rows } of groupResets) {
            reset.disabled = !rows.some(item => !item.control.disabled &&
              Number(item.control.value) !== (resetValues[item.key()] ?? 0));
          }
          if (!pending) paintCurrent();
        },
        destroy() {
          closed = true;
          clearTimeout(coverTimer);
          stopLocating();
          clearTimeout(locateTimer);
          clearTimeout(standardFields.save.studioTimer);
          clearTimeout(favoriteSave.studioTimer);
          if (drawFrame) ownerWindow.cancelAnimationFrame(drawFrame);
          document.removeEventListener("visibilitychange", resumeCovers);
          // Closing cancels a pending preview choice. Confirmed mutations retain
          // their order and are acknowledged before a newly opened view's list.
          for (const [key, job] of queued) {
            if (persistentActions.has(job.kind) && !destroyed) {
              queued.delete(key);
              void sendWorkspace({ operation: job.kind, ...job.fields }, () => !destroyed)
                .then(() => job.resolve(true), error => { reportDeferredError(error); job.resolve(false); });
            } else cancelQueued(key);
          }
          hintWallpaper(null);
          tileResize.disconnect();
          cache.clear();
          visible.clear();
          tiles.clear();
          pool.length = spare.length = 0;
          currentPoster = null;
          playback.replaceChildren(...advanced);
          editor.className = "glass-editor";
          regionDetails.appendChild(editor);
          controls.replaceChildren(...originals);
        },
      };
    }

    let state = {};
    let busy = false;
    // One write can be in flight. Keep the most recent intent for every independent setting.
    const pendingSettings = new Map();
    const livePreviews = new Map();
    const writes = new Map();
    function publishPreview() {
      if (destroyed || !onPreview) return;
      // The workspace lives in a shadow tree. Mirror its own backing without
      // inheriting a new filter through the Codex document on every input.
      const local = dockMode && host.getAttribute("data-studio-workspace-glass") === "on";
      const radius = local ? livePreviews.get("glass-blur")?.value : undefined;
      const gloss = local ? livePreviews.get("glass-gloss")?.value : undefined;
      panel.style.backdropFilter = radius === undefined ? "" : !radius ? "none" :
        `blur(${Math.min(18, Math.max(6, radius))}px) saturate(1.15)`;
      if (gloss === undefined) panel.style.removeProperty("--live-gloss");
      else panel.style.setProperty("--live-gloss", String(gloss / 100));
      const layers = [...pendingSettings.values(), ...livePreviews.values()];
      onPreview(layers.at(-1) ?? null, layers, livePreviews.size > 0);
    }
    let destroyed = false;
    let unsubscribe;
    let positionFrame = null;
    const ownerWindow = document.defaultView;
    function updateSurfaceGeometry() {
      positionFrame = null;
      sizeToolbarButton();
      positionSurface();
    }

    function scheduleSurfacePosition() {
      if (positionFrame !== null) return;
      if (!ownerWindow?.requestAnimationFrame) return updateSurfaceGeometry();
      positionFrame = ownerWindow.requestAnimationFrame(updateSurfaceGeometry);
    }

    function positionSurface() {
      positionToolbarHint?.();
      const window = document.defaultView;
      const surface = !menu.hidden ? menu : !panel.hidden ? panel : null;
      if (!window || !surface) return;
      const anchorBox = host.getBoundingClientRect();
      const inset = 6;
      const leftEdge = viewport?.offsetLeft ?? 0;
      const topEdge = viewport?.offsetTop ?? 0;
      const width = viewport?.width ?? window.innerWidth;
      const bottomEdge = topEdge + (viewport?.height ?? window.innerHeight);
      const scale = surface.currentCSSZoom || 1;
      const local = (length) => `${length / scale}px`;
      if (topLayer && dockMode && surface === panel && dockTarget) {
        const dock = dockTarget.getBoundingClientRect();
        const left = Math.max(leftEdge, dock.left);
        const top = Math.max(topEdge, dock.top);
        surface.style.left = local(left);
        surface.style.top = local(top);
        surface.style.width = local(Math.max(0, Math.min(dock.right, leftEdge + width) - left));
        surface.style.height = local(Math.max(0, Math.min(dock.bottom, bottomEdge) - top));
        surface.style.maxWidth = surface.style.maxHeight = "none";
        return;
      }
      if (topLayer && floatingWorkspace && surface === panel) {
        const size = Math.max(0, Math.min(538, width - inset * 2));
        const toolbarBottom = toolbarToggle?.closest('[data-app-shell-titlebar="true"]')?.getBoundingClientRect().bottom ?? anchorBox.bottom;
        const panelTop = Math.max(topEdge, toolbarBottom);
        surface.style.left = local(leftEdge + width - size - inset);
        surface.style.top = local(panelTop);
        surface.style.width = local(size);
        surface.style.height = local(Math.max(0, bottomEdge - panelTop - inset));
        surface.style.maxWidth = surface.style.maxHeight = "none";
        return;
      }
      if (topLayer) surface.style.width = surface.style.height = "";
      surface.style.maxWidth = local(Math.max(0, width - inset * 2));
      surface.style.top = topLayer ? local(anchorBox.bottom + (surface === menu ? 4 : 0)) : "";
      const below = Math.max(0, bottomEdge - surface.getBoundingClientRect().top - inset);
      const above = Math.max(0, anchorBox.top - topEdge - inset * 2);
      const useAbove = surface.scrollHeight * (surface.currentCSSZoom || 1) > below && above > below;
      surface.style.maxHeight = local(useAbove ? above : below);
      const bounds = surface.getBoundingClientRect();
      if (useAbove) surface.style.top = local((topLayer ? anchorBox.top : 0) - bounds.height - inset);
      const left = Math.max(leftEdge + inset,
        Math.min(anchorBox.left, leftEdge + width - bounds.width - inset));
      surface.style.left = local(topLayer ? left : left - anchorBox.left);
    }

    let floatingWorkspace = false;
    function setView(view) {
      releaseNextHint();
      closeHex();
      if (view !== "closed") refreshColor();
      if (livePreviews.size) {
        for (const control of panel.querySelectorAll?.('input[type="range"]') ?? []) control.editing = false;
        livePreviews.clear();
        publishPreview();
        refresh();
      }
      floatingWorkspace = topLayer && view === "workspace" && !dockTarget;
      dockMode = Boolean((view === "workspace" || (!onWorkspace && view === "panel")) && (dockTarget || floatingWorkspace));
      if (view === "workspace") view = "panel";
      if (topLayer) panelLayout(dockMode);
      for (const [surface, visible] of [[menu, view === "menu"], [panel, view === "panel"]]) {
        if (!visible && topLayer && surface.matches(":popover-open")) surface.hidePopover();
        surface.hidden = !visible;
        if (visible && topLayer && !surface.matches(":popover-open")) surface.showPopover();
      }
      if (deferredError && view !== "closed") {
        if (view === "menu") {
          menuWorkspaceStatus.textContent = deferredError;
          menuWorkspaceStatus.hidden = false;
        } else status.textContent = deferredError;
        deferredError = "";
      }
      dockTrigger?.setAttribute("aria-pressed", String(dockMode));
      trigger.setAttribute("aria-expanded", view === "closed" ? "false" : "true");
      positionSurface();
      positionActivity();
      if (view === "menu") openSettings.focus({ preventScroll: true });
      if (view === "panel") heading.focus({ preventScroll: true });
    }

    function refreshScheme() {
      const shell = document.documentElement?.getAttribute("data-dream-shell");
      if ((shell === "light" || shell === "dark") && host.getAttribute("data-studio-scheme") !== shell) {
        host.setAttribute("data-studio-scheme", shell);
      }
      for (const surface of [panel, menu]) surface.toggleAttribute?.("data-wallpaper", Boolean(shell));
    }

    function refreshHost() {
      if (destroyed) return;
      refreshDock();
      updateNotice.update(state.codexUpdate ?? state.preferences?.codexUpdate);
      refreshScheme();
    }

    function paintAccent(actions) {
      colorRow.hidden = !actions.includes("accent-color") || !state.wallpaperIdentity;
      if (editingColor && (colorRow.hidden || !currentPick(editingColor))) closeHex();
      if (colorRow.hidden) return;
      const pending = pendingSettings.get("accent-color")?.value;
      const mode = pendingSettings.get("palette-mode")?.value ?? state.paletteMode;
      const selected = pending >= 0 ? "#" + pending.toString(16).toUpperCase().padStart(6, "0") :
        pending == null && mode !== 1 && hexPattern.test(state.accentColor) ? state.accentColor.toUpperCase() : null;
      const colors = Array.isArray(state.swatches) ? state.swatches.slice(0, 5).filter(c => hexPattern.test(c)) : [];
      swatchRow.hidden = colors.length === 0;
      swatchButtons.forEach((chip, i) => {
        const hex = colors[i];
        chip.hidden = !hex;
        if (!hex) return;
        const picked = selected === hex;
        if (chip.value === hex && chip.getAttribute("aria-pressed") === String(picked)) return;
        if (chip.value !== hex) {
          chip.value = hex;
          chip.style.setProperty("--chip", hex);
          const n = parseInt(hex.slice(1), 16);
          chip.style.setProperty("--tick", (n >> 16) * 3 + ((n >> 8) & 255) * 6 + (n & 255) > 1480 ? "#111" : "#fff");
        }
        chip.setAttribute("aria-pressed", String(picked));
        chip.title = hex + (picked ? " · 再次点击恢复自动配色" : " · 设为此壁纸的主题色");
        chip.setAttribute("aria-label", chip.title);
      });
      const label = selected ?? "取色";
      decorate(colorChip, label, "dropper");
      if (selected) {
        colorChip.setAttribute("data-color", selected);
        colorChip.style.setProperty("--sample", selected);
      } else colorChip.removeAttribute("data-color");
      colorChip.title = "从壁纸取色或输入色值" + (selected ? " · 当前主题色 " + selected : "");
      colorChip.setAttribute("aria-label", colorChip.title);
      resetAccent.setAttribute("aria-disabled", String(!selected));
      resetAccent.tabIndex = selected ? 0 : -1;
    }

    // A native swatch does not move the titlebar or change the control set.
    // Do not measure Codex's layout immediately after changing inherited colors.
    function refreshColor() {
      if (destroyed) return;
      state = getState();
      refreshScheme();
      paintAccent(state.availableActions ?? []);
      if (!palette.control.editing) palette.paint(pendingSettings.get("palette-mode")?.value ?? state.paletteMode ?? 0);
      if (!panel.hidden || !menu.hidden) scheduleSurfacePosition();
    }

    function refresh() {
      if (destroyed) return;
      const next = getState();
      const switched = state.wallpaperIdentity && state.wallpaperIdentity !== next?.wallpaperIdentity;
      state = next && typeof next === "object" ? next : {};
      if (expectedIdentity && expectedIdentity === state.wallpaperIdentity) { endHandoff(); syncActivity(); }
      if (switched) {
        // Old optimistic layers and drafts belong to the previous picture.
        // Keep the independent playback and workspace settings in the queue.
        const scoped = kind => !["pause", "resume", "restore", "focus", "unfocus", "scene-fps", "scene-performance", "scene-resolution", "set-panel-scale"].includes(kind);
        for (const key of writes.keys()) if (scoped(key)) writes.delete(key);
        for (const key of pendingSettings.keys()) if (scoped(key)) pendingSettings.delete(key);
        livePreviews.clear();
        for (const cancel of cancelPictureEdits) cancel();
        publishPreview();
      }
      refreshHost();
      const glassEnabled = Boolean(pendingSettings.get("glass-enabled")?.value ?? state.glass?.enabled ?? true);
      host.setAttribute("data-studio-workspace-glass", glassEnabled && !state.focused ? "on" : "off");
      const actions = Array.isArray(state.availableActions) ? state.availableActions : [];
      paintAccent(actions);
      const pauseAction = state.paused ? "resume" : "pause";
      const focusAction = state.focused ? "unfocus" : "focus";
      decorate(pauseButton, state.paused ? "继续播放壁纸" : "暂停壁纸", state.paused ? "play" : "pause");
      pauseButton.disabled = busy || !actions.includes(pauseAction);
      decorate(focusButton, state.focused ? "退出专注模式" : "开启专注模式", "focus");
      focusButton.setAttribute("aria-pressed", String(Boolean(state.focused)));
      focusButton.disabled = busy || !actions.includes(focusAction);
      restoreButton.disabled = busy || !actions.includes("restore");
      for (const [item, kind, stored, fallback] of [
        [reveal, "set-reveal", state.reveal, 100],
        [transparency, "set-transparency", state.transparency, 30],
        [palette, "palette-mode", state.paletteMode, 0],
        [performanceMode, "scene-performance", state.scenePerformance, 0],
        [fps, "scene-fps", state.sceneFps, 60],
        [resolution, "scene-resolution", state.sceneResolution, 0],
        [scaling, "set-panel-scale", state.panelScale, 100],
        [fit, "set-fit", state.fit, 0],
        [zoom, "set-zoom", state.zoom, 100],
        [glass, "glass-enabled", Number(state.glass?.enabled ?? true), 1],
        [blur, "glass-blur", state.glass?.blur, 12],
        [gloss, "glass-gloss", state.glass?.gloss, 80],
        [glassSidebar, "glass-sidebar", Number(state.glass?.sidebar ?? false), 0],
        [glassTitlebar, "glass-titlebar", Number(state.glass?.titlebar ?? false), 0],
        [topFade, "glass-top-fade", Number(state.glass?.topFade ?? true), 1],
        [x, "set-x", Math.round((state.framing?.x ?? .5) * 100), 50],
        [y, "set-y", Math.round((state.framing?.y ?? .5) * 100), 50],
        ...effects.map(([item, field, fallback]) => [item, `effect-${field}`, state.effects?.[field], fallback]),
      ]) {
        const fitted = pendingSettings.get("set-fit")?.value ?? state.fit;
        item.control.disabled = !actions.includes(kind) || (["set-zoom", "set-x", "set-y"].includes(kind) && fitted === 1) ||
          (kind.startsWith("glass-") && kind !== "glass-enabled" && kind !== "glass-top-fade" && !glassEnabled);
        if (!item.control.editing) {
          const selected = pendingSettings.get(kind)?.value ?? stored;
          item.paint(kind === "set-zoom" && fitted === 1 ? 100 : selected ?? fallback,
            selected == null && kind === "set-transparency");
        }
      }
      const hint = [
        "根据设备能力和实时负载，自动调整场景画质与帧率。",
        "保留场景原始清晰度，尽量达到所选帧率。",
        "最高 1080p · " + Math.min(30, Number(fps.control.value)) + " FPS，兼顾流畅度和功耗。",
        "最高 720p · 15 FPS，减少场景渲染和编码开销。",
        "使用自定义的帧率和分辨率上限。",
      ][performanceMode.control.selectedIndex];
      if (performanceHint.textContent !== hint) performanceHint.textContent = hint;
      paintRegions();
      host.setAttribute("data-studio-scale", scaling.control.value);
      dockWorkspace?.refresh();
      positionSurface();
    }

    async function run(action, layers = typeof action === "object" ? [action] : []) {
      if (destroyed) return;
      const key = typeof action === "string" ? action : action.kind;
      if (!state.availableActions?.includes(key)) return;
      // A batch is one durable write, with one optimistic layer per field.
      // Discard older queued field writes, and order replacement batches after
      // unrelated edits. Acknowledgements can remove only their own layers.
      for (const layer of layers) {
        pendingSettings.set(layer.kind, layer);
        if (layer.kind !== key) writes.delete(layer.kind);
      }
      // Map.set alone keeps an old position. A repeated group toggle must
      // run after any intervening single-region reset (and vice versa).
      writes.delete(key);
      writes.set(key, { action, layers });
      publishPreview();
      if (busy) { refresh(); return; }
      busy = true;
      status.textContent = menuStatus.textContent = "";
      while (writes.size && !destroyed) {
        const [kind, { action: next, layers: sent }] = writes.entries().next().value;
        writes.delete(kind);
        refresh();
        try {
          await onAction(next);
        } catch {
          if (!writes.has(kind)) status.textContent = menuStatus.textContent = "操作未完成，请重试。";
        } finally {
          for (const layer of sent) {
            if (pendingSettings.get(layer.kind) === layer) pendingSettings.delete(layer.kind);
          }
          if (typeof next === "object") publishPreview();
        }
      }
      busy = false;
      refresh();
    }

    trigger.addEventListener("keydown", event => {
      if (event.key !== "ArrowDown" && event.key !== "ArrowUp") return;
      event.preventDefault();
      event.stopPropagation();
      setView("menu");
      if (event.key === "ArrowUp") [...menu.querySelectorAll("button:not(:disabled)")].at(-1)?.focus();
    });
    trigger.addEventListener("click", () => setView(menu.hidden && panel.hidden ? "menu" : "closed"));
    function onKeyDown(event) {
      if (event.key === "Escape" && (!menu.hidden || !panel.hidden)) {
        event.stopPropagation();
        if (editingColor) {
          event.preventDefault();
          closeHex();
          colorChip.focus({ preventScroll: true });
          return;
        }
        const origin = dockMode && dockTrigger ? dockTrigger : trigger;
        setView("closed");
        origin?.focus();
      }
    }
    function onPointerDown(event) {
      if (menu.hidden && panel.hidden) return;
      if (event.composedPath().includes(host) || event.composedPath().includes(dockHost)) return;
      if (!dockMode || floatingWorkspace || event.composedPath().includes(dockRow)) setView("closed");
    }
    root.addEventListener("keydown", onKeyDown);
    document.addEventListener("pointerdown", onPointerDown);
    if (dockChanges) document.addEventListener("visibilitychange", scheduleDock);
    document.defaultView?.addEventListener("resize", scheduleSurfacePosition);
    viewport?.addEventListener("resize", scheduleSurfacePosition);
    viewport?.addEventListener("scroll", scheduleSurfacePosition);
    const observer = document.defaultView?.ResizeObserver ? new document.defaultView.ResizeObserver(scheduleSurfacePosition) : null;
    const zoomObserver = document.defaultView?.MutationObserver ? new document.defaultView.MutationObserver(() => {
      const nextZoom = zoomToken(zoomFrame);
      if (nextZoom !== appliedZoom) {
        appliedZoom = nextZoom;
        sizeToolbarButton();
        positionSurface();
      }
    }) : null;
    const artObserver = document.defaultView?.MutationObserver ? new document.defaultView.MutationObserver(() => {
      if (!panel.hidden) refreshColor();
    }) : null;
    artObserver?.observe(document.documentElement, { attributes: true, attributeFilter: ["data-dream-art-ready"] });
    for (const element of [host, menu, panel]) observer?.observe(element);
    if (before) anchor.insertBefore(host, before);
    else anchor.appendChild(host);
    const api = {
      refresh,
      refreshColor,
      refreshHost,
      wallpaperTransfer,
      pollWorkspace: changed => dockWorkspace?.pollStatus(changed),
      isMounted: () => host.isConnected && host.parentElement === anchor,
      destroy() {
        if (destroyed) return;
        destroyed = true;
        releaseNextHint();
        if (transferTimer) clearTimeout(transferTimer);
        endHandoff();
        removeActivity();
        closeHex();
        writes.clear();
        pendingSettings.clear();
        livePreviews.clear();
        dockWorkspace?.destroy();
        document.removeEventListener("pointerdown", onPointerDown);
        if (dockChanges) document.removeEventListener("visibilitychange", scheduleDock);
        document.defaultView?.removeEventListener("resize", scheduleSurfacePosition);
        viewport?.removeEventListener("resize", scheduleSurfacePosition);
        viewport?.removeEventListener("scroll", scheduleSurfacePosition);
        if (positionFrame !== null) ownerWindow?.cancelAnimationFrame(positionFrame);
        if (dockFrame !== null) ownerWindow?.cancelAnimationFrame(dockFrame);
        dockChanges?.disconnect();
        observer?.disconnect();
        zoomObserver?.disconnect();
        artObserver?.disconnect();
        updateNotice.destroy();
        root.removeEventListener("keydown", onKeyDown);
        dismissToolbarHint?.();
        dockHost?.remove();
        if (topLayer) {
          for (const surface of [menu, panel]) if (surface.matches(":popover-open")) surface.hidePopover();
        }
        if (typeof unsubscribe === "function") unsubscribe();
        host.remove();
        mounted.delete(anchor);
      },
    };
    mounted.set(anchor, api);
    try {
      refresh();
      if (typeof subscribe === "function") unsubscribe = subscribe(refresh);
    } catch (error) {
      api.destroy();
      throw error;
    }
    return api;
  }

  global.createStudioAppearance = createStudioAppearance;
  global.createStudioCodexUpdateNotice = createStudioCodexUpdateNotice;
})(globalThis);
