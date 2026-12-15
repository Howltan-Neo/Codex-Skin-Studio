<h1 align="center"><img src="docs/showcase/studio-banner.svg" width="100%" alt="Codex Skin Studio · Wallpaper Engine × Codex"></h1>
<p align="center"><strong>把 Wallpaper Engine（壁纸引擎）里的动态壁纸带进 Codex。</strong></p>
<p align="center">
  <a href="docs/install-windows.md"><img alt="Windows 10 / 11 x64" src="https://img.shields.io/badge/Windows_10_%2F_11-x64-2862A7?style=flat-square"></a>
  <a href="macos/README.md"><img alt="macOS 13+ · Apple Silicon and Intel" src="https://img.shields.io/badge/macOS_13%2B-Apple_Silicon_%2F_Intel-495768?style=flat-square"></a>
  <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/latest"><img alt="GitHub Release" src="https://img.shields.io/github/v/release/Howltan-Neo/Codex-Skin-Studio?style=flat-square&amp;color=7153A3"></a>
  <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/stargazers"><img alt="GitHub Stars" src="https://img.shields.io/github/stars/Howltan-Neo/Codex-Skin-Studio?style=flat-square&amp;logo=github&amp;label=Stars&amp;color=965E12"></a>
</p>

<a id="downloads"></a>

**Windows 版**需要 Microsoft Store 版 Codex，界面为中文。项目持续维护中，源代码采用 [MIT 许可证](LICENSE)。

| Windows 10 / 11 · x64 | macOS 13+ · Apple Silicon / Intel |
| :---: | :---: |
| [**⬇ 下载 Windows 安装包 · EXE**](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.3.4/CodexSkinStudio-Setup-v2.3.4.exe) | [**⬇ 下载 Mac 应用 · DMG**](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.4/CodexDreamSkin-v2.0.4.dmg) |
| <sub>CodexSkinStudio-Setup-v2.3.4.exe</sub> | <sub>CodexDreamSkin-v2.0.4.dmg</sub> |
| [Windows 安装指南](docs/install-windows.md) · [交给 Agent 安装](#让-agent-帮你安装) | [Mac 安装与菜单栏使用](macos/README.md) |

[Windows 2.3.4 发布页](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/tag/v2.3.4) · [Windows 安装包的 SHA-256 校验值](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.3.4/SHA256SUMS.txt) · [English](README.en.md)

**Windows 版主打 Wallpaper Engine 壁纸的迁移与适配。** Studio 直接读取本机已下载的项目，无需逐张导出。你可以导入原有播单，在 Codex 里播放兼容的视频和实时场景，再按对话窗口重新取景，让画面主体避开侧栏和输入框。Studio 会记住每张壁纸的配色、取景和玻璃设置。

**Mac 版**通过 **Codex Dynamic Skin** 菜单栏切换背景和主题，需使用兼容的官方客户端。下文的 Wallpaper Engine 图库、取景和分区玻璃属于 Windows 版。

[实时场景](#workspace-230)　·　[单张壁纸设置](#looks)　·　[壁纸迁移与适配](#wallpaper-engine)　·　[快速上手](#install)　·　[2.3.4 更新日志](docs/releases/v2.3.4.md)　·　[高清图册](docs/showcase/README.md)　·　[播单排序](#playback)　·　[分区玻璃](#adjust-glass)　·　[从源码构建](#从源码构建)　·　[赞赏支持](#赞赏支持)

[![Codex 新聊天页，月亮在标题右上方，深青色玻璃输入框透出前景的草地](docs/showcase/codex-moon.png)](docs/showcase/codex-moon.png)

月亮留在标题右上方，草地从输入框下透出来。还可以看看[浅色山谷](docs/showcase/codex-framed.png)、[内置主题](docs/showcase/codex-preset.png)和[外观菜单](docs/showcase/codex-menu-live.png)。

<a id="workspace-230"></a>

## 让壁纸跟着工作节奏走

打开 Codex 的 **外观 → 壁纸工作区**。在 **播放** 页选择性能模式，为当前场景保留需要的组件。比如，可以让时钟和电脑同步，关掉音频动画，继续用原来的播单。

| 播放 · 时钟与音频 | 外观 · 分区玻璃 | 壁纸库 · 回到当前项 |
| :---: | :---: | :---: |
| [![实时渲染使用智能模式，数字时间、日期和音频响应已开启](docs/showcase/workspace-controls-230.png)](docs/showcase/workspace-controls-230.png) | [![选中侧栏，雾化、高光和透明度跟随默认值](docs/showcase/workspace-regions-230.png)](docs/showcase/workspace-regions-230.png) | [![右下角的定位按钮和滚动到视野中央的晴夜壁纸](docs/showcase/workspace-locate-230.png)](docs/showcase/workspace-locate-230.png) |

上图使用示例数据展示 Windows 工作区。组件选项由壁纸提供。[查看模式差异和使用方法](docs/showcase/README.md#workspace-230)

找不到正在播放的壁纸时，点 Studio 壁纸库右下角的定位图标，列表会滚回当前项，播放不会中断。[查看定位键和更新摘要](docs/showcase/README.md#studio-details-234)

**从通知回到原会话。** 2.3.4 会在 Windows 创建新窗口时提前核对通知来源，减少副窗闪现。系统记录晚到时仍可能短暂看到副窗。[了解处理方式和限制](docs/install-windows.md#notifications)

在 Studio 切换浅色、深色或跟随系统时，标题、窗口按钮和壁纸库文字会一起换色。[对照两种外观](docs/showcase/README.md#studio-theme-233)

<a id="looks"></a>

## 每张壁纸都有自己的配色、取景和玻璃

在 Studio 里点预览下方的色块，给这张壁纸选一个主题色。打开 **画面** 调整取景并应用，再到 **外观** 里选中输入框，调节雾化、高光和透明度。如果选中的是预览图，新配色会在应用这张壁纸时生效，当前聊天保持原样。

| 日落山谷 · 127% 取景 | 富士山 · 112% 取景 |
| :---: | :---: |
| <a href="docs/showcase/look-sunset.png"><img width="292" src="docs/showcase/look-sunset.png" alt="日落山谷选中蓝色色块，输入框雾化 19 px、高光 36%、透明度 28%"></a> | <a href="docs/showcase/look-fuji.png"><img width="292" src="docs/showcase/look-fuji.png" alt="富士山选中紫色色块，输入框雾化 6 px、高光 18%、透明度 46%"></a> |

手动切换或等播单轮播回来，Studio 会恢复各自的设置。想让颜色重新跟随壁纸，再点一次打勾的色块，或在 Codex 壁纸工作区的 **外观** 页找到「此壁纸主题色」，点「恢复自动」。也可以在这里选择壁纸色板，或输入六位十六进制色值。

在 Studio 预览或 Codex 壁纸工作区使用取色工具，可从当前壁纸选取主题色。

[![使用示例数据的壁纸工作区组件图，展示主题色色板与自定义输入](docs/showcase/codex-swatches.png)](docs/showcase/codex-swatches.png)

上图为使用示例数据的工作区组件图。

<a id="wallpaper-engine"></a>
<a id="studio-gallery"></a>

## 🖼️ 从 Wallpaper Engine 迁移壁纸和播单

打开 Studio 左栏的 **WE 壁纸**，就能浏览从本机 Steam 库和 Wallpaper Engine 项目目录找到的壁纸。刚下载好一张，按 **F5** 重新扫描。请保留原项目文件，部分视频和实时场景仍会从原位置读取。[查看迁移步骤](docs/install-windows.md#wallpaper-engine)

### 先试播，再决定用哪一张

**单击预览，双击应用。** 图里的蓝框停在左上角的日落山谷，第四排的黑白视频仍标着「使用中」。点「试播场景」先看动效，当前壁纸不会跟着切换。

[![浅色 Studio 壁纸库，选中山谷预览，卡片的心形和使用中标记分别指示收藏和当前壁纸](docs/showcase/studio-light.png)](docs/showcase/studio-light.png)

按 **Ctrl + F** 搜索，**Ctrl + 滚轮** 调整卡片大小，也可以切到[列表视图](docs/showcase/list.png)查看完整名称。兼容的视频可以直接播放，支持的场景能在本机实时渲染，无需预先录屏。部分项目只能使用内置视频或预览图。[查看兼容范围](#media-support)

### 让「日落山谷4K」适配对话窗口

按 **F11** 看完整场景，再点原位的缩小键回到图库。打开 **画面 → 放大取景**，按 Codex 窗口的比例调整。下面的例子把河流移到左侧三分线附近，让它从输入框旁经过。

| Studio · 原场景全景 | Codex · 119% 取景效果 |
| :---: | :---: |
| [![山谷场景的完整画面，左侧时间和右边的小屋都在画面内](docs/showcase/full-preview.png)](docs/showcase/full-preview.png) | [![应用同一张山谷壁纸的 Codex 窗口，落日保留在上方，河流从输入框旁经过](docs/showcase/codex-framed.png)](docs/showcase/codex-framed.png) |

拖动画面或右侧白框平移，滚轮缩放，按住「对比」看原图。双击复位，Ctrl + Enter 应用，Esc 取消。想保留四边就选 **完整显示** 并复位缩放，想铺满背景就选 **填满窗口**。切去浏览其他壁纸时，Studio 会暂存尚未应用的取景。

<details>
<summary>查看 Studio 里 119% 缩放和取景框的位置</summary>

[![放大到 119% 后河流靠近左侧三分线，右侧小图标出取景范围](docs/showcase/framing-sunset.png)](docs/showcase/framing-sunset.png)

</details>

[全景、取景与应用效果对照](docs/showcase/README.md#frame) · [用三分构图线给月亮留位置](docs/showcase/framing.png)

<a id="playback"></a>

### 沿用 Wallpaper Engine 播单，让「下一张」跟着排序走

从图库底部选择 **管理列表 → 导入 Wallpaper Engine 列表**。Studio 会匹配本机能找到的条目。核对成员和顺序，点 **保存列表**，就可以在 Studio 里单独编排和设置间隔，原播单保持不变。你也可以新建列表，或直接轮播「我的收藏」。

| 播单编辑 · 数字是加入顺序 | 我的收藏 · 按 F 加入或移出 |
| :---: | :---: |
| [![深色 Studio 播单编辑器，卡片角标从 1 排到 6，底部提供保存与取消](docs/showcase/playlist.png)](docs/showcase/playlist.png) | [![浅色收藏页，月与花出现在右侧预览，底部可以独立设置收藏轮播](docs/showcase/favorites.png)](docs/showcase/favorites.png) |

**2.0.2** 起，在顺序播放模式下，点「下一张」和等待轮播都会按当前播放列表的排序切换。按入库时间从新到旧排，最新加入的壁纸就排在前面。切回「原始顺序」即可恢复手动编排。搜索和筛选只影响显示。

<a id="adjust-glass"></a>

## 🎛️ 在 Codex 里调玻璃

点会话标题栏的图片按钮打开 **壁纸工作区**。在 **播放** 里调整亮度、构图和轮播，在 **外观** 里选一块区域，边拖滑块边看效果。也可以从顶部菜单进入 **外观 → 壁纸工作区**，或在 [Studio 的外观面板](docs/showcase/appearance.png) 里调同一组参数。

| 浅色 · 播放与画面 | 深色 · 分区玻璃 |
| :---: | :---: |
| [![播放页的播单、帧率和画面滤镜](docs/showcase/codex-workspace.png)](docs/showcase/codex-workspace.png) | [![点选输入框后，独立调整玻璃开关、雾化、高光和透明度](docs/showcase/codex-glass.png)](docs/showcase/codex-glass.png) |

**顶部菜单、侧栏、会话标题栏、输入框、我的消息和助手回复** 都可单独设置开关、雾化、高光和透明度。切换区域时滑块留在原位。只改错了一个数值，就点它旁边的复位按钮。也可以让这一区域重新跟随默认设置。

[查看回复表格的玻璃效果](docs/showcase/README.md#tables)

### 在当前对话里找壁纸

| 壁纸库 · 最新入库 | 我的收藏 · 原始顺序 |
| :---: | :---: |
| [![Codex 壁纸工作区的九张风景卡片，第一张标为使用中，底部选择最新入库](docs/showcase/codex-library.png)](docs/showcase/codex-library.png) | [![深色收藏页显示六张已收藏的壁纸和切换到收藏轮播的开关](docs/showcase/codex-favorites.png)](docs/showcase/codex-favorites.png) |

[看列表和叠放视图](docs/showcase/README.md#workspace) · [看如何单独调整回复背景](docs/showcase/README.md#regions)

<a id="三个使用示例"></a>

| 想要的效果 | 可以这样调 |
| --- | --- |
| 让浅色壁纸上的回复容易读 | 在示意图里点「助手回复」，降低这一区域的透明度。侧栏仍能透出原来的风景。 |
| 白天用风景，晚上换深色 | 建两份播单，在图库底部切换。Studio 的浅色、跟随系统、深色可以独立设置，Codex 也可以随壁纸配色。 |
| 工作时减少干扰 | 点暂停或打开专注模式。收起管理器后，从托盘切换播放。标题栏的 CPU 和内存示意可以帮你观察动态场景的开销。 |

<a id="install"></a>

## ⚡ 安装与更新

**Mac**　打开 [DMG](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.4/CodexDreamSkin-v2.0.4.dmg)，把 **Codex Dynamic Skin.app** 拖入「应用程序」，再从菜单栏选择「应用皮肤」。[查看 Mac 环境要求和首次运行说明](macos/README.md)

**Windows**　1.9.5 至 2.3.3 安装版可以直接点 Studio 顶栏的版本号，检查后选择 **一键更新**。更早的版本请在原目录运行新版安装程序。

<a id="三步换一张壁纸"></a>

1. 下载 [CodexSkinStudio-Setup-v2.3.4.exe](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.3.4/CodexSkinStudio-Setup-v2.3.4.exe)，按向导选择安装位置。可用同版 [SHA256SUMS.txt](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.3.4/SHA256SUMS.txt) 核对文件。
2. 双击桌面 **Codex Skin Studio**，点 **启动 Codex**。若已打开普通 Codex，请先完成任务并保存草稿，再选 **重启并应用**。让[「尝试回到当前会话」](docs/showcase/restart.png)保持开启，链接留空，Studio 会尝试打开原来的本地会话。正在执行的任务不会自动续跑。
3. 打开 **WE 壁纸**，选中已下载的壁纸，点 **应用到 Codex**。没有 Wallpaper Engine 也能用。点 **添加壁纸** 导入本地图片、视频，或在 **DreamSkin主题** 选 **Gothic Void Crusade**，点 **应用主题**。要恢复官方外观，用左下角 **更多设置** 或系统托盘。

<a id="让-agent-帮你安装"></a>

<details>
<summary><strong>交给 Agent 安装</strong> · 展开复制指令</summary>

```text
请在我的 Windows 电脑上安装 Codex Skin Studio，项目地址是
https://github.com/Howltan-Neo/Codex-Skin-Studio 。

确认是 Windows 10/11 x64，并检查 Microsoft Store 版 Codex（OpenAI.Codex）。
优先从这个仓库最新的公开正式 Release 下载 Setup.exe 和 SHA256SUMS.txt，
用 Get-FileHash -Algorithm SHA256 比对 Setup 文件与清单中的对应摘要。
缺少官方客户端、下载缺件或校验失败时，告诉我具体原因。
用当前账户运行安装向导，让我选择安装位置。双击桌面的 Codex Skin Studio 图标
确认管理器打开，告诉我版本、安装目录和启动结果。请保留我正在工作的窗口。
```

</details>

[2.0 新功能](docs/releases/v2.0.0.md) · [2.0.1 玻璃调节修复](docs/releases/v2.0.1.md) · [2.0.2 轮播、重启与闪烁修复](docs/releases/v2.0.2.md) · [2.0.3 壁纸记忆与回复表格](docs/releases/v2.0.3.md) · [2.0.4 窗口恢复与界面可读性](docs/releases/v2.0.4.md)

<a id="media-support"></a>

### 使用范围

- **Wallpaper Engine**　实时渲染支持部分场景项目，需要 Chrome 或 Edge 和 Wallpaper Engine 安装目录里的资源。通用 SceneScript 和场景音频当前关闭，部分特效可能与桌面不同。网页和幻灯片项目使用可用的预览或静态画面。示例壁纸版权归各自作者，安装包不含截图中的个人壁纸库。[媒体规格和场景兼容性](docs/skin-studio/windows-preview.md)
- **本地壁纸**　无需 Steam，支持 PNG、JPEG、WebP、GIF 和兼容的 MP4、WebM。
- 管理器隐藏时会释放预览。运行中的场景和轮播按你的设置继续。顶栏内存是 Studio、已连接的壁纸服务和渲染进程的工作集之和，共享内存可能重复计算。它不包含 Codex 的客户端进程。
- Studio 与官方 Codex 分开安装、分别更新。两端安装包尚未经过正式发行签名，下载后请按同版校验清单核对文件。

<a id="从源码构建"></a>

## 🛠️ 从源码构建

下方命令构建 Windows 版。Mac 版请看 [DMG 构建步骤](macos/README.md#build)。

在 Windows x64 上准备 Git、Node.js 22、.NET 8 SDK 和 Inno Setup 6.7.1。首次构建需要联网获取依赖。打开 PowerShell，逐行执行。任一步报错就先查看该步输出。

```powershell
git clone https://github.com/Howltan-Neo/Codex-Skin-Studio.git
cd Codex-Skin-Studio
node tools/build-theme-manager.mjs
powershell -NoProfile -ExecutionPolicy RemoteSigned -File windows/app/build-manager.ps1
powershell -NoProfile -ExecutionPolicy RemoteSigned -File windows/installer/build-release.ps1
```

- **安装包**在 `release/CodexSkinStudio-Setup-v<版本>.exe`。双击后按当前用户安装。
- **独立管理器**在 `windows/dist/CodexSkinStudioManager.exe`，旁边有 SHA-256 文件。构建脚本执行 Windows 回归和管理器自检；可用 `-StudioSceneEngine` 指定已有的 WebWallGL 3.1.1 文件，脚本仍会校验摘要。
- 管理器内置 .NET 桌面运行时和 Node.js，受管连接使用本机回环。设置和缓存保存在当前用户目录。[构建与验证详情](docs/skin-studio/windows-preview.md) · [反馈问题](https://github.com/Howltan-Neo/Codex-Skin-Studio/issues)

<a id="赞赏支持"></a>

## ☕ 赞赏支持

如果 Skin Studio 让你的工作区更合心意，欢迎请作者喝杯咖啡。点击二维码可查看原尺寸。

| 微信支付 | 支付宝 |
| :---: | :---: |
| <a href="docs/showcase/support-wechat.png"><img src="docs/showcase/support-wechat.png" width="176" alt="微信赞赏二维码"></a> | <a href="docs/showcase/support-alipay.png"><img src="docs/showcase/support-alipay.png" width="176" alt="支付宝赞赏二维码"></a> |

<a id="许可与致谢"></a>

## 📜 许可与致谢

Codex Skin Studio 持续维护中，采用 [MIT 许可证](LICENSE)。共享渲染器来自 [Codex Dynamic Skin](https://github.com/CCDawn/Codex-Dynamic-Skin)，目录发现部分源自 [DSH Wallpaper Engine](https://github.com/elysia395/dsh-wallpaper-engine)。Studio 使用原生控件，组件组合参考 [21st.dev Base UI](https://dev.21st.dev/%40mui/library/base-ui)。[场景运行时许可](windows/studio-scene/licenses) · [目录组件许可](windows/studio-catalog/vendor/LICENSE)

## 📊 项目统计

<p>
  <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.3.4/CodexSkinStudio-Setup-v2.3.4.exe"><img alt="v2.3.4 Windows EXE downloads" src="https://img.shields.io/github/downloads/Howltan-Neo/Codex-Skin-Studio/v2.3.4/CodexSkinStudio-Setup-v2.3.4.exe?displayAssetName=false&amp;style=flat-square&amp;label=Windows%20EXE&amp;color=21675C"></a>
  <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.0.4/CodexDreamSkin-v2.0.4.dmg"><img alt="v2.0.4 macOS DMG downloads" src="https://img.shields.io/github/downloads/Howltan-Neo/Codex-Skin-Studio/v2.0.4/CodexDreamSkin-v2.0.4.dmg?displayAssetName=false&amp;style=flat-square&amp;label=macOS%20DMG&amp;color=7153A3"></a>
</p>

**Stars** 是给仓库点星的人数。两项下载数分别统计 v2.3.4 的 Windows EXE 和 v2.0.4 的 macOS DMG，同一人可以下载多次。


<a href="https://www.star-history.com/#Howltan-Neo/Codex-Skin-Studio&amp;Date">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://api.star-history.com/svg?repos=Howltan-Neo/Codex-Skin-Studio&amp;type=Date&amp;theme=dark">
    <img alt="GitHub Star 增长曲线" src="https://api.star-history.com/svg?repos=Howltan-Neo/Codex-Skin-Studio&amp;type=Date" width="800">
  </picture>
</a>

[📈 查看 Star 增长曲线](https://star-history.com/#Howltan-Neo/Codex-Skin-Studio&Date) · [📦 查看已发行版本](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases) · [👥 查看贡献记录](https://github.com/Howltan-Neo/Codex-Skin-Studio/graphs/contributors)

### 👥 贡献者

感谢 **Codex** 协助编写 Windows 安装指南、整理功能图册和验证发布流程。[Codex 的 GitHub 主页](https://github.com/codex)

<a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/graphs/contributors"><img src="https://contrib.rocks/image?repo=Howltan-Neo/Codex-Skin-Studio" height="56" alt="GitHub contributors"></a>
