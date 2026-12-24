# Windows 开发预览

构建后的 `CodexSkinStudioManager.exe` 可在 Windows x64 上独立启动。它自带 .NET 桌面运行时、Node 和固定版本的 WebWallGL。需要实时渲染 Scene 时，请先安装 Chrome 或 Edge。

打开管理器后，从左侧的「WE 壁纸」「我的收藏」「本地壁纸」「DreamSkin主题」选择来源。在图库单击预览、双击应用。支持网格和列表、类型筛选、名称搜索、按入库时间等条件排序。右侧「画面 → 放大取景」可按 Codex 可见区域构图，「取景效果」可在完整原图和窗口效果之间切换。底部工具栏管理播单，支持导入本机的 Wallpaper Engine 播单。各列表独立保存顺序与分钟间隔，管理器执行自动轮播。

GIF、MP4 和 WebM 可动态播放。支持的 Scene 使用隔离 Chromium 和 WebWallGL 实时渲染，优先等到首帧再换肤。可识别的场景时钟和日期文字层使用系统时间，沿用原有位置和排版。失败时可回到项目内置视频或可用预览。通用 SceneScript 和场景音频保持关闭。网页和幻灯片使用可用的预览。

轮播会在合适的时机预加载候选壁纸。准备手动切换时，悬停或键盘聚焦可提前加载。已经生效的壁纸不会因悬停再开一套渲染进程。管理器隐藏后暂停预览，实际壁纸和轮播仍按设置运行。

## 使用和恢复

1. 通过管理器或托盘启动、重新应用皮肤。若检测到普通 Codex，可先保存草稿并等待任务完成，再点「重启并应用」。按需勾选恢复会话或填写会话链接。若无法正常关闭旧窗口，重启会中止。受管窗口使用独立的 Chromium 配置目录，首次打开可能需要登录。
2. 从 Codex 会话右上角的图片按钮或「外观 → 壁纸工作区」进入。右侧栏打开时工作区可停靠在其中，收起时显示浮层。在「播放」中选适配方式、调整滤镜和位置。在「外观」中点示意图的顶部菜单、侧栏、会话标题栏、输入框、我的消息或助手回复，分别调整玻璃开关、雾化、高光和透明度。滑块拖动时预览，提交后保存。
3. 「暂停壁纸」保留配色。专注模式暂停动态壁纸并提高可读表面的不透明度。「恢复官方外观」移除注入样式、控件和媒体，保留受管调试会话。需要关闭调试监听时，先保存工作，再使用「退出受管环境（重启受管 Codex）」。启动器会核验记录的浏览器和进程身份，再请求确认。

项目自己的文件位于 `%LOCALAPPDATA%\CodexSkinStudio`。安装器项目使用独立的安装路径、启动项和协议名称。受管窗口退出前，调试接口仅监听回环地址。它使用 Chromium 的调试协议，通常对同一 Windows 登录用户下的进程可达。

当前 Windows 背景支持经预检的 PNG、JPEG、WebP、GIF、MP4 和 WebM。普通视频导入上限为 128 MiB，经路径和格式验证的 Steam Workshop 原始视频可达 256 MiB。实时 Scene 保留作者画布比例，长边最多 2560 像素，总像素不超过 2560×1440。Codex 按窗口实际尺寸取景。切换时会保留旧壁纸到新画面就绪，实时帧在本机分批编码。优先使用 H.264，必要时改用 VP8 或较小的编码尺寸。[WebWallGL 验证与依赖](../../windows/studio-scene/README.md)

### 实时场景性能

在 Studio 右侧「播放」或 Codex「壁纸工作区 → 播放 → 实时渲染」选择性能模式。两个入口共用这台电脑上的设置。切换后，当前场景会在播放时生效，暂停的场景在继续播放时生效。

| 模式 | 适用场景 | 播放策略 |
| --- | --- | --- |
| 智能模式（默认） | 日常使用，包括只有核显的电脑 | 根据实际渲染、编码能力和持续负载调整。负载恢复后逐步提高画质。 |
| 画质优先 | 希望保持细节和高帧率 | 优先使用场景完整渲染尺寸和所选帧率。 |
| 均衡模式 | 一边工作一边播放 | 最高 1080p、30 FPS。 |
| 节能模式 | 电池供电或需要为其他应用腾出资源 | 最高 720p、15 FPS。 |

「场景帧率上限」始终有效。例如先选 15 FPS 再切到画质优先，仍以 15 FPS 为上限。各档均保留画面比例，不放大小尺寸素材。纯软件渲染时，智能模式从较低负载起步，仍持续掉帧时可降到 540p、8–10 FPS。实际流畅度取决于设备和场景。模式不改变原文件、静态壁纸、普通视频和每张壁纸的取景或配色。

## 临时构建与 PATH 保护

在 Windows 上，每次换用新的 `DOTNET_CLI_HOME` 都可能触发 SDK 首次运行。SDK 默认可能把该目录下的 `.dotnet\tools` 写入用户 PATH。构建后删除临时目录不会撤销这次写入。请从仓库根目录使用以下入口，包括一次性的版本探测、验证脚本和临时工作树。

```powershell
& ./windows/dev/with-build-workspace.ps1 {
  param($scratch)
  dotnet --version
  if ($LASTEXITCODE) { throw 'SDK probe failed' }
  dotnet build windows/theme-manager/Tests/DreamSkin.ThemeManager.Tests.csproj -c Release --disable-build-servers --artifacts-path "$scratch/artifacts"
  if ($LASTEXITCODE) { throw 'Build failed' }
}
```

- 入口为每轮分配独立的 CLI HOME、TEMP/TMP 和单文件解包目录，在调用前设置进程级 `DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false`。子进程自动继承。等待子进程退出后再离开脚本块。成功或失败均恢复调用方的临时设置并回收工作目录。
- 新增 Windows 构建入口时，PowerShell 可用 `windows/dev/with-dotnet-env.ps1` 包住从 SDK 探测开始的整个操作。Node 启动器须在创建子进程前显式覆盖该开关。CI 在 Windows 作业级设置，使 SDK 安装和旧版本回归也受保护。不要仅依赖 `DOTNET_SKIP_FIRST_TIME_EXPERIENCE`。
- SDK 或工具不在 PATH 时，优先用可执行文件的绝对路径。确需搜索路径时只改新建子进程的环境。禁止使用 `setx`、持久化环境变量或事后回写整条 PATH。不要在真实账号下做未防护的对照实验。
- 运行 `./windows/tests/dotnet-path.tests.ps1` 可检查入口、失败清理和至少三轮全新 CLI HOME 下的真实构建与测试。桌面 Windows 已安装媒体解码器时可加 `-IncludeManagerTests`，同时构建和运行 Studio 管理器测试。每轮只读比较用户、机器 PATH 的未展开原值与注册表类型。发现变化立即报错，不打印或恢复 PATH。

## 复建独立 EXE

安装 .NET 8 SDK 和 Node.js 22，然后从克隆目录运行以下命令。

```powershell
node tools/build-theme-manager.mjs
powershell -NoProfile -ExecutionPolicy RemoteSigned -File windows/app/build-manager.ps1
```

默认输出为 `windows/dist/CodexSkinStudioManager.exe`，随附 SHA-256 校验文件。脚本会校验固定版本的 WebWallGL 下载，并在临时目录运行管理器自检。

需要生成带卸载入口的 Windows 安装包时，再安装 Inno Setup 6.7.1 并运行以下命令。安装器会再次对实际打入安装包的管理器运行自检。

```powershell
powershell -NoProfile -ExecutionPolicy RemoteSigned -File windows/installer/build-release.ps1
```

## 回归检查

Windows 图库、工作区和渲染器按 Unicode 码点处理壁纸名，最多完整保留 2,048 个。外部标题过长时只缩短显示名称，保留源文件、创意工坊编号和原有取景。手动保存的主题超长时会提示修改。搜索时可用一个空格代替连续空格。工作区列表超过通信大小限制时会进一步缩短列表标签，当前壁纸名称和 Studio 中的原始条目不受影响。

调整名称处理或更新运行时后，运行下面的长标题测试。它覆盖旧版 80、120 字符边界、表情符号、长空格、场景预览、视频引用、保存与重载。不要把壁纸名长度用于校验主题包、ID、文件路径或播放列表名。涉及主题导入的测试要顺序运行，以免争用同一个导入锁。

```powershell
node tools/sync-runtime-assets.mjs --check --windows-only
node windows/scripts/injector.mjs --self-test
node --test windows/studio-catalog/catalog.test.mjs windows/tests/wallpaper-titles.test.mjs
node windows/tests/studio-wallpaper-delivery.browser.test.mjs
node windows/tests/studio-appearance.test.mjs
node windows/tests/studio-appearance.browser.test.mjs
powershell -NoProfile -ExecutionPolicy RemoteSigned -File windows/tests/studio-startup-safety.tests.ps1
```

Chrome 或 Edge 测试使用独立进程与测试数据。它验证浅色和深色、350px 窄窗内的 150% 弹窗缩放、原页面和未发送草稿保留、图片与视频解码失败后的回滚、多个本地入口的设置写入及恢复后的控件清理。可参照 [2.0 图册](../showcase/README.md) 复核对应控件。

## 真实 Codex 验收

1. 在记事本保留本节。打开管理器，可在「添加壁纸」中先导入项目自带的 [静态图片](../../windows/presets/preset-gothic-void-crusade/background.jpg) 和 [测试视频](../../windows/tests/fixtures/studio-color-bars.webm)。先保留在库里。
2. 等现有 Codex 任务全部结束，保存文件并另存未发送的草稿。保留管理器，手动完全退出 Codex 应用。
3. 回到管理器，点击「启动 / 重新应用」一次。由管理器启动这次的受管窗口。若需要登录，由用户在官方 Codex 界面完成。等界面加载后，记录管理器的提示和顶栏是否出现「外观」。若看到启动错误，保留第一条错误和当时状态，便于接手诊断。
4. 进入受管窗口后，说「已进入受管 Codex，继续 Skin Studio 实机验收」。原会话不可见时可以开新会话并指向本项目目录与 TASK_PROGRESS.md。先保留受管窗口和管理器打开，方便做状态核对。
5. 换肤使用独立的空白测试会话。输入一行可丢弃的草稿并保持未发送，在管理器中依次应用静态图和视频。记录草稿是否保留、两个背景是否实际显示、是否出现白屏或窗口重开。之后通过 Codex 顶栏与 Windows 托盘分别操作暂停、专注，并在另一入口核对状态。
6. 完成换肤证据采集后，先点「恢复官方外观」，确认壁纸和新增入口消失、当前窗口仍在。最后保存测试内容，再从管理器的 Windows 托盘菜单选「退出受管环境（重启受管 Codex）」并确认。此时核对官方窗口是否重新打开，以及项目记录的调试监听是否已关闭。

当前使用单文件 EXE 测试。实际安装、升级与卸载需另行验证对应安装包。

## 玻璃覆盖验收标准

以 2026-12-04 实机核验后的覆盖状态为基准。后续改动玻璃、顶栏、侧栏和浮层时，逐项检查。

| 位置或状态 | 合格表现 |
| --- | --- |
| 菜单栏和会话工具栏 | 顶栏玻璃开启时，上下两段以连续的玻璃覆盖，过渡处没有割裂感、漏出的壁纸或交错描边。关闭时，普通工具栏底色依然覆盖到两侧边缘。 |
| 左侧栏和图标栏 | 展开和收起时，左侧底色的上沿与右侧工具栏齐平。两侧交界没有亮缝、缺角或重复边线，原生按钮位置与点击区域正确。 |
| 收起后的悬浮项目栏 | 悬停打开时，整块项目栏有独立的玻璃衬底。项目名能直接读清，底下的聊天文字和壁纸细节不会穿透干扰。顶部的玻璃开关关闭时，悬浮项目栏依然要可读。 |
| 其他需要阅读的区域 | 壁纸或后方内容影响文字时，给文字所在区域加局部磨砂和足够的底色，确保浅色、深色及明暗差异大的壁纸上都能读清。沿用原有界面层级和控件交互。 |

在真实 Windows 受管窗口核对顶栏玻璃开启与关闭、侧栏展开与收起、收起后悬浮三个交互场景。用至少两种窗口宽度检查接缝，并在非 100% 缩放下放大看左右边缘、上下交界和重复描边。浏览器回归应覆盖对应状态的几何位置、边缘像素和悬浮衬底。

工作区支持 85%、100%、115%、130% 和 150% 界面缩放。结合 100%–300% 设备像素比及宽窄窗口检查，停靠面板四边要贴合原生区域，按钮和标签按可用宽度换行，壁纸图标应与原生按钮等高且中心对齐。悬浮提示需要完整落在可见范围内，避开按钮的点击区域。

还要用真实 Codex 的「视图 → 放大／缩小」逐档检查 50%–300% 的应用缩放。它会缩放应用壳的 CSS，与 Windows 设备缩放和工作区缩放独立。每档分别核对顶栏玻璃开启和关闭时的边缘、分界与图标位置。测试结束后恢复用户原有的缩放和侧栏状态。

在 110% 和 120% 之间连续往返，并快速从较小档位切到较大档位，检查每次缩放变化时的左侧交界和工具栏底线。保持真实的缩放事件路径，避免用手动刷新掩盖错位。验收还要从用户实际启动的管理器重新应用一次，并核对运行中的资源摘要与本次构建匹配。
