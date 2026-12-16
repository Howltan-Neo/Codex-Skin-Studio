# Notices

Codex Dream Skin Studio is an **unofficial** customization project and is **not affiliated with, endorsed by, or sponsored by OpenAI**.

## Software license

The MIT License in the repository root (`LICENSE.txt` in the installation folder) applies to the **software source code** in this repository (scripts, CSS, injectors, and documentation).

It does **not** grant rights to:

- OpenAI or Codex trademarks, product names, logos, or trade dress
- Official Codex / ChatGPT application binaries or `app.asar`
- Any user-supplied images or third-party artwork you drop into a theme
- Character likenesses, franchise art, or celebrity imagery

## Gothic Void Crusade

`presets/preset-gothic-void-crusade/background.jpg` was created and contributed
by [seansong-ideogram](https://github.com/seansong-ideogram) through pull request
[#134](https://github.com/Fei-Away/Codex-Dream-Skin/pull/134) for inclusion in
this MIT-licensed project. It is the redistributable default artwork included in
the public Windows installer. Its name and artwork do not imply
OpenAI/Codex affiliation or endorsement.

## Excluded reference material

Private portrait presets and historic user screenshots are excluded from this independent distribution.

## Runtime

- The Windows Setup.exe redistributes only `node.exe` and `LICENSE` from the
  pinned official Node.js v22.23.1 win-x64 archive after verifying its published
  SHA-256. Node.js is distributed under its own license; that license is kept
  beside the bundled executable in `runtime/node/LICENSE`.

## Inno Setup Simplified Chinese messages

The Windows installer is compiled with Inno Setup. Its Simplified Chinese
messages file is vendored unchanged from the official Inno Setup source tag
`is-6_7_1` at
`windows/installer/languages/ChineseSimplified.isl`, maintained by Zhenghan
Yang and distributed under the Inno Setup License. The full license is retained
at `windows/installer/languages/Inno-Setup-License.txt`.

## Security model

Themes are applied through Chromium DevTools Protocol on **loopback only**. While a themed session is running, treat the local debugging port as sensitive: do not run untrusted local software that could attach to it. Use the Restore launcher to tear down the themed session and debugging port.
