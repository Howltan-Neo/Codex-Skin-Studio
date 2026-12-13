<h1 align="center"><img src="docs/showcase/studio-banner.svg" width="100%" alt="Codex Skin Studio · Wallpaper Engine × Codex"></h1>
<p align="center"><strong>Bring wallpapers into Codex. Browse, frame and rotate them on Windows, or switch backgrounds and themes from the Mac menu bar.</strong></p>
<p align="center">
  <a href="docs/install-windows.md"><img alt="Windows 10 / 11 x64" src="https://img.shields.io/badge/Windows_10_%2F_11-x64-2862A7?style=flat-square"></a>
  <a href="macos/README.md#english"><img alt="macOS 13+ · Apple Silicon and Intel" src="https://img.shields.io/badge/macOS_13%2B-Apple_Silicon_%2F_Intel-495768?style=flat-square"></a>
  <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/latest"><img alt="GitHub Release" src="https://img.shields.io/github/v/release/Howltan-Neo/Codex-Skin-Studio?style=flat-square&amp;color=7153A3"></a>
  <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/stargazers"><img alt="GitHub Stars" src="https://img.shields.io/github/stars/Howltan-Neo/Codex-Skin-Studio?style=flat-square&amp;logo=github&amp;label=Stars&amp;color=965E12"></a>
</p>

<a id="downloads"></a>

| Windows 10 / 11 · x64 | macOS 13+ · Apple Silicon / Intel |
| :---: | :---: |
| [**⬇ Download for Windows · EXE**](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.2/CodexSkinStudio-Setup-v2.0.2.exe) | [**⬇ Download for Mac · DMG**](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.2/CodexDreamSkin-v2.0.2.dmg) |
| <sub>CodexSkinStudio-Setup-v2.0.2.exe</sub> | <sub>CodexDreamSkin-v2.0.2.dmg</sub> |
| [Windows setup](#install) · [Install with an agent](#install-with-an-agent) | [Mac setup and menu bar](macos/README.md#english) |

[2.0.2 release](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/tag/v2.0.2) · [SHA-256 for both downloads](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.2/SHA256SUMS.txt) · [简体中文](README.md)

**Codex Skin Studio 2.0.2** is an actively maintained [MIT-licensed](LICENSE) project. Windows uses the Microsoft Store version of Codex and has Chinese controls. The Mac app is called **Codex Dynamic Skin** and requires a compatible official client. The gallery, framing and glass controls shown below are from the Windows app.

[Quick start](#install) · [2.0.2 release notes](docs/releases/v2.0.2-en.md) · [26 full-size screenshots](docs/showcase/README.en.md) · [Playlists](#playback) · [Glass controls](#glass) · [Build](#build-from-source) · [Support](#support)

[![Codex with a moonlit wallpaper, a dark teal toolbar and grass showing through the composer](docs/showcase/codex-moon.png)](docs/showcase/codex-moon.png)

To try the [bundled theme](docs/showcase/codex-preset.png), open **DreamSkin主题** (Themes), select **Gothic Void Crusade**, then click **应用主题** (Apply theme). Compare a [sunset in light mode](docs/showcase/codex-framed.png) and the [Appearance menu](docs/showcase/codex-menu-live.png).

<a id="studio-gallery"></a>

## 🖼️ Choose a wallpaper in Studio

**Click to preview, double-click to apply.** The first tile has a selection outline. The black-and-white video in row four still has the active badge. Preview the sunset in motion without switching your current wallpaper.

[![Light Studio gallery with a sunset selected, the active video in row four and hearts on favorites](docs/showcase/studio-light.png)](docs/showcase/studio-light.png)

Local images and videos work without Steam. Browse downloaded Wallpaper Engine projects under **WE 壁纸** (WE wallpapers), or add local images and videos with **添加壁纸** (Add wallpaper). Search with Ctrl + F, resize cards with Ctrl + scroll, or switch to [list view](docs/showcase/list.png) to read longer names.

### See the whole scene, then frame it for your window

| F11 · Full preview | Framing · 119% zoom |
| :---: | :---: |
| [![Wide valley scene, with the clock at left and the cottage at right](docs/showcase/full-preview.png)](docs/showcase/full-preview.png) | [![The river moves toward the left grid line and the small navigator shows the selected crop](docs/showcase/framing-sunset.png)](docs/showcase/framing-sunset.png) |

Open **画面 → 放大取景** (Image → Frame). Pan the image or drag the white box in the navigator. Use the wheel to zoom. Hold Compare to see the original, double-click to reset, press Ctrl + Enter to apply, or Esc to cancel. Choose Fit and reset zoom to see the entire image. Choose Fill to cover the window. Click the same corner to shrink the preview. Studio keeps framing drafts while you browse.

[See the result in Codex](docs/showcase/codex-framed.png) · [Frame the moon using the rule-of-thirds grid](docs/showcase/framing.png)

<a id="playback"></a>

### Make Next follow the order you chose

| Playlist editor · Order added | Favorites · Press F to add or remove |
| :---: | :---: |
| [![Dark playlist editor with six numbered tiles and controls to save or cancel](docs/showcase/playlist.png)](docs/showcase/playlist.png) | [![Studio Favorites with a moon and flowers in the preview and rotation controls below](docs/showcase/favorites.png)](docs/showcase/favorites.png) |

Create, edit or import a local Wallpaper Engine playlist below the gallery. In **2.0.2**, Next and timed rotation use the sort order of the active playlist in sequential mode. Choose newest first to play recent additions first. Choose Original order to return to your saved sequence. Search and filters only affect what you see. Shuffle remains random.

<a id="glass"></a>

## 🎛️ Adjust glass inside Codex

Open the wallpaper workspace with the picture button in the conversation toolbar. Use Playback to adjust brightness, framing and rotation. Switch to Appearance to make changes as you read. The Appearance menu also opens these controls. You can adjust the same settings in [Studio’s Appearance panel](docs/showcase/appearance.png).

| Light · Playback and filters | Dark · Glass by region |
| :---: | :---: |
| [![Playback, playlists, frame rate and filter controls](docs/showcase/codex-workspace.png)](docs/showcase/codex-workspace.png) | [![The composer selected in the glass editor](docs/showcase/codex-glass.png)](docs/showcase/codex-glass.png) |

Choose the **menu bar, sidebar, title bar, composer, your messages or assistant replies**. The same switch and sliders control blur, highlights and transparency in each region. Reset a single value or return the region to its defaults.

### Pick a wallpaper without leaving the conversation

| Library · Newest first | Favorites · Original order |
| :---: | :---: |
| [![Nine local landscapes with the first marked as active, sorted by most recently added](docs/showcase/codex-library.png)](docs/showcase/codex-library.png) | [![Six saved wallpapers and a switch to start favorites rotation in the dark workspace](docs/showcase/codex-favorites.png)](docs/showcase/codex-favorites.png) |

[Compare list and stack views](docs/showcase/README.en.md#workspace) · [Adjust the background of replies](docs/showcase/README.en.md#regions)

| Goal | Try this |
| --- | --- |
| Read a reply over a bright sky | Select assistant replies and reduce transparency there. Let the sky show through the sidebar. |
| Use landscapes by day and darker art at night | Make two playlists and switch at the bottom of the gallery. Studio follows the system or uses a fixed light or dark theme. Codex can take its colors from the wallpaper. |
| Minimize distractions | Pause or use focus mode. Hide the manager and control playback from the tray. Check Studio's CPU and memory in the title bar. |

<a id="install"></a>

## ⚡ Install or update

**Mac** · Open the [DMG](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.2/CodexDreamSkin-v2.0.2.dmg), drag **Codex Dynamic Skin.app** to Applications, then open it and select **Apply skin** in the menu bar. [Mac prerequisites and instructions](macos/README.md#english)

**Windows** · On installed versions 1.9.5, 2.0.0 or 2.0.1, click the Studio version, check for updates and choose the update action. For older versions, run the current installer in the existing folder.

1. Download [CodexSkinStudio-Setup-v2.0.2.exe](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.2/CodexSkinStudio-Setup-v2.0.2.exe), check it against [SHA256SUMS.txt](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.2/SHA256SUMS.txt) and choose the destination.
2. Open **Codex Skin Studio** from the desktop and start Codex. If ordinary Codex is running, finish active tasks and save drafts before choosing Restart and apply. Leave [return to the current conversation](docs/showcase/restart.png) on and the link field blank to reopen a matching local conversation. Running tasks must be restarted separately.
3. Try the bundled DreamSkin theme or select a wallpaper. Click to preview, then double-click or choose Apply. Restore the official appearance from More settings or the tray.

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

[What’s new in 2.0](docs/releases/v2.0.0-en.md) · [2.0.1 glass fix](docs/releases/v2.0.1-en.md) · [2.0.2 rotation, restart and flicker fixes](docs/releases/v2.0.2-en.md)

### Compatibility and resource use

- Supported media include PNG, JPEG, WebP, GIF and compatible MP4 and WebM files. Live scenes require Chrome or Edge. Some effects, scripts and audio cannot be reproduced. Some projects offer only a static preview. The wallpapers shown belong to their respective creators and are not bundled.
- Hiding Studio releases previews. Active wallpaper playback and rotation follow your settings. Memory combines the working sets of the manager, connected wallpaper service and scene processes. Shared pages may be counted more than once. The official Codex client is excluded.
- Studio and the official Codex app update separately. Neither package has a distribution signature. Verify downloads with the checksums for the same release.

## Build from source

The commands below build the Windows package. For macOS, see [Build a DMG](macos/README.md#build).

On Windows x64, install Git, Node.js 22, the .NET 8 SDK and Inno Setup 6.7.1. Run these commands in PowerShell, stopping if a step fails. The first build needs network access.

```powershell
git clone https://github.com/Howltan-Neo/Codex-Skin-Studio.git
cd Codex-Skin-Studio
node tools/build-theme-manager.mjs
powershell -NoProfile -ExecutionPolicy RemoteSigned -File windows/app/build-manager.ps1
powershell -NoProfile -ExecutionPolicy RemoteSigned -File windows/installer/build-release.ps1
```

Find the per-user installer under `release/CodexSkinStudio-Setup-v<version>.exe`. The self-contained manager and its SHA-256 file are under `windows/dist/`. The build checks the scene engine, runs Windows regression tests and performs a packaged self-test. An existing WebWallGL 3.1.1 file may be supplied with `-StudioSceneEngine` and is still verified by hash. Managed sessions use a loopback connection. [Build details](docs/skin-studio/windows-preview.md) · [Report an issue](https://github.com/Howltan-Neo/Codex-Skin-Studio/issues)

## Support

If you enjoy using Studio, you can support its author. Open either QR code for the full-size image.

| WeChat Pay | Alipay |
| :---: | :---: |
| <a href="docs/showcase/support-wechat.png"><img src="docs/showcase/support-wechat.png" width="176" alt="WeChat Pay support code"></a> | <a href="docs/showcase/support-alipay.png"><img src="docs/showcase/support-alipay.png" width="176" alt="Alipay support code"></a> |

[MIT license](LICENSE) · [Credits and third-party licenses](README.md#许可与致谢)

## 📊 Project activity

<p>
  <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.2/CodexSkinStudio-Setup-v2.0.2.exe"><img alt="v2.0.2 Windows EXE downloads" src="https://img.shields.io/github/downloads/Howltan-Neo/Codex-Skin-Studio/v2.0.2/CodexSkinStudio-Setup-v2.0.2.exe?displayAssetName=false&amp;style=flat-square&amp;label=Windows%20EXE&amp;color=21675C"></a>
  <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.2/CodexDreamSkin-v2.0.2.dmg"><img alt="v2.0.2 macOS DMG downloads" src="https://img.shields.io/github/downloads/Howltan-Neo/Codex-Skin-Studio/v2.0.2/CodexDreamSkin-v2.0.2.dmg?displayAssetName=false&amp;style=flat-square&amp;label=macOS%20DMG&amp;color=7153A3"></a>
</p>

**Stars** count people who starred this repository. The two counters track v2.0.2 EXE and DMG downloads separately. One person can download either file more than once.


<a href="https://www.star-history.com/#Howltan-Neo/Codex-Skin-Studio&amp;Date">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://api.star-history.com/svg?repos=Howltan-Neo/Codex-Skin-Studio&amp;type=Date&amp;theme=dark">
    <img alt="GitHub Star history" src="https://api.star-history.com/svg?repos=Howltan-Neo/Codex-Skin-Studio&amp;type=Date" width="800">
  </picture>
</a>

[📈 Star history](https://star-history.com/#Howltan-Neo/Codex-Skin-Studio&Date) · [📦 Releases](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases) · [👥 Contributors](https://github.com/Howltan-Neo/Codex-Skin-Studio/graphs/contributors)

### 👥 Contributors

**Codex** helped write the Windows installation guide, organize the feature gallery, and verify the release workflow. [Codex on GitHub](https://github.com/codex)

<a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/graphs/contributors"><img src="https://contrib.rocks/image?repo=Howltan-Neo/Codex-Skin-Studio" height="56" alt="GitHub contributors"></a>
