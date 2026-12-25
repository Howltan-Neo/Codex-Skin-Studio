import assert from "node:assert/strict";
import { applyToSession, removeFromSession, setWallpaperPresentationOnSession } from "../scripts/injector.mjs";

// Chromium has no Electron <webview>. Keep both document boundaries real,
// and supply only the executeJavaScript bridge and the guest's location.
export async function checkVisualizationPaper(session, blue, alternate) {
  const { evaluate } = session;
  await evaluate(`(() => {
    document.body.innerHTML = '<div data-markdown-text-style="assistant-message"><div class="VisualizationBlock-test"></div></div>';
    const block = document.querySelector(".VisualizationBlock-test");
    const view = document.createElement("webview");
    const host = "codex-inline-visualization-123abc.web-sandbox.oaiusercontent.com";
    view.setAttribute("src", "codex-sandbox://" + host + "/");
    view.setAttribute("partition", "codex-mcp-app-sandbox:visualization-test");
    view.style.cssText = "display:block; margin:-5px; width:calc(100% + 10px); height:270px";
    const guest = document.createElement("iframe");
    document.body.append(guest);
    const outer = guest.contentDocument;
    outer.documentElement.style.backgroundColor = "#0d2e40";
    outer.body.innerHTML = '<iframe id="root"></iframe>';
    const inner = outer.querySelector("#root").contentDocument;
    inner.documentElement.style.cssText = "color-scheme:dark; --viz-card:#0d2e40; background:var(--viz-card)";
    inner.body.innerHTML = '<main><button aria-pressed="true">A</button><table><thead><tr><th>Input</th></tr></thead><tbody><tr><td>0</td></tr><tr class="selected"><td>1</td></tr></tbody></table></main>';
    const button = inner.querySelector("button");
    // The Plot host and its legend can be mounted before the first skin update.
    const plot = inner.createElement("div");
    plot.style.cssText = "background:var(--plot-surface);color:var(--plot-text)";
    plot.innerHTML = '<span style="color:var(--plot-secondary)">Axis</span><i style="color:var(--plot-series-1)">Line</i><div style="background:var(--popover);color:var(--popover-foreground)">Details</div>';
    inner.body.append(plot);
    inner.documentElement.style.cssText += ";--plot-text:white;--plot-secondary:#ddd;--plot-surface:white;--popover:black;--popover-foreground:#111;--plot-series-1:#0085ff";
    let otherCalls = 0;
    view.executeJavaScript = async source => {
      Function("document", "location", source)(outer, { protocol: "codex-sandbox:", hostname: host });
    };
    const other = view.cloneNode();
    other.setAttribute("src", "codex-sandbox://" + host + ".example.org/");
    other.executeJavaScript = async () => { otherCalls++; };
    block.append(other);
    window.paper = { block, view, outer, inner, read() {
      const selected = inner.querySelector(".selected td");
      const style = node => node.ownerDocument.defaultView.getComputedStyle(node);
      return [style(outer.documentElement).backgroundColor, style(inner.documentElement).backgroundColor,
        style(selected).backgroundColor, style(inner.querySelector("th")).backgroundColor,
        style(block).overflow, parseFloat(style(block).borderRadius) > 0,
        button.isConnected && button.ariaPressed, otherCalls, outer.adoptedStyleSheets.length, inner.adoptedStyleSheets.length,
        style(plot).backgroundColor, style(plot).color, style(plot.firstElementChild).color,
        style(plot.lastElementChild).backgroundColor, style(plot.lastElementChild).color, style(plot.querySelector("i")).color];
    }};
  })()`);
  await applyToSession(session, blue);
  await evaluate("paper.block.append(paper.view)");
  for (let i = 0; i < 50 && !await evaluate("paper.inner.adoptedStyleSheets.length"); i++) {
    await new Promise(resolve => setTimeout(resolve, 20));
  }
  const check = async () => assert.deepEqual(await evaluate("paper.read()"),
    ["rgb(255, 255, 255)", "rgb(255, 255, 255)", "rgb(231, 240, 255)", "rgb(237, 242, 248)",
      "clip", true, "true", 0, 1, 1, "rgb(255, 255, 255)", "rgb(23, 37, 59)", "rgb(82, 100, 122)",
      "rgb(244, 247, 251)", "rgb(23, 37, 59)", "rgb(0, 133, 255)"]);
  await check();
  await setWallpaperPresentationOnSession(session, blue, { reveal: 0 });
  await check();
  await evaluate('paper.inner.documentElement.style.setProperty("--viz-card","#f3e3e4")');
  await evaluate('paper.inner.documentElement.style.setProperty("--plot-surface","#111")');
  await applyToSession(session, alternate);
  await check();
  await evaluate('paper.view.dispatchEvent(new Event("dom-ready"))');
  await check();
  await evaluate(`new Promise(resolve => {
    const iframe = paper.outer.querySelector("#root");
    iframe.onload = () => resolve(true);
    iframe.srcdoc = "<main>Replacement</main>";
  })`);
  const newFrame = "paper.outer.querySelector('#root').contentDocument";
  assert.equal(await evaluate(newFrame + ".adoptedStyleSheets.length"), 1);
  await removeFromSession(session);
  assert.deepEqual(await evaluate(`[paper.outer.adoptedStyleSheets.length, ${newFrame}.adoptedStyleSheets.length,
    paper.outer.defaultView.getComputedStyle(paper.outer.documentElement).backgroundColor]`),
  [0, 0, "rgb(13, 46, 64)"]);
}
