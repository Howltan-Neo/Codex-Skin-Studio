# Codex Skin Studio

Wallpaper Engine playback, playlists, and glass appearance for the Windows Codex and ChatGPT desktop client.

[中文](README.md) · [Windows build guide](docs/skin-studio/windows-preview.md) · [MIT license](LICENSE)

## Quick start

On Windows 10 or 11 x64, download Setup.exe from [this project’s releases](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/latest) and run it for your Windows account. Install the official desktop client separately. The installer includes a public default preset. Personal media, chats and settings stay on the original computer.

Open the self-contained `CodexSkinStudioManager.exe` on Windows x64. Install the Microsoft Store desktop client first. Steam and Wallpaper Engine are needed for the locally downloaded Workshop library.

After installing, select **Codex - 带壁纸启动** (Codex with wallpapers) from Start. With the portable build, choose **Launch / reapply** in Studio. Close the ordinary desktop window after saving your work if this is your first managed launch.

Choose a wallpaper in the gallery, then click the wallpaper icon at the top right of a managed chat or open **Appearance → Wallpaper Workspace**. The workspace offers full cards, stacked cards, and a list. Favorite the current wallpaper and use the dedicated **Favorites** page for its playback schedule, order, and next-wallpaper button. The **Appearance** menu also opens Studio and can pause the skin.

## Build from source

Packaging also requires Inno Setup 6. The output is `release/CodexSkinStudio-Setup-v1.9.1.exe`。

Install the .NET 8 SDK and Node.js 22. From the checkout, run:

```powershell
node tools/build-theme-manager.mjs
powershell -NoProfile -ExecutionPolicy RemoteSigned -File windows/app/build-manager.ps1
powershell -NoProfile -ExecutionPolicy RemoteSigned -File windows/installer/build-release.ps1
```

Find the executable and its SHA-256 file in `windows/dist/`. The build script checks the pinned scene engine and runs the Windows regression suite and packaged self-test.

## Scope

Studio is a Windows development preview. It supports fitting, zoom, filters, separate title bar and sidebar glass, adaptive desktop colors, and a system, light, or dark theme for Studio itself. GIF, MP4, and WebM playback and compatible Wallpaper Engine scenes are supported. Live scenes require Chrome or Edge. Unsupported scene effects may use the project preview, and scene-author scripts and audio are disabled.

Studio uses a loopback connection to the managed desktop session and leaves the Store package intact. Credits and dependency notices are linked from the [Chinese README](README.md#兼容性).
