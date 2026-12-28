// Windows renderer source. Run tools/sync-runtime-assets.mjs after editing.
((cssText, artDataUrl, themeConfig) => {
  const SELECTOR_CONTRACT = {"schema":"codex-dream-skin-selectors/1","selectors":[{"key":"shell-main","selector":"main:is(.main-surface, [data-app-shell-main-surface], [class*=\"MainContentSurface\"])","tier":"L1","scope":"all","required":true},{"key":"left-panel","selector":"aside.app-shell-left-panel","tier":"L1","scope":"all","required":true},{"key":"header-tint","selector":"header:is(.app-header-tint, [data-app-shell-header-edge-scroll], [class*=\"_Header_\"], .h-toolbar, .draggable)","tier":"L1","scope":"all","required":false},{"key":"main-content-top-fade","selector":":is(.app-shell-main-content-top-fade, [data-app-shell-main-content-top-fade]:not(:has(*)), [class*=\"MainContentTopFade\"])","tier":"L2","scope":"all","required":false},{"key":"home-icon","selector":"[data-testid=\"home-icon\"]","tier":"L1","scope":"home","required":true},{"key":"home-route","selector":"[role=\"main\"]:has([data-testid=\"home-icon\"])","tier":"L1","scope":"home","required":true},{"key":"home-route-css","selector":"[role=\"main\"]","tier":"L1","scope":"home","required":true},{"key":"home-banners","selector":".home-banners","tier":"L2","scope":"home","required":false},{"key":"composer-chrome","selector":":is(.composer-surface-chrome, [class*=\"ComposerLayoutRoot\"], [data-composer-surface-variant][data-composer-radius-variant])","tier":"L2","scope":"home+thread","required":false},{"key":"composer-toolbar","selector":":is(.composer-surface-chrome [class*=\"_footer_\"], [class*=\"ComposerLayoutRoot\"] [class*=\"ComposerLayoutFooter\"], [data-composer-surface-variant][data-composer-radius-variant] :is([data-composer-footer-responsive], [class*=\"ComposerLayoutFooter\"], [class*=\"_footer_\"]))","tier":"L2","scope":"home+thread","required":false},{"key":"home-utility","selector":":is([class*=\"_homeUtilityBar_\"], [class*=\"_ComposerHomeUtilityBar_\"])","tier":"L2","scope":"home","required":false},{"key":"game-source","selector":"[data-feature=\"game-source\"]","tier":"L2","scope":"home","required":false},{"key":"home-suggestions","selector":".group\\/home-suggestions","tier":"L2","scope":"home","required":false},{"key":"project-selector","selector":".group\\/project-selector","tier":"L2","scope":"home config","required":false},{"key":"markdown","selector":"[class*=\"_markdown\"]","tier":"L2","scope":"thread","required":false},{"key":"thread-surface","selector":".thread-scroll-container","tier":"L2","scope":"thread","required":false},{"key":"floating-dock","selector":"[class*=\"app-shell-panel-background\"]","tier":"L2","scope":"thread","required":false},{"key":"message","selector":":is([data-message-author-role], [data-local-conversation-user-anchor], [data-local-conversation-final-assistant])","tier":"L2","scope":"thread","required":false},{"key":"settings-panel","selector":"[data-settings-panel-slug=\"general-settings\"]","tier":"L2","scope":"settings","required":false},{"key":"appearance-radio","selector":"input[name=\"appearance-theme\"]","tier":"L2","scope":"settings","required":false},{"key":"overlay-menu","selector":"[role=\"menu\"]","tier":"L2","scope":"overlay","required":false},{"key":"overlay-dialog","selector":"[role=\"dialog\"]","tier":"L2","scope":"overlay","required":false},{"key":"overlay-popper","selector":"[data-radix-popper-content-wrapper]","tier":"L2","scope":"overlay","required":false}],"stableTestids":["app-shell-header-context-menu-surface","home-icon","theme-preview"]};
  // Remote compat-profile selector overrides (dreamskin-compat-profile/1).
  // tools/sync-runtime-assets.mjs substitutes this token with {} (no
  // overrides); the injector substitutes the verified {key: selector} mapping
  // only after the whole fail-closed validation chain passed. Only the
  // selector string of keys that already exist in the built-in contract may be
  // replaced — tier/scope/required stay owned by the built-in contract and no
  // key is ever added — so every downstream consumer (selectorByKey, L1 scans,
  // shell probes) reads one merged contract.
  const COMPAT_PROFILE_OVERRIDES = {};
  if (COMPAT_PROFILE_OVERRIDES && typeof COMPAT_PROFILE_OVERRIDES === "object") {
    for (const entry of SELECTOR_CONTRACT.selectors) {
      const override = COMPAT_PROFILE_OVERRIDES[entry.key];
      if (typeof override === "string" && override) entry.selector = override;
    }
  }
  const STATE_KEY = "__CODEX_DREAM_SKIN_STATE__";
  const DISABLED_KEY = "__CODEX_DREAM_SKIN_DISABLED__";
  const STYLE_REGISTRY_KEY = "__CODEX_DREAM_SKIN_STYLE_SHEETS__";
  // Page-level (cross-install) registries: the revival heartbeat and the
  // scene-stream ownership slot survive cleanup/reinstall by design.
  const HEARTBEAT_KEY = "__CODEX_DREAM_SKIN_HEARTBEAT__";
  const STREAM_OWNER_KEY = "__CODEX_DREAM_SKIN_STREAM_OWNER__";
  const STYLE_ID = "codex-dream-skin-style";
  const MEDIA_ID = "codex-dream-skin-media";
  const STUDIO_SCENE_ID = "codex-skin-studio-scene";
  const SHELL_ATTR = "data-dream-shell";
  const PART_ATTR = "data-ds-part";
  const COMPOSER_BORDER_BRIDGES = [
    "border-color", "border-top-color", "border-right-color", "border-bottom-color",
    "border-left-color", "border-width", "border-top-width", "border-right-width",
    "border-bottom-width", "border-left-width", "border-style", "border-top-style",
    "border-right-style", "border-bottom-style", "border-left-style",
  ].map((property) => ({
    property,
    variable: `--ds-community-composer-${property}`,
  })).filter(({ variable }) => cssText.includes(`${variable}:`));
  const ROOT_ATTRS = [
    "data-dream-skin", SHELL_ATTR, "data-dream-ui", "data-dream-upload-alpha",
    "data-dream-art-wide", "data-dream-art-safe", "data-dream-task-mode",
    "data-dream-art-safe-area", "data-dream-art-task-mode", "data-dream-art-aspect",
    "data-dream-art-ready", "data-dream-wallpaper-palette", "data-dream-wallpaper-colors",
    "data-dream-picked-color",
  ];
  const initialRoute = new URLSearchParams(String(location.search || ""))
    .get("initialRoute") || "";
  const pathname = String(location.pathname || "");
  const excludedPetSurface = location.protocol === "app:" && (
    pathname.endsWith("/avatar-overlay-composition-surface.html") ||
    initialRoute === "/avatar-overlay" || initialRoute.startsWith("/avatar-overlay/")
  );
  if (excludedPetSurface) {
    const previous = window[STATE_KEY];
    if (typeof previous?.cleanup === "function") previous.cleanup();
    window[DISABLED_KEY] = true;
    return;
  }
  const VERSION = __DREAM_SKIN_VERSION_JSON__;
  const STYLE_REVISION = __DREAM_SKIN_STYLE_REVISION_JSON__;
  const PAYLOAD_REVISION = __DREAM_SKIN_PAYLOAD_REVISION_JSON__;
  let THEME = themeConfig && typeof themeConfig === "object" ? themeConfig : {};
  // "wallpaper-only" (default) keeps the official UI untouched: the renderer
  // only writes the wallpaper layers and the surface-transparency knobs, and
  // the CSS gates every color/font/layout override behind
  // html[data-dream-ui="full"]. "full" restores the complete reskin.
  const UI_MODE = THEME.ui === "full" ? "full" : "wallpaper-only";
  // Only adapt declarations in the already validated community layer. Keep
  // foregrounds, borders and element opacity intact. Relative colors preserve
  // authored RGB/alpha (including percentages); local preferences replace alpha
  // rather than multiplying it. Opaque legacy literals use the same 30% default
  // as public background tokens. Explicit `transparent` remains an empty layer.
  const communityStart = cssText.indexOf("@layer dreamskin-community {");
  if (communityStart >= 0) {
    const communityCss = cssText.slice(communityStart).replace(
      /(^[ \t]*background-color:\s*)([^;]+?)(\s*!important;)/gm,
      (declaration, prefix, color, suffix) => {
        const value = color.trim();
        if (value.toLowerCase() === "transparent") return declaration;
        const hasAlpha = /^#(?:[0-9a-f]{4}|[0-9a-f]{8})$/i.test(value)
          || /^rgba\(/i.test(value) || /^var\(/i.test(value);
        return `${prefix}rgb(from ${value} r g b / var(--ds-user-surface-alpha, ${hasAlpha ? "alpha" : "0.70"}))${suffix}`;
      },
    );
    cssText = cssText.slice(0, communityStart) + communityCss;
  }
  // Cache structural :has() predicates as element markers. Chromium otherwise
  // re-evaluates these stylesheet conditions during every native hover update.
  // :has(*) is used only to disambiguate the empty top fade from a newer
  // wrapper. Marking every non-leaf element in a long conversation for it
  // is needlessly expensive. Fall back to general matching for other CSS.
  const fadeOwner = "[data-app-shell-main-content-top-fade]";
  const scopedFade = !cssText.replaceAll(fadeOwner + ":not(:has(*))", "").includes(":has(*)");
  // Shortcut hints mount only while Alt is held. Keep these bounded child
  // selectors native so the rail and its ink change before the first paint.
  const liveSelectors = new Set([":has(> kbd)", ":has(> div > .text-codex-description > kbd)",
    // A recycled reply can become a mixed turn before the next deferred
    // scan. This guard applies only to explicit assistant containers.
    ':has([data-local-conversation-final-assistant], [data-user-message-bubble], [data-local-conversation-user-anchor], [data-message-author-role="user"], [class~="bg-user-message"])',
    // A single adjacent marker is cheaper than searching every previous
    // sibling for a descendant when a virtualized transcript page changes.
    ':has(+ [data-dream-reading="open"])']);
  const CSS_PREDICATES = [{"selector":":has([role=\"main\"])","attribute":"data-dream-has-0","branches":[{"selector":"[role=\"main\"]","relation":"descendant"}],"replacement":":is(:where([data-dream-has-0]), :is(* [role=\"main\"]):not(*))"},{"selector":":has(main:is(.main-surface, [data-app-shell-main-surface], [class*=\"MainContentSurface\"]))","attribute":"data-dream-has-1","branches":[{"selector":"main:is(.main-surface, [data-app-shell-main-surface], [class*=\"MainContentSurface\"])","relation":"descendant"}],"replacement":":is(:where([data-dream-has-1]), :is(* main:is(.main-surface, [data-app-shell-main-surface], [class*=\"MainContentSurface\"])):not(*))"},{"selector":":has(main:is(.main-surface, [data-app-shell-main-surface], [class*=\"MainContentSurface\"]):not([data-app-shell-active-page=\"false\"], [data-app-shell-active-page=\"false\"] *) [role=\"main\"])","attribute":"data-dream-has-2","branches":[{"selector":"main:is(.main-surface, [data-app-shell-main-surface], [class*=\"MainContentSurface\"]):not([data-app-shell-active-page=\"false\"], [data-app-shell-active-page=\"false\"] *) [role=\"main\"]","relation":"descendant"}],"replacement":":is(:where([data-dream-has-2]), :is(* main:is(.main-surface, [data-app-shell-main-surface], [class*=\"MainContentSurface\"]):not([data-app-shell-active-page=\"false\"], [data-app-shell-active-page=\"false\"] *) [role=\"main\"]):not(*))"},{"selector":":has([data-testid=\"home-icon\"])","attribute":"data-dream-has-3","branches":[{"selector":"[data-testid=\"home-icon\"]","relation":"descendant"}],"replacement":":is(:where([data-dream-has-3]), :is(* [data-testid=\"home-icon\"]):not(*))"},{"selector":":has(> .home-banners)","attribute":"data-dream-has-4","branches":[{"selector":".home-banners","relation":"child"}],"replacement":":is(:where([data-dream-has-4]), :is(* > .home-banners):not(*))"},{"selector":":has([data-ds-part=\"main\"])","attribute":"data-dream-has-5","branches":[{"selector":"[data-ds-part=\"main\"]","relation":"descendant"}],"replacement":":is(:where([data-dream-has-5]), :is(* [data-ds-part=\"main\"]):not(*))"},{"selector":":has([data-ds-part=\"main\"], [data-ds-part=\"home\"])","attribute":"data-dream-has-6","branches":[{"selector":"[data-ds-part=\"main\"]","relation":"descendant"},{"selector":"[data-ds-part=\"home\"]","relation":"descendant"}],"replacement":":is(:where([data-dream-has-6]), :is(* [data-ds-part=\"main\"], * [data-ds-part=\"home\"]):not(*))"},{"selector":":has(:is([class*=\"_homeUtilityBar_\"], [class*=\"_ComposerHomeUtilityBar_\"]))","attribute":"data-dream-has-7","branches":[{"selector":":is([class*=\"_homeUtilityBar_\"], [class*=\"_ComposerHomeUtilityBar_\"])","relation":"descendant"}],"replacement":":is(:where([data-dream-has-7]), :is(* :is([class*=\"_homeUtilityBar_\"], [class*=\"_ComposerHomeUtilityBar_\"])):not(*))"},{"selector":":has(input[type=\"text\"])","attribute":"data-dream-has-8","branches":[{"selector":"input[type=\"text\"]","relation":"descendant"}],"replacement":":is(:where([data-dream-has-8]), :is(* input[type=\"text\"]):not(*))"},{"selector":":has(> input[type=\"text\"])","attribute":"data-dream-has-9","branches":[{"selector":"input[type=\"text\"]","relation":"child"}],"replacement":":is(:where([data-dream-has-9]), :is(* > input[type=\"text\"]):not(*))"},{"selector":":has([data-codex-composer-root])","attribute":"data-dream-has-10","branches":[{"selector":"[data-codex-composer-root]","relation":"descendant"}],"replacement":":is(:where([data-dream-has-10]), :is(* [data-codex-composer-root]):not(*))"},{"selector":":has(*)","attribute":"data-dream-has-11","branches":[{"selector":"*","relation":"descendant"}],"replacement":":is(:where([data-dream-has-11]), :is(* *):not(*))"},{"selector":":has(> .horizontal-scroll-fade-mask .group\\/project-selector)","attribute":"data-dream-has-12","branches":[{"selector":".horizontal-scroll-fade-mask .group\\/project-selector","relation":"child"}],"replacement":":is(:where([data-dream-has-12]), :is(* > .horizontal-scroll-fade-mask .group\\/project-selector):not(*))"},{"selector":":has(#codex-dream-skin-media)","attribute":"data-dream-has-13","branches":[{"selector":"#codex-dream-skin-media","relation":"descendant"}],"replacement":":is(:where([data-dream-has-13]), :is(* #codex-dream-skin-media):not(*))"},{"selector":":has(> .bg-background-mode-toggle-track)","attribute":"data-dream-has-14","branches":[{"selector":".bg-background-mode-toggle-track","relation":"child"}],"replacement":":is(:where([data-dream-has-14]), :is(* > .bg-background-mode-toggle-track):not(*))"},{"selector":":has(> .\\@container\\/settings-row progress)","attribute":"data-dream-has-15","branches":[{"selector":".\\@container\\/settings-row progress","relation":"child"}],"replacement":":is(:where([data-dream-has-15]), :is(* > .\\@container\\/settings-row progress):not(*))"},{"selector":":has(#codex-skin-studio-scene[data-ready])","attribute":"data-dream-has-16","branches":[{"selector":"#codex-skin-studio-scene[data-ready]","relation":"descendant"}],"replacement":":is(:where([data-dream-has-16]), :is(* #codex-skin-studio-scene[data-ready]):not(*))"},{"selector":":has(> [data-mention-list-scroll-area])","attribute":"data-dream-has-17","branches":[{"selector":"[data-mention-list-scroll-area]","relation":"child"}],"replacement":":is(:where([data-dream-has-17]), :is(* > [data-mention-list-scroll-area]):not(*))"},{"selector":":has(~ [role=\"dialog\"] [data-testid=\"image-preview-dismiss-area\"] table)","attribute":"data-dream-has-18","branches":[{"selector":"[role=\"dialog\"] [data-testid=\"image-preview-dismiss-area\"] table","relation":"sibling"}],"replacement":":is(:where([data-dream-has-18]), :is(* ~ [role=\"dialog\"] [data-testid=\"image-preview-dismiss-area\"] table):not(*))"},{"selector":":has([data-testid=\"image-preview-dismiss-area\"] table)","attribute":"data-dream-has-19","branches":[{"selector":"[data-testid=\"image-preview-dismiss-area\"] table","relation":"descendant"}],"replacement":":is(:where([data-dream-has-19]), :is(* [data-testid=\"image-preview-dismiss-area\"] table):not(*))"},{"selector":":has(table)","attribute":"data-dream-has-20","branches":[{"selector":"table","relation":"descendant"}],"replacement":":is(:where([data-dream-has-20]), :is(* table):not(*))"},{"selector":":has(> [data-thread-user-message-navigation-tooltip-preview])","attribute":"data-dream-has-21","branches":[{"selector":"[data-thread-user-message-navigation-tooltip-preview]","relation":"child"}],"replacement":":is(:where([data-dream-has-21]), :is(* > [data-thread-user-message-navigation-tooltip-preview]):not(*))"},{"selector":":has(> div > [data-codex-escape-boundary])","attribute":"data-dream-has-22","branches":[{"selector":"div > [data-codex-escape-boundary]","relation":"child"}],"replacement":":is(:where([data-dream-has-22]), :is(* > div > [data-codex-escape-boundary]):not(*))"},{"selector":":has(> [role=\"menubar\"][data-orientation=\"horizontal\"])","attribute":"data-dream-has-23","branches":[{"selector":"[role=\"menubar\"][data-orientation=\"horizontal\"]","relation":"child"}],"replacement":":is(:where([data-dream-has-23]), :is(* > [role=\"menubar\"][data-orientation=\"horizontal\"]):not(*))"},{"selector":":has(> [data-app-shell-workspace-row])","attribute":"data-dream-has-24","branches":[{"selector":"[data-app-shell-workspace-row]","relation":"child"}],"replacement":":is(:where([data-dream-has-24]), :is(* > [data-app-shell-workspace-row]):not(*))"},{"selector":":has(> header[data-viewer-placement])","attribute":"data-dream-has-25","branches":[{"selector":"header[data-viewer-placement]","relation":"child"}],"replacement":":is(:where([data-dream-has-25]), :is(* > header[data-viewer-placement]):not(*))"},{"selector":":has(\n      [data-writing-block-table-controls-container=\"true\"],\n      [data-markdown-copy-content=\"true\"] .writing-block-editor,\n      [class*=\"MarkdownRoot-\"]\n    )","attribute":"data-dream-has-26","branches":[{"selector":"[data-writing-block-table-controls-container=\"true\"]","relation":"descendant"},{"selector":"[data-markdown-copy-content=\"true\"] .writing-block-editor","relation":"descendant"},{"selector":"[class*=\"MarkdownRoot-\"]","relation":"descendant"}],"replacement":":is(:where([data-dream-has-26]), :is(* [data-writing-block-table-controls-container=\"true\"], * [data-markdown-copy-content=\"true\"] .writing-block-editor, * [class*=\"MarkdownRoot-\"]):not(*))"},{"selector":":has([data-page-document-canvas=\"true\"])","attribute":"data-dream-has-27","branches":[{"selector":"[data-page-document-canvas=\"true\"]","relation":"descendant"}],"replacement":":is(:where([data-dream-has-27]), :is(* [data-page-document-canvas=\"true\"]):not(*))"},{"selector":":has([data-app-shell-inline-page-header=\"true\"])","attribute":"data-dream-has-28","branches":[{"selector":"[data-app-shell-inline-page-header=\"true\"]","relation":"descendant"}],"replacement":":is(:where([data-dream-has-28]), :is(* [data-app-shell-inline-page-header=\"true\"]):not(*))"},{"selector":":has([data-sidebar-destination=\"builtin:automations\"][data-selected])","attribute":"data-dream-has-29","branches":[{"selector":"[data-sidebar-destination=\"builtin:automations\"][data-selected]","relation":"descendant"}],"replacement":":is(:where([data-dream-has-29]), :is(* [data-sidebar-destination=\"builtin:automations\"][data-selected]):not(*))"},{"selector":":has([data-sidebar-navigation-root] [data-slate-sidebar-content])","attribute":"data-dream-has-30","branches":[{"selector":"[data-sidebar-navigation-root] [data-slate-sidebar-content]","relation":"descendant"}],"replacement":":is(:where([data-dream-has-30]), :is(* [data-sidebar-navigation-root] [data-slate-sidebar-content]):not(*))"},{"selector":":has([data-thread-title-trigger])","attribute":"data-dream-has-31","branches":[{"selector":"[data-thread-title-trigger]","relation":"descendant"}],"replacement":":is(:where([data-dream-has-31]), :is(* [data-thread-title-trigger]):not(*))"},{"selector":":has([data-local-conversation-final-assistant], [data-user-message-bubble], [data-local-conversation-user-anchor], [data-message-author-role=\"user\"], [class~=\"bg-user-message\"])","attribute":"data-dream-has-32","branches":[{"selector":"[data-local-conversation-final-assistant]","relation":"descendant"},{"selector":"[data-user-message-bubble]","relation":"descendant"},{"selector":"[data-local-conversation-user-anchor]","relation":"descendant"},{"selector":"[data-message-author-role=\"user\"]","relation":"descendant"},{"selector":"[class~=\"bg-user-message\"]","relation":"descendant"}],"replacement":":is(:where([data-dream-has-32]), :is(* [data-local-conversation-final-assistant], * [data-user-message-bubble], * [data-local-conversation-user-anchor], * [data-message-author-role=\"user\"], * [class~=\"bg-user-message\"]):not(*))"},{"selector":":has([class*=\"ComposerDropdownLabelValueContent-\"])","attribute":"data-dream-has-33","branches":[{"selector":"[class*=\"ComposerDropdownLabelValueContent-\"]","relation":"descendant"}],"replacement":":is(:where([data-dream-has-33]), :is(* [class*=\"ComposerDropdownLabelValueContent-\"]):not(*))"},{"selector":":has(.text-warning)","attribute":"data-dream-has-34","branches":[{"selector":".text-warning","relation":"descendant"}],"replacement":":is(:where([data-dream-has-34]), :is(* .text-warning):not(*))"},{"selector":":has([data-browser-sidebar-address-input])","attribute":"data-dream-has-35","branches":[{"selector":"[data-browser-sidebar-address-input]","relation":"descendant"}],"replacement":":is(:where([data-dream-has-35]), :is(* [data-browser-sidebar-address-input]):not(*))"},{"selector":":has(+ [data-dream-reading=\"open\"])","attribute":"data-dream-has-36","branches":[{"selector":"[data-dream-reading=\"open\"]","relation":"adjacent"}],"replacement":":is(:where([data-dream-has-36]), :is(* + [data-dream-reading=\"open\"]):not(*))"},{"selector":":has(webview[partition^=\"codex-mcp-app-sandbox:visualization-\"])","attribute":"data-dream-has-37","branches":[{"selector":"webview[partition^=\"codex-mcp-app-sandbox:visualization-\"]","relation":"descendant"}],"replacement":":is(:where([data-dream-has-37]), :is(* webview[partition^=\"codex-mcp-app-sandbox:visualization-\"]):not(*))"},{"selector":":has(> kbd)","attribute":"data-dream-has-38","branches":[{"selector":"kbd","relation":"child"}],"replacement":":is(:where([data-dream-has-38]), :is(* > kbd):not(*))"},{"selector":":has(> div > .text-codex-description > kbd)","attribute":"data-dream-has-39","branches":[{"selector":"div > .text-codex-description > kbd","relation":"child"}],"replacement":":is(:where([data-dream-has-39]), :is(* > div > .text-codex-description > kbd):not(*))"},{"selector":":has(> [data-d-table-viewport])","attribute":"data-dream-has-40","branches":[{"selector":"[data-d-table-viewport]","relation":"child"}],"replacement":":is(:where([data-dream-has-40]), :is(* > [data-d-table-viewport]):not(*))"},{"selector":":has(> img[data-d-component=\"svg\"])","attribute":"data-dream-has-41","branches":[{"selector":"img[data-d-component=\"svg\"]","relation":"child"}],"replacement":":is(:where([data-dream-has-41]), :is(* > img[data-d-component=\"svg\"]):not(*))"},{"selector":":has([data-d-component=\"radio-group\"])","attribute":"data-dream-has-42","branches":[{"selector":"[data-d-component=\"radio-group\"]","relation":"descendant"}],"replacement":":is(:where([data-dream-has-42]), :is(* [data-d-component=\"radio-group\"]):not(*))"}]
    .filter((item) => cssText.includes(item.selector) && !liveSelectors.has(item.selector));
  for (const { selector, replacement } of CSS_PREDICATES) {
    cssText = cssText.replaceAll(selector, replacement);
  }
  let ART = THEME.art && typeof THEME.art === "object" ? THEME.art : {};
  let ART_METADATA = THEME.artMetadata && typeof THEME.artMetadata === "object"
    ? THEME.artMetadata : null;
  const ANALYSIS_CACHE_KEY = "__CODEX_DREAM_SKIN_ANALYSIS_CACHE__";
  const THEME_VARIABLES = [
    "--ds-upload-panel-alpha", "--ds-upload-bg-alpha", "--ds-upload-panel-alt-alpha",
    "--ds-user-surface-alpha", "--ds-wallpaper-base", "--ds-wallpaper-tint", "--ds-wallpaper-accent",
    "--ds-auto-text", "--ds-auto-muted", "--ds-auto-link", "--ds-auto-surface", "--ds-auto-raised",
    "--ds-auto-accent", "--ds-auto-ink", "--ds-auto-contrast", "--ds-auto-button-shade",
    "--ds-glass-filter", "--ds-glass-blur", "--ds-glass-gloss",
    "--ds-wallpaper-filter", "--ds-motion-filter", "--ds-wallpaper-transform",
    "--ds-bg", "--ds-panel", "--ds-panel-2", "--ds-green", "--ds-lime", "--ds-on-accent",
    "--ds-cyan", "--ds-purple", "--ds-text", "--ds-muted", "--ds-line",
    "--ds-bg-rgb", "--ds-panel-rgb", "--ds-panel-2-rgb", "--ds-accent-rgb",
    "--ds-accent-alt-rgb", "--ds-secondary-rgb", "--ds-highlight-rgb",
    "--ds-text-rgb", "--ds-muted-rgb", "--ds-line-rgb",
    "--dream-art-focus-x", "--dream-art-focus-y", "--dream-art-position",
    "--dream-skin-focus-x", "--dream-skin-focus-y", "--dream-skin-art-position",
    "--dream-skin-name", "--dream-skin-tagline", "--dream-skin-project-prefix",
    "--dream-skin-project-label", "--dream-skin-brand-subtitle", "--dream-skin-status",
    "--dream-skin-quote", "--dream-skin-art",
    "--dream-wallpaper-fit", "--dream-wallpaper-position", "--ds-art-position",
    "--dream-wallpaper-image-size", "--dream-wallpaper-zoom", "--dream-wallpaper-offset",
    "--dream-wallpaper-reveal", "--dream-wallpaper-cover",
    "--ds-theme-color-background", "--ds-theme-color-panel",
    "--ds-theme-color-panel-alt", "--ds-theme-color-accent",
    "--ds-theme-color-accent-alt", "--ds-theme-color-secondary",
    "--ds-theme-color-highlight", "--ds-theme-color-text",
    "--ds-theme-color-muted", "--ds-theme-color-line",
    "--ds-theme-font-family", "--ds-theme-font-scale",
    "--ds-theme-surface-radius", "--ds-theme-surface-opacity",
    "--ds-theme-surface-blur", "--ds-theme-surface-border-alpha",
    "--ds-theme-surface-shadow", "--ds-theme-image-focus-x",
    "--ds-theme-image-focus-y", "--ds-theme-image-zoom",
    "--ds-theme-image-dim", "--ds-theme-image-task-intensity",
    "--ds-theme-density-scale", "--ds-theme-motion-level",
  ];
  const selectorByKey = new Map(SELECTOR_CONTRACT.selectors.map((entry) => [entry.key, entry]));
  // The legacy hashed main class is already resolved by refreshParts().
  // Use that result in the built-in wallpaper stylesheet. A [class*=...]
  // ancestor above other class attributes otherwise makes Chromium rematch
  // the entire sidebar whenever Codex toggles its resize cursor.
  const shellMain = selectorByKey.get("shell-main")?.selector;
  const legacyMain = '[class*="MainContentSurface"]';
  if (UI_MODE === "wallpaper-only" && shellMain?.includes(legacyMain)) {
    const scopedMain = shellMain.replace(legacyMain, ':is([data-ds-part="main"], [data-ds-part="home"])');
    const start = cssText.indexOf("@layer dreamskin-community {");
    const end = start < 0 ? cssText.length : start;
    cssText = cssText.slice(0, end).replaceAll(shellMain, () => scopedMain) + cssText.slice(end);
  }
  const stableTestidSelector = (testid) => SELECTOR_CONTRACT.stableTestids?.includes(testid)
    ? `[data-testid="${testid}"]` : null;
  const installToken = {};
  const existingAnalysisCache = window[ANALYSIS_CACHE_KEY];
  const analysisCache = existingAnalysisCache && typeof existingAnalysisCache.get === "function" &&
    typeof existingAnalysisCache.set === "function" ? existingAnalysisCache : new Map();
  window[ANALYSIS_CACHE_KEY] = analysisCache;
  let artAnalysis = typeof THEME.artKey === "string" ? analysisCache.get(THEME.artKey) ?? null : null;
  // A live upgrade can inherit artwork analyzed before swatches were added.
  if (artAnalysis && !Array.isArray(artAnalysis.swatches)) artAnalysis = null;
  let analysisTimer = null;
  let rootObserver = null;
  let partObserver = null;
  let bodyReadyHandler = null;
  let styleMode = null;
  let styleNode = null;
  let styleSheet = null;
  const now = () => typeof performance === "object" && typeof performance.now === "function"
    ? performance.now() : Date.now();
  const metrics = {
    ensureCalls: 0,
    rootPasses: 0,
    routePasses: 0,
    layoutReads: 0,
    attributeWrites: 0,
    styleWrites: 0,
    styleRepairs: 0,
    partPasses: 0,
    partWrites: 0,
    predicatePasses: 0,
    predicateWrites: 0,
    predicateMs: 0,
    navigationEvents: 0,
    safetyPasses: 0,
    analysisRuns: 0,
    analysisCacheHits: artAnalysis ? 1 : 0,
    firstEnsureMs: null,
    analysisMs: null,
  };

  const previous = window[STATE_KEY];
  if (typeof previous?.cleanup === "function") previous.cleanup();
  window[DISABLED_KEY] = false;

  // Page-level revival heartbeat. Every install-scoped driver — the 30s
  // safety timer, the visibilitychange handler, the MutationObservers — dies
  // with its own cleanup, and a re-install race (the daemon watcher and a
  // Manager one-shot apply hitting the same page) can tear the live install
  // down without the successor ever publishing state. A Codex 26.1106 session
  // died exactly that way: the wallpaper was cleared at re-apply time and,
  // with the page visible for minutes, no driver ever fired again —
  // syncStreamState (and with it the whole revive loop) simply never ran.
  // This interval therefore lives on `window`, is armed idempotently by every
  // install and is NEVER cleared by cleanup; pause stays enforced through
  // DISABLED_KEY plus the absence of STATE_KEY. Each tick drives the current
  // owner's ensure; if a successor died mid-install (STATE_KEY missing while
  // DISABLED_KEY is already false again), the last known state keeps the
  // wallpaper alive on the previous theme until the next apply lands. The
  // 10s cadence plus the <=24s restart backoff bounds visible-state recovery
  // under the 30s incident SLA.
  const HEARTBEAT_INTERVAL_MS = 10000;
  const armHeartbeat = () => {
    let heartbeat = window[HEARTBEAT_KEY];
    if (heartbeat && typeof heartbeat.tick === "function") return;
    heartbeat = {
      state: null,
      tick: () => {
        const current = window[STATE_KEY];
        if (current && typeof current.ensure === "function") {
          heartbeat.state = current;
        } else if (window[DISABLED_KEY]) {
          heartbeat.state = null;
          return;
        }
        const target = current && typeof current.ensure === "function"
          ? current
          : heartbeat.state;
        if (!target || typeof target.ensure !== "function" || window[DISABLED_KEY]) return;
        if (!current) {
          // Resurrection: the last known install was torn down by a successor
          // that died before publishing its own state. Re-publish it so its
          // installToken guards (syncMediaElement, poster timers, stream
          // bookkeeping) pass again and a future successful install can run
          // its cleanup before replacing it.
          window[STATE_KEY] = target;
        }
        try {
          target.ensure({ root: true });
        } catch {}
      },
    };
    heartbeat.timer = typeof setInterval === "function"
      ? setInterval(() => heartbeat.tick(), HEARTBEAT_INTERVAL_MS)
      : null;
    window[HEARTBEAT_KEY] = heartbeat;
  };
  armHeartbeat();

  const existingStyleRegistry = window[STYLE_REGISTRY_KEY];
  const styleRegistry = existingStyleRegistry instanceof Set ? existingStyleRegistry : new Set();
  window[STYLE_REGISTRY_KEY] = styleRegistry;
  const decodeBase64 = (value) => typeof Uint8Array.fromBase64 === "function"
    ? Uint8Array.fromBase64(value) : Uint8Array.from(atob(value), (byte) => byte.charCodeAt(0));
  const makeArtUrl = (artDataUrl) => {
    if (!artDataUrl) return null;
    const comma = artDataUrl.indexOf(",");
    if (comma < 0) return null;
    const mime = /^data:([^;,]+)/.exec(artDataUrl)?.[1] || "image/png";
    const bytes = decodeBase64(artDataUrl.slice(comma + 1));
    return URL.createObjectURL(new Blob([bytes], { type: mime }));
  };
  let artUrl = makeArtUrl(artDataUrl);
  let stagedArt = null;

  // The blob URL owns the bytes now. Do not close over the encoded image
  // in the document's long-lived observers and playback callbacks.
  artDataUrl = null;
  const rawMedia = THEME.media && typeof THEME.media === "object" ? THEME.media : {};
  const numberIn = (value, min, max, fallback) => {
    const numeric = Number(value);
    return Number.isFinite(numeric) && numeric >= min && numeric <= max ? numeric : fallback;
  };
  const describeMedia = (rawMedia) => ({
    mediaType: rawMedia.type === "video" ? "video" : "image",
    transport: rawMedia.transport === "poster" ? "poster" : "video",
    posterTime: numberIn(rawMedia.posterTime, 0, 7200, 2),
    mediaMime: typeof rawMedia.mime === "string" ? rawMedia.mime : null,
    mediaSize: Number.isSafeInteger(rawMedia.size) ? rawMedia.size : -1,
    playbackRate: numberIn(rawMedia.playbackRate, 0.25, 2, 1),
    streamUrl: typeof rawMedia.streamUrl === "string" ? rawMedia.streamUrl : null,
    streamCodec: typeof rawMedia.codec === "string" ? rawMedia.codec : "avc1.42c01f",
    wallpaperReveal: numberIn(rawMedia.opacity, 0, 1, 1),
  });
  const videoConfig = describeMedia(rawMedia);
  let stagedVideo = videoConfig.mediaType === "video"
    ? window.__CODEX_SKIN_STUDIO_VIDEO__?.take?.(PAYLOAD_REVISION) ?? null : null;
  let mediaUrl = stagedVideo?.url ?? null;
  const makeMediaElement = () => {
    const element = stagedVideo?.element ?? document.createElement("video");
    stagedVideo = null;
    return element;
  };
  let studioPaused = false;
  let studioFocused = false;
  let posterArtUrl = null;
  let posterAspect = null;
  let posterCaptureStarted = false;
  let posterTimer = null;
  let mediaTransfer = null;
  let streamController = null;
  // Wallpaper revival bookkeeping. A scene-stream controller survives its own
  // failure (the finally in startStream only clears aborted runs), so its
  // liveness is judged from stats instead of from mere existence. mediaWatch
  // records the last observed currentTime while playback is expected: a
  // wallpaper must always advance, so a frozen element is a stalled decode
  // pipeline, not a paused one.
  const MEDIA_STALL_MS = 10000;
  const STREAM_CONNECT_TIMEOUT_MS = 15000;
  const STREAM_APPEND_TIMEOUT_MS = 20000;
  // A freshly assigned source with no decoded frame yet is loading, not dead:
  // only a silent window this long (no playback, no readyState movement) may
  // be judged stalled so the first buffer gets a fair chance.
  const STREAM_LOAD_TIMEOUT_MS = 15000;
  const STREAM_RETRY_MAX_MS = 30000;
  const streamRetry = { failures: 0, lastAttempt: 0 };
  const mediaWatch = { time: null, at: 0 };
  let streamReviveRequested = false;
  // "mse" pipes the scene stream through MediaSource; "direct" hands the
  // stream URL straight to the media element. Newer Codex builds tighten CSP
  // and reject the fMP4 fragments in SourceBuffer even though the element
  // decodes the same bytes natively, so an append-level failure switches the
  // session to direct playback. MSE stays the default so older builds keep
  // their chunk accounting and buffer eviction unchanged.
  let streamMode = "mse";

  const cssString = (value) => JSON.stringify(String(value ?? ""));

  const setStyleProperty = (root, name, value) => {
    if (root.style.getPropertyValue(name) !== value) {
      root.style.setProperty(name, value);
      metrics.styleWrites += 1;
    }
  };

  const setAttribute = (root, name, value) => {
    const normalized = String(value);
    if (root.getAttribute(name) !== normalized) {
      root.setAttribute(name, normalized);
      metrics.attributeWrites += 1;
    }
  };

  const parseRgb = (value) => {
    if (!value || value === "transparent") return null;
    const hex = String(value).trim().match(/^#([0-9a-f]{3,4}|[0-9a-f]{6}|[0-9a-f]{8})$/i);
    if (hex) {
      const digits = hex[1];
      const rgbHex = digits.length <= 4
        ? digits.slice(0, 3).split("").map((digit) => `${digit}${digit}`).join("")
        : digits.slice(0, 6);
      const alphaHex = digits.length === 4
        ? `${digits[3]}${digits[3]}`
        : digits.length === 8 ? digits.slice(6, 8) : "ff";
      const number = Number.parseInt(rgbHex, 16);
      return {
        r: number >> 16,
        g: (number >> 8) & 255,
        b: number & 255,
        alpha: Number.parseInt(alphaHex, 16) / 255,
      };
    }
    const m = String(value).trim().match(
      /^rgba?\(\s*([\d.]+)\s*,\s*([\d.]+)\s*,\s*([\d.]+)(?:\s*,\s*([\d.]+))?\s*\)$/i,
    );
    if (!m) return null;
    return {
      r: Number(m[1]),
      g: Number(m[2]),
      b: Number(m[3]),
      alpha: m[4] === undefined ? 1 : Math.min(1, Math.max(0, Number(m[4]))),
    };
  };

  const clamp = (value, min, max) => Math.min(max, Math.max(min, value));

  const rgbString = (value) => {
    const rgb = parseRgb(value);
    return rgb ? [rgb.r, rgb.g, rgb.b]
      .map((channel) => Math.round(clamp(channel, 0, 255)))
      .join(" ") : null;
  };

  const rgbToHex = ({ r, g, b }) => `#${[r, g, b]
    .map((value) => clamp(Math.round(value), 0, 255).toString(16).padStart(2, "0"))
    .join("")}`;

  const relativeLuminance = ({ r, g, b }) => {
    const channels = [r, g, b].map((value) => {
      const normalized = clamp(value, 0, 255) / 255;
      return normalized <= 0.04045
        ? normalized / 12.92
        : ((normalized + 0.055) / 1.055) ** 2.4;
    });
    return 0.2126 * channels[0] + 0.7152 * channels[1] + 0.0722 * channels[2];
  };

  const compositeColor = (value, background, alphaOverride = null) => {
    const foreground = parseRgb(value);
    if (!foreground) return background;
    const alpha = clamp(alphaOverride ?? foreground.alpha ?? 1, 0, 1);
    return {
      r: clamp(foreground.r, 0, 255) * alpha + background.r * (1 - alpha),
      g: clamp(foreground.g, 0, 255) * alpha + background.g * (1 - alpha),
      b: clamp(foreground.b, 0, 255) * alpha + background.b * (1 - alpha),
    };
  };

  const readableAccentInk = (accent, panel, panelAlpha = 0.94) => {
    // Match the composer background alpha and compare both possible backdrop
    // extremes so artwork cannot flip the decision.
    const luminances = [0, 255].map((backdrop) => {
      const surface = compositeColor(
        panel,
        { r: backdrop, g: backdrop, b: backdrop },
        panelAlpha,
      );
      return relativeLuminance(compositeColor(accent, surface));
    });
    const whiteContrast = Math.min(...luminances.map((value) => 1.05 / (value + 0.05)));
    const blackContrast = Math.min(...luminances.map((value) => (value + 0.05) / 0.05));
    return whiteContrast >= blackContrast ? "rgb(255 255 255)" : "rgb(0 0 0)";
  };

  const rgbToHsl = ({ r, g, b }) => {
    const values = [r, g, b].map((value) => value / 255);
    const max = Math.max(...values);
    const min = Math.min(...values);
    const lightness = (max + min) / 2;
    if (max === min) return { h: 0, s: 0, l: lightness };
    const delta = max - min;
    const saturation = lightness > 0.5 ? delta / (2 - max - min) : delta / (max + min);
    let hue;
    if (max === values[0]) hue = (values[1] - values[2]) / delta + (values[1] < values[2] ? 6 : 0);
    else if (max === values[1]) hue = (values[2] - values[0]) / delta + 2;
    else hue = (values[0] - values[1]) / delta + 4;
    return { h: hue * 60, s: saturation, l: lightness };
  };

  const hslToRgb = ({ h, s, l }) => {
    const hue = ((h % 360) + 360) % 360 / 360;
    if (s === 0) {
      const neutral = Math.round(l * 255);
      return { r: neutral, g: neutral, b: neutral };
    }
    const q = l < 0.5 ? l * (1 + s) : l + s - l * s;
    const p = 2 * l - q;
    const channel = (offset) => {
      let t = hue + offset;
      if (t < 0) t += 1;
      if (t > 1) t -= 1;
      if (t < 1 / 6) return p + (q - p) * 6 * t;
      if (t < 1 / 2) return q;
      if (t < 2 / 3) return p + (q - p) * (2 / 3 - t) * 6;
      return p;
    };
    return { r: channel(1 / 3) * 255, g: channel(0) * 255, b: channel(-1 / 3) * 255 };
  };

  const detectShellAppearance = () => {
    const root = document.documentElement;
    const nativeTheme = root?.getAttribute("data-theme");
    if (nativeTheme === "dark" || nativeTheme === "light") return nativeTheme;
    if (root?.classList?.contains("electron-dark")) return "dark";
    if (root?.classList?.contains("electron-light")) return "light";
    try { return window.matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light"; } catch {}
    return "light";
  };

  const makeAdaptivePalette = (sample, shell) => {
    const source = sample || { r: 108, g: 126, b: 136 };
    const hsl = rgbToHsl(source);
    const hue = hsl.s < 0.12 ? 214 : hsl.h;
    const saturation = clamp(hsl.s, 0.38, 0.72);
    const accent = hslToRgb({ h: hue, s: saturation, l: shell === "light" ? 0.42 : 0.66 });
    const accentAlt = hslToRgb({ h: hue + 12, s: saturation * 0.82, l: shell === "light" ? 0.52 : 0.73 });
    const secondary = hslToRgb({ h: hue - 24, s: saturation * 0.64, l: shell === "light" ? 0.56 : 0.62 });
    const highlight = hslToRgb({ h: hue + 24, s: saturation * 0.76, l: shell === "light" ? 0.36 : 0.58 });
    const neutral = (lightness, chroma = 0.08) => rgbToHex(hslToRgb({ h: hue, s: chroma, l: lightness }));
    return shell === "light" ? {
      background: neutral(0.965, 0.07),
      panel: neutral(0.987, 0.035),
      panelAlt: neutral(0.945, 0.09),
      accent: rgbToHex(accent),
      accentAlt: rgbToHex(accentAlt),
      secondary: rgbToHex(secondary),
      highlight: rgbToHex(highlight),
      text: neutral(0.13, 0.10),
      muted: neutral(0.42, 0.08),
      line: `rgba(${Math.round(accent.r)}, ${Math.round(accent.g)}, ${Math.round(accent.b)}, .24)`,
    } : {
      background: neutral(0.055, 0.045),
      panel: neutral(0.085, 0.04),
      panelAlt: neutral(0.125, 0.05),
      accent: rgbToHex(accent),
      accentAlt: rgbToHex(accentAlt),
      secondary: rgbToHex(secondary),
      highlight: rgbToHex(highlight),
      text: neutral(0.93, 0.025),
      muted: neutral(0.69, 0.03),
      line: `rgba(${Math.round(accent.r)}, ${Math.round(accent.g)}, ${Math.round(accent.b)}, .28)`,
    };
  };

  // HSL lightness alone loses both value and chroma when a set of swatches
  // shares a hue. Map the sample's brightness into the shell's readable range,
  // then add its original channel differences back to the glass.
  const makeStudioSelectedPalette = (sample, shell) => {
    const source = rgbToHsl(sample);
    const chroma = (Math.max(sample.r, sample.g, sample.b) - Math.min(sample.r, sample.g, sample.b)) / 255;
    const saturation = source.s < .015 ? 0 : clamp(source.s * (.42 + .58 * chroma), .05, .78);
    const light = shell === "light";
    const value = .2126 * sample.r + .7152 * sample.g + .0722 * sample.b;
    // Fixed shells have to fit the full ramp into one polarity. Follow mode
    // can use a wider part of the ramp to separate neighbouring shades, even
    // after the glass has been composited over a dark video frame.
    const follow = studioPaletteMode === 0;
    const center = light
      ? (follow ? clamp(113 + .55 * value, 183, 250) : 181 + .27 * value)
      : (follow ? Math.min(62, 11 + .35 * value) : 12 + .215 * value);
    // Limit chroma as a whole. Clipping separate channels can turn greens
    // into luminous glass or make two highlights converge on white.
    const spread = Math.min(follow ? .75 : (light ? .67 : .61),
      (center - 6) / Math.max(1, value - Math.min(sample.r, sample.g, sample.b)),
      (255 - center) / Math.max(1, Math.max(sample.r, sample.g, sample.b) - value));
    const channel = c => center + (c - value) * spread;
    const panel = rgbToHex({ r: channel(sample.r), g: channel(sample.g), b: channel(sample.b) });
    const edge = light ? 255 : 0;
    const tone = (s, l, offset = 0) => rgbToHex(hslToRgb({ h: source.h + offset, s, l }));
    const accentSaturation = source.s < .015 ? 0 : clamp(source.s * (.78 + .22 * chroma), .08, .85);
    const accentLightness = light ? .24 + source.l * .15 : .59 + source.l * .22;
    const accent = tone(accentSaturation, accentLightness);
    const accentRgb = parseRgb(accent);
    return {
      background: rgbToHex(compositeColor(panel, { r: edge, g: edge, b: edge }, .78)),
      panel,
      panelAlt: rgbToHex(compositeColor(panel, accentRgb, .92)),
      accent,
      accentAlt: tone(accentSaturation * .85, light ? accentLightness + .08 : accentLightness + .05, 8),
      secondary: tone(accentSaturation * .70, light ? .42 : .68, -16),
      highlight: tone(accentSaturation * .80, light ? .37 : .65, 16),
      text: tone(saturation * .38, light ? .075 : .97),
      muted: tone(saturation * .30, light ? .32 : .78),
      line: `rgba(${accentRgb.r}, ${accentRgb.g}, ${accentRgb.b}, ${light ? ".24" : ".28"})`,
    };
  };

  const wallpaperTextRoles = (palette, shell, picked) => {
    const light = shell === "light";
    const accent = rgbToHsl(parseRgb(palette.accent));
    const muted = rgbToHex(hslToRgb({ h: accent.h, s: accent.s * .42,
      l: picked ? (light ? .165 : .915) : (light ? .23 : .87) }));
    const link = rgbToHex(hslToRgb({ ...accent, l: picked ? (light ? .16 : .92) : (light ? .23 : .86) }));
    const foregrounds = [palette.text, muted, link].map((color) => relativeLuminance(parseRgb(color)));
    // Test the darkest backdrop for light material and the brightest for dark.
    // Wallpaper filters, video and scene motion can all reach those extremes.
    const edge = light ? 0 : 255;
    const backdrop = { r: edge, g: edge, b: edge };
    let minimumOpacity = 50;
    for (; minimumOpacity < 100; minimumOpacity += 1) {
      const surface = relativeLuminance(compositeColor(palette.panel, backdrop, minimumOpacity / 100));
      if (foregrounds.every((ink) => (Math.max(surface, ink) + .05) / (Math.min(surface, ink) + .05) >= 4.55)) break;
    }
    return { muted, link, contrastFloor: String(minimumOpacity / 100) };
  };

  const makeStudioWallpaperPalette = (sample, shell, adaptive) => {
    const source = sample ? rgbToHsl(sample) : { h: 0, s: 0 };
    const saturation = source.s < .12 ? 0 : clamp(source.s, .38, .74);
    const light = shell === "light";
    const tone = (amount, lightness) => rgbToHex(hslToRgb({
      h: source.h, s: saturation * amount, l: lightness,
    }));
    return {
      background: tone(.78, light ? .94 : .10),
      panel: tone(.90, light ? .92 : .15),
      panelAlt: tone(.95, light ? .85 : .23),
      text: tone(.64, light ? .11 : .95),
      accent: saturation ? adaptive.accent : tone(0, light ? .37 : .70),
    };
  };

  const resolvedShell = () => {
    if (studioPaletteMode === 2) return "light";
    if (studioPaletteMode === 3) return "dark";
    // A chosen sample takes the place of automatic image analysis. Only the
    // "follow wallpaper" option may switch material polarity on a swatch click.
    if (studioPaletteMode === 0 && studioPaletteColor) {
      return relativeLuminance(parseRgb(studioPaletteColor)) >= .32 ? "light" : "dark";
    }
    if (studioPaletteMode === 0 && artAnalysis?.shell) return artAnalysis.shell;
    if (UI_MODE === "wallpaper-only") return detectShellAppearance();
    if (THEME.appearance === "light" || THEME.appearance === "dark") return THEME.appearance;
    // Image luminance may tune accents and scrims, but auto appearance follows
    // Codex/ChatGPT (or the OS fallback) so a bright wallpaper cannot flip a
    // native dark session back to a light shell after analysis.
    return detectShellAppearance();
  };

  const applyTheme = (root, shell) => {
    const declaredColors = THEME.colors && typeof THEME.colors === "object" ? THEME.colors : {};
    const legacyPalette = THEME.palette && typeof THEME.palette === "object" ? THEME.palette : {};
    // Some themes use the full `colors` contract; older Windows themes used
    // `palette.accent`. Accept both while keeping one renderer source.
    const colors = Object.keys(declaredColors).length ? declaredColors : legacyPalette;
    const hasExplicitKeyList = Array.isArray(THEME.explicitColorKeys);
    const explicit = new Set(hasExplicitKeyList ? THEME.explicitColorKeys : []);
    if (!hasExplicitKeyList && (THEME.colorMode === "explicit" || !Object.hasOwn(THEME, "colorMode"))) {
      for (const key of Object.keys(declaredColors)) explicit.add(key);
    }
    if (typeof legacyPalette.accent === "string") explicit.add("accent");
    const explicitAlpha = (name) => {
      const value = declaredColors[name];
      if (!explicit.has(name) || typeof value !== "string") return null;
      const source = value.trim();
      const supplied = /^#(?:[0-9a-f]{4}|[0-9a-f]{8})$/i.test(source)
        || /^rgba?\(\s*[\d.]+\s*,\s*[\d.]+\s*,\s*[\d.]+\s*,\s*[\d.]+\s*\)$/i.test(source);
      return supplied ? parseRgb(source)?.alpha ?? null : null;
    };
    // Preferences are supplied by the local injector, never by the theme ZIP.
    // Transparency is the visible wallpaper percentage (30 => alpha .70).
    const userAlpha = typeof panelTransparency === "number" && Number.isFinite(panelTransparency) &&
      panelTransparency >= 0 && panelTransparency <= 100 ? (100 - panelTransparency) / 100 : null;
    const panelAlpha = userAlpha ?? explicitAlpha("panel") ?? 0.70;
    const backgroundAlpha = userAlpha ?? explicitAlpha("background") ?? panelAlpha;
    const panelAltAlpha = userAlpha ?? explicitAlpha("panelAlt") ?? panelAlpha;
    if (studioFocused && userAlpha !== null) {
      setStyleProperty(root, "--ds-user-surface-alpha", String(Math.max(userAlpha, 0.93)));
    } else if (studioFocused) setStyleProperty(root, "--ds-user-surface-alpha", "0.93");
    else if (userAlpha !== null) setStyleProperty(root, "--ds-user-surface-alpha", String(userAlpha));
    else root.style.removeProperty("--ds-user-surface-alpha");
    const uploadAlphas = {
      "--ds-upload-panel-alpha": panelAlpha,
      "--ds-upload-bg-alpha": backgroundAlpha,
      "--ds-upload-panel-alt-alpha": panelAltAlpha,
    };
    for (const [name, alpha] of Object.entries(uploadAlphas)) {
      if (alpha !== null) setStyleProperty(root, name, String(alpha));
      else root.style.removeProperty(name);
    }
    if (Object.values(uploadAlphas).some((alpha) => alpha !== null)) {
      setAttribute(root, "data-dream-upload-alpha", "true");
    } else root.removeAttribute("data-dream-upload-alpha");
    const selected = studioPaletteMode !== 1 && studioPaletteColor ? parseRgb(studioPaletteColor) : null;
    const adaptive = selected ? makeStudioSelectedPalette(selected, shell) : makeAdaptivePalette(artAnalysis?.accentRgb, shell);
    if (UI_MODE === "wallpaper-only") {
      const useWallpaperColors = Boolean(selected || (artAnalysis && [0, 2, 3].includes(studioPaletteMode)));
      const palette = selected ? adaptive : useWallpaperColors ? makeStudioWallpaperPalette(artAnalysis.accentRgb, shell, adaptive) : adaptive;
      setStyleProperty(root, "--ds-wallpaper-base", palette.background);
      setStyleProperty(root, "--ds-wallpaper-tint", palette.panel);
      setStyleProperty(root, "--ds-wallpaper-accent", palette.accent);
      if (studioPaletteMode === 2 || studioPaletteMode === 3 || useWallpaperColors) {
        const { muted, link, contrastFloor } = wallpaperTextRoles(palette, shell, Boolean(selected));
        const ink = readableAccentInk(palette.accent, palette.panel, 1);
        setAttribute(root, "data-dream-wallpaper-palette", shell);
        for (const [name, color] of Object.entries({
          text: palette.text, muted, link, surface: palette.panel, raised: palette.panelAlt,
          accent: palette.accent, ink, contrast: contrastFloor,
          "button-shade": ink === "rgb(0 0 0)" ? "#fff" : "#000",
        })) setStyleProperty(root, `--ds-auto-${name}`, color);
      } else root.removeAttribute("data-dream-wallpaper-palette");
      if (useWallpaperColors) setAttribute(root, "data-dream-wallpaper-colors", "");
      else root.removeAttribute("data-dream-wallpaper-colors");
      if (selected) setAttribute(root, "data-dream-picked-color", "");
      else root.removeAttribute("data-dream-picked-color");
      return;
    }
    const legacyLight = (THEME.appearance === undefined || THEME.appearance === "auto"
      || THEME.appearance === "none")
      && THEME.colorMode !== "explicit" && shell === "light";
    const structural = new Set(["background", "panel", "panelAlt", "text", "muted"]);
    const pick = (name) => {
      const allowExplicit = !selected && explicit.has(name) && !(legacyLight && structural.has(name));
      return allowExplicit && typeof colors[name] === "string" ? colors[name] : adaptive[name];
    };
    const accent = pick("accent");
    const accentAlt = !selected && explicit.has("accentAlt") ? pick("accentAlt") : (!selected && explicit.has("accent") ? accent : adaptive.accentAlt);
    const variables = {
      "--ds-bg": pick("background"),
      "--ds-panel": pick("panel"),
      "--ds-panel-2": pick("panelAlt"),
      "--ds-green": accent,
      "--ds-lime": accentAlt,
      "--ds-cyan": pick("secondary"),
      "--ds-purple": pick("highlight"),
      "--ds-text": pick("text"),
      "--ds-muted": pick("muted"),
      "--ds-line": !selected && explicit.has("line") && typeof colors.line === "string" ? colors.line : adaptive.line,
    };

    for (const [name, value] of Object.entries(variables)) {
      if (typeof value === "string" && value) setStyleProperty(root, name, value);
    }
    if (selected || explicit.has("accent")) {
      const accentInk = readableAccentInk(
        accent,
        variables["--ds-panel"],
        panelAlpha ?? 0.94,
      );
      if (accentInk) setStyleProperty(root, "--ds-on-accent", accentInk);
    } else if (studioSelectedInk) root.style.removeProperty("--ds-on-accent");
    studioSelectedInk = Boolean(selected);
    const publicColors = {
      "--ds-theme-color-background": `rgb(${rgbString(variables["--ds-bg"])} / ${backgroundAlpha})`,
      "--ds-theme-color-panel": `rgb(${rgbString(variables["--ds-panel"])} / ${panelAlpha})`,
      "--ds-theme-color-panel-alt": `rgb(${rgbString(variables["--ds-panel-2"])} / ${panelAltAlpha})`,
      "--ds-theme-color-accent": variables["--ds-green"],
      "--ds-theme-color-accent-alt": variables["--ds-lime"],
      "--ds-theme-color-secondary": variables["--ds-cyan"],
      "--ds-theme-color-highlight": variables["--ds-purple"],
      "--ds-theme-color-text": variables["--ds-text"],
      "--ds-theme-color-muted": variables["--ds-muted"],
      "--ds-theme-color-line": variables["--ds-line"],
    };
    for (const [name, value] of Object.entries(publicColors)) {
      if (typeof value === "string" && value) setStyleProperty(root, name, value);
    }
    setStyleProperty(root, "--ds-theme-surface-radius", "12px");
    setStyleProperty(root, "--ds-theme-surface-opacity", "1");
    setStyleProperty(root, "--ds-theme-surface-blur", "0px");
    setStyleProperty(root, "--ds-theme-font-family", "system");
    setStyleProperty(root, "--ds-theme-font-scale", "1");
    setStyleProperty(root, "--ds-theme-surface-border-alpha", "0.14");
    setStyleProperty(root, "--ds-theme-surface-shadow", "soft");
    setStyleProperty(root, "--ds-theme-image-zoom", "1");
    setStyleProperty(root, "--ds-theme-image-dim", "0");
    setStyleProperty(root, "--ds-theme-image-task-intensity", "0.35");
    setStyleProperty(root, "--ds-theme-density-scale", "standard");
    setStyleProperty(root, "--ds-theme-motion-level", "standard");
    const rgbVariables = {
      "--ds-bg-rgb": variables["--ds-bg"],
      "--ds-panel-rgb": variables["--ds-panel"],
      "--ds-panel-2-rgb": variables["--ds-panel-2"],
      "--ds-accent-rgb": variables["--ds-green"],
      "--ds-accent-alt-rgb": variables["--ds-lime"],
      "--ds-secondary-rgb": variables["--ds-cyan"],
      "--ds-highlight-rgb": variables["--ds-purple"],
      "--ds-text-rgb": variables["--ds-text"],
      "--ds-muted-rgb": variables["--ds-muted"],
      "--ds-line-rgb": variables["--ds-line"],
    };
    for (const [name, value] of Object.entries(rgbVariables)) {
      const rgb = rgbString(value);
      if (rgb) setStyleProperty(root, name, rgb);
    }
    setStyleProperty(root, "--dream-skin-name", cssString(THEME.name || "Codex 动态壁纸"));
    setStyleProperty(root, "--dream-skin-tagline", cssString(THEME.tagline || "Make something wonderful."));
    setStyleProperty(root, "--dream-skin-quote", cssString(THEME.quote || "MAKE SOMETHING WONDERFUL"));
    setStyleProperty(root, "--dream-skin-brand-subtitle", cssString(
      THEME.brandSubtitle || "CODEX DREAM SKIN",
    ));
    setStyleProperty(root, "--dream-skin-status", cssString(THEME.statusText || "DREAM SKIN ONLINE"));
    setStyleProperty(root, "--dream-skin-project-prefix", cssString(THEME.projectPrefix || "选择项目 · "));
    setStyleProperty(root, "--dream-skin-project-label", cssString(THEME.projectLabel || "◉  选择项目"));
  };

  const applyArtMetadata = (root) => {
    const profile = artAnalysis || ART_METADATA;
    const inferredSafe = profile?.safeArea || "center";
    const safeArea = ART.safeArea && ART.safeArea !== "auto" ? ART.safeArea : inferredSafe;
    const canonicalSafe = ["left", "right", "center", "none"].includes(safeArea)
      ? safeArea : "center";
    const focusX = typeof ART.focusX === "number" ? ART.focusX
      : profile?.focusX ?? (safeArea === "left" ? 0.72 : safeArea === "right" ? 0.28 : 0.5);
    const focusY = typeof ART.focusY === "number" ? ART.focusY : profile?.focusY ?? 0.5;
    const taskMode = ART.taskMode && ART.taskMode !== "auto"
      ? ART.taskMode : profile?.taskMode || "ambient";
    // Video wallpapers cover the full window like a wide artwork. Without
    // this, the shell keeps its opaque --ds-bg and the fixed video layer is
    // only visible around the content surfaces, never through them.
    const videoActive = videoConfig.mediaType === "video";
    const wide = videoActive || profile?.wide || profile?.aspect === "wide" || profile?.aspect === "ultrawide";
    const aspect = profile?.aspect || "unknown";
    const focusXValue = `${(clamp(focusX, 0, 1) * 100).toFixed(2)}%`;
    const focusYValue = `${(clamp(focusY, 0, 1) * 100).toFixed(2)}%`;

    setAttribute(root, "data-dream-art-wide", wide ? "true" : "false");
    setAttribute(root, "data-dream-art-safe", canonicalSafe);
    setAttribute(root, "data-dream-task-mode", taskMode);
    setAttribute(root, "data-dream-art-safe-area", safeArea);
    setAttribute(root, "data-dream-art-task-mode", taskMode);
    setAttribute(root, "data-dream-art-aspect", aspect);
    setAttribute(root, "data-dream-art-ready", artAnalysis ? "true" : "false");
    setStyleProperty(root, "--dream-art-focus-x", focusXValue);
    setStyleProperty(root, "--dream-art-focus-y", focusYValue);
    setStyleProperty(root, "--dream-art-position", `${focusXValue} ${focusYValue}`);
    setStyleProperty(root, "--dream-skin-focus-x", focusXValue);
    setStyleProperty(root, "--dream-skin-focus-y", focusYValue);
    setStyleProperty(root, "--dream-skin-art-position", `${focusXValue} ${focusYValue}`);
    setStyleProperty(root, "--ds-theme-image-focus-x", String(Number(focusX.toFixed(4))));
    setStyleProperty(root, "--ds-theme-image-focus-y", String(Number(focusY.toFixed(4))));
    const framing = wallpaperFraming;
    if (framing) {
      const { mode, zoom, x, y } = framing;
      const position = `${x * 100}% ${y * 100}%`;
      const ratio = posterAspect ?? profile?.ratio;
      const imageSize = zoom > 1 && ratio > 0
        ? `max(${100 * zoom}vw, ${100 * zoom * ratio}vh) auto` : mode;
      const offset = `${100 * (1 - zoom) * (x - .5)}%, ${100 * (1 - zoom) * (y - .5)}%`;
      setStyleProperty(root, "--dream-wallpaper-fit", mode);
      setStyleProperty(root, "--dream-wallpaper-position", position);
      if (UI_MODE === "full") setStyleProperty(root, "--ds-art-position", position);
      setStyleProperty(root, "--dream-wallpaper-image-size", imageSize);
      setStyleProperty(root, "--dream-wallpaper-zoom", zoom);
      setStyleProperty(root, "--dream-wallpaper-offset", offset);
    } else {
      for (const name of ["--dream-wallpaper-fit", "--dream-wallpaper-position", "--ds-art-position",
        "--dream-wallpaper-image-size", "--dream-wallpaper-zoom", "--dream-wallpaper-offset"]) root.style.removeProperty(name);
      if (typeof ART.focusX === "number" || typeof ART.focusY === "number") {
        setStyleProperty(root, "--dream-wallpaper-position", `${focusXValue} ${focusYValue}`);
      }
    }
  };

  let wallpaperFraming = THEME.wallpaperFraming;
  let panelTransparency = THEME.userTransparency;
  let studioGlass = null;
  let studioPaletteMode = null;
  let studioPaletteColor = null;
  let studioSelectedInk = false;
  let titlebarGlass = null;

  const clearTitlebarGlass = (keepLayer = null) => {
    if (!titlebarGlass) return;
    const { frame, layer, observer, zoomObserver } = titlebarGlass;
    observer.disconnect();
    zoomObserver?.disconnect();
    if (layer !== keepLayer) {
      frame.removeAttribute("data-dream-titlebar-pane");
      layer.remove();
    }
    titlebarGlass = null;
  };

  const syncTitlebarGlass = () => {
    if (UI_MODE !== "wallpaper-only" || typeof ResizeObserver !== "function") return clearTitlebarGlass();
    const frame = document.querySelector('[data-app-shell-frame][data-app-shell-application-menu-bar]');
    const menu = frame?.querySelector(':scope > :has(> [role="menubar"][data-orientation="horizontal"])');
    const workspace = frame?.querySelector(':scope > [data-app-shell-workspace-row]');
    const headers = [...(workspace?.querySelectorAll('[data-app-shell-titlebar="true"]') ?? [])];
    const sidebar = workspace?.querySelector("aside.app-shell-left-panel");
    if (!menu || !headers.length) return clearTitlebarGlass();
    // A native sidebar or header remount only needs new observers.
    const retained = titlebarGlass?.frame === frame && titlebarGlass.layer.parentElement === frame
      ? titlebarGlass.layer : null;
    if (retained && titlebarGlass.menu === menu && titlebarGlass.workspace === workspace &&
        titlebarGlass.sidebar === sidebar && titlebarGlass.headers.length === headers.length &&
        headers.every((header, i) => header === titlebarGlass.headers[i])) return;
    clearTitlebarGlass(retained);

    // Clipping a pseudo-element on the application frame invalidates the
    // accessibility tree for the whole transcript during a native resize.
    // Keep the moving geometry on one non-interactive decorative child.
    const layer = retained ?? document.createElement("div");
    if (!retained) {
      layer.setAttribute("data-dream-titlebar-layer", "");
      layer.setAttribute("aria-hidden", "true");
      frame.prepend(layer);
    }
    let lastSidebarWidth = 0;
    const paint = () => {
      const frameRect = frame.getBoundingClientRect();
      const menuRect = menu.getBoundingClientRect();
      const header = headers.find((element) => element.getClientRects().length > 0 && element.offsetHeight > 0);
      const rect = header?.getBoundingClientRect();
      if (!rect?.width || !rect.height || !menuRect.height || rect.top < menuRect.bottom - 1) {
        frame.removeAttribute("data-dream-titlebar-pane");
        return;
      }

      const style = getComputedStyle(header);
      // Include the native header's outside margins and snap outward at fractional DPI.
      const scale = window.devicePixelRatio || 1;
      const headerZoom = header.currentCSSZoom || 1;
      const frameZoom = frame.currentCSSZoom || 1;
      const cssLength = (length) => `${length / frameZoom}px`;
      // Fractional DPI can expose an exact half pixel as e.g. 58.499999.
      // Stay well below Chromium's layout unit when resolving those ties.
      const nearestPixel = edge => Math.round(edge * scale + 1e-4);
      const snapEnd = (edge) => Math.ceil((edge * scale) - 1e-4) / scale;
      const leftEdge = rect.left - (parseFloat(style.marginLeft) || 0) * headerZoom;
      const rightEdge = rect.right + (parseFloat(style.marginRight) || 0) * headerZoom;
      const docked = frame.getAttribute("data-app-shell-responsive-sidebar") === "false" &&
        frame.getAttribute("data-app-shell-docking-peek") !== "true";
      // The shell can remount the sidebar before the deferred route scan.
      let panel = sidebar;
      if (docked && !panel?.isConnected && frame.getAttribute("data-app-shell-sidebar-open") === "true") {
        panel = workspace.querySelector("aside.app-shell-left-panel");
      }
      const sidebarRect = docked && panel?.getBoundingClientRect();
      const width = sidebarRect?.width || 0;
      if (width && lastSidebarWidth && width !== lastSidebarWidth && titlebarGlass?.frame === frame &&
          frame.getAttribute("data-app-shell-sidebar-open") === "true") {
        titlebarGlass.sidebarQuietAt = now() + 100;
      }
      lastSidebarWidth = width;
      // The sidebar paints to its nearest device pixel. Flooring the adjoining
      // clip instead doubles the glass over one column as the handle moves.
      const sharedEdge = sidebarRect?.width && sidebarRect.height && Math.abs(sidebarRect.right - leftEdge) * scale <= 1;
      const leftPixel = sharedEdge ? nearestPixel(sidebarRect.right) : Math.floor(leftEdge * scale);
      const leftOffset = Math.max(0, leftPixel / scale - frameRect.left);
      const rightOffset = Math.min(frameRect.width, Math.ceil(rightEdge * scale) / scale - frameRect.left);
      const left = cssLength(leftOffset);
      const right = cssLength(rightOffset);
      // Feature routes can use a short drag-only header above the sidebar.
      // Keep the menu pane full width until its neighboring glass starts.
      const join = sidebarRect?.height ? Math.max(rect.top, sidebarRect.top) : rect.top;
      // A shared edge must use the panel’s rounded physical pixel on both axes.
      // Rounding outward here would paint the first sidebar row twice.
      const joinEdge = sharedEdge && sidebarRect.top >= menuRect.bottom - 1 && sidebarRect.top <= rect.bottom
        ? nearestPixel(sidebarRect.top) / scale : snapEnd(Math.min(join, rect.bottom));
      const seam = cssLength(joinEdge - menuRect.top);
      setStyleProperty(layer, "--ds-titlebar-menu-height", seam);
      setStyleProperty(layer, "--ds-titlebar-split-clip", `inset(${seam} ${cssLength(frameRect.width - rightOffset)} 0 ${left})`);
      setStyleProperty(layer, "--ds-titlebar-pane-top", cssLength(menuRect.top - frameRect.top));
      setStyleProperty(layer, "--ds-titlebar-pane-height", cssLength(snapEnd(rect.bottom) - menuRect.top));
      // Flat chrome covers the menu as well. Its sidebar includes the native
      // top inset, so meet it at the menu edge, not at the glass join.
      const flat = cssLength(nearestPixel(menuRect.bottom) / scale - menuRect.top);
      const outline = edge => `polygon(0 0,100% 0,100% ${edge},${right} ${edge},${right} 100%,${left} 100%,${left} ${edge},0 ${edge})`;
      setStyleProperty(layer, "--ds-titlebar-pane-base-clip", outline(flat));
      setStyleProperty(layer, "--ds-titlebar-pane-clip", outline(seam));
      setAttribute(frame, "data-dream-titlebar-pane", "");
    };
    const observer = new ResizeObserver(paint);
    // Codex changes an inherited CSS variable without resizing the window.
    // Respond to the token change before the next frame can be drawn.
    const zoomToken = () => [frame.style.zoom, frame.style.getPropertyValue("--codex-window-zoom"),
      document.documentElement.style.getPropertyValue("--codex-window-zoom")].join(";");
    let appliedZoom = zoomToken();
    const zoomObserver = typeof MutationObserver === "function" ? new MutationObserver((changes) => {
      const nextZoom = zoomToken();
      if (nextZoom !== appliedZoom || changes.some(({ attributeName }) => attributeName !== "style")) {
        appliedZoom = nextZoom;
        paint();
      }
    }) : null;
    zoomObserver?.observe(frame, { attributes: true, attributeFilter: [
      "style", "data-app-shell-responsive-sidebar", "data-app-shell-docking-peek",
    ] });
    zoomObserver?.observe(document.documentElement, { attributes: true, attributeFilter: ["style"] });
    titlebarGlass = { frame, layer, menu, workspace, headers, sidebar, observer, zoomObserver, paint, sidebarQuietAt: 0 };
    for (const element of [frame, menu, workspace, ...headers]) observer.observe(element);
    if (sidebar) observer.observe(sidebar);
    paint();
  };

  const studioAreas = ["sidebar", "menu", "titlebar", "composer", "assistant", "user"];
  const timeline = "[data-app-action-timeline-scroll], .thread-scroll-container";
  // Keep only the two outer edges of each contiguous group. The glass and
  // its moving reflection must both stop at a user message or separator.
  const readingRuns = new WeakMap();
  let timelineQuietAt = 0;
  const composerSurface = '[class*="ComposerLayoutBody"], [data-in-progress-fixed-content] .bg-surface-elevated-secondary, ' +
    '[data-codex-composer-root] > .justify-center.select-none > span.bg-surface.rounded-full';

  // Move two small, pre-painted strips along a rounded rectangle. Timing
  // follows distance, not angle, so it doesn't race along the long edges.
  // Only a size change rebuilds this path. No script runs on animation frames.
  const breathing = (() => {
    const tracks = new Map();
    const owned = new WeakSet();
    let observer, sizes, serial = 0, level = 0;
    function path(width, height, radius) {
      const frames = [];
      let distance = 0;
      const point = (x, y, angle, step) => {
        distance += step;
        frames.push({ offset: distance, transform: "translate3d(" + x + "px," + y + "px,0) rotate(" + angle + "deg)" });
      };
      const r = Math.max(0, radius - 1);
      const lineX = width - 2 * radius, lineY = height - 2 * radius;
      const corner = (cx, cy, start) => {
        for (let n = 1; n <= 8; n++) {
          const a = start + n * 90 / 8, t = a * Math.PI / 180;
          point(cx + r * Math.sin(t), cy - r * Math.cos(t), a, r * Math.PI / 16);
        }
      };
      point(radius, 1, 0, 0);
      point(width - radius, 1, 0, lineX);
      corner(width - radius, radius, 0);
      point(width - 1, height - radius, 90, lineY);
      corner(width - radius, height - radius, 90);
      point(radius, height - 1, 180, lineX);
      corner(radius, height - radius, 180);
      point(1, radius, 270, lineY);
      corner(radius, radius, 270);
      for (const f of frames) f.offset /= distance;
      // Give the narrow timer a slow lap too, even when its label is short.
      return { frames, duration: Math.max(11500, Math.min(32000, distance * 11)) };
    }
    function stop(node, track) {
      sizes?.unobserve(node);
      track.travels?.forEach(animation => animation.cancel());
      track.slot?.remove();
      node.removeAttribute("data-dream-orbit-anchor");
      track.slot = track.travels = track.geometry = null;
      track.covered = false;
    }
    function resize(node, track) {
      const css = window.getComputedStyle(node);
      const scale = node.currentCSSZoom || 1;
      const box = node.getBoundingClientRect();
      const w = box.width / scale, h = box.height / scale;
      if (w < 24 || h < 18 || h > 680 || css.visibility !== "visible" ||
          !css.getPropertyValue("--ds-reflective")) return stop(node, track);
      const radius = Math.min(w / 2, h / 2, parseFloat(css.borderTopLeftRadius) || 0);
      const geometry = [w, h, radius, scale].join("/");
      if (geometry === track.geometry) return;
      if (!track.slot) {
        // Never replace a host anchor or add a child to the native text editor.
        if (css.anchorName !== "none" && css.anchorName !== "--ds-reflection") return;
        const name = "--ds-orbit-" + (++serial);
        const slot = track.slot = document.createElement("span");
        slot.inert = true;
        slot.setAttribute("aria-hidden", "true");
        slot.setAttribute("data-dream-orbit", name);
        slot.style.positionAnchor = name;
        slot.style.setProperty("--ds-orbit-strength", String(level));
        slot.append(document.createElement("span"), document.createElement("span"));
        owned.add(slot);
        node.setAttribute("data-dream-orbit-anchor", name);
        document.body.appendChild(slot);
        sizes.observe(node);
      }
      track.geometry = geometry;
      const slot = track.slot;
      slot.style.zoom = String(scale / (document.body.currentCSSZoom || 1));
      slot.style.borderRadius = radius + "px";
      slot.style.setProperty("--ds-orbit-length", Math.min(182, w * .42) + "px");
      const { frames, duration } = path(w, h, radius);
      if (track.travels) {
        const phase = track.travels[0].effect.getComputedTiming().progress ?? 0;
        for (const animation of track.travels) {
          animation.effect.setKeyframes(frames);
          animation.effect.updateTiming({ duration });
          animation.currentTime = phase * duration;
        }
      } else {
        // Half of this path is the exact 180° reflection of the first half.
        // iterationStart keeps that relationship through pause and retiming.
        track.travels = Array.from(slot.children, (beam, index) => {
          const animation = beam.animate(frames, { duration, iterations: Infinity, iterationStart: index / 2 });
          animation.id = "ds-orbit";
          return animation;
        });
        follow(node, node.hasAttribute("data-dream-reflection-anchor"));
      }
    }
    function follow(node, hovering) {
      const track = tracks.get(node);
      if (!track?.travels) return;
      track.slot.toggleAttribute("data-following", hovering);
      for (const animation of track.travels) {
        if (hovering || track.covered) animation.pause();
        else if (animation.playState === "paused") animation.play();
      }
    }
    // During a route transition an old and a new editor can briefly overlap.
    // Body-level anchors do not inherit their stacking order. Resolve it only
    // when surfaces appear, disappear or change size, never on a timer tick.
    function resolveOverlap() {
      const items = Array.from(tracks).filter(([,track]) => track.slot);
      const covered = new Set();
      if (items.length > 1) {
        const boxes = items.map(([node]) => node.getBoundingClientRect());
        for (let i = 0; i < items.length - 1; ++i) {
          for (let j = i + 1; j < items.length; ++j) {
            const a = boxes[i], b = boxes[j];
            const left = Math.max(a.left,b.left), right = Math.min(a.right,b.right);
            const top = Math.max(a.top,b.top), bottom = Math.min(a.bottom,b.bottom);
            if (right - left <= 1 || bottom - top <= 1) continue;
            const front = document.elementFromPoint((left + right)/2, (top + bottom)/2);
            if (items[i][0].contains(front)) covered.add(items[j][0]);
            else if (items[j][0].contains(front)) covered.add(items[i][0]);
          }
        }
      }
      for (const [node, track] of items) {
        if (!!track.covered === covered.has(node)) continue;
        track.covered = covered.has(node);
        track.slot.toggleAttribute("data-covered", track.covered);
        follow(node, track.slot.hasAttribute("data-following"));
      }
    }
    function collect(root) {
      if (!observer || !root?.querySelectorAll) return;
      const watch = node => {
        if (tracks.has(node) || !node.isConnected || node.closest('[data-app-shell-active-page="false"]')) return;
        tracks.set(node, {});
        observer.observe(node);
      };
      if (root.matches?.(composerSurface)) watch(root);
      for (const node of root.querySelectorAll(composerSurface)) watch(node);
    }
    function reconcile(records) {
      if (!observer) return;
      let removed = false;
      for (const [node, track] of tracks) {
        if (node.isConnected && node.matches(composerSurface) && !node.closest('[data-app-shell-active-page="false"]')) continue;
        stop(node, track);
        observer.unobserve(node);
        tracks.delete(node);
        removed = true;
      }
      if (removed) resolveOverlap();
      for (const record of records) {
        if (record.attributeName === "data-app-shell-active-page") collect(record.target);
        if (record.type !== "childList") continue;
        for (const node of record.addedNodes) {
          if (node.nodeType === 1 && !owned.has(node) && !node.closest("[data-turn-transcript]")) collect(node);
        }
      }
    }
    function sync(enabled) {
      const row = studioGlass?.regions.composer;
      const strength = enabled && row?.breathing !== false && row?.enabled !== false ? (row?.gloss ?? studioGlass.gloss) / 100 : 0;
      if (!strength) {
        observer?.disconnect();
        sizes?.disconnect();
        for (const [node, track] of tracks) stop(node, track);
        tracks.clear();
        observer = sizes = null;
        level = 0;
        return;
      }
      if (observer) {
        if (level !== strength) {
          level = strength;
          for (const {slot} of tracks.values()) slot?.style.setProperty("--ds-orbit-strength", String(level));
        }
        return;
      }
      if (!document.body || typeof IntersectionObserver !== "function" || typeof ResizeObserver !== "function" ||
          !window.CSS?.supports?.("anchor-name: attr(data-dream-orbit-anchor type(<custom-ident>))") ||
          !window.Element?.prototype?.animate) return;
      level = strength;
      sizes = new ResizeObserver(entries => {
        for (const {target} of entries) {
          const track = tracks.get(target);
          if (track?.slot) resize(target, track);
        }
        resolveOverlap();
      });
      observer = new IntersectionObserver(entries => {
        for (const {target, intersectionRatio} of entries) {
          const track = tracks.get(target);
          if (!track) continue;
          if (intersectionRatio >= .98 && target.isConnected) resize(target, track);
          else stop(target, track);
        }
        resolveOverlap();
      }, { threshold: [.98] });
      collect(document.body);
    }
    return { sync, follow, reconcile, owns: node => owned.has(node) };
  })();
  // One light across the whole outline, including both arcs at a corner. Move
  // a small texture under stationary masks. Never repaint the wallpaper, write
  // coordinates on the root or measure the transcript for every mouse event.
  const reflections = (() => {
    const composer = composerSurface;
    const reply = '[data-dream-reading], [data-local-conversation-final-assistant], [data-message-author-role="assistant"]';
    const selector = [composer, '[data-user-message-bubble]', '[class*="bg-user-message"]', '[data-local-conversation-final-assistant]',
      '[data-message-author-role="assistant"]', '[data-dream-reading]',
      '.message-bubble', '[data-dot-request-card]'].join(",");
    const blocked = '[role="menu"],[role="dialog"],[aria-modal="true"],[popover],[data-menu-overlay-surface],[data-codex-skin-studio]';
    let surface, light, point, frame, removal, motion, lastTarget, workspace, active = false;
    let pageSlot, dockSlot;
    let x, y, targetX, targetY, previous = 0, halo = 0;
    let cadence = 0, glide = 19;
    // Adding even a hidden child inside a native composer can force style
    // resolution over the entire conversation. Anchor outside that tree.
    // The Studio popover has its own shadow root and top-layer stacking.
    let clipping, resizing, anchored, dirty, reading, banded, bandTop, bandHeight, scrollFrame, resume;
    const mounted = () => surface?.isConnected && light.parentNode === (workspace ? surface : document.body);
    const invalidate = () => {
      if (!surface || removal) return;
      dirty = true;
      if (!frame) frame = window.requestAnimationFrame(paint);
    };
    function position(r, scale) {
      const css = window.getComputedStyle(surface);
      const level = css.getPropertyValue("--ds-lustre");
      if (!level || !css.getPropertyValue("--ds-reflective")) return false;
      const zoom = scale / (document.body.currentCSSZoom || 1);
      if (anchored && !banded) {
        const box = light.getBoundingClientRect();
        // An intervening anchor scope or an animated native transform may
        // isolate the target. Do not replace the application's own anchor.
        if (["x", "y", "width", "height"].some(k => Math.abs(box[k] - r[k]) > 1)) {
          surface.removeAttribute("data-dream-reflection-anchor");
          light.removeAttribute("data-anchored");
          anchored = false;
        }
      }
      if (!anchored || banded) {
        light.style.left = r.left / scale + "px";
        light.style.top = r.top / scale + "px";
        light.style.width = r.width / scale + "px";
        light.style.height = r.height / scale + "px";
      }
      light.style.zoom = String(zoom);
      light.style.borderRadius = css.borderRadius;
      light.style.setProperty("--ds-lustre", level);
      light.toggleAttribute("data-joined", css.getPropertyValue("--ds-joined-reading").trim() === "yes");
      dirty = false;
      return true;
    }
    // A long answer can be thousands of pixels tall. Keep the same beam
    // and mask over a short strip. Its artificial ends are always beyond
    // the 200 px light falloff, even as the response grows under the mouse.
    function readingBox(rect, scale) {
      const run = readingRuns.get(surface);
      const top = run ? run.first.getBoundingClientRect().top : rect.top;
      const bottom = run ? run.last.getBoundingClientRect().bottom : rect.bottom;
      const height = (bottom - top) / scale;
      const slice = Math.min(height, 544);
      const start = Math.max(0, Math.min(height - slice, Math.floor(((targetY - top) / scale - 224) / 96) * 96));
      const y = top + start * scale;
      if (y !== bandTop || slice !== bandHeight) {
        previous = 0;
        dirty = true;
        bandTop = y;
        bandHeight = slice;
      }
      if (dirty || !anchored) {
        const view = scrollFrame?.getBoundingClientRect();
        const cut = view && [view.top - y, rect.right - view.right, y + slice * scale - view.bottom, view.left - rect.left];
        light.style.clipPath = cut?.some(d => d > .5)
          ? "inset(" + cut.map(d => Math.max(0, d / scale) + "px").join(" ") + ")" : "";
      }
      return { left: rect.left, top: y, width: rect.width, height: slice * scale };
    }
    function makeSlot() {
      const slot = document.createElement("span");
      slot.inert = true;
      slot.setAttribute("aria-hidden", "true");
      slot.part.add("glass-contour");
      const beam = document.createElement("span");
      beam.part.add("glass-beam");
      slot.appendChild(beam);
      return slot;
    }
    // Mount one empty slot with the skin. Adding a rendered body child on
    // every hover (even toggling display:none) stalls the desktop host.
    // The popover uses its own shadow tree and must not reparent this slot.
    function pageSlotForBody() {
      if (!pageSlot) {
        pageSlot = makeSlot();
        pageSlot.setAttribute("data-dream-reflection-slot", "");
      }
      if (pageSlot.parentNode !== document.body) document.body.appendChild(pageSlot);
      return pageSlot;
    }
    function mountOutside(css) {
      anchored = (css.anchorName === "none" || surface.hasAttribute("data-dream-plate") || surface.hasAttribute("data-dream-orbit-anchor")) &&
        window.CSS?.supports?.("position-anchor: --ds-reflection");
      if (anchored) {
        surface.setAttribute("data-dream-reflection-anchor", "");
        light.setAttribute("data-anchored", "");
      }
      dirty = true;
      if (typeof IntersectionObserver === "function") {
        clipping = new IntersectionObserver((entries, observer) => {
          const { target, boundingClientRect: box, intersectionRect: view, isIntersecting } = entries.at(-1);
          if (observer !== clipping || target !== surface || workspace) return;
          if (banded) return;
          if (!isIntersecting) return hide();
          const scale = target.currentCSSZoom || 1;
          const cut = [view.top - box.top, box.right - view.right, box.bottom - view.bottom, view.left - box.left];
          light.style.clipPath = cut.some(d => d > .5)
            ? "inset(" + cut.map(d => Math.max(0, d / scale) + "px").join(" ") + ")" : "";
        }, { threshold: [0, 1] });
        clipping.observe(surface);
      }
      if (typeof ResizeObserver === "function") {
        resizing = new ResizeObserver(invalidate);
        resizing.observe(surface);
        if (reading && scrollFrame) resizing.observe(scrollFrame);
        if (reading && readingRuns.has(surface)) resizing.observe(surface.parentElement);
      }
    }
    const hide = () => {
      cancelResume();
      if (frame) window.cancelAnimationFrame(frame);
      frame = previous = 0;
      if (surface) {
        breathing.follow(surface, false);
        document.removeEventListener("pointerleave", leave);
        document.removeEventListener("keydown", leave, true);
        document.removeEventListener("pointerdown", leave, true);
        surface.removeEventListener("pointercancel", hide);
        window.removeEventListener("blur", hide);
        workspace?.removeEventListener("scroll", hide, true);
        workspace?.removeEventListener("beforetoggle", hide, true);
        clipping?.disconnect();
        resizing?.disconnect();
        clipping = resizing = null;
        if (anchored) surface.removeAttribute("data-dream-reflection-anchor");
        anchored = dirty = reading = banded = false;
        scrollFrame = bandTop = bandHeight = null;
        workspace = surface = null;
      }
      lastTarget = null;
      clearTimeout(removal);
      removal = 0;
      if (!light) return;
      if (light === dockSlot) light.remove();
      light.removeAttribute("data-lit");
      light.part.remove("illuminated");
      light.removeAttribute("style");
      light.removeAttribute("data-anchored");
      light.removeAttribute("data-joined");
      light.removeAttribute("data-reading");
      light.removeAttribute("data-dream-reflection");
      point.removeAttribute("style");
      point.removeAttribute("data-smooth");
      point.part.remove("gliding");
      glide = 19;
      light = point = null;
    };
    function leave() {
      if (!surface || removal) return;
      breathing.follow(surface, false);
      light.removeAttribute("data-lit");
      light.part.remove("illuminated");
      lastTarget = null;
      if (frame) window.cancelAnimationFrame(frame);
      frame = 0;
      removal = setTimeout(hide, 145);
    }
    function paint(time) {
      frame = 0;
      if (!mounted() || document.hidden) return hide();
      let r = surface.getBoundingClientRect();
      const scale = surface.currentCSSZoom || 1;
      if (!r.width || !r.height || (!reading && r.height > 680 * scale)) return hide();
      if (reading) {
        // Keep native anchoring for short standalone replies. After growing
        // into a strip, keep it until exit to avoid toggling at line breaks.
        if (!banded && (r.height > 544 * scale || readingRuns.has(surface))) {
          banded = dirty = true;
          light.style.bottom = light.style.right = "auto";
        }
        if (banded) r = readingBox(r, scale);
      }
      if (!workspace && (dirty || !anchored) && !position(r, scale)) return hide();
      // Keep the highlight continuous across rounded corners, even when
      // hit-testing briefly returns the transparent area outside the curve.
      const dx = (targetX - r.left) / scale, dy = (targetY - r.top) / scale;
      const px = Math.max(0, Math.min(dx, r.width / scale));
      const py = Math.max(0, Math.min(dy, r.height / scale));
      if (Math.hypot(dx - px, dy - py) > halo) return leave();
      // Retarget one composited transition. A jump across the field should
      // appear under the pointer immediately, never travel through the text.
      if (previous && px === x && py === y && light.hasAttribute("data-lit")) return;
      const interval = time - previous;
      const smooth = previous > 0 && interval < 76 && Math.hypot(px - x, py - y) <= 48;
      // Follow the actual interval between delivered positions. Separate
      // entry and exit thresholds keep noisy input from switching every frame.
      if (smooth) {
        cadence = cadence ? cadence + (Math.min(interval, 24) - cadence) * .26 : interval;
        const fast = cadence < (glide === 10 ? 10.5 : 9.1);
        const slow = cadence >= (glide === 19 ? 13.8 : 15);
        const ms = fast ? 10 : slow ? 19 : 14;
        if (ms !== glide) {
          glide = ms;
          point.style.setProperty("--ds-glide", ms + "ms");
        }
      } else cadence = 0;
      if (point.hasAttribute("data-smooth") !== smooth) {
        point.toggleAttribute("data-smooth", smooth);
        point.part.toggle("gliding", smooth);
      }
      previous = time;
      x = px;
      y = py;
      point.style.transform = "translate3d(" + x.toFixed(2) + "px," + y.toFixed(2) + "px,0)";
      if (!light.hasAttribute("data-lit")) {
        breathing.follow(surface, true);
        light.setAttribute("data-lit", "");
        light.part.add("illuminated");
      }
    }
    // Streaming can scroll a reply without another mouse event. Recheck
    // only a previously lit reply once scrolling stops, never every row
    // that passes the cursor. Don't retain any detached message elements.
    function cancelResume() {
      if (!resume) return;
      clearTimeout(resume);
      resume = 0;
      document.removeEventListener("pointerleave", cancelResume);
      document.removeEventListener("pointerdown", cancelResume, true);
      document.removeEventListener("keydown", cancelResume, true);
      window.removeEventListener("blur", cancelResume);
    }
    function resumeReading() {
      const wait = timelineQuietAt - now();
      if (wait > 0) {
        resume = setTimeout(resumeReading, Math.ceil(wait));
        return;
      }
      cancelResume();
      if (!active || surface || document.hidden) return;
      const target = document.elementFromPoint(targetX, targetY);
      if (target?.closest(reply) && target.matches(":hover")) {
        move({ target, clientX: targetX, clientY: targetY });
      }
    }
    function scrolled(event) {
      const target = event.target;
      const list = target?.matches?.(timeline);
      if (list) timelineQuietAt = now() + 120;
      if (!surface || !(target === window || target === document || target?.contains?.(surface))) return;
      const recheck = list && reading && light.hasAttribute("data-lit");
      hide();
      if (recheck) {
        resume = setTimeout(resumeReading, 125);
        document.addEventListener("pointerleave", cancelResume);
        document.addEventListener("pointerdown", cancelResume, true);
        document.addEventListener("keydown", cancelResume, true);
        window.addEventListener("blur", cancelResume);
      }
    }
    function move(event) {
      if (event.pointerType === "touch" || event.buttons || document.hidden ||
          document.documentElement.hasAttribute("data-dream-viewport-changing")) {
        if (surface || resume) hide();
        return;
      }
      // The workbench lives in a shadow tree. Reuse the same light there,
      // without walking composed paths for ordinary conversation events.
      const dock = event.target.hasAttribute?.("data-codex-skin-studio");
      const target = dock ? event.composedPath()[0] : event.target;
      if (!dock && now() < timelineQuietAt && target.closest?.(timeline) && !target.closest(composer)) {
        if (resume) {
          targetX = event.clientX;
          targetY = event.clientY;
        }
        return;
      }
      if (resume) cancelResume();
      if (target !== lastTarget) {
        enter(target, dock);
        lastTarget = target;
      }
      if (!surface || removal) return;
      targetX = event.clientX;
      targetY = event.clientY;
      if (!frame) frame = window.requestAnimationFrame(paint);
    }
    function enter(target, dock) {
      let next = target.closest?.(dock ? ".studio-bar, .studio-controls-group" : selector);
      if (!next && !surface) return;
      if (!dock && target.closest?.(blocked)) return hide();
      if ((dock && !next) || next?.isContentEditable) return leave();
      if (!next) {
        if (!halo) leave();
        return;
      }
      clearTimeout(removal);
      removal = 0;
      // Some versions nest a message role inside the actual reading
      // surface. Only a rule that paints the outer glass can own the light.
      let css;
      while (next) {
        if (surface && (next === surface || (reading && readingRuns.has(next) &&
            readingRuns.get(next) === readingRuns.get(surface))) && mounted()) return;
        css = window.getComputedStyle(next);
        if (css.getPropertyValue("--ds-reflective")) break;
        next = dock ? null : next.parentElement?.closest(selector);
      }
      hide();
      if (!next || next.isContentEditable ||
          Number(css.getPropertyValue("--ds-light-level") || css.getPropertyValue("--ds-live-light") || studioGlass.gloss) <= 0) return;
      const isReply = !dock && next.matches(reply);
      if (!isReply && next.offsetHeight > 680) return;
      light = dock ? (dockSlot ??= makeSlot()) : pageSlotForBody();
      point = light.firstElementChild;
      light.setAttribute("data-dream-reflection", "");
      surface = next;
      reading = isReply;
      if (reading) {
        light.setAttribute("data-reading", "");
        scrollFrame = surface.closest(timeline);
      }
      halo = next.matches(composer) ? 12 : 1;
      if (dock) {
        surface.appendChild(light);
        workspace = surface.getRootNode();
        workspace.addEventListener("scroll", hide, { capture: true, passive: true });
        workspace.addEventListener("beforetoggle", hide, { capture: true, passive: true });
      } else {
        mountOutside(css);
      }
      document.addEventListener("pointerleave", leave, { passive: true });
      document.addEventListener("keydown", leave, { passive: true, capture: true });
      document.addEventListener("pointerdown", leave, { passive: true, capture: true });
      surface.addEventListener("pointercancel", hide, { passive: true });
      window.addEventListener("blur", hide);
    }
    function sync() {
      const enabled = UI_MODE === "wallpaper-only" && studioGlass?.enabled === true &&
        !studioFocused && !document.hidden && !motion?.matches && typeof window.requestAnimationFrame === "function" &&
        (studioGlass.gloss > 0 || ["composer", "assistant", "user"].some(area => studioGlass.regions[area]?.gloss > 0));
      breathing.sync(enabled);
      if (!enabled) {
        hide();
        pageSlot?.remove();
      } else if (document.body) pageSlotForBody();
      if (active === enabled) return;
      active = enabled;
      if (active) document.addEventListener("pointermove", move, { passive: true, capture: true });
      else document.removeEventListener?.("pointermove", move, true);
    }
    function start() {
      if (typeof window.requestAnimationFrame !== "function") return;
      window.addEventListener?.("scroll", scrolled, { passive: true, capture: true });
      motion = window.matchMedia?.("(prefers-reduced-motion: reduce), (prefers-reduced-transparency: reduce), (forced-colors: active)");
      motion?.addEventListener?.("change", sync);
      sync();
    }
    function dispose() {
      breathing.sync(false);
      hide();
      motion?.removeEventListener?.("change", sync);
      document.removeEventListener?.("pointermove", move, true);
      window.removeEventListener?.("scroll", scrolled, true);
      pageSlot?.remove();
      pageSlot = dockSlot = null;
    }
    function prune() {
      if (lastTarget && !lastTarget.isConnected) lastTarget = null;
      if (surface && !mounted()) hide();
    }
    return { start, sync, hide, dispose, prune, invalidate, owns: node => node === pageSlot };
  })();

  const readGlassAreas = (source) => {
    const rows = {};
    if (source === undefined) return rows;
    if (!source || Array.isArray(source) || typeof source !== "object") return null;
    for (const area of studioAreas) {
      if (!Object.hasOwn(source, area)) continue;
      const row = source[area];
      if (!row || Array.isArray(row) || typeof row !== "object") return null;
      const clean = {};
      if (Object.hasOwn(row, "breathing")) {
        if (area !== "composer" || typeof row.breathing !== "boolean") return null;
        clean.breathing = row.breathing;
      }
      if (Object.hasOwn(row, "enabled")) {
        if (typeof row.enabled !== "boolean") return null;
        clean.enabled = row.enabled;
      }
      for (const field of ["blur", "gloss", "transparency"]) {
        if (!Object.hasOwn(row, field)) continue;
        const value = row[field];
        if (!Number.isInteger(value) || value < 0 || value > (field === "blur" ? 24 : 100)) return null;
        clean[field] = value;
      }
      if (Object.keys(clean).length) rows[area] = clean;
    }
    return rows;
  };
  // Scope custom properties to the matching surface. A composer drag must
  // never invalidate all descendants of the root (including a long transcript).
  let areaRules;
  const previewRules = [];
  function glassRules() {
    if (areaRules) return areaRules;
    areaRules = new Map();
    const collect = (rules) => {
      for (const rule of rules ?? []) {
        if (rule.cssRules?.length) collect(rule.cssRules);
        const style = rule.style;
        const base = style?.getPropertyValue?.("--ds-material-base")?.trim();
        if (base) previewRules.push({ style, base,
          filter: style.getPropertyValue("backdrop-filter").includes("--ds-scrub-filter"),
          shine: style.getPropertyValue("box-shadow").includes("--ds-scrub-shine"),
          opacity: style.getPropertyValue("background-color").includes("--ds-scrub-opacity") });
        const area = style?.getPropertyValue?.("--ds-material-target")?.trim();
        if (!studioAreas.includes(area)) continue;
        if (!areaRules.has(area)) areaRules.set(area, []);
        areaRules.get(area).push(style);
      }
    };
    collect((styleSheet ?? styleNode?.sheet)?.cssRules);
    return areaRules;
  }
  function paintStudioAreas(root, glass, sample = null) {
    if (!glass.enabled || UI_MODE !== "wallpaper-only") {
      root.removeAttribute("data-dream-studio-areas");
      return;
    }
    // Inherited values and explicit defaults must produce the same material.
    // Split only when the resolved paints differ, ignoring dormant settings.
    const areas = glass.regions;
    const { menu, titlebar: title } = areas;
    const topEnabled = row => row?.enabled ?? glass.titlebar;
    const split = topEnabled(menu) !== topEnabled(title) || (topEnabled(title) && (
      (menu?.blur ?? glass.blur) !== (title?.blur ?? glass.blur) ||
      (menu?.gloss ?? glass.gloss) !== (title?.gloss ?? glass.gloss) ||
      menu?.transparency !== title?.transparency));
    const chrome = sample?.chrome ?? "var(--ds-wallpaper-chrome-opacity)";
    const frosted = `calc(1 - (1 - ${chrome}) * var(--ds-chrome-transmission, 1))`;
    const active = [];
    for (const area of studioAreas) {
      const row = areas[area];
      const top = area === "menu" || area === "titlebar";
      const on = row?.enabled ?? (area === "sidebar" ? glass.sidebar : top ? glass.titlebar : area === "composer" || area === "assistant");
      // Flat chrome already has a shared CSS backing. A mixed pair still
      // needs two shapes, with the inactive one using that exact same tint.
      if (top ? !split && (area === "menu" || !on)
        : area === "sidebar" || area === "user" ? !on : !row) continue;
      active.push(area);
      const blur = on ? row?.blur ?? glass.blur : 0;
      const gloss = on ? row?.gloss ?? glass.gloss : 0;
      const editor = sample?.editor ?? "var(--ds-wallpaper-editor-opacity)";
      const base = area === "composer" ? (on ? editor : "1")
        : area === "assistant" ? "var(--ds-wallpaper-reading-opacity)"
        : area === "user" ? editor : on ? frosted : chrome;
      const opacity = !on || row?.transparency === undefined || studioFocused
        ? base : String((100 - row.transparency) / 100);
      const filter = blur ? `blur(${blur}px) saturate(1.12)` : "none";
      for (const style of glassRules().get(area) ?? []) {
        setStylePropertyIfChanged(style, "--ds-light-level", String(gloss / 100));
        setStylePropertyIfChanged(style, "--ds-area-opacity", opacity);
        setStylePropertyIfChanged(style, "--ds-area-filter", filter);
        if (top || area === "sidebar") setStylePropertyIfChanged(style, "--ds-area-hint", blur ? "backdrop-filter" : "auto");
        if (area === "sidebar") setStylePropertyIfChanged(style, "--ds-sidebar-hover-filter", row?.blur === undefined ? "" : filter);
        setStylePropertyIfChanged(style, "--ds-area-shine", `rgb(255 255 255 / ${gloss / 500})`);
      }
    }
    if (active.length) setAttribute(root, "data-dream-studio-areas", active.join(" "));
    else root.removeAttribute("data-dream-studio-areas");
  }

  // While the pointer is down, update only the paint on the matching surfaces.
  // In particular, do not make a document-level custom property invalidation
  // traverse the transcript. Commit and cancel still use the saved material.
  let samplingGlass = false;
  function previewStudioGlass(value) {
    if (value === null && !samplingGlass) return true;
    if (value !== null && (!value || !studioGlass ||
        ((!studioGlass.enabled || studioFocused) && (value.blur !== undefined || value.gloss !== undefined)) ||
        UI_MODE !== "wallpaper-only" || typeof window.CSS?.registerProperty !== "function" ||
        !["blur", "gloss", "transparency"].every(key => value[key] === undefined ||
          (Number.isInteger(value[key]) && value[key] >= 0 && value[key] <= (key === "blur" ? 24 : 100))))) return false;
    glassRules();
    if (!previewRules.length) return false;
    const root = document.documentElement;
    const dark = root.getAttribute("data-dream-shell") === "dark";
    const { blur, gloss, transparency } = value ?? {};
    // Keep the light/dark surface curves and focus contrast floor consistent
    // with the committed wallpaper CSS. The browser suite compares both paints.
    const strength = Math.max(studioFocused ? .93 : 0, (100 - (transparency ?? 0)) / 100);
    const alpha = (base, gain) => transparency === undefined ? null
      : `max(var(--ds-wallpaper-min-opacity, 0), ${base + gain * strength})`;
    const sample = { chrome: dark ? alpha(.53, .35) : alpha(.40, .43),
      editor: !studioGlass?.enabled ? null : dark ? alpha(.65, .29) : alpha(.52, .39) };
    const highlight = gloss === undefined ? null : `rgb(255 255 255 / ${gloss / 500})`;
    const write = (style, key, next) => {
      if (next != null) setStylePropertyIfChanged(style, key, next);
      else if (style.getPropertyValue(key)) style.removeProperty(key);
    };
    for (const { style, base, filter, shine, opacity } of previewRules) {
      if (opacity) write(style, "--ds-scrub-opacity", sample[base]);
      if (shine) write(style, "--ds-scrub-shine", highlight);
      if (base === "chrome" || base === "reflection" || base === "reading") {
        write(style, base === "chrome" ? "--ds-light-level" : "--ds-live-light", gloss === undefined ? null : String(gloss / 100));
      }
      if (filter) {
        const limit = base === "reading" ? 8 : base === "editing" ? 12 : 24;
        const tint = base === "editor" ? " saturate(1.18)" :
          base === "chrome" || base === "sheet" ? " saturate(1.12)" : "";
        write(style, "--ds-scrub-filter", blur === undefined ? null : !blur ? "none" :
          `blur(${Math.min(limit, blur)}px)${tint}`);
      }
    }
    samplingGlass = value !== null;
    if (studioGlass) {
      paintStudioAreas(root, { ...studioGlass, gloss: gloss ?? studioGlass.gloss, blur: blur ?? studioGlass.blur }, sample);
    }
    return true;
  }

  const paintStudioGlass = (root) => {
    if (!studioGlass) return;
    const { enabled, blur, gloss, sidebar, titlebar } = studioGlass;
    reflections.sync();
    setAttribute(root, "data-dream-studio-glass", enabled ? "on" : "off");
    if (studioGlass.topFade) root.removeAttribute("data-dream-studio-top-fade");
    else setAttribute(root, "data-dream-studio-top-fade", "off");
    const areas = studioGlass.regions;
    paintStudioAreas(root, studioGlass);
    if (enabled && (areas.sidebar?.enabled ?? sidebar)) setAttribute(root, "data-dream-studio-sidebar-glass", "");
    else root.removeAttribute("data-dream-studio-sidebar-glass");
    if (enabled && ((areas.titlebar?.enabled ?? titlebar) || (areas.menu?.enabled ?? titlebar))) setAttribute(root, "data-dream-studio-titlebar-glass", "");
    else root.removeAttribute("data-dream-studio-titlebar-glass");
    setStyleProperty(root, "--ds-glass-blur", `${blur}px`);
    setStyleProperty(root, "--ds-glass-gloss", String(gloss / 500));
    if (!enabled || blur === 0) setStyleProperty(root, "--ds-glass-filter", "none");
    else root.style.removeProperty("--ds-glass-filter");
  };

  const viewportSettleMs = 180;
  let viewportSettle = null;
  let viewportResizeCount = 0;
  let displaySettle = null;
  let displayScale = window.devicePixelRatio || 1;
  let displayQuery = null;
  const finishViewportResize = () => {
    clearTimeout(viewportSettle);
    viewportSettle = null;
    viewportResizeCount = 0;
    document.documentElement.removeAttribute("data-dream-viewport-changing");
  };
  function watchDisplayScale() {
    displayQuery?.removeEventListener?.("change", onDisplayScaleChange);
    displayQuery = window.matchMedia?.(`(resolution: ${displayScale}dppx)`);
    displayQuery?.addEventListener?.("change", onDisplayScaleChange);
  }

  function onDisplayScaleChange() {
    const scale = window.devicePixelRatio || 1;
    if (scale === displayScale) return;
    displayScale = scale;
    watchDisplayScale();
    if (viewportSettle !== null) finishViewportResize();
    clearTimeout(displaySettle);
    // Per-monitor DPI changes can arrive before resize or leave the CSS size
    // unchanged. Let the layout observer align resized panes; update
    // the device-pixel snapping once for windows that did not change size.
    displaySettle = setTimeout(() => {
      displaySettle = null;
      titlebarGlass?.paint();
    }, viewportSettleMs);
  }

  const onViewportResize = () => {
    reflections.hide();
    onDisplayScaleChange();
    // A monitor handoff already invalidates the device-scale raster. Keep
    // the glass layers stable instead of disabling and recreating them.
    if (displaySettle !== null || !studioGlass?.enabled) return;
    if (!studioGlass.blur && !Object.values(studioGlass.regions).some(area => area.enabled !== false && area.blur)) return;
    // Maximize, restore and snap usually send only a discrete resize. Wait
    // for a stream of sizes before trading blur for live-resize performance.
    viewportResizeCount += 1;
    if (viewportResizeCount === 3) setAttribute(document.documentElement, "data-dream-viewport-changing", "");
    clearTimeout(viewportSettle);
    viewportSettle = setTimeout(finishViewportResize, viewportSettleMs);
  };

  // Match StudioSwatches using the existing artwork readback. Never sample
  // a playback loop or hold on to pixels after the analysis completes.
  function artworkSwatches(data) {
    const buckets = new Map();
    const stride = 4 * Math.max(1, Math.ceil(data.length / (4 * 2704)));
    for (let i = 0; i < data.length; i += stride) {
      if (data[i + 3] < 128) continue;
      const r = data[i], g = data[i + 1], b = data[i + 2];
      const key = ((r >> 4) << 8) | ((g >> 4) << 4) | (b >> 4);
      let bin = buckets.get(key);
      if (!bin) buckets.set(key, bin = { r: 0, g: 0, b: 0, n: 0, distance: Infinity });
      bin.r += r; bin.g += g; bin.b += b; bin.n++;
    }
    const choices = [];
    for (const c of buckets.values()) {
      c.r = Math.floor(c.r / c.n); c.g = Math.floor(c.g / c.n); c.b = Math.floor(c.b / c.n);
    }
    while (choices.length < 5) {
      const last = choices.at(-1);
      let best, score = -1;
      for (const c of buckets.values()) {
        if (last) c.distance = Math.min(c.distance,
          2 * (c.r - last.r) ** 2 + 4 * (c.g - last.g) ** 2 + 3 * (c.b - last.b) ** 2);
        if (c.distance < 2100) continue;
        const rank = Math.sqrt(c.n) * (last ? c.distance : 1);
        if (rank > score) { score = rank; best = c; }
      }
      if (!best) break;
      choices.push(best);
    }
    const light = c => 3 * c.r + 6 * c.g + c.b;
    return choices.sort((a, b) => light(a) - light(b)).map(c =>
      "#" + ((c.r << 16) | (c.g << 8) | c.b).toString(16).padStart(6, "0").toUpperCase());
  }

  const inspectArt = (source, naturalWidth, naturalHeight) => {
    const ratio = naturalWidth / naturalHeight;
    if (!Number.isFinite(ratio) || ratio <= 0) throw new Error("Invalid image dimensions");
    const maxDimension = 96;
    const width = Math.max(16, Math.round(ratio >= 1 ? maxDimension : maxDimension * ratio));
    const height = Math.max(16, Math.round(ratio >= 1 ? maxDimension / ratio : maxDimension));
    const canvas = document.createElement("canvas");
    canvas.width = width;
    canvas.height = height;
    const context = canvas.getContext?.("2d", { willReadFrequently: true });
    if (!context) throw new Error("Canvas is unavailable");
    context.drawImage(source, 0, 0, width, height);
    const data = context.getImageData(0, 0, width, height).data;
    const samples = new Array(width * height);
    const bins = Array.from({ length: 24 }, () => ({ weight: 0, r: 0, g: 0, b: 0 }));
    let lightTotal = 0;
    let count = 0;

    for (let y = 0; y < height; y += 1) {
      for (let x = 0; x < width; x += 1) {
        const offset = (y * width + x) * 4;
        if (data[offset + 3] < 32) continue;
        const rgb = { r: data[offset], g: data[offset + 1], b: data[offset + 2] };
        const light = (0.2126 * rgb.r + 0.7152 * rgb.g + 0.0722 * rgb.b) / 255;
        const hsl = rgbToHsl(rgb);
        samples[y * width + x] = { light, saturation: hsl.s };
        lightTotal += light;
        count += 1;
        if (hsl.s >= 0.16 && hsl.l >= 0.16 && hsl.l <= 0.86) {
          const bin = bins[Math.min(23, Math.floor(hsl.h / 15))];
          const weight = hsl.s * (1 - Math.abs(hsl.l - 0.52) * 0.85);
          bin.weight += weight;
          bin.r += rgb.r * weight;
          bin.g += rgb.g * weight;
          bin.b += rgb.b * weight;
        }
      }
    }
    if (!count) throw new Error("Image has no visible pixels");
    const brightness = lightTotal / count;
    const information = (start, end) => {
      let total = 0;
      let totalSquared = 0;
      let edges = 0;
      let edgeCount = 0;
      let pixels = 0;
      for (let y = 0; y < height; y += 1) {
        for (let x = start; x < end; x += 1) {
          const sample = samples[y * width + x];
          if (!sample) continue;
          total += sample.light;
          totalSquared += sample.light * sample.light;
          pixels += 1;
          const previous = x > start ? samples[y * width + x - 1] : null;
          const above = y > 0 ? samples[(y - 1) * width + x] : null;
          if (previous) { edges += Math.abs(sample.light - previous.light); edgeCount += 1; }
          if (above) { edges += Math.abs(sample.light - above.light); edgeCount += 1; }
        }
      }
      const mean = pixels ? total / pixels : 0;
      const variance = pixels ? Math.max(0, totalSquared / pixels - mean * mean) : 1;
      return Math.sqrt(variance) * 0.58 + (edgeCount ? edges / edgeCount : 1) * 0.42;
    };
    const zoneWidth = Math.max(1, Math.floor(width * 0.38));
    const leftInformation = information(0, zoneWidth);
    const rightInformation = information(width - zoneWidth, width);
    let safeArea = "center";
    if (leftInformation < rightInformation * 0.86) safeArea = "left";
    else if (rightInformation < leftInformation * 0.86) safeArea = "right";

    let saliencyTotal = 0;
    let saliencyX = 0;
    let saliencyY = 0;
    for (let y = 0; y < height; y += 1) {
      for (let x = 0; x < width; x += 1) {
        const sample = samples[y * width + x];
        if (!sample) continue;
        const previous = x > 0 ? samples[y * width + x - 1] : null;
        const above = y > 0 ? samples[(y - 1) * width + x] : null;
        const edge = (previous ? Math.abs(sample.light - previous.light) : 0) +
          (above ? Math.abs(sample.light - above.light) : 0);
        const weight = 0.01 + Math.abs(sample.light - brightness) * 0.48 +
          sample.saturation * 0.34 + edge * 0.28;
        saliencyTotal += weight;
        saliencyX += (x + 0.5) / width * weight;
        saliencyY += (y + 0.5) / height * weight;
      }
    }
    let focusX = saliencyTotal ? saliencyX / saliencyTotal : 0.5;
    let focusY = saliencyTotal ? saliencyY / saliencyTotal : 0.5;
    if (safeArea === "left") focusX = Math.max(0.64, focusX);
    if (safeArea === "right") focusX = Math.min(0.36, focusX);
    focusX = clamp(focusX, 0.12, 0.88);
    focusY = clamp(focusY, 0.18, 0.82);

    const accentBin = bins.reduce((best, candidate) => candidate.weight > best.weight ? candidate : best, bins[0]);
    const accentRgb = accentBin.weight > 0 ? {
      r: accentBin.r / accentBin.weight,
      g: accentBin.g / accentBin.weight,
      b: accentBin.b / accentBin.weight,
    } : null;
    const aspect = ratio >= 2.25 ? "ultrawide" : ratio >= 1.45 ? "wide"
      : ratio >= 1.08 ? "landscape" : ratio >= 0.9 ? "square" : "portrait";
    return {
      width: naturalWidth, height: naturalHeight, ratio, wide: ratio >= 1.75, aspect, brightness,
      shell: brightness >= 0.58 ? "light" : "dark", safeArea, focusX, focusY,
      taskMode: ratio >= 2.25 ? "banner" : "ambient", accentRgb, swatches: artworkSwatches(data),
    };
  };

  const analyzeArt = () => new Promise((resolve) => {
    const startedAt = now();
    metrics.analysisRuns += 1;
    if (!artUrl || typeof window.Image !== "function" || !document?.createElement) {
      metrics.analysisMs = Number((now() - startedAt).toFixed(3));
      resolve(null);
      return;
    }
    const image = new window.Image();
    const requested = artUrl;
    let settled = false;
    const finish = (value) => {
      if (settled) return;
      settled = true;
      clearTimeout(timeout);
      if (requested !== artUrl) { resolve(null); return; }
      metrics.analysisMs = Number((now() - startedAt).toFixed(3));
      resolve(value);
    };
    const timeout = analysisTimer = setTimeout(() => finish(null), 6000);
    image.onerror = () => finish(null);
    image.onload = () => {
      if (requested !== artUrl) { finish(null); return; }
      try { finish(inspectArt(image, image.naturalWidth, image.naturalHeight)); }
      catch { finish(null); }
    };
    image.src = artUrl;
  });

  const installStyle = () => {
    try {
      if (!("adoptedStyleSheets" in document) || typeof CSSStyleSheet !== "function") {
        throw new Error("Constructable stylesheets are unavailable");
      }
      const sheet = new CSSStyleSheet();
      if (typeof sheet.replaceSync !== "function") throw new Error("replaceSync is unavailable");
      sheet.replaceSync(cssText);
      const retained = [...document.adoptedStyleSheets]
        .filter((candidate) => !styleRegistry.has(candidate));
      document.adoptedStyleSheets = [...retained, sheet];
      styleRegistry.clear();
      styleRegistry.add(sheet);
      document.getElementById(STYLE_ID)?.remove();
      styleSheet = sheet;
      styleMode = "adopted";
      return;
    } catch {
      styleSheet = null;
    }

    styleNode = document.getElementById(STYLE_ID) || document.createElement("style");
    styleNode.id = STYLE_ID;
    styleNode.textContent = cssText;
    if (!styleNode.parentElement) (document.head || document.documentElement).appendChild(styleNode);
    styleMode = "style";
  };

  const ensureStyle = () => {
    if (styleMode === "adopted" && styleSheet) {
      const current = [...document.adoptedStyleSheets];
      if (!current.includes(styleSheet)) {
        document.adoptedStyleSheets = [...current, styleSheet];
        metrics.styleRepairs += 1;
      }
      return;
    }
    if (styleNode && document.getElementById(STYLE_ID) !== styleNode) {
      document.getElementById(STYLE_ID)?.remove();
      (document.head || document.documentElement).appendChild(styleNode);
      metrics.styleRepairs += 1;
    }
  };

  installStyle();

  const applyRootState = (root) => {
    metrics.rootPasses += 1;
    ensureStyle();
    const shell = resolvedShell();
    setAttribute(root, "data-dream-skin", "active");
    setAttribute(root, SHELL_ATTR, shell);
    // The CSS gate: "full" opts into every reskin rule, "wallpaper-only"
    // (default) keeps only the wallpaper layers and surface transparency.
    setAttribute(root, "data-dream-ui", UI_MODE);
    paintWallpaperReveal(root);
    applyTheme(root, shell);
    paintStudioGlass(root);
    applyArtMetadata(root);
    syncMediaElement();
    syncStreamState();
    return shell;
  };

  const shellElementPresent = () => {
    const selector = SELECTOR_CONTRACT.selectors.find((entry) => entry.key === "shell-main")?.selector;
    if (!selector) return false;
    try { return Boolean(document.querySelector(selector)); } catch { return false; }
  };

  const setStylePropertyIfChanged = (style, property, value) => {
    if (!style) return false;
    const current = style.getPropertyValue?.(property)?.trim?.() || "";
    if (current === value) return false;
    style.setProperty(property, value);
    return true;
  };

  const paintWallpaperReveal = (root) => {
    const opacity = videoConfig.wallpaperReveal;
    setStylePropertyIfChanged(root?.style, "--dream-wallpaper-reveal", String(opacity));
    setStylePropertyIfChanged(root?.style, "--dream-wallpaper-cover", `${(1 - opacity) * 100}%`);
    const effectiveArtUrl = posterArtUrl || artUrl;
    let image = effectiveArtUrl ? `url("${effectiveArtUrl}")` : "none";
    // Full themes paint the same image through several existing surfaces.
    // Fade the source once so their independent fit and position stay intact.
    if (effectiveArtUrl && UI_MODE === "full" && opacity < 1) {
      const faded = `-webkit-cross-fade(${image}, linear-gradient(transparent, transparent), ${(1 - opacity) * 100}%)`;
      if (opacity === 0) image = "none";
      else if (window.CSS?.supports("background-image", faded)) image = faded;
    }
    setStylePropertyIfChanged(root?.style, "--dream-skin-art", image);
  };

  const setWallpaperReveal = (value) => {
    const numeric = Number(value);
    if (!Number.isFinite(numeric) || numeric < 0 || numeric > 1) return null;
    videoConfig.wallpaperReveal = numeric;
    if (window[STATE_KEY]?.config) window[STATE_KEY].config.wallpaperReveal = numeric;
    paintWallpaperReveal(document.documentElement);
    syncMediaElement();
    pauseSceneIfHidden();
    syncStreamState();
    return numeric;
  };

  // Poster transport (remote desktop sessions): decode exactly one frame out
  // of the transferred video, paint it as static CSS art, then drop the video
  // element and revoke the blob so nothing keeps decoding or compositing.
  const applyPosterFromMedia = (media) => {
    if (posterArtUrl || posterCaptureStarted ||
        videoConfig.transport !== "poster" || !media) return false;
    posterCaptureStarted = true;
    const duration = Number(media.duration);
    const targetTime = Number.isFinite(duration) && duration > 0
      ? Math.min(videoConfig.posterTime, Math.max(0, duration - 0.05))
      : videoConfig.posterTime;
    let settled = false;
    const finish = () => {
      if (settled) return;
      settled = true;
      if (posterTimer) clearTimeout(posterTimer);
      posterTimer = null;
      // A late seeked/timeout after cleanup (or a replacement install) must
      // neither repaint a cleaned root nor revive the reclaimed media.
      if (window[DISABLED_KEY]) return;
      const state = window[STATE_KEY];
      if (state?.installToken !== installToken) return;
      try {
        if (!media.isConnected || media.readyState < 2) throw new Error("poster frame unavailable");
        const canvas = document.createElement("canvas");
        canvas.width = media.videoWidth || 1920;
        canvas.height = media.videoHeight || 1080;
        canvas.getContext("2d").drawImage(media, 0, 0, canvas.width, canvas.height);
        posterArtUrl = canvas.toDataURL("image/jpeg", 0.86);
        posterAspect = canvas.width / canvas.height;
      } catch {
        // Capture failed (codec or canvas limits): keep the video playing
        // instead of leaving the session without a wallpaper. Mirror the
        // flip into the runtime state so verification reads the live
        // transport instead of the install-time poster snapshot.
        videoConfig.transport = "video";
        state.config.transport = "video";
        syncMediaElement();
        return;
      }
      state.posterArtUrl = posterArtUrl;
      media.pause?.();
      media.removeAttribute?.("src");
      media.load?.();
      if (mediaUrl) URL.revokeObjectURL(mediaUrl);
      mediaUrl = null;
      state.mediaUrl = null;
      document.getElementById(MEDIA_ID)?.remove();
      applyRootState(document.documentElement);
    };
    const seek = () => {
      if (settled) return;
      try {
        media.currentTime = targetTime;
      } catch {
        finish();
        return;
      }
      if (media.readyState >= 2 && Math.abs(media.currentTime - targetTime) < 0.01) finish();
    };
    media.addEventListener?.("seeked", finish, { once: true });
    if (media.readyState >= 1) seek();
    else media.addEventListener?.("loadeddata", seek, { once: true });
    // A hidden or throttled surface may never fire seeked; fall through to
    // the video fallback rather than waiting forever. Like analysisTimer, the
    // fallback handle is tracked so cleanup cancels it instead of letting it
    // fire on a torn-down session.
    if (posterTimer) clearTimeout(posterTimer);
    posterTimer = setTimeout(() => finish(), 6000);
    const currentState = window[STATE_KEY];
    if (currentState?.installToken === installToken) currentState.posterTimer = posterTimer;
    return true;
  };

  function readVideoPillarbox(media, context) {
    const { width, height } = context.canvas;
    context.drawImage(media, 0, 0, width, height);
    const pixels = context.getImageData(0, 0, width, height).data;
    const brightness = (x, y) => {
      const i = (y * width + x) * 4;
      return Math.max(pixels[i], pixels[i + 1], pixels[i + 2]);
    };
    const scan = (start, step) => {
      let inset = 0;
      for (; inset < width * .38; inset += 1) {
        const x = start + inset * step;
        let black = true;
        for (let y = 0; y < height && black; y += 1) black = brightness(x, y) <= 12;
        if (!black) break;
      }
      if (inset < 2 || inset >= width * .38) return 0;
      for (let x = inset; x < inset + 3; x += 1) {
        let visible = 0;
        for (let y = 0; y < height; y += 1) {
          if (brightness(start + x * step, y) >= 36) visible += 1;
        }
        if (visible >= height / 3) return x;
      }
      return 0;
    };
    const left = scan(0, 1);
    const right = scan(width - 1, -1);
    // Require a hard edge on both sides so dark parts of a wallpaper are kept.
    if (!left || !right || Math.abs(left - right) > 2) return null;
    return [left, right];
  }

  function watchVideoPillarbox(media) {
    if (!window.CSS?.supports("object-view-box", "inset(0 1%)")) return;
    const canvas = document.createElement("canvas");
    canvas.width = 192;
    canvas.height = 54;
    const context = canvas.getContext("2d", { willReadFrequently: true });
    if (!context) return;
    const property = "object-view-box";
    let attempts, lastTime, previous, consistent;
    const stop = () => media.removeEventListener("timeupdate", sample);
    const reset = () => {
      stop();
      media.style.removeProperty(property);
    };
    function sample() {
      if (!media.isConnected) { stop(); return; }
      if (media.readyState < 2 || media.currentTime === lastTime) return;
      lastTime = media.currentTime;
      attempts += 1;
      try {
        const insets = readVideoPillarbox(media, context);
        // Check several decoded frames so opening fades and scene changes do
        // not toggle framing during playback.
        consistent = insets && previous && insets.every((value, i) => Math.abs(value - previous[i]) <= 1)
          ? consistent + 1 : 1;
        previous = insets;
        if (insets && consistent >= 3) {
          const [left, right] = insets.map(value => (value + 1) * 100 / canvas.width);
          media.style.setProperty(property, `inset(0 ${right}% 0 ${left}%)`);
          stop();
        }
      } catch { stop(); }
      if (attempts >= 12) stop();
    }
    const start = () => {
      reset();
      attempts = 0;
      lastTime = null;
      previous = null;
      consistent = 0;
      media.addEventListener("timeupdate", sample);
      sample();
    };
    media.addEventListener("emptied", reset);
    media.addEventListener("loadeddata", start);
    if (media.readyState >= 2) start();
  }

  const syncMediaElement = () => {
    // Late poster callbacks (seeked or the fallback timeout) must not rebuild
    // the media element on a cleaned-up or replaced install.
    if (window[DISABLED_KEY] || window[STATE_KEY]?.installToken !== installToken) return null;
    let media = document.getElementById(MEDIA_ID);
    if (videoConfig.mediaType !== "video" || !shellElementPresent()) {
      media?.remove();
      return null;
    }
    if (videoConfig.transport === "poster") {
      // Nothing to keep around once the frame is painted.
      if (posterArtUrl || !mediaUrl) {
        media?.remove();
        return null;
      }
      if (!media || media.parentElement !== document.body) {
        media?.remove();
        media = makeMediaElement();
        media.id = MEDIA_ID;
        media.setAttribute("aria-hidden", "true");
        media.autoplay = false;
        media.controls = false;
        media.disablePictureInPicture = true;
        media.muted = true;
        media.playsInline = true;
        media.preload = "auto";
        media.addEventListener?.("loadeddata", () => sampleVideoArtwork(media), { once: true });
        document.body.appendChild(media);
      }
      if (!media.defaultMuted) media.defaultMuted = true;
      if (!media.muted) media.muted = true;
      if (media.src !== mediaUrl) {
        media.src = mediaUrl;
        media.load?.();
      }
      if (!media.paused) media.pause?.();
      applyPosterFromMedia(media);
      return media;
    }
    // Revival probe: every theme apply, resume, visibility change and the
    // safety timer arrive here. A missing element is rebuilt below, so the
    // remaining dead ends are an element that ended (an MSE pipeline that hit
    // endOfStream freezes on its last frame) or one whose decode stalled
    // (currentTime frozen while playback is expected, with a pending play()
    // that can never be satisfied by dead data). A source that has not yet
    // decoded its first frame (currentTime still at zero, readyState < 2, no
    // error) is loading rather than stalled, so the first buffer keeps a fair
    // window instead of being torn down mid-load. Blob-file wallpapers recover
    // by rebuilding the element; scene streams must be restarted as a whole
    // pipeline, which syncStreamState performs on the revive request.
    const shouldPlay = Boolean(mediaUrl) && !document.hidden && !studioPaused && !studioFocused &&
      videoConfig.wallpaperReveal > 0;
    let rebuildMedia = false;
    if (media && shouldPlay) {
      const progressAt = Number(media.currentTime);
      const progressed = !Number.isFinite(progressAt) || progressAt !== mediaWatch.time;
      const firstLoad = Number.isFinite(progressAt) && progressAt === 0 &&
        Number(media.readyState) < 2 && !media.error;
      const frozen = !progressed && !firstLoad && Date.now() - mediaWatch.at > MEDIA_STALL_MS;
      if (frozen || media.ended === true) {
        if (videoConfig.streamUrl) streamReviveRequested = true;
        else rebuildMedia = true;
        mediaWatch.time = null;
      } else if (progressed) {
        mediaWatch.time = progressAt;
        mediaWatch.at = Date.now();
      }
    } else if (!shouldPlay) {
      mediaWatch.time = null;
    }
    if (rebuildMedia) {
      // A decode-stopped blob element is not trusted again: replace it and
      // reload the same media from scratch.
      media?.remove();
      media = null;
    }
    if (!media || media.parentElement !== document.body) {
      media?.remove();
      media = makeMediaElement();
      media.id = MEDIA_ID;
      media.setAttribute("aria-hidden", "true");
      media.autoplay = false;
      media.controls = false;
      media.disablePictureInPicture = true;
      media.loop = true;
      media.muted = true;
      media.playsInline = true;
      media.preload = "auto";
      media.addEventListener?.("loadeddata", () => sampleVideoArtwork(media), { once: true });
      document.body.appendChild(media);
      if (!videoConfig.streamUrl) watchVideoPillarbox(media);
      // A staged wallpaper may have decoded before the renderer adopted it.
      if (media.readyState >= 2) Promise.resolve().then(() => sampleVideoArtwork(media));
    }
    if (!media.defaultMuted) media.defaultMuted = true;
    if (!media.muted) media.muted = true;
    const shouldLoop = !videoConfig.streamUrl;
    if (media.loop !== shouldLoop) media.loop = shouldLoop;
    if (media.playbackRate !== videoConfig.playbackRate) media.playbackRate = videoConfig.playbackRate;
    if (mediaUrl && media.src !== mediaUrl) {
      media.src = mediaUrl;
      media.load?.();
      // A freshly loaded pipeline restarts the stall clock and retires any
      // pending revive request from before the reload.
      mediaWatch.time = null;
      streamReviveRequested = false;
    }
    if (!shouldPlay) {
      if (!media.paused) media.pause?.();
    } else if (media.paused) {
      media.play?.()?.catch?.(() => {});
    }
    return media;
  };

  const waitForSourceBuffer = (sourceBuffer) => {
    if (!sourceBuffer?.updating) return Promise.resolve();
    return new Promise((resolve, reject) => {
      const done = () => {
        sourceBuffer.removeEventListener?.("error", failed);
        resolve();
      };
      const failed = () => {
        sourceBuffer.removeEventListener?.("updateend", done);
        reject(new Error("Media stream append failed"));
      };
      sourceBuffer.addEventListener?.("updateend", done, { once: true });
      sourceBuffer.addEventListener?.("error", failed, { once: true });
    });
  };

  const stopStream = () => {
    const controller = streamController;
    streamController = null;
    if (controller) {
      controller.abort?.abort?.();
      controller.reader?.cancel?.().catch?.(() => {});
    }
    if (window[STREAM_OWNER_KEY]?.token === installToken) {
      window[STREAM_OWNER_KEY] = null;
    }
    const media = document.getElementById(MEDIA_ID);
    media?.pause?.();
    media?.removeAttribute?.("src");
    media?.load?.();
    if (mediaUrl) URL.revokeObjectURL(mediaUrl);
    mediaUrl = null;
    const state = window[STATE_KEY];
    if (state?.installToken === installToken) state.mediaUrl = null;
    return Boolean(controller);
  };

  // Page-level ownership of the live scene-stream pipeline. It lets a newer
  // install stop a pipeline that belonged to a superseded closure (a
  // heartbeat-resurrected predecessor, see armHeartbeat) so at most one
  // fetch/append loop ever runs per page.
  const releaseOrphanStream = () => {
    const orphan = window[STREAM_OWNER_KEY];
    if (!orphan || orphan.token === installToken) return;
    orphan.abort?.abort?.();
    orphan.reader?.cancel?.().catch?.(() => {});
    window[STREAM_OWNER_KEY] = null;
  };
  const claimStreamOwner = (controller) => {
    releaseOrphanStream();
    window[STREAM_OWNER_KEY] = {
      token: installToken,
      abort: controller.abort ?? null,
      reader: null,
    };
  };
  const trackOwnedReader = (reader) => {
    const owner = window[STREAM_OWNER_KEY];
    if (owner?.token === installToken) owner.reader = reader;
  };

  const startStream = async () => {
    streamReviveRequested = false;
    if (videoConfig.mediaType !== "video" || !videoConfig.streamUrl ||
        typeof fetch !== "function" || typeof AbortController !== "function") return false;
    if (streamMode === "direct") return startDirectStream();
    if (typeof MediaSource !== "function") return false;
    const mime = `video/mp4; codecs="${videoConfig.streamCodec}"`;
    if (typeof MediaSource.isTypeSupported === "function" && !MediaSource.isTypeSupported(mime)) {
      return false;
    }
    stopStream();
    const controller = {
      abort: new AbortController(),
      reader: null,
      mediaSource: new MediaSource(),
      stats: {
        status: "connecting",
        chunks: 0,
        bytes: 0,
        startedAt: Date.now(),
        lastAppendAt: null,
        error: null,
      },
    };
    streamController = controller;
    claimStreamOwner(controller);
    if (mediaUrl) URL.revokeObjectURL(mediaUrl);
    mediaUrl = URL.createObjectURL(controller.mediaSource);
    const state = window[STATE_KEY];
    if (state?.installToken === installToken) {
      state.mediaUrl = mediaUrl;
      state.streamStats = controller.stats;
    }
    syncMediaElement();
    try {
      if (controller.mediaSource.readyState !== "open") {
        await new Promise((resolve, reject) => {
          controller.mediaSource.addEventListener("sourceopen", resolve, { once: true });
          controller.mediaSource.addEventListener("error", reject, { once: true });
        });
      }
      if (streamController !== controller) return false;
      const sourceBuffer = controller.mediaSource.addSourceBuffer(mime);
      controller.stats.status = "streaming";
      const response = await fetch(videoConfig.streamUrl, {
        cache: "no-store",
        credentials: "omit",
        signal: controller.abort.signal,
      });
      if (!response.ok || !response.body) throw new Error(`Stream request failed: ${response.status}`);
      controller.reader = response.body.getReader();
      trackOwnedReader(controller.reader);
      for (;;) {
        const { value, done } = await controller.reader.read();
        if (done || streamController !== controller) break;
        if (!(value instanceof Uint8Array) || value.byteLength === 0) continue;
        try {
          await waitForSourceBuffer(sourceBuffer);
          sourceBuffer.appendBuffer(value);
          await waitForSourceBuffer(sourceBuffer);
        } catch (error) {
          // SourceBuffer-level rejection (init segment or media fragment):
          // remember it so the session can fall back to the direct element
          // source, which decodes the same stream natively.
          controller.stats.appendFailed = true;
          throw error;
        }
        controller.stats.chunks += 1;
        controller.stats.bytes += value.byteLength;
        controller.stats.lastAppendAt = Date.now();
        if (controller.stats.chunks === 1) streamRetry.failures = 0;
        const media = document.getElementById(MEDIA_ID);
        const buffered = sourceBuffer.buffered;
        if (media && buffered?.length && media.currentTime > 20) {
          const removeBefore = media.currentTime - 10;
          if (buffered.start(0) < removeBefore - 5) {
            sourceBuffer.remove(0, removeBefore);
            await waitForSourceBuffer(sourceBuffer);
          }
        }
      }
      if (controller.abort.signal.aborted || streamController !== controller) {
        controller.stats.status = "aborted";
        return false;
      }
      if (streamController === controller && controller.mediaSource.readyState === "open") {
        controller.mediaSource.endOfStream();
      }
      controller.stats.status = "ended";
      return true;
    } catch (error) {
      controller.stats.status = controller.abort.signal.aborted ? "aborted" : "error";
      controller.stats.error = controller.abort.signal.aborted
        ? null
        : String(error?.message || error || "Unknown local stream error").slice(0, 500);
      if (!controller.abort.signal.aborted) {
        console.error(`[dream-skin] local stream failed: ${controller.stats.error}`);
        if (controller.stats.appendFailed && streamMode !== "direct") {
          // The element decodes this stream natively even when MediaSource
          // cannot: hand the URL straight to the media element. Retries stay
          // MSE-free for the rest of the session.
          streamMode = "direct";
          streamRetry.failures = 0;
          void startStream();
        }
      }
      return false;
    } finally {
      if (streamController === controller && controller.abort.signal.aborted) {
        streamController = null;
      }
    }
  };

  // Direct fallback: hand the stream URL straight to the media element by
  // reusing the mediaUrl slot, so pause/hidden/reveal gating and the src
  // assignment mechanism keep working unchanged. Liveness is judged from the
  // element itself (see directStreamAlive); resource timing is only a
  // byte-accounting bonus because some Codex builds never emit media
  // resource-timing entries at all.
  const startDirectStream = () => {
    stopStream();
    const controller = {
      abort: null,
      reader: null,
      mediaSource: null,
      direct: true,
      directSample: { time: null, bytes: 0, credited: 0, readyState: 0 },
      stats: {
        status: "direct",
        chunks: 0,
        bytes: 0,
        startedAt: Date.now(),
        lastAppendAt: null,
        error: null,
      },
    };
    streamController = controller;
    claimStreamOwner(controller);
    mediaUrl = videoConfig.streamUrl;
    const state = window[STATE_KEY];
    if (state?.installToken === installToken) {
      state.mediaUrl = mediaUrl;
      state.streamStats = controller.stats;
    }
    // A repeat start must actually reload the element even though the URL
    // stayed the same.
    const media = document.getElementById(MEDIA_ID);
    if (media && media.src === mediaUrl) {
      media.removeAttribute?.("src");
      media.load?.();
    }
    syncMediaElement();
    return true;
  };

  // A stream controller only counts as alive while its pipeline still makes
  // progress: "error"/"ended"/aborted leftovers, a connect that never opens
  // and a fetch or append that stopped advancing are all dead. Without this,
  // one failed fetch during a resume or hot theme apply would pin a dead
  // controller forever and no later path could restart the stream.
  const streamAlive = (controller) => {
    if (!controller || controller.abort.signal.aborted) return false;
    const stats = controller.stats;
    if (stats.status === "connecting") {
      return Date.now() - stats.startedAt <= STREAM_CONNECT_TIMEOUT_MS;
    }
    if (stats.status === "streaming") {
      return Date.now() - (stats.lastAppendAt ?? stats.startedAt) <= STREAM_APPEND_TIMEOUT_MS;
    }
    return false;
  };

  // Direct-mode liveness is judged from the media element ONLY: advancing
  // playback, decode-ready frames (readyState >= 2), a known duration or any
  // readyState movement each prove the pipeline is alive. Codex 26.1106 media
  // requests never enter resource timing, so entries may never be consulted
  // as death evidence — they only top up the byte/chunk counters for
  // verification. The paused/playing flag is deliberately NOT evidence: the
  // sync path re-issues play() on every pass, so a stream that never actually
  // starts would otherwise read as permanently alive. Without fresh evidence,
  // a source still loading its first buffer (assigned src, readyState < 2,
  // no decode error) gets the full load window before a stall is declared so
  // the revive path can rebuild it; a cleared source (mediaUrl lost to a
  // prior stop) is never alive — restart must reassign src and play.
  const directStreamAlive = (controller) => {
    if (!controller || controller.stats.appendFailed || !mediaUrl) return false;
    const stats = controller.stats;
    const sample = controller.directSample || (controller.directSample = {
      time: null, bytes: 0, credited: 0, readyState: 0,
    });
    const media = document.getElementById(MEDIA_ID);
    const time = Number(media?.currentTime);
    const readyState = Number(media?.readyState) || 0;
    const duration = Number(media?.duration);
    const advanced = Number.isFinite(time) && time !== sample.time;
    const decoding = readyState >= 2;
    const hasDuration = Number.isFinite(duration) && duration > 0;
    const readyStateChanged = readyState !== sample.readyState;
    const progressed = advanced || decoding || hasDuration || readyStateChanged;
    let observed = 0;
    try {
      const entries = typeof performance === "object" &&
        typeof performance.getEntriesByType === "function"
        ? performance.getEntriesByType("resource") || []
        : [];
      for (const entry of entries) {
        if (entry?.name !== videoConfig.streamUrl) continue;
        observed += Number(entry.transferSize) || Number(entry.encodedBodySize) ||
          Number(entry.decodedBodySize) || 0;
      }
    } catch {
      observed = 0;
    }
    const grewBytes = observed > sample.bytes;
    if (grewBytes) {
      stats.bytes = Math.max(stats.bytes, observed);
      sample.bytes = observed;
      stats.chunks += 1;
    }
    if (advanced) {
      if (time > sample.credited) {
        stats.bytes += Math.max(1, Math.round((time - sample.credited) * 1024));
        sample.credited = time;
      }
      sample.time = time;
      stats.chunks = Math.max(stats.chunks, 1);
    }
    sample.readyState = readyState;
    if (progressed || grewBytes) {
      stats.lastAppendAt = Date.now();
      if (progressed) streamRetry.failures = 0;
      return true;
    }
    // No evidence right now. While the first buffer is still loading, only a
    // fully silent load window counts as stalled; everything else uses the
    // regular evidence window before the revive path rebuilds the pipeline.
    const lastEvidence = stats.lastAppendAt ?? stats.startedAt;
    const loading = Boolean(media) && !media.error && readyState < 2;
    const quietWindow = loading ? STREAM_LOAD_TIMEOUT_MS : STREAM_APPEND_TIMEOUT_MS;
    return Date.now() - lastEvidence <= quietWindow;
  };

  const syncStreamState = () => {
    if (!videoConfig.streamUrl) return false;
    if (document.hidden || studioPaused || studioFocused || videoConfig.wallpaperReveal <= 0) return stopStream();
    if (streamController?.stats?.appendFailed) streamMode = "direct";
    const alive = streamMode === "direct"
      ? directStreamAlive(streamController)
      : streamAlive(streamController);
    if (!alive || streamReviveRequested) {
      const elapsed = Date.now() - streamRetry.lastAttempt;
      const delay = streamRetry.failures > 0
        ? Math.min(STREAM_RETRY_MAX_MS, 1500 * (2 ** Math.min(streamRetry.failures - 1, 4)))
        : 0;
      if (elapsed >= delay) {
        streamRetry.lastAttempt = Date.now();
        streamRetry.failures += 1;
        void startStream();
      }
    }
    return true;
  };

  const beginMedia = ({ mime, size } = {}) => {
    if (videoConfig.mediaType !== "video" || mime !== videoConfig.mediaMime ||
        !Number.isSafeInteger(size) || size !== videoConfig.mediaSize) return false;
    stopStream();
    mediaTransfer = { chunks: [], received: 0, expected: size, mime };
    if (mediaUrl) URL.revokeObjectURL(mediaUrl);
    mediaUrl = null;
    posterArtUrl = null;
    posterCaptureStarted = false;
    const media = syncMediaElement();
    if (media) {
      media.pause?.();
      media.removeAttribute?.("src");
      media.load?.();
    }
    const state = window[STATE_KEY];
    if (state?.installToken === installToken) state.mediaUrl = null;
    return true;
  };

  const appendMedia = (encoded) => {
    if (!mediaTransfer || typeof encoded !== "string" || encoded.length > 1024 * 1024) return false;
    let bytes;
    try {
      bytes = decodeBase64(encoded);
    } catch {
      return false;
    }
    if (mediaTransfer.received + bytes.length > mediaTransfer.expected) return false;
    mediaTransfer.chunks.push(bytes);
    mediaTransfer.received += bytes.length;
    return true;
  };

  const commitMedia = () => {
    if (!mediaTransfer || mediaTransfer.received !== mediaTransfer.expected) return false;
    const nextUrl = URL.createObjectURL(new Blob(mediaTransfer.chunks, { type: mediaTransfer.mime }));
    mediaTransfer = null;
    if (mediaUrl) URL.revokeObjectURL(mediaUrl);
    mediaUrl = nextUrl;
    const state = window[STATE_KEY];
    if (state?.installToken === installToken) state.mediaUrl = mediaUrl;
    syncMediaElement();
    return true;
  };

  // Codex 26.930 retains previous routes in the DOM. Their anchors must not
  // select the active scope or receive public theme-part markers.
  // Share the same snapshot between the shell, fallback and route checks.
  // A cache never escapes a synchronous pass or retains a previous chat.
  let passQueries = null;
  const queryAll = (selector) => {
    if (!selector) return [];
    if (passQueries?.has(selector)) return passQueries.get(selector);
    try {
      const nodes = [...document.querySelectorAll(selector)]
        .filter((node) => !node.closest?.('[data-app-shell-active-page="false"]'));
      passQueries?.set(selector, nodes);
      return nodes;
    } catch { return []; }
  };
  const selectorHit = (key) => queryAll(selectorByKey.get(key)?.selector).length > 0;
  const stableTestidHit = (testid) => queryAll(stableTestidSelector(testid)).length > 0;

  const partNodes = new Set();
  const composerBorderRestores = new Map();
  const selectorNodes = (key) => queryAll(selectorByKey.get(key)?.selector);
  const genericNodes = (selector) => queryAll(selector)
    .filter((node) => node && typeof node.setAttribute === "function");
  const genericInputNodes = () => genericNodes(
    'textarea, [contenteditable="true"], [role="textbox"]',
  ).filter((node) => !node.closest?.('[role="dialog"], [aria-modal="true"]'));
  const resolvedMainNode = () => {
    const exact = selectorNodes("shell-main")[0];
    if (exact) return exact;
    for (const input of genericInputNodes()) {
      const main = input.closest?.('main, [role="main"]');
      if (main && typeof main.setAttribute === "function") return main;
    }
    return genericNodes('main, [role="main"]')
      .find((node) => !node.closest?.('[role="dialog"], [aria-modal="true"]')) ?? null;
  };
  const fallbackMainNodes = () => selectorNodes("shell-main").length
    ? [] : [resolvedMainNode()].filter(Boolean);
  const fallbackSidebarNodes = () => {
    if (selectorNodes("left-panel").length) return [];
    const main = resolvedMainNode();
    const mainParent = main?.parentElement;
    if (!main || !mainParent) return [];
    const candidate = genericNodes('aside, nav[aria-label]')
      .filter((node) => !main.contains?.(node))
      .filter((node) => !node.closest?.('[role="dialog"], [aria-modal="true"]'))
      .find((node) => node.parentElement === mainParent
        || node.parentElement?.parentElement === mainParent
        || node.parentElement === mainParent.parentElement);
    return candidate ? [candidate] : [];
  };
  const fallbackComposerNodes = () => selectorNodes("composer-chrome").length
    ? [] : (() => {
      const main = resolvedMainNode();
      for (const input of genericInputNodes()) {
        if (main && !main.contains?.(input)) continue;
        const layoutRoot = input.closest?.('[class*="ComposerLayoutRoot"]');
        if (layoutRoot && (!main || main.contains?.(layoutRoot))) return [layoutRoot];
        const semanticOwner = input.closest?.(
          '.composer-surface-chrome, [data-composer-surface-variant][data-composer-radius-variant], ' +
          '[class*="ComposerLayoutRoot"]',
        );
        if (semanticOwner && (!main || main.contains?.(semanticOwner))) return [semanticOwner];
        const ownerSelector =
          '[data-testid*="composer" i], [data-testid*="prompt" i], ' +
          '[class*="composer" i], [class*="prompt" i]';
        const nearest = input.closest?.(ownerSelector);
        if (!nearest || (main && !main.contains?.(nearest))) continue;
        let owner = nearest;
        for (let parent = nearest.parentElement; parent && parent !== main;
          parent = parent.parentElement) {
          if (parent.matches?.(ownerSelector)) owner = parent;
        }
        return [owner];
      }
      return [];
    })();
  const fallbackComposerToolbarNodes = (composerNodes) => {
    if (selectorNodes("composer-toolbar").length || !composerNodes.length) return [];
    return genericNodes(
      '[data-composer-footer-responsive], [class*="_ComposerLayoutFooter_"], [class*="_footer_"]',
    ).filter((node) => composerNodes.some((composer) =>
      composer !== node && composer.contains?.(node)));
  };
  const addPart = (desired, part, nodes) => {
    for (const node of nodes) {
      if (node && typeof node.setAttribute === "function" && !desired.has(node)) {
        desired.set(node, part);
      }
    }
  };
  const restoreComposerBorders = (node) => {
    const saved = composerBorderRestores.get(node);
    if (!saved) return;
    for (const [property, { value, priority }] of saved) {
      if (value) node.style.setProperty(property, value, priority);
      else node.style.removeProperty(property);
      metrics.styleWrites += 1;
    }
    composerBorderRestores.delete(node);
  };
  const refreshComposerBorders = (composerNodes) => {
    const desired = new Set(COMPOSER_BORDER_BRIDGES.length ? composerNodes : []);
    for (const node of composerBorderRestores.keys()) {
      if (!desired.has(node)) restoreComposerBorders(node);
    }
    for (const node of desired) {
      if (!node?.style || composerBorderRestores.has(node)) continue;
      const saved = new Map();
      for (const { property, variable } of COMPOSER_BORDER_BRIDGES) {
        saved.set(property, {
          value: node.style.getPropertyValue(property),
          priority: node.style.getPropertyPriority(property),
        });
        node.style.setProperty(property, `var(${variable})`, "important");
        metrics.styleWrites += 1;
      }
      composerBorderRestores.set(node, saved);
    }
  };
  const resolvedMessageNodes = () => selectorNodes("message").map((node) => {
    if (!node?.hasAttribute?.("data-local-conversation-user-anchor") &&
        node?.getAttribute?.("data-message-author-role") !== "user") return node;
    // Current Codex user anchors span the conversation column. Prefer the
    // adaptive native bubble, while retaining the older anchor as a fallback.
    return node.querySelector?.('[data-user-message-bubble], [class~="bg-user-message"]') ?? node.querySelector?.(
      '[class*="max-w-"][class*="rounded-2xl"][class*="text-start"]',
    ) ?? node;
  });
  // A native activity window may contain interrupted answers and user
  // turns. Keep intact activity runs together. Split mixed windows only at
  // message boundaries, never across a sent bubble or its action controls.
  const transcript = "[data-turn-transcript]";
  const timelineReading = "[data-dream-reading]";
  const activity = '[data-turn-activity-window][data-open="true"], [data-history-section]:not([data-open="false"]), ' +
    '[data-live-response-surface], [class~="group/activity-header"]';
  const sentMessage = '[data-user-message-bubble], [data-local-conversation-user-anchor], ' +
    '[data-conversation-bubble]:not([data-conversation-bubble="assistant"], [data-conversation-bubble="false"]), ' +
    '[data-message-author-role="user"], [data-markdown-text-style="user-message"], ' +
    '[data-transcript-key^="user-item-"], [class~="group/user-message"], [class*="bg-user-message"]';
  const answerText = '[data-markdown-text-style="assistant-message"]';
  const answerRow = ':scope > [data-transcript-key^="message-"] ' + answerText;
  const openRow = '[data-open="true"]';
  const fragment = openRow + ", [data-transcript-key], " + answerText;
  const readingCandidates = activity + ", " + fragment + ", " + timelineReading;
  // An independent backdrop filter on every row mirrors the wallpaper at
  // every boundary. Give each contiguous run one anchored backing, without
  // wrapping or moving app-owned rows, watching sizes, or measuring on scroll.
  const joinReadings = window.CSS?.supports?.("anchor-name: attr(data-dream-plate type(<custom-ident>))") &&
    window.CSS.supports("top: anchor(--ds-first top)");
  const plateIds = new WeakMap();
  let plateSerial = 0;
  const plateId = (node) => {
    if (!plateIds.has(node)) plateIds.set(node, "--ds-reading-" + ++plateSerial);
    return plateIds.get(node);
  };
  const clearPlate = (node) => {
    readingRuns.delete(node);
    node.removeAttribute?.("data-dream-plate");
    node.removeAttribute?.("data-dream-plate-from");
  };
  const joinRows = (parent) => {
    if (!parent?.isConnected) return;
    let run, joined = false;
    const open = (row) => row?.getAttribute("data-dream-reading") === "open";
    for (const row of parent.children) {
      const more = open(row) && open(row.nextElementSibling);
      if (run || more) {
        joined = true;
        run ??= { first: row };
        readingRuns.set(row, run);
        setAttribute(row, "data-dream-plate", row !== run.first && more ? "" : plateId(row));
        if (!more) {
          run.last = row;
          setAttribute(row, "data-dream-plate-from", plateId(run.first));
          run = null;
        } else row.removeAttribute("data-dream-plate-from");
      } else if (row.hasAttribute("data-dream-plate")) clearPlate(row);
    }
    parent.toggleAttribute("data-dream-plates", joined);
  };
  const clearReading = (branch) => {
    const clear = (node) => {
      node.removeAttribute?.("data-dream-reading");
      node.removeAttribute?.("data-dream-plates");
      clearPlate(node);
    };
    clear(branch);
    for (const node of branch.querySelectorAll(timelineReading + ", [data-dream-plates], [data-dream-plate]")) clear(node);
  };
  const refreshReading = (branch, parents) => {
    const split = new Set();
    const kind = (node) => {
      if (node.parentElement?.closest(timelineReading)) return;
      const host = node.closest(transcript);
      if (!host || node.closest(sentMessage) || host.closest('[data-app-shell-active-page="false"]')) return;
      const open = node.matches(openRow);
      if (!node.matches(activity) && !(open && node.parentElement === host && node.querySelector(answerRow))) {
        if (!split.size || !node.matches(fragment)) return;
        let parent = node.parentElement;
        while (parent && parent !== host && !split.has(parent)) parent = parent.parentElement;
        if (!parent || parent === host) return;
      }
      if (node.querySelector(sentMessage + ", " + transcript)) {
        split.add(node);
        return;
      }
      return open ? "open" : "single";
    };
    const reconcile = (node) => {
      const value = kind(node);
      const previous = node.getAttribute("data-dream-reading");
      if (value && value !== previous) node.setAttribute("data-dream-reading", value);
      else if (!value && previous !== null) node.removeAttribute("data-dream-reading");
      if (joinReadings && (value === "open" || previous === "open")) parents.add(node.parentElement);
    };
    // In document order an owner's marker is already current when its
    // descendants are tested. No detached message trees are retained.
    if (branch.matches?.(readingCandidates)) reconcile(branch);
    for (const node of branch.querySelectorAll(readingCandidates)) reconcile(node);
  };
  const refreshReadings = () => {
    if (UI_MODE !== "wallpaper-only") return;
    const parents = new Set();
    for (const host of queryAll(transcript)) {
      if (host.querySelectorAll && !host.parentElement?.closest?.(transcript)) refreshReading(host, parents);
    }
    for (const parent of parents) joinRows(parent);
  };
  // Reconcile just the changed row before paint. Replacing one row in a
  // large transcript must not scan its siblings. Never wait on navigation,
  // dialog mounts or a change outside the scrolling conversation.
  const updateReadingRows = (changes) => {
    if (UI_MODE !== "wallpaper-only") return false;
    const dirty = new Set(), parents = new Set();
    const overlays = '[role="dialog"], [role="menu"], [data-radix-popper-content-wrapper], webview';
    let local = timelineQuietAt > now();
    for (const change of changes) {
      const target = change.target;
      if (local && !target.closest?.(timeline)) local = false;
      const host = target.closest?.(transcript);
      if (host && host !== target) {
        let branch = target;
        while (branch.parentElement !== host) branch = branch.parentElement;
        dirty.add(branch);
      }
      if (change.type === "attributes") {
        if (change.attributeName === "data-turn-transcript" || change.attributeName === "data-app-shell-active-page") {
          dirty.add(target);
          local = false;
        }
        if (change.attributeName === "role") local = false;
        continue;
      }
      if (joinReadings && (target === host || target.hasAttribute?.("data-dream-plates"))) parents.add(target);
      for (const node of change.removedNodes) {
        if (node.nodeType !== 1) continue;
        if (!node.isConnected) clearReading(node);
        if (local && (node.matches(overlays) || node.querySelector(overlays))) local = false;
      }
      for (const node of change.addedNodes) {
        if (node.nodeType !== 1) continue;
        if (!host || host === target) {
          if (host || node.matches(transcript + ", " + timelineReading) ||
            node.querySelector(transcript + ", " + timelineReading)) dirty.add(node);
        }
        if (local && (node.matches(overlays) || node.querySelector(overlays))) local = false;
      }
    }
    for (const branch of dirty) if (branch.isConnected) refreshReading(branch, parents);
    for (const parent of parents) joinRows(parent);
    return local;
  };

  const refreshParts = () => {
    metrics.partPasses += 1;
    const desired = new Map();
    addPart(desired, "root", [document.documentElement]);
    addPart(desired, "sidebar", [...selectorNodes("left-panel"), ...fallbackSidebarNodes()]);
    addPart(desired, "header", selectorNodes("header-tint"));
    // Route-specific parts win when a generic shell collapses home and main
    // onto the same element.
    addPart(desired, "home", selectorNodes("home-route"));
    addPart(desired, "main", [...selectorNodes("shell-main"), ...fallbackMainNodes()]);
    addPart(desired, "project-list", selectorNodes("project-selector"));
    addPart(desired, "thread", selectorNodes("thread-surface"));
    addPart(desired, "message", resolvedMessageNodes());
    const composerNodes = [...selectorNodes("composer-chrome"), ...fallbackComposerNodes()];
    addPart(desired, "composer", composerNodes);
    addPart(desired, "composer-toolbar", [
      ...selectorNodes("composer-toolbar"), ...fallbackComposerToolbarNodes(composerNodes),
    ]);
    addPart(desired, "dialog", selectorNodes("overlay-dialog"));
    const homeHero = selectorNodes("game-source")[0] ??
      selectorNodes("home-icon")[0]?.parentElement;
    addPart(desired, "home-hero", homeHero ? [homeHero] : []);

    for (const node of partNodes) {
      if (!desired.has(node)) {
        node.removeAttribute?.(PART_ATTR);
        metrics.partWrites += 1;
      }
    }
    partNodes.clear();
    for (const [node, part] of desired) {
      if (node.getAttribute?.(PART_ATTR) !== part) {
        node.setAttribute(PART_ATTR, part);
        metrics.partWrites += 1;
      }
      partNodes.add(node);
    }
    refreshComposerBorders(composerNodes);
    if (!partObserver) refreshReadings();
  };

  const predicateNodes = CSS_PREDICATES.map(() => new Set());
  const refreshPredicates = () => {
    if (!CSS_PREDICATES.length) return;
    const startedAt = now();
    const leaves = new Map();
    const findLeaves = (selector) => {
      if (!leaves.has(selector)) leaves.set(selector, document.querySelectorAll(selector));
      return leaves.get(selector);
    };
    metrics.predicatePasses += 1;
    CSS_PREDICATES.forEach(({ selector, attribute, branches }, index) => {
      // Find the rare landmarks first. Running an unanchored :has() query over
      // every element repeats subtree searches, even when the landmark is absent.
      const candidates = new Set();
      for (const branch of branches) {
        if (scopedFade && selector === ":has(*)") {
          for (const owner of findLeaves(fadeOwner)) candidates.add(owner);
          continue;
        }
        // A turn can have many matching markdown leaves. Once an ancestor's
        // chain (or a prefix of its siblings) is covered, don't walk it again.
        const visited = new Set();
        const siblings = branch.relation === "sibling" || branch.relation === "adjacent" ? new Set() : null;
        for (const leaf of findLeaves(branch.selector)) {
          if (siblings) {
            for (let ancestor = leaf; ancestor; ancestor = ancestor.parentElement) {
              if (visited.has(ancestor)) break;
              visited.add(ancestor);
              for (let sibling = ancestor.previousElementSibling; sibling; sibling = sibling.previousElementSibling) {
                if (siblings.has(sibling)) break;
                siblings.add(sibling);
                candidates.add(sibling);
              }
            }
          } else {
            for (let ancestor = leaf.parentElement; ancestor; ancestor = ancestor.parentElement) {
              if (visited.has(ancestor)) break;
              visited.add(ancestor);
              candidates.add(ancestor);
            }
          }
        }
      }
      // Native editor contents never own these structural skin surfaces.
      // Their mutation observer normalizes unexpected attribute writes.
      const desired = new Set([...candidates].filter((node) =>
        !node.closest?.('[contenteditable="true"], .ProseMirror') && node.matches(selector)));
      const previous = predicateNodes[index];
      for (const node of previous) {
        if (!desired.has(node)) {
          node.removeAttribute(attribute);
          metrics.predicateWrites += 1;
        }
      }
      for (const node of desired) {
        if (node.getAttribute(attribute) !== "true") {
          node.setAttribute(attribute, "true");
          metrics.predicateWrites += 1;
        }
      }
      predicateNodes[index] = desired;
    });
    metrics.predicateMs += now() - startedAt;
  };
  const removePredicates = () => {
    CSS_PREDICATES.forEach(({ attribute }, index) => {
      // Sets retain detached owners so cleanup also restores removed routes.
      const nodes = new Set([...predicateNodes[index], ...document.querySelectorAll(`[${attribute}]`)]);
      for (const node of nodes) node.removeAttribute(attribute);
      predicateNodes[index].clear();
    });
  };

  const removeParts = () => {
    clearReading(document);
    for (const node of [...composerBorderRestores.keys()]) restoreComposerBorders(node);
    for (const node of partNodes) node.removeAttribute?.(PART_ATTR);
    partNodes.clear();
    for (const node of document.querySelectorAll(`[${PART_ATTR}]`)) node.removeAttribute?.(PART_ATTR);
  };

  const scopeMatches = (scope, baseState, overlay) => {
    const active = new Set([baseState]);
    if (baseState !== "settings") active.add("all");
    if (overlay) active.add("overlay");
    const tokens = String(scope || "all").toLowerCase().match(/[a-z]+/g) || ["all"];
    return tokens.some((token) => token !== "config" && active.has(token));
  };

  const detectScope = () => {
    const overlay = selectorHit("overlay-menu") || selectorHit("overlay-dialog") ||
      selectorHit("overlay-popper");
    let baseState = "thread";
    if (selectorHit("settings-panel") || selectorHit("appearance-radio") ||
      stableTestidHit("theme-preview")) baseState = "settings";
    else if (selectorHit("home-icon") || selectorHit("home-route")) baseState = "home";
    else if (!selectorHit("shell-main") && !queryAll('main, [role="main"]').length) baseState = "settings";
    const missingL1 = SELECTOR_CONTRACT.selectors
      .filter((entry) => entry.tier === "L1" && entry.required &&
        scopeMatches(entry.scope, baseState, overlay) && !selectorHit(entry.key))
      .map((entry) => entry.key);
    return {
      state: overlay ? "overlay" : baseState,
      baseState,
      overlay,
      // Settings may replace or retain the app shell. It is always an L0 scope;
      // never treat the absence of the home/thread L1 anchors as a failure.
      level: baseState === "settings" || missingL1.length ? "L0" : "L1",
      missingL1,
    };
  };

  const refreshScope = () => {
    metrics.routePasses += 1;
    const scope = detectScope();
    const state = window[STATE_KEY];
    if (state?.installToken === installToken) state.scope = scope;
    return scope;
  };

  // Codex copies the current theme into two documents when it creates a
  // visualization. Those copies outlive palette changes, including Clear.
  // Never reload the guest: its input state belongs to the conversation.
  function setVisualizationPaper(enabled) {
    if (location.protocol !== "codex-sandbox:" ||
        !/^codex-inline-visualization-[a-f0-9]+\.web-sandbox\.oaiusercontent\.com$/.test(location.hostname)) return;
    const key = Symbol.for("codex-dream-skin.visualization-paper");
    const css = `
      :root {
        color-scheme: light !important;
        background-color: #fff !important;
        --main-surface-primary: #fff !important;
        --color-background-primary: #fff !important;
        --viz-card: #fff !important;
        --viz-panel: #f4f7fb !important;
        --viz-chip-card: #edf2f7 !important;
        --viz-text: #17253b !important;
        --viz-muted: #52647a !important;
        --viz-border: #ccd6e2 !important;
        --viz-accent: #245ebb !important;
        --viz-accent-text: #fff !important;
        --viz-accent-bg: #e7f0ff !important;
        /* A mounted Plot can retain the preceding wallpaper's palette.
           Pair its neutral labels, grid and popovers with the white paper.
           Series colors and auto-contrast marks are owned by the chart. */
        --plot-surface: var(--viz-card) !important;
        --plot-text: var(--viz-text) !important;
        --plot-secondary: var(--viz-muted) !important;
        --plot-grid: var(--viz-border) !important;
        --background: var(--viz-card) !important;
        --foreground: var(--viz-text) !important;
        --muted-foreground: var(--viz-muted) !important;
        --color-background-secondary: var(--viz-panel) !important;
        --main-surface-secondary: var(--viz-panel) !important;
        --main-surface-tertiary: var(--viz-chip-card) !important;
        --popover: var(--viz-panel) !important;
        --popover-foreground: var(--viz-text) !important;
        --color-text-primary: var(--viz-text) !important;
        --color-text-secondary: var(--viz-muted) !important;
        --color-text-tertiary: var(--viz-muted) !important;
        --text-primary: var(--viz-text) !important;
        --text-secondary: var(--viz-muted) !important;
        --text-tertiary: var(--viz-muted) !important;
      }
      body { color: var(--viz-text); }
      body > main { padding: clamp(12px, 2.4vw, 20px); }
      main button[aria-pressed] { color: var(--viz-text); }
      main button[aria-pressed=true] { color: #184d9f; }
      main table {
        border-collapse: separate;
        border-spacing: 0;
        border: 1px solid var(--viz-border);
        border-radius: 10px;
        background-color: #fff;
        font-variant-numeric: tabular-nums;
      }
      main table thead th { background-color: #edf2f8; color: #354961; }
      main table thead tr:first-child th:first-child { border-top-left-radius: 9px; }
      main table thead tr:first-child th:last-child { border-top-right-radius: 9px; }
      main table tbody:last-child tr:last-child > :is(td, th) { border-bottom: 0 !important; }
      main table tbody:last-child tr:last-child > :first-child { border-bottom-left-radius: 9px; }
      main table tbody:last-child tr:last-child > :last-child { border-bottom-right-radius: 9px; }
      main table tbody tr:is(.selected, [aria-selected=true]) > :is(td, th) {
        background-color: var(--viz-accent-bg);
        color: #15488e;
        font-weight: 600;
      }
      main table tbody tr:is(.selected, [aria-selected=true]) > :first-child {
        box-shadow: inset 3px 0 var(--viz-accent);
      }
    `;
    const styleDocument = (doc) => {
      if (!doc?.defaultView || !("adoptedStyleSheets" in doc)) return;
      const previous = doc[key];
      if (!enabled) {
        if (previous) {
          doc.adoptedStyleSheets = doc.adoptedStyleSheets.filter(sheet => sheet !== previous.sheet);
          doc.removeEventListener("load", previous.onLoad, true);
          delete doc[key];
        }
        return;
      }
      const sheet = previous?.sheet || new doc.defaultView.CSSStyleSheet();
      sheet.replaceSync(css);
      if (!doc.adoptedStyleSheets.includes(sheet)) doc.adoptedStyleSheets.push(sheet);
      if (!previous) {
        const onLoad = (event) => {
          if (event.target?.matches?.("iframe#root")) styleDocument(event.target.contentDocument);
        };
        doc[key] = { sheet, onLoad };
        if (doc === document) doc.addEventListener("load", onLoad, true);
      }
    };
    styleDocument(document);
    styleDocument(document.querySelector("iframe#root")?.contentDocument);
  }

  const visualizationViews = new Map();
  const visualizationSelector = '[data-markdown-text-style="assistant-message"] webview[partition^="codex-mcp-app-sandbox:visualization-"]';
  const syncVisualizationViews = (enabled = true) => {
    const views = new Set(enabled ? document.querySelectorAll(visualizationSelector) : []);
    for (const [view, dispose] of visualizationViews) {
      if (views.has(view)) continue;
      dispose();
      visualizationViews.delete(view);
    }
    for (const view of views) {
      if (visualizationViews.has(view) || typeof view.executeJavaScript !== "function") continue;
      const apply = (active) => {
        if (!/^codex-sandbox:\/\/codex-inline-visualization-[a-f0-9]+\.web-sandbox\.oaiusercontent\.com\//.test(view.getAttribute("src"))) return;
        try {
          // Static code only. The guest verifies its own origin again after navigation.
          view.executeJavaScript(`(${setVisualizationPaper})(${active})`).catch(() => {});
        } catch { /* A newly mounted webview may not have a guest until dom-ready. */ }
      };
      const ready = () => apply(true);
      view.addEventListener("dom-ready", ready);
      visualizationViews.set(view, () => {
        view.removeEventListener("dom-ready", ready);
        if (view.isConnected) apply(false);
      });
      ready();
    }
  };
  const clearVisualizationViews = () => syncVisualizationViews(false);

  const ensure = ({ root: rootPass = true, scope: scopePass = false, parts: partPass = false } = {}) => {
    if (window[DISABLED_KEY]) return;
    const root = document.documentElement;
    if (!root) return;
    metrics.ensureCalls += 1;
    if (rootPass) applyRootState(root);
    if (!partPass && !scopePass) return;
    passQueries = new Map();
    try {
      if (partPass) {
        refreshParts();
        refreshPredicates();
        // Joined reading edges depend on the freshly resolved markers.
        reflections.invalidate();
        syncTitlebarGlass();
        syncVisualizationViews();
      }
      if (scopePass) return refreshScope();
    } finally { passQueries = null; }
  };

  let sceneWorker = null;
  let sceneWorkerUnavailable = false;

  function sceneVisible() {
    return videoConfig.mediaType === "image" && videoConfig.wallpaperReveal > 0 &&
      !studioPaused && !studioFocused && !document.hidden && Boolean(document.body);
  }

  function paintScene(frame, width, height) {
    let canvas = document.getElementById(STUDIO_SCENE_ID);
    if (!canvas) {
      canvas = document.createElement("canvas");
      canvas.id = STUDIO_SCENE_ID;
      canvas.setAttribute("aria-hidden", "true");
    }
    if (canvas.width !== width) canvas.width = width;
    if (canvas.height !== height) canvas.height = height;
    canvas.getContext("2d", { alpha: false }).drawImage(frame, 0, 0, width, height);
    if (!canvas.isConnected) {
      canvas.setAttribute("data-ready", "");
      document.body.appendChild(canvas);
    }
  }

  function clearStudioSceneFrame() {
    localScene.stop();
    stopSceneWorker();
    document.getElementById(STUDIO_SCENE_ID)?.remove();
  }

  async function captureStudioWallpaper() {
    if (!document.body || document.hidden || videoConfig.wallpaperReveal <= 0 ||
        window.matchMedia?.("(prefers-reduced-motion: reduce)")?.matches) return null;
    try {
      const scene = document.getElementById(STUDIO_SCENE_ID);
      const video = document.getElementById(MEDIA_ID);
      let source = scene || (video?.readyState >= 2 ? video : null);
      if (!source && artUrl) {
        source = new window.Image();
        source.src = artUrl;
        await source.decode();
      }
      if (!source) return null;
      const width = source.videoWidth || source.naturalWidth || source.width;
      const height = source.videoHeight || source.naturalHeight || source.height;
      if (!(width > 1 && height > 1)) return null;
      const canvas = scene || document.createElement("canvas");
      // Keep the live canvas attached until the swap actually commits.
      // A refused hot swap can then reuse it in the full installation.
      if (!scene) {
        const scale = Math.min(1, 2560 / Math.max(width, height));
        canvas.width = Math.round(width * scale);
        canvas.height = Math.round(height * scale);
        canvas.getContext("2d").drawImage(source, 0, 0, canvas.width, canvas.height);
      }
      const root = document.documentElement.style;
      canvas.setAttribute("aria-hidden", "true");
      canvas.style.cssText = "position:fixed;inset:0;width:100vw;height:100vh;z-index:-1;pointer-events:none";
      canvas.style.objectFit = root.getPropertyValue("--dream-wallpaper-fit") || "cover";
      canvas.style.objectPosition = root.getPropertyValue("--dream-wallpaper-position") || "center";
      if (source === video) canvas.style.objectViewBox = video.style.objectViewBox;
      canvas.style.filter = root.getPropertyValue("--ds-wallpaper-filter") || "none";
      canvas.style.transform = "var(--ds-wallpaper-layer-transform)";
      canvas.style.opacity = String(videoConfig.wallpaperReveal);
      return canvas;
    } catch { return null; }
  }

  // Runs in both the document and the scene worker. Keep it self-contained.
  function createScenePlayer(decode, paint, isVisible, leadTime, capacity, prepareImage = null) {
    const discontinuityMs = 150;
    let current;
    const stats = () => current && { width: current.width, height: current.height,
      rendered: current.rendered, dropped: current.dropped, batch: current.n,
      buffered: current.frames.length, maxFrameGap: current.maxFrameGap };
    function stop() {
      const stream = current;
      current = null;
      if (!stream) return;
      if (stream.raf) (prepareImage ? clearTimeout : cancelAnimationFrame)(stream.raf);
      for (const frame of stream.frames) frame.image.close();
      if (stream.decoder.state !== "closed") stream.decoder.close();
    }

    // At QHD only nine decoded frames fit in the memory budget. At 60 fps
    // the old fixed 280 ms preroll exceeded the whole queue. If the decoder
    // evicted a frame before its deadline, each new deadline moved *away*
    // from the clock. Keep headroom for a packet and recover on overflow.
    function lead(stream) {
      return Math.min(leadTime, Math.max(0, (stream.capacity - 3) * 1000 / 60));
    }

    // Worker animation frames can wait for the owning window's compositor tick.
    // Schedule decoded worker frames by media time even while the UI thread is busy.
    function scheduleFrame(stream) {
      if (!prepareImage) return requestAnimationFrame(time => renderSceneBatch(stream, time));
      const now = performance.now();
      const due = stream.start && !stream.rebase
        ? stream.start.at + (stream.frames[0].timestamp - stream.start.timestamp) / 1000
        : now;
      // A resumed source can have advanced by seconds while this clock was
      // stopped. Wake promptly instead of waiting on an obsolete timeline.
      if (due > now + lead(stream) + discontinuityMs) stream.rebase = true;
      return setTimeout(() => renderSceneBatch(stream, performance.now()), stream.rebase ? 0 : Math.min(250, Math.max(0, Math.ceil(due - now))));
    }

    function renderSceneBatch(stream, now) {
      stream.raf = null;
      if (current !== stream || !isVisible()) {
        for (const frame of stream.frames.splice(0)) frame.image.close();
        stream.start = null;
        return;
      }
      if (stream.frames.length === 0) return;
      const next = stream.frames[0].timestamp;
      if (stream.rebase) {
        // Anchor to an actual queued frame. Leave a small amount of future
        // video ready for normal cadence, and never queue another preroll.
        const floor = stream.frames.at(-1).timestamp - lead(stream) * 1000;
        while (stream.frames.length > 1 && stream.frames[0].timestamp < floor) {
          stream.frames.shift().image.close();
          stream.dropped++;
        }
        stream.rebase = false;
        stream.start = { at: now, timestamp: stream.frames[0].timestamp };
      } else if (!stream.start) {
        // Start after one short packet. Keep the full recovery budget for
        // jitter and overflow instead of delaying every first frame by it.
        stream.start = { at: now + (stream.resuming ? 0 : Math.min(64, lead(stream))), timestamp: next };
      } else if (now > stream.start.at + (next - stream.start.timestamp) / 1000 + discontinuityMs) {
        // After a blocked animation frame, present the freshest decoded image
        // now. Rebuffering the old queue would extend the visible stall.
        while (stream.frames.length > 1) {
          stream.frames.shift().image.close();
          stream.dropped++;
        }
        stream.start = { at: now, timestamp: stream.frames[0].timestamp };
      }
      // Media timestamps are integer microseconds. A sub-microsecond rounding
      // error at a deadline must not keep scheduling the same zero-delay task.
      const due = stream.start.timestamp + Math.round((now - stream.start.at) * 1000);
      if (stream.frames[0].timestamp <= due) {
        while (stream.frames.length > 1 && stream.frames[1].timestamp <= due) {
          stream.frames.shift().image.close();
          stream.dropped++;
        }
        const frame = stream.frames.shift();
        try {
          paint(frame.image, stream.width, stream.height);
          const paintedAt = performance.now();
          if (stream.lastFrameAt !== null) stream.maxFrameGap = Math.max(stream.maxFrameGap, paintedAt - stream.lastFrameAt);
          stream.lastFrameAt = paintedAt;
          stream.rendered++;
        } catch {
          stream.dropped++;
        } finally { frame.image.close(); }
      }
      if (stream.frames.length) stream.raf = scheduleFrame(stream);
    }

    function push(ticket, n, { codec, width, height, description }, frames, resuming) {
      const format = `${codec}/${width}/${height}/${description}`;
      let stream = current;
      if (stream?.ticket === ticket && n <= stream.n) return true;
      try {
        if (!stream || stream.ticket !== ticket || stream.format !== format || stream.n + 1 !== n ||
            stream.decoder.decodeQueueSize > 12) {
          // A packet gap requires a new decoder, but already decoded frames
          // from the same scene can keep playing while it catches up.
          const keepFrames = stream?.ticket === ticket && stream.format === format;
          if (!keepFrames) stop();
          const firstKey = frames.findIndex(([key]) => key === 1);
          if (firstKey < 0) return true;
          frames = frames.slice(firstKey);
          const next = keepFrames ? stream : { ticket, format, width, height, frames: [], rendered: 0, dropped: 0, raf: null,
            capacity: prepareImage ? Math.min(capacity, Math.max(1, Math.floor(128 * 1024 * 1024 / (width * height * 4)))) : capacity,
            start: null, resuming, rebase: false, lastFrameAt: null, maxFrameGap: 0 };
          if (keepFrames && stream.decoder.state !== "closed") stream.decoder.close();
          const decoder = new VideoDecoder({
            output(frame) {
              if (current !== next || next.decoder !== decoder || !isVisible()) { frame.close(); return; }
              if (next.frames.length >= next.capacity) {
                next.frames.shift().image.close();
                next.dropped++;
                if (!next.rebase && prepareImage && next.raf != null) {
                  clearTimeout(next.raf);
                  next.raf = null;
                }
                next.rebase = true;
              }
              const timestamp = frame.timestamp;
              const image = prepareImage ? prepareImage(frame, width, height) : frame;
              // Once the queue drains, a burst arriving just past its deadline
              // can lose the first frame of every packet indefinitely. Let a
              // late frame show immediately, then rebuild a small safety margin
              // over several packets without growing the decoded frame budget.
              if (prepareImage && !next.frames.length && next.start && !next.rebase) {
                const slack = next.start.at + (timestamp - next.start.timestamp) / 1000 - performance.now();
                const margin = Math.min(36, lead(next) / 2);
                if (slack < 0 && slack >= -discontinuityMs) next.start.at += Math.min(-slack, margin);
                else if (slack >= 0 && slack < margin) next.start.at += Math.min(5, margin - slack);
              }
              next.frames.push({ image, timestamp });
              if (!next.raf) next.raf = scheduleFrame(next);
            },
            error() { if (current === next && next.decoder === decoder) stop(); },
          });
          current = stream = next;
          stream.decoder = decoder;
          decoder.configure({ codec, codedWidth: width, codedHeight: height, optimizeForLatency: true,
            ...(description ? { description: decode(description) } : {}) });
        }
        stream.n = n;
        for (const [key, timestamp, data] of frames) {
          stream.decoder.decode(new EncodedVideoChunk({
            type: key ? "key" : "delta", timestamp, data: decode(data),
          }));
        }
        return true;
      } catch {
        stop();
        return false;
      }
    }
    return { push, stop, stats };
  }

  function sceneWorkerMain(createPlayer, decode) {
    let canvas, context, shown = false, nextReport = 0;
    const presented = [];
    let staging;
    // Convert decoded video into paint-ready images before their display deadline.
    // Drawing a VideoFrame onto the visible canvas can wait on a busy UI thread.
    function prepareImage(frame, width, height) {
      try {
        if (!staging || staging.width !== width || staging.height !== height) {
          staging = new OffscreenCanvas(width, height);
        }
        staging.getContext("2d", { alpha: false }).drawImage(frame, 0, 0, width, height);
        const image = staging.transferToImageBitmap();
        frame.close();
        return image;
      } catch {
        return frame;
      }
    }
    const player = createPlayer(decode, (frame, width, height) => {
      if (canvas.width !== width) canvas.width = width;
      if (canvas.height !== height) canvas.height = height;
      context.drawImage(frame, 0, 0, width, height);
      const now = performance.now();
      presented.push(performance.timeOrigin + now);
      if (!shown || now >= nextReport) {
        shown = true;
        nextReport = now + 60;
        queueMicrotask(() => postMessage({ stats: player.stats(), presented: presented.splice(0) }));
      }
    }, () => Boolean(context), 280, 24, prepareImage);
    self.onmessage = ({ data }) => {
      if (data.canvas) {
        canvas = data.canvas;
        context = canvas.getContext("2d", { alpha: false });
        if (!context || typeof VideoDecoder !== "function") {
          postMessage({ failed: true });
        }
      } else if (data.stop) {
        player.stop();
        presented.length = 0;
        postMessage({ stats: null });
      } else if (context) {
        player.push(...data.packet, shown);
      }
    };
  }

  const localScene = createScenePlayer(decodeBase64, paintScene, sceneVisible, 75, 12);

  function stopSceneWorker() {
    if (!sceneWorker) return;
    const { worker, canvas, url, timeout, ready } = sceneWorker;
    sceneWorker = null;
    clearTimeout(timeout);
    worker.terminate();
    URL.revokeObjectURL(url);
    // The outgoing canvas may have been detached for a wallpaper transition.
    if (!ready || canvas.id === STUDIO_SCENE_ID) canvas.remove();
  }

  function startSceneWorker(width, height) {
    if (sceneWorkerUnavailable || typeof Worker !== "function" || typeof Blob !== "function") return null;
    const canvas = document.createElement("canvas");
    if (typeof canvas.transferControlToOffscreen !== "function") return null;
    canvas.width = width;
    canvas.height = height;
    let url, worker;
    try {
      url = URL.createObjectURL(new Blob([
        `(${sceneWorkerMain.toString()})(${createScenePlayer.toString()},${decodeBase64.toString()});`,
      ], { type: "text/javascript" }));
      worker = new Worker(url);
      const surface = canvas.transferControlToOffscreen();
      canvas.hidden = true;
      canvas.setAttribute("aria-hidden", "true");
      document.body.appendChild(canvas);
      const record = { worker, canvas, url, ready: false, stats: null, presented: [], timeout: null };
      sceneWorker = record;
      const fallback = () => {
        if (sceneWorker !== record) return;
        sceneWorkerUnavailable = true;
        stopSceneWorker();
      };
      record.timeout = setTimeout(fallback, 3500);
      worker.onerror = fallback;
      worker.onmessage = ({ data }) => {
        if (sceneWorker !== record) return;
        if (data.failed) return fallback();
        record.stats = data.stats;
        if (data.presented) record.presented = record.presented.concat(data.presented).slice(-24);
        if (!data.stats || record.ready) return;
        clearTimeout(record.timeout);
        record.ready = true;
        document.getElementById(STUDIO_SCENE_ID)?.remove();
        canvas.id = STUDIO_SCENE_ID;
        canvas.setAttribute("data-ready", "");
        canvas.hidden = false;
      };
      worker.postMessage({ canvas: surface }, [surface]);
      return record;
    } catch {
      sceneWorkerUnavailable = true;
      if (sceneWorker) stopSceneWorker();
      else {
        worker?.terminate();
        if (url) URL.revokeObjectURL(url);
        canvas.remove();
      }
      return null;
    }
  }

  function setStudioScenePacket(ticket, n, config, frames) {
    if (!sceneVisible() || typeof VideoDecoder !== "function" || typeof EncodedVideoChunk !== "function" ||
        !/^[a-f0-9]{32}$/.test(ticket) || !Number.isSafeInteger(n) || n < 1) return false;
    const { codec, width, height, description } = config || {};
    if (typeof codec !== "string" || !/^(?:avc1\.[a-f0-9]{6}|vp8)$/i.test(codec) ||
        !Number.isInteger(width) || !Number.isInteger(height) || width < 2 || height < 2 ||
        width > 2560 || height > 2560 || width * height > 2560 * 1440 ||
        typeof description !== "string" || description.length > 4096 ||
        !Array.isArray(frames) || frames.length === 0 || frames.length > 10 ||
        !frames.every((frame) => Array.isArray(frame) && frame.length === 3 &&
          (frame[0] === 0 || frame[0] === 1) && Number.isSafeInteger(frame[1]) && frame[1] >= 0 &&
          typeof frame[2] === "string" && frame[2].length > 0 && frame[2].length <= 1_500_000)) return false;
    const threaded = sceneWorker || (frames.some(([key]) => key) ? startSceneWorker(width, height) : null);
    if (threaded) {
      threaded.worker.postMessage({ packet: [ticket, n, { codec, width, height, description }, frames] });
      return true;
    }
    return localScene.push(ticket, n, { codec, width, height, description }, frames,
      Boolean(document.getElementById(STUDIO_SCENE_ID)));
  }

  function pauseSceneIfHidden() {
    if (sceneVisible()) return;
    localScene.stop();
    if (sceneWorker?.ready) sceneWorker.worker.postMessage({ stop: true });
    else stopSceneWorker();
  }

  function studioEffects(effects) {
    const { blur, brightness, contrast, saturation, dim, flip } = effects || {};
    if (![[blur, 0, 24], [brightness, 25, 175], [contrast, 50, 150], [saturation, 0, 200], [dim, 0, 80], [flip, 0, 1]]
      .every(([n, min, max]) => Number.isInteger(n) && n >= min && n <= max)) return null;
    const filters = [];
    if (brightness !== 100 || dim) filters.push(`brightness(${brightness / 100 * (1 - dim / 100)})`);
    if (contrast !== 100) filters.push(`contrast(${contrast}%)`);
    if (saturation !== 100) filters.push(`saturate(${saturation}%)`);
    if (blur) filters.push(`blur(${blur}px)`);
    const scale = 1 + blur / 200;
    const filter = filters.join(" ");
    return {
      filter: filter || "none",
      // Preserve a spatial filter even at zero blur. On Windows HDR desktops
      // unfiltered video can change brightness when a popup or capture changes
      // compositing. Live canvases also need this to avoid stale glass strips.
      motionFilter: blur ? filter : [...filters, "blur(0px)"].join(" "),
      transform: `scale(${flip ? -scale : scale}, ${scale})`,
    };
  }

  const validFraming = (framing) => !framing || (["cover", "contain"].includes(framing.mode) &&
    Number.isFinite(framing.zoom) && framing.zoom >= 1 && framing.zoom <= 3 &&
    [framing.x, framing.y].every((value) => Number.isFinite(value) && value >= 0 && value <= 1));

  // A paused, replaceable frame participates in the normal CSS cascade.
  // Avoid promoting the entire shell or copying the image / live decoder.
  let wallpaperPreview = null;
  function cancelWallpaperPreview() {
    wallpaperPreview?.animation.cancel();
    wallpaperPreview = null;
  }

  function previewStudioWallpaper(value) {
    if (value === null) { cancelWallpaperPreview(); return true; }
    if (!value || UI_MODE !== "wallpaper-only" || !document.body || studioFocused ||
        typeof KeyframeEffect !== "function" || typeof Animation !== "function") return false;
    const { framing, opacity } = value;
    const effects = studioEffects(value.effects);
    if (!effects || !validFraming(framing) || !Number.isFinite(opacity) || opacity < 0 || opacity > 1) return false;
    const canvas = document.getElementById(STUDIO_SCENE_ID);
    const layer = canvas?.hasAttribute("data-ready") ? canvas : document.getElementById(MEDIA_ID) ?? document.body;
    const still = layer === document.body;
    const frame = { opacity, filter: still ? effects.filter : effects.motionFilter };
    if (framing) {
      const { mode, zoom, x, y } = framing;
      frame[still ? "backgroundSize" : "objectFit"] = mode;
      frame[still ? "backgroundPosition" : "objectPosition"] = `${x * 100}% ${y * 100}%`;
      const dx = 100 * (1 - zoom) * (x - .5);
      const dy = 100 * (1 - zoom) * (y - .5);
      frame.transform = `${effects.transform} translate(${dx}%, ${dy}%) scale(${zoom})`;
    } else frame.transform = effects.transform;
    try {
      if (wallpaperPreview?.layer !== layer) {
        cancelWallpaperPreview();
        const effect = new KeyframeEffect(layer, [frame, frame],
          { duration: 1, fill: "both", ...(still ? { pseudoElement: "::before" } : {}) });
        if (still && effect.pseudoElement !== "::before") return false;
        const animation = new Animation(effect, document.timeline);
        wallpaperPreview = { layer, animation };
        animation.currentTime = 0;
      } else wallpaperPreview.animation.effect.setKeyframes([frame, frame]);
      return true;
    } catch {
      cancelWallpaperPreview();
      return false;
    }
  }

  const cleanup = () => {
    const state = window[STATE_KEY];
    if (state?.installToken !== installToken) return false;
    clearTimeout(viewportSettle);
    clearTimeout(displaySettle);
    displayQuery?.removeEventListener?.("change", onDisplayScaleChange);
    window.removeEventListener?.("resize", onViewportResize);
    reflections.dispose();
    clearTitlebarGlass();
    clearVisualizationViews();
    previewStudioGlass(null);
    cancelWallpaperPreview();
    window[DISABLED_KEY] = true;
    const root = document.documentElement;
    clearStudioSceneFrame();
    discardStagedArt();
    for (const name of ROOT_ATTRS) root?.removeAttribute(name);
    for (const attribute of [...(root?.attributes || [])]) {
      if (attribute.name.startsWith("data-dream-")) root.removeAttribute(attribute.name);
    }
    for (const name of THEME_VARIABLES) root?.style.removeProperty(name);
    for (const property of [...(root?.style || [])]) {
      if (property.startsWith("--dream-") || property.startsWith("--ds-")) {
        root.style.removeProperty(property);
      }
    }
    removeParts();
    removePredicates();
    state?.rootObserver?.disconnect();
    state?.partObserver?.disconnect();
    if (bodyReadyHandler && typeof document.removeEventListener === "function") {
      document.removeEventListener("DOMContentLoaded", bodyReadyHandler);
    }
    if (state?.timer) clearInterval(state.timer);
    if (state?.scheduler?.timeout) clearTimeout(state.scheduler.timeout);
    if (analysisTimer) clearTimeout(analysisTimer);
    if (posterTimer) clearTimeout(posterTimer);
    posterTimer = null;
    if (state?.mediaHandler && state?.mediaQuery) {
      try { state.mediaQuery.removeEventListener("change", state.mediaHandler); } catch {}
    }
    if (state?.navigationHandler && state?.navigation) {
      try { state.navigation.removeEventListener("navigate", state.navigationHandler); } catch {}
    }
    if (styleSheet) {
      try {
        document.adoptedStyleSheets = [...document.adoptedStyleSheets]
          .filter((candidate) => candidate !== styleSheet);
      } catch {}
      styleRegistry.delete(styleSheet);
    }
    styleNode?.remove();
    if (document.getElementById(STYLE_ID) === styleNode) document.getElementById(STYLE_ID)?.remove();
    if (styleRegistry.size === 0) delete window[STYLE_REGISTRY_KEY];
    if (state?.artUrl) URL.revokeObjectURL(state.artUrl);
    if (state?.visibilityHandler) {
      document.removeEventListener?.("visibilitychange", state.visibilityHandler);
    }
    stopStream();
    mediaTransfer = null;
    stagedVideo = null;
    document.getElementById(MEDIA_ID)?.remove();
    delete window[STATE_KEY];
    return true;
  };

  const scheduler = { timeout: null, root: false, scope: false, parts: false, timelineLimit: 0 };
  const flushScheduledEnsure = () => {
    if (scheduler.timeout) clearTimeout(scheduler.timeout);
    scheduler.timeout = null;
    // Streaming can request a full transcript scan on every move. Keep
    // geometry and root preferences live, then process the latest DOM once.
    const sidebarWait = scheduler.parts && titlebarGlass ? titlebarGlass.sidebarQuietAt - now() : 0;
    const remaining = Math.max(Math.min(scheduler.timelineLimit, timelineQuietAt) - now(),
      sidebarWait > 0 && titlebarGlass.sidebar?.isConnected && titlebarGlass.headers.some(node => node.isConnected) ? sidebarWait : 0);
    if (remaining > 0) {
      scheduler.timeout = setTimeout(flushScheduledEnsure, Math.ceil(remaining));
      if (scheduler.root) {
        scheduler.root = false;
        ensure({ root: true });
      }
      return;
    }
    const pending = { root: scheduler.root, scope: scheduler.scope, parts: scheduler.parts };
    scheduler.root = false;
    scheduler.scope = false;
    scheduler.parts = false;
    scheduler.timelineLimit = 0;
    ensure(pending);
  };
  const scheduleEnsure = ({ root = false, scope = false, parts = false, timelineOnly = false } = {}, delay = 64) => {
    if (scope || parts) {
      if (!timelineOnly) scheduler.timelineLimit = 0;
      else if (!scheduler.parts && !scheduler.scope) scheduler.timelineLimit = now() + 1600;
    }
    scheduler.root ||= root;
    scheduler.scope ||= scope;
    scheduler.parts ||= parts;
    if (scheduler.timeout) return;
    scheduler.timeout = setTimeout(flushScheduledEnsure, delay);
  };
  // Streaming responses replace small fragments inside an already identified
  // message. Re-scanning every shell, route and :has() selector for each token
  // competes with the wallpaper decoder and the app's own rendering.
  const messageMutationSelector = [
    sentMessage, activity, answerText,
    ...SELECTOR_CONTRACT.selectors.map(({ selector }) => selector),
    ...CSS_PREDICATES.flatMap(({ branches }) => branches.map(({ selector }) => selector))
      .filter((selector) => selector !== "*"),
    `[${PART_ATTR}]`,
    'main, aside, nav[aria-label], textarea, webview, [contenteditable="true"], [role="textbox"]',
  ].join(", ");
  const universalPredicate = CSS_PREDICATES.some(({ selector, branches }) =>
    !(scopedFade && selector === ":has(*)") && branches.some(branch => branch.selector === "*"));
  const positionalPredicates = CSS_PREDICATES.some(({ branches }) =>
    branches.some(({ selector }) => /:(?:empty|first-child|last-child|only-child|nth-child|nth-last-child)\b/i.test(selector)));
  // Running tools update labels, spinners and disclosure buttons outside
  // assistant messages. Only accept their small, plain fragments. A detached
  // leaf may no longer match the ancestor-qualified selector that marked it.
  const activityLandmarks = [
    messageMutationSelector,
    ":not(:is(span, div, button, time, b, i, em, strong, small, svg, g, path, circle, rect, line, polyline))",
    "[data-transcript-key], [data-turn-transcript], [data-turn-activity-window], [data-history-section]",
    "[data-live-response-surface], [data-open], [data-markdown-text-style], [data-codex-escape-boundary]",
    "[data-app-shell-titlebar], [data-app-shell-main-content-top-fade], [data-slate-sidebar-content]",
    '[data-testid="theme-preview"], .writing-block-editor, [class*="ComposerLayoutFooter"], [class*="_footer_"]',
  ].join(", ");
  const siblingLandmarks = CSS_PREDICATES.flatMap(({ branches }) => branches)
    .filter(({ relation }) => relation === "adjacent" || relation === "sibling")
    .map(({ selector }) => ":scope > " + selector).join(", ");
  const inlineContentOnly = (record) => {
    if (record.type !== "childList" || !record.target?.closest ||
        !record.addedNodes || !record.removedNodes || positionalPredicates) return false;
    const reply = record.target.closest(`[${PART_ATTR}="message"]`) &&
      record.target.closest('[data-local-conversation-final-assistant], [data-message-author-role="assistant"]');
    // Never skip a change to the transcript's own rows or a route change.
    if (!reply && (!record.target.parentElement?.closest?.("[data-turn-transcript]") ||
        record.target.hasAttribute?.("data-turn-transcript"))) return false;
    const changes = [...record.addedNodes, ...record.removedNodes];
    const elements = changes.filter((node) => node.nodeType === 1);
    if (!elements.length) return true;
    // A wildcard :has(*) predicate changes only when an element boundary goes
    // from empty to nonempty or back. Keep those structural transitions.
    if (universalPredicate || record.target.hasAttribute?.("data-app-shell-main-content-top-fade")) {
      const current = record.target.children?.length;
      if (typeof current !== "number") return false;
      const added = [...record.addedNodes].filter((node) => node.nodeType === 1).length;
      const removed = [...record.removedNodes].filter((node) => node.nodeType === 1).length;
      if (current === 0 || current - added + removed === 0) return false;
    }
    try {
      // Inserting an ordinary sibling can split a joined reading surface
      // even if the fragment itself contains no landmarks.
      if (!reply && siblingLandmarks && record.target.querySelector(siblingLandmarks)) return false;
      const landmarks = reply ? messageMutationSelector : activityLandmarks;
      return elements.every((node) => !node.matches(landmarks) && !node.querySelector(landmarks));
    } catch {
      // A future selector the browser cannot evaluate must retain the old
      // conservative refresh rather than hiding a route or message change.
      return false;
    }
  };
  if (typeof MutationObserver === "function") {
    rootObserver = new MutationObserver(() => scheduleEnsure({ root: true }));
    // SPA route changes are observable as DOM mutations even when Chromium's
    // Navigation API emits no event. Keep verification scope and public parts
    // derived from the same post-mutation tree.
    const predicateClass = /main-surface|MainContentSurface|home-banners|_homeUtilityBar_|_ComposerHomeUtilityBar_|horizontal-scroll-fade-mask|group\/(?:project-selector|activity-header|user-message)|bg-user-message|^writing-block-editor$|^MarkdownRoot-/;
    partObserver = new MutationObserver((records) => {
      reflections.prune();
      breathing.reconcile(records);
      const changed = records.filter((record) => {
        if (record.type === "childList" && record.addedNodes?.length + record.removedNodes?.length === 1 &&
            (reflections.owns(record.addedNodes[0] ?? record.removedNodes[0]) ||
             breathing.owns(record.addedNodes[0] ?? record.removedNodes[0]))) return false;
        if (record.type !== "attributes") return !inlineContentOnly(record);
        if (record.attributeName === "data-ready" && record.target.id !== STUDIO_SCENE_ID) return;
        if (record.attributeName === "data-open" && !record.target.closest?.(transcript)) return false;
        const current = record.target.getAttribute(record.attributeName);
        if (record.oldValue === current) return false;
        if (record.attributeName !== "class") return true;
        const structuralClasses = (value) => String(value || "").split(/\s+/)
          .filter((token) => predicateClass.test(token)).sort().join(" ");
        return structuralClasses(record.oldValue) !== structuralClasses(current);
      });
      if (changed.length) scheduleEnsure({ scope: true, parts: true, timelineOnly: updateReadingRows(changed) }, 80);
    });
  }

  let mediaQuery = null;
  let mediaHandler = null;
  try {
    mediaQuery = window.matchMedia("(prefers-color-scheme: dark)");
    mediaHandler = () => scheduleEnsure({ root: true });
  } catch {}

  const navigationApi = window.navigation && typeof window.navigation.addEventListener === "function"
    ? window.navigation : null;
  const navigationHandler = navigationApi ? () => {
    metrics.navigationEvents += 1;
    scheduleEnsure({ scope: true, parts: true }, 180);
  } : null;

  window[STATE_KEY] = {
    ensure,
    cleanup,
    rootObserver,
    partObserver,
    timer: null,
    scheduler,
    mediaQuery,
    mediaHandler,
    navigation: navigationApi,
    navigationHandler,
    clearVisualizationViews,
    artUrl,
    posterArtUrl,
    installToken,
    styleMode,
    styleNode,
    styleSheet,
    styleRevision: STYLE_REVISION,
    analysis: artAnalysis,
    artMetadata: ART_METADATA,
    scope: null,
    selectorsSchema: SELECTOR_CONTRACT.schema,
    metrics,
    version: VERSION,
    themeId: THEME.id || "custom",
    ui: UI_MODE,
    revision: PAYLOAD_REVISION,
    config: {
      mediaType: videoConfig.mediaType,
      transport: videoConfig.transport,
      posterTime: videoConfig.posterTime,
      mediaMime: videoConfig.mediaMime,
      mediaSize: videoConfig.mediaSize,
      playbackRate: videoConfig.playbackRate,
      streamUrl: videoConfig.streamUrl,
      wallpaperReveal: videoConfig.wallpaperReveal,
    },
    mediaUrl,
    streamStats: null,
    beginMedia,
    appendMedia,
    commitMedia,
    setWallpaperReveal,
    isStudioSceneActive: sceneVisible,
    setStudioScenePacket,
    captureStudioWallpaper,
    prepareStudioArtwork,
    replaceStudioWallpaper,
    getStudioSceneStats() {
      return sceneWorker?.stats ? { ...sceneWorker.stats, worker: true, presented: sceneWorker.presented } : localScene.stats();
    },
    async setStudioSceneFrame(data) {
      if (!sceneVisible() || sceneWorker || localScene.stats() || data.length > 360_000 || !data.startsWith("data:image/jpeg;base64,")) return false;
      try {
        const frame = new window.Image();
        frame.src = data;
        await frame.decode();
        if (window[STATE_KEY]?.installToken !== installToken || window[DISABLED_KEY] || sceneWorker || localScene.stats()) return false;
        paintScene(frame, frame.naturalWidth, frame.naturalHeight);
        return true;
      } catch { return false; }
    },
    clearStudioSceneFrame,
    previewStudioWallpaper,
    previewStudioGlass,
    setStudioEffects(effects) {
      const frame = studioEffects(effects);
      if (!frame) return false;
      const style = document.documentElement.style;
      setStylePropertyIfChanged(style, "--ds-wallpaper-filter", frame.filter);
      setStylePropertyIfChanged(style, "--ds-motion-filter", frame.motionFilter);
      setStylePropertyIfChanged(style, "--ds-wallpaper-transform", frame.transform);
      return true;
    },
    setStudioGlass(value) {
      if (!value || typeof value.enabled !== "boolean" || typeof value.sidebar !== "boolean" ||
          (value.titlebar !== undefined && typeof value.titlebar !== "boolean") ||
          (value.topFade !== undefined && typeof value.topFade !== "boolean") ||
          !Number.isFinite(value.blur) || value.blur < 0 || value.blur > 24 ||
          !Number.isFinite(value.gloss) || value.gloss < 0 || value.gloss > 100) return false;
      const regions = readGlassAreas(value.regions);
      if (!regions) return false;
      // Resolve this only for painting. Keep the saved overrides sparse so
      // both reset actions restore 1 px and an explicit zero stays sharp.
      regions.composer = { blur: 1, ...regions.composer };
      const next = { enabled: value.enabled, sidebar: value.sidebar, blur: value.blur, gloss: value.gloss,
        titlebar: value.titlebar === true, topFade: value.topFade ?? true, regions };
      if (studioGlass && JSON.stringify(studioGlass) === JSON.stringify(next)) return true;
      const root = document.documentElement;
      const before = root.getAttribute("data-dream-studio-titlebar-glass");
      studioGlass = next;
      reflections.hide();
      paintStudioGlass(root);
      // Blur, highlight and opacity never move the join. Geometry is otherwise
      // maintained by the existing resize and application zoom observers.
      if (root.getAttribute("data-dream-studio-titlebar-glass") !== before) {
        if (titlebarGlass) titlebarGlass.paint();
        else syncTitlebarGlass();
      }
      return true;
    },
    setStudioPaletteMode(mode, color = null) {
      if (![0, 1, 2, 3].includes(mode) ||
          (color !== null && (typeof color !== "string" || !/^#[0-9a-f]{6}$/i.test(color)))) return false;
      const normalized = color?.toLowerCase() ?? null;
      if (studioPaletteMode !== mode || studioPaletteColor !== normalized) {
        const sameMode = studioPaletteMode === mode;
        studioPaletteMode = mode;
        studioPaletteColor = normalized;
        const root = document.documentElement;
        if (!sameMode) applyRootState(root);
        else if (mode !== 1) {
          // A swatch may change polarity, but never the framing, playback
          // or source. Material opacity follows the shell in CSS.
          const shell = resolvedShell();
          setAttribute(root, SHELL_ATTR, shell);
          applyTheme(root, shell);
        }
      }
      return true;
    },
    setWallpaperPresentation({ opacity, framing, transparency }, preview = false) {
      if (!Number.isFinite(opacity) || opacity < 0 || opacity > 1 ||
          (transparency !== null && (!Number.isFinite(transparency) || transparency < 0 || transparency > 100))) {
        return false;
      }
      if (!validFraming(framing)) return false;
      const alphaChanged = panelTransparency !== transparency;
      const frameChanged = JSON.stringify(wallpaperFraming) !== JSON.stringify(framing);
      const revealChanged = videoConfig.wallpaperReveal !== opacity;
      wallpaperFraming = framing;
      panelTransparency = transparency;
      videoConfig.wallpaperReveal = opacity;
      pauseSceneIfHidden();
      const root = document.documentElement;
      if (preview) {
        if (revealChanged) paintWallpaperReveal(root);
        if (alphaChanged) applyTheme(root, resolvedShell());
        if (frameChanged) applyArtMetadata(root);
      } else {
        window[STATE_KEY].config.wallpaperReveal = opacity;
        applyRootState(root);
      }
      return true;
    },
    setStudioPlayback({ paused, focused } = {}) {
      const nextPaused = paused === true;
      const nextFocused = focused === true;
      if (nextPaused === studioPaused && nextFocused === studioFocused) return;
      studioPaused = nextPaused;
      studioFocused = nextFocused;
      pauseSceneIfHidden();
      applyRootState(document.documentElement);
      syncMediaElement();
      syncStreamState();
    },
    stopStream,
    detectShellAppearance,
  };
  const firstEnsureStartedAt = now();
  const initialScope = ensure({ root: true, parts: true, scope: true }) ?? refreshScope();
  metrics.firstEnsureMs = Number((now() - firstEnsureStartedAt).toFixed(3));

  const observeAttributes = (node) => {
    if (!rootObserver || !node) return;
    rootObserver.observe(node, {
      attributes: true,
      attributeFilter: ["class", "data-theme", "data-appearance", "data-color-mode"],
    });
  };
  const observePartTree = (node) => {
    if (!partObserver || !node) return;
    partObserver.observe(node, {
      childList: true, subtree: true,
      attributes: true, attributeOldValue: true,
      attributeFilter: [
        "class", "role", "data-testid", "data-app-shell-main-surface",
        "data-app-shell-active-page", "data-codex-composer-root", "type", "partition",
        "data-mention-list-scroll-area", "data-app-shell-main-content-top-fade", "data-ready",
        "data-viewer-placement", "data-page-document-canvas", "data-writing-block-table-controls-container",
        "data-markdown-copy-content", "data-open",
        "data-turn-transcript", "data-turn-activity-window", "data-history-section", "data-live-response-surface",
        "data-transcript-key", "data-local-conversation-user-anchor", "data-user-message-bubble",
        "data-conversation-bubble", "data-message-author-role", "data-markdown-text-style",
      ],
    });
  };
  observeAttributes(document.documentElement);
  const observeBody = () => {
    observeAttributes(document.body);
    if (partObserver) refreshReadings();
    observePartTree(document.body);
  };
  if (document.body) observeBody();
  else if (typeof document.addEventListener === "function") {
    bodyReadyHandler = () => {
      if (!window[DISABLED_KEY]) {
        observeBody();
        scheduleEnsure({ scope: true, parts: true }, 0);
      }
    };
    document.addEventListener("DOMContentLoaded", bodyReadyHandler, { once: true });
  }
  const timer = setInterval(() => {
    metrics.safetyPasses += 1;
    ensure({ root: true });
  }, 30000);
  window[STATE_KEY].timer = timer;
  if (UI_MODE === "wallpaper-only") {
    watchDisplayScale();
    reflections.start();
    window.addEventListener?.("resize", onViewportResize, { passive: true });
  }
  const visibilityHandler = () => {
    reflections.sync();
    pauseSceneIfHidden();
    syncMediaElement();
    syncStreamState();
  };
  if (typeof document.addEventListener === "function") {
    document.addEventListener("visibilitychange", visibilityHandler);
    window[STATE_KEY].visibilityHandler = visibilityHandler;
  }
  if (mediaHandler && mediaQuery && typeof mediaQuery.addEventListener === "function") {
    mediaQuery.addEventListener("change", mediaHandler);
  }
  if (navigationHandler && navigationApi) {
    navigationApi.addEventListener("navigate", navigationHandler);
  }
  function acceptArtwork(analysis) {
    const state = window[STATE_KEY];
    if (!analysis || state?.installToken !== installToken || window[DISABLED_KEY]) return;
    artAnalysis = analysis;
    state.analysis = analysis;
    cacheArtwork(analysis);
    ensure({ root: true });
  }

  function cacheArtwork(analysis) {
    if (typeof THEME.artKey === "string") {
      analysisCache.set(THEME.artKey, analysis);
      while (analysisCache.size > 8) analysisCache.delete(analysisCache.keys().next().value);
    }
  }

  function sampleVideoArtwork(media) {
    if (artAnalysis || !media.isConnected || media.readyState < 2 ||
        window[STATE_KEY]?.installToken !== installToken || window[DISABLED_KEY]) return;
    try { acceptArtwork(inspectArt(media, media.videoWidth, media.videoHeight)); }
    catch { /* The native appearance remains available when a frame cannot be sampled. */ }
  }

  function analyzeCurrentArtwork() {
    const requested = artUrl;
    if (!artAnalysis && requested) {
      analyzeArt().then(value => { if (requested === artUrl) acceptArtwork(value); }).catch(() => {});
    }
    window[STATE_KEY].analysisTimer = analysisTimer;
  }

  // Windows opts in only for two validated wallpaper-only payloads with
  // identical runtime, selectors and CSS. Keep the shell, observers, chat
  // annotations and stylesheet. Rebuilding them scales with conversation size.
  function discardStagedArt() {
    if (!stagedArt) return;
    clearTimeout(stagedArt.expire);
    URL.revokeObjectURL(stagedArt.url);
    stagedArt = null;
  }

  // Reuse the exact blob checked by Image.decode(). Keep this separate
  // from the active wallpaper until the watcher has rechecked its source.
  async function prepareStudioArtwork(revision, data) {
    if (window[STATE_KEY]?.installToken !== installToken || window[DISABLED_KEY] ||
        !/^[a-f0-9]{20}$/.test(revision) || typeof data !== "string" ||
        !/^data:image\/(png|jpeg|gif|webp);base64,/.test(data)) return false;
    discardStagedArt();
    const stage = stagedArt = { revision, url: makeArtUrl(data), image: new Image() };
    let timer;
    try {
      stage.image.src = stage.url;
      const ready = await Promise.race([
        stage.image.decode().then(() => stage.image.naturalWidth > 0 && stage.image.naturalHeight > 0),
        new Promise(resolve => { timer = setTimeout(() => resolve(false), 2500); }),
      ]);
      if (ready && stagedArt === stage) {
        stage.expire = setTimeout(() => { if (stagedArt === stage) discardStagedArt(); }, 8000);
        return true;
      }
    } catch { /* Decode failures leave the current frame and colors intact. */ }
    finally { clearTimeout(timer); }
    if (stagedArt === stage) discardStagedArt();
    return false;
  }

  function replaceStudioWallpaper(expected, revision, theme) {
    const state = window[STATE_KEY];
    if (state?.installToken !== installToken || window[DISABLED_KEY] || state.revision !== expected ||
        UI_MODE !== "wallpaper-only" || theme?.ui !== UI_MODE || !theme.media || !validFraming(theme.wallpaperFraming) ||
        !["image", "video"].includes(theme.media.type) || videoConfig.streamUrl || videoConfig.transport !== "video" ||
        mediaTransfer || !document.body || !/^[a-f0-9]{20}$/.test(revision)) return false;
    const config = describeMedia(theme.media);
    if (config.streamUrl || config.transport !== "video") return false;
    const isVideo = config.mediaType === "video";
    const prepared = !isVideo && stagedArt?.revision === revision && stagedArt.expire ? stagedArt : null;
    const staged = isVideo ? window.__CODEX_SKIN_STUDIO_VIDEO__?.take?.(revision) : null;
    if (isVideo ? !staged : !prepared) return false;
    const nextArt = prepared?.url ?? null;
    if (prepared) {
      clearTimeout(prepared.expire);
      stagedArt = null;
    }
    const oldArt = artUrl;
    if (analysisTimer) clearTimeout(analysisTimer);
    analysisTimer = null;
    cancelWallpaperPreview();
    clearStudioSceneFrame();
    stopStream();
    document.getElementById(MEDIA_ID)?.remove();
    mediaWatch.time = null;
    mediaWatch.at = 0;
    stagedVideo = staged;
    mediaUrl = staged?.url ?? null;
    artUrl = nextArt;
    THEME = theme;
    ART = theme.art ?? {};
    ART_METADATA = theme.artMetadata ?? null;
    wallpaperFraming = theme.wallpaperFraming;
    panelTransparency = theme.userTransparency;
    artAnalysis = analysisCache.get(theme.artKey) ?? null;
    if (artAnalysis && !Array.isArray(artAnalysis.swatches)) artAnalysis = null;
    if (artAnalysis) metrics.analysisCacheHits++;
    else {
      // Sample before writing root styles. Installing a default palette
      // first would repaint the entire conversation twice on each switch.
      const source = prepared?.image ?? staged?.element;
      const start = now();
      try {
        metrics.analysisRuns++;
        artAnalysis = inspectArt(source, source.naturalWidth || source.videoWidth, source.naturalHeight || source.videoHeight);
        cacheArtwork(artAnalysis);
      } catch { /* The normal async decoder can retry missing video frames. */ }
      metrics.analysisMs = Number((now() - start).toFixed(3));
    }
    Object.assign(videoConfig, config);
    Object.assign(state.config, config);
    Object.assign(state, { artUrl, mediaUrl, artMetadata: ART_METADATA, analysis: artAnalysis,
      themeId: theme.id || "custom" });
    try { ensure({ root: true }); }
    finally { if (oldArt) URL.revokeObjectURL(oldArt); }
    // A failed paint must never acknowledge the new revision. The next
    // delivery then uses the complete installer, including video staging.
    state.revision = revision;
    analyzeCurrentArtwork();
    return true;
  }

  analyzeCurrentArtwork();
  return {
    installed: true,
    version: VERSION,
    themeId: THEME.id || "custom",
    ui: UI_MODE,
    revision: PAYLOAD_REVISION,
    shell: resolvedShell(),
    scope: initialScope,
    styleMode,
    analysis: artAnalysis,
  };
})(__DREAM_SKIN_CSS_JSON__, __DREAM_SKIN_ART_JSON__, __DREAM_SKIN_THEME_JSON__)
