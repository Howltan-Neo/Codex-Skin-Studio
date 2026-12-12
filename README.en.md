<h1 align="center"><img src="docs/showcase/studio-banner.svg" width="100%" alt="Codex Skin Studio · Wallpaper Engine × Codex"></h1>
<p align="center"><strong>Bring your wallpapers into Codex. Frame the window, then tune the glass behind each part of the conversation.</strong></p>
<p align="center">
  <a href="docs/install-windows.md"><img alt="Windows 10 / 11 x64" src="https://img.shields.io/badge/Windows_10_%2F_11-x64-2862A7?style=flat-square"></a>
  <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/latest"><img alt="GitHub Release" src="https://img.shields.io/github/v/release/Howltan-Neo/Codex-Skin-Studio?style=flat-square&amp;color=7153A3"></a>
  <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/stargazers"><img alt="GitHub Stars" src="https://img.shields.io/github/stars/Howltan-Neo/Codex-Skin-Studio?style=flat-square&amp;logo=github&amp;label=Stars&amp;color=965E12"></a>
  <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/tag/v2.0.1"><img alt="v2.0.1 Windows installer downloads" src="https://img.shields.io/github/downloads/Howltan-Neo/Codex-Skin-Studio/v2.0.1/CodexSkinStudio-Setup-v2.0.1.exe?displayAssetName=false&amp;style=flat-square&amp;label=Setup%20downloads&amp;color=21675C"></a>
</p>

**[⬇ Download the Windows installer](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.1/CodexSkinStudio-Setup-v2.0.1.exe)**　·　[📖 Install guide (中文)](docs/install-windows.md)　·　[⚡ Install with an agent](#install-with-an-agent)　·　[简体中文](README.md)

An actively maintained [MIT-licensed](LICENSE) Windows app for the Microsoft Store version of Codex. Use local images and videos without Steam, or browse downloaded Wallpaper Engine projects. Studio’s controls are in Chinese.

[What’s new in 2.0](docs/releases/v2.0.0-en.md) · [2.0.1 glass fix](docs/releases/v2.0.1-en.md) · [Full-size screenshots](docs/showcase/README.md) · [Glass controls](#glass) · [Build](#build-from-source) · [Support](#support)

[![Studio 2.0 with a sunset selected and the current video marked in the fourth row](docs/showcase/studio-light.png)](docs/showcase/studio-light.png)

**Keep your current wallpaper playing while you pick the next one.** The black-and-white video in row four is marked as applied. The selection outline follows the sunset in the first row. Preview a scene in motion before applying it.

## 🖼️ Browse and frame a wallpaper

- **Find an image.** Open the local Wallpaper Engine library or add your own images and videos. Ctrl + F searches the library. Switch between grid and list views, sort by date added, name or type, and use Ctrl + scroll to resize the cards.
- **Keep a collection.** Press F to add a favorite. Choose the playback interval and order, create a playlist, or import a local Wallpaper Engine playlist. Sorting the library keeps the playback order intact.
- **Try a composition.** Press F11 to enlarge a preview. Click the same corner to shrink it. Choose **画面 → 放大取景** to pan, zoom with the wheel and drag the navigator on the full image. Choose Fit to keep the entire image visible, or Fill to cover the window.

[![A rule-of-thirds grid and a navigator showing where the moon will sit in the Codex window](docs/showcase/framing.png)](docs/showcase/framing.png)

**Is the conversation covering the moon?** Move it to the side of the text. Hold Compare to check the original, press Ctrl + Enter to apply, or Esc to cancel. Double-click to reset. Studio keeps a draft while you browse other wallpapers.

<a id="glass"></a>

## 🎛️ Adjust glass inside Codex

Open the wallpaper workspace with the picture button in the conversation toolbar. Use Playback to adjust brightness, framing and rotation. Switch to Appearance to make changes as you read. The Appearance menu also opens these controls. You can adjust the same settings in [Studio’s Appearance panel](docs/showcase/appearance.png).

| Light · Playback and filters | Dark · Glass by region |
| :---: | :---: |
| [![Playback, playlists, frame rate and filter controls](docs/showcase/codex-workspace.png)](docs/showcase/codex-workspace.png) | [![The composer selected in the glass editor](docs/showcase/codex-glass.png)](docs/showcase/codex-glass.png) |

Choose the **menu bar, sidebar, title bar, composer, your messages or assistant replies**. The same switch and sliders control blur, highlights and transparency in each region. Reset a single value or return the region to its defaults.

| Goal | Try this |
| --- | --- |
| Read a reply over a bright sky | Select assistant replies and reduce transparency there. Let the sky show through the sidebar. |
| Use landscapes by day and darker art at night | Make two playlists and switch at the bottom of the gallery. Studio follows the system or uses a fixed light or dark theme. Codex can take its colors from the wallpaper. |
| Minimize distractions | Pause or use focus mode. Hide the manager and control playback from the tray. Check Studio's CPU and memory in the title bar. |

## ⚡ Install or update

On Windows 10 or 11 x64 with an installed copy of 1.9.5 or 2.0.0, click the Studio version, check for updates and choose the update action. For older versions, run the current installer in the existing folder.

1. Download [CodexSkinStudio-Setup-v2.0.1.exe](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.1/CodexSkinStudio-Setup-v2.0.1.exe), check it against [SHA256SUMS.txt](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.1/SHA256SUMS.txt) and choose the destination.
2. Open **Codex Skin Studio** from the desktop and start Codex. If ordinary Codex is running, finish active tasks and save drafts before choosing Restart and apply. Studio can try to return to the current conversation. Running tasks may be interrupted.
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

### Compatibility and resource use

- Supported media include PNG, JPEG, WebP, GIF and compatible MP4 and WebM files. Live scenes require Chrome or Edge. Some effects, scripts and audio cannot be reproduced. Some projects offer only a static preview. The wallpapers shown belong to their respective creators and are not bundled.
- Hiding Studio releases previews. Active wallpaper playback and rotation follow your settings. Memory combines the working sets of the manager, connected wallpaper service and scene processes. Shared pages may be counted more than once. The official Codex client is excluded.
- Studio and the official Codex app update separately. This page describes the Windows manager. A macOS DMG is available on the [release page](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/tag/v2.0.1).

## Build from source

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

**Stars** count people who starred the repository. **Setup downloads** count downloads of the v2.0.1 Windows installer. A person can download it more than once.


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
