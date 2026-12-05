<p align="center"><img src="docs/showcase/studio-icon.png" width="80" height="80" alt="Codex Skin Studio 蓝色应用图标"></p>
<h1 align="center">Codex Skin Studio</h1>
<p align="center">
  <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/stargazers"><img alt="GitHub Stars 数量" src="https://img.shields.io/github/stars/Howltan-Neo/Codex-Skin-Studio?style=flat&amp;logo=github&amp;label=Stars&amp;color=805B00"></a>
  <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/tag/v1.9.1"><img alt="v1.9.1 Windows 安装包下载次数" src="https://img.shields.io/github/downloads/Howltan-Neo/Codex-Skin-Studio/v1.9.1/CodexSkinStudio-Setup-v1.9.1.exe?displayAssetName=false&amp;style=flat&amp;label=v1.9.1%20%E5%AE%89%E8%A3%85%E5%8C%85%E4%B8%8B%E8%BD%BD&amp;color=2459A6"></a>
</p>
<p align="center"><strong>把 Wallpaper Engine 的动态壁纸带进 Codex，让工作区的玻璃和配色随壁纸一起变。</strong></p>
<p align="center">适用于 Windows 10 / 11 x64 上的 Codex 和 ChatGPT 桌面端 · 开发预览</p>

| 核心功能 | 在工作区里可以怎么用 |
| :--- | :--- |
| 🎛️ **在 Codex 内换肤** | 点顶栏「外观 → 壁纸工作区」，直接在侧栏预览和切换壁纸。 |
| 🖼️ **静态与动态壁纸** | 搜索已下载的 Wallpaper Engine 场景和视频，也可以添加自己的图片、GIF、MP4 或 WebM。 |
| 🪟 **玻璃与配色** | 让界面配色跟随壁纸；分别开关顶栏和侧栏玻璃，微调雾化、边缘高光和面板透明度。 |
| 🎞️ **取景与滤镜** | 调整画面位置、缩放和适配方式，再用亮度、对比度、饱和度和模糊照顾文字可读性。 |
| 💛 **收藏与轮播** | 把喜欢的壁纸收在一起，导入 Steam 播单，设定切换顺序和间隔。 |
| 🌙 **专注与恢复** | 写作时暂停动态壁纸或进入专注模式，需要时从菜单恢复官方外观。 |

**⬇ [下载 Windows 安装包](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/latest)**　·　[从桌面图标开始使用](docs/install-windows.md)

**快速入口**　[⚡ 交给 Agent 安装](#让-agent-帮你安装)　·　[📷 高清功能图册](docs/showcase/README.md)　·　[🎯 三步上手](#三步换一张壁纸)　·　[☕ 赞赏支持](#赞赏支持)　·　[English](README.en.md)

[![真实 Codex：顶栏「外观」菜单中有「壁纸工作区」，侧边工作台可调整液态玻璃、雾化、边缘高光和侧栏玻璃](docs/showcase/codex-workspace.png)](docs/showcase/codex-workspace.png)

**看原图**　[☰ 顶栏菜单](docs/showcase/codex-menu.png)　·　[▦ 侧栏壁纸库](docs/showcase/codex-library.png)　·　[◐ 侧栏玻璃设置](docs/showcase/codex-glass.png)

## 🖼️ 在管理器整理壁纸

管理器适合浏览大图库、导入播单和整理收藏。回到 Codex 后，日常切换和微调都可以在侧栏完成。

![真实 Windows 管理器：中间是本机 Wallpaper Engine 视频壁纸卡片，右侧是当前壁纸预览、播放设置与应用按钮](docs/showcase/wallpaper-library.png)

*实机截图中的缩略图来自使用者已下载的 Workshop 壁纸。安装包附带「哥特虚空远征」公开预设，图中的个人壁纸库需自行准备。*

<a id="让-agent-帮你安装"></a>

## ⚡ 让 Agent 帮你安装

自己安装只需三步。从下载页的 **Assets** 选择 `CodexSkinStudio-Setup-v1.9.1.exe`，双击选择安装文件夹，完成后双击桌面的 **Codex Skin Studio** 图标。也可以把下面这段话复制给能操作本机 Windows 的 Agent。

```text
请在我的 Windows 电脑上安装 Codex Skin Studio，项目地址是
https://github.com/Howltan-Neo/Codex-Skin-Studio 。

确认是 Windows 10/11 x64，并检查 Microsoft Store 版 Codex 或 ChatGPT。
优先从这个仓库最新的公开正式 Release 下载 Setup.exe 和 SHA256SUMS.txt，
用 Get-FileHash -Algorithm SHA256 比对对应文件；校验失败就停止。
缺少官方客户端、下载缺件或校验失败时，告诉我具体原因。
用当前账户运行安装向导，让我选择安装位置。双击桌面的 Codex Skin Studio 图标
确认管理器打开，告诉我版本、安装目录和启动结果。请保留我正在工作的窗口。
```

官方桌面客户端需要另行安装。使用本地图片无需 Steam；浏览 Workshop 图库时，需要先在 Wallpaper Engine 下载相应壁纸。首次受管启动前请保存正在编辑的内容。[Windows 安装说明](docs/install-windows.md)

<a id="三步换一张壁纸"></a>

## 🎛️ 三步换一张壁纸

![三个连续操作：从图库选卡片，在右侧确认预览，再点应用到 Codex](docs/showcase/guide.png)

1. **选壁纸。** 从开始菜单打开「Codex - 带壁纸启动」。在管理器左侧选「WE 壁纸」搜索已下载素材；自己的图片或视频可从「添加壁纸」开始。
2. **看预览。** 选中卡片，右侧显示素材名称与类型。静态图片可点「调整画面」，选择填满或完整显示，再拖动位置、调整缩放。
3. **应用或收藏。** 点「应用到 Codex」查看桌面效果。心形按钮将当前壁纸加入收藏。已受管的 Codex 窗口也能从右上角壁纸图标或「外观 → 壁纸工作区」再次打开设置。

<a id="三个使用示例"></a>

## ✨ 三个使用示例

| 我想…… | 可以这样设置 |
| --- | --- |
| 工作时轮换一组壁纸 | 把几张壁纸点成收藏，在「收藏」页选择顺序、间隔并开启轮播。已有 Steam 播单也可以导入。 |
| 留住背景，又能看清聊天文字 | 在「外观」里选择随壁纸或跟随 Codex 配色，调整壁纸透出程度、面板透明度及顶栏和侧栏玻璃。 |
| 看动态效果，写作时安静下来 | 选兼容的视频或 Scene，在「播放」里切换暂停或专注模式。需要回到官方外观时，从「外观」选择恢复。 |

<img src="docs/showcase/appearance.png" width="355" alt="管理器外观页实拍：Codex 配色、壁纸透出程度和面板透明度">

**素材兼容性。** 支持本地静态图片、GIF 和兼容的 MP4、WebM。实时 Scene 还需要 Chrome 或 Edge，效果取决于场景使用的素材；网页或幻灯片项目可使用预览图。自定义 SceneScript 和场景音频当前关闭。壁纸文件仍由 Steam 和 Wallpaper Engine 管理。

<a id="从源码构建"></a>

## 🛠️ 从源码构建

在 Windows x64 上准备 Git、Node.js 22、.NET 8 SDK 和 Inno Setup 6。首次构建需要联网获取依赖。打开 PowerShell，逐行执行；任一步报错就先查看该步输出。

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

项目采用 [MIT 许可证](LICENSE)。共享渲染器来自 [Codex Dynamic Skin](https://github.com/CCDawn/Codex-Dynamic-Skin)，目录发现部分源自 [DSH Wallpaper Engine](https://github.com/elysia395/dsh-wallpaper-engine)。Studio 使用原生控件，组件组合参考 [21st.dev Base UI](https://dev.21st.dev/%40mui/library/base-ui)。[场景运行时许可](windows/studio-scene/licenses) · [目录组件许可](windows/studio-catalog/vendor/LICENSE)
