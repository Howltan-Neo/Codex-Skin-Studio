<h1 align="center"><img src="docs/showcase/studio-banner.svg" width="100%" alt="Codex Skin Studio · Wallpaper Engine × Codex"></h1>

<p align="center"><strong>Bring Wallpaper Engine into Codex.</strong></p>

<p align="center">
  <a href="docs/install-windows.md"><picture><source media="(max-width: 359px)" srcset="https://img.shields.io/badge/Win-x64-2862A7?style=flat-square"><source media="(max-width: 480px)" srcset="https://img.shields.io/badge/Win_10%2F11-x64-2862A7?style=flat-square"><img alt="Windows 10 / 11 x64" src="https://img.shields.io/badge/Windows_10_%2F_11-x64-2862A7?style=flat-square"></picture></a>&nbsp;<a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/latest"><picture><source media="(max-width: 480px)" srcset="https://img.shields.io/github/v/release/Howltan-Neo/Codex-Skin-Studio?style=flat-square&amp;color=7153A3&amp;label="><img alt="GitHub Release" src="https://img.shields.io/github/v/release/Howltan-Neo/Codex-Skin-Studio?style=flat-square&amp;color=7153A3"></picture></a>
  <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/releases"><img src="https://img.shields.io/github/downloads/Howltan-Neo/Codex-Skin-Studio/total?style=flat-square&amp;label=Downloads&amp;color=21675C" alt="Total release asset downloads"></a>&nbsp;<a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/stargazers"><picture><source media="(max-width: 480px)" srcset="https://img.shields.io/github/stars/Howltan-Neo/Codex-Skin-Studio?style=flat-square&amp;label=Stars&amp;color=965E12"><img alt="GitHub Stars" src="https://img.shields.io/github/stars/Howltan-Neo/Codex-Skin-Studio?style=flat-square&amp;logo=github&amp;label=Stars&amp;color=965E12"></picture></a>
</p>

<a id="downloads"></a>

<p align="center"><a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.5.0/CodexSkinStudio-Setup-v2.5.0.exe"><strong>↓ Download for Windows · v2.5.0 EXE</strong></a><br>
  <sub>Requires Microsoft Store Codex · Chinese UI · <a href="LICENSE">MIT</a></sub></p>

<p align="center"><a href="#install">Setup</a> · <a href="#install-with-an-agent">Agent setup</a> · <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.5.0/SHA256SUMS.txt">SHA-256</a> · <a href="README.md">中文</a></p>

<p align="center"><a href="docs/showcase/codex-ocean.png"><img src="docs/showcase/codex-ocean.png" alt="A new Codex chat with a blue ocean wallpaper, the horizon below the heading and a navy glass composer over the water"></a></p>

<p align="center"><sub>Codex new chat · <a href="https://steamcommunity.com/sharedfiles/filedetails/?id=3303639991">Blue sea</a> by Meow.<br><a href="docs/showcase/codex-framed.png">Light mode</a> · <a href="docs/showcase/codex-preset.png">Bundled theme</a> · <a href="docs/showcase/codex-menu-live.png">Appearance menu</a></sub></p>

Studio reads your downloaded Wallpaper Engine projects directly. Import playlists, play compatible videos and render supported scenes without exporting each wallpaper. Reframe the scene around the sidebar and composer. Studio remembers the colors, framing and glass settings for each wallpaper.

<p align="center"><a href="#workspace-230">Scenes</a> · <a href="#looks">Looks</a> · <a href="#wallpaper-engine">Import</a> · <a href="#playback">Playlists</a> · <a href="#glass">Glass</a><br>
  <a href="#install">Start</a> · <a href="docs/showcase/README.en.md">Gallery</a> · <a href="docs/releases/v2.5.0-en.md">Updates</a> · <a href="#build-from-source">Build</a> · <a href="#support">Support</a></p>

**New in 2.5.0** · You can now add **Codex - 带壁纸启动** to your desktop. The desktop and Start menu shortcuts now focus an existing skinned window by default. The message box and timer now use your theme accent for their animated borders. [Release notes](docs/releases/v2.5.0-en.md)

<a id="workspace-230"></a>

## Set the pace for live wallpapers

Open **Appearance → Wallpaper workspace** in Codex. Under **Playback**, pick a performance mode and choose which widgets to show. You can keep the clock in sync with your computer, turn off audio animation and continue the same playlist.

<div align="center">

| Clock and audio | Glass by region | Find the current wallpaper |
| :---: | :---: | :---: |
| [![Smart rendering with time, date and audio response enabled](docs/showcase/workspace-controls-230.png)](docs/showcase/workspace-controls-230.png) | [![Sidebar using the default blur, highlights and transparency](docs/showcase/workspace-regions-230.png)](docs/showcase/workspace-regions-230.png) | [![Locate button at bottom right with the current wallpaper framed in the middle](docs/showcase/workspace-locate-230.png)](docs/showcase/workspace-locate-230.png) |

</div>

These Windows workspace views use sample data. Available widgets depend on the scene. [Compare modes and controls](docs/showcase/README.en.md#workspace-230)

Click the pin at the bottom right of the Studio library to scroll to the active wallpaper without restarting playback. [See the locator and release summary](docs/showcase/README.en.md#studio-details-234)

**Return to the conversation from a notification.** Since 2.3.4, Studio checks the source as Windows creates a new window to reduce flashes. A second window may still appear briefly if system records arrive late. [How handoff works](docs/releases/v2.3.4-en.md#notifications)

Switch Studio to light, dark or system appearance and the title, window controls and library text change together. [Compare the two themes](docs/showcase/README.en.md#studio-theme-233)

<a id="looks"></a>

## A color, crop and glass settings for each wallpaper

Click a swatch under the Studio preview to set the wallpaper’s theme color. Apply your framing in 画面 (Picture), then select the composer in 外观 (Appearance) and adjust its blur, highlights and transparency. When you edit a second wallpaper in the preview, its colors take effect when you apply it. Your current chat stays as it is.

<div align="center">

| Sunset Valley · 127% zoom | Mount Fuji · 112% zoom |
| :---: | :---: |
| <a href="docs/showcase/look-sunset.png"><img width="292" src="docs/showcase/look-sunset.png" alt="Sunset Valley with a blue swatch, 19 px composer blur, 36% highlights and 28% transparency"></a> | <a href="docs/showcase/look-fuji.png"><img width="292" src="docs/showcase/look-fuji.png" alt="Mount Fuji with a violet swatch, 6 px composer blur, 18% highlights and 46% transparency"></a> |

</div>

Switch back by hand or let the playlist rotate. Studio restores each look. To return to automatic colors, click the checked swatch again or choose 恢复自动 (Restore auto) next to the wallpaper color in Codex’s Appearance panel. You can also select a wallpaper swatch or enter a six-digit hexadecimal color there.

Use the eyedropper in the Studio preview or the Codex wallpaper workspace to pick an accent from the current wallpaper.

<p align="center"><a href="docs/showcase/codex-swatches.png"><img src="docs/showcase/codex-swatches.png" alt="Wallpaper workspace component showing color swatches and custom input with sample data"></a></p>

<p align="center"><sub>The workspace component above uses sample data.</sub></p>

<a id="wallpaper-engine"></a>
<a id="studio-gallery"></a>

## 🖼️ Bring your Wallpaper Engine collection into Codex

Download wallpapers in Wallpaper Engine, then open **WE 壁纸** (WE wallpapers) in Studio. Studio looks for downloaded projects in local Steam libraries and Wallpaper Engine project folders. Press **F5** to rescan after a download. Keep the original files in place because some videos and live scenes still use them.

### Preview a wallpaper before switching

**Click to preview, double-click to apply.** The first tile has a selection outline. The black-and-white video in row four still has the active badge. Preview the sunset in motion without switching your current wallpaper.

<p align="center"><a href="docs/showcase/studio-light.png"><img src="docs/showcase/studio-light.png" alt="Light Studio gallery with a sunset selected, the active video in row four and hearts on favorites"></a></p>

Search with **Ctrl + F**, resize cards with **Ctrl + scroll**, or switch to [list view](docs/showcase/list.png) for long titles. Studio plays compatible video files directly and renders supported scenes locally without a screen recording. Some projects only offer an embedded video or preview image. [Check compatibility](#media-support)

### Frame a desktop wallpaper for a chat window

A landscape composed for the whole desktop can disappear behind the sidebar or composer in a narrow window. Press **F11** to inspect the full scene and use the same corner button to return. In this example, the river in *Sunset Valley 4K* follows the left grid line and runs alongside the composer in Codex.

<div align="center">

| Studio · Full scene | Codex · Framed at 119% |
| :---: | :---: |
| [![Wide valley scene, with the clock at left and the cottage at right](docs/showcase/full-preview.png)](docs/showcase/full-preview.png) | [![The same sunset in Codex, with the river curving alongside the composer](docs/showcase/codex-framed.png)](docs/showcase/codex-framed.png) |

</div>

Open **画面 → 放大取景** (Image → Frame). Pan the image or drag the white box in the navigator. Use the wheel to zoom. Hold Compare to see the original, double-click to reset, press Ctrl + Enter to apply, or Esc to cancel. Choose Fit and reset zoom to see the entire image. Choose Fill to cover the window. Studio keeps framing drafts while you browse.

<details>
<summary>See the framing controls and crop at 119% zoom in Studio</summary>

<p align="center"><a href="docs/showcase/framing-sunset.png"><img src="docs/showcase/framing-sunset.png" alt="The river moves toward the left grid line and the small navigator shows the selected crop"></a></p>

</details>

<p align="center"><a href="docs/showcase/README.en.md#frame">Compare the original, crop and result</a> · <a href="docs/showcase/framing.png">Frame the moon using the rule-of-thirds grid</a></p>

<a id="playback"></a>

### Import a Wallpaper Engine playlist and choose the order

Below the gallery, choose **管理列表 → 导入 Wallpaper Engine 列表** (Manage lists → Import a Wallpaper Engine playlist). Studio matches entries to projects it can find on this PC. Review the order and click **保存列表** (Save list). You can now edit the list and set its interval in Studio without changing the original. You can also create a new list or rotate your favorites.

<div align="center">

| Playlist editor · Order added | Favorites · Press F to add or remove |
| :---: | :---: |
| [![Dark playlist editor with six numbered tiles and controls to save or cancel](docs/showcase/playlist.png)](docs/showcase/playlist.png) | [![Studio Favorites with a moon and flowers in the preview and rotation controls below](docs/showcase/favorites.png)](docs/showcase/favorites.png) |

</div>

Since **2.0.2**, Next and timed rotation use the sort order of the active playlist in sequential mode. Choose newest first to play recent additions first. Choose Original order to return to your saved sequence. Search and filters only affect what you see. Shuffle remains random.

Studio can prepare the next wallpaper in advance without changing playback order. The first scene still needs time to load. If a switch takes a moment, look for the loading indicator in Studio or the Codex wallpaper workspace.

<a id="glass"></a>

## 🎛️ Adjust glass inside Codex

Open the wallpaper workspace with the picture button in the conversation toolbar. Use Playback to adjust brightness, framing and rotation. Switch to Appearance to make changes as you read. The Appearance menu also opens these controls. You can adjust the same settings in [Studio’s Appearance panel](docs/showcase/appearance.png).

<div align="center">

| Light · Playback and filters | Dark · Glass by region |
| :---: | :---: |
| [![Playback, playlists, frame rate and filter controls](docs/showcase/codex-workspace.png)](docs/showcase/codex-workspace.png) | [![The composer selected in the glass editor](docs/showcase/codex-glass.png)](docs/showcase/codex-glass.png) |

</div>

Choose the **menu bar, sidebar, title bar, composer, your messages or assistant replies**. The same switch and sliders control blur, highlights and transparency in each region. Reset a single value or return the region to its defaults.

### Pick a wallpaper without leaving the conversation

<div align="center">

| Library · Newest first | Favorites · Original order |
| :---: | :---: |
| [![Nine local landscapes with the first marked as active, sorted by most recently added](docs/showcase/codex-library.png)](docs/showcase/codex-library.png) | [![Six saved wallpapers and a switch to start favorites rotation in the dark workspace](docs/showcase/codex-favorites.png)](docs/showcase/codex-favorites.png) |

</div>

<p align="center"><a href="docs/showcase/README.en.md#workspace">Compare list and stack views</a> · <a href="docs/showcase/README.en.md#regions">Adjust the background of replies</a></p>

| Goal | Try this |
| --- | --- |
| Read a reply over a bright sky | Select assistant replies and reduce transparency there. Let the sky show through the sidebar. |
| Use landscapes by day and darker art at night | Make two playlists and switch at the bottom of the gallery. Studio follows the system or uses a fixed light or dark theme. Codex can take its colors from the wallpaper. |
| Minimize distractions | Pause or use focus mode. Hide the manager and control playback from the tray. Check Studio's CPU and memory in the title bar. |

<p align="center"><a href="docs/showcase/README.en.md#tables">See how tables fit into reply glass</a></p>

<a id="install"></a>

## ⚡ Install or update

**Updating Studio** · On installed versions 1.9.5 through 2.4.9, click the Studio version, check for updates and choose the update action. For older versions, run the current installer in the existing folder.

1. Download [CodexSkinStudio-Setup-v2.5.0.exe](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.5.0/CodexSkinStudio-Setup-v2.5.0.exe), check it against [SHA256SUMS.txt](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.5.0/SHA256SUMS.txt) and choose the destination.
2. Open **Codex Skin Studio** from the desktop and start Codex. If ordinary Codex is running, finish active tasks and save drafts before choosing Restart and apply. Leave [return to the current conversation](docs/showcase/restart.png) on and the link field blank to reopen a matching local conversation. Running tasks must be restarted separately.
3. In **WE 壁纸**, select a downloaded project and click **应用到 Codex** (Apply to Codex). If you don’t use Wallpaper Engine, choose **添加壁纸** (Add wallpaper) for local media, or open **DreamSkin主题** (Themes), select **Gothic Void Crusade** and click **应用主题** (Apply theme). Restore the official appearance from More settings or the tray.

**Opening Codex next time** · Search the Start menu for **Codex - 带壁纸启动**. The optional desktop shortcut uses the same launcher. By default it brings an existing skinned window to the front. The original Codex icon may still open a regular window.

After a one-click update, open Studio to create the desktop shortcut or skip it. You can add it later under **更多设置 → Codex 启动方式** (More settings → Codex launch options). [See the prompt](docs/showcase/README.en.md#launch-250)

<a id="install-with-an-agent"></a>

<details>
<summary><strong>Install with an agent</strong> · Copy this prompt</summary>

```text
Install Codex Skin Studio on my Windows PC from https://github.com/Howltan-Neo/Codex-Skin-Studio.
Check for Windows 10/11 x64 and the Microsoft Store version of Codex.
Prefer Setup.exe and SHA256SUMS.txt from this repository's latest public stable release.
Match the installer's SHA-256 using Get-FileHash before running it. Stop on a mismatch.
Report missing prerequisites, assets or a checksum mismatch before proceeding.
Run Setup for my Windows account and let me choose the installation folder.
Launch the desktop shortcut, then report the version, path and result. Keep my active work open.
```

</details>

<details>
<summary>See the 2.0 release notes</summary>

[What’s new in 2.0](docs/releases/v2.0.0-en.md) · [2.0.1 glass fix](docs/releases/v2.0.1-en.md) · [2.0.2 rotation, restart and flicker fixes](docs/releases/v2.0.2-en.md) · [2.0.3 wallpaper settings and tables](docs/releases/v2.0.3-en.md) · [2.0.4 window recovery and readability](docs/releases/v2.0.4-en.md)

</details>

<a id="media-support"></a>

### Compatibility and resource use

- **Wallpaper Engine** · Supported live scenes require Chrome or Edge, the original project and assets from the Wallpaper Engine installation. General SceneScript execution and scene audio are disabled. Some effects may differ from the desktop. Web and slideshow projects use available previews or still images. The wallpapers shown belong to their creators and are not bundled. [Media and scene compatibility](docs/skin-studio/windows-preview.md)
- **Local files** · PNG, JPEG, WebP, GIF and compatible MP4 and WebM files work without Steam.
- Hiding Studio releases previews. Active wallpaper playback and rotation follow your settings. Memory combines the working sets of the manager, connected wallpaper service and scene processes. Shared pages may be counted more than once. The official Codex client is excluded.
- Studio and the official Codex app update separately. The Studio installer is unsigned. Verify downloads with the checksums for the same release.

<a id="build-from-source"></a>

## 🛠️ Build from source

On Windows x64, install Git, Node.js 22, the .NET 8 SDK and Inno Setup 6.7.1. Run these commands in PowerShell, stopping if a step fails. The first build needs network access.

```powershell
git clone https://github.com/Howltan-Neo/Codex-Skin-Studio.git
cd Codex-Skin-Studio
node tools/build-theme-manager.mjs
powershell -NoProfile -ExecutionPolicy RemoteSigned -File windows/app/build-manager.ps1
powershell -NoProfile -ExecutionPolicy RemoteSigned -File windows/installer/build-release.ps1
```

Find the per-user installer under `release/CodexSkinStudio-Setup-v<version>.exe`. The self-contained manager and its SHA-256 file are under `windows/dist/`. The build checks the scene engine, runs Windows regression tests and performs a packaged self-test. An existing WebWallGL 3.1.1 file may be supplied with `-StudioSceneEngine` and is still verified by hash. Managed sessions use a loopback connection. [Build details](docs/skin-studio/windows-preview.md) · [Report an issue](https://github.com/Howltan-Neo/Codex-Skin-Studio/issues)

<a id="support"></a>
<h2 align="center">☕ Support</h2>

<p align="center">Enjoy using Studio? You can buy the author a coffee. Open either QR code at full size.</p>

<div align="center">
<table>
  <tr>
    <td align="center" width="196"><strong>WeChat Pay</strong><br><a href="docs/showcase/support-wechat.png"><img src="docs/showcase/support-wechat.png" width="160" alt="WeChat Pay support QR code"></a></td>
    <td align="center" width="196"><strong>Alipay</strong><br><a href="docs/showcase/support-alipay.png"><img src="docs/showcase/support-alipay.png" width="160" alt="Alipay support QR code"></a></td>
  </tr>
</table>
</div>

<a id="license-and-credits"></a>
<h2 align="center">📜 License and credits</h2>

Codex Skin Studio is actively maintained under the [MIT license](LICENSE). The renderer is based on [Codex Dynamic Skin](https://github.com/CCDawn/Codex-Dynamic-Skin). Library discovery is adapted from [DSH Wallpaper Engine](https://github.com/elysia395/dsh-wallpaper-engine). Studio uses native controls with component references from [21st.dev Base UI](https://dev.21st.dev/%40mui/library/base-ui). [Scene licenses](windows/studio-scene/licenses) · [Catalog license](windows/studio-catalog/vendor/LICENSE) · [Credits in Chinese](README.md#许可与致谢)

<a id="activity"></a>
<h2 align="center">📊 Project activity</h2>

<p align="center"><a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/releases"><img src="https://img.shields.io/github/downloads/Howltan-Neo/Codex-Skin-Studio/total?style=flat-square&amp;label=Downloads&amp;color=21675C" alt="Total release asset downloads"></a> &nbsp; <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.5.0/CodexSkinStudio-Setup-v2.5.0.exe"><img alt="Windows installer downloads for v2.5.0" src="https://img.shields.io/github/downloads/Howltan-Neo/Codex-Skin-Studio/v2.5.0/CodexSkinStudio-Setup-v2.5.0.exe?displayAssetName=false&amp;style=flat-square&amp;label=v2.5.0%20EXE&amp;color=21675C"></a> &nbsp; <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/stargazers"><img alt="GitHub Stars" src="https://img.shields.io/github/stars/Howltan-Neo/Codex-Skin-Studio?style=flat-square&amp;logo=github&amp;label=Stars&amp;color=965E12"></a></p>

<p align="center"><sub>Downloads include all release assets, checksum files and repeat downloads. EXE counts only the current installer. Stars count people who starred this repository.</sub></p>

<p align="center"><a href="https://www.star-history.com/#Howltan-Neo/Codex-Skin-Studio&amp;Date">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://api.star-history.com/svg?repos=Howltan-Neo/Codex-Skin-Studio&amp;type=Date&amp;theme=dark">
    <img alt="GitHub Star history" src="https://api.star-history.com/svg?repos=Howltan-Neo/Codex-Skin-Studio&amp;type=Date" width="760">
  </picture>
</a></p>

<p align="center"><a href="https://star-history.com/#Howltan-Neo/Codex-Skin-Studio&amp;Date">Star history</a> · <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/releases">All releases</a> · <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/tag/v2.5.0">Current release</a></p>

<a id="contributors"></a>
<h2 align="center">👥 Contributors</h2>

<div align="center">
<table>
  <tr>
    <td align="center" width="196"><a href="https://github.com/Howltan-Neo"><img src="https://avatars.githubusercontent.com/u/253051630?s=144&amp;v=4" width="64" alt="Howltan-Neo"><br><strong>Howltan-Neo</strong></a><br><sub>Author &amp; maintainer</sub></td>
    <td align="center" width="196"><a href="https://github.com/codex"><img src="https://avatars.githubusercontent.com/u/267193182?s=144&amp;v=4" width="64" alt="Codex"><br><strong>Codex</strong></a><br><sub>Development &amp; testing</sub></td>
  </tr>
</table>
</div>

<p align="center">Codex helped write the Windows setup guide, organize the gallery and verify the release workflow.</p>

<p align="center"><a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/graphs/contributors">Contribution history</a> · <a href=".github/CONTRIBUTING.en.md">Contribute</a> · <a href="#downloads">Back to downloads</a></p>
