# Windows 安装与使用

[⬇ Windows 10 / 11 x64 · CodexSkinStudio-Setup-v2.2.0.exe](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.2.0/CodexSkinStudio-Setup-v2.2.0.exe) · [SHA256SUMS.txt](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/download/v2.2.0/SHA256SUMS.txt) · [Mac 下载与安装](../macos/README.md)

## 下载、安装、双击图标

1. **准备官方客户端。** 在 Windows 10 或 11 的 x64 电脑上，从 Microsoft Store 安装官方 Codex 桌面客户端（包名 `OpenAI.Codex`）。先正常打开一次，确认可以登录。只用本地图片和自带主题时，无需 Steam。
2. **下载安装包。** 打开[公开发布页](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases)，在同一版本的 **Assets** 下选 `CodexSkinStudio-Setup-v版本.exe`。下载页面同时提供 `SHA256SUMS.txt`，供核对完整性。普通安装只需双击 EXE，安装包已包含 .NET 和 Node 运行时。
3. **选择磁盘和文件夹。** 在安装向导的「选择目标位置」页点「浏览」，选当前 Windows 账户可以写入的目录，例如 `D:\Apps\Codex Skin Studio`，也可接受默认位置。完成向导后，桌面会出现蓝色的 <img src="showcase/studio-icon.png" alt="Studio 蓝色图标" width="20"> **Codex Skin Studio** 图标。开始菜单也有同名入口。
4. **双击桌面上的 Codex Skin Studio。** 如果 Codex 没有运行，点 **启动 Codex**。若 Studio 识别到未加载皮肤的普通窗口，先等任务结束并保存草稿，再点 **重启并应用**。[「尝试回到当前会话」](showcase/restart.png)默认开启。链接留空时，Studio 会尝试恢复之前选中的本地会话。也可以粘贴 `codex://threads/…` 链接指定会话。无法确认同名会话，或你已经在操作新窗口时，自动跳转会停止。可从历史记录打开原会话，任务不会自动续跑。若普通窗口拒绝退出，Studio 会停止重启。也可以手动退出普通 Codex 后，从开始菜单选 **Codex - 带壁纸启动**。首次使用可能需要在官方客户端重新登录。
5. **选一张已有的壁纸。** 在 **WE 壁纸** 里单击预览，点 **应用到 Codex**。也可以用「添加壁纸」导入本地媒体，或在 **DreamSkin主题** 选 **Gothic Void Crusade**，点 **应用主题**。回到 Codex，点会话标题栏右侧的图片按钮打开 **壁纸工作区**，也可从顶部 **外观** 进入。

[![Studio 主窗口，左侧选择壁纸来源，中央浏览，右侧预览](showcase/studio-light.png)](showcase/studio-light.png)

[查看工作区与外观示例](showcase/README.md#workspace) · [查看内置主题](showcase/themes.png)

<a id="wallpaper-engine"></a>

## 把 Wallpaper Engine 的壁纸和播单用在 Codex 里

1. **找到原来的壁纸。** 让 Wallpaper Engine 完成下载，再打开 Studio 的 **WE 壁纸**。Studio 会在本机 Steam 库和 Wallpaper Engine 项目目录查找素材。刚下载完可以按 **F5** 重新扫描。请保留源文件，部分视频和实时场景会直接读取它们。
2. **确认动态效果。** 支持的场景可以点 **试播场景**。实时渲染需要 Chrome 或 Edge，以及 Wallpaper Engine 安装目录里的资源。场景无法实时运行时，某些项目仍可播放内置视频或显示预览图。[查看支持范围](skin-studio/windows-preview.md)
3. **适配窗口。** 用 **F11** 查看完整预览。返回后打开 **画面 → 放大取景**。当侧栏或输入框遮住主体时，拖动平移，再用滚轮缩放。按 **Ctrl + Enter** 应用。[看日落山谷的三步实拍](showcase/README.md#frame)
4. **沿用播单。** 在图库底部选 **管理列表 → 导入 Wallpaper Engine 列表**。只有能匹配到本机素材的条目会出现在列表中。点 **保存列表** 后，Studio 单独保存这份播单，随后在 Studio 修改顺序或间隔都不会改动 Wallpaper Engine 的原播单。

## 功能怎么用

| 想做什么 | 从这里开始 |
| --- | --- |
| 添加自己的图片或视频 | 管理器 → **添加壁纸**。选择 PNG、JPEG、WebP、GIF 或兼容的 MP4、WebM。选中卡片看右侧预览，再点 **应用到 Codex**。要直接读取整个文件夹，进 **本地壁纸 → 选择壁纸文件夹 → 选择本地来源**。 |
| 浏览 Wallpaper Engine 素材 | 在 Wallpaper Engine 里先下载到本机。打开 **WE 壁纸**，按名称搜索、类型筛选或切换网格和列表。单击预览，双击应用。[右上角排序](showcase/sort-menu.png)可选入库时间、名称、类型和原始顺序。入库时间按本机目录或文件的创建时间计算，搬迁图库会影响顺序。 |
| 调整取景和滤镜 | 选中可取景素材，点 **画面 → 放大取景**。选「完整显示」查看全图，选「填满窗口」让画面铺满目标窗口。滚轮缩放、拖动平移、双击复位。按住对比查看原图。Ctrl + Enter 应用，Esc 取消。Codex 工作区的 **播放** 页还可以调水平翻转、亮度、对比度、饱和度、模糊和暗化。 |
| 给每张壁纸单独配色 | 在 Studio 里选壁纸，点击预览下方的色块；也可在 Codex 壁纸工作区的 **外观 → 此壁纸主题色** 选择色块或输入六位十六进制色值。再次点击同一色块可恢复自动配色。主题色、滤镜、取景和玻璃随壁纸保存，切换或轮播回来时恢复。预览另一张壁纸时，调整它的配色不会改变正在使用的壁纸。[查看两张壁纸的参数](showcase/README.md#looks) |
| 只改变一块玻璃 | 在管理器或 Codex 工作区选 **外观**，开启液态玻璃。点示意图中的顶部菜单、侧栏、会话标题栏、输入框、我的消息或助手回复，然后调开关、雾化、高光、透明度。用对应的复位按钮恢复单项，或选 **复位本区** 让该区域跟随默认设置。 |
| 收藏和轮播 | 在卡片或预览点心形。到 **我的收藏** 设置间隔和顺序并开启轮播。要单独编排，使用 **WE 壁纸** 底部的列表菜单新建、编辑或导入本机已有的 Wallpaper Engine 播单。可把管理器收进托盘继续轮播。 |
| 让下一张跟随排序 | 在 Studio 或工作区选择要播放的图库或播单，设置[排序](showcase/README.md#order)，再选「顺序播放」。手动下一张和定时轮播按同一顺序跳过不可用素材。自定义播单共用一个排序偏好，选「原始顺序」可恢复各自的编排。搜索和筛选只改变显示，随机播放不受影响。 |
| 暂停、专注、切下一张 | 在 **播放** 面板暂停或恢复动态壁纸，打开专注模式，或点下一张。右击系统托盘的 Studio 图标也能暂停、恢复和切换专注。 |
| 保存一套外观 | **DreamSkin主题** 页输入名称，点 **保存当前主题**。下次选择对应主题再点 **应用主题**。单张壁纸的外观记录保存在本机，不包含在主题 ZIP 中。 |
| 改图库、开机启动 | 管理器左下角 **更多设置** 可更换壁纸库、打开图库文件夹或设置登录 Windows 时启动管理器。安装位置与图库位置分别管理。 |
| 恢复默认、卸载 | 只想恢复界面，在 **更多设置** 或托盘点 **恢复官方外观**。要回到普通启动方式，保存草稿后在托盘点 **退出受管环境（重启受管 Codex）**。卸载入口在 Windows **设置 → 应用 → 已安装的应用 → Codex Skin Studio**。 |
| 查看资源占用 | 在窗口较宽时看顶栏 CPU 和内存。这里合计 Studio 管理器、已连接的壁纸服务和场景进程，内存按各进程工作集相加，可能重复计算共享页。官方 Codex 客户端不计入。 |

[逐项高清图册](showcase/README.md) · [实时场景与媒体规格](skin-studio/windows-preview.md)

## 换电脑、更新和常见问题

- **换电脑**只需在新电脑上安装官方客户端和 Studio，再添加自己的素材。账户、收藏、自选壁纸和 Steam 订阅内容由各台电脑管理。Studio 的设置、运行资源与缓存保存在当前用户的 `%LOCALAPPDATA%\CodexSkinStudio`。
- **从旧版升级到 2.2.0** 时，1.9.5 至 2.1.0 安装版可以直接用顶栏版本按钮。1.9.4 及更早的版本请下载本版 Windows Setup，覆盖到原安装目录，无需卸载。保存尚未应用的取景后再更新。
- **检查更新** 时，点 Windows 安装版管理器顶栏的版本号。Studio 在启动和运行中也会静默检查，不会自动安装。发现新版后，在更新面板查看说明并点击「一键更新」。若 GitHub 暂时限制匿名请求，更新面板仍可能找到新版，但没有摘要。此时可看[完整更新日志](https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/latest)。下载有进度显示，可在下载期间取消；安装包经 SHA-256 校验后会沿用当前安装目录和启动选项执行覆盖安装，成功后自动重新打开 Studio。独立构建版的更新检查会引导前往发布页。
- **更新官方 Codex** 仍从 Codex 自身入口进行。两个产品的版本互相独立。
- **顶栏没有「外观」时**，请从管理器选择 **启动 Codex** 或 **重新应用**，也可从开始菜单选择 **Codex - 带壁纸启动**。等工作界面加载后再看顶栏。若仍缺少入口，请在问题反馈中附 Studio、官方客户端版本和第一条错误。
- **图库为空或只有静态预览时**，可先用自带主题确认功能。实时 Scene 需要 Chrome 或 Edge，支持程度取决于素材。网页或幻灯片项目使用可用的预览图。通用 SceneScript 与场景音频当前关闭。
- **Windows 提示未知发布者时**，先核对下载来源和 SHA-256。此包未做商业代码签名。若单位策略阻止运行，请联系管理员。
- **校验下载**可在下载文件夹打开 PowerShell，执行 `Get-FileHash .\CodexSkinStudio-Setup-v2.2.0.exe -Algorithm SHA256`，与同版 `SHA256SUMS.txt` 里该文件的值逐字比对。遇到问题请通过[项目反馈入口](https://github.com/Howltan-Neo/Codex-Skin-Studio/issues)提交版本、系统和错误提示。
