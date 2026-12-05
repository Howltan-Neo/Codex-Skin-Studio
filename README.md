# Codex Skin Studio

给 Windows 上的 Codex 和 ChatGPT 桌面端添加 Wallpaper Engine 壁纸、轮播和可读的玻璃外观。

[快速开始](#快速开始) · [从源代码构建](#从源代码构建) · [兼容性](#兼容性) · [English](README.en.md)

[![MIT](https://img.shields.io/badge/license-MIT-357b76)](LICENSE)
![Windows x64](https://img.shields.io/badge/Windows-x64-0078d4)
![Status](https://img.shields.io/badge/status-开发预览-c17a32)

## 快速开始

在 Windows 10 或 11 x64 上，从 [本项目发布页](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/latest) 下载 Setup.exe，双击按当前用户安装。新电脑需单独安装官方桌面端并准备自己的壁纸。安装包包含公开默认预设，个人素材、会话与配置留在原电脑。

1. 安装 Microsoft Store 版 Codex 或 ChatGPT 桌面应用。要使用 Steam 壁纸，先在 Wallpaper Engine 中下载壁纸。
2. 从安装版开始菜单选择「Codex - 带壁纸启动」，或打开构建好的 `CodexSkinStudioManager.exe` 后选择「启动 / 重新应用」。首次建立受管会话时，请在保存编辑内容后关闭普通桌面窗口。
3. 从首页直接浏览 Wallpaper Engine 缩略图库。点击支持的壁纸即可应用。Codex 里可点会话右上角的壁纸图标，或从「外观 → 壁纸工作区」进入。
4. 在「外观」调整配色、玻璃或打开 Skin Studio。点击「收藏当前壁纸」后，可从独立的「收藏」页查看并控制收藏轮播。「恢复官方外观」用于暂停皮肤。

管理器是 Windows x64 单文件程序，已内置 .NET 桌面运行时、Node.js 和经过校验的场景引擎。实时 Scene 还需要系统已安装的 Chrome 或 Edge。

## 从源代码构建

制作安装包还需 Inno Setup 6。输出为 `release/CodexSkinStudio-Setup-v1.9.1.exe`。

准备 Windows x64、.NET 8 SDK 和 Node.js 22。在克隆目录的 PowerShell 里执行：

```powershell
node tools/build-theme-manager.mjs
powershell -NoProfile -ExecutionPolicy RemoteSigned -File windows/app/build-manager.ps1
powershell -NoProfile -ExecutionPolicy RemoteSigned -File windows/installer/build-release.ps1
```

输出位于 `windows/dist/CodexSkinStudioManager.exe`，旁边有 SHA-256 文件。脚本会运行 Windows 回归并核对场景引擎与自检结果。开发环境也可用 `-StudioSceneEngine` 指定已有的 WebWallGL 3.1.1 文件，仍会校验摘要。详细步骤见 [Windows 构建与验证](docs/skin-studio/windows-preview.md)。

## 能做什么

| 场景 | 操作 |
| --- | --- |
| 找壁纸 | 从首页搜索并筛选下载的 Workshop 项目。工作区支持完整卡片、叠放和列表 |
| 切换与轮播 | 单击应用，导入 Steam 播单或创建自己的播单。收藏有独立的下一张、间隔、顺序和自动轮播开关 |
| 调整画面 | 设置取景、缩放、位置、亮度、饱和度和模糊 |
| 调整外观 | 随壁纸或跟随 Codex 配色，分别调整顶栏和侧栏玻璃。Studio 支持浅色、深色与跟随 Windows |
| 动态内容 | 播放兼容的 GIF、MP4、WebM 和 Scene，更新可识别的场景时钟文字 |

## 兼容性

项目处于开发预览阶段，面向 Windows 的 Microsoft Store 客户端。设置和缓存保存在当前用户目录，受管连接限制在本机回环。官方应用包、签名和用户配置保持原样。Scene 的兼容度取决于壁纸使用的素材与效果，网页或幻灯片可使用项目的预览图。自定义 SceneScript 和场景音频当前关闭。壁纸文件仍由 Wallpaper Engine 和 Steam 管理。

保留了 [Codex Dynamic Skin](https://github.com/CCDawn/Codex-Dynamic-Skin) 的共享渲染器和许可。目录发现部分源自 [DSH Wallpaper Engine](https://github.com/elysia395/dsh-wallpaper-engine)。界面采用 Studio 原生组件，控件组合参考 [21st.dev Base UI](https://dev.21st.dev/%40mui/library/base-ui)。第三方许可见 [运行时依赖](windows/studio-scene/licenses) 和 [DSH 目录许可](windows/studio-catalog/vendor/LICENSE)。
