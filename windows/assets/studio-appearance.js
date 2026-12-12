/* Codex Skin Studio appearance controls. The host owns all application state. */
(function (global) {
  "use strict";

  const mounted = new WeakMap();

  function createStudioCodexUpdateNotice(document, fallbackAnchor = null) {
    let host = null;
    let currentStatus = null;
    let nativeUpdatePresent = false;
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
        host?.remove(); host = null; return;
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
      host = document.createElement("div");
      host.setAttribute("data-codex-skin-studio-update", "");
      const root = host.attachShadow({ mode: "open" });
      const style = document.createElement("style");
      style.textContent = `
        :host { display:flex; position:relative; z-index:30; align-self:center; pointer-events:auto;
          color:var(--color-text-secondary,CanvasText); font:inherit; }
        * { box-sizing:border-box; } button { font:inherit; color:inherit; cursor:pointer; }
        .badge { display:grid; place-items:center; width:2.25rem; height:2.25rem; padding:0;
          border:0; border-radius:.5rem; background:transparent; }
        .badge svg { width:1.25rem; height:1.25rem; }
        .badge:hover,.badge[aria-expanded=true],.close:hover { background:color-mix(in srgb,currentColor 9%,transparent); }
        button:focus-visible { outline:2px solid currentColor; outline-offset:-2px; }
        .panel { position:fixed; inset:auto; z-index:2147482500; width:min(380px,calc(100vw - 72px));
          margin:0; font:400 .8125rem/1.5 system-ui,sans-serif; color:var(--color-text,CanvasText);
          max-height:calc(100vh - 16px); overflow:auto;
          padding:14px; border:1px solid color-mix(in srgb,currentColor 16%,transparent);
          border-radius:12px; background:var(--ds-auto-surface,Canvas); box-shadow:0 4px 16px #0002; }
        .panel[hidden] { display:none; } h2 { margin:0 30px 8px 0; font-size:15px; }
        p { margin:6px 0; } .close { position:absolute; top:8px; right:8px; border:0; border-radius:8px;
          background:transparent; padding:4px 8px; }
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
      badge.addEventListener("click", () => {
        if (panel.matches(":popover-open")) { panel.hidePopover(); badge.setAttribute("aria-expanded", "false"); return; }
        const rect = badge.getBoundingClientRect();
        panel.showPopover();
        const size = panel.getBoundingClientRect();
        panel.style.left = `${Math.max(8, Math.min(rect.right + 8, document.defaultView.innerWidth - size.width - 8))}px`;
        panel.style.top = `${Math.max(8, Math.min(rect.top, document.defaultView.innerHeight - size.height - 8))}px`;
        badge.setAttribute("aria-expanded", "true"); close.focus();
      });
      close.addEventListener("click", () => { panel.hidePopover(); badge.setAttribute("aria-expanded", "false"); badge.focus(); });
      panel.addEventListener("keydown", (event) => {
        if (event.key === "Escape") { panel.hidePopover(); badge.setAttribute("aria-expanded", "false"); badge.focus(); }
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
      destroy() { host?.shadowRoot?.querySelector(".panel")?.hidePopover(); host?.remove(); host = null; currentStatus = null; },
    };
  }

  function createStudioAppearance({ anchor, before = null, inMenubar = false, getState, onAction, onPreview, onWorkspace, onHint, subscribe }) {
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
    if (inMenubar) host.setAttribute("data-studio-menubar", "");
    const root = host.attachShadow({ mode: "open" });
    const updateNotice = createStudioCodexUpdateNotice(document, anchor);
    const viewport = document.defaultView?.visualViewport;
    const style = document.createElement("style");
    style.textContent = `
      :host { --studio-scale: 1; display: inline-flex; position: relative; align-self: center; flex: none;
        pointer-events: auto; -webkit-app-region: no-drag; font: inherit; color: inherit; }
      :host([data-studio-scale="85"]) { --studio-scale: .85; }
      :host([data-studio-scale="115"]) { --studio-scale: 1.15; }
      :host([data-studio-scale="130"]) { --studio-scale: 1.3; }
      :host([data-studio-scale="150"]) { --studio-scale: 1.5; }
      * { box-sizing: border-box; }
      button, select { font: inherit; color: inherit; cursor: pointer; }
      .trigger { border: 0; border-radius: .36em; padding: .36em .65em; background: transparent; white-space: nowrap; }
      :host([data-studio-menubar]) .trigger { border: 1px solid transparent; border-radius: .5rem;
        padding: .25rem .625rem; font-size: .875rem; font-weight: 400; line-height: 1; white-space: nowrap;
        color: var(--color-text-tertiary, currentColor); }
      .trigger:hover, .trigger[aria-expanded="true"] { background: color-mix(in srgb, currentColor 10%, transparent); }
      .surface { --studio-paper: #fff; --studio-ink: #202020; --studio-edge: #d5d5d5;
        position: absolute; z-index: 2147483000; top: 100%; left: 0;
        font-size: calc(.75rem * var(--studio-scale)); font-weight: 400; line-height: 1.5;
        width: 20em; padding: .333em; border: 1px solid var(--ds-wallpaper-separator, var(--studio-edge));
        border-radius: .67em;
        background: var(--ds-wallpaper-popup, var(--color-token-dropdown-background, var(--studio-paper)));
        color: var(--color-text-primary, var(--studio-ink)); color-scheme: light;
        box-shadow: 0 .5em 1.6em #0002, 0 .125em .4em #0001;
        overflow: auto; overscroll-behavior: contain; }
      .settings { width: 28em; }
      .surface:popover-open { position: fixed; inset: auto; margin: 0; }
      .settings[data-studio-docked] {
        width: auto; max-width: none; border: 0; border-radius: .85em 0 0 .85em;
        padding: 0; box-shadow: none; overflow: hidden;
      }
      .dock-content {
        display: flex; flex-direction: column; height: 100%; max-width: 37em;
        padding: .8em 1em; margin-inline: auto;
      }
      .dock-controls { min-height: 0; overflow-y: auto; overscroll-behavior: contain; padding: .15em; }
      .dock-heading {
        display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: .6em;
      }
      .dock-heading-actions, .studio-refresh-actions {
        display: inline-flex; align-items: stretch; gap: .55em; min-width: 0; max-width: 100%;
      }
      .dock-heading-actions { margin-inline-start: auto; }
      .dock-heading-actions .item, .studio-refresh-actions .item { min-width: 0; overflow-wrap: anywhere; }
      .dock-close { flex: none; white-space: nowrap; }
      .dock-content .dock-heading .dock-close:is(:hover, :focus-visible) {
        background: #bc3042; border-color: #bc3042; color: #fff;
      }
      @media (forced-colors: active) {
        .dock-content .dock-heading .dock-close:is(:hover, :focus-visible) {
          background: Highlight; border-color: Highlight; color: HighlightText;
        }
      }
      .settings[data-studio-docked] {
        --studio-outline: color-mix(in srgb, currentColor 13%, transparent);
        --studio-accent: var(--ds-wallpaper-accent, #598e91);
        --studio-reading: var(--studio-paper);
        background: var(--studio-paper);
        color: var(--studio-ink);
      }
      :host([data-studio-workspace-glass="on"]) .settings[data-studio-docked] {
        --studio-reading: color-mix(in srgb, var(--studio-paper) 39%, transparent);
        --studio-tint: color-mix(in srgb, var(--studio-paper) 96%, var(--studio-accent));
        background: linear-gradient(155deg,
          color-mix(in srgb, var(--studio-tint) 66%, transparent),
          color-mix(in srgb, var(--studio-paper) 78%, transparent));
        backdrop-filter: var(--ds-glass-filter, blur(clamp(6px, var(--ds-glass-blur, 12px), 18px)) saturate(1.22));
        box-shadow: inset 0 1px var(--ds-glass-highlight, #fff5);
      }
      .dock-content { max-width: 62em; gap: .75em; }
      .dock-heading { padding-bottom: .45em; border-bottom: 1px solid var(--studio-outline); }
      .dock-heading .heading { margin-left: 0; font-size: 1.2em; }
      .dock-content .item, .dock-content input:is([type=text], [type=number], [type=search]), .dock-content select {
        border: 1px solid var(--studio-outline); border-radius: .72em;
        background: color-mix(in srgb, var(--studio-paper) 70%, var(--studio-accent) 8%);
        color: inherit; min-height: 2.4em;
      }
      .dock-content .item { width: auto; text-align: center; }
      .dock-content .item:active { opacity: .7; }
      .studio-bar, .studio-filters, .studio-list-tools { display: flex; gap: .55em; flex-wrap: wrap; align-items: center; }
      .studio-list-tools > label { display: inline-flex; align-items: center; gap: .4em;
        white-space: nowrap; min-height: 2.4em; }
      .studio-list-tools input { font: inherit; }
      .studio-list-tools input[type=checkbox] { flex: none; width: 1em; height: 1em; margin: 0;
        accent-color: var(--studio-accent); }
      .studio-bar { background: color-mix(in srgb, var(--studio-accent) 9%, var(--studio-reading));
        border: 1px solid var(--studio-outline); border-radius: 1em; padding: .6em; }
      .studio-current-cover {
        display: block; flex: none; width: auto; height: auto; max-width: min(10em, 100%); max-height: 4.25em;
        border-radius: .6em; object-fit: contain;
      }
      .studio-current { flex: 1 0 min(8em, 100%); min-width: 0; }
      .studio-current strong { overflow: hidden; text-overflow: ellipsis; display: block; white-space: nowrap; }
      .studio-current small { opacity: .78; }
      .studio-tabs { display: flex; flex-wrap: wrap; gap: .3em; padding: .25em;
        background: color-mix(in srgb, var(--studio-accent) 7%, var(--studio-reading));
        border: 1px solid var(--studio-outline); border-radius: .9em; }
      .studio-tabs .item { flex: 1 1 4em; min-width: 0; padding-inline: .3em; white-space: nowrap; }
      .studio-bar .item, .studio-list-tools > :is(label, select, button), .studio-filters > :is(select, button) {
        max-width: 100%; }
      .studio-list-tools > label { flex-wrap: wrap; }
      .studio-tabs .item[aria-selected=true], .studio-filters .item[aria-pressed=true] {
        background: color-mix(in srgb, var(--studio-accent) 28%, var(--studio-paper));
        border-color: color-mix(in srgb, var(--studio-accent) 45%, transparent);
      }
      .studio-filters input { flex: 1 0 11em; min-width: 0; padding: .35em .6em; }
      .studio-gallery { min-height: 0; display: flex; flex-direction: column; gap: .65em; flex: 1; }
      .studio-gallery [role=status] { margin: 0; opacity: .8; }
      .studio-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(9.5em, 100%), 1fr));
        grid-auto-rows: max-content; gap: .65em; overflow: auto; align-content: start;
        overscroll-behavior: contain; padding: .12em; flex: 1; }
      .studio-tile { cursor: pointer; color: white; appearance: none; display: block; width: 100%;
        min-width: 0; text-align: left; padding: 0; background: #243744; position: relative;
        overflow: hidden; border: 1px solid var(--studio-outline); isolation: isolate; border-radius: .82em; }
      .studio-tile::after { pointer-events: none; content: ""; position: absolute; inset: 0;
        background: linear-gradient(transparent 40%, rgb(8 17 28 / .94)); }
      .studio-tile img { display: block; width: 100%; height: auto; aspect-ratio: 1.47; object-fit: cover; }
      .studio-tile strong, .studio-tile small { position: absolute; left: .55em; right: .55em; z-index: 1; }
      .studio-tile strong { bottom: .45em; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
      .studio-tile small { top: .45em; right: auto; background: #08101ac9; padding: .12em .4em; border-radius: .35em; }
      .studio-tile[aria-pressed=true] { border-color: var(--studio-accent);
        box-shadow: inset 0 0 0 1px var(--studio-accent); }
      .studio-grid[data-stack] { grid-auto-rows: 1.5em; row-gap: .15em; padding-bottom: 12em; }
      .studio-grid[data-stack] .studio-tile { align-self: start; }
      .studio-grid[data-stack] .studio-tile:focus-visible, .studio-grid[data-stack] .studio-tile:hover { z-index: 2; }
      .studio-grid[data-stack] .studio-tile::after {
        background: linear-gradient(rgb(8 17 28 / .9), rgb(8 17 28 / .05) 35%); }
      .studio-grid[data-stack] .studio-tile strong { top: .25em; right: 3.8em; bottom: auto; }
      .studio-grid[data-stack] .studio-tile small { top: .15em; left: auto; right: .35em; }
      .studio-grid[data-list] { grid-template-columns: 1fr; }
      .studio-grid[data-list] .studio-tile { height: 3.1em; color: inherit;
        background: color-mix(in srgb, var(--studio-accent) 9%, transparent); }
      .studio-grid[data-list] .studio-tile img { position: absolute; inset: 0; width: 4.2em; height: 100%; }
      .studio-grid[data-list] .studio-tile::after { display: none; }
      .studio-grid[data-list] .studio-tile strong { left: 4.9em; bottom: .65em; right: 5em; }
      .studio-grid[data-list] .studio-tile small { left: auto; right: .5em; top: .65em; color: white; }
      .studio-controls-group { border: 1px solid var(--studio-outline); border-radius: .9em; padding: .65em;
        margin-bottom: .75em; background: var(--studio-reading); }
      .studio-controls-group h3 { margin: .15em .5em .45em; font-size: 1em; }
      .studio-rotation { container-type: inline-size; }
      .studio-rotation h3 { margin-inline: 0; }
      .studio-rotation > .studio-list-tools { display: grid; align-items: stretch;
        grid-template-columns: minmax(0, 1.15fr) minmax(0, 1.25fr) repeat(3, minmax(0, 1fr)) minmax(0, 1.8fr);
        gap: .5em; }
      .studio-rotation > form.studio-list-tools { margin: .6em 0 0; }
      .studio-rotation > form > * { grid-column: span 2; }
      .studio-rotation .studio-list-tools > * { min-width: 0; margin: 0; box-sizing: border-box; }
      .studio-rotation .studio-list-tools > label { flex-wrap: nowrap; }
      .studio-rotation label input[type=number] { flex: 1; min-width: 0; box-sizing: border-box; }
      @container (max-width: 38em) {
        .studio-rotation > .studio-list-tools { grid-template-columns: repeat(3, minmax(0, 1fr)); }
        .studio-rotation > form > * { grid-column: auto; }
        .studio-rotation > form > label { grid-column: 1 / -1; }
      }
      @container (max-width: 25em) {
        .studio-rotation > .studio-list-tools { grid-template-columns: repeat(2, minmax(0, 1fr)); }
        .studio-rotation select[aria-label="导入 Steam 列表"] { grid-column: 1 / -1; }
      }
      @container (max-width: 15em) {
        .studio-rotation > .studio-list-tools { grid-template-columns: minmax(0, 1fr); }
      }
      .dock-content .setting input { accent-color: var(--studio-accent); }
      .studio-draft { padding: .65em; border: 1px solid var(--studio-outline); border-radius: .8em; }
      .studio-draft input[type=text] { flex: 1; min-width: 6em; padding: .3em .55em; }
      .studio-draft input[type=number] { width: 5em; }
      .studio-tile img { transition: opacity 140ms ease-out; }
      .studio-tile:active img { opacity: .75; transition-duration: 0ms; }
      @media (hover: hover) and (pointer: fine) {
        .studio-tile:hover { border-color: var(--studio-accent); }
      }
      @media (prefers-reduced-motion: reduce) { .studio-tile img { transition: none; } }
      details { margin: .35em .2em; border-top: 1px solid var(--ds-wallpaper-separator, #8885); }
      details > summary { cursor: pointer; padding: .55em .5em; }
      @media (prefers-color-scheme: dark) {
        :host(:not([data-studio-scheme])) .surface {
          --studio-paper: #242424; --studio-ink: #f1f1f1; --studio-edge: #4a4a4a; color-scheme: dark; }
      }
      :host([data-studio-scheme="dark"]) .surface {
        --studio-paper: #242424; --studio-ink: #f1f1f1; --studio-edge: #4a4a4a; color-scheme: dark; }
      [hidden] { display: none !important; }
      .item { display: block; width: 100%; padding: .4167em .75em; border: 0; border-radius: .417em;
        background: transparent; text-align: left; }
      .item:hover:not(:disabled), .item:focus-visible { background: color-mix(in srgb, currentColor 9%, transparent); }
      :is(.trigger, .item):active:not(:disabled) { opacity: .7; }
      :disabled { opacity: .48; cursor: default; }
      .separator { margin: .333em .25em; border: 0; border-top: 1px solid var(--ds-wallpaper-separator, #8885); }
      .heading { margin: .4em .7em .55em; font-weight: 600; }
      .setting { display: grid; grid-template-columns: minmax(0, 1fr) auto; align-items: center;
        gap: .18em .8em; padding: .38em .7em; min-width: 0; }
      .setting input { grid-column: 1 / -1; width: 100%; margin: 0; min-height: 1.5em;
        font: inherit; accent-color: var(--ds-wallpaper-accent, #617daf); }
      .setting select { max-width: 100%; padding: .2em .35em; border: 1px solid var(--ds-wallpaper-separator, #8885);
        border-radius: .35em; background: var(--studio-paper); }
      .value { opacity: .74; font-variant-numeric: tabular-nums; }
      .status { margin: .4em .7em; font-size: .9em; }
      .status:empty { display: none; }
      :is(button, input, select):focus-visible { outline: 2px solid Highlight; outline-offset: 2px; }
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

    function button(container, label, handler) {
      const item = document.createElement("button");
      item.type = "button";
      item.className = "item";
      item.textContent = label;
      item.addEventListener("click", handler);
      container.appendChild(item);
      return item;
    }

    function separator(container) {
      const line = document.createElement("hr");
      line.className = "separator";
      container.appendChild(line);
    }

    const openSettings = button(menu, "个性化设置", () => setView("panel"));
    const workspaceMenuButtons = [];
    const menuWorkspaceStatus = document.createElement("div");
    menuWorkspaceStatus.setAttribute("role", "status");
    menuWorkspaceStatus.hidden = true;
    function workspaceMenuButton(label, operation) {
      workspaceMenuButtons.push(button(menu, label, async () => {
        for (const control of workspaceMenuButtons) control.disabled = true;
        menuWorkspaceStatus.hidden = true;
        try {
          await onWorkspace({ operation });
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
      }));
    }
    if (onWorkspace) workspaceMenuButton("打开 Skin Studio", "show");
    separator(menu);
    const pauseButton = button(menu, "暂停壁纸", () => run(state.paused ? "resume" : "pause"));
    if (onWorkspace) workspaceMenuButton("下一张壁纸", "next-active");
    const focusButton = button(menu, "专注模式", () => run(state.focused ? "unfocus" : "focus"));
    if (onWorkspace) menu.appendChild(menuWorkspaceStatus);
    separator(menu);
    const restoreButton = button(menu, "恢复官方外观", () => run("restore"));
    if (onWorkspace) {
      separator(menu);
      button(menu, "壁纸工作区", () => setView("workspace"));
    }
    const heading = document.createElement("div");
    heading.className = "heading";
    heading.id = "studio-panel-heading";
    heading.textContent = "个性化设置";
    heading.tabIndex = -1;
    heading.setAttribute("role", "heading");
    heading.setAttribute("aria-level", "2");
    panel.appendChild(heading);
    function setting(label, kind, { options, min = 0, max = 100, unit = "%", container = panel } = {}) {
      const row = document.createElement("label");
      row.className = "setting";
      const title = document.createElement("span");
      title.textContent = label;
      row.appendChild(title);
      const control = document.createElement(options ? "select" : "input");
      control.setAttribute("aria-label", label);
      control.setAttribute("data-setting", kind);
      const value = document.createElement("span");
      value.className = "value";
      value.setAttribute("aria-hidden", "true");
      if (options) {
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
        control.addEventListener("input", () => {
          control.editing = true;
          value.textContent = `${control.value}${unit}`;
          if (!busy) onPreview?.({ kind, value: Number(control.value) });
        });
        control.addEventListener("blur", () => {
          if (control.editing) onPreview?.(null);
          control.editing = false;
          refresh();
        });
        row.appendChild(value);
      }
      control.addEventListener("change", () => {
        control.editing = false;
        void run({ kind, value: Number(control.value) });
      });
      row.appendChild(control);
      container.appendChild(row);
      return { control, value, unit };
    }
    const reveal = setting("壁纸透出程度", "set-reveal");
    const fit = setting("壁纸适配", "set-fit", { options: [[0, "填满窗口"], [1, "完整显示"]] });
    const zoom = setting("壁纸缩放", "set-zoom", { min: 100, max: 300 });
    separator(panel);
    const transparency = setting("面板透明度", "set-transparency");
    const palette = setting("界面配色", "palette-mode", {
      options: [[0, "随壁纸"], [1, "跟随 Codex"], [2, "浅色"], [3, "深色"]],
    });
    const scaling = setting("外观弹窗缩放", "set-panel-scale", {
      options: [85, 100, 115, 130, 150].map((percent) => [percent, `${percent}%`]),
    });
    separator(panel);
    const glass = setting("液态玻璃", "glass-enabled", { options: [[1, "开启"], [0, "关闭"]] });
    const blur = setting("雾化", "glass-blur", { max: 24, unit: " px" });
    const gloss = setting("边缘高光", "glass-gloss");
    const glassSidebar = setting("侧栏玻璃", "glass-sidebar", { options: [[0, "关闭"], [1, "开启"]] });
    const glassTitlebar = setting("顶栏玻璃", "glass-titlebar", { options: [[0, "关闭"], [1, "开启"]] });
    const playback = document.createElement("details");
    const playbackLabel = document.createElement("summary");
    playbackLabel.textContent = "更多播放设置";
    playback.appendChild(playbackLabel);
    panel.appendChild(playback);
    playback.addEventListener("toggle", () => positionSurface());
    const x = setting("水平位置", "set-x", { container: playback });
    const y = setting("垂直位置", "set-y", { container: playback });
    const fps = setting("场景播放帧率", "scene-fps", { container: playback, options: [[15, "15 FPS"], [30, "30 FPS"], [60, "60 FPS"]] });
    const effects = [
      ["模糊", "blur", { max: 24, unit: " px" }, 0],
      ["亮度", "brightness", { min: 25, max: 175 }, 100],
      ["对比度", "contrast", { min: 50, max: 150 }, 100],
      ["饱和度", "saturation", { max: 200 }, 100],
      ["暗化", "dim", { max: 80 }, 0],
      ["水平翻转", "flip", { options: [[0, "关闭"], [1, "开启"]] }, 0],
    ].map(([label, field, options, fallback]) =>
      [setting(label, `effect-${field}`, { ...options, container: playback }), field, fallback]);
    separator(panel);
    const status = document.createElement("p");
    status.className = "status";
    status.setAttribute("role", "status");
    panel.appendChild(status);
    const menuStatus = document.createElement("p");
    menuStatus.className = "status";
    menuStatus.setAttribute("role", "status");
    menu.appendChild(menuStatus);
    const returnButton = button(panel, "返回", () => setView("menu"));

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

    function refreshDock() {
      const found = getRightDock();
      dockRow = found?.row ?? null;
      const nextToggle = topLayer && document.querySelectorAll ? [...document.querySelectorAll(
        '[data-app-shell-titlebar="true"] [data-app-shell-header-slot="end"] button[data-app-shell-workspace-layout-toggle]'
      )].find(control => control.getBoundingClientRect().width > 0) ?? null : null;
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
      if (nextAnchor !== dockAnchor || (nextAnchor && !dockHost?.isConnected)) {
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
            :host([data-studio-toolbar]) { position: relative; margin-inline-end: 0; }
            :host([data-studio-toolbar]) button { display: grid; place-items: center;
              width: var(--studio-toolbar-size, 1.75rem); height: var(--studio-toolbar-size, 1.75rem);
              padding: 0; border-radius: var(--studio-toolbar-radius, 9999px);
              color: var(--color-text, currentColor); background: transparent; border-color: transparent; }
            :host([data-studio-toolbar]) button:is(:hover, [aria-pressed="true"]) {
              background: var(--color-background-secondary-ghost-hover, color-mix(in srgb, currentColor 10%, transparent)); }
            :host([data-studio-toolbar]) button:focus-visible {
              outline: 2px solid var(--color-ring, Highlight); outline-offset: -2px; }
            .toolbar-hint { position: fixed; inset: auto; margin: 0; border: 0; box-sizing: border-box; pointer-events: none;
              width: max-content; padding: .25rem .65rem; border-radius: 999px; text-align: center;
              font-family: inherit; font-size: .75rem; font-weight: 500; line-height: 1.35;
              background: var(--ds-wallpaper-popup, var(--color-token-dropdown-background, Canvas));
              color: var(--color-text-primary, CanvasText); }
            @media (prefers-reduced-motion: no-preference) {
              .toolbar-hint:popover-open { animation: toolbar-hint-in 110ms ease-out; }
              @keyframes toolbar-hint-in { from { opacity: 0; } to { opacity: 1; } }
            }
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
            path.setAttribute("d", "M2 11.5l3.7-3.7 2.8 2.8 1.7-1.7 3.8 3.6");
            const frame = document.createElementNS(namespace, "rect");
            for (const [name, value] of Object.entries({ x: "1.5", y: "2.5", width: "13", height: "11", rx: "1.5" })) frame.setAttribute(name, value);
            const sun = document.createElementNS(namespace, "circle");
            for (const [name, value] of Object.entries({ cx: "10.8", cy: "5.7", r: ".85", fill: "currentColor", stroke: "none" })) sun.setAttribute(name, value);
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
              const inset = 4;
              const left = viewport?.offsetLeft ?? 0;
              const top = viewport?.offsetTop ?? 0;
              const width = viewport?.width ?? document.defaultView.innerWidth;
              const height = viewport?.height ?? document.defaultView.innerHeight;
              hint.style.maxWidth = localPixels(hint, Math.max(0, width - inset * 2));
              const tip = hint.getBoundingClientRect();
              const x = Math.max(left + inset, Math.min(box.left + (box.width - tip.width) / 2, left + width - tip.width - inset));
              const above = box.top - tip.height - inset;
              const below = Math.min(box.bottom + inset, top + height - tip.height - inset);
              hint.style.left = localPixels(hint, x);
              hint.style.top = localPixels(hint, Math.max(top + inset, above >= top + inset ? above : below));
            };
            dismissToolbarHint = hideHint;
            control.addEventListener("pointerenter", event => {
              if (event.pointerType === "touch") return;
              clearTimeout(hintTimer);
              hintTimer = setTimeout(showHint, 320);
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
    }

    function panelLayout(docked) {
      panel.toggleAttribute?.("data-studio-docked", docked);
      if (docked === Boolean(dockControls)) return;
      if (docked) {
        const children = [...panel.children];
        const body = document.createElement("div");
        body.className = "dock-content";
        const header = document.createElement("div");
        header.className = "dock-heading";
        heading.textContent = "壁纸设置";
        const headingActions = document.createElement("div");
        headingActions.className = "dock-heading-actions";
        const close = button(headingActions, "关闭", () => { setView("closed"); dockTrigger?.focus(); });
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
        heading.textContent = "个性化设置";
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
      const banner = element("div", "studio-bar");
      const cover = element("img", "studio-current-cover");
      cover.alt = "";
      cover.hidden = true;
      const current = element("div", "studio-current");
      const title = element("strong", "", "当前壁纸");
      const detail = element("small", "", "正在读取…");
      current.append(title, detail);
      banner.append(cover, current);
      const pause = button(banner, "暂停壁纸", () => run(state.paused ? "resume" : "pause"));
      const skip = button(banner, "下一张", () => void operation("next-active"));
      skip.setAttribute("aria-label", "下一张壁纸");
      const clear = button(headingActions, "清除壁纸", () => void operation("clear"));
      clear.disabled = true;
      headingActions.insertBefore(clear, close);
      const refreshActions = element("div", "studio-refresh-actions");
      banner.appendChild(refreshActions);
      button(refreshActions, "刷新", () => void operation("refresh"));
      const favorite = button(refreshActions, "♡ 收藏", () => {
        const item = snapshot.current;
        if (item?.canFavorite) void operation("favorite", { id: item.id, enabled: !item.favorite });
      });
      favorite.disabled = true;
      const tabs = element("div", "studio-tabs");
      tabs.setAttribute("role", "tablist");
      tabs.setAttribute("aria-label", "壁纸工作区");
      const gallery = element("div", "studio-gallery");
      const tools = element("div", "studio-filters");
      const properties = button(tools, "壁纸属性", () => {
        showingProperties = !showingProperties;
        renderLibrary();
      });
      button(tools, "Steam 创意工坊", () => void operation("workshop"));
      const filters = element("div", "studio-filters");
      const search = element("input");
      search.type = "search";
      search.placeholder = "搜索本地壁纸";
      search.setAttribute("aria-label", "搜索本地壁纸");
      filters.appendChild(search);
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
      collection.append(element("h3", "", "播放列表与自动轮播"), collectionRow);
      const allWallpapers = button(collectionRow, "全部", () => {
        if (snapshot.selected) void operation("select", { id: "" });
      });
      const galleryList = choose(collectionRow, "图库播放列表", [["", "全部"]]);
      galleryList.addEventListener("change", () => void operation("select", { id: galleryList.value }));
      const type = choose(filters, "壁纸类型", [["", "全部类型"], ...Object.entries(types)]);
      const rating = choose(filters, "内容分级", [["", "全部分级"], ["everyone", "全年龄"],
        ["pg13", "PG-13"], ["mature", "成人级"], ["", "未标注"]]);
      rating.lastChild.value = "unknown";
      const grid = element("div", "studio-grid");
      const view = button(filters, "列表", () => {
        const list = !grid.hasAttribute("data-list");
        grid.toggleAttribute("data-list", list);
        grid.removeAttribute("data-stack");
        view.textContent = list ? "卡片" : "列表";
        view.setAttribute("aria-pressed", String(list));
        stack.setAttribute("aria-pressed", "false");
      });
      view.setAttribute("aria-pressed", "false");
      view.setAttribute("aria-label", "切换列表和卡片视图");
      const stack = button(filters, "叠放", () => {
        const enabled = !grid.hasAttribute("data-stack");
        grid.toggleAttribute("data-stack", enabled);
        grid.removeAttribute("data-list");
        stack.setAttribute("aria-pressed", String(enabled));
        view.setAttribute("aria-pressed", "false");
        view.textContent = "列表";
      });
      stack.setAttribute("aria-pressed", "false");
      const feedback = element("p", "", "正在扫描本地壁纸…");
      feedback.setAttribute("role", "status");
      const details = element("div", "studio-controls-group");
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
      minutes.setAttribute("aria-label", "切换间隔（分钟）");
      const random = element("input");
      random.type = "checkbox";
      const randomLabel = element("label", "", "随机顺序");
      randomLabel.prepend(random);
      draft.append(draftName, minutes, randomLabel);
      const save = element("button", "item", "保存列表");
      save.type = "submit";
      draft.appendChild(save);
      button(draft, "取消", () => { editing = null; draft.hidden = true; renderLibrary(); });
      draft.addEventListener("submit", async (event) => {
        event.preventDefault();
        if (!editing) return;
        if (await operation("save", { id: editing.id, ids: [...editing.ids], name: draftName.value,
          minutes: Number(minutes.value), shuffle: random.checked })) {
          editing = null;
          draft.hidden = true;
          setTab("play");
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
        form.addEventListener("submit", event => {
          event.preventDefault();
          if (form.reportValidity()) commit({ minutes: Number(minutes.value), shuffle: shuffle.value === "true" });
        });
        return { minutes, shuffle, save };
      }
      const { minutes: favoriteMinutes, shuffle: favoriteShuffle, save: favoriteSave } =
        playbackFields(favoriteControls, "收藏", values => void operation("favorite-playback", values));
      gallery.append(collection, tools, favoriteControls, draft, filters, details, grid, feedback);
      const look = element("div", "");
      const play = element("div", "");
      const group = (parent, label, rows = []) => {
        const block = element("section", "studio-controls-group");
        block.append(element("h3", "", label), ...rows.map(({ control }) => control.parentElement));
        parent.appendChild(block);
        return block;
      };
      group(look, "主题与界面", [palette, transparency, scaling]);
      group(look, "玻璃材质", [glass, blur, gloss, glassSidebar, glassTitlebar]);
      const rotation = group(play, "播放列表与自动轮播");
      rotation.classList.add("studio-rotation");
      const rotationControls = element("div", "studio-list-tools");
      rotation.appendChild(rotationControls);
      const standardForm = element("form", "studio-list-tools");
      rotation.appendChild(standardForm);
      const standardFields = playbackFields(standardForm, "列表", values =>
        void operation("playlist-playback", { ...values, id: lists.value }));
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
      const nextWallpaper = button(rotationControls, "下一张", () => void operation("next"));
      button(rotationControls, "新建", () => startEdit(null));
      const edit = button(rotationControls, "编辑", () => startEdit(snapshot.lists?.find(list => list.id === lists.value)));
      const imports = choose(rotationControls, "导入 Steam 列表", [["", "导入 Steam 列表"]]);
      imports.addEventListener("change", () => { if (imports.value) void operation("import", { id: imports.value }); });
      group(play, "实时渲染", [fps]);
      group(play, "画面滤镜", effects.slice(0, 4).map(([row]) => row));
      group(play, "构图与适配", [fit, zoom, x, y, effects[5][0]]);
      group(play, "明暗与透出", [reveal, effects[4][0]]);
      controls.replaceChildren(look, play);
      controls.before(banner, tabs);
      body.append(gallery, status);
      gallery.id = "studio-page-library";
      look.id = "studio-page-look";
      play.id = "studio-page-play";
      const tabEntries = [
        ["play", "播放", play], ["look", "外观", look],
        ["favorites", "收藏", gallery], ["library", "壁纸库", gallery],
      ];
      const tabButtons = tabEntries.map(([key, label]) => button(tabs, label, () => setTab(key)));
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
      let snapshot = {};
      let editing = null;
      let showingProperties = false;
      let favoritesOnly = false;
      let visibleCollection = false;
      let closed = false;
      let pending = false;
      let pendingSelection = null;
      let nextStatusCheck = 0;
      let serial = Promise.resolve();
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
        if (id === hintedId || editing && !favoritesOnly) return;
        hintTimer = setTimeout(() => {
          hintedId = id;
          onHint?.(id);
        }, 350);
      }
      const cache = new Map();
      const tiles = new Map();
      const visible = new Set();
      const observer = typeof IntersectionObserver === "function" ? new IntersectionObserver((entries) => {
        for (const entry of entries) {
          if (entry.isIntersecting) visible.add(entry.target.dataset.id);
          else visible.delete(entry.target.dataset.id);
        }
        queueCovers();
      }, { root: grid, rootMargin: "90px" }) : null;
      function send(operation, fields = {}) {
        const job = serial.then(() => closed ? null : onWorkspace({ operation, ...fields }));
        serial = job.catch(() => {});
        return job;
      }
      function queueCovers() {
        if (coverTimer || loadingCovers || closed) return;
        coverTimer = setTimeout(async () => {
          coverTimer = null;
          if (closed || pending) return;
          const current = snapshot.current?.cover ? snapshot.current.id : null;
          const ids = [...new Set([current, ...visible])].filter(id => id && !cache.has(id)).slice(0, 10);
          if (!ids.length) return;
          loadingCovers = true;
          try {
            const request = current && ids.includes(current) ? { ids, currentId: current } : { ids };
            const loaded = await send("covers", request) ?? {};
            if (closed) return;
            for (const id of ids) cache.set(id, loaded[id] || "");
            for (const id of ids) {
              const data = cache.get(id);
              const thumb = tiles.get(id)?.querySelector("img");
              if (data && thumb && thumb.getAttribute("src") !== data) thumb.src = data;
            }
            paintCurrent();
          } catch { return; }
          finally { loadingCovers = false; }
          queueCovers();
        }, 80);
      }
      function paintCurrent() {
        const item = snapshot.current;
        title.textContent = item?.title || "当前无壁纸";
        const mode = item?.mode === "scene-live" ? "实时渲染" : item?.mode === "preview" ? "静态预览" : item?.type;
        detail.textContent = [mode, state.paused ? "已暂停" : item?.title ? "已应用" : ""].filter(Boolean).join(" · ");
        pause.textContent = state.paused ? "继续播放壁纸" : "暂停壁纸";
        const hasWallpaper = Boolean(item?.title && item.title !== "无壁纸");
        const rotating = snapshot.rotating || snapshot.favoriteRotating;
        clear.textContent = rotating ? (hasWallpaper ? "清除壁纸并停止轮播" : "停止轮播") : "清除壁纸";
        clear.disabled = !hasWallpaper && !rotating;
        const favoriteLabel = item?.favorite ? "♥ 已收藏" : "♡ 收藏";
        if (favorite.textContent !== favoriteLabel) favorite.textContent = favoriteLabel;
        favorite.disabled = !item?.canFavorite;
        favorite.setAttribute("aria-pressed", String(Boolean(item?.favorite)));
        favorite.setAttribute("aria-label", item?.favorite ? "取消收藏当前壁纸" : "收藏当前壁纸");
        const image = cache.get(item?.id);
        cover.hidden = !image;
        if (image && cover.getAttribute("src") !== image) cover.src = image;
        else if (!image) cover.removeAttribute("src");
      }
      function favoriteIds() {
        return snapshot.favoritePlaylist?.wallpaperIds ?? [];
      }
      function selectedMembers() {
        return snapshot.lists?.find(list => list.id === snapshot.selected)?.wallpaperIds;
      }
      function includeInCollection(item, favorites, members) {
        return favoritesOnly ? favorites.has(item.id) : !members || members.has(item.id);
      }
      function renderLibrary() {
        properties.setAttribute("aria-pressed", String(showingProperties));
        collection.hidden = favoritesOnly || Boolean(editing) || showingProperties;
        details.hidden = !showingProperties;
        filters.hidden = grid.hidden = showingProperties;
        if (showingProperties) {
          const item = snapshot.items?.find(row => row.id === snapshot.current?.id);
          details.replaceChildren(element("h3", "", snapshot.current?.title || "当前无壁纸"));
          if (item) details.append(element("p", "", [types[item.type], item.source === "workshop" ? "Steam 创意工坊" : "本地",
            item.live ? "支持实时渲染" : item.applyMode === "preview" ? "静态封面" : ""].filter(Boolean).join(" · ")));
          button(details, "调整取景与滤镜", () => setTab("play"));
          return;
        }
        const filter = search.value.trim().toLocaleLowerCase();
        const favorites = new Set(favoriteIds());
        const idsInList = selectedMembers();
        const members = !editing && idsInList ? new Set(idsInList) : null;

        const items = (snapshot.items ?? []).filter(item =>
          (!type.value || item.type === type.value) && (!rating.value || (item.rating || "unknown") === rating.value) &&
          includeInCollection(item, favorites, members) &&
          item.title.toLocaleLowerCase().includes(filter));
        const ids = new Set(items.map(item => item.id));
        for (const [id, tile] of tiles) {
          if (ids.has(id)) continue;
          observer?.unobserve(tile);
          visible.delete(id);
          tiles.delete(id);
          tile.remove();
        }
        for (let index = 0; index < items.length; index++) {
          const item = items[index];
          let tile = tiles.get(item.id);
          const created = !tile;
          if (!tile) {
            tile = element("button", "studio-tile");
            tile.type = "button";
            tile.dataset.id = item.id;
            const image = element("img");
            image.alt = "";
            image.decoding = "async";
            tile.append(image, element("small"), element("strong"));
            tile.addEventListener("pointerenter", () => {
              if (tile.studioWallpaper?.canApply) hintWallpaper(tile.studioWallpaper.id);
            });
            tile.addEventListener("pointerleave", () => {
              if (!tile.matches(":focus")) hintWallpaper(null);
            });
            tile.addEventListener("focus", () => {
              if (tile.studioWallpaper?.canApply) hintWallpaper(tile.studioWallpaper.id);
            });
            tile.addEventListener("blur", () => {
              if (!tile.matches(":hover")) hintWallpaper(null);
            });
            tile.addEventListener("click", () => {
              clearTimeout(hintTimer);
              const selected = tile.studioWallpaper;
              if (editing && !favoritesOnly) {
                if (!editing.ids.delete(selected.id)) editing.ids.add(selected.id);
                tile.setAttribute("aria-pressed", String(editing.ids.has(selected.id)));
                feedback.textContent = `已选 ${editing.ids.size} 张`;
              } else void operation("apply", { id: selected.id, title: selected.title });
            });
            tiles.set(item.id, tile);
          }
          tile.studioWallpaper = item;
          tile.title = item.title;
          tile.disabled = !item.canApply;
          const selected = String(editing && !favoritesOnly ? editing.ids.has(item.id) : item.id === snapshot.current?.id);
          if (tile.getAttribute("aria-pressed") !== selected) tile.setAttribute("aria-pressed", selected);
          const image = tile.querySelector("img");
          const data = cache.get(item.id);
          if (data && image.getAttribute("src") !== data) image.src = data;
          const label = tile.querySelector("small");
          const title = tile.querySelector("strong");
          const labelText = types[item.type] ?? "图片";
          if (label.textContent !== labelText) label.textContent = labelText;
          if (title.textContent !== item.title) title.textContent = item.title;
          if (grid.children[index] !== tile) grid.insertBefore(tile, grid.children[index] ?? null);
          if (created || tile.studioHasCover !== Boolean(item.cover)) {
            tile.studioHasCover = Boolean(item.cover);
            if (tile.studioHasCover) {
              if (observer) observer.observe(tile);
              else visible.add(item.id);
            } else {
              observer?.unobserve(tile);
              visible.delete(item.id);
            }
          }
        }
        if (snapshot.items) feedback.textContent = editing && !favoritesOnly ? `已选 ${editing.ids.size} 张`
          : favoritesOnly && favorites.size === 0 ? "应用壁纸后可以添加收藏" : `${items.length} 张壁纸`;
        queueCovers();
      }
      function paintLists() {
        for (const [select, options, selected] of [[lists, snapshot.lists, snapshot.selected], [galleryList, snapshot.lists, snapshot.selected], [imports, snapshot.imported, ""]]) {
          if (!options) continue;
          while (select.options.length > 1) select.lastChild.remove();
          for (const item of options) {
            const option = element("option", "", item.name);
            option.value = item.id;
            select.appendChild(option);
          }
          select.value = selected ?? "";
        }
        allWallpapers.setAttribute("aria-pressed", String(!snapshot.selected));
        auto.checked = Boolean(snapshot.rotating);
        autoText.data = snapshot.favoriteRotating ? "切换到列表轮播" : "自动轮播";
        edit.disabled = !snapshot.selected;
        nextWallpaper.disabled = !(snapshot.canRotateStandard ??
          (snapshot.selected ? snapshot.lists?.find(list => list.id === snapshot.selected)?.wallpaperIds?.length
            : snapshot.items?.some(item => item.canApply)));
        auto.disabled = !auto.checked && nextWallpaper.disabled;
        const selectedList = snapshot.lists?.find(list => list.id === snapshot.selected);
        const changedList = standardForm.dataset.playlist !== lists.value;
        standardForm.dataset.playlist = lists.value;
        if (changedList || root.activeElement !== standardFields.minutes)
          standardFields.minutes.value = String(snapshot.standardMinutes ?? selectedList?.intervalMinutes ?? 5);
        if (changedList || root.activeElement !== standardFields.shuffle)
          standardFields.shuffle.value = String(Boolean(snapshot.standardShuffle ?? selectedList?.shuffle));
        const favorites = snapshot.favoritePlaylist;
        favoriteAuto.checked = Boolean(snapshot.favoriteRotating);
        favoriteAutoText.data = snapshot.rotating ? "切换到收藏轮播" : "收藏自动轮播";
        favoriteAuto.setAttribute("aria-label", favoriteAutoText.data);
        favoriteAuto.disabled = favoriteNext.disabled = !favorites?.wallpaperIds?.length;
        favoriteSave.disabled = !favorites;
        if (document.activeElement !== favoriteMinutes && root.activeElement !== favoriteMinutes)
          favoriteMinutes.value = String(favorites?.intervalMinutes ?? 5);
        if (document.activeElement !== favoriteShuffle && root.activeElement !== favoriteShuffle)
          favoriteShuffle.value = String(Boolean(favorites?.shuffle));
      }
      function setTab(key) {
        const showGallery = key === "library" || key === "favorites";
        const switchedCollection = showGallery && (key === "favorites") !== visibleCollection;
        if (!showGallery || switchedCollection) pendingSelection = null;
        if (showGallery) {
          favoritesOnly = key === "favorites";
          visibleCollection = favoritesOnly;
        }
        if (key === "library") {
          collectionRow.appendChild(autoLabel);
          collection.appendChild(standardForm);
        } else if (key === "play") {
          rotationControls.insertBefore(autoLabel, nextWallpaper);
          rotation.appendChild(standardForm);
        }
        collection.hidden = favoritesOnly || Boolean(editing) || showingProperties;
        gallery.hidden = !showGallery;
        if (!showGallery) hintWallpaper(null);
        look.hidden = key !== "look";
        play.hidden = key !== "play";
        tabButtons.forEach((tab, position) => {
          const selected = key === tabEntries[position][0];
          tab.setAttribute("aria-selected", String(selected));
          tab.tabIndex = selected ? 0 : -1;
          if (selected) tabEntries[position][2].setAttribute("aria-labelledby", tab.id);
        });
        controls.hidden = showGallery;
        if (showGallery) {
          tools.hidden = favoritesOnly;
          favoriteControls.hidden = !favoritesOnly;
          draft.hidden = !editing || favoritesOnly;
          if (switchedCollection) {
            showingProperties = false;
            grid.scrollTop = 0;
            renderLibrary();
          }
        }
      }
      function startEdit(list) {
        editing = { id: list?.id ?? "", ids: new Set(list?.wallpaperIds ?? []) };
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
      async function operation(kind, fields) {
        if (closed) return false;
        if (pending) {
          if (kind === "apply") pendingSelection = fields;
          return false;
        }
        pending = true;
        skip.disabled = true;
        banner.setAttribute("aria-busy", "true");
        if (kind !== "status") detail.textContent = fields?.title ? `正在准备 · ${fields.title}` : "正在处理…";
        try {
          const result = await send(kind, fields);
          if (closed) return false;
          if (result) {
            const previousId = snapshot.current?.id;
            const previousFavorites = JSON.stringify(favoriteIds());
            const previousMembers = JSON.stringify(selectedMembers());
            const previousLists = JSON.stringify([snapshot.lists, snapshot.selected, snapshot.rotating,
              snapshot.favoritePlaylist, snapshot.favoriteRotating, snapshot.standardMinutes, snapshot.standardShuffle]);
            const updates = Object.fromEntries(Object.entries(result).filter(([, value]) => value !== null));
            if (Object.hasOwn(result, "selected")) updates.selected = result.selected;
            snapshot = { ...snapshot, ...updates };
            if (kind === "refresh") cache.clear();
            else if (snapshot.current?.id && previousId !== snapshot.current.id) cache.delete(snapshot.current.id);
            paintCurrent();
            if (kind !== "status" || previousLists !== JSON.stringify([snapshot.lists, snapshot.selected, snapshot.rotating,
                snapshot.favoritePlaylist, snapshot.favoriteRotating, snapshot.standardMinutes, snapshot.standardShuffle]))
              paintLists();
            if (Array.isArray(result.items) || previousMembers !== JSON.stringify(selectedMembers()) || (showingProperties && previousId !== snapshot.current?.id) ||
              (favoritesOnly && previousFavorites !== JSON.stringify(favoriteIds()))) {
              renderLibrary();
              if (kind === "list") tiles.get(snapshot.current?.id)?.scrollIntoView({ block: "nearest" });
            } else if ((!editing || favoritesOnly) && previousId !== snapshot.current?.id) {
              tiles.get(previousId)?.setAttribute("aria-pressed", "false");
              tiles.get(snapshot.current?.id)?.setAttribute("aria-pressed", "true");
            }
          } else paintCurrent();
          return true;
        } catch (error) {
          if (!closed) {
            detail.textContent = error.message;
            paintLists();
          }
          return false;
        } finally {
          pending = false;
          skip.disabled = false;
          banner.removeAttribute("aria-busy");
          nextStatusCheck = Date.now() + 5500;
          const next = pendingSelection;
          pendingSelection = null;
          if (next && next.id !== snapshot.current?.id) void operation("apply", next);
          queueCovers();
        }
      }
      for (const control of [search, type, rating]) control.addEventListener("input", () => {
        grid.scrollTop = 0;
        renderLibrary();
      });
      setTab("play");
      void operation("list");
      return {
        refresh() {
          if (!snapshot.items || pending) return;
          paintCurrent();
          if (!editing && Date.now() >= nextStatusCheck) void operation("status");
        },
        destroy() {
          closed = true;
          clearTimeout(coverTimer);
          hintWallpaper(null);
          observer?.disconnect();
          controls.replaceChildren(...originals);
        },
      };
    }

    let state = {};
    let busy = false;
    let requested = null;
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
      const local = (length) => localPixels(surface, length);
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
      surface.style.top = topLayer ? local(anchorBox.bottom) : "";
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
      floatingWorkspace = topLayer && view === "workspace" && !dockTarget;
      if (view === "workspace") view = "panel";
      dockMode = Boolean(view === "panel" && (dockTarget || floatingWorkspace));
      if (topLayer) panelLayout(dockMode);
      for (const [surface, visible] of [[menu, view === "menu"], [panel, view === "panel"]]) {
        if (!visible && topLayer && surface.matches(":popover-open")) surface.hidePopover();
        surface.hidden = !visible;
        if (visible && topLayer && !surface.matches(":popover-open")) surface.showPopover();
      }
      dockTrigger?.setAttribute("aria-pressed", String(dockMode));
      trigger.setAttribute("aria-expanded", view === "closed" ? "false" : "true");
      positionSurface();
      if (view === "menu") openSettings.focus({ preventScroll: true });
      if (view === "panel") heading.focus({ preventScroll: true });
    }

    function refresh() {
      if (destroyed) return;
      refreshDock();
      const next = getState();
      state = next && typeof next === "object" ? next : {};
      updateNotice.update(state.codexUpdate ?? state.preferences?.codexUpdate);
      const glassEnabled = requested?.kind === "glass-enabled" ? requested.value === 1 : state.glass?.enabled !== false;
      host.setAttribute("data-studio-workspace-glass", glassEnabled && !state.focused ? "on" : "off");
      const shell = document.documentElement?.getAttribute("data-dream-shell");
      if (shell === "light" || shell === "dark") host.setAttribute("data-studio-scheme", shell);
      const actions = Array.isArray(state.availableActions) ? state.availableActions : [];
      const pauseAction = state.paused ? "resume" : "pause";
      const focusAction = state.focused ? "unfocus" : "focus";
      pauseButton.textContent = state.paused ? "继续播放壁纸" : "暂停壁纸";
      pauseButton.disabled = busy || !actions.includes(pauseAction);
      focusButton.textContent = state.focused ? "退出专注模式" : "开启专注模式";
      focusButton.disabled = busy || !actions.includes(focusAction);
      restoreButton.disabled = busy || !actions.includes("restore");
      for (const [item, kind, stored, fallback] of [
        [reveal, "set-reveal", state.reveal, 100],
        [transparency, "set-transparency", state.transparency, 30],
        [palette, "palette-mode", state.paletteMode, 0],
        [fps, "scene-fps", state.sceneFps, 60],
        [scaling, "set-panel-scale", state.panelScale, 100],
        [fit, "set-fit", state.fit, 0],
        [zoom, "set-zoom", state.zoom, 100],
        [glass, "glass-enabled", Number(state.glass?.enabled ?? true), 1],
        [blur, "glass-blur", state.glass?.blur, 12],
        [gloss, "glass-gloss", state.glass?.gloss, 80],
        [glassSidebar, "glass-sidebar", Number(state.glass?.sidebar ?? false), 0],
        [glassTitlebar, "glass-titlebar", Number(state.glass?.titlebar ?? false), 0],
        [x, "set-x", Math.round((state.framing?.x ?? .5) * 100), 50],
        [y, "set-y", Math.round((state.framing?.y ?? .5) * 100), 50],
        ...effects.map(([item, field, fallback]) => [item, `effect-${field}`, state.effects?.[field], fallback]),
      ]) {
        const fitted = requested?.kind === "set-fit" ? requested.value : state.fit;
        item.control.disabled = !actions.includes(kind) || (["set-zoom", "set-x", "set-y"].includes(kind) && fitted === 1);
        if (kind.startsWith("glass-") && kind !== "glass-enabled" &&
            !(requested?.kind === "glass-enabled" ? requested.value === 1 : state.glass?.enabled ?? true)) {
          item.control.disabled = true;
        }
        const selected = requested?.kind === kind ? requested.value : stored;
        if (!item.control.editing) {
          const displayed = kind === "set-zoom" && fitted === 1 ? 100 : selected ?? fallback;
          item.control.value = String(displayed);
          item.value.textContent = selected == null && kind === "set-transparency" ? "默认" : `${displayed}${item.unit}`;
        }
      }
      host.setAttribute("data-studio-scale", scaling.control.value);
      dockWorkspace?.refresh();
      positionSurface();
    }

    async function run(action) {
      if (destroyed) return;
      if (busy) { refresh(); return; }
      const actions = Array.isArray(state.availableActions) ? state.availableActions : [];
      if (!actions.includes(typeof action === "string" ? action : action.kind)) return;
      if (typeof action === "object") requested = action;
      busy = true;
      status.textContent = menuStatus.textContent = "";
      refresh();
      try {
        await onAction(action);
      } catch {
        status.textContent = menuStatus.textContent = "操作未完成，请重试。";
      } finally {
        busy = false;
        requested = null;
        refresh();
      }
    }

    trigger.addEventListener("click", () => setView(menu.hidden && panel.hidden ? "menu" : "closed"));
    function onKeyDown(event) {
      if (event.key === "Escape" && (!menu.hidden || !panel.hidden)) {
        event.stopPropagation();
        const origin = dockMode && dockTrigger ? dockTrigger : trigger;
        setView("closed");
        origin?.focus();
      }
    }
    function onPointerDown(event) {
      if (event.composedPath().includes(host) || event.composedPath().includes(dockHost)) return;
      if (!dockMode || floatingWorkspace || event.composedPath().includes(dockRow)) setView("closed");
    }
    root.addEventListener("keydown", onKeyDown);
    document.addEventListener("pointerdown", onPointerDown);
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
    for (const element of [host, menu, panel]) observer?.observe(element);
    if (before) anchor.insertBefore(host, before);
    else anchor.appendChild(host);
    const api = {
      refresh,
      isMounted: () => host.isConnected && host.parentElement === anchor,
      destroy() {
        if (destroyed) return;
        destroyed = true;
        dockWorkspace?.destroy();
        document.removeEventListener("pointerdown", onPointerDown);
        document.defaultView?.removeEventListener("resize", scheduleSurfacePosition);
        viewport?.removeEventListener("resize", scheduleSurfacePosition);
        viewport?.removeEventListener("scroll", scheduleSurfacePosition);
        if (positionFrame !== null) ownerWindow?.cancelAnimationFrame(positionFrame);
        observer?.disconnect();
        zoomObserver?.disconnect();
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
