<h1 align="center">Codex Skin Studio · 高清图册</h1>

<p align="center"><a href="../../README.md">项目首页</a> · <a href="README.en.md">English</a> · <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.5.0/CodexSkinStudio-Setup-v2.5.0.exe">⬇ Windows 版 EXE</a> · <a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.5.0/SHA256SUMS.txt">SHA-256</a></p>

跟着「日落山谷4K」看一张 Wallpaper Engine 壁纸如何适配 Codex 窗口。[在本机图库选中它](#library) → [查看完整场景、重新取景并对照实机效果](#frame) → [用已有播单轮播](#order)。

图册展示 Windows 版，组件示意图使用示例数据。安装与使用请看 [Windows 指南](../install-windows.md)。[2.5.0 更新日志](../releases/v2.5.0.md)

<p align="center"><a href="#launch-250">带壁纸启动</a> · <a href="#fade-240">顶部渐变</a> · <a href="#composer-235">加号菜单</a> · <a href="#workspace-230">实时场景</a> · <a href="#looks">单张壁纸设置</a> · <a href="#tables">回复表格</a> · <a href="#windows">窗口效果</a> · <a href="#library">图库</a> · <a href="#frame">取景</a> · <a href="#order">播单</a> · <a href="#workspace">壁纸工作区</a> · <a href="#regions">分区玻璃</a> · <a href="#appearance">外观菜单</a> · <a href="#restart">启动与恢复</a></p>

<a id="windows"></a>

## 先看看壁纸放进 Codex 的样子

这张截图使用了 Meow. 的壁纸 [Blue sea](https://steamcommunity.com/sharedfiles/filedetails/?id=3303639991)。收起侧栏后，海平线横贯窗口。标题落在天空里，深蓝色的玻璃输入框浮在海面上。

<p align="center"><a href="codex-ocean.png"><img src="codex-ocean.png" alt="蓝海壁纸下的 Codex 新聊天窗口，海平线在标题下方，深蓝色玻璃输入框浮在海面上"></a></p>

<p align="center"><a href="codex-framed.png">浅色山谷</a> · <a href="codex-moon.png">月夜草地</a> · <a href="codex-preset.png">内置主题</a> · <a href="codex-menu-live.png">外观菜单</a></p>

<a id="composer-235"></a>

## 2.3.5 的输入框菜单

点输入框左下角的 **＋**。菜单一打开就有玻璃衬底，标题、操作和说明文字都能与壁纸区分开。滚动长列表时，只有靠近边缘的文字逐渐淡出。输入 `@` 提及文件或输入 `/` 查找命令时，也能看到同样的底色。

<p align="center"><a href="composer-menu-235.png"><img src="composer-menu-235.png" alt="加号菜单覆盖在蓝色海面上，添加分组下列出文件和文件夹、目标、计划与绘图"></a></p>

<p align="center"><sub>Windows 2.3.5 实拍 · 为保护隐私，已隐藏本机标签页、项目及插件等条目。</sub></p>

<a id="workspace-230"></a>

## 2.3.0 的壁纸工作区

点 Codex 顶栏 **外观 → 壁纸工作区**。下面三张图由 2.3.0 的工作区组件在独立 Chromium 窗口中渲染。风景缩略图和播放列表用的是示例数据，点击可查看原图。

<div align="center">

| 播放 | 外观 | 壁纸库 |
| :---: | :---: | :---: |
| [![智能模式、帧率上限和可单独开关的场景组件](workspace-controls-230.png)](workspace-controls-230.png) | [![分区示意图中已选择侧栏，右边可调雾化、高光和透明度](workspace-regions-230.png)](workspace-regions-230.png) | [![点右下角定位图标后，晴夜卡片带有高亮描边和使用中标记](workspace-locate-230.png)](workspace-locate-230.png) |

</div>

- **想保留原画质**　选「画质优先」并单独设置帧率上限。上限并不保证每个场景都能跑到这个帧率。
- **想减轻设备负担**　「智能模式」会参考设备能力和当前负载。「均衡模式」最高 1080p、30 FPS，「节能模式」最高 720p、15 FPS。这项设置对所有实时场景生效。
- **只显示日期和时间**　在「场景组件」里关闭音频响应。可用开关由场景决定，改动按壁纸保存。切回 Studio，可以在「此场景的小组件」里继续调整。
- **找回正在播放的壁纸**　在壁纸库右下角点定位图标。当前卡片会滚到视野中并短暂高亮。拖动或转动滚轮即可接手浏览。

<a id="looks"></a>

## 每张壁纸都有自己的配色、取景和玻璃

在 Studio 里点预览下方的色块，给这张壁纸选一个主题色。打开 **画面** 调整取景并应用，再到 **外观** 里选中输入框，调节雾化、高光和透明度。如果选中的是预览图，新配色会在应用这张壁纸时生效，当前聊天保持原样。

<div align="center">

| 日落山谷 · 127% 取景 | 富士山 · 112% 取景 |
| :---: | :---: |
| <a href="look-sunset.png"><img width="292" src="look-sunset.png" alt="日落山谷选中蓝色色块，输入框雾化 19 px、高光 36%、透明度 28%"></a> | <a href="look-fuji.png"><img width="292" src="look-fuji.png" alt="富士山选中紫色色块，输入框雾化 6 px、高光 18%、透明度 46%"></a> |

</div>

手动切换或等播单轮播回来，Studio 会恢复各自的设置。想让颜色重新跟随壁纸，再点一次打勾的色块，或在 Codex 壁纸工作区的 **外观** 页找到「此壁纸主题色」，点「恢复自动」。

在 Codex 壁纸工作区的 **外观 → 此壁纸主题色** 可选择色板或输入六位十六进制色值。再次点击选中的色块或点「恢复自动」可回到自动配色。

也可以用取色工具从当前壁纸选取主题色。下图在浏览器中单独运行取色组件，用纯色示例壁纸展示取色位置和色值。

<p align="center"><a href="workspace-eyedropper.png"><img src="workspace-eyedropper.png" alt="壁纸工作区取色组件示例"></a></p>

<p align="center"><a href="codex-swatches.png"><img src="codex-swatches.png" alt="使用示例数据的工作区组件图，展示壁纸色板与自定义输入"></a></p>

此图为使用示例数据的工作区组件图。

<a id="studio-details-234"></a>

## 定位当前壁纸与查看更新

在壁纸库右下角点击图钉，列表会滚到正在播放的壁纸，不会重新应用。点击 Studio 顶栏的版本号，先看摘要，想了解更多时再展开详情。

<p align="center"><a href="studio-details-234.png"><img src="studio-details-234.png" alt="浅色和深色下的圆形定位按钮与更新摘要"></a></p>

图中并排展示 Windows 2.3.4 的两个原生控件，壁纸使用示例图，更新摘要来自 2.3.4 发布说明。

<a id="studio-theme-233"></a>

## Studio 的浅色与深色

下面两行是 Windows 2.3.3 的原生控件在隔离配置下切换主题后的画面，使用示例状态。看右上角的三个窗口按钮和「壁纸库」标题。跟随系统时，Studio 也会在这两种外观之间切换。

<p align="center"><a href="studio-theme-233.png"><img src="studio-theme-233.png" alt="Studio 从深色切到浅色、从浅色切回深色后的标题栏和壁纸库"></a></p>

其余图片沿用对应功能的实拍或组件示例。

<a id="library"></a>

## 在 WE 壁纸里选中「日落山谷4K」

左上角的日落山谷有蓝色选框，右侧显示它的预览。第四排的黑白视频带有「使用中」标记，直到你双击另一张或点「应用到 Codex」才切换。红心只表示收藏。

<p align="center"><a href="studio-light.png"><img src="studio-light.png" alt="浅色 Studio 中心网格展示 20 张壁纸，右侧选中日落山谷，左下角显示当前黑白视频"></a></p>

<div align="center">

| 深色网格 · 看构图 | 列表 · 找长名称 |
| :---: | :---: |
| [![深色 Studio 网格选中月色，右侧显示色板和播放控制](studio-dark.png)](studio-dark.png) | [![列表显示素材名称、类型与来源，右侧预览紫色富士山](list.png)](list.png) |

</div>

按 Ctrl + F 搜索，Ctrl + 滚轮改变卡片大小。在「WE 壁纸」看本机已有的 Wallpaper Engine 素材，在「本地壁纸」管理自己添加的图片和视频。

<a id="frame"></a>

## 从全景到窗口，保留河流和落日

**1. 按 F11 看完整画面。** 左侧有时钟，右下方有小屋。再按一次 F11，或点原来的放大键返回。

<p align="center"><a href="full-preview.png"><img src="full-preview.png" alt="完整山谷场景，右上角的缩小按钮可返回图库"></a></p>

**2. 在「画面 → 放大取景」调整。** 下图把同一张壁纸放大到 119%，让河流靠近左侧三分线。右下角的白框显示实际取景范围。拖动大图或白框都能平移。

**3. 按 Ctrl + Enter 应用。** 右图是相同窗口比例和缩放下的实际效果。

<div align="center">

| Studio · 119% 缩放 | Codex · 应用后的范围 |
| :---: | :---: |
| [![缩放为 119%，取景器显示三分线与全图导航](framing-sunset.png)](framing-sunset.png) | [![应用后时钟留在画面之外，河流仍从输入框旁经过](codex-framed.png)](codex-framed.png) |

</div>

想保留原图四边，选「完整显示」并复位缩放。希望画面铺到窗口边缘，选「填满窗口」。按住「对比」看原图，双击画面复位，按 Esc 取消。换一张图时可以先保留未应用的取景草稿。

<p align="center"><a href="framing.png"><img src="framing.png" alt="月色放大到 132%，三分线穿过月亮，右下白框标出在原画中的位置"></a></p>

<a id="order"></a>

## 让下一张按你看到的顺序播放

在图库底部选「管理列表 → 导入 Wallpaper Engine 列表」，将能匹配到本机素材的条目另存为 Studio 播单。也可以从这里新建或编辑列表。点卡片加入，角标显示选择次序。图里的月色标为 1，富士山标为 2。保存后选「原始顺序」就会先后播这两张。想临时把新壁纸放在前面，直接改排序。

<p align="center"><a href="playlist.png"><img src="playlist.png" alt="深色播单编辑器，第一排月色角标为 1，紫色富士山为 2，共选中六张"></a></p>

<div align="center">

| 排序菜单 · 六种顺序 | 我的收藏 · 按 F 管理 |
| :---: | :---: |
| <a href="sort-menu.png"><img src="sort-menu.png" alt="入库时间从新到旧或从旧到新、名称正序或倒序、类型、原始顺序" width="201"></a> | [![收藏壁纸以心形标出，右侧预览月与花](favorites.png)](favorites.png) |

</div>

顺序播放时，手动切换和定时轮播都跟随当前播放列表的排序，无法播放的素材会被跳过。全部壁纸、我的收藏、自定义播单分别记住排序，其中所有自定义播单共用一项排序偏好。搜索和类型筛选只影响显示。切回「原始顺序」能找回编排好的顺序。

<a id="workspace"></a>

## 在 Codex 里浏览、收藏和轮播

从会话标题栏的图片按钮打开「壁纸工作区」。图库有三种排法。卡片适合看画面，列表适合读名字，叠放时可以同时比较更多图。要只播收藏，打开「我的收藏」里的轮播开关。

<div align="center">

| 卡片 · 最新入库 | 列表 · 查看长名称 |
| :---: | :---: |
| [![浅色壁纸工作区按最新入库显示 9 张壁纸](codex-library.png)](codex-library.png) | [![深色列表逐行显示标题、缩略图和收藏状态](codex-list.png)](codex-list.png) |

</div>

<div align="center">

| 叠放 · 紧凑浏览 | 我的收藏 · 原始顺序 |
| :---: | :---: |
| [![两列叠放的图库，底部有排序选择](codex-stack.png)](codex-stack.png) | [![收藏页的六张风景和切换到收藏轮播开关](codex-favorites.png)](codex-favorites.png) |

</div>

<a id="fade-240"></a>

## 顶部渐变

在「分区玻璃」底部打开「顶部渐变」，会话内容滚到标题栏下方时会逐渐淡出。下图实拍自 Windows 2.4.0 发布前的本机版本（2.3.9 local）。

<p align="center"><img src="top-fade-240.png" width="560" alt="顶部渐变"></p>

<a id="regions"></a>

## 让回复文字更清楚，保留输入框后面的风景

在「外观」示意图上先选「助手回复」。下图用 9 px 雾化、15% 高光和 28% 透明度。再选「输入框」，换成 17 px、42% 和 36%。两张图的控件位置相同，可以直接比较对应的参数。

<div align="center">

| 浅色 · 助手回复 | 深色 · 输入框 |
| :---: | :---: |
| [![示意图选中助手回复，显示独立的雾化、高光和透明度](codex-replies.png)](codex-replies.png) | [![相同位置选中输入框，区域玻璃开关开启](codex-glass.png)](codex-glass.png) |

</div>

顶部菜单、侧栏、会话标题栏和我的消息也有独立开关。改错一项，点对应的复位箭头。要让这一整块重新跟随默认值，选「复位本区」。在 Windows 管理器里也能选区调节。

<p align="center"><a href="appearance.png"><img src="appearance.png" alt="深色 Studio 右栏打开外观，区域示意图选中输入框，下面依次是开关与三个滑块"></a></p>

<a id="tables"></a>

## 回复里的表格和正文共用玻璃

表格下方保留壁纸的颜色，宽表左右滑动时，圆角留在可视区域的边缘。下面用前两张壁纸的设置做了示例。

<p align="center"><a href="reply-table.png"><img src="reply-table.png" alt="内置主题上显示一张对照表，列出两张壁纸的缩放、输入框雾化、高光和透明度"></a></p>

<a id="appearance"></a>

## 换图、暂停和恢复外观的快捷入口

<div align="center">

| 外观菜单 · 选择操作 | 个性化设置 · 快速调整 |
| :---: | :---: |
| [![山景背景上的 Codex 外观菜单，列出暂停、下一张和专注模式](codex-menu-live.png)](codex-menu-live.png) | [![紫色富士山左侧打开个性化设置，显示适配、缩放和玻璃默认值](codex-quick.png)](codex-quick.png) |

</div>

<div align="center">

| 外观菜单 | 个性化设置 |
| :---: | :---: |
| <a href="codex-menu.png"><img src="codex-menu.png" alt="顶部外观菜单里的个性化设置、壁纸工作区、Studio 和恢复官方外观" width="247"></a> | <a href="codex-personal.png"><img src="codex-personal.png" alt="壁纸透出程度、缩放、主题色和这张壁纸的默认玻璃" width="384"></a> |

</div>

<p align="center"><a href="codex-workspace.png"><img src="codex-workspace.png" alt="播放页分组显示播单和自动轮播、场景帧率、画面滤镜、构图与适配" width="478"></a></p>

在「播放」里调画面亮度、缩放和坐标。每项旁的箭头只还原该值，分组右上角的复位按钮会还原同组设置。想暂时减少干扰，可以暂停壁纸或开启专注模式。

<a id="launch-250"></a>

## 带壁纸启动

一键更新后，首次打开 Studio 时可在顶部选择 **创建桌面图标** 或 **暂不创建**。无论选哪项，都能在开始菜单搜索 **Codex - 带壁纸启动**。下图为 Windows 原生升级提示，在隔离环境中以 125% 缩放拍摄。

<p align="center"><a href="launch-light-250.png"><img src="launch-light-250.png" width="100%" alt="浅色模式下的创建桌面图标提示"></a></p>

<p align="center"><a href="launch-dark-250.png"><img src="launch-dark-250.png" width="100%" alt="深色模式下的创建桌面图标提示"></a></p>

### 2.5.0 的主题配色

计时条的呼吸光跟随主题强调色，中性灰不再染蓝。「推荐」标签的文字和底色一起调整。以下为使用示例内容的效果对比和卡片示意。

<p align="center"><a href="rim-250.png"><img src="rim-250.png" width="100%" alt="计时条色带跟随主题强调色的前后对比"></a></p>

<p align="center"><a href="badge-250.png"><img src="badge-250.png" width="585" alt="示例问题卡片上的推荐标签"></a></p>

<a id="restart"></a>

## 没装 Wallpaper Engine 也能试

<div align="center">

| DreamSkin主题 · 预览 | 应用主题 · 回到 Codex |
| :---: | :---: |
| [![Studio 的已保存主题页选中 Gothic Void Crusade](themes.png)](themes.png) | [![内置哥特主题应用到 Codex 新聊天窗口，金色建筑位于右侧](codex-preset.png)](codex-preset.png) |

</div>

打开「DreamSkin主题」，选择内置的 **Gothic Void Crusade**，点「应用主题」。也可用「添加壁纸」选择自己的图片、视频。

如果普通 Codex 已打开，先结束任务并保存草稿，再选「重启并应用」。保持「尝试回到当前会话」开启，链接可以留空。Studio 会尝试回到选中的本地会话。遇到重名且无法确认时，可以从历史记录进入。恢复会话不会重发消息或续跑任务。

<p align="center"><a href="restart.png"><img src="restart.png" alt="重启并应用皮肤确认窗口，尝试回到当前会话已开启，可选会话链接留空" width="530"></a></p>

---

**截图说明**　蓝海截图来自使用 Windows 版 Studio 2.3.4 的 Codex 空白新聊天窗口。两张壁纸的参数对照和 Studio 外观全窗图来自 Windows 2.0.3 管理器的独立演示播单。分区玻璃、个性化设置特写及示例表格由 2.0.3 组件在隔离的 Chromium 窗口中以两倍像素渲染，使用示例数据。月夜、山谷和内置主题的全窗图来自 2.0.2 的真实空白新聊天窗口。壁纸版权归各自作者，安装包仅附带内置主题。

<p align="center"><a href="https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/tag/v2.5.0">下载 Windows 2.5.0</a> · <a href="../install-windows.md">查看使用限制</a> · <a href="../../README.md">回到项目首页</a></p>
