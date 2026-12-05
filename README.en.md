<p align="center"><img src="docs/showcase/studio-icon.png" width="80" height="80" alt="Blue Codex Skin Studio app icon"></p>
<h1 align="center">Codex Skin Studio</h1>
<p align="center">
  <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/stargazers"><img alt="GitHub stars" src="https://img.shields.io/github/stars/Howltan-Neo/Codex-Skin-Studio?style=flat&amp;logo=github&amp;label=Stars&amp;color=805B00"></a>
  <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/tag/v1.9.1"><img alt="v1.9.1 Windows installer downloads" src="https://img.shields.io/github/downloads/Howltan-Neo/Codex-Skin-Studio/v1.9.1/CodexSkinStudio-Setup-v1.9.1.exe?displayAssetName=false&amp;style=flat&amp;label=v1.9.1%20installer%20downloads&amp;color=2459A6"></a>
</p>
<p align="center"><strong>Bring Wallpaper Engine into Codex and match your workspace glass and colors to the wallpaper.</strong></p>
<p align="center">For the Codex and ChatGPT desktop apps on Windows 10 / 11 x64 · Development preview</p>

| Feature | What you can do |
| :--- | :--- |
| 🎛️ **In-app wallpaper workspace** | Open Appearance → Wallpaper Workspace in Codex to preview and switch wallpapers from the sidebar. |
| 🖼️ **Still and live wallpapers** | Search locally downloaded Workshop scenes and videos, or add your own images, GIFs, MP4s and WebMs. |
| 🪟 **Glass and color** | Match colors to your wallpaper, toggle title bar and sidebar glass separately, and adjust blur, edge highlights and opacity. |
| 🎞️ **Framing and filters** | Set the fit, zoom and position. Tune brightness, contrast, saturation and blur to keep text legible. |
| 💛 **Favorites and playlists** | Save favorites, import Steam playlists, and choose the rotation order and interval. |
| 🌙 **Focus and restore** | Pause motion or enter focus mode while writing. Restore the official appearance from the menu. |

**⬇ [Download the Windows installer](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/latest)** · [Desktop installation and illustrated guide](docs/install-windows.md)

[⚡ Install with an agent](#install-with-an-agent) · [📷 Feature gallery](docs/showcase/README.md) · [🎯 First wallpaper](#your-first-wallpaper) · [Build](#build-from-source) · [☕ Support](#support) · [中文](README.md)

[![In Codex, open Appearance → Wallpaper Workspace to adjust frosted glass, edge highlights and sidebar glass](docs/showcase/codex-workspace.png)](docs/showcase/codex-workspace.png)

**Inside Codex** · [Toolbar menu](docs/showcase/codex-menu.png) · [Wallpaper library](docs/showcase/codex-library.png) · [Glass controls](docs/showcase/codex-glass.png)

## 🖼️ The Windows wallpaper manager

![The actual Windows manager showing a local Workshop library, a video preview, and playback controls](docs/showcase/wallpaper-library.png)

The screenshot shows a user's downloaded Workshop collection. The installer includes the public Gothic Void Crusade preset. Bring your own media to recreate a personal collection.

## Install with an agent

Under **Assets** on the download page, select `CodexSkinStudio-Setup-v1.9.1.exe`. Run Setup, choose a writable folder and double-click **Codex Skin Studio** on your desktop. If you prefer assisted installation, copy the following into an agent with local Windows access.

```text
Install Codex Skin Studio on my Windows PC from https://github.com/Howltan-Neo/Codex-Skin-Studio.
Check for Windows 10/11 x64 and the Microsoft Store version of Codex or ChatGPT.
Prefer Setup.exe and SHA256SUMS.txt from this repository's latest public stable release.
Match the installer's SHA-256 using Get-FileHash before running it. Stop on a mismatch.
Report missing prerequisites, assets or a checksum mismatch before proceeding.
Run Setup for my Windows account and let me choose the installation folder.
Launch the desktop shortcut, then report the version, path and result. Keep my active work open.
```

## Your first wallpaper

1. Open **Codex - 带壁纸启动** from Start. Choose **WE 壁纸** to browse downloaded Workshop items or **添加壁纸** to add local media. Steam is optional for local files.
2. Select a card to see its title, media type and preview. Use **调整画面** on a still image to set the fit, zoom, and position.
3. Click **应用到 Codex** to apply or the heart to save a favorite. In a managed Codex window, the wallpaper icon and **外观 → 壁纸工作区** reopen the workspace.

![From left to right, selecting a card, checking the preview, and applying the wallpaper](docs/showcase/guide.png)

| Example | Try it |
| --- | --- |
| Rotate your collection | Open Favorites, select the order and interval, then turn on rotation. You can also import a Steam playlist. |
| Make a busy wallpaper easier to read | Match the desktop colors to the wallpaper or Codex, then tune wallpaper visibility, panel opacity and the glass on the title bar and sidebar. |
| Pause motion while writing | Switch between playback and focus mode. Use **恢复官方外观** to restore the official appearance. |

<img src="docs/showcase/appearance.png" width="355" alt="Appearance controls for the Codex palette, wallpaper visibility, and panel opacity">

The manager supports stills, GIFs, compatible MP4/WebM files and compatible Wallpaper Engine scenes. Live scenes require Chrome or Edge. Web or slideshow items can use their preview image. Scene-author scripts and scene audio are disabled. Steam and Wallpaper Engine manage the original files.

## Build from source

On Windows x64, install Git, Node.js 22, the .NET 8 SDK and Inno Setup 6. Run these commands in PowerShell, stopping if a step fails. The first build needs network access.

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
