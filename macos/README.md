# Codex Dynamic Skin · macOS

[**⬇ 下载 Mac 版 · CodexDreamSkin-v2.0.2.dmg**](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.2/CodexDreamSkin-v2.0.2.dmg) · [SHA256SUMS.txt](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.2/SHA256SUMS.txt) · [English](#english) · [⬇ Windows EXE](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.2/CodexSkinStudio-Setup-v2.0.2.exe)

这是 Codex Skin Studio 的 **Mac 菜单栏应用**。DMG 同时支持 Apple Silicon 和 Intel。工具本身需要 macOS 13 或更高版本，实际使用还要满足官方客户端的系统与机型要求。

## 安装和第一次使用

1. 先确认官方桌面客户端可以正常打开。工具会查找包标识为 `com.openai.codex` 的应用，并检查随附的签名运行时。找不到兼容的客户端时，请先核对官方应用版本。
2. 在「下载」中核对下方摘要后，打开 **CodexDreamSkin-v2.0.2.dmg**，将 **Codex Dynamic Skin.app** 拖入「应用程序」。推出磁盘映像后，从「应用程序」启动它。
3. 从屏幕顶端的**菜单栏**打开 Codex Dynamic Skin。首次启动会准备内置引擎。若菜单提示缺少引擎，选择 **维护 → 安装 / 升级引擎…**。
4. 点 **应用皮肤**，按提示打开 Codex。要换成自己的图片，在 **主题 → 换一张背景图…** 选择文件。导入的主题 ZIP 会先进入 **主题 → 已保存的主题**，选择后才应用。需要暂时关闭时，选 **暂停皮肤**。

Mac 版通过菜单栏管理主题。项目图册里的 Wallpaper Engine 图库、播单和取景编辑器属于 [Windows 版](../docs/install-windows.md)。

### 如何核对下载

此 DMG 未经 Apple 开发者分发签名和公证。下载同版 [SHA256SUMS.txt](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.2/SHA256SUMS.txt) 后，若文件保存在默认的「下载」目录，可在终端运行下面的命令。核对输出与清单中 DMG 那一行的摘要。文件名或摘要不符时请停止安装。

```sh
shasum -a 256 "$HOME/Downloads/CodexDreamSkin-v2.0.2.dmg"
```

<a id="english"></a>

## Mac installation and first run

[**⬇ Download CodexDreamSkin-v2.0.2.dmg**](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.2/CodexDreamSkin-v2.0.2.dmg) · [SHA-256](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.2/SHA256SUMS.txt) · [Windows installer](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.2/CodexSkinStudio-Setup-v2.0.2.exe) · [Project home](../README.en.md)

**Codex Dynamic Skin** is the Mac menu bar app. The universal build supports Apple Silicon and Intel on macOS 13 or later. The official client must also support your Mac.

1. Open the official desktop client at least once. The menu bar app checks for the `com.openai.codex` bundle and a compatible signed runtime inside it.
2. Open the DMG, drag **Codex Dynamic Skin.app** to **Applications**, eject the disk image and open the app from Applications.
3. Use the menu bar at the top of the screen. The app prepares its bundled engine on first launch. If it reports a missing engine, select **Maintenance → Install / upgrade engine…**.
4. Choose **Apply skin**. To use your own image, go to **Themes → Choose background image…**. Imported ZIP themes appear under **Themes → Saved themes** until you select one. Use **Pause skin** to suspend the skin.

This build has no Apple Developer ID distribution signature or notarization. Run the `shasum` command above and compare the result with the DMG entry in the matching checksum file before opening it. The Wallpaper Engine library, playlists and framing editor in the gallery are Windows features.

<a id="build"></a>

## 构建 DMG · Build a DMG

在 Mac 上安装 Xcode 命令行工具并准备 Node.js 22，按上面的要求安装兼容客户端。从仓库根目录执行以下命令。

On a Mac with the Xcode command line tools, Node.js 22 and the compatible desktop client, run from the repository root.

```sh
swift test --package-path macos/menubar-app
NODE="$(command -v node)" ./macos/scripts/build-dmg.sh
```

输出文件 / Output · `macos/release/CodexDreamSkin-v2.0.2.dmg`

[项目首页](../README.md) · [2.0.2 更新日志](../docs/releases/v2.0.2.md) · [English release notes](../docs/releases/v2.0.2-en.md) · [Windows 安装、使用和源码构建](../README.md#install)
